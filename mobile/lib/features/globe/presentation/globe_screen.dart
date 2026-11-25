import 'package:flutter/material.dart';

import '../../../design_system/components/state_views.dart';
import '../../shell/presentation/app_shell.dart';

class GlobeScreen extends StatelessWidget {
  const GlobeScreen({super.key});

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      appBar: AppBar(
        title: const Text('Globe'),
        actions: const [SettingsAction()],
      ),
      body: const EmptyView(
        icon: Icons.public_outlined,
        title: 'Nothing to discover yet',
        body: 'Worldwide discovery of public Moments arrives in Phase 8. Public locations are always approximated, never exact.',
      ),
    );
  }
}
