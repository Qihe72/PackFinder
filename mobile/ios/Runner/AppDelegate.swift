import Flutter
import UIKit
import UniformTypeIdentifiers

@main
@objc class AppDelegate: FlutterAppDelegate, FlutterImplicitEngineDelegate, UIDocumentPickerDelegate {
  private var pending: FlutterResult?
  private var access: URL?
  private var selectedFile: URL?
  private var selectingFile = false
  private var allowed = [String: URL]()
  private var channel: FlutterMethodChannel?
  private let folder = FileManager.default.urls(for: .documentDirectory, in: .userDomainMask)[0].appendingPathComponent("Packages", isDirectory: true)
  private var presenter: UIViewController? {
    let scenes = UIApplication.shared.connectedScenes.compactMap { $0 as? UIWindowScene }
    var vc = scenes.flatMap { $0.windows }.first(where: { $0.isKeyWindow })?.rootViewController
    while let next = vc?.presentedViewController { vc = next }
    return vc
  }
  override func application(_ application: UIApplication, didFinishLaunchingWithOptions launchOptions: [UIApplication.LaunchOptionsKey: Any]?) -> Bool {
    return super.application(application, didFinishLaunchingWithOptions: launchOptions)
  }
  func didInitializeImplicitFlutterEngine(_ bridge: FlutterImplicitEngineBridge) {
    GeneratedPluginRegistrant.register(with: bridge.pluginRegistry)
    let link = FlutterMethodChannel(name: "packfinder/device", binaryMessenger: bridge.applicationRegistrar.messenger())
    channel = link
    link.setMethodCallHandler { [weak self] call, result in
      guard let self = self else { return }
      let arg = call.arguments as? String ?? ""
      let error = FlutterError(code: "unavailable", message: "无法访问文件或打开链接", details: nil)
      switch call.method {
      case "root":
        do { try FileManager.default.createDirectory(at: self.folder, withIntermediateDirectories: true); result(self.folder.path) }
        catch { result(FlutterError(code:"storage", message:"无法创建保存目录",details:nil)) }
      case "web":
        guard let url = URL(string: arg), url.scheme == "https" else { result(error); return }
        UIApplication.shared.open(url) { ok in if ok {result(nil)} else {result(error)} }
      case "pick", "pickFile":
        guard let host = self.presenter, self.pending == nil else { result(error); return }
        self.selectingFile = call.method == "pickFile"
        let picker: UIDocumentPickerViewController
        if #available(iOS 14.0, *) { picker = UIDocumentPickerViewController(forOpeningContentTypes: self.selectingFile ? [.data] : [.folder]) }
        else { picker = UIDocumentPickerViewController(documentTypes: self.selectingFile ? ["public.data"] : ["public.folder"], in: .open) }
        self.pending = result; picker.delegate = self; host.present(picker, animated: true)
      case "share":
        let u = self.selectedFile?.path == arg ? self.selectedFile! : (self.allowed[arg] ?? URL(fileURLWithPath: arg))
        guard let host = self.presenter, self.selectedFile?.path == arg || self.allowed[arg] != nil || u.deletingLastPathComponent().standardizedFileURL.path == self.folder.standardizedFileURL.path else {result(error);return}
        let panel = UIActivityViewController(activityItems: [u], applicationActivities: nil)
        panel.popoverPresentationController?.sourceView = host.view
        panel.popoverPresentationController?.sourceRect = CGRect(x:host.view.bounds.midX,y:host.view.bounds.midY,width:1,height:1)
        host.present(panel, animated:true);result(nil)
      default:result(FlutterMethodNotImplemented)
      }
    }
  }
  func documentPickerWasCancelled(_ controller: UIDocumentPickerViewController) { pending?(nil); pending = nil }
  func documentPicker(_ controller: UIDocumentPickerViewController, didPickDocumentsAt urls: [URL]) {
    guard let dir = urls.first, dir.startAccessingSecurityScopedResource() else {
      pending?(FlutterError(code:"permission", message:"没有读取所选项目的权限", details:nil));pending=nil;return
    }
    if selectingFile {
      selectedFile?.stopAccessingSecurityScopedResource()
      selectedFile = dir
      let size = (try? dir.resourceValues(forKeys: [.fileSizeKey]).fileSize) ?? 0
      pending?(["name": dir.lastPathComponent, "id": dir.path, "size": String(size)])
      pending = nil
      return
    }
    access?.stopAccessingSecurityScopedResource(); access=dir
    DispatchQueue.global(qos:.userInitiated).async {
      var items = [String:URL]()
      let ext:Set<String> = ["ipa","apk","apks","apkm","xapk","exe","msi","msix","msixbundle","zip"]
      if let iterator = FileManager.default.enumerator(at:dir,includingPropertiesForKeys:[.isRegularFileKey],options:[.skipsHiddenFiles,.skipsPackageDescendants]){
        for case let u as URL in iterator where ext.contains(u.pathExtension.lowercased()){
          if (try? u.resourceValues(forKeys:[.isRegularFileKey]).isRegularFile) == true { items[u.path]=u }
          if items.count >= 500 {break}
        }
      }
      let found = items
      DispatchQueue.main.async {
        self.allowed=found
        let start = max(0,dir.pathComponents.count-1)
        self.pending?(found.values.map { file -> [String:String] in
          let parent = file.deletingLastPathComponent().pathComponents.dropFirst(start)
          return ["name":file.lastPathComponent,"id":file.path,"version":"","folder":parent.joined(separator:"/")]
        })
        self.pending=nil
      }
    }
  }
}
