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
          Hit('微信', '产品官网', '多平台', 'https://weixin.qq.com/'),
        ]),
      ),
    );
    await t.pumpAndSettle();
    await submit(t, '微信');
    expect(find.text('打开商店'), findsOneWidget);
    expect(find.textContaining('最新稳定版'), findsNothing);
    expect(find.text('其他来源'), findsOneWidget);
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
