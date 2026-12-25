import 'dart:ui' as ui;

import 'package:flutter/foundation.dart';
import 'package:flutter/painting.dart';
import 'package:orbit/core/api.dart';
import 'package:orbit/core/models.dart';
import 'package:orbit/core/store.dart';
import 'package:orbit/ui/panes.dart';
import 'package:orbit/ui/work_pages.dart';

/// A pretend PC (and phone) for the tests and their pictures.
class Demo implements Api, PretendsPhone, HttpApiLike {
  final calls = <String>[];
  final pics = <int, ui.Image>{};
  static final _d = DateTime(2026, 12, 20, 14, 5);
  static const _names = ['castle at dusk', 'blue forest', 'art_10', 'art_2', 'lantern street', 'a very long file name that would never fit in one line of a phone screen', 'rooftops', 'sea of clouds', 'night train', 'orchard', 'snow gate', 'paper cranes'];

  Entry f(String at, String n, int s, [int days = 0]) => Entry(P.join(at, n), n, false, s, _d.subtract(Duration(days: days)));
  Entry d(String at, String n) => Entry(P.join(at, n), n, true, -1, _d);
  @override
  Future<Listing> list(String path, bool flat) async {
    final phone = Store.I.mine(path);
    if (path == P.pc) throw Exception("This PC isn't a folder"); // as it is on Windows
    if (path.endsWith('Empty')) return Listing(path, '', []);
    if (path.endsWith('Gone')) throw Exception('gone');
    return Listing(path, P.name(path), [
      if (!flat) ...[d(path, phone ? 'Camera' : 'Sort'), d(path, phone ? 'Screenshots' : 'Wallpapers')],
      for (final (i, n) in _names.indexed) if (phone || i.isEven || i == 3) f(path, '$n.${i % 5 == 4 ? 'mp4' : 'png'}', (i + 1) * (phone || i != 2 ? 734003 : 1200000), i * 3),
      f(path, 'notes.txt', 1200, 4),
      f(path, 'volume 1.cbz', 88 << 20, 8),
      f(path, 'backup.zip', 88 << 20, 8),
      f(path, 'letter.docx', 90000, 8),
      f(path, 'setup.xyz', 90000, 8),
      Entry(P.join(path, 'Nothing in it'), 'Nothing in it', true, -1, _d, full: false),
      Entry(P.join(path, '.hidden'), '.hidden', false, 3, _d, hidden: true),
    ], free: 812 << 30);
  }

  @override
  Future<PcState> state() async => st();
  static PcState st({bool job = false, bool ask = false}) {
    Map e(String p, int s, int m) => {'p': p, 'n': P.name(p), 'd': false, 's': s, 'm': _d.add(Duration(minutes: m)).millisecondsSinceEpoch};
    return PcState({
      'version': '1.0.0', 'name': 'IDEAPAD', 'gen': 1, 'queued': job ? 1 : 0, 'settings': {'fullCheck': false, 'cleanFolders': false, 'limitOn': true, 'limitMb': 40},
      if (job || ask) 'job': {'id': 'a', 'title': 'Moving 1,204 files to Sort', 'state': 'Running', 'current': 'blue forest.png', 'note': '', 'files': 1204, 'filesDone': 512, 'bytes': 9 << 30, 'bytesDone': 4 << 30, 'fraction': .447, 'speed': 38.2e6, 'elapsed': 113.0, 'left': 141.0, 'quiet': 0, 'problems': 2},
      if (ask) 'question': {'id': 'q', 'kind': 'conflicts', 'text': '', 'move': true, 'count': 2, 'conflicts': [{'i': 0, 'from': e('wifi://me/DCIM/rooftops.png', 4200000, 0), 'to': e(r'E:\Pictures\rooftops.png', 3100000, 90)}, {'i': 1, 'from': e('wifi://me/DCIM/night train.mp4', 98000000, 5), 'to': e(r'E:\Pictures\night train.mp4', 98000000, 0)}]},
    });
  }

  @override
  Future<Places> places() async => Places(pinned: [Place(r'E:\Pictures\IMGs\Sort', 'Sort')], folders: [Place(r'C:\Users\me\Desktop', 'Desktop'), Place(r'C:\Users\me\Downloads', 'Downloads')], drives: [Place(r'C:\', 'Windows (C:)', free: 40 << 30, total: 476 << 30), Place(r'E:\', 'Art (E:)', free: 812 << 30, total: 1863 << 30)], phones: [Place('usb://honor', 'Magic V3 (cable)')]);
  @override
  Future<void> op(String kind, List<String> sources, [String? dest]) async => calls.add('$kind ${sources.length} ${dest ?? ''}'.trim());
  @override
  Future<void> job(String what) async => calls.add('job $what');
  @override
  Future<void> answer(String id, Map<int, String> each, String rest, {bool stop = false}) async => calls.add('answer $id $each $rest $stop');
  @override
  Future<void> mkdir(String at, String name) async => calls.add('mkdir $name');
  @override
  Future<void> rename(String path, String name) async => calls.add('rename $name');
  @override
  Future<Map> bulk(List<String> paths, Map<String, Object?> rules, bool go) async => go ? {'done': paths.length, 'failed': <Map>[]} : {'items': [for (final (i, p) in paths.indexed) {'old': P.name(p), 'name': '${rules['newName']}' == '' ? P.name(p) : '${rules['newName']}'.replaceAll('#', '00${i + 1}'), 'problem': null}]};
  static Map _rec(String id, String what, String kind, int hours, {int failed = 0, bool undone = false}) => {'id': id, 'what': what, 'kind': kind, 'started': DateTime.now().subtract(Duration(hours: hours)).millisecondsSinceEpoch, 'seconds': 95.0, 'bytes': 4 << 30, 'skipped': 0, 'failed': failed, 'unfinished': false, 'undone': undone, 'dest': r'E:\Pictures\IMGs\Sort', 'by': 'Magic V3'};
  @override
  Future<List<Rec>> history() async => [_rec('1', 'Moved 1,202 items to Sort', 'move', 0, failed: 2), _rec('2', 'Copied 14 items to Magic V3', 'copy', 30), _rec('3', 'Deleted 6 items', 'delete', 54), _rec('4', 'Moved 88 items to Wallpapers', 'move', 55, undone: true)].map(Rec.new).toList();
  @override
  Future<(Rec, List<RecItem>, String)> record(String id) async => (Rec(_rec('1', 'Moved 1,202 items to Sort', 'move', 0, failed: 2)), [
    RecItem({'from': 'wifi://me/DCIM/broken.png', 'to': '', 'outcome': 'Failed', 'reason': "The file is damaged: the phone can't read part of it.", 'fix': null}),
    RecItem({'from': 'wifi://me/DCIM/what?.png', 'to': '', 'outcome': 'Failed', 'reason': "Windows doesn't allow ? in a name.", 'fix': 'what_.png'}),
    RecItem({'from': 'wifi://me/DCIM/art_2.png', 'to': r'E:\Pictures\IMGs\Sort\art_2 (2).png', 'outcome': 'Done'}),
    RecItem({'from': 'wifi://me/DCIM/rooftops.png', 'to': r'E:\Pictures\IMGs\Sort\rooftops.png', 'outcome': 'Done'}),
  ], '');
  @override
  Future<void> recordDo(String id, String what) async => calls.add('$what $id');
  @override
  Future<List<Map>> log() async => [
    {'at': '14:05:12', 'kind': 'good', 'text': 'Moved: rooftops.png'},
    {'at': '14:05:11', 'kind': 'error', 'text': "Skipped broken.png: The file is damaged: the phone can't read part of it."},
    {'at': '14:05:10', 'kind': 'good', 'text': 'Moved: art_2.png'},
    {'at': '14:05:02', 'kind': 'info', 'text': 'Moving 1,204 files to Sort'},
  ];
  @override
  Future<void> settings(Map<String, Object?> s) async => calls.add('settings $s');
  @override
  Future<void> openOnPc(String path) async => calls.add('open $path');
  @override
  Future<void> forgetMe() async {}
  @override
  Uri raw(String path) => Uri.parse('http://127.0.0.1/none');
  @override
  ImageProvider thumb(Entry e, int size) {
    asked.add(size);
    return _Pic(pics, e.name.length % 6);
  }

  final asked = <int>{};
  @override
  ImageProvider image(Entry e) => thumb(e, 0);

  Future<void> paint() async {
    for (var i = 0; i < 6; i++) {
      final r = ui.PictureRecorder(), k = Canvas(r), w = i.isEven ? 300.0 : 200.0, h = i.isEven ? 200.0 : 300.0, a = HSVColor.fromAHSV(1, i * 57.0, .5, .75).toColor();
      k.drawRect(Rect.fromLTWH(0, 0, w, h), Paint()..shader = ui.Gradient.linear(Offset.zero, Offset(w, h), [a, HSVColor.fromAHSV(1, (i * 57 + 80) % 360, .6, .45).toColor()]));
      k.drawCircle(Offset(w * .6, h * .4), 45, Paint()..color = const Color(0x66ffffff));
      pics[i] = await r.endRecording().toImage(w.toInt(), h.toInt());
    }
  }
}

class _Pic extends ImageProvider<_Pic> {
  _Pic(this.all, this.i);
  final Map<int, ui.Image> all;
  final int i;
  @override
  Future<_Pic> obtainKey(ImageConfiguration configuration) => SynchronousFuture(this);
  @override
  ImageStreamCompleter loadImage(_Pic key, ImageDecoderCallback decode) => OneFrameImageStreamCompleter(SynchronousFuture(ImageInfo(image: all[i]!.clone())));
  @override
  bool operator ==(Object other) => other is _Pic && other.i == i;
  @override
  int get hashCode => i;
}

Uint8List bytesOf(ByteData d) => d.buffer.asUint8List();
