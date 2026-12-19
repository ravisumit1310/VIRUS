import 'dart:convert';
import 'dart:typed_data';

import 'package:flutter/material.dart';

import '../../mi/mi_client.dart';

class AgentScreen extends StatefulWidget {
  const AgentScreen({
    super.key,
    required this.onOpenSettings,
    required this.settingsVersion,
    this.client = const MiClient(),
  });

  final VoidCallback onOpenSettings;
  final int settingsVersion;
  final MiClient client;

  @override
  State<AgentScreen> createState() => _AgentScreenState();
}

class _AgentScreenState extends State<AgentScreen> {
  final input = TextEditingController();
  final messages = <(bool, String)>[];
  MiSettings? settings;
  Map<String, dynamic>? pendingTask;
  bool busy = false;
  bool recording = false;
  bool taskMode = false;

  @override
  void initState() {
    super.initState();
    reloadSettings();
  }

  @override
  void didUpdateWidget(covariant AgentScreen oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (oldWidget.settingsVersion != widget.settingsVersion) reloadSettings();
  }

  Future<void> reloadSettings() async {
    try {
      final value = await widget.client.loadSettings();
      if (mounted) setState(() => settings = value);
    } catch (_) {
      if (mounted) setState(() => settings = null);
    }
  }

  Future<void> send() async {
    final text = input.text.trim();
    if (text.isEmpty || busy) return;
    setState(() {
      busy = true;
      messages.add((true, text));
      input.clear();
    });
    try {
      if (taskMode) {
        showTask(await widget.client.task(text));
      } else {
        final reply = await widget.client.chat(
          text,
          settings?.conversationId ?? '',
        );
        await rememberConversation(reply);
        if (mounted) {
          setState(
            () => messages.add((
              false,
              reply['answer'] as String? ?? 'MI returned no answer',
            )),
          );
        }
      }
    } catch (error) {
      showError(error);
    } finally {
      if (mounted) setState(() => busy = false);
    }
  }

  Future<void> rememberConversation(Map<String, dynamic> reply) async {
    final id = reply['conversationId'] as String?;
    if (id != null && id.isNotEmpty) {
      await widget.client.saveConversationId(id);
      await reloadSettings();
    }
  }

  Future<void> sendFile() async {
    if (busy || taskMode) return;
    try {
      final selected = await widget.client.chooseUpload();
      final bytes = selected['bytes'];
      final mime = selected['mime'];
      if (bytes is! Uint8List || mime is! String) return;
      final question = input.text.trim();
      setState(() {
        busy = true;
        messages.add((true, question.isEmpty ? '[Photo or document]' : '[Photo or document] $question'));
        input.clear();
      });
      final reply = await widget.client.vision(bytes, mime, question, settings?.conversationId ?? '');
      await rememberConversation(reply);
      if (mounted) setState(() => messages.add((false, reply['answer'] as String? ?? 'MI returned no answer')));
    } catch (error) {
      showError(error);
    } finally {
      if (mounted) setState(() => busy = false);
    }
  }

  void showTask(Map<String, dynamic> task) {
    if (!mounted) return;
    setState(() {
      pendingTask = task['status'] == 'awaiting_approval' ? task : null;
      messages.add((
        false,
        task['answer'] as String? ??
            (pendingTask == null
                ? 'Task status: ${task['status']}'
                : 'Approval required'),
      ));
    });
  }

  Future<void> decide(String decision) async {
    final task = pendingTask;
    final approval = task?['approval'];
    if (task == null || approval is! Map || busy) return;
    setState(() => busy = true);
    try {
      final result = await widget.client.approve(
        approval['id'] as String,
        task['id'] as String,
        approval['hash'] as String,
        decision,
      );
      if (mounted) {
        setState(() {
          pendingTask = null;
          messages.add((
            false,
            result['answer'] as String? ??
                'Approval $decision: ${result['status']}',
          ));
        });
      }
    } catch (error) {
      showError(error);
    } finally {
      if (mounted) setState(() => busy = false);
    }
  }

  Future<void> toggleRecording() async {
    if (busy) return;
    try {
      if (!recording) {
        await widget.client.startRecording();
        if (mounted) setState(() => recording = true);
        return;
      }
      setState(() {
        recording = false;
        busy = true;
      });
      final wav = await widget.client.stopRecording();
      final reply = await widget.client.voice(wav);
      if (mounted) {
        setState(
          () => messages.add((
            true,
            reply['transcript'] as String? ?? '[voice task]',
          )),
        );
        final task = reply['task'];
        if (task is Map) showTask(task.cast<String, dynamic>());
      }
      final audio = reply['audioBase64'] as String?;
      if (audio != null && audio.isNotEmpty) {
        await widget.client.playWav(base64Decode(audio));
      }
    } catch (error) {
      showError(error);
    } finally {
      if (mounted) {
        setState(() {
          busy = false;
          recording = false;
        });
      }
    }
  }

  void showError(Object error) {
    if (!mounted) return;
    ScaffoldMessenger.of(context).showSnackBar(
      SnackBar(
        content: Text(error.toString()),
        behavior: SnackBarBehavior.floating,
      ),
    );
  }

  @override
  void dispose() {
    input.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final ready = settings?.canConnect ?? false;
    return SafeArea(
      child: Column(
        children: [
          if (!ready)
            MaterialBanner(
              content: const Text(
                'Set the MI address and choose your approved phone certificate.',
              ),
              actions: [
                TextButton(
                  onPressed: widget.onOpenSettings,
                  child: const Text('Settings'),
                ),
              ],
            ),
          Expanded(
            child: messages.isEmpty
                ? const Center(
                    child: Text('Ask Ben a question or start a task.'),
                  )
                : ListView.builder(
                    padding: const EdgeInsets.all(12),
                    itemCount: messages.length,
                    itemBuilder: (context, index) {
                      final message = messages[index];
                      return Align(
                        alignment: message.$1
                            ? Alignment.centerRight
                            : Alignment.centerLeft,
                        child: Card(
                          color: message.$1
                              ? Theme.of(context).colorScheme.primaryContainer
                              : null,
                          child: Padding(
                            padding: const EdgeInsets.all(12),
                            child: SelectableText(message.$2),
                          ),
                        ),
                      );
                    },
                  ),
          ),
          if (pendingTask?['approval'] is Map)
            Card(
              margin: const EdgeInsets.all(12),
              child: Padding(
                padding: const EdgeInsets.all(12),
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    const Text('Approve server action?'),
                    const SizedBox(height: 8),
                    Text('${(pendingTask!['approval'] as Map)['summary']}'),
                    Row(
                      children: [
                        TextButton(
                          onPressed: busy ? null : () => decide('deny'),
                          child: const Text('Deny'),
                        ),
                        FilledButton(
                          onPressed: busy ? null : () => decide('approve'),
                          child: const Text('Approve'),
                        ),
                      ],
                    ),
                  ],
                ),
              ),
            ),
          if (busy) const LinearProgressIndicator(),
          Padding(
            padding: const EdgeInsets.fromLTRB(12, 4, 12, 12),
            child: Column(
              children: [
                SegmentedButton<bool>(
                  segments: const [
                    ButtonSegment(value: false, label: Text('Chat')),
                    ButtonSegment(value: true, label: Text('Agent task')),
                  ],
                  selected: {taskMode},
                  onSelectionChanged: ready && !busy
                      ? (value) => setState(() => taskMode = value.first)
                      : null,
                ),
                const SizedBox(height: 8),
                Row(
                  children: [
                    Expanded(
                      child: TextField(
                        controller: input,
                        enabled: ready && !busy && !recording,
                        maxLines: 3,
                        minLines: 1,
                        maxLength: 4000,
                        onSubmitted: (_) => send(),
                        decoration: const InputDecoration(
                          border: OutlineInputBorder(),
                          hintText: 'Message Ben',
                        ),
                      ),
                    ),
                    IconButton(
                      onPressed: ready && !busy && !taskMode ? sendFile : null,
                      tooltip: 'Choose photo or document',
                      icon: const Icon(Icons.attach_file),
                    ),
                    IconButton(
                      onPressed: ready && !busy ? toggleRecording : null,
                      tooltip: recording
                          ? 'Stop voice task'
                          : 'Start voice task',
                      icon: Icon(
                        recording
                            ? Icons.stop_circle_outlined
                            : Icons.mic_outlined,
                      ),
                    ),
                    IconButton(
                      onPressed: ready && !busy ? send : null,
                      tooltip: 'Send message',
                      icon: const Icon(Icons.send_outlined),
                    ),
                  ],
                ),
              ],
            ),
          ),
        ],
      ),
    );
  }
}
