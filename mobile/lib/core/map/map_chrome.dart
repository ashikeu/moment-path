/// The parts every map in this app must have, kept in one place so no screen can omit one.
///
/// **Extracted when Globe became the second map** (Phase 8, part 5). Until then these lived
/// privately inside `JourneyMap`, which was right while there was one map. With two, the choice was
/// between copying them and sharing them, and the thing being copied would have been an *obligation*
/// rather than a convenience: the OpenStreetMap data licence requires visible attribution, and the
/// tile usage policy that makes attribution matter is the same policy that forbids caching (D-54,
/// I-31) - which is why an offline map must say so instead of drawing holes. A duplicated
/// obligation is one that gets updated in one copy.
///
/// Nothing here knows what is being drawn. That is deliberate: a journey and a public Moment have
/// nothing in common except the backdrop they are drawn on, and the backdrop is all this shares.
library;

import 'dart:async';

import 'package:flutter/material.dart';

import '../../design_system/tokens.dart';
import '../diagnostics/map_tile_error_log.dart';
import '../network/api_failure.dart';

/// Whether a failure means "no internet" rather than "something went wrong".
///
/// Branching on [ApiFailureKind] rather than on a connectivity package: the data on a map and the
/// tiles under it travel over the same network, so a read that failed for want of a network path is
/// the same answer a connectivity check would have given, without a dependency or a second source
/// of truth to disagree with.
///
/// Lives beside the map chrome because it is the predicate that chooses [MapUnavailableOffline]:
/// the decision "draw no map at all" and the reason for it belong together.
bool isOfflineFailure(Object? error) =>
    error is ApiFailure &&
    (error.kind == ApiFailureKind.network || error.kind == ApiFailureKind.timeout);

/// Tracks recent tile failures and decides when they are worth telling the user about.
///
/// **A plain object rather than widget state**, so the threshold can be tested without a network:
/// a widget test cannot make real tiles fail on demand, and a rule that is only exercised by chance
/// is a rule nobody has checked.
///
/// One failed tile is ordinary - a dropped packet while panning - and surfacing it would make a
/// working map feel broken. A run of them inside the window is a real problem.
class TileFailureTracker {
  TileFailureTracker({this.threshold = defaultThreshold, this.window = defaultWindow});

  static const int defaultThreshold = 4;

  static const Duration defaultWindow = Duration(seconds: 15);

  final int threshold;
  final Duration window;

  final List<DateTime> _failures = [];

  final StreamController<void> _reset = StreamController<void>.broadcast();

  MapTileErrorKind? _lastKind;

  /// Drives `TileLayer.reset`, so a retry re-requests tiles rather than redrawing the ones already
  /// marked as failed - without which a retry button appears to do nothing.
  Stream<void> get resetStream => _reset.stream;

  /// The most recent failure, which is the one named to the user.
  MapTileErrorKind? get lastKind => _lastKind;

  bool get isFailing => isRunSignificant(_failures, threshold: threshold, window: window);

  /// Records a failure and returns the kind, for the caller to log.
  MapTileErrorKind record({
    required Object error,
    int? statusCode,
    DateTime? now,
  }) {
    final at = now ?? DateTime.now();
    final kind = MapTileErrorKind.classify(statusCode: statusCode, error: error);

    _failures
      ..removeWhere((failure) => at.difference(failure) > window)
      ..add(at);

    _lastKind = kind;

    return kind;
  }

  void retry() {
    _failures.clear();
    _lastKind = null;
    _reset.add(null);
  }

  void dispose() => _reset.close();

  /// Whether a set of failure times amounts to a problem worth reporting.
  static bool isRunSignificant(
    Iterable<DateTime> failures, {
    int threshold = defaultThreshold,
    Duration window = defaultWindow,
    DateTime? now,
  }) {
    final cutoff = (now ?? DateTime.now()).subtract(window);

    return failures.where((at) => at.isAfter(cutoff)).length >= threshold;
  }

  /// Pulls an HTTP status out of a tile exception when the provider wrapped one.
  ///
  /// Read from the text rather than from a typed field because providers surface status codes
  /// inside their own exception types, and those differ between tile providers. The status is the
  /// signal that separates a rate limit from a dead socket, so it is worth recovering even this
  /// way - and when it cannot be recovered, classification falls back to the exception itself.
  static int? statusFrom(Object error) {
    final match = RegExp(r'\b([45]\d\d)\b').firstMatch(error.toString());

    return match == null ? null : int.tryParse(match.group(1)!);
  }
}

/// The tile provider's credit, shown on every map.
///
/// Required by the OpenStreetMap data licence, and placed here rather than on each screen so it
/// cannot be forgotten on one of them.
class MapAttributionBadge extends StatelessWidget {
  const MapAttributionBadge({super.key, required this.text});

  final String text;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);

    return Align(
      alignment: Alignment.bottomRight,
      child: Padding(
        padding: const EdgeInsets.all(Spacing.xs),
        child: DecoratedBox(
          decoration: BoxDecoration(
            color: theme.colorScheme.surface.withValues(alpha: 0.8),
            borderRadius: const BorderRadius.all(Radius.circular(Radii.sm)),
          ),
          child: Padding(
            padding: const EdgeInsets.symmetric(
              horizontal: Spacing.sm,
              vertical: Spacing.xs,
            ),
            child: Text(text, style: theme.textTheme.labelSmall),
          ),
        ),
      ),
    );
  }
}

/// Shown over the map when tiles keep failing while the app is online.
///
/// Over the map rather than instead of it, because what is drawn on top is still correct and useful
/// when only the backdrop is missing. Replacing the whole map would throw away the information the
/// user came for in order to report a problem with the scenery.
///
/// It names the failure in the user's terms, shows the code so a report can be matched to a cause,
/// and offers a retry only when retrying could plausibly work - a 404 or a 403 will not fix itself,
/// and a button that cannot work teaches people to distrust buttons.
class MapTileFailureBanner extends StatelessWidget {
  const MapTileFailureBanner({
    super.key,
    required this.kind,
    required this.onRetry,
    required this.reassurance,
  });

  final MapTileErrorKind kind;
  final VoidCallback onRetry;

  /// What is *not* affected, in the caller's own terms.
  ///
  /// Passed in rather than written here because it is the only part of this banner that depends on
  /// what the map is showing: a journey screen can promise the journey is safe, and a public map
  /// cannot promise anything about somebody else's data.
  final String reassurance;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);

    return Align(
      alignment: Alignment.topCenter,
      child: Padding(
        padding: const EdgeInsets.all(Spacing.sm),
        child: Material(
          color: theme.colorScheme.errorContainer,
          borderRadius: Radii.cardRadius,
          child: Padding(
            padding: const EdgeInsets.all(Spacing.sm),
            child: Row(
              mainAxisSize: MainAxisSize.min,
              children: [
                Icon(
                  Icons.map_outlined,
                  size: Sizes.iconSm,
                  color: theme.colorScheme.onErrorContainer,
                ),
                const SizedBox(width: Spacing.sm),
                Flexible(
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      Text(
                        kind.userMessage,
                        style: theme.textTheme.bodySmall?.copyWith(
                          color: theme.colorScheme.onErrorContainer,
                          fontWeight: FontWeight.w600,
                        ),
                      ),
                      Text(
                        '$reassurance Code: ${kind.code}',
                        style: theme.textTheme.labelSmall?.copyWith(
                          color: theme.colorScheme.onErrorContainer,
                        ),
                      ),
                    ],
                  ),
                ),
                if (kind.isWorthRetrying)
                  TextButton(
                    onPressed: onRetry,
                    child: const Text('Retry'),
                  ),
              ],
            ),
          ),
        ),
      ),
    );
  }
}

/// Shown in place of the map when there is no connection.
///
/// It says the map needs the internet and then says what is unaffected, because those are two
/// different facts and a user who sees a missing map will assume the worse one. Nothing drawn on a
/// map in this app depends on a tile ever loading.
class MapUnavailableOffline extends StatelessWidget {
  const MapUnavailableOffline({super.key, required this.reassurance});

  final String reassurance;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);

    return ColoredBox(
      color: theme.colorScheme.surfaceContainerHighest,
      child: Center(
        child: Padding(
          padding: const EdgeInsets.all(Spacing.lg),
          child: Column(
            mainAxisAlignment: MainAxisAlignment.center,
            children: [
              Icon(
                Icons.wifi_off_outlined,
                size: Sizes.emptyStateIcon,
                color: theme.colorScheme.onSurfaceVariant,
              ),
              const SizedBox(height: Spacing.md),
              Text(
                'The map needs an internet connection',
                style: theme.textTheme.titleSmall,
                textAlign: TextAlign.center,
              ),
              const SizedBox(height: Spacing.sm),
              Text(
                'Map tiles are not stored on this device, so there is nothing to draw while you '
                'are offline. $reassurance',
                style: theme.textTheme.bodySmall?.copyWith(
                  color: theme.colorScheme.onSurfaceVariant,
                ),
                textAlign: TextAlign.center,
              ),
            ],
          ),
        ),
      ),
    );
  }
}
