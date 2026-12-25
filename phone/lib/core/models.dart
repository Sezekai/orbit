/// A file or folder, on the phone or the PC. Paths are Orbit's: `C:\…`, `usb://…`, or `wifi://this-phone/…` for the phone's own.
class Entry {
  Entry(this.path, this.name, this.isDir, this.size, this.modified, {this.hidden = false, this.full = true, this.total = 0});
  factory Entry.fromJson(Map m) => Entry(m['p'] as String, m['n'] as String, m['d'] == true, (m['s'] as num?)?.toInt() ?? -1, DateTime.fromMillisecondsSinceEpoch((m['m'] as num?)?.toInt() ?? 0), hidden: m['h'] == true, full: m['f'] != false);
  final String path, name;
  final bool isDir, hidden;

  /// For a folder: whether there's something in it. For a drive, [size] is what's free and [total] all of it.
  final bool full;
  final int size, total;
  final DateTime modified;
  bool get dated => modified.year >= 1980;
  String get ext {
    final i = name.lastIndexOf('.');
    return isDir || i <= 0 ? '' : name.substring(i + 1).toLowerCase();
  }

  String get kind => isDir ? 'folder' : (_kinds[ext] ?? 'other');
}

final _kinds = {
  for (final e in 'jpg jpeg jfif png gif bmp webp avif heic heif tif tiff svg psd'.split(' ')) e: 'picture',
  for (final e in 'mp4 m4v mkv webm mov avi wmv flv mpg mpeg 3gp'.split(' ')) e: 'video',
  for (final e in 'mp3 flac wav ogg opus m4a aac wma'.split(' ')) e: 'audio',
  for (final e in 'txt md pdf doc docx docm dotx xls xlsx xlsm ppt pptx pptm ppsx odt ods odp csv rtf epub srt ass json xml html htm log ini'.split(' ')) e: 'document',
  for (final e in 'zip rar 7z tar gz cbz cbr cb7 cbt iso'.split(' ')) e: 'archive',
  for (final e in 'exe msi bat cmd apk lnk'.split(' ')) e: 'program',
};

const showable = {'jpg', 'jpeg', 'jfif', 'png', 'gif', 'bmp', 'webp'};
const texts = {'txt', 'md', 'json', 'xml', 'csv', 'html', 'htm', 'log', 'ini', 'cfg', 'srt'};

/// Paths, the same rules as on the PC.
class P {
  static const pc = 'pc:';
  static bool remote(String p) => p.startsWith('usb://') || p.startsWith('wifi://');
  static String root(String p) {
    if (remote(p)) {
      final i = p.indexOf('/', p.indexOf('://') + 3);
      return i < 0 ? p : p.substring(0, i);
    }
    return p.length >= 3 && p[1] == ':' ? p.substring(0, 3) : p;
  }

  static String rest(String p) {
    final r = root(p);
    return p.length <= r.length ? '' : p.substring(r.length).replaceAll(RegExp(r'^/+|/+$'), '');
  }

  static String? parent(String p) {
    if (p == pc) return null;
    if (remote(p)) {
      final t = p.endsWith('/') ? p.substring(0, p.length - 1) : p, i = t.lastIndexOf('/');
      return i <= t.indexOf('://') + 2 ? pc : t.substring(0, i);
    }
    final t = p.endsWith('\\') ? p.substring(0, p.length - 1) : p, i = t.lastIndexOf('\\');
    if (i < 0) return pc;
    return i == 2 ? t.substring(0, 3) : t.substring(0, i);
  }

  static String name(String p) {
    final t = p.replaceAll(RegExp(r'[\\/]+$'), ''), i = t.lastIndexOf(remote(p) ? '/' : '\\');
    return t.substring(i + 1);
  }

  static String join(String f, String n) => remote(f) ? '${f.endsWith('/') ? f.substring(0, f.length - 1) : f}/$n' : (f.endsWith('\\') ? '$f$n' : '$f\\$n');
}

class Listing {
  Listing(this.path, this.name, this.items, {this.free});
  final String path, name;
  final List<Entry> items;
  final int? free;
}

class Place {
  Place(this.path, this.name, {this.free, this.total});
  factory Place.fromJson(Map m) => Place(m['path'] as String, m['name'] as String, free: (m['free'] as num?)?.toInt(), total: (m['total'] as num?)?.toInt());
  final String path, name;
  final int? free, total;
}

class Places {
  Places({this.pinned = const [], this.folders = const [], this.drives = const [], this.phones = const []});
  factory Places.fromJson(Map m) {
    List<Place> l(String k) => ((m[k] as List?) ?? []).map((e) => Place.fromJson(e as Map)).toList();
    return Places(pinned: l('pinned'), folders: l('folders'), drives: l('drives'), phones: l('phones'));
  }
  final List<Place> pinned, folders, drives, phones;
}

class JobInfo {
  JobInfo(Map m)
    : id = m['id'] as String? ?? '',
      title = m['title'] as String? ?? '',
      state = m['state'] as String? ?? '',
      current = m['current'] as String? ?? '',
      note = m['note'] as String? ?? '',
      files = (m['files'] as num?)?.toInt() ?? 0,
      filesDone = (m['filesDone'] as num?)?.toInt() ?? 0,
      bytes = (m['bytes'] as num?)?.toInt() ?? 0,
      bytesDone = (m['bytesDone'] as num?)?.toInt() ?? 0,
      problems = (m['problems'] as num?)?.toInt() ?? 0,
      fraction = (m['fraction'] as num?)?.toDouble() ?? 0,
      speed = (m['speed'] as num?)?.toDouble() ?? 0,
      elapsed = (m['elapsed'] as num?)?.toDouble() ?? 0,
      quiet = (m['quiet'] as num?)?.toDouble() ?? 0,
      left = (m['left'] as num?)?.toDouble();
  final String id, title, state, current, note;
  final int files, filesDone, bytes, bytesDone, problems;
  final double fraction, speed, elapsed, quiet;
  final double? left;
  bool get paused => state == 'Paused';
}

class Clash {
  Clash(Map m) : i = (m['i'] as num).toInt(), from = Entry.fromJson(m['from'] as Map), to = Entry.fromJson(m['to'] as Map);
  final int i;
  final Entry from, to;
}

class Question {
  Question(Map m) : id = m['id'] as String, kind = m['kind'] as String, text = m['text'] as String? ?? '', move = m['move'] == true, count = (m['count'] as num?)?.toInt() ?? 0, clashes = ((m['conflicts'] as List?) ?? []).map((e) => Clash(e as Map)).toList();
  final String id, kind, text;
  final bool move;
  final int count;
  final List<Clash> clashes;
}

class PcState {
  PcState(Map m)
    : version = m['version'] as String? ?? '',
      name = m['name'] as String? ?? 'PC',
      gen = (m['gen'] as num?)?.toInt() ?? 0,
      queued = (m['queued'] as num?)?.toInt() ?? 0,
      job = m['job'] is Map ? JobInfo(m['job'] as Map) : null,
      question = m['question'] is Map ? Question(m['question'] as Map) : null,
      settings = ((m['settings'] as Map?) ?? {}).cast<String, Object?>();
  final String version, name;
  final int gen, queued;
  final JobInfo? job;
  final Question? question;
  final Map<String, Object?> settings;
}

class Rec {
  Rec(Map m)
    : id = m['id'] as String,
      what = m['what'] as String,
      kind = m['kind'] as String? ?? '',
      started = DateTime.fromMillisecondsSinceEpoch((m['started'] as num).toInt()),
      seconds = (m['seconds'] as num?)?.toDouble() ?? 0,
      bytes = (m['bytes'] as num?)?.toInt() ?? 0,
      skipped = (m['skipped'] as num?)?.toInt() ?? 0,
      failed = (m['failed'] as num?)?.toInt() ?? 0,
      unfinished = m['unfinished'] == true,
      undone = m['undone'] == true,
      dest = m['dest'] as String?,
      by = m['by'] as String?;
  final String id, what, kind;
  final DateTime started;
  final double seconds;
  final int bytes, skipped, failed;
  final bool unfinished, undone;
  final String? dest, by;
}

class RecItem {
  RecItem(Map m) : from = m['from'] as String, to = m['to'] as String? ?? '', outcome = m['outcome'] as String, reason = m['reason'] as String?, fix = m['fix'] as String?;
  final String from, to, outcome;
  final String? reason, fix;
  bool get bad => outcome == 'Failed' || outcome == 'CopiedOnly';
}

String human(num b) {
  if (b < 0) return '';
  if (b < 1024) return '${b.toInt()} bytes';
  const u = ['KB', 'MB', 'GB', 'TB'];
  var v = b / 1024, i = 0;
  while (v >= 1000 && i < u.length - 1) {
    v /= 1024;
    i++;
  }
  return '${v.toStringAsFixed(v < 10 ? 1 : 0)} ${u[i]}';
}

String clock(double s) {
  final t = s.round(), h = t ~/ 3600, m = t ~/ 60 % 60, x = (t % 60).toString().padLeft(2, '0');
  return h > 0 ? '$h:${m.toString().padLeft(2, '0')}:$x' : '$m:$x';
}

const _months = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December'];
String when(DateTime d, {bool time = true}) => '${d.day} ${_months[d.month - 1].substring(0, 3)} ${d.year}${time ? ', ${d.hour.toString().padLeft(2, '0')}:${d.minute.toString().padLeft(2, '0')}' : ''}';
String day(DateTime d) {
  final n = DateTime.now(), a = DateTime(n.year, n.month, n.day), b = DateTime(d.year, d.month, d.day), k = (a.difference(b).inHours / 24).round();
  return k == 0 ? 'Today' : k == 1 ? 'Yesterday' : '${d.day} ${_months[d.month - 1]} ${d.year}';
}

/// "2" before "10", like the PC.
int natural(String a, String b) {
  final x = a.toLowerCase(), y = b.toLowerCase();
  var i = 0, j = 0;
  bool d(int c) => c >= 48 && c <= 57;
  while (i < x.length && j < y.length) {
    if (d(x.codeUnitAt(i)) && d(y.codeUnitAt(j))) {
      final i0 = i, j0 = j;
      while (i < x.length && d(x.codeUnitAt(i))) {
        i++;
      }
      while (j < y.length && d(y.codeUnitAt(j))) {
        j++;
      }
      final p = x.substring(i0, i).replaceFirst(RegExp('^0+'), ''), q = y.substring(j0, j).replaceFirst(RegExp('^0+'), '');
      final c = p.length != q.length ? p.length - q.length : p.compareTo(q);
      if (c != 0) return c;
    } else {
      final c = x.codeUnitAt(i) - y.codeUnitAt(j);
      if (c != 0) return c;
      i++;
      j++;
    }
  }
  return (x.length - i) - (y.length - j);
}
