import 'dart:io';

import 'package:drift/drift.dart' show Value;
import 'package:drift/native.dart';
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:moment_path/data/local/app_database.dart';
import 'package:moment_path/data/local/providers.dart';
import 'package:moment_path/features/moments/data/moment_payloads.dart';
import 'package:moment_path/features/moments/data/moments_api.dart';
import 'package:moment_path/features/moments/domain/moment.dart';
import 'package:moment_path/features/moments/presentation/captured_place_sheet.dart';
import 'package:moment_path/features/moments/presentation/moment_map.dart';
import 'package:moment_path/features/moments/presentation/moment_panel.dart';
import 'package:moment_path/features/moments/state/moment_providers.dart';

import '../../support/moment_test_doubles.dart';

/// Tests for Your Moment: the list of what this device has captured.
///
/// The panel's whole job is to be honest about where a Moment stands (M-08), and the three states
/// it has to tell apart are the subject of most of what follows. A tile that showed a queued
/// Moment as saved would be the one failure the approved rules name explicitly, and it is the kind
/// of mistake that is invisible on a developer's machine, where the upload always succeeds.
void main() {
  late Directory mediaRoot;
  late AppDatabase database;

  /// The account, as this panel's refresh sees it.
  ///
  /// **Overridden in every test, not only the ones about refreshing.** The panel asks the server
  /// once on its first frame, so a test that left the real API in place would reach the auth
  /// interceptor and the secure storage behind it - which has no implementation in a widget test,
  /// and fails in whichever test happens to pump long enough for the read to land. A panel test
  /// has no business on a network either way.
  late StubMomentsApi api;

  setUp(() {
    mediaRoot = Directory.systemTemp.createTempSync('moment_panel_media');
    database = AppDatabase(NativeDatabase.memory());
    api = StubMomentsApi();
  });

  tearDown(() async {
    await database.close();

    try {
      if (mediaRoot.existsSync()) {
        mediaRoot.deleteSync(recursive: true);
      }
    } on FileSystemException {
      // The operating system owns the temporary directory.
    }
  });

  /// Writes a row straight into the table.
  ///
  /// Deliberately not through `MomentDao.enqueueCapture`: this is a test of what the panel draws
  /// from a row, and the states that matter most - confirmed, refused - are ones the capture path
  /// cannot produce. Composing them here is the only way to assert them.
  Future<void> insertMoment({
    required String id,
    DateTime? capturedAt,
    String? text,
    MomentMediaKind? mediaKind,
    String? mediaPath,
    DateTime? syncedAt,
    String? refusalCode,
    bool isQueued = true,
    MomentVisibility visibility = MomentVisibility.onlyMe,
    double latitude = 23.8103,
    double longitude = 90.4125,
    double accuracyMeters = 8,
    double? publicLatitude,
    double? publicLongitude,
  }) async {
    await database.into(database.capturedMoments).insert(
          CapturedMomentsCompanion.insert(
            clientMomentId: id,
            capturedAt: capturedAt ?? DateTime(2026, 12, 11, 14, 5),
            latitude: latitude,
            longitude: longitude,
            accuracyMeters: accuracyMeters,
            visibility: visibility,
            momentText: Value(text),
            mediaKind: Value(mediaKind),
            mediaPath: Value(mediaPath),
            isQueued: Value(isQueued),
            syncedAt: Value(syncedAt),
            serverRefusalCode: Value(refusalCode),
            publicLatitude: Value(publicLatitude),
            publicLongitude: Value(publicLongitude),
            publicPublishedAt: Value(
              publicLatitude == null ? null : DateTime(2026, 12, 13),
            ),
            createdAt: DateTime(2026, 12, 11, 14, 5),
          ),
        );
  }

  /// A test that takes its widget tree down before it ends.
  ///
  /// Not ceremony. This panel watches a drift query stream, and cancelling one posts a
  /// zero-duration `Timer` (`StreamQueryStore.markAsClosed`). If the `ProviderScope` is only
  /// unmounted by the framework's own end-of-test frame, that timer is created with no pump left
  /// to run it, and `flutter_test` fails the test for a pending timer - then the whole file
  /// stalls. Unmounting inside the test and pumping once gives the timer somewhere to fire.
  ///
  /// It is a wrapper rather than a line each test remembers, because a test that forgets it does
  /// not fail on its own: it takes the rest of the file down with it.
  void panelTest(String description, Future<void> Function(WidgetTester) body) {
    testWidgets(description, (tester) async {
      try {
        await body(tester);
      } finally {
        // In a `finally`, because a test that fails must still take its tree down. Without it one
        // failing assertion leaves the stream mounted, the next test inherits a pending timer, and
        // every test after it reports "did not complete" - so a single wrong `expect` reads as the
        // whole file being broken. Learned on 2026-12-14, the expensive way.
        await tester.pumpWidget(const SizedBox.shrink());

        // A duration, not a bare pump: `pump()` with no argument schedules a frame without
        // advancing the fake clock, so a zero-duration timer stays exactly as pending as it was.
        await tester.pump(const Duration(milliseconds: 1));
      }
    });
  }

  Future<void> pumpPanel(
    WidgetTester tester, {
    VoidCallback? onCapture,
    void Function(String clientMomentId)? onOpen,
  }) async {
    await tester.pumpWidget(
      ProviderScope(
        overrides: [
          databaseProvider.overrideWithValue(database),
          momentMediaDirectoryProvider.overrideWithValue(mediaRoot),
          momentsApiProvider.overrideWithValue(api),
        ],
        child: MaterialApp(
          home: Scaffold(
            body: MomentPanel(onCapture: onCapture, onOpen: onOpen),
          ),
        ),
      ),
    );

    // The list is a stream: the first frame is the loading state and the second has the rows.
    await tester.pump();
    await tester.pump();
  }

  panelTest('with nothing captured it explains what a Moment is and offers the camera',
      (tester) async {
    await pumpPanel(tester);

    expect(find.text('No Moments captured yet'), findsOneWidget);
    expect(find.byKey(const Key('open-capture')), findsOneWidget);
  });

  panelTest('the capture button is the only way in, and it opens capture', (tester) async {
    var opened = 0;

    await pumpPanel(tester, onCapture: () => opened++);
    await tester.tap(find.byKey(const Key('open-capture')));
    await tester.pump();

    expect(opened, 1);

    // M-01 again, at the other end of the feature: a list with an "import" or "add from gallery"
    // action would route around the camera-only rule as effectively as a picker on the capture
    // screen would.
    expect(find.textContaining('gallery'), findsNothing);
    expect(find.textContaining('Import'), findsNothing);
  });

  panelTest('a confirmed Moment says it reached the account', (tester) async {
    await insertMoment(
      id: 'm-1',
      text: 'The tea stall on the corner',
      isQueued: false,
      syncedAt: DateTime(2026, 12, 11, 14, 6),
    );

    await pumpPanel(tester);

    expect(find.text('The tea stall on the corner'), findsOneWidget);
    expect(find.text('Saved to your account'), findsOneWidget);
  });

  panelTest('a Moment still on the device says it is waiting, not saved', (tester) async {
    await insertMoment(id: 'm-2', text: 'Captured in a cellar');

    await pumpPanel(tester);

    expect(find.text('On this device, waiting to upload'), findsOneWidget);

    // The assertion that matters: nothing on this tile claims the account has it.
    expect(find.text('Saved to your account'), findsNothing);
  });

  panelTest('a refused Moment says why, in terms the user can act on', (tester) async {
    await insertMoment(
      id: 'm-3',
      text: 'A third photo here',
      mediaKind: MomentMediaKind.photo,
      isQueued: false,
      refusalCode: MomentRefusal.rewardedAdRequired.code,
    );

    await pumpPanel(tester);

    expect(find.text('Not accepted'), findsOneWidget);
    expect(find.textContaining('Both free uploads at this place are used'), findsOneWidget);
  });

  panelTest('a place at capacity is told to remove something rather than to watch an ad',
      (tester) async {
    await insertMoment(
      id: 'm-4',
      mediaKind: MomentMediaKind.photo,
      isQueued: false,
      refusalCode: MomentRefusal.mediaLimitReached.code,
    );

    await pumpPanel(tester);

    expect(find.textContaining('Remove one of them'), findsOneWidget);

    // No ad lifts the ceiling (D-49), so offering one here would send the user to do something
    // that cannot work.
    expect(find.textContaining('Rewarded ads'), findsNothing);
  });

  panelTest('a refusal code this build does not know is shown, not hidden', (tester) async {
    await insertMoment(
      id: 'm-5',
      text: 'Something went wrong',
      isQueued: false,
      refusalCode: 'a_code_from_a_newer_server',
    );

    await pumpPanel(tester);

    // A Moment that did not upload and cannot say why is still something the user is entitled to
    // see. Swallowing an unrecognised code would make the tile say "waiting" for ever.
    expect(find.text('Not accepted'), findsOneWidget);
    expect(find.textContaining('a_code_from_a_newer_server'), findsOneWidget);
  });

  panelTest('a Moment with no caption is described by what it is', (tester) async {
    await insertMoment(id: 'm-6', mediaKind: MomentMediaKind.video);

    await pumpPanel(tester);

    expect(find.text('A video of this place'), findsOneWidget);
  });

  panelTest('a caption of nothing but whitespace is not shown as a caption', (tester) async {
    await insertMoment(id: 'm-7', text: '   ', mediaKind: MomentMediaKind.photo);

    await pumpPanel(tester);

    expect(find.text('A photo of this place'), findsOneWidget);
  });

  panelTest('a photo whose file has gone shows a placeholder rather than a broken image',
      (tester) async {
    await insertMoment(
      id: 'm-8',
      mediaKind: MomentMediaKind.photo,
      mediaPath: '${mediaRoot.path}${Platform.pathSeparator}not_here.jpg',
    );

    // Built inside `runAsync`, which is the part that matters: `Image.file` reads real bytes off
    // a real disk, and a read started under the fake clock never completes, so the error builder
    // never runs and the test would assert against a frame the user never sees.
    await tester.runAsync(() async {
      await pumpPanel(tester);
      await Future<void>.delayed(const Duration(milliseconds: 100));
    });

    await tester.pump();

    // A restore from a backup brings rows back without the files, and clearing the app's storage
    // does the same. The row is still a real Moment on the server, so the tile stays and says
    // what it can.
    expect(tester.takeException(), isNull);
    expect(find.byIcon(Icons.image_not_supported_outlined), findsOneWidget);
  });

  panelTest('newest capture first, whatever order the rows were written in', (tester) async {
    await insertMoment(
      id: 'older',
      text: 'Yesterday',
      capturedAt: DateTime(2026, 12, 10, 9),
    );
    await insertMoment(
      id: 'newer',
      text: 'Today',
      capturedAt: DateTime(2026, 12, 11, 9),
    );

    await pumpPanel(tester);

    final newest = tester.getTopLeft(find.text('Today'));
    final oldest = tester.getTopLeft(find.text('Yesterday'));

    expect(newest.dy, lessThan(oldest.dy));
  });

  panelTest('capture time is shown in local time, to the minute', (tester) async {
    await insertMoment(
      id: 'm-9',
      text: 'At the ferry',
      capturedAt: DateTime(2026, 12, 11, 14, 5),
    );

    await pumpPanel(tester);

    expect(find.text('2026-12-11 14:05'), findsOneWidget);
  });

  panelTest('a tile opens that Moment, by its own identifier', (tester) async {
    await insertMoment(id: 'm-20', text: 'Worth a second look');

    final opened = <String>[];

    await pumpPanel(tester, onOpen: opened.add);
    await tester.tap(find.byKey(const Key('open-m-20')));
    await tester.pump();

    expect(opened, ['m-20']);
  });

  group('asking the server what it knows', () {
    /// Switches to the map.
    ///
    /// A local copy of the map group's own helper, and two bare pumps rather than `pumpAndSettle`:
    /// a tree with a map in it never settles, because the tile layer keeps asking for tiles a test
    /// will never give it.
    Future<void> showMapView(WidgetTester tester) async {
      await tester.tap(find.text('Map'));
      await tester.pump();
      await tester.pump();
    }

    panelTest('the first frame asks once, and the rows are drawn without waiting', (tester) async {
      // **Both halves matter.** The refresh exists because a published point can only be learned by
      // asking (D-78); the list exists because this device's own rows are never waiting on a
      // network. A panel that did the first at the cost of the second would have broken the promise
      // the whole feature is built on.
      await insertMoment(
        id: 'm-1',
        text: 'Drawn from SQLite',
        isQueued: false,
        syncedAt: DateTime(2026, 12, 11, 14, 6),
      );

      await pumpPanel(tester);

      expect(find.text('Drawn from SQLite'), findsOneWidget);
      expect(api.listCalls, hasLength(1));
    });

    panelTest('switching to the map and back does not ask again', (tester) async {
      // Once a session is the right frequency for a backfill. The thing it fixes does not change
      // while the app is open, and a request per tab switch is a request nobody asked for.
      await pumpPanel(tester);
      await showMapView(tester);

      await tester.tap(find.text('List'));
      await tester.pump();
      await tester.pump();

      expect(api.listCalls, hasLength(1));
    });

    panelTest('a pull over the list asks again', (tester) async {
      await insertMoment(
        id: 'm-1',
        text: 'Something to pull on',
        isQueued: false,
        syncedAt: DateTime(2026, 12, 11, 14, 6),
      );

      await pumpPanel(tester);

      await tester.fling(find.text('Something to pull on'), const Offset(0, 400), 1000);
      await tester.pumpAndSettle();

      expect(api.listCalls, hasLength(2));
    });

    panelTest('a pull works with nothing on the device at all', (tester) async {
      // The user most likely to pull: signed in on a new phone, waiting for their Moments. An empty
      // list is not scrollable, so without a scroll view that always overscrolls the gesture would
      // be refused in exactly that state.
      await pumpPanel(tester);

      expect(find.text('No Moments captured yet'), findsOneWidget);

      await tester.fling(
        find.text('No Moments captured yet'),
        const Offset(0, 400),
        1000,
      );

      await tester.pumpAndSettle();

      expect(api.listCalls, hasLength(2));
    });

    panelTest('a pull that fails says so, where the silent one does not', (tester) async {
      // A question deserves an answer even when the answer is "not now". The automatic refresh says
      // nothing on failure, because a user who did not ask does not need to be told that a backfill
      // they never knew about did not happen - their rows are as correct as they were.
      api.listFailure = StateError('no connection');

      await pumpPanel(tester);

      expect(find.textContaining('could not be checked'), findsNothing);

      await tester.fling(
        find.text('No Moments captured yet'),
        const Offset(0, 400),
        1000,
      );

      await tester.pumpAndSettle();

      expect(find.textContaining('could not be checked with the server'), findsOneWidget);
    });

    panelTest('Moments on the account but not on this device are named, not hidden',
        (tester) async {
      // **A limitation made visible rather than written down somewhere nobody reads** (I-40). A map
      // that quietly omits another phone's captures reads as "I was never there".
      api.listResult = [
        testMoment(clientMomentId: 'other-phone-1'),
        testMoment(clientMomentId: 'other-phone-2'),
      ];

      await pumpPanel(tester);
      await tester.pumpAndSettle();

      expect(
        find.textContaining('2 Moments on your account were captured on other devices'),
        findsOneWidget,
      );
    });

    panelTest('one of them is said in the singular', (tester) async {
      api.listResult = [testMoment(clientMomentId: 'other-phone-1')];

      await pumpPanel(tester);
      await tester.pumpAndSettle();

      expect(
        find.textContaining('1 Moment on your account was captured on another device'),
        findsOneWidget,
      );
    });

    panelTest('nothing is said when the account holds nothing this device lacks', (tester) async {
      await insertMoment(
        id: 'm-1',
        text: 'Mine',
        isQueued: false,
        syncedAt: DateTime(2026, 12, 11, 14, 6),
      );

      api.listResult = [testMoment(clientMomentId: 'm-1', text: 'Mine')];

      await pumpPanel(tester);
      await tester.pumpAndSettle();

      expect(find.textContaining('on your account'), findsNothing);
    });

    panelTest('the map says it too, because the map is where a gap looks like absence',
        (tester) async {
      api.listResult = [testMoment(clientMomentId: 'other-phone-1')];

      await insertMoment(
        id: 'm-1',
        text: 'Mine',
        isQueued: false,
        syncedAt: DateTime(2026, 12, 11, 14, 6),
      );

      await pumpPanel(tester);
      await showMapView(tester);

      expect(find.textContaining('on your account'), findsOneWidget);
    });
  });

  group('deleting', () {
    panelTest('asks before it does anything', (tester) async {
      await insertMoment(id: 'm-10', text: 'A mis-tap away');

      await pumpPanel(tester);
      await tester.tap(find.byKey(const Key('delete-m-10')));
      await tester.pumpAndSettle();

      expect(find.text('Delete this Moment?'), findsOneWidget);

      // Said plainly, because a deletion is the one operation the rules allow from anywhere at
      // any time and it cannot be undone.
      expect(find.textContaining('cannot be undone'), findsOneWidget);
    });

    panelTest('keeping it queues nothing', (tester) async {
      await insertMoment(id: 'm-11', text: 'Kept');

      await pumpPanel(tester);
      await tester.tap(find.byKey(const Key('delete-m-11')));
      await tester.pumpAndSettle();
      await tester.tap(find.text('Keep'));
      await tester.pumpAndSettle();

      final queued = await database.select(database.outboxEntries).get();

      expect(queued, isEmpty);
      expect(await database.select(database.capturedMoments).get(), hasLength(1));
    });

    panelTest('confirming queues the deletion and keeps the row until the server confirms',
        (tester) async {
      await insertMoment(
        id: 'm-12',
        text: 'Deleted offline',
        isQueued: false,
        syncedAt: DateTime(2026, 12, 11, 14, 6),
      );

      await pumpPanel(tester);
      await tester.tap(find.byKey(const Key('delete-m-12')));
      await tester.pumpAndSettle();
      await tester.tap(find.byKey(const Key('confirm-delete')));
      await tester.pumpAndSettle();

      final queued = await database.select(database.outboxEntries).get();

      expect(queued, hasLength(1));
      expect(queued.single.operationType, MomentOperations.momentDelete);
      expect(queued.single.idempotencyKey, MomentOperations.deleteKey('m-12'));

      // The row stays. A deletion made offline has not happened yet, and a row that vanished
      // would claim it had - the same lie as a queued Moment shown as saved, in the other
      // direction.
      expect(await database.select(database.capturedMoments).get(), hasLength(1));
    });

    panelTest('a refused Moment can still be deleted', (tester) async {
      await insertMoment(
        id: 'm-13',
        text: 'Refused and unwanted',
        isQueued: false,
        refusalCode: MomentRefusal.mediaLimitReached.code,
      );

      await pumpPanel(tester);
      await tester.tap(find.byKey(const Key('delete-m-13')));
      await tester.pumpAndSettle();
      await tester.tap(find.byKey(const Key('confirm-delete')));
      await tester.pumpAndSettle();

      final row = await database.select(database.capturedMoments).getSingle();

      // Queuing the deletion clears the refusal, because the Moment is no longer waiting to be
      // accepted - it is waiting to be gone.
      expect(row.isQueued, isTrue);
      expect(row.serverRefusalCode, isNull);
    });
  });

  /// Tests for the map half of this panel.
  ///
  /// The map itself is tested in `moment_map_test.dart` against places handed to it. What is left
  /// here is the wiring: that the toggle shows it, that it is fed from the same local table the
  /// list reads, and that tapping a pin reaches the right Moment - including the rule that a place
  /// holding one Moment opens it directly rather than opening a sheet with one row in it.
  group('the map', () {
    Future<void> showMap(WidgetTester tester) async {
      await tester.tap(find.text('Map'));
      await tester.pump();
      await tester.pump();
    }

    /// Runs out a sheet's entrance or exit animation.
    ///
    /// **Not `pumpAndSettle`, which never returns once a map is in the tree.** The tile layer keeps
    /// scheduling frames for tiles it will never be given in a test, so "settled" is a state this
    /// widget tree does not reach - the call sits there until its ten-minute timeout, and the file
    /// stalls behind it. A fixed duration is enough: the only thing being waited for is a 300 ms
    /// Material transition.
    Future<void> settleSheet(WidgetTester tester) async {
      await tester.pump();
      await tester.pump(const Duration(milliseconds: 400));
    }

    panelTest('with nothing captured the map says so rather than showing an ocean',
        (tester) async {
      await pumpPanel(tester);
      await showMap(tester);

      expect(find.text('Nothing on your map yet'), findsOneWidget);
      expect(find.byType(MomentMap), findsNothing);
    });

    panelTest('the map draws what this device holds, with no connection involved',
        (tester) async {
      // The same rows the list reads, from SQLite. Nothing in this test provides an API.
      await insertMoment(id: 'm-20', text: 'At the lake', latitude: 23.81, longitude: 90.41);
      await insertMoment(id: 'm-21', text: 'In the hills', latitude: 24.90, longitude: 91.80);

      await pumpPanel(tester);
      await showMap(tester);

      expect(find.byType(MomentMap), findsOneWidget);

      final map = tester.widget<MomentMap>(find.byType(MomentMap));

      expect(map.places, hasLength(2));
      expect(map.isOffline, isFalse);
    });

    panelTest('a pin holding one Moment opens that Moment', (tester) async {
      final opened = <String>[];

      await insertMoment(id: 'm-22', text: 'Alone here', latitude: 23.81, longitude: 90.41);

      await pumpPanel(tester, onOpen: opened.add);
      await showMap(tester);

      // The pin itself: a place holding one text Moment shows the notes icon.
      await tester.tap(find.byIcon(Icons.notes_outlined));
      await tester.pump();

      expect(opened, ['m-22']);
    });

    panelTest('a pin holding several opens a sheet listing them', (tester) async {
      await insertMoment(id: 'm-23', text: 'First here', latitude: 23.81, longitude: 90.41);
      await insertMoment(id: 'm-24', text: 'Again here', latitude: 23.81, longitude: 90.41);

      await pumpPanel(tester);
      await showMap(tester);

      await tester.tap(find.text('2'));
      await settleSheet(tester);

      expect(find.byType(CapturedPlaceSheet), findsOneWidget);
      expect(find.text('2 Moments at one place'), findsOneWidget);
      expect(find.text('First here'), findsOneWidget);
      expect(find.text('Again here'), findsOneWidget);
    });

    panelTest('the sheet says how well the place is located', (tester) async {
      await insertMoment(
        id: 'm-25',
        text: 'Indoors',
        latitude: 23.81,
        longitude: 90.41,
        accuracyMeters: 6,
      );
      await insertMoment(
        id: 'm-26',
        text: 'Indoors again',
        latitude: 23.81,
        longitude: 90.41,
        accuracyMeters: 48,
      );

      await pumpPanel(tester);
      await showMap(tester);

      await tester.tap(find.text('2'));
      await settleSheet(tester);

      // The worst fix here, because the figure is a claim about the place rather than about one
      // capture, and the honest claim is the weakest one that covers every fix.
      expect(find.textContaining('within 48 m'), findsOneWidget);
    });

    panelTest('a public place says what Globe shows of it', (tester) async {
      // The one direction in which a user of their own map is missing information: this map shows
      // the truth, and Globe shows something a kilometre away that the device cannot compute.
      await insertMoment(
        id: 'm-27',
        text: 'Shared this one',
        latitude: 23.81,
        longitude: 90.41,
        visibility: MomentVisibility.public,
      );
      await insertMoment(id: 'm-28', text: 'Kept this one', latitude: 23.81, longitude: 90.41);

      await pumpPanel(tester);
      await showMap(tester);

      await tester.tap(find.text('2'));
      await settleSheet(tester);

      expect(find.textContaining('up to about a kilometre away'), findsOneWidget);
    });

    panelTest('a private place says nothing about Globe', (tester) async {
      await insertMoment(id: 'm-29', text: 'Mine', latitude: 23.81, longitude: 90.41);
      await insertMoment(id: 'm-30', text: 'Also mine', latitude: 23.81, longitude: 90.41);

      await pumpPanel(tester);
      await showMap(tester);

      await tester.tap(find.text('2'));
      await settleSheet(tester);

      expect(find.textContaining('kilometre'), findsNothing);
    });

    panelTest('opening from the sheet closes it and opens the Moment', (tester) async {
      final opened = <String>[];

      await insertMoment(id: 'm-31', text: 'One', latitude: 23.81, longitude: 90.41);
      await insertMoment(id: 'm-32', text: 'Two', latitude: 23.81, longitude: 90.41);

      await pumpPanel(tester, onOpen: opened.add);
      await showMap(tester);

      await tester.tap(find.text('2'));
      await settleSheet(tester);

      await tester.tap(find.byKey(const Key('open-m-32')));
      await settleSheet(tester);

      expect(opened, ['m-32']);
      expect(find.byType(CapturedPlaceSheet), findsNothing);
    });

    panelTest('the camera is still offered on the map', (tester) async {
      // The one control that must be reachable from either view: a map is where a user notices a
      // place they have nothing at.
      await insertMoment(id: 'm-33', text: 'Here', latitude: 23.81, longitude: 90.41);

      await pumpPanel(tester);
      await showMap(tester);

      expect(find.byKey(const Key('open-capture')), findsOneWidget);
    });

    panelTest('going back to the list shows the list again', (tester) async {
      await insertMoment(id: 'm-34', text: 'Back to the list', latitude: 23.81, longitude: 90.41);

      await pumpPanel(tester);
      await showMap(tester);

      await tester.tap(find.text('List'));
      await tester.pump();
      await tester.pump();

      expect(find.byType(MomentMap), findsNothing);
      expect(find.text('Back to the list'), findsOneWidget);
    });

    /// What the sheet says about Globe (I-39, D-78).
    ///
    /// **Four cases and three different sentences**, because "is public" and "has published" are
    /// different questions about the same place: a place publishes the first time anything at it
    /// becomes public and never un-publishes (D-73). A single notice covering all of them would
    /// either over-claim for a private place or under-claim for a published one.
    group('what the sheet says about Globe', () {
      Future<void> openPlace(WidgetTester tester) async {
        await tester.tap(find.text('2'));
        await settleSheet(tester);
      }

      panelTest('a published public place says where, and how far', (tester) async {
        // 0.0045 degrees of latitude is about 500 m, which is the figure only an owner can be told.
        await insertMoment(
          id: 'm-40',
          text: 'Shared',
          visibility: MomentVisibility.public,
          latitude: 23.8100,
          longitude: 90.4100,
          publicLatitude: 23.8145,
          publicLongitude: 90.4100,
        );
        await insertMoment(
          id: 'm-41',
          text: 'Shared again',
          visibility: MomentVisibility.public,
          latitude: 23.8100,
          longitude: 90.4100,
          publicLatitude: 23.8145,
          publicLongitude: 90.4100,
        );

        await pumpPanel(tester);
        await showMap(tester);
        await openPlace(tester);

        expect(find.textContaining('for everybody else'), findsOneWidget);
        expect(find.textContaining('500 m from where you really were'), findsOneWidget);
      });

      panelTest('a place private again says the point did not go with it', (tester) async {
        // The disclosure a user would not guess, and the reason this is worth a different sentence
        // rather than silence.
        await insertMoment(
          id: 'm-42',
          text: 'Was shared',
          latitude: 23.8100,
          longitude: 90.4100,
          publicLatitude: 23.8145,
          publicLongitude: 90.4100,
        );
        await insertMoment(
          id: 'm-43',
          text: 'Also was shared',
          latitude: 23.8100,
          longitude: 90.4100,
          publicLatitude: 23.8145,
          publicLongitude: 90.4100,
        );

        await pumpPanel(tester);
        await showMap(tester);
        await openPlace(tester);

        expect(find.textContaining('Nothing here is public now'), findsOneWidget);
        expect(find.textContaining('never goes away'), findsOneWidget);
      });

      panelTest('a public place not yet told says that, not where', (tester) async {
        // A Moment captured offline. The app cannot compute the point and does not pretend to.
        await insertMoment(
          id: 'm-44',
          text: 'Queued and public',
          visibility: MomentVisibility.public,
          latitude: 23.81,
          longitude: 90.41,
        );
        await insertMoment(
          id: 'm-45',
          text: 'Also queued',
          visibility: MomentVisibility.public,
          latitude: 23.81,
          longitude: 90.41,
        );

        await pumpPanel(tester);
        await showMap(tester);
        await openPlace(tester);

        expect(find.textContaining('up to about a kilometre away'), findsOneWidget);
        expect(find.textContaining('from where you really were'), findsNothing);
      });

      panelTest('a place that has never published says nothing about Globe', (tester) async {
        await insertMoment(id: 'm-46', text: 'Mine', latitude: 23.81, longitude: 90.41);
        await insertMoment(id: 'm-47', text: 'Also mine', latitude: 23.81, longitude: 90.41);

        await pumpPanel(tester);
        await showMap(tester);
        await openPlace(tester);

        // Most places. A notice on every one of them would be noise that teaches nobody anything.
        expect(find.textContaining('Globe'), findsNothing);
        expect(find.textContaining('kilometre'), findsNothing);
      });
    });
  });
}
