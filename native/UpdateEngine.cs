using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

namespace RedPcStroge
{
    internal sealed class UpdateConfig
    {
        public const string DefaultSourceUrl = "REDA105/red-pc-stroge";
        public string sourceUrl = DefaultSourceUrl;
        public bool autoCheckOnStart = true;
        public bool autoInstallUpdates = false;
        public string channel = "stable";
        public string lastCheckedUtc = "";
    }

    internal static class UpdateEngine
    {
        public const string UninstallRegPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\RedPcStroge";

        private static readonly string AppDataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "RedPcStroge");
        private static readonly string ConfigFile = Path.Combine(AppDataDir, "update-config.json");
        private static readonly string UpdatesRoot = Path.Combine(AppDataDir, "Updates");

        private static readonly object UpdateLock = new object();
        private static volatile bool _isUpdating = false;
        private static Dictionary<string, object> _lastCheckResult = null;
        public static string JustUpdatedVersion = "";

        private static JavaScriptSerializer CreateJson()
        {
            return new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 64 };
        }

        public static void ConfigureTls()
        {
            try
            {
                // Enable TLS 1.2 (3072) and TLS 1.3 (12288) on .NET Framework 4.x
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | (SecurityProtocolType)12288;
            }
            catch
            {
                try { ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; } catch { }
            }
        }

        public static UpdateConfig LoadConfig()
        {
            var cfg = new UpdateConfig();
            try
            {
                // 1) Bundled default next to executable (if distributor pre-configured an update server/repo)
                string exeDir = Path.GetDirectoryName(Application.ExecutablePath) ?? "";
                string bundledCfg = Path.Combine(exeDir, "update-config.json");
                if (File.Exists(bundledCfg))
                {
                    ApplyConfigJson(cfg, File.ReadAllText(bundledCfg, Encoding.UTF8));
                }

                // 2) User-saved override in LocalAppData
                if (File.Exists(ConfigFile))
                {
                    ApplyConfigJson(cfg, File.ReadAllText(ConfigFile, Encoding.UTF8));
                }
            }
            catch { }
            return cfg;
        }

        private static void ApplyConfigJson(UpdateConfig cfg, string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return;
            var d = CreateJson().Deserialize<Dictionary<string, object>>(json);
            if (d == null) return;
            if (d.ContainsKey("sourceUrl") && d["sourceUrl"] != null)
            {
                string su = Convert.ToString(d["sourceUrl"]).Trim();
                if (!string.IsNullOrEmpty(su)) cfg.sourceUrl = su;
            }
            if (d.ContainsKey("autoCheckOnStart") && d["autoCheckOnStart"] != null) cfg.autoCheckOnStart = Convert.ToBoolean(d["autoCheckOnStart"]);
            if (d.ContainsKey("autoInstallUpdates") && d["autoInstallUpdates"] != null) cfg.autoInstallUpdates = Convert.ToBoolean(d["autoInstallUpdates"]);
            if (d.ContainsKey("channel") && d["channel"] != null) cfg.channel = Convert.ToString(d["channel"]).Trim();
            if (d.ContainsKey("lastCheckedUtc") && d["lastCheckedUtc"] != null) cfg.lastCheckedUtc = Convert.ToString(d["lastCheckedUtc"]).Trim();
        }

        public static void SaveConfig(UpdateConfig cfg)
        {
            Directory.CreateDirectory(AppDataDir);
            string src = (cfg.sourceUrl ?? "").Trim();
            if (string.IsNullOrEmpty(src)) src = UpdateConfig.DefaultSourceUrl;
            string json = CreateJson().Serialize(new
            {
                sourceUrl = src,
                autoCheckOnStart = cfg.autoCheckOnStart,
                autoInstallUpdates = cfg.autoInstallUpdates,
                channel = string.IsNullOrWhiteSpace(cfg.channel) ? "stable" : cfg.channel.Trim(),
                lastCheckedUtc = cfg.lastCheckedUtc ?? ""
            });
            File.WriteAllText(ConfigFile, json, Encoding.UTF8);
        }

        public static object GetConfigPayload()
        {
            var cfg = LoadConfig();
            return new
            {
                ok = true,
                currentVersion = Program.AppVersion,
                sourceUrl = string.IsNullOrWhiteSpace(cfg.sourceUrl) ? UpdateConfig.DefaultSourceUrl : cfg.sourceUrl,
                autoCheckOnStart = cfg.autoCheckOnStart,
                autoInstallUpdates = cfg.autoInstallUpdates,
                channel = cfg.channel,
                lastCheckedUtc = cfg.lastCheckedUtc,
                isUpdating = _isUpdating,
                justUpdatedVersion = JustUpdatedVersion,
                lastCheck = _lastCheckResult
            };
        }

        public static object SaveConfigFromBody(Dictionary<string, object> body)
        {
            var cfg = LoadConfig();
            if (body.ContainsKey("sourceUrl"))
            {
                string su = Convert.ToString(body["sourceUrl"] ?? "").Trim();
                cfg.sourceUrl = string.IsNullOrEmpty(su) ? UpdateConfig.DefaultSourceUrl : su;
            }
            if (body.ContainsKey("autoCheckOnStart")) cfg.autoCheckOnStart = Convert.ToBoolean(body["autoCheckOnStart"]);
            if (body.ContainsKey("autoInstallUpdates")) cfg.autoInstallUpdates = Convert.ToBoolean(body["autoInstallUpdates"]);
            if (body.ContainsKey("channel")) cfg.channel = Convert.ToString(body["channel"] ?? "stable").Trim();
            SaveConfig(cfg);
            return GetConfigPayload();
        }

        public static int CompareVersions(string a, string b)
        {
            int[] pa = ParseVersion(a);
            int[] pb = ParseVersion(b);
            int len = Math.Max(pa.Length, pb.Length);
            for (int i = 0; i < len; i++)
            {
                int va = i < pa.Length ? pa[i] : 0;
                int vb = i < pb.Length ? pb[i] : 0;
                if (va != vb) return va.CompareTo(vb);
            }
            return 0;
        }

        private static int[] ParseVersion(string v)
        {
            if (string.IsNullOrWhiteSpace(v)) return new[] { 0, 0, 0 };
            v = v.Trim().TrimStart('v', 'V');
            int dash = v.IndexOf('-');
            if (dash > 0) v = v.Substring(0, dash);
            string[] parts = v.Split('.');
            var list = new List<int>();
            foreach (string p in parts)
            {
                int n;
                if (int.TryParse(Regex.Replace(p, @"[^\d]", ""), out n)) list.Add(n);
                else list.Add(0);
            }
            while (list.Count < 3) list.Add(0);
            return list.ToArray();
        }

        private static string NormalizeSourceUrl(string raw, out bool isGitHubApi)
        {
            isGitHubApi = false;
            string s = (raw ?? "").Trim().Trim('"');
            if (string.IsNullOrEmpty(s)) return "";

            // Local file or UNC path
            if (Path.IsPathRooted(s) || s.StartsWith(@"\\"))
            {
                if (Directory.Exists(s))
                {
                    string candidate = Path.Combine(s, "update.json");
                    if (File.Exists(candidate)) return candidate;
                }
                return s;
            }

            // Shorthand GitHub owner/repo (e.g. "reda/red-pc-stroge")
            if (!s.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !s.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                if (Regex.IsMatch(s, @"^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$"))
                {
                    isGitHubApi = true;
                    return "https://api.github.com/repos/" + s + "/releases/latest";
                }
                s = "https://" + s;
            }

            // Full GitHub repo URL -> Releases API
            Match ghMatch = Regex.Match(s, @"^https?://(?:www\.)?github\.com/([A-Za-z0-9_.-]+)/([A-Za-z0-9_.-]+?)(?:\.git|/.*)?$", RegexOptions.IgnoreCase);
            if (ghMatch.Success && s.IndexOf("/raw/", StringComparison.OrdinalIgnoreCase) < 0 && !s.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            {
                isGitHubApi = true;
                return "https://api.github.com/repos/" + ghMatch.Groups[1].Value + "/" + ghMatch.Groups[2].Value + "/releases/latest";
            }

            if (s.IndexOf("api.github.com/repos/", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                isGitHubApi = true;
            }

            return s;
        }

        private static string FetchText(string source)
        {
            if (Path.IsPathRooted(source) || source.StartsWith(@"\\"))
            {
                if (!File.Exists(source))
                    throw new FileNotFoundException("Güncelleme bildirim dosyası bulunamadı: " + source);
                return File.ReadAllText(source, Encoding.UTF8);
            }

            ConfigureTls();
            var req = (HttpWebRequest)WebRequest.Create(source);
            req.Method = "GET";
            req.Timeout = 15000;
            req.ReadWriteTimeout = 15000;
            req.UserAgent = "RED-Pc-Stroge/" + Program.AppVersion;
            req.Accept = "application/vnd.github+json, application/json;q=0.9, */*;q=0.8";
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;

            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var rs = resp.GetResponseStream())
            using (var sr = new StreamReader(rs, Encoding.UTF8))
            {
                return sr.ReadToEnd();
            }
        }

        public static Dictionary<string, object> CheckForUpdates(string overrideSourceUrl = null)
        {
            var cfg = LoadConfig();
            string rawSource = !string.IsNullOrWhiteSpace(overrideSourceUrl) ? overrideSourceUrl.Trim() : cfg.sourceUrl;

            if (string.IsNullOrWhiteSpace(rawSource))
            {
                return new Dictionary<string, object>
                {
                    { "ok", true },
                    { "configured", false },
                    { "hasUpdate", false },
                    { "currentVersion", Program.AppVersion },
                    { "message", "Henüz çevrimiçi güncelleme kaynağı tanımlanmadı. GitHub repo adresi, update.json URL'si veya ortak klasör yolu girebilir ya da doğrudan .zip/.exe paketinden güncelleyebilirsiniz." }
                };
            }

            bool isGitHub;
            string resolvedSource = NormalizeSourceUrl(rawSource, out isGitHub);
            string json = FetchText(resolvedSource);
            var data = CreateJson().Deserialize<Dictionary<string, object>>(json);
            if (data == null) throw new InvalidOperationException("Güncelleme yanıtı geçerli bir JSON değil.");

            string latestVersion = "";
            string notes = "";
            string releaseDate = "";
            string downloadUrl = "";
            string assetName = "";
            string sha256 = "";
            string htmlUrl = "";
            long fileSize = 0;

            if (isGitHub || data.ContainsKey("tag_name"))
            {
                latestVersion = Convert.ToString(data.ContainsKey("tag_name") ? data["tag_name"] : "").Trim().TrimStart('v', 'V');
                notes = Convert.ToString(data.ContainsKey("body") ? data["body"] : "").Trim();
                releaseDate = Convert.ToString(data.ContainsKey("published_at") ? data["published_at"] : "").Trim();
                htmlUrl = Convert.ToString(data.ContainsKey("html_url") ? data["html_url"] : "").Trim();

                // Pick best asset: update.zip > setup.exe > RED Pc Stroge.exe > any .zip/.exe
                var assets = data.ContainsKey("assets") ? data["assets"] as System.Collections.IEnumerable : null;
                var assetList = new List<Dictionary<string, object>>();
                if (assets != null)
                {
                    foreach (var a in assets)
                    {
                        var dict = a as Dictionary<string, object>;
                        if (dict != null) assetList.Add(dict);
                    }
                }

                Dictionary<string, object> chosen =
                    assetList.FirstOrDefault(a => GetStr(a, "name").EndsWith("update.zip", StringComparison.OrdinalIgnoreCase)) ??
                    assetList.FirstOrDefault(a => GetStr(a, "name").EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && GetStr(a, "name").IndexOf("stroge", StringComparison.OrdinalIgnoreCase) >= 0) ??
                    assetList.FirstOrDefault(a => GetStr(a, "name").IndexOf("setup", StringComparison.OrdinalIgnoreCase) >= 0 && GetStr(a, "name").EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) ??
                    assetList.FirstOrDefault(a => GetStr(a, "name").EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) ??
                    assetList.FirstOrDefault(a => GetStr(a, "name").EndsWith(".zip", StringComparison.OrdinalIgnoreCase));

                if (chosen != null)
                {
                    assetName = GetStr(chosen, "name");
                    downloadUrl = GetStr(chosen, "browser_download_url");
                    if (chosen.ContainsKey("size") && chosen["size"] != null)
                        long.TryParse(Convert.ToString(chosen["size"]), out fileSize);
                }

                // Extract optional SHA256 from release notes if present
                Match shaMatch = Regex.Match(notes, @"sha256[:\s`]+([a-fA-F0-9]{64})", RegexOptions.IgnoreCase);
                if (shaMatch.Success) sha256 = shaMatch.Groups[1].Value.ToLowerInvariant();
            }
            else
            {
                latestVersion = GetStr(data, "version").TrimStart('v', 'V');
                notes = GetStr(data, "notes");
                if (string.IsNullOrEmpty(notes)) notes = GetStr(data, "changelog");
                releaseDate = GetStr(data, "releaseDate");
                downloadUrl = GetStr(data, "downloadUrl");
                if (string.IsNullOrEmpty(downloadUrl)) downloadUrl = GetStr(data, "url");
                sha256 = GetStr(data, "sha256").ToLowerInvariant();
                assetName = GetStr(data, "fileName");
                htmlUrl = GetStr(data, "releaseUrl");
                if (data.ContainsKey("fileSize") && data["fileSize"] != null)
                    long.TryParse(Convert.ToString(data["fileSize"]), out fileSize);

                // Resolve relative downloadUrl against update.json source
                if (!string.IsNullOrEmpty(downloadUrl) &&
                    !downloadUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                    !downloadUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase) &&
                    !Path.IsPathRooted(downloadUrl) && !downloadUrl.StartsWith(@"\\"))
                {
                    if (Path.IsPathRooted(resolvedSource) || resolvedSource.StartsWith(@"\\"))
                    {
                        string dir = Path.GetDirectoryName(resolvedSource) ?? "";
                        downloadUrl = Path.Combine(dir, downloadUrl);
                    }
                    else
                    {
                        Uri baseUri;
                        if (Uri.TryCreate(resolvedSource, UriKind.Absolute, out baseUri))
                            downloadUrl = new Uri(baseUri, downloadUrl).ToString();
                    }
                }
                if (string.IsNullOrEmpty(assetName) && !string.IsNullOrEmpty(downloadUrl))
                {
                    try { assetName = Path.GetFileName(downloadUrl.Split('?')[0]); } catch { }
                }
            }

            if (string.IsNullOrWhiteSpace(latestVersion))
                throw new InvalidOperationException("Güncelleme kaynağında sürüm bilgisi (version / tag_name) bulunamadı.");

            bool hasUpdate = CompareVersions(latestVersion, Program.AppVersion) > 0;

            cfg.lastCheckedUtc = DateTime.UtcNow.ToString("o");
            try { SaveConfig(cfg); } catch { }

            var result = new Dictionary<string, object>
            {
                { "ok", true },
                { "configured", true },
                { "hasUpdate", hasUpdate },
                { "currentVersion", Program.AppVersion },
                { "latestVersion", latestVersion },
                { "releaseDate", releaseDate },
                { "notes", notes },
                { "downloadUrl", downloadUrl },
                { "assetName", assetName },
                { "sha256", sha256 },
                { "fileSize", fileSize },
                { "htmlUrl", htmlUrl },
                { "checkedAtUtc", cfg.lastCheckedUtc },
                { "sourceResolved", resolvedSource }
            };

            _lastCheckResult = result;
            return result;
        }

        private static string GetStr(Dictionary<string, object> d, string key)
        {
            if (d == null || !d.ContainsKey(key) || d[key] == null) return "";
            return Convert.ToString(d[key]).Trim();
        }

        public static object PickLocalUpdatePackageSta()
        {
            string selected = "";
            bool cancelled = true;
            var t = new Thread(() =>
            {
                using (var form = new Form { TopMost = true, ShowInTaskbar = false, Opacity = 0, Width = 1, Height = 1 })
                {
                    form.Show();
                    using (var dlg = new OpenFileDialog())
                    {
                        dlg.Title = "RED Pc Stroge — Güncelleme Paketini Seçin (.zip veya .exe)";
                        dlg.Filter = "Güncelleme Paketleri (*.zip;*.exe)|*.zip;*.exe|ZIP Paketleri (*.zip)|*.zip|Uygulama / Setup (*.exe)|*.exe";
                        dlg.CheckFileExists = true;
                        if (dlg.ShowDialog(form) == DialogResult.OK && !string.IsNullOrEmpty(dlg.FileName))
                        {
                            selected = dlg.FileName;
                            cancelled = false;
                        }
                    }
                }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            t.Join();
            return new { ok = true, cancelled = cancelled, path = selected, fileName = string.IsNullOrEmpty(selected) ? "" : Path.GetFileName(selected) };
        }

        public static object StartInstallUpdate(string downloadUrl, string expectedSha256, string targetVersion, Action<string, object> broadcastSse, Action requestAppExit)
        {
            if (string.IsNullOrWhiteSpace(downloadUrl))
                return new { ok = false, error = "İndirme adresi veya paket yolu boş." };

            lock (UpdateLock)
            {
                if (_isUpdating)
                    return new { ok = false, error = "Zaten bir güncelleme işlemi devam ediyor." };
                _isUpdating = true;
            }

            Task.Run(() =>
            {
                try
                {
                    BroadcastProgress(broadcastSse, "downloading", 5, "Güncelleme paketi hazırlanıyor...");
                    Directory.CreateDirectory(UpdatesRoot);
                    string sessionDir = Path.Combine(UpdatesRoot, "stage_" + DateTime.UtcNow.ToString("yyyyMMdd_HHmmss"));
                    Directory.CreateDirectory(sessionDir);

                    string fileName = "update_package";
                    try { fileName = Path.GetFileName(downloadUrl.Split('?')[0]); } catch { }
                    if (string.IsNullOrWhiteSpace(fileName)) fileName = "update.zip";
                    string downloadedFile = Path.Combine(sessionDir, fileName);

                    if (Path.IsPathRooted(downloadUrl) || downloadUrl.StartsWith(@"\\"))
                    {
                        if (!File.Exists(downloadUrl))
                            throw new FileNotFoundException("Paket dosyası bulunamadı: " + downloadUrl);
                        BroadcastProgress(broadcastSse, "downloading", 35, "Yerel güncelleme paketi kopyalanıyor...");
                        File.Copy(downloadUrl, downloadedFile, true);
                        BroadcastProgress(broadcastSse, "downloading", 65, "Paket kopyalandı.");
                    }
                    else
                    {
                        DownloadFileWithProgress(downloadUrl, downloadedFile, (pct, msg) =>
                        {
                            int mapped = 5 + (int)(pct * 0.65);
                            BroadcastProgress(broadcastSse, "downloading", mapped, msg);
                        });
                    }

                    // Verify SHA-256 if provided
                    if (!string.IsNullOrWhiteSpace(expectedSha256))
                    {
                        BroadcastProgress(broadcastSse, "verifying", 74, "SHA-256 bütünlük doğrulaması yapılıyor...");
                        string actualSha = ComputeSha256(downloadedFile);
                        if (!string.Equals(actualSha, expectedSha256.Trim(), StringComparison.OrdinalIgnoreCase))
                        {
                            throw new InvalidOperationException("Güvenlik hatası: İndirilen paketin SHA-256 doğrulama kodu eşleşmedi!");
                        }
                    }

                    string ext = Path.GetExtension(downloadedFile).ToLowerInvariant();
                    string payloadDir = Path.Combine(sessionDir, "payload");
                    Directory.CreateDirectory(payloadDir);
                    string mode = "inplace";

                    if (ext == ".zip")
                    {
                        BroadcastProgress(broadcastSse, "extracting", 82, "Güncelleme arşivi açılıyor...");
                        ZipFile.ExtractToDirectory(downloadedFile, payloadDir);

                        // If zip wrapped everything inside a single subfolder, flatten it
                        string[] topDirs = Directory.GetDirectories(payloadDir);
                        string[] topFiles = Directory.GetFiles(payloadDir);
                        if (topFiles.Length == 0 && topDirs.Length == 1)
                        {
                            payloadDir = topDirs[0];
                        }

                        string mainExe = Path.Combine(payloadDir, "RED Pc Stroge.exe");
                        if (!File.Exists(mainExe))
                        {
                            string found = Directory.GetFiles(payloadDir, "*.exe", SearchOption.AllDirectories)
                                .FirstOrDefault(f => Path.GetFileName(f).IndexOf("Stroge", StringComparison.OrdinalIgnoreCase) >= 0);
                            if (found == null)
                                throw new InvalidOperationException("ZIP paketi içinde 'RED Pc Stroge.exe' bulunamadı.");
                            payloadDir = Path.GetDirectoryName(found);
                        }
                    }
                    else if (ext == ".exe")
                    {
                        BroadcastProgress(broadcastSse, "verifying", 82, "Çalıştırılabilir paket doğrulanıyor...");
                        if (!IsValidPeFile(downloadedFile))
                            throw new InvalidOperationException("Seçilen dosya geçerli bir Windows uygulaması (.exe) değil.");

                        if (Path.GetFileName(downloadedFile).IndexOf("setup", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            mode = "setup";
                            File.Copy(downloadedFile, Path.Combine(payloadDir, "setup.exe"), true);
                        }
                        else
                        {
                            mode = "inplace";
                            File.Copy(downloadedFile, Path.Combine(payloadDir, "RED Pc Stroge.exe"), true);
                        }
                    }
                    else
                    {
                        throw new InvalidOperationException("Desteklenmeyen paket formatı: " + ext + " (.zip veya .exe kullanın)");
                    }

                    BroadcastProgress(broadcastSse, "applying", 94, "Güncelleme uygulanıyor, uygulama yeniden başlatılacak...");

                    // Copy current exe to TEMP to act as an elevated atomic updater helper
                    string updaterDir = Path.Combine(Path.GetTempPath(), "RedPcStrogeUpdater");
                    Directory.CreateDirectory(updaterDir);
                    string updaterExe = Path.Combine(updaterDir, "RedPcStrogeUpdater.exe");
                    File.Copy(Application.ExecutablePath, updaterExe, true);

                    string targetDir = Path.GetDirectoryName(Application.ExecutablePath) ?? "";
                    int myPid = Process.GetCurrentProcess().Id;
                    string verArg = string.IsNullOrWhiteSpace(targetVersion) ? "yeni" : targetVersion.Trim();

                    var psi = new ProcessStartInfo(updaterExe)
                    {
                        Arguments = string.Format(
                            "--apply-update {0} \"{1}\" \"{2}\" \"{3}\" \"{4}\"",
                            myPid,
                            payloadDir.TrimEnd('\\'),
                            targetDir.TrimEnd('\\'),
                            verArg,
                            mode),
                        UseShellExecute = false,
                        CreateNoWindow = true
                    };
                    Process.Start(psi);

                    BroadcastProgress(broadcastSse, "restarting", 100, "Yeniden başlatılıyor...");
                    Thread.Sleep(550);
                    requestAppExit();
                }
                catch (Exception ex)
                {
                    _isUpdating = false;
                    BroadcastProgress(broadcastSse, "error", 0, "Güncelleme hatası: " + ex.Message);
                }
            });

            return new { ok = true, started = true };
        }

        private static void BroadcastProgress(Action<string, object> broadcastSse, string stage, int percent, string message)
        {
            if (broadcastSse == null) return;
            try
            {
                broadcastSse("update-progress", new
                {
                    stage = stage,
                    percent = percent,
                    message = message
                });
            }
            catch { }
        }

        private static void DownloadFileWithProgress(string url, string destPath, Action<int, string> onProgress)
        {
            ConfigureTls();
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "GET";
            req.Timeout = 30000;
            req.ReadWriteTimeout = 30000;
            req.UserAgent = "RED-Pc-Stroge/" + Program.AppVersion;

            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var rs = resp.GetResponseStream())
            using (var fs = File.Create(destPath))
            {
                long total = resp.ContentLength;
                byte[] buf = new byte[65536];
                long downloaded = 0;
                int lastPct = -1;
                int n;
                while ((n = rs.Read(buf, 0, buf.Length)) > 0)
                {
                    fs.Write(buf, 0, n);
                    downloaded += n;
                    int pct = total > 0 ? (int)Math.Min(100, downloaded * 100 / total) : 50;
                    if (pct != lastPct)
                    {
                        lastPct = pct;
                        string mb = (downloaded / (1024.0 * 1024.0)).ToString("0.0");
                        string totMb = total > 0 ? " / " + (total / (1024.0 * 1024.0)).ToString("0.0") + " MB" : " MB";
                        onProgress(pct, "İndiriliyor... " + mb + totMb);
                    }
                }
            }
        }

        private static string ComputeSha256(string filePath)
        {
            using (var sha = SHA256.Create())
            using (var fs = File.OpenRead(filePath))
            {
                byte[] hash = sha.ComputeHash(fs);
                var sb = new StringBuilder(hash.Length * 2);
                foreach (byte b in hash) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        private static bool IsValidPeFile(string filePath)
        {
            try
            {
                using (var fs = File.OpenRead(filePath))
                {
                    if (fs.Length < 64) return false;
                    int b0 = fs.ReadByte();
                    int b1 = fs.ReadByte();
                    return b0 == 'M' && b1 == 'Z';
                }
            }
            catch { return false; }
        }

        // =====================================================================
        // ATOMIC SELF-UPDATER ENTRYPOINT (--apply-update)
        // Runs from %TEMP% with inherited Administrator rights -> zero UAC prompt
        // =====================================================================
        public static int RunApplyUpdateMode(string[] args)
        {
            // args: --apply-update <pid> <payloadDir> <targetDir> <newVersion> <mode>
            try
            {
                if (args.Length < 5) return 1;
                int parentPid = 0;
                int.TryParse(args[1], out parentPid);
                string payloadDir = args[2].Trim('"');
                string targetDir = args[3].Trim('"');
                string newVersion = args[4].Trim('"');
                string mode = args.Length >= 6 ? args[5].Trim('"') : "inplace";

                // Wait for main app process to exit cleanly
                if (parentPid > 0)
                {
                    try
                    {
                        var proc = Process.GetProcessById(parentPid);
                        if (!proc.HasExited)
                        {
                            if (!proc.WaitForExit(12000))
                            {
                                try { proc.Kill(); proc.WaitForExit(3000); } catch { }
                            }
                        }
                    }
                    catch { }
                }

                Thread.Sleep(450);

                if (string.Equals(mode, "setup", StringComparison.OrdinalIgnoreCase))
                {
                    string setupExe = Path.Combine(payloadDir, "setup.exe");
                    if (File.Exists(setupExe))
                    {
                        var psi = new ProcessStartInfo(setupExe)
                        {
                            Arguments = "/SILENT /UPDATE /DIR=\"" + targetDir + "\" /LAUNCH",
                            UseShellExecute = false
                        };
                        Process.Start(psi);
                        return 0;
                    }
                }

                // In-place atomic replacement with backup & rollback
                var backups = new List<Tuple<string, string>>();
                try
                {
                    foreach (string srcFile in Directory.GetFiles(payloadDir, "*", SearchOption.AllDirectories))
                    {
                        string rel = srcFile.Substring(payloadDir.Length).TrimStart('\\', '/');
                        string dstFile = Path.Combine(targetDir, rel);
                        string dstParent = Path.GetDirectoryName(dstFile);
                        if (!string.IsNullOrEmpty(dstParent)) Directory.CreateDirectory(dstParent);

                        if (File.Exists(dstFile))
                        {
                            string bakFile = dstFile + ".old_bak";
                            try { if (File.Exists(bakFile)) File.Delete(bakFile); } catch { }
                            MoveWithRetry(dstFile, bakFile);
                            backups.Add(Tuple.Create(dstFile, bakFile));
                        }
                        CopyWithRetry(srcFile, dstFile);
                    }

                    // Clean up backups
                    foreach (var b in backups)
                    {
                        try { if (File.Exists(b.Item2)) File.Delete(b.Item2); } catch { }
                    }

                    // Update Windows Add/Remove Programs version if installed
                    UpdateUninstallRegistryVersion(targetDir, newVersion);
                }
                catch (Exception ex)
                {
                    // Rollback on failure
                    foreach (var b in backups)
                    {
                        try
                        {
                            if (File.Exists(b.Item2))
                            {
                                if (File.Exists(b.Item1)) File.Delete(b.Item1);
                                File.Move(b.Item2, b.Item1);
                            }
                        }
                        catch { }
                    }
                    MessageBox.Show(
                        "Güncelleme uygulanırken hata oluştu ve önceki sürüm geri yüklendi:\n\n" + ex.Message,
                        "RED Pc Stroge — Güncelleme Hatası",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                    return 2;
                }

                // Relaunch newly updated application
                string updatedExe = Path.Combine(targetDir, "RED Pc Stroge.exe");
                if (File.Exists(updatedExe))
                {
                    Process.Start(new ProcessStartInfo(updatedExe)
                    {
                        Arguments = "--updated \"" + newVersion + "\"",
                        WorkingDirectory = targetDir,
                        UseShellExecute = true
                    });
                }

                return 0;
            }
            catch (Exception ex)
            {
                MessageBox.Show("Güncelleme yardımcısı hatası:\n" + ex.Message, "RED Pc Stroge", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 3;
            }
        }

        private static void MoveWithRetry(string src, string dst)
        {
            for (int i = 0; i < 15; i++)
            {
                try { File.Move(src, dst); return; }
                catch { if (i == 14) throw; Thread.Sleep(300); }
            }
        }

        private static void CopyWithRetry(string src, string dst)
        {
            for (int i = 0; i < 15; i++)
            {
                try { File.Copy(src, dst, true); return; }
                catch { if (i == 14) throw; Thread.Sleep(300); }
            }
        }

        private static void UpdateUninstallRegistryVersion(string targetDir, string newVersion)
        {
            try
            {
                string ver = newVersion;
                string exePath = Path.Combine(targetDir, "RED Pc Stroge.exe");
                if (File.Exists(exePath))
                {
                    var fvi = FileVersionInfo.GetVersionInfo(exePath);
                    if (!string.IsNullOrWhiteSpace(fvi.FileVersion)) ver = fvi.FileVersion;
                }
                if (string.IsNullOrWhiteSpace(ver) || ver == "yeni") return;

                using (var key = Registry.LocalMachine.OpenSubKey(UninstallRegPath, true))
                {
                    if (key != null)
                    {
                        key.SetValue("DisplayVersion", ver);
                        key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
                    }
                }
            }
            catch { }
        }
    }
}
