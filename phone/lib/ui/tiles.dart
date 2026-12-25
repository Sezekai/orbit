import 'dart:math';

import 'package:flutter/scheduler.dart';
import 'package:material_ui/material_ui.dart';

import '../core/models.dart';
import '../core/store.dart';
import 'art.dart';
import 'look.dart';
import 'panes.dart';
import 'thumb.dart';

/// Where names break into lines: after a space where they can, anywhere in a long word, three lines at most. The same as on the PC,
/// and worked out from the letters' widths, so a folder of thousands is laid out at once.
class Names {
  Names(this.scaler);
  final TextScaler scaler;
  static const most = 3;
  static const style = TextStyle(fontFamily: 'Inter', fontSize: 12.5, height: 1.28);
  final _w = <String, double>{};
  double get line => scaler.scale(12.5) * 1.28;
  double _wide(String ch) => _w[ch] ??= (TextPainter(text: TextSpan(text: ch, style: style), textDirection: TextDirection.ltr, textScaler: scaler)..layout()).width;

  List<String> lines(String s, double room) {
    final ch = s.characters.toList(), out = <String>[];
    var from = 0;
    while (from < ch.length && out.length < most) {
      var w = 0.0, i = from, space = -1;
      while (i < ch.length && w + _wide(ch[i]) <= room) {
        w += _wide(ch[i]);
        if (ch[i] == ' ') space = i + 1;
        i++;
      }
      if (i == from) i++;
      if (i < ch.length && out.length == most - 1) {
        while (i > from + 1 && w + _wide('…') > room) {
          w -= _wide(ch[--i]);
        }
        out.add('${ch.sublist(from, i).join().trimRight()}…');
        break;
      }
      if (i < ch.length && space > from) i = space;
      out.add(ch.sublist(from, i).join().trim());
      from = i;
    }
    return out.isEmpty ? [''] : out;
  }
}

/// Files as pictures, laid out as on the PC: every row is only as tall as its tallest picture and longest name, and the columns fill the width.
class Tiles extends StatefulWidget {
  const Tiles(this.pane, {super.key, required this.open, required this.mark});
  final Pane pane;
  final void Function(Entry) open;
  final Color Function(String?) mark;
  @override
  State<Tiles> createState() => TilesState();
}

class TilesState extends State<Tiles> {
  static const pad = 4.0, gap = 2.0;
  final _scroll = ScrollController();
  Names? _names;
  List<Entry> _items = const [];
  List<List<String>> _lines = const [];
  double _width = 0, _tile = 0, _dpr = 1, _linesFor = 0;
  int cols = 1;
  double pitch = 0, size = 0;

  /// How tall each file's picture, each row's pictures and each row are, and where the rows start.
  List<double> pics = const [], rowPics = const [], rows = const [], tops = const [];
  bool _waiting = false, _late = false;

  @override
  void dispose() {
    _scroll.dispose();
    super.dispose();
  }

  void _measure(double width) {
    final items = widget.pane.items, tile = Store.I.get('tile', 130.0), dpr = MediaQuery.devicePixelRatioOf(context), scaler = MediaQuery.textScalerOf(context);
    final fresh = !identical(items, _items) || _names?.scaler != scaler;
    if (_names?.scaler != scaler) _names = Names(scaler);
    if (!fresh && width == _width && tile == _tile && dpr == _dpr) return;
    _items = items;
    _width = width;
    _tile = tile;
    _dpr = dpr;
    // as many as come closest to the size asked for, then exactly as big as fills the width
    cols = max(1, (width / (tile + 2)).round());
    pitch = width / cols;
    size = (pitch - pad * 2 - gap).floorToDouble();
    if (fresh || _linesFor != pitch) {
      _linesFor = pitch;
      _lines = [for (final e in items) _names!.lines(e.name, pitch - gap - 6)];
    }
    _rows();
  }

  void _rows() {
    // until a picture has come in, it's taken to be as tall as the tallest one known here
    var guess = 0.0;
    for (final e in _items) {
      if (hasPicture(e, size)) guess = max(guess, Shape.of(e)?.high ?? 0);
    }
    if (guess == 0) guess = 1;
    final n = (_items.length / cols).ceil();
    pics = [for (final e in _items) (hasPicture(e, size) ? Shape.of(e)?.height(size, _dpr) ?? guess * size : Art.high(e) * size).roundToDouble()];
    rowPics = List.filled(n, 0);
    rows = List.filled(n, 0);
    tops = List.filled(n + 1, 0);
    for (var r = 0; r < n; r++) {
      var p = 0.0, l = 1;
      for (var i = r * cols; i < min(_items.length, (r + 1) * cols); i++) {
        p = max(p, pics[i]);
        l = max(l, _lines[i].length);
      }
      rowPics[r] = p;
      rows[r] = pad + p + pad + l * _names!.line + pad + gap;
      tops[r + 1] = tops[r] + rows[r];
    }
  }

  /// Pictures have come in: rows get the height they need, and what's being looked at stays where it is.
  void _shaped() {
    if (_waiting) return;
    _waiting = true;
    SchedulerBinding.instance.addPostFrameCallback((_) {
      _waiting = false;
      if (mounted) _settle();
    });
    SchedulerBinding.instance.scheduleFrame();
  }

  void _settle() {
    final at = _scroll.hasClients ? _scroll.position.pixels : 0.0, old = (pics, rowPics, rows, tops);
    var first = tops.indexWhere((t) => t >= at - 1);
    if (first < 0) first = 0;
    _rows();
    final moved = first < tops.length && first < old.$4.length ? tops[first] - old.$4[first] : 0.0;
    if (moved != 0 && at > 0) {
      if (_scroll.position.isScrollingNotifier.value) {
        // rows above changed while scrolling: that waits, or the list would jump under the finger
        pics = old.$1;
        rowPics = old.$2;
        rows = old.$3;
        tops = old.$4;
        _late = true;
        return;
      }
      _scroll.position.correctPixels(at + moved);
    }
    _late = false;
    setState(() {});
  }

  @override
  Widget build(BuildContext context) => LayoutBuilder(builder: (context, box) {
    _measure(box.maxWidth - 8);
    return NotificationListener<ScrollEndNotification>(
      onNotification: (_) {
        if (_late) _shaped();
        return false;
      },
      child: RefreshIndicator(
        onRefresh: widget.pane.load,
        child: Scrollbar(
          controller: _scroll,
          interactive: true,
          thickness: 6,
          child: ListView.builder(
            key: PageStorageKey('g${widget.pane.path}'),
            controller: _scroll,
            physics: const AlwaysScrollableScrollPhysics(),
            padding: const EdgeInsets.symmetric(horizontal: 4, vertical: 2),
            itemCount: rows.length,
            itemExtentBuilder: (i, _) => i < rows.length ? rows[i] : null,
            itemBuilder: (_, r) => Row(crossAxisAlignment: CrossAxisAlignment.start, children: [for (var i = r * cols; i < min(_items.length, (r + 1) * cols); i++) _tileOf(i, r)]),
          ),
        ),
      ),
    );
  });

  Widget _tileOf(int i, int r) {
    final e = _items[i], p = widget.pane, on = p.selected.contains(e.path), m = p.marks?[e.path], cut = Panes.I.cut && Panes.I.clip.contains(e.path);
    return Container(
      width: pitch,
      alignment: Alignment.topCenter,
      padding: EdgeInsets.only(top: rowPics[r] - pics[i]),
      child: SizedBox(
        width: pitch - gap,
        child: Material(
          color: on ? c('select') : Colors.transparent,
          borderRadius: BorderRadius.circular(5),
          clipBehavior: Clip.antiAlias,
          child: InkWell(
            key: ValueKey(e.path),
            onTap: () => widget.open(e),
            onLongPress: () => p.toggle(e),
            child: Opacity(
              opacity: cut ? .5 : 1,
              child: Column(mainAxisSize: MainAxisSize.min, children: [
                Padding(
                  padding: const EdgeInsets.all(pad),
                  child: SizedBox(
                    width: size,
                    height: pics[i],
                    child: Stack(fit: StackFit.expand, children: [
                      FileThumb(e, size: size, bottom: true, shaped: _shaped),
                      if (on) Align(alignment: Alignment.topRight, child: Padding(padding: const EdgeInsets.all(3), child: CircleAvatar(radius: 11, backgroundColor: c('accent'), child: Icon(Icons.check, size: 15, color: c('onaccent'))))),
                      if (m != null) Align(alignment: Alignment.bottomCenter, child: Container(height: 3, color: widget.mark(m))),
                    ]),
                  ),
                ),
                Text(_lines[i].join('\n'), semanticsLabel: e.name, textAlign: TextAlign.center, softWrap: false, overflow: TextOverflow.visible, style: Names.style),
                const SizedBox(height: 2),
              ]),
            ),
          ),
        ),
      ),
    );
  }
}
