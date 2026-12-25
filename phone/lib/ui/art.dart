import 'package:flutter/painting.dart';

import '../core/models.dart';
import '../core/store.dart';
import 'look.dart';

/// The icons the PC app draws (FileArt.cs and FolderArt there), from the same shapes: folders, folders with a zip, and pages.
class Art {
  static const folderHigh = .8, pageWide = .74, pageHigh = .94;
  static const yellow = Color(0xffffc93c);
  static final _pages = <String, (String label, String letter, Color)>{
    for (final (x, k, l) in [
      ('doc docx docm dotx odt rtf', 0xff2f6fd0, 'W'), ('xls xlsx xlsm ods csv', 0xff1e8e50, 'X'), ('ppt pptx pptm ppsx odp', 0xffd2552b, 'P'), ('pdf', 0xffd93a3a, 'P'), ('txt md log', 0xff6b7688, 'T'), ('json xml yml yaml ini cfg', 0xff7a5fd0, '{}'),
      ('html htm css js ts cs py bat ps1 cmd', 0xff0f8a98, '<>'), ('epub mobi azw3', 0xffa8662a, 'B'), ('cbz cbr cb7 cbt', 0xffb0439a, 'C'), ('srt ass ssa vtt lrc', 0xff8a7a2a, 'S'), ('ttf otf woff woff2', 0xff4a5a78, 'A'),
    ])
      for (final e in x.split(' ')) e: (e.toUpperCase(), l, Color(k)),
  };
  static bool isPage(Entry e) => !e.isDir && (_pages.containsKey(e.ext) || e.kind == 'document' || e.kind == 'other');
  static bool isZip(Entry e) => !e.isDir && e.kind == 'archive' && !_pages.containsKey(e.ext);

  /// How tall an icon is beside the size of its box.
  static double high(Entry e) => e.isDir || isZip(e) ? folderHigh : isPage(e) ? pageHigh : .84;

  static Path _path(String s) {
    final p = Path(), t = RegExp(r'[MLCZ]|-?[\d.]+').allMatches(s).map((m) => m[0]!).toList();
    var i = 0, k = '';
    double n() => double.parse(t[i++]);
    while (i < t.length) {
      if ('MLCZ'.contains(t[i])) k = t[i++];
      switch (k) {
        case 'M':
          p.moveTo(n(), n());
        case 'L':
          p.lineTo(n(), n());
        case 'C':
          p.cubicTo(n(), n(), n(), n(), n(), n());
        case 'Z':
          p.close();
      }
    }
    return p;
  }

  static final _back = _path('M0,8 C0,3 3,0 8,0 L34,0 C37,0 39,1 41,3 L48,11 L92,11 C97,11 100,14 100,19 L100,60 L0,60 Z'), _paper = _path('M4,20 C4,17 6,15 9,15 L91,15 C94,15 96,17 96,20 L96,50 L4,50 Z');
  static final _front = _path('M0,27 C0,23 3,20 7,20 L93,20 C97,20 100,23 100,27 L100,73 C100,77 97,80 93,80 L7,80 C3,80 0,77 0,73 Z');
  static final _emptyFront = _path('M0,22 L36,22 C39,22 41,21 43,19 L46,17 C48,15 50,14 53,14 L93,14 C97,14 100,17 100,21 L100,73 C100,77 97,80 93,80 L7,80 C3,80 0,77 0,73 Z');
  static final _sheet = _path('M6,0 L52,0 L74,22 L74,88 C74,91 71,94 68,94 L6,94 C3,94 0,91 0,88 L0,6 C0,3 3,0 6,0 Z'), _fold = _path('M52,0 L74,22 L56,22 C54,22 52,20 52,18 Z');
  static Paint _f(Color c) => Paint()..color = c;

  /// File Explorer's yellow, or the theme's folder colour when that's switched off.
  static Color folderColour() => Store.I.get('yellow', true) ? yellow : c('folder');

  static void folder(Canvas d, Rect r, Color k, {bool full = true, bool zip = false}) {
    d.save();
    d.translate(r.left, r.top);
    d.scale(r.width / 100, r.height / 80);
    d.drawPath(_back, _f(k == yellow ? Color.lerp(k, const Color(0xffff9600), .45)! : Color.lerp(k, const Color(0xff000000), .28)!));
    if (full) d.drawPath(_paper, _f(const Color(0xfff4f6f8)));
    d.drawPath(full ? _front : _emptyFront, Paint()..shader = LinearGradient(begin: Alignment.topLeft, end: const Alignment(.8, .9), colors: [Color.lerp(k, const Color(0xffffffff), .5)!, k]).createShader(const Rect.fromLTWH(0, 14, 100, 66)));
    if (zip) {
      final tape = _f(const Color(0xff4a505c)), tooth = _f(const Color(0xffe6eaf0));
      if (r.height < 30) {
        d.drawRect(const Rect.fromLTWH(60, 14, 20, 66), tape);
        for (var y = 14.0; y < 80; y += 22) {
          d.drawRect(Rect.fromLTWH(60, y, 20, 11), tooth);
        }
      } else {
        d.drawRect(const Rect.fromLTWH(63, 14, 14, 66), tape);
        for (var i = 0; 16 + i * 5 < 79; i++) {
          d.drawRect(Rect.fromLTWH(i.isEven ? 65 : 69.5, 16.0 + i * 5, 5.5, 3), tooth);
        }
        final pull = RRect.fromRectAndRadius(const Rect.fromLTWH(63.5, 36, 13, 20), const Radius.circular(3));
        d.drawRRect(pull, _f(const Color(0xfff7f9fc)));
        d.drawRRect(pull, _f(const Color(0xff4a505c))..style = PaintingStyle.stroke..strokeWidth = 2);
        d.drawRRect(RRect.fromRectAndRadius(const Rect.fromLTWH(67.5, 46, 5, 6.5), const Radius.circular(1.5)), tape);
      }
    }
    d.restore();
  }

  static void _page(Canvas d, Rect r, String ext) {
    final known = _pages[ext], p = known ?? (ext.isNotEmpty && ext.length < 6 ? ext.toUpperCase() : '', '', const Color(0xff7c8799));
    const paper = Color(0xfff1f4f8), shade = Color(0xffc3cbd7);
    d.save();
    d.translate(r.left, r.top);
    d.scale(r.width / 74, r.height / 94);
    if (r.height < 30) {
      d.drawPath(_sheet, _f(known != null ? p.$3 : paper));
      d.drawPath(_fold, _f(known != null ? Color.lerp(p.$3, const Color(0xffffffff), .55)! : shade));
      if (p.$2.isNotEmpty) {
        _word(d, p.$2, const Rect.fromLTWH(12, 32, 50, 46));
      } else {
        for (final y in [40.0, 56.0, 72.0]) {
          d.drawRect(Rect.fromLTWH(14, y, 46, 7), _f(shade));
        }
      }
    } else {
      d.drawPath(_sheet, _f(paper));
      d.drawPath(_fold, _f(shade));
      for (final (y, w) in [(16.0, 32.0), (25.0, 34.0), (34.0, 54.0), (43.0, 48.0), (52.0, 54.0)]) {
        d.drawRRect(RRect.fromRectAndRadius(Rect.fromLTWH(10, y, w, 3.4), const Radius.circular(1.7)), _f(const Color(0xffcfd6e0)));
      }
      if (p.$1.isNotEmpty) {
        d.drawRect(const Rect.fromLTWH(0, 62, 74, 21), _f(p.$3));
        _word(d, p.$1, const Rect.fromLTWH(9, 65.5, 56, 14));
      }
    }
    d.restore();
  }

  static final _words = <String, TextPainter>{};
  static void _word(Canvas d, String s, Rect r) {
    final t = _words[s] ??= TextPainter(text: TextSpan(text: s, style: const TextStyle(fontFamily: 'Inter', fontWeight: FontWeight.w700, fontSize: 100, color: Color(0xffffffff))), textDirection: TextDirection.ltr)..layout();
    const cap = 72.7; // how tall Inter's capitals are at this size
    final k = (r.width / t.width).clamp(0.0, r.height / cap), base = t.computeDistanceToActualBaseline(TextBaseline.alphabetic);
    d.save();
    d.translate(r.center.dx - t.width * k / 2, r.center.dy + cap * k / 2 - base * k);
    d.scale(k);
    t.paint(d, Offset.zero);
    d.restore();
  }

  /// The kind of comic or book, in the corner of its cover, so it isn't taken for a picture.
  static void tag(Canvas d, String ext, Rect a) {
    final h = (a.longestSide * .13).clamp(12.0, 22.0), w = h * (ext.length > 3 ? 2.5 : 2.1), r = Rect.fromLTWH(a.right - w - 4, a.bottom - h - 4, w, h);
    d.drawRRect(RRect.fromRectAndRadius(r, const Radius.circular(3)), _f(_pages[ext]?.$3 ?? const Color(0xff000000)));
    _word(d, ext.toUpperCase(), Rect.fromLTWH(r.left + 4, r.top + h * .24, w - 8, h * .52));
  }

  /// Draws it in the middle of a box, or standing on the bottom. False when this kind of file has a plain symbol instead.
  static bool draw(Canvas d, Entry e, Rect a, {bool bottom = false}) {
    final hi = high(e), s = a.width < a.height / hi ? a.width : a.height / hi, h = s * hi, y = bottom ? a.bottom - h : a.top + (a.height - h) / 2, x = a.center.dx;
    if (e.isDir) {
      folder(d, Rect.fromLTWH(x - s / 2, y, s, h), folderColour(), full: e.full);
    } else if (isZip(e)) {
      folder(d, Rect.fromLTWH(x - s / 2, y, s, h), folderColour(), full: false, zip: true);
    } else if (isPage(e)) {
      _page(d, Rect.fromLTWH(x - s * pageWide / 2, y, s * pageWide, h), e.ext);
    } else {
      return false;
    }
    return true;
  }
}
