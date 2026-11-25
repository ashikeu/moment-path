import 'package:flutter_riverpod/flutter_riverpod.dart';

import 'app_database.dart';
import 'dao/outbox_dao.dart';

/// The on-device database.
///
/// Overridden in `main` with an instance opened before the first frame, so that device settings
/// such as the API base URL override are available synchronously during start-up instead of the
/// app briefly running with the wrong configuration.
final databaseProvider = Provider<AppDatabase>((ref) {
  throw StateError(
    'databaseProvider must be overridden in ProviderScope. See main().',
  );
});

/// The API base URL override as it was on disk at start-up, or null when none was stored.
final initialApiBaseUrlOverrideProvider = Provider<String?>((ref) => null);

final outboxDaoProvider = Provider<OutboxDao>(
  (ref) => OutboxDao(ref.watch(databaseProvider)),
);

/// Live pending, in-flight and permanently-failed counts for the shared outbox.
final outboxCountsProvider = StreamProvider<OutboxCounts>(
  (ref) => ref.watch(outboxDaoProvider).watchCounts(),
);
