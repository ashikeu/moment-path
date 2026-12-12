import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../features/auth/presentation/sign_in_screen.dart';
import '../../features/auth/state/auth_controller.dart';
import '../../features/diagnostics/presentation/diagnostics_screen.dart';
import '../../features/earth_mate/presentation/earth_mate_screen.dart';
import '../../features/globe/presentation/globe_screen.dart';
import '../../features/moment_path/presentation/moment_path_screen.dart';
import '../../features/moments/presentation/moment_capture_screen.dart';
import '../../features/moments/presentation/moment_viewer_screen.dart';
import '../../features/moments/presentation/moments_screen.dart';
import '../../features/profile/presentation/profile_screen.dart';
import '../../features/settings/presentation/developer_settings_screen.dart';
import '../../features/settings/presentation/settings_screen.dart';
import '../../features/shell/presentation/app_shell.dart';
import '../../features/tracking/presentation/journey_detail_screen.dart';
import '../../features/tracking/presentation/journey_history_screen.dart';
import 'routes.dart';

/// The application router.
///
/// `StatefulShellRoute.indexedStack` gives every product area its own navigator and its own
/// preserved widget tree. That is the mechanism behind two approved requirements: switching
/// between Your Moment and Your Path without losing context, and the Moments feed surviving a
/// trip into the Image Viewer or Video Player.
///
/// The rule that follows from it: a screen opened *from* a product area is pushed as a child
/// route of that area's branch, never as a top-level route. A top-level push would cover the
/// shell and dispose the branch's state.
final appRouterProvider = Provider<GoRouter>((ref) {
  // Bridges auth state into something GoRouter can listen to. The router itself is not rebuilt
  // when auth changes, because recreating it would throw away every branch's navigation state.
  final authChanged = ValueNotifier<int>(0);

  ref.listen<AuthState>(authControllerProvider, (previous, next) {
    if (previous?.status != next.status) {
      authChanged.value++;
    }
  });

  ref.onDispose(authChanged.dispose);

  return GoRouter(
    initialLocation: Routes.momentAndPath,
    refreshListenable: authChanged,

    /// Keeps unauthenticated users out of the product areas, and signed-in users off the
    /// sign-in screen, without each screen having to check for itself.
    redirect: (context, state) {
      final status = ref.read(authControllerProvider).status;
      final location = state.matchedLocation;

      if (status == AuthStatus.initializing) {
        return location == Routes.splash ? null : Routes.splash;
      }

      if (status == AuthStatus.signedOut) {
        // The developer tools stay reachable while signed out on purpose. If the API is
        // unreachable, sign-in is exactly what fails, and gating the one screen that can fix
        // the server address behind a successful sign-in would be a deadlock.
        const allowedWhileSignedOut = {
          Routes.signIn,
          Routes.developerSettings,
          Routes.diagnostics,
        };

        return allowedWhileSignedOut.contains(location) ? null : Routes.signIn;
      }

      // Signed in: the splash and sign-in screens have nothing left to do.
      if (location == Routes.signIn || location == Routes.splash) {
        return Routes.momentAndPath;
      }

      return null;
    },

    // Flutter restores this after process death, so the user returns to where they were rather
    // than to the first tab.
    restorationScopeId: 'moment_path_router',

    routes: [
      GoRoute(
        path: Routes.splash,
        builder: (context, state) => const AuthSplashScreen(),
      ),
      GoRoute(
        path: Routes.signIn,
        builder: (context, state) => const SignInScreen(),
      ),
      StatefulShellRoute.indexedStack(
        // Required by go_router whenever any branch declares one: the shell owns the scope the
        // branches restore into.
        restorationScopeId: 'shell',
        builder: (context, state, navigationShell) =>
            AppShell(navigationShell: navigationShell),
        branches: [
          StatefulShellBranch(
            restorationScopeId: 'branch_moment_path',
            routes: [
              GoRoute(
                path: Routes.momentAndPath,
                builder: (context, state) => const MomentPathScreen(),
                routes: [
                  GoRoute(
                    path: Routes.journeyHistory,
                    builder: (context, state) => const JourneyHistoryScreen(),
                    routes: [
                      GoRoute(
                        path: Routes.journeyDetail,
                        builder: (context, state) => JourneyDetailScreen(
                          // Decoded by go_router, so a device identifier with characters
                          // needing escaping survives the round trip.
                          clientJourneyId:
                              state.pathParameters['clientJourneyId'] ?? '',
                        ),
                      ),
                    ],
                  ),
                ],
              ),

              // Capture, inside this branch: a photograph taken while a journey is recording
              // must not reset the recording screen underneath it.
              GoRoute(
                path: Routes.momentCapture,
                builder: (context, state) => const MomentCaptureScreen(),
              ),

              // One Moment, in the same branch: opening a Moment while a journey is recording
              // must not reset the recording screen underneath it either.
              GoRoute(
                path: Routes.momentDetail,
                builder: (context, state) => MomentViewerScreen(
                  clientMomentId:
                      state.pathParameters['clientMomentId'] ?? '',
                ),
              ),
            ],
          ),
          StatefulShellBranch(
            restorationScopeId: 'branch_moments',
            routes: [
              GoRoute(
                path: Routes.moments,
                builder: (context, state) => const MomentsScreen(),
                // Phase 10 adds the Image Viewer and Video Player here, as children, so the
                // feed below them stays alive. See Routes.momentImageViewer.
                routes: const [],
              ),
            ],
          ),
          StatefulShellBranch(
            restorationScopeId: 'branch_globe',
            routes: [
              GoRoute(
                path: Routes.globe,
                builder: (context, state) => const GlobeScreen(),
              ),
            ],
          ),
          StatefulShellBranch(
            restorationScopeId: 'branch_earth_mate',
            routes: [
              GoRoute(
                path: Routes.earthMate,
                builder: (context, state) => const EarthMateScreen(),
              ),
            ],
          ),
          StatefulShellBranch(
            restorationScopeId: 'branch_profile',
            routes: [
              GoRoute(
                path: Routes.profile,
                builder: (context, state) => const ProfileScreen(),
              ),
            ],
          ),
        ],
      ),

      // Settings and diagnostics sit above the shell deliberately: they are not product areas,
      // and they should cover the navigation bar rather than appear as a sixth tab.
      GoRoute(
        path: Routes.settings,
        builder: (context, state) => const SettingsScreen(),
        routes: [
          GoRoute(
            path: 'developer',
            builder: (context, state) => const DeveloperSettingsScreen(),
          ),
          GoRoute(
            path: 'diagnostics',
            builder: (context, state) => const DiagnosticsScreen(),
          ),
        ],
      ),
    ],

    errorBuilder: (context, state) => Scaffold(
      appBar: AppBar(title: const Text('Not found')),
      body: Center(
        child: Padding(
          padding: const EdgeInsets.all(24),
          child: Text(
            'No screen matches ${state.uri.path}',
            textAlign: TextAlign.center,
          ),
        ),
      ),
    ),
  );
});
