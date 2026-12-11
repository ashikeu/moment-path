import 'dart:convert';

/// The operation types this feature puts in the shared outbox.
///
/// Strings rather than an enum because they are persisted and read back by a possibly newer
/// build: an enum value renamed in Dart would stop matching rows already queued on a user's
/// device, and a string constant cannot.
abstract final class MomentOperations {
  /// A capture waiting to be sent. Carries the identifier, not the content.
  static const String momentCreate = 'moment_create';

  /// A deletion waiting to be sent.
  static const String momentDelete = 'moment_delete';

  static const List<String> all = [momentCreate, momentDelete];

  /// The outbox key for a capture.
  ///
  /// Derived from the Moment's own identifier, so enqueuing the same capture twice leaves one
  /// entry. Prefixed by operation because a capture and a deletion of the same Moment are two
  /// different pieces of work that must both be able to be queued - a Moment captured offline and
  /// then deleted before it ever uploaded is a real sequence, and the two entries have to stay
  /// distinct and stay in order.
  static String captureKey(String clientMomentId) =>
      '$momentCreate:$clientMomentId';

  static String deleteKey(String clientMomentId) =>
      '$momentDelete:$clientMomentId';
}

/// Builds the queued payloads for Moment operations.
///
/// **A queued payload holds the Moment's identifier and nothing else, which is the opposite of
/// what the tracking payloads do, and the difference is deliberate.** A location batch is frozen
/// at enqueue time because re-reading the database later would quietly include fixes recorded
/// after the batch was formed. A Moment is a single row the user can still edit from the capture
/// screen while it waits, so the queue reads it at send time and sends what it says now. Freezing
/// it would mean uploading a caption the user had already corrected.
///
/// It also means no coordinates and no caption are written into the outbox table. They are
/// already in `captured_moments`, in the app's private database; copying them into a second row
/// would be two places to get a deletion right.
abstract final class MomentPayloads {
  static Map<String, dynamic> capture({required String clientMomentId}) => {
        'clientMomentId': clientMomentId,
      };

  static String encode(Map<String, dynamic> payload) => jsonEncode(payload);
}
