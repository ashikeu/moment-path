/// The shape of a published coordinate, as this app understands it (A-02).
///
/// **Copies of server constants, and the copy is stated rather than hidden.** The server owns these
/// numbers - `PublicCoordinate.DecimalPlaces` and `PublicLocationProjector.MaxPublishedErrorMeters` -
/// and reports [maxErrorMeters] on every answer that carries a published point, so a client never
/// has to guess. These exist for the two cases where asking is not possible: grouping Globe's
/// Moments into places, which happens on a response that does not carry the figure, and drawing a
/// circle for an older row whose server answer predates the field.
///
/// In `core/` because two features need them. Globe reads them to draw other people's places; Your
/// Moment reads them to draw what Globe published about the user's own. A feature importing another
/// feature's domain for a constant is the import that makes the layering rule decorative.
abstract final class PublishedCoordinate {
  /// How many decimal places a published coordinate carries.
  ///
  /// Three, which is a step of about 111 m - and the reason Globe's lattice has a deepest zoom
  /// rather than an arbitrary one: a cell finer than the step between two published points cannot
  /// group anything.
  static const int decimalPlaces = 3;

  /// How far a published point can be from the capture it stands for, in metres.
  ///
  /// Three terms: the projector's one-kilometre disc, how far a place can sit from the centre of
  /// its privacy cell, and the slack that rounding to three places adds. **Drawn to scale on both
  /// maps**, which is the only way a user can be told that a marker is not a position: a number in
  /// a caption is read once and forgotten, and a circle is there every time they look.
  ///
  /// **It was 1,080 m until D-84 added cells.** A published point is now a cell's point rather than
  /// a place's, so the distance from a place in a corner of its cell to the point published for it
  /// carries the cell's half-diagonal as well - about 315 m at the equator, where a degree of
  /// longitude is widest. The offset itself is unchanged at a kilometre; the circle grew because
  /// the honest figure grew, and a circle smaller than the real error is a map that lies about
  /// itself.
  ///
  /// Rounded **up** from the server's 1,394.51 m, because a bound is a promise that nothing exceeds
  /// it: half a metre of slack costs a user nothing, and half a metre short would draw a circle a
  /// published point can fall outside of.
  static const double maxErrorMeters = 1395;

  /// [maxErrorMeters] as a person says it, for the sentences that have to say it.
  ///
  /// **One string, because five surfaces were each carrying their own.** Globe's empty state, the
  /// public place sheet, the first-publish dialog, the viewer's disclosure and
  /// `CapturedPlace.whatGlobeShows` all told the user "about a kilometre", each as its own literal,
  /// each describing a number none of them referred to. Nothing connected the words to the figure,
  /// so a change to the server's `MaxPublishedErrorMeters` would have left five screens stating a
  /// bound the product no longer had - the failure that part 10 found one instance of and spent a
  /// part correcting.
  ///
  /// **Prose, not arithmetic.** "1.08 km" is not what the sentence should say, and generating "about
  /// two kilometres" from 2,160 is a number-to-words problem nobody should solve here. So the words
  /// stay written and `published_coordinate_test.dart` holds [maxErrorMeters] to the range they can
  /// honestly describe: change the constant far enough and a test fails, naming the screens.
  static const String approximateBound = 'about a kilometre';
}
