import 'dart:async';
import 'dart:convert';
import 'dart:io';

import 'package:flutter/painting.dart';

import 'files.dart';
import 'models.dart';

/// Everything the phone asks Orbit on the PC. [HttpApi] is the real one; the tests use a pretend one.
abstract class Api {
  Future<PcState> state();
  Future<Places> places();
  Future<Listing> list(String path, bool flat);
  Future<void> op(String kind, List<String> sources, [String? dest]);
  Future<void> job(String what);
  Future<void> answer(String id, Map<int, String> each, String rest, {bool stop = false});
  Future<void> mkdir(String at, String name);
  Future<void> rename(String path, String name);
  Future<Map> bulk(List<String> paths, Map<String, Object?> rules, bool go);
  Future<List<Rec>> history();
  Future<(Rec, List<RecItem>, String undo)> record(String id);
  Future<void> recordDo(String id, String what);
  Future<List<Map>> log();
  Future<void> settings(Map<String, Object?> s);
  Future<void> openOnPc(String path);
  Future<void> forgetMe();
  ImageProvider thumb(Entry e, int size);
  ImageProvider image(Entry e);
  Uri raw(String path);
}

class HttpApi implements Api {
  HttpApi(this.base, this.token);
  final String base, token;
  static final _c = HttpClient()
    ..connectionTimeout = const Duration(seconds: 4)
    ..idleTimeout = const Duration(seconds: 15);

  Future<Object?> call(String method, String path, {Object? body, int seconds = 25}) async {
    final t = Duration(seconds: seconds);
    try {
      final q = await _c.openUrl(method, Uri.parse('$base$path')).timeout(t);
      if (token.isNotEmpty) q.headers.set('authorization', 'Bearer $token');
      q.headers.set('x-orbit-port', '${PhoneServer.I.port}');
      if (body != null) {
        q.headers.contentType = ContentType.json;
        q.add(utf8.encode(jsonEncode(body)));
      }
      final r = await q.close().timeout(t), s = await r.transform(utf8.decoder).join().timeout(t), v = s.isEmpty ? null : jsonDecode(s);
      if (r.statusCode >= 400) throw Problem(v is Map ? '${v['error'] ?? 'The PC said no.'}' : 'The PC said no (${r.statusCode}).', 'Other', r.statusCode);
      return v;
    } on Problem {
      rethrow;
    } on TimeoutException {
      throw Problem("The PC didn't answer in time. Is it awake, with Orbit open?", 'DeviceGone', 0);
    } on IOException {
      throw Problem("Can't reach the PC. Open Orbit on it (Tether can do that), and check the phone is on the same Wi-Fi.", 'DeviceGone', 0);
    } on FormatException {
      throw Problem("The PC sent something this app doesn't understand. Update both to the same version.");
    }
  }

  static Future<Map> hello(String base) async => await HttpApi(base, '').call('GET', '/api/hello', seconds: 4) as Map;
  @override
  Future<PcState> state() async => PcState(await call('GET', '/api/state', seconds: 6) as Map);
  @override
  Future<Places> places() async => Places.fromJson(await call('GET', '/api/places') as Map);
  @override
  Future<Listing> list(String path, bool flat) async {
    final m = await call('POST', '/api/list', body: {'path': path, 'flat': flat}, seconds: 120) as Map;
    return Listing(path, m['name'] as String, (m['items'] as List).map((e) => Entry.fromJson(e as Map)).toList(), free: (m['free'] as num?)?.toInt());
  }

  @override
  Future<void> op(String kind, List<String> sources, [String? dest]) => call('POST', '/api/op', body: {'kind': kind, 'sources': sources, 'dest': dest});
  @override
  Future<void> job(String what) => call('POST', '/api/job/$what');
  @override
  Future<void> answer(String id, Map<int, String> each, String rest, {bool stop = false}) => call('POST', '/api/answer', body: {'id': id, 'each': each.map((k, v) => MapEntry('$k', v)), 'rest': rest, 'stop': stop});
  @override
  Future<void> mkdir(String at, String name) => call('POST', '/api/mkdir', body: {'path': at, 'name': name});
  @override
  Future<void> rename(String path, String name) => call('POST', '/api/rename', body: {'path': path, 'name': name});
  @override
  Future<Map> bulk(List<String> paths, Map<String, Object?> rules, bool go) async => await call('POST', '/api/bulk-rename', body: {'paths': paths, 'rules': rules, 'go': go}, seconds: 180) as Map;
  @override
  Future<List<Rec>> history() async => (await call('GET', '/api/history') as List).map((e) => Rec(e as Map)).toList();
  @override
  Future<(Rec, List<RecItem>, String)> record(String id) async {
    final m = await call('GET', '/api/history/$id') as Map;
    return (Rec(m['record'] as Map), (m['items'] as List).map((e) => RecItem(e as Map)).toList(), m['undo'] as String? ?? '');
  }

  @override
  Future<void> recordDo(String id, String what) => call('POST', '/api/history/$id/$what');
  @override
  Future<List<Map>> log() async => (await call('GET', '/api/log') as List).cast<Map>();
  @override
  Future<void> settings(Map<String, Object?> s) => call('POST', '/api/settings', body: s);
  @override
  Future<void> openOnPc(String path) => call('POST', '/api/open', body: {'path': path});
  @override
  Future<void> forgetMe() => call('POST', '/api/forget-me', seconds: 5);
  @override
  Uri raw(String path) => Uri.parse('$base/api/raw?path=${Uri.encodeQueryComponent(path)}&t=$token');
  @override
  ImageProvider thumb(Entry e, int size) => NetworkImage('$base/api/thumb?path=${Uri.encodeQueryComponent(e.path)}&size=$size&v=${e.modified.millisecondsSinceEpoch}', headers: {'authorization': 'Bearer $token'});
  @override
  ImageProvider image(Entry e) => NetworkImage(raw(e.path).toString());
}
