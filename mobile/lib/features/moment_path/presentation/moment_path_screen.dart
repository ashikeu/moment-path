import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../../app/router/routes.dart';
import '../../../design_system/tokens.dart';
import '../../moments/presentation/moment_panel.dart';
import '../../shell/presentation/app_shell.dart';
import '../../tracking/presentation/path_panel.dart';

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
        MomentPathView.path => const PathPanel(),
        MomentPathView.moment => MomentPanel(
            onCapture: () => context.push(Routes.momentCapturePath),
            onOpen: (clientMomentId) =>
                context.push(Routes.momentDetailPath(clientMomentId)),
          ),
      },
    );
  }
}
