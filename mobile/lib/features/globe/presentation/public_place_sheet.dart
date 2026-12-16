import 'package:flutter/material.dart';

import '../../../core/formatting/app_formats.dart';
import '../../../core/privacy/published_coordinate.dart';
import '../../../design_system/tokens.dart';
import '../domain/globe_models.dart';

/// What was captured at one public place.
///
/// **The sheet says what the map can only imply.** A circle drawn to scale tells a user the
/// position is uncertain; this is where the product says how uncertain, in words, every time
/// somebody looks at a place. A caption at the bottom of a settings page would be read once; this
/// is read at the moment it matters.
///
/// Three absences are as deliberate here as in the contract this is built from:
///
/// * **No author.** There is no public profile, and the surface deliberately gives no way to gather
///   one person's places together (D-74).
/// * **No photograph.** The files are safe to serve - their metadata was destroyed on ingest
///   (D-70) - but a public media surface needs a way to report what it shows, and there is none yet
///   (I-14). So the sheet says a photograph exists and offers no way to open it, which is a
///   deliberately unsatisfying state and is better than the alternative.
/// * **No report, block, hide or favourite** (G-02). Also missing, also deliberate, and the reason
///   this surface is not shippable rather than merely incomplete.
class PublicPlaceSheet extends StatelessWidget {
  const PublicPlaceSheet({super.key, required this.place});

  final PublicPlace place;

  /// How the approximation is described to the user.
  ///
  /// About a kilometre, said in the units a person thinks in rather than the 1,080 m the code works
  /// in. Rounding the figure *down* in the user's favour would understate it, so it is described as
  /// "up to about a kilometre" - the error is a maximum, not an average.
  static const String approximationNotice =
      'Public locations are approximate. This marker is up to '
      '${PublishedCoordinate.approximateBound} from where '
      'the Moment was captured, and every Moment at one place shares the same point.';

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final now = DateTime.now();

    return SafeArea(
      child: Padding(
        padding: const EdgeInsets.all(Spacing.md),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Text(
              place.count == 1
                  ? 'One public Moment'
                  : AppFormats.count(place.count, 'public Moment'),
              style: theme.textTheme.titleMedium,
            ),
            const SizedBox(height: Spacing.xs),
            Row(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Icon(
                  Icons.blur_circular_outlined,
                  size: Sizes.iconSm,
                  color: theme.colorScheme.onSurfaceVariant,
                ),
                const SizedBox(width: Spacing.sm),
                Expanded(
                  child: Text(
                    approximationNotice,
                    style: theme.textTheme.bodySmall?.copyWith(
                      color: theme.colorScheme.onSurfaceVariant,
                    ),
                  ),
                ),
              ],
            ),
            const SizedBox(height: Spacing.md),
            Flexible(
              child: ListView.separated(
                shrinkWrap: true,
                itemCount: place.moments.length,
                separatorBuilder: (context, index) => const Divider(height: Spacing.md),
                itemBuilder: (context, index) => _MomentRow(
                  moment: place.moments[index],
                  now: now,
                ),
              ),
            ),
          ],
        ),
      ),
    );
  }
}

class _MomentRow extends StatelessWidget {
  const _MomentRow({required this.moment, required this.now});

  final PublicMoment moment;
  final DateTime now;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final text = moment.text;

    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Text(
          '${AppFormats.date(moment.capturedAt)} at '
          '${AppFormats.timeOfDay(moment.capturedAt)}',
          style: theme.textTheme.labelMedium?.copyWith(
            color: theme.colorScheme.onSurfaceVariant,
          ),
        ),
        if (text != null) ...[
          const SizedBox(height: Spacing.xs),
          Text(text, style: theme.textTheme.bodyMedium),
        ],
        if (moment.hasMedia) ...[
          const SizedBox(height: Spacing.xs),
          Row(
            children: [
              Icon(
                moment.mediaKind == PublicMediaKind.video
                    ? Icons.videocam_outlined
                    : Icons.photo_outlined,
                size: Sizes.iconSm,
                color: theme.colorScheme.onSurfaceVariant,
              ),
              const SizedBox(width: Spacing.sm),
              Expanded(
                child: Text(
                  // Says it exists, offers no way to open it, and says why - because a blank space
                  // where a photograph should be invites a bug report, and this is not a bug.
                  '${moment.mediaKind!.label} was captured here. '
                  'Public photographs are not shown yet.',
                  style: theme.textTheme.bodySmall?.copyWith(
                    color: theme.colorScheme.onSurfaceVariant,
                  ),
                ),
              ),
            ],
          ),
        ],
      ],
    );
  }
}
