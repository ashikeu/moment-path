import 'dart:typed_data';

import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:http_parser/http_parser.dart';

import '../../../core/network/api_client.dart';
import '../../../core/network/api_failure.dart';
import '../../../core/network/auth_interceptor.dart';
import '../domain/moment.dart';

/// Why the server refused something, in terms a screen can act on.
///
/// The server gives each of these its own stable code precisely so the app does not have to guess
/// from a status (D-66). Mapped onto an enum here so a screen branches on a Dart value rather than
/// comparing strings, and so adding a case to the server is a compile-time decision here rather
/// than a string that silently matches nothing.
enum MomentRefusal {
  /// The free uploads at this place are spent. A verified rewarded ad would lift it.
  rewardedAdRequired('rewarded_ad_required'),

  /// Five files are already stored here. No ad lifts this; something has to be removed.
  mediaLimitReached('media_limit_reached'),

  /// The user has walked away from the place, so the Moment is frozen to deletion (D-52).
  outsideMomentRadius('outside_moment_radius'),

  /// Where the user is now could not be established well enough to apply that rule.
  currentLocationUnknown('current_location_unknown'),

  /// The place is marked never-public, so nothing at it may go on Globe (D-84, option B).
  ///
  /// **Actionable, and the action is on this screen.** The user withdraws the mark and then
  /// publishes. It is the refusal a device gets when its copy of the mark is stale - another phone
  /// raised it, and the once-a-session refresh has not run (D-80) - so it is the one that has to
  /// explain itself rather than read as "not allowed".
  placeNeverPublic('place_never_public'),

  unsupportedMediaType('unsupported_media_type'),
  mediaTooLarge('media_too_large'),

  /// The bytes were not the format they were sent as, or a video's length could not be read.
  mediaUnreadable('media_unreadable'),

  videoTooLong('video_too_long'),

  /// A different Moment already exists at this place at this exact instant.
  duplicateCapture('conflict'),

  /// Something else: a validation failure, a lapsed session, no network.
  other('');

  const MomentRefusal(this.code);

  final String code;

  /// True when the user can do something about it, as opposed to waiting.
  bool get isActionable => this != MomentRefusal.other;

  static MomentRefusal fromFailure(ApiFailure failure) {
    for (final refusal in MomentRefusal.values) {
      if (refusal != MomentRefusal.other && refusal.code == failure.code) {
        return refusal;
      }
    }

    return MomentRefusal.other;
  }
}

/// A Moment the server stored, and whether this call is the one that stored it.
///
/// Named for the call rather than the thing, because drift generates a `CapturedMoment` row class
/// for the local table and the two would otherwise collide in any file that touches both.
///
/// [wasCreated] is false for a retry whose first attempt actually landed, which is a success and
/// not a warning: the server returns 200 instead of 201 so the device can stop retrying without
/// being told it failed (D-66).
class CaptureOutcome {
  const CaptureOutcome({required this.moment, required this.wasCreated});

  final Moment moment;
  final bool wasCreated;
}

/// Where the device is now, sent with an edit so the server can apply D-52.
class DeviceFix {
  const DeviceFix({
    required this.latitude,
    required this.longitude,
    required this.accuracyMeters,
  });

  final double latitude;
  final double longitude;
  final double accuracyMeters;

  Map<String, dynamic> toJson() => {
        'latitude': latitude,
        'longitude': longitude,
        'accuracyMeters': accuracyMeters,
      };
}

/// Calls the Moment endpoints.
///
/// Every method here is safe to call twice. Capture is keyed on the identifier this device
/// generated, and the edits are idempotent by being statements of a desired state rather than
/// deltas - which is what lets the outbox retry any of them after an ambiguous failure.
class MomentsApi {
  MomentsApi(this._dio);

  final Dio _dio;

  static const String _base = '/api/v1/moments';

  /// What the next upload at a place would cost, asked before the camera opens.
  Future<MomentAllowance> allowance({
    required double latitude,
    required double longitude,
  }) {
    return runApiCall(() async {
      final response = await _dio.get<Map<String, dynamic>>(
        '$_base/allowance',
        queryParameters: {'latitude': latitude, 'longitude': longitude},
      );

      return MomentAllowance.fromJson(response.data ?? const {});
    });
  }

  /// Sends a capture: text, one file, or both.
  ///
  /// A multipart request, with the file streamed from disk rather than read into memory - a
  /// 64 MiB video held as a list of bytes on a phone that is already running a camera is how an
  /// app gets killed by the system at the worst possible moment.
  Future<CaptureOutcome> capture({
    required String clientMomentId,
    required DateTime capturedAt,
    required double latitude,
    required double longitude,
    required double accuracyMeters,
    required bool isMocked,
    required MomentVisibility visibility,
    String? text,
    String? mediaPath,
    MomentMediaKind? mediaKind,
    bool placeNeverPublic = false,
  }) {
    return runApiCall(() async {
      final form = FormData.fromMap({
        'clientMomentId': clientMomentId,
        'capturedAt': capturedAt.toUtc().toIso8601String(),
        'latitude': latitude,
        'longitude': longitude,
        'accuracyMeters': accuracyMeters,
        'isMocked': isMocked,
        'visibility': visibility.wire,
        if (text != null && text.isNotEmpty) 'text': text,

        // Only sent when set, so an ordinary capture still posts the form the server accepted
        // before this field existed. It marks the *place* (D-84, option B), and the server refuses
        // it outright alongside a public visibility rather than resolving the contradiction.
        if (placeNeverPublic) 'placeNeverPublic': true,
        if (mediaPath != null && mediaKind != null)
          'media': await _filePart(mediaPath, mediaKind),
      });

      final response = await _dio.post<Map<String, dynamic>>(_base, data: form);

      return CaptureOutcome(
        moment: Moment.fromJson(response.data ?? const {}),
        wasCreated: response.statusCode == 201,
      );
    });
  }

  /// The signed-in user's Moments, newest capture first.
  Future<List<Moment>> list({DateTime? from, DateTime? to, int? limit}) {
    return runApiCall(() async {
      final response = await _dio.get<Map<String, dynamic>>(
        _base,
        queryParameters: {
          if (from != null) 'from': from.toUtc().toIso8601String(),
          if (to != null) 'to': to.toUtc().toIso8601String(),
          'limit': ?limit,
        },
      );

      final raw = response.data?['moments'];

      if (raw is! List) {
        return const <Moment>[];
      }

      return [
        for (final entry in raw)
          if (entry is Map) Moment.fromJson(Map<String, dynamic>.from(entry)),
      ];
    });
  }

  Future<Moment> get(String clientMomentId) {
    return runApiCall(() async {
      final response =
          await _dio.get<Map<String, dynamic>>('$_base/$clientMomentId');

      return Moment.fromJson(response.data ?? const {});
    });
  }

  /// A Moment's file, as bytes.
  ///
  /// Held in memory because the caller is a viewer showing one photo. A video is downloaded to a
  /// file instead ([downloadMedia]), since a 64 MiB buffer is not something to hand a player.
  Future<Uint8List> mediaBytes(String clientMomentId) {
    return runApiCall(() async {
      final response = await _dio.get<List<int>>(
        '$_base/$clientMomentId/media',
        options: Options(responseType: ResponseType.bytes),
      );

      return Uint8List.fromList(response.data ?? const []);
    });
  }

  /// Streams a Moment's file to a local path, for a player to open.
  Future<void> downloadMedia({
    required String clientMomentId,
    required String toPath,
  }) {
    return runApiCall(() async {
      await _dio.download('$_base/$clientMomentId/media', toPath);
    });
  }

  /// Rewrites the text. Needs the user to still be at the place (D-52).
  Future<Moment> editText({
    required String clientMomentId,
    required String? text,
    required DeviceFix currentFix,
  }) {
    return runApiCall(() async {
      final response = await _dio.put<Map<String, dynamic>>(
        '$_base/$clientMomentId/text',
        data: {'text': text, 'currentFix': currentFix.toJson()},
      );

      return Moment.fromJson(response.data ?? const {});
    });
  }

  /// Removes the text. Allowed from anywhere, so no fix is sent.
  Future<Moment> removeText(String clientMomentId) =>
      _mutate('$_base/$clientMomentId/text', delete: true);

  /// Adds or swaps the file. Needs a fix, and is charged like any other upload.
  Future<Moment> setMedia({
    required String clientMomentId,
    required String mediaPath,
    required MomentMediaKind mediaKind,
    required DeviceFix currentFix,
  }) {
    return runApiCall(() async {
      final form = FormData.fromMap({
        'latitude': currentFix.latitude,
        'longitude': currentFix.longitude,
        'accuracyMeters': currentFix.accuracyMeters,
        'media': await _filePart(mediaPath, mediaKind),
      });

      final response = await _dio.put<Map<String, dynamic>>(
        '$_base/$clientMomentId/media',
        data: form,
      );

      return Moment.fromJson(response.data ?? const {});
    });
  }

  /// Removes the file. Allowed from anywhere; does not refund a free upload (D-49).
  Future<Moment> removeMedia(String clientMomentId) =>
      _mutate('$_base/$clientMomentId/media', delete: true);

  /// Changes who may see it. Never location-checked, by decision (D-59).
  Future<Moment> changeVisibility({
    required String clientMomentId,
    required MomentVisibility visibility,
  }) {
    return runApiCall(() async {
      final response = await _dio.put<Map<String, dynamic>>(
        '$_base/$clientMomentId/visibility',
        data: {'visibility': visibility.wire},
      );

      return Moment.fromJson(response.data ?? const {});
    });
  }

  /// Marks this Moment's **place** never-public, or withdraws that (D-84, option B).
  ///
  /// Addressed by a Moment because a place has no identifier a client may quote. The answer is the
  /// addressed Moment, whose visibility the marking may itself have changed - every Moment at the
  /// place is made private - so the caller writes the returned row rather than the one it sent.
  Future<Moment> setPlaceNeverPublic({
    required String clientMomentId,
    required bool neverPublic,
  }) {
    return runApiCall(() async {
      final response = await _dio.put<Map<String, dynamic>>(
        '$_base/$clientMomentId/place/never-public',
        data: {'neverPublic': neverPublic},
      );

      return Moment.fromJson(response.data ?? const {});
    });
  }

  /// Deletes it, its file and its stored slot. Always allowed, from anywhere.
  Future<void> delete(String clientMomentId) {
    return runApiCall(() async {
      await _dio.delete<void>('$_base/$clientMomentId');
    });
  }

  Future<Moment> _mutate(String path, {required bool delete}) {
    return runApiCall(() async {
      final response = delete
          ? await _dio.delete<Map<String, dynamic>>(path)
          : await _dio.put<Map<String, dynamic>>(path);

      return Moment.fromJson(response.data ?? const {});
    });
  }

  /// The file part, with the content type stated explicitly.
  ///
  /// Dio would otherwise guess from the filename, and the server checks the declared type against
  /// a whitelist of two before it looks at a single byte. Stating it from the kind the app
  /// recorded means a capture cannot be refused as `unsupported_media_type` because of how the
  /// camera plugin happened to name its temporary file.
  Future<MultipartFile> _filePart(String path, MomentMediaKind kind) =>
      MultipartFile.fromFile(
        path,
        filename: 'media.${kind.fileExtension}',
        contentType: MediaType.parse(kind.contentType),
      );
}

final momentsApiProvider = Provider<MomentsApi>(
  (ref) => MomentsApi(ref.watch(authenticatedDioProvider)),
);
