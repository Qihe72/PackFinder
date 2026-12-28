part of 'main.dart';

extension _DiscoveryViews on _HomeState {
  void startMode(bool versions) {
    historyMode = versions;
    redraw();
    if (input.text.trim().isNotEmpty) {
      search();
    } else {
      focus.requestFocus();
    }
  }

  Future<void> pickOne() async {
    if (scanning) return;
    scanning = true;
    redraw();
    try {
      final m = await native<Map>('pickFile');
      if (!mounted || m == null) return;
      final name = txt(m['name']),
          path = txt(m['id']),
          size = int.tryParse(txt(m['size'])) ?? 0;
      if (path.isEmpty) return;
      final files = [
        Hit(
          name,
          '单个文件',
          fileOs(name),
          path,
          local: true,
          bytes: size,
          score: 0,
          version: inferVersion(name),
          fromName: true,
        ),
      ];
      await enrich(files, {path: size});
      if (!mounted) return;
      selected = files.first;
      updateLocal();
      details(files.first);
    } finally {
      scanning = false;
      redraw();
    }
  }

  Future<void> fileHash(Hit h) async {
    msg('正在本机计算 SHA256…');
    try {
      final value = h.url.startsWith('content://')
          ? await native<String>('digest', h.url)
          : (await sha256.bind(File(h.url).openRead()).first).toString();
      if (!mounted || value == null) return;
      sheet(
        Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            label('SHA256', size: 20, bold: true),
            gap(),
            label(h.name),
            gap(),
            SelectableText(value),
            gap(),
            label('请与原发布者公布的值比对。文件摘要不能单独证明来源。', color: muted),
            gap(),
            FilledButton(
              onPressed: () => copy(value),
              child: const Text('复制 SHA256'),
            ),
          ],
        ),
      );
    } catch (_) {
      msg('无法读取完整文件，请重新授权。');
    }
  }

  void findVersions(Hit h) {
    historyMode = true;
    if (platforms.contains(h.os)) os = h.os;
    final alias = h.package.isEmpty ? null : Query(h.package);
    final name = alias != null && alias.entry[1].isNotEmpty
        ? alias.keyword
        : h.product.isNotEmpty
        ? h.product
        : h.package.isNotEmpty
        ? h.package
        : h.cleanName;
    if (_ciName(name)) {
      clear();
      focus.requestFocus();
      msg('应用名未知，请输入名称');
      return;
    }
    search(name);
  }

  bool _ciName(String name) => RegExp(
    r'^(base\d*|install|setup)?$',
    caseSensitive: false,
  ).hasMatch(name);
  Future<void> loadWin(Hit h) async {
    final c = Catalog();
    msg('正在读取 WinGet 清单…');
    try {
      final list = await c.winFiles(Query(h.name), h.package, h.version);
      if (!mounted) return;
      if (list.isEmpty) {
        msg('这个版本没有可直接下载的清单，请查看原始来源');
        return;
      }
      sheet(
        Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            label('选择安装包 · ${h.version}', size: 18, bold: true),
            gap(),
            ...list.map(row),
          ],
        ),
      );
    } catch (_) {
      msg('读取失败，请打开 WinGet 原始页面');
    } finally {
      c.close();
    }
  }

  Widget tile(String title, IconData icon, Color color, VoidCallback action) =>
      Expanded(
        child: Material(
          color: Colors.white,
          borderRadius: BorderRadius.circular(16),
          child: InkWell(
            onTap: action,
            borderRadius: BorderRadius.circular(16),
            child: Padding(
              padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 15),
              child: Row(
                children: [
                  Icon(icon, color: color, size: 21),
                  gap(8),
                  Expanded(child: label(title, size: 14, bold: true)),
                ],
              ),
            ),
          ),
        ),
      );
  Widget landing() => Column(
    crossAxisAlignment: CrossAxisAlignment.stretch,
    children: [
      gap(14),
      Container(
        padding: const EdgeInsets.all(18),
        decoration: BoxDecoration(
          borderRadius: BorderRadius.circular(19),
          gradient: const LinearGradient(
            colors: [Color(0xff15398f), Color(0xff2868e2)],
          ),
        ),
        child: Row(
          children: [
            Expanded(
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  label(
                    historyMode ? '版本记录' : 'PackFinder  2.0',
                    size: 12,
                    color: const Color(0xff94f4d7),
                    bold: true,
                  ),
                  gap(5),
                  label(
                    historyMode ? '想找哪个版本？' : '想找哪个应用？',
                    size: 21,
                    bold: true,
                    color: Colors.white,
                  ),
                  gap(5),
                  label(
                    historyMode
                        ? '例如「微信 3.9」，也可以只输入应用名'
                        : online
                        ? '一起查看本机文件、版本和在线来源'
                        : '查找授权目录和本机已有版本',
                    size: 12,
                    color: const Color(0xffe4efff),
                  ),
                ],
              ),
            ),
            gap(10),
            const Icon(
              Icons.inventory_2_outlined,
              size: 46,
              color: Color(0xffb4ddff),
            ),
          ],
        ),
      ),
      gap(),
      Row(
        children: [
          tile('找应用', Icons.search_rounded, blue, () => startMode(false)),
          gap(10),
          tile('识别安装包', Icons.document_scanner_outlined, teal, pickOne),
        ],
      ),
      gap(10),
      Row(
        children: [
          tile(
            '历史版本',
            Icons.history_rounded,
            const Color(0xff7352c0),
            () => startMode(true),
          ),
          gap(10),
          tile('本机应用', Icons.devices_rounded, amber, () {
            tab = 1;
            localInput.clear();
            redraw();
          }),
        ],
      ),
      if (history.isNotEmpty) ...[heading('最近搜索'), words(history)],
      heading(historyMode ? '指定版本' : '试试这些名称'),
      words(
        historyMode
            ? ['Windows 微信 3.9', 'CC Switch 4.0 Windows', 'Android Aegis 3.4']
            : ['寻包', '微信', 'LocalSend', 'CC Switch', 'Termux'],
      ),
      gap(),
      OutlinedButton.icon(
        onPressed: scanning ? null : pick,
        icon: const Icon(Icons.create_new_folder_outlined),
        label: Text(scanning ? '正在识别文件…' : '选择文件夹'),
      ),
      gap(6),
      label('文件识别在本机完成。联网搜索会向所选平台和公开网站提交搜索词。', color: muted, size: 12),
    ],
  );
  Widget application(AppGroup group) {
    final best = group.preferred;
    final target = plan?.version ?? '';
    final primary = best?.best;
    final local = group.installed.firstOrNull;
    final sites = group.risks;
    return Padding(
      padding: const EdgeInsets.only(bottom: 14),
      child: card(
        Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Row(
              children: [
                Expanded(child: label(group.name, bold: true, size: 19)),
                gap(6),
                pill(group.os, blue),
              ],
            ),
            gap(5),
            label(group.summary, size: 12, color: muted),
            if (local != null)
              TextButton(
                onPressed: () => details(local),
                child: Text(
                  '已安装  ${local.version.isEmpty ? '版本未知' : local.version}  ›',
                ),
              ),
            if (best != null && primary != null) ...[
              gap(10),
              Material(
                color: const Color(0xffeaf2ff),
                borderRadius: BorderRadius.circular(14),
                child: InkWell(
                  onTap: () => details(primary),
                  borderRadius: BorderRadius.circular(14),
                  child: Padding(
                    padding: const EdgeInsets.all(13),
                    child: Row(
                      children: [
                        Expanded(
                          child: Column(
                            crossAxisAlignment: CrossAxisAlignment.start,
                            children: [
                              label(
                                '${target.isEmpty
                                    ? '最新稳定版'
                                    : best.preview
                                    ? '指定测试版'
                                    : '指定版本'}  ${best.version}',
                                color: blue,
                                size: 16,
                                bold: true,
                              ),
                              gap(3),
                              label(
                                '${primary.source} · ${primary.origin}',
                                size: 12,
                                color: muted,
                                lines: 2,
                              ),
                            ],
                          ),
                        ),
                        const Icon(Icons.chevron_right_rounded, color: blue),
                      ],
                    ),
                  ),
                ),
              ),
              if (best.saved && best.released)
                TextButton(
                  onPressed: () => details(
                    best.hits.firstWhere((h) => h.local && !h.installed),
                  ),
                  child: const Text('本机有同版本文件，先核对 ›'),
                ),
              if (best.installed && best.released)
                label('已安装同版本，无需重复下载', color: teal, size: 12),
              if (target.isNotEmpty &&
                  group.latest != null &&
                  group.latest != best)
                label(
                  '最新稳定版 ${group.latest!.version} · 旧版可能缺少安全更新',
                  color: amber,
                  size: 12,
                ),
            ] else if (target.isNotEmpty) ...[
              gap(8),
              label(
                busy ? '正在查找 $target…' : '未确认 $target 系列，请核对下方记录',
                color: amber,
                size: 13,
              ),
            ] else if (sites.isNotEmpty && !busy) ...[
              gap(8),
              label('未确认最新稳定版', size: 13, color: amber),
            ],
            if (sites.isNotEmpty) ...[
              gap(),
              Container(
                decoration: BoxDecoration(
                  color: const Color(0xfffff5e6),
                  borderRadius: BorderRadius.circular(14),
                ),
                padding: const EdgeInsets.all(11),
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    label('第三方线索 · 请核实来源', color: amber, bold: true, size: 13),
                    for (final h in sites.take(2)) riskLink(h),
                    if (sites.length > 2)
                      TextButton(
                        onPressed: () =>
                            sheet(Column(children: sites.map(row).toList())),
                        child: Text('全部 ${sites.length} 条线索'),
                      ),
                  ],
                ),
              ),
            ],
            if (group.versions.isNotEmpty) ...[
              gap(12),
              label('版本记录', bold: true),
              gap(4),
              label('展开查看同版来源。旧版可能缺少安全更新。', size: 12, color: muted),
              for (final line in group.versions.take(historyMode ? 12 : 5))
                versionRow(group, line),
              if (group.versions.length > (historyMode ? 12 : 5))
                TextButton(
                  onPressed: () => sheet(
                    Column(
                      crossAxisAlignment: CrossAxisAlignment.stretch,
                      children: [
                        label(
                          '${group.name} · ${group.os}',
                          bold: true,
                          size: 18,
                        ),
                        ...group.versions.map((v) => versionRow(group, v)),
                      ],
                    ),
                  ),
                  child: Text('查看全部 ${group.versions.length} 个版本'),
                ),
            ],
            for (final item in group.loose) row(item),
          ],
        ),
      ),
    );
  }

  Widget riskLink(Hit h) => InkWell(
    onTap: () => details(h),
    child: Padding(
      padding: const EdgeInsets.only(top: 10, bottom: 5),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          label(
            '${h.highRisk ? '高风险' : '待核实'} · ${h.source} · ${h.origin}',
            size: 12,
            color: amber,
            bold: true,
          ),
          label(h.name, color: muted, size: 12, lines: 2),
        ],
      ),
    ),
  );
  Widget versionRow(AppGroup g, VersionGroup line) {
    final mark = line.unverified
        ? '待核实'
        : line.preview
        ? '测试版'
        : g.latest == line
        ? '最新稳定版'
        : line.released
        ? '历史版'
        : line.saved
        ? '本机文件'
        : '已安装';
    return ExpansionTile(
      key: ValueKey('${g.id}/${line.version}'),
      tilePadding: EdgeInsets.zero,
      shape: const Border(),
      title: label(
        '${line.version}  ·  $mark',
        bold: true,
        size: 14,
        color: line.unverified || line.preview ? amber : ink,
      ),
      subtitle: label(line.sources, color: muted, size: 12, lines: 2),
      children: line.hits.map(row).toList(),
    );
  }
}
