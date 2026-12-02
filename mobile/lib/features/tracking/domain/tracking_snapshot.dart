import 'location_fix.dart';
import 'tracking_profile.dart';

/// What recording is doing right now.
enum TrackingStatus {
  /// No journey is open.
  idle,

  /// A journey is open and fixes are arriving.
  recording,

  /// A journey is open and the user paused it.
  paused,

  /// A journey is open, the user did not pause it, and no fixes are arriving.
  ///
  /// A separate state from [recording] on purpose. The approved product rules forbid presenting
  /// best-effort tracking as continuous, and a screen that shows "Recording" while the stream is
  /// dead because permission was revoked is doing exactly that. The gap is already being
  /// recorded; this is how the user finds out while it is still happening.
  interrupted,
}

/// A read-only view of the recorder's state, for the user interface.
///
/// Carries no coordinates. The live position is not something any screen in this phase needs,
/// and a snapshot passed between isolates and rendered into a widget tree is not where exact
/// location data belongs.
class TrackingSnapshot {
  const TrackingSnapshot({
    required this.status,
    required this.profile,
    this.clientJourneyId,
    this.startedAt,
    this.pointCount = 0,
    this.acceptedPointCount = 0,
    this.gapCount = 0,
    this.distanceMeters = 0,
    this.lastFixAt,
    this.pendingUploadCount = 0,
    this.serverRejectedCount = 0,
    this.openGapSince,
    this.openGapReason,
    this.lastExclusionReason,
  });

  const TrackingSnapshot.idle({this.profile = TrackingProfile.balanced})
      : status = TrackingStatus.idle,
        clientJourneyId = null,
        startedAt = null,
        pointCount = 0,
        acceptedPointCount = 0,
        gapCount = 0,
        distanceMeters = 0,
        lastFixAt = null,
        pendingUploadCount = 0,
        serverRejectedCount = 0,
        openGapSince = null,
        openGapReason = null,
        lastExclusionReason = null;

  final TrackingStatus status;
  final TrackingProfile profile;
  final String? clientJourneyId;
  final DateTime? startedAt;

  /// Every fix stored, including those the quality pipeline excluded.
  final int pointCount;

  /// Fixes that count towards the route.
  final int acceptedPointCount;

  final int gapCount;

  /// Approximate route length, from accepted fixes in time order.
  final double distanceMeters;

  final DateTime? lastFixAt;

  /// Fixes recorded on this device that have not yet been handed to the outbox.
  final int pendingUploadCount;

  /// Fixes the server accepted the batch for but would not store.
  final int serverRejectedCount;

  /// When the gap that is currently open began, if one is.
  final DateTime? openGapSince;

  final TrackingGapReason? openGapReason;

  /// Why the most recent fix was excluded, if it was. Shown so that a journey which looks
  /// stalled while fixes are in fact arriving has a visible explanation.
  final LocationExclusionReason? lastExclusionReason;

  bool get isRecordingJourney => clientJourneyId != null;

  bool get hasOpenGap => openGapSince != null;

  /// Fixes that were stored but excluded from the route.
  int get excludedPointCount => pointCount - acceptedPointCount;

  TrackingSnapshot copyWith({
    TrackingStatus? status,
    TrackingProfile? profile,
    String? clientJourneyId,
    DateTime? startedAt,
    int? pointCount,
    int? acceptedPointCount,
    int? gapCount,
    double? distanceMeters,
    DateTime? lastFixAt,
    int? pendingUploadCount,
    int? serverRejectedCount,
    DateTime? openGapSince,
    TrackingGapReason? openGapReason,
    LocationExclusionReason? lastExclusionReason,
    bool clearOpenGap = false,
    bool clearExclusion = false,
  }) =>
      TrackingSnapshot(
        status: status ?? this.status,
        profile: profile ?? this.profile,
        clientJourneyId: clientJourneyId ?? this.clientJourneyId,
        startedAt: startedAt ?? this.startedAt,
        pointCount: pointCount ?? this.pointCount,
        acceptedPointCount: acceptedPointCount ?? this.acceptedPointCount,
        gapCount: gapCount ?? this.gapCount,
        distanceMeters: distanceMeters ?? this.distanceMeters,
        lastFixAt: lastFixAt ?? this.lastFixAt,
        pendingUploadCount: pendingUploadCount ?? this.pendingUploadCount,
        serverRejectedCount: serverRejectedCount ?? this.serverRejectedCount,
        openGapSince: clearOpenGap ? null : (openGapSince ?? this.openGapSince),
        openGapReason: clearOpenGap ? null : (openGapReason ?? this.openGapReason),
        lastExclusionReason:
            clearExclusion ? null : (lastExclusionReason ?? this.lastExclusionReason),
      );
}
