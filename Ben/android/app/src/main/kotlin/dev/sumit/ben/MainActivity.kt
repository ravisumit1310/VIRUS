package dev.sumit.ben

import android.Manifest
import android.content.Intent
import android.content.pm.PackageManager
import android.media.AudioFormat
import android.media.AudioRecord
import android.media.MediaPlayer
import android.media.MediaRecorder
import android.net.Uri
import android.os.Bundle
import android.security.KeyChain
import androidx.core.app.ActivityCompat
import androidx.core.content.ContextCompat
import io.flutter.embedding.android.FlutterActivity
import io.flutter.embedding.engine.FlutterEngine
import io.flutter.plugin.common.MethodCall
import io.flutter.plugin.common.MethodChannel
import java.io.ByteArrayOutputStream
import java.io.File
import java.nio.ByteBuffer
import java.nio.ByteOrder

class MainActivity : FlutterActivity() {
    private val prefs by lazy { getSharedPreferences("mi", MODE_PRIVATE) }
    private var permissionResult: MethodChannel.Result? = null
    private var uploadResult: MethodChannel.Result? = null
    private var recorder: AudioRecord? = null
    private var recordingThread: Thread? = null
    private var recorded = ByteArrayOutputStream()
    @Volatile private var recording = false
    private var player: MediaPlayer? = null

    override fun configureFlutterEngine(flutterEngine: FlutterEngine) {
        super.configureFlutterEngine(flutterEngine)
        MethodChannel(flutterEngine.dartExecutor.binaryMessenger, "dev.sumit.ben/mi")
            .setMethodCallHandler { call, result ->
                try {
                    when (call.method) {
                        "loadSettings" -> result.success(mapOf(
                            "baseUrl" to prefs.getString("baseUrl", ""),
                            "project" to prefs.getString("project", "ben"),
                            "serverPin" to prefs.getString("serverPin", ""),
                            "certificateFingerprint" to prefs.getString("certificateFingerprint", ""),
                            "conversationId" to prefs.getString("conversationId", ""),
                        ))
                        "saveSettings" -> saveSettings(call, result)
                        "saveConversationId" -> {
                            prefs.edit().putString("conversationId", call.argument<String>("id") ?: "").apply()
                            result.success(null)
                        }
                        "chooseCertificate" -> chooseCertificate(result)
                        "chooseUpload" -> {
                            require(uploadResult == null) { "File picker is already open" }
                            uploadResult = result
                            startActivityForResult(Intent(Intent.ACTION_OPEN_DOCUMENT).apply {
                                addCategory(Intent.CATEGORY_OPENABLE)
                                type = "*/*"
                                putExtra(Intent.EXTRA_MIME_TYPES, arrayOf("image/png", "image/jpeg", "application/pdf"))
                            }, 1202)
                        }
                        "request" -> background(result) {
                            MiTransport.request(
                                applicationContext, prefs,
                                call.argument<String>("kind") ?: "",
                                call.argument<String>("id"),
                                call.argument<String>("body"),
                                call.argument<ByteArray>("audio"),
                                call.argument<ByteArray>("fileBytes"),
                                call.argument<String>("fileMime"),
                                call.argument<String>("message"),
                                call.argument<String>("conversationId"),
                            )
                        }
                        "startRecording" -> startRecording(result)
                        "stopRecording" -> background(result) { stopRecording() }
                        "playWav" -> playWav(call, result)
                        "dial" -> openDialer(call, result)
                        "sms" -> openSms(call, result)
                        else -> result.notImplemented()
                    }
                } catch (error: Exception) {
                    result.error("BEN_ERROR", error.message ?: "Action failed", null)
                }
            }
    }

    @Deprecated("Android activity result callback")
    override fun onActivityResult(requestCode: Int, resultCode: Int, data: Intent?) {
        super.onActivityResult(requestCode, resultCode, data)
        if (requestCode != 1202) return
        val pending = uploadResult ?: return
        uploadResult = null
        val uri = if (resultCode == RESULT_OK) data?.data else null
        if (uri == null) {
            pending.success(null)
        } else {
            background(pending) {
                val mime = contentResolver.getType(uri) ?: "application/octet-stream"
                require(mime in setOf("image/png", "image/jpeg", "application/pdf")) { "Choose a PNG, JPEG, or PDF" }
                val bytes = contentResolver.openInputStream(uri)?.use { input ->
                    val output = ByteArrayOutputStream()
                    val buffer = ByteArray(8192)
                    while (true) {
                        val count = input.read(buffer)
                        if (count < 0) break
                        require(output.size() + count <= 10_000_000) { "File must be 10 MB or smaller" }
                        output.write(buffer, 0, count)
                    }
                    output.toByteArray()
                } ?: throw IllegalStateException("Could not read the selected file")
                mapOf("bytes" to bytes, "mime" to mime)
            }
        }
    }

    private fun saveSettings(call: MethodCall, result: MethodChannel.Result) {
        val base = (call.argument<String>("baseUrl") ?: "").trim().trimEnd('/')
        val project = (call.argument<String>("project") ?: "").trim()
        val pin = (call.argument<String>("serverPin") ?: "").replace(":", "").trim().uppercase()
        val uri = java.net.URI(base)
        require(uri.scheme == "https" && !uri.host.isNullOrEmpty() && uri.userInfo == null &&
            (uri.path.isNullOrEmpty() || uri.path == "/") && uri.query == null && uri.fragment == null) {
            "Enter an HTTPS origin without a path or credentials"
        }
        require(Regex("[A-Za-z0-9_-]{1,64}").matches(project)) { "Invalid project name" }
        require(pin.isEmpty() || Regex("[0-9A-F]{64}").matches(pin)) {
            "Server pin must be a SHA-256 certificate fingerprint"
        }
        val previousProject = prefs.getString("project", "ben")
        prefs.edit().putString("baseUrl", base).putString("project", project)
            .putString("serverPin", pin)
            .putString("conversationId", if (project == previousProject) prefs.getString("conversationId", "") else "")
            .apply()
        result.success(null)
    }

    private fun chooseCertificate(result: MethodChannel.Result) {
        val base = prefs.getString("baseUrl", "") ?: ""
        require(base.isNotEmpty()) { "Save the MI HTTPS address first" }
        KeyChain.choosePrivateKeyAlias(this, { alias ->
            if (alias == null) {
                runOnUiThread { result.error("BEN_ERROR", "No certificate selected", null) }
            } else {
                background(result) {
                    val certificate = KeyChain.getCertificateChain(applicationContext, alias)?.firstOrNull()
                        ?: throw IllegalStateException("The selected certificate is unavailable")
                    require(certificate.extendedKeyUsage?.contains("1.3.6.1.5.5.7.3.2") == true) {
                        "Select a certificate with Client Authentication usage"
                    }
                    val fingerprint = MiTransport.fingerprint(certificate)
                    prefs.edit().putString("alias", alias)
                        .putString("certificateFingerprint", fingerprint).apply()
                    fingerprint
                }
            }
        }, arrayOf("RSA", "EC"), null, Uri.parse(base), null)
    }

    private fun background(result: MethodChannel.Result, action: () -> Any?) {
        Thread {
            try {
                val value = action()
                runOnUiThread { result.success(value) }
            } catch (error: Exception) {
                runOnUiThread { result.error("BEN_ERROR", error.message ?: "Action failed", null) }
            }
        }.start()
    }

    private fun startRecording(result: MethodChannel.Result) {
        if (ContextCompat.checkSelfPermission(this, Manifest.permission.RECORD_AUDIO) != PackageManager.PERMISSION_GRANTED) {
            permissionResult = result
            ActivityCompat.requestPermissions(this, arrayOf(Manifest.permission.RECORD_AUDIO), 1201)
            return
        }
        beginRecording()
        result.success(null)
    }

    override fun onRequestPermissionsResult(requestCode: Int, permissions: Array<out String>, grantResults: IntArray) {
        super.onRequestPermissionsResult(requestCode, permissions, grantResults)
        if (requestCode != 1201) return
        val result = permissionResult ?: return
        permissionResult = null
        if (grantResults.firstOrNull() != PackageManager.PERMISSION_GRANTED) {
            result.error("BEN_ERROR", "Microphone permission denied", null)
            return
        }
        try { beginRecording(); result.success(null) }
        catch (error: Exception) { result.error("BEN_ERROR", error.message, null) }
    }

    @Suppress("MissingPermission")
    private fun beginRecording() {
        require(!recording) { "Already recording" }
        val minimum = AudioRecord.getMinBufferSize(16000, AudioFormat.CHANNEL_IN_MONO, AudioFormat.ENCODING_PCM_16BIT)
        require(minimum > 0) { "Microphone is unavailable" }
        val next = AudioRecord(MediaRecorder.AudioSource.MIC, 16000, AudioFormat.CHANNEL_IN_MONO,
            AudioFormat.ENCODING_PCM_16BIT, maxOf(minimum, 4096))
        require(next.state == AudioRecord.STATE_INITIALIZED) { "Microphone could not start" }
        recorded = ByteArrayOutputStream()
        recorder = next
        recording = true
        next.startRecording()
        recordingThread = Thread {
            val buffer = ByteArray(4096)
            while (recording && recorded.size() < 960000) {
                val count = next.read(buffer, 0, buffer.size)
                if (count > 0) recorded.write(buffer, 0, count) else break
            }
            recording = false
        }.also { it.start() }
    }

    private fun stopRecording(): ByteArray {
        require(recorder != null) { "No recording in progress" }
        recording = false
        try { recorder?.stop() } catch (_: IllegalStateException) { }
        recordingThread?.join(2000)
        recorder?.release()
        recorder = null
        recordingThread = null
        val pcm = recorded.toByteArray()
        require(pcm.isNotEmpty()) { "No audio was captured" }
        val header = ByteBuffer.allocate(44).order(ByteOrder.LITTLE_ENDIAN)
        header.put("RIFF".toByteArray()).putInt(pcm.size + 36).put("WAVEfmt ".toByteArray())
            .putInt(16).putShort(1).putShort(1).putInt(16000).putInt(32000)
            .putShort(2).putShort(16).put("data".toByteArray()).putInt(pcm.size)
        return header.array() + pcm
    }

    private fun playWav(call: MethodCall, result: MethodChannel.Result) {
        val bytes = call.argument<ByteArray>("audio") ?: throw IllegalArgumentException("Missing audio")
        require(bytes.size in 44..10_000_000) { "Invalid audio size" }
        player?.release()
        val file = File.createTempFile("ben-speech-", ".wav", cacheDir)
        file.writeBytes(bytes)
        player = MediaPlayer().apply {
            setDataSource(file.absolutePath)
            setOnCompletionListener { it.release(); file.delete(); player = null }
            prepare()
            start()
        }
        result.success(null)
    }

    private fun openDialer(call: MethodCall, result: MethodChannel.Result) {
        val number = call.argument<String>("number") ?: ""
        require(Regex("[+0-9 ()-]{3,32}").matches(number)) { "Invalid phone number" }
        startActivity(Intent(Intent.ACTION_DIAL, Uri.fromParts("tel", number, null)))
        result.success(null)
    }

    private fun openSms(call: MethodCall, result: MethodChannel.Result) {
        val number = call.argument<String>("number") ?: ""
        val message = call.argument<String>("message") ?: ""
        require(Regex("[+0-9 ()-]{3,32}").matches(number) && message.length <= 2000) { "Invalid message" }
        val intent = Intent(Intent.ACTION_SENDTO, Uri.fromParts("smsto", number, null))
        intent.putExtra("sms_body", message)
        startActivity(intent)
        result.success(null)
    }

    override fun onDestroy() {
        recording = false
        recorder?.release()
        player?.release()
        super.onDestroy()
    }
}
