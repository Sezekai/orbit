import 'dart:io';
import 'dart:typed_data';

import 'package:crypto/crypto.dart';
import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:orbit/core/files.dart';
import 'package:orbit/core/store.dart';

/// Runs the PC's own Wi-Fi code (tests/Orbit.Link) against this app's real file server.
void main() {
  test('the PC moves files to and from the phone', () async {
    TestWidgetsFlutterBinding.ensureInitialized();
    final d = Directory.systemTemp.createTempSync('orbit-link'), dotnet = Platform.environment['ORBIT_DOTNET'] ?? 'dotnet';
    try {
      if (Process.runSync(dotnet, ['--version']).exitCode != 0) return markTestSkipped('no .NET here');
    } on ProcessException {
      return markTestSkipped('no .NET here');
    }
    Native.root = '${d.path}/phone';
    Native.access = true;
    TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger.setMockMethodCallHandler(const MethodChannel('orbit'), (c) async {
      final path = c.arguments is Map ? (c.arguments as Map)['path'] as String? : null;
      switch (c.method) {
        case 'touch':
          await File(path!).setLastModified(DateTime.fromMillisecondsSinceEpoch((c.arguments as Map)['modified'] as int));
        case 'hash':
          return (await sha256.bind(File(path!).openRead()).first).toString();
        case 'space':
          return Int64List.fromList([1 << 40, 1 << 41]);
      }
      return null;
    });
    Store.I
      ..load('${d.path}/app')
      ..link = PcLink(id: 'pc', name: 'PC', ip: '127.0.0.1', port: 1, token: 't', phoneId: 'p1');
    await PhoneServer.I.start();
    final r = await Process.run(dotnet, ['run', '--project', '../tests/Orbit.Link', '--', d.path, '${PhoneServer.I.port}', Store.I.key]);
    // ignore: avoid_print
    print('${r.stdout}\n${r.stderr}');
    d.deleteSync(recursive: true);
    expect(r.exitCode, 0);
  }, timeout: const Timeout(Duration(minutes: 5)));
}
