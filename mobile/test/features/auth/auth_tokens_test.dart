import 'package:flutter_test/flutter_test.dart';
import 'package:moment_path/features/auth/data/auth_tokens.dart';

void main() {
  group('AuthTokens expiry', () {
    final now = DateTime.utc(2026, 11, 25, 12);

    AuthTokens tokens({
      Duration accessIn = const Duration(minutes: 15),
      Duration refreshIn = const Duration(days: 30),
    }) =>
        AuthTokens(
          accessToken: 'access',
          accessTokenExpiresAt: now.add(accessIn),
          refreshToken: 'refresh',
          refreshTokenExpiresAt: now.add(refreshIn),
        );

    test('a fresh access token is usable', () {
      expect(tokens().accessTokenIsUsableAt(now), isTrue);
    });

    test('an expired access token is not usable', () {
      expect(tokens(accessIn: const Duration(seconds: -1)).accessTokenIsUsableAt(now), isFalse);
    });

    test('a token about to expire is treated as unusable', () {
      // A 30-second margin, so a request does not leave carrying a token that expires while it
      // is still crossing a slow mobile connection.
      expect(tokens(accessIn: const Duration(seconds: 10)).accessTokenIsUsableAt(now), isFalse);
      expect(tokens(accessIn: const Duration(seconds: 90)).accessTokenIsUsableAt(now), isTrue);
    });

    test('refresh token usability is tracked separately', () {
      final stale = tokens(
        accessIn: const Duration(seconds: -1),
        refreshIn: const Duration(days: 10),
      );

      expect(stale.accessTokenIsUsableAt(now), isFalse);
      expect(stale.refreshTokenIsUsableAt(now), isTrue);
    });

    test('an expired refresh token is not usable', () {
      expect(
        tokens(refreshIn: const Duration(seconds: -1)).refreshTokenIsUsableAt(now),
        isFalse,
      );
    });
  });

  group('serialisation', () {
    test('survives a round trip', () {
      final original = AuthTokens(
        accessToken: 'a.b.c',
        accessTokenExpiresAt: DateTime.utc(2026, 11, 25, 12, 15),
        refreshToken: 'refresh-value',
        refreshTokenExpiresAt: DateTime.utc(2026, 12, 25, 12),
      );

      final restored = AuthTokens.fromJson(original.toJson());

      expect(restored.accessToken, original.accessToken);
      expect(restored.refreshToken, original.refreshToken);
      expect(restored.accessTokenExpiresAt, original.accessTokenExpiresAt);
      expect(restored.refreshTokenExpiresAt, original.refreshTokenExpiresAt);
    });

    test('a malformed payload becomes an unusable session rather than throwing', () {
      // Corrupted stored data must not crash the app on launch; it should look like no session.
      final restored = AuthTokens.fromJson({'accessToken': 'x'});

      expect(restored.accessTokenIsUsableAt(DateTime.now()), isFalse);
      expect(restored.refreshTokenIsUsableAt(DateTime.now()), isFalse);
    });

    test('profile survives a round trip', () {
      final original = UserProfile(
        id: 'abc',
        displayName: 'Test User',
        email: 'test@example.com',
        avatarUrl: 'https://cdn/a.png',
        createdAt: DateTime.utc(2026, 1, 2),
      );

      final restored = UserProfile.fromJson(original.toJson());

      expect(restored.id, original.id);
      expect(restored.displayName, original.displayName);
      expect(restored.email, original.email);
      expect(restored.avatarUrl, original.avatarUrl);
      expect(restored.createdAt, original.createdAt);
    });
  });
}
