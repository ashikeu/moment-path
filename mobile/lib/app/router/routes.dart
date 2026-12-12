/// Route paths, in one place so that deep links and navigation calls cannot drift apart.
abstract final class Routes {
  /// The default experience: Your Moment and Your Path combined, as the approved product
  /// structure requires.
  static const String momentAndPath = '/path';

  static const String moments = '/moments';
  static const String globe = '/globe';
  static const String earthMate = '/mates';
  static const String profile = '/profile';

  /// Shown while stored tokens are read at launch, so a signed-in user never sees the sign-in
  /// screen flash past.
  static const String splash = '/splash';

  static const String signIn = '/sign-in';

  static const String settings = '/settings';
  static const String developerSettings = '/settings/developer';
  static const String diagnostics = '/settings/diagnostics';

  /// Journey history, pushed *inside* the Moment and Path branch.
  ///
  /// A child route rather than a top-level one, for the same reason the Moments viewers will be:
  /// a top-level push covers the shell and disposes the branch, which would reset Your Path and
  /// the recording state shown on it. Relative, because go_router composes it onto the parent.
  static const String journeyHistory = 'journeys';

  /// One journey's route and detail, a child of the history list.
  static const String journeyDetail = ':clientJourneyId';

  /// The full path to the history screen, for navigation calls.
  static const String journeyHistoryPath = '$momentAndPath/$journeyHistory';

  /// The capture screen, pushed *inside* the Moment and Path branch.
  ///
  /// A child route for the same reason the journey history is one: a top-level push covers the
  /// shell and disposes the branch, which would reset Your Path and the recording state while
  /// somebody takes a photograph. Recording a journey and capturing a Moment are meant to happen
  /// at the same time.
  static const String momentCapture = 'capture';

  /// The full path to the capture screen, for navigation calls.
  static const String momentCapturePath = '$momentAndPath/$momentCapture';

  /// One Moment, pushed inside the Moment and Path branch for the same reason capture is.
  static const String momentDetail = 'moment/:clientMomentId';

  /// The full path to one Moment, for navigation calls.
  ///
  /// The identifier is percent-encoded, as the journey detail path encodes its own: it is
  /// generated on the device and will not contain a slash, and a path builder that relies on that
  /// is a path builder that breaks the day the generator changes.
  static String momentDetailPath(String clientMomentId) =>
      '$momentAndPath/moment/${Uri.encodeComponent(clientMomentId)}';

  /// The full path to one journey, for navigation calls.
  static String journeyDetailPath(String clientJourneyId) =>
      '$journeyHistoryPath/${Uri.encodeComponent(clientJourneyId)}';

  /// Paths of the routes that will be pushed *inside* the Moments branch in Phase 10.
  ///
  /// Recorded here now because where they live is an architectural decision, not a detail: the
  /// Image Viewer and Video Player must be children of the Moments branch so that opening one
  /// does not dispose the feed. A top-level route would reset scroll position, loaded pages and
  /// the selected filter, which the approved specification explicitly forbids.
  static const String momentImageViewer = 'image';
  static const String momentVideoPlayer = 'video';
}
