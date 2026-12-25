import 'dart:async';

import 'package:flutter/foundation.dart';

import '../core/conn.dart';
import '../core/files.dart';
import '../core/models.dart';
import '../core/store.dart';

/// One tab: an open folder, on the phone or the PC.
class Pane extends ChangeNotifier {
  Pane(this.path, {this.grid = false, this.sort = 'name', this.desc = false, this.flat = false});
  factory Pane.fromJson(Map m) => Pane(m['path'] as String, grid: m['grid'] == true, sort: m['sort'] as String? ?? 'name', desc: m['desc'] == true, flat: m['flat'] == true);
  Map<String, Object?> toJson() => {'path': path, 'grid': grid, 'sort': sort, 'desc': desc, 'flat': flat};
  String path, sort, filter = '', name = '';
  bool grid, desc, flat, loading = false;
  String? problem;
  int? free;
  List<Entry> _all = [];
  List<Entry> items = [];
  Set<String> selected = {};
  Map<String, String>? marks;
  final _back = <String>[];
  int _n = 0;
  bool get canBack => _back.isNotEmpty;
  bool get mine => Store.I.mine(path);
  String get title => path == P.pc
      ? 'This PC'
      : path == Store.I.me
      ? 'This phone'
      : name.isNotEmpty
      ? name
      : P.name(path);
  int get count => _all.length;

  Future<void> load({bool quiet = false}) async {
    final n = ++_n, p = path;
    loading = !quiet;
    if (!quiet) problem = null;
    notifyListeners();
    try {
      List<Entry> got;
      int? space;
      var nm = '';
      if (Store.I.mine(p) && Conn.I.api is! PretendsPhone) {
        if (!Native.access && !await Native.refresh()) throw Problem('access');
        got = await PhoneFiles.list(P.rest(p), flat: flat);
        space = (await Native.space().catchError((_) => (0, 0))).$1;
      } else {
        final a = Conn.I.api;
        if (a == null) throw Problem('Pair this phone with your PC first.');
        if (p == P.pc) {
          final l = await a.places();
          got = [for (final d in [...l.drives, ...l.phones]) Entry(d.path, d.name, true, d.free ?? -1, DateTime(1970), total: d.total ?? 0)];
        } else {
          final l = await a.list(p, flat);
          got = l.items;
          space = l.free;
          nm = l.name;
        }
      }
      if (n != _n) return;
      _all = got;
      free = space;
      name = nm;
      problem = null;
      loading = false;
      if (selected.isNotEmpty) {
        final here = got.map((e) => e.path).toSet();
        selected = selected.where(here.contains).toSet();
      }
      order();
    } catch (e) {
      if (n != _n) return;
      loading = false;
      if (!quiet || _all.isEmpty) {
        _all = [];
        items = [];
        problem = '$e';
      }
      notifyListeners();
    }
  }

  void order() {
    final hidden = Store.I.get('hidden', false), d = desc ? -1 : 1, words = filter.toLowerCase().split(' ').where((w) => w.isNotEmpty).toList();
    items = _all.where((e) => (hidden || !e.hidden || path == P.pc) && words.every(e.name.toLowerCase().contains)).toList()
      ..sort((a, b) {
        if (a.isDir != b.isDir) return a.isDir ? -1 : 1;
        final c = switch (sort) { 'date' => a.modified.compareTo(b.modified), 'size' => a.size.compareTo(b.size), 'type' => a.ext.compareTo(b.ext), _ => 0 };
        return c != 0 ? c * d : natural(path == P.pc ? a.path : a.name, path == P.pc ? b.path : b.name) * (sort == 'name' ? d : 1);
      });
    notifyListeners();
  }

  void go(String p) {
    if (p == path) return;
    _back.add(path);
    _open(p);
  }

  void _open(String p) {
    path = p;
    name = filter = '';
    selected = {};
    marks = null;
    _all = [];
    items = [];
    unawaited(load());
    Panes.I.save();
  }

  void back() {
    if (_back.isNotEmpty) _open(_back.removeLast());
  }

  void up() {
    if (path == Store.I.me) return go(P.pc);
    final u = P.parent(path);
    if (u != null) go(u);
  }

  void toggle(Entry e) {
    selected = {...selected};
    if (!selected.remove(e.path)) selected.add(e.path);
    notifyListeners();
  }

  void select(Iterable<String> s) {
    selected = s.toSet();
    notifyListeners();
  }

  void changed() => notifyListeners();
  List<Entry> get chosen => items.where((e) => selected.contains(e.path)).toList();
}

/// Marks the tests' pretend PC, which also stands in for the phone's own files.
abstract interface class PretendsPhone {}

/// All the panes, what's been cut or copied, and the shelf.
class Panes extends ChangeNotifier {
  Panes._();
  static final I = Panes._();
  List<Pane> list = [];
  int active = 0;
  List<String> clip = [];
  bool cut = false;
  List<String> get shelf => ((Store.I.prefs['shelf'] as List?) ?? []).cast<String>();
  Pane get now => list[active.clamp(0, list.length - 1)];

  void load() {
    List<Pane> read(String k) => ((Store.I.prefs[k] as List?) ?? []).map((e) => Pane.fromJson(e as Map)).toList();
    final was = read('panes'), away = DateTime.now().millisecondsSinceEpoch - Store.I.get('left', 0);
    active = 0;
    list = read('home');
    if (list.isEmpty && away >= 0 && away < _soon.inMilliseconds) {
      list = was;
      active = Store.I.get('active', 0);
    }
    if (list.isEmpty) {
      Pane fresh(String path, bool mine) {
        final o = was.where((p) => p.mine == mine).firstOrNull;
        return Pane(path, grid: o?.grid ?? false, sort: o?.sort ?? 'name', desc: o?.desc ?? false);
      }

      list = [if (Store.I.link != null) fresh(P.pc, false), fresh(Store.I.me, true)];
    }
    if (active < 0 || active >= list.length) active = 0;
  }

  /// Android closes apps in the background when it needs the memory. Coming back this soon finds the tabs as they were;
  /// after that, Orbit opens with the PC in one tab and the phone in the other.
  static const _soon = Duration(minutes: 30);
  void leaving() {
    Store.I.prefs['active'] = active;
    Store.I.prefs['left'] = DateTime.now().millisecondsSinceEpoch;
    save();
  }

  void start() {
    for (final p in list) {
      unawaited(p.load());
    }
    Conn.I.changes.addListener(() {
      for (final p in list) {
        unawaited(p.load(quiet: p.items.isNotEmpty));
      }
    });
  }

  /// Pairing gives this phone its own id, so its paths change.
  void renamePhone(String from, String to) {
    for (final p in list) {
      if (p.path == from || p.path.startsWith('$from/')) p.path = to + p.path.substring(from.length);
      p.selected = {};
    }
    clip = [];
    Store.I.prefs.remove('shelf');
    save();
    notifyListeners();
  }

  void save() => Store.I.set('panes', list.map((p) => p.toJson()).toList());
  void add([String? path, int? at]) {
    final n = Pane(path ?? (now.mine && Store.I.link != null ? P.pc : now.path), grid: now.grid, sort: now.sort, desc: now.desc);
    active = at ?? active + 1;
    list.insert(active, n);
    unawaited(n.load());
    save();
    notifyListeners();
  }

  void close(Pane p) {
    if (list.length == 1) return;
    final i = list.indexOf(p);
    if (i < 0) return;
    list.removeAt(i);
    if (i < active || active >= list.length) active--;
    save();
    notifyListeners();
  }

  void show(int i) {
    if (i == active || i < 0 || i >= list.length) return;
    active = i;
    notifyListeners();
  }

  void hold(List<String> paths, bool cutting) {
    clip = paths;
    cut = cutting;
    for (final p in list) {
      p.select({});
    }
    notifyListeners();
  }

  void drop() {
    clip = [];
    notifyListeners();
  }

  void toShelf(Iterable<String> p) {
    Store.I.set('shelf', {...shelf, ...p}.toList());
    notifyListeners();
  }

  void clearShelf([String? one]) {
    Store.I.set('shelf', one == null ? [] : (shelf..remove(one)));
    notifyListeners();
  }

  /// Moves or copies. The PC does the work whenever it's connected, so it's checked, listed in the history and can be undone.
  Future<void> transfer(List<String> what, String to, bool move) async {
    if (Conn.I.on) {
      await Conn.I.api!.op(move ? 'move' : 'copy', what, to);
      unawaited(Conn.I.check());
      return;
    }
    if (!Store.I.mine(to) || !what.every(Store.I.mine)) throw Problem("The PC isn't connected, so only files on the phone can be moved.");
    final taken = (await PhoneFiles.list(P.rest(to))).map((e) => e.name.toLowerCase()).toSet();
    for (final w in what) {
      if (to == w || to.startsWith('$w/')) throw Problem("A folder can't go inside itself.");
      final n = P.name(w);
      if (move && P.parent(w) == to) continue;
      final dot = n.lastIndexOf('.');
      var name = n, i = 2;
      while (taken.contains(name.toLowerCase())) {
        name = dot > 0 ? '${n.substring(0, dot)} (${i++})${n.substring(dot)}' : '$n (${i++})';
      }
      taken.add(name.toLowerCase());
      final dest = P.rest(P.join(to, name));
      await (move ? PhoneFiles.move(P.rest(w), dest) : PhoneFiles.copy(P.rest(w), dest));
    }
    Conn.I.changes.value++;
  }

  Future<void> delete(List<String> what) async {
    if (Conn.I.on) {
      await Conn.I.api!.op('delete', what);
      unawaited(Conn.I.check());
      return;
    }
    for (final w in what) {
      await PhoneFiles.delete(P.rest(w));
    }
    Conn.I.changes.value++;
  }

  /// What each file is next to the ones in the next pane, as on the PC.
  void compare() {
    if (list.length < 2) return;
    final a = now, b = list[(active + 1) % list.length];
    final x = {for (final e in a.items) e.name.toLowerCase(): e}, y = {for (final e in b.items) e.name.toLowerCase(): e};
    a.marks = {};
    b.marks = {};
    for (final k in {...x.keys, ...y.keys}) {
      final p = x[k], q = y[k];
      if (p == null) {
        b.marks![q!.path] = 'only';
      } else if (q == null) {
        a.marks![p.path] = 'only';
      } else if (p.isDir != q.isDir || !p.isDir && p.size != q.size) {
        final newer = p.modified.isAfter(q.modified);
        a.marks![p.path] = newer ? 'newer' : 'older';
        b.marks![q.path] = newer ? 'older' : 'newer';
      }
    }
    a.changed();
    b.changed();
  }
}
