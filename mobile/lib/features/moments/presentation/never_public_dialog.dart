import 'package:flutter/material.dart';

/// Asks before marking a place never-public, when there is something to lose by it.
///
/// **Not the mirror of [confirmFirstPublish], and the asymmetry is the point.** Publishing a place
/// is asked about because it cannot be undone; marking one can be undone in a tap, so by itself it
/// needs no permission. What needs saying is the part that is *not* about the flag: marking makes
/// every Moment at this place private, which is a change to things the user already shared, and at
/// a place that has published it cannot take the published point back (D-73).
///
/// So this is shown only when one of those two is true, for the reason D-81 gave: a question asked
/// every time trains the user to dismiss the one that mattered. Withdrawing the mark asks nothing
/// at all, because it publishes nothing.
///
/// Returns whether the user agreed. A dismissal is a no.
Future<bool> confirmNeverPublic(
  BuildContext context, {
  required bool hasPublicMoments,
  required bool hasPublishedPoint,
}) async {
  final agreed = await showDialog<bool>(
    context: context,
    builder: (context) => AlertDialog(
      key: const Key('never-public'),
      title: const Text('Keep this place off Globe?'),

      // Two sentences at most, in the order the consequences land: what changes now, then what
      // cannot be changed at all. The second is omitted at a place that has never published,
      // because a warning about a point that does not exist is noise that teaches nothing.
      content: Text(
        [
          if (hasPublicMoments)
            'Every Moment you have captured here becomes private, including any that are on '
                'Globe now.',
          if (hasPublishedPoint)
            'Globe will stop showing this place, but the approximated point it was given cannot '
                'be taken back - it stays on record, and putting a Moment here on Globe again '
                'later would re-use it.',
          'You can turn this off whenever you like. Turning it off does not make anything '
              'public again.',
        ].join('\n\n'),
      ),
      actions: [
        TextButton(
          key: const Key('never-public-cancel'),
          onPressed: () => Navigator.of(context).pop(false),
          child: const Text('Leave it as it is'),
        ),
        FilledButton(
          key: const Key('never-public-confirm'),
          onPressed: () => Navigator.of(context).pop(true),
          child: const Text('Keep it off Globe'),
        ),
      ],
    ),
  );

  return agreed ?? false;
}
