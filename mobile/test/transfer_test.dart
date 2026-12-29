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
  test('next page stays on the original releases path', () {
    const origin = 'https://github.com/sample/tool/releases';
    expect(
      releaseNext(origin, '<a href="?page=2" rel="next">'),
      '$origin?page=2',
    );
    expect(
      releaseNext(
        origin,
        '<a rel="next" href="https://other.org/releases?page=2">',
      ),
      isNull,
    );
  });
  test(
    'stale or weak validators never mix bytes, ETA and long names',
    () async {
      final dir = await Directory.systemTemp.createTemp('pf-validator');
      final server = await HttpServer.bind(InternetAddress.loopbackIPv4, 0);
      final uri = Uri.parse('http://127.0.0.1:${server.port}/file');
      var weak = false;
      server.listen((r) {
        final range = r.headers.value('range');
        final p = r.response;
        if (range != null) {
          p.statusCode = 206;
          p.headers.set(
            'content-range',
            range == 'bytes=0-0' ? 'bytes 0-0/4' : 'bytes 0-3/4',
          );
          p.headers.set('etag', weak ? 'W/"new"' : '"new"');
        }
        p.write(range == 'bytes=0-0' ? 't' : 'test');
        p.close();
      });
      try {
        final pinned = LocalTransfer(
          Hit(
            'test',
            'local',
            'Android',
            'https://example.org',
            file: 'https://example.org/pinned.apk',
            hash: sha256.convert(utf8.encode('test')).toString(),
          ),
          dir,
          () {},
          uri,
        );
        await pinned.cache.create();
        await File('${pinned.cache.path}/0.part').writeAsString('test');
        await File('${pinned.cache.path}/task.json').writeAsString(
          jsonEncode({
            ...pinned.record,
            'total': 4,
            'etag': '"new"',
            'destination': 'previous-signed-url',
          }),
        );
        await pinned.start();
        expect(pinned.complete, isTrue);
        expect(pinned.reused, 4);
        for (final flag in [false, true]) {
          weak = flag;
          final hit = Hit(
            'test',
            'local',
            'Android',
            'https://example.org',
            file: 'https://example.org/${flag}.apk',
          );
          final t = LocalTransfer(hit, dir, () {}, uri);
          await t.cache.create();
          await File('${t.cache.path}/0.part').writeAsString('junk');
          await File('${t.cache.path}/task.json').writeAsString(
            jsonEncode({
              ...t.record,
              'etag': '"old"',
              'total': 4,
              'destination': '',
            }),
          );
          await t.start();
          expect(t.complete, isTrue, reason: t.error);
          expect(t.restarted, isTrue);
          expect(t.ranges, !flag);
          expect(await t.out.readAsString(), 'test');
          expect(t.progressText, '100%');
          expect(
            utf8.encode(Transfer.shortName('${"测" * 120}.apk')).length,
            lessThan(225),
          );
        }
      } finally {
        await server.close(force: true);
        await dir.delete(recursive: true);
      }
    },
  );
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
