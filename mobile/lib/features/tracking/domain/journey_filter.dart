/// The date window a history list is showing.
///
/// Presets plus a custom range, because both are asked for by P-09 and because a preset is what
/// a user actually wants nine times in ten. Every preset resolves against a supplied "now" rather
/// than reading the clock itself, which is what makes the boundaries testable - and the
/// boundaries are the part that goes wrong.
enum JourneyDateRange {
  all,
  today,
  last7Days,
  last30Days,
  custom;

  String get label => switch (this) {
        JourneyDateRange.all => 'All time',
        JourneyDateRange.today => 'Today',
        JourneyDateRange.last7Days => 'Last 7 days',
        JourneyDateRange.last30Days => 'Last 30 days',
        JourneyDateRange.custom => 'Custom range',
      };
}

/// A resolved window, in local time, ready to send.
///
/// Local rather than UTC on purpose: "today" means the user's today. The day a journey belongs to
/// is the day it was on the clock they were looking at, so a window built in UTC would put an
/// evening walk in Dhaka on the wrong date. The values are converted to UTC only when they reach
/// the wire.
class JourneyFilter {
  const JourneyFilter({
    this.range = JourneyDateRange.all,
    this.from,
    this.to,
  });

  final JourneyDateRange range;
  final DateTime? from;
  final DateTime? to;

  bool get isFiltered => range != JourneyDateRange.all;

  /// Builds the filter for a preset, measured from [now] in local time.
  ///
  /// `today` runs from local midnight to the end of the day rather than from "24 hours ago", so a
  /// journey at 08:00 is still in Today at 23:00 - which is what the word means.
  ///
  /// The multi-day presets are inclusive of today and count back whole days, so "Last 7 days"
  /// covers seven calendar days ending with today rather than six and a fraction.
  static JourneyFilter preset(JourneyDateRange range, DateTime now) {
    final local = now.toLocal();
    final startOfToday = DateTime(local.year, local.month, local.day);
    final endOfToday = startOfToday.add(const Duration(days: 1));

    return switch (range) {
      JourneyDateRange.all => const JourneyFilter(),
      JourneyDateRange.today => JourneyFilter(
          range: range,
          from: startOfToday,
          to: endOfToday,
        ),
      JourneyDateRange.last7Days => JourneyFilter(
          range: range,
          from: startOfToday.subtract(const Duration(days: 6)),
          to: endOfToday,
        ),
      JourneyDateRange.last30Days => JourneyFilter(
          range: range,
          from: startOfToday.subtract(const Duration(days: 29)),
          to: endOfToday,
        ),

      // A custom range carries no dates of its own until the user picks them. Returning a
      // window here would mean inventing one and showing it as their choice.
      JourneyDateRange.custom => JourneyFilter(range: range),
    };
  }

  /// Builds a custom window from two chosen days, inclusive of both.
  ///
  /// The end is pushed to the start of the following day so that a journey recorded at 18:00 on
  /// the last chosen day is inside the window. A user who picks the 1st to the 3rd means all of
  /// the 3rd, not the instant it began.
  ///
  /// Dates given the wrong way round are swapped here, where the intent is unmistakable. The API
  /// deliberately does not do this - a backwards window from a built request is a bug worth
  /// seeing - but two dates chosen in a picker are simply two dates.
  static JourneyFilter customRange(DateTime first, DateTime second) {
    final a = DateTime(first.year, first.month, first.day);
    final b = DateTime(second.year, second.month, second.day);

    final start = a.isAfter(b) ? b : a;
    final end = a.isAfter(b) ? a : b;

    return JourneyFilter(
      range: JourneyDateRange.custom,
      from: start,
      to: end.add(const Duration(days: 1)),
    );
  }

  /// True when this filter has a window the server can be asked about.
  ///
  /// A `custom` range with no dates chosen yet is not one, which is why this is not the same
  /// question as [isFiltered].
  bool get hasWindow => from != null || to != null;
}
