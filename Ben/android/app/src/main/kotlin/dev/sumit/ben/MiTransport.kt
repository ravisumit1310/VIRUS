package dev.sumit.ben

import android.content.Context
import android.content.SharedPreferences
import android.security.KeyChain
import java.net.URL
import java.net.URI
import java.io.ByteArrayOutputStream
import java.security.MessageDigest
import java.security.PrivateKey
import java.security.SecureRandom
import java.security.cert.CertificateException
import java.security.cert.X509Certificate
import javax.net.ssl.HttpsURLConnection
import javax.net.ssl.SSLContext
import javax.net.ssl.SSLEngine
import javax.net.ssl.X509ExtendedKeyManager
import javax.net.ssl.X509TrustManager
import java.net.Socket
import java.util.UUID

internal object MiTransport {
    fun fingerprint(certificate: X509Certificate): String =
        MessageDigest.getInstance("SHA-256").digest(certificate.encoded)
            .joinToString("") { "%02X".format(it) }

    fun request(
        context: Context,
        prefs: SharedPreferences,
        kind: String,
        id: String?,
        body: String?,
        audio: ByteArray?,
        fileBytes: ByteArray?,
        fileMime: String?,
        message: String?,
        conversationId: String?,
    ): Map<String, Any> {
        val origin = prefs.getString("baseUrl", "") ?: ""
        val project = prefs.getString("project", "ben") ?: "ben"
        val alias = prefs.getString("alias", "") ?: ""
        val pin = prefs.getString("serverPin", "") ?: ""
        require(alias.isNotEmpty()) { "Choose a phone certificate first" }
        require(Regex("[A-Za-z0-9_-]{1,64}").matches(project)) { "Invalid project" }
        val base = URI(origin)
        require(base.scheme == "https" && !base.host.isNullOrEmpty() && base.userInfo == null &&
            (base.path.isNullOrEmpty() || base.path == "/") && base.query == null && base.fragment == null) {
            "Invalid MI HTTPS address"
        }
        require(pin.isEmpty() || Regex("[0-9A-Fa-f]{64}").matches(pin)) { "Invalid server pin" }
        val suffix = when (kind) {
            "health" -> "health"
            "chat" -> "chat"
            "chats" -> "chat"
            "renameChat" -> {
                require(id != null && Regex("[0-9a-fA-F-]{36}").matches(id)) { "Invalid conversation ID" }
                "chat/$id/title"
            }
            "history" -> {
                require(id != null && Regex("[0-9a-fA-F-]{36}").matches(id)) { "Invalid conversation ID" }
                "chat/$id"
            }
            "vision" -> "chat/vision"
            "task" -> "agent/tasks"
            "voice" -> "voice"
            "voiceChat" -> {
                if (!conversationId.isNullOrEmpty()) require(Regex("[0-9a-fA-F-]{36}").matches(conversationId)) { "Invalid conversation ID" }
                "voice/chat" + if (conversationId.isNullOrEmpty()) "" else "?conversationId=$conversationId"
            }
            "approve" -> {
                require(id != null && Regex("[0-9a-fA-F-]{36}").matches(id)) { "Invalid approval ID" }
                "approvals/$id"
            }
            else -> throw IllegalArgumentException("Unsupported MI route")
        }
        val url = URL("${origin.trimEnd('/')}/api/v1/projects/$project/$suffix")
        require(url.protocol == "https") { "MI must use HTTPS" }
        val connection = url.openConnection() as HttpsURLConnection
        connection.instanceFollowRedirects = false
        connection.connectTimeout = 10000
        connection.readTimeout = 120000
        connection.requestMethod = if (kind == "health" || kind == "history" || kind == "chats") "GET" else "POST"
        connection.sslSocketFactory = socketFactory(context, alias, pin)
        if (pin.isNotEmpty()) {
            connection.hostnameVerifier = javax.net.ssl.HostnameVerifier { _, session ->
                try {
                    val leaf = session.peerCertificates.first() as X509Certificate
                    fingerprint(leaf).equals(pin, ignoreCase = true)
                } catch (_: Exception) { false }
            }
        }
        try {
            if (kind != "health" && kind != "history" && kind != "chats") {
                connection.doOutput = true
                val boundary = if (kind == "vision") "jarvis-${UUID.randomUUID()}" else null
                val payload = if (kind == "vision") {
                    require(fileBytes != null && fileBytes.isNotEmpty() && fileBytes.size <= 10_000_000) { "File must be 10 MB or smaller" }
                    require(fileMime in setOf("image/png", "image/jpeg", "application/pdf")) { "Unsupported file type" }
                    require((message ?: "").length <= 4000) { "Question is too long" }
                    if (!conversationId.isNullOrEmpty()) require(Regex("[0-9a-fA-F-]{36}").matches(conversationId)) { "Invalid conversation ID" }
                    multipart(boundary!!, fileBytes, fileMime!!, message ?: "", conversationId)
                } else audio ?: (body ?: "").toByteArray(Charsets.UTF_8)
                require(payload.size <= 10_500_000) { "Request is too large" }
                connection.setRequestProperty("Content-Type", when {
                    boundary != null -> "multipart/form-data; boundary=$boundary"
                    audio != null -> "audio/wav"
                    else -> "application/json"
                })
                connection.setFixedLengthStreamingMode(payload.size)
                connection.outputStream.use { it.write(payload) }
            }
            val status = connection.responseCode
            if (status in 300..399) throw IllegalStateException("MI redirect rejected")
            val response = (if (status >= 400) connection.errorStream else connection.inputStream)
                ?.use { stream ->
                    val output = ByteArrayOutputStream()
                    val buffer = ByteArray(8192)
                    while (true) {
                        val count = stream.read(buffer)
                        if (count < 0) break
                        require(output.size() + count <= 12_000_000) { "MI response is too large" }
                        output.write(buffer, 0, count)
                    }
                    output.toString("UTF-8")
                } ?: ""
            return mapOf("status" to status, "body" to response)
        } finally {
            connection.disconnect()
        }
    }

    private fun multipart(boundary: String, file: ByteArray, mime: String, message: String, conversationId: String?): ByteArray {
        val output = ByteArrayOutputStream()
        fun text(value: String) { output.write(value.toByteArray(Charsets.UTF_8)) }
        fun field(name: String, value: String) {
            text("--$boundary\r\nContent-Disposition: form-data; name=\"$name\"\r\n\r\n$value\r\n")
        }
        field("message", message)
        if (!conversationId.isNullOrEmpty()) field("conversationId", conversationId)
        field("largeTask", "false")
        val filename = when (mime) { "image/png" -> "upload.png"; "image/jpeg" -> "upload.jpg"; else -> "upload.pdf" }
        text("--$boundary\r\nContent-Disposition: form-data; name=\"file\"; filename=\"$filename\"\r\nContent-Type: $mime\r\n\r\n")
        output.write(file)
        text("\r\n--$boundary--\r\n")
        return output.toByteArray()
    }

    private fun socketFactory(context: Context, alias: String, pin: String): javax.net.ssl.SSLSocketFactory {
        val key = KeyChain.getPrivateKey(context, alias)
            ?: throw IllegalStateException("Phone certificate access was lost. Select it again")
        val chain = KeyChain.getCertificateChain(context, alias)
            ?: throw IllegalStateException("Phone certificate was removed")
        val manager = object : X509ExtendedKeyManager() {
            override fun getClientAliases(keyType: String?, issuers: Array<java.security.Principal>?): Array<String> = arrayOf(alias)
            override fun chooseClientAlias(keyType: Array<String>?, issuers: Array<java.security.Principal>?, socket: Socket?): String = alias
            override fun getServerAliases(keyType: String?, issuers: Array<java.security.Principal>?): Array<String>? = null
            override fun chooseServerAlias(keyType: String?, issuers: Array<java.security.Principal>?, socket: Socket?): String? = null
            override fun getCertificateChain(chosenAlias: String?): Array<X509Certificate>? = if (chosenAlias == alias) chain else null
            override fun getPrivateKey(chosenAlias: String?): PrivateKey? = if (chosenAlias == alias) key else null
            override fun chooseEngineClientAlias(keyType: Array<String>?, issuers: Array<java.security.Principal>?, engine: SSLEngine?): String = alias
            override fun chooseEngineServerAlias(keyType: String?, issuers: Array<java.security.Principal>?, engine: SSLEngine?): String? = null
        }
        val trust = if (pin.isEmpty()) null else arrayOf<X509TrustManager>(object : X509TrustManager {
            override fun checkClientTrusted(chain: Array<X509Certificate>?, authType: String?) {
                throw CertificateException("Client trust is not supported")
            }
            override fun checkServerTrusted(chain: Array<X509Certificate>?, authType: String?) {
                val leaf = chain?.firstOrNull() ?: throw CertificateException("MI sent no certificate")
                leaf.checkValidity()
                if (!fingerprint(leaf).equals(pin, ignoreCase = true)) {
                    throw CertificateException("MI server certificate pin does not match")
                }
            }
            override fun getAcceptedIssuers(): Array<X509Certificate> = emptyArray()
        })
        return SSLContext.getInstance("TLS").apply {
            init(arrayOf(manager), trust, SecureRandom())
        }.socketFactory
    }
}
