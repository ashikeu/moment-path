import 'package:camera/camera.dart';
import 'package:flutter/material.dart';

import '../domain/moment.dart';
import '../domain/moment_limits.dart';

/// A file the camera has just produced.
class CameraCapture {
  const CameraCapture({
    required this.path,
    required this.kind,
    this.duration,
  });

  final String path;
  final MomentMediaKind kind;

  /// How long a recording ran, measured by the app rather than read from the file.
  ///
  /// The server reads the real length out of the container and its answer is the one the 15-second
  /// rule is applied to (M-03). This figure exists so the app can refuse an over-long clip without
  /// a round trip, and so a review screen can say how long the clip is.
  final Duration? duration;
}

/// Why the camera cannot be used.
enum CameraProblem {
  /// The user has not granted camera access, or has refused it.
  permissionDenied,

  /// The device reports no camera, or the platform refused to open one.
  unavailable,

  /// It opened and then failed. Retrying is worth offering.
  failed,
}

class CameraFailure implements Exception {
  const CameraFailure(this.problem, [this.message]);

  final CameraProblem problem;
  final String? message;

  /// Text that is safe and useful to show a user.
  String get userMessage => switch (problem) {
        CameraProblem.permissionDenied =>
          'Moment Path needs camera access to capture a photo or video here. '
              'You can still write a Moment.',
        CameraProblem.unavailable =>
          'No camera is available on this device. You can still write a Moment.',
        CameraProblem.failed =>
          'The camera stopped working. Try again, or write a Moment instead.',
      };

  @override
  String toString() => 'CameraFailure(${problem.name}, $message)';
}

/// The camera, behind an interface.
///
/// An interface for the same reason [LocationSource] is one, and it is not test convenience alone:
/// no widget test can open a real camera, so a capture screen written directly against the plugin
/// would be a screen with no tests at all - and the rules on that screen are the 15-second cap, the
/// retake path and the allowance. Those are worth testing more than the plugin is.
///
/// It exposes a preview widget, which is unusual for something called a service and is the honest
/// shape here: the plugin's preview is a platform view that only it can build, and an interface
/// that handed back a texture id would be an abstraction that leaked everything and hid nothing.
abstract interface class MomentCamera {
  /// True once a camera is open and a preview can be built.
  bool get isReady;

  /// True while a video recording is running.
  bool get isRecording;

  /// Opens a camera. Throws [CameraFailure] if it cannot.
  Future<void> initialize();

  /// The live preview. Only valid while [isReady].
  Widget buildPreview();

  Future<CameraCapture> takePhoto();

  Future<void> startVideo();

  /// Stops recording and returns the clip, with how long it ran.
  Future<CameraCapture> stopVideo();

  Future<void> dispose();
}

/// The real camera, on the device.
///
/// Thin on purpose. Everything that is a product rule - what the cap is, what happens at it, what
/// a retake does - lives above this, where it is testable. What lives here is the plugin's
/// lifecycle, which is the part that cannot be tested off a device and therefore must be the part
/// with no decisions in it.
class PluginMomentCamera implements MomentCamera {
  PluginMomentCamera();

  CameraController? _controller;
  DateTime? _recordingStartedAt;

  @override
  bool get isReady => _controller?.value.isInitialized ?? false;

  @override
  bool get isRecording => _controller?.value.isRecordingVideo ?? false;

  @override
  Future<void> initialize() async {
    try {
      final cameras = await availableCameras();

      if (cameras.isEmpty) {
        throw const CameraFailure(CameraProblem.unavailable, 'No cameras reported.');
      }

      // The back camera, falling back to whatever is first. A Moment records a place, and the
      // front camera points at the person rather than the place.
      final camera = cameras.firstWhere(
        (candidate) => candidate.lensDirection == CameraLensDirection.back,
        orElse: () => cameras.first,
      );

      final controller = CameraController(
        camera,
        // Medium rather than max, deliberately. The ceiling is 12 MiB for a photo and 64 MiB for
        // a 15-second video (I-35), and a modern sensor at full resolution can exceed both -
        // which would turn "take a photo" into "watch an upload fail". A smaller frame also
        // uploads on a connection a phone outdoors actually has.
        ResolutionPreset.medium,
        enableAudio: true,
      );

      await controller.initialize();

      _controller = controller;
    } on CameraException catch (exception) {
      throw CameraFailure(_problemFor(exception), exception.description);
    }
  }

  @override
  Widget buildPreview() {
    final controller = _controller;

    if (controller == null || !controller.value.isInitialized) {
      return const SizedBox.shrink();
    }

    return CameraPreview(controller);
  }

  @override
  Future<CameraCapture> takePhoto() async {
    final controller = _require();

    try {
      final file = await controller.takePicture();

      return CameraCapture(path: file.path, kind: MomentMediaKind.photo);
    } on CameraException catch (exception) {
      throw CameraFailure(_problemFor(exception), exception.description);
    }
  }

  @override
  Future<void> startVideo() async {
    final controller = _require();

    try {
      await controller.startVideoRecording();

      // The app's own clock, started here. The plugin does not report elapsed time, and the
      // countdown the user watches has to come from somewhere.
      _recordingStartedAt = DateTime.now();
    } on CameraException catch (exception) {
      throw CameraFailure(_problemFor(exception), exception.description);
    }
  }

  @override
  Future<CameraCapture> stopVideo() async {
    final controller = _require();

    try {
      final file = await controller.stopVideoRecording();
      final startedAt = _recordingStartedAt;

      _recordingStartedAt = null;

      return CameraCapture(
        path: file.path,
        kind: MomentMediaKind.video,
        duration: startedAt == null ? null : DateTime.now().difference(startedAt),
      );
    } on CameraException catch (exception) {
      throw CameraFailure(_problemFor(exception), exception.description);
    }
  }

  @override
  Future<void> dispose() async {
    final controller = _controller;

    _controller = null;
    _recordingStartedAt = null;

    // Stop a recording in progress before letting the controller go. Disposing mid-recording
    // leaves the clip half-written and, on some devices, the camera held open.
    if (controller != null && controller.value.isRecordingVideo) {
      try {
        await controller.stopVideoRecording();
      } on CameraException {
        // Nothing useful to do: the controller is going away either way.
      }
    }

    await controller?.dispose();
  }

  CameraController _require() {
    final controller = _controller;

    if (controller == null || !controller.value.isInitialized) {
      throw const CameraFailure(CameraProblem.failed, 'The camera is not open.');
    }

    return controller;
  }

  /// Maps the plugin's error codes onto the three cases a screen can act on.
  ///
  /// The permission codes are listed rather than matched loosely, because "denied" and "failed"
  /// lead to different screens: one offers app settings, the other offers a retry.
  static CameraProblem _problemFor(CameraException exception) =>
      switch (exception.code) {
        'CameraAccessDenied' ||
        'CameraAccessDeniedWithoutPrompt' ||
        'CameraAccessRestricted' ||
        'AudioAccessDenied' ||
        'AudioAccessDeniedWithoutPrompt' ||
        'AudioAccessRestricted' =>
          CameraProblem.permissionDenied,
        'cameraNotFound' || 'CameraNotFound' => CameraProblem.unavailable,
        _ => CameraProblem.failed,
      };
}

/// How long a recording may run before the app stops it itself.
///
/// The same 15 seconds the server enforces. The app stops at it rather than letting the user run
/// past it and refusing afterwards, because a clip that is thrown away after being recorded is a
/// moment somebody cannot get back.
const Duration videoRecordingLimit = MomentLimits.maxVideoDuration;
