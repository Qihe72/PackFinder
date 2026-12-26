import 'dart:io';
import 'dart:async';
import 'dart:convert';
import '../lib/catalog.dart';
import '../lib/download.dart';

Future<void> main() async {
  final c = Catalog();
  final releases = await c.releases(
    'beemdevelopment/Aegis',
    'Android',
    false,
    true,
  );
  c.close();
  final h = releases.firstWhere((x) => x.hash.length == 64);
  print('${h.file}  ${h.hash}');
  final root = Directory('build/net-test');
  await root.create(recursive: true);
  final first = Transfer(h, root, () {});
  final timer = Timer.periodic(const Duration(milliseconds: 15), (timer) {
    if (first.received > 150000 && first.received < first.total) {
      first.pause();
      timer.cancel();
    }
  });
  await first.start();
  timer.cancel();
  print('${first.status} ${first.received} ${first.error}');
  if (first.complete) {
    print('Too fast, recreating a confirmed partial');
    await first.cache.create();
    await File(
      '${first.cache.path}/0.part',
    ).writeAsBytes((await first.out.readAsBytes()).take(102400).toList());
  }
  final second = Transfer(
    Transfer.decode(jsonDecode(jsonEncode(first.record))),
    root,
    () {},
  );
  await second.start();
  print(
    '${second.status} reused=${second.reused} total=${second.received} hash=${second.actualHash} error=${second.error}',
  );
  if (!second.complete || second.actualHash != h.hash || second.reused == 0)
    exitCode = 1;
}
