import 'dart:io';
import 'dart:convert';
import 'package:crypto/crypto.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:packfinder/catalog.dart';
import 'package:packfinder/download.dart';

class LocalTransfer extends Transfer {
  final Uri server;
  LocalTransfer(super.item, super.root, super.notify, this.server);
  @override
  Future<HttpClientResponse> request(int? from, int? to) async {
    final req = await client!.getUrl(server);
    if (from != null) req.headers.set('Range', 'bytes=$from-$to');
    return req.close();
  }
}

void main() {
  test('refuses wrong SHA and handles a non-range source', () async {
    final dir = await Directory.systemTemp.createTemp('pf-check');
    final server = await HttpServer.bind(InternetAddress.loopbackIPv4, 0);
    final uri = Uri.parse('http://127.0.0.1:${server.port}/file');
    final bytes = utf8.encode('test fixture only');
    server.listen((r) {
      r.response.contentLength = bytes.length;
      r.response.add(bytes);
      r.response.close();
    });
    try {
      for (final valid in [false, true]) {
        final hit = Hit(
          'test',
          'local',
          'Android',
          'https://example.org',
          file: 'https://example.org/file.apk',
          hash: valid ? sha256.convert(bytes).toString() : '0' * 64,
        );
        final t = LocalTransfer(hit, dir, () {}, uri);
        await t.start();
        expect(t.complete, valid);
        expect(await t.out.exists(), valid);
        expect(t.ranges, false);
        if (!valid) expect(t.status, '校验失败');
      }
    } finally {
      await server.close(force: true);
      await dir.delete(recursive: true);
    }
  });
}
