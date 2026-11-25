import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../../app/config/app_config.dart';
import '../../../app/router/routes.dart';
import '../../../design_system/tokens.dart';
import '../state/auth_controller.dart';

/// The only way into the app.
///
/// Google Sign-In is the sole authentication method, so there is deliberately nothing else here:
/// no email field, no password field, no "create account", no "forgot password". First-time
/// sign-in creates the account server-side, so a separate registration step would be a screen
/// with nothing to do.
class SignInScreen extends ConsumerWidget {
  const SignInScreen({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final auth = ref.watch(authControllerProvider);
    final theme = Theme.of(context);

    return Scaffold(
      body: SafeArea(
        child: Center(
          child: SingleChildScrollView(
            padding: const EdgeInsets.all(Spacing.lg),
            child: ConstrainedBox(
              constraints: const BoxConstraints(maxWidth: 420),
              child: Column(
                mainAxisAlignment: MainAxisAlignment.center,
                children: [
                  Icon(
                    Icons.route,
                    size: Sizes.iconLg * 2,
                    color: theme.colorScheme.primary,
                  ),
                  const SizedBox(height: Spacing.lg),
                  Text(
                    'Moment Path',
                    style: theme.textTheme.headlineMedium,
                    textAlign: TextAlign.center,
                  ),
                  const SizedBox(height: Spacing.sm),
                  Text(
                    'Keep your journeys and the moments along them.',
                    style: theme.textTheme.bodyMedium?.copyWith(
                      color: theme.colorScheme.onSurfaceVariant,
                    ),
                    textAlign: TextAlign.center,
                  ),
                  const SizedBox(height: Spacing.xxl),
                  if (auth.failureMessage != null) ...[
                    _FailureNotice(message: auth.failureMessage!),
                    const SizedBox(height: Spacing.md),
                  ],
                  FilledButton.icon(
                    onPressed: auth.isBusy
                        ? null
                        : () =>
                            ref.read(authControllerProvider.notifier).signInWithGoogle(),
                    icon: auth.isBusy
                        ? const SizedBox(
                            width: Sizes.iconSm,
                            height: Sizes.iconSm,
                            child: CircularProgressIndicator(strokeWidth: 2),
                          )
                        : const Icon(Icons.login),
                    label: Text(auth.isBusy ? 'Signing in' : 'Continue with Google'),
                  ),
                  if (AppConfig.developerToolsEnabled) ...[
                    const SizedBox(height: Spacing.md),
                    TextButton.icon(
                      // Reachable before sign-in deliberately: if the API cannot be reached,
                      // sign-in is what fails, and this is the screen that diagnoses it.
                      onPressed: () => GoRouter.of(context).push(Routes.diagnostics),
                      icon: const Icon(Icons.monitor_heart_outlined, size: Sizes.iconSm),
                      label: const Text('Connection diagnostics'),
                    ),
                  ],
                  const SizedBox(height: Spacing.lg),
                  Text(
                    'Your location is never shared without your choice. Public moments show an '
                    'approximate area, never your exact position.',
                    style: theme.textTheme.bodySmall?.copyWith(
                      color: theme.colorScheme.onSurfaceVariant,
                    ),
                    textAlign: TextAlign.center,
                  ),
                ],
              ),
            ),
          ),
        ),
      ),
    );
  }
}

class _FailureNotice extends StatelessWidget {
  const _FailureNotice({required this.message});

  final String message;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);

    return Container(
      padding: const EdgeInsets.all(Spacing.md),
      decoration: BoxDecoration(
        color: theme.colorScheme.errorContainer,
        borderRadius: Radii.cardRadius,
      ),
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Icon(
            Icons.error_outline,
            size: Sizes.iconMd,
            color: theme.colorScheme.onErrorContainer,
          ),
          const SizedBox(width: Spacing.sm),
          Expanded(
            child: Text(
              message,
              style: theme.textTheme.bodySmall?.copyWith(
                color: theme.colorScheme.onErrorContainer,
              ),
            ),
          ),
        ],
      ),
    );
  }
}

/// Shown while stored tokens are being read, so a signed-in user never sees the sign-in screen
/// flash past on launch.
class AuthSplashScreen extends StatelessWidget {
  const AuthSplashScreen({super.key});

  @override
  Widget build(BuildContext context) {
    return const Scaffold(
      body: Center(child: CircularProgressIndicator()),
    );
  }
}
