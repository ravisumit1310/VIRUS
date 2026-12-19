import 'package:flutter/material.dart';

import '../../mi/mi_client.dart';

class PhoneScreen extends StatefulWidget {
  const PhoneScreen({super.key, this.client = const MiClient()});

  final MiClient client;

  @override
  State<PhoneScreen> createState() => _PhoneScreenState();
}

class _PhoneScreenState extends State<PhoneScreen> {
  final number = TextEditingController();
  final message = TextEditingController();

  Future<void> confirm(bool sms) async {
    final target = number.text.trim();
    if (target.isEmpty) return;
    final accepted = await showDialog<bool>(
      context: context,
      builder: (context) => AlertDialog(
        title: Text(sms ? 'Open message composer?' : 'Open dialer?'),
        content: Text(
          sms ? 'To: $target\n\n${message.text}' : 'Number: $target',
        ),
        actions: [
          TextButton(
            onPressed: () => Navigator.pop(context, false),
            child: const Text('Cancel'),
          ),
          FilledButton(
            onPressed: () => Navigator.pop(context, true),
            child: const Text('Open'),
          ),
        ],
      ),
    );
    if (accepted != true) return;
    try {
      if (sms) {
        await widget.client.composeSms(target, message.text);
      } else {
        await widget.client.dial(target);
      }
    } catch (error) {
      if (mounted) {
        ScaffoldMessenger.of(
          context,
        ).showSnackBar(SnackBar(content: Text(error.toString())));
      }
    }
  }

  @override
  void dispose() {
    number.dispose();
    message.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    return ListView(
      padding: const EdgeInsets.all(16),
      children: [
        Text('Phone actions', style: Theme.of(context).textTheme.titleLarge),
        const SizedBox(height: 8),
        const Text(
          'These actions open Android apps after your confirmation. They do not place a call or send a message by themselves.',
        ),
        const SizedBox(height: 20),
        TextField(
          controller: number,
          keyboardType: TextInputType.phone,
          decoration: const InputDecoration(
            labelText: 'Phone number',
            border: OutlineInputBorder(),
          ),
        ),
        const SizedBox(height: 12),
        TextField(
          controller: message,
          maxLines: 4,
          maxLength: 2000,
          decoration: const InputDecoration(
            labelText: 'Message draft',
            border: OutlineInputBorder(),
          ),
        ),
        const SizedBox(height: 8),
        FilledButton.icon(
          onPressed: () => confirm(false),
          icon: const Icon(Icons.call_outlined),
          label: const Text('Open dialer'),
        ),
        OutlinedButton.icon(
          onPressed: () => confirm(true),
          icon: const Icon(Icons.sms_outlined),
          label: const Text('Open message composer'),
        ),
      ],
    );
  }
}
