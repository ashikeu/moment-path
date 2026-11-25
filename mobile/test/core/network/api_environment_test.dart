import 'package:flutter_test/flutter_test.dart';
import 'package:moment_path/core/network/api_environment.dart';

void main() {
  group('normalise', () {
    test('trims surrounding whitespace from a pasted URL', () {
      expect(
        ApiEnvironment.normalise('  https://a.ngrok-free.app  '),
        'https://a.ngrok-free.app',
      );
    });

    test('removes trailing slashes so joined paths never double up', () {
      expect(
        ApiEnvironment.normalise('https://a.ngrok-free.app/'),
        'https://a.ngrok-free.app',
      );
      expect(
        ApiEnvironment.normalise('https://a.ngrok-free.app///'),
        'https://a.ngrok-free.app',
      );
    });

    test('leaves a clean URL untouched', () {
      expect(
        ApiEnvironment.normalise('http://10.0.2.2:5268'),
        'http://10.0.2.2:5268',
      );
    });
  });

  group('validate', () {
    test('accepts the addresses this project actually uses', () {
      const accepted = [
        'https://abc123.ngrok-free.app',
        'http://10.0.2.2:5268',
        'http://192.168.0.14:5268',
        'https://api.example.com',
        '  https://abc123.ngrok-free.app/  ',
      ];

      for (final value in accepted) {
        expect(ApiEnvironment.validate(value), isNull, reason: value);
      }
    });

    test('rejects an empty address', () {
      expect(ApiEnvironment.validate(''), isNotNull);
      expect(ApiEnvironment.validate('   '), isNotNull);
    });

    test('rejects a missing or wrong scheme', () {
      expect(ApiEnvironment.validate('abc123.ngrok-free.app'), isNotNull);
      expect(ApiEnvironment.validate('ftp://abc123.example.com'), isNotNull);
      expect(ApiEnvironment.validate('ws://abc123.example.com'), isNotNull);
    });

    test('rejects an address with no host', () {
      expect(ApiEnvironment.validate('https://'), isNotNull);
    });

    test('rejects a query or fragment, which would corrupt every request path', () {
      expect(ApiEnvironment.validate('https://a.example.com?token=x'), isNotNull);
      expect(ApiEnvironment.validate('https://a.example.com#frag'), isNotNull);
    });

    test('returns a message a user can act on, not a type name', () {
      final message = ApiEnvironment.validate('abc123.ngrok-free.app');

      expect(message, isNotNull);
      expect(message, contains('http'));
    });
  });

  group('ApiEnvironmentState', () {
    test('reports whether an address is configured', () {
      const configured = ApiEnvironmentState(
        baseUrl: 'https://a.example.com',
        source: ApiBaseUrlSource.compileTime,
      );
      const unconfigured = ApiEnvironmentState(
        baseUrl: '',
        source: ApiBaseUrlSource.compileTime,
      );

      expect(configured.isConfigured, isTrue);
      expect(unconfigured.isConfigured, isFalse);
    });

    test('compares by value, so the UI does not rebuild on identical state', () {
      const a = ApiEnvironmentState(
        baseUrl: 'https://a.example.com',
        source: ApiBaseUrlSource.runtimeOverride,
      );
      const b = ApiEnvironmentState(
        baseUrl: 'https://a.example.com',
        source: ApiBaseUrlSource.runtimeOverride,
      );

      expect(a, b);
      expect(a.hashCode, b.hashCode);
    });
  });
}
