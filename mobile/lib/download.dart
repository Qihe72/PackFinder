import 'dart:async';
import 'dart:convert';
import 'dart:io';
import 'dart:math';
import 'package:crypto/crypto.dart';
import 'catalog.dart';

String sizeText(int n) => n >= 1048576
    ? '${(n / 1048576).toStringAsFixed(2)} MB'
    : n >= 1024
    ? '${(n / 1024).toStringAsFixed(1)} KB'
    : '$n B';

class Paused implements Exception {}

class CheckFailed implements Exception {}

class Transfer {
  final Hit item;
  final Directory root;
  final void Function() notify;
  late final String id = sha256
      .convert(utf8.encode(item.file + item.hash))
      .toString()
      .substring(0, 16);
  late final Directory cache = Directory('${root.path}/.pf-$id');
  String validator = '', targetId = '';
  bool restarted = false;
  String get progressText => total <= 0
      ? ''
      : received >= total
      ? '100%'
      : '${min(99.9, received * 100 / total).toStringAsFixed(1)}%';
  String get eta {
    if (!running || rate <= 0 || total <= received) return '';
    final n = ((total - received) / rate).ceil();
    return n < 60 ? '约剩 $n 秒' : '约剩 ${n ~/ 60} 分 ${n % 60} 秒';
  }

  static String shortName(String name) {
    if (utf8.encode(name).length <= 220) return name;
    final dot = name.lastIndexOf('.');
    if (dot <= 0 || name.length - dot > 12) return '';
    return name.substring(0, min(65, dot)) + name.substring(dot);
  }

  late final String safeName = shortName(
    item.filename.replaceAll(RegExp(r'[^A-Za-z0-9._+\-一-龥]'), '_'),
  );
  late final File out = File('${root.path}/${id.substring(0, 8)}-$safeName');
  bool running = false, paused = false, complete = false, ranges = false;
  int received = 0, total = 0, retries = 0, reused = 0, rate = 0;
  String status = '等待下载', error = '', actualHash = '';
  HttpClient? client;
  Timer? ticker;
  Transfer(this.item, this.root, this.notify);
  static Hit decode(Map m) => Hit(
    m['name'],
    m['source'],
    m['os'],
    m['url'],
    file: m['file'],
    hash: m['hash'],
    version: m['version'],
    risky: m['risky'] == true,
  );
  Map<String, dynamic> get record => {
    'name': item.name,
    'source': item.source,
    'os': item.os,
    'url': item.url,
    'file': item.file,
    'hash': item.hash,
    'version': item.version,
    'risky': item.risky,
  };
  void pause() {
    paused = true;
    client?.close(force: true);
  }

  void check() {
    if (paused) throw Paused();
  }

  Future<HttpClientResponse> request(int? from, int? to) async {
    Uri url = Uri.parse(item.file);
    for (int i = 0; i < 8; i++) {
      check();
      if (!https(url.toString())) throw const FormatException('不安全的跳转');
      final req = await client!
          .getUrl(url)
          .timeout(const Duration(seconds: 12));
      req.followRedirects = false;
      req.headers.set('Accept-Encoding', 'identity');
      if (from != null) req.headers.set('Range', 'bytes=$from-$to');
      if (from != null && validator.isNotEmpty)
        req.headers.set('If-Range', validator);
      final res = await req.close().timeout(const Duration(seconds: 15));
      if (res.isRedirect) {
        final location = res.headers.value('location');
        if (location == null) throw const FormatException('跳转地址缺失');
        url = url.resolve(location);
        await res.drain<void>().timeout(const Duration(seconds: 10));
        continue;
      }
      if (res.statusCode != 200 && res.statusCode != 206) {
        final code = res.statusCode;
        await res.drain<void>().timeout(const Duration(seconds: 8));
        throw HttpException('HTTP $code');
      }
      final destination = sha256
          .convert(utf8.encode(url.toString()))
          .toString();
      if (targetId.isNotEmpty && targetId != destination && item.hash.isEmpty)
        throw const FormatException('远端地址已变化，请重新检测');
      targetId = destination;
      if ((res.headers.value('content-encoding') ?? 'identity').toLowerCase() !=
          'identity')
        throw const FormatException('不支持压缩传输');
      return res;
    }
    throw const FormatException('下载跳转次数过多');
  }

  Future<T> retry<T>(Future<T> Function() action) async {
    for (int n = 0; ; n++) {
      check();
      try {
        return await action();
      } catch (e) {
        check();
        if (n >= 3 ||
            e is FileSystemException ||
            e is FormatException ||
            e is HttpException &&
                [
                  'HTTP 403',
                  'HTTP 404',
                  'HTTP 410',
                  'HTTP 416',
                ].contains(e.message))
          rethrow;
        retries++;
        notify();
        final jitter = Random().nextInt(4);
        for (int i = 0; i < 5 * (1 << n) + jitter; i++) {
          check();
          await Future.delayed(const Duration(milliseconds: 200));
        }
      }
    }
  }

  Future<void> receive(
    HttpClientResponse res,
    File part,
    int want,
    bool append,
  ) async {
    final f = await part.open(mode: append ? FileMode.append : FileMode.write);
    int got = 0, initial = 0;
    final clock = Stopwatch()..start();
    try {
      await for (final block in res.timeout(const Duration(seconds: 15))) {
        check();
        got += block.length;
        if (want >= 0 && got > want) throw const FormatException('响应超过预期长度');
        await f.writeFrom(block);
        received += block.length;
        if (append && clock.elapsed.inSeconds >= 15) {
          if (got - initial < 65536 && got < want && retries < 3)
            throw TimeoutException('下载过慢');
          initial = got;
          clock.reset();
        }
      }
      if (got == 0 || want >= 0 && got != want)
        throw const HttpException('连接提前中断');
    } finally {
      await f.close();
    }
  }

  Future<void> start() async {
    if (running || complete) return;
    running = true;
    paused = false;
    retries = received = total = reused = rate = 0;
    error = '';
    status = '正在连接';
    validator = targetId = actualHash = '';
    ranges = restarted = false;
    notify();
    int prev = 0;
    ticker = Timer.periodic(const Duration(seconds: 1), (_) {
      rate = max(0, received - reused - prev);
      prev = received - reused;
      notify();
    });
    client = HttpClient()
      ..userAgent = 'PackFinder/1.0'
      ..autoUncompress = false
      ..connectionTimeout = const Duration(seconds: 12);
    try {
      if (!https(item.file) ||
          !RegExp(
            r'^[^./\\].{0,174}\.(apk|ipa|exe|msi|msix|msixbundle)$',
            caseSensitive: false,
          ).hasMatch(safeName))
        throw const FormatException('安装包文件名无效');
      await cache.create(recursive: true);
      final meta = File('${cache.path}/task.json');
      Map old = {};
      if (await meta.exists()) {
        try {
          final v = jsonDecode(await meta.readAsString());
          if (v is Map) old = v;
        } on FormatException {}
      }
      final tmp = File('${cache.path}/merged.tmp');
      final parts = <File>[];
      var probe = await retry(() async {
        try {
          return await request(0, 0);
        } on HttpException catch (e) {
          if (e.message == 'HTTP 416') return request(null, null);
          rethrow;
        }
      });
      ranges = probe.statusCode == 206;
      if (ranges) {
        final range = RegExp(
          r'^bytes 0-0/(\d+)$',
        ).firstMatch(probe.headers.value('content-range') ?? '');
        total = int.tryParse(range?.group(1) ?? '') ?? 0;
        if (total < 1) throw const FormatException('服务器返回无效长度');
        await probe.drain<void>().timeout(const Duration(seconds: 10));
        final tag = probe.headers.value('etag') ?? '';
        if (RegExp(r'^"[\x21\x23-\x7e]*"$').hasMatch(tag)) validator = tag;
        if (item.hash.isEmpty && validator.isEmpty) {
          ranges = false;
          probe = await retry(() => request(null, null));
        }
      }
      // Signed CDN redirects can rotate. Only a pinned file digest permits
      // reuse across destinations, with a mandatory final SHA-256 check.
      final pinned = RegExp(r'^[0-9a-fA-F]{64}$').hasMatch(item.hash);
      if (!ranges ||
          old['total'] != total ||
          (!pinned &&
              (old['etag'] != validator || old['destination'] != targetId)) ||
          old['file'] != item.file ||
          old['hash'] != item.hash) {
        await for (final entry in cache.list(followLinks: false)) {
          if (entry is File &&
              RegExp(r'^\d+\.part$').hasMatch(entry.uri.pathSegments.last)) {
            await entry.delete();
            restarted = true;
          }
        }
      }
      await meta.writeAsString(
        jsonEncode({
          ...record,
          'total': total,
          'etag': validator,
          'destination': targetId,
        }),
        flush: true,
      );
      if (ranges) {
        final step = max(2097152, (total / 250).ceil());
        final jobs = <int>[];
        for (int begin = 0; begin < total; begin += step) {
          final part = File('${cache.path}/$begin.part');
          parts.add(part);
          final len = min(step, total - begin);
          if (await part.exists() && await part.length() > len)
            await part.delete();
          int saved = await part.exists() ? await part.length() : 0;
          reused += saved;
          if (saved < len) jobs.add(begin);
        }
        received = reused;
        status = '分段下载';
        notify();
        var failed = false;
        Future<void> worker() async {
          try {
            while (jobs.isNotEmpty && !failed) {
              final begin = jobs.removeAt(0),
                  end = min(total, begin + step) - 1;
              final part = File('${cache.path}/$begin.part');
              await retry(() async {
                final start =
                    begin + (await part.exists() ? await part.length() : 0);
                if (start > end) return;
                final res = await request(start, end);
                if (res.statusCode != 206 ||
                    (validator.isNotEmpty &&
                        res.headers.value("etag") != validator) ||
                    res.headers.value('content-range') !=
                        'bytes $start-$end/$total')
                  throw const FormatException('远端文件范围已变更');
                await receive(res, part, end - start + 1, true);
              });
            }
          } catch (_) {
            failed = true;
            rethrow;
          }
        }

        await Future.wait(List.generate(min(3, jobs.length), (_) => worker()));
        check();
        status = '正在合并';
        notify();
        final sink = tmp.openWrite();
        try {
          for (final f in parts) {
            check();
            await sink.addStream(f.openRead());
          }
        } finally {
          await sink.close();
        }
      } else {
        bool first = true;
        status = '单连接下载';
        await retry(() async {
          final res = first ? probe : await request(null, null);
          first = false;
          if (res.statusCode != 200) throw const FormatException("整包响应不完整");
          total = res.contentLength;
          received = 0;
          await receive(res, tmp, total, false);
          total = received;
        });
      }
      check();
      status = '核验文件';
      notify();
      if (await tmp.length() != total) throw CheckFailed();
      actualHash = (await sha256.bind(tmp.openRead()).first).toString();
      check();
      if (item.hash.isNotEmpty && item.hash.toLowerCase() != actualHash)
        throw CheckFailed();
      if (await out.exists()) {
        if ((await sha256.bind(out.openRead()).first).toString() != actualHash)
          throw const FormatException('同名文件内容不同，已保留原文件');
      } else {
        await tmp.rename(out.path);
      }
      complete = true;
      status = item.hash.isEmpty ? '已保存 · 来源未提供校验值' : '已保存 · SHA256 一致';
      try {
        await cache.delete(recursive: true);
      } on FileSystemException {}
    } catch (e) {
      if (paused || e is Paused) {
        status = ranges ? '已暂停，可继续' : '已暂停，继续时重新下载';
      } else if (e is CheckFailed) {
        received = reused = 0;
        status = '校验失败';
        error = '数据与发布记录不符，没有生成安装包';
        try {
          await cache.delete(recursive: true);
        } on FileSystemException {}
      } else {
        status = '下载中断';
        error = e is HttpException
            ? e.message
            : e is FormatException
            ? e.message
            : e is FileSystemException
            ? '请检查存储空间与文件权限'
            : '连接失败，可稍后重试';
      }
    } finally {
      ticker?.cancel();
      client?.close(force: true);
      running = false;
      rate = 0;
      notify();
    }
  }
}
