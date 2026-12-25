import 'dart:ui' as ui;

import 'package:flutter/foundation.dart';
import 'package:material_ui/material_ui.dart';

import '../core/conn.dart';
import '../core/files.dart';
import '../core/models.dart';
import '../core/store.dart';
import 'art.dart';
import 'look.dart';
import 'panes.dart';

/// A thumbnail made on this phone (MainActivity.kt).
class NativeThumb extends ImageProvider<NativeThumb> {
  const NativeThumb(this.path, this.stamp, this.size);
  final String path;
  final int stamp, size;
  @override
  Future<NativeThumb> obtainKey(ImageConfiguration configuration) => SynchronousFuture(this);
  @override
  ImageStreamCompleter loadImage(NativeThumb key, ImageDecoderCallback decode) => MultiFrameImageStreamCompleter(codec: _load(decode), scale: 1);
  Future<ui.Codec> _load(ImageDecoderCallback decode) async {
    final b = await Native.thumb(path, size);
    if (b == null) throw Problem('No thumbnail.');
    return decode(await ui.ImmutableBuffer.fromUint8List(b));
  }

  @override
  bool operator ==(Object other) => other is NativeThumb && other.path == path && other.stamp == stamp && other.size == size;
  @override
  int get hashCode => Object.hash(path, stamp, size);
}

bool onThisPhone(String path) => Store.I.mine(path) && Conn.I.api is! PretendsPhone;

const _covers = {'cbz', 'cbr', 'cb7', 'cbt', 'epub'}, _pages = {'pdf', 'docx', 'docm', 'dotx', 'xlsx', 'xlsm', 'pptx', 'pptm', 'ppsx', 'odt', 'ods', 'odp', 'doc', 'xls', 'ppt', 'txt', 'md', 'log', 'csv', 'json', 'xml', 'ini', 'cfg', 'srt', 'ass', 'html', 'htm'};

/// Files with a picture to show. Pages of documents need some size to be worth it, as on the PC; in a list they keep their icon.
bool hasPicture(Entry e, double size) {
  if (e.isDir) return false;
  if (e.kind == 'picture' || e.kind == 'video') return true;
  if (e.path.startsWith('usb://')) return false;
  if (Store.I.mine(e.path)) return e.ext == 'cbz' || e.ext == 'cbr' || e.ext == 'epub' || e.ext == 'pdf' && size > 60;
  return !P.remote(e.path) && (_covers.contains(e.ext) || size > 60 && _pages.contains(e.ext));
}

/// What shape a file's picture has: how tall beside its longest side, and the most pixels it has if it's a tiny one.
/// Kept when the picture itself is dropped, so rows don't change height again.
class Shape {
  const Shape(this.high, this.most);
  final double high;
  final int? most;
  static final _all = <String, Shape>{};
  static String _k(Entry e) => '${e.path}|${e.modified.millisecondsSinceEpoch}|${e.size}';
  static Shape? of(Entry e) => _all[_k(e)];
  static bool put(Entry e, Shape s) {
    final old = _all[_k(e)];
    if (old != null && (old.high - s.high).abs() < .02 && old.most == s.most) return false;
    if (_all.length > 100000) _all.clear();
    _all[_k(e)] = s;
    return true;
  }

  double height(double size, double dpr) => most == null ? size * high : high * (most! / dpr).clamp(size < 48 ? size : 48, size);
}

/// A file's thumbnail as sharp as the screen can show it, or its icon.
class FileThumb extends StatefulWidget {
  const FileThumb(this.e, {super.key, this.size = 40, this.bottom = false, this.shaped});
  final Entry e;
  final double size;
  final bool bottom;

  /// The picture's shape has just become known, or changed.
  final VoidCallback? shaped;
  @override
  State<FileThumb> createState() => _FileThumbState();
}

class _FileThumbState extends State<FileThumb> {
  ImageStream? _stream;
  ImageInfo? _info;
  ImageProvider? _asked;
  late final _listener = ImageStreamListener(_got, onError: (_, _) => _none());
  late final _here = DisposableBuildContext<State<FileThumb>>(this);
  int _px = 0;

  void _ask() {
    final e = widget.e, api = Conn.I.api, want = widget.size * MediaQuery.devicePixelRatioOf(context);
    _px = const [128, 256, 384, 512, 768, 1024].firstWhere((s) => s >= want - 1, orElse: () => 1024);
    final p = !hasPicture(e, widget.size) ? null : onThisPhone(e.path) ? NativeThumb(PhoneFiles.real(P.rest(e.path)), e.modified.millisecondsSinceEpoch, _px) : api?.thumb(e, _px);
    if (p == _asked) return;
    _asked = p;
    _stream?.removeListener(_listener);
    _stream = p == null ? null : (ScrollAwareImageProvider(context: _here, imageProvider: p).resolve(createLocalImageConfiguration(context))..addListener(_listener));
  }

  void _got(ImageInfo i, bool now) {
    final w = i.image.width, h = i.image.height, m = w > h ? w : h;
    final changed = Shape.put(widget.e, Shape(h / m, m < _px * .97 ? m : null));
    void set() {
      _info?.dispose();
      _info = i;
    }
    now ? set() : setState(set);
    if (changed) widget.shaped?.call();
  }

  void _none() {
    if (!mounted) return;
    if (Shape.put(widget.e, Shape(Art.high(widget.e), null))) widget.shaped?.call();
  }

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    _ask();
  }

  @override
  void didUpdateWidget(FileThumb old) {
    super.didUpdateWidget(old);
    if (old.e.path != widget.e.path) {
      _info?.dispose();
      _info = null;
    }
    _ask();
  }

  @override
  void dispose() {
    _stream?.removeListener(_listener);
    _info?.dispose();
    _here.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final e = widget.e, i = _info?.image, big = widget.size > 60, at = widget.bottom ? Alignment.bottomCenter : Alignment.center;
    if (i == null) return ListenableBuilder(listenable: Store.I, builder: (_, _) => FileIcon(e, bottom: widget.bottom));
    final small = i.width < i.height ? i.height < _px * .97 : i.width < _px * .97;
    return Stack(fit: StackFit.expand, children: [
      RawImage(image: i, fit: small ? BoxFit.scaleDown : BoxFit.contain, scale: small ? MediaQuery.devicePixelRatioOf(context) : 1, alignment: at, filterQuality: FilterQuality.medium),
      if (e.kind == 'video') Center(child: Container(padding: const EdgeInsets.all(2), decoration: const BoxDecoration(color: Color(0x99000000), shape: BoxShape.circle), child: Icon(Icons.play_arrow_rounded, color: Colors.white, size: big ? 28 : 16))),
      if (big && _covers.contains(e.ext)) CustomPaint(painter: _Tag(e.ext, i.width / i.height, widget.bottom)),
    ]);
  }
}

class _Tag extends CustomPainter {
  const _Tag(this.ext, this.ratio, this.bottom);
  final String ext;
  final double ratio;
  final bool bottom;
  @override
  void paint(Canvas canvas, Size size) {
    final s = applyBoxFit(BoxFit.contain, Size(ratio, 1), size).destination;
    Art.tag(canvas, ext, (bottom ? Alignment.bottomCenter : Alignment.center).inscribe(s, Offset.zero & size));
  }

  @override
  bool shouldRepaint(_Tag old) => old.ext != ext || old.ratio != ratio;
}

/// A file's icon, as the PC draws it.
class FileIcon extends StatelessWidget {
  const FileIcon(this.e, {super.key, this.bottom = false});
  final Entry e;
  final bool bottom;
  @override
  Widget build(BuildContext context) => e.isDir || Art.isZip(e) || Art.isPage(e)
      ? CustomPaint(size: Size.infinite, painter: _Art(e, bottom, Art.folderColour()))
      : LayoutBuilder(builder: (_, b) => Align(alignment: bottom ? Alignment.bottomCenter : Alignment.center, child: Icon(iconOf(e.kind), color: colourOf(e.kind), size: b.biggest.shortestSide * .84)));
}

class _Art extends CustomPainter {
  const _Art(this.e, this.bottom, this.colour);
  final Entry e;
  final bool bottom;
  final Color colour;
  @override
  void paint(Canvas canvas, Size size) => Art.draw(canvas, e, Offset.zero & size, bottom: bottom);
  @override
  bool shouldRepaint(_Art old) => old.e.path != e.path || old.e.full != e.full || old.bottom != bottom || old.colour != colour;
}
