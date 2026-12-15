import 'package:flutter/material.dart';

import '../../../design_system/tokens.dart';
import '../domain/globe_filter.dart';

/// The two chips that say what Globe is being asked for, and let it be changed (G-01).
///
/// **Drawn over the map rather than above it**, for the reason the status strip is: the map is the
/// screen, and every state is drawn on top of it because panning is the way out of most of them. A
/// bar that pushed the map down would take 56 logical pixels of world away permanently to show two
/// words that are usually "Any time" and "Anything".
///
/// **It always says what the filter is, including when there isn't one.** That is what lets the
/// filter live in a provider that outlives the screen: the rule is not that state must not outlive
/// its screen but that state the user cannot see must not, and this is the seeing.
class GlobeFilterBar extends StatelessWidget {
  const GlobeFilterBar({
    super.key,
    required this.filter,
    required this.onWindow,
    required this.onMedia,
    required this.onClear,
  });

  final GlobeFilter filter;
  final ValueChanged<GlobeWindow> onWindow;
  final ValueChanged<GlobeMediaChoice> onMedia;
  final VoidCallback onClear;

  @override
  Widget build(BuildContext context) {
    return Padding(
      padding: const EdgeInsets.all(Spacing.sm),
      child: Row(
        children: [
          Flexible(
            child: _FilterChip<GlobeWindow>(
              // The semantics name the dimension, because "Past week" on its own does not say what
              // it is a week of, and a screen reader hears the chips one at a time.
              semanticsLabel: 'When: ${filter.window.label}',
              label: filter.window.label,
              icon: Icons.schedule,
              selected: filter.window != GlobeWindow.anyTime,
              value: filter.window,
              options: [
                for (final window in GlobeWindow.values) (window, window.label),
              ],
              onSelected: onWindow,
            ),
          ),
          const SizedBox(width: Spacing.xs),
          Flexible(
            child: _FilterChip<GlobeMediaChoice>(
              semanticsLabel: 'What: ${filter.media.label}',
              label: filter.media.label,
              icon: Icons.photo_library_outlined,
              selected: filter.media != GlobeMediaChoice.any,
              value: filter.media,
              options: [
                for (final media in GlobeMediaChoice.values) (media, media.label),
              ],
              onSelected: onMedia,
            ),
          ),

          // Present only when there is something to clear. A permanent clear button on an
          // unfiltered map is a control that does nothing, which is worse than no control.
          if (!filter.isUnfiltered) ...[
            const SizedBox(width: Spacing.xs),
            Tooltip(
              message: 'Clear filters',
              child: IconButton.filledTonal(
                onPressed: onClear,
                icon: const Icon(Icons.filter_alt_off_outlined),
                iconSize: 18,
                visualDensity: VisualDensity.compact,
              ),
            ),
          ],
        ],
      ),
    );
  }
}

/// One chip: the current choice, and a menu of the others.
///
/// A menu rather than a row of chips per option, because five windows and five media choices is ten
/// chips - more than the width of a phone, and a scrolling filter bar over a map is a thing that
/// steals pans.
class _FilterChip<T> extends StatelessWidget {
  const _FilterChip({
    required this.semanticsLabel,
    required this.label,
    required this.icon,
    required this.selected,
    required this.value,
    required this.options,
    required this.onSelected,
  });

  final String semanticsLabel;
  final String label;
  final IconData icon;

  /// Whether this chip is asking for something other than everything.
  final bool selected;

  final T value;
  final List<(T, String)> options;
  final ValueChanged<T> onSelected;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);

    return PopupMenuButton<T>(
      initialValue: value,
      tooltip: semanticsLabel,
      onSelected: onSelected,
      itemBuilder: (context) => [
        for (final (option, text) in options)
          PopupMenuItem<T>(value: option, child: Text(text)),
      ],
      // `excludeSemantics`, so the chip is one node saying "When: Past week" rather than three
      // saying "Past week" beside two unnamed icons. The label repeats the visible text, so nothing
      // is hidden from a screen reader by excluding it - it is named once instead of twice.
      child: Semantics(
        label: semanticsLabel,
        button: true,
        excludeSemantics: true,
        child: Material(
          // Tinted when it is filtering and plain when it is not, so "something is being left out
          // of this map" is legible without reading either word.
          color: selected
              ? theme.colorScheme.secondaryContainer
              : theme.colorScheme.surface.withValues(alpha: 0.92),
          borderRadius: Radii.cardRadius,
          child: Padding(
            padding: const EdgeInsets.symmetric(
              horizontal: Spacing.sm,
              vertical: Spacing.xs,
            ),
            child: Row(
              mainAxisSize: MainAxisSize.min,
              children: [
                Icon(
                  icon,
                  size: 16,
                  color: selected
                      ? theme.colorScheme.onSecondaryContainer
                      : theme.colorScheme.onSurfaceVariant,
                ),
                const SizedBox(width: Spacing.xs),
                Flexible(
                  child: Text(
                    label,
                    overflow: TextOverflow.ellipsis,
                    style: theme.textTheme.labelLarge?.copyWith(
                      color: selected
                          ? theme.colorScheme.onSecondaryContainer
                          : theme.colorScheme.onSurface,
                    ),
                  ),
                ),
                Icon(
                  Icons.arrow_drop_down,
                  size: 18,
                  color: theme.colorScheme.onSurfaceVariant,
                ),
              ],
            ),
          ),
        ),
      ),
    );
  }
}
