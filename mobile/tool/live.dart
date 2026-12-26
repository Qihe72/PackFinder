import '../lib/catalog.dart';

Future<void> main() async {
  for (final (name, os, deep) in [
    ('Termux', 'Android', true),
    ('微信', 'iOS', false),
    ('CC Switch', 'Windows', false),
  ]) {
    final c = Catalog();
    final items = <Hit>[];
    await c.run(Query(name), os, deep, Ai(), 'cn', (s, h, e) {
      print('$name $s ${h.length} ${e ?? ''}');
      items.addAll(h);
    });
    for (final h in items.where((e) => e.file.isNotEmpty).take(3)) {
      print('${h.source} ${h.filename} ${h.hash.length}');
    }
    c.close();
  }
}
