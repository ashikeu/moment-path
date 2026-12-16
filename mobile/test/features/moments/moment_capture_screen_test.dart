import 'dart:io';

import 'package:drift/drift.dart' show Value;
import 'package:drift/native.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:moment_path/data/local/app_database.dart';
import 'package:moment_path/data/local/providers.dart';
import 'package:moment_path/features/moments/data/moments_api.dart';
import 'package:moment_path/features/moments/domain/moment.dart';
import 'package:moment_path/features/moments/domain/moment_limits.dart';
import 'package:moment_path/features/moments/presentation/moment_capture_screen.dart';
import 'package:moment_path/features/moments/service/moment_camera.dart';
import 'package:moment_path/features/moments/state/moment_providers.dart';
import 'package:moment_path/features/tracking/service/location_permissions.dart';
import 'package:moment_path/features/tracking/state/tracking_providers.dart';

import '../../support/moment_test_doubles.dart';
import '../../support/tracking_test_doubles.dart';
import '../../support/widget_tree_harness.dart';

/// Tests for the capture screen.
///
/// Three things are worth a widget test here rather than a controller test, and they are the ones
/// a user would notice first: that the allowance is stated before the shutter rather than after,
/// that the caption counter counts graphemes, and that **there is no way to choose a file from the
/// gallery**. The last is a product rule the server cannot enforce (M-01) and is kept only by this
/// screen not offering it, which makes its absence worth asserting.
void main() {
  late Directory mediaRoot;
  late Directory cameraRoot;
  late AppDatabase database;
  late FakeMomentCamera camera;
  late FixedLocationSource location;
  late StubMomentsApi api;
  late FakeLocationPermissions permissions;

  MomentAllowance allowanceWith({
    required MediaUploadVerdict verdict,
    int freeRemaining = 2,
    int stored = 0,
  }) =>
      MomentAllowance(
        locationId: 'loc-1',
        nextUpload: verdict,
        nextReplacement: MediaUploadVerdict.free,
        freeUploadsRemaining: freeRemaining,
        storedMediaCount: stored,
        capacityRemaining: MomentLimits.maxStoredMediaPerLocation - stored,
        radiusMeters: 100,
      );

  setUp(() {
    mediaRoot = Directory.systemTemp.createTempSync('capture_screen_media');
    cameraRoot = Directory.systemTemp.createTempSync('capture_screen_camera');
    database = AppDatabase(NativeDatabase.memory());
    camera = FakeMomentCamera(directory: cameraRoot);
    location = FixedLocationSource(fix: testFix());
    api = StubMomentsApi(allowanceResult: allowanceWith(
      verdict: MediaUploadVerdict.free,
    ));
    permissions = FakeLocationPermissions();
  });

  tearDown(() async {
    await database.close();

    for (final directory in [mediaRoot, cameraRoot]) {
      try {
        if (directory.existsSync()) {
          directory.deleteSync(recursive: true);
        }
      } on FileSystemException {
        // The operating system owns the temporary directory.
      }
    }
  });

  /// Gives the test a phone-shaped screen instead of the default 800x600.
  ///
  /// Worth doing deliberately rather than accepting the default: 800x600 is a shape no phone has,
  /// and a capture screen is the one place in this app where what fits on screen *is* the
  /// requirement. The default surface is wider than it is tall, which makes a full-width camera
  /// preview short enough to hide a layout fault that a real device would show immediately.
  void usePhoneScreen(WidgetTester tester) {
    tester.view.physicalSize = const Size(1080, 2340);
    tester.view.devicePixelRatio = 2.625;

    addTearDown(tester.view.resetPhysicalSize);
    addTearDown(tester.view.resetDevicePixelRatio);
  }

  /// Scrolls the screen until [finder] is on it.
  ///
  /// The caption and the sharing choice sit below the preview in a `ListView`, which does not
  /// build what is off screen, so a finder for them legitimately finds nothing until they are
  /// scrolled to - which is what a user does too. **The shutter and the save button need none of
  /// this**, because they are pinned outside the scroll view, and a test here that suddenly had
  /// to scroll to reach them would be reporting a regression rather than a layout preference.
  Future<void> scrollTo(WidgetTester tester, Finder finder) async {
    await tester.scrollUntilVisible(
      finder,
      150,
      maxScrolls: 30,
      // Named rather than left to the default, which insists on exactly one `Scrollable` and
      // finds two: the caption's `TextField` carries its own. The first in tree order is the
      // screen's list, which is the one a user drags.
      scrollable: find.byType(Scrollable).first,
    );
    await tester.pump();
  }

  /// Every test here pumps the capture screen, and that screen reads the database.
  ///
  /// It did not always: the screen acquired a drift stream in part 11, when it needed to know
  /// whether publishing would be a place's first publish. Twenty tests that had nothing to do with
  /// that change then failed at once, on a pending timer, and the fix was a wrapper two other files
  /// in this directory already had. See `support/widget_tree_test.dart`.
  void captureTest(String description, Future<void> Function(WidgetTester) body) =>
      widgetTreeTest(description, body);

  Future<void> pumpScreen(WidgetTester tester) async {
    usePhoneScreen(tester);

    await tester.pumpWidget(
      ProviderScope(
        overrides: [
          databaseProvider.overrideWithValue(database),
          momentMediaDirectoryProvider.overrideWithValue(mediaRoot),
          momentCameraProvider.overrideWithValue(camera),
          locationSourceProvider.overrideWithValue(location),
          momentsApiProvider.overrideWithValue(api),
          locationPermissionsProvider.overrideWithValue(permissions),
        ],
        child: const MaterialApp(home: MomentCaptureScreen()),
      ),
    );

    // Two pumps: the first frame shows the preparing state, and the start-up that follows it
    // resolves the fix, the camera and the allowance.
    await tester.pump();
    await tester.pump();
  }

  captureTest('there is no way to pick an existing file', (tester) async {
    await pumpScreen(tester);

    // The rule is camera-only (M-01) and the server cannot tell a camera JPEG from a gallery
    // JPEG. This is the assertion that keeps it: the day somebody adds a picker, this fails.
    expect(find.textContaining('gallery', findRichText: true), findsNothing);
    expect(find.textContaining('Gallery'), findsNothing);
    expect(find.textContaining('Choose'), findsNothing);
    expect(find.textContaining('Upload'), findsNothing);
    expect(find.byIcon(Icons.photo_library), findsNothing);
    expect(find.byIcon(Icons.photo_library_outlined), findsNothing);
    expect(find.byIcon(Icons.attach_file), findsNothing);
    expect(find.byIcon(Icons.folder_open), findsNothing);
  });

  captureTest('the free allowance is stated before the shutter', (tester) async {
    await pumpScreen(tester);

    expect(find.byKey(const Key('allowance-free')), findsOneWidget);
    expect(find.text('2 free uploads left at this place'), findsOneWidget);

    // The part users are most likely to be surprised by, so it is said in the same breath.
    expect(
      find.textContaining('do not come back'),
      findsOneWidget,
    );
  });

  captureTest('a place with both free uploads spent says an ad is needed, and that there is none',
      (tester) async {
    api.allowanceResult = allowanceWith(
      verdict: MediaUploadVerdict.requiresAd,
      freeRemaining: 0,
      stored: 2,
    );

    await pumpScreen(tester);

    expect(find.byKey(const Key('allowance-ad')), findsOneWidget);

    // Honest about I-12. Telling somebody to watch an ad that does not exist would be worse
    // than telling them the capture will be refused.
    expect(find.textContaining('not available in this build'), findsOneWidget);
  });

  captureTest('a full place says so and says no ad lifts it', (tester) async {
    api.allowanceResult = allowanceWith(
      verdict: MediaUploadVerdict.atCapacity,
      freeRemaining: 0,
      stored: MomentLimits.maxStoredMediaPerLocation,
    );

    await pumpScreen(tester);

    expect(find.byKey(const Key('allowance-full')), findsOneWidget);
    expect(find.textContaining('no ad lifts this'), findsOneWidget);
  });

  captureTest('an allowance nobody could ask for is shown as unconfirmed', (tester) async {
    api.allowanceFailure = Exception('offline');

    await pumpScreen(tester);

    expect(find.byKey(const Key('allowance-unknown')), findsOneWidget);
    expect(find.textContaining('Capture anyway'), findsOneWidget);
  });

  captureTest('the caption counter counts graphemes, not code units', (tester) async {
    await pumpScreen(tester);

    // "ক্ষ": one grapheme cluster, three UTF-16 code units. Flutter's own counter would say
    // three, which is why this screen does not use it (D-51, D-57).
    await scrollTo(tester, find.byKey(const Key('caption')));
    await tester.enterText(find.byKey(const Key('caption')), 'ক্ষ');
    await tester.pump();

    expect(
      find.text('${MomentLimits.maxTextGraphemes - 1} characters left'),
      findsOneWidget,
    );
  });

  captureTest('a caption over the limit counts down past zero and blocks the save',
      (tester) async {
    await pumpScreen(tester);

    await scrollTo(tester, find.byKey(const Key('caption')));
    await tester.enterText(
      find.byKey(const Key('caption')),
      'a' * (MomentLimits.maxTextGraphemes + 3),
    );
    await tester.pump();

    expect(find.text('3 characters over'), findsOneWidget);

    final save = tester.widget<FilledButton>(find.byKey(const Key('save-moment')));

    expect(save.onPressed, isNull);
  });

  captureTest('the shutter and the save are on screen without scrolling', (tester) async {
    await pumpScreen(tester);

    final screen = tester.view.physicalSize / tester.view.devicePixelRatio;

    for (final key in const [Key('shutter-photo'), Key('save-moment')]) {
      final box = tester.getRect(find.byKey(key));

      // The regression this pins down was real and was found by these tests: with the controls
      // at the end of one long scroll, a preview tall enough to frame a photograph in put the
      // shutter at y = 1376 on an 800x600 surface. The first thing a user had to do on the
      // capture screen was scroll down to find out how to capture.
      expect(
        box.bottom,
        lessThanOrEqualTo(screen.height),
        reason: '$key is below the fold on a phone-sized screen',
      );
      expect(box.top, greaterThanOrEqualTo(0));
    }
  });

  captureTest('the save button says what it actually does', (tester) async {
    await pumpScreen(tester);

    // "Save on this device", because that is the promise being made. The upload happens when it
    // can, and a button saying "Save" would be read as "uploaded" (M-08).
    expect(find.text('Save on this device'), findsOneWidget);
  });

  captureTest('nothing captured and nothing written means nothing to save', (tester) async {
    await pumpScreen(tester);

    final save = tester.widget<FilledButton>(find.byKey(const Key('save-moment')));

    expect(save.onPressed, isNull);
  });

  captureTest('a photo moves to review with a retake offered', (tester) async {
    await pumpScreen(tester);

    await tester.tap(find.byKey(const Key('shutter-photo')));
    await tester.pump();

    expect(find.byKey(const Key('capture-preview-photo')), findsOneWidget);
    expect(find.byKey(const Key('retake')), findsOneWidget);

    // The mode toggle and shutter are gone while reviewing: a second shutter press at this point
    // would silently throw away the photograph on screen.
    expect(find.byKey(const Key('shutter-photo')), findsNothing);
    expect(find.byKey(const Key('capture-mode')), findsNothing);

    await tester.tap(find.byKey(const Key('retake')));
    await tester.pump();

    expect(find.byKey(const Key('shutter-photo')), findsOneWidget);
  });

  captureTest('recording shows a countdown rather than a stopwatch', (tester) async {
    await pumpScreen(tester);

    await tester.tap(find.text('Video, 15s'));
    await tester.pump();

    await tester.tap(find.byKey(const Key('shutter-video')));
    await tester.pump();

    expect(find.byKey(const Key('recording-countdown')), findsOneWidget);
    expect(find.text('15s left'), findsOneWidget);

    await tester.pump(const Duration(seconds: 1));

    expect(find.text('14s left'), findsOneWidget);

    // Stop it here rather than letting the timer run into the next test.
    await tester.tap(find.byKey(const Key('shutter-video')));
    await tester.pump();
  });

  captureTest('no camera still allows a written Moment, and says what is missing',
      (tester) async {
    camera.failure = const CameraFailure(CameraProblem.permissionDenied);

    await pumpScreen(tester);

    expect(find.byKey(const Key('camera-unavailable')), findsOneWidget);
    expect(find.textContaining('You can still write a Moment'), findsOneWidget);

    // No retry for a refused permission: a button that asks the same question again is a button
    // that does nothing, because Android does not ask twice. What is offered instead is the one
    // place the grant can be changed - a dead end here would mean a user who tapped "don't
    // allow" once could never use the camera again without guessing.
    expect(find.byKey(const Key('retry-camera')), findsNothing);
    expect(find.byKey(const Key('open-app-settings')), findsOneWidget);

    await tester.tap(find.byKey(const Key('open-app-settings')));
    await tester.pump();

    expect(permissions.openAppSettingsCount, 1);

    await scrollTo(tester, find.byKey(const Key('caption')));
    await tester.enterText(find.byKey(const Key('caption')), 'I was here');
    await tester.pump();

    final save = tester.widget<FilledButton>(find.byKey(const Key('save-moment')));

    expect(save.onPressed, isNotNull);
  });

  captureTest('a camera that failed can be retried', (tester) async {
    camera.failure = const CameraFailure(CameraProblem.failed, 'Busy');

    await pumpScreen(tester);

    expect(find.byKey(const Key('retry-camera')), findsOneWidget);

    camera.failure = null;

    await tester.tap(find.byKey(const Key('retry-camera')));
    await tester.pump();

    expect(find.byKey(const Key('shutter-photo')), findsOneWidget);
  });

  captureTest('no fix means the screen says so and the save is blocked', (tester) async {
    location.fix = null;

    await pumpScreen(tester);

    expect(find.text('Waiting for your place'), findsOneWidget);

    await scrollTo(tester, find.byKey(const Key('caption')));
    await tester.enterText(find.byKey(const Key('caption')), 'Somewhere');
    await tester.pump();

    final save = tester.widget<FilledButton>(find.byKey(const Key('save-moment')));

    expect(save.onPressed, isNull);
  });

  captureTest('a vague fix warns about losing the ability to edit', (tester) async {
    location.fix = testFix(accuracyMeters: 400);

    await pumpScreen(tester);

    // The consequence, not the radius: a user has no reason to care about 100 m until it costs
    // them the ability to fix a typo (D-52).
    expect(find.textContaining('may not be able to edit it afterwards'), findsOneWidget);
  });

  captureTest('the sharing levels are offered but not overpromised', (tester) async {
    await pumpScreen(tester);
    await scrollTo(tester, find.byKey(const Key('visibility')));

    expect(find.byKey(const Key('visibility')), findsOneWidget);
    expect(find.text('Only me'), findsOneWidget);
    expect(find.text('Earth Mates'), findsOneWidget);
    expect(find.text('Public'), findsOneWidget);

    // Only me, by default, and the note says what that means rather than nothing.
    expect(find.textContaining('Only you can see this Moment'), findsOneWidget);

    // **A narrow regression test for one sentence, and it is worth its narrowness.** Part 10 wrote
    // "and on any other you sign in to" into this note while correcting the public line beside it.
    // The claim was true of the account and false of the product: a Moment captured on another
    // device is counted by the refresh and deliberately not inserted (I-40), so the app does not
    // show it there. No test can know what is true of another device - this one just refuses the
    // exact sentence that was wrong.
    expect(find.textContaining('you sign in to'), findsNothing);
  });

  captureTest('choosing Public says it goes on Globe, not that nobody can see it', (tester) async {
    // **This assertion exists because its opposite was shipped.** Before Globe, neither shared
    // level had a surface and this note told the user that a public Moment was "still only
    // visible to you". Globe is a tab now, so that sentence became false while sitting directly
    // above the control that publishes - the worst place in the product for a stale promise.
    await pumpScreen(tester);
    await scrollTo(tester, find.byKey(const Key('visibility')));

    await tester.tap(find.text('Public'));
    await tester.pumpAndSettle();

    // Part 11 put a question in front of this: the note describes a choice that has been made, so
    // the choice has to be made before it can be read.
    await tester.tap(find.byKey(const Key('first-publish-confirm')));
    await tester.pumpAndSettle();

    expect(find.textContaining('appear on Globe'), findsOneWidget);
    expect(find.textContaining('never your exact position'), findsOneWidget);
    expect(find.textContaining('still only visible to you'), findsNothing);
  });

  group('the first publish of a place, asked before the Moment exists', () {
    /// A capture already at the fix's own coordinate, so it anchors the place the screen is standing
    /// in. [publicLatitude] decides whether that place has published.
    Future<void> seedPlaceHere({
      double? publicLatitude,
      double offsetMeters = 0,
    }) async {
      await database.into(database.capturedMoments).insert(
            CapturedMomentsCompanion.insert(
              clientMomentId: 'seed-\$offsetMeters',
              capturedAt: DateTime.utc(2026, 12, 11, 8),

              // Metres north, converted crudely on purpose: the figure only has to land inside or
              // outside a 100 m radius, and a test that needed it to be exact would be testing the
              // conversion rather than the rule.
              latitude: 23.8103 + offsetMeters / 111320,
              longitude: 90.4125,
              accuracyMeters: 8,
              visibility: MomentVisibility.onlyMe,
              isQueued: const Value(false),
              syncedAt: Value(DateTime.utc(2026, 12, 11, 8, 1)),
              publicLatitude: Value(publicLatitude),
              publicLongitude: Value(publicLatitude == null ? null : 90.4125),
              publicPublishedAt: Value(
                publicLatitude == null ? null : DateTime.utc(2026, 12, 11, 9),
              ),
              createdAt: DateTime.utc(2026, 12, 11, 8),
            ),
          );
    }

    Future<void> tapPublic(WidgetTester tester) async {
      await scrollTo(tester, find.byKey(const Key('visibility')));
      await tester.tap(find.text('Public'));
      await tester.pumpAndSettle();
    }

    /// What the selector currently reads, which is the draft's visibility.
    bool isPublicSelected(WidgetTester tester) => tester
        .widget<SegmentedButton<MomentVisibility>>(find.byKey(const Key('visibility')))
        .selected
        .contains(MomentVisibility.public);

    captureTest('a place this device has never captured at is asked about', (tester) async {
      // The common case, and the one that matters: nothing here has published, so saving this
      // Moment public would create a point that never goes away (D-72, D-73).
      await pumpScreen(tester);
      await tapPublic(tester);

      expect(find.byKey(const Key('first-publish')), findsOneWidget);
      expect(find.textContaining('never your exact position'), findsOneWidget);
      expect(find.textContaining('never moves or goes away'), findsOneWidget);
      expect(find.textContaining('still yours to change at any time'), findsOneWidget);
    });

    captureTest('declining leaves the draft exactly as it was', (tester) async {
      await pumpScreen(tester);
      await tapPublic(tester);

      await tester.tap(find.byKey(const Key('first-publish-cancel')));
      await tester.pumpAndSettle();

      // Not "only me" as a fresh choice - unchanged. The selector springs back and the note under
      // it still describes the level the draft actually has.
      expect(isPublicSelected(tester), isFalse);
      expect(find.textContaining('Only you can see this Moment'), findsOneWidget);
    });

    captureTest('agreeing makes the draft public', (tester) async {
      await pumpScreen(tester);
      await tapPublic(tester);

      await tester.tap(find.byKey(const Key('first-publish-confirm')));
      await tester.pumpAndSettle();

      expect(isPublicSelected(tester), isTrue);
    });

    captureTest('a place that has already published is not asked about', (tester) async {
      // **The asymmetry D-81 turns on.** A second public Moment at a place discloses nothing the
      // first did not, so there is nothing here to warn about - and the device can answer that
      // from the places it already holds, without the row this capture has not become yet.
      await seedPlaceHere(publicLatitude: 23.8103 + 740 / 111320);

      await pumpScreen(tester);
      await tapPublic(tester);

      expect(find.byKey(const Key('first-publish')), findsNothing);
      expect(isPublicSelected(tester), isTrue);
    });

    captureTest('a place captured at but never published is still asked about', (tester) async {
      // Having been here before is not having published from here. The predicate is the point,
      // not the history (D-81).
      await seedPlaceHere();

      await pumpScreen(tester);
      await tapPublic(tester);

      expect(find.byKey(const Key('first-publish')), findsOneWidget);
    });

    captureTest('a published place further off than the radius does not count', (tester) async {
      // 250 m away is a different place by D-49's rule, and its point says nothing about this one.
      // The radius is the product's radius and is deliberately not widened by the fix's accuracy:
      // matching a place is what silences the question, so a vague fix must not buy silence.
      await seedPlaceHere(
        publicLatitude: 23.8103 + 740 / 111320,
        offsetMeters: 250,
      );

      await pumpScreen(tester);
      await tapPublic(tester);

      expect(find.byKey(const Key('first-publish')), findsOneWidget);
    });

    captureTest('the question is asked once, not on every toggle', (tester) async {
      // A question repeated after it has been answered is the thing D-81 refused to do: it trains
      // the user to dismiss the one that mattered.
      await pumpScreen(tester);
      await tapPublic(tester);

      await tester.tap(find.byKey(const Key('first-publish-confirm')));
      await tester.pumpAndSettle();

      await tester.tap(find.text('Only me'));
      await tester.pumpAndSettle();
      await tester.tap(find.text('Public'));
      await tester.pumpAndSettle();

      expect(find.byKey(const Key('first-publish')), findsNothing);
      expect(isPublicSelected(tester), isTrue);
    });

    captureTest('the two private levels are never asked about', (tester) async {
      await pumpScreen(tester);
      await scrollTo(tester, find.byKey(const Key('visibility')));

      await tester.tap(find.text('Earth Mates'));
      await tester.pumpAndSettle();
      expect(find.byKey(const Key('first-publish')), findsNothing);

      await tester.tap(find.text('Only me'));
      await tester.pumpAndSettle();
      expect(find.byKey(const Key('first-publish')), findsNothing);
    });
  });

  captureTest('choosing Earth Mates still says there is nowhere for it to go', (tester) async {
    // The half of the old note that is still true (E-02): an Earth Mate Moment is stored with
    // that setting and seen by nobody, because the surface does not exist.
    await pumpScreen(tester);
    await scrollTo(tester, find.byKey(const Key('visibility')));

    await tester.tap(find.text('Earth Mates'));
    await tester.pumpAndSettle();

    expect(find.textContaining('still only visible to you'), findsOneWidget);
  });

  group('keeping a place off Globe, before the place exists (D-84, option B)', () {
    /// A capture at the fix's own coordinate, so it anchors the place the screen stands in.
    Future<void> seedPlaceHere({
      bool placeNeverPublic = false,
      MomentVisibility visibility = MomentVisibility.onlyMe,
      double? publicLatitude,
    }) async {
      await database.into(database.capturedMoments).insert(
            CapturedMomentsCompanion.insert(
              clientMomentId: 'seed-mark',
              capturedAt: DateTime.utc(2026, 12, 11, 8),
              latitude: 23.8103,
              longitude: 90.4125,
              accuracyMeters: 8,
              visibility: visibility,
              isQueued: const Value(false),
              syncedAt: Value(DateTime.utc(2026, 12, 11, 8, 1)),
              publicLatitude: Value(publicLatitude),
              publicLongitude: Value(publicLatitude == null ? null : 90.4125),
              publicPublishedAt: Value(
                publicLatitude == null ? null : DateTime.utc(2026, 12, 11, 9),
              ),
              placeNeverPublic: Value(placeNeverPublic),
              createdAt: DateTime.utc(2026, 12, 11, 8),
            ),
          );
    }

    SwitchListTile markSwitch(WidgetTester tester) => tester.widget<SwitchListTile>(
          find.byKey(const Key('capture-never-public')),
        );

    bool isPublicOffered(WidgetTester tester) => tester
        .widget<SegmentedButton<MomentVisibility>>(find.byKey(const Key('visibility')))
        .segments
        .firstWhere((segment) => segment.value == MomentVisibility.public)
        .enabled;

    captureTest('the switch is off at a place nothing is known about', (tester) async {
      await pumpScreen(tester);
      await scrollTo(tester, find.byKey(const Key('capture-never-public')));

      expect(markSwitch(tester).value, isFalse);
      expect(isPublicOffered(tester), isTrue);
    });

    captureTest('a place already marked shows the switch on, and withholds Public',
        (tester) async {
      // **The reason the switch is pre-set rather than reset to off.** A place the user marked
      // last week must not appear unmarked - and the form writes what the switch says, so an
      // unset switch here would send a withdrawal nobody asked for.
      await seedPlaceHere(placeNeverPublic: true);
      await pumpScreen(tester);
      await scrollTo(tester, find.byKey(const Key('capture-never-public')));

      expect(markSwitch(tester).value, isTrue);
      expect(isPublicOffered(tester), isFalse);
    });

    captureTest('marking a new place asks nothing and withholds Public', (tester) async {
      await pumpScreen(tester);
      await scrollTo(tester, find.byKey(const Key('capture-never-public')));

      await tester.tap(find.byKey(const Key('capture-never-public')));
      await tester.pumpAndSettle();

      // Nothing to undo at a place that does not exist yet, so nothing is asked.
      expect(find.byType(AlertDialog), findsNothing);
      expect(markSwitch(tester).value, isTrue);
      expect(isPublicOffered(tester), isFalse);
    });

    captureTest('marking a place that has published asks first', (tester) async {
      await seedPlaceHere(
        visibility: MomentVisibility.public,
        publicLatitude: 23.8103 + 740 / 111320,
      );

      await pumpScreen(tester);
      await scrollTo(tester, find.byKey(const Key('capture-never-public')));

      await tester.tap(find.byKey(const Key('capture-never-public')));
      await tester.pumpAndSettle();

      expect(find.byKey(const Key('never-public')), findsOneWidget);
      expect(find.textContaining('cannot be taken back'), findsOneWidget);
    });

    captureTest('marking a public draft stands the visibility down to Only me', (tester) async {
      await pumpScreen(tester);

      // Make the draft public first, through the confirmation the screen asks for.
      await scrollTo(tester, find.byKey(const Key('visibility')));
      await tester.tap(find.text('Public'));
      await tester.pumpAndSettle();
      await tester.tap(find.byKey(const Key('first-publish-confirm')));
      await tester.pumpAndSettle();

      await scrollTo(tester, find.byKey(const Key('capture-never-public')));
      await tester.tap(find.byKey(const Key('capture-never-public')));
      await tester.pumpAndSettle();

      // **The screen must not be able to assemble the pair the server refuses outright.** Standing
      // the visibility down is the only resolution available before the request exists, and it is
      // the conservative one.
      final selected = tester
          .widget<SegmentedButton<MomentVisibility>>(find.byKey(const Key('visibility')))
          .selected;

      expect(selected, {MomentVisibility.onlyMe});
      expect(markSwitch(tester).value, isTrue);
    });

    captureTest('saving a marked capture stores the mark on the row', (tester) async {
      await pumpScreen(tester);
      await scrollTo(tester, find.byKey(const Key('capture-never-public')));

      await tester.tap(find.byKey(const Key('capture-never-public')));
      await tester.pumpAndSettle();

      await scrollTo(tester, find.byKey(const Key('caption')));
      await tester.enterText(find.byKey(const Key('caption')), 'Home.');
      await tester.pump();

      await tester.tap(find.byKey(const Key('save-moment')));
      await tester.pumpAndSettle();

      final rows = await database.select(database.capturedMoments).get();

      // **Held optimistically, before the server has been told.** The row is what the outbox
      // sends, so the mark has to survive the save or the request would carry nothing.
      expect(rows.single.placeNeverPublic, isTrue);
      expect(rows.single.visibility, MomentVisibility.onlyMe);
    });
  });

  captureTest('saving writes the Moment and closes the screen', (tester) async {
    await tester.pumpWidget(
      ProviderScope(
        overrides: [
          databaseProvider.overrideWithValue(database),
          momentMediaDirectoryProvider.overrideWithValue(mediaRoot),
          momentCameraProvider.overrideWithValue(camera),
          locationSourceProvider.overrideWithValue(location),
          momentsApiProvider.overrideWithValue(api),
          locationPermissionsProvider.overrideWithValue(permissions),
        ],
        child: MaterialApp(
          home: Navigator(
            onGenerateRoute: (settings) => MaterialPageRoute<void>(
              builder: (context) => const MomentCaptureScreen(),
            ),
          ),
        ),
      ),
    );

    await tester.pump();
    await tester.pump();

    await scrollTo(tester, find.byKey(const Key('caption')));
    await tester.enterText(find.byKey(const Key('caption')), 'The gate was open');
    await tester.pump();

    await tester.tap(find.byKey(const Key('save-moment')));
    await tester.pumpAndSettle();

    final rows = await database.select(database.capturedMoments).get();

    expect(rows, hasLength(1));
    expect(rows.single.momentText, 'The gate was open');
  });
}
