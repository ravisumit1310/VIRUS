import 'package:flutter/material.dart';

import '../../mi/mi_client.dart';
import 'agent_controller.dart';
import 'agent_widgets.dart';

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
  late final AgentController controller;
  final input = TextEditingController();

  @override
  void initState() {
    super.initState();
    controller = AgentController(widget.client);
    _run(controller.load);
  }

  @override
  void didUpdateWidget(covariant AgentScreen oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (oldWidget.settingsVersion != widget.settingsVersion) {
      _run(controller.load);
    }
  }

  Future<void> _run(Future<void> Function() action) async {
    try {
      await action();
    } catch (error) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          content: Text(error.toString()),
          behavior: SnackBarBehavior.floating,
        ),
      );
    }
  }

  Future<void> _send() async {
    final text = input.text.trim();
    if (text.isEmpty) return;
    input.clear();
    await _run(() => controller.send(text));
  }

  Future<void> _resume() async {
    final field = TextEditingController();
    final id = await showDialog<String>(
      context: context,
      builder: (context) => AlertDialog(
        title: const Text('Resume conversation'),
        content: TextField(
          controller: field,
          autofocus: true,
          decoration: const InputDecoration(labelText: 'Conversation ID'),
        ),
        actions: [
          TextButton(
            onPressed: () => Navigator.pop(context),
            child: const Text('Cancel'),
          ),
          FilledButton(
            onPressed: () => Navigator.pop(context, field.text),
            child: const Text('Load'),
          ),
        ],
      ),
    );
    field.dispose();
    if (id != null && mounted) await _run(() => controller.resume(id));
  }

  @override
  void dispose() {
    input.dispose();
    controller.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    return AnimatedBuilder(
      animation: controller,
      builder: (context, _) => SafeArea(
        child: Column(
          children: [
            AgentHeader(
              conversationId: controller.conversationId,
              ready: controller.ready,
              onNew: () => _run(controller.newConversation),
              onResume: _resume,
            ),
            if (!controller.ready)
              MaterialBanner(
                content: const Text(
                  'Set the MI address and choose an approved phone certificate.',
                ),
                actions: [
                  TextButton(
                    onPressed: widget.onOpenSettings,
                    child: const Text('Settings'),
                  ),
                ],
              ),
            Expanded(child: AgentMessageList(entries: controller.entries)),
            if (controller.pendingTask?['approval'] is Map)
              ApprovalPanel(
                summary:
                    '${(controller.pendingTask!['approval'] as Map)['summary']}',
                busy: controller.busy,
                onDecision: (value) => _run(() => controller.decide(value)),
              ),
            if (controller.busy) const LinearProgressIndicator(),
            AgentComposer(
              input: input,
              ready: controller.ready,
              busy: controller.busy,
              recording: controller.recording,
              taskMode: controller.taskMode,
              onModeChanged: controller.setTaskMode,
              onSend: _send,
              onFile: () => _run(() async {
                await controller.sendFile(input.text.trim());
                input.clear();
              }),
              onVoice: () => _run(controller.toggleRecording),
            ),
          ],
        ),
      ),
    );
  }
}
