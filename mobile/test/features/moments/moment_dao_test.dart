import 'package:drift/native.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:moment_path/core/privacy/published_coordinate.dart';
import 'package:moment_path/data/local/app_database.dart';
import 'package:moment_path/data/local/dao/outbox_dao.dart';
import 'package:moment_path/features/moments/data/moment_dao.dart';
import 'package:moment_path/features/moments/data/moment_payloads.dart';
import 'package:moment_path/features/moments/domain/moment.dart';

/// Tests for the on-device Moment store.
///
/// The properties asserted here are the ones the product promises about captured data: a Moment
/// and its queue entry exist together or not at all, a retry does not disturb a Moment the server
/// already has, a refused Moment is kept rather than discarded, and nothing on this device claims
/// to be delivered until the server has said so.
void main() {
  late AppDatabase database;
  late OutboxDao outbox;
  late MomentDao dao;

  final capturedAt = DateTime.utc(2026, 12, 11, 9);
  final now = DateTime.utc(2026, 12, 11, 9, 0, 30);

  setUp(() {
    database = AppDatabase(NativeDatabase.memory());
    outbox = OutboxDao(database);
    dao = MomentDao(database, outbox);
  });

  tearDown(() async {
    await database.close();
  });

  Future<void> capture({
    String id = 'm1',
    String? text = 'A quiet afternoon.',
    MomentMediaKind? mediaKind,
    String? mediaPath,
    int? byteSize,
    Duration? duration,
    DateTime? at,
  }) {
    return dao.enqueueCapture(
      clientMomentId: id,
      capturedAt: at ?? capturedAt,
      latitude: 23.8103,
      longitude: 90.4125,
      accuracyMeters: 8,
      isMocked: false,
      visibility: MomentVisibility.onlyMe,
      now: now,
      text: text,
      mediaKind: mediaKind,
      mediaPath: mediaPath,
      mediaByteSize: byteSize,
      mediaDuration: duration,
    );
  }

  test('a capture is stored and queued together', () async {
    await capture(mediaKind: MomentMediaKind.photo, mediaPath: '/media/m1.jpg');

    final stored = await dao.find('m1');

    expect(stored, isNotNull);
    expect(stored!.momentText, 'A quiet afternoon.');
    expect(stored.mediaPath, '/media/m1.jpg');
    expect(stored.isQueued, isTrue);

    // Queued is not delivered, and nothing here pretends otherwise.
    expect(stored.syncedAt, isNull);

    final queued = await outbox.dueEntries(now: now);

    expect(queued.single.operationType, MomentOperations.momentCreate);
    expect(queued.single.idempotencyKey, MomentOperations.captureKey('m1'));
  });

  test('the stored text is normalised and counted on the way in', () async {
    await capture(text: '  First line   \n\n\n\nSecond line  ');

    final stored = (await dao.find('m1'))!;

    expect(stored.momentText, 'First line\n\nSecond line');

    // The count is of the stored text, so the number in a list and the number the server
    // enforced are the same number.
    expect(stored.textGraphemeLength, 'First line\n\nSecond line'.length);
  });

  test('whitespace-only text is stored as no text at all', () async {
    await capture(
      text: '   \n  ',
      mediaKind: MomentMediaKind.photo,
      mediaPath: '/media/m1.jpg',
    );

    final stored = (await dao.find('m1'))!;

    expect(stored.momentText, isNull);
    expect(stored.textGraphemeLength, 0);
  });

  test('capturing the same identifier twice leaves one Moment and one entry', () async {
    await capture();
    await capture(text: 'A different caption.');

    final stored = (await dao.find('m1'))!;

    // The first write wins. A retry is a retry, not an edit, and treating it as one would let a
    // duplicated request rewrite what the user actually captured.
    expect(stored.momentText, 'A quiet afternoon.');
    expect((await outbox.dueEntries(now: now)).length, 1);
  });

  test('a retry does not send a Moment the server has already confirmed', () async {
    await capture();
    await dao.markSynced(clientMomentId: 'm1', syncedAt: now);

    await capture();

    final stored = (await dao.find('m1'))!;

    // The row keeps its confirmation. Resetting it here would put a stored Moment back in the
    // queue, and on a video that is 64 MiB of pointless upload.
    expect(stored.syncedAt, isNotNull);
    expect(stored.isQueued, isFalse);
  });

  test('marking synced writes back what the server measured', () async {
    await capture(mediaKind: MomentMediaKind.video, mediaPath: '/media/m1.mp4');

    await dao.markSynced(
      clientMomentId: 'm1',
      syncedAt: now,
      mediaByteSize: 4096,
      mediaDuration: const Duration(milliseconds: 14500),
    );

    final stored = (await dao.find('m1'))!;

    expect(stored.mediaByteSize, 4096);
    expect(stored.mediaDurationMs, 14500);
    expect(stored.syncedAt, now);
    expect(stored.serverRefusalCode, isNull);
  });

  test('marking synced without measurements leaves the existing ones alone', () async {
    await capture(
      mediaKind: MomentMediaKind.photo,
      mediaPath: '/media/m1.jpg',
      byteSize: 1234,
    );

    await dao.markSynced(clientMomentId: 'm1', syncedAt: now);

    // The device's own measurement survives. Writing null over it would lose the one number a
    // list needs to show a size for a Moment captured offline.
    expect((await dao.find('m1'))!.mediaByteSize, 1234);
  });

  test('a refused Moment is kept, with its file and its reason', () async {
    await capture(mediaKind: MomentMediaKind.photo, mediaPath: '/media/m1.jpg');

    await dao.markRefused(clientMomentId: 'm1', code: 'rewarded_ad_required');

    final stored = (await dao.find('m1'))!;

    // Nothing is discarded. A photo refused because the place is full is still the user's photo.
    expect(stored.mediaPath, '/media/m1.jpg');
    expect(stored.serverRefusalCode, 'rewarded_ad_required');
    expect(stored.syncedAt, isNull);
    expect(stored.isQueued, isFalse);
  });

  test('a later success clears an earlier refusal', () async {
    await capture();
    await dao.markRefused(clientMomentId: 'm1', code: 'rewarded_ad_required');
    await dao.markSynced(clientMomentId: 'm1', syncedAt: now);

    expect((await dao.find('m1'))!.serverRefusalCode, isNull);
  });

  test('a deletion is queued and the Moment stays until the server confirms', () async {
    await capture(mediaKind: MomentMediaKind.photo, mediaPath: '/media/m1.jpg');
    await dao.markSynced(clientMomentId: 'm1', syncedAt: now);

    await dao.enqueueDeletion(clientMomentId: 'm1', now: now);

    // Still here, and visibly in flight. A deletion made offline has not happened yet, and
    // showing it as done would be the same lie as showing a capture as delivered.
    expect((await dao.find('m1'))!.isQueued, isTrue);

    final queued = await outbox.dueEntries(now: now);

    expect(queued.map((entry) => entry.operationType), [
      MomentOperations.momentCreate,
      MomentOperations.momentDelete,
    ]);
  });

  test('a capture and a deletion of one Moment are two distinct entries', () async {
    // The sequence that would break a key derived from the identifier alone: captured offline,
    // then deleted before it ever uploaded. Both have to be queued, and in order.
    await capture();
    await dao.enqueueDeletion(clientMomentId: 'm1', now: now);

    final keys = (await outbox.dueEntries(now: now))
        .map((entry) => entry.idempotencyKey)
        .toList();

    expect(keys, [
      MomentOperations.captureKey('m1'),
      MomentOperations.deleteKey('m1'),
    ]);
  });

  test('deleting locally reports the file that needs removing', () async {
    await capture(mediaKind: MomentMediaKind.photo, mediaPath: '/media/m1.jpg');

    expect(await dao.deleteLocal('m1'), '/media/m1.jpg');
    expect(await dao.find('m1'), isNull);

    // And deleting what is already gone reports nothing rather than failing: every caller is a
    // cleanup path.
    expect(await dao.deleteLocal('m1'), isNull);
  });

  test('the list is newest capture first, whatever order the rows were written in', () async {
    await capture(id: 'older', at: capturedAt.subtract(const Duration(hours: 2)));
    await capture(id: 'newest', at: capturedAt);
    await capture(id: 'middle', at: capturedAt.subtract(const Duration(hours: 1)));

    final listed = await dao.watchRecent().first;

    // Ordered by when it happened, not by when it was written, so a Moment that waited two days
    // in the queue still appears where it belongs in the user's day.
    expect(
      listed.map((moment) => moment.clientMomentId),
      ['newest', 'middle', 'older'],
    );
  });

  test('the unsynced list holds exactly what this device is still carrying', () async {
    await capture(id: 'sent');
    await capture(id: 'waiting', at: capturedAt.add(const Duration(minutes: 1)));
    await capture(id: 'refused', at: capturedAt.add(const Duration(minutes: 2)));

    await dao.markSynced(clientMomentId: 'sent', syncedAt: now);
    await dao.markRefused(clientMomentId: 'refused', code: 'media_limit_reached');

    final unsynced = await dao.watchUnsynced().first;

    // A refused Moment is still on this device, so it still counts as carried. Leaving it out
    // would let the app report "everything uploaded" while holding a photo it never sent.
    expect(
      unsynced.map((moment) => moment.clientMomentId),
      ['waiting', 'refused'],
    );
  });

  /// Tests for the published point arriving and never leaving (I-39, D-78).
  ///
  /// **The rule worth writing down: this is the one field that is never written as null.** Every
  /// other column on `applyServerState` is set from the server's answer *including* its nulls,
  /// because a caption or a file the owner deleted has to come back as absent. A published point
  /// cannot be deleted - a place publishes once and never un-publishes (D-73) - so "the server did
  /// not mention one" means the place has never published, and overwriting a point the row already
  /// holds with null would be the app forgetting a disclosure that still stands.
  group('what Globe published', () {
    final publishedAt = DateTime.utc(2026, 12, 13, 8);

    final point = PublicPoint(
      latitude: 23.8145,
      longitude: 90.4100,
      radiusMeters: PublishedCoordinate.maxErrorMeters,
      publishedAt: publishedAt,
    );

    test('a confirmation that carries a point stores it', () async {
      await capture();

      await dao.markSynced(
        clientMomentId: 'm1',
        syncedAt: now,
        publicPoint: point,
      );

      final stored = (await dao.find('m1'))!;

      expect(stored.publicLatitude, 23.8145);
      expect(stored.publicLongitude, 90.4100);
      expect(stored.publicPublishedAt, publishedAt);
    });

    test('a confirmation that carries none leaves the row as it was', () async {
      await capture();

      await dao.markSynced(clientMomentId: 'm1', syncedAt: now);

      expect((await dao.find('m1'))!.publicLatitude, isNull);
    });

    test('a later confirmation with no point does not erase one', () async {
      // The sequence that would otherwise lose it: a place publishes, then a caption is rewritten
      // and the row is confirmed again. The second answer says nothing about publishing because
      // nothing about publishing changed.
      await capture();

      await dao.markSynced(
        clientMomentId: 'm1',
        syncedAt: now,
        publicPoint: point,
      );

      await dao.markSynced(clientMomentId: 'm1', syncedAt: now);

      expect((await dao.find('m1'))!.publicLatitude, 23.8145);
    });

    test('an edit that mentions no point does not erase one either', () async {
      // `applyServerState` writes nulls deliberately everywhere else, which is exactly why this
      // one field had to be excepted from its own rule.
      await capture();

      await dao.markSynced(
        clientMomentId: 'm1',
        syncedAt: now,
        publicPoint: point,
      );

      await dao.applyServerState(
        clientMomentId: 'm1',
        visibility: MomentVisibility.onlyMe,
        syncedAt: now,
        text: 'Rewritten, and no longer public.',
      );

      final stored = (await dao.find('m1'))!;

      // Made private, and still published. That pairing is the whole of D-73 in one row.
      expect(stored.visibility, MomentVisibility.onlyMe);
      expect(stored.publicLatitude, 23.8145);
    });

    test('an edit that carries a point writes it', () async {
      // The visibility change is the first answer a Moment made public after capture ever gets.
      await capture();

      await dao.applyServerState(
        clientMomentId: 'm1',
        visibility: MomentVisibility.public,
        syncedAt: now,
        text: 'Now public.',
        publicPoint: point,
      );

      expect((await dao.find('m1'))!.publicLatitude, 23.8145);
    });
  });
}
