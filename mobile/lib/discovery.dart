part of 'catalog.dart';

RegExp _ci(String pattern) => RegExp(pattern, caseSensitive: false);

class SearchPlan {
  final String raw;
  late final String name, platform, version;
  late final Query query;
  bool history,
      local = false,
      installed = false,
      explicitPlatform = false,
      filename = false;
  bool get offline => local || installed;
  // Switching the platform must retain the offline, version and history constraints.
  String get withoutPlatform => !explicitPlatform || filename
      ? raw
      : [
          if (installed) '已安装' else if (local) '本地',
          name,
          if (version.isNotEmpty) version else if (history) '历史版本',
        ].join(' ');
  String get display => query.keyword == 'Cisco Packet Tracer'
      ? query.keyword
      : query.entry[0]
            .split('|')
            .firstWhere(
              (x) => RegExp(r'[\u4e00-\u9fff]').hasMatch(x),
              orElse: () => query.keyword,
            );
  SearchPlan(this.raw, String target, {this.history = false}) {
    String term = raw.trim().replaceFirst(RegExp(r'[/\\]+$'), '');
    String os = target, wanted = '';
    filename = _ci(
      r'\.(exe|msi|msix|appx|msixbundle|apks?|apkm|xapk|ipa|zip|7z|rar)$',
    ).hasMatch(term);
    if (filename) {
      term = term.split(RegExp(r'[/\\]')).last;
      local = true;
      os = switch (term.toLowerCase().split('.').last) {
        'apk' || 'apks' || 'apkm' || 'xapk' => 'Android',
        'ipa' => 'iOS',
        'zip' || '7z' || 'rar' => '全部',
        _ => 'Windows',
      };
      explicitPlatform = true;
    } else if (Query(term).entry[1].isEmpty &&
        !RegExp(r'^[\w.-]+/[\w.-]+$').hasMatch(term)) {
      final onDevice = RegExp(
        r'(?:我(?:已(?:经)?)?|已|之前|以前|曾经)?下载过的?|本机(?:上)?的?|本地的?|已下载的?|下载记录',
      );
      final apps = RegExp(r'已安装的?|装过的');
      final older = _ci(r'历史版本?|旧版本?|往期版本?|过往版本?|老版本?|\bhistory\b');
      local = onDevice.hasMatch(term);
      installed = apps.hasMatch(term);
      history |= older.hasMatch(term);
      for (final re in [
        onDevice,
        apps,
        older,
        _ci(r'最新(?:稳定)?版本?|最新|正式版|稳定版|\blatest\b'),
      ]) {
        term = term.replaceAll(re, ' ').trim();
      }
      final system = _ci(
        r'(安卓版?|安卓|Android版?|iOS版?|iPhone版?|苹果版|Windows版?|电脑版|PC版|Win版)(?=$|\s|\d|[\u4e00-\u9fff])',
      ).firstMatch(term);
      if (system != null &&
          system[0] != term &&
          !_ci(
            r'^(?:android studio|windows terminal|windows powershell|windows sdk)\b',
          ).hasMatch(term)) {
        final s = system[0]!;
        os = _ci('安卓|android').hasMatch(s)
            ? 'Android'
            : _ci('苹果|ios|iphone').hasMatch(s)
            ? 'iOS'
            : 'Windows';
        explicitPlatform = true;
        term = term.replaceRange(system.start, system.end, '').trim();
      }
      term = term
          .replaceAll(
            RegExp(
              r'^(?:帮我找一下|帮我找|我想下载|查找|下载)\s*|\s*(?:安装包|下载|官网(?:下载)?|官方网站)$',
            ),
            '',
          )
          .trim();
      if (Query(term).entry[1].isEmpty &&
          !_ci(
            r'^(?:microsoft\s*365|office\s*(?:365|20\d\d)|python\s*3|windows\s*1[01])$',
          ).hasMatch(term)) {
        final v = _ci(
          r'(?:\s+|(?<=[\u4e00-\u9fff])|[版本@]|(?=v\d))v?(\d{1,6}(?:\.\d{1,7}){0,4})(?:\.x)?(?:[- ]?((?:beta|rc|alpha|preview)\.?\d*))?(?:版本?)?$',
        ).firstMatch(term);
        if (v != null && v.start > 0) {
          wanted = v[1]! + (v[2] == null ? '' : '-${v[2]}');
          history = true;
          term = term
              .substring(0, v.start)
              .trim()
              .replaceFirst(RegExp(r'版本?$'), '')
              .trim();
        }
      }
    }
    platform = os;
    version = wanted;
    name = term;
    query = Query(term);
  }
  bool get valid =>
      norm(name).isNotEmpty &&
      !RegExp(r'^(?:[a-zA-Z]:|\\\\)|\\|://|[\x00-\x1F]').hasMatch(name);
  String get summary => [
    name,
    platform,
    if (version.isNotEmpty)
      '指定 $version'
    else if (history)
      '历史版本'
    else if (installed)
      '已安装'
    else if (local)
      '仅本机'
    else
      '稳定版优先',
  ].join('  ·  ');
}

String versionText(String raw) => raw.trim().replaceFirst(
  _ci(r'^(?:(?:release|mobile|windows|android|ios)[-_/ ])?v(?=\d)'),
  '',
);
String versionKey(String raw) {
  final s = versionText(raw).toLowerCase();
  if (!RegExp(r'^\d+(?:\.\d+)*$').hasMatch(s)) return s;
  final a = s.split('.');
  while (a.length > 2 && a.last == '0') {
    a.removeLast();
  }
  return a.join('.');
}

String sortable(String raw) => versionText(
  raw,
).toLowerCase().replaceAllMapped(RegExp(r'\d+'), (m) => m[0]!.padLeft(12, '0'));
bool isPreview(String raw) => _ci(
  r'alpha|beta|preview|nightly|canary|insider|pre-?release|snapshot|测试|预览|(?:^|[\d._ -])(?:rc|dev|pre)(?=$|[^a-z])',
).hasMatch(raw);
bool matchesVersion(String raw, String wanted) {
  final a = versionText(raw).toLowerCase(),
      b = versionText(wanted).toLowerCase();
  if (b.isEmpty) return true;
  if (isPreview(b)) return a == b || a.startsWith('$b.');
  return a == b ||
      a.startsWith('$b.') ||
      a.startsWith('$b-') ||
      a.startsWith('$b+') ||
      versionKey(a) == versionKey(b);
}

String inferVersion(String s) =>
    _ci(
      r'(?<![\d.])v?(\d{1,5}(?:\.\d{1,6}){1,4}(?:[-.]?(?:rc|beta|alpha|preview)\.?\d*)?)(?![\d.]\d|\d)',
    ).firstMatch(s)?[1] ??
    '';
String inferOs(String title) {
  final set = <String>{
    if (_ci(
      r'Windows|Win\d{1,2}\b|\bPC\b|电脑版|桌面版|\.msi\b|\.exe\b',
    ).hasMatch(title))
      'Windows',
    if (_ci(r'Android|安卓|\.?apk\b').hasMatch(title)) 'Android',
    if (_ci(r'\biOS\b|iPhone|iPad|苹果版|\bipa\b').hasMatch(title)) 'iOS',
  };
  if (set.length > 1) return '多平台';
  if (set.isNotEmpty) return set.first;
  if (_ci(r'\bmac(?:OS)?\b|\bLinux\b|\.dmg\b').hasMatch(title)) return '其他';
  return '待核实';
}

String classify(String host, String title, String fallback) {
  if (_ci(
        r'(^|\.)(pan\.baidu\.com|pan\.quark\.cn|aliyundrive\.com|alipan\.com|lanzou\w?\.com|123pan\.com|drive\.google\.com|mega\.nz|cloud\.189\.cn|mediafire\.com)$',
      ).hasMatch(host) ||
      RegExp('网盘|提取码|蓝奏云').hasMatch(title))
    return '网盘分享';
  if (_ci(
        r'(^|\.)(bbs|forum|forums|reddit|zhihu|52pojie|v2ex|tieba|coolapk|csdn|discuz)\.',
      ).hasMatch(host) ||
      RegExp('论坛|帖子|社区分享').hasMatch(title))
    return '论坛帖子';
  if (host == 'github.com') return '其他 GitHub 仓库';
  return fallback;
}

extension HitInfo on Hit {
  bool get installed => source == '已安装';
  bool get highRisk =>
      risky && ['网盘分享', '论坛帖子', '公开分享', '论坛与博客'].contains(source);
  String get warning => highRisk
      ? '高风险 · 上传者和文件可能不一致'
      : risky
      ? '待核实 · 文件可能被重新打包'
      : source == 'WinGet'
      ? '社区清单 · 核对发布者与下载域名'
      : source == 'GitHub'
      ? '项目发布页 · 核对仓库和签名'
      : local
      ? '本机记录 · 请核对文件来源'
      : '请核对发布者和网站域名';
  String get origin => local ? source : Uri.tryParse(url)?.host ?? '未知';
  bool folderOnly(Query q) =>
      local &&
      !installed &&
      ![name, product, package, original, publisher].any(q.matches) &&
      !q.matches(
        detail
            .split('\n')
            .firstWhere((s) => s.contains(' · '), orElse: () => ''),
      );
  String get cleanName {
    if (product.isNotEmpty) return product;
    var s = local
        ? name.replaceFirst(
            _ci(r'\.(apk|exe|ipa|msi|msix|apks|xapk|apkm)$'),
            '',
          )
        : name;
    final cleaned = s
        .replaceFirst(
          _ci(
            r'(?:[ ._-]*(?:user)?(?:setup|installer|install|安装程序|安装包|x64|x86|arm64|win64|win32|windows|android|v?\d+\.\d+(?:\.\d+)*))+$',
          ),
          '',
        )
        .trim();
    return cleaned.isEmpty ? s : cleaned;
  }
}

class VersionGroup {
  final String version;
  final List<Hit> hits = [];
  VersionGroup(this.version);
  bool get preview =>
      isPreview(version) ||
      hits.any((h) => h.preview && !h.risky) &&
          !hits.any((h) => !h.local && !h.risky && !h.preview);
  bool get unverified => hits.every((h) => h.risky || h.fromName);
  bool get released => hits.any((h) => !h.risky && !h.local);
  bool get saved => hits.any((h) => h.local && !h.installed);
  bool get installed => hits.any((h) => h.installed);
  Hit get best => hits.first;
  String get sources =>
      hits.map((h) => h.source + (h.risky ? '（待核实）' : '')).toSet().join(' · ');
}

class AppGroup {
  final String id, os;
  String name;
  int rank;
  final List<Hit> hits = [], loose = [], risks = [];
  final List<VersionGroup> versions = [];
  VersionGroup? latest, preferred;
  Hit? website;
  AppGroup(this.id, this.os, this.name, this.rank);
  Iterable<Hit> get files => hits.where((h) => h.local && !h.installed);
  Iterable<Hit> get installed => hits.where((h) => h.installed);
  String get summary => [
    if (installed.isNotEmpty) '已安装',
    if (files.isNotEmpty) '本机 ${files.length}',
    if (versions.isNotEmpty) '${versions.length} 个版本',
    '${hits.map((h) => h.source).toSet().length} 个来源',
  ].join('  ·  ');

  void finish(SearchPlan plan) {
    final home = plan.query.homepage;
    if (home?.source == '官网') {
      website = hits
          .where(
            (h) =>
                h.source == '官网' &&
                h.url == home!.url &&
                !h.local &&
                !h.risky &&
                h.file.isEmpty &&
                h.version.isEmpty,
          )
          .firstOrNull;
    }
    final groups = <String, VersionGroup>{};
    for (final h in hits) {
      if (h.risky) risks.add(h);
      if (h.folderOnly(plan.query) ||
          !RegExp(r'^\d').hasMatch(versionText(h.version))) {
        if (!h.risky) loose.add(h);
        continue;
      }
      final g = groups.putIfAbsent(
        versionKey(h.version),
        () => VersionGroup(versionText(h.version)),
      );
      g.hits.add(h);
    }
    int priority(Hit h) => h.risky
        ? 200
        : h.local
        ? 100
        : h.preview
        ? 80
        : h.file.isEmpty
        ? 40
        : h.score;
    for (final g in groups.values) {
      g.hits.sort((a, b) => priority(a).compareTo(priority(b)));
      if (!g.preview &&
          g.released &&
          (latest == null ||
              sortable(g.version).compareTo(sortable(latest!.version)) > 0))
        latest = g;
    }
    int tier(VersionGroup g) =>
        (matchesVersion(g.version, plan.version) ? 0 : 16) +
        (g.unverified ? 8 : 0) +
        (g.preview ? 4 : 0) +
        (g.released ? 0 : 1);
    versions.addAll(groups.values);
    versions.sort((a, b) {
      final rank = tier(a).compareTo(tier(b));
      return rank == 0
          ? sortable(b.version).compareTo(sortable(a.version))
          : rank;
    });
    preferred = plan.version.isEmpty
        ? latest
        : versions
              .where(
                (g) =>
                    matchesVersion(g.version, plan.version) &&
                    !g.unverified &&
                    (!g.preview || isPreview(plan.version)),
              )
              .firstOrNull;
    risks.sort((a, b) {
      int order(Hit h) =>
          (matchesVersion(h.version, plan.version) ? 0 : 10) +
          (h.source == '互联网存档' ? 2 : 0);
      return order(a).compareTo(order(b));
    });
  }

  static List<AppGroup> build(Iterable<Hit> data, SearchPlan plan) {
    final map = <String, AppGroup>{}, q = plan.query;
    final expected = q.keyword == 'PackFinder'
        ? 'cn.packfinder.packfinder'
        : q.entry[2];
    for (final h in data) {
      final os = ['待核实', '多平台', '压缩包'].contains(h.os)
          ? (plan.platform == '全部' ? '多平台' : plan.platform)
          : h.os;
      final otherPackage =
          h.os == 'Android' &&
          h.package.isNotEmpty &&
          expected.isNotEmpty &&
          h.package.toLowerCase() != expected.toLowerCase();
      final byId = h.package.isNotEmpty && q.names.contains(norm(h.package));
      final same =
          !otherPackage &&
          (byId ||
              q.names.contains(norm(h.cleanName)) ||
              h.source == 'GitHub' && !h.risky && q.entry[4].isNotEmpty ||
              h.source == 'App Store' &&
                  q.keyword == 'WeChat' &&
                  h.package == 'com.tencent.xin');
      final related = h.risky || h.folderOnly(q);
      final target = (same || related) && !otherPackage;
      final key = target
          ? 'query'
          : h.package.isNotEmpty
          ? 'id:${h.package}'
          : 'name:${norm(h.cleanName)}';
      final id = '$os|$key';
      final rank = target
          ? (related ? 3 : 0)
          : otherPackage
          ? 5
          : 2;
      final name = target ? plan.display : h.cleanName;
      final group = map.putIfAbsent(id, () => AppGroup(id, os, name, rank));
      if (rank < group.rank) {
        group.rank = rank;
        group.name = name;
      }
      group.hits.add(h);
    }
    for (final app in map.values) {
      app.finish(plan);
    }
    int priority(AppGroup g) =>
        g.rank * 10 +
        (plan.version.isEmpty && g.website != null ? -4 : 0) +
        (g.preferred == null ? 2 : 0) +
        (g.os == plan.platform ? 0 : 1);
    return map.values.toList()
      ..sort((a, b) => priority(a).compareTo(priority(b)));
  }
}
