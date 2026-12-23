import 'dart:ui' as ui;

import 'package:flutter/services.dart';
import 'package:material_ui/material_ui.dart';

import '../core/store.dart';

/// The phone's colours: the same built-in themes as the PC, and your own.
class Look extends ChangeNotifier {
  Look._();
  static final I = Look._();
  static const parts = {
    'ground': 'Background', 'bar': 'Bars', 'card': 'Cards and pop-ups', 'line': 'Lines', 'text': 'Text', 'sec': 'Second text', 'accent': 'Main buttons', 'onaccent': 'Text on main buttons', 'select': 'Selected files',
    'folder': 'Folders', 'picture': 'Pictures', 'video': 'Videos', 'audio': 'Music', 'document': 'Documents', 'archive': 'ZIP and RAR', 'other': 'Everything else', 'good': 'Done', 'warn': 'Warnings', 'bad': 'Problems',
  };
  static Map<String, int> _t(String s, [Map<String, int> base = const {}]) => {...base, for (final p in s.split(' ')) p.split('=')[0]: int.parse('ff${p.split('=')[1]}', radix: 16)};
  static final _grey = _t('ground=131518 bar=1b1d21 card=1f2227 line=2c3035 text=e4e6e9 sec=a4a9b1 accent=5aa9e6 onaccent=08131c select=1f435f folder=d9b26a picture=7fb8a4 video=a08fd0 audio=d08fb4 document=8fb0d8 archive=c9a27c other=8b9099 good=8fcf9a warn=e8bd6a bad=f09a98');
  static final builtIn = <String, Map<String, int>>{
    'Dark grey': _grey,
    'Black': _t('ground=000000 bar=0a0a0b card=121214 line=222226 text=eeeeee sec=a6a6ab accent=e6e6e6 onaccent=0a0a0a select=2b2b30 folder=c9c9ce picture=b4b4ba video=b4b4ba audio=b4b4ba document=b4b4ba archive=b4b4ba other=94949a', _grey),
    'Multicolour': _t('ground=121219 bar=1b1b24 card=20202c line=2f2f40 text=eeedf5 sec=aeabc0 accent=ff8f5a onaccent=1d0d05 select=3a2f63 folder=ffc24d picture=4fd1a5 video=b18cff audio=ff7ac0 document=62b0ff archive=ff9a5c other=a7a5bb good=5fe39a warn=ffcc55 bad=ff7d8c', _grey),
    'Midnight blue': _t('ground=080e1b bar=0f182c card=14203a line=1f2e4a text=e6edf9 sec=9db0cf accent=6fb1ff onaccent=06111f select=1d4278 folder=8fb8f0 document=a9c4ea', _grey),
    'Forest': _t('ground=0b120e bar=131d17 card=18251d line=24342a text=e6f1e8 sec=a1b8a6 accent=7fcf8c onaccent=07150a select=234d2f folder=c9bb74 document=9cc7b8', _grey),
    'Light': _t('ground=ffffff bar=f3f4f6 card=ffffff line=d8dce1 text=1c1f24 sec=505761 accent=1f6fb5 onaccent=ffffff select=cfe4f7 folder=b57f1c picture=1f8a68 video=6b4fc0 audio=b03f84 document=2f6db5 archive=a05d22 other=6d747e good=22753a warn=8a5a00 bad=b3312f', _grey),
  };
  String name = 'Dark grey';
  Map<String, int> now = {..._grey};
  double scale = 1;

  Map<String, Map<String, int>> get saved => {for (final e in (Store.I.prefs['themes'] as Map? ?? {}).entries) '${e.key}': {..._grey, ...(e.value as Map).map((k, v) => MapEntry('$k', (v as num).toInt()))}};
  void load() {
    name = Store.I.get('theme', 'Dark grey');
    final c = Store.I.prefs['colours'];
    now = c is Map ? {..._grey, ...c.map((k, v) => MapEntry('$k', (v as num).toInt()))} : {...(builtIn[name] ?? saved[name] ?? _grey)};
    scale = Store.I.get('scale', 1.0);
  }

  void _keep() {
    Store.I.prefs['theme'] = name;
    Store.I.prefs['colours'] = now;
    Store.I.set('scale', scale);
    notifyListeners();
  }

  void use(String n) {
    name = n;
    now = {...(builtIn[n] ?? saved[n] ?? _grey)};
    _keep();
  }

  void set(String k, Color c) {
    now[k] = c.toARGB32();
    _keep();
  }

  void size(double s) {
    scale = s;
    _keep();
  }

  void saveAs(String n) {
    Store.I.prefs['themes'] = {...saved, n: {...now}};
    name = n;
    _keep();
  }

  void remove(String n) {
    Store.I.prefs['themes'] = {...saved}..remove(n);
    use('Dark grey');
  }

  Color operator [](String k) => Color(now[k] ?? _grey[k]!);
  bool get light => this['ground'].computeLuminance() > 0.4;

  ThemeData theme() {
    final t = this['text'], b = light ? Brightness.light : Brightness.dark;
    final s = ColorScheme.fromSeed(seedColor: this['accent'], brightness: b).copyWith(primary: this['accent'], onPrimary: this['onaccent'], surface: this['ground'], onSurface: t, onSurfaceVariant: this['sec'], outline: this['line'], outlineVariant: this['line'], error: this['bad'], surfaceContainerHighest: this['card'], surfaceContainer: this['bar'], surfaceContainerLow: this['card'], surfaceContainerHigh: this['card'], secondaryContainer: this['select'], onSecondaryContainer: t, surfaceTint: Colors.transparent);
    final r = RoundedRectangleBorder(borderRadius: BorderRadius.circular(8));
    return ThemeData(
      useMaterial3: true, brightness: b, colorScheme: s, fontFamily: 'Inter', scaffoldBackgroundColor: this['ground'], splashFactory: InkSparkle.splashFactory, dividerColor: this['line'], dividerTheme: DividerThemeData(color: this['line'], space: 1, thickness: 1),
      appBarTheme: AppBarTheme(backgroundColor: this['bar'], foregroundColor: t, elevation: 0, scrolledUnderElevation: 0), navigationBarTheme: NavigationBarThemeData(backgroundColor: this['bar'], indicatorColor: this['select'], height: 64, labelTextStyle: WidgetStatePropertyAll(TextStyle(fontSize: 12, color: t))),
      filledButtonTheme: FilledButtonThemeData(style: FilledButton.styleFrom(shape: r, textStyle: const TextStyle(fontFamily: 'Inter', fontWeight: FontWeight.w600))), outlinedButtonTheme: OutlinedButtonThemeData(style: OutlinedButton.styleFrom(shape: r, foregroundColor: t, side: BorderSide(color: this['line']))), textButtonTheme: TextButtonThemeData(style: TextButton.styleFrom(shape: r, foregroundColor: t)),
      inputDecorationTheme: InputDecorationTheme(filled: true, fillColor: this['bar'], isDense: true, border: OutlineInputBorder(borderRadius: BorderRadius.circular(8), borderSide: BorderSide(color: this['line'])), enabledBorder: OutlineInputBorder(borderRadius: BorderRadius.circular(8), borderSide: BorderSide(color: this['line']))),
      bottomSheetTheme: BottomSheetThemeData(backgroundColor: this['card'], showDragHandle: true, dragHandleColor: this['sec']), dialogTheme: DialogThemeData(backgroundColor: this['card'], shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(12))), snackBarTheme: SnackBarThemeData(backgroundColor: this['card'], contentTextStyle: TextStyle(color: t, fontFamily: 'Inter'), behavior: SnackBarBehavior.floating, shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(8), side: BorderSide(color: this['line']))),
      popupMenuTheme: PopupMenuThemeData(color: this['card'], textStyle: TextStyle(color: t, fontFamily: 'Inter', fontSize: 14)), checkboxTheme: CheckboxThemeData(side: BorderSide(color: this['sec'], width: 1.5)),
    );
  }

  SystemUiOverlayStyle get bars => (light ? SystemUiOverlayStyle.dark : SystemUiOverlayStyle.light).copyWith(statusBarColor: Colors.transparent, systemNavigationBarColor: Colors.transparent, systemNavigationBarContrastEnforced: false);
}

Color c(String k) => Look.I[k];
TextStyle sec([double s = 13]) => TextStyle(color: c('sec'), fontSize: s, fontFeatures: const [ui.FontFeature.tabularFigures()]);
IconData iconOf(String kind) => switch (kind) { 'folder' => Icons.folder, 'picture' => Icons.image_outlined, 'video' => Icons.movie_outlined, 'audio' => Icons.music_note, 'document' => Icons.description_outlined, 'archive' => Icons.folder_zip_outlined, 'program' => Icons.settings_applications_outlined, _ => Icons.insert_drive_file_outlined };
Color colourOf(String kind) => c(kind == 'program' ? 'other' : kind);

final messenger = GlobalKey<ScaffoldMessengerState>();
void say(String text, {String? action, VoidCallback? go}) => messenger.currentState
  ?..clearSnackBars()
  ..showSnackBar(SnackBar(content: Text(text), action: action == null ? null : SnackBarAction(label: action, textColor: c('accent'), onPressed: go!)));

/// Runs something and says what went wrong, if anything did.
Future<bool> tryIt(Future<void> Function() f) async {
  try {
    await f();
    return true;
  } catch (e) {
    say('$e');
    return false;
  }
}

Future<bool> ask(BuildContext x, String title, String text, String yes, {bool danger = false}) async =>
    await showDialog<bool>(
      context: x,
      builder: (x) => AlertDialog(
        title: Text(title, style: const TextStyle(fontSize: 18, fontWeight: FontWeight.w600)),
        content: Text(text, style: TextStyle(color: c('sec'))),
        actions: [
          TextButton(onPressed: () => Navigator.pop(x, false), child: const Text('Cancel')),
          FilledButton(style: danger ? FilledButton.styleFrom(backgroundColor: c('bad'), foregroundColor: c('ground')) : null, onPressed: () => Navigator.pop(x, true), child: Text(yes)),
        ],
      ),
    ) ??
    false;

Future<String?> askText(BuildContext x, String title, String value, String yes) {
  final t = TextEditingController(text: value);
  final dot = value.lastIndexOf('.');
  t.selection = TextSelection(baseOffset: 0, extentOffset: dot > 0 ? dot : value.length);
  return showDialog<String>(
    context: x,
    builder: (x) => AlertDialog(
      title: Text(title, style: const TextStyle(fontSize: 18, fontWeight: FontWeight.w600)),
      content: TextField(controller: t, autofocus: true, onSubmitted: (v) => Navigator.pop(x, v.trim())),
      actions: [TextButton(onPressed: () => Navigator.pop(x), child: const Text('Cancel')), FilledButton(onPressed: () => Navigator.pop(x, t.text.trim()), child: Text(yes))],
    ),
  ).then((v) => v == null || v.isEmpty ? null : v);
}
