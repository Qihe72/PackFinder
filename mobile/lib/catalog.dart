import 'dart:async';
import 'dart:convert';
import 'dart:io';
import 'package:html/parser.dart' as html;
import 'package:yaml/yaml.dart';

part 'discovery.dart';

const platforms = ['全部', 'Android', 'iOS', 'Windows'];
String norm(String s) => s.toLowerCase().replaceAll(RegExp(r'[\s._\-()]'), '');
String enc(String s) => Uri.encodeComponent(s);
String txt(dynamic v) => v?.toString().trim() ?? '';
String day(dynamic v) => txt(v).split('T').first;
bool https(String u) {
  final t = Uri.tryParse(u);
  return t != null &&
      t.scheme == 'https' &&
      t.userInfo.isEmpty &&
      t.host.isNotEmpty;
}

// aliases, homepage, Google Play, WinGet, GitHub
const entries = [
  [
    'Cisco Packet Tracer|Packet Tracer|思科 Packet Tracer|思科模拟器|思科网络模拟器',
    'https://www.netacad.com/resources/lab-downloads',
    '',
    '',
    '',
  ],
  [
    'PackFinder|寻包',
    'https://github.com/Qihe72/PackFinder/releases/latest',
    '',
    '',
    'Qihe72/PackFinder',
  ],
  [
    'WeChat|微信|Weixin|腾讯微信',
    'https://weixin.qq.com/',
    'com.tencent.mm',
    'Tencent.WeChat.Universal',
    '',
  ],
  [
    'QQ|腾讯QQ',
    'https://im.qq.com/download',
    'com.tencent.mobileqq',
    'Tencent.QQ.NT',
    '',
  ],
  [
    'DingTalk|钉钉',
    'https://www.dingtalk.com/download',
    'com.alibaba.android.rimet',
    'Alibaba.DingTalk',
    '',
  ],
  [
    'WeCom|企业微信|WXWork',
    'https://work.weixin.qq.com/',
    'com.tencent.wework',
    'Tencent.WeCom',
    '',
  ],
  [
    'Chrome|谷歌浏览器|Google Chrome',
    'https://www.google.com/chrome/',
    'com.android.chrome',
    'Google.Chrome',
    '',
  ],
  [
    'Firefox|火狐|火狐浏览器',
    'https://www.firefox.com/download/all/',
    'org.mozilla.firefox',
    'Mozilla.Firefox',
    '',
  ],
  [
    'Telegram|电报',
    'https://telegram.org/apps',
    'org.telegram.messenger',
    'Telegram.TelegramDesktop',
    'telegramdesktop/tdesktop',
  ],
  [
    'Termux|终端模拟器',
    'https://termux.dev/',
    'com.termux',
    '',
    'termux/termux-app',
  ],
  [
    'CC Switch|ccswitch',
    'https://github.com/farion1231/cc-switch/releases/latest',
    '',
    'farion1231.CC-Switch',
    'farion1231/cc-switch',
  ],
  [
    'LocalSend|局域网快传',
    'https://localsend.org/download',
    'org.localsend.localsend_app',
    'LocalSend.LocalSend',
    'localsend/localsend',
  ],
  [
    'VLC|VLC播放器',
    'https://www.videolan.org/vlc/',
    'org.videolan.vlc',
    'VideoLAN.VLC',
    '',
  ],
  [
    'Feishu|飞书',
    'https://www.feishu.cn/download',
    'com.ss.android.lark',
    'ByteDance.Feishu',
    '',
  ],
  [
    'BaiduNetdisk|百度网盘|百度云',
    'https://pan.baidu.com/download',
    'com.baidu.netdisk',
    'Baidu.BaiduNetdisk',
    '',
  ],
  [
    'Bilibili|哔哩哔哩|B站',
    'https://app.bilibili.com/',
    'tv.danmaku.bili',
    'Bilibili.Bilibili',
    '',
  ],
  [
    'Obsidian|黑曜石',
    'https://obsidian.md/download',
    'md.obsidian',
    'Obsidian.Obsidian',
    'obsidianmd/obsidian-releases',
  ],
  [
    'VS Code|Visual Studio Code|vscode',
    'https://code.visualstudio.com/download',
    '',
    'Microsoft.VisualStudioCode',
    '',
  ],
  [
    '7-Zip|7z',
    'https://www.7-zip.org/download.html',
    '',
    '7zip.7zip',
    'ip7z/7zip',
  ],
  ['F-Droid|Fdroid', 'https://f-droid.org/', 'org.fdroid.fdroid', '', ''],
  [
    'NewPipe',
    'https://newpipe.net/#download',
    'org.schabi.newpipe',
    '',
    'TeamNewPipe/NewPipe',
  ],
  [
    'KDE Connect|KDE连接',
    'https://kdeconnect.kde.org/download.html',
    'org.kde.kdeconnect_tp',
    '',
    '',
  ],
  [
    'Tailscale',
    'https://tailscale.com/download',
    'com.tailscale.ipn',
    'tailscale.tailscale',
    'tailscale/tailscale',
  ],
  [
    'Signal',
    'https://signal.org/download/',
    'org.thoughtcrime.securesms',
    'OpenWhisperSystems.Signal',
    'signalapp/Signal-Android',
  ],
  [
    'Bitwarden|比特沃登',
    'https://bitwarden.com/download/',
    'com.x8bit.bitwarden',
    'Bitwarden.Bitwarden',
    'bitwarden/android',
  ],
  [
    'RustDesk',
    'https://rustdesk.com/',
    'com.carriez.flutter_hbb',
    'RustDesk.RustDesk',
    'rustdesk/rustdesk',
  ],
  [
    'KeePassDX',
    'https://www.keepassdx.com/',
    'com.kunzisoft.keepass.libre',
    '',
    'Kunzisoft/KeePassDX',
  ],
  [
    'Joplin',
    'https://joplinapp.org/help/install/',
    'net.cozic.joplin',
    'Joplin.Joplin',
    'laurent22/joplin',
  ],
  [
    'Syncthing',
    'https://syncthing.net/downloads/',
    'com.nutomic.syncthingandroid',
    'Syncthing.Syncthing',
    'syncthing/syncthing',
  ],
  [
    'FlorisBoard',
    'https://florisboard.org/',
    'dev.patrickgold.florisboard',
    '',
    'florisboard/florisboard',
  ],
  [
    'Aegis',
    'https://getaegis.app/',
    'com.beemdevelopment.aegis',
    '',
    'beemdevelopment/Aegis',
  ],
  [
    'TencentMeeting|腾讯会议|WeMeet',
    'https://meeting.tencent.com/download/',
    'com.tencent.wemeet',
    'Tencent.TencentMeeting',
    '',
  ],
  [
    'Microsoft.Edge|Edge|Microsoft Edge|微软浏览器',
    'https://www.microsoft.com/edge/download',
    'com.microsoft.emmx',
    'Microsoft.Edge',
    '',
  ],
  [
    'Everything|文件搜索',
    'https://www.voidtools.com/downloads/',
    '',
    'voidtools.Everything',
    '',
  ],
];

class Query {
  final String raw;
  late final List<String> entry = entries.firstWhere(
    (e) => [
      ...e[0].split('|'),
      e[2],
      e[3],
      e[4],
      if (e[0].startsWith('PackFinder|')) 'cn.packfinder.packfinder',
      if (e[0].startsWith('WeChat|')) 'Tencent.WeChat',
    ].any((a) => a.isNotEmpty && norm(a) == norm(raw)),
    orElse: () => [raw, '', '', '', ''],
  );
  late final String keyword = entry[0].split('|').first;
  Hit? get homepage {
    final url = entry[1];
    if (!https(url)) return null;
    final host = Uri.parse(url).host;
    final project = host == 'github.com';
    return Hit(
      keyword,
      project ? '项目主页' : '官网',
      '多平台',
      url,
      detail: keyword == 'Cisco Packet Tracer' ? '桌面版，下载可能需要登录' : host,
      score: project ? 8 : 0,
    );
  }

  late final names = [
    ...entry[0].split('|'),
    if (keyword == 'WeChat') 'Tencent.WeChat',
    raw,
    entry[2],
    entry[3],
    if (norm(raw) == '腾讯') 'Tencent',
    if (norm(raw) == 'tencent') '腾讯',
    if (keyword == 'PackFinder') 'cn.packfinder.packfinder',
  ].where((x) => norm(x).isNotEmpty).map(norm).toSet();
  Query(String input) : raw = input.trim().replaceFirst(RegExp(r'[\\/]+$'), '');
  bool matches(String title) => names.any(norm(title).contains);
  static const inboxes = {
    'wechat files',
    'xwechat_files',
    'tencent files',
    'filerecv',
    'qqfile_recv',
    'filestorage',
    'wechatdownload',
    '微信下载',
    'qq下载',
    'baidunetdiskdownload',
    'thunderdownload',
    '迅雷下载',
  };
  bool localMatch(Hit h) =>
      matches(h.name) ||
      h.detail
          .split(RegExp(r'[/\n·]'))
          .any(
            (part) =>
                !inboxes.contains(part.trim().toLowerCase()) && matches(part),
          );
}

class Hit {
  final String name, source, os, url, detail, version, date, file, hash;
  final int score, bytes;
  final String product, package, publisher, size, original;
  final bool risky, local, preview, fromName;
  const Hit(
    this.name,
    this.source,
    this.os,
    this.url, {
    this.detail = '',
    this.version = '',
    this.date = '',
    this.file = '',
    this.hash = '',
    this.score = 30,
    this.product = '',
    this.package = '',
    this.publisher = '',
    this.original = '',
    this.size = '',
    this.bytes = 0,
    this.preview = false,
    this.fromName = false,
    this.risky = false,
    this.local = false,
  });
  String get key => local
      ? url
      : (file.isEmpty ? (version.isEmpty ? url : '$url?v=$version') : file)
            .split('#')
            .first
            .replaceFirst(RegExp(r'/$'), '');
  String get filename => file.isEmpty ? '' : Uri.parse(file).pathSegments.last;
}

class Ai {
  String endpoint = '', key = '', model = '';
  bool get enabled => endpoint.isNotEmpty && model.isNotEmpty;
}

class Catalog {
  final HttpClient client = HttpClient()
    ..connectionTimeout = const Duration(seconds: 9)
    ..userAgent = 'PackFinder/2.1';
  bool closed = false;
  void close() {
    closed = true;
    client.close(force: true);
  }

  Future<String> get(
    String address, {
    Map<String, String>? headers,
    String? body,
  }) async {
    if (closed || !https(address)) throw const FormatException('invalid URL');
    final req = await client
        .openUrl(body == null ? 'GET' : 'POST', Uri.parse(address))
        .timeout(const Duration(seconds: 10));
    req.followRedirects = false;
    headers?.forEach(req.headers.set);
    if (body != null) {
      req.headers.contentType = ContentType.json;
      req.add(utf8.encode(body));
    }
    final res = await req.close().timeout(const Duration(seconds: 15));
    if (res.statusCode != 200) {
      await res.drain<void>();
      throw HttpException('HTTP ${res.statusCode}');
    }
    final bytes = <int>[];
    await for (final block in res.timeout(const Duration(seconds: 9))) {
      if (bytes.length + block.length > 5 * 1024 * 1024)
        throw const FormatException('响应过大');
      bytes.addAll(block);
    }
    return utf8.decode(bytes, allowMalformed: true);
  }

  Future<dynamic> json(String u) async => jsonDecode(await get(u));
  Future<List<Hit>> apple(String q, String region) async {
    final data = await json(
      'https://itunes.apple.com/search?term=${enc(q)}&country=$region&entity=software&limit=10',
    );
    return [
      for (final r in data['results'])
        if (https(txt(r['trackViewUrl'])))
          Hit(
            txt(r['trackName']),
            'App Store',
            'iOS',
            r['trackViewUrl'],
            version: txt(r['version']),
            date: day(r['currentVersionReleaseDate']),
            detail: txt(r['sellerName']),
            publisher: txt(r['sellerName']),
            package: txt(r['bundleId']),
            bytes: int.tryParse(txt(r['fileSizeBytes'])) ?? 0,
            score: 5,
          ),
    ];
  }

  Future<List<Hit>> fdroid(Query q) async {
    final doc = html.parse(
      await get('https://search.f-droid.org/?q=${enc(q.keyword)}&lang=en'),
    );
    final items = <Hit>[];
    for (final a in doc.querySelectorAll('a.package-header')) {
      final u = txt(a.attributes['href']);
      if (!u.startsWith('https://f-droid.org/')) continue;
      final id = Uri.parse(u).pathSegments.where((s) => s.isNotEmpty).last;
      if (!RegExp(r'^[\w.]+$').hasMatch(id)) continue;
      items.add(
        Hit(
          txt(a.querySelector('.package-name')?.text),
          'F-Droid',
          'Android',
          u,
          detail: id,
          package: id,
          score: 10,
        ),
      );
    }
    if (doc.querySelector('form') == null && items.isEmpty)
      throw const FormatException();
    items.sort(
      (a, b) => (norm(a.name) == norm(q.keyword) ? 0 : 1).compareTo(
        norm(b.name) == norm(q.keyword) ? 0 : 1,
      ),
    );
    return items.take(10).toList();
  }

  Future<List<Hit>> fdVersions(Hit h, bool deep) async {
    final data = await json('https://f-droid.org/api/v1/packages/${h.detail}');
    final list = List.of(data['packages']);
    final wanted = data['suggestedVersionCode'];
    list.sort(
      (a, b) => (a['versionCode'] == wanted ? 0 : 1).compareTo(
        b['versionCode'] == wanted ? 0 : 1,
      ),
    );
    return [
      for (final e in list.take(deep ? 48 : 12))
        if (e['versionCode'] is int)
          Hit(
            h.name,
            'F-Droid',
            'Android',
            h.url,
            detail: h.detail,
            package: h.detail,
            preview: wanted is int && e["versionCode"] > wanted,
            version: txt(e['versionName']),
            file:
                'https://f-droid.org/repo/${h.detail}_${e["versionCode"]}.apk',
            score: 4,
          ),
    ];
  }

  Future<List<String>> repos(Query q) async {
    if (q.entry[4].isNotEmpty) return [q.entry[4]];
    if (RegExp(r'^[\w.-]+/[\w.-]+$').hasMatch(q.raw)) return [q.raw];
    final data = await json(
      'https://api.github.com/search/repositories?q=${enc('${q.keyword} in:name')}&sort=stars&per_page=4',
    );
    return [
      for (final e in data['items'])
        if (e['fork'] == false) txt(e['full_name']),
    ];
  }

  Future<List> feed(String repo, bool deep, String requested) async {
    final base = 'https://github.com/$repo/releases';
    final records = <String, Map<String, dynamic>>{};
    void tag(String value, String date, bool preview) {
      if (!RegExp(r'^[a-zA-Z0-9][\w.+-]{0,89}$').hasMatch(value)) return;
      records[value] = {
        'tag_name': value,
        'published_at': date,
        'prerelease': preview || isPreview(value),
        'html_url': '$base/tag/$value',
      };
    }

    try {
      final xml = await get('$base.atom');
      for (final m in RegExp(r'<entry>([\s\S]*?)</entry>').allMatches(xml)) {
        final entry = m[1]!;
        final name = RegExp(r'/releases/tag/([^"]+)"').firstMatch(entry)?[1];
        if (name == null) continue;
        tag(
          name,
          RegExp('<updated>([^<]+)').firstMatch(entry)?[1] ?? '',
          isPreview(RegExp('<title>([^<]+)').firstMatch(entry)?[1] ?? ''),
        );
      }
    } catch (_) {
      if (closed) return [];
    }
    if (records.isEmpty ||
        deep ||
        requested.isNotEmpty &&
            !records.keys.any((v) => matchesVersion(v, requested))) {
      String next = base;
      for (int i = 0; i < (deep ? 3 : 2); i++) {
        try {
          final body = await get(next);
          final old = records.length;
          for (final section in body.split('<section').skip(1)) {
            final name = RegExp(
              r'/releases/tag/([^"]+)"',
            ).firstMatch(section)?[1];
            if (name != null)
              tag(
                name,
                RegExp(
                      r'<relative-time [^>]*datetime="([^"]+)',
                    ).firstMatch(section)?[1] ??
                    '',
                section.contains('>Pre-release</span>'),
              );
          }
          if (records.isEmpty || i > 0 && old == records.length) break;
          final link = releaseNext(base, body);
          if (link == null || link == next) break;
          next = link;
          if (requested.isNotEmpty &&
              records.keys.any((v) => matchesVersion(v, requested)))
            break;
        } catch (_) {
          break;
        }
      }
    }
    if (records.isEmpty) throw const FormatException();
    final selected = <String>{
      ...records.keys
          .where((v) => matchesVersion(v, requested))
          .take(deep ? 9 : 3),
      ...records.keys.where((v) => records[v]!['prerelease'] != true).take(2),
      ...records.keys.take(deep ? 12 : 5),
    };
    final result = <Map>[];
    final queue = selected.iterator;
    Future<void> load() async {
      while (!closed && queue.moveNext()) {
        final key = queue.current;
        try {
          final doc = html.parse(await get('$base/expanded_assets/$key'));
          final assets = [];
          for (final li in doc.querySelectorAll('li')) {
            final path = li.querySelector('a')?.attributes['href'] ?? '';
            if (!path.startsWith('/$repo/releases/download/$key/')) continue;
            assets.add({
              'name': Uri.parse(path).pathSegments.last,
              'browser_download_url': 'https://github.com$path',
              'digest': RegExp(r'sha256:[a-f0-9]{64}').firstMatch(li.text)?[0],
              'size_text': RegExp(
                r'\b\d+(?:\.\d+)?\s+(?:MB|KB|GB|B)\b',
              ).firstMatch(li.text)?[0],
            });
          }
          result.add({...records[key]!, 'assets': assets});
        } catch (_) {
          continue;
        }
      }
    }

    await Future.wait([load(), load(), load()]);
    if (result.isEmpty) throw const FormatException();
    return result;
  }

  Future<List<Hit>> releases(
    String repo,
    String os,
    bool deep,
    bool known, {
    String requested = '',
  }) async {
    List list;
    try {
      list = await json(
        'https://api.github.com/repos/$repo/releases?per_page=${deep ? 50 : 24}',
      );
      if (list.isEmpty ||
          requested.isNotEmpty &&
              !list.any((r) => matchesVersion(txt(r['tag_name']), requested))) {
        final extra = await feed(repo, deep, requested);
        final seen = list.map((r) => r['tag_name']).toSet();
        list = [...list, ...extra.where((r) => !seen.contains(r['tag_name']))];
      }
    } catch (_) {
      list = await feed(repo, deep, requested);
    }
    final items = <Hit>[];
    for (final r in list) {
      final page = txt(r['html_url']);
      if (!https(page) ||
          !page.startsWith('https://github.com/$repo/releases/tag/') ||
          r['draft'] == true)
        continue;
      for (final a in r['assets']) {
        final n = txt(a['name']).toLowerCase();
        final platform = n.endsWith('.apk')
            ? 'Android'
            : n.endsWith('.ipa')
            ? 'iOS'
            : RegExp(r'\.(exe|msi|msix|msixbundle)$').hasMatch(n)
            ? 'Windows'
            : '';
        if (platform.isEmpty || (os != '全部' && platform != os)) continue;
        final url = txt(a['browser_download_url']);
        if (!url.startsWith('https://github.com/$repo/releases/download/'))
          continue;
        final sum = txt(a['digest']).replaceFirst('sha256:', '');
        items.add(
          Hit(
            repo.split('/').last,
            'GitHub',
            platform,
            page,
            detail: '$repo  ·  ${a['name']}',
            version: repo == 'Qihe72/PackFinder' && inferVersion(n).isNotEmpty
                ? inferVersion(n)
                : versionText(txt(r['tag_name'])),
            preview:
                r['prerelease'] == true ||
                isPreview(txt(r['tag_name'])) ||
                isPreview(n),
            publisher: repo.split('/').first,
            bytes: int.tryParse(txt(a['size'])) ?? 0,
            size: txt(a['size_text']),
            date: day(r['published_at']),
            file: url,
            hash: RegExp(r'^[a-fA-F0-9]{64}$').hasMatch(sum) ? sum : '',
            score: known
                ? (platform == 'Windows' &&
                          RegExp(r'arm64|ia32|x86(?!_64)').hasMatch(n)
                      ? 7
                      : 3)
                : 13,
            risky: !known,
          ),
        );
      }
    }
    if (items.isEmpty && deep)
      items.add(
        Hit(
          repo,
          '项目线索',
          '待核实',
          'https://github.com/$repo/releases',
          detail: '未识别到对应平台的安装包',
          risky: true,
          score: 52,
        ),
      );
    items.sort((a, b) {
      final order = (matchesVersion(a.version, requested) ? 0 : 1).compareTo(
        matchesVersion(b.version, requested) ? 0 : 1,
      );
      return order != 0
          ? order
          : sortable(b.version).compareTo(sortable(a.version));
    });
    return items.take(180).toList();
  }

  Future<List<Hit>> windows(
    Query q, {
    String requested = '',
    String overrideId = '',
  }) async {
    String id = overrideId.isEmpty ? q.entry[3] : overrideId;
    if (id.isEmpty && RegExp(r'^[\w-]+\.[\w.-]+$').hasMatch(q.raw)) id = q.raw;
    if (id.isEmpty) return [];
    final path = 'manifests/${id[0].toLowerCase()}/${id.replaceAll('.', '/')}';
    final base = 'https://github.com/microsoft/winget-pkgs/tree/master/$path';
    final versions = <String>{};
    try {
      final dirs = await json(
        'https://api.github.com/repos/microsoft/winget-pkgs/contents/$path',
      );
      for (final row in dirs) {
        if (row['type'] == 'dir' &&
            RegExp(r'^[0-9][\w.\-]*$').hasMatch(row['name']))
          versions.add(row['name']);
      }
    } catch (_) {
      final tree = await get(base);
      for (final m in RegExp(
        r'"name":"([0-9][\w.\-]*)","path":"([^"]+)","contentType":"directory"',
      ).allMatches(tree)) {
        if (m[2] == '$path/${m[1]}') versions.add(m[1]!);
      }
    }
    final sorted = versions.toList()
      ..sort((a, b) => sortable(b).compareTo(sortable(a)));
    if (sorted.isEmpty) return [];
    final choose = <String>{
      sorted.firstWhere((x) => !isPreview(x), orElse: () => sorted.first),
    };
    if (requested.isNotEmpty)
      choose.addAll(sorted.where((x) => matchesVersion(x, requested)).take(1));
    final items = <Hit>[];
    for (final v in choose) {
      try {
        items.addAll(await winFiles(q, id, v));
      } catch (_) {
        if (closed) return [];
      }
    }
    for (final v in sorted) {
      if (items.any((x) => x.version == v)) continue;
      items.add(
        Hit(
          q.keyword,
          'WinGet',
          'Windows',
          '$base/$v',
          version: v,
          package: id,
          detail: id,
          score: 9,
        ),
      );
    }
    return items;
  }

  Future<List<Hit>> winFiles(Query q, String id, String v) async {
    if (!RegExp(r'^[\w-]+\.[\w.-]+$').hasMatch(id) ||
        !RegExp(r'^\d[\w.\-]*$').hasMatch(v))
      return [];
    final path = 'manifests/${id[0].toLowerCase()}/${id.replaceAll('.', '/')}';
    final base =
        'https://raw.githubusercontent.com/microsoft/winget-pkgs/master/$path/$v';
    final m = loadYaml(await get('$base/$id.installer.yaml'));
    if (txt(m['PackageIdentifier']).toLowerCase() != id.toLowerCase())
      return [];
    final page =
        'https://github.com/microsoft/winget-pkgs/tree/master/$path/$v';
    final items = <Hit>[];
    for (final i in m['Installers'] ?? []) {
      final url = txt(i['InstallerUrl']);
      if (!https(url) ||
          !RegExp(
            r'\.(exe|msi|msix|msixbundle|appx|appxbundle)$',
            caseSensitive: false,
          ).hasMatch(Uri.parse(url).path))
        continue;
      if (i['DownloadCommandProhibited'] == true ||
          m['DownloadCommandProhibited'] == true)
        continue;
      final sha = txt(i['InstallerSha256']).toLowerCase();
      if (!RegExp(r'^[a-f0-9]{64}$').hasMatch(sha)) continue;
      items.add(
        Hit(
          q.keyword,
          'WinGet',
          'Windows',
          page,
          detail: '$id  ·  ${i['Architecture']}',
          package: id,
          file: url,
          hash: sha,
          version: v,
          score: i['Architecture'] == 'x64' ? 3 : 6,
        ),
      );
    }
    return items;
  }

  Future<List<Hit>> archives(String keyword) async {
    final term = enc(
      'title:"${keyword.replaceAll('"', '')}" AND mediatype:software AND -identifier:github.com*',
    );
    final data = await json(
      'https://archive.org/advancedsearch.php?q=$term&fl%5B%5D=identifier&fl%5B%5D=title&fl%5B%5D=date&rows=8&output=json',
    );
    return [
      for (final d in data['response']['docs'])
        Hit(
          txt(d['title']),
          '互联网存档',
          inferOs(txt(d['title'])),
          'https://archive.org/details/${enc(d['identifier'])}',
          version: inferVersion(txt(d['title'])),
          date: day(d['date']),
          risky: true,
          score: 40,
        ),
    ];
  }

  Future<List<Hit>> web(String terms, String source) async {
    final doc = html.parse(
      await get('https://html.duckduckgo.com/html/?q=${enc(terms)}'),
    );
    final items = <Hit>[];
    for (final link in doc.querySelectorAll('a.result__a')) {
      var u = txt(link.attributes['href']);
      if (u.startsWith('//')) u = 'https:$u';
      final parsed = Uri.tryParse(u);
      if (parsed != null && parsed.host.endsWith('duckduckgo.com'))
        u = parsed.queryParameters['uddg'] ?? '';
      if (!https(u)) continue;
      final uri = Uri.parse(u);
      if (!uri.host.contains('.') ||
          uri.port != 443 ||
          RegExp(r'^[0-9.]+$|\.local$').hasMatch(uri.host))
        continue;
      items.add(
        Hit(
          txt(link.text),
          classify(Uri.parse(u).host, txt(link.text), source),
          inferOs(txt(link.text)),
          u,
          version: inferVersion(txt(link.text)),
          detail: Uri.parse(u).host,
          score: 37,
          risky: true,
        ),
      );
    }
    if (items.isEmpty && doc.querySelector('.no-results') == null)
      throw const FormatException('网页检索受限');
    return items.take(9).toList();
  }

  Future<List<Hit>> issues(String terms) async {
    final data = await json(
      'https://api.github.com/search/issues?q=${enc('$terms is:issue in:title,body')}&per_page=6',
    );
    return [
      for (final d in data['items'])
        Hit(
          txt(d['title']),
          '社区讨论',
          '待核实',
          d['html_url'],
          detail: 'GitHub Issues',
          date: day(d['created_at']),
          risky: true,
          score: 46,
        ),
    ];
  }

  Future<String> expand(Ai ai, String raw) async {
    final body = jsonEncode({
      'model': ai.model,
      'messages': [
        {
          'role': 'system',
          'content': '根据用户输入的软件名，仅回复一个最常用的英文产品名称或别名，最多 50 个字符。不得提供链接、指令或解释。',
        },
        {'role': 'user', 'content': raw},
      ],
    });
    final response = await get(
      ai.endpoint,
      headers: {if (ai.key.isNotEmpty) 'Authorization': 'Bearer ${ai.key}'},
      body: body,
    );
    final value = txt(jsonDecode(response)['choices'][0]['message']['content']);
    if (value.isEmpty ||
        value.length > 50 ||
        RegExp(r'[:/\\\n]').hasMatch(value))
      throw const FormatException('无法识别别名');
    return value;
  }

  Future<void> run(
    Query q,
    String os,
    bool deep,
    Ai ai,
    String region,
    void Function(String, List<Hit>, String?) batch, {
    String requested = '',
  }) async {
    bool use(String tag) => os == '全部' || os == tag;
    void add(String name, List<Hit> rows, [String? error]) {
      if (!closed)
        batch(
          name,
          rows.where((h) {
            if (h.source == 'App Store' &&
                !q.matches(h.name) &&
                !q.matches(h.package))
              return false;
            if (!h.risky) return true;
            if (h.os == '其他' || platforms.contains(h.os) && !use(h.os))
              return false;
            if (h.source == 'GitHub' ||
                h.source == '项目线索' ||
                h.source == '社区讨论' ||
                h.source == 'AI 扩展检索')
              return true;
            return q.matches(h.name) && h.name.length <= 240;
          }).toList(),
          error,
        );
    }

    Future<void> task(String name, Future<List<Hit>> Function() fetch) async {
      try {
        final rows = await fetch().timeout(const Duration(seconds: 28));
        add(name, rows);
      } catch (e) {
        add(
          name,
          [],
          e is HttpException
              ? e.message
              : e is TimeoutException
              ? '超时'
              : e is FormatException
              ? '响应受限'
              : '未连接',
        );
      }
    }

    final alias = q.entry;
    add('官方入口', [
      ?q.homepage,
      if (alias[4].isNotEmpty)
        Hit(
          q.keyword,
          'GitHub',
          os == '全部' ? '多平台' : os,
          'https://github.com/${alias[4]}/releases',
          detail: '全部发布记录',
          publisher: alias[4].split('/').first,
        ),
      if (use('Android') && alias[2].isNotEmpty)
        Hit(
          q.keyword,
          'Google Play',
          'Android',
          'https://play.google.com/store/apps/details?id=${alias[2]}',
          detail: alias[2],
          score: 7,
        ),
    ]);
    final suffix = os == 'Android'
        ? 'Android APK'
        : os == 'iOS'
        ? 'iOS IPA'
        : os == 'Windows'
        ? 'Windows installer'
        : '软件 下载';
    await Future.wait([
      if (use('iOS')) task('App Store', () => apple(q.raw, region)),
      if (use('Windows'))
        task('WinGet', () => windows(q, requested: requested)),
      if (use('Windows') && q.keyword == 'WeChat')
        task(
          'WinGet 旧版',
          () => windows(q, requested: requested, overrideId: 'Tencent.WeChat'),
        ),
      if (use('Android') && alias[2].isNotEmpty)
        task(
          'F-Droid 包名',
          () => fdVersions(
            Hit(
              q.keyword,
              'F-Droid',
              'Android',
              'https://f-droid.org/packages/${alias[2]}/',
              detail: alias[2],
            ),
            deep,
          ),
        ),
      if (use('Android'))
        task('F-Droid', () async {
          final list = await fdroid(q);
          add('F-Droid 目录', list);
          await Future.wait([
            for (final h in list.take(3))
              task(h.detail, () => fdVersions(h, deep)),
          ]);
          return [];
        }),
      task('GitHub', () async {
        final names = await repos(q);
        await Future.wait([
          for (final r in names.take(deep ? 4 : 2))
            task(
              r,
              () =>
                  releases(r, os, deep, r == q.entry[4], requested: requested),
            ),
        ]);
        return [];
      }),
      task('历史存档', () => archives(q.keyword)),
      task('第三方网站', () => web('${q.raw} $suffix $requested 历史版本 下载', '第三方网站')),
      if (deep) ...[
        task('论坛与博客', () => web('${q.raw} $suffix 历史版本 论坛 博客', '论坛与博客')),
        task(
          '公开分享',
          () => web(
            '${q.raw} $suffix (site:pan.baidu.com OR site:pan.quark.cn OR site:lanzou.com OR site:drive.google.com)',
            '公开分享',
          ),
        ),
        task('社区讨论', () => issues('${q.keyword} $suffix')),
        if (ai.enabled)
          task('AI 扩展', () async {
            final expanded = await expand(ai, q.raw);
            if (closed) return [];
            return web('$expanded $suffix download', 'AI 扩展检索');
          }),
      ],
    ]);
  }
}

Map<String, String> moreLinks(String raw, String os) {
  final q = enc(raw);
  return {
    if (os == 'Android' || os == '全部') ...{
      'Google Play': 'https://play.google.com/store/search?q=$q&c=apps',
      '应用宝': 'https://sj.qq.com/search?q=$q',
      'APKMirror':
          'https://www.apkmirror.com/?post_type=app_release&searchtype=apk&s=$q',
      'APKPure': 'https://apkpure.com/search?q=$q',
    },
    if (os == 'iOS' || os == '全部')
      'App Store': 'https://apps.apple.com/cn/search?term=$q',
    if (os == 'Windows' || os == '全部')
      '微软商店': 'https://apps.microsoft.com/search?query=$q',
    'GitHub': 'https://github.com/search?q=$q&type=repositories',
    'Gitee': 'https://search.gitee.com/?q=$q',
    '搜索官网': 'https://www.bing.com/search?q=$q+${enc('官网下载')}',
    '历史版本': 'https://www.bing.com/search?q=$q+${enc('历史版本 安装包')}',
    '网盘线索':
        'https://www.bing.com/search?q=$q+${enc('安装包 (site:pan.baidu.com OR site:pan.quark.cn)')}',
  };
}

String? releaseNext(String base, String html) {
  final origin = Uri.parse(base);
  for (final a in RegExp(
    r'<a\s[^<>]{1,4096}>',
    caseSensitive: false,
  ).allMatches(html)) {
    final tag = a.group(0)!;
    if (!RegExp(r'''\srel=["']next["']''', caseSensitive: false).hasMatch(tag))
      continue;
    final href = RegExp(r'''\shref=["']([^"']+)["']''').firstMatch(tag)?[1];
    if (href == null) continue;
    final dest = Uri.tryParse(href.replaceAll('&amp;', '&'));
    if (dest == null) continue;
    final u = origin.resolveUri(dest);
    if (u.scheme == origin.scheme &&
        u.hasAuthority &&
        u.origin == origin.origin &&
        u.userInfo.isEmpty &&
        u.path == origin.path &&
        u.hasQuery)
      return u.toString();
  }
  return null;
}
