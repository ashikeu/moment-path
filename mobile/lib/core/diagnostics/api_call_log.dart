import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../app/config/app_config.dart';

/// One completed API call, kept in memory for the diagnostics screen.
///
/// Only the request path is retained, never the query string or body. Query strings in this
/// product carry coordinates, and a diagnostics screen is something a user may well screenshot
/// and send to someone.
class ApiCallRecord {
  const ApiCallRecord({
    required this.at,
    required this.method,
    required this.path,
    required this.durationMs,
    this.statusCode,
    this.failureCode,
    this.traceId,
  });

  final DateTime at;
  final String method;
  final String path;
  final int durationMs;
  final int? statusCode;
  final String? failureCode;
  final String? traceId;

  bool get succeeded =>
      statusCode != null && statusCode! >= 200 && statusCode! < 300;
}

/// A bounded, newest-first log of recent API calls.
///
/// This exists because a release APK has no debugger attached. Without it, diagnosing why the
/// device cannot reach the API through the tunnel is guesswork.
class ApiCallLog extends Notifier<List<ApiCallRecord>> {
  @override
  List<ApiCallRecord> build() => const [];

  void record(ApiCallRecord record) {
    state = [
      record,
      ...state.take(AppConfig.diagnosticsLogCapacity - 1),
    ];
  }

  void clear() => state = const [];
}

final apiCallLogProvider =
    NotifierProvider<ApiCallLog, List<ApiCallRecord>>(ApiCallLog.new);
