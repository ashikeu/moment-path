/// Formatting shared by every screen that shows a figure or a time.
///
/// Kept apart from the widgets so the choices below are testable, because two of them are
/// honesty decisions rather than cosmetics: a distance is never shown with more precision than
/// the fixes justify, and a journey that has recorded nothing says so instead of showing a
/// confident `0.00 km`.
///
/// **Moved out of the tracking feature in Phase 8 part 5**, where it had lived since Phase 3. It
/// was never tracking's: the diagnostics screen was already reaching across a feature boundary for
/// it, and Globe would have been the second to do so. None of these functions knows what a journey
/// is.
abstract final class AppFormats {
  /// A distance, at a precision the data supports.
  ///
  /// Under a kilometre is shown in whole metres. GPS accuracy is a handful of metres at best, so
  /// a decimal place here would be invented precision.
  static String distance(double meters) {
    if (meters < 1) {
      return '0 m';
    }

    if (meters < 1000) {
      return '${meters.round()} m';
    }

    return '${(meters / 1000).toStringAsFixed(2)} km';
  }

  /// A duration as hours and minutes, or minutes and seconds for a short one.
  static String duration(Duration value) {
    if (value.isNegative) {
      return '0m';
    }

    final hours = value.inHours;
    final minutes = value.inMinutes.remainder(60);

    if (hours > 0) {
      return '${hours}h ${minutes}m';
    }

    if (minutes > 0) {
      return '${minutes}m';
    }

    return '${value.inSeconds}s';
  }

  /// How long ago something happened, in words.
  static String since(DateTime moment, DateTime now) {
    final elapsed = now.difference(moment);

    if (elapsed.isNegative || elapsed.inSeconds < 10) {
      return 'just now';
    }

    return '${duration(elapsed)} ago';
  }

  /// A time of day, as 24-hour `hh:mm`.
  ///
  /// Shown in the device's local time, which is what the user recognises. The stored value is
  /// unambiguous regardless, since timestamps are kept with their offset.
  static String timeOfDay(DateTime moment) {
    final local = moment.toLocal();

    return '${local.hour.toString().padLeft(2, '0')}:'
        '${local.minute.toString().padLeft(2, '0')}';
  }

  /// A short calendar date, as `yyyy-MM-dd`.
  static String date(DateTime moment) {
    final local = moment.toLocal();

    return '${local.year.toString().padLeft(4, '0')}-'
        '${local.month.toString().padLeft(2, '0')}-'
        '${local.day.toString().padLeft(2, '0')}';
  }

  /// A count with its noun, pluralised.
  static String count(int value, String singular, [String? plural]) =>
      '$value ${value == 1 ? singular : (plural ?? '${singular}s')}';
}
