import 'package:flutter/material.dart';

import '../../config/app_config.dart';
import '../../mi/mi_client.dart';

class SettingsScreen extends StatefulWidget {
  const SettingsScreen({
    super.key,
    required this.onChanged,
    this.client = const MiClient(),
  });

  final VoidCallback onChanged;
  final MiClient client;

  @override
  State<SettingsScreen> createState() => _SettingsScreenState();
}

class _SettingsScreenState extends State<SettingsScreen> {
  final url = TextEditingController();
  final project = TextEditingController();
  final pin = TextEditingController();
  String fingerprint = '';
  String status = '';
  bool busy = false;

  @override
  void initState() {
    super.initState();
    load();
  }

  Future<void> load() async {
    try {
      final settings = await widget.client.loadSettings();
      if (!mounted) return;
      setState(() {
        url.text = settings.baseUrl.isEmpty
            ? AppConfig.miBaseUrl
            : settings.baseUrl;
        project.text = settings.project;
        pin.text = settings.serverPin;
        fingerprint = settings.certificateFingerprint;
      });
    } catch (error) {
      if (mounted) setState(() => status = error.toString());
    }
  }

  Future<void> run(Future<void> Function() action) async {
    setState(() {
      busy = true;
      status = '';
    });
    try {
      await action();
    } catch (error) {
      if (mounted) setState(() => status = error.toString());
    } finally {
      if (mounted) setState(() => busy = false);
    }
  }

  @override
  void dispose() {
    url.dispose();
    project.dispose();
    pin.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    return ListView(
      padding: const EdgeInsets.all(16),
      children: [
        Text('MI gateway', style: Theme.of(context).textTheme.titleLarge),
        const SizedBox(height: 12),
        TextField(
          controller: url,
          keyboardType: TextInputType.url,
          autocorrect: false,
          decoration: const InputDecoration(
            labelText: 'HTTPS origin',
            hintText: 'https://mi.example.com:5187',
            border: OutlineInputBorder(),
          ),
        ),
        const SizedBox(height: 12),
        TextField(
          controller: project,
          autocorrect: false,
          decoration: const InputDecoration(
            labelText: 'Project',
            border: OutlineInputBorder(),
          ),
        ),
        const SizedBox(height: 12),
        TextField(
          controller: pin,
          autocorrect: false,
          decoration: const InputDecoration(
            labelText: 'Server certificate SHA-256 (optional)',
            helperText:
                'Use for a private self-signed MI certificate. Leave blank for a trusted HTTPS certificate.',
            helperMaxLines: 3,
            border: OutlineInputBorder(),
          ),
        ),
        const SizedBox(height: 12),
        FilledButton(
          onPressed: busy
              ? null
              : () => run(() async {
                  await widget.client.saveSettings(
                    url.text,
                    project.text,
                    pin.text,
                  );
                  widget.onChanged();
                  if (mounted) setState(() => status = 'MI settings saved');
                }),
          child: const Text('Save MI settings'),
        ),
        const Divider(height: 36),
        Text(
          'Phone certificate',
          style: Theme.of(context).textTheme.titleLarge,
        ),
        const SizedBox(height: 8),
        const Text(
          'Install your client certificate in Android settings, then select it here. MI must approve its public certificate for this project.',
        ),
        const SizedBox(height: 12),
        OutlinedButton(
          onPressed: busy
              ? null
              : () => run(() async {
                  fingerprint = await widget.client.chooseCertificate();
                  widget.onChanged();
                  if (mounted) {
                    setState(
                      () => status =
                          'Certificate selected. Approve its public certificate on MI.',
                    );
                  }
                }),
          child: const Text('Choose Android certificate'),
        ),
        if (fingerprint.isNotEmpty) ...[
          const SizedBox(height: 8),
          SelectableText('Client fingerprint: $fingerprint'),
        ],
        const SizedBox(height: 12),
        OutlinedButton(
          onPressed: busy
              ? null
              : () => run(() async {
                  final response = await widget.client.checkConnection();
                  if (mounted) {
                    setState(
                      () => status =
                          'MI accepted this certificate: ${response['status']}',
                    );
                  }
                }),
          child: const Text('Test secure connection'),
        ),
        if (busy) const LinearProgressIndicator(),
        if (status.isNotEmpty)
          Padding(
            padding: const EdgeInsets.only(top: 12),
            child: SelectableText(status),
          ),
      ],
    );
  }
}
