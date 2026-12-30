import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_markdown_plus/flutter_markdown_plus.dart';

import 'agent_controller.dart';

class AgentHeader extends StatelessWidget {
  const AgentHeader({
    super.key,
    required this.conversationId,
    required this.chatTitle,
    required this.ready,
    required this.onNew,
    required this.onBrowse,
    required this.onRename,
  });

  final String conversationId;
  final String chatTitle;
  final bool ready;
  final VoidCallback onNew;
  final VoidCallback onBrowse;
  final VoidCallback onRename;

  @override
  Widget build(BuildContext context) => Padding(
    padding: const EdgeInsets.fromLTRB(16, 8, 8, 6),
    child: Row(
      children: [
        Icon(Icons.auto_awesome, color: Theme.of(context).colorScheme.primary),
        const SizedBox(width: 10),
        Expanded(
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Text('JARVIS', style: Theme.of(context).textTheme.titleMedium),
              Text(chatTitle, style: Theme.of(context).textTheme.bodySmall),
            ],
          ),
        ),
        PopupMenuButton<String>(
          tooltip: 'Conversation options',
          enabled: ready,
          onSelected: (value) {
            if (value == 'new') {
              onNew();
            } else if (value == 'browse') {
              onBrowse();
            } else if (value == 'rename') {
              onRename();
            } else if (value == 'copy') {
              Clipboard.setData(ClipboardData(text: conversationId));
              ScaffoldMessenger.of(context).showSnackBar(
                const SnackBar(content: Text('Conversation ID copied')),
              );
            }
          },
          itemBuilder: (_) => [
            const PopupMenuItem(value: 'new', child: Text('New conversation')),
            const PopupMenuItem(value: 'browse', child: Text('Chats')),
            if (conversationId.isNotEmpty)
              const PopupMenuItem(value: 'rename', child: Text('Rename chat')),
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
          padding: const EdgeInsets.all(24),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            children: [
              Icon(
                Icons.chat_bubble_outline,
                size: 38,
                color: Theme.of(context).colorScheme.primary,
              ),
              const SizedBox(height: 14),
              Text('Ask JARVIS', style: Theme.of(context).textTheme.titleLarge),
              const SizedBox(height: 6),
              Text(
                'Start a chat or attach a photo.',
                textAlign: TextAlign.center,
                style: Theme.of(context).textTheme.bodyMedium,
              ),
            ],
          ),
        ),
      );
    }
    return ListView.builder(
      reverse: true,
      padding: const EdgeInsets.fromLTRB(16, 8, 16, 16),
      itemCount: entries.length,
      itemBuilder: (context, index) {
        final entry = entries[entries.length - 1 - index];
        return Align(
          alignment: entry.isUser
              ? Alignment.centerRight
              : Alignment.centerLeft,
          child: ConstrainedBox(
            constraints: const BoxConstraints(maxWidth: 720),
            child: entry.isUser
                ? _UserMessage(text: entry.text)
                : _AssistantMessage(text: entry.text),
          ),
        );
      },
    );
  }
}

class _UserMessage extends StatelessWidget {
  const _UserMessage({required this.text});
  final String text;

  @override
  Widget build(BuildContext context) => Container(
    margin: const EdgeInsets.only(top: 12, bottom: 6, left: 28),
    padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 10),
    decoration: BoxDecoration(
      color: Theme.of(context).colorScheme.primaryContainer,
      borderRadius: BorderRadius.circular(18),
    ),
    child: SelectableText(text),
  );
}

class _AssistantMessage extends StatelessWidget {
  const _AssistantMessage({required this.text});
  final String text;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final colors = theme.colorScheme;
    return Padding(
      padding: const EdgeInsets.only(top: 8, bottom: 12),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Row(
            children: [
              Text(
                'JARVIS',
                style: theme.textTheme.labelSmall?.copyWith(
                  color: colors.primary,
                  fontWeight: FontWeight.w700,
                  letterSpacing: 0.8,
                ),
              ),
              const Spacer(),
              IconButton(
                iconSize: 18,
                visualDensity: VisualDensity.compact,
                tooltip: 'Copy response',
                onPressed: () {
                  Clipboard.setData(ClipboardData(text: text));
                  ScaffoldMessenger.of(context).showSnackBar(
                    const SnackBar(content: Text('Response copied')),
                  );
                },
                icon: const Icon(Icons.content_copy_outlined),
              ),
            ],
          ),
          MarkdownBody(
            data: text,
            selectable: true,
            styleSheet: MarkdownStyleSheet.fromTheme(theme).copyWith(
              p: theme.textTheme.bodyMedium?.copyWith(height: 1.45),
              h1: theme.textTheme.titleLarge,
              h2: theme.textTheme.titleMedium,
              h3: theme.textTheme.titleSmall,
              code: theme.textTheme.bodySmall?.copyWith(
                fontFamily: 'monospace',
              ),
              codeblockDecoration: BoxDecoration(
                color: colors.surfaceContainerHigh,
                borderRadius: BorderRadius.circular(12),
              ),
              codeblockPadding: const EdgeInsets.all(12),
            ),
          ),
        ],
      ),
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
  Widget build(BuildContext context) {
    final colors = Theme.of(context).colorScheme;
    return Container(
      padding: const EdgeInsets.fromLTRB(10, 2, 10, 8),
      decoration: BoxDecoration(
        color: colors.surface,
        border: Border(top: BorderSide(color: colors.outlineVariant)),
      ),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        children: [
          Row(
            children: [
              TextButton.icon(
                onPressed: ready && !busy
                    ? () => onModeChanged(!taskMode)
                    : null,
                icon: Icon(
                  taskMode
                      ? Icons.task_alt_outlined
                      : Icons.chat_bubble_outline,
                  size: 17,
                ),
                label: Text(taskMode ? 'Agent task' : 'Chat'),
              ),
              const Spacer(),
              if (recording)
                Text(
                  'Recording voice task',
                  style: Theme.of(context).textTheme.labelSmall,
                ),
            ],
          ),
          Row(
            crossAxisAlignment: CrossAxisAlignment.end,
            children: [
              IconButton(
                onPressed: ready && !busy && !taskMode ? onFile : null,
                tooltip: 'Attach photo or document',
                icon: const Icon(Icons.attach_file_outlined),
              ),
              Expanded(
                child: TextField(
                  controller: input,
                  enabled: ready && !busy && !recording,
                  maxLines: 4,
                  minLines: 1,
                  maxLength: 4000,
                  onSubmitted: (_) => onSend(),
                  decoration: InputDecoration(
                    isDense: true,
                    counterText: '',
                    contentPadding: const EdgeInsets.symmetric(
                      horizontal: 14,
                      vertical: 12,
                    ),
                    border: OutlineInputBorder(
                      borderRadius: BorderRadius.circular(20),
                    ),
                    hintText: taskMode ? 'Describe a task' : 'Message JARVIS',
                  ),
                ),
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
}
