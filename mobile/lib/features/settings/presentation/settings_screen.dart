import 'package:flutter/material.dart';
import 'package:go_router/go_router.dart';

import '../../../app/config/app_config.dart';
import '../../../app/router/routes.dart';
import '../../../design_system/tokens.dart';

class SettingsScreen extends StatelessWidget {
  const SettingsScreen({super.key});

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);

    return Scaffold(
      appBar: AppBar(title: const Text('Settings and privacy')),
      body: ListView(
        children: [
          _SectionHeader('Privacy'),
          const ListTile(
            leading: Icon(Icons.shield_outlined),
            title: Text('Moment privacy defaults'),
            subtitle: Text('Arrives with Moment capture in Phase 5'),
            enabled: false,
          ),
          ListTile(
            leading: const Icon(Icons.my_location_outlined),
            title: const Text('Journey recording'),
            subtitle: const Text(
              'Recording detail and permissions are on Your Path, where recording is started',
            ),
            trailing: const Icon(Icons.chevron_right),
            onTap: () => GoRouter.of(context).go(Routes.momentAndPath),
          ),
          const ListTile(
            leading: Icon(Icons.home_outlined),
            title: Text('Home area protection'),
            subtitle: Text('Arrives with the sensitive-location work in Phase 8'),
            enabled: false,
          ),
          const Divider(),
          _SectionHeader('Account'),
          ListTile(
            leading: const Icon(Icons.account_circle_outlined),
            title: const Text('Account'),
            subtitle: const Text('Signed in with Google, on your profile'),
            trailing: const Icon(Icons.chevron_right),
            onTap: () => GoRouter.of(context).go(Routes.profile),
          ),
          if (AppConfig.developerToolsEnabled) ...[
            const Divider(),
            _SectionHeader('Developer'),
            ListTile(
              leading: const Icon(Icons.dns_outlined),
              title: const Text('Server address'),
              subtitle: const Text('Point this build at a different API or ngrok tunnel'),
              trailing: const Icon(Icons.chevron_right),
              onTap: () => GoRouter.of(context).push(Routes.developerSettings),
            ),
            ListTile(
              leading: const Icon(Icons.monitor_heart_outlined),
              title: const Text('Diagnostics'),
              subtitle: const Text('Connectivity, recent API calls and sync queue'),
              trailing: const Icon(Icons.chevron_right),
              onTap: () => GoRouter.of(context).push(Routes.diagnostics),
            ),
            Padding(
              padding: const EdgeInsets.all(Spacing.md),
              child: Text(
                'Developer tools are enabled on this build. A public release must be built '
                'with --dart-define=MOMENTPATH_DEV_TOOLS=false.',
                style: theme.textTheme.bodySmall?.copyWith(
                  color: theme.colorScheme.onSurfaceVariant,
                ),
              ),
            ),
          ],
        ],
      ),
    );
  }
}

class _SectionHeader extends StatelessWidget {
  const _SectionHeader(this.title);

  final String title;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);

    return Padding(
      padding: const EdgeInsets.fromLTRB(
        Spacing.md,
        Spacing.lg,
        Spacing.md,
        Spacing.sm,
      ),
      child: Text(
        title.toUpperCase(),
        style: theme.textTheme.labelSmall?.copyWith(
          color: theme.colorScheme.primary,
          letterSpacing: 0.8,
        ),
      ),
    );
  }
}
