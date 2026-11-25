import 'dart:convert';

import 'package:flutter_secure_storage/flutter_secure_storage.dart';

/// The user's own profile, as returned by the API.
class UserProfile {
  const UserProfile({
    required this.id,
    required this.displayName,
    this.email,
    this.avatarUrl,
    required this.createdAt,
  });

  final String id;
  final String displayName;
  final String? email;
  final String? avatarUrl;
  final DateTime createdAt;

  static UserProfile fromJson(Map<String, dynamic> json) => UserProfile(
        id: json['id']?.toString() ?? '',
        displayName: json['displayName']?.toString() ?? '',
        email: json['email']?.toString(),
        avatarUrl: json['avatarUrl']?.toString(),
        createdAt:
            DateTime.tryParse(json['createdAt']?.toString() ?? '') ?? DateTime.now(),
      );

  Map<String, dynamic> toJson() => {
        'id': id,
        'displayName': displayName,
        'email': email,
        'avatarUrl': avatarUrl,
        'createdAt': createdAt.toIso8601String(),
      };
}

/// An issued session, as held on the device.
class AuthTokens {
  const AuthTokens({
    required this.accessToken,
    required this.accessTokenExpiresAt,
    required this.refreshToken,
    required this.refreshTokenExpiresAt,
  });

  final String accessToken;
  final DateTime accessTokenExpiresAt;
  final String refreshToken;
  final DateTime refreshTokenExpiresAt;

  /// Treats the access token as expired slightly early, so a request does not leave with a
  /// token that expires while it is in flight over a slow mobile connection.
  bool accessTokenIsUsableAt(DateTime now) =>
      now.isBefore(accessTokenExpiresAt.subtract(const Duration(seconds: 30)));

  bool refreshTokenIsUsableAt(DateTime now) => now.isBefore(refreshTokenExpiresAt);

  static AuthTokens fromJson(Map<String, dynamic> json) => AuthTokens(
        accessToken: json['accessToken']?.toString() ?? '',
        accessTokenExpiresAt:
            DateTime.tryParse(json['accessTokenExpiresAt']?.toString() ?? '') ??
                DateTime.fromMillisecondsSinceEpoch(0),
        refreshToken: json['refreshToken']?.toString() ?? '',
        refreshTokenExpiresAt:
            DateTime.tryParse(json['refreshTokenExpiresAt']?.toString() ?? '') ??
                DateTime.fromMillisecondsSinceEpoch(0),
      );

  Map<String, dynamic> toJson() => {
        'accessToken': accessToken,
        'accessTokenExpiresAt': accessTokenExpiresAt.toIso8601String(),
        'refreshToken': refreshToken,
        'refreshTokenExpiresAt': refreshTokenExpiresAt.toIso8601String(),
      };
}

/// Persists session tokens in platform-backed secure storage.
///
/// Tokens are deliberately **not** kept in the app's Drift database alongside ordinary
/// settings. On Android this storage is backed by the Keystore with AES-GCM and RSA-OAEP key
/// wrapping, so the tokens are not readable from a filesystem copy or a backup extraction.
///
/// `resetOnError` is left at its default of true: if the Keystore entry becomes unreadable,
/// which happens after some reinstall and restore sequences, the stored value is discarded and
/// the user signs in again. The alternative is an app that throws on every launch forever.
class TokenStore {
  TokenStore([FlutterSecureStorage? storage])
      : _storage = storage ?? const FlutterSecureStorage();

  static const String _tokensKey = 'moment_path.session.tokens';
  static const String _profileKey = 'moment_path.session.profile';

  final FlutterSecureStorage _storage;

  Future<AuthTokens?> readTokens() async {
    final raw = await _storage.read(key: _tokensKey);

    if (raw == null || raw.isEmpty) {
      return null;
    }

    try {
      return AuthTokens.fromJson(jsonDecode(raw) as Map<String, dynamic>);
    } on FormatException {
      // Unparseable stored value: treat it as absent rather than crashing on launch.
      await _storage.delete(key: _tokensKey);
      return null;
    }
  }

  Future<void> writeTokens(AuthTokens tokens) =>
      _storage.write(key: _tokensKey, value: jsonEncode(tokens.toJson()));

  Future<UserProfile?> readProfile() async {
    final raw = await _storage.read(key: _profileKey);

    if (raw == null || raw.isEmpty) {
      return null;
    }

    try {
      return UserProfile.fromJson(jsonDecode(raw) as Map<String, dynamic>);
    } on FormatException {
      await _storage.delete(key: _profileKey);
      return null;
    }
  }

  Future<void> writeProfile(UserProfile profile) =>
      _storage.write(key: _profileKey, value: jsonEncode(profile.toJson()));

  Future<void> clear() async {
    await _storage.delete(key: _tokensKey);
    await _storage.delete(key: _profileKey);
  }
}
