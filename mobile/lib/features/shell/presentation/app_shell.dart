import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../../data/local/providers.dart';
import '../../../design_system/components/state_views.dart';

/// The persistent frame around the five product areas.
///
/// Tapping the current destination again pops that branch back to its root, which is the
/// behaviour users expect from a bottom navigation bar and which matters more here than usual:
/// the branches are long-lived and will accumulate pushed routes.
class AppShell extends ConsumerWidget {
  const AppShell({super.key, required this.navigationShell});

  final StatefulNavigationShell navigationShell;

  static const List<_Destination> _destinations = [
    _Destination(
      label: 'Path',
      icon: Icons.route_outlined,
      selectedIcon: Icons.route,
    ),
    _Destination(
      label: 'Moments',
      icon: Icons.dynamic_feed_outlined,
      selectedIcon: Icons.dynamic_feed,
    ),
    _Destination(
      label: 'Globe',
      icon: Icons.public_outlined,
      selectedIcon: Icons.public,
    ),
    _Destination(
      label: 'Mates',
      icon: Icons.people_outline,
      selectedIcon: Icons.people,
    ),
    _Destination(
      label: 'Profile',
      icon: Icons.person_outline,
      selectedIcon: Icons.person,
    ),
  ];

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    // Sync state belongs in the frame rather than in each screen: pending work is a property of
    // the app, not of whichever tab happens to be open.
    final counts = ref.watch(outboxCountsProvider);

    return Scaffold(
      body: Column(
        children: [
          counts.maybeWhen(
            data: (value) => SyncStatusBanner(
              pendingCount: value.pending + value.inFlight,
              failedCount: value.terminal,
            ),
            orElse: () => const SizedBox.shrink(),
          ),
          Expanded(child: navigationShell),
        ],
      ),
      bottomNavigationBar: NavigationBar(
        selectedIndex: navigationShell.currentIndex,
        onDestinationSelected: (index) => navigationShell.goBranch(
          index,
          // Re-tapping the active destination returns that branch to its first route.
          initialLocation: index == navigationShell.currentIndex,
        ),
        destinations: [
          for (final destination in _destinations)
            NavigationDestination(
              icon: Icon(destination.icon),
              selectedIcon: Icon(destination.selectedIcon),
              label: destination.label,
            ),
        ],
      ),
    );
  }
}

class _Destination {
  const _Destination({
    required this.label,
    required this.icon,
    required this.selectedIcon,
  });

  final String label;
  final IconData icon;
  final IconData selectedIcon;
}

/// Shared app bar action that opens settings.
///
/// Settings is reachable from every product area, so the button lives in one place rather than
/// being rebuilt per screen.
class SettingsAction extends StatelessWidget {
  const SettingsAction({super.key});

  @override
  Widget build(BuildContext context) {
    return IconButton(
      icon: const Icon(Icons.settings_outlined),
      tooltip: 'Settings and privacy',
      onPressed: () => GoRouter.of(context).push('/settings'),
    );
  }
}
