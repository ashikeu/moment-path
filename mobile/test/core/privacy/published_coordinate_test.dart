import 'package:flutter_test/flutter_test.dart';
import 'package:moment_path/core/privacy/published_coordinate.dart';

/// Tests for the published coordinate's shape.
///
/// **These are tripwires, not logic.** There is nothing to compute here: the file holds two copies
/// of server constants and one phrase that describes one of them. What can go wrong is the copies
/// drifting from what the server does, or the phrase drifting from the number - and the second is
/// not hypothetical. Part 10 shipped a sentence that was true when written and false for a week,
/// and parts 10 and 11 each found another thing the product said about itself that had quietly
/// stopped being so.
void main() {
  group('the words five screens use to say the bound', () {
    test('still describe the number they stand for', () {
      // The phrase is "about a kilometre". If the server's MaxPublishedErrorMeters moves far
      // enough that those words stop being honest, this fails rather than the screens quietly
      // lying - which is the whole reason the phrase lives next to the constant.
      expect(
        PublishedCoordinate.maxErrorMeters,
        inInclusiveRange(750, 1500),
        reason:
            'PublishedCoordinate.approximateBound says "${PublishedCoordinate.approximateBound}", '
            'and that is what the first-publish dialog, the viewer disclosure, the public place '
            'sheet, Globe\'s empty state and CapturedPlace.whatGlobeShows all tell the user. '
            'Outside this range the words need rewriting, not the bound re-rounding.',
      );
    });

    test('are the ones the screens actually interpolate', () {
      // A guard against the obvious regression in the other direction: somebody re-introducing a
      // literal. This pins the constant's own value; the screens are pinned by their own widget
      // tests, which assert text containing it.
      expect(PublishedCoordinate.approximateBound, 'about a kilometre');
    });
  });

  group('the copies of server constants', () {
    test('three decimal places is a step of roughly a hundred metres', () {
      // The relationship Globe's deepest zoom is computed from: a cell finer than the step between
      // two published points cannot group anything. 1e-3 degrees of latitude is about 111 m.
      final stepMeters = 111320 / 1000;

      expect(PublishedCoordinate.decimalPlaces, 3);
      expect(stepMeters, closeTo(111, 1));
    });

    test('the bound is larger than the disc, because rounding adds slack', () {
      // 1,000 m of projector plus what three decimal places add. A bound equal to the disc would be
      // a circle that does not cover every point it is drawn for.
      expect(PublishedCoordinate.maxErrorMeters, greaterThan(1000));
    });
  });
}
