import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:moment_path/features/globe/domain/globe_filter.dart';
import 'package:moment_path/features/globe/presentation/globe_filter_bar.dart';

/// Tests for the two chips Globe is filtered from (G-01).
///
/// The bar on its own, away from the map: what it says, what it offers, and what it reports. The
/// screen's own tests cover what happens to the request when one of these is tapped.
void main() {
  Future<void> pumpBar(
    WidgetTester tester, {
    GlobeFilter filter = GlobeFilter.none,
    ValueChanged<GlobeWindow>? onWindow,
    ValueChanged<GlobeMediaChoice>? onMedia,
    VoidCallback? onClear,
  }) {
    return tester.pumpWidget(
      MaterialApp(
        home: Scaffold(
          body: GlobeFilterBar(
            filter: filter,
            onWindow: onWindow ?? (_) {},
            onMedia: onMedia ?? (_) {},
            onClear: onClear ?? () {},
          ),
        ),
      ),
    );
  }

  testWidgets('the menu offers every window, with any time first', (tester) async {
    // "Any time" first is what a user scanning for "show me everything again" looks for, and the
    // menu is drawn in declaration order rather than sorted.
    await pumpBar(tester);

    await tester.tap(find.text('Any time'));
    await tester.pumpAndSettle();

    for (final window in GlobeWindow.values) {
      expect(find.text(window.label), findsWidgets);
    }

    final first = tester.getTopLeft(find.text('Any time').last);
    final last = tester.getTopLeft(find.text(GlobeWindow.pastYear.label));

    expect(first.dy, lessThan(last.dy));
  });

  testWidgets('the menu offers every kind of media', (tester) async {
    await pumpBar(tester);

    await tester.tap(find.text('Anything'));
    await tester.pumpAndSettle();

    for (final media in GlobeMediaChoice.values) {
      expect(find.text(media.label), findsWidgets);
    }
  });

  testWidgets('a chip reports the choice rather than applying it', (tester) async {
    // The bar holds no state. The filter lives in a provider the screen owns, so a bar that
    // remembered a choice of its own would be a second answer to the question the chips display.
    final windows = <GlobeWindow>[];
    final media = <GlobeMediaChoice>[];

    await pumpBar(tester, onWindow: windows.add, onMedia: media.add);

    await tester.tap(find.text('Any time'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Past month').last);
    await tester.pumpAndSettle();

    await tester.tap(find.text('Anything'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Photos').last);
    await tester.pumpAndSettle();

    expect(windows, [GlobeWindow.pastMonth]);
    expect(media, [GlobeMediaChoice.photos]);

    // Still showing what it was given, because that is the filter as the screen knows it.
    expect(find.text('Any time'), findsOneWidget);
  });

  testWidgets('a filtering chip is tinted and an idle one is not', (tester) async {
    // So "something is being left out of this map" is legible without reading either word - which
    // matters on a surface where an absence is otherwise indistinguishable from an empty world.
    Color colourOf(String label) {
      final material = tester.widget<Material>(
        find.ancestor(of: find.text(label), matching: find.byType(Material)).first,
      );

      return material.color!;
    }

    await pumpBar(
      tester,
      filter: const GlobeFilter(window: GlobeWindow.pastWeek),
    );

    final theme = ThemeData();

    expect(colourOf('Past week'), theme.colorScheme.secondaryContainer);
    expect(colourOf('Anything'), isNot(theme.colorScheme.secondaryContainer));
  });

  testWidgets('each chip says which dimension it is, for a screen reader', (tester) async {
    // "Past week" alone does not say what it is a week of, and the chips are heard one at a time.
    await pumpBar(
      tester,
      filter: const GlobeFilter(
        window: GlobeWindow.pastWeek,
        media: GlobeMediaChoice.videos,
      ),
    );

    expect(find.bySemanticsLabel('When: Past week'), findsOneWidget);
    expect(find.bySemanticsLabel('What: Videos'), findsOneWidget);
  });

  testWidgets('the clear control appears only when there is something to clear', (tester) async {
    var cleared = 0;

    await pumpBar(tester, onClear: () => cleared++);

    expect(find.byIcon(Icons.filter_alt_off_outlined), findsNothing);

    await pumpBar(
      tester,
      filter: const GlobeFilter(media: GlobeMediaChoice.textOnly),
      onClear: () => cleared++,
    );

    await tester.tap(find.byIcon(Icons.filter_alt_off_outlined));
    await tester.pump();

    expect(cleared, 1);
  });
}
