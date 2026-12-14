import 'package:flutter/material.dart';

import '../../../core/formatting/app_formats.dart';
import '../../../design_system/tokens.dart';
import '../domain/moment_place.dart';
import 'moment_panel.dart';

/// What is at one of your own places.
///
/// Opened by tapping a pin that holds more than one Moment. A pin holding exactly one opens that
/// Moment directly, because a sheet listing a single row is a tap that asks for another tap.
///
/// **Compare `PublicPlaceSheet`, which this is the private counterpart of.** That one has to spend
/// its first paragraph explaining that the coordinate is approximate and that nothing there can be
/// opened. This one states the fix and its accuracy as plain fact, opens anything, and the only
/// privacy sentence it carries is about what *other people* can see of this place - the one
/// direction in which a user of their own map is actually missing information.
class CapturedPlaceSheet extends StatelessWidget {
  const CapturedPlaceSheet({
    super.key,
    required this.place,
    this.onOpen,
  });

  final CapturedPlace place;

  final void Function(String clientMomentId)? onOpen;

  /// What to say about Globe, or nothing.
  ///
  /// **Four cases, and three of them say something different.** A place that has never published
  /// says nothing at all - most places, and a notice on every one of them would be noise that
  /// teaches nobody anything. A public place whose point has not reached this device says *that*
  /// an approximation is published. A place whose point is known says where, and how far: the
  /// actual offset for this place, not "up to a kilometre", because the actual figure is the one
  /// only its owner can ever be told.
  ///
  /// And a place that is **private now but has published before** says so in those words, because
  /// a place never un-publishes (D-73) and a user who made something private is entitled to know
  /// the point did not go with it.
  static String? _globeNotice(CapturedPlace place) {
    final point = place.publicPoint;

    if (point == null) {
      return place.isPublic ? CapturedPlace.whatGlobeShows : null;
    }

    final offset = place.publishedOffsetMeters;
    final distance = offset == null ? null : AppFormats.distance(offset);

    if (!place.isPublic) {
      return 'Nothing here is public now, but this place was published once and '
          'Globe still shows it${distance == null ? '' : ' $distance away'}. '
          'A published point never moves and never goes away.';
    }

    return '${CapturedPlace.whereGlobeShows}'
        '${distance == null ? '' : ' It is $distance from where you really were.'}';
  }

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);

    return SafeArea(
      child: Padding(
        padding: const EdgeInsets.all(Spacing.md),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Text(
              '${place.count} Moments at one place',
              style: theme.textTheme.titleMedium,
            ),
            const SizedBox(height: Spacing.xs),

            // The fix itself. Shown because this is the user's own data and because the figure is
            // the answer to "is this pin where I think it is?" - a question the map alone cannot
            // settle at a zoom where a pin covers fifty metres.
            Text(
              'Located to within ${AppFormats.distance(place.accuracyMeters)}.',
              style: theme.textTheme.bodySmall,
            ),

            if (_globeNotice(place) case final notice?) ...[
              const SizedBox(height: Spacing.sm),
              Row(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Icon(
                    Icons.public_outlined,
                    size: Sizes.iconSm,
                    color: theme.colorScheme.primary,
                  ),
                  const SizedBox(width: Spacing.sm),
                  Expanded(
                    child: Text(
                      notice,
                      style: theme.textTheme.bodySmall?.copyWith(
                        color: theme.colorScheme.primary,
                      ),
                    ),
                  ),
                ],
              ),
            ],

            const SizedBox(height: Spacing.md),
            Flexible(
              child: ListView.separated(
                shrinkWrap: true,
                itemCount: place.count,
                separatorBuilder: (context, index) =>
                    const SizedBox(height: Spacing.sm),
                itemBuilder: (context, index) => MomentTile(
                  moment: place.moments[index],
                  onOpen: onOpen,
                ),
              ),
            ),
          ],
        ),
      ),
    );
  }
}
