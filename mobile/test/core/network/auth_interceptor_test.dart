import 'dart:async';
import 'dart:typed_data';

import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:moment_path/core/network/api_client.dart';
import 'package:moment_path/core/network/api_failure.dart';
import 'package:moment_path/core/network/auth_interceptor.dart';
import 'package:moment_path/data/local/providers.dart';
import 'package:moment_path/features/auth/data/auth_api.dart';
import 'package:moment_path/features/auth/state/auth_controller.dart';

import '../../support/auth_test_doubles.dart';

/// An adapter that answers from a script and records what it was asked.
///
/// There is no mock-HTTP package in this project's dev dependencies, and this needs none: Dio's
/// seam for exactly this is `httpClientAdapter`, so the whole interceptor chain runs as it does in
/// production and only the socket is replaced. Recording the requests is the point - the assertions
/// here are mostly about *how many* requests were made and *which token* each one carried, neither
/// of which can be seen from the value a caller gets back.
class _ScriptedAdapter implements HttpClientAdapter {
  _ScriptedAdapter(this.statuses);

  /// One status code per request, in order. The last repeats once the script runs out.
  final List<int> statuses;

  final List<RequestOptions> requests = [];

  /// The bearer token each request actually went out with, snapshotted at send time.
  ///
  /// **Not read from [requests] afterwards, and that is not fussiness.** The interceptor retries by
  /// mutating `err.requestOptions` - the same object this adapter was handed for the first attempt -
  /// so a list of options read after the fact shows the *final* header twice and the test reports
  /// that the original request already carried the renewed token. Written first, this assertion
  /// passed while describing something that never happened.
  final List<String?> bearers = [];

  int get callCount => requests.length;

  @override
  Future<ResponseBody> fetch(
    RequestOptions options,
    Stream<Uint8List>? requestStream,
    Future<void>? cancelFuture,
  ) async {
    final index = requests.length;
    requests.add(options);
    bearers.add(options.headers['Authorization'] as String?);

    final status = index < statuses.length ? statuses[index] : statuses.last;

    return ResponseBody.fromString(
      '{"ok":true}',
      status,
      headers: {
        Headers.contentTypeHeader: [Headers.jsonContentType],
      },
    );
  }

  @override
  void close({bool force = false}) {}
}

/// End-to-end tests for the interceptor that renews a session mid-request.
///
/// **Listed as a known gap since the auth work and closed here.** The single-flight renewal
/// underneath was already covered by `auth_controller_test.dart`; what was not covered is the thing
/// the interceptor itself adds - that a 401 is retried *once*, with the new token, and that a
/// persistent 401 cannot become a refresh loop. Those are properties of request counts, and a test
/// that only checks the caller's return value cannot see them.
void main() {
  late FakeTokenStore store;
  late FakeAuthApi api;
  late FakeGoogleSignInService google;
  late ProviderContainer container;
  late _ScriptedAdapter adapter;

  /// Builds a container whose HTTP goes to [adapter] on both clients.
  ///
  /// **Both**, because the retry is deliberately issued on the unauthenticated `dioProvider` rather
  /// than back through the authenticated one - that is what stops the retried request re-entering
  /// this interceptor. A fake installed on one client only would leave the retry trying to open a
  /// real socket, and the test would fail for a reason that has nothing to do with what it asserts.
  Future<void> build({
    required List<int> statuses,
    bool signedIn = true,
  }) async {
    adapter = _ScriptedAdapter(statuses);

    store = FakeTokenStore(
      tokens: signedIn ? testTokens(access: 'stale-token') : null,
      profile: signedIn ? testProfile() : null,
    );

    api = FakeAuthApi()
      ..refreshResult = AuthSession(
        tokens: testTokens(access: 'renewed-token'),
        profile: testProfile(),
        isNewAccount: false,
      );

    google = FakeGoogleSignInService();

    container = ProviderContainer(
      overrides: [
        tokenStoreProvider.overrideWithValue(store),
        authApiProvider.overrideWithValue(api),
        googleSignInServiceProvider.overrideWithValue(google),
        initialApiBaseUrlOverrideProvider.overrideWithValue('https://api.test'),
      ],
    );

    addTearDown(container.dispose);

    container.read(dioProvider).httpClientAdapter = adapter;
    container.read(authenticatedDioProvider).httpClientAdapter = adapter;

    // **The controller restores from storage asynchronously, and every test here depends on it.**
    // Without this the first request goes out before the session exists and is rejected with
    // `client_no_session` - which is correct behaviour, and nothing to do with what these tests
    // assert. Read the controller to start the restore, then let it finish.
    container.read(authControllerProvider);
    await Future<void>.delayed(Duration.zero);
  }

  Dio client() => container.read(authenticatedDioProvider);

  group('a session that has expired mid-request', () {
    test('is renewed once and the request is replayed with the new token', () async {
      await build(statuses: [401, 200]);

      final response = await client().get<dynamic>('/api/v1/moments');

      expect(response.statusCode, 200);
      expect(api.refreshCallCount, 1);

      // Two requests: the one that was refused, and the replay. The replay is what the caller got.
      expect(adapter.callCount, 2);
      expect(adapter.bearers, ['Bearer stale-token', 'Bearer renewed-token']);
    });

    test('does not retry a second time when the renewed token is refused too', () async {
      // **The loop this interceptor exists to prevent.** Without the retried marker, every 401
      // answer would renew and retry forever, and each renewal rotates the refresh token - so the
      // loop would not merely spin, it would churn the credential the server treats a reuse of as
      // theft.
      await build(statuses: [401, 401]);

      await expectLater(
        client().get<dynamic>('/api/v1/moments'),
        throwsA(isA<DioException>()),
      );

      expect(adapter.callCount, 2, reason: 'the original and exactly one retry');
      expect(api.refreshCallCount, 1);
    });

    test('the failure the caller finally sees is a mapped one, not a Dio detail', () async {
      await build(statuses: [401, 401]);

      final failure = await client()
          .get<dynamic>('/api/v1/moments')
          .then<ApiFailure?>((_) => null)
          .onError<DioException>((error, _) => error.error as ApiFailure?);

      expect(failure, isNotNull);
      expect(failure!.kind, ApiFailureKind.unauthenticated);
    });
  });

  group('what is deliberately not retried', () {
    test('a 500 is passed through untouched and renews nothing', () async {
      // Retrying a server error here would be the wrong layer doing it, and renewing a session the
      // server never complained about would spend a refresh token for nothing.
      await build(statuses: [500]);

      await expectLater(
        client().get<dynamic>('/api/v1/moments'),
        throwsA(isA<DioException>()),
      );

      expect(adapter.callCount, 1);
      expect(api.refreshCallCount, 0);
    });

    test('a 403 is not a 401, and is not retried', () async {
      await build(statuses: [403]);

      await expectLater(
        client().get<dynamic>('/api/v1/moments'),
        throwsA(isA<DioException>()),
      );

      expect(adapter.callCount, 1);
      expect(api.refreshCallCount, 0);
    });

    test('a request with no session never reaches the network at all', () async {
      await build(statuses: [200], signedIn: false);

      final failure = await client()
          .get<dynamic>('/api/v1/moments')
          .then<ApiFailure?>((_) => null)
          .onError<DioException>((error, _) => error.error as ApiFailure?);

      expect(failure?.code, 'client_no_session');
      expect(adapter.callCount, 0, reason: 'failing here beats sending an unauthenticated request');
    });
  });

  /// **One assertion is deliberately absent here: the number of renewals.**
  ///
  /// The server rotates the refresh token on every use and treats a reused one as theft, so
  /// concurrent renewals must collapse to one - and they do. `AuthController` holds the single
  /// flight and `auth_controller_test.dart`'s "three callers share one renewal" proves it, by
  /// calling `forceRefresh` three times in a single event-loop turn, which guarantees the overlap.
  ///
  /// That overlap cannot be arranged through the interceptor. Each refusal reaches renewal through
  /// its own chain of asynchronous handlers, so whether the second request arrives before the first
  /// renewal finishes depends on microtask scheduling rather than on anything a test controls here.
  /// `refreshCallCount == 1` passed or failed with the number of pumps before the gate was
  /// released - a test that reports the scheduler, and one that would go green with the
  /// single-flight removed as readily as with it present. What this group asserts instead is what
  /// does hold deterministically: no request is dropped, and none is replayed with a token the
  /// server has already refused.
  group('several requests failing at once', () {
    test('all come back, and every replay carries the renewed token', () async {
      await build(statuses: [401, 401, 401, 200, 200, 200]);

      final responses = await Future.wait([
        client().get<dynamic>('/api/v1/moments'),
        client().get<dynamic>('/api/v1/moments/allowance'),
        client().get<dynamic>('/api/v1/journeys'),
      ]);

      // No request is dropped and none is replayed with the token the server has already refused.
      expect(responses.map((response) => response.statusCode), everyElement(200));
      expect(adapter.callCount, 6, reason: 'three refusals and three replays');
      expect(adapter.bearers.sublist(3), everyElement('Bearer renewed-token'));
    });

  });
}
