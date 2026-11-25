import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../design_system/app_theme.dart';
import 'router/app_router.dart';

class MomentPathApp extends ConsumerWidget {
  const MomentPathApp({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final router = ref.watch(appRouterProvider);

    return MaterialApp.router(
      title: 'Moment Path',
      debugShowCheckedModeBanner: false,
      theme: AppTheme.light(),
      darkTheme: AppTheme.dark(),

      // Follows the device setting. Both themes are generated from one seed colour, so neither
      // is an afterthought.
      themeMode: ThemeMode.system,

      routerConfig: router,

      // Respects the user's font size choice but refuses the extremes, which would otherwise
      // break map controls and the bottom navigation bar.
      builder: (context, child) {
        final mediaQuery = MediaQuery.of(context);

        return MediaQuery(
          data: mediaQuery.copyWith(
            textScaler: mediaQuery.textScaler.clamp(
              minScaleFactor: 0.8,
              maxScaleFactor: 1.6,
            ),
          ),
          child: child ?? const SizedBox.shrink(),
        );
      },
    );
  }
}
