using System;

namespace PackFinder {
internal static class DirectTests {
    static void Check(bool ok, string label) {
        if (!ok) throw new Exception("DirectTests failed: " + label);
        Console.WriteLine("PASS " + label);
    }

    internal static void Run() {
        // DirectLink.LooksLike: URLs (including http/ftp) -> true
        string[] urlInputs = new string[] {
            "https://example.org/app.exe",
            "HTTPS://EXAMPLE.ORG/releases/app.msi",
            "http://example.org/app.exe",
            "HTTP://example.org/file",
            "ftp://example.org/pub/app.zip",
            "FTP://files.example.org/setup.exe"
        };
        foreach (string s in urlInputs) {
            Check(DirectLink.LooksLike(s), "LooksLike true: " + s);
        }

        // DirectLink.LooksLike: plain names, blanks, and local paths -> false
        string[] nonUrlInputs = new string[] {
            null,
            "",
            "   ",
            "微信",
            "7-Zip",
            "Node.js",
            "VS Code",
            "setup.exe",
            "Git.Git 2.47",
            @"C:\Downloads\setup.exe",
            @"D:/Downloads/app.msi",
            @"\\fileserver\share\installer.exe",
            @".\setup.exe"
        };
        foreach (string s in nonUrlInputs) {
            Check(!DirectLink.LooksLike(s), "LooksLike false: " + (s ?? "<null>"));
        }

        // DirectLink.Parse: valid public HTTPS domain URLs -> non-null Uri
        Uri parsed = DirectLink.Parse("https://nodejs.org/dist/v22.12.0/node-v22.12.0-x64.msi");
        Check(parsed != null && parsed.Scheme == Uri.UriSchemeHttps && parsed.Host == "nodejs.org", "Parse standard HTTPS installer");

        Uri upper = DirectLink.Parse("HTTPS://Downloads.Example.ORG/AppSetup.exe");
        Check(upper != null && upper.Scheme == Uri.UriSchemeHttps && upper.Host.Equals("downloads.example.org", StringComparison.OrdinalIgnoreCase), "Parse uppercase HTTPS scheme and host");

        Uri withQuery = DirectLink.Parse("https://downloads.example.org/get?id=123&arch=x64");
        Check(withQuery != null && withQuery.Query == "?id=123&arch=x64", "Parse HTTPS URL with query string");

        Uri noExt = DirectLink.Parse("https://github.com/org/repo/releases/latest/download/installer");
        Check(noExt != null && noExt.AbsolutePath == "/org/repo/releases/latest/download/installer", "Parse HTTPS URL without file extension");

        Uri defaultPort = DirectLink.Parse("https://example.org:443/app.exe");
        Check(defaultPort != null && defaultPort.IsDefaultPort, "Parse HTTPS URL with default port 443");

        Check(DownloadView.Remaining(800,10)=="约剩 1 分 20 秒"&&DownloadView.Remaining(1,0)=="","ETA and stalled download");
        var official=new Uri("https://nodejs.org/dist/v22.12.0/node-v22.12.0-x64.msi");
        Check(DirectLink.OfficialFile(official)&&!DirectLink.OfficialFile(new Uri(official+"?secret=1"))&&!DirectLink.OfficialFile(new Uri(official.AbsoluteUri.Replace("org/","org.example.com/"))),"strict automatic path");
        // DirectLink.Parse: rejected inputs -> null
        string[] rejected = new string[] {
            null,
            "",
            "   ",
            "微信",
            "setup.exe",
            @"C:\Downloads\setup.exe",
            "/downloads/app.exe",
            // Non-HTTPS schemes
            "http://example.org/app.exe",
            "ftp://example.org/app.exe",
            "javascript:alert(1)",
            "file:///C:/Downloads/app.exe",
            // User info
            "https://user@example.org/app.exe",
            "https://user:pass@example.org/app.exe",
            // IPv4 and IPv6 literals
            "https://127.0.0.1/app.exe",
            "https://8.8.8.8/app.exe",
            "https://192.168.1.10/app.exe",
            "https://[::1]/app.exe",
            "https://[2001:db8::1]/app.exe",
            // Single-label and .local hosts
            "https://localhost/app.exe",
            "https://intranet/app.exe",
            "https://nas.local/app.exe",
            "https://SERVER.LOCAL/app.exe",
            // Non-standard ports
            "https://example.org:8443/app.exe",
            "https://example.org:8080/app.exe",
            // Backslashes
            @"https://example.org\app.exe",
            @"https://example.org/dir\app.exe",
            // Control characters
            "https://example.org/app.exe\r\n",
            "https://example.org/app\t.exe",
            "https://example.org/app\0.exe"
        };
        foreach (string s in rejected) {
            string label = (s ?? "<null>").Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t").Replace("\0", "\\0");
            Check(DirectLink.Parse(s) == null, "Parse rejected: " + label);
        }
    }
}
}
