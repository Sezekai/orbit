import 'package:material_ui/material_ui.dart';

import '../core/models.dart';
import '../core/store.dart';
import 'look.dart';
import 'panes.dart';
import 'thumb.dart';

/// Every open tab as a card, like a phone's browser: tap to go to it, press the cross or swipe it away to close it.
class TabsPage extends StatelessWidget {
  const TabsPage({super.key});

  @override
  Widget build(BuildContext context) => ListenableBuilder(listenable: Listenable.merge([Panes.I, ...Panes.I.list]), builder: (context, _) {
    final l = Panes.I.list;
    void open(String path) {
      Panes.I.add(path);
      Navigator.pop(context);
    }

    return Scaffold(
      appBar: AppBar(title: Text('${l.length} ${l.length == 1 ? 'tab' : 'tabs'}', style: const TextStyle(fontSize: 18, fontWeight: FontWeight.w600))),
      body: GridView.builder(
        padding: const EdgeInsets.all(12),
        gridDelegate: const SliverGridDelegateWithMaxCrossAxisExtent(maxCrossAxisExtent: 240, mainAxisExtent: 210, crossAxisSpacing: 12, mainAxisSpacing: 12),
        itemCount: l.length,
        itemBuilder: (context, i) {
          final card = _Card(l[i], i == Panes.I.active, onTap: () {
            Panes.I.show(i);
            Navigator.pop(context);
          });
          return l.length == 1 ? card : Dismissible(key: ObjectKey(l[i]), onDismissed: (_) => Panes.I.close(l[i]), child: card);
        },
      ),
      bottomNavigationBar: Material(
        color: c('bar'),
        child: SafeArea(
          top: false,
          child: Padding(
            padding: const EdgeInsets.all(10),
            child: Row(children: [
              if (Store.I.link != null || !l.every((p) => p.mine)) ...[Expanded(child: OutlinedButton.icon(onPressed: () => open(P.pc), icon: const Icon(Icons.computer, size: 18), label: const FittedBox(child: Text('New PC tab')))), const SizedBox(width: 10)],
              Expanded(child: OutlinedButton.icon(onPressed: () => open(Store.I.me), icon: const Icon(Icons.smartphone, size: 18), label: const FittedBox(child: Text('New phone tab')))),
            ]),
          ),
        ),
      ),
    );
  });
}

class _Card extends StatelessWidget {
  const _Card(this.p, this.on, {required this.onTap});
  final Pane p;
  final bool on;
  final VoidCallback onTap;
  @override
  Widget build(BuildContext context) => Material(
    color: c('card'),
    clipBehavior: Clip.antiAlias,
    shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(10), side: BorderSide(color: on ? c('accent') : c('line'), width: on ? 2 : 1)),
    child: InkWell(
      onTap: onTap,
      child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
        SizedBox(
          height: 44,
          child: Row(children: [
            const SizedBox(width: 10),
            Icon(p.mine ? Icons.smartphone : Icons.computer, size: 16, color: c('sec')),
            const SizedBox(width: 6),
            Expanded(child: Text(p.title, overflow: TextOverflow.ellipsis, style: const TextStyle(fontWeight: FontWeight.w600))),
            if (Panes.I.list.length > 1) IconButton(tooltip: 'Close ${p.title}', icon: const Icon(Icons.close, size: 18), onPressed: () => Panes.I.close(p)) else const SizedBox(width: 10),
          ]),
        ),
        Expanded(
          child: Container(
            width: double.infinity,
            color: c('ground'),
            padding: const EdgeInsets.all(8),
            child: p.items.isEmpty
                ? Center(child: Text(p.loading ? 'Loading…' : p.problem != null ? "Can't be shown now" : 'Empty', style: sec(12)))
                : LayoutBuilder(builder: (_, b) {
                    final w = (b.maxWidth - 12) / 3, n = (b.maxHeight + 6) ~/ (w * .85 + 6) * 3;
                    return Wrap(spacing: 6, runSpacing: 6, children: [for (final e in p.items.take(n)) SizedBox(width: w - .1, height: w * .85, child: p.path == P.pc ? Icon(placeIcon(e), color: c('document')) : FileThumb(e, size: w))]);
                  }),
          ),
        ),
      ]),
    ),
  );
}

IconData placeIcon(Entry e) => P.remote(e.path) ? Icons.smartphone : Icons.storage;
