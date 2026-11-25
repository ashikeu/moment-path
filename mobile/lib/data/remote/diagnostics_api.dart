import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/network/api_client.dart';
import '../../core/network/api_failure.dart';

class PingResult {
  const PingResult({
    required this.service,
    required this.apiVersion,
    required this.environment,
    required this.serverTime,
  });

  final String service;
  final String apiVersion;
  final String environment;
  final DateTime serverTime;

  /// Difference between the device clock and the server clock.
  ///
  /// Worth surfacing: Moment capture timestamps are treated as evidence of when something
  /// happened, so a badly skewed device clock is a data-integrity problem, not a cosmetic one.
  Duration skewFrom(DateTime deviceTime) => deviceTime.difference(serverTime);

  static PingResult fromJson(Map<String, dynamic> json) {
    final serverTime = DateTime.tryParse(json['serverTime']?.toString() ?? '');

    if (json['service'] is! String || serverTime == null) {
      throw const ApiFailure(
        kind: ApiFailureKind.unexpectedResponse,
        code: 'client_contract_mismatch',
        message: 'The ping response did not match the expected contract.',
      );
    }

    return PingResult(
      service: json['service'] as String,
      apiVersion: json['apiVersion']?.toString() ?? 'unknown',
      environment: json['environment']?.toString() ?? 'unknown',
      serverTime: serverTime,
    );
  }
}

class HealthCheckResult {
  const HealthCheckResult({
    required this.name,
    required this.status,
    required this.durationMs,
    this.description,
  });

  final String name;
  final String status;
  final double durationMs;
  final String? description;

  bool get isHealthy => status == 'healthy';
}

class HealthResult {
  const HealthResult({
    required this.status,
    required this.service,
    required this.environment,
    required this.checkedAt,
    required this.totalDurationMs,
    required this.checks,
  });

  final String status;
  final String service;
  final String environment;
  final DateTime checkedAt;
  final double totalDurationMs;
  final List<HealthCheckResult> checks;

  bool get isHealthy => status == 'healthy';

  static HealthResult fromJson(Map<String, dynamic> json) {
    final rawChecks = json['checks'];

    return HealthResult(
      status: json['status']?.toString() ?? 'unhealthy',
      service: json['service']?.toString() ?? 'unknown',
      environment: json['environment']?.toString() ?? 'unknown',
      checkedAt:
          DateTime.tryParse(json['checkedAt']?.toString() ?? '') ?? DateTime.now(),
      totalDurationMs: (json['totalDurationMs'] as num?)?.toDouble() ?? 0,
      checks: rawChecks is List
          ? rawChecks
              .whereType<Map>()
              .map((entry) => HealthCheckResult(
                    name: entry['name']?.toString() ?? 'unknown',
                    status: entry['status']?.toString() ?? 'unhealthy',
                    durationMs: (entry['durationMs'] as num?)?.toDouble() ?? 0,
                    description: entry['description']?.toString(),
                  ))
              .toList(growable: false)
          : const [],
    );
  }
}

/// Reachability and dependency checks.
///
/// These are the only endpoints that exist in Phase 1, and they are what proves the whole path
/// works: release APK on a device, through the tunnel, into the API, down to SQL Server.
class DiagnosticsApi {
  DiagnosticsApi(this._dio);

  final Dio _dio;

  Future<PingResult> ping() {
    return runApiCall(() async {
      final response = await _dio.get<Map<String, dynamic>>('/api/v1/ping');
      return PingResult.fromJson(response.data ?? const {});
    });
  }

  /// Liveness. Does not touch the database, so it still answers while SQL Server is down,
  /// which is what makes it useful for telling "tunnel is broken" apart from "database is down".
  Future<HealthResult> liveness() {
    return runApiCall(() async {
      final response = await _dio.get<Map<String, dynamic>>('/health/live');
      return HealthResult.fromJson(response.data ?? const {});
    });
  }

  /// Readiness, including SQL Server connectivity.
  Future<HealthResult> databaseHealth() {
    return runApiCall(() async {
      final response = await _dio.get<Map<String, dynamic>>('/health/db');
      return HealthResult.fromJson(response.data ?? const {});
    });
  }
}

final diagnosticsApiProvider = Provider<DiagnosticsApi>(
  (ref) => DiagnosticsApi(ref.watch(dioProvider)),
);

/// The end-to-end check shown on the diagnostics screen. Refresh with `ref.invalidate`.
final backendReachabilityProvider = FutureProvider<HealthResult>(
  (ref) => ref.watch(diagnosticsApiProvider).databaseHealth(),
);

final pingProvider = FutureProvider<PingResult>(
  (ref) => ref.watch(diagnosticsApiProvider).ping(),
);
