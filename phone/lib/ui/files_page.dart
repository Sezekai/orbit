import 'package:material_ui/material_ui.dart';

import '../core/conn.dart';
import '../core/models.dart';
import '../core/store.dart';
import 'look.dart';
import 'panes.dart';
import 'sheets.dart';
import 'thumb.dart';
import 'viewer.dart';

/// The panes: one at a time with swiping, or two side by side when there's room (the foldable opened).
class FilesPage extends StatefulWidget {
  const FilesPage({super.key});
  @override
  State<FilesPage> createState() => _FilesPageState();
}

class _FilesPageState extends State<FilesPage> {
  PageController? _pages;
  double _part = 0;
  bool _moving = false;

  @override
  void dispose() {
    _pages?.dispose();
    super.dispose();
  }

  void _follow(int per) {
    final c = _pages;
    if (c == null || !c.hasClients || _moving) return;
    final a = Panes.I.active, first = c.page?.round() ?? 0;
    if (a >= first && a < first + per) return;
    _moving = true;
    c.animateToPage(a < first ? a : a - per + 1, duration: const Duration(milliseconds: 220), curve: Curves.easeOutCubic).whenComplete(() => _moving = false);
  }

  @override
  Widget build(BuildContext context) => LayoutBuilder(builder: (context, box) => ListenableBuilder(listenable: Listenable.merge([Panes.I, Conn.I]), builder: (context, _) {
    final n = Panes.I.list.length, per = box.maxWidth >= 640 && n > 1 ? 2 : 1, part = 1 / per;
    if (part != _part) {
      final old = _pages;
      WidgetsBinding.instance.addPostFrameCallback((_) => old?.dispose());
      _part = part;
      _pages = PageController(viewportFraction: part, initialPage: Panes.I.active.clamp(0, n - per));
    }
    WidgetsBinding.instance.addPostFrameCallback((_) => mounted ? _follow(per) : null);
    return Column(children: [
      _tabs(context),
      Expanded(
        child: NotificationListener<ScrollEndNotification>(
          onNotification: (s) {
            if (s.metrics.axis == Axis.horizontal && s.depth == 0 && !_moving) {
              final first = _pages!.page!.round();
              if (Panes.I.active < first) Panes.I.show(first);
              if (Panes.I.active >= first + per) Panes.I.show(first + per - 1);
            }
            return false;
          },
          child: PageView.builder(
            key: ValueKey(part),
            controller: _pages,
            padEnds: false,
            itemCount: n,
            itemBuilder: (_, i) => Listener(
              onPointerDown: per > 1 ? (_) => Panes.I.show(i) : null,
              child: DecoratedBox(
                position: DecorationPosition.foreground,
                decoration: BoxDecoration(border: per > 1 ? Border(top: BorderSide(color: i == Panes.I.active ? c('accent') : Colors.transparent, width: 2), right: BorderSide(color: c('line'))) : null),
                child: PaneBody(Panes.I.list[i], key: ObjectKey(Panes.I.list[i])),
              ),
            ),
          ),
        ),
      ),
    ]);
  }));

  Widget _tabs(BuildContext context) => Container(
    color: c('bar'),
    height: 48,
    child: Row(children: [
      IconButton(tooltip: 'Places', icon: const Icon(Icons.menu), onPressed: () => showPlaces(context)),
      Expanded(
        child: ListView(scrollDirection: Axis.horizontal, children: [
          for (final (i, p) in Panes.I.list.indexed)
            ListenableBuilder(
              listenable: p,
              builder: (_, _) => InkWell(
                onTap: () => Panes.I.show(i),
                child: Container(
                  constraints: const BoxConstraints(maxWidth: 190),
                  padding: const EdgeInsets.only(left: 12),
                  decoration: BoxDecoration(border: Border(bottom: BorderSide(color: i == Panes.I.active ? c('accent') : Colors.transparent, width: 2))),
                  child: Row(mainAxisSize: MainAxisSize.min, children: [
                    Icon(p.mine ? Icons.smartphone : Icons.computer, size: 16, color: c('sec')),
                    const SizedBox(width: 6),
                    Flexible(child: Text(p.title, overflow: TextOverflow.ellipsis, style: TextStyle(fontWeight: i == Panes.I.active ? FontWeight.w600 : FontWeight.w400))),
                    if (Panes.I.list.length > 1 && i == Panes.I.active) IconButton(tooltip: 'Close this pane', icon: const Icon(Icons.close, size: 16), onPressed: () => Panes.I.close(p)) else const SizedBox(width: 12),
                  ]),
                ),
              ),
            ),
        ]),
      ),
      IconButton(tooltip: 'Add a pane', icon: const Icon(Icons.add), onPressed: Panes.I.add),
      IconButton(tooltip: 'View and more', icon: const Icon(Icons.tune), onPressed: () => showView(context, Panes.I.now)),
    ]),
  );
}

/// What to do with the selected files, or with the ones that were cut or copied. It sits with the menu at the bottom, so messages never cover it.
class FileActions extends StatelessWidget {
  const FileActions({super.key});
  @override
  Widget build(BuildContext context) => ListenableBuilder(listenable: Panes.I, builder: (context, _) => ListenableBuilder(listenable: Panes.I.now, builder: (context, _) => _actions(context)));

  Widget _actions(BuildContext context) {
    final p = Panes.I.now, s = p.selected.length, clip = Panes.I.clip;
    if (s == 0 && clip.isEmpty) return const SizedBox.shrink();
    Widget b(IconData i, String t, VoidCallback f, {Color? k}) => Expanded(child: InkWell(onTap: f, child: Padding(padding: const EdgeInsets.symmetric(vertical: 8), child: Column(mainAxisSize: MainAxisSize.min, children: [Icon(i, color: k, size: 22), const SizedBox(height: 2), Text(t, style: TextStyle(fontSize: 12, color: k), overflow: TextOverflow.ellipsis)]))));
    if (s > 0) {
      return Container(
        decoration: BoxDecoration(color: c('card'), border: Border(top: BorderSide(color: c('line')))),
        child: Row(children: [
          b(Icons.drive_file_move_outlined, 'Move to…', () => showSend(context, p, true)),
          b(Icons.copy, 'Copy to…', () => showSend(context, p, false)),
          b(Icons.content_cut, 'Cut', () => _hold(p, true)),
          b(Icons.delete_outline, 'Delete', () => deleteFiles(context, p), k: c('bad')),
          b(Icons.more_horiz, 'More', () => showMore(context, p)),
        ]),
      );
    }
    final ok = p.path != P.pc;
    return Container(
      decoration: BoxDecoration(color: c('card'), border: Border(top: BorderSide(color: c('line')))),
      padding: const EdgeInsets.fromLTRB(16, 6, 6, 6),
      child: Row(children: [
        Expanded(child: Text('${clip.length} ${clip.length == 1 ? 'item' : 'items'} ${Panes.I.cut ? 'to move' : 'to copy'}')),
        TextButton(onPressed: Panes.I.drop, child: const Text('Cancel')),
        const SizedBox(width: 4),
        FilledButton(onPressed: ok ? () => sendFiles(clip, p.path, Panes.I.cut).then((v) => v ? Panes.I.drop() : null) : null, child: Text(Panes.I.cut ? 'Move here' : 'Copy here')),
      ]),
    );
  }

  void _hold(Pane p, bool cut) {
    Panes.I.hold(p.selected.toList(), cut);
    say('Open the folder they should go to, then press ${cut ? 'Move here' : 'Copy here'}.');
  }
}

class PaneBody extends StatefulWidget {
  const PaneBody(this.pane, {super.key});
  final Pane pane;
  @override
  State<PaneBody> createState() => _PaneBodyState();
}

class _PaneBodyState extends State<PaneBody> with AutomaticKeepAliveClientMixin {
  final _filter = TextEditingController();
  bool _filtering = false;
  Pane get p => widget.pane;
  @override
  bool get wantKeepAlive => true;
  @override
  void dispose() {
    _filter.dispose();
    super.dispose();
  }

  void _tap(Entry e) {
    if (p.selected.isNotEmpty) return p.toggle(e);
    if (e.isDir) {
      _filter.clear();
      p.go(e.path);
    } else {
      openFile(context, p, e);
    }
  }

  @override
  Widget build(BuildContext context) {
    super.build(context);
    return ListenableBuilder(listenable: p, builder: (context, _) => Column(children: [_path(context), if (_filtering) _filterBox(), if (p.marks != null) _legend(), if (p.loading) const LinearProgressIndicator(minHeight: 2) else const SizedBox(height: 2), Expanded(child: _list(context)), _foot()]));
  }

  Widget _path(BuildContext context) {
    if (p.selected.isNotEmpty) {
      return SizedBox(
        height: 44,
        child: Row(children: [
          IconButton(tooltip: 'Clear the selection', icon: const Icon(Icons.close, size: 20), onPressed: () => p.select({})),
          Expanded(child: Text('${p.selected.length} selected', style: const TextStyle(fontWeight: FontWeight.w600))),
          TextButton(onPressed: () => p.select(p.selected.length == p.items.length ? {} : p.items.map((e) => e.path)), child: Text(p.selected.length == p.items.length ? 'None' : 'All')),
          TextButton(onPressed: () => p.select(p.items.map((e) => e.path).where((x) => !p.selected.contains(x))), child: const Text('Invert')),
        ]),
      );
    }
    final parts = <(String, String)>[];
    String? at = p.path;
    while (at != null && at != P.pc) {
      parts.insert(0, (at, at == Store.I.me ? 'This phone' : (P.rest(at).isEmpty ? (P.remote(at) ? (p.name.isEmpty ? 'Phone' : p.name) : at.replaceAll('\\', '')) : P.name(at))));
      if (at == Store.I.me) break;
      at = P.parent(at);
    }
    if (!p.mine) parts.insert(0, (P.pc, Conn.I.pc));
    return SizedBox(
      height: 44,
      child: Row(children: [
        IconButton(tooltip: 'Up a folder', icon: const Icon(Icons.arrow_upward, size: 20), onPressed: p.path == P.pc ? null : p.up),
        Expanded(
          child: Align(alignment: Alignment.centerLeft, child: SingleChildScrollView(scrollDirection: Axis.horizontal, reverse: true, child: Row(mainAxisSize: MainAxisSize.min, children: [
            for (final (i, x) in parts.indexed) ...[
              if (i > 0) Icon(Icons.chevron_right, size: 16, color: c('sec')),
              InkWell(borderRadius: BorderRadius.circular(6), onTap: () => p.go(x.$1), child: Padding(padding: const EdgeInsets.symmetric(horizontal: 6, vertical: 11), child: Center(child: Text(x.$2, style: TextStyle(color: i == parts.length - 1 ? c('text') : c('sec'), fontWeight: i == parts.length - 1 ? FontWeight.w600 : null))))),
            ],
          ]))),
        ),
        IconButton(
          tooltip: 'Filter',
          icon: Icon(Icons.search, size: 20, color: p.filter.isEmpty ? null : c('accent')),
          onPressed: () => setState(() {
            _filtering = !_filtering;
            if (!_filtering) {
              _filter.clear();
              p.filter = '';
              p.order();
            }
          }),
        ),
      ]),
    );
  }

  Widget _filterBox() => Padding(
    padding: const EdgeInsets.fromLTRB(12, 0, 12, 8),
    child: TextField(
      controller: _filter,
      autofocus: true,
      decoration: const InputDecoration(hintText: 'Filter this folder', prefixIcon: Icon(Icons.search, size: 18)),
      onChanged: (v) {
        p.filter = v;
        p.order();
      },
    ),
  );
  Widget _legend() {
    int n(String k) => p.marks!.values.where((v) => v == k).length;
    return Padding(
      padding: const EdgeInsets.only(left: 12),
      child: Row(children: [
        for (final (k, t) in [('only', 'Only here'), ('newer', 'Newer here'), ('older', 'Older here')])
          if (n(k) > 0) Padding(padding: const EdgeInsets.only(right: 12), child: Text('$t ${n(k)}', style: TextStyle(fontSize: 13, color: _mark(k)))),
        if (p.marks!.isEmpty) Text('Both folders are the same.', style: sec()),
        const Spacer(),
        TextButton(
          onPressed: () {
            for (final x in Panes.I.list) {
              x.marks = null;
              x.changed();
            }
          },
          child: const Text('Stop comparing'),
        ),
      ]),
    );
  }

  Color _mark(String? k) => switch (k) { 'only' => c('good'), 'newer' => c('accent'), 'older' => c('sec'), _ => Colors.transparent };

  Widget _list(BuildContext context) {
    if (p.problem != null) return _trouble(context);
    if (!p.loading && p.items.isEmpty) return Center(child: Text(p.filter.isNotEmpty ? 'Nothing matches "${p.filter}".' : 'This folder is empty.', style: sec(14)));
    final body = p.grid && p.path != P.pc
        ? GridView.builder(
            key: PageStorageKey('g${p.path}'),
            padding: const EdgeInsets.all(8),
            gridDelegate: SliverGridDelegateWithMaxCrossAxisExtent(maxCrossAxisExtent: Store.I.get('tile', 130.0), mainAxisExtent: Store.I.get('tile', 130.0) + 38, crossAxisSpacing: 6, mainAxisSpacing: 6),
            itemCount: p.items.length,
            itemBuilder: (_, i) => _tile(p.items[i]),
          )
        : ListView.builder(key: PageStorageKey('l${p.path}'), itemCount: p.items.length, itemExtent: 58, itemBuilder: (_, i) => _row(p.items[i]));
    return RefreshIndicator(onRefresh: p.load, child: Scrollbar(interactive: true, thickness: 6, child: body));
  }

  Widget _row(Entry e) {
    final on = p.selected.contains(e.path), cut = Panes.I.cut && Panes.I.clip.contains(e.path);
    final info = [if (p.path == P.pc && e.size > 0) '${human(e.size)} free' else if (!e.isDir) human(e.size), if (e.dated) when(e.modified), if (p.flat) P.name(P.parent(e.path) ?? '')].where((s) => s.isNotEmpty).join('  ·  ');
    return Material(
      color: on ? c('select') : Colors.transparent,
      child: InkWell(
        onTap: () => _tap(e),
        onLongPress: p.path == P.pc ? null : () => p.toggle(e),
        child: Opacity(
          opacity: cut ? .5 : 1,
          child: Row(children: [
            Container(width: 3, margin: const EdgeInsets.symmetric(vertical: 8), color: _mark(p.marks?[e.path])),
            Padding(
              padding: const EdgeInsets.symmetric(horizontal: 10),
              child: GestureDetector(
                onTap: p.path == P.pc ? null : () => p.toggle(e),
                child: SizedBox(width: 42, height: 42, child: on ? DecoratedBox(decoration: BoxDecoration(color: c('accent'), borderRadius: BorderRadius.circular(6)), child: Icon(Icons.check, color: c('onaccent'))) : ClipRRect(borderRadius: BorderRadius.circular(5), child: p.path == P.pc ? Icon(e.path.startsWith('usb') || e.path.startsWith('wifi') ? Icons.smartphone : Icons.storage, color: c('document')) : FileThumb(e, size: 42))),
              ),
            ),
            Expanded(child: Column(mainAxisAlignment: MainAxisAlignment.center, crossAxisAlignment: CrossAxisAlignment.start, children: [Text(e.name, maxLines: 1, overflow: TextOverflow.ellipsis, style: const TextStyle(fontSize: 15)), if (info.isNotEmpty) Text(info, maxLines: 1, overflow: TextOverflow.ellipsis, style: sec(12.5))])),
            const SizedBox(width: 12),
          ]),
        ),
      ),
    );
  }

  Widget _tile(Entry e) {
    final on = p.selected.contains(e.path), m = p.marks?[e.path];
    return Material(
      color: on ? c('select') : Colors.transparent,
      borderRadius: BorderRadius.circular(8),
      clipBehavior: Clip.antiAlias,
      child: InkWell(
        onTap: () => _tap(e),
        onLongPress: () => p.toggle(e),
        child: Padding(
          padding: const EdgeInsets.all(5),
          child: Column(children: [
            Expanded(
              child: Stack(fit: StackFit.expand, children: [
                ClipRRect(borderRadius: BorderRadius.circular(5), child: FileThumb(e, size: 110)),
                if (on) Align(alignment: Alignment.topRight, child: Padding(padding: const EdgeInsets.all(4), child: CircleAvatar(radius: 11, backgroundColor: c('accent'), child: Icon(Icons.check, size: 15, color: c('onaccent'))))),
                if (m != null) Align(alignment: Alignment.bottomCenter, child: Container(height: 3, color: _mark(m))),
              ]),
            ),
            const SizedBox(height: 4),
            SizedBox(height: 18, child: Text(e.name, maxLines: 1, overflow: TextOverflow.ellipsis, style: const TextStyle(fontSize: 12.5))),
          ]),
        ),
      ),
    );
  }

  Widget _trouble(BuildContext context) {
    final access = p.problem == 'access';
    return Center(
      child: SingleChildScrollView(
        padding: const EdgeInsets.all(28),
        child: Column(mainAxisSize: MainAxisSize.min, children: [
          Icon(access ? Icons.folder_off_outlined : Icons.cloud_off, size: 40, color: c('sec')),
          const SizedBox(height: 14),
          Text(access ? 'Orbit needs to see your files' : "This folder can't be shown", style: const TextStyle(fontSize: 17, fontWeight: FontWeight.w600)),
          const SizedBox(height: 6),
          Text(access ? 'Android asks once. Turn on "Allow access to manage all files" for Orbit, then come back here.' : p.problem!, textAlign: TextAlign.center, style: sec(14)),
          const SizedBox(height: 16),
          Wrap(spacing: 8, runSpacing: 8, alignment: WrapAlignment.center, children: [
            if (access) FilledButton(onPressed: Native.askAccess, child: const Text('Allow access')),
            if (!access && Store.I.link == null && !p.mine) FilledButton(onPressed: () => openPairing(context), child: const Text('Pair with the PC')),
            OutlinedButton(onPressed: p.load, child: const Text('Try again')),
            if (!access && p.path != Store.I.me) TextButton(onPressed: () => p.go(Store.I.me), child: const Text('This phone')),
          ]),
        ]),
      ),
    );
  }

  Widget _foot() {
    final sel = p.chosen.where((e) => !e.isDir).fold(0, (a, e) => a + e.size);
    return Container(
      height: 26,
      padding: const EdgeInsets.symmetric(horizontal: 14),
      child: Row(children: [
        Expanded(child: Text(p.selected.isNotEmpty ? '${p.selected.length} selected${sel > 0 ? ', ${human(sel)}' : ''}' : '${p.items.length} ${p.items.length == 1 ? 'item' : 'items'}${p.flat ? '  ·  flat view' : ''}', style: sec(12), overflow: TextOverflow.ellipsis)),
        if (p.free != null && p.free! > 0) Text('${human(p.free!)} free', style: sec(12)),
      ]),
    );
  }
}

/// Moves or copies, and says so.
Future<bool> sendFiles(List<String> what, String to, bool move) => tryIt(() async {
  await Panes.I.transfer(what, to, move);
  say('${Conn.I.on ? (move ? 'Moving' : 'Copying') : (move ? 'Moved' : 'Copied')} ${what.length} ${what.length == 1 ? 'item' : 'items'}${Conn.I.on ? '. Progress is at the bottom.' : '.'}');
});

Future<void> deleteFiles(BuildContext context, Pane p) async {
  final what = p.selected.toList(), n = '${what.length} ${what.length == 1 ? 'item' : 'items'}', gone = what.any(P.remote);
  if (!await ask(context, 'Delete $n?', gone ? "Files on a phone don't go to a bin: this can't be undone." : "They go to the PC's Recycle Bin.", 'Delete', danger: true)) return;
  if (await tryIt(() => Panes.I.delete(what))) p.select({});
}
