import 'dart:async';
import 'dart:convert';
import 'dart:io';

import 'models.dart';
import 'store.dart';

/// Why something didn't work, in words. [why] matches the PC's reasons.
class Problem implements Exception {
  Problem(this.message, [this.why = 'Other', this.status = 400]);
  final String message, why;
  final int status;
  @override
  String toString() => message;
}

Problem explain(Object e) {
  if (e is Problem) return e;
  if (e is FileSystemException) {
    return switch (e.osError?.errorCode) {
      2 => Problem("It isn't on the phone any more. It may have been moved or deleted.", 'Missing'),
      13 || 1 => Problem("Android won't allow it (access denied).", 'Denied'),
      5 => Problem('The file is damaged: the phone can\'t read part of it.', 'Damaged'),
      28 => Problem("There's no room left on the phone.", 'Space'),
      36 => Problem('The name is too long for the phone.', 'Name'),
      22 => Problem("The name has something in it the phone doesn't allow.", 'Name'),
      17 || 39 => Problem("There's already something with that name there.", 'Name'),
      _ => Problem(e.osError?.message ?? e.message),
    };
  }
  return Problem(e.toString());
}

/// The phone's own files. [rel] is a path below the phone's storage, like DCIM/Camera.
class PhoneFiles {
  static String real(String rel) {
    final parts = rel.split('/').where((s) => s.isNotEmpty).toList();
    if (parts.contains('..') || parts.contains('.') || rel.contains('\x00')) throw Problem('That path isn\'t allowed.', 'Denied', 403);
    return parts.isEmpty ? Native.root : '${Native.root}/${parts.join('/')}';
  }

  static Entry _entry(String path, String name, FileStat s, [bool full = true]) => Entry(path, name, s.type == FileSystemEntityType.directory, s.type == FileSystemEntityType.directory ? -1 : s.size, s.modified, hidden: name.startsWith('.'), full: full);

  static Future<List<Entry>> list(String rel, {String? base, bool flat = false}) async {
    final out = <Entry>[], todo = [rel], clock = Stopwatch()..start();
    while (todo.isNotEmpty) {
      final f = todo.removeLast();
      try {
        final wait = <Future<void>>[];
        await for (final e in Directory(real(f)).list(followLinks: false)) {
          final name = e.path.substring(e.path.lastIndexOf('/') + 1), r = f.isEmpty ? name : '$f/$name';
          if (name.startsWith('~orbit-') && name.endsWith('.part')) continue;
          if (flat && e is Directory) {
            if (!name.startsWith('.')) todo.add(r);
            continue;
          }
          wait.add(e.stat().then((s) async {
            if (s.type == FileSystemEntityType.notFound) return;
            // empty folders are drawn without paper; in a huge folder, looking into each one stops after a moment
            var full = true;
            if (s.type == FileSystemEntityType.directory && clock.elapsedMilliseconds < 400) full = !await Directory(e.path).list(followLinks: false).isEmpty.catchError((_) => false);
            out.add(_entry('${base ?? Store.I.me}/$r', name, s, full));
          }));
          if (wait.length > 200) {
            await Future.wait(wait);
            wait.clear();
          }
        }
        await Future.wait(wait);
      } catch (e) {
        if (f == rel) throw explain(e);
      }
    }
    return out;
  }

  static Future<Entry?> stat(String rel) async {
    final s = await FileStat.stat(real(rel));
    return s.type == FileSystemEntityType.notFound ? null : _entry('${Store.I.me}/$rel', P.name('wifi://x/$rel'), s);
  }

  static Future<void> mkdir(String rel) => _do(() => Directory(real(rel)).create(recursive: true));
  static Future<void> delete(String rel) => _do(() async {
    if (rel.split('/').where((s) => s.isNotEmpty).isEmpty) throw Problem('That can\'t be deleted.', 'Denied');
    final path = real(rel);
    await (await FileSystemEntity.isDirectory(path) ? Directory(path).delete(recursive: true) : File(path).delete());
    Native.scan(path);
  });

  /// Only when it's empty.
  static Future<void> rmdir(String rel) => _do(() async {
    final d = Directory(real(rel));
    if (rel.contains('/') && await d.list().isEmpty) await d.delete();
  });

  /// A change of name or place. It never replaces anything.
  static Future<void> move(String from, String to) => _do(() async {
    final a = real(from), b = real(to);
    if (a.toLowerCase() != b.toLowerCase() && await FileSystemEntity.type(b) != FileSystemEntityType.notFound) throw Problem("There's already something with that name there.", 'Name');
    await (await FileSystemEntity.isDirectory(a) ? Directory(a).rename(b) : File(a).rename(b));
    Native.scan(a);
    Native.scan(b);
  });
  static Future<void> copy(String from, String to) => _do(() async {
    if (await FileSystemEntity.isDirectory(real(from))) {
      await mkdir(to);
      for (final e in await list(from)) {
        await copy('$from/${e.name}', '$to/${e.name}');
      }
    } else {
      await File(real(from)).copy(real(to));
      Native.scan(real(to));
    }
  });
  static Future<void> _do(Future<void> Function() f) async {
    try {
      await f();
    } catch (e) {
      throw explain(e);
    }
  }
}

/// Lets the paired PC browse this phone and take or bring files (see WifiFs.cs on the PC). Only home-network addresses that
/// know this phone's key are answered.
class PhoneServer {
  PhoneServer._();
  static final I = PhoneServer._();
  static const first = 47853;
  HttpServer? _s;
  int port = 0;
  int active = 0;
  DateTime lastAsked = DateTime(2000);

  Future<void> start() async {
    if (_s != null) return;
    for (var p = first; p < first + 8; p++) {
      try {
        _s = await HttpServer.bind(InternetAddress.anyIPv4, p);
        port = p;
        break;
      } catch (_) {}
    }
    _s?.autoCompress = false;
    _s?.listen((r) => unawaited(_answer(r)), onError: (_) {});
  }

  static bool home(InternetAddress a) {
    if (a.isLoopback) return true;
    final b = a.rawAddress;
    return b.length == 4 && (b[0] == 10 || (b[0] == 192 && b[1] == 168) || (b[0] == 172 && b[1] >= 16 && b[1] < 32) || (b[0] == 169 && b[1] == 254));
  }

  Future<void> _json(HttpResponse r, Object? v, [int status = 200]) async {
    r.statusCode = status;
    r.headers.contentType = ContentType.json;
    r.add(utf8.encode(jsonEncode(v)));
    await r.close();
  }

  static Map<String, Object?> _dto(Entry e) => {'n': e.name, 'd': e.isDir, 's': e.size, 'm': e.modified.millisecondsSinceEpoch};
  static bool _same(String a, String b) {
    var d = a.length ^ b.length;
    for (var i = 0; i < a.length && i < b.length; i++) {
      d |= a.codeUnitAt(i) ^ b.codeUnitAt(i);
    }
    return d == 0;
  }

  Future<void> _answer(HttpRequest q) async {
    final r = q.response, u = q.uri.queryParameters;
    active++;
    try {
      final auth = q.headers.value('authorization') ?? '', key = auth.startsWith('Bearer ') ? auth.substring(7) : (u['t'] ?? '');
      if (!home(q.connectionInfo!.remoteAddress) || Store.I.link == null || !_same(key, Store.I.key)) return await _json(r, {'error': "This phone isn't paired with that PC."}, 401);
      if (!Native.access && !await Native.refresh()) return await _json(r, {'error': "Orbit on the phone isn't allowed to see its files yet. Open it on the phone and allow access.", 'why': 'Denied'}, 403);
      lastAsked = DateTime.now();
      final rel = u['path'] ?? '';
      switch (q.uri.path) {
        case '/fs/list':
          await _json(r, (await PhoneFiles.list(rel)).map(_dto).toList());
        case '/fs/stat':
          final e = await PhoneFiles.stat(rel);
          await _json(r, e == null ? null : _dto(e));
        case '/fs/space':
          final (free, total) = await Native.space();
          await _json(r, {'free': free, 'total': total});
        case '/fs/read':
          await _read(q, r, rel, int.tryParse(u['from'] ?? '') ?? 0);
        case '/fs/write' when q.method == 'PUT':
          await _write(q, rel, int.parse(u['size']!), int.tryParse(u['modified'] ?? '') ?? 0);
          await _json(r, {'ok': true});
        case '/fs/hash':
          r.bufferOutput = false;
          final path = PhoneFiles.real(rel);
          final done = Native.hash(path);
          var end = false;
          unawaited(done.then((_) => end = true, onError: (_) => end = true));
          while (!end) {
            await Future.any([done.then<void>((_) {}, onError: (_) {}), Future<void>.delayed(const Duration(milliseconds: 300))]);
            if (!end) r.write('.\n');
          }
          try {
            r.write('${await done}\n');
          } catch (_) {}
          await r.close();
        case '/fs/thumb':
          final b = await Native.thumb(PhoneFiles.real(rel), int.tryParse(u['size'] ?? '') ?? 256);
          if (b == null) return await _json(r, {'error': 'No thumbnail.'}, 404);
          r.headers.contentType = ContentType('image', 'jpeg');
          r.contentLength = b.length;
          r.add(b);
          await r.close();
        case '/fs/mkdir':
          await PhoneFiles.mkdir(rel);
          await _json(r, {'ok': true});
        case '/fs/delete':
          await PhoneFiles.delete(rel);
          await _json(r, {'ok': true});
        case '/fs/rmdir':
          await PhoneFiles.rmdir(rel);
          await _json(r, {'ok': true});
        case '/fs/move':
          await PhoneFiles.move(rel, u['to'] ?? '');
          await _json(r, {'ok': true});
        case '/fs/touch':
          await Native.touch(PhoneFiles.real(rel), int.parse(u['modified']!));
          await _json(r, {'ok': true});
        default:
          await _json(r, {'error': 'The phone doesn\'t know how to do that. Update Orbit on it.'}, 404);
      }
    } catch (e) {
      final p = explain(e);
      try {
        await _json(r, {'error': p.message, 'why': p.why}, p.status);
      } catch (_) {
        // the answer had already begun: break it off, so the PC notices
        try {
          (await r.detachSocket(writeHeaders: false)).destroy();
        } catch (_) {}
      }
    } finally {
      active--;
    }
  }

  Future<void> _read(HttpRequest q, HttpResponse r, String rel, int from) async {
    final f = File(PhoneFiles.real(rel)), size = await f.length();
    var a = from, b = size;
    final range = RegExp(r'bytes=(\d+)-(\d*)').firstMatch(q.headers.value('range') ?? '');
    if (range != null) {
      a = int.parse(range.group(1)!);
      if (range.group(2)!.isNotEmpty) b = int.parse(range.group(2)!) + 1;
      r.statusCode = 206;
      r.headers.set('content-range', 'bytes $a-${b - 1}/$size');
    }
    r.headers.set('accept-ranges', 'bytes');
    r.headers.contentType = ContentType.binary;
    r.contentLength = b - a;
    r.bufferOutput = false;
    if (q.method == 'HEAD') return r.close();
    final h = await f.open();
    try {
      await h.setPosition(a);
      while (a < b) {
        final d = await h.read(b - a > 524288 ? 524288 : b - a);
        if (d.isEmpty) throw Problem('The file ended early.', 'Damaged');
        r.add(d);
        await r.flush();
        a += d.length;
        lastAsked = DateTime.now();
      }
      await r.close();
    } finally {
      await h.close();
    }
  }

  Future<void> _write(HttpRequest q, String rel, int size, int modified) async {
    final path = PhoneFiles.real(rel), f = File(path);
    if (await FileSystemEntity.type(path) != FileSystemEntityType.notFound) throw Problem("There's already something with that name there.", 'Name');
    final out = await f.open(mode: FileMode.write);
    var n = 0;
    try {
      await for (final d in q) {
        await out.writeFrom(d);
        n += d.length;
        lastAsked = DateTime.now();
      }
      await out.flush();
    } finally {
      await out.close();
    }
    if (n != size) {
      try {
        await f.delete();
      } catch (_) {}
      throw Problem('Only part of the file arrived.', 'DeviceGone');
    }
    if (modified > 0) await Native.touch(path, modified).catchError((_) {});
    if (!P.name('wifi://x/$rel').startsWith('~orbit-')) Native.scan(path);
  }
}
