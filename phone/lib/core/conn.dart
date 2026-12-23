import 'dart:async';
import 'dart:convert';
import 'dart:io';

import 'package:flutter/foundation.dart';

import 'api.dart';
import 'files.dart';
import 'models.dart';
import 'store.dart';

enum Link { none, connecting, on, off, unpaired }

/// The link to Orbit on the PC: whether it's there, what it's doing, and when lists need reading again.
class Conn extends ChangeNotifier {
  Conn._();
  static final I = Conn._();
  Api? api;
  Link link = Link.none;
  PcState? state;
  String error = '';
  Timer? _timer;
  bool _busy = false, background = false, _service = false;
  DateTime _looked = DateTime(2000);

  /// Goes up when files changed somewhere.
  final changes = ValueNotifier(0);
  bool get on => link == Link.on;
  String get pc => state?.name ?? Store.I.link?.name ?? 'PC';

  void useApi(Api a, PcState s) {
    api = a;
    state = s;
    link = Link.on;
    notifyListeners();
  }

  void start() {
    _timer?.cancel();
    final l = Store.I.link;
    api = l == null ? null : HttpApi(l.base, l.token);
    link = l == null ? Link.none : Link.connecting;
    state = null;
    notifyListeners();
    if (l != null) unawaited(check());
  }

  void wake() {
    background = false;
    if (Store.I.link != null) unawaited(check());
  }

  void sleep() {
    background = true;
    if (!_service) _timer?.cancel();
  }

  Future<void> check() async {
    final a = api;
    if (a is! HttpApi || _busy) return;
    _busy = true;
    try {
      final s = await a.state(), old = state;
      final back = link != Link.on;
      state = s;
      link = Link.on;
      error = '';
      if (old != null && old.gen != s.gen || back) changes.value++;
    } on Problem catch (e) {
      error = e.message;
      link = e.status == 401 ? Link.unpaired : Link.off;
      if (link == Link.off) unawaited(_find());
    } catch (e) {
      error = '$e';
      link = Link.off;
    } finally {
      _busy = false;
      await _keep();
      notifyListeners();
      _timer?.cancel();
      final job = state?.job != null && on;
      if (!background || _service) _timer = Timer(Duration(milliseconds: background ? 10000 : job ? 700 : 2500), check);
    }
  }

  /// Keeps going with the screen off while something runs, or always when that's switched on.
  Future<void> _keep() async {
    final job = on && (state?.job != null || state!.queued > 0), want = job || (on && Store.I.get('stay', false)) || PhoneServer.I.active > 0;
    if (want == _service || (want && background)) return;
    try {
      await Native.link(want, job ? 'Transferring with $pc' : 'Connected to $pc');
      _service = want;
    } catch (_) {}
  }

  /// The router gave the PC a new address: look for it by its id.
  Future<void> _find() async {
    final l = Store.I.link;
    if (l == null || DateTime.now().difference(_looked).inSeconds < 15) return;
    _looked = DateTime.now();
    for (final f in await discover()) {
      if (f.$1['id'] == l.id && (f.$2 != l.ip || f.$1['port'] != l.port)) {
        l.ip = f.$2;
        l.port = (f.$1['port'] as num).toInt();
        Store.I.save();
        api = HttpApi(l.base, l.token);
        unawaited(check());
      }
    }
  }

  /// PCs on this Wi-Fi with Orbit open.
  static Future<List<(Map, String ip)>> discover() async {
    final found = <String, (Map, String)>{};
    RawDatagramSocket? s;
    try {
      s = await RawDatagramSocket.bind(InternetAddress.anyIPv4, 0);
      s.broadcastEnabled = true;
      final sub = s.listen((_) {
        final d = s?.receive();
        if (d == null) return;
        try {
          final m = jsonDecode(utf8.decode(d.data)) as Map;
          if (m['app'] == 'orbit') found['${m['id']}'] = (m, d.address.address);
        } catch (_) {}
      });
      for (var i = 0; i < 3; i++) {
        s.send(utf8.encode('ORBIT?'), InternetAddress('255.255.255.255'), 47850);
        await Future<void>.delayed(const Duration(milliseconds: 500));
      }
      await sub.cancel();
    } catch (_) {
    } finally {
      s?.close();
    }
    return found.values.toList();
  }

  /// Null when it worked, or what went wrong.
  Future<String?> pair(String ip, int port, String code) async {
    try {
      final m = await HttpApi('http://$ip:$port', '').call('POST', '/api/pair', body: {'code': code, 'device': Native.device, 'key': Store.I.key, 'port': PhoneServer.I.port}) as Map;
      Store.I.link = PcLink(id: '${m['id']}', name: '${m['name']}', ip: ip, port: port, token: '${m['token']}', phoneId: '${m['phoneId']}');
      Store.I.save();
      start();
      return null;
    } on Problem catch (e) {
      return e.message;
    }
  }

  Future<void> unpair() async {
    try {
      await api?.forgetMe();
    } catch (_) {}
    Store.I.link = null;
    Store.I.save();
    start();
  }
}
