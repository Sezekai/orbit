import 'dart:async';

import 'package:material_ui/material_ui.dart';

import '../core/conn.dart';
import '../core/files.dart';
import '../core/models.dart';
import '../core/store.dart';
import 'files_page.dart';
import 'look.dart';
import 'pair_page.dart';
import 'panes.dart';
import 'thumb.dart';

void openPairing(BuildContext x) => Navigator.push(x, MaterialPageRoute<void>(builder: (_) => const PairPage()));

Future<T?> sheet<T>(BuildContext x, WidgetBuilder b) => showModalBottomSheet<T>(context: x, isScrollControlled: true, useSafeArea: true, constraints: const BoxConstraints(maxWidth: 620), builder: (x) => Padding(padding: EdgeInsets.only(bottom: MediaQuery.viewInsetsOf(x).bottom), child: SafeArea(top: false, child: b(x))));
Widget head(String t) => Padding(padding: const EdgeInsets.fromLTRB(20, 14, 20, 6), child: Text(t, style: TextStyle(color: c('sec'), fontSize: 13, fontWeight: FontWeight.w600)));

Future<void> _pin(String path, bool on) async {
  if (Store.I.mine(path)) {
    final l = _myPins()..remove(path);
    Store.I.set('pins', on ? [...l, path] : l);
  } else {
    await tryIt(() => Conn.I.api!.settings({on ? 'pin' : 'unpin': path}));
  }
}

List<String> _myPins() => ((Store.I.prefs['pins'] as List?) ?? []).cast<String>().toList();

/// The sidebar of the PC app: pinned folders, this phone, the PC, and the shelf. [pick] returns a folder instead of opening it.
class PlacesList extends StatefulWidget {
  const PlacesList({super.key, required this.pick, this.sending = false});
  final void Function(String path) pick;
  final bool sending;
  @override
  State<PlacesList> createState() => _PlacesListState();
}

class _PlacesListState extends State<PlacesList> {
  Places? _p;
  String? _bad;
  @override
  void initState() {
    super.initState();
    unawaited(_load());
  }

  Future<void> _load() async {
    try {
      final v = await Conn.I.api?.places();
      if (mounted) setState(() => _p = v);
    } catch (e) {
      if (mounted) setState(() => _bad = '$e');
    }
  }

  Widget _t(IconData i, String name, String path, {String? sub, double? used, VoidCallback? unpin, Color? k}) => ListTile(
    dense: true,
    leading: i == Icons.folder ? SizedBox(width: 24, height: 24, child: FileIcon(Entry(path, name, true, -1, DateTime(1970), full: false))) : Icon(i, color: k ?? c('document')),
    title: Text(name, style: const TextStyle(fontSize: 15), overflow: TextOverflow.ellipsis),
    subtitle: sub == null
        ? null
        : Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
            Text(sub, style: sec(12), overflow: TextOverflow.ellipsis),
            if (used != null) FullBar(used),
          ]),
    trailing: unpin == null || widget.sending ? null : IconButton(tooltip: 'Unpin', icon: const Icon(Icons.push_pin, size: 18), onPressed: unpin),
    onTap: () => widget.pick(path),
  );

  @override
  Widget build(BuildContext context) {
    final p = _p, me = Store.I.me;
    return ListView(shrinkWrap: true, padding: const EdgeInsets.only(bottom: 16), children: [
      if (widget.sending && Panes.I.list.length > 1) ...[
        head('Open tabs'),
        for (final x in Panes.I.list)
          if (x != Panes.I.now && x.path != P.pc) _t(x.mine ? Icons.smartphone : Icons.computer, x.title, x.path, sub: x.mine ? 'This phone${P.rest(x.path).isEmpty ? '' : '/${P.rest(x.path)}'}' : x.path, k: c('accent')),
      ],
      if (_myPins().isNotEmpty || (p?.pinned.isNotEmpty ?? false)) ...[
        head('Pinned'),
        for (final x in _myPins()) _t(Icons.folder, P.name(x), x, sub: 'This phone', k: c('folder'), unpin: () => _pin(x, false).then((_) => setState(() {}))),
        for (final x in p?.pinned ?? <Place>[]) _t(Icons.folder, x.name, x.path, sub: x.path, k: c('folder'), unpin: () => _pin(x.path, false).then((_) => _load())),
      ],
      head('This phone'),
      _t(Icons.smartphone, 'All files', me),
      for (final (n, i) in [('DCIM', Icons.photo_camera_outlined), ('Pictures', Icons.image_outlined), ('Download', Icons.download_outlined), ('Movies', Icons.movie_outlined), ('Documents', Icons.description_outlined)]) _t(i, n, '$me/$n'),
      head(Conn.I.pc),
      if (Conn.I.api == null)
        ListTile(dense: true, leading: Icon(Icons.link, color: c('accent')), title: const Text('Pair with the PC', style: TextStyle(fontSize: 15)), onTap: () => openPairing(context))
      else if (_bad != null)
        Padding(padding: const EdgeInsets.symmetric(horizontal: 20, vertical: 6), child: Text(_bad!, style: sec()))
      else if (p == null)
        const Padding(padding: EdgeInsets.all(20), child: LinearProgressIndicator())
      else ...[
        if (!widget.sending) _t(Icons.computer, 'This PC', P.pc),
        for (final d in p.drives) _t(Icons.storage, d.name, d.path, sub: '${(d.total ?? 0) == 0 ? '' : '${(100 - 100 * d.free! / d.total!).round()}% full  ·  '}${human(d.free ?? 0)} free of ${human(d.total ?? 0)}', used: (d.total ?? 0) == 0 ? null : 1 - d.free! / d.total!),
        for (final f in p.folders) _t(switch (f.name) { 'Desktop' => Icons.desktop_windows_outlined, 'Downloads' => Icons.download_outlined, 'Pictures' => Icons.image_outlined, 'Videos' => Icons.movie_outlined, 'Music' => Icons.music_note, _ => Icons.description_outlined }, f.name, f.path),
        for (final f in p.phones) _t(Icons.usb, f.name, f.path),
      ],
      if (!widget.sending) ...[
        head('Shelf'),
        ListTile(
          dense: true,
          leading: Icon(Icons.inventory_2_outlined, color: c('accent')),
          title: Text(Panes.I.shelf.isEmpty ? 'Nothing on it' : '${Panes.I.shelf.length} ${Panes.I.shelf.length == 1 ? 'item' : 'items'}', style: const TextStyle(fontSize: 15)),
          onTap: () {
            Navigator.pop(context);
            showShelf(context);
          },
        ),
      ],
    ]);
  }
}

void showPlaces(BuildContext x) => sheet<void>(x, (x) => PlacesList(pick: (p) {
  Navigator.pop(x);
  Panes.I.now.go(p);
}));

Future<void> showSend(BuildContext x, Pane p, bool move) async {
  final what = p.selected.toList();
  final to = await sheet<String>(x, (x) => Column(mainAxisSize: MainAxisSize.min, children: [
    Padding(padding: const EdgeInsets.fromLTRB(20, 0, 20, 0), child: Row(children: [Expanded(child: Text('${move ? 'Move' : 'Copy'} ${what.length} ${what.length == 1 ? 'item' : 'items'} to', style: const TextStyle(fontSize: 18, fontWeight: FontWeight.w600)))])),
    Padding(padding: const EdgeInsets.fromLTRB(20, 4, 20, 0), child: Text('For a folder that isn\'t listed, close this, press ${move ? 'Cut' : 'More, then Copy'}, and go there.', style: sec())),
    Flexible(child: PlacesList(sending: true, pick: (p) => Navigator.pop(x, p))),
  ]));
  if (to != null && await sendFiles(what, to, move)) p.select({});
}

Future<void> _rename(BuildContext x, Pane p, Entry e) async {
  final n = await askText(x, 'Rename', e.name, 'Rename');
  if (n == null || n == e.name) return;
  await tryIt(() async {
    if (Conn.I.on) {
      await Conn.I.api!.rename(e.path, n);
    } else if (p.mine) {
      if (n.contains('/')) throw Problem("A name can't have / in it.");
      await PhoneFiles.move(P.rest(e.path), P.rest(P.join(P.parent(e.path)!, n)));
    } else {
      throw Problem("The PC isn't connected.");
    }
    p.select({});
    await p.load(quiet: true);
  });
}

Future<void> newFolder(BuildContext x, Pane p) async {
  final n = await askText(x, 'New folder', '', 'Make it');
  if (n == null) return;
  await tryIt(() async {
    if (p.mine && !Conn.I.on) {
      if (n.contains('/')) throw Problem("A name can't have / in it.");
      await PhoneFiles.mkdir(P.rest(P.join(p.path, n)));
    } else {
      await Conn.I.api!.mkdir(p.path, n);
    }
    await p.load(quiet: true);
  });
}

void showMore(BuildContext x, Pane p) {
  final s = p.chosen, one = s.length == 1 ? s.first : null;
  sheet<void>(x, (y) {
    Widget t(IconData i, String n, VoidCallback f, {String? sub}) => ListTile(leading: Icon(i), title: Text(n), subtitle: sub == null ? null : Text(sub, style: sec()), onTap: () {
      Navigator.pop(y);
      f();
    });
    return ListView(shrinkWrap: true, children: [
      t(Icons.copy, 'Copy', () => Panes.I.hold(s.map((e) => e.path).toList(), false), sub: 'Then open a folder and press Copy here'),
      if (one != null) t(Icons.drive_file_rename_outline, 'Rename', () => _rename(x, p, one)),
      if (s.length > 1) t(Icons.format_list_numbered, 'Bulk rename', () => Conn.I.on ? Navigator.push(x, MaterialPageRoute<void>(builder: (_) => BulkPage(p, s))) : say('Bulk rename needs the PC to be connected.')),
      t(Icons.inventory_2_outlined, 'Add to the shelf', () {
        Panes.I.toShelf(s.map((e) => e.path));
        p.select({});
        say('On the shelf: ${Panes.I.shelf.length}.', action: 'Open', go: () => showShelf(x));
      }, sub: 'Collect from several folders, then move them all at once'),
      if (one != null && one.isDir) t(Icons.push_pin_outlined, 'Pin', () => _pin(one.path, true).then((_) => p.select({}))),
      if (one != null && one.isDir) t(Icons.add_box_outlined, 'Open in a new tab', () {
        p.select({});
        Panes.I.add(one.path);
      }),
      if (one != null && !P.remote(one.path)) t(Icons.computer, 'Open on the PC', () => tryIt(() => Conn.I.api!.openOnPc(one.path))),
      if (one != null && !one.isDir && p.mine) t(Icons.open_in_new, 'Open with another app', () => Native.open(PhoneFiles.real(P.rest(one.path)))),
      t(Icons.info_outline, 'Details', () => _details(x, p, s)),
    ]);
  });
}

void _details(BuildContext x, Pane p, List<Entry> s) {
  Future<(int, int)> count() async {
    var n = 0, b = 0;
    for (final e in s) {
      if (!e.isDir) {
        n++;
        b += e.size;
        continue;
      }
      final l = p.mine && Conn.I.api is! PretendsPhone ? await PhoneFiles.list(P.rest(e.path), flat: true) : (await Conn.I.api!.list(e.path, true)).items;
      n += l.length;
      b += l.fold(0, (a, f) => a + f.size);
    }
    return (n, b);
  }

  final f = count(), one = s.length == 1 ? s.first : null;
  showDialog<void>(
    context: x,
    builder: (x) => AlertDialog(
      title: Text(one?.name ?? '${s.length} items', style: const TextStyle(fontSize: 18, fontWeight: FontWeight.w600)),
      content: Column(mainAxisSize: MainAxisSize.min, crossAxisAlignment: CrossAxisAlignment.start, children: [
        FutureBuilder(future: f, builder: (_, v) => Text(v.hasError ? '${v.error}' : v.hasData ? '${v.data!.$1} ${v.data!.$1 == 1 ? 'file' : 'files'}, ${human(v.data!.$2)}' : 'Adding up…')),
        if (one != null && one.dated) Text('Changed ${when(one.modified)}', style: sec(14)),
        const SizedBox(height: 8),
        SelectableText(one == null ? p.path : (p.mine ? 'This phone/${P.rest(one.path)}' : one.path), style: sec()),
      ]),
      actions: [TextButton(onPressed: () => Navigator.pop(x), child: const Text('Close'))],
    ),
  );
}

void showShelf(BuildContext x) => sheet<void>(x, (x) => ListenableBuilder(listenable: Panes.I, builder: (_, _) {
  final l = Panes.I.shelf, to = Panes.I.now;
  Future<void> go(bool move) async {
    Navigator.pop(x);
    if (await sendFiles(l, to.path, move)) Panes.I.clearShelf();
  }

  return Column(mainAxisSize: MainAxisSize.min, crossAxisAlignment: CrossAxisAlignment.start, children: [
    const Padding(padding: EdgeInsets.symmetric(horizontal: 20), child: Text('Shelf', style: TextStyle(fontSize: 18, fontWeight: FontWeight.w600))),
    Padding(padding: const EdgeInsets.fromLTRB(20, 4, 20, 8), child: Text('Files collected from different folders. They stay where they are until you move or copy them.', style: sec())),
    Flexible(
      child: ListView(shrinkWrap: true, children: [
        for (final f in l) ListTile(dense: true, title: Text(P.name(f), style: const TextStyle(fontSize: 15)), subtitle: Text(Store.I.mine(f) ? 'This phone/${P.rest(P.parent(f) ?? '')}' : P.parent(f) ?? '', style: sec(12)), trailing: IconButton(tooltip: 'Take it off', icon: const Icon(Icons.close, size: 18), onPressed: () => Panes.I.clearShelf(f))),
        if (l.isEmpty) Padding(padding: const EdgeInsets.all(20), child: Text('Nothing here yet. Select files, then More, then Add to the shelf.', style: sec(14))),
      ]),
    ),
    if (l.isNotEmpty) Padding(padding: const EdgeInsets.all(16), child: Wrap(spacing: 8, runSpacing: 8, children: [FilledButton(onPressed: to.path == P.pc ? null : () => go(true), child: Text('Move all to ${to.title}')), OutlinedButton(onPressed: to.path == P.pc ? null : () => go(false), child: const Text('Copy all')), TextButton(onPressed: Panes.I.clearShelf, child: const Text('Empty it'))])),
  ]);
}));

void showView(BuildContext x, Pane p) => sheet<void>(x, (y) => ListenableBuilder(listenable: Listenable.merge([p, Store.I]), builder: (_, _) {
  Widget act(IconData i, String t, VoidCallback f) => ListTile(dense: true, leading: Icon(i), title: Text(t, style: const TextStyle(fontSize: 15)), onTap: () {
    Navigator.pop(y);
    f();
  });
  Widget box(String t, String sub, bool v, void Function(bool) f) => SwitchListTile(dense: true, title: Text(t, style: const TextStyle(fontSize: 15)), subtitle: Text(sub, style: sec(12.5)), value: v, onChanged: f);
  return ListView(shrinkWrap: true, padding: const EdgeInsets.only(bottom: 12), children: [
    Padding(
      padding: const EdgeInsets.symmetric(horizontal: 16),
      child: SegmentedButton<bool>(showSelectedIcon: false, segments: const [ButtonSegment(value: false, icon: Icon(Icons.view_list), label: Text('List')), ButtonSegment(value: true, icon: Icon(Icons.grid_view), label: Text('Pictures'))], selected: {p.grid}, onSelectionChanged: (v) {
        p.grid = v.first;
        p.changed();
        Panes.I.save();
      }),
    ),
    if (p.grid) Padding(padding: const EdgeInsets.symmetric(horizontal: 16), child: Row(children: [Text('Size', style: sec(14)), Expanded(child: Slider(min: 60, max: 260, value: Store.I.get('tile', 130.0).clamp(60.0, 260.0), onChanged: (v) {
      Store.I.set('tile', v);
      p.changed();
    }))])),
    head('Sort by'),
    Padding(
      padding: const EdgeInsets.symmetric(horizontal: 16),
      child: Wrap(spacing: 8, children: [
        for (final (k, t) in [('name', 'Name'), ('date', 'Date'), ('size', 'Size'), ('type', 'Type')])
          ChoiceChip(showCheckmark: false, avatar: p.sort == k ? Icon(p.desc ? Icons.arrow_downward : Icons.arrow_upward, size: 16) : null, label: Text(t), selected: p.sort == k, onSelected: (_) {
            p.desc = p.sort == k ? !p.desc : k == 'date' || k == 'size';
            p.sort = k;
            p.order();
            Panes.I.save();
          }),
      ]),
    ),
    const SizedBox(height: 6),
    box('Flat view', 'Every file in this folder and the folders inside it', p.flat, (v) {
      p.flat = v;
      unawaited(p.load());
      Panes.I.save();
    }),
    box('Hidden files', 'Names starting with a dot, and hidden ones on the PC', Store.I.get('hidden', false), (v) {
      Store.I.set('hidden', v);
      for (final q in Panes.I.list) {
        q.order();
      }
    }),
    const Divider(),
    if (p.path != P.pc) act(Icons.create_new_folder_outlined, 'New folder', () => newFolder(x, p)),
    if (Panes.I.list.length > 1) act(Icons.compare_arrows, 'Compare with the next tab', Panes.I.compare),
    act(Icons.inventory_2_outlined, 'Open the shelf', () => showShelf(x)),
    act(Icons.home_outlined, 'Set these tabs as the home screen', () {
      Store.I.set('home', Panes.I.list.map((e) => e.toJson()).toList());
      say('Orbit will always open with these tabs.');
    }),
    if (Store.I.prefs['home'] != null) act(Icons.home_work_outlined, 'Forget the home screen', () {
      Store.I.prefs.remove('home');
      Store.I.save();
      say('Orbit will open with the PC and this phone.');
    }),
  ]);
}));

/// Find and replace, numbering, and adding text, with a preview worked out by the PC.
class BulkPage extends StatefulWidget {
  const BulkPage(this.pane, this.files, {super.key});
  final Pane pane;
  final List<Entry> files;
  @override
  State<BulkPage> createState() => _BulkPageState();
}

class _BulkPageState extends State<BulkPage> {
  final _r = <String, Object?>{'find': '', 'replace': '', 'pattern': false, 'before': '', 'after': '', 'newName': '', 'start': 1, 'digits': 3, 'case': '', 'newExt': ''};
  List<Map> _items = [];
  String? _bad;
  bool _busy = false;
  Timer? _t;
  int _n = 0;
  @override
  void initState() {
    super.initState();
    unawaited(_look());
  }

  @override
  void dispose() {
    _t?.cancel();
    super.dispose();
  }

  List<String> get _paths => widget.files.map((e) => e.path).toList();
  void _set(String k, Object? v) {
    setState(() => _r[k] = v);
    _t?.cancel();
    _t = Timer(const Duration(milliseconds: 300), _look);
  }

  Future<void> _look() async {
    final n = ++_n;
    try {
      final m = await Conn.I.api!.bulk(_paths, _r, false);
      if (mounted && n == _n) {
        setState(() {
          _items = (m['items'] as List).cast<Map>();
          _bad = null;
        });
      }
    } catch (e) {
      if (mounted && n == _n) setState(() => _bad = '$e');
    }
  }

  Future<void> _go() async {
    setState(() => _busy = true);
    try {
      final m = await Conn.I.api!.bulk(_paths, _r, true), f = (m['failed'] as List?) ?? [];
      say(f.isEmpty ? 'Renamed ${m['done']}.' : "Renamed ${m['done']}. ${f.length} couldn't be: ${(f.first as Map)['why']}");
      widget.pane.select({});
      unawaited(widget.pane.load(quiet: true));
      if (mounted) Navigator.pop(context);
    } catch (e) {
      say('$e');
      if (mounted) setState(() => _busy = false);
    }
  }

  Widget _f(String k, String label, {bool number = false, String? hint}) => TextField(keyboardType: number ? TextInputType.number : null, decoration: InputDecoration(labelText: label, hintText: hint), controller: null, onChanged: (v) => _set(k, number ? int.tryParse(v) ?? 1 : v));
  @override
  Widget build(BuildContext context) {
    final n = _items.where((i) => i['old'] != i['name'] && i['problem'] == null).length;
    return Scaffold(
      appBar: AppBar(title: Text('Rename ${widget.files.length} files', style: const TextStyle(fontSize: 18, fontWeight: FontWeight.w600))),
      body: SafeArea(
        child: Column(children: [
          Expanded(
            child: ListView(padding: const EdgeInsets.all(16), children: [
              Row(children: [Expanded(child: _f('find', 'Find')), const SizedBox(width: 10), Expanded(child: _f('replace', 'Replace with'))]),
              const SizedBox(height: 10),
              _f('newName', 'Or a whole new name', hint: 'Holiday # gives Holiday 001'),
              const SizedBox(height: 10),
              Row(children: [Expanded(child: _f('before', 'Add before')), const SizedBox(width: 10), Expanded(child: _f('after', 'Add after'))]),
              const SizedBox(height: 10),
              Row(children: [Expanded(child: _f('start', 'Numbers start at 1', number: true)), const SizedBox(width: 10), Expanded(child: _f('digits', 'Digits: 3', number: true))]),
              const SizedBox(height: 10),
              Wrap(spacing: 8, children: [for (final (k, t) in [('', 'Capitals as they are'), ('lower', 'lower'), ('upper', 'UPPER'), ('title', 'Title')]) ChoiceChip(showCheckmark: false, label: Text(t), selected: _r['case'] == k, onSelected: (_) => _set('case', k))]),
              const SizedBox(height: 16),
              if (_bad != null) Text(_bad!, style: TextStyle(color: c('bad'))),
              for (final i in _items)
                Padding(
                  padding: const EdgeInsets.symmetric(vertical: 5),
                  child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [Text('${i['old']}', style: sec(12.5)), Text('${i['name']}', style: TextStyle(color: i['problem'] != null ? c('bad') : i['old'] == i['name'] ? c('sec') : c('text'))), if (i['problem'] != null) Text('${i['problem']}', style: TextStyle(color: c('bad'), fontSize: 12.5))]),
                ),
            ]),
          ),
          Padding(padding: const EdgeInsets.all(16), child: SizedBox(width: double.infinity, height: 46, child: FilledButton(onPressed: n == 0 || _busy ? null : _go, child: Text(n == 0 ? 'Nothing to rename' : 'Rename $n')))),
        ]),
      ),
    );
  }
}
