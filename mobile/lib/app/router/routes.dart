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

  /// Paths of the routes that will be pushed *inside* the Moments branch in Phase 10.
  ///
  /// Recorded here now because where they live is an architectural decision, not a detail: the
  /// Image Viewer and Video Player must be children of the Moments branch so that opening one
  /// does not dispose the feed. A top-level route would reset scroll position, loaded pages and
  /// the selected filter, which the approved specification explicitly forbids.
  static const String momentImageViewer = 'image';
  static const String momentVideoPlayer = 'video';
}
