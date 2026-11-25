import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../app/config/app_config.dart';
import '../../data/local/dao/settings_dao.dart';
import '../../data/local/providers.dart';

enum ApiBaseUrlSource {
  /// Pasted in on the device via developer settings. Wins, because it exists precisely to
  /// correct whatever was baked into the build.
  runtimeOverride,

  /// Supplied with `--dart-define` at build time, or the built-in default.
  compileTime,
}

class ApiEnvironmentState {
  const ApiEnvironmentState({required this.baseUrl, required this.source});

  final String baseUrl;
  final ApiBaseUrlSource source;

  bool get isConfigured => baseUrl.isNotEmpty;

  @override
  bool operator ==(Object other) =>
      other is ApiEnvironmentState &&
      other.baseUrl == baseUrl &&
      other.source == source;

  @override
  int get hashCode => Object.hash(baseUrl, source);
}

/// Resolves which API base URL the app should use, and lets it be changed at runtime.
///
/// The free ngrok tunnel hands out a new URL every restart, and a release APK installed on a
/// phone cannot be reconfigured without a rebuild. Rebuilding and reinstalling for every tunnel
/// restart is the kind of friction that quietly stops a project, so the override is part of the
/// foundation rather than a convenience added later.
class ApiEnvironment extends Notifier<ApiEnvironmentState> {
  @override
  ApiEnvironmentState build() {
    final override = ref.read(initialApiBaseUrlOverrideProvider);

    if (override != null && override.isNotEmpty) {
      return ApiEnvironmentState(
        baseUrl: override,
        source: ApiBaseUrlSource.runtimeOverride,
      );
    }

    return ApiEnvironmentState(
      baseUrl: normalise(AppConfig.compileTimeApiBaseUrl),
      source: ApiBaseUrlSource.compileTime,
    );
  }

  /// Trims whitespace and removes trailing slashes, so that joining a path never produces a
  /// double slash and a pasted URL with stray spaces still works.
  static String normalise(String raw) {
    var value = raw.trim();

    while (value.endsWith('/')) {
      value = value.substring(0, value.length - 1);
    }

    return value;
  }

  /// Returns an error message when [raw] is not usable as a base URL, or null when it is.
  ///
  /// Written as a pure function so the developer settings screen can validate as the user types
  /// and so it can be unit tested without a widget tree.
  static String? validate(String raw) {
    final value = normalise(raw);

    if (value.isEmpty) {
      return 'Enter a server address.';
    }

    final uri = Uri.tryParse(value);

    if (uri == null) {
      return 'That is not a valid URL.';
    }

    if (uri.scheme != 'http' && uri.scheme != 'https') {
      return 'The address must start with http:// or https://';
    }

    if (!uri.hasAuthority || uri.host.isEmpty) {
      return 'The address is missing a host name.';
    }

    if (uri.hasQuery || uri.hasFragment) {
      return 'Enter only the base address, with no query or fragment.';
    }

    return null;
  }

  /// Persists an override and switches to it immediately.
  ///
  /// Throws [ArgumentError] when [raw] is invalid; callers validate first with [validate].
  Future<void> setOverride(String raw) async {
    final error = validate(raw);

    if (error != null) {
      throw ArgumentError(error);
    }

    final value = normalise(raw);

    await SettingsDao(ref.read(databaseProvider)).writeApiBaseUrlOverride(value);

    state = ApiEnvironmentState(
      baseUrl: value,
      source: ApiBaseUrlSource.runtimeOverride,
    );
  }

  /// Drops the override and falls back to the compiled-in address.
  Future<void> clearOverride() async {
    await SettingsDao(ref.read(databaseProvider)).clearApiBaseUrlOverride();

    state = ApiEnvironmentState(
      baseUrl: normalise(AppConfig.compileTimeApiBaseUrl),
      source: ApiBaseUrlSource.compileTime,
    );
  }
}

final apiEnvironmentProvider =
    NotifierProvider<ApiEnvironment, ApiEnvironmentState>(ApiEnvironment.new);
