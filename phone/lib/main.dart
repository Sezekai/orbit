import 'dart:async';

import 'package:flutter/services.dart';
import 'package:material_ui/material_ui.dart';
import 'package:path_provider/path_provider.dart';

import 'core/app_updater.dart';
import 'core/conn.dart';
import 'core/files.dart';
import 'core/store.dart';
import 'core/version.dart';
import 'ui/files_page.dart';
import 'ui/look.dart';
import 'ui/panes.dart';
import 'ui/settings_page.dart';
import 'ui/work_pages.dart';

Future<void> main() async {
  WidgetsFlutterBinding.ensureInitialized();
  await SystemChrome.setEnabledSystemUIMode(SystemUiMode.edgeToEdge);
  Store.I.load((await getApplicationSupportDirectory()).path);
  await Native.start().catchError((_) {});
  AppUpdater.setUp(const UpdateConfig(appName: 'Orbit', repo: 'Sezekai/orbit', current: appVersion));
  PaintingBinding.instance.imageCache.maximumSizeBytes = 256 << 20;
  Look.I.load();
  Panes.I.load();
  await PhoneServer.I.start();
  Conn.I.start();
  Panes.I.start();
  runApp(const OrbitApp());
  unawaited(AppUpdater.I.check());
}

class OrbitApp extends StatelessWidget {
  const OrbitApp({super.key, this.tab = 0});
  final int tab;
  @override
  Widget build(BuildContext context) => ListenableBuilder(listenable: Look.I, builder: (_, _) => MaterialApp(
    title: 'Orbit',
    debugShowCheckedModeBanner: false,
    theme: Look.I.theme(),
    scaffoldMessengerKey: messenger,
    builder: (x, child) => AnnotatedRegion(value: Look.I.bars, child: MediaQuery(data: MediaQuery.of(x).copyWith(textScaler: TextScaler.linear(MediaQuery.textScalerOf(x).scale(1) * Look.I.scale)), child: child!)),
    home: Shell(tab: tab),
  ));
}

class Shell extends StatefulWidget {
  const Shell({super.key, this.tab = 0});
  final int tab;
  @override
  State<Shell> createState() => _ShellState();
}

class _ShellState extends State<Shell> {
  late int _tab = widget.tab;
  late final AppLifecycleListener _life;
  @override
  void initState() {
    super.initState();
    _life = AppLifecycleListener(
      onResume: () async {
        final had = Native.access;
        await Native.refresh().catchError((_) => false);
        Conn.I.wake();
        if (Native.access != had) Conn.I.changes.value++;
        for (final p in Panes.I.list) {
          if (p.mine) unawaited(p.load(quiet: true));
        }
      },
      onPause: () {
        Conn.I.sleep();
        Panes.I.leaving();
      },
    );
    Conn.I.addListener(_look);
  }

  @override
  void dispose() {
    _life.dispose();
    Conn.I.removeListener(_look);
    super.dispose();
  }

  void _look() {
    if (Conn.I.state?.question != null && mounted) WidgetsBinding.instance.addPostFrameCallback((_) => mounted ? maybeAsk(context) : null);
  }

  void _back() {
    final p = Panes.I.now;
    if (_tab != 0) {
      setState(() => _tab = 0);
    } else if (p.selected.isNotEmpty) {
      p.select({});
    } else if (p.canBack) {
      p.back();
    } else {
      SystemNavigator.pop();
    }
  }

  @override
  Widget build(BuildContext context) => PopScope(
    canPop: false,
    onPopInvokedWithResult: (done, _) => done ? null : _back(),
    child: Scaffold(
      body: SafeArea(
        bottom: false,
        top: _tab == 0,
        child: Column(children: [
          const _NoLink(),
          Expanded(child: IndexedStack(index: _tab == 0 ? 0 : 1, children: [const FilesPage(), switch (_tab) { 1 => const TransfersPage(), 2 => const HistoryPage(), 3 => const SettingsPage(), _ => const SizedBox() }])),
        ]),
      ),
      bottomNavigationBar: Column(mainAxisSize: MainAxisSize.min, children: [
        if (_tab == 0) const Material(child: FileActions()),
        if (_tab != 1) JobStrip(open: () => setState(() => _tab = 1)),
        ListenableBuilder(listenable: AppUpdater.I, builder: (_, _) => NavigationBar(
          selectedIndex: _tab,
          onDestinationSelected: (i) => setState(() => _tab = i),
          destinations: [
            const NavigationDestination(icon: Icon(Icons.folder_outlined), selectedIcon: Icon(Icons.folder), label: 'Files'),
            const NavigationDestination(icon: Icon(Icons.swap_vert), label: 'Transfers'),
            const NavigationDestination(icon: Icon(Icons.history), label: 'History'),
            NavigationDestination(icon: Badge(isLabelVisible: AppUpdater.I.available, child: const Icon(Icons.settings_outlined)), label: 'Settings'),
          ],
        )),
      ]),
    ),
  );
}

/// Says when the PC has gone.
class _NoLink extends StatelessWidget {
  const _NoLink();
  @override
  Widget build(BuildContext context) => ListenableBuilder(listenable: Conn.I, builder: (_, _) {
    if (Conn.I.link != Link.off && Conn.I.link != Link.unpaired) return const SizedBox.shrink();
    return Material(
      color: c('card'),
      child: InkWell(
        onTap: Conn.I.check,
        child: Padding(padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 8), child: Row(children: [Icon(Icons.cloud_off, size: 16, color: c('warn')), const SizedBox(width: 10), Expanded(child: Text(Conn.I.link == Link.off ? 'Not connected to ${Conn.I.pc}. Tap to try again.' : 'The PC has forgotten this phone. Pair again in Settings.', style: const TextStyle(fontSize: 13)))])),
      ),
    );
  });
}
