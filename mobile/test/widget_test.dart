import 'package:flutter_test/flutter_test.dart' hide Finder;
import 'package:flutter/material.dart';
import 'package:packfinder/main.dart';
import 'package:packfinder/catalog.dart';
import 'package:packfinder/file_probe.dart';

void main() {
  test('local aliases, folders and filenames stay separate', () {
    const apk = Hit(
      'base1.apk',
      '授权目录',
      'Android',
      'file1',
      detail: 'com.tencent.mm · 8.0\n下载/Android/backup',
      local: true,
    );
    const installer = Hit(
      'setup.exe',
      '授权目录',
      'Windows',
      'file2',
      detail: '软件/WeChat/安装包/4.0/x64',
      local: true,
    );
    const other = Hit(
      'setup.exe',
      '授权目录',
      'Windows',
      'file3',
      detail: '软件/Other/4.0/x64',
      local: true,
    );
    const tencent = Hit(
      'Tencentsetup.exe',
      '授权目录',
      'Windows',
      'file4',
      detail: '下载',
      local: true,
    );
    expect(Query('微信').localMatch(apk), isTrue);
    expect(Query('Base1.APK').localMatch(apk), isTrue);
    expect(Query('微信').localMatch(installer), isTrue);
    expect(Query('微信').localMatch(other), isFalse);
    expect(
      Query('微信').localMatch(
        const Hit(
          'setup.exe',
          '授权目录',
          'Windows',
          'shared',
          detail: 'xwechat_files/account/msg/file/2026',
        ),
      ),
      isFalse,
    );
    expect(Query('腾讯').localMatch(tencent), isTrue);
    expect(Query('微信').localMatch(tencent), isFalse);
    expect(
      Query('腾讯').localMatch(
        const Hit('install.exe', '授权目录', 'Windows', 'z', detail: '下载/腾讯/4/win'),
      ),
      isTrue,
    );
    expect(Query('寻包').matches('cn.packfinder.packfinder'), isTrue);
  });
  test('non-seekable and damaged files do not break search', () async {
    for (final file in ['install.exe', 'base1.apk']) {
      expect(
        await probePackage(
          file,
          'content://not-seekable',
          length: 200,
          provider: (at, n) async => throw StateError('denied'),
        ),
        isEmpty,
      );
    }
  });
  testWidgets('cross-platform local results show a route to same-name files', (
    t,
  ) async {
    TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
        .setMockMethodCallHandler(
          ch,
          (call) async => call.method == 'pick'
              ? [
                  {
                    'name': 'setup.exe',
                    'id': 'content://first',
                    'folder': '微信/4.0/x64',
                  },
                  {
                    'name': 'setup.exe',
                    'id': 'content://other',
                    'folder': '不相关/其他',
                  },
                  {
                    'name': 'install.exe',
                    'id': 'content://second',
                    'folder': 'Weixin/安装包/4.0/x86',
                  },
                ]
              : null,
        );
    await t.pumpWidget(const Finder());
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
    await t.tap(find.text('搜索').last);
    await t.pumpAndSettle();
    await t.enterText(find.byType(TextField).first, '微信');
    await t.testTextInput.receiveAction(TextInputAction.search);
    await t.pumpAndSettle();
    final more = find.textContaining('2 条其他平台的本机结果');
    await t.ensureVisible(more);
    await t.tap(more);
    await t.pumpAndSettle();
    expect(find.text('setup.exe'), findsOneWidget);
    expect(find.text('install.exe'), findsOneWidget);
    expect(find.text('不相关/其他'), findsNothing);
    expect(t.takeException(), isNull);
  });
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
      expect(find.text('识别安装包'), findsOneWidget);
      expect(find.text('深度检索'), findsNothing);
      expect(find.text('Windows'), findsNothing);
      await t.tap(find.byTooltip('检索设置'));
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
