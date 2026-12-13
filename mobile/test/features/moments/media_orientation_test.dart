import 'package:drift/drift.dart' show Value;
import 'package:drift/native.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:moment_path/data/local/app_database.dart';
import 'package:moment_path/features/moments/data/captured_moment_media.dart';
import 'package:moment_path/features/moments/domain/moment.dart';

/// Tests for the orientation the device gets instead of an EXIF tag.
///
/// **Short, and here because the alternative to this field is a sideways photograph.** The server
/// destroys a photograph's metadata as it arrives (M-06), which takes the orientation tag with the
/// coordinate, so a downloaded JPEG carries the pixels in sensor order and nothing that says which
/// way up they go. The value has to survive the wire, the row and a schema that did not have a
/// column for it - and the failure mode at every step is silent.
void main() {
  group('reading it off the wire', () {
    test('takes each name the server publishes', () {
      expect(MediaOrientation.fromWire('normal'), MediaOrientation.normal);
      expect(MediaOrientation.fromWire('rotate90'), MediaOrientation.rotate90);
      expect(MediaOrientation.fromWire('rotate180'), MediaOrientation.rotate180);
      expect(MediaOrientation.fromWire('rotate270'), MediaOrientation.rotate270);
      expect(MediaOrientation.fromWire('flipHorizontal'), MediaOrientation.flipHorizontal);
      expect(MediaOrientation.fromWire('flipVertical'), MediaOrientation.flipVertical);
      expect(MediaOrientation.fromWire('transpose'), MediaOrientation.transpose);
      expect(MediaOrientation.fromWire('transverse'), MediaOrientation.transverse);
    });

    test('reads anything it does not know as no rotation', () {
      // A name this build has never heard of means a newer server, and the safe answer is to
      // leave the photograph alone. Guessing would turn a correct picture sideways, which is
      // worse than showing an unrotated one.
      for (final value in <Object?>[null, '', 'rotate45', 6, true]) {
        expect(MediaOrientation.fromWire(value), MediaOrientation.normal);
      }
    });

    test('is read out of the media object, not invented by it', () {
      final media = MomentMedia.fromJson(const {
        'kind': 'photo',
        'contentType': 'image/jpeg',
        'byteSize': 2048,
        'uploadTier': 'free',
        'orientation': 'rotate270',
        'storedAt': '2026-12-12T10:00:00Z',
        'updatedAt': '2026-12-12T10:00:00Z',
      });

      expect(media!.orientation, MediaOrientation.rotate270);
    });

    test('a response with no orientation at all still parses', () {
      // Older servers, and every video. Absence is a value here, not a missing field.
      final media = MomentMedia.fromJson(const {
        'kind': 'video',
        'contentType': 'video/mp4',
        'byteSize': 4096,
        'durationSeconds': 7.4,
        'uploadTier': 'free',
        'storedAt': '2026-12-12T10:00:00Z',
        'updatedAt': '2026-12-12T10:00:00Z',
      });

      expect(media!.orientation, MediaOrientation.normal);
      expect(media.duration, const Duration(milliseconds: 7400));
    });
  });

  group('what a surface does with it', () {
    test('the quarter turns are the ones RotatedBox wants', () {
      expect(MediaOrientation.normal.quarterTurns, 0);
      expect(MediaOrientation.rotate90.quarterTurns, 1);
      expect(MediaOrientation.rotate180.quarterTurns, 2);
      expect(MediaOrientation.rotate270.quarterTurns, 3);
    });

    test('a mirrored orientation still states its rotation', () {
      // Transpose is a mirror *and* a quarter turn. Treating it as only one of the two is the
      // mistake this pair of getters exists to make impossible.
      expect(MediaOrientation.transpose.quarterTurns, 1);
      expect(MediaOrientation.transpose.isMirrored, isTrue);
      expect(MediaOrientation.rotate90.isMirrored, isFalse);
    });

    test('the quarter turns are the ones that exchange width and height', () {
      for (final orientation in MediaOrientation.values) {
        expect(orientation.swapsDimensions, orientation.quarterTurns.isOdd);
      }
    });
  });

  group('reading it off a local row', () {
    late AppDatabase database;

    setUp(() => database = AppDatabase(NativeDatabase.memory()));
    tearDown(() => database.close());

    Future<CapturedMoment> rowWith(int? stored) async {
      await database.into(database.capturedMoments).insert(
            CapturedMomentsCompanion.insert(
              clientMomentId: 'm-1',
              capturedAt: DateTime.utc(2026, 12, 12, 10),
              latitude: 23.8103,
              longitude: 90.4125,
              accuracyMeters: 8,
              visibility: MomentVisibility.onlyMe,
              mediaKind: const Value(MomentMediaKind.photo),
              mediaOrientation: Value(stored),
              createdAt: DateTime.utc(2026, 12, 12, 10),
            ),
          );

      return (database.select(database.capturedMoments)).getSingle();
    }

    test('returns what the server said', () async {
      final row = await rowWith(MediaOrientation.rotate90.index);

      expect(row.orientation, MediaOrientation.rotate90);
    });

    test('a row no server answer has reached yet reads as no rotation', () async {
      // Two real cases: a Moment still in the queue, and one captured before schema 4 added the
      // column. Neither is an error, and neither may turn a photograph.
      final row = await rowWith(null);

      expect(row.orientation, MediaOrientation.normal);
    });

    test('a stored number outside the range reads as no rotation', () async {
      // Defensive rather than expected. The alternative is a range error thrown while building a
      // screen, from a value a future schema change could introduce.
      for (final stored in [-1, 8, 9999]) {
        final row = await rowWith(stored);

        expect(row.orientation, MediaOrientation.normal);

        await database.delete(database.capturedMoments).go();
      }
    });
  });
}
