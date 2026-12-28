import 'dart:async';
import 'dart:convert';
import 'dart:io';
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_localizations/flutter_localizations.dart';
import 'catalog.dart';
import 'download.dart';
import 'file_probe.dart';
import 'package:crypto/crypto.dart';
part 'workspace.dart';

const ink = Color(0xff152b44),
    blue = Color(0xff2359d7),
    muted = Color(0xff596f87),
    teal = Color(0xff007963),
    amber = Color(0xff9f5306),
    paper = Color(0xfff3f6fb);
const ch = MethodChannel('packfinder/device');
void main() => runApp(const Finder());

class Finder extends StatelessWidget {
  const Finder({super.key});
  @override
  Widget build(BuildContext context) => MaterialApp(
    title: '寻包',
    debugShowCheckedModeBanner: false,
    locale: const Locale('zh', 'CN'),
    supportedLocales: const [Locale('zh', 'CN')],
    localizationsDelegates: GlobalMaterialLocalizations.delegates,
    theme: ThemeData(
      useMaterial3: true,
      scaffoldBackgroundColor: paper,
      colorScheme: ColorScheme.fromSeed(
        seedColor: blue,
        primary: blue,
        surface: Colors.white,
      ),
      navigationBarTheme: const NavigationBarThemeData(
        height: 66,
        indicatorColor: Color(0xffe0ebff),
        backgroundColor: Colors.white,
      ),
      filledButtonTheme: FilledButtonThemeData(
        style: FilledButton.styleFrom(
          shape: RoundedRectangleBorder(
            borderRadius: BorderRadius.circular(13),
          ),
          minimumSize: const Size(42, 48),
        ),
      ),
      inputDecorationTheme: InputDecorationTheme(
        filled: true,
        fillColor: Colors.white,
        border: OutlineInputBorder(
          borderRadius: BorderRadius.circular(15),
          borderSide: BorderSide.none,
        ),
      ),
    ),
    home: const Home(),
  );
}

Widget label(
  String t, {
  double size = 14,
  Color color = ink,
  bool bold = false,
  int? lines,
}) => Text(
  t,
  maxLines: lines,
  overflow: lines == null ? null : TextOverflow.ellipsis,
  style: TextStyle(
    color: color,
    fontSize: size,
    height: 1.4,
    fontWeight: bold ? FontWeight.w700 : FontWeight.w400,
  ),
);
Widget gap([double n = 12]) => SizedBox(height: n, width: n);
Widget card(Widget child, {Color color = Colors.white, EdgeInsets? padding}) =>
    Container(
      padding: padding ?? const EdgeInsets.all(16),
      decoration: BoxDecoration(
        color: color,
        borderRadius: BorderRadius.circular(19),
        border: Border.all(color: const Color(0xffe4eaf3)),
      ),
      child: child,
    );
Widget pill(String t, Color c) => Container(
  padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 4),
  decoration: BoxDecoration(
    color: c.withValues(alpha: 0.085),
    borderRadius: BorderRadius.circular(8),
  ),
  child: label(t, color: c, bold: true, size: 11),
);

class Home extends StatefulWidget {
  const Home({super.key});
  @override
  State<Home> createState() => _HomeState();
}

class _HomeState extends State<Home> {
  final focus = FocusNode();
  SearchPlan? plan;
  Hit? selected;
  bool historyMode = false;
  final input = TextEditingController(), localInput = TextEditingController();
  final local = <Hit>[],
      installed = <Hit>[],
      saved = <Hit>[],
      tasks = <Transfer>[];
  final results = <String, Hit>{}, sources = <String, String>{};
  final ai = Ai();
  final history = <String>[];
  String os = Platform.isIOS ? 'iOS' : 'Android';
  int tab = 0, filter = 0;
  String last = '', region = 'cn';
  bool deep = false, busy = false, online = true, scanning = false;
  int reading = 0, otherLocal = 0;
  bool capped = false;
  Directory? root;
  Catalog? searcher;
  void redraw() {
    if (mounted) setState(() {});
  }

  void msg(String t) {
    if (!mounted) return;
    ScaffoldMessenger.of(context)
      ..hideCurrentSnackBar()
      ..showSnackBar(
        SnackBar(content: Text(t), behavior: SnackBarBehavior.floating),
      );
  }

  Future<T?> native<T>(String method, [String? arg]) async {
    try {
      return await ch.invokeMethod<T>(method, arg);
    } on PlatformException catch (e) {
      msg(e.message ?? '操作失败');
    } on MissingPluginException {
      return null;
    }
    return null;
  }

  @override
  void initState() {
    super.initState();
    initialize();
  }

  @override
  void dispose() {
    searcher?.close();
    focus.dispose();
    input.dispose();
    localInput.dispose();
    for (final t in tasks) {
      if (t.running) t.pause();
    }
    super.dispose();
  }

  Future<void> initialize() async {
    final path = await native<String>('root');
    if (path != null) {
      root = Directory(path);
      try {
        await for (final d in root!.list(followLinks: false)) {
          if (d is! Directory ||
              !d.path.split(Platform.pathSeparator).last.startsWith('.pf-'))
            continue;
          try {
            final m = jsonDecode(
              await File('${d.path}/task.json').readAsString(),
            );
            final task = Transfer(Transfer.decode(m), root!, redraw);
            if (task.cache.path == d.path) {
              task.status = '上次未完成';
              tasks.add(task);
            }
          } catch (_) {}
        }
        await loadSaved();
      } catch (_) {
        msg('无法读取下载记录');
      }
    }
    if (Platform.isAndroid) {
      final list = await native<List>('apps');
      for (final m in list ?? []) {
        installed.add(
          Hit(
            m['name'],
            '已安装',
            'Android',
            'app:${m['id']}',
            detail: m['id'],
            package: m['id'],
            version: txt(m['version']),
            local: true,
            score: 1,
          ),
        );
      }
      if (last.isNotEmpty) collectLocal(plan?.query ?? Query(last));
      redraw();
    }
  }

  String fileOs(String n) => switch (n.split('.').last.toLowerCase()) {
    'apk' || 'xapk' || 'apks' || 'apkm' => 'Android',
    'ipa' => 'iOS',
    'exe' || 'msi' || 'msix' || 'msixbundle' => 'Windows',
    _ => '压缩包',
  };
  Future<void> loadSaved() async {
    if (root == null) return;
    final files = await root!
        .list(followLinks: false)
        .where((f) => f is File)
        .toList();
    final found = <Hit>[];
    for (final f in files) {
      final n = f.uri.pathSegments.last;
      if (!RegExp(
        r'\.(apk|apks|apkm|xapk|ipa|msi|msix|msixbundle|zip|exe)$',
        caseSensitive: false,
      ).hasMatch(n))
        continue;
      found.add(
        Hit(
          n,
          '已保存',
          fileOs(n),
          f.path,
          detail: sizeText(await (f as File).length()),
          bytes: await f.length(),
          version: inferVersion(n),
          fromName: true,
          local: true,
          score: 0,
        ),
      );
    }
    saved
      ..clear()
      ..addAll(found);
    updateLocal();
    unawaited(enrich(saved, const {}));
  }

  void updateLocal() {
    if (last.isNotEmpty) collectLocal(plan?.query ?? Query(last));
    redraw();
  }

  Future<void> enrich(List<Hit> items, Map<String, int> sizes) async {
    if (!mounted || items.isEmpty) return;
    final snapshot = items.toList();
    reading++;
    redraw();
    try {
      for (int i = 0; i < snapshot.length; i++) {
        final h = snapshot[i];
        if (!mounted || i >= items.length || !identical(items[i], h)) break;
        if (!RegExp(r'\.(exe|apk)$', caseSensitive: false).hasMatch(h.name))
          continue;
        final info = ProbeInfo();
        final fields = await probePackage(
          h.name,
          h.url,
          info: info,
          length: sizes[h.url],
          provider: !h.url.startsWith('content://')
              ? null
              : (offset, length) async {
                  final data = await ch
                      .invokeMethod<Uint8List>('slice', {
                        'id': h.url,
                        'offset': offset,
                        'length': length,
                      })
                      .timeout(const Duration(seconds: 4));
                  if (data == null) throw const FileSystemException();
                  return data;
                },
        );
        if (!mounted || i >= items.length || !identical(items[i], h)) break;
        if (fields.isEmpty) continue;
        items[i] = Hit(
          h.name,
          h.source,
          h.os,
          h.url,
          detail: [
            fields.join(' · '),
            h.detail,
          ].where((s) => s.isNotEmpty).join('\n'),
          score: h.score,
          product: info.product,
          package: info.id,
          original: info.original,
          publisher: info.publisher,
          bytes: info.size > 0 ? info.size : h.bytes,
          version: info.version.isNotEmpty ? info.version : h.version,
          fromName: info.version.isEmpty && h.version.isNotEmpty,
          local: true,
        );
        if (i % 10 == 0) updateLocal();
      }
    } finally {
      reading--;
      if (mounted) updateLocal();
    }
  }

  Future<void> pick() async {
    if (scanning) return;
    setState(() => scanning = true);
    final list = await native<List>('pick');
    if (!mounted) return;
    if (list != null) {
      final sizes = <String, int>{};
      local.clear();
      for (final m in list) {
        final size = int.tryParse(txt(m['size']));
        if (size != null) sizes[m['id']] = size;
        local.add(
          Hit(
            m['name'],
            '授权目录',
            fileOs(m['name']),
            m['id'],
            detail: txt(m['folder']),
            bytes: size ?? 0,
            version: inferVersion(m['name']),
            fromName: true,
            local: true,
            score: 0,
          ),
        );
      }
      capped = local.length >= 500;
      msg(capped ? '已列出 500 个文件，可选更小的文件夹继续查找' : '找到 ${local.length} 个候选文件');
      updateLocal();
      unawaited(enrich(local, sizes));
    }
    scanning = false;
    redraw();
  }

  void collectLocal(Query q) {
    results.removeWhere((_, h) => h.local);
    otherLocal = 0;
    for (final h in [...local, ...installed, ...saved, ?selected]) {
      if (plan?.installed == true && !h.installed ||
          plan?.local == true && h.installed)
        continue;
      if (!q.localMatch(h)) continue;
      if (os == '全部' || os == h.os || h.os == '压缩包') {
        results[h.key] = h;
      } else {
        otherLocal++;
      }
    }
  }

  Future<void> search([String? next]) async {
    final term = (next ?? input.text).trim();
    if (next != null) input.text = term;
    final parsed = SearchPlan(term, os, history: historyMode);
    if (!parsed.valid) {
      msg('请输入软件名称');
      return;
    }
    FocusScope.of(context).unfocus();
    searcher?.close();
    final c = Catalog();
    searcher = c;
    plan = parsed;
    if (parsed.explicitPlatform) os = parsed.platform;
    final q = parsed.query;
    final remote = online && !parsed.offline;
    setState(() {
      last = term;
      tab = 0;
      filter = parsed.offline ? 2 : 0;
      busy = remote;
      results.clear();
      sources.clear();
      collectLocal(q);
      history.remove(term);
      history.insert(0, term);
      if (history.length > 6) history.removeLast();
    });
    if (!remote) {
      c.close();
      return;
    }
    try {
      await c.run(q, os, deep, ai, region, (name, hits, err) {
        if (!mounted || c != searcher || c.closed) return;
        sources[name] = err ?? '${hits.length} 条';
        for (final h in hits) {
          if (!https(h.url)) continue;
          final old = results[h.key];
          if (old == null ||
              old.hash.isEmpty && h.hash.isNotEmpty ||
              old.score > h.score && h.hash.isNotEmpty)
            results[h.key] = h;
        }
        redraw();
      }, requested: parsed.version);
    } finally {
      c.close();
      if (searcher == c) {
        busy = false;
        redraw();
      }
    }
  }

  void clear() {
    searcher?.close();
    setState(() {
      busy = false;
      last = '';
      historyMode = false;
      plan = null;
      input.clear();
      results.clear();
      sources.clear();
    });
  }

  Future<bool> confirm(String title, String body, String action) async =>
      await showDialog<bool>(
        context: context,
        builder: (ctx) => AlertDialog(
          title: Text(title),
          content: Text(body),
          actions: [
            TextButton(
              onPressed: () => Navigator.pop(ctx, false),
              child: const Text('返回'),
            ),
            FilledButton(
              onPressed: () => Navigator.pop(ctx, true),
              child: Text(action),
            ),
          ],
        ),
      ) ??
      false;
  Future<void> web(String url, {bool warn = false}) async {
    if (!https(url)) {
      msg('没有可用的 HTTPS 链接');
      return;
    }
    if (warn &&
        !await confirm(
          '第三方线索',
          '目标域名  ${Uri.parse(url).host}\n链接内容和文件真伪未经确认，请核对发布者后再使用。',
          '在浏览器中查看',
        ))
      return;
    await native('web', url);
  }

  void copy(String s) {
    Clipboard.setData(ClipboardData(text: s));
    msg('已复制');
  }

  Future<void> run(Transfer t) async {
    if (tasks.any((x) => x.running)) {
      msg('请先暂停当前任务，再继续其他下载');
      return;
    }
    await t.start();
    if (t.complete) {
      await loadSaved();
      if (last.isNotEmpty) collectLocal(plan?.query ?? Query(last));
      redraw();
    }
  }

  Future<void> download(Hit h) async {
    if (root == null) {
      msg('本机存储不可用');
      return;
    }
    if (h.risky || h.hash.isEmpty) {
      if (!await confirm(
        '核对下载来源',
        '${Uri.parse(h.file).host}\n${h.risky ? '此项目未确认属于原作者。' : ''}${h.hash.isEmpty ? '来源未提供 SHA256，无法验证文件是否与发布版本一致。' : '校验值只核对文件是否一致。'}\n仅保存文件，不会自动安装。',
        '仍然保存',
      ))
        return;
    }
    final job = Transfer(h, root!, redraw);
    if (!mounted) return;
    final prior = tasks.where((t) => t.id == job.id).firstOrNull;
    setState(() {
      tab = 2;
      if (prior == null) tasks.insert(0, job);
    });
    if (prior == null) await run(job);
  }

  Future<void> exportApp(Hit h) async {
    if (!await confirm(
      '导出已安装应用',
      '仅备份应用安装文件，不包含账号和用户数据。分包应用会导出 ZIP，不能直接作为单个 APK 安装。请只导出你有权备份的应用。',
      '开始导出',
    ))
      return;
    msg('正在导出…');
    final path = await native<String>('export', h.detail);
    if (path != null) {
      await loadSaved();
      if (mounted) setState(() => tab = 2);
      msg(path.endsWith('.zip') ? '分包应用已保存为 ZIP' : 'APK 已保存');
    }
  }

  void sheet(Widget child) {
    showModalBottomSheet(
      context: context,
      showDragHandle: true,
      isScrollControlled: true,
      useSafeArea: true,
      backgroundColor: Colors.white,
      builder: (ctx) => SingleChildScrollView(
        padding: EdgeInsets.fromLTRB(
          22,
          0,
          22,
          28 + MediaQuery.viewInsetsOf(ctx).bottom,
        ),
        child: child,
      ),
    );
  }

  void details(Hit h) {
    final app = h.url.startsWith('app:');
    void act(VoidCallback work) {
      Navigator.pop(context);
      work();
    }

    sheet(
      Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Wrap(
            spacing: 7,
            runSpacing: 6,
            children: [
              pill(h.source, blue),
              pill(h.os, teal),
              if (h.risky) pill('来源待核实', amber),
            ],
          ),
          gap(),
          label(h.name, size: 22, bold: true),
          gap(5),
          if (h.product.isNotEmpty) label(h.product, bold: true),
          if (h.package.isNotEmpty)
            label('包名或 ID  ${h.package}', color: muted, size: 13),
          if (h.detail.isNotEmpty) label(h.detail, color: muted),
          if (h.local && plan != null && h.folderOnly(plan!.query))
            label('仅上级目录匹配，应用身份待核实', color: amber),
          if (h.fromName && h.version.isNotEmpty)
            label('版本来自文件名', color: amber, size: 12),
          if (h.version.isEmpty) label('版本  未知', color: muted, size: 13),
          label(
            '发布者  ${h.publisher.isEmpty ? '未知' : h.publisher}',
            color: muted,
            size: 13,
          ),
          label(
            '大小  ${h.bytes > 0
                ? sizeText(h.bytes)
                : h.size.isNotEmpty
                ? '约 ${h.size}'
                : '未知'}   ·   数字签名  未知',
            color: muted,
            size: 13,
          ),
          if (!h.local)
            label(
              '${h.origin} · ${h.warning}',
              color: h.risky ? amber : muted,
              size: 13,
            ),
          if (h.hash.isEmpty && !h.local)
            label('SHA256  未提供', color: muted, size: 12),
          if (h.version.isNotEmpty || h.date.isNotEmpty)
            label('${h.version}   ${h.date}', color: muted),
          gap(),
          if (!h.local) ...[
            label(h.file.isEmpty ? '页面地址' : '安装包地址', bold: true),
            gap(4),
            SelectableText(
              h.file.isEmpty ? h.url : h.file,
              style: const TextStyle(fontSize: 13, color: blue),
            ),
            if (h.file.isNotEmpty) ...[
              gap(),
              label('原始发布页', bold: true),
              SelectableText(
                h.url,
                style: const TextStyle(fontSize: 13, color: blue),
              ),
            ],
            if (h.source == 'WinGet' && h.file.isEmpty && h.package.isNotEmpty)
              FilledButton(
                onPressed: () => act(() => loadWin(h)),
                child: const Text('读取该版本安装包'),
              ),
            if (h.hash.isNotEmpty) ...[
              gap(),
              label('SHA256', bold: true),
              SelectableText(
                h.hash,
                style: const TextStyle(fontSize: 12, color: muted),
              ),
            ],
            if (h.file.isNotEmpty && h.hash.isEmpty)
              label('此来源未提供校验值', color: amber),
            if (h.os == 'iOS' && h.file.isNotEmpty)
              label('IPA 仅保存，安装需自行签名。', color: amber),
            if (h.risky) label('仅为第三方线索，尚未核实发布者及文件真实性。', color: amber),
            gap(18),
            if (h.file.isNotEmpty && !h.risky)
              FilledButton.icon(
                onPressed: () => act(() => download(h)),
                icon: const Icon(Icons.download_rounded),
                label: const Text('下载安装包'),
              ),
            OutlinedButton(
              onPressed: () => act(() => web(h.url, warn: h.risky)),
              child: Text(h.file.isNotEmpty ? '查看发布页' : '打开来源页面'),
            ),
            TextButton(
              onPressed: () => act(() => copy(h.file.isEmpty ? h.url : h.file)),
              child: const Text('复制链接'),
            ),
          ] else if (app) ...[
            FilledButton(
              onPressed: () => act(() => exportApp(h)),
              child: const Text('导出安装文件'),
            ),
            TextButton(
              onPressed: () => act(() => search(h.name)),
              child: const Text('查询可用版本'),
            ),
          ] else ...[
            label(h.url, color: muted, size: 12),
            Wrap(
              children: [
                TextButton(
                  onPressed: () => act(() => fileHash(h)),
                  child: const Text('计算 SHA256'),
                ),
                TextButton(
                  onPressed: () => act(() => findVersions(h)),
                  child: const Text('查找各版本'),
                ),
              ],
            ),
            gap(),
            if (Platform.isAndroid && h.source == '已保存')
              OutlinedButton(
                onPressed: () => act(() => save(h.url)),
                child: const Text('另存到手机文件夹'),
              ),
            FilledButton.icon(
              onPressed: () => act(() => native('share', h.url)),
              icon: const Icon(Icons.ios_share),
              label: const Text('保存到其他位置或分享'),
            ),
          ],
        ],
      ),
    );
  }

  Future<void> save(String file) async {
    if (await native<bool>('save', file) == true) msg('已保存到所选位置');
  }

  void settings() {
    final endpoint = TextEditingController(text: ai.endpoint),
        model = TextEditingController(text: ai.model),
        key = TextEditingController(text: ai.key);
    String area = region;
    bool access = online;
    sheet(
      StatefulBuilder(
        builder: (ctx, refresh) => Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            label('检索设置', size: 22, bold: true),
            gap(),
            SwitchListTile(
              contentPadding: EdgeInsets.zero,
              value: access,
              onChanged: (v) => refresh(() => access = v),
              title: const Text('联网搜索'),
              subtitle: const Text('仅向来源发送关键词。本机列表和目录留在设备上。'),
            ),
            DropdownButtonFormField<String>(
              initialValue: area,
              decoration: const InputDecoration(
                labelText: 'App Store 商店地区',
                filled: false,
              ),
              items: const [
                DropdownMenuItem(value: 'cn', child: Text('中国大陆')),
                DropdownMenuItem(value: 'hk', child: Text('中国香港')),
                DropdownMenuItem(value: 'us', child: Text('美国')),
              ],
              onChanged: (v) => area = v!,
            ),
            gap(20),
            label('AI 别名扩展  ·  可选', bold: true, size: 16),
            gap(5),
            label(
              '无需 API 即可免费检索。配置后，深度检索会把软件名发送到指定的 OpenAI 兼容接口，调用可能产生费用。配置只在本次运行中保留。',
              size: 13,
              color: muted,
            ),
            for (final pair in [
              (endpoint, '完整 HTTPS 地址，如 …/v1/chat/completions'),
              (model, '模型名称'),
              (key, 'API Key'),
            ])
              TextField(
                controller: pair.$1,
                obscureText: pair.$1 == key,
                enableSuggestions: false,
                autocorrect: false,
                decoration: InputDecoration(labelText: pair.$2, filled: false),
              ),
            gap(),
            FilledButton(
              onPressed: () async {
                final url = endpoint.text.trim();
                if ((url.isNotEmpty ||
                        model.text.isNotEmpty ||
                        key.text.isNotEmpty) &&
                    (!https(url) || model.text.trim().isEmpty)) {
                  await confirm(
                    '配置不完整',
                    '请提供 HTTPS 地址和模型名称，或清空三项以关闭 AI。',
                    '知道了',
                  );
                  return;
                }
                if (!mounted) return;
                Navigator.pop(context);
                setState(() {
                  online = access;
                  region = area;
                  ai.endpoint = url;
                  ai.model = model.text.trim();
                  ai.key = key.text.trim();
                });
                if (last.isNotEmpty) search(last);
              },
              child: const Text('应用设置'),
            ),
            TextButton(
              onPressed: () {
                endpoint.clear();
                model.clear();
                key.clear();
              },
              child: const Text('清空接口信息'),
            ),
          ],
        ),
      ),
    );
  }

  Widget row(Hit h) {
    final color = h.local
        ? teal
        : h.risky
        ? amber
        : blue;
    final icon = h.local
        ? (h.url.startsWith('app:')
              ? Icons.apps_rounded
              : Icons.folder_open_rounded)
        : h.file.isNotEmpty
        ? Icons.inventory_2_outlined
        : h.risky
        ? Icons.link_rounded
        : Icons.public;
    return Padding(
      padding: const EdgeInsets.only(bottom: 9),
      child: Material(
        color: Colors.white,
        borderRadius: BorderRadius.circular(16),
        child: InkWell(
          onTap: () => details(h),
          borderRadius: BorderRadius.circular(16),
          child: Padding(
            padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 14),
            child: Row(
              children: [
                Container(
                  padding: const EdgeInsets.all(10),
                  decoration: BoxDecoration(
                    color: color.withValues(alpha: 0.08),
                    borderRadius: BorderRadius.circular(13),
                  ),
                  child: Icon(icon, color: color, size: 22),
                ),
                gap(11),
                Expanded(
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      label(h.name, bold: true, size: 15, lines: 2),
                      gap(4),
                      label(
                        [
                          h.os,
                          h.source,
                          h.version,
                          h.date,
                        ].where((v) => v.isNotEmpty).join(' · '),
                        color: color,
                        size: 12,
                        lines: 2,
                      ),
                      if (h.filename.isNotEmpty || h.detail.isNotEmpty)
                        Padding(
                          padding: const EdgeInsets.only(top: 3),
                          child: label(
                            h.filename.isNotEmpty ? h.filename : h.detail,
                            color: muted,
                            size: 12,
                            lines: 2,
                          ),
                        ),
                      if (h.risky)
                        label(
                          '${h.highRisk ? '高风险' : '待核实'} · ${h.origin}',
                          size: 11,
                          color: amber,
                        ),
                    ],
                  ),
                ),
                gap(4),
                Icon(
                  h.file.isEmpty
                      ? Icons.chevron_right
                      : Icons.download_outlined,
                  size: 20,
                  color: color,
                ),
              ],
            ),
          ),
        ),
      ),
    );
  }

  Widget heading(String name, {String? caption}) => Padding(
    padding: const EdgeInsets.only(top: 19, bottom: 10),
    child: Row(
      children: [
        Expanded(child: label(name, size: 16, bold: true)),
        if (caption != null) label(caption, size: 12, color: muted),
      ],
    ),
  );
  Widget choose(List<String> tags, String selected, ValueChanged<String> tap) =>
      SingleChildScrollView(
        scrollDirection: Axis.horizontal,
        child: Row(
          children: [
            for (final t in tags)
              Padding(
                padding: const EdgeInsets.only(right: 6),
                child: Material(
                  borderRadius: BorderRadius.circular(12),
                  color: t == selected ? ink : const Color(0xffe5ebf4),
                  child: InkWell(
                    borderRadius: BorderRadius.circular(12),
                    onTap: () => tap(t),
                    child: Padding(
                      padding: const EdgeInsets.symmetric(
                        vertical: 10,
                        horizontal: 14,
                      ),
                      child: label(
                        t,
                        bold: true,
                        size: 13,
                        color: t == selected ? Colors.white : muted,
                      ),
                    ),
                  ),
                ),
              ),
          ],
        ),
      );
  Widget words(List<String> list) => Wrap(
    spacing: 8,
    runSpacing: 8,
    children: list
        .map(
          (s) => ActionChip(
            label: Text(s),
            onPressed: () => search(s),
            backgroundColor: Colors.white,
            side: const BorderSide(color: Color(0xffdce5f0)),
          ),
        )
        .toList(),
  );
  Widget searchPage() {
    final list = results.values
        .where(
          (h) => switch (filter) {
            1 => h.file.isNotEmpty && !h.risky,
            2 => h.local,
            3 => h.risky,
            _ => true,
          },
        )
        .toList();
    list.sort((a, b) {
      final score = a.score.compareTo(b.score);
      return score != 0 ? score : b.date.compareTo(a.date);
    });
    const filters = ['应用', '可下载', '本机文件', '待核实', '全部来源'];
    final grouped = filter == 0 && plan != null && list.isNotEmpty;
    final apps = grouped ? AppGroup.build(list, plan!) : <AppGroup>[];
    return ListView(
      padding: const EdgeInsets.fromLTRB(17, 4, 17, 30),
      children: [
        Container(
          decoration: BoxDecoration(
            borderRadius: BorderRadius.circular(18),
            color: Colors.white,
            border: Border.all(color: const Color(0xffcad9f2)),
          ),
          padding: const EdgeInsets.all(6),
          child: Row(
            children: [
              Expanded(
                child: TextField(
                  controller: input,
                  focusNode: focus,
                  maxLength: 90,
                  textInputAction: TextInputAction.search,
                  onSubmitted: (v) => search(),
                  onChanged: (_) => redraw(),
                  decoration: InputDecoration(
                    counterText: '',
                    prefixIcon: const Icon(Icons.search_rounded, color: muted),
                    hintText: historyMode ? '应用名或指定版本' : '应用名、文件名或版本',
                    hintStyle: const TextStyle(fontSize: 15, color: muted),
                    contentPadding: const EdgeInsets.symmetric(vertical: 14),
                    suffixIcon: input.text.isEmpty
                        ? null
                        : IconButton(
                            onPressed: clear,
                            icon: const Icon(Icons.close, size: 17),
                          ),
                  ),
                ),
              ),
              FilledButton(
                onPressed: busy && last == input.text.trim()
                    ? () {
                        searcher?.close();
                        setState(() => busy = false);
                      }
                    : () => search(),
                style: FilledButton.styleFrom(
                  padding: const EdgeInsets.symmetric(horizontal: 17),
                ),
                child: Text(busy && last == input.text.trim() ? '停止' : '搜索'),
              ),
            ],
          ),
        ),
        gap(),
        choose(platforms, os, (v) {
          final current = plan;
          if (current != null && current.filename && v != current.platform) {
            msg('文件名按扩展名查找，清空搜索后可切换平台');
            return;
          }
          setState(() => os = v);
          if (last.isNotEmpty) search(current?.withoutPlatform ?? last);
        }),
        gap(),
        card(
          Row(
            children: [
              Icon(Icons.travel_explore_rounded, color: deep ? blue : muted),
              gap(10),
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    label(online ? '深度检索' : '仅搜索本机', bold: true),
                    label(
                      online ? '补充更多旧版、论坛和网盘线索' : '在设置中开启联网搜索',
                      color: muted,
                      size: 12,
                    ),
                  ],
                ),
              ),
              Switch(
                value: deep && online,
                onChanged: online
                    ? (v) {
                        setState(() => deep = v);
                        if (last.isNotEmpty) search(last);
                      }
                    : null,
              ),
            ],
          ),
          padding: const EdgeInsets.fromLTRB(14, 9, 8, 9),
        ),
        if (busy) ...[gap(), const LinearProgressIndicator(minHeight: 3)],
        if (last.isEmpty) ...[
          landing(),
        ] else ...[
          heading(plan?.summary ?? last, caption: '${results.length} 条结果'),
          if (reading > 0) label('正在识别本机安装包…', color: muted, size: 13),
          if (capped) label('目录已达 500 个文件，可选择更小的子目录。', color: amber, size: 13),
          if (otherLocal > 0)
            TextButton(
              onPressed: () {
                setState(() {
                  tab = 1;
                  localInput.text = plan?.name ?? last;
                });
              },
              child: Text('还有 $otherLocal 条其他平台的本机结果，查看本机文件'),
            ),
          choose(
            filters,
            filters[filter],
            (v) => setState(() => filter = filters.indexOf(v)),
          ),
          gap(),
          if (online)
            ExpansionTile(
              tilePadding: EdgeInsets.zero,
              childrenPadding: const EdgeInsets.only(bottom: 12),
              shape: const Border(),
              title: label(
                '来源状态  ·  ${sources.length} 项已响应',
                color: muted,
                size: 13,
              ),
              children: [
                for (final s in sources.entries)
                  Row(
                    children: [
                      Expanded(child: label(s.key, lines: 1, size: 12)),
                      label(
                        s.value,
                        color: s.value.endsWith('条') ? teal : amber,
                        size: 12,
                      ),
                    ],
                  ),
              ],
            ),
          if (list.isEmpty)
            card(
              label(
                busy || reading > 0
                    ? '正在查询可用来源…'
                    : '当前分类没有结果。查找改名的安装包时，请到「本机」选择含应用名称的上级文件夹。',
                color: muted,
              ),
            ),
          if (grouped) ...apps.map(application) else ...list.map(row),
          if (online && !(plan?.offline ?? false)) ...[
            heading('在其他网站继续找', caption: '浏览器打开'),
            Wrap(
              spacing: 7,
              children: [
                for (final e in moreLinks(last, os).entries)
                  ActionChip(
                    label: Text('${e.key} ↗'),
                    onPressed: () => web(
                      e.value,
                      warn: ['APKPure', 'APKMirror', '网盘线索'].contains(e.key),
                    ),
                  ),
              ],
            ),
          ],
        ],
      ],
    );
  }

  Widget filesPage() {
    final q = Query(localInput.text.trim());
    final visible = [
      ?selected,
      ...saved,
      ...local,
      ...installed,
    ].where((h) => q.raw.isEmpty || q.localMatch(h)).toList();
    return ListView.builder(
      padding: const EdgeInsets.symmetric(horizontal: 17),
      itemCount: visible.length + 1,
      itemBuilder: (_, i) => i != 0
          ? row(visible[i - 1])
          : Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                TextField(
                  controller: localInput,
                  onChanged: (_) => redraw(),
                  decoration: const InputDecoration(
                    prefixIcon: Icon(Icons.search),
                    hintText: '筛选本机文件与应用',
                  ),
                ),
                gap(),
                FilledButton.icon(
                  onPressed: scanning ? null : pick,
                  icon: const Icon(Icons.create_new_folder_outlined),
                  label: Text(scanning ? '正在读取…' : '选择文件夹'),
                ),
                gap(),
                label(
                  '支持按文件名、上级目录、APK 包名和 EXE 产品信息搜索。在本机读取文件信息，最多列出 500 个文件。${Platform.isIOS ? 'iOS 不允许枚举所有已装应用。' : '点选可见应用可导出安装文件。'}',
                  color: muted,
                  size: 13,
                ),
                if (reading > 0) label('正在识别安装包…', color: muted, size: 13),
                if (capped)
                  label('已达文件上限，找不到时请选更小的子目录。', color: amber, size: 13),
                TextButton.icon(
                  onPressed: scanning ? null : pickOne,
                  icon: const Icon(Icons.document_scanner_outlined),
                  label: const Text('识别安装包'),
                ),
                heading('本机结果', caption: '${visible.length} 项'),
              ],
            ),
    );
  }

  Widget downloadsPage() => ListView(
    padding: const EdgeInsets.symmetric(horizontal: 17),
    children: [
      if (tasks.isEmpty && saved.isEmpty)
        card(
          Column(
            children: [
              gap(25),
              const Icon(Icons.cloud_download_outlined, color: blue, size: 44),
              gap(),
              label('还没有下载任务', size: 17, bold: true),
              gap(5),
              label('从搜索结果中选择带下载标记的安装包。', color: muted),
              gap(18),
              FilledButton(
                onPressed: () => setState(() => tab = 0),
                child: const Text('去搜索'),
              ),
              gap(20),
            ],
          ),
        ),
      if (tasks.isNotEmpty) ...[
        label('下载时请保持前台运行。支持续传的任务可在重新打开后手动继续。', size: 12, color: muted),
        gap(),
      ],
      for (final t in tasks) ...[
        card(
          Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              label(t.item.filename, bold: true, lines: 2),
              gap(5),
              label(
                t.status,
                color: t.complete
                    ? teal
                    : t.error.isNotEmpty
                    ? amber
                    : blue,
                size: 13,
              ),
              gap(),
              LinearProgressIndicator(
                borderRadius: BorderRadius.circular(10),
                minHeight: 7,
                value: t.total > 0
                    ? (t.received / t.total).clamp(0, 1)
                    : t.running
                    ? null
                    : 0,
              ),
              gap(8),
              label(
                '${sizeText(t.received)}${t.total > 0 ? ' / ${sizeText(t.total)}' : ''}${t.running ? '   ·   ${sizeText(t.rate)}/秒' : ''}',
                size: 12,
                color: muted,
              ),
              if (t.retries > 0 || t.reused > 0)
                label(
                  '已复用 ${sizeText(t.reused)}  ·  重试 ${t.retries} 次',
                  size: 12,
                  color: muted,
                ),
              if (t.error.isNotEmpty) label(t.error, size: 13, color: amber),
              Wrap(
                alignment: WrapAlignment.end,
                children: [
                  if (t.actualHash != '' && t.complete)
                    TextButton(
                      onPressed: () => copy(t.actualHash),
                      child: const Text('复制 SHA256'),
                    ),
                  if (t.complete && Platform.isAndroid)
                    TextButton(
                      onPressed: () => save(t.out.path),
                      child: const Text('另存为'),
                    ),
                  TextButton(
                    onPressed: () {
                      if (t.complete) {
                        native('share', t.out.path);
                      } else if (t.running) {
                        t.pause();
                      } else {
                        run(t);
                      }
                    },
                    child: Text(
                      t.complete
                          ? '保存或分享'
                          : t.running
                          ? '暂停'
                          : '继续下载',
                    ),
                  ),
                ],
              ),
            ],
          ),
        ),
        gap(),
      ],
      heading('已保存', caption: '${saved.length} 项'),
      ...saved.map(row),
    ],
  );
  @override
  Widget build(BuildContext context) => Scaffold(
    appBar: AppBar(
      backgroundColor: paper,
      surfaceTintColor: paper,
      toolbarHeight: 74,
      titleSpacing: 17,
      title: Row(
        children: [
          Container(
            decoration: BoxDecoration(
              color: blue,
              borderRadius: BorderRadius.circular(13),
            ),
            padding: const EdgeInsets.all(9),
            child: const Icon(
              Icons.inventory_2_outlined,
              color: Colors.white,
              size: 23,
            ),
          ),
          gap(11),
          label(['寻包', '本机文件', '下载管理'][tab], bold: true, size: 22),
          if (tab == 0) ...[
            gap(8),
            Flexible(
              child: FittedBox(
                fit: BoxFit.scaleDown,
                child: label('PackFinder', color: muted, bold: true, size: 14),
              ),
            ),
          ],
        ],
      ),
      actions: [
        IconButton(
          onPressed: settings,
          tooltip: '检索设置',
          icon: const Icon(Icons.tune_rounded, color: ink),
        ),
        gap(6),
      ],
    ),
    body: SafeArea(
      top: false,
      child: Center(
        child: ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 730),
          child: [searchPage, filesPage, downloadsPage][tab](),
        ),
      ),
    ),
    bottomNavigationBar: NavigationBar(
      selectedIndex: tab,
      onDestinationSelected: (v) {
        FocusScope.of(context).unfocus();
        setState(() => tab = v);
        if (v == 2) loadSaved();
      },
      destinations: [
        const NavigationDestination(
          icon: Icon(Icons.search_rounded),
          label: '搜索',
        ),
        const NavigationDestination(
          icon: Icon(Icons.folder_outlined),
          label: '本机',
        ),
        NavigationDestination(
          icon: Badge(
            isLabelVisible: tasks.any((t) => t.running),
            child: const Icon(Icons.downloading_rounded),
          ),
          label: '下载',
        ),
      ],
    ),
  );
}
