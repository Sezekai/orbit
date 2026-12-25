import 'dart:async';
import 'dart:convert';
import 'dart:io';

import 'package:flutter/gestures.dart';
import 'package:material_ui/material_ui.dart';
import 'package:video_player/video_player.dart';

import '../core/conn.dart';
import '../core/files.dart';
import '../core/models.dart';
import '../core/store.dart';
import 'look.dart';
import 'panes.dart';
import 'thumb.dart';

bool _shows(Entry e) => showable.contains(e.ext) || e.kind == 'video' || e.kind == 'audio' || texts.contains(e.ext);

/// Opens a file here when Orbit can show it, or in another app.
Future<void> openFile(BuildContext context, Pane p, Entry e) async {
  if (_shows(e)) {
    final all = p.items.where(_shows).toList();
    await Navigator.push(context, PageRouteBuilder<void>(opaque: false, transitionDuration: const Duration(milliseconds: 180), reverseTransitionDuration: const Duration(milliseconds: 160), pageBuilder: (_, _, _) => Viewer(all, all.indexOf(e)), transitionsBuilder: (_, a, _, child) => FadeTransition(opacity: a, child: child)));
    return;
  }
  if (onThisPhone(e.path)) {
    if (!await Native.open(PhoneFiles.real(P.rest(e.path)))) say('No app on this phone opens that kind of file.');
    return;
  }
  if (!context.mounted) return;
  if (P.remote(e.path)) return say('Copy it to the PC or this phone to open it.');
  if (await ask(context, e.name, "This phone can't show it from here. Open it on the PC instead?", 'Open on the PC')) await tryIt(() => Conn.I.api!.openOnPc(e.path));
}

/// Pictures, videos, music and text, one after another by swiping.
class Viewer extends StatefulWidget {
  const Viewer(this.files, this.start, {super.key});
  final List<Entry> files;
  final int start;
  @override
  State<Viewer> createState() => _ViewerState();
}

class _ViewerState extends State<Viewer> with SingleTickerProviderStateMixin {
  late final _c = PageController(initialPage: widget.start);
  late int _i = widget.start;
  bool _bars = true, _zoomed = false;

  // ---- swiping down closes it ----
  late final _slide = AnimationController.unbounded(vsync: this)..addListener(() => setState(() {}));
  bool _held = false;
  void _let(DragEndDetails d) {
    _held = false;
    final high = context.size!.height;
    if (_slide.value > high * .14 || _slide.value > 12 && (d.primaryVelocity ?? 0) > 600) {
      _slide.animateTo(high, duration: const Duration(milliseconds: 170), curve: Curves.easeOut);
      Navigator.pop(context);
    } else {
      _slide.animateTo(0, duration: const Duration(milliseconds: 200), curve: Curves.easeOutCubic);
    }
  }

  @override
  void dispose() {
    _slide.dispose();
    _c.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final e = widget.files[_i], down = _slide.value, gone = (down / (MediaQuery.sizeOf(context).height * .6)).clamp(0.0, 1.0);
    return Scaffold(
      backgroundColor: Colors.black.withValues(alpha: 1 - gone),
      extendBodyBehindAppBar: true,
      appBar: !_bars || down > 0
          ? null
          : AppBar(
              backgroundColor: const Color(0x99000000),
              foregroundColor: Colors.white,
              title: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [Text(e.name, style: const TextStyle(fontSize: 15, fontWeight: FontWeight.w600), overflow: TextOverflow.ellipsis), Text('${human(e.size)}  ·  ${_i + 1} of ${widget.files.length}', style: const TextStyle(fontSize: 12, color: Color(0xffb8bcc4)))]),
              actions: [
                if (onThisPhone(e.path)) IconButton(tooltip: 'Open with another app', icon: const Icon(Icons.open_in_new), onPressed: () => Native.open(PhoneFiles.real(P.rest(e.path)))),
                if (!P.remote(e.path)) IconButton(tooltip: 'Open on the PC', icon: const Icon(Icons.computer), onPressed: () => tryIt(() => Conn.I.api!.openOnPc(e.path))),
              ],
            ),
      body: RawGestureDetector(
        gestures: {
          if (!_zoomed && !texts.contains(e.ext))
            _OneFinger: GestureRecognizerFactoryWithHandlers<_OneFinger>(_OneFinger.new, (g) => g
              ..onStart = ((_) => _held = true)
              ..onUpdate = ((d) => _held ? _slide.value = (_slide.value + d.delta.dy).clamp(0, double.infinity) : null)
              ..onEnd = _let
              ..onCancel = (() => _held ? _let(DragEndDetails(primaryVelocity: 0)) : null)),
        },
        child: Transform.translate(offset: Offset(0, down), child: Transform.scale(scale: 1 - gone * .25, child: PageView.builder(
        controller: _c,
        physics: _zoomed ? const NeverScrollableScrollPhysics() : null,
        itemCount: widget.files.length,
        onPageChanged: (i) => setState(() => _i = i),
        itemBuilder: (_, i) {
          final f = widget.files[i];
          if (f.kind == 'video' || f.kind == 'audio') return i == _i ? _Player(f, key: ValueKey(f.path)) : const SizedBox.shrink();
          if (texts.contains(f.ext)) return _TextFile(f, key: ValueKey(f.path));
          return _Picture(f, key: ValueKey(f.path), tap: () => setState(() => _bars = !_bars), zoom: (z) => z == _zoomed ? null : setState(() => _zoomed = z));
        },
      ))),
      ),
    );
  }
}

/// A drag downwards with one finger. A second finger means zooming, so it steps aside.
class _OneFinger extends VerticalDragGestureRecognizer {
  int? _first;
  @override
  void addAllowedPointer(PointerDownEvent event) {
    if (_first != null) return resolve(GestureDisposition.rejected);
    _first = event.pointer;
    super.addAllowedPointer(event);
  }

  @override
  void didStopTrackingLastPointer(int pointer) {
    _first = null;
    super.didStopTrackingLastPointer(pointer);
  }
}

class _Picture extends StatefulWidget {
  const _Picture(this.e, {super.key, required this.tap, required this.zoom});
  final Entry e;
  final VoidCallback tap;
  final void Function(bool) zoom;
  @override
  State<_Picture> createState() => _PictureState();
}

class _PictureState extends State<_Picture> {
  final _t = TransformationController();
  Offset _at = Offset.zero;
  @override
  void dispose() {
    _t.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final e = widget.e;
    final ImageProvider p = onThisPhone(e.path) ? FileImage(File(PhoneFiles.real(P.rest(e.path)))) : Conn.I.api!.image(e);
    return GestureDetector(
      onTap: widget.tap,
      onDoubleTapDown: (d) => _at = d.localPosition,
      onDoubleTap: () {
        final z = _t.value.getMaxScaleOnAxis() > 1.05;
        _t.value = z ? Matrix4.identity() : (Matrix4.identity()..translateByDouble(-_at.dx * 1.5, -_at.dy * 1.5, 0, 1)..scaleByDouble(2.5, 2.5, 1, 1));
        widget.zoom(!z);
      },
      child: InteractiveViewer(
        transformationController: _t,
        maxScale: 12,
        onInteractionEnd: (_) => widget.zoom(_t.value.getMaxScaleOnAxis() > 1.05),
        child: SizedBox.expand(
          child: Image(
            image: ResizeImage.resizeIfNeeded(4096, null, p),
            fit: BoxFit.contain,
            loadingBuilder: (_, child, l) => l == null ? child : Center(child: Column(mainAxisSize: MainAxisSize.min, children: [CircularProgressIndicator(value: l.expectedTotalBytes == null ? null : l.cumulativeBytesLoaded / l.expectedTotalBytes!), const SizedBox(height: 10), Text(l.expectedTotalBytes == null ? human(l.cumulativeBytesLoaded) : '${(100 * l.cumulativeBytesLoaded / l.expectedTotalBytes!).round()}%', style: const TextStyle(color: Colors.white70))])),
            errorBuilder: (_, _, _) => const Center(child: Text("This picture can't be shown. It may be damaged.", style: TextStyle(color: Colors.white70))),
          ),
        ),
      ),
    );
  }
}

class _Player extends StatefulWidget {
  const _Player(this.e, {super.key});
  final Entry e;
  @override
  State<_Player> createState() => _PlayerState();
}

class _PlayerState extends State<_Player> {
  VideoPlayerController? _v;
  String? _bad;
  @override
  void initState() {
    super.initState();
    unawaited(_open());
  }

  Future<void> _open() async {
    final v = onThisPhone(widget.e.path) ? VideoPlayerController.file(File(PhoneFiles.real(P.rest(widget.e.path)))) : VideoPlayerController.networkUrl(Conn.I.api!.raw(widget.e.path));
    try {
      await v.initialize();
      if (!mounted) return await v.dispose();
      setState(() => _v = v);
      await v.play();
    } catch (_) {
      if (mounted) setState(() => _bad = "This phone can't play it. Use the buttons at the top to open it somewhere else.");
    }
  }

  @override
  void dispose() {
    _v?.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final v = _v;
    if (_bad != null) return Center(child: Padding(padding: const EdgeInsets.all(30), child: Text(_bad!, textAlign: TextAlign.center, style: const TextStyle(color: Colors.white70))));
    if (v == null) return const Center(child: CircularProgressIndicator());
    return SafeArea(
      child: Column(children: [
        Expanded(child: GestureDetector(behavior: HitTestBehavior.opaque, onTap: () => v.value.isPlaying ? v.pause() : v.play(), child: Center(child: widget.e.kind == 'audio' ? Icon(Icons.music_note, size: 90, color: c('audio')) : AspectRatio(aspectRatio: v.value.aspectRatio, child: VideoPlayer(v))))),
        ValueListenableBuilder(
          valueListenable: v,
          builder: (_, s, _) => Row(children: [
            IconButton(color: Colors.white, icon: Icon(s.isPlaying ? Icons.pause : Icons.play_arrow), onPressed: () => s.isPlaying ? v.pause() : v.play()),
            Text(clock(s.position.inMilliseconds / 1000), style: const TextStyle(color: Colors.white70, fontSize: 12)),
            Expanded(child: Slider(value: s.position.inMilliseconds.clamp(0, s.duration.inMilliseconds).toDouble(), max: s.duration.inMilliseconds.clamp(1, 1 << 40).toDouble(), onChanged: (x) => v.seekTo(Duration(milliseconds: x.round())))),
            Text(clock(s.duration.inMilliseconds / 1000), style: const TextStyle(color: Colors.white70, fontSize: 12)),
            const SizedBox(width: 16),
          ]),
        ),
      ]),
    );
  }
}

class _TextFile extends StatefulWidget {
  const _TextFile(this.e, {super.key});
  final Entry e;
  @override
  State<_TextFile> createState() => _TextFileState();
}

class _TextFileState extends State<_TextFile> {
  static const _most = 400000;
  late final Future<String> _text = _read();
  Future<String> _read() async {
    final out = <int>[];
    final Stream<List<int>> s;
    HttpClient? h;
    if (onThisPhone(widget.e.path)) {
      s = File(PhoneFiles.real(P.rest(widget.e.path))).openRead(0, _most);
    } else {
      h = HttpClient();
      final r = await (await h.getUrl(Conn.I.api!.raw(widget.e.path))).close();
      if (r.statusCode >= 400) throw Problem("The PC couldn't send it.");
      s = r;
    }
    try {
      await for (final b in s) {
        out.addAll(b);
        if (out.length >= _most) break;
      }
    } finally {
      h?.close(force: true);
    }
    return utf8.decode(out, allowMalformed: true) + (out.length >= _most ? '\n\n(Only the start is shown.)' : '');
  }

  @override
  Widget build(BuildContext context) => ColoredBox(
    color: c('ground'),
    child: FutureBuilder(
      future: _text,
      builder: (_, s) => s.hasError ? Center(child: Text('${s.error}')) : !s.hasData ? const Center(child: CircularProgressIndicator()) : SafeArea(child: SingleChildScrollView(padding: const EdgeInsets.fromLTRB(16, 70, 16, 24), child: SelectableText(s.data!, style: const TextStyle(fontSize: 14, height: 1.45)))),
    ),
  );
}
