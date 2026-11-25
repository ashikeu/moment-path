import 'package:flutter/material.dart';

import '../tokens.dart';

/// The shared non-happy-path views.
///
/// The approved specification requires every important screen to handle loading, empty, error,
/// retry, offline, permission-denied and pending-synchronisation states. Centralising them here
/// is what makes that practical: a feature screen gets all seven by construction, and they look
/// and behave identically everywhere instead of being reinvented per screen.
class LoadingView extends StatelessWidget {
  const LoadingView({super.key, this.message});

  final String? message;

  @override
  Widget build(BuildContext context) {
    return Center(
      child: Column(
        mainAxisAlignment: MainAxisAlignment.center,
        children: [
          const CircularProgressIndicator(),
          if (message != null) ...[
            const SizedBox(height: Spacing.md),
            Text(message!, style: Theme.of(context).textTheme.bodyMedium),
          ],
        ],
      ),
    );
  }
}

/// Shared layout for every message-style state, so spacing and hierarchy never drift.
class _MessageView extends StatelessWidget {
  const _MessageView({
    required this.icon,
    required this.title,
    this.body,
    this.iconColor,
    this.primaryActionLabel,
    this.onPrimaryAction,
    this.secondaryActionLabel,
    this.onSecondaryAction,
  });

  final IconData icon;
  final String title;
  final String? body;
  final Color? iconColor;
  final String? primaryActionLabel;
  final VoidCallback? onPrimaryAction;
  final String? secondaryActionLabel;
  final VoidCallback? onSecondaryAction;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);

    return Center(
      child: SingleChildScrollView(
        padding: const EdgeInsets.all(Spacing.lg),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          children: [
            Icon(
              icon,
              size: Sizes.emptyStateIcon,
              color: iconColor ?? theme.colorScheme.onSurfaceVariant,
            ),
            const SizedBox(height: Spacing.md),
            Text(
              title,
              textAlign: TextAlign.center,
              style: theme.textTheme.titleMedium,
            ),
            if (body != null) ...[
              const SizedBox(height: Spacing.sm),
              Text(
                body!,
                textAlign: TextAlign.center,
                style: theme.textTheme.bodyMedium?.copyWith(
                  color: theme.colorScheme.onSurfaceVariant,
                ),
              ),
            ],
            if (onPrimaryAction != null && primaryActionLabel != null) ...[
              const SizedBox(height: Spacing.lg),
              FilledButton(
                onPressed: onPrimaryAction,
                child: Text(primaryActionLabel!),
              ),
            ],
            if (onSecondaryAction != null && secondaryActionLabel != null) ...[
              const SizedBox(height: Spacing.sm),
              TextButton(
                onPressed: onSecondaryAction,
                child: Text(secondaryActionLabel!),
              ),
            ],
          ],
        ),
      ),
    );
  }
}

class EmptyView extends StatelessWidget {
  const EmptyView({
    super.key,
    required this.title,
    this.body,
    this.icon = Icons.inbox_outlined,
    this.actionLabel,
    this.onAction,
  });

  final String title;
  final String? body;
  final IconData icon;
  final String? actionLabel;
  final VoidCallback? onAction;

  @override
  Widget build(BuildContext context) => _MessageView(
        icon: icon,
        title: title,
        body: body,
        primaryActionLabel: actionLabel,
        onPrimaryAction: onAction,
      );
}

class ErrorView extends StatelessWidget {
  const ErrorView({
    super.key,
    required this.title,
    this.body,
    this.traceId,
    this.onRetry,
  });

  final String title;
  final String? body;

  /// The server trace identifier, when one was returned. Shown so that a failure on a device
  /// can be matched to a server log entry instead of being guessed at.
  final String? traceId;

  final VoidCallback? onRetry;

  @override
  Widget build(BuildContext context) {
    final detail = [
      ?body,
      if (traceId != null) 'Trace: $traceId',
    ].join('\n');

    return _MessageView(
      icon: Icons.error_outline,
      iconColor: Theme.of(context).colorScheme.error,
      title: title,
      body: detail.isEmpty ? null : detail,
      primaryActionLabel: onRetry == null ? null : 'Try again',
      onPrimaryAction: onRetry,
    );
  }
}

class OfflineView extends StatelessWidget {
  const OfflineView({super.key, this.onRetry, this.pendingCount});

  final VoidCallback? onRetry;

  /// Number of items waiting in the outbox, when known. Shown because the honest message is
  /// "nothing is lost, it is queued", not merely "you are offline".
  final int? pendingCount;

  @override
  Widget build(BuildContext context) {
    final body = pendingCount != null && pendingCount! > 0
        ? 'Nothing has been lost. $pendingCount item(s) are queued and will sync when the '
            'connection returns.'
        : 'Nothing has been lost. Anything you capture is stored on this device and synced '
            'when the connection returns.';

    return _MessageView(
      icon: Icons.cloud_off_outlined,
      title: 'No connection',
      body: body,
      primaryActionLabel: onRetry == null ? null : 'Retry now',
      onPrimaryAction: onRetry,
    );
  }
}

class PermissionDeniedView extends StatelessWidget {
  const PermissionDeniedView({
    super.key,
    required this.title,
    required this.body,
    this.onOpenSettings,
    this.onRetry,
  });

  final String title;
  final String body;
  final VoidCallback? onOpenSettings;
  final VoidCallback? onRetry;

  @override
  Widget build(BuildContext context) => _MessageView(
        icon: Icons.lock_outline,
        title: title,
        body: body,
        primaryActionLabel: onOpenSettings == null ? null : 'Open settings',
        onPrimaryAction: onOpenSettings,
        secondaryActionLabel: onRetry == null ? null : 'Check again',
        onSecondaryAction: onRetry,
      );
}

/// A compact inline banner for pending or failed synchronisation, for use above content rather
/// than in place of it. Replacing a screen with a sync warning would hide data the user already
/// has locally.
class SyncStatusBanner extends StatelessWidget {
  const SyncStatusBanner({
    super.key,
    required this.pendingCount,
    required this.failedCount,
    this.onRetry,
  });

  final int pendingCount;
  final int failedCount;
  final VoidCallback? onRetry;

  @override
  Widget build(BuildContext context) {
    if (pendingCount == 0 && failedCount == 0) {
      return const SizedBox.shrink();
    }

    final theme = Theme.of(context);
    final isFailure = failedCount > 0;

    final message = isFailure
        ? '$failedCount item(s) could not be synced'
        : '$pendingCount item(s) waiting to sync';

    return Material(
      color: isFailure
          ? theme.colorScheme.errorContainer
          : theme.colorScheme.secondaryContainer,
      child: Padding(
        padding: const EdgeInsets.symmetric(
          horizontal: Spacing.md,
          vertical: Spacing.sm,
        ),
        child: Row(
          children: [
            Icon(
              isFailure ? Icons.sync_problem : Icons.sync,
              size: Sizes.iconSm,
              color: isFailure
                  ? theme.colorScheme.onErrorContainer
                  : theme.colorScheme.onSecondaryContainer,
            ),
            const SizedBox(width: Spacing.sm),
            Expanded(
              child: Text(
                message,
                style: theme.textTheme.bodySmall?.copyWith(
                  color: isFailure
                      ? theme.colorScheme.onErrorContainer
                      : theme.colorScheme.onSecondaryContainer,
                ),
              ),
            ),
            if (onRetry != null)
              TextButton(
                onPressed: onRetry,
                child: const Text('Retry'),
              ),
          ],
        ),
      ),
    );
  }
}
