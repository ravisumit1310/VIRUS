import 'dart:convert';

import 'package:flutter/services.dart';

class MiSettings {
  const MiSettings({
    required this.baseUrl,
    required this.project,
    required this.serverPin,
    required this.certificateFingerprint,
    required this.conversationId,
  });

  final String baseUrl;
  final String project;
  final String serverPin;
  final String certificateFingerprint;
  final String conversationId;

  bool get canConnect =>
      baseUrl.isNotEmpty &&
      project.isNotEmpty &&
      certificateFingerprint.isNotEmpty;

  factory MiSettings.fromMap(Map<String, dynamic> map) => MiSettings(
    baseUrl: map['baseUrl'] as String? ?? '',
    project: map['project'] as String? ?? 'ben',
    serverPin: map['serverPin'] as String? ?? '',
    certificateFingerprint: map['certificateFingerprint'] as String? ?? '',
    conversationId: map['conversationId'] as String? ?? '',
  );
}

class MiApiException implements Exception {
  const MiApiException(this.message, [this.status]);

  final String message;
  final int? status;

  @override
  String toString() => status == null ? message : '$message (HTTP $status)';
}

class MiClient {
  const MiClient();

  static const _channel = MethodChannel('dev.sumit.ben/mi');

  Future<MiSettings> loadSettings() async => MiSettings.fromMap(
    await _channel.invokeMapMethod<String, dynamic>('loadSettings') ?? {},
  );

  Future<void> saveSettings(String baseUrl, String project, String serverPin) =>
      _channel.invokeMethod('saveSettings', {
        'baseUrl': baseUrl.trim(),
        'project': project.trim(),
        'serverPin': serverPin.trim(),
      });

  Future<String> chooseCertificate() async =>
      await _channel.invokeMethod<String>('chooseCertificate') ?? '';

  Future<void> saveConversationId(String id) =>
      _channel.invokeMethod('saveConversationId', {'id': id});

  Future<Map<String, dynamic>> chat(String message, String conversationId) =>
      _jsonRequest('chat', {
        'message': message,
        'largeTask': false,
        if (conversationId.isNotEmpty) 'conversationId': conversationId,
      });

  Future<Map<String, dynamic>> history(String conversationId) =>
      _jsonRequest('history', null, id: conversationId);

  Future<Map<String, dynamic>> chats() => _jsonRequest('chats', null);

  Future<Map<String, dynamic>> renameChat(String id, String title) =>
      _jsonRequest('renameChat', {'title': title}, id: id);

  Future<Map<String, dynamic>> chooseUpload() async =>
      (await _channel.invokeMapMethod<String, dynamic>('chooseUpload')) ?? {};

  Future<Map<String, dynamic>> vision(
    Uint8List bytes,
    String mime,
    String message,
    String conversationId,
  ) => _jsonRequest(
    'vision',
    null,
    fileBytes: bytes,
    fileMime: mime,
    message: message,
    conversationId: conversationId,
  );

  Future<Map<String, dynamic>> task(String objective) =>
      _jsonRequest('task', {'objective': objective, 'largeTask': false});

  Future<Map<String, dynamic>> approve(
    String approvalId,
    String taskId,
    String hash,
    String decision,
  ) => _jsonRequest('approve', {
    'taskId': taskId,
    'payloadSha256': hash,
    'decision': decision,
  }, id: approvalId);

  Future<Map<String, dynamic>> voice(Uint8List wav) =>
      _jsonRequest('voice', null, audio: wav);

  Future<Map<String, dynamic>> voiceChat(
    Uint8List wav,
    String conversationId,
  ) => _jsonRequest(
    'voiceChat',
    null,
    audio: wav,
    conversationId: conversationId,
  );

  Future<Map<String, dynamic>> checkConnection() =>
      _jsonRequest('health', null);

  Future<Map<String, dynamic>> _jsonRequest(
    String kind,
    Map<String, dynamic>? body, {
    String? id,
    Uint8List? audio,
    Uint8List? fileBytes,
    String? fileMime,
    String? message,
    String? conversationId,
  }) async {
    final response = await _channel
        .invokeMapMethod<String, dynamic>('request', {
          'kind': kind,
          'id': ?id,
          if (body != null) 'body': jsonEncode(body),
          'audio': ?audio,
          'fileBytes': ?fileBytes,
          'fileMime': ?fileMime,
          'message': ?message,
          'conversationId': ?conversationId,
        });
    if (response == null) throw const MiApiException('No response from MI');
    final status = response['status'] as int? ?? 0;
    final text = response['body'] as String? ?? '';
    if (status < 200 || status >= 300) {
      throw MiApiException(switch (status) {
        403 => 'This certificate is not approved for the selected project',
        404 => 'The MI route was not found',
        429 => 'MI is busy. Try again shortly',
        503 =>
          kind == 'voice' || kind == 'voiceChat'
              ? 'Speech-to-text service is unavailable on MI'
              : 'MI, PostgreSQL, or the model is unavailable',
        413 => 'Message is too large for the selected model',
        _ => 'MI request failed',
      }, status);
    }
    try {
      return (jsonDecode(text) as Map).cast<String, dynamic>();
    } on FormatException {
      throw const MiApiException('MI returned invalid JSON');
    }
  }

  Future<void> startRecording() => _channel.invokeMethod('startRecording');

  Future<Uint8List> stopRecording() async =>
      await _channel.invokeMethod<Uint8List>('stopRecording') ?? Uint8List(0);

  Future<void> playWav(Uint8List wav) =>
      _channel.invokeMethod('playWav', {'audio': wav});

  Future<void> dial(String number) =>
      _channel.invokeMethod('dial', {'number': number});

  Future<void> composeSms(String number, String message) =>
      _channel.invokeMethod('sms', {'number': number, 'message': message});
}
