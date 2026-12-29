# 寻包手机版 2.1.2

供个人试用，沿用寻包项目的非商用约定。Android 和 iOS 共用 Flutter 源码，独立于 Windows 便携版。

## 先找应用，再选版本

- 首页输入「Packet Tracer」或「思科模拟器」，点「官网 · www.netacad.com」可核对地址，点「打开官网」进入 Cisco Networking Academy 资源下载中心。Packet Tracer 是桌面软件，下载可能需要登录。
- 普通搜索优先显示内置目录收录的官网。网站标题里出现“官网”不会自动获得标识。没有独立官网时，项目主页、商店和其他入口按实际来源显示。只有商店时点「打开商店」。
- 有最新稳定版时，点版本号或来源查看安装包信息。指定旧版时优先匹配版本号，官网仍可单独打开。
- 点「历史版本」或「版本记录」查看版本，再点版本号比较来源。搜「Windows 微信 3.9」会优先查找 3.9 系列。找不到时会提示，其他版本仍可手动查看。部分 WinGet 条目需要再读取安装包清单。
- 点「其他来源」查看同版的其他下载入口和第三方线索。点「其他匹配应用」切换到其他匹配项。点返回键回到首页，再点搜索框可看到本次运行的最近搜索。
- 选择「识别安装包」，授权单个文件即可查看可读信息。APK 和 EXE 支持读取包内信息，其他格式可按文件名、大小和 SHA256 核对。手机端不验证数字签名。
- 在底部「本机」查看已授权文件和系统允许列出的应用。完整文件名和明确要求查本机的搜索不会提交给在线来源。
- 若只找到第三方线索，页面会提示风险，不提供主下载按钮。点「第三方线索」核对域名和风险等级。版本号来自网页标题时可能不准确。来源类别仅提示风险，不能保证文件安全。旧版可能缺少安全更新。

## Android 快速试用

1. 把 PackFinder-Android-2.1.2.apk 传到 Android 7.0 或更新的手机，用系统文件管理器打开。仅在确认来源和文件完整性后，按系统提示允许本次安装。安装完成后可关闭该来源的安装权限。
2. 打开「寻包」，输入 **Termux**，查看 Android 结果。点右上角「检索设置」，切换到 **iOS** 搜「微信」，或切换到 **Windows** 搜「CC Switch」。平台选择控制检索范围，跨平台下载的文件可以转存给其他设备。
3. 点结果页右上角的筛选图标，选「可下载」并点「应用设置」，查看有文件地址的结果。点开条目先核对来源、文件名和版本。商店和部分网页会跳到外部应用，需要在对应页面继续操作。
4. 进入「下载」查看进度、暂停或继续。完成后用「另存为」选择手机上的位置，或通过系统分享。卸载前请先把需要保留的文件另存到应用外。

本次为 release 构建，使用 Android 测试签名。包名为 cn.packfinder.packfinder，支持 arm64-v8a、armeabi-v7a 和 x86_64。自行构建时签名可能不同，覆盖安装需要相同签名。源码包不包含签名私钥。

本次 APK 的 SHA-256 为
`3260DA06A6379B24C58B4CA5D6E276FE95A261CF7AC0EE18B5CF96BD0733920A`。Windows 可在文件所在目录用 PowerShell 运行 `Get-FileHash .\PackFinder-Android-2.1.2.apk` 核对。

## 找回文件名看不出应用的安装包

1. 打开「本机」→「选择文件夹」。例如文件在「微信 / 安装包 / 4.0 / x64 / setup.exe」中，请选「微信」或包含它的上级目录，避免只授权最里面的 x64 文件夹。
2. 输入应用名、包名、厂商名或完整文件名。文件名和目录会先显示，随后补充 APK 或 EXE 自带的信息。搜索页若只选了 Android，点「其他平台的本机结果」即可查看匹配的 Windows 文件。
3. `base1.apk` 可能通过清单里的包名或应用名称找回。`Tencentsetup.exe` 可搜「腾讯」，具体产品要看文件内的产品名称或目录。若是 `setup.exe` 和 `install.exe`，可以按多层上级目录查找，同名文件会分别列出。

识别在本机完成，无需把安装包交给第三方。损坏文件、部分资源格式、无法随机读取的云盘文件，可能只能按名称和目录找到。结果中的名称和厂商来自文件声明，不能作为来源证明。若显示已到 500 项上限，换选更小的文件夹。

## 搜索范围与隐私

- 默认搜索当前设备平台。内置部分中英文别名、官网和 Google Play 入口，联网查询包括 GitHub 发布页、F-Droid、App Store 和 WinGet 清单。WinGet 支持已收录的别名或明确的包 ID。App Store 可在「检索设置」切换商店地区。
- 开启「深度检索」会补充发布记录、GitHub 讨论、论坛博客和公开网盘线索。第三方网页可能只提供跳转入口。公开服务会限流，来源报错或返回空列表时可稍后再试、换用其他来源或打开网页。无法访问需要私人授权的分享，也不保证找到所有版本。
- 使用默认搜索无需注册寻包或配置付费 API。联网搜索会向相关站点发送查询词。本机应用和目录列表留在设备上。关闭联网搜索后可以单独查本机。
- 如需扩展别名，在「检索设置」里展开「AI 别名扩展」，填写可信的 OpenAI 兼容服务完整 HTTPS 地址（含 /v1/chat/completions）、API Key 和模型名，点「应用设置」。深度检索会把软件名发给该服务，可能按供应商规则计费。设置仅在当前运行期间保留，可随时「清空接口信息」。请勿填写 Apple 账号或验证码。

## 文件权限、下载与校验

- 「本机」→「选择文件夹」后，应用仅在获得授权的目录内查找安装文件，最多列出 500 个。Android 可从系统允许看到的已装应用中导出安装文件。多分包应用导出 ZIP，不能当作单个 APK 直接安装。导出不含账号和应用数据，请只备份有权保存的软件。
- iPhone 只可查看寻包自身和用户通过系统文件选择器授权的内容，无法枚举、提取所有已装应用。App Store 结果打开商店详情页。寻包不会代签或自动安装 IPA。
- 下载页显示实际百分比、速率和预计剩余时间。没有参考摘要时，只有强 ETag 可用才启用分段。旧分片身份无法核实时会从头下载。支持分段的下载源可用最多 3 路并发，出错时自动重试，保留分片供后续继续。服务器不支持分段时，恢复可能需要从头下载。大文件下载时请保持寻包在前台，后台可能被系统暂停。
- 发布方提供 SHA-256 时会校验并拦截不一致的文件。没有校验值时会标明。校验一致仅表明文件与给定摘要相符，仍需自行核实发布者和来源。第三方索引、网盘及历史文件尤其需要谨慎。下载完成不会自动执行。

## iPhone 构建与自签

本次发布 Android 2.1.2 和共享源码，iPhone 暂时保留 2.1.1。下载 [2.1.1 未签名 IPA](https://github.com/Qihe72/PackFinder/releases/download/v2.1.1/PackFinder-iOS-2.1.1-unsigned.ipa) 后，可直接从第 3 步开始。也可以通过第 1 或第 2 步自行构建。工程最低部署目标为 iOS 13，签名工具可能另有系统版本要求。

[查看 2.1.2 的 iOS 构建进度](https://github.com/Qihe72/PackFinder/actions/runs/52570990359)。应用标识为 cn.packfinder.packfinder，支持 arm64。下载后可对照 [SHA-256 清单](https://github.com/Qihe72/PackFinder/releases/download/v2.1.1/SHA256SUMS.txt) 检查原始文件。自行签名会改变文件摘要。

1. 有 Mac 时，安装 Xcode 和 Flutter 3.41.9，按 [Flutter 的 iOS 构建说明](https://docs.flutter.dev/deployment/ios) 配置环境。在手机工程目录（完整仓库中的 `mobile/`）执行 `flutter pub get` 和 `bash tool/build_ios.sh`。成功后文件位于 `build/ios/PackFinder-unsigned.ipa`。
2. 使用云端时，在有写入权限的仓库或自己的 Fork 中，保留仓库根目录的 [iOS 工作流](../.github/workflows/ios.yml) 和 mobile 目录。手动进入 **Actions → PackFinder unsigned iOS → Run workflow**。工作流会运行检查和测试，再用 macOS 构建。成功后在本次运行的 Artifacts 下载 **PackFinder-iOS-unsigned** 并解压。构建产物保留 7 天。请先确认账号的 Actions 额度和费用。[手动运行说明](https://docs.github.com/en/actions/how-tos/manage-workflow-runs/manually-run-a-workflow)
3. 未签名 IPA 需要自己签名后才能安装。可按 [AltStore Classic 的 Windows 指引](https://faq.altstore.io/altstore-classic/how-to-install-altstore-windows) 设置 AltServer，把 IPA 保存到 iPhone「文件」，在 AltStore 的 My Apps 中用加号选择它。免费个人签名通常需要每 7 天刷新一次，具体见 [AltStore 使用说明](https://faq.altstore.io/altstore-classic/your-altstore)。请只在自己信任的签名环境中完成授权。寻包和上述构建工作流均无需 Apple 密码、验证码或证书。

## 从源码构建 Android

本次环境使用 Flutter 3.41.9、Dart 3.11.5、JDK 21、Android SDK 36、Build Tools 36.0.0、NDK 28.2.13676358 和 CMake 3.22.1。预先安装 SDK 组件并配置对应路径。在含有 pubspec.yaml 的目录中运行以下命令。克隆完整仓库后先执行 `cd mobile`。

```sh
flutter pub get --enforce-lockfile
flutter analyze --no-pub
flutter test --no-pub
PACKFINDER_LOCAL_PREVIEW=1 flutter build apk --release --build-name=2.1.2-preview
```

本地预览使用测试签名。PowerShell 下可先运行 `$env:PACKFINDER_LOCAL_PREVIEW='1'`，再单独执行上面的 `flutter build` 命令。生产构建应清除该变量，并通过环境提供 `PACKFINDER_KEYSTORE`、`PACKFINDER_STORE_PASSWORD`、`PACKFINDER_KEY_ALIAS` 与 `PACKFINDER_KEY_PASSWORD`。请勿提交密钥或口令。

成品位于 `build/app/outputs/flutter-apk/app-release.apk`。正式分发前应换成自己保管的发布签名。自动化用例覆盖官网优先、iOS 浏览器跳转地址、仿冒域名、单一推荐、历史版本排序、风险提示、商店入口、IPA 签名提示、本机跨平台筛选、多层目录、异常文件、别名、链接、两个屏幕宽度下的界面操作、不支持分段的下载和错误摘要拦截。可另行执行 `dart run tool/live.dart` 和 `dart run tool/transfer_live.dart` 探测公开来源及真实下载，后者会下载一份 Aegis 测试文件到 build/net-test。实际返回依赖网络及站点状态。Android 和 iPhone 均未进行真机测试。
