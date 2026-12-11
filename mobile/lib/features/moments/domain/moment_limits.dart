/// The Moment limits, as this app understands them.
///
/// **Every one of these is also enforced on the server, and the server's answer is the one that
/// counts.** These exist so a screen can tell the truth before a request is made - a counter that
/// shows how much room is left, a capture button that says an ad is needed rather than offering a
/// camera that will be refused - not so the client can decide anything.
///
/// Repeating a number in two places is a real cost, and the alternative was worse. A client that
/// asked the server what the limits are would need a round trip before it could draw a text field,
/// which is exactly the moment a phone is least likely to have a connection. The honest position
/// is to duplicate the figures, say plainly that they are a copy, and keep the authority on the
/// server where it cannot be edited by anybody holding the phone.
abstract final class MomentLimits {
  /// Two Moments within this distance of each other are at the same place (D-49).
  static const double sameLocationRadiusMeters = 100;

  /// Free media uploads per place. Spent once, and never refilled (D-49).
  static const int freeMediaUploadsPerLocation = 2;

  /// The most media that may be stored at one place. No ad lifts this.
  static const int maxStoredMediaPerLocation = 5;

  /// The text limit, in **grapheme clusters** - what a reader calls characters (D-51).
  static const int maxTextGraphemes = 2000;

  static const Duration maxVideoDuration = Duration(seconds: 15);

  static const int maxPhotoBytes = 12 * 1024 * 1024;

  static const int maxVideoBytes = 64 * 1024 * 1024;
}
