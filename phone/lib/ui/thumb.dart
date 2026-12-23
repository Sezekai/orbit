import 'dart:ui' as ui;

import 'package:flutter/foundation.dart';
import 'package:material_ui/material_ui.dart';

import '../core/conn.dart';
import '../core/files.dart';
import '../core/models.dart';
import '../core/store.dart';
import 'look.dart';
import 'panes.dart';

/// Android's own thumbnail of a file on this phone.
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

class FileThumb extends StatelessWidget {
  const FileThumb(this.e, {super.key, this.size = 40, this.fit = BoxFit.cover});
  final Entry e;
  final double size;
  final BoxFit fit;
  @override
  Widget build(BuildContext context) {
    final icon = Center(child: Icon(iconOf(e.kind), color: colourOf(e.kind), size: size.clamp(20, 56) * (size > 60 ? 1 : .7)));
    if (e.kind != 'picture' && e.kind != 'video') return icon;
    final px = size > 60 ? 320 : 128, api = Conn.I.api;
    final p = onThisPhone(e.path) ? NativeThumb(PhoneFiles.real(P.rest(e.path)), e.modified.millisecondsSinceEpoch, px) : api?.thumb(e, px);
    if (p == null) return icon;
    return Stack(fit: StackFit.expand, children: [
      Image(image: p, fit: fit, gaplessPlayback: true, errorBuilder: (_, _, _) => icon, frameBuilder: (_, child, frame, sync) => frame == null && !sync ? icon : child),
      if (e.kind == 'video') Center(child: Container(padding: const EdgeInsets.all(2), decoration: const BoxDecoration(color: Color(0x99000000), shape: BoxShape.circle), child: Icon(Icons.play_arrow_rounded, color: Colors.white, size: size > 60 ? 28 : 16))),
    ]);
  }
}
