import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart' hide Finder;
import 'package:packfinder/main.dart';
import 'package:packfinder/catalog.dart';

const samples = [
  Hit(
    '微信',
    '产品官网',
    'Android',
    'https://weixin.qq.com',
    version: '8.0.60',
    file: 'https://example.org/latest.apk',
  ),
  Hit(
    '微信',
    'Google Play',
    'Android',
    'https://play.google.com',
    version: '8.0.60',
  ),
  Hit('微信', '产品官网', 'Android', 'https://weixin.qq.com/old', version: '8.0.9'),
  Hit(
    '微信',
    '产品官网',
    'Android',
    'https://weixin.qq.com/older',
    version: '8.0.12',
  ),
  Hit(
    '微信',
    '论坛',
    'Android',
    'https://example.org/forum',
    version: '9.9.9',
    risky: true,
  ),
];

class PreviewCatalog extends Catalog {
  PreviewCatalog(this.rows);
  final List<Hit> rows;
  @override
  Future<void> run(
    Query q,
    String os,
    bool deep,
    Ai ai,
    String region,
    void Function(String, List<Hit>, String?) batch, {
    String requested = '',
  }) async {
    batch('test', rows, null);
  }
}

Future<void> submit(WidgetTester t, String term) async {
  await t.enterText(find.byType(TextField).first, term);
  await t.testTextInput.receiveAction(TextInputAction.search);
  await t.pumpAndSettle();
}

void main() {
  testWidgets('iOS website action passes only the Cisco URL to the browser', (
    t,
  ) async {
    final urls = <Object?>[];
    final messenger =
        TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger;
    messenger.setMockMethodCallHandler(ch, (call) async {
      if (call.method == 'web') urls.add(call.arguments);
      return null;
    });
    final site = Query('Packet Tracer').homepage!;
    await t.pumpWidget(
      Finder(
        createCatalog: () => PreviewCatalog([
          const Hit(
            'Packet Tracer 官网',
            '第三方网站',
            'iOS',
            'https://www.netacad.com.example.org/',
            risky: true,
            version: '99.0',
          ),
          site,
        ]),
      ),
    );
    await t.pumpAndSettle();
    await submit(t, 'iOS Packet Tracer');
    expect(urls, isEmpty);
    expect(find.text('官网 · www.netacad.com'), findsOneWidget);
    await t.tap(find.text('打开官网'));
    await t.pumpAndSettle();
    expect(urls, ['https://www.netacad.com/resources/lab-downloads']);
  });
  test('requested iOS version is never replaced by a generic website', () {
    final plan = SearchPlan('iOS 微信 8.0.9', 'iOS');
    const item = Hit(
      '微信',
      'App Store',
      'iOS',
      'https://apps.apple.com/cn/app/id414478124',
      version: '8.0.9',
      package: 'com.tencent.xin',
    );
    final group = AppGroup.build([plan.query.homepage!, item], plan).first;
    expect(group.website?.origin, 'weixin.qq.com');
    expect(primarySource(group, plan), same(item));
  });
  test('Cisco aliases resolve only to the listed website', () {
    for (final name in [
      'packet tracer',
      'PacketTracer',
      'Cisco Packet Tracer',
      '思科模拟器',
      'packet tracer 官网下载',
    ]) {
      final p = SearchPlan(name, 'Windows');
      expect(
        p.query.homepage?.url,
        'https://www.netacad.com/resources/lab-downloads',
      );
      expect(p.display, 'Cisco Packet Tracer');
    }
    expect(Query('Packet Tracer Pro').homepage, isNull);
    expect(Query('PackFinder').homepage?.source, '项目主页');
    final plan = SearchPlan('packet tracer', 'Windows');
    final g = AppGroup.build(const [
      Hit(
        '官网',
        '第三方网站',
        'Windows',
        'https://www.netacad.com.example.org',
        risky: true,
        version: '99.0',
      ),
    ], plan).first;
    expect(primarySource(g, plan), isNull);
    expect(g.website, isNull);
  });
  testWidgets('website first, independent of version and store ordering', (
    t,
  ) async {
    final home = Query('微信').homepage!;
    final rows = [samples[1], samples.last, home];
    await t.pumpWidget(Finder(createCatalog: () => PreviewCatalog(rows)));
    await t.pumpAndSettle();
    await submit(t, '微信');
    expect(find.text('打开官网'), findsOneWidget);
    expect(find.text('官网 · weixin.qq.com'), findsOneWidget);
    expect(find.text('打开商店'), findsNothing);
    expect(find.textContaining('最新稳定版'), findsOneWidget);
    final plan = SearchPlan('微信 7.0', 'Android');
    expect(primarySource(AppGroup.build(rows, plan).first, plan), isNull);
  });
  testWidgets('Packet Tracer has a desktop website and no invented APK', (
    t,
  ) async {
    final home = Query('packet tracer').homepage!;
    await t.pumpWidget(
      Finder(
        createCatalog: () => PreviewCatalog([
          home,
          const Hit(
            'Packet Tracer 官网',
            '第三方网站',
            'Android',
            'https://netacad.com.example.org',
            risky: true,
          ),
        ]),
      ),
    );
    await t.pumpAndSettle();
    await submit(t, 'packet tracer');
    expect(find.text('官网 · www.netacad.com'), findsOneWidget);
    expect(find.text('打开官网'), findsOneWidget);
    expect(find.textContaining('桌面版'), findsOneWidget);
    expect(find.text('Android'), findsNothing);
    expect(find.widgetWithText(FilledButton, '下载'), findsNothing);
  });
  testWidgets('store-only result never promises an installer or version', (
    t,
  ) async {
    await t.pumpWidget(
      Finder(
        createCatalog: () => PreviewCatalog(const [
          Hit(
            '微信',
            'Google Play',
            'Android',
            'https://play.google.com/store/apps/details?id=com.tencent.mm',
          ),
        ]),
      ),
    );
    await t.pumpAndSettle();
    await submit(t, '微信');
    expect(find.text('打开商店'), findsOneWidget);
    expect(find.textContaining('最新稳定版'), findsNothing);
    expect(find.text('其他来源'), findsNothing);
    expect(find.textContaining('weixin.qq.com'), findsNothing);
  });
  testWidgets('IPA signing is clear before download', (t) async {
    await t.pumpWidget(
      Finder(
        createCatalog: () => PreviewCatalog(const [
          Hit(
            'PackFinder',
            'GitHub',
            'iOS',
            'https://github.com/Qihe72/PackFinder',
            version: '2.1.0',
            file: 'https://example.org/test.ipa',
          ),
        ]),
      ),
    );
    await t.pumpAndSettle();
    await submit(t, 'iOS 寻包');
    expect(find.textContaining('安装需自行签名'), findsOneWidget);
  });
  testWidgets('one stable choice, details on demand, back to a quiet home', (
    t,
  ) async {
    t.view.physicalSize = const Size(320, 660);
    t.view.devicePixelRatio = 1;
    addTearDown(t.view.resetPhysicalSize);
    addTearDown(t.view.resetDevicePixelRatio);
    await t.pumpWidget(Finder(createCatalog: () => PreviewCatalog(samples)));
    await t.pumpAndSettle();
    await submit(t, '微信');
    expect(find.textContaining('8.0.60'), findsOneWidget);
    expect(find.widgetWithText(FilledButton, '下载'), findsOneWidget);
    expect(find.textContaining('Google Play'), findsNothing);
    expect(find.textContaining('论坛'), findsNothing);
    expect(find.textContaining('8.0.9'), findsNothing);
    await t.tap(find.text('历史版本'));
    await t.pumpAndSettle();
    expect(
      t.getTopLeft(find.text('8.0.12')).dy,
      lessThan(t.getTopLeft(find.text('8.0.9')).dy),
    );
    expect(find.text('9.9.9'), findsNothing);
    await t.binding.handlePopRoute();
    await t.pumpAndSettle();
    await t.tap(find.textContaining('其他来源 ·'));
    await t.pumpAndSettle();
    expect(find.textContaining('第三方文件可能被改动'), findsOneWidget);
    expect(find.textContaining('Google Play'), findsWidgets);
    await t.binding.handlePopRoute();
    await t.pumpAndSettle();
    await t.binding.handlePopRoute();
    await t.pumpAndSettle();
    expect(find.text('识别安装包'), findsOneWidget);
    expect(find.text('最近搜索'), findsNothing);
    await t.tap(find.byType(TextField).first);
    await t.pumpAndSettle();
    expect(find.text('最近搜索'), findsOneWidget);
    expect(t.takeException(), isNull);
  });
  testWidgets('only unverified sources never get a primary button', (t) async {
    await t.pumpWidget(
      Finder(createCatalog: () => PreviewCatalog([samples.last])),
    );
    await t.pumpAndSettle();
    await submit(t, '微信');
    expect(find.textContaining('只有未经核实'), findsOneWidget);
    expect(find.text('第三方线索'), findsOneWidget);
    expect(find.text('版本记录'), findsNothing);
    expect(find.byType(FilledButton), findsNothing);
  });
  test('never silently substitute a different version', () {
    final plan = SearchPlan('微信 9.9.9', 'Android');
    final group = AppGroup.build(samples, plan).first;
    expect(primarySource(group, plan), isNull);
  });
}
