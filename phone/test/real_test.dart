import 'dart:convert';
import 'dart:io';

import 'package:flutter_test/flutter_test.dart';
import 'package:orbit/core/models.dart';

/// Reads real answers from Orbit on Windows (saved by its self-test), so the two apps can't drift apart.
void main() {
  Object? read(String n) => jsonDecode(File('test/fixtures/api-$n.json').readAsStringSync());
  final has = Directory('test/fixtures').existsSync();
  test('the phone understands what the PC really sends', () {
    final h = read('hello')! as Map;
    expect(h['app'], 'orbit');
    expect(h['port'], isA<num>());
    final s = PcState(read('state')! as Map);
    expect(s.version, isNotEmpty);
    expect(s.settings.containsKey('fullCheck'), true);
    final p = Places.fromJson(read('places')! as Map);
    expect(p.drives.first.total, greaterThan(0));
    expect(p.pinned, isNotEmpty);
    final l = ((read('list')! as Map)['items'] as List).map((e) => Entry.fromJson(e as Map)).toList();
    expect(l.any((e) => e.isDir), true);
    final f = l.firstWhere((e) => e.name == 'art_004.png');
    expect((f.kind, f.size > 0, f.dated), ('picture', true, true));
    final r = (read('history')! as List).map((e) => Rec(e as Map)).toList();
    expect(r, isNotEmpty);
    final d = read('record')! as Map;
    Rec(d['record'] as Map);
    final i = (d['items'] as List).map((e) => RecItem(e as Map)).toList();
    expect(i.first.bad, true);
    expect(i.first.reason, isNotEmpty);
    expect((read('log')! as List).cast<Map>().first['text'], isA<String>());
    expect((((read('bulk')! as Map)['items'] as List).first as Map)['name'], 'Holiday 001.png');
    final q = PcState(read('asked')! as Map);
    expect(q.question!.kind, 'conflicts');
    expect(q.question!.clashes.single.from.name, 'notes.txt');
    expect(q.job!.title, isNotEmpty);
  }, skip: has ? false : 'no saved answers');
}
