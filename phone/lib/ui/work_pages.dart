import 'dart:async';

import 'package:material_ui/material_ui.dart';

import '../core/conn.dart';
import '../core/models.dart';
import '../core/store.dart';
import 'look.dart';
import 'question.dart';
import 'sheets.dart';

String leftText(JobInfo j) => j.paused ? 'paused' : j.left == null ? 'working out time left…' : '${clock(j.left!)} left';

/// The strip above the menu while something is running.
class JobStrip extends StatelessWidget {
  const JobStrip({super.key, required this.open});
  final VoidCallback open;
  @override
  Widget build(BuildContext context) => ListenableBuilder(listenable: Conn.I, builder: (_, _) {
    final j = Conn.I.state?.job;
    if (j == null || !Conn.I.on) return const SizedBox.shrink();
    return Material(
      color: c('card'),
      child: InkWell(
        onTap: open,
        child: Column(mainAxisSize: MainAxisSize.min, children: [
          LinearProgressIndicator(value: j.state == 'Preparing' ? null : j.fraction.clamp(0, 1), minHeight: 3, backgroundColor: c('line'), color: c('good')),
          Padding(
            padding: const EdgeInsets.fromLTRB(14, 4, 4, 4),
            child: Row(children: [
              Expanded(child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [Text(j.title, style: const TextStyle(fontSize: 13.5, fontWeight: FontWeight.w600), overflow: TextOverflow.ellipsis), Text('${(j.fraction * 100).floor()}%  ·  ${clock(j.elapsed)} elapsed  ·  ${leftText(j)}', style: sec(12), overflow: TextOverflow.ellipsis)])),
              if (Conn.I.state?.question != null) TextButton(onPressed: () => showQuestion(context), child: const Text('Answer')),
              IconButton(tooltip: j.paused ? 'Carry on' : 'Pause', icon: Icon(j.paused ? Icons.play_arrow : Icons.pause), onPressed: () => jobDo(j.paused ? 'resume' : 'pause')),
            ]),
          ),
        ]),
      ),
    );
  });
}

String? _asked;
bool _open = false;
void showQuestion(BuildContext x) {
  final q = Conn.I.state?.question;
  if (q == null || _open) return;
  _asked = q.id;
  _open = true;
  Navigator.push(x, MaterialPageRoute<void>(fullscreenDialog: true, builder: (_) => QuestionPage(q))).whenComplete(() => _open = false);
}

/// Shows a question once by itself; after that it waits behind the Answer button.
void maybeAsk(BuildContext x) {
  final q = Conn.I.state?.question;
  if (q != null && q.id != _asked) showQuestion(x);
}

Future<void> jobDo(String what) => tryIt(() async {
  await Conn.I.api!.job(what);
  await Conn.I.check();
});

class TransfersPage extends StatefulWidget {
  const TransfersPage({super.key});
  @override
  State<TransfersPage> createState() => _TransfersPageState();
}

class _TransfersPageState extends State<TransfersPage> {
  List<Map> _log = [];
  String _show = 'all';
  Timer? _t;
  @override
  void initState() {
    super.initState();
    unawaited(_load());
    if (Conn.I.api is HttpApiLike) return;
    _t = Timer.periodic(const Duration(seconds: 3), (_) => _load());
  }

  @override
  void dispose() {
    _t?.cancel();
    super.dispose();
  }

  Future<void> _load() async {
    if (!Conn.I.on || Conn.I.background) return;
    try {
      final l = await Conn.I.api!.log();
      if (mounted) setState(() => _log = l);
    } catch (_) {}
  }

  @override
  Widget build(BuildContext context) => Scaffold(
    appBar: AppBar(title: const Text('Transfers', style: TextStyle(fontSize: 18, fontWeight: FontWeight.w600))),
    body: ListenableBuilder(listenable: Conn.I, builder: (_, _) {
      final j = Conn.I.on ? Conn.I.state?.job : null, n = Conn.I.state?.queued ?? 0;
      final log = _log.where((l) => _show == 'all' || (_show == 'done' ? l['kind'] == 'good' : l['kind'] == 'warn' || l['kind'] == 'error')).toList();
      return Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
        Padding(padding: const EdgeInsets.all(12), child: j == null ? _none() : _job(context, j, n)),
        Padding(
          padding: const EdgeInsets.symmetric(horizontal: 12),
          child: Row(children: [
            const Expanded(child: Text('Log', style: TextStyle(fontWeight: FontWeight.w600))),
            for (final (k, t) in [('all', 'All'), ('done', 'Done'), ('bad', 'Problems')]) Padding(padding: const EdgeInsets.only(left: 6), child: ChoiceChip(showCheckmark: false, visualDensity: VisualDensity.compact, label: Text(t), selected: _show == k, onSelected: (_) => setState(() => _show = k))),
          ]),
        ),
        Expanded(
          child: ListView.builder(
            padding: const EdgeInsets.all(14),
            itemCount: log.length,
            itemBuilder: (_, i) => Padding(
              padding: const EdgeInsets.symmetric(vertical: 2.5),
              child: Row(crossAxisAlignment: CrossAxisAlignment.start, children: [SizedBox(width: 64, child: Text('${log[i]['at']}', style: sec(12))), Expanded(child: Text('${log[i]['text']}', style: TextStyle(fontSize: 13, color: switch (log[i]['kind']) { 'good' => c('good'), 'warn' => c('warn'), 'error' => c('bad'), _ => c('sec') })))]),
            ),
          ),
        ),
      ]);
    }),
  );
  Widget _none() => Container(
    padding: const EdgeInsets.all(18),
    decoration: BoxDecoration(color: c('card'), borderRadius: BorderRadius.circular(10)),
    child: Row(children: [Icon(Conn.I.on ? Icons.check_circle_outline : Icons.cloud_off, color: c('sec')), const SizedBox(width: 12), Expanded(child: Text(Conn.I.on ? 'Nothing is being moved.' : Conn.I.api == null ? 'Pair with the PC to move files between it and this phone.' : 'Not connected to ${Conn.I.pc}. ${Conn.I.error}'))]),
  );
  Widget _job(BuildContext context, JobInfo j, int n) {
    Widget f(String a, String b) => Expanded(child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [Text(a, style: sec(12)), Text(b, style: const TextStyle(fontWeight: FontWeight.w600))]));
    return Container(
      padding: const EdgeInsets.all(16),
      decoration: BoxDecoration(color: c('card'), borderRadius: BorderRadius.circular(10)),
      child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
        Row(crossAxisAlignment: CrossAxisAlignment.end, children: [Expanded(child: Text(j.title, style: const TextStyle(fontSize: 16, fontWeight: FontWeight.w600))), Text('${(j.fraction * 100).floor()}%', style: const TextStyle(fontSize: 24, fontWeight: FontWeight.w700))]),
        const SizedBox(height: 10),
        ClipRRect(borderRadius: BorderRadius.circular(4), child: LinearProgressIndicator(value: j.state == 'Preparing' ? null : j.fraction.clamp(0, 1), minHeight: 8, backgroundColor: c('line'), color: c('good'))),
        const SizedBox(height: 10),
        Text(j.note.isNotEmpty ? j.note : j.current, style: sec(), maxLines: 2, overflow: TextOverflow.ellipsis),
        const SizedBox(height: 12),
        Row(children: [f('Elapsed', clock(j.elapsed)), f('Left', j.paused ? 'Paused' : j.left == null ? '…' : clock(j.left!)), f('Speed', '${human(j.speed)}/s')]),
        const SizedBox(height: 10),
        Row(children: [f('Files', '${j.filesDone} of ${j.files}'), f('Size', '${human(j.bytesDone)} of ${human(j.bytes)}'), f('Problems', '${j.problems}')]),
        if (j.quiet > 6 && !j.paused && j.state == 'Running') Padding(padding: const EdgeInsets.only(top: 10), child: Text('Nothing has arrived for ${j.quiet.round()} s.', style: TextStyle(color: c('warn')))),
        if (n > 0) Padding(padding: const EdgeInsets.only(top: 10), child: Text('$n more waiting', style: sec())),
        const SizedBox(height: 14),
        Wrap(spacing: 8, runSpacing: 8, children: [
          if (Conn.I.state?.question != null) FilledButton(onPressed: () => showQuestion(context), child: const Text('Answer the question')),
          OutlinedButton.icon(onPressed: () => jobDo(j.paused ? 'resume' : 'pause'), icon: Icon(j.paused ? Icons.play_arrow : Icons.pause, size: 18), label: Text(j.paused ? 'Carry on' : 'Pause')),
          TextButton(onPressed: () => jobDo('stop'), child: const Text('Stop')),
          if (n > 0) TextButton(onPressed: () => jobDo('stop-all'), child: const Text('Stop all')),
        ]),
        Padding(padding: const EdgeInsets.only(top: 8), child: Text('The PC runs this, so you can lock the phone or leave the app.', style: sec(12))),
      ]),
    );
  }
}

/// The tests' pretend PC doesn't need asking again and again.
abstract interface class HttpApiLike {}

class HistoryPage extends StatefulWidget {
  const HistoryPage({super.key});
  @override
  State<HistoryPage> createState() => _HistoryPageState();
}

class _HistoryPageState extends State<HistoryPage> {
  List<Rec>? _l;
  String? _bad;
  String _find = '';
  @override
  void initState() {
    super.initState();
    unawaited(_load());
    Conn.I.changes.addListener(_load);
  }

  @override
  void dispose() {
    Conn.I.changes.removeListener(_load);
    super.dispose();
  }

  Future<void> _load() async {
    try {
      final v = await Conn.I.api?.history();
      if (mounted) {
        setState(() {
          _l = v ?? [];
          _bad = v == null ? 'Pair with the PC to see the history.' : null;
        });
      }
    } catch (e) {
      if (mounted) setState(() => _bad = '$e');
    }
  }

  @override
  Widget build(BuildContext context) {
    final l = (_l ?? []).where((r) => r.what.toLowerCase().contains(_find.toLowerCase())).toList();
    return Scaffold(
      appBar: AppBar(title: const Text('History', style: TextStyle(fontSize: 18, fontWeight: FontWeight.w600)), actions: [IconButton(tooltip: 'Refresh', icon: const Icon(Icons.refresh), onPressed: _load)]),
      body: Column(children: [
        Padding(padding: const EdgeInsets.fromLTRB(12, 10, 12, 4), child: TextField(decoration: const InputDecoration(hintText: 'Find', prefixIcon: Icon(Icons.search, size: 18)), onChanged: (v) => setState(() => _find = v))),
        if (_bad != null) Padding(padding: const EdgeInsets.all(20), child: Text(_bad!, style: sec(14), textAlign: TextAlign.center)),
        if (_l == null && _bad == null) const LinearProgressIndicator(),
        if (_l != null && l.isEmpty && _bad == null) Padding(padding: const EdgeInsets.all(28), child: Text(_find.isEmpty ? 'Moves, copies, renames and deletes will be listed here.' : 'Nothing matches.', style: sec(14))),
        Expanded(
          child: RefreshIndicator(
            onRefresh: _load,
            child: ListView.builder(
              itemCount: l.length,
              itemBuilder: (_, i) {
                final r = l[i], first = i == 0 || day(l[i - 1].started) != day(r.started), t = r.started;
                final notes = ['${t.hour.toString().padLeft(2, '0')}:${t.minute.toString().padLeft(2, '0')}', if (r.bytes > 0) human(r.bytes), if (r.failed > 0) '${r.failed} ${r.failed == 1 ? 'problem' : 'problems'}', if (r.undone) 'undone', if (r.unfinished) 'not finished', if (r.by != null) 'from ${r.by}'];
                return Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                  if (first) head(day(r.started)),
                  ListTile(
                    leading: Icon(switch (r.kind) { 'move' => Icons.drive_file_move_outlined, 'copy' => Icons.copy, 'delete' => Icons.delete_outline, _ => Icons.drive_file_rename_outline }, color: r.failed > 0 || r.unfinished ? c('warn') : c('sec')),
                    title: Text(r.what, maxLines: 1, overflow: TextOverflow.ellipsis, style: const TextStyle(fontSize: 15)),
                    subtitle: Text(notes.join('  ·  '), style: sec(12.5)),
                    onTap: () => Navigator.push(context, MaterialPageRoute<void>(builder: (_) => RecordPage(r))).then((_) => _load()),
                  ),
                ]);
              },
            ),
          ),
        ),
      ]),
    );
  }
}

class RecordPage extends StatefulWidget {
  const RecordPage(this.r, {super.key});
  final Rec r;
  @override
  State<RecordPage> createState() => _RecordPageState();
}

class _RecordPageState extends State<RecordPage> {
  late Rec r = widget.r;
  List<RecItem>? _items;
  String _undo = '', _bad = '';
  @override
  void initState() {
    super.initState();
    unawaited(_load());
  }

  Future<void> _load() async {
    try {
      final (a, b, u) = await Conn.I.api!.record(widget.r.id);
      if (mounted) {
        setState(() {
          r = a;
          _items = b;
          _undo = u;
        });
      }
    } catch (e) {
      if (mounted) setState(() => _bad = '$e');
    }
  }

  Future<void> _do(String what, String said) async {
    if (await tryIt(() => Conn.I.api!.recordDo(r.id, what)) && mounted) {
      say(said);
      Navigator.pop(context);
      unawaited(Conn.I.check());
    }
  }

  String _place(String p) => Store.I.mine(p) ? 'This phone/${P.rest(p)}' : p;
  @override
  Widget build(BuildContext context) {
    final l = _items ?? [], bad = l.where((i) => i.bad).length, fix = l.any((i) => i.fix != null);
    return Scaffold(
      appBar: AppBar(title: Text(r.what, style: const TextStyle(fontSize: 17, fontWeight: FontWeight.w600))),
      body: ListView.builder(
        padding: const EdgeInsets.all(16),
        itemCount: l.length + 1,
        itemBuilder: (_, n) {
          if (n == 0) {
            return Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
              Text([when(r.started), if (r.bytes > 0) human(r.bytes), 'took ${clock(r.seconds)}', if (r.by != null) 'from ${r.by}', if (r.undone) 'undone'].join('  ·  '), style: sec()),
              if (r.dest != null) Text('To ${_place(r.dest!)}', style: sec()),
              const SizedBox(height: 12),
              Wrap(spacing: 8, runSpacing: 8, children: [
                if (r.unfinished) FilledButton(onPressed: () => _do('resume', 'Carrying on.'), child: const Text('Carry on')),
                if (bad > 0) OutlinedButton(onPressed: () => _do('retry', 'Trying again.'), child: Text('Try $bad again')),
                if (fix) OutlinedButton(onPressed: () => _do('fix', 'Trying again with names that work.'), child: const Text('Fix the names and try again')),
                if (!r.undone) OutlinedButton(onPressed: _items == null || _undo.isNotEmpty ? null : () => _do('undo', 'Undoing.'), child: const Text('Undo')),
              ]),
              if (!r.undone && _undo.isNotEmpty) Padding(padding: const EdgeInsets.only(top: 6), child: Text(_undo, style: sec(12.5))),
              if (_bad.isNotEmpty) Text(_bad, style: TextStyle(color: c('bad'))),
              if (bad > 0) Padding(padding: const EdgeInsets.only(top: 14), child: Text('$bad ${bad == 1 ? "problem. That file is" : "problems. Those files are"} still where ${bad == 1 ? 'it was' : 'they were'}.', style: TextStyle(color: c('bad'), fontWeight: FontWeight.w600))),
              const SizedBox(height: 8),
              if (_items == null && _bad.isEmpty) const LinearProgressIndicator(),
            ]);
          }
          final i = l[n - 1], a = P.name(i.from), b = i.to.isEmpty ? a : P.name(i.to);
          return Padding(
            padding: const EdgeInsets.symmetric(vertical: 6),
            child: Row(crossAxisAlignment: CrossAxisAlignment.start, children: [
              Icon(i.bad ? Icons.error_outline : i.outcome == 'Skipped' ? Icons.remove_circle_outline : Icons.check, size: 18, color: i.bad ? c('bad') : i.outcome == 'Skipped' ? c('sec') : c('good')),
              const SizedBox(width: 10),
              Expanded(child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [Text(a == b ? a : '$a, now $b'), if (i.reason != null && i.reason!.isNotEmpty) Text(i.reason!, style: TextStyle(fontSize: 13, color: i.bad ? c('bad') : c('sec'))), Text(_place(P.parent(i.from) ?? ''), style: sec(12))])),
            ]),
          );
        },
      ),
    );
  }
}
