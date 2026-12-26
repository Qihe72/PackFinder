# 寻包 · PackFinder

> 本项目不可商用。

输入软件名，查找本地安装包、已安装应用和在线下载来源。支持用中英文别名搜索，下载前可以核对发布者、版本和文件来源。

| 平台 | 版本 | 下载与使用 |
| --- | --- | --- |
| Windows 10 / 11 | 1.1 | [下载便携版 EXE](https://github.com/Qihe72/PackFinder/releases/download/mobile-v1.0.0/PackFinder-Windows-1.1.exe) · [使用说明](#windows-便携版) |
| Android 7.0 及以上 | 1.0.0 试用版 | [下载通用 APK](https://github.com/Qihe72/PackFinder/releases/download/mobile-v1.0.0/PackFinder-Android-1.0.0.apk) · [手机版说明](mobile/README.md) |
| iPhone | 1.0.0 需自签 | [下载未签名 IPA](https://github.com/Qihe72/PackFinder/releases/download/mobile-v1.0.0/PackFinder-iOS-1.0.0-unsigned.ipa) · [个人签名步骤](mobile/README.md#iphone-构建与自签) |

[全部发行文件及源码](https://github.com/Qihe72/PackFinder/releases/tag/mobile-v1.0.0) · [SHA-256 校验值](https://github.com/Qihe72/PackFinder/releases/download/mobile-v1.0.0/SHA256SUMS.txt) · [iOS 构建记录](https://github.com/Qihe72/PackFinder/actions/runs/51890847070)

## 手机版

默认查询当前设备平台，也能切换到 Android、iOS 或 Windows。可以试试搜索「Termux」「微信」或「CC Switch」。开启深度检索可追加历史版本、互联网存档、论坛及公开分享线索。部分来源可能限流或只提供网页入口。

默认检索无需注册或付费 API。可自行配置兼容接口来扩展别名。下载支持暂停、重试和断点续传，实际能力取决于来源。请核对第三方文件的发布者与校验值。Android 包使用测试签名，iPhone 需自行签名。

Flutter 工程位于 [mobile](mobile/)，包括移动端源码、测试和构建说明。Windows 源码仍在仓库根目录。

## Windows 便携版

双击「寻包.exe」，输入软件名，按 Enter。无需安装本工具，无需管理员权限。软件包安装时 Windows 可能单独请求权限。

## 怎么用

- 用“微信”“Chrome”“7-Zip”“VS Code”等名称搜索，也可以输入完整 WinGet ID。常用的中英文名会自动对应。没有收录的别名按原文查，找不到时可换软件英文名。
- 选 **本地文件** 看路径、大小和能读取的版本，点击“在文件夹中显示”定位文件。文件名和版本信息只能帮助判断用途。普通 EXE、压缩包可能以“待核对”出现。应用不会自动运行搜索到的安装包。
- 选 **已安装** 后，点击“打开安装目录并选中主程序”，资源管理器会选中对应的 EXE。也可以复制主程序路径。寻包会核对应用登记的图标路径、同名快捷方式和安装目录下的同名程序。如果只查到目录，会显示“打开登记目录”。无法确认有效路径时会明确提示。能匹配到同一个 WinGet ID 时，显示在线版本和更新状态。卸载会打开 Windows 设置，不自动删除软件。
- 搜索“寻包”或“PackFinder”，在默认搜索范围或全盘搜索的本地结果中，可直接定位当前运行的寻包便携程序。
- 选 **在线** 查看 WinGet 软件包详情。先核对名称、包 ID、发布者、下载域名和版本。“相关包”可能只是匹配到标签。微信 4.x 对应 Tencent.WeChat.Universal，3.x 对应 Tencent.WeChat。复制直链、访问主页取决于清单提供的信息。右下角“搜索官网”会把查询词交给 Bing，搜索结果需自行辨别。
- **只下载安装包** 在寻包中显示下载进度、速度和重试次数。完成后点“定位安装包”。它只保存主安装文件，部分应用提供的仍是联网安装器。**安装或更新** 需另行确认，由 WinGet 在独立窗口中执行。
- Ctrl + K 聚焦搜索框，Esc 停止查询或清空输入。停止搜索不会中断单独启动的下载或安装任务。

## 暂停、恢复与重试

1. 选中在线结果，核对名称、版本及下载域名。点击“只下载安装包”，选择一个保存位置。寻包会在里面创建以软件包 ID 和版本命名的子目录。下载时可以继续搜索其他软件。
2. 点击“暂停”，随后点“继续下载”。即使已退出寻包，下次找到同一版本并选择**原来选的上级保存位置**，也能复用相同校验值对应的分段。例如原来选择了桌面，下次仍选桌面，无需进入自动生成的子目录。
3. 支持续传的服务器最多同时下载四个分段。若某段连接超时、速度持续过低或提前中断，寻包会尝试重新连接，每段最多重试四次。服务器不支持分段时会显示“单连接下载”，中断后须从头开始。网络异常时可点击“重试”或“改用 WinGet”。
4. 下载过程中保留以 .pf- 开头的分段目录。合并时建议留出约两倍文件大小的空间。完成并通过 WinGet 清单的 SHA256 校验后才会生成安装文件，并清理本次分段。若不再继续，请关闭任务后再清理相应的分段目录。已有同名文件且校验不符时，寻包不会覆盖它。

内置下载仅适用于 WinGet 详情中能确认允许离线分发、具有 HTTPS 安装包地址、支持的文件后缀及有效 SHA256 的软件包。需要依赖项或清单时选“WinGet 下载”。仅有“用 WinGet 下载”按钮时，会继续使用原有终端流程，终端任务不支持寻包的暂停按钮。旧版 WinGet 留下的半成品不能接入新版续传。

## 范围与限制

默认查 Windows 下载目录、桌面和各固定盘上的常见下载或软件目录。下载位置为盘符根目录时，默认仅查根目录和下一级，常见目录另行查找。可切换固定磁盘全盘搜索或指定一个目录。常用和全盘模式会尝试连接已运行的 Everything，未启动时使用文件遍历。全盘搜索跳过系统、缓存、部分开发目录、重解析点和无权访问的位置。最多展示 200 个本地候选与 60 条 WinGet 搜索结果。仅按名称和部分上级文件夹名称匹配，改名为无关名称的包可能漏掉。

本地检索使用 Windows 文件信息和注册表。在线功能依赖已安装的 WinGet 及其 winget 源，可能查询或刷新源。取消“查询 WinGet”后只查本机。软件主页与安装包链接来自包清单或系统记录，不能保证每个来源都属于厂商。不同语言或版本的 WinGet 可能影响字段解析，主要适配中文和英文。程序不写入启动项，不安装后台服务。

## 源码

Windows 10/11，.NET Framework 4.8，使用系统自带的 C# 编译器。源码目录中用 PowerShell 运行 `./build.ps1` 生成独立 EXE。若需运行开发测试，可执行 `./build.ps1 -Check` 后运行 `./Check.exe`，附加 `real` 参数会查询真实 WinGet 和已装列表，并在该目录生成界面截图。运行 `./Check.exe transfer` 可离线验证分段、暂停恢复、重试和损坏拦截。`./Check.exe transfer live` 还会在测试目录下载 CC Switch 4.0.59 并校验。开发测试不安装软件。

参考文档：[WinGet 搜索](https://learn.microsoft.com/zh-cn/windows/package-manager/winget/search)、[WinGet 下载](https://learn.microsoft.com/zh-cn/windows/package-manager/winget/download)、[Everything IPC](https://www.voidtools.com/support/everything/sdk/ipc_c_example/)。
