import 'dart:async';

import 'package:flutter/services.dart';
import 'package:material_ui/material_ui.dart';

import '../core/conn.dart';
import '../core/store.dart';
import 'look.dart';
import 'panes.dart';

/// Finds the PC on the Wi-Fi and pairs with the code it shows.
class PairPage extends StatefulWidget {
  const PairPage({super.key, this.found});
  final List<(Map, String)>? found;
  @override
  State<PairPage> createState() => _PairPageState();
}

class _PairPageState extends State<PairPage> {
  final _code = TextEditingController(), _addr = TextEditingController();
  List<(Map, String)> _pcs = [];
  (Map, String)? _pc;
  bool _looking = true, _byHand = false, _busy = false;
  String? _bad;
  @override
  void initState() {
    super.initState();
    if (widget.found != null) {
      _pcs = widget.found!;
      _pc = _pcs.firstOrNull;
      _looking = false;
    } else {
      unawaited(_look());
    }
  }

  @override
  void dispose() {
    _code.dispose();
    _addr.dispose();
    super.dispose();
  }

  Future<void> _look() async {
    setState(() => _looking = true);
    final l = await Conn.discover();
    if (!mounted) return;
    setState(() {
      _pcs = l;
      _pc = l.length == 1 ? l.first : null;
      _looking = false;
    });
  }

  Future<void> _go() async {
    var ip = _pc?.$2 ?? '', port = (_pc?.$1['port'] as num?)?.toInt() ?? 47851;
    if (_byHand) {
      final a = _addr.text.trim().replaceFirst('http://', '').split(':');
      ip = a[0];
      port = a.length > 1 ? int.tryParse(a[1]) ?? port : port;
    }
    setState(() {
      _busy = true;
      _bad = null;
    });
    final was = Store.I.me, bad = await Conn.I.pair(ip, port, _code.text.replaceAll(' ', ''));
    if (!mounted) return;
    if (bad == null) {
      Panes.I.renamePhone(was, Store.I.me);
      if (Panes.I.list.length == 1 && Panes.I.now.mine) Panes.I.add('pc:');
      await Native.askNotify().catchError((_) {});
      say('Paired with ${Store.I.link!.name}.');
      if (mounted) Navigator.pop(context);
    } else {
      setState(() {
        _bad = bad;
        _busy = false;
      });
    }
  }

  @override
  Widget build(BuildContext context) => Scaffold(
    appBar: AppBar(title: const Text('Pair with the PC', style: TextStyle(fontSize: 18, fontWeight: FontWeight.w600))),
    body: SafeArea(
      child: Center(
        child: ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 520),
          child: ListView(padding: const EdgeInsets.all(20), children: [
            const Text('1.  On the PC, open Orbit, then Settings, then Phone. It shows a code.'),
            const SizedBox(height: 8),
            Text('The phone and the PC need to be on the same home network. If Windows asks about the firewall, allow private networks.', style: sec()),
            const SizedBox(height: 20),
            const Text('2.  Choose the PC.'),
            const SizedBox(height: 8),
            if (_looking) const Padding(padding: EdgeInsets.symmetric(vertical: 12), child: LinearProgressIndicator()),
            if (!_byHand)
              for (final p in _pcs)
                Card(
                  color: p == _pc ? c('select') : c('card'),
                  child: ListTile(leading: const Icon(Icons.computer), title: Text('${p.$1['name']}'), subtitle: Text(p.$2, style: sec()), trailing: p == _pc ? Icon(Icons.check, color: c('accent')) : null, onTap: () => setState(() => _pc = p)),
                ),
            if (!_looking && _pcs.isEmpty && !_byHand) Text("No PC with Orbit open was found. Check it's open, or type its address from the same page.", style: sec(14)),
            if (_byHand) TextField(controller: _addr, decoration: const InputDecoration(labelText: 'Address', hintText: '192.168.0.12:47851'), onChanged: (_) => setState(() {})),
            Row(children: [
              if (!_byHand) TextButton(onPressed: _looking ? null : _look, child: const Text('Look again')),
              TextButton(onPressed: () => setState(() => _byHand = !_byHand), child: Text(_byHand ? 'Find it for me' : 'Type the address')),
            ]),
            const SizedBox(height: 16),
            const Text('3.  Type the code.'),
            const SizedBox(height: 8),
            TextField(controller: _code, keyboardType: TextInputType.number, textAlign: TextAlign.center, style: const TextStyle(fontSize: 28, letterSpacing: 6, fontWeight: FontWeight.w600), inputFormatters: [FilteringTextInputFormatter.allow(RegExp('[0-9 ]')), LengthLimitingTextInputFormatter(7)], decoration: const InputDecoration(hintText: '000 000'), onChanged: (_) => setState(() {})),
            if (_bad != null) Padding(padding: const EdgeInsets.only(top: 12), child: Text(_bad!, style: TextStyle(color: c('bad')))),
            const SizedBox(height: 20),
            SizedBox(height: 48, child: FilledButton(onPressed: _busy || _code.text.replaceAll(' ', '').length != 6 || (_byHand ? _addr.text.trim().isEmpty : _pc == null) ? null : _go, child: Text(_busy ? 'Pairing…' : 'Pair'))),
          ]),
        ),
      ),
    ),
  );
}
