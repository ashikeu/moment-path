import 'package:flutter/material.dart';

import '../../../core/privacy/published_coordinate.dart';

/// Asks before the first public Moment at a place, on whichever screen is publishing it.
///
/// **One copy of this question, because there are two controls that ask it.** The visibility
/// selector exists on the capture screen and on the viewer, and this is the single most
/// consequential sentence in the product: it describes a disclosure about a location that cannot be
/// taken back (D-72, D-73). Part 10 shipped a note on the capture screen that had been true when it
/// was written and false for a week, so the lesson is recent and specific - privacy copy kept in two
/// places is privacy copy that will eventually disagree with itself, and the half that goes stale
/// will be the half nobody is looking at.
///
/// Returns whether the user agreed. A dismissal - the barrier, the back gesture - is a no, which is
/// why the null case collapses into false rather than being treated as a separate answer.
Future<bool> confirmFirstPublish(BuildContext context) async {
  final agreed = await showDialog<bool>(
    context: context,
    builder: (context) => AlertDialog(
      key: const Key('first-publish'),
      title: const Text('Put this place on Globe?'),

      // The two permanent things, then the one that is not, in that order. The last line carries as
      // much weight as the first: a warning that reads as "this is forever" when the *Moment* is
      // not forever would stop someone doing a thing they are expressly allowed to undo (I-34).
      content: const Text(
        'Globe will show this place to everybody, as an approximated point up to '
        '${PublishedCoordinate.approximateBound} from where you really were - never '
        'your exact position.\n\n'
        'That point is created once and never moves or goes away, even if you make '
        'this Moment private again or delete it. Other Moments you capture here will '
        'share the same point.\n\n'
        'Who can see this Moment is still yours to change at any time.',
      ),
      actions: [
        TextButton(
          key: const Key('first-publish-cancel'),
          onPressed: () => Navigator.of(context).pop(false),
          child: const Text('Keep it private'),
        ),
        FilledButton(
          key: const Key('first-publish-confirm'),
          onPressed: () => Navigator.of(context).pop(true),
          child: const Text('Put it on Globe'),
        ),
      ],
    ),
  );

  return agreed ?? false;
}
