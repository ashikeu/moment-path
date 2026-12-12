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
import 'package:moment_path/features/moments/presentation/moment_panel.dart';
import 'package:moment_path/features/moments/state/moment_providers.dart';

/// Tests for Your Moment: the list of what this device has captured.
///
/// The panel's whole job is to be honest about where a Moment stands (M-08), and the three states
/// it has to tell apart are the subject of most of what follows. A tile that showed a queued
/// Moment as saved would be the one failure the approved rules name explicitly, and it is the kind
/// of mistake that is invisible on a developer's machine, where the upload always succeeds.
void main() {
  late Directory mediaRoot;
  late AppDatabase database;

  setUp(() {
    mediaRoot = Directory.systemTemp.createTempSync('moment_panel_media');
    database = AppDatabase(NativeDatabase.memory());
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
  }) async {
    await database.into(database.capturedMoments).insert(
          CapturedMomentsCompanion.insert(
            clientMomentId: id,
            capturedAt: capturedAt ?? DateTime(2026, 12, 11, 14, 5),
            latitude: 23.8103,
            longitude: 90.4125,
            accuracyMeters: 8,
            visibility: visibility,
            momentText: Value(text),
            mediaKind: Value(mediaKind),
            mediaPath: Value(mediaPath),
            isQueued: Value(isQueued),
            syncedAt: Value(syncedAt),
            serverRefusalCode: Value(refusalCode),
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
      await body(tester);

      await tester.pumpWidget(const SizedBox.shrink());

      // A duration, not a bare pump: `pump()` with no argument schedules a frame without
      // advancing the fake clock, so a zero-duration timer stays exactly as pending as it was.
      await tester.pump(const Duration(milliseconds: 1));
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
}
