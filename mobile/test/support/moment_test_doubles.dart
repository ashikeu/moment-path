import 'dart:async';
import 'dart:io';

import 'package:dio/dio.dart';

import 'package:flutter/material.dart';
import 'package:moment_path/features/moments/data/moments_api.dart';
import 'package:moment_path/features/moments/domain/moment.dart';
import 'package:moment_path/features/moments/service/moment_camera.dart';
import 'package:moment_path/features/tracking/domain/location_fix.dart';
import 'package:moment_path/features/tracking/domain/tracking_profile.dart';
import 'package:moment_path/features/tracking/service/location_source.dart';

/// A camera that needs no camera.
///
/// It writes a real file, because the capture path adopts whatever it is handed and a fake path
/// would make every test about the file into a test about nothing. Everything else is a switch
/// the test sets: whether opening succeeds, what a photo weighs, how long a clip claims to be.
class FakeMomentCamera implements MomentCamera {
  FakeMomentCamera({
    required this.directory,
    this.failure,
    this.photoBytes = 2048,
    this.reportedDuration,
  });

  /// Where the fake camera writes its files, standing in for the plugin's temporary directory.
  final Directory directory;

  /// Set to make [initialize] fail the way a refused permission does.
  CameraFailure? failure;

  /// Set to make a capture fail after the camera opened, which is how a device that loses the
  /// camera to another app behaves.
  CameraFailure? captureFailure;

  int photoBytes;

  /// What [stopVideo] claims the clip ran for. Null means the app could not measure it.
  Duration? reportedDuration;

  int initialiseCount = 0;
  int photoCount = 0;
  int startCount = 0;
  int stopCount = 0;
  int disposeCount = 0;

  bool _ready = false;
  bool _recording = false;

  @override
  bool get isReady => _ready;

  @override
  bool get isRecording => _recording;

  @override
  Future<void> initialize() async {
    initialiseCount++;

    final problem = failure;

    if (problem != null) {
      throw problem;
    }

    _ready = true;
  }

  @override
  Widget buildPreview() => const SizedBox(
        key: Key('fake-camera-preview'),
        width: 100,
        height: 100,
      );

  @override
  Future<CameraCapture> takePhoto() async {
    photoCount++;

    if (captureFailure case final problem?) {
      throw problem;
    }

    final path = _write('photo_$photoCount.jpg', photoBytes);

    return CameraCapture(path: path, kind: MomentMediaKind.photo);
  }

  @override
  Future<void> startVideo() async {
    startCount++;

    if (captureFailure case final problem?) {
      throw problem;
    }
    _recording = true;
  }

  @override
  Future<CameraCapture> stopVideo() async {
    stopCount++;
    _recording = false;

    final path = _write('clip_$stopCount.mp4', 4096);

    return CameraCapture(
      path: path,
      kind: MomentMediaKind.video,
      duration: reportedDuration,
    );
  }

  @override
  Future<void> dispose() async {
    disposeCount++;
    _ready = false;
  }

  String _write(String name, int bytes) {
    final file = File('${directory.path}${Platform.pathSeparator}$name');

    file.writeAsBytesSync(List<int>.filled(bytes, 7));

    return file.path;
  }
}

/// A location source that answers with the fix the test chose.
class FixedLocationSource implements LocationSource {
  FixedLocationSource({this.fix, this.failure});

  LocationFix? fix;

  /// Set to make a fix unavailable the way a revoked permission does.
  LocationStreamException? failure;

  @override
  Future<bool> isAvailable() async => failure == null;

  @override
  Future<LocationFix?> currentFix(TrackingProfile profile) async {
    final problem = failure;

    if (problem != null) {
      throw problem;
    }

    return fix;
  }

  @override
  Stream<LocationFix> watchFixes(TrackingProfile profile) =>
      const Stream<LocationFix>.empty();
}

/// A fix at a fixed place, for tests that only care that there is one.
LocationFix testFix({
  double accuracyMeters = 8,
  double latitude = 23.8103,
  double longitude = 90.4125,
  bool isMocked = false,
}) =>
    LocationFix(
      recordedAt: DateTime.utc(2026, 12, 11, 9),
      latitude: latitude,
      longitude: longitude,
      accuracyMeters: accuracyMeters,
      isMocked: isMocked,
    );

/// A Moments API whose answers a test sets, with no Dio underneath.
///
/// Extends rather than implements, for the reason the sync handler tests do: the real class has
/// eleven methods and a test that implemented all of them would be rewritten every time one is
/// added, which is how a double stops matching the thing it stands for.
class StubMomentsApi extends MomentsApi {
  /// A bare Dio is handed over and never reached: every method a test exercises is overridden
  /// below, so a request that escaped to it would be a test asserting something it did not mean
  /// to - and with no base URL it would fail rather than reach a network.
  StubMomentsApi({this.allowanceResult, this.allowanceFailure}) : super(Dio());

  MomentAllowance? allowanceResult;
  Object? allowanceFailure;

  int allowanceCalls = 0;

  /// What every edit call returns, unless [editFailure] is set.
  Moment? momentResult;

  /// Set to make every edit call throw. An `ApiFailure` carrying a product code (D-66) is how a
  /// refusal the user must act on is simulated; anything else stands for the connection.
  Object? editFailure;

  /// What was asked for, in order, so a test can assert the request and not only the answer.
  final List<String> editCalls = [];

  String? sentText;
  DeviceFix? sentFix;
  String? sentMediaPath;
  MomentMediaKind? sentMediaKind;
  MomentVisibility? sentVisibility;

  @override
  Future<MomentAllowance> allowance({
    required double latitude,
    required double longitude,
  }) async {
    allowanceCalls++;

    final problem = allowanceFailure;

    if (problem != null) {
      throw problem;
    }

    return allowanceResult ?? MomentAllowance.unknown;
  }

  Future<Moment> _answer(String call) async {
    editCalls.add(call);

    final problem = editFailure;

    if (problem != null) {
      throw problem;
    }

    final moment = momentResult;

    if (moment == null) {
      throw StateError('StubMomentsApi.momentResult was not set for "$call".');
    }

    return moment;
  }

  @override
  Future<Moment> editText({
    required String clientMomentId,
    required String? text,
    required DeviceFix currentFix,
  }) {
    sentText = text;
    sentFix = currentFix;

    return _answer('editText');
  }

  @override
  Future<Moment> removeText(String clientMomentId) => _answer('removeText');

  @override
  Future<Moment> setMedia({
    required String clientMomentId,
    required String mediaPath,
    required MomentMediaKind mediaKind,
    required DeviceFix currentFix,
  }) {
    sentMediaPath = mediaPath;
    sentMediaKind = mediaKind;
    sentFix = currentFix;

    return _answer('setMedia');
  }

  @override
  Future<Moment> removeMedia(String clientMomentId) => _answer('removeMedia');

  @override
  Future<Moment> changeVisibility({
    required String clientMomentId,
    required MomentVisibility visibility,
  }) {
    sentVisibility = visibility;

    return _answer('changeVisibility');
  }
}

/// A Moment as the server would describe it, for tests that need one back.
Moment testMoment({
  String clientMomentId = 'm-1',
  double latitude = 23.8103,
  double longitude = 90.4125,
  String? text,
  MomentMediaKind? mediaKind,
  int mediaByteSize = 2048,
  Duration? mediaDuration,
  MomentVisibility visibility = MomentVisibility.onlyMe,
}) {
  final now = DateTime.utc(2026, 12, 12, 10);

  return Moment(
    clientMomentId: clientMomentId,
    capturedAt: now,
    receivedAt: now,
    latitude: latitude,
    longitude: longitude,
    accuracyMeters: 8,
    isMocked: false,
    visibility: visibility,
    text: text,
    textGraphemeLength: text == null ? 0 : text.characters.length,
    media: mediaKind == null
        ? null
        : MomentMedia(
            kind: mediaKind,
            contentType: mediaKind.contentType,
            byteSize: mediaByteSize,
            duration: mediaDuration,
            uploadTier: MediaUploadTier.free,
            storedAt: now,
            updatedAt: now,
          ),
    createdAt: now,
    updatedAt: now,
  );
}
