import 'dart:async';

import 'package:material_ui/material_ui.dart';

import '../core/app_updater.dart';
import '../core/conn.dart';
import '../core/models.dart';
import '../core/store.dart';
import '../core/version.dart';
import 'look.dart';
import 'sheets.dart';

class SettingsPage extends StatelessWidget {
  const SettingsPage({super.key});
  @override
  Widget build(BuildContext context) => Scaffold(
    appBar: AppBar(title: const Text('Settings', style: TextStyle(fontSize: 18, fontWeight: FontWeight.w600))),
    body: ListenableBuilder(listenable: Listenable.merge([Conn.I, Store.I, Look.I, AppUpdater.I]), builder: (_, _) {
      final s = Conn.I.state?.settings ?? {}, on = Conn.I.on, l = Store.I.link;
      Widget box(String t, String sub, bool v, void Function(bool)? f) => SwitchListTile(title: Text(t, style: const TextStyle(fontSize: 15)), subtitle: Text(sub, style: sec()), value: v, onChanged: f);
      void set(Map<String, Object?> m) => tryIt(() async {
        await Conn.I.api!.settings(m);
        await Conn.I.check();
      });
      return ListView(padding: const EdgeInsets.only(bottom: 30), children: [
        head('PC'),
        if (l == null && Conn.I.api == null)
          ListTile(leading: Icon(Icons.link, color: c('accent')), title: const Text('Pair with the PC'), onTap: () => openPairing(context))
        else
          ListTile(
            leading: Icon(on ? Icons.computer : Icons.cloud_off, color: on ? c('good') : c('warn')),
            title: Text(Conn.I.pc),
            subtitle: Text(on ? 'Connected${l == null ? '' : ' at ${l.ip}'}, Orbit ${Conn.I.state!.version}' : Conn.I.link == Link.unpaired ? 'The PC has forgotten this phone. Pair again.' : Conn.I.link == Link.connecting ? 'Connecting…' : Conn.I.error, style: sec()),
            trailing: TextButton(onPressed: () => Conn.I.link == Link.unpaired ? openPairing(context) : _forget(context), child: Text(Conn.I.link == Link.unpaired ? 'Pair' : 'Forget')),
          ),
        box('Stay connected in the background', 'The PC can browse this phone even with Orbit closed. Shows a notification and uses some battery.', Store.I.get('stay', false), (v) {
          Store.I.set('stay', v);
          if (v) unawaited(Native.askNotify().catchError((_) {}));
          unawaited(Conn.I.check());
        }),
        head('Transfers (kept on the PC)'),
        box('Full check', "Reads every copy back before the original is removed. Slower, but catches damage a size check can't.", s['fullCheck'] == true, on ? (v) => set({'fullCheck': v}) : null),
        box('Remove folders left empty', 'After everything in a folder has been moved out', s['cleanFolders'] == true, on ? (v) => set({'cleanFolders': v}) : null),
        box('Speed limit', s['limitOn'] == true ? 'At most ${(s['limitMb'] as num?)?.round() ?? 20} MB/s' : 'Off', s['limitOn'] == true, on ? (v) => set({'limitOn': v}) : null),
        if (s['limitOn'] == true && on) _Limit((s['limitMb'] as num?)?.toDouble() ?? 20, (v) => set({'limitMb': v})),
        head('Appearance'),
        const ThemePicker(),
        box('Yellow folders', "Like File Explorer. Off uses the theme's folder colour.", Store.I.get('yellow', true), (v) => Store.I.set('yellow', v)),
        ListTile(leading: const Icon(Icons.palette_outlined), title: const Text('Change any colour'), onTap: () => Navigator.push(context, MaterialPageRoute<void>(builder: (_) => const ColoursPage()))),
        Padding(padding: const EdgeInsets.symmetric(horizontal: 16), child: Row(children: [const Text('Text size'), Expanded(child: Slider(min: .8, max: 1.4, divisions: 12, value: Look.I.scale.clamp(.8, 1.4), onChanged: Look.I.size)), Text('${(Look.I.scale * 100).round()}%', style: sec())])),
        head('Updates'),
        const UpdateCard(),
        head('About'),
        ListTile(dense: true, title: Text('Orbit $appVersion'), subtitle: Text('Settings are kept in the app and go when it\'s uninstalled. Your files are never stored in it.', style: sec())),
      ]);
    }),
  );
  Future<void> _forget(BuildContext x) async {
    if (await ask(x, 'Forget ${Conn.I.pc}?', 'You can pair again any time with a new code.', 'Forget')) await Conn.I.unpair();
  }
}

class _Limit extends StatefulWidget {
  const _Limit(this.v, this.done);
  final double v;
  final void Function(double) done;
  @override
  State<_Limit> createState() => _LimitState();
}

class _LimitState extends State<_Limit> {
  late double _v = widget.v;
  @override
  Widget build(BuildContext context) => Padding(padding: const EdgeInsets.symmetric(horizontal: 12), child: Row(children: [Expanded(child: Slider(min: 1, max: 200, value: _v.clamp(1, 200), onChanged: (v) => setState(() => _v = v), onChangeEnd: (v) => widget.done(v.roundToDouble()))), Text('${_v.round()} MB/s', style: sec())]));
}

class ThemePicker extends StatelessWidget {
  const ThemePicker({super.key});
  @override
  Widget build(BuildContext context) => SizedBox(
    height: 92,
    child: ListView(scrollDirection: Axis.horizontal, padding: const EdgeInsets.symmetric(horizontal: 12), children: [
      for (final e in {...Look.builtIn, ...Look.I.saved}.entries)
        Padding(
          padding: const EdgeInsets.all(4),
          child: InkWell(
            borderRadius: BorderRadius.circular(8),
            onTap: () => Look.I.use(e.key),
            onLongPress: Look.builtIn.containsKey(e.key) ? null : () async {
              if (await ask(context, 'Delete ${e.key}?', 'Only this theme goes.', 'Delete')) Look.I.remove(e.key);
            },
            child: Container(
              width: 118,
              padding: const EdgeInsets.all(8),
              decoration: BoxDecoration(color: c('card'), borderRadius: BorderRadius.circular(8), border: Border.all(color: Look.I.name == e.key ? c('accent') : c('line'), width: Look.I.name == e.key ? 2 : 1)),
              child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                Expanded(child: ClipRRect(borderRadius: BorderRadius.circular(4), child: Row(children: [for (final k in ['ground', 'bar', 'accent', 'folder', 'picture', 'video']) Expanded(child: Container(color: Color(e.value[k]!)))]))),
                const SizedBox(height: 6),
                Text(e.key, style: const TextStyle(fontSize: 13), overflow: TextOverflow.ellipsis),
              ]),
            ),
          ),
        ),
    ]),
  );
}

class ColoursPage extends StatelessWidget {
  const ColoursPage({super.key});
  @override
  Widget build(BuildContext context) => ListenableBuilder(listenable: Look.I, builder: (_, _) => Scaffold(
    appBar: AppBar(
      title: const Text('Colours', style: TextStyle(fontSize: 18, fontWeight: FontWeight.w600)),
      actions: [
        TextButton(onPressed: () => Look.I.use(Look.I.name), child: const Text('Reset')),
        TextButton(
          onPressed: () async {
            final n = await askText(context, 'Save as my theme', Look.builtIn.containsKey(Look.I.name) ? 'My theme' : Look.I.name, 'Save');
            if (n == null) return;
            if (Look.builtIn.containsKey(n)) return say('That name belongs to a built-in theme. Pick another.');
            Look.I.saveAs(n);
            say('Saved $n.');
          },
          child: const Text('Save as'),
        ),
      ],
    ),
    body: ListView(children: [
      for (final e in Look.parts.entries)
        ListTile(
          title: Text(e.value, style: const TextStyle(fontSize: 15)),
          trailing: Container(width: 44, height: 28, decoration: BoxDecoration(color: c(e.key), borderRadius: BorderRadius.circular(6), border: Border.all(color: c('sec')))),
          subtitle: Text('#${(c(e.key).toARGB32() & 0xffffff).toRadixString(16).padLeft(6, '0')}', style: sec(12)),
          onTap: () => sheet<void>(context, (_) => _Picker(e.key, e.value)),
        ),
    ]),
  ));
}

class _Picker extends StatefulWidget {
  const _Picker(this.k, this.name);
  final String k, name;
  @override
  State<_Picker> createState() => _PickerState();
}

class _PickerState extends State<_Picker> {
  late HSVColor _h = HSVColor.fromColor(c(widget.k));
  late final _t = TextEditingController(text: _hex);
  String get _hex => (_h.toColor().toARGB32() & 0xffffff).toRadixString(16).padLeft(6, '0');
  @override
  void dispose() {
    _t.dispose();
    super.dispose();
  }

  void _set(HSVColor h, {bool typed = false}) {
    setState(() => _h = h);
    if (!typed) _t.text = _hex;
    Look.I.set(widget.k, h.toColor());
  }

  Widget _bar(String n, double v, double max, List<Color> g, void Function(double) f) => Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
    Text(n, style: sec(12)),
    Stack(alignment: Alignment.center, children: [
      Container(height: 14, margin: const EdgeInsets.symmetric(horizontal: 22), decoration: BoxDecoration(borderRadius: BorderRadius.circular(7), gradient: LinearGradient(colors: g))),
      SliderTheme(data: SliderThemeData(trackHeight: 14, activeTrackColor: Colors.transparent, inactiveTrackColor: Colors.transparent, thumbColor: Colors.white), child: Slider(value: v, max: max, onChanged: f)),
    ]),
  ]);
  @override
  Widget build(BuildContext context) => SingleChildScrollView(
    padding: const EdgeInsets.fromLTRB(20, 0, 20, 20),
    child: Column(mainAxisSize: MainAxisSize.min, children: [
      Row(children: [
        Expanded(child: Text(widget.name, style: const TextStyle(fontSize: 18, fontWeight: FontWeight.w600))),
        Container(width: 40, height: 40, decoration: BoxDecoration(color: _h.toColor(), borderRadius: BorderRadius.circular(8), border: Border.all(color: c('sec')))),
        const SizedBox(width: 10),
        SizedBox(width: 110, child: TextField(controller: _t, decoration: const InputDecoration(prefixText: '#'), onChanged: (v) {
          final n = int.tryParse(v.replaceFirst('#', ''), radix: 16);
          if (n != null && v.replaceFirst('#', '').length == 6) _set(HSVColor.fromColor(Color(0xff000000 | n)), typed: true);
        })),
      ]),
      const SizedBox(height: 14),
      _bar('Colour', _h.hue, 360, [for (var i = 0; i <= 6; i++) HSVColor.fromAHSV(1, i * 60 % 360, 1, 1).toColor()], (v) => _set(_h.withHue(v % 360))),
      _bar('Strength', _h.saturation, 1, [_h.withSaturation(0).toColor(), _h.withSaturation(1).toColor()], (v) => _set(_h.withSaturation(v))),
      _bar('Brightness', _h.value, 1, [Colors.black, _h.withValue(1).toColor()], (v) => _set(_h.withValue(v))),
    ]),
  );
}

/// Checks, downloads (with a bar, percentage, time gone and time left) and opens Android's installer.
class UpdateCard extends StatelessWidget {
  const UpdateCard({super.key});

  /// When the installer can't be opened, the reason is shown and Install stays, as the download is still there and checked.
  static Future<void> _install() async {
    final u = AppUpdater.I;
    if (!await u.install() && u.phase == UpdatePhase.failed) u.phase = UpdatePhase.ready;
  }

  @override
  Widget build(BuildContext context) => ListenableBuilder(listenable: AppUpdater.I, builder: (_, _) {
    final u = AppUpdater.I, r = u.latest, f = u.fraction;
    return Padding(
      padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 6),
      child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
        Text(u.checking ? 'Looking for a newer version…' : u.available ? 'Orbit ${r!.version} is out. This is $appVersion.' : u.checkError ?? (u.checkedAt != null ? 'This is the newest version ($appVersion).' : 'This is Orbit $appVersion.')),
        if (u.available && r!.notes.isNotEmpty && !u.busy) Padding(padding: const EdgeInsets.only(top: 6), child: Text(r.notes, style: sec(), maxLines: 10, overflow: TextOverflow.ellipsis)),
        if (u.phase == UpdatePhase.downloading) ...[
          const SizedBox(height: 10),
          Row(children: [Expanded(child: ClipRRect(borderRadius: BorderRadius.circular(4), child: LinearProgressIndicator(value: f, minHeight: 8, backgroundColor: c('line'), color: c('good')))), const SizedBox(width: 12), Text('${((f ?? 0) * 100).floor()}%', style: const TextStyle(fontWeight: FontWeight.w600))]),
          const SizedBox(height: 6),
          Text('${human(u.received)} of ${human(u.total)}  ·  ${human(u.speed)}/s', style: sec()),
          Text('${clock(u.elapsed.inMilliseconds / 1000)} elapsed  ·  ${u.timeLeft == null ? 'working out time left…' : '${clock(u.timeLeft!.inSeconds.toDouble())} left'}', style: sec()),
        ] else if (u.step.isNotEmpty) Padding(padding: const EdgeInsets.only(top: 6), child: Text(u.step, style: sec())),
        if (u.error != null) Padding(padding: const EdgeInsets.only(top: 6), child: Text(u.error!, style: TextStyle(color: c('bad')))),
        const SizedBox(height: 10),
        Wrap(spacing: 8, children: [
          if (u.ready) FilledButton(onPressed: _install, child: const Text('Install')),
          if (u.available && !u.ready && !u.busy) FilledButton(onPressed: u.download, child: Text('Download (${human(r!.size)})')),
          if (u.busy) OutlinedButton(onPressed: u.cancel, child: const Text('Stop')),
          if (!u.busy) OutlinedButton(onPressed: u.checking ? null : u.check, child: const Text('Check now')),
        ]),
      ]),
    );
  });
}
