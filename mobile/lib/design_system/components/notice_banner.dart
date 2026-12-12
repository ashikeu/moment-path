import 'package:flutter/material.dart';

import '../tokens.dart';

/// How a notice reads: a fact, a reassurance, a caution, or a failure.
///
/// Four tones rather than "error or not", because this product spends a lot of its screen space
/// explaining rules that are neither errors nor good news - an upload that will cost an ad, a
/// Moment that can no longer be rewritten. Painting those as errors would make the app feel
/// broken, and painting them as ordinary text would bury them.
enum NoticeTone { neutral, good, warning, error }

/// A short explanation, with an icon and a tone.
///
/// Lives in the design system because it is used by both the capture screen and the viewer, and
/// a second copy is how two screens come to explain the same rule in two different shapes. The
/// colours come from the scheme rather than from constants, so both themes are covered by
/// construction.
class NoticeBanner extends StatelessWidget {
  const NoticeBanner({
    super.key,
    required this.icon,
    required this.tone,
    required this.title,
    this.body,
    this.titleStyle,
    this.trailing,
  });

  final IconData icon;
  final NoticeTone tone;
  final String title;

  /// The detail. Usually what the user can do about it, rather than a restatement.
  final String? body;

  final TextStyle? titleStyle;

  /// An action belonging to this notice, such as retaking a location fix.
  final Widget? trailing;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final scheme = theme.colorScheme;

    final (background, foreground) = switch (tone) {
      NoticeTone.neutral => (scheme.surfaceContainerHighest, scheme.onSurface),
      NoticeTone.good => (scheme.secondaryContainer, scheme.onSecondaryContainer),
      NoticeTone.warning => (scheme.tertiaryContainer, scheme.onTertiaryContainer),
      NoticeTone.error => (scheme.errorContainer, scheme.onErrorContainer),
    };

    return Container(
      padding: const EdgeInsets.all(Spacing.md),
      decoration: BoxDecoration(color: background, borderRadius: Radii.cardRadius),
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Icon(icon, color: foreground, size: Sizes.iconMd),
          const SizedBox(width: Spacing.sm),
          Expanded(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Text(
                  title,
                  style: (titleStyle ?? theme.textTheme.titleSmall)
                      ?.copyWith(color: foreground),
                ),
                if (body != null) ...[
                  const SizedBox(height: Spacing.xs),
                  Text(
                    body!,
                    style: theme.textTheme.bodySmall?.copyWith(color: foreground),
                  ),
                ],
                if (trailing != null) ...[
                  const SizedBox(height: Spacing.sm),
                  trailing!,
                ],
              ],
            ),
          ),
        ],
      ),
    );
  }
}
