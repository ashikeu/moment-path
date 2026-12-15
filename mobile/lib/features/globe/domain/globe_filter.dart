/// What Globe is being asked for beyond the rectangle (G-01).
///
/// Two separate ideas live in this file and the split is the design. [GlobeFilter] is what the user
/// chose - "the past week", "photos only" - and it is a *relative* thing that means something
/// different at every instant. [ResolvedGlobeFilter] is what a request carries: absolute instants,
/// fixed once, so that the two requests one view is made of cannot disagree about when "a week ago"
/// was.
library;

/// How far back Globe is looking.
///
/// Named windows rather than a date picker, because a discovery map is browsed rather than
/// searched: "is anything new near here" is the question, and it is asked by tapping once. A pair of
/// calendars is the right control for the user's own history, where they are looking for a day they
/// remember - and Your Moment is where that belongs.
enum GlobeWindow {
  anyTime('Any time', null),
  pastDay('Past day', Duration(days: 1)),
  pastWeek('Past week', Duration(days: 7)),
  pastMonth('Past month', Duration(days: 30)),
  pastYear('Past year', Duration(days: 365));

  const GlobeWindow(this.label, this.length);

  /// What the chip says. Also what the status strip says when the view is empty.
  final String label;

  /// How long the window is, or null for no floor at all.
  ///
  /// A month is 30 days and a year is 365, which is a simplification and is the right one here: the
  /// alternative is a calendar month, so that "past month" means a different length depending on
  /// when it is asked, for a filter nobody is using to count anything.
  final Duration? length;
}

/// Which public Moments qualify, by the file attached to them.
///
/// Mirrors the server's `GlobeMediaFilterDto` member for member. The wire names are its, so they
/// are written out in [wireName] rather than derived from these - a Dart enum renamed for the sake
/// of a label must not change a URL.
enum GlobeMediaChoice {
  any('Anything', 'any'),
  withMedia('Photos & videos', 'withMedia'),
  photos('Photos', 'photos'),
  videos('Videos', 'videos'),
  textOnly('Text only', 'textOnly');

  const GlobeMediaChoice(this.label, this.wireName);

  final String label;
  final String wireName;
}

/// The filter as the user set it: a window and a kind of media.
///
/// **Relative, and so not something a request can carry.** "The past week" is a different week every
/// second, which is why [resolve] exists and why nothing here produces query parameters.
class GlobeFilter {
  const GlobeFilter({
    this.window = GlobeWindow.anyTime,
    this.media = GlobeMediaChoice.any,
  });

  /// What Globe opens on: everything public, everywhere, ever.
  static const GlobeFilter none = GlobeFilter();

  final GlobeWindow window;
  final GlobeMediaChoice media;

  /// Whether this asks for anything at all.
  ///
  /// Read by the screen, which says what is being filtered out only when something is - a chip row
  /// announcing "Any time, Anything" on every view would be chrome that means nothing.
  bool get isUnfiltered =>
      window == GlobeWindow.anyTime && media == GlobeMediaChoice.any;

  GlobeFilter copyWith({GlobeWindow? window, GlobeMediaChoice? media}) =>
      GlobeFilter(window: window ?? this.window, media: media ?? this.media);

  /// Fixes the window to an instant, for one view's pair of requests.
  ///
  /// **Resolved once per fetch, not once per call, and that is a correctness rule rather than an
  /// optimisation.** Globe asks for counts and then, if the count is small enough, for the Moments
  /// themselves. With a window resolved inside each call, the second request's floor would be a few
  /// hundred milliseconds later than the first's - so the app would decide "these 98 will fit in one
  /// response" from one set of Moments and then draw a slightly different set, with a Moment
  /// captured in between falling through the gap. Resolving here, at the top of the fetch, makes the
  /// two requests questions about the same week.
  ///
  /// Resolved per fetch rather than once when the user taps, so the window does not go stale while
  /// the map is open: panning after an hour asks about the hour that just ended, not the one that
  /// had just ended when the chip was tapped.
  ResolvedGlobeFilter resolve(DateTime now) => ResolvedGlobeFilter(
        capturedAfter: switch (window.length) {
          final Duration length => now.toUtc().subtract(length),
          null => null,
        },
        media: media,
      );

  @override
  bool operator ==(Object other) =>
      other is GlobeFilter && other.window == window && other.media == media;

  @override
  int get hashCode => Object.hash(window, media);

  @override
  String toString() => 'GlobeFilter(${window.name}, ${media.name})';
}

/// A filter as a request carries it: absolute, and the same for every call in one view.
class ResolvedGlobeFilter {
  const ResolvedGlobeFilter({this.capturedAfter, this.media = GlobeMediaChoice.any});

  static const ResolvedGlobeFilter none = ResolvedGlobeFilter();

  /// The earliest capture time, inclusive, or null for no floor.
  ///
  /// There is no `capturedBefore` here even though the server takes one. Nothing in the product
  /// asks "before" of a public map - a window that ends in the past is a search rather than a
  /// browse - and a parameter the app never sends is a parameter whose behaviour nothing here can
  /// hold to anything. The server's half is tested on the server.
  final DateTime? capturedAfter;

  final GlobeMediaChoice media;

  /// The filter as the API spells it.
  ///
  /// **UTC with a `Z`, deliberately.** The round-trip form of a local time ends in `+06:00`, and a
  /// bare `+` in a query string decodes to a space - so the server would see a timestamp it cannot
  /// parse and answer 400, for a request that looks perfectly correct in a log. `toUtc()` leaves a
  /// `Z` and nothing to escape.
  ///
  /// Absent keys rather than nulls, because an omitted parameter is "no floor" on the server and a
  /// present empty one is a parse error.
  Map<String, dynamic> get queryParameters => {
        if (capturedAfter != null)
          'capturedAfter': capturedAfter!.toUtc().toIso8601String(),
        if (media != GlobeMediaChoice.any) 'media': media.wireName,
      };

  @override
  bool operator ==(Object other) =>
      other is ResolvedGlobeFilter &&
      other.capturedAfter == capturedAfter &&
      other.media == media;

  @override
  int get hashCode => Object.hash(capturedAfter, media);
}
