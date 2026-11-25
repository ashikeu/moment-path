import 'package:flutter/material.dart';

import '../../../design_system/components/state_views.dart';
import '../../shell/presentation/app_shell.dart';

class MomentsScreen extends StatelessWidget {
  const MomentsScreen({super.key});

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      appBar: AppBar(
        title: const Text('Moments'),
        actions: const [SettingsAction()],
      ),
      body: const EmptyView(
        icon: Icons.dynamic_feed_outlined,
        title: 'The feed is empty',
        body: 'The unified Moments feed, its filters and the Image Viewer and Video Player arrive in Phase 10.',
      ),
    );
  }
}
