part of 'main.dart';

extension _DiscoveryViews on _HomeState {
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

  Widget searchBox({bool small = false}) {
    final stop = busy && last == input.text.trim();
    return Container(
      decoration: BoxDecoration(
        color: Colors.white,
        borderRadius: BorderRadius.circular(small ? 17 : 25),
        border: Border.all(
          color: focus.hasFocus
              ? const Color(0xff88adff)
              : const Color(0xffdce6f5),
        ),
        boxShadow: small
            ? null
            : const [
                BoxShadow(
                  color: Color(0x1423479c),
                  blurRadius: 32,
                  offset: Offset(0, 10),
                ),
                BoxShadow(
                  color: Color(0x0823479c),
                  blurRadius: 6,
                  offset: Offset(0, 2),
                ),
              ],
      ),
      padding: EdgeInsets.all(small ? 3 : 6),
      child: Row(
        children: [
          if (!small) ...[
            gap(10),
            const Icon(Icons.search_rounded, color: muted, size: 24),
          ],
          Expanded(
            child: TextField(
              controller: input,
              focusNode: focus,
              maxLength: 90,
              textInputAction: TextInputAction.search,
              onSubmitted: (_) => search(),
              onChanged: (_) => redraw(),
              style: TextStyle(fontSize: small ? 15 : 16, color: ink),
              decoration: InputDecoration(
                counterText: '',
                hintText: small ? '应用名称' : '搜索应用或安装包',
                hintStyle: TextStyle(
                  fontSize: small ? 14 : 15,
                  color: const Color(0xff7a8ba5),
                ),
                contentPadding: const EdgeInsets.symmetric(
                  horizontal: 10,
                  vertical: 12,
                ),
                filled: false,
                suffixIcon: input.text.isEmpty || small
                    ? null
                    : IconButton(
                        tooltip: '清空',
                        onPressed: () {
                          input.clear();
                          redraw();
                          focus.requestFocus();
                        },
                        icon: const Icon(Icons.close, size: 18),
                      ),
              ),
            ),
          ),
          IconButton(
            tooltip: stop ? '停止搜索' : '开始搜索',
            onPressed: stop
                ? () {
                    searcher?.close();
                    busy = false;
                    redraw();
                  }
                : () => search(),
            style: IconButton.styleFrom(
              backgroundColor: small ? const Color(0xffedf3ff) : blue,
              foregroundColor: small ? blue : Colors.white,
              minimumSize: Size.square(small ? 40 : 48),
              shape: RoundedRectangleBorder(
                borderRadius: BorderRadius.circular(small ? 13 : 19),
              ),
            ),
            icon: Icon(
              stop
                  ? Icons.stop_rounded
                  : small
                  ? Icons.search_rounded
                  : Icons.arrow_forward_rounded,
              size: small ? 21 : 24,
            ),
          ),
        ],
      ),
    );
  }

  Widget landing() => LayoutBuilder(
    builder: (context, box) {
      final editing = focus.hasFocus;
      final short = box.maxHeight < 420;
      return SingleChildScrollView(
        padding: const EdgeInsets.symmetric(horizontal: 24),
        child: Column(
          children: [
            gap(short ? 8 : box.maxHeight * (editing ? 0.06 : 0.19)),
            if (!short) ...[
              const _Mark(size: 76),
              gap(14),
              const Text(
                '寻包',
                style: TextStyle(
                  fontSize: 32,
                  height: 1.2,
                  fontWeight: FontWeight.w800,
                  letterSpacing: 2,
                  color: ink,
                ),
              ),
              gap(5),
              const Text(
                'PackFinder',
                style: TextStyle(
                  fontSize: 14,
                  fontWeight: FontWeight.w500,
                  color: muted,
                  letterSpacing: 0.8,
                ),
              ),
              gap(32),
            ],
            searchBox(),
            if (!online || deep || os != (Platform.isIOS ? 'iOS' : 'Android'))
              TextButton(
                onPressed: settings,
                child: label(
                  [os, if (!online) '仅本机' else if (deep) '深度检索'].join(' · '),
                  size: 12,
                  color: muted,
                ),
              ),
            gap(13),
            TextButton.icon(
              onPressed: scanning ? null : pickOne,
              style: TextButton.styleFrom(
                foregroundColor: blue,
                minimumSize: const Size(48, 48),
              ),
              icon: const Icon(Icons.document_scanner_outlined, size: 19),
              label: Text(
                scanning ? '正在读取…' : '识别安装包',
                style: const TextStyle(
                  fontSize: 14,
                  fontWeight: FontWeight.w600,
                ),
              ),
            ),
            if (editing && history.isNotEmpty && input.text.isEmpty) ...[
              gap(12),
              Align(
                alignment: Alignment.centerLeft,
                child: label('最近搜索', size: 13, color: muted),
              ),
              gap(6),
              Align(alignment: Alignment.centerLeft, child: words(history)),
            ],
            gap(24),
          ],
        ),
      );
    },
  );

  Widget option(
    IconData icon,
    String name,
    int count,
    VoidCallback tap, {
    Color color = ink,
  }) => ListTile(
    contentPadding: const EdgeInsets.symmetric(horizontal: 5),
    horizontalTitleGap: 11,
    minLeadingWidth: 24,
    leading: Icon(icon, color: color == ink ? muted : color, size: 21),
    title: label(name, size: 15, color: color),
    trailing: Row(
      mainAxisSize: MainAxisSize.min,
      children: [
        if (count > 0) label('$count', color: muted, size: 13),
        gap(6),
        const Icon(Icons.chevron_right_rounded, size: 20, color: muted),
      ],
    ),
    onTap: tap,
  );

  void showGroups(List<AppGroup> list) {
    sheet(
      Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          label('其他匹配应用', bold: true, size: 19),
          gap(),
          for (final g in list)
            ListTile(
              contentPadding: EdgeInsets.zero,
              leading: appIcon(g.name),
              title: label(g.name, bold: true),
              subtitle: label(
                [
                  g.os,
                  if (g.preferred != null) g.preferred!.version,
                  if (g.hits.every((h) => h.risky)) '来源待核实',
                ].join(' · '),
                color: muted,
                size: 12,
              ),
              onTap: () {
                Navigator.pop(context);
                selectedGroup = g.id;
                redraw();
              },
            ),
        ],
      ),
    );
  }

  Widget appIcon(String name) {
    if (['寻包', 'PackFinder'].contains(name)) return const _Mark(size: 48);
    final color = const [
      Color(0xff16856c),
      blue,
      Color(0xff7349bd),
      Color(0xff287a9d),
    ][name.runes.fold<int>(0, (a, b) => a + b) % 4];
    return Container(
      width: 48,
      height: 48,
      decoration: BoxDecoration(
        color: color.withValues(alpha: 0.1),
        borderRadius: BorderRadius.circular(15),
      ),
      alignment: Alignment.center,
      child: label(
        name.isEmpty ? '?' : name.characters.first.toUpperCase(),
        color: color,
        bold: true,
        size: 23,
      ),
    );
  }

  void moreSearch() {
    sheet(
      Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          label('更多检索选项', size: 20, bold: true),
          gap(),
          ListTile(
            contentPadding: EdgeInsets.zero,
            leading: const Icon(Icons.tune_rounded),
            title: const Text('平台、深度检索与筛选'),
            onTap: () {
              Navigator.pop(context);
              settings();
            },
          ),
          ExpansionTile(
            tilePadding: EdgeInsets.zero,
            title: const Text('来源状态'),
            children: [
              for (final s in sources.entries)
                ListTile(
                  title: label(s.key),
                  trailing: label(
                    s.value,
                    color: s.value.endsWith('条') ? teal : amber,
                    size: 12,
                  ),
                ),
            ],
          ),
          heading('到其他网站搜索'),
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
      ),
    );
  }

  void showHits(String title, List<Hit> hits) {
    sheet(
      Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          label(title, size: 20, bold: true),
          if (hits.any((h) => h.risky)) ...[
            gap(8),
            label('第三方文件可能被改动。请核对发布者和签名。', color: amber, size: 13),
          ],
          gap(),
          ...hits.map(row),
        ],
      ),
    );
  }

  void showVersions(List<VersionGroup> versions, AppGroup g) {
    sheet(
      Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          label('版本记录', size: 20, bold: true),
          gap(5),
          label('旧版可能缺少安全更新。选择版本后可核对不同来源。', color: amber, size: 13),
          gap(),
          for (final line in versions)
            ListTile(
              contentPadding: EdgeInsets.zero,
              title: label(line.version, bold: true),
              subtitle: label(
                [
                  if (line == g.latest) '最新稳定版',
                  if (line.preview) '测试版',
                  if (line.unverified) '待核实',
                  line.sources,
                ].join(' · '),
                size: 12,
                color: line.unverified || line.preview ? amber : muted,
                lines: 2,
              ),
              trailing: const Icon(Icons.chevron_right_rounded),
              onTap: () => showHits(line.version, line.hits),
            ),
        ],
      ),
    );
  }

  Widget application(AppGroup g) {
    final current = plan!;
    final rec = primarySource(g, current);
    final website = g.website;
    final homeFirst = website != null && rec == website;
    final line = g.preferred;
    final saved = line?.hits
        .where((h) => h.local && !h.installed && !h.fromName)
        .firstOrNull;
    final localHits = g.hits.where((h) => h.local).toList();
    final risks = g.risks;
    final onlyRisk = g.hits.every((h) => h.risky);
    final missing = current.version.isNotEmpty && line == null;
    final history = g.versions.where((v) => v != line && v.released).toList();
    final other = <Hit>[
      for (final h in g.hits)
        if (!h.risky &&
            !h.local &&
            h != rec &&
            h != website &&
            ((!homeFirst && line?.hits.contains(h) == true) ||
                g.loose.contains(h)))
          h,
      ...risks,
    ];
    final same = rec != null && !homeFirst && saved != null && !rec.local;
    final historical = line != null && line != g.latest && line.released;
    final title = rec == null
        ? null
        : rec.local
        ? '查看本机'
        : homeFirst
        ? '打开官网'
        : same
        ? '查看已有文件'
        : rec.file.isNotEmpty
        ? '下载'
        : rec.source == 'WinGet'
        ? '选择安装包'
        : rec.source == 'App Store' || rec.source == 'Google Play'
        ? '打开商店'
        : '查看来源';
    return card(
      Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Row(
            children: [
              appIcon(g.name),
              gap(),
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    label(g.name, bold: true, size: 21, lines: 2),
                    label(
                      [
                        if (website?.name == 'Cisco Packet Tracer')
                          'Cisco Networking Academy'
                        else
                          g.os,
                        if (g.installed.isNotEmpty)
                          '已安装 ${g.installed.first.version}',
                      ].join(' · '),
                      color: muted,
                      size: 13,
                      lines: 2,
                    ),
                  ],
                ),
              ),
            ],
          ),
          gap(18),
          if (website != null && !homeFirst)
            TextButton.icon(
              onPressed: () => web(website.url),
              icon: const Icon(Icons.open_in_new, size: 17),
              label: Text('官网 · ${website.origin}'),
            ),
          if (rec != null) ...[
            if (homeFirst) ...[
              if (rec.detail != rec.origin && rec.detail.isNotEmpty)
                label(rec.detail, color: muted, size: 13),
            ] else if (line != null)
              label(
                '${line.preview
                    ? '测试版'
                    : current.version.isNotEmpty
                    ? '指定版本'
                    : '最新稳定版'}  ${line.version}',
                bold: true,
                size: 16,
              )
            else
              label('可用来源', bold: true, size: 15),
            gap(5),
            InkWell(
              onTap: () => details(rec),
              child: Padding(
                padding: const EdgeInsets.symmetric(vertical: 7),
                child: Row(
                  children: [
                    Expanded(
                      child: label(
                        [rec.source, if (!rec.local) rec.origin].join(' · '),
                        color: homeFirst ? teal : muted,
                        bold: homeFirst,
                        size: homeFirst ? 16 : 13,
                        lines: 2,
                      ),
                    ),
                    const Icon(
                      Icons.info_outline_rounded,
                      color: muted,
                      size: 18,
                    ),
                  ],
                ),
              ),
            ),
            if (same) label('本机有同版本文件，可先核对。', color: teal, size: 13),
            if (!same && line?.installed == true && !rec.local)
              label('已安装同版本，无需重复下载。', color: teal, size: 13),
            if (rec.os == 'iOS' && rec.file.isNotEmpty)
              label('IPA 仅保存，安装需自行签名。', color: amber, size: 13),
            if (historical)
              label(
                line.preview ? '测试版可能不稳定。' : '旧版可能缺少安全更新。',
                color: amber,
                size: 13,
              ),
            gap(10),
            FilledButton(
              onPressed: () {
                if (homeFirst) {
                  web(rec.url);
                  return;
                }
                if (same) {
                  details(saved);
                  return;
                }
                if (rec.local || historical) {
                  details(rec);
                  return;
                }
                if (rec.file.isNotEmpty) {
                  download(rec);
                  return;
                }
                if (rec.source == 'WinGet') {
                  loadWin(rec);
                  return;
                }
                if (rec.source == 'App Store' || rec.source == 'Google Play') {
                  web(rec.url);
                  return;
                }
                details(rec);
              },
              child: Text(historical && !same ? '查看版本' : title!),
            ),
            if (homeFirst && line != null)
              TextButton(
                onPressed: () => showHits(line.version, line.hits),
                child: Text('最新稳定版  ${line.version}  ›'),
              ),
            if (same)
              TextButton(
                onPressed: () => details(rec),
                child: const Text('查看在线版本'),
              ),
          ] else if (onlyRisk)
            label('只有未经核实的第三方线索，请谨慎选择。', color: amber, size: 14)
          else if (missing)
            label(
              busy
                  ? '正在查找 ${current.version}…'
                  : '没有找到可确认的 ${current.version} 系列。',
              color: amber,
            )
          else if (localHits.isEmpty)
            label(busy ? '正在核对版本…' : '暂未确认稳定版。', color: muted),
          if (localHits.isNotEmpty ||
              other.isNotEmpty ||
              history.isNotEmpty) ...[
            gap(16),
            const Divider(height: 1, color: Color(0xffe9eef6)),
            if (localHits.isNotEmpty)
              option(
                Icons.folder_outlined,
                '本机文件与应用',
                localHits.length,
                () => showHits('本机文件与应用', localHits),
              ),
            if (history.isNotEmpty)
              option(
                Icons.history_rounded,
                line == null || historical ? '版本记录' : '历史版本',
                history.length,
                () => showVersions(history, g),
              ),
            if (other.isNotEmpty)
              option(
                risks.isNotEmpty
                    ? Icons.warning_amber_rounded
                    : Icons.layers_outlined,
                onlyRisk
                    ? '第三方线索'
                    : risks.isNotEmpty
                    ? '其他来源 · 含待核实项'
                    : '其他来源',
                other.length,
                () => showHits('其他来源', other),
                color: risks.isNotEmpty ? amber : ink,
              ),
          ],
        ],
      ),
      padding: const EdgeInsets.fromLTRB(18, 20, 18, 12),
    );
  }
}

// Choose at most one primary action. An unavailable target version never
// falls back to a different version or to an unverified download.
Hit? primarySource(AppGroup group, SearchPlan plan) {
  if (plan.version.isEmpty && group.website != null) return group.website;
  final line = group.preferred;
  if (line != null) {
    return line.hits
        .where(
          (h) =>
              !h.risky &&
              !h.fromName &&
              (!h.preview || isPreview(plan.version)),
        )
        .firstOrNull;
  }
  if (plan.version.isNotEmpty) return null;
  for (final channel in [
    'Google Play',
    'App Store',
    'GitHub',
    '项目主页',
    'F-Droid',
  ]) {
    for (final h in group.loose) {
      if (h.source == channel &&
          !h.local &&
          !h.risky &&
          !h.preview &&
          h.file.isEmpty &&
          h.version.isEmpty)
        return h;
    }
  }
  return null;
}

class _Mark extends StatelessWidget {
  const _Mark({required this.size});
  final double size;
  @override
  Widget build(BuildContext context) => Container(
    width: size,
    height: size,
    decoration: BoxDecoration(
      gradient: const LinearGradient(
        begin: Alignment.topLeft,
        end: Alignment.bottomRight,
        colors: [Color(0xff4986ff), Color(0xff1c52d6)],
      ),
      borderRadius: BorderRadius.circular(size * .30),
      boxShadow: [
        BoxShadow(
          color: blue.withValues(alpha: .18),
          blurRadius: size * .25,
          offset: Offset(0, size * .09),
        ),
      ],
    ),
    child: CustomPaint(painter: _PackageLogo()),
  );
}

class _PackageLogo extends CustomPainter {
  @override
  void paint(Canvas canvas, Size size) {
    canvas.scale(size.width / 80);
    void face(Path path, Color color) =>
        canvas.drawPath(path, Paint()..color = color);
    face(
      Path()
        ..moveTo(14, 26)
        ..lineTo(37, 14)
        ..lineTo(60, 26)
        ..lineTo(37, 38)
        ..close(),
      Colors.white,
    );
    face(
      Path()
        ..moveTo(14, 30)
        ..lineTo(35, 41)
        ..lineTo(35, 65)
        ..lineTo(14, 53)
        ..close(),
      const Color(0xffc2dcff),
    );
    face(
      Path()
        ..moveTo(39, 41)
        ..lineTo(60, 30)
        ..lineTo(60, 53)
        ..lineTo(39, 65)
        ..close(),
      const Color(0xff8ae7e0),
    );
    final line = Paint()
      ..style = PaintingStyle.stroke
      ..strokeCap = StrokeCap.round
      ..color = Colors.white
      ..strokeWidth = 5;
    canvas.drawCircle(const Offset(51, 47), 13, Paint()..color = blue);
    canvas.drawCircle(const Offset(51, 47), 12, line);
    canvas.drawLine(const Offset(60, 56), const Offset(68, 64), line);
  }

  @override
  bool shouldRepaint(_PackageLogo oldDelegate) => false;
}
