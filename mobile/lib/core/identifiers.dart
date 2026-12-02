import 'dart:math';

/// Generates the device-side identifiers that make synchronisation idempotent.
///
/// Every journey, fix and gap is named by the device before the network is involved, because
/// recording has to start with no connection at all and a retry must be able to say "this exact
/// point" rather than "another point like it". The server's unique indexes are built on these
/// identifiers.
///
/// Written here rather than taken from a package for two reasons. The output must match the
/// character set the API accepts — letters, digits, hyphen and underscore, at most 64 characters
/// — and a project that adds a dependency for twenty lines of code accumulates dependencies it
/// cannot justify.
abstract final class Identifiers {
  static final Random _random = Random.secure();

  /// A sortable, collision-resistant identifier.
  ///
  /// The timestamp prefix comes first so that identifiers generated in sequence also sort in
  /// sequence, which makes a database of them far easier to read while debugging. The random
  /// suffix is what actually prevents collisions, including between two devices and across a
  /// clock that has been set backwards.
  static String generate([String prefix = '']) {
    final milliseconds = DateTime.now().toUtc().millisecondsSinceEpoch;
    final timePart = milliseconds.toRadixString(36).padLeft(9, '0');

    // 48 bits of randomness, in two draws because Random.nextInt is limited to 2^32.
    final high = _random.nextInt(1 << 24).toRadixString(36).padLeft(5, '0');
    final low = _random.nextInt(1 << 24).toRadixString(36).padLeft(5, '0');

    final body = '$timePart$high$low';

    return prefix.isEmpty ? body : '$prefix-$body';
  }
}
