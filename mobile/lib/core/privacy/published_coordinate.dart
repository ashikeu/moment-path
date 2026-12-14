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
  /// The projector's one-kilometre disc plus the slack that rounding to three places adds.
  /// **Drawn to scale on both maps**, which is the only way a user can be told that a marker is not
  /// a position: a number in a caption is read once and forgotten, and a circle is there every time
  /// they look.
  static const double maxErrorMeters = 1080;
}
