import 'dart:io';
import 'dart:ui' as ui;

import 'package:flutter/rendering.dart';
import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';
import 'package:orbit/core/app_updater.dart';
import 'package:orbit/core/conn.dart';
import 'package:orbit/core/models.dart';
import 'package:orbit/core/store.dart';
import 'package:orbit/main.dart';
import 'package:orbit/ui/look.dart';
import 'package:orbit/ui/pair_page.dart';
import 'package:orbit/ui/panes.dart';

import 'demo.dart';

late Demo demo;
final _key = GlobalKey();

Future<void> _fonts() async {
  Future<void> f(String n, List<String> files) async {
    final l = FontLoader(n);
    for (final x in files) {
      l.addFont(Future.value(ByteData.sublistView(File(x).readAsBytesSync())));
    }
    await l.load();
  }

  await f('Inter', [for (final w in [400, 600, 700]) 'assets/fonts/inter-$w.ttf']);
  final m = Directory('build').existsSync() ? Directory('build').listSync(recursive: true).whereType<File>().where((x) => x.path.endsWith('MaterialIcons-Regular.otf')).firstOrNull : null;
  final sdk = File('${File(Platform.resolvedExecutable).parent.parent.parent.parent.parent.path}/bin/cache/artifacts/material_fonts/MaterialIcons-Regular.otf');
  final any = m ?? (sdk.existsSync() ? sdk : null);
  if (any != null) await f('MaterialIcons', [any.path]);
}

Future<void> shot(WidgetTester t, String name) async {
  await t.pump(const Duration(milliseconds: 500));
  await t.pump(const Duration(milliseconds: 500));
  final b = _key.currentContext!.findRenderObject()! as RenderRepaintBoundary;
  await t.runAsync(() async {
    final i = await b.toImage(pixelRatio: 2), d = await i.toByteData(format: ui.ImageByteFormat.png);
    File('build/shots/phone-$name.png')
      ..createSync(recursive: true)
      ..writeAsBytesSync(bytesOf(d!));
  });
}

Future<void> open(WidgetTester t, {Size size = const Size(400, 840), int tab = 0, List<Pane>? panes, PcState? state, Widget? home}) async {
  t.view.physicalSize = size;
  t.view.devicePixelRatio = 1;
  addTearDown(t.view.reset);
  Panes.I
    ..list = panes ?? [Pane('wifi://me/DCIM', grid: true), Pane(r'E:\Pictures')]
    ..active = 0
    ..clip = [];
  Conn.I.useApi(demo, state ?? Demo.st());
  await t.pumpWidget(const SizedBox());
  await t.pumpWidget(RepaintBoundary(key: _key, child: home ?? OrbitApp(tab: tab)));
  for (final p in Panes.I.list) {
    await p.load();
  }
  await t.pump(const Duration(milliseconds: 400));
  expect(t.takeException(), null);
}

void main() {
  setUpAll(() async {
    TestWidgetsFlutterBinding.ensureInitialized();
    TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger.setMockMethodCallHandler(const MethodChannel('orbit'), (_) async => null);
    await _fonts();
    AppUpdater.setUp(const UpdateConfig(appName: 'Orbit', repo: 'Sezekai/orbit', current: '1.0.0'));
    Look.I.load();
  });
  setUp(() {
    demo = Demo();
    Store.I.prefs = {};
  });

  testWidgets('the panes: browse, select, move to the other pane', (t) async {
    await t.runAsync(demo.paint);
    await open(t);
    expect(find.text('Camera'), findsOneWidget);
    expect(find.text('.hidden'), findsNothing);
    await shot(t, '01-pictures');
    await t.longPress(find.text('Camera'));
    await t.pump();
    await t.tap(find.text('Screenshots'));
    await t.pump();
    expect(Panes.I.now.selected.length, 2);
    await shot(t, '02-selected');
    await t.tap(find.text('Move to…'));
    await t.pumpAndSettle();
    await shot(t, '03-move-to');
    await t.tap(find.text(r'E:\Pictures'));
    await t.pumpAndSettle();
    expect(demo.calls, [r'move 2 E:\Pictures']);
    expect(Panes.I.now.selected, isEmpty);
  });

  testWidgets('swiping goes to the next pane, and folders open and go back', (t) async {
    await t.runAsync(demo.paint);
    await open(t);
    await t.fling(find.byType(PageView), const Offset(-300, 0), 1200);
    await t.pumpAndSettle();
    expect(Panes.I.active, 1);
    await shot(t, '04-pc-pane');
    await t.tap(find.text('Sort').last);
    await t.pumpAndSettle();
    expect(Panes.I.now.path, r'E:\Pictures\Sort');
    await t.binding.handlePopRoute();
    await t.pumpAndSettle();
    expect(Panes.I.now.path, r'E:\Pictures');
    // names sort the way the PC sorts them
    final n = Panes.I.now.items.map((e) => e.name).toList();
    expect(n.indexOf('art_2.png') < n.indexOf('art_10.png'), true);
    Panes.I.compare();
    await shot(t, '05-compared');
    expect(Panes.I.now.marks!.values, contains('only'));
  });

  testWidgets('the foldable opened shows two panes side by side', (t) async {
    await t.runAsync(demo.paint);
    await open(t, size: const Size(820, 760));
    expect(find.text('Camera'), findsOneWidget);
    expect(find.text('Sort'), findsOneWidget);
    await t.longPress(find.text('Wallpapers'));
    await t.pump();
    expect(Panes.I.active, 1);
    await shot(t, '06-foldable');
  });

  testWidgets('cut, then move here', (t) async {
    await t.runAsync(demo.paint);
    await open(t, panes: [Pane(r'E:\Pictures')]);
    await t.longPress(find.text('Sort'));
    await t.pump();
    await t.tap(find.text('Cut'));
    await t.pump();
    await t.tap(find.text('Wallpapers'));
    await t.pumpAndSettle();
    await shot(t, '07-move-here');
    await t.tap(find.text('Move here'));
    await t.pumpAndSettle();
    expect(demo.calls, [r'move 1 E:\Pictures\Wallpapers']);
    expect(Panes.I.clip, isEmpty);
  });

  testWidgets('places, view, more and the shelf open', (t) async {
    await t.runAsync(demo.paint);
    await open(t);
    await t.tap(find.byTooltip('Places'));
    await t.pumpAndSettle();
    await shot(t, '08-places');
    Navigator.of(t.element(find.text('This PC'))).pop();
    await t.pumpAndSettle();
    await t.tap(find.byTooltip('View and more'));
    await t.pumpAndSettle();
    await shot(t, '09-view');
    Navigator.of(t.element(find.text('Flat view'))).pop();
    await t.pumpAndSettle();
    await t.longPress(find.text('Camera'));
    await t.pump();
    await t.tap(find.text('Screenshots'));
    await t.pump();
    await t.tap(find.text('More'));
    await t.pumpAndSettle();
    await shot(t, '10-more');
    await t.tap(find.text('Bulk rename'));
    await t.pumpAndSettle();
    await t.enterText(find.widgetWithText(TextField, 'Or a whole new name'), 'Holiday #');
    await t.pump(const Duration(milliseconds: 400));
    await t.pump();
    expect(find.text('Rename 2'), findsOneWidget);
    await shot(t, '11-bulk-rename');
  });

  testWidgets('a running transfer shows its bar, percentage, time gone and time left', (t) async {
    await t.runAsync(demo.paint);
    await open(t, state: Demo.st(job: true));
    expect(find.textContaining('44%'), findsOneWidget);
    expect(find.textContaining('1:53 elapsed'), findsOneWidget);
    expect(find.textContaining('2:21 left'), findsOneWidget);
    await shot(t, '12-strip');
    await open(t, state: Demo.st(job: true), tab: 1);
    await shot(t, '13-transfers');
    await t.tap(find.text('Pause'));
    await t.pump();
    expect(demo.calls, ['job pause']);
  });

  testWidgets('files already there: choose one by one, then the rest', (t) async {
    await t.runAsync(demo.paint);
    await open(t);
    Conn.I.useApi(demo, Demo.st(ask: true));
    await t.pumpAndSettle();
    expect(find.text('2 files are already there'), findsOneWidget);
    await shot(t, '14-already-there');
    await t.tap(find.widgetWithText(ChoiceChip, 'Keep both').first);
    await t.pump();
    await t.tap(find.widgetWithText(FilledButton, 'Overwrite'));
    await t.pumpAndSettle();
    expect(demo.calls, ['answer q {0: KeepBoth} Overwrite false']);
  });

  testWidgets('history, with undo and fixing names', (t) async {
    await open(t, tab: 2);
    await shot(t, '15-history');
    await t.tap(find.text('Moved 1,202 items to Sort'));
    await t.pumpAndSettle();
    await shot(t, '16-history-item');
    await t.tap(find.text('Fix the names and try again'));
    await t.pumpAndSettle();
    expect(demo.calls, ['fix 1']);
  });

  testWidgets('settings, themes and an update downloading', (t) async {
    await t.runAsync(demo.paint);
    await open(t, tab: 3);
    await shot(t, '17-settings');
    AppUpdater.I.showForScreenshot(Release(version: '1.1.0', page: '', notes: 'Faster.', asset: 'x.apk', size: 30 << 20), done: 12 << 20);
    await t.drag(find.byType(ListView).first, const Offset(0, -900));
    await t.pump(const Duration(milliseconds: 300));
    expect(find.text('40%'), findsOneWidget);
    await shot(t, '18-update');
    AppUpdater.I.resetForScreenshot();
    for (final n in ['Black', 'Multicolour', 'Light']) {
      Look.I.use(n);
      await open(t);
      await shot(t, '19-theme-${n.toLowerCase()}');
    }
    Look.I.use('Dark grey');
  });

  testWidgets('pairing, trouble and a small screen', (t) async {
    await open(t, home: MaterialApp(theme: Look.I.theme(), home: const PairPage(found: [({'name': 'IDEAPAD', 'port': 47851, 'id': 'x'}, '192.168.0.12')])));
    await shot(t, '20-pair');
    await open(t, panes: [Pane(r'E:\Gone')]);
    expect(find.text("This folder can't be shown"), findsOneWidget);
    await open(t, size: const Size(320, 560), state: Demo.st(job: true));
    await shot(t, '21-small');
  });
}
