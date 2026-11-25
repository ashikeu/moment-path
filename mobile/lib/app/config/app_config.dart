/// Build-time configuration, supplied with `--dart-define`.
///
/// A release APK cannot be reconfigured the way a debug build can, and the free ngrok tunnel
/// issues a new public URL every time it restarts. So the API base URL has two sources: this
/// compile-time value, and a runtime override the developer can paste in on the device without
/// rebuilding. See `ApiEnvironment` for the resolution order.
library;

class AppConfig {
  const AppConfig._();

  /// Base URL baked in at build time.
  ///
  /// Example:
  /// `flutter build apk --release --dart-define=MOMENTPATH_API_BASE_URL=https://abc123.ngrok-free.app`
  ///
  /// The default is the Android emulator's loopback alias for the host machine, so an emulator
  /// works with no configuration at all. A physical device reaches the API through the tunnel
  /// and therefore needs either the dart-define or the runtime override.
  static const String compileTimeApiBaseUrl = String.fromEnvironment(
    'MOMENTPATH_API_BASE_URL',
    defaultValue: 'http://10.0.2.2:5268',
  );

  /// Enables the developer settings and diagnostics entry points.
  ///
  /// Defaults to true because the whole point of the current setup is debugging a release APK
  /// on a real device. It must be switched off for any public release build.
  static const bool developerToolsEnabled = bool.fromEnvironment(
    'MOMENTPATH_DEV_TOOLS',
    defaultValue: true,
  );

  /// How long a single API call may take before it is abandoned. Generous, because the request
  /// path is device, mobile network, ngrok tunnel, then localhost.
  static const Duration apiConnectTimeout = Duration(seconds: 15);
  static const Duration apiReceiveTimeout = Duration(seconds: 30);

  /// Number of recent API calls retained in memory for the diagnostics screen.
  static const int diagnosticsLogCapacity = 50;
}
