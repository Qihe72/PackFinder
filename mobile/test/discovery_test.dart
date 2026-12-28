import 'package:flutter_test/flutter_test.dart' hide Finder;
import 'package:packfinder/main.dart';
import 'package:packfinder/catalog.dart';

class Fixtures extends Catalog {
  @override
  Future<String> get(
    String address, {
    Map<String, String>? headers,
    String? body,
  }) async {
    if (address.contains('api.github.com')) throw const FormatException();
    if (address.contains('tree/master/'))
      return '{"items":[{"name":"3.9.12","path":"manifests/t/Tencent/WeChat/3.9.12","contentType":"directory"},{"name":"3.8.1","path":"manifests/t/Tencent/WeChat/3.8.1","contentType":"directory"}]}';
    if (address.contains('raw.githubusercontent.com'))
      return 'PackageIdentifier: Tencent.WeChat\nInstallers:\n- Architecture: x64\n  InstallerUrl: https://example.org/a.exe\n  InstallerSha256: ${'a' * 64}';
    if (address.endsWith('.atom'))
      return '<entry><link href="https://github.com/Qihe72/PackFinder/releases/tag/mobile-v1.0.1"/></entry>';
    if (address.contains('/expanded_assets/'))
      return '<li><a href="/Qihe72/PackFinder/releases/download/mobile-v1.0.1/PackFinder-Windows-1.1.1.exe">file</a><span>sha256:${'a' * 64}</span></li>';
    if (address.contains('duckduckgo.com'))
      return '<a class="result__a" href="https://pan.baidu.com/a">微信 3.9.1 网盘</a><a class="result__a" href="https://example.org/">微信 iOS 6.0</a>';
    return '{"response":{"docs":[]}}';
  }
}

void main() {
  test('manual platform changes keep version and local-only scope', () {
    final a = SearchPlan('本地 Windows 微信 3.9', 'iOS');
    final b = SearchPlan(a.withoutPlatform, 'Android');
    expect(b.local, isTrue);
    expect(b.platform, 'Android');
    expect(b.version, '3.9');
    expect(b.name, '微信');
    expect(SearchPlan('已安装 Android 微信', 'iOS').withoutPlatform, '已安装 微信');
    expect(SearchPlan('Android 微信 历史版本', 'iOS').withoutPlatform, '微信 历史版本');
  });
  test('Chinese intent, platform and safe local search', () {
    final p = SearchPlan('微信安卓版 8.0', 'Windows');
    expect(p.platform, 'Android');
    expect(p.version, '8.0');
    expect(p.name, '微信');
    expect(SearchPlan('下载过的微信安装包', 'iOS').local, isTrue);
    expect(SearchPlan(r'C:\Work\setup.exe', 'Android').offline, isTrue);
    expect(SearchPlan('7-Zip', 'Windows').version, '');
    expect(SearchPlan('Windows Terminal', 'Windows').name, 'Windows Terminal');
    expect(SearchPlan('Office 365', 'Windows').version, '');
    expect(matchesVersion('3.90.1', '3.9'), isFalse);
    expect(matchesVersion('3.9.13', '3.9'), isTrue);
  });
  test('release order, duplicate, identity and folder evidence', () {
    final entries = [
      for (final v in ['4.9.9', '4.10.1', '5.0-beta', '3.9.1'])
        Hit('微信', 'WinGet', 'Windows', 'https://example.org/$v', version: v),
      const Hit(
        '微信 99.1',
        '论坛帖子',
        'Windows',
        'https://example.org/x',
        version: '99.1',
        risky: true,
      ),
      const Hit(
        'setup.exe',
        '本机',
        'Windows',
        'local',
        product: '微信',
        version: '3.9.1',
        local: true,
      ),
      const Hit(
        'setup.exe',
        '本机',
        'Windows',
        'folder',
        version: '100.1',
        detail: '微信/4.0',
        local: true,
      ),
      const Hit(
        '微信',
        '已安装',
        'Android',
        'app:bad',
        version: '5.1',
        local: true,
        package: 'org.example.other',
      ),
      const Hit(
        '微信',
        '已安装',
        'Android',
        'app:good',
        version: '5.1',
        local: true,
        package: 'com.tencent.mm',
      ),
    ];
    final apps = AppGroup.build(entries, SearchPlan('微信 3.9', 'Windows'));
    expect(apps.length, 3);
    final app = apps.first;
    expect(app.latest!.version, '4.10.1');
    expect(app.preferred!.version, '3.9.1');
    expect(app.preferred!.hits.length, 2);
    expect(app.preferred!.saved, isTrue);
    expect(app.loose.single.url, 'folder');
    expect(app.risks.single.highRisk, isTrue);
    expect(
      AppGroup.build(entries, SearchPlan('微信 2.4', 'Windows')).first.preferred,
      isNull,
    );
  });
  test(
    'direct third-party results, GitHub fallback, historical WinGet files',
    () async {
      final c = Fixtures();
      addTearDown(c.close);
      final list = await c.windows(
        Query('微信'),
        overrideId: 'Tencent.WeChat',
        requested: '3.9',
      );
      expect(list.length, 2);
      expect(list.first.hash.length, 64);
      final gh = await c.releases('Qihe72/PackFinder', 'Windows', false, true);
      expect(gh.single.version, '1.1.1');
      expect(gh.single.hash.length, 64);
      final rows = <Hit>[];
      await c.run(
        Query('微信'),
        'Windows',
        false,
        Ai(),
        'cn',
        (_, r, e) => rows.addAll(r),
        requested: '3.9',
      );
      expect(rows.where((h) => h.highRisk).single.version, '3.9.1');
      expect(rows.any((h) => h.os == 'iOS'), isFalse);
    },
  );
  testWidgets('single-file permission, unknown identity and one-tap SHA256', (
    t,
  ) async {
    final messenger =
        TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger;
    messenger.setMockMethodCallHandler(
      ch,
      (call) async => switch (call.method) {
        'pickFile' => {
          'name': 'base1.apk',
          'size': '8',
          'id': 'content://picked',
        },
        'digest' => 'a' * 64,
        _ => null,
      },
    );
    await t.pumpWidget(const Finder());
    await t.pumpAndSettle();
    await t.tap(find.text('历史版本'));
    await t.pumpAndSettle();
    expect(find.text('想找哪个版本？'), findsOneWidget);
    await t.ensureVisible(find.text('识别安装包'));
    await t.tap(find.text('识别安装包'));
    await t.pumpAndSettle();
    expect(find.text('base1.apk'), findsOneWidget);
    expect(find.text('版本  未知'), findsOneWidget);
    await t.tap(find.text('计算 SHA256'));
    await t.pumpAndSettle();
    expect(find.text('复制 SHA256'), findsOneWidget);
    expect(t.takeException(), isNull);
  });
}
