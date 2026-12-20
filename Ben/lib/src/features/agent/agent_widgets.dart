import 'package:flutter/material.dart';
import 'package:flutter/services.dart';

import 'agent_controller.dart';

class AgentHeader extends StatelessWidget {
  const AgentHeader({
    super.key,
    required this.conversationId,
    required this.ready,
    required this.onNew,
    required this.onResume,
  });
  final String conversationId;
  final bool ready;
  final VoidCallback onNew;
  final VoidCallback onResume;

  @override
  Widget build(BuildContext context) => Padding(
    padding: const EdgeInsets.fromLTRB(16, 14, 10, 8),
    child: Row(
      children: [
        CircleAvatar(
          backgroundColor: Theme.of(context).colorScheme.primaryContainer,
          child: const Icon(Icons.auto_awesome_outlined),
        ),
        const SizedBox(width: 12),
        Expanded(
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Text('Assistant', style: Theme.of(context).textTheme.titleMedium),
              Text(
                conversationId.isEmpty
                    ? 'New conversation'
                    : 'Saved conversation',
                style: Theme.of(context).textTheme.bodySmall,
              ),
            ],
          ),
        ),
        PopupMenuButton<String>(
          tooltip: 'Conversation options',
          enabled: ready,
          onSelected: (value) {
            if (value == 'new') {
              onNew();
            } else if (value == 'resume') {
              onResume();
            } else if (value == 'copy') {
              Clipboard.setData(ClipboardData(text: conversationId));
              ScaffoldMessenger.of(context).showSnackBar(
                const SnackBar(content: Text('Conversation ID copied')),
              );
            }
          },
          itemBuilder: (_) => [
            const PopupMenuItem(value: 'new', child: Text('New conversation')),
            const PopupMenuItem(value: 'resume', child: Text('Resume by ID')),
            if (conversationId.isNotEmpty)
              const PopupMenuItem(
                value: 'copy',
                child: Text('Copy conversation ID'),
              ),
          ],
        ),
      ],
    ),
  );
}

class AgentMessageList extends StatelessWidget {
  const AgentMessageList({super.key, required this.entries});
  final List<ChatEntry> entries;

  @override
  Widget build(BuildContext context) {
    if (entries.isEmpty) {
      return Center(
        child: Padding(
          padding: const EdgeInsets.all(12),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            children: [
              Icon(
                Icons.forum_outlined,
                size: 52,
                color: Theme.of(context).colorScheme.primary,
              ),
              const SizedBox(height: 16),
              Text(
                'Ask JARVIS',
                style: Theme.of(context).textTheme.headlineSmall,
              ),
              const SizedBox(height: 8),
              const Text(
                'Chat, attach a photo or document, or start an agent task.',
                textAlign: TextAlign.center,
              ),
            ],
          ),
        ),
      );
    }
    return ListView.builder(
      padding: const EdgeInsets.fromLTRB(12, 8, 12, 18),
      itemCount: entries.length,
      itemBuilder: (context, index) {
        final entry = entries[index];
        final colors = Theme.of(context).colorScheme;
        return Align(
          alignment: entry.isUser
              ? Alignment.centerRight
              : Alignment.centerLeft,
          child: ConstrainedBox(
            constraints: const BoxConstraints(maxWidth: 520),
            child: Card(
              color: entry.isUser
                  ? colors.primaryContainer
                  : colors.surfaceContainerLow,
              margin: const EdgeInsets.symmetric(vertical: 5),
              elevation: 0,
              child: Padding(
                padding: const EdgeInsets.symmetric(
                  horizontal: 15,
                  vertical: 12,
                ),
                child: SelectableText(entry.text),
              ),
            ),
          ),
        );
      },
    );
  }
}

class ApprovalPanel extends StatelessWidget {
  const ApprovalPanel({
    super.key,
    required this.summary,
    required this.busy,
    required this.onDecision,
  });
  final String summary;
  final bool busy;
  final ValueChanged<String> onDecision;

  @override
  Widget build(BuildContext context) => Card(
    margin: const EdgeInsets.all(12),
    child: Padding(
      padding: const EdgeInsets.all(16),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Text(
            'Review server action',
            style: Theme.of(context).textTheme.titleMedium,
          ),
          const SizedBox(height: 7),
          Text(summary),
          const SizedBox(height: 10),
          Row(
            mainAxisAlignment: MainAxisAlignment.end,
            children: [
              TextButton(
                onPressed: busy ? null : () => onDecision('deny'),
                child: const Text('Deny'),
              ),
              const SizedBox(width: 8),
              FilledButton(
                onPressed: busy ? null : () => onDecision('approve'),
                child: const Text('Approve'),
              ),
            ],
          ),
        ],
      ),
    ),
  );
}

class AgentComposer extends StatelessWidget {
  const AgentComposer({
    super.key,
    required this.input,
    required this.ready,
    required this.busy,
    required this.recording,
    required this.taskMode,
    required this.onModeChanged,
    required this.onSend,
    required this.onFile,
    required this.onVoice,
  });
  final TextEditingController input;
  final bool ready;
  final bool busy;
  final bool recording;
  final bool taskMode;
  final ValueChanged<bool> onModeChanged;
  final VoidCallback onSend;
  final VoidCallback onFile;
  final VoidCallback onVoice;

  @override
  Widget build(BuildContext context) => Padding(
    padding: const EdgeInsets.fromLTRB(12, 4, 12, 12),
    child: Column(
      mainAxisSize: MainAxisSize.min,
      children: [
        SegmentedButton<bool>(
          segments: const [
            ButtonSegment(
              value: false,
              icon: Icon(Icons.chat_bubble_outline),
              label: Text('Chat'),
            ),
            ButtonSegment(
              value: true,
              icon: Icon(Icons.task_alt_outlined),
              label: Text('Agent task'),
            ),
          ],
          selected: {taskMode},
          onSelectionChanged: ready && !busy
              ? (value) => onModeChanged(value.first)
              : null,
        ),
        if (recording)
          const Padding(
            padding: EdgeInsets.only(top: 8),
            child: Text('Recording a voice task. Tap stop when done.'),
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
                onSubmitted: (_) => onSend(),
                decoration: InputDecoration(
                  border: const OutlineInputBorder(),
                  hintText: taskMode
                      ? 'Describe an agent task'
                      : 'Message JARVIS',
                ),
              ),
            ),
            IconButton(
              onPressed: ready && !busy && !taskMode ? onFile : null,
              tooltip: 'Choose photo or document',
              icon: const Icon(Icons.attach_file),
            ),
            IconButton(
              onPressed: ready && !busy ? onVoice : null,
              tooltip: recording ? 'Stop voice task' : 'Start voice task',
              icon: Icon(
                recording ? Icons.stop_circle_outlined : Icons.mic_outlined,
              ),
            ),
            IconButton.filled(
              onPressed: ready && !busy ? onSend : null,
              tooltip: 'Send message',
              icon: const Icon(Icons.arrow_upward),
            ),
          ],
        ),
      ],
    ),
  );
}
