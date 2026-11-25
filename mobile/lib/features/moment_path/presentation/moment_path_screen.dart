import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../design_system/components/state_views.dart';
import '../../../design_system/tokens.dart';
import '../../shell/presentation/app_shell.dart';

enum MomentPathView { moment, path }

/// Which half of the combined experience is showing.
///
/// Held in a provider rather than in widget state so that the choice survives navigating to
/// another product area and back. The approved product structure requires switching between
/// Your Moment and Your Path without losing context, and the selection is part of that context.
///
/// Riverpod providers are kept alive unless explicitly marked auto-dispose, which is what makes
/// this work across tab switches.
class MomentPathViewSelection extends Notifier<MomentPathView> {
  @override
  MomentPathView build() => MomentPathView.path;

  void select(MomentPathView view) => state = view;
}

final momentPathViewProvider =
    NotifierProvider<MomentPathViewSelection, MomentPathView>(
  MomentPathViewSelection.new,
);

class MomentPathScreen extends ConsumerWidget {
  const MomentPathScreen({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final selected = ref.watch(momentPathViewProvider);

    return Scaffold(
      appBar: AppBar(
        title: const Text('Your Moment & Path'),
        actions: const [SettingsAction()],
        bottom: PreferredSize(
          preferredSize: const Size.fromHeight(Sizes.minTouchTarget + Spacing.md),
          child: Padding(
            padding: const EdgeInsets.fromLTRB(
              Spacing.md,
              0,
              Spacing.md,
              Spacing.md,
            ),
            child: SegmentedButton<MomentPathView>(
              segments: const [
                ButtonSegment(
                  value: MomentPathView.path,
                  icon: Icon(Icons.route_outlined),
                  label: Text('Your Path'),
                ),
                ButtonSegment(
                  value: MomentPathView.moment,
                  icon: Icon(Icons.camera_alt_outlined),
                  label: Text('Your Moment'),
                ),
              ],
              selected: {selected},
              onSelectionChanged: (selection) => ref
                  .read(momentPathViewProvider.notifier)
                  .select(selection.first),
            ),
          ),
        ),
      ),
      body: switch (selected) {
        MomentPathView.path => const EmptyView(
            icon: Icons.route_outlined,
            title: 'Your Path is not recording yet',
            body: 'Journey tracking arrives in Phase 3, and the map and journey history in '
                'Phase 4. Nothing is recorded until you explicitly turn tracking on.',
          ),
        MomentPathView.moment => const EmptyView(
            icon: Icons.camera_alt_outlined,
            title: 'No Moments captured yet',
            body: 'Capturing photos, videos and text at a real location arrives in Phase 5, '
                'using the in-app camera.',
          ),
      },
    );
  }
}
