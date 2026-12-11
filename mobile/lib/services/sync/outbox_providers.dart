import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../data/local/providers.dart';
import '../../features/moments/data/moment_sync_handlers.dart';
import '../../features/moments/data/moments_api.dart';
import '../../features/moments/state/moment_providers.dart';
import '../../features/tracking/data/journey_api.dart';
import '../../features/tracking/data/tracking_sync_handlers.dart';
import '../../features/tracking/state/tracking_providers.dart';
import 'outbox_worker.dart';

/// The outbox worker, wired with every feature's handlers.
///
/// Moved here from the tracking providers when Moments became the second producer. The worker is
/// shared infrastructure - one queue, one retry policy, one backoff schedule, one definition of a
/// terminal failure - and leaving its composition inside one feature's file would have made the
/// other feature's handlers look like an afterthought, which is exactly how a handler ends up
/// unregistered and a queue ends up with entries nothing can send.
///
/// Order matters within a feature and not between them: the worker sends in queue order and halts
/// on a retryable failure, so a journey's start still precedes its points regardless of what else
/// is in the list.
final outboxWorkerProvider = Provider<OutboxWorker>((ref) {
  return OutboxWorker(
    ref.watch(outboxDaoProvider),
    handlers: [
      ...trackingOutboxHandlers(
        ref.watch(journeyApiProvider),
        ref.watch(trackingDaoProvider),
      ),
      ...momentOutboxHandlers(
        ref.watch(momentsApiProvider),
        ref.watch(momentDaoProvider),
        removeFile: ref.watch(momentMediaStoreProvider).remove,
      ),
    ],
  );
});
