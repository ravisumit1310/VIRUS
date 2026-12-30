import 'dart:convert';

import 'package:flutter/foundation.dart';

import '../../mi/mi_client.dart';

/// One screen's state. MI owns the transcript; the phone stores its current ID.
class ChatEntry {
  const ChatEntry(this.isUser, this.text);
  final bool isUser;
  final String text;
}

class ChatSession {
  const ChatSession({required this.id, required this.title});
  final String id;
  final String title;

  factory ChatSession.fromMap(Map<String, dynamic> map) => ChatSession(
    id: map['id']?.toString() ?? '',
    title: map['title']?.toString() ?? 'New chat',
  );
}

class AgentController extends ChangeNotifier {
  AgentController(this.client);

  final MiClient client;
  MiSettings? settings;
  final entries = <ChatEntry>[];
  Map<String, dynamic>? pendingTask;
  bool busy = false;
  bool recording = false;
  bool taskMode = false;
  String chatTitle = 'New chat';

  bool get ready => settings?.canConnect ?? false;
  String get conversationId => settings?.conversationId ?? '';

  Future<void> load() async {
    settings = await client.loadSettings();
    notifyListeners();
    if (conversationId.isNotEmpty) {
      await loadHistory();
    } else {
      entries.clear();
      pendingTask = null;
      chatTitle = 'New chat';
      notifyListeners();
    }
  }

  Future<void> loadHistory() async {
    if (conversationId.isEmpty) return;
    final history = await client.history(conversationId);
    final rows = history['messages'];
    chatTitle = history['title']?.toString() ?? 'Saved chat';
    if (rows is! List) {
      throw const MiApiException('MI returned invalid history');
    }
    entries
      ..clear()
      ..addAll(
        rows.whereType<Map>().map(
          (row) => ChatEntry(
            row['role'] == 'user',
            row['content']?.toString() ?? '',
          ),
        ),
      );
    notifyListeners();
  }

  Future<void> newConversation() async {
    await client.saveConversationId('');
    settings = await client.loadSettings();
    entries.clear();
    pendingTask = null;
    chatTitle = 'New chat';
    notifyListeners();
  }

  Future<void> resume(String id) async {
    final clean = id.trim();
    if (clean.isEmpty) throw const MiApiException('Enter a conversation ID');
    final history = await client.history(
      clean,
    ); // check project access before saving
    final rows = history['messages'];
    if (rows is! List) {
      throw const MiApiException('MI returned invalid history');
    }
    chatTitle = history['title']?.toString() ?? 'Saved chat';
    await client.saveConversationId(clean);
    settings = await client.loadSettings();
    entries
      ..clear()
      ..addAll(
        rows.whereType<Map>().map(
          (row) => ChatEntry(
            row['role'] == 'user',
            row['content']?.toString() ?? '',
          ),
        ),
      );
    notifyListeners();
  }

  Future<List<ChatSession>> listChats() async {
    final response = await client.chats();
    final rows = response['conversations'];
    if (rows is! List) {
      throw const MiApiException('MI returned invalid chat list');
    }
    return rows
        .whereType<Map>()
        .map((row) => ChatSession.fromMap(row.cast<String, dynamic>()))
        .toList();
  }

  Future<void> renameChat(String title) async {
    final clean = title.trim();
    if (conversationId.isEmpty || clean.isEmpty || clean.length > 80) {
      throw const MiApiException('Enter a chat name of 1 to 80 characters');
    }
    final response = await client.renameChat(conversationId, clean);
    chatTitle = response['title']?.toString() ?? clean;
    notifyListeners();
  }

  void setTaskMode(bool value) {
    taskMode = value;
    notifyListeners();
  }

  Future<void> send(String text) async {
    final clean = text.trim();
    if (clean.isEmpty || busy) return;
    busy = true;
    entries.add(ChatEntry(true, clean));
    notifyListeners();
    try {
      if (taskMode) {
        _showTask(await client.task(clean));
      } else {
        final reply = await client.chat(clean, conversationId);
        await _remember(reply);
        entries.add(
          ChatEntry(
            false,
            reply['answer']?.toString() ?? 'MI returned no answer',
          ),
        );
      }
    } catch (_) {
      entries.add(
        const ChatEntry(false, 'Request failed. This message was not saved.'),
      );
      rethrow;
    } finally {
      busy = false;
      notifyListeners();
    }
  }

  Future<void> sendFile(String question) async {
    if (busy || taskMode) return;
    final selected = await client.chooseUpload();
    final bytes = selected['bytes'];
    final mime = selected['mime'];
    if (bytes is! Uint8List || mime is! String) return;
    busy = true;
    entries.add(
      ChatEntry(
        true,
        question.isEmpty
            ? '[Photo or document]'
            : '[Photo or document] $question',
      ),
    );
    notifyListeners();
    try {
      final reply = await client.vision(bytes, mime, question, conversationId);
      await _remember(reply);
      entries.add(
        ChatEntry(
          false,
          reply['answer']?.toString() ?? 'MI returned no answer',
        ),
      );
    } catch (_) {
      entries.add(
        const ChatEntry(false, 'Upload failed. This turn was not saved.'),
      );
      rethrow;
    } finally {
      busy = false;
      notifyListeners();
    }
  }

  Future<void> decide(String decision) async {
    final task = pendingTask;
    final approval = task?['approval'];
    if (task == null || approval is! Map || busy) return;
    busy = true;
    notifyListeners();
    try {
      final result = await client.approve(
        approval['id'] as String,
        task['id'] as String,
        approval['hash'] as String,
        decision,
      );
      pendingTask = null;
      entries.add(
        ChatEntry(
          false,
          result['answer']?.toString() ??
              'Approval $decision: ${result['status']}',
        ),
      );
    } finally {
      busy = false;
      notifyListeners();
    }
  }

  Future<void> toggleRecording() async {
    if (busy) return;
    if (!recording) {
      await client.startRecording();
      recording = true;
      notifyListeners();
      return;
    }
    recording = false;
    busy = true;
    notifyListeners();
    try {
      final wav = await client.stopRecording();
      final reply = taskMode
          ? await client.voice(wav)
          : await client.voiceChat(wav, conversationId);
      entries.add(
        ChatEntry(true, reply['transcript']?.toString() ?? '[Voice]'),
      );
      if (taskMode) {
        if (reply['task'] is Map) {
          _showTask((reply['task'] as Map).cast<String, dynamic>());
        }
      } else {
        await _remember(reply);
        entries.add(
          ChatEntry(
            false,
            reply['answer']?.toString() ?? 'MI returned no answer',
          ),
        );
      }
      final audio = reply['audioBase64'] as String?;
      if (audio != null && audio.isNotEmpty) {
        await client.playWav(base64Decode(audio));
      }
    } finally {
      busy = false;
      recording = false;
      notifyListeners();
    }
  }

  Future<void> _remember(Map<String, dynamic> reply) async {
    final id = reply['conversationId'] as String?;
    if (id == null || id.isEmpty) return;
    await client.saveConversationId(id);
    settings = await client.loadSettings();
    chatTitle = reply['title']?.toString() ?? chatTitle;
  }

  void _showTask(Map<String, dynamic> task) {
    pendingTask = task['status'] == 'awaiting_approval' ? task : null;
    entries.add(
      ChatEntry(
        false,
        task['answer']?.toString() ??
            (pendingTask == null
                ? 'Task status: ${task['status']}'
                : 'Approval required'),
      ),
    );
    notifyListeners();
  }
}
