import '../../../data/local/app_database.dart';
import '../domain/moment.dart';

/// Reading the stored orientation off a local row.
///
/// The column is an `int?` because drift stores an index, and a null means "no server answer has
/// been applied to this row yet" - which happens for a Moment still in the queue and for one
/// captured before the column existed (schema 4). Both read as no rotation, which is what any
/// decoder assumes about a file that says nothing.
///
/// An extension rather than a column mapping, so that the generated row class stays what drift
/// generated. It sits in the data tier rather than the domain because it reaches into a drift
/// row, and the domain does not know drift exists.
extension CapturedMomentOrientation on CapturedMoment {
  MediaOrientation get orientation {
    final stored = mediaOrientation;

    if (stored == null || stored < 0 || stored >= MediaOrientation.values.length) {
      return MediaOrientation.normal;
    }

    return MediaOrientation.values[stored];
  }
}
