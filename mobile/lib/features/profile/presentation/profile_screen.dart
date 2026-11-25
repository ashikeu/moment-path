import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../design_system/components/state_views.dart';
import '../../../design_system/tokens.dart';
import '../../auth/state/auth_controller.dart';
import '../../shell/presentation/app_shell.dart';

class ProfileScreen extends ConsumerWidget {
  const ProfileScreen({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final auth = ref.watch(authControllerProvider);
    final profile = auth.profile;
    final theme = Theme.of(context);

    return Scaffold(
      appBar: AppBar(
        title: const Text('Profile'),
        actions: const [SettingsAction()],
      ),
      body: profile == null
          ? const EmptyView(
              icon: Icons.person_outline,
              title: 'Not signed in',
              body: 'Sign in with Google to see your profile.',
            )
          : ListView(
              padding: const EdgeInsets.all(Spacing.md),
              children: [
                Row(
                  children: [
                    CircleAvatar(
                      radius: Sizes.iconLg,
                      backgroundColor: theme.colorScheme.primaryContainer,
                      foregroundImage: profile.avatarUrl == null
                          ? null
                          : NetworkImage(profile.avatarUrl!),
                      child: Text(
                        _initials(profile.displayName),
                        style: theme.textTheme.titleLarge?.copyWith(
                          color: theme.colorScheme.onPrimaryContainer,
                        ),
                      ),
                    ),
                    const SizedBox(width: Spacing.md),
                    Expanded(
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: [
                          Text(
                            profile.displayName,
                            style: theme.textTheme.titleMedium,
                          ),
                          if (profile.email != null)
                            Text(
                              profile.email!,
                              style: theme.textTheme.bodySmall?.copyWith(
                                color: theme.colorScheme.onSurfaceVariant,
                              ),
                            ),
                        ],
                      ),
                    ),
                  ],
                ),
                const SizedBox(height: Spacing.lg),
                Card(
                  child: Column(
                    children: [
                      _StatTile(
                        icon: Icons.calendar_today_outlined,
                        label: 'Joined',
                        // Real data from the account record. No invented statistics: journey and
                        // moment counts appear when those features exist, in Phases 4 and 5.
                        value: _formatDate(profile.createdAt),
                      ),
                    ],
                  ),
                ),
                const SizedBox(height: Spacing.lg),
                OutlinedButton.icon(
                  onPressed: auth.isBusy
                      ? null
                      : () => _confirmSignOut(context, ref),
                  icon: const Icon(Icons.logout),
                  label: const Text('Sign out'),
                ),
              ],
            ),
    );
  }

  Future<void> _confirmSignOut(BuildContext context, WidgetRef ref) async {
    final confirmed = await showDialog<bool>(
      context: context,
      builder: (dialogContext) => AlertDialog(
        title: const Text('Sign out?'),
        content: const Text(
          'Your journeys and moments stay on this device until they have synced.',
        ),
        actions: [
          TextButton(
            onPressed: () => Navigator.of(dialogContext).pop(false),
            child: const Text('Cancel'),
          ),
          FilledButton(
            onPressed: () => Navigator.of(dialogContext).pop(true),
            child: const Text('Sign out'),
          ),
        ],
      ),
    );

    if (confirmed == true) {
      await ref.read(authControllerProvider.notifier).signOut();
    }
  }

  static String _initials(String displayName) {
    final parts = displayName.trim().split(RegExp(r'\s+'));

    if (parts.isEmpty || parts.first.isEmpty) {
      return '?';
    }

    if (parts.length == 1) {
      return parts.first.substring(0, 1).toUpperCase();
    }

    return (parts.first.substring(0, 1) + parts.last.substring(0, 1)).toUpperCase();
  }

  static String _formatDate(DateTime value) {
    final local = value.toLocal();

    return '${local.year}-${local.month.toString().padLeft(2, '0')}-'
        '${local.day.toString().padLeft(2, '0')}';
  }
}

class _StatTile extends StatelessWidget {
  const _StatTile({
    required this.icon,
    required this.label,
    required this.value,
  });

  final IconData icon;
  final String label;
  final String value;

  @override
  Widget build(BuildContext context) {
    return ListTile(
      leading: Icon(icon),
      title: Text(label),
      trailing: Text(value),
    );
  }
}
