import 'package:material_ui/material_ui.dart';

import '../core/conn.dart';
import '../core/models.dart';
import 'look.dart';
import 'thumb.dart';

/// "These files are already there": like Windows, for all of them or one by one with both shown.
class QuestionPage extends StatefulWidget {
  const QuestionPage(this.q, {super.key});
  final Question q;
  @override
  State<QuestionPage> createState() => _QuestionPageState();
}

class _QuestionPageState extends State<QuestionPage> {
  final _each = <int, String>{};
  bool _busy = false;
  Question get q => widget.q;
  Future<void> _send(String rest, {bool stop = false}) async {
    setState(() => _busy = true);
    final ok = await tryIt(() => Conn.I.api!.answer(q.id, _each, rest, stop: stop));
    if (!mounted) return;
    if (ok) {
      Navigator.pop(context);
    } else {
      setState(() => _busy = false);
    }
  }

  Widget _side(String t, Entry e, Entry other) => Expanded(
    child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
      Text(t, style: sec(12)),
      const SizedBox(height: 4),
      SizedBox(height: 120, width: double.infinity, child: ClipRRect(borderRadius: BorderRadius.circular(6), child: ColoredBox(color: c('ground'), child: FileThumb(e, size: 120, fit: BoxFit.contain)))),
      const SizedBox(height: 4),
      Text('${e.size != other.size && human(e.size) == human(other.size) ? '${e.size} bytes' : human(e.size)}${e.size > other.size ? ' (larger)' : ''}', style: TextStyle(fontSize: 13, fontWeight: e.size > other.size ? FontWeight.w600 : null)),
      Text('${when(e.modified)}${e.modified.isAfter(other.modified) ? ' (newer)' : ''}', style: TextStyle(fontSize: 12.5, color: c('sec'), fontWeight: e.modified.isAfter(other.modified) ? FontWeight.w600 : null)),
    ]),
  );

  @override
  Widget build(BuildContext context) {
    if (q.kind == 'space') {
      return Scaffold(
        appBar: AppBar(title: const Text("There isn't enough room", style: TextStyle(fontSize: 18, fontWeight: FontWeight.w600))),
        body: Padding(padding: const EdgeInsets.all(20), child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [Text(q.text), const SizedBox(height: 24), FilledButton(onPressed: _busy ? null : () => _send('Skip'), child: const Text('Carry on with what fits')), const SizedBox(height: 8), OutlinedButton(onPressed: _busy ? null : () => _send('Skip', stop: true), child: const Text('Stop'))])),
      );
    }
    final left = q.count - _each.length;
    return Scaffold(
      appBar: AppBar(title: Text(q.count == 1 ? 'Already there' : '${q.count} files are already there', style: const TextStyle(fontSize: 18, fontWeight: FontWeight.w600)), actions: [TextButton(onPressed: _busy ? null : () => _send('Skip', stop: true), child: const Text('Stop'))]),
      body: SafeArea(
        child: Column(children: [
          Expanded(
            child: ListView.builder(
              padding: const EdgeInsets.all(12),
              itemCount: q.clashes.length + (q.count > q.clashes.length ? 1 : 0),
              itemBuilder: (_, n) {
                if (n == q.clashes.length) return Padding(padding: const EdgeInsets.all(12), child: Text('And ${q.count - q.clashes.length} more. The buttons below answer for those too.', style: sec()));
                final x = q.clashes[n];
                return Card(
                  color: c('card'),
                  child: Padding(
                    padding: const EdgeInsets.all(12),
                    child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                      Text(x.to.name, style: const TextStyle(fontWeight: FontWeight.w600)),
                      const SizedBox(height: 8),
                      Row(crossAxisAlignment: CrossAxisAlignment.start, children: [_side(q.move ? 'Moving' : 'Copying', x.from, x.to), const SizedBox(width: 12), _side('Already there', x.to, x.from)]),
                      const SizedBox(height: 10),
                      Wrap(spacing: 8, children: [
                        for (final (k, t) in [('Skip', 'Skip'), ('Overwrite', 'Overwrite'), ('KeepBoth', 'Keep both')])
                          ChoiceChip(showCheckmark: false, label: Text(t), selected: _each[x.i] == k, onSelected: (v) => setState(() => v ? _each[x.i] = k : _each.remove(x.i))),
                      ]),
                    ]),
                  ),
                );
              },
            ),
          ),
          Container(
            decoration: BoxDecoration(color: c('bar'), border: Border(top: BorderSide(color: c('line')))),
            padding: const EdgeInsets.all(12),
            child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
              if (left == 0)
                FilledButton(onPressed: _busy ? null : () => _send('Skip'), child: const Text('Carry on'))
              else ...[
                Text(_each.isEmpty ? (q.count == 1 ? 'What should happen to it?' : 'Do this for all of them:') : 'For the other $left:', style: sec()),
                const SizedBox(height: 8),
                Row(children: [
                  Expanded(child: OutlinedButton(onPressed: _busy ? null : () => _send('Skip'), child: const Text('Skip'))),
                  const SizedBox(width: 8),
                  Expanded(child: OutlinedButton(onPressed: _busy ? null : () => _send('KeepBoth'), child: const Text('Keep both', maxLines: 1))),
                  const SizedBox(width: 8),
                  Expanded(child: FilledButton(style: FilledButton.styleFrom(padding: EdgeInsets.zero), onPressed: _busy ? null : () => _send('Overwrite'), child: const Text('Overwrite', maxLines: 1))),
                ]),
              ],
            ]),
          ),
        ]),
      ),
    );
  }
}
