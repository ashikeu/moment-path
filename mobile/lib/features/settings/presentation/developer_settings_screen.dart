import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../app/config/app_config.dart';
import '../../../core/network/api_environment.dart';
import '../../../data/remote/diagnostics_api.dart';
import '../../../design_system/tokens.dart';

/// Lets the API base URL be changed on the device.
///
/// This screen exists because of a concrete constraint: the development API runs on localhost
/// behind a free ngrok tunnel whose URL changes on every restart, and the app under test is a
/// release APK on a physical phone. Without this, every tunnel restart would mean a rebuild and
/// a reinstall.
class DeveloperSettingsScreen extends ConsumerStatefulWidget {
  const DeveloperSettingsScreen({super.key});

  @override
  ConsumerState<DeveloperSettingsScreen> createState() =>
      _DeveloperSettingsScreenState();
}

class _DeveloperSettingsScreenState
    extends ConsumerState<DeveloperSettingsScreen> {
  late final TextEditingController _controller;
  String? _validationError;
  bool _saving = false;

  @override
  void initState() {
    super.initState();
    _controller = TextEditingController(
      text: ref.read(apiEnvironmentProvider).baseUrl,
    );
  }

  @override
  void dispose() {
    _controller.dispose();
    super.dispose();
  }

  Future<void> _save() async {
    final error = ApiEnvironment.validate(_controller.text);

    setState(() => _validationError = error);

    if (error != null) {
      return;
    }

    setState(() => _saving = true);

    try {
      await ref.read(apiEnvironmentProvider.notifier).setOverride(_controller.text);

      // The old address may have been cached in a resolved provider, so force the reachability
      // checks to run again against the new one.
      ref.invalidate(backendReachabilityProvider);
      ref.invalidate(pingProvider);

      if (mounted) {
        ScaffoldMessenger.of(context).showSnackBar(
          const SnackBar(content: Text('Server address saved.')),
        );
      }
    } finally {
      if (mounted) {
        setState(() => _saving = false);
      }
    }
  }

  Future<void> _reset() async {
    setState(() => _saving = true);

    try {
      await ref.read(apiEnvironmentProvider.notifier).clearOverride();

      ref.invalidate(backendReachabilityProvider);
      ref.invalidate(pingProvider);

      if (mounted) {
        _controller.text = ref.read(apiEnvironmentProvider).baseUrl;
        setState(() => _validationError = null);
      }
    } finally {
      if (mounted) {
        setState(() => _saving = false);
      }
    }
  }

  @override
  Widget build(BuildContext context) {
    final environment = ref.watch(apiEnvironmentProvider);
    final theme = Theme.of(context);

    return Scaffold(
      appBar: AppBar(title: const Text('Server address')),
      body: ListView(
        padding: const EdgeInsets.all(Spacing.md),
        children: [
          Card(
            child: Padding(
              padding: const EdgeInsets.all(Spacing.md),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Text('In use now', style: theme.textTheme.labelMedium),
                  const SizedBox(height: Spacing.xs),
                  Text(
                    environment.isConfigured
                        ? environment.baseUrl
                        : 'Not configured',
                    style: theme.textTheme.bodyLarge,
                  ),
                  const SizedBox(height: Spacing.sm),
                  Text(
                    switch (environment.source) {
                      ApiBaseUrlSource.runtimeOverride =>
                        'Source: saved on this device',
                      ApiBaseUrlSource.compileTime =>
                        'Source: built into this APK',
                    },
                    style: theme.textTheme.bodySmall?.copyWith(
                      color: theme.colorScheme.onSurfaceVariant,
                    ),
                  ),
                ],
              ),
            ),
          ),
          const SizedBox(height: Spacing.lg),
          TextField(
            controller: _controller,
            keyboardType: TextInputType.url,
            autocorrect: false,
            enableSuggestions: false,
            decoration: InputDecoration(
              labelText: 'API base address',
              hintText: 'https://example.ngrok-free.app',
              errorText: _validationError,
              helperText: 'No trailing slash needed. Paste the https URL ngrok prints.',
              helperMaxLines: 2,
            ),
            onChanged: (value) {
              if (_validationError != null) {
                setState(() => _validationError = ApiEnvironment.validate(value));
              }
            },
            onSubmitted: (_) => _save(),
          ),
          const SizedBox(height: Spacing.md),
          FilledButton.icon(
            onPressed: _saving ? null : _save,
            icon: const Icon(Icons.save_outlined),
            label: const Text('Save and use'),
          ),
          const SizedBox(height: Spacing.sm),
          OutlinedButton.icon(
            onPressed: _saving ? null : _reset,
            icon: const Icon(Icons.restart_alt),
            label: const Text('Reset to the built-in address'),
          ),
          const SizedBox(height: Spacing.lg),
          Text(
            'Built-in address: ${AppConfig.compileTimeApiBaseUrl}',
            style: theme.textTheme.bodySmall?.copyWith(
              color: theme.colorScheme.onSurfaceVariant,
            ),
          ),
        ],
      ),
    );
  }
}
