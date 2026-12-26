import 'package:flutter_test/flutter_test.dart' hide Finder;
import 'package:flutter/material.dart';
import 'package:packfinder/main.dart';
import 'package:packfinder/catalog.dart';

void main() {
  test('aliases and link guards', () {
    expect(Query('微信').matches('Weixin.apk'), true);
    expect(Query('CC SWITCH').matches('CC-Switch.msi'), true);
    expect(Query('火狐').keyword, 'Firefox');
    expect(https('file:///tmp/hello'), false);
    expect(https('https://user@host.com/'), false);
    expect(https('https://github.com/'), true);
  });
  for (final w in [320.0, 393.0]) {
    testWidgets('navigation, local access and offline search at $w', (t) async {
      t.view.physicalSize = Size(w, 760);
      t.view.devicePixelRatio = 1;
      addTearDown(t.view.resetPhysicalSize);
      addTearDown(t.view.resetDevicePixelRatio);
      TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
          .setMockMethodCallHandler(
            ch,
            (call) async => call.method == 'pick'
                ? [
                    {'id': 'test:1', 'name': 'Weixin.apk'},
                  ]
                : null,
          );
      await t.pumpWidget(const Finder());
      await t.pumpAndSettle();
      expect(find.text('深度检索'), findsOneWidget);
      await t.ensureVisible(find.text('Windows'));
      await t.pumpAndSettle();
      await t.tap(find.text('Windows'));
      await t.pumpAndSettle();
      await t.ensureVisible(find.text('Android'));
      await t.pumpAndSettle();
      await t.tap(find.text('Android'));
      await t.pumpAndSettle();
      await t.tap(find.byTooltip('检索设置'));
      await t.pumpAndSettle();
      await t.tap(find.text('联网搜索'));
      await t.pumpAndSettle();
      await t.ensureVisible(find.text('应用设置'));
      await t.tap(find.text('应用设置'));
      await t.pumpAndSettle();
      await t.tap(find.text('本机'));
      await t.pumpAndSettle();
      await t.tap(find.text('选择文件夹'));
      await t.pumpAndSettle();
      expect(find.text('Weixin.apk'), findsOneWidget);
      await t.tap(find.text('搜索').last);
      await t.pumpAndSettle();
      await t.enterText(find.byType(TextField).first, '微信');
      await t.testTextInput.receiveAction(TextInputAction.search);
      await t.pumpAndSettle();
      expect(find.text('Weixin.apk'), findsOneWidget);
      await t.tap(find.text('Weixin.apk'));
      await t.pumpAndSettle();
      expect(find.text('保存到其他位置或分享'), findsOneWidget);
      await t.tapAt(const Offset(8, 35));
      await t.pumpAndSettle();
      await t.tap(find.text('下载'));
      await t.pumpAndSettle();
      expect(find.text('还没有下载任务'), findsOneWidget);
      expect(t.takeException(), isNull);
    });
  }
}
