import 'dart:io';

import '../domain/moment.dart';

/// Where a captured file lives on this device until, and after, it has been uploaded.
///
/// **The app's documents directory, not a cache directory**, and that is the whole decision. A
/// cache directory is one the operating system may empty whenever it wants space, and a queued
/// Moment whose file has been emptied away is lost data - the one outcome the approved rules
/// forbid. The cost is that these bytes count against the app's storage and have to be deleted
/// deliberately, which is why every deletion path here is paired with a row.
///
/// The camera plugin writes its own temporary file; this moves that file into a place the app
/// controls, under a name the app chose. A capture that depended on a plugin's temporary path
/// surviving a restart would be a capture that sometimes vanished.
class MomentMediaStore {
  MomentMediaStore(this._root);

  /// The directory this store owns. Created on first use rather than at construction, so a store
  /// can be built before the app has touched the disk.
  final Directory _root;

  static const String directoryName = 'moment_media';

  /// Takes ownership of a file the camera produced.
  ///
  /// Renamed rather than copied where the platform allows it, because a rename is one filesystem
  /// operation and a copy of a 64 MiB video is two reads and a write at the moment the user is
  /// waiting for a screen. A rename across devices fails, which is why the copy is still there as
  /// the fallback rather than being assumed unnecessary.
  Future<String> adopt({
    required String sourcePath,
    required String clientMomentId,
    required MomentMediaKind kind,
  }) async {
    await _root.create(recursive: true);

    final target = _pathFor(clientMomentId, kind);
    final source = File(sourcePath);

    try {
      final moved = await source.rename(target);

      return moved.path;
    } on FileSystemException {
      final copied = await source.copy(target);

      // Best effort. A leftover temporary file is the plugin's directory's problem; failing the
      // capture over it would not be.
      try {
        await source.delete();
      } on FileSystemException {
        // Ignored deliberately: the copy succeeded, so nothing is lost.
      }

      return copied.path;
    }
  }

  /// Writes bytes the app already holds, for a photo captured as a buffer rather than a file.
  Future<String> write({
    required List<int> bytes,
    required String clientMomentId,
    required MomentMediaKind kind,
  }) async {
    await _root.create(recursive: true);

    final file = File(_pathFor(clientMomentId, kind));

    await file.writeAsBytes(bytes, flush: true);

    return file.path;
  }

  /// Deletes a file this store holds, if it is still there.
  ///
  /// Never throws. Every caller is a cleanup path, and a cleanup that fails because the tidying
  /// was already done is worse than no cleanup at all.
  Future<void> remove(String path) async {
    try {
      final file = File(path);

      if (await file.exists()) {
        await file.delete();
      }
    } on FileSystemException {
      // Ignored: an orphaned file in the app's own directory is a tidiness problem, and letting
      // it fail a deletion the user asked for would be a correctness one.
    }
  }

  Future<int> sizeOf(String path) async {
    final file = File(path);

    return await file.exists() ? file.length() : 0;
  }

  Future<bool> exists(String path) => File(path).exists();

  /// One file per Moment, named after it.
  ///
  /// Deterministic on purpose: a retried capture writes over its own file rather than leaving a
  /// second copy of the same photo behind, and a row can find its bytes without a second column
  /// to keep in step.
  ///
  /// **Overwriting is now a real case and not only a retry**, since a Moment's file can be
  /// replaced in the viewer (D-69). It is still safe, and the reason is narrower than it was: the
  /// bytes being overwritten are the ones the user has just chosen to discard, and the server has
  /// already accepted the replacement before this is called. A replacement of a *different* kind
  /// lands under a different name, which is why the edit path compares the new path with the old
  /// one and removes the old file when they differ.
  String _pathFor(String clientMomentId, MomentMediaKind kind) =>
      '${_root.path}${Platform.pathSeparator}$clientMomentId.${kind.fileExtension}';
}
