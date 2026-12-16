import 'dart:io';

import 'package:drift/drift.dart' show Value;
import 'package:drift/native.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:moment_path/data/local/app_database.dart';
import 'package:moment_path/core/network/api_failure.dart';
import 'package:moment_path/data/local/providers.dart';
import 'package:moment_path/features/moments/data/moment_payloads.dart';
import 'package:moment_path/features/moments/data/moments_api.dart';
import 'package:moment_path/features/moments/domain/moment.dart';
import 'package:moment_path/features/moments/domain/moment_limits.dart';
import 'package:moment_path/features/moments/presentation/moment_viewer_screen.dart';
import 'package:moment_path/features/moments/state/moment_providers.dart';
import 'package:moment_path/features/tracking/domain/location_fix.dart';
import 'package:moment_path/features/tracking/state/tracking_providers.dart';

import '../../support/moment_test_doubles.dart';
import '../../support/widget_tree_harness.dart';

/// Tests for the viewer.
///
/// **Most of these are about D-52 being legible rather than merely enforced.** Editing a Moment is
/// a function of standing where it happened, which is a rule no other app has, so the screen has
/// to say where the user is, what that permits and why. The assertions below are mostly that the
/// right things are live, the right things are not, and that the explanation is on screen - a
/// greyed button with no reason reads as a bug, and that is the failure these guard against.
void main() {
  const momentLatitude = 23.8103;
  const momentLongitude = 90.4125;

  late Directory mediaRoot;
  late AppDatabase database;
  late StubMomentsApi api;
  late FixedLocationSource location;
  late FakeMomentCamera camera;
  late Directory cameraRoot;

  LocationFix at(double metresAway, {double accuracyMeters = 8}) => LocationFix(
        recordedAt: DateTime.utc(2026, 12, 12, 11),
        latitude: momentLatitude + metresAway / 111320,
        longitude: momentLongitude,
        accuracyMeters: accuracyMeters,
      );

  setUp(() {
    mediaRoot = Directory.systemTemp.createTempSync('viewer_media');
    cameraRoot = Directory.systemTemp.createTempSync('viewer_camera');
    database = AppDatabase(NativeDatabase.memory());
    api = StubMomentsApi();
    location = FixedLocationSource(fix: at(0));
    camera = FakeMomentCamera(directory: cameraRoot);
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

  Future<void> seed({
    String id = 'm-1',
    String? text = 'The gate was open',
    MomentMediaKind? mediaKind,
    String? mediaPath,
    int? mediaDurationMs,
    MediaOrientation? orientation,
    MomentVisibility visibility = MomentVisibility.onlyMe,
    DateTime? syncedAt,
    double? publicLatitude,
    double? publicLongitude,
    DateTime? publicPublishedAt,
    bool placeNeverPublic = false,
  }) async {
    await database.into(database.capturedMoments).insert(
          CapturedMomentsCompanion.insert(
            clientMomentId: id,
            capturedAt: DateTime.utc(2026, 12, 12, 10),
            latitude: momentLatitude,
            longitude: momentLongitude,
            accuracyMeters: 8,
            visibility: visibility,
            momentText: Value(text),
            mediaKind: Value(mediaKind),
            mediaPath: Value(mediaPath),
            mediaDurationMs: Value(mediaDurationMs),
            mediaOrientation: Value(orientation?.index),
            isQueued: const Value(false),
            syncedAt: Value(syncedAt ?? DateTime.utc(2026, 12, 12, 10, 1)),
            publicLatitude: Value(publicLatitude),
            publicLongitude: Value(publicLongitude),
            publicPublishedAt: Value(publicPublishedAt),
            placeNeverPublic: Value(placeNeverPublic),
            createdAt: DateTime.utc(2026, 12, 12, 10),
          ),
        );
  }

  /// A test that takes its widget tree down before it ends.
  ///
  /// The viewer watches a drift query stream, and cancelling one posts a zero-duration `Timer`
  /// that `flutter_test` reports as pending if the scope is unmounted only by the framework's own
  /// end-of-test frame - which fails the test and then stalls the rest of the file. Same wrapper,
  /// same reason, as `moment_panel_test.dart`.
  /// A phone-shaped screen, and the shared teardown from `support/widget_tree_test.dart`.
  ///
  /// **This file's own copy of that teardown had no `finally`**, so a failing assertion here left
  /// the stream mounted and reported the rest of the file as "did not complete" - the exact trap
  /// `moment_panel_test.dart` had already written a paragraph about. Sharing one implementation
  /// fixes it here without anybody noticing it was broken, which is the argument for sharing it.
  void viewerTest(String description, Future<void> Function(WidgetTester) body) {
    widgetTreeTest(description, (tester) async {
      tester.view.physicalSize = const Size(1080, 2340);
      tester.view.devicePixelRatio = 2.625;

      addTearDown(tester.view.resetPhysicalSize);
      addTearDown(tester.view.resetDevicePixelRatio);

      await body(tester);
    });
  }

  Future<void> pumpViewer(WidgetTester tester, {String id = 'm-1'}) async {
    await tester.pumpWidget(
      ProviderScope(
        overrides: [
          databaseProvider.overrideWithValue(database),
          momentMediaDirectoryProvider.overrideWithValue(mediaRoot),
          momentsApiProvider.overrideWithValue(api),
          locationSourceProvider.overrideWithValue(location),
          momentCameraProvider.overrideWithValue(camera),
        ],
        child: MaterialApp(home: MomentViewerScreen(clientMomentId: id)),
      ),
    );

    // The row arrives from a stream and the fix from a microtask.
    await tester.pump();
    await tester.pump();
    await tester.pump();
  }

  Future<void> scrollTo(WidgetTester tester, Finder finder) async {
    await tester.scrollUntilVisible(
      finder,
      150,
      maxScrolls: 30,
      scrollable: find.byType(Scrollable).first,
    );
    await tester.pump();
  }

  bool isEnabled(WidgetTester tester, Key key) {
    final widget = tester.widget(find.byKey(key));

    return switch (widget) {
      OutlinedButton(:final onPressed) => onPressed != null,
      FilledButton(:final onPressed) => onPressed != null,
      TextButton(:final onPressed) => onPressed != null,
      _ => fail('${widget.runtimeType} is not a button'),
    };
  }

  group('standing at the place', () {
    viewerTest('says so, and the two frozen controls are live', (tester) async {
      await seed(mediaKind: MomentMediaKind.photo);
      await pumpViewer(tester);

      expect(find.byKey(const Key('verdict-permitted')), findsOneWidget);
      expect(find.text('You are still here'), findsOneWidget);
      expect(isEnabled(tester, const Key('replace-media')), isTrue);

      await scrollTo(tester, find.byKey(const Key('edit-caption')));

      expect(isEnabled(tester, const Key('edit-caption')), isTrue);
    });

    viewerTest('a fix as vague as the radius itself is still good enough', (tester) async {
      location.fix = at(0, accuracyMeters: MomentLimits.sameLocationRadiusMeters);

      await seed();
      await pumpViewer(tester);

      // The boundary is inclusive, and this is where ordinary urban fixes sit. Refusing it would
      // make the rule enforceable only against users whose phones know exactly where they are.
      expect(find.byKey(const Key('verdict-permitted')), findsOneWidget);
    });
  });

  group('having walked away', () {
    viewerTest('freezes rewriting, says how far, and offers no pointless retry', (tester) async {
      location.fix = at(5000);

      await seed(mediaKind: MomentMediaKind.photo);
      await pumpViewer(tester);

      expect(find.byKey(const Key('verdict-outsideRadius')), findsOneWidget);
      expect(find.textContaining('5.0 km away'), findsOneWidget);
      expect(find.textContaining('a record rather than a draft'), findsOneWidget);

      // A better fix cannot help somebody who is 5 km away, and a "check again" button would be
      // a small lie about that.
      expect(find.byKey(const Key('refresh-location')), findsNothing);

      expect(isEnabled(tester, const Key('replace-media')), isFalse);
      expect(isEnabled(tester, const Key('remove-media')), isTrue);
    });

    viewerTest('leaves removal, sharing and deletion available from anywhere', (tester) async {
      location.fix = at(5000);

      await seed(mediaKind: MomentMediaKind.photo);
      await pumpViewer(tester);
      await scrollTo(tester, find.byKey(const Key('edit-caption')));

      // The freeze protects the record from being rewritten. Removing is not rewriting (D-52),
      // and a user who cannot unshare from where they are is trapped with a Moment they regret
      // (I-34).
      expect(isEnabled(tester, const Key('edit-caption')), isFalse);
      expect(isEnabled(tester, const Key('remove-caption')), isTrue);

      await scrollTo(tester, find.byKey(const Key('viewer-visibility')));

      final picker = tester.widget<SegmentedButton<MomentVisibility>>(
        find.byKey(const Key('viewer-visibility')),
      );

      expect(picker.onSelectionChanged, isNotNull);

      await scrollTo(tester, find.byKey(const Key('delete-moment')));

      expect(isEnabled(tester, const Key('delete-moment')), isTrue);
    });
  });

  group('a location that cannot settle the question', () {
    viewerTest('a rough fix explains itself and offers another look', (tester) async {
      location.fix = at(0, accuracyMeters: 400);

      await seed();
      await pumpViewer(tester);

      expect(find.byKey(const Key('verdict-fixTooInaccurate')), findsOneWidget);
      expect(find.textContaining('Moving into the open'), findsOneWidget);

      // Here a better fix genuinely can change the answer, so asking again is a real action.
      expect(find.byKey(const Key('refresh-location')), findsOneWidget);
    });

    viewerTest('a better fix taken on demand unfreezes the Moment', (tester) async {
      location.fix = at(0, accuracyMeters: 400);

      await seed();
      await pumpViewer(tester);

      expect(find.byKey(const Key('verdict-fixTooInaccurate')), findsOneWidget);

      location.fix = at(0);

      await tester.tap(find.byKey(const Key('refresh-location')));
      await tester.pump();
      await tester.pump();

      expect(find.byKey(const Key('verdict-permitted')), findsOneWidget);
    });

    viewerTest('no fix at all reads as waiting, not as a refusal', (tester) async {
      location.fix = null;

      await seed();
      await pumpViewer(tester);

      expect(find.byKey(const Key('verdict-noFix')), findsOneWidget);
      expect(find.textContaining('does not know where you are yet'), findsOneWidget);
    });
  });

  group('the caption', () {
    viewerTest('counts graphemes while it is being rewritten', (tester) async {
      await seed(text: null);
      await pumpViewer(tester);
      await scrollTo(tester, find.byKey(const Key('edit-caption')));
      await tester.tap(find.byKey(const Key('edit-caption')));
      await tester.pump();

      await tester.enterText(find.byKey(const Key('viewer-caption-field')), 'ক্ষ');
      await tester.pump();

      // One grapheme cluster, three UTF-16 code units. The same contract the capture screen
      // keeps, on the screen where the text is corrected rather than written.
      expect(
        find.text('${MomentLimits.maxTextGraphemes - 1} characters left'),
        findsOneWidget,
      );
    });

    viewerTest('over the limit blocks the save rather than truncating', (tester) async {
      await seed();
      await pumpViewer(tester);
      await scrollTo(tester, find.byKey(const Key('edit-caption')));
      await tester.tap(find.byKey(const Key('edit-caption')));
      await tester.pump();

      await tester.enterText(
        find.byKey(const Key('viewer-caption-field')),
        'a' * (MomentLimits.maxTextGraphemes + 2),
      );
      await tester.pump();

      expect(find.text('2 characters over'), findsOneWidget);
      expect(isEnabled(tester, const Key('save-caption')), isFalse);
    });

    viewerTest('starts from what is already there, rather than empty', (tester) async {
      await seed(text: 'As first written');
      await pumpViewer(tester);
      await scrollTo(tester, find.byKey(const Key('edit-caption')));
      await tester.tap(find.byKey(const Key('edit-caption')));
      await tester.pump();

      // A rewrite that began blank would make correcting a typo mean retyping the sentence.
      final field = tester.widget<TextField>(
        find.byKey(const Key('viewer-caption-field')),
      );

      expect(field.controller?.text, 'As first written');
    });

    viewerTest('saving sends it and the screen says what changed', (tester) async {
      await seed(text: 'As first written');
      api.momentResult = testMoment(text: 'Corrected on the spot');

      await pumpViewer(tester);
      await scrollTo(tester, find.byKey(const Key('edit-caption')));
      await tester.tap(find.byKey(const Key('edit-caption')));
      await tester.pump();

      await tester.enterText(
        find.byKey(const Key('viewer-caption-field')),
        'Corrected on the spot',
      );
      await tester.pump();

      await tester.tap(find.byKey(const Key('save-caption')));
      await tester.pumpAndSettle();

      expect(api.editCalls, ['editText']);
      expect(find.byKey(const Key('viewer-message')), findsOneWidget);

      // And the row itself, which is what the screen is actually reading.
      final row = await (database.select(database.capturedMoments)).getSingle();

      expect(row.momentText, 'Corrected on the spot');
    });

    viewerTest('a refusal from the server is explained, not swallowed', (tester) async {
      await seed();
      api.editFailure = const UnexpectedFailure();

      await pumpViewer(tester);
      await scrollTo(tester, find.byKey(const Key('remove-caption')));
      await tester.tap(find.byKey(const Key('remove-caption')));
      await tester.pumpAndSettle();

      expect(find.text('Not changed'), findsOneWidget);
      expect(find.textContaining('needs a connection'), findsOneWidget);
    });
  });

  group('the file', () {
    viewerTest('removal is confirmed first, because a free upload is not refunded',
        (tester) async {
      await seed(mediaKind: MomentMediaKind.photo);
      api.momentResult = testMoment(text: 'The gate was open');

      await pumpViewer(tester);
      await tester.tap(find.byKey(const Key('remove-media')));
      await tester.pumpAndSettle();

      expect(find.text('Remove this file?'), findsOneWidget);
      expect(find.textContaining('does not give back a free upload'), findsOneWidget);

      await tester.tap(find.byKey(const Key('confirm-remove-media')));
      await tester.pumpAndSettle();

      expect(api.editCalls, ['removeMedia']);

      final row = await (database.select(database.capturedMoments)).getSingle();

      expect(row.mediaKind, isNull);
    });

    viewerTest('a row whose file has gone offers to fetch it rather than calling it missing',
        (tester) async {
      await seed(
        mediaKind: MomentMediaKind.photo,
        mediaPath: '${mediaRoot.path}${Platform.pathSeparator}gone.jpg',
      );

      await pumpViewer(tester);
      await tester.runAsync(() => Future<void>.delayed(const Duration(milliseconds: 60)));
      await tester.pump();

      // "Missing" would be wrong. The bytes are in the account; this device simply does not have
      // them, which happens after clearing storage or restoring a backup.
      expect(find.textContaining('still in your account'), findsOneWidget);
      expect(find.byKey(const Key('download-media')), findsOneWidget);
    });

    viewerTest('a downloaded photograph is turned the way it was taken', (tester) async {
      await seed(
        mediaKind: MomentMediaKind.photo,
        mediaPath: '${mediaRoot.path}${Platform.pathSeparator}gone.jpg',
        orientation: MediaOrientation.rotate90,
      );

      api.downloadedBytes = tinyImage;

      await pumpViewer(tester);
      await tester.runAsync(() => Future<void>.delayed(const Duration(milliseconds: 60)));
      await tester.pump();

      await tester.runAsync(() async {
        await tester.tap(find.byKey(const Key('download-media')));
        await tester.pump();
        await Future<void>.delayed(const Duration(milliseconds: 100));
      });

      await tester.pump();

      expect(find.byKey(const Key('viewer-media-downloaded')), findsOneWidget);

      // The bytes came from the server, so they have had their metadata destroyed (M-06) and no
      // longer say which way up they are. Without this the photograph is shown in sensor order,
      // which for a phone held upright is on its side - and `Image.memory` has nothing to read
      // that would tell it otherwise.
      final rotated = tester.widget<RotatedBox>(
        find.ancestor(
          of: find.byKey(const Key('viewer-media-downloaded')),
          matching: find.byType(RotatedBox),
        ),
      );

      expect(rotated.quarterTurns, 1);
    });

    viewerTest('a downloaded photograph that needs no turn is not wrapped in one',
        (tester) async {
      await seed(
        mediaKind: MomentMediaKind.photo,
        mediaPath: '${mediaRoot.path}${Platform.pathSeparator}gone.jpg',
      );

      api.downloadedBytes = tinyImage;

      await pumpViewer(tester);
      await tester.runAsync(() => Future<void>.delayed(const Duration(milliseconds: 60)));
      await tester.pump();

      await tester.runAsync(() async {
        await tester.tap(find.byKey(const Key('download-media')));
        await tester.pump();
        await Future<void>.delayed(const Duration(milliseconds: 100));
      });

      await tester.pump();

      expect(find.byKey(const Key('viewer-media-downloaded')), findsOneWidget);
      expect(
        find.ancestor(
          of: find.byKey(const Key('viewer-media-downloaded')),
          matching: find.byType(RotatedBox),
        ),
        findsNothing,
      );
    });

    viewerTest('a text Moment offers to add a photo while the user is still there',
        (tester) async {
      await seed();
      await pumpViewer(tester);

      expect(find.byKey(const Key('viewer-no-media')), findsOneWidget);
      expect(isEnabled(tester, const Key('add-media')), isTrue);
    });

    viewerTest('a video says playback is not built rather than showing a broken player',
        (tester) async {
      await seed(mediaKind: MomentMediaKind.video, mediaDurationMs: 7400);

      await pumpViewer(tester);

      expect(find.textContaining('Playback arrives with the Moments feed'), findsOneWidget);

      // The server's measurement, which is the figure the 15-second rule was applied to.
      expect(find.text('Video, 7.4 seconds'), findsOneWidget);
    });
  });

  group('replacing the file', () {
    viewerTest('says what it costs before the shutter', (tester) async {
      await seed(mediaKind: MomentMediaKind.photo);

      await pumpViewer(tester);
      await tester.tap(find.byKey(const Key('replace-media')));
      await tester.pump();
      await tester.pump();

      // I-33's reading, said out loud: a replacement draws on the same allowance as a new upload,
      // and the worst time to learn that is after the photograph has been taken.
      expect(find.textContaining('charged like a new upload'), findsOneWidget);
      expect(find.byKey(const Key('take-replacement')), findsOneWidget);
    });

    viewerTest('take, retake, then keep - and the row follows the server', (tester) async {
      await seed(mediaKind: MomentMediaKind.photo);
      api.momentResult = testMoment(
        text: 'The gate was open',
        mediaKind: MomentMediaKind.photo,
        mediaByteSize: 4096,
      );

      await pumpViewer(tester);
      await tester.tap(find.byKey(const Key('replace-media')));
      await tester.pump();
      await tester.pump();

      await tester.tap(find.byKey(const Key('take-replacement')));
      await tester.pump();
      await tester.pump();

      expect(find.byKey(const Key('viewer-replacement-preview')), findsOneWidget);

      await tester.tap(find.byKey(const Key('retake-replacement')));
      await tester.pump();

      // A retake discards the photograph before anything is sent, so it costs nothing from the
      // allowance (D-50).
      expect(find.byKey(const Key('take-replacement')), findsOneWidget);
      expect(api.editCalls, isEmpty);

      await tester.tap(find.byKey(const Key('take-replacement')));
      await tester.pump();
      await tester.pump();

      expect(find.byKey(const Key('keep-replacement')), findsOneWidget);

      // Inside `runAsync`, because the upload path touches the real filesystem: it checks the
      // file is there, measures it against the ceiling, and then adopts it. Those futures never
      // complete under the fake clock, so without this the tap appears to do nothing at all -
      // which is exactly how it presented the first time.
      await tester.runAsync(() async {
        await tester.tap(find.byKey(const Key('keep-replacement')));
        await tester.pump();
        await Future<void>.delayed(const Duration(milliseconds: 150));
      });

      await tester.pumpAndSettle();

      expect(api.editCalls, ['setMedia']);
      expect(camera.disposeCount, greaterThan(0));

      final row = await (database.select(database.capturedMoments)).getSingle();

      expect(row.mediaByteSize, 4096);
    });

    viewerTest('cancelling lets the camera go', (tester) async {
      await seed(mediaKind: MomentMediaKind.photo);

      await pumpViewer(tester);
      await tester.tap(find.byKey(const Key('replace-media')));
      await tester.pump();
      await tester.pump();

      await tester.tap(find.byKey(const Key('cancel-replacement')));
      await tester.pumpAndSettle();

      // A plugin controller holds the hardware. One left open is a camera that stays busy until
      // the app is killed.
      expect(camera.disposeCount, 1);
      expect(find.byKey(const Key('replace-media')), findsOneWidget);
    });
  });

  group('deleting', () {
    viewerTest('says deletion works offline, and queues it', (tester) async {
      await seed();
      await pumpViewer(tester);
      await scrollTo(tester, find.byKey(const Key('delete-moment')));
      await tester.tap(find.byKey(const Key('delete-moment')));
      await tester.pumpAndSettle();

      expect(find.textContaining('Deleting works even with no connection'), findsOneWidget);

      await tester.tap(find.byKey(const Key('confirm-delete-moment')));
      await tester.pumpAndSettle();

      final queued = await database.select(database.outboxEntries).get();

      expect(queued, hasLength(1));
      expect(queued.single.operationType, MomentOperations.momentDelete);
    });
  });

  group('what Globe published about this place', () {
    /// About 739 m north of the capture: a plausible offset, and not a round number.
    ///
    /// The figure asserted below is the one the geodesic distance actually returns for this pair,
    /// not the one the arithmetic above was aiming at - a degree of latitude is not exactly 111,320
    /// metres, and a test that rounded its own input would be asserting the wrong thing twice.
    const publishedLatitude = momentLatitude + 740 / 111320;

    viewerTest('a private Moment at a place nothing was ever published from says nothing',
        (tester) async {
      // Most Moments. A notice on every private one would be noise, and what is worth saying about
      // a private Moment is what publishing *would* do - which the dialog says, when it would.
      await seed();
      await pumpViewer(tester);

      expect(find.byKey(const Key('viewer-published')), findsNothing);
    });

    viewerTest('a public Moment says how far Globe puts it from the truth', (tester) async {
      // **The figure, not the bound.** "Up to about a kilometre" is what a stranger can infer; the
      // owner is told theirs, because the distance is between two numbers they already hold.
      await seed(
        visibility: MomentVisibility.public,
        publicLatitude: publishedLatitude,
        publicLongitude: momentLongitude,
        publicPublishedAt: DateTime.utc(2026, 12, 14, 9),
      );

      await pumpViewer(tester);
      await scrollTo(tester, find.byKey(const Key('viewer-published')));

      expect(find.textContaining('739 m from where you really were'), findsOneWidget);
      expect(find.textContaining('never moves'), findsOneWidget);
      expect(find.textContaining('Published 2026-12-14'), findsOneWidget);
    });

    viewerTest('a Moment made private again is told the point did not go with it', (tester) async {
      // **The state a user is most likely to be wrong about.** A place never un-publishes (D-73),
      // so unsharing withdraws the Moment and not the disclosure - and a user who is not told that
      // believes something false about their own data.
      await seed(
        visibility: MomentVisibility.onlyMe,
        publicLatitude: publishedLatitude,
        publicLongitude: momentLongitude,
        publicPublishedAt: DateTime.utc(2026, 12, 14, 9),
      );

      await pumpViewer(tester);
      await scrollTo(tester, find.byKey(const Key('viewer-published')));

      expect(find.text('This place is still on Globe'), findsOneWidget);
      expect(find.textContaining('never goes away'), findsOneWidget);
    });

    viewerTest('a public Moment whose point has not arrived says that, not nothing',
        (tester) async {
      // The device cannot compute the point (D-73), so this is "something is published and this
      // device has not been told where" - which must not look like "nothing is published".
      await seed(visibility: MomentVisibility.public);

      await pumpViewer(tester);
      await scrollTo(tester, find.byKey(const Key('viewer-published')));

      expect(find.textContaining('up to about a kilometre away'), findsOneWidget);
      expect(find.textContaining('from where you really were'), findsNothing);
    });

    viewerTest('no coordinate is printed in any of those states', (tester) async {
      // The same rule the facts block follows: a screenshot of this screen is a share, and the
      // published point is still a coordinate even though it is an approximate one.
      await seed(
        visibility: MomentVisibility.public,
        publicLatitude: publishedLatitude,
        publicLongitude: momentLongitude,
        publicPublishedAt: DateTime.utc(2026, 12, 14, 9),
      );

      await pumpViewer(tester);
      await scrollTo(tester, find.byKey(const Key('viewer-published')));

      expect(find.textContaining('23.81'), findsNothing);
      expect(find.textContaining('90.41'), findsNothing);
    });
  });

  group('the one thing on this screen that cannot be undone', () {
    Future<void> tapPublic(WidgetTester tester) async {
      await scrollTo(tester, find.byKey(const Key('viewer-visibility')));
      await tester.tap(find.text('Public'));
      await tester.pumpAndSettle();
    }

    Future<MomentVisibility> visibilityOf(String id) async {
      final row = await (database.select(database.capturedMoments)
            ..where((row) => row.clientMomentId.equals(id)))
          .getSingle();

      return row.visibility;
    }

    viewerTest('the first public share of a place asks, and names what is permanent',
        (tester) async {
      await seed();
      await pumpViewer(tester);
      await tapPublic(tester);

      expect(find.text('Put this place on Globe?'), findsOneWidget);

      // All three facts, because a warning that omits the reversible part would stop a user doing
      // something they are allowed to undo.
      expect(find.textContaining('never your exact position'), findsOneWidget);
      expect(find.textContaining('never moves or goes away'), findsOneWidget);
      expect(find.textContaining('still yours to change at any time'), findsOneWidget);
    });

    viewerTest('declining changes nothing at all', (tester) async {
      await seed();
      await pumpViewer(tester);
      await tapPublic(tester);

      await tester.tap(find.byKey(const Key('first-publish-cancel')));
      await tester.pumpAndSettle();

      expect(await visibilityOf('m-1'), MomentVisibility.onlyMe);
      expect(api.editCalls, isEmpty);
    });

    viewerTest('agreeing sends the change', (tester) async {
      api.momentResult = testMoment(visibility: MomentVisibility.public);

      await seed();
      await pumpViewer(tester);
      await tapPublic(tester);

      await tester.tap(find.byKey(const Key('first-publish-confirm')));
      await tester.pumpAndSettle();

      expect(api.editCalls, ['changeVisibility']);
    });

    viewerTest('a place that has already published is not asked about again', (tester) async {
      // **The asymmetry is the decision.** The second public Moment at a place discloses nothing
      // the first did not, so asking again would train the user to dismiss the question that
      // mattered. The row having a point is what says the place has published.
      api.momentResult = testMoment(visibility: MomentVisibility.public);

      await seed(
        visibility: MomentVisibility.onlyMe,
        publicLatitude: momentLatitude + 740 / 111320,
        publicLongitude: momentLongitude,
        publicPublishedAt: DateTime.utc(2026, 12, 14, 9),
      );

      await pumpViewer(tester);
      await tapPublic(tester);

      expect(find.text('Put this place on Globe?'), findsNothing);
      expect(api.editCalls, ['changeVisibility']);
    });

    viewerTest('unsharing is never asked about', (tester) async {
      // I-34: a user who cannot unshare from where they are is trapped with a published Moment
      // they regret, and a confirmation on the way out is a step in the way of undoing something.
      api.momentResult = testMoment();

      await seed(
        visibility: MomentVisibility.public,
        publicLatitude: momentLatitude + 740 / 111320,
        publicLongitude: momentLongitude,
      );

      await pumpViewer(tester);
      await scrollTo(tester, find.byKey(const Key('viewer-visibility')));
      await tester.tap(find.text('Only me'));
      await tester.pumpAndSettle();

      expect(find.byType(AlertDialog), findsNothing);
      expect(api.editCalls, ['changeVisibility']);
    });
  });

  group('keeping a place off Globe (D-84, option B)', () {
    viewerTest('the switch is off and Public is offered at an ordinary place', (tester) async {
      await seed();
      await pumpViewer(tester);
      await scrollTo(tester, find.byKey(const Key('viewer-never-public')));

      final control = tester.widget<SwitchListTile>(
        find.byKey(const Key('viewer-never-public')),
      );

      expect(control.value, isFalse);
      expect(control.onChanged, isNotNull);

      // The ordinary case: nothing withheld, and the switch explains what it governs.
      expect(
        find.text('Applies to every Moment you capture at this place, not just this one.'),
        findsOneWidget,
      );
    });

    viewerTest('a marked place withholds Public and says why beside it', (tester) async {
      await seed(placeNeverPublic: true);
      await pumpViewer(tester);
      await scrollTo(tester, find.byKey(const Key('viewer-visibility')));

      final selector = tester.widget<SegmentedButton<MomentVisibility>>(
        find.byKey(const Key('viewer-visibility')),
      );

      final public = selector.segments
          .firstWhere((segment) => segment.value == MomentVisibility.public);

      // **Withheld, and the reason is on the same screen.** A disabled control whose explanation
      // lives elsewhere reads as a bug, which is the failure this guards against.
      expect(public.enabled, isFalse);

      expect(
        selector.segments
            .where((segment) => segment.value != MomentVisibility.public)
            .every((segment) => segment.enabled),
        isTrue,
      );

      await scrollTo(tester, find.byKey(const Key('viewer-never-public')));

      expect(
        find.text('Nothing captured here can be made public while this is on.'),
        findsOneWidget,
      );
    });

    viewerTest('marking a private, never-published place asks nothing', (tester) async {
      await seed();
      api.momentResult = testMoment(placeNeverPublic: true);

      await pumpViewer(tester);
      await scrollTo(tester, find.byKey(const Key('viewer-never-public')));

      await tester.tap(find.byKey(const Key('viewer-never-public')));
      await tester.pumpAndSettle();

      // Nothing is being undone here: nothing is public and nothing has published, and the mark
      // itself is reversible in a tap. A question asked anyway is the one D-81 refused to ask.
      expect(find.byType(AlertDialog), findsNothing);
      expect(api.editCalls, ['setPlaceNeverPublic']);
      expect(api.sentNeverPublic, isTrue);
    });

    viewerTest('marking a published place asks first, and names both consequences',
        (tester) async {
      await seed(
        visibility: MomentVisibility.public,
        publicLatitude: momentLatitude + 0.005,
        publicLongitude: momentLongitude,
        publicPublishedAt: DateTime.utc(2026, 12, 13),
      );

      await pumpViewer(tester);
      await scrollTo(tester, find.byKey(const Key('viewer-never-public')));

      await tester.tap(find.byKey(const Key('viewer-never-public')));
      await tester.pumpAndSettle();

      expect(find.byKey(const Key('never-public')), findsOneWidget);

      // The two things the flag cannot simply undo, in the order they land.
      expect(find.textContaining('becomes private'), findsOneWidget);
      expect(find.textContaining('cannot be taken back'), findsOneWidget);
    });

    viewerTest('declining the question sends nothing and leaves the switch alone',
        (tester) async {
      await seed(
        visibility: MomentVisibility.public,
        publicLatitude: momentLatitude + 0.005,
        publicLongitude: momentLongitude,
        publicPublishedAt: DateTime.utc(2026, 12, 13),
      );

      await pumpViewer(tester);
      await scrollTo(tester, find.byKey(const Key('viewer-never-public')));

      await tester.tap(find.byKey(const Key('viewer-never-public')));
      await tester.pumpAndSettle();

      await tester.tap(find.byKey(const Key('never-public-cancel')));
      await tester.pumpAndSettle();

      expect(api.editCalls, isEmpty);

      await scrollTo(tester, find.byKey(const Key('viewer-never-public')));

      expect(
        tester
            .widget<SwitchListTile>(find.byKey(const Key('viewer-never-public')))
            .value,
        isFalse,
      );
    });

    viewerTest('withdrawing the mark asks nothing at all', (tester) async {
      await seed(placeNeverPublic: true);
      api.momentResult = testMoment();

      await pumpViewer(tester);
      await scrollTo(tester, find.byKey(const Key('viewer-never-public')));

      await tester.tap(find.byKey(const Key('viewer-never-public')));
      await tester.pumpAndSettle();

      // Withdrawing publishes nothing and makes nothing public, so there is nothing to warn about.
      expect(find.byType(AlertDialog), findsNothing);
      expect(api.sentNeverPublic, isFalse);
    });

    viewerTest('a refusal from a stale device explains the repair', (tester) async {
      await seed();
      api.editFailure = const ApiFailure(
        kind: ApiFailureKind.forbidden,
        code: 'place_never_public',
        message: 'The place is marked never public.',
        statusCode: 403,
      );

      await pumpViewer(tester);
      await scrollTo(tester, find.byKey(const Key('viewer-visibility')));

      await tester.tap(find.text('Public'));
      await tester.pumpAndSettle();

      // The dialog comes first, because this device believes the place has never published.
      if (find.byKey(const Key('first-publish-confirm')).evaluate().isNotEmpty) {
        await tester.tap(find.byKey(const Key('first-publish-confirm')));
        await tester.pumpAndSettle();
      }

      // **The case the message exists for**: another phone marked this place and the
      // once-a-session refresh has not brought it (D-80). "Not allowed" would be useless; the
      // repair is a switch on this screen.
      expect(find.textContaining('marked never public'), findsOneWidget);
      expect(find.textContaining('Turn that off first'), findsOneWidget);
    });
  });

  viewerTest('a Moment that is gone says so rather than showing an empty one', (tester) async {
    await pumpViewer(tester, id: 'never-existed');

    expect(find.text('This Moment is gone'), findsOneWidget);
  });

  viewerTest('the coordinates are never shown as numbers', (tester) async {
    await seed();
    await pumpViewer(tester);
    await scrollTo(tester, find.textContaining('never shown to anybody else'));

    // A screenshot of this screen is a share, and the exact coordinates are the most sensitive
    // thing on the row (A-01). Nothing a user can do with six decimal places is worth that.
    expect(find.textContaining('23.81'), findsNothing);
    expect(find.textContaining('90.41'), findsNothing);
  });
}

/// Something that is not an `ApiFailure` at all, which the edit path must still survive.
///
/// Deliberately not an `ApiFailure`: the interceptors produce those, and a narrower catch in the
/// service meant anything they did not produce became a red error page over somebody's
/// photograph.
class UnexpectedFailure implements Exception {
  const UnexpectedFailure();
}
