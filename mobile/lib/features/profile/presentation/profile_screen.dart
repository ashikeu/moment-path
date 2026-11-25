import 'package:flutter/material.dart';

import '../../../design_system/components/state_views.dart';
import '../../shell/presentation/app_shell.dart';

class ProfileScreen extends StatelessWidget {
  const ProfileScreen({super.key});

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      appBar: AppBar(
        title: const Text('Profile'),
        actions: const [SettingsAction()],
      ),
      body: const EmptyView(
        icon: Icons.person_outline,
        title: 'Not signed in',
        body: 'Google Sign-In arrives in Phase 2. It is the only authentication method this product will have.',
      ),
    );
  }
}
