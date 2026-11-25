import 'package:flutter/material.dart';

import '../../../design_system/components/state_views.dart';
import '../../shell/presentation/app_shell.dart';

class EarthMateScreen extends StatelessWidget {
  const EarthMateScreen({super.key});

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      appBar: AppBar(
        title: const Text('Earth Mate'),
        actions: const [SettingsAction()],
      ),
      body: const EmptyView(
        icon: Icons.people_outline,
        title: 'No Earth Mates yet',
        body: 'The relationship system, with requests and controlled access, arrives in Phase 9.',
      ),
    );
  }
}
