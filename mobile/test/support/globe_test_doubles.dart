import 'dart:async';

import 'package:dio/dio.dart';
import 'package:moment_path/features/globe/data/globe_api.dart';
import 'package:moment_path/features/globe/domain/globe_area.dart';
import 'package:moment_path/features/globe/domain/globe_models.dart';

/// A [GlobeApi] that answers from memory.
///
/// Subclassed rather than hidden behind a new interface, following the journey doubles: the real
/// class is a thin wrapper over Dio with no logic worth re-stating.
///
/// It records **which query was asked, in order**, which is the thing most of these tests are
/// really about. The rule the app is held to is that it asks for counts first and only asks for
/// Moments once the counts say the answer will be complete - and the only way to check that is to
/// see what was asked and what was not.
class FakeGlobeApi extends GlobeApi {
  FakeGlobeApi() : super(Dio());

  /// What [listClusters] returns, whatever it is asked.
  GlobeClusters clusters = GlobeClusters.empty;

  /// What [listMoments] returns, whatever it is asked.
  GlobeMoments moments = GlobeMoments.empty;

  final List<({GlobeArea area, int zoom})> clusterCalls = [];

  final List<GlobeArea> momentCalls = [];

  Object? clusterFailure;
  Object? momentFailure;

  /// Held to keep the first answer in flight, for testing the state the screen opens in.
  ///
  /// A gate rather than a delay, because a test that waits on a real duration is a test that is
  /// slow when it passes and flaky when the machine is busy.
  Completer<void>? clusterGate;

  @override
  Future<GlobeClusters> listClusters({
    required GlobeArea area,
    required int zoom,
    CancelToken? cancelToken,
  }) async {
    clusterCalls.add((area: area, zoom: zoom));

    if (clusterGate case final gate?) {
      await gate.future;
    }

    if (clusterFailure case final failure?) {
      throw failure;
    }

    return clusters;
  }

  @override
  Future<GlobeMoments> listMoments({
    required GlobeArea area,
    CancelToken? cancelToken,
  }) async {
    momentCalls.add(area);

    if (momentFailure case final failure?) {
      throw failure;
    }

    return moments;
  }
}

/// A cluster response of [count] Moments in one cell, for the decision tests.
GlobeClusters clustersOf(int count, {int zoom = 6}) => GlobeClusters.fromJson({
      'zoom': zoom,
      'clusters': [
        {
          'latitude': 23.8,
          'longitude': 90.4,
          'count': count,
          'cell': {
            'x': 1,
            'y': 2,
            'south': 23.0,
            'north': 24.0,
            'west': 90.0,
            'east': 91.0,
          },
        },
      ],
    });

/// A Moment response with [count] Moments at one published point.
GlobeMoments momentsAtOnePlace(
  int count, {
  bool truncated = false,
  double latitude = 23.8,
  double longitude = 90.4,
}) =>
    GlobeMoments.fromJson({
      'truncated': truncated,
      'moments': [
        for (var index = 0; index < count; index++)
          {
            'id': 'moment-$index',
            'capturedAt': '2026-12-14T09:${index.toString().padLeft(2, '0')}:00Z',
            'latitude': latitude,
            'longitude': longitude,
            'text': 'caption $index',
            'hasMedia': false,
          },
      ],
    });
