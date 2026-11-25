import 'package:flutter/material.dart';

/// Design tokens.
///
/// Every spacing, radius, duration and colour in the app resolves to a value here. The point is
/// that a later visual change is one edit in one file rather than a hunt through widgets, and
/// that screens built in different phases still look like one product.
abstract final class Spacing {
  static const double xs = 4;
  static const double sm = 8;
  static const double md = 16;
  static const double lg = 24;
  static const double xl = 32;
  static const double xxl = 48;
}

abstract final class Radii {
  static const double sm = 8;
  static const double md = 12;
  static const double lg = 20;

  static const BorderRadius cardRadius = BorderRadius.all(Radius.circular(md));
  static const BorderRadius sheetRadius = BorderRadius.vertical(top: Radius.circular(lg));
}

abstract final class Motion {
  /// Deliberately short. The product is used outdoors, one-handed, often in a hurry.
  static const Duration fast = Duration(milliseconds: 120);
  static const Duration normal = Duration(milliseconds: 220);
}

abstract final class Sizes {
  /// Minimum touch target. Android accessibility guidance is 48dp; nothing tappable goes below.
  static const double minTouchTarget = 48;
  static const double iconSm = 18;
  static const double iconMd = 24;
  static const double iconLg = 40;
  static const double emptyStateIcon = 56;
}

/// Seed colours.
///
/// A single seed drives the light and dark schemes, so contrast ratios stay consistent and both
/// themes are maintained by construction rather than by hand-picking two palettes.
abstract final class AppColors {
  /// A deep teal: map-friendly, distinct from the usual blue, and legible over both light and
  /// dark map tiles.
  static const Color seed = Color(0xFF0F6E6E);

  /// Reserved semantic colours that must not be derived from the scheme, because their meaning
  /// is fixed across themes.
  static const Color trackingActive = Color(0xFF1B873F);
  static const Color trackingPaused = Color(0xFFB2641A);
  static const Color trackingGap = Color(0xFF8A8A8E);
  static const Color syncPending = Color(0xFF8A6D00);
}
