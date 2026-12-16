import '../../../core/privacy/published_coordinate.dart';
import 'moment_limits.dart';

/// Who may see a Moment.
///
/// The wire values are the server's contract strings. [fromWire] falls back to [onlyMe] for a
/// value this build does not know, which is the only safe direction to fail in: a future server
/// adding a visibility must not cause an older app to show a Moment more widely than its owner
/// chose.
enum MomentVisibility {
  onlyMe('onlyMe'),
  earthMate('earthMate'),
  public('public');

  const MomentVisibility(this.wire);

  final String wire;

  static MomentVisibility fromWire(Object? value) =>
      switch (value) {
        'onlyMe' => MomentVisibility.onlyMe,
        'earthMate' => MomentVisibility.earthMate,
        'public' => MomentVisibility.public,
        _ => MomentVisibility.onlyMe,
      };
}

enum MomentMediaKind {
  photo('photo'),
  video('video');

  const MomentMediaKind(this.wire);

  final String wire;

  String get contentType =>
      this == MomentMediaKind.photo ? 'image/jpeg' : 'video/mp4';

  /// The extension the server will give the stored file. Used for the local pending copy too, so
  /// a queued file and the one eventually stored are the same shape.
  String get fileExtension => this == MomentMediaKind.photo ? 'jpg' : 'mp4';

  int get maxBytes => this == MomentMediaKind.photo
      ? MomentLimits.maxPhotoBytes
      : MomentLimits.maxVideoBytes;

  static MomentMediaKind? fromWire(Object? value) => switch (value) {
        'photo' => MomentMediaKind.photo,
        'video' => MomentMediaKind.video,
        _ => null,
      };
}

/// What an upload at a place would cost.
enum MediaUploadVerdict {
  /// Within the free tier: no ad.
  free,

  /// Permitted, but a rewarded ad has to be watched and verified first.
  requiresAd,

  /// Refused. The place holds the maximum, and no ad lifts that.
  atCapacity;

  static MediaUploadVerdict fromWire(Object? value) => switch (value) {
        'free' => MediaUploadVerdict.free,
        'requiresAd' => MediaUploadVerdict.requiresAd,
        'atCapacity' => MediaUploadVerdict.atCapacity,

        // An unknown verdict is treated as the most restrictive one. Guessing "free" would offer
        // a camera button for an upload the server will refuse.
        _ => MediaUploadVerdict.atCapacity,
      };
}

/// Which tier paid for a file that is already stored.
enum MediaUploadTier {
  free,
  rewardedAd;

  static MediaUploadTier fromWire(Object? value) =>
      value == 'rewardedAd' ? MediaUploadTier.rewardedAd : MediaUploadTier.free;
}

/// Which way a stored photograph has to be turned to be shown the right way up.
///
/// **This exists on the device because the file no longer says it.** The server destroys a
/// photograph's metadata as it arrives (M-06), which takes the EXIF orientation tag with it - so
/// `Image.file` on a *downloaded* photograph has nothing to read and shows the pixels the way the
/// sensor recorded them. For a phone held upright that is on its side.
///
/// A locally captured file is a different case and needs none of this: it is the camera's own file,
/// with its EXIF intact, and the server's copy is the one that was cleaned.
///
/// Named for the action rather than for the EXIF number, matching the wire contract.
enum MediaOrientation {
  normal,
  flipHorizontal,
  rotate180,
  flipVertical,
  transpose,
  rotate90,
  transverse,
  rotate270;

  static MediaOrientation fromWire(Object? value) => switch (value) {
        'flipHorizontal' => MediaOrientation.flipHorizontal,
        'rotate180' => MediaOrientation.rotate180,
        'flipVertical' => MediaOrientation.flipVertical,
        'transpose' => MediaOrientation.transpose,
        'rotate90' => MediaOrientation.rotate90,
        'transverse' => MediaOrientation.transverse,
        'rotate270' => MediaOrientation.rotate270,

        // Anything unrecognised reads as no rotation, which is what a decoder assumes about a file
        // that says nothing. Guessing would turn correct photographs sideways.
        _ => MediaOrientation.normal,
      };

  /// The clockwise quarter turns to apply, which is what `RotatedBox` wants.
  int get quarterTurns => switch (this) {
        MediaOrientation.rotate90 || MediaOrientation.transpose => 1,
        MediaOrientation.rotate180 || MediaOrientation.flipVertical => 2,
        MediaOrientation.rotate270 || MediaOrientation.transverse => 3,
        _ => 0,
      };

  /// Whether the pixels are mirrored as well as turned.
  bool get isMirrored => switch (this) {
        MediaOrientation.flipHorizontal ||
        MediaOrientation.flipVertical ||
        MediaOrientation.transpose ||
        MediaOrientation.transverse =>
          true,
        _ => false,
      };

  /// Whether showing this correctly exchanges width and height.
  bool get swapsDimensions => quarterTurns.isOdd;
}

/// What the next upload at a place would cost, as the server reported it.
///
/// Advice for a screen, never a permission. The server re-decides every limit on the request that
/// would spend it, so an allowance held from a minute ago cannot authorise anything - it can only
/// stop the app from offering something that is going to be refused.
class MomentAllowance {
  const MomentAllowance({
    required this.locationId,
    required this.nextUpload,
    required this.nextReplacement,
    required this.freeUploadsRemaining,
    required this.storedMediaCount,
    required this.capacityRemaining,
    required this.radiusMeters,
  });

  /// Null when no anchor is near, which means the whole allowance is intact.
  final String? locationId;

  final MediaUploadVerdict nextUpload;

  /// Swapping the file on an existing Moment, which is never refused for capacity: somebody
  /// holding five files at a place cannot add a sixth at any price but may always replace one.
  final MediaUploadVerdict nextReplacement;

  final int freeUploadsRemaining;
  final int storedMediaCount;
  final int capacityRemaining;
  final double radiusMeters;

  /// The allowance to assume when the server has not been asked yet.
  ///
  /// Optimistic on purpose, and safe because it decides nothing: the app offers the camera, and if
  /// the place turns out to be spent the capture is refused with a code that says so. The opposite
  /// default would hide the camera from a user who has never captured anything, which is wrong far
  /// more often.
  static const MomentAllowance unknown = MomentAllowance(
    locationId: null,
    nextUpload: MediaUploadVerdict.free,
    nextReplacement: MediaUploadVerdict.free,
    freeUploadsRemaining: MomentLimits.freeMediaUploadsPerLocation,
    storedMediaCount: 0,
    capacityRemaining: MomentLimits.maxStoredMediaPerLocation,
    radiusMeters: MomentLimits.sameLocationRadiusMeters,
  );

  static MomentAllowance fromJson(Map<String, dynamic> json) => MomentAllowance(
        locationId: json['locationId'] is String ? json['locationId'] as String : null,
        nextUpload: MediaUploadVerdict.fromWire(json['nextUpload']),
        nextReplacement: MediaUploadVerdict.fromWire(json['nextReplacement']),
        freeUploadsRemaining: _readInt(json['freeUploadsRemaining']),
        storedMediaCount: _readInt(json['storedMediaCount']),
        capacityRemaining: _readInt(json['capacityRemaining']),
        radiusMeters: _readDouble(
          json['radiusMeters'],
          MomentLimits.sameLocationRadiusMeters,
        ),
      );
}

/// A Moment's file, as the server describes it.
///
/// There is no URL here, because the server does not publish one: the bytes are read from
/// `/api/v1/moments/{id}/media` with the session's token (D-53, D-66). A client that wanted a
/// shareable link would be asking for a path that works without one.
class MomentMedia {
  const MomentMedia({
    required this.kind,
    required this.contentType,
    required this.byteSize,
    required this.duration,
    required this.uploadTier,
    required this.orientation,
    required this.storedAt,
    required this.updatedAt,
  });

  final MomentMediaKind kind;
  final String contentType;

  /// The size of the file **after** the server stripped its metadata, which is what a download
  /// will actually be. Smaller than what the device sent, by however much EXIF the camera wrote.
  final int byteSize;

  /// Null for a photo. Measured by the server from the file itself, never declared by the device.
  final Duration? duration;

  final MediaUploadTier uploadTier;

  /// Which way to turn a *downloaded* photograph. Always [MediaOrientation.normal] for a video,
  /// whose rotation is part of its track rather than metadata.
  final MediaOrientation orientation;
  final DateTime storedAt;
  final DateTime updatedAt;

  static MomentMedia? fromJson(Object? value) {
    if (value is! Map) {
      return null;
    }

    final kind = MomentMediaKind.fromWire(value['kind']);

    if (kind == null) {
      return null;
    }

    final seconds = value['durationSeconds'];

    return MomentMedia(
      kind: kind,
      contentType:
          value['contentType'] is String ? value['contentType'] as String : kind.contentType,
      byteSize: _readInt(value['byteSize']),
      duration: seconds is num
          ? Duration(milliseconds: (seconds * 1000).round())
          : null,
      uploadTier: MediaUploadTier.fromWire(value['uploadTier']),
      orientation: MediaOrientation.fromWire(value['orientation']),
      storedAt: _readTime(value['storedAt']),
      updatedAt: _readTime(value['updatedAt']),
    );
  }
}

/// What Globe shows of a Moment's place, as the server reports it to the owner (I-39, D-78).
///
/// **The only approximated coordinate this app ever receives alongside the exact one.** Everywhere
/// else that pairing would be the leak A-01 exists to prevent; here the recipient is the person both
/// numbers describe, and the pair is the answer to "what did you tell everybody else?".
///
/// It belongs to the *place*, not the Moment (D-72), so every Moment at one anchor reports the
/// identical point - and the owner can see that for themselves rather than being asked to believe
/// it. [radiusMeters] is the server's own figure, which is why the app draws its circle from this
/// rather than from a constant of its own.
class PublicPoint {
  const PublicPoint({
    required this.latitude,
    required this.longitude,
    required this.radiusMeters,
    required this.publishedAt,
  });

  final double latitude;
  final double longitude;

  /// The furthest the real coordinate can be from [latitude], [longitude]: the offset disc plus
  /// the slack that rounding to three decimal places adds.
  final double radiusMeters;

  /// When the *place* published, which is neither when the Moment was captured nor when it was
  /// made public.
  final DateTime publishedAt;

  static PublicPoint? fromJson(Object? value) {
    if (value is! Map<String, dynamic>) {
      return null;
    }

    final latitude = value['latitude'];
    final longitude = value['longitude'];

    // Both or neither. A half-read point would draw a circle somewhere on a meridian, which is
    // worse than drawing nothing - a user would read it as where the server thinks they were.
    if (latitude is! num || longitude is! num) {
      return null;
    }

    return PublicPoint(
      latitude: latitude.toDouble(),
      longitude: longitude.toDouble(),

      // Falls back to the published error this build knows about, so an older app against a newer
      // server still draws a circle of the right size rather than one of radius zero.
      radiusMeters: _readDouble(value['radiusMeters'], fallbackRadiusMeters),
      publishedAt: _readTime(value['publishedAt']),
    );
  }

  /// What the published error was when this build shipped: a 1 km offset plus 80 m of rounding.
  ///
  /// Used only when the server does not state it - an older row, or a server that stops sending the
  /// field. The server's figure is authoritative precisely so that this copy cannot drift silently,
  /// and an integration test asserts the server reports exactly this.
  static const double fallbackRadiusMeters = PublishedCoordinate.maxErrorMeters;
}

/// A Moment as the server holds it.
///
/// Carries exact coordinates, because this shape is only ever sent to the Moment's owner (A-01).
/// Nothing in the app may put these numbers in a log or a diagnostics screen.
class Moment {
  const Moment({
    required this.clientMomentId,
    required this.capturedAt,
    required this.receivedAt,
    required this.latitude,
    required this.longitude,
    required this.accuracyMeters,
    required this.isMocked,
    required this.visibility,
    required this.text,
    required this.textGraphemeLength,
    required this.media,
    required this.createdAt,
    required this.updatedAt,
    this.publicPoint,
    this.placeNeverPublic = false,
  });

  final String clientMomentId;

  /// When the shutter was pressed, by this device's clock.
  final DateTime capturedAt;

  /// When the server received it. Later than [capturedAt] by however long the queue took.
  final DateTime receivedAt;

  final double latitude;
  final double longitude;
  final double accuracyMeters;
  final bool isMocked;
  final MomentVisibility visibility;
  final String? text;

  /// The server's own count, shown rather than recomputed, so the number the user sees is the
  /// number the limit was applied to.
  final int textGraphemeLength;

  final MomentMedia? media;
  final DateTime createdAt;
  final DateTime updatedAt;

  /// What Globe published about this Moment's place, or null if it never has.
  final PublicPoint? publicPoint;

  /// Whether the owner has said this Moment's **place** must never be on Globe (D-84, option B).
  ///
  /// A fact about the place, carried on every Moment at it, exactly as [publicPoint] is and for the
  /// same reason: a device addresses a place through the Moments it holds. It is a sibling of the
  /// point rather than a field inside it, because it matters most when there is no point - a place
  /// marked before it ever published has one and not the other.
  ///
  /// **False is the safe default for a missing field, and only in this direction.** The app uses
  /// this to *withhold* the Public control, so reading false where the server meant true offers a
  /// control the server then refuses with a stated reason, which the screen can show. The opposite
  /// mistake would hide a control the user is entitled to and explain nothing.
  final bool placeNeverPublic;

  bool get hasMedia => media != null;

  bool get hasText => text != null && text!.isNotEmpty;

  static Moment fromJson(Map<String, dynamic> json) => Moment(
        clientMomentId: json['clientMomentId'] as String,
        capturedAt: _readTime(json['capturedAt']),
        receivedAt: _readTime(json['receivedAt']),
        latitude: _readDouble(json['latitude'], 0),
        longitude: _readDouble(json['longitude'], 0),
        accuracyMeters: _readDouble(json['accuracyMeters'], 0),
        isMocked: json['isMocked'] == true,
        visibility: MomentVisibility.fromWire(json['visibility']),
        text: json['text'] is String ? json['text'] as String : null,
        textGraphemeLength: _readInt(json['textGraphemeLength']),
        media: MomentMedia.fromJson(json['media']),
        createdAt: _readTime(json['createdAt']),
        updatedAt: _readTime(json['updatedAt']),
        publicPoint: PublicPoint.fromJson(json['publicPoint']),
        placeNeverPublic: json['placeNeverPublic'] == true,
      );
}

int _readInt(Object? value) => value is num ? value.toInt() : 0;

double _readDouble(Object? value, double fallback) =>
    value is num ? value.toDouble() : fallback;

/// Reads a timestamp as UTC.
///
/// `DateTime.parse` keeps the offset it was given, and a value with none is read as local time.
/// Every timestamp on this contract is sent with an offset, so the conversion is exact; the
/// fallback exists so a malformed field cannot crash a list of Moments, and it is the epoch
/// rather than "now" because a wrong date that is obviously wrong is better than one that looks
/// plausible.
DateTime _readTime(Object? value) {
  if (value is! String) {
    return DateTime.fromMillisecondsSinceEpoch(0, isUtc: true);
  }

  return (DateTime.tryParse(value) ??
          DateTime.fromMillisecondsSinceEpoch(0, isUtc: true))
      .toUtc();
}
