import 'dart:convert';
import 'dart:io';
import 'dart:math';

import 'package:flutter/foundation.dart';
import 'package:flutter/services.dart';
import 'package:path/path.dart' as p;

/// The PC this phone is paired with.
class PcLink {
  PcLink({required this.id, required this.name, required this.ip, required this.port, required this.token, required this.phoneId});
  factory PcLink.fromJson(Map m) => PcLink(id: m['id'] as String, name: m['name'] as String, ip: m['ip'] as String, port: (m['port'] as num).toInt(), token: m['token'] as String, phoneId: m['phoneId'] as String);
  String id, name, ip, token, phoneId;
  int port;
  String get base => 'http://$ip:$port';
  Map<String, Object?> toJson() => {'id': id, 'name': name, 'ip': ip, 'port': port, 'token': token, 'phoneId': phoneId};
}

/// What the phone remembers (orbit.json in the app's own folder).
class Store extends ChangeNotifier {
  Store._();
  static final I = Store._();
  String folder = '', key = '';
  PcLink? link;
  Map<String, Object?> prefs = {};
  File get _file => File(p.join(folder, 'orbit.json'));

  /// This phone's name in paths: `wifi://me/DCIM` is its own DCIM folder.
  String get me => 'wifi://${link?.phoneId ?? 'me'}';
  bool mine(String path) => path == me || path.startsWith('$me/');

  void load(String dir) {
    folder = dir;
    try {
      final m = jsonDecode(_file.readAsStringSync()) as Map;
      link = m['pc'] is Map ? PcLink.fromJson(m['pc'] as Map) : null;
      key = m['key'] as String? ?? '';
      prefs = ((m['prefs'] as Map?) ?? {}).cast<String, Object?>();
    } catch (_) {}
    if (key.length < 40) {
      final r = Random.secure();
      key = List.generate(32, (_) => r.nextInt(256).toRadixString(16).padLeft(2, '0')).join();
      save();
    }
  }

  void save() {
    if (folder.isNotEmpty) {
      try {
        final t = File('${_file.path}.tmp')..writeAsStringSync(jsonEncode({'pc': link?.toJson(), 'key': key, 'prefs': prefs}));
        t.renameSync(_file.path);
      } catch (_) {}
    }
    notifyListeners();
  }

  T get<T>(String k, T fallback) => prefs[k] is T ? prefs[k] as T : (fallback is double && prefs[k] is num ? (prefs[k] as num).toDouble() as T : fallback);
  void set(String k, Object? v) {
    prefs[k] = v;
    save();
  }
}

/// The Android side (MainActivity.kt).
class Native {
  static const _c = MethodChannel('orbit');
  static String root = '/storage/emulated/0';
  static String device = 'Phone';
  static bool access = false;
  static Future<void> start() async {
    root = await _c.invokeMethod<String>('root') ?? root;
    device = await _c.invokeMethod<String>('name') ?? device;
    await refresh();
  }

  static Future<bool> refresh() async => access = await _c.invokeMethod<bool>('hasAccess') ?? false;
  static Future<void> askAccess() => _c.invokeMethod('askAccess');
  static Future<void> askNotify() => _c.invokeMethod('askNotify');
  static Future<(int free, int total)> space() async {
    final l = await _c.invokeListMethod<int>('space');
    return (l![0], l[1]);
  }

  static Future<Uint8List?> thumb(String path, int size) => _c.invokeMethod<Uint8List>('thumb', {'path': path, 'size': size});
  static Future<String> hash(String path) async => (await _c.invokeMethod<String>('hash', {'path': path}))!;
  static Future<void> touch(String path, int ms) => _c.invokeMethod('touch', {'path': path, 'modified': ms});
  static Future<bool> open(String path) async => await _c.invokeMethod<bool>('open', {'path': path}) ?? false;
  static Future<void> link(bool on, [String text = '']) => _c.invokeMethod('link', {'on': on, 'text': text});
  static final _scan = <String>{};
  static bool _soon = false;

  /// Tells the Gallery about new and removed files, a batch at a time.
  static void scan(String path) {
    _scan.add(path);
    if (_soon) return;
    _soon = true;
    Future.delayed(const Duration(seconds: 2), () {
      _soon = false;
      final l = _scan.toList();
      _scan.clear();
      _c.invokeMethod('scan', {'paths': l}).catchError((_) => null);
    });
  }
}
