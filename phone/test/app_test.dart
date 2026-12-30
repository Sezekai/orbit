import 'dart:io';
import 'dart:ui' as ui;

import 'package:archive/archive.dart';
import 'package:flutter/rendering.dart';
import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';
import 'package:orbit/core/app_updater.dart';
import 'package:orbit/core/conn.dart';
import 'package:orbit/core/models.dart';
import 'package:orbit/core/store.dart';
import 'package:orbit/main.dart';
import 'package:orbit/ui/files_page.dart';
import 'package:orbit/ui/look.dart';
import 'package:orbit/ui/pair_page.dart';
import 'package:orbit/ui/panes.dart';
import 'package:orbit/ui/settings_page.dart';
import 'package:orbit/ui/tabs_page.dart';
import 'package:orbit/ui/tiles.dart';
import 'package:orbit/ui/viewer.dart';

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
    // laid out like the PC: the columns fill the width, and rows are as close above as the files are beside each other
    final g = t.state<TilesState>(find.byType(Tiles));
    expect((g.pitch * g.cols - 392).abs() < 1, true);
    expect(g.rowPics.any((p) => p < g.size * .9), true);
    for (var r = 0; r < g.rows.length; r++) {
      expect(g.rows[r] - g.rowPics[r], lessThan(3 * 17 + 16));
    }
    // sharp: at least as many pixels as the screen shows
    expect(demo.asked.reduce((a, b) => a < b ? a : b), greaterThanOrEqualTo(g.size.floor()));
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

  testWidgets('names wrap like on the PC, three lines at most', (t) async {
    final n = Names(TextScaler.noScaling);
    expect(n.lines('Camera', 110), ['Camera']);
    expect(n.lines('Edited Photos and Their Original Files', 110).length, greaterThan(1));
    final long = n.lines('__akagi_mako_ballroom_e_youkoso_drawn_by_yijian_ma__1701b7de8a2b177c.jpg', 110);
    expect(long.length, 3);
    expect(long.last.endsWith('…'), true);
  });

  testWidgets('opens with the PC in one tab and the phone in the other', (t) async {
    await t.runAsync(demo.paint);
    Store.I.link = PcLink(id: 'x', name: 'IDEAPAD', ip: '127.0.0.1', port: 1, token: 't', phoneId: 'me');
    addTearDown(() => Store.I.link = null);
    // a week later: whatever was open before, it starts again from the PC and the phone
    Store.I.prefs = {'panes': [for (final p in [r'E:\A', r'E:\B', 'wifi://me/DCIM']) {'path': p, 'grid': true}], 'active': 1, 'left': DateTime.now().subtract(const Duration(days: 7)).millisecondsSinceEpoch};
    Panes.I.load();
    expect(Panes.I.list.map((p) => p.path), ['pc:', 'wifi://me']);
    expect(Panes.I.active, 0);
    // a minute later: Android had closed it, so it comes back as it was
    Store.I.prefs['panes'] = [for (final p in [r'E:\A', r'E:\B', 'wifi://me/DCIM']) {'path': p, 'grid': true}];
    Store.I.prefs['left'] = DateTime.now().subtract(const Duration(minutes: 1)).millisecondsSinceEpoch;
    Panes.I.load();
    expect(Panes.I.list.length, 3);
    expect(Panes.I.active, 1);
    await open(t, panes: [Pane('pc:'), Pane('wifi://me', grid: true)]);
    // This PC lists its drives straight away
    expect(find.text("This folder can't be shown"), findsNothing);
    expect(find.text('Art (E:)'), findsOneWidget);
    expect(find.textContaining('% full'), findsWidgets);
    // only the open tab has its name
    expect(find.text('This PC'), findsOneWidget);
    expect(find.text('This phone'), findsNothing);
    await shot(t, '00-opens');
  });

  testWidgets('many tabs never scroll, and can be seen and closed', (t) async {
    await t.runAsync(demo.paint);
    await open(t, size: const Size(353, 790), panes: [for (var i = 0; i < 9; i++) Pane(i.isEven ? 'E:\\Pictures\\A long folder name $i' : 'wifi://me/DCIM$i', grid: true)]);
    Panes.I.show(4);
    await t.pumpAndSettle();
    expect(find.descendant(of: find.byType(FilesPage), matching: find.byWidgetPredicate((w) => w is ListView && w.scrollDirection == Axis.horizontal)), findsNothing);
    await shot(t, '22-many-tabs');
    await t.tap(find.byTooltip('View tabs'));
    await t.pumpAndSettle();
    await shot(t, '23-view-tabs');
    await t.tap(find.byTooltip('Close DCIM1'));
    await t.pumpAndSettle();
    expect(Panes.I.list.length, 8);
    expect(Panes.I.now.path, contains('name 4'));
    await t.fling(find.text('A long folder name 0'), const Offset(-300, 0), 1500);
    await t.pumpAndSettle();
    expect(Panes.I.list.length, 7);
    await t.tap(find.text('DCIM3'));
    await t.pumpAndSettle();
    expect(Panes.I.now.path, 'wifi://me/DCIM3');
    expect(find.byType(TabsPage), findsNothing);
  });

  testWidgets('swiping down closes a picture; a small nudge or a pinch does not', (t) async {
    await t.runAsync(demo.paint);
    await open(t);
    await t.tap(find.text('art_10.png'));
    await t.pumpAndSettle();
    expect(find.byType(Viewer), findsOneWidget);
    await t.drag(find.byType(Viewer), const Offset(0, 60));
    await t.pumpAndSettle();
    expect(find.byType(Viewer), findsOneWidget);
    await t.fling(find.byType(Viewer), const Offset(-300, 0), 1200);
    await t.pumpAndSettle();
    expect(find.byType(Viewer), findsOneWidget);
    // two fingers moving apart up and down zoom, and then dragging moves the picture
    final a = await t.startGesture(const Offset(200, 400)), b = await t.startGesture(const Offset(200, 440));
    for (var i = 0; i < 10; i++) {
      await a.moveBy(const Offset(0, -12));
      await b.moveBy(const Offset(0, 12));
      await t.pump();
    }
    await a.up();
    await b.up();
    await t.pumpAndSettle();
    expect(find.byType(Viewer), findsOneWidget);
    await t.drag(find.byType(Viewer), const Offset(0, 300));
    await t.pumpAndSettle();
    expect(find.byType(Viewer), findsOneWidget);
    Navigator.of(t.element(find.byType(Viewer))).pop();
    await t.pumpAndSettle();
    await t.tap(find.text('art_10.png'));
    await t.pumpAndSettle();
    final g = await t.startGesture(const Offset(200, 300));
    for (var i = 0; i < 10; i++) {
      await g.moveBy(const Offset(0, 22));
      await t.pump();
    }
    await shot(t, '24-swiping-down');
    await g.up();
    await t.pumpAndSettle();
    expect(find.byType(Viewer), findsNothing);
    expect(find.text('Camera'), findsOneWidget);
  });

  testWidgets('the phone list, and folders in the theme colour', (t) async {
    await t.runAsync(demo.paint);
    await open(t, size: const Size(353, 790), panes: [Pane(r'E:\Pictures'), Pane('wifi://me')]);
    await shot(t, '25-list');
    Store.I.prefs['yellow'] = false;
    Look.I.use('Midnight blue');
    await open(t, size: const Size(353, 790), panes: [Pane(r'E:\Pictures', grid: true)]);
    await t.drag(find.byType(ListView).first, const Offset(0, -250));
    await t.pumpAndSettle();
    await shot(t, '26-own-folders');
    Look.I.use('Dark grey');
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

  testWidgets("an update that can't be started says why, and can be tried again", (t) async {
    await t.runAsync(demo.paint);
    final dir = Directory.systemTemp.createTempSync('orbit-update');
    addTearDown(() => dir.deleteSync(recursive: true));
    final app = Directory('${dir.path}/Orbit/App')..createSync(recursive: true);
    File('${app.path}/app-info.json').writeAsStringSync('{}');
    // a real download from a stand-in for GitHub; then the install fails, as there's no PowerShell here
    final zip = Archive();
    for (final (n, s) in [('app-info.json', '{"version":"9.9.9"}'), (File(Platform.resolvedExecutable).uri.pathSegments.last, 'x'), ('apply-update.ps1', 'x')]) {
      zip.add(ArchiveFile.string('Orbit/App/$n', s));
    }
    final bytes = ZipEncoder().encodeBytes(zip), was = HttpOverrides.current, u = AppUpdater.I;
    addTearDown(() {
      HttpOverrides.global = was;
      u
        ..testAppFolder = null
        ..api = ''
        ..error = null
        ..step = ''
        ..resetForScreenshot();
    });
    await t.runAsync(() async {
      HttpOverrides.global = null;
      final web = await HttpServer.bind('127.0.0.1', 0);
      web.listen((r) {
        r.uri.path == '/release' ? r.response.write('{"tag_name":"v9.9.9","assets":[{"name":"Orbit-v9.9.9-windows.zip","size":${bytes.length},"browser_download_url":"http://127.0.0.1:${web.port}/zip"}]}') : r.response.add(bytes);
        r.response.close();
      });
      u
        ..testAppFolder = app.path
        ..api = 'http://127.0.0.1:${web.port}/release';
      await u.check();
      expect(await u.download(), true, reason: '${u.error}');
      await web.close(force: true);
    });
    await open(t, home: MaterialApp(theme: Look.I.theme(), home: const Scaffold(body: UpdateCard())));
    expect(find.text('Install'), findsOneWidget);
    for (var i = 0; i < 2; i++) {
      await t.tap(find.text('Install'));
      await t.runAsync(() => Future<void>.delayed(const Duration(milliseconds: 400)));
      await t.pumpAndSettle();
      expect(find.textContaining("The update couldn't be started"), findsOneWidget);
      expect(find.text('Install'), findsOneWidget);
    }
    await shot(t, '27-install-failed');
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
