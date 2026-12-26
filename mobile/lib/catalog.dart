import 'dart:async';
import 'dart:convert';
import 'dart:io';
import 'package:html/parser.dart' as html;
import 'package:yaml/yaml.dart';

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
    'PackFinder|寻包',
    'https://github.com/Qihe72/PackFinder',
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
    'https://im.qq.com/',
    'com.tencent.mobileqq',
    'Tencent.QQ.NT',
    '',
  ],
  [
    'DingTalk|钉钉',
    'https://www.dingtalk.com/',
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
    'https://www.mozilla.org/firefox/',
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
    'https://github.com/farion1231/cc-switch',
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
    'https://www.feishu.cn/',
    'com.ss.android.lark',
    'ByteDance.Feishu',
    '',
  ],
  [
    'BaiduNetdisk|百度网盘|百度云',
    'https://pan.baidu.com/',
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
  ['7-Zip|7z', 'https://www.7-zip.org/', '', '7zip.7zip', 'ip7z/7zip'],
  ['F-Droid|Fdroid', 'https://f-droid.org/', 'org.fdroid.fdroid', '', ''],
  [
    'NewPipe',
    'https://newpipe.net/',
    'org.schabi.newpipe',
    '',
    'TeamNewPipe/NewPipe',
  ],
  [
    'KDE Connect|KDE连接',
    'https://kdeconnect.kde.org/',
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
    'https://joplinapp.org/',
    'net.cozic.joplin',
    'Joplin.Joplin',
    'laurent22/joplin',
  ],
  [
    'Syncthing',
    'https://syncthing.net/',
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
];

class Query {
  final String raw;
  late final List<String> entry = entries.firstWhere(
    (e) => [
      ...e[0].split('|'),
      e[2],
      e[3],
      e[4],
    ].any((a) => a.isNotEmpty && norm(a) == norm(raw)),
    orElse: () => [raw, '', '', '', ''],
  );
  late final String keyword = entry[0].split('|').first;
  late final names = [
    ...entry[0].split('|'),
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
  final int score;
  final bool risky, local;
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
    this.risky = false,
    this.local = false,
  });
  String get key => local
      ? url
      : (file.isEmpty ? url : file)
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
    ..userAgent = 'PackFinder/1.0';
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
      for (final e in list.take(deep ? 4 : 1))
        if (e['versionCode'] is int)
          Hit(
            h.name,
            'F-Droid',
            'Android',
            h.url,
            detail: h.detail,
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

  Future<List> feed(String repo, bool deep) async {
    final xml = await get('https://github.com/$repo/releases.atom');
    final tags = RegExp(
      '<entry>([\\s\\S]*?)</entry>',
    ).allMatches(xml).take(deep ? 3 : 1);
    final list = [];
    for (final m in tags) {
      final entry = m.group(1)!;
      final tag = RegExp('/releases/tag/([^"]+)"').firstMatch(entry)?.group(1);
      if (tag == null) continue;
      final doc = html.parse(
        await get('https://github.com/$repo/releases/expanded_assets/$tag'),
      );
      final assets = [];
      for (final li in doc.querySelectorAll('li')) {
        final path = li.querySelector('a')?.attributes['href'] ?? '';
        if (!path.startsWith('/$repo/releases/download/')) continue;
        assets.add({
          'name': Uri.parse(path).pathSegments.last,
          'browser_download_url': 'https://github.com$path',
          'digest': RegExp(
            r'sha256:[a-f0-9]{64}',
          ).firstMatch(li.text)?.group(0),
        });
      }
      list.add({
        'assets': assets,
        'tag_name': tag,
        'published_at': RegExp('<updated>([^<]+)').firstMatch(entry)?.group(1),
        'html_url': 'https://github.com/$repo/releases/tag/$tag',
      });
    }
    return list;
  }

  Future<List<Hit>> releases(
    String repo,
    String os,
    bool deep,
    bool known,
  ) async {
    List list;
    try {
      list = await feed(repo, deep);
    } catch (_) {
      list = await json(
        'https://api.github.com/repos/$repo/releases?per_page=${deep ? 6 : 2}',
      );
    }
    final items = <Hit>[];
    for (final r in list) {
      final page = txt(r['html_url']);
      if (!https(page) || (!deep && r['prerelease'] == true)) continue;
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
        if (!url.startsWith('https://github.com/')) continue;
        final sum = txt(a['digest']).replaceFirst('sha256:', '');
        items.add(
          Hit(
            repo.split('/').last,
            'GitHub',
            platform,
            page,
            detail: '$repo  ·  ${a['name']}',
            version: txt(r['tag_name']),
            date: day(r['published_at']),
            file: url,
            hash: RegExp(r'^[a-fA-F0-9]{64}$').hasMatch(sum) ? sum : '',
            score: known ? 3 : 13,
            risky: !known,
          ),
        );
      }
      if (!deep && items.isNotEmpty) break;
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
    return items.take(30).toList();
  }

  Future<List<Hit>> windows(Query q) async {
    String id = q.entry[3];
    if (id.isEmpty && RegExp(r'^[\w-]+\.[\w.-]+$').hasMatch(q.raw)) id = q.raw;
    if (id.isEmpty) return [];
    final path = 'manifests/${id[0].toLowerCase()}/${id.replaceAll('.', '/')}';
    final dirs = await json(
      'https://api.github.com/repos/microsoft/winget-pkgs/contents/$path',
    );
    final versions = <String>[
      for (final row in dirs)
        if (row['type'] == 'dir' &&
            RegExp(r'^[0-9][\w.\-]*$').hasMatch(row['name']))
          row['name'],
    ];
    String sortable(String s) =>
        s.replaceAllMapped(RegExp(r'\d+'), (m) => m[0]!.padLeft(12, '0'));
    versions.sort((a, b) => sortable(b).compareTo(sortable(a)));
    if (versions.isEmpty) return [];
    final v = versions.first;
    final base =
        'https://raw.githubusercontent.com/microsoft/winget-pkgs/master/$path/$v';
    final m = loadYaml(await get('$base/$id.installer.yaml'));
    final page =
        'https://github.com/microsoft/winget-pkgs/tree/master/$path/$v';
    final items = <Hit>[];
    for (final i in m['Installers'] ?? []) {
      final url = txt(i['InstallerUrl']);
      if (!https(url) ||
          !RegExp(
            r'\.(exe|msi|msix|msixbundle)$',
            caseSensitive: false,
          ).hasMatch(Uri.parse(url).path))
        continue;
      if (i['DownloadCommandProhibited'] == true ||
          m['DownloadCommandProhibited'] == true)
        continue;
      items.add(
        Hit(
          q.keyword,
          'WinGet',
          'Windows',
          page,
          detail: '$id  ·  ${i['Architecture']}',
          file: url,
          hash: txt(i['InstallerSha256']).toLowerCase(),
          version: v,
          score: i['Architecture'] == 'x64' ? 3 : 6,
        ),
      );
    }
    return items;
  }

  Future<List<Hit>> archives(String keyword) async {
    final term = enc(
      'title:"${keyword.replaceAll('"', '')}" AND mediatype:software',
    );
    final data = await json(
      'https://archive.org/advancedsearch.php?q=$term&fl%5B%5D=identifier&fl%5B%5D=title&fl%5B%5D=date&rows=8&output=json',
    );
    return [
      for (final d in data['response']['docs'])
        Hit(
          txt(d['title']),
          '互联网存档',
          '待核实',
          'https://archive.org/details/${enc(d['identifier'])}',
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
      items.add(
        Hit(
          txt(link.text),
          source,
          '待核实',
          u,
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
    void Function(String, List<Hit>, String?) batch,
  ) async {
    bool use(String tag) => os == '全部' || os == tag;
    void add(String name, List<Hit> rows, [String? error]) {
      if (!closed) batch(name, rows, error);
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
      if (alias[1].isNotEmpty)
        Hit(
          q.keyword,
          '产品官网',
          '多平台',
          alias[1],
          detail: Uri.parse(alias[1]).host,
          score: 8,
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
      if (use('Windows')) task('WinGet', () => windows(q)),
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
            task(r, () => releases(r, os, deep, r == q.entry[4])),
        ]);
        return [];
      }),
      if (deep) ...[
        task('历史存档', () => archives(q.keyword)),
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
    '官网': 'https://www.bing.com/search?q=$q+${enc('官网下载')}',
    '历史版本': 'https://www.bing.com/search?q=$q+${enc('历史版本 安装包')}',
    '网盘线索':
        'https://www.bing.com/search?q=$q+${enc('安装包 (site:pan.baidu.com OR site:pan.quark.cn)')}',
  };
}
