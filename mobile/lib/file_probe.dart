import 'dart:convert';
import 'dart:io';
import 'dart:math' show min;
import 'dart:typed_data';

typedef ReadAt = Future<Uint8List> Function(int offset, int length);

class ProbeInfo {
  String product = '', id = '', version = '', publisher = '', original = '';
  int size = 0;
}

/// Read small, bounded regions. No installer execution, ZIP extraction or network.
Future<List<String>> probePackage(
  String name,
  String path, {
  ReadAt? provider,
  int? length,
  ProbeInfo? info,
}) async {
  RandomAccessFile? handle;
  try {
    final ext = name.split('.').last.toLowerCase();
    if (ext != 'apk' && ext != 'exe') return [];
    if (provider == null) {
      final file = handle = await File(path).open();
      length = await file.length();
      provider = (at, n) async {
        await file.setPosition(at);
        return file.read(n);
      };
    } else if (length == null || length <= 0) {
      length = ByteData.sublistView(await provider(0, 0)).getInt64(0);
    }
    info?.size = length;
    final src = _Reader(length, provider, info);
    return ext == 'exe' ? await src.windows() : await src.apk();
  } catch (_) {
    // Incomplete files, non-seekable providers and unsupported versions.
    return [];
  } finally {
    try {
      await handle?.close();
    } catch (_) {}
  }
}

extension _Bin on Uint8List {
  int u16(int p) => ByteData.sublistView(this).getUint16(p, Endian.little);
  int u32(int p) => ByteData.sublistView(this).getUint32(p, Endian.little);
  String wide(int p, int count) {
    if (count > 1024) throw const FormatException();
    return String.fromCharCodes(List.generate(count, (i) => u16(p + 2 * i)));
  }
}

const _cap = 8 << 20;

class _Limited implements Sink<List<int>> {
  final bytes = BytesBuilder(copy: false);
  @override
  void add(List<int> part) {
    if (bytes.length + part.length > _cap) throw const FormatException();
    bytes.add(part);
  }

  @override
  void close() {}
}

class _Reader {
  final int size;
  final ReadAt read;
  final ProbeInfo? info;
  _Reader(this.size, this.read, this.info);
  Future<Uint8List> range(int at, int n) async {
    if (at < 0 || n <= 0 || n > _cap || at + n > size)
      throw const FormatException();
    final bytes = await read(at, n);
    if (bytes.length != n) throw const FormatException();
    return bytes;
  }

  Future<List<String>> windows() async {
    final h = await range(0, min(size, 4096));
    if (h.u16(0) != 0x5a4d) return [];
    final pe = h.u32(60);
    if (h.u32(pe) != 0x4550) return [];
    final sections = h.u16(pe + 6), opt = pe + 24;
    final first = opt + h.u16(pe + 20);
    final resource = h.u32(opt + (h.u16(opt) == 0x20b ? 112 : 96) + 16);
    if (resource == 0 || sections > 96) return [];
    // Map a resource RVA to its section, then follow RT_VERSION -> id -> language.
    for (int i = 0; i < sections; i++) {
      final sec = first + i * 40, base = h.u32(sec + 12), raw = h.u32(sec + 20);
      if (resource < base || resource >= base + h.u32(sec + 16)) continue;
      final root = raw + resource - base;
      final table = await range(root, min(size - root, 65536));
      int p = 0;
      for (int level = 0; level < 3; level++) {
        int count = table.u16(p + 12) + table.u16(p + 14), next = 0;
        for (int k = 0; k < count; k++) {
          final at = p + 16 + 8 * k;
          if (level == 0 && table.u32(at) != 16) continue;
          next = table.u32(at + 4);
          break;
        }
        if (next == 0 || (level < 2) != (next >= 0x80000000)) return [];
        p = next & 0x7fffffff;
      }
      int len = table.u32(p + 4);
      if (len > 65536) return [];
      final bytes = await range(raw + table.u32(p) - base, len);
      String value(int at, int end) {
        int e = at;
        while (e + 1 < end && bytes.u16(e) != 0) {
          e += 2;
        }
        return bytes.wide(at, (e - at) ~/ 2);
      }

      final out = <String>{};
      const keys = {
        'ProductName',
        'ProductVersion',
        'FileVersion',
        'CompanyName',
        'FileDescription',
        'OriginalFilename',
        'InternalName',
      };
      void walk(int start, int end, int depth) {
        if (depth > 3) return;
        while (start + 6 <= end) {
          int n = bytes.u16(start), amount = bytes.u16(start + 2);
          if (n < 8 || start + n > end) break;
          final key = value(start + 6, start + n);
          final offset = (start + 6 + (key.length + 1) * 2 + 3) & ~3;
          if (depth == 3 && keys.contains(key) && offset < start + n) {
            final item = value(offset, start + n).trim();
            if (item.isNotEmpty) {
              out.add(item);
              final target = info;
              if (target != null) {
                switch (key) {
                  case 'ProductName':
                    target.product = item;
                  case 'CompanyName':
                    target.publisher = item;
                  case 'OriginalFilename':
                    target.original = item;
                  case 'ProductVersion':
                    target.version = item;
                  case 'FileDescription':
                    if (target.product.isEmpty) target.product = item;
                  case 'FileVersion':
                    if (target.version.isEmpty) target.version = item;
                }
              }
            }
          } else if (depth == 0 && key == 'VS_VERSION_INFO' ||
              depth == 1 && key == 'StringFileInfo' ||
              depth == 2) {
            final skip = amount * (bytes.u16(start + 4) == 1 ? 2 : 1);
            walk((offset + skip + 3) & ~3, start + n, depth + 1);
          }
          start = (start + n + 3) & ~3;
        }
      }

      walk(0, bytes.length, 0);
      return out.toList();
    }
    return [];
  }

  Future<List<String>> apk() async {
    final tail = await range(size - min(size, 65557), min(size, 65557));
    int e = tail.length - 22;
    while (e >= 0 &&
        (tail.u32(e) != 0x06054b50 ||
            e + 22 + tail.u16(e + 20) != tail.length)) {
      e--;
    }
    if (e < 0) return [];
    final dir = await range(tail.u32(e + 16), tail.u32(e + 12));
    final entries = <String, int>{};
    for (int i = 0; i + 46 <= dir.length && dir.u32(i) == 0x02014b50;) {
      final n = dir.u16(i + 28);
      if (n == 19 || n == 14) {
        final filename = String.fromCharCodes(dir, i + 46, i + 46 + n);
        if (filename == 'AndroidManifest.xml' || filename == 'resources.arsc')
          entries[filename] = i;
      }
      i += 46 + n + dir.u16(i + 30) + dir.u16(i + 32);
    }
    Future<Uint8List> extract(String key) async {
      final i = entries[key]!;
      final start = dir.u32(i + 42),
          method = dir.u16(i + 10),
          len = dir.u32(i + 24);
      if (len > _cap || method != 0 && method != 8)
        throw const FormatException();
      final head = await range(start, 30);
      if (head.u32(0) != 0x04034b50) throw const FormatException();
      final bytes = await range(
        start + 30 + head.u16(26) + head.u16(28),
        dir.u32(i + 20),
      );
      if (method == 0) return bytes;
      final output = _Limited();
      final decoder = ZLibDecoder(raw: true).startChunkedConversion(output);
      for (int at = 0; at < bytes.length; at += 4096) {
        decoder.add(
          Uint8List.sublistView(bytes, at, min(at + 4096, bytes.length)),
        );
      }
      decoder.close();
      if (output.bytes.length != len) throw const FormatException();
      return output.bytes.takeBytes();
    }

    final xml = await extract('AndroidManifest.xml');
    String package = '', label = '', version = '';
    int id = 0;
    late _Pool pool;
    for (final node in _chunks(xml)) {
      if (node.u16(0) == 1) pool = _Pool(node);
      if (node.u16(0) != 0x102) continue;
      final pos = node.u16(2), tag = pool.get(node.u32(pos + 4));
      if (tag != 'manifest' && tag != 'application') continue;
      final count = node.u16(pos + 12), step = node.u16(pos + 10);
      if (count > 1024 || step < 20) break;
      int a = pos + node.u16(pos + 8);
      for (int i = 0; i < count; i++, a += step) {
        final k = pool.get(node.u32(a + 4)),
            type = node[a + 15],
            v = node.u32(a + 16);
        final text = pool.get(type == 3 ? v : node.u32(a + 8));
        if (tag == 'manifest' && k == 'package') package = text;
        if (tag == 'manifest' && k == 'versionName') version = text;
        if (tag == 'application' && k == 'label') {
          if (type == 1) {
            id = v;
          } else {
            label = text;
          }
        }
      }
      if (tag == 'application') break;
    }
    if (id != 0) {
      try {
        label = _resource(await extract('resources.arsc'), id);
      } catch (_) {}
    }
    info?.product = label;
    info?.id = package;
    info?.version = version;
    return [label, package, version].where((s) => s.isNotEmpty).toList();
  }
}

Iterable<Uint8List> _chunks(Uint8List data) sync* {
  final end = data.u32(4);
  if (end > data.length) throw const FormatException();
  int count = 0;
  for (int p = data.u16(2); p + 8 <= end;) {
    final n = data.u32(p + 4);
    if (n < 8 || p + n > end || ++count > 50000) throw const FormatException();
    yield Uint8List.sublistView(data, p, p + n);
    p += n;
  }
}

class _Pool {
  final Uint8List b;
  _Pool(this.b);
  String get(int i) {
    if (i >= b.u32(8)) return '';
    int p = b.u32(20) + b.u32(b.u16(2) + i * 4);
    if (b.u32(16) & 256 == 0) return b.wide(p + 2, b.u16(p));
    int len() {
      int n = b[p++];
      return n < 128 ? n : ((n & 127) << 8) + b[p++];
    }

    len();
    int n = len();
    if (n > 2048) return '';
    return utf8.decode(Uint8List.sublistView(b, p, p + n));
  }
}

String _resource(Uint8List arsc, int id) {
  late _Pool pool;
  for (final pack in _chunks(arsc)) {
    if (pack.u16(0) == 1) pool = _Pool(pack);
    if (pack.u16(0) != 0x200 || pack.u32(8) != id >> 24) continue;
    final index = id & 65535,
        type = ((id >> 16) & 255) - (pack.u16(2) >= 288 ? pack.u32(284) : 0);
    for (final t in _chunks(pack)) {
      if (t.u16(0) != 0x201 || t[8] != type) continue;
      final n = t.u32(12), at = t.u16(2);
      if (n > 65536) continue;
      int off = -1;
      if (t[9] & 1 != 0) {
        int lo = 0, hi = n - 1;
        while (lo <= hi) {
          final mid = (lo + hi) ~/ 2, p = at + mid * 4, key = t.u16(p);
          if (key == index) {
            off = t.u16(p + 2) * 4;
            break;
          }
          if (key < index) {
            lo = mid + 1;
          } else {
            hi = mid - 1;
          }
        }
      } else if (index < n) {
        if (t[9] & 2 != 0) {
          final s = t.u16(at + index * 2);
          if (s != 65535) off = s * 4;
        } else {
          off = t.u32(at + index * 4);
        }
      }
      if (off < 0 || off == 0xffffffff) continue;
      final p = t.u32(16) + off, flags = t.u16(p + 2);
      if (flags & 1 != 0) continue;
      final compact = flags & 8 != 0;
      final v = compact ? p : p + t.u16(p);
      if ((compact ? flags >> 8 : t[v + 3]) != 3) continue;
      final label = pool.get(t.u32(v + 4));
      if (label.isNotEmpty) return label;
    }
  }
  return '';
}
