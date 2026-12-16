import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';

/// A widget test that takes its tree down before it ends.
///
/// **Why this exists, and why it is shared.** Anything that watches a drift query stream - which
/// now means most screens in this app - leaves a live subscription behind when the test ends.
/// Cancelling that subscription posts a zero-duration `Timer` (`StreamQueryStore.markAsClosed`),
/// and if the `ProviderScope` is unmounted only by the framework's own end-of-test frame, the timer
/// is created with no pump left to run it. `flutter_test` then fails the test for a pending timer
/// **and the rest of the file reports "did not complete"** - so one screen quietly acquiring a
/// stream reads as twenty broken tests in a file nobody touched.
///
/// That had been solved twice, once in `moment_panel_test.dart` and again in
/// `moment_viewer_screen_test.dart`, each with its own copy of the wrapper and its own paragraph
/// explaining it. The third time it was needed - the capture screen, which started watching the
/// device's places so it could tell whether publishing would be a first publish - the cost of the
/// copies was a file of twenty passing tests all failing at once, with nothing in the diff to
/// suggest why. One copy, in support, where a new test file can find it.
///
/// Use it in place of `testWidgets` for any test that pumps a widget reading the database.
///
/// **Named `_harness` rather than `_test`.** `flutter test` collects every file under `test/`
/// whose name ends in `_test.dart` and runs it, so the first name this file had made the runner
/// load a library with no `main()` and report it as a failing test - green everywhere else, one
/// failure naming a file containing no tests at all.
void widgetTreeTest(
  String description,
  Future<void> Function(WidgetTester) body,
) {
  testWidgets(description, (tester) async {
    try {
      await body(tester);
    } finally {
      // In a `finally`, because a test that fails must still take its tree down. Without it one
      // failing assertion leaves the stream mounted, the next test inherits a pending timer, and
      // every test after it reports "did not complete" - so a single wrong `expect` reads as the
      // whole file being broken.
      await tester.pumpWidget(const SizedBox.shrink());

      // A duration, not a bare pump: `pump()` with no argument schedules a frame without advancing
      // the fake clock, so a zero-duration timer stays exactly as pending as it was.
      await tester.pump(const Duration(milliseconds: 1));
    }
  });
}
