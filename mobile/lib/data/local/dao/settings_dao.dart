
import '../app_database.dart';

/// Device-local settings.
///
/// Only non-sensitive values belong here. Authentication tokens are not settings and will go to
/// platform secure storage when Phase 2 introduces them.
class SettingsDao {
  SettingsDao(this._db);

  final AppDatabase _db;

  /// Runtime override for the API base URL, used so a release APK can be re-pointed at a new
  /// ngrok URL without being rebuilt.
  static const String apiBaseUrlOverrideKey = 'api_base_url_override';

  Future<String?> read(String key) async {
    final row = await (_db.select(_db.appSettings)..where((r) => r.key.equals(key)))
        .getSingleOrNull();

    return row?.value;
  }

  Future<void> write(String key, String value) {
    return _db.into(_db.appSettings).insertOnConflictUpdate(
          AppSettingsCompanion.insert(key: key, value: value),
        );
  }

  Future<void> remove(String key) {
    return (_db.delete(_db.appSettings)..where((r) => r.key.equals(key))).go();
  }

  Future<String?> readApiBaseUrlOverride() => read(apiBaseUrlOverrideKey);

  Future<void> writeApiBaseUrlOverride(String value) =>
      write(apiBaseUrlOverrideKey, value);

  Future<void> clearApiBaseUrlOverride() => remove(apiBaseUrlOverrideKey);
}
