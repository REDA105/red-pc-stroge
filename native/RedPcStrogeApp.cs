using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.VisualBasic.FileIO;

[assembly: AssemblyTitle("RED Pc Stroge")]
[assembly: AssemblyDescription("REDA Cloud Unlimited arayüzlü, yerleşik WebView2 masaüstü disk analiz ve temizlik uygulaması")]
[assembly: AssemblyCompany("REDA AI")]
[assembly: AssemblyProduct("RED Pc Stroge")]
[assembly: AssemblyVersion("2.0.1.0")]
[assembly: AssemblyFileVersion("2.0.1.0")]

namespace RedPcStroge
{
    internal static class NativeWin32
    {
        public static readonly IntPtr INVALID_HANDLE_VALUE = new IntPtr(-1);
        public const int FIND_FIRST_EX_LARGE_FETCH = 2;

        public enum FINDEX_INFO_LEVELS { FindExInfoStandard = 0, FindExInfoBasic = 1 }
        public enum FINDEX_SEARCH_OPS { FindExSearchNameMatch = 0 }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct WIN32_FIND_DATAW
        {
            public FileAttributes dwFileAttributes;
            public System.Runtime.InteropServices.ComTypes.FILETIME ftCreationTime;
            public System.Runtime.InteropServices.ComTypes.FILETIME ftLastAccessTime;
            public System.Runtime.InteropServices.ComTypes.FILETIME ftLastWriteTime;
            public uint nFileSizeHigh;
            public uint nFileSizeLow;
            public uint dwReserved0;
            public uint dwReserved1;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string cFileName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)]
            public string cAlternateFileName;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr FindFirstFileExW(
            string lpFileName,
            FINDEX_INFO_LEVELS fInfoLevelId,
            out WIN32_FIND_DATAW lpFindFileData,
            FINDEX_SEARCH_OPS fSearchOp,
            IntPtr lpSearchFilter,
            int dwAdditionalFlags);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool FindNextFileW(IntPtr hFindFile, out WIN32_FIND_DATAW lpFindFileData);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool FindClose(IntPtr hFindFile);

        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        public struct SHQUERYRBINFO
        {
            public int cbSize;
            public long i64Size;
            public long i64NumItems;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        public static extern int SHQueryRecycleBin(string pszRootPath, ref SHQUERYRBINFO pSHQueryRBInfo);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        public static extern int SHEmptyRecycleBin(IntPtr hwnd, string pszRootPath, uint dwFlags);

        public const uint SHERB_NOCONFIRMATION = 0x00000001;
        public const uint SHERB_NOPROGRESSUI = 0x00000002;
        public const uint SHERB_NOSOUND = 0x00000004;

        public static long FileTimeToUnixMs(System.Runtime.InteropServices.ComTypes.FILETIME ft)
        {
            long hFT = (((long)ft.dwHighDateTime) << 32) | ((uint)ft.dwLowDateTime);
            if (hFT <= 0) return 0;
            try
            {
                DateTime dt = DateTime.FromFileTimeUtc(hFT);
                return (long)(dt - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
            }
            catch { return 0; }
        }
    }

    internal sealed class DirNode
    {
        public string Name;
        public string FullPath;
        public long OwnFilesSize;
        public long TotalSize;
        public long OwnFileCount;
        public long TotalFileCount;
        public long TotalDirCount;
        public long LastWriteMs;
        public bool IsHidden;
        public bool IsSystem;
        public bool AccessDenied;
        public List<DirNode> SubDirs = new List<DirNode>();
        public List<FileEntry> Files = new List<FileEntry>();
    }

    internal sealed class FileEntry
    {
        public string Name;
        public string FullPath;
        public long Size;
        public long LastWriteMs;
        public string Ext;
        public string Category;
        public bool IsHidden;
        public bool IsSystem;
    }

    internal sealed class CachedDirDto
    {
        public string name;
        public string path;
        public long size;
        public long fileCount;
        public long dirCount;
        public long ownFileCount;
        public int truncatedFiles;
        public bool accessDenied;
        public List<Dictionary<string, object>> children;
    }

    internal sealed class ScanState
    {
        public string rootPath;
        public bool isAdmin;
        public long elapsedMs;
        public long totalBytes;
        public long totalFiles;
        public long totalDirs;
        public long accessDeniedCount;
        public Dictionary<string, object> categories;
        public List<object> extensions;
        public List<Dictionary<string, object>> largestFiles;
        public List<Dictionary<string, object>> largestFolders;
        public List<Dictionary<string, object>> detectedCaches;
        public ConcurrentDictionary<string, CachedDirDto> tree;
    }

    internal sealed class SseClient
    {
        public TcpClient Client;
        public NetworkStream Stream;
        public readonly object WriteLock = new object();
    }

    internal static class Program
    {
        public const string AppVersion = "2.0.1";
        private const int PreferredPort = 47891;
        private static readonly string AppDataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "RedPcStroge");
        private static readonly string ActivePortFile = Path.Combine(AppDataDir, "active_port.txt");

        private static readonly Dictionary<string, string> MimeTypes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { ".html", "text/html; charset=utf-8" },
            { ".css", "text/css; charset=utf-8" },
            { ".js", "application/javascript; charset=utf-8" },
            { ".mjs", "application/javascript; charset=utf-8" },
            { ".json", "application/json; charset=utf-8" },
            { ".svg", "image/svg+xml" },
            { ".png", "image/png" },
            { ".jpg", "image/jpeg" },
            { ".jpeg", "image/jpeg" },
            { ".webp", "image/webp" },
            { ".gif", "image/gif" },
            { ".bmp", "image/bmp" },
            { ".ico", "image/x-icon" }
        };

        private static readonly HashSet<string> ImageThumbExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { ".jpg", ".jpeg", ".png", ".webp", ".gif", ".bmp", ".svg", ".ico" };

        private static readonly HashSet<string> VideoExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { ".mp4", ".mkv", ".avi", ".mov", ".wmv", ".flv", ".webm", ".m4v", ".mpeg", ".mpg", ".3gp", ".ts", ".mts", ".vob" };
        private static readonly HashSet<string> ImageExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { ".jpg", ".jpeg", ".png", ".gif", ".webp", ".bmp", ".svg", ".ico", ".tif", ".tiff", ".heic", ".raw", ".psd", ".ai", ".cr2", ".nef" };
        private static readonly HashSet<string> AudioExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { ".mp3", ".wav", ".flac", ".aac", ".ogg", ".m4a", ".wma", ".opus", ".aiff", ".mid" };
        private static readonly HashSet<string> DocExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { ".pdf", ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx", ".txt", ".rtf", ".csv", ".odt", ".ods", ".epub", ".md", ".one" };
        private static readonly HashSet<string> ArchiveExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { ".zip", ".rar", ".7z", ".tar", ".gz", ".bz2", ".xz", ".iso", ".img", ".cab", ".zst", ".dmg", ".vhd", ".vhdx" };
        private static readonly HashSet<string> AppExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { ".exe", ".msi", ".msix", ".appx", ".dll", ".sys", ".pak", ".bin", ".dat", ".obb", ".apk", ".bat", ".cmd", ".ps1" };
        private static readonly HashSet<string> CodeExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { ".js", ".ts", ".jsx", ".tsx", ".py", ".cs", ".cpp", ".c", ".h", ".java", ".go", ".rs", ".html", ".css", ".json", ".xml", ".yml", ".yaml", ".sql", ".php", ".rb", ".sh", ".ipynb", ".map", ".wasm" };

        private static readonly ConcurrentDictionary<string, byte[]> EmbeddedAssets = new ConcurrentDictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        private static readonly ConcurrentDictionary<int, SseClient> SseClients = new ConcurrentDictionary<int, SseClient>();
        private static int _nextClientId = 0;

        private static TcpListener _listener;
        private static int _activePort;
        private static volatile bool _shuttingDown = false;
        private static DateTime _lastActivityUtc = DateTime.UtcNow;

        private static readonly object ScanLock = new object();
        private static CancellationTokenSource _scanCts;
        private static volatile bool _isScanning = false;
        private static volatile string _activeScanRoot = null;
        private static object _lastProgress = null;
        private static ScanState _scanData = null;

        private static long _scannedFiles = 0;
        private static long _scannedDirs = 0;
        private static long _scannedBytes = 0;
        private static long _accessDeniedCount = 0;
        private static volatile string _currentScanPath = "";

        private static JavaScriptSerializer CreateJson()
        {
            return new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 256 };
        }

        private static string ClassifyExt(string ext)
        {
            if (string.IsNullOrEmpty(ext)) return "other";
            if (VideoExts.Contains(ext)) return "video";
            if (ImageExts.Contains(ext)) return "image";
            if (AudioExts.Contains(ext)) return "audio";
            if (DocExts.Contains(ext)) return "document";
            if (ArchiveExts.Contains(ext)) return "archive";
            if (AppExts.Contains(ext)) return "app";
            if (CodeExts.Contains(ext)) return "code";
            return "other";
        }

        private static bool IsAdministrator()
        {
            try
            {
                using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                    return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }

        private static string ToExtendedPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return path;
            if (path.StartsWith(@"\\?\")) return path;
            if (path.StartsWith(@"\\")) return @"\\?\UNC\" + path.Substring(2);
            return @"\\?\" + path;
        }

        private static string NormalizeRootPath(string p)
        {
            p = (p ?? "").Trim().Trim('"').Replace('/', '\\');
            if (p.Length == 2 && p[1] == ':') p += @"\";
            if (p.Length > 3 && p.EndsWith(@"\")) p = p.TrimEnd('\\');
            return Path.GetFullPath(p);
        }

        private static string NormalizePathKey(string p)
        {
            if (string.IsNullOrEmpty(p)) return "";
            string s = p.Trim().Replace('/', '\\');
            if (s.Length == 2 && s[1] == ':') s += @"\";
            if (s.Length > 3 && s.EndsWith(@"\")) s = s.TrimEnd('\\');
            return s.ToLowerInvariant();
        }

        [STAThread]
        private static int Main(string[] args)
        {
            // 1) Atomic self-updater worker mode (runs from %TEMP%, zero WebView2 dependency)
            if (args.Length > 0 && args[0].Equals("--apply-update", StringComparison.OrdinalIgnoreCase))
            {
                return UpdateEngine.RunApplyUpdateMode(args);
            }

            // Capture post-update version toast notification if restarted by updater
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i].Equals("--updated", StringComparison.OrdinalIgnoreCase))
                {
                    UpdateEngine.JustUpdatedVersion = args[i + 1].Trim('"');
                }
            }

            bool forceNew = args.Any(a => a.Equals("--force-new", StringComparison.OrdinalIgnoreCase));
            bool headless = args.Any(a => a.Equals("--no-browser", StringComparison.OrdinalIgnoreCase) || a.Equals("--no-window", StringComparison.OrdinalIgnoreCase));
            bool enableDevTools = args.Any(a => a.Equals("--devtools", StringComparison.OrdinalIgnoreCase));

            UpdateEngine.ConfigureTls();
            try { Directory.CreateDirectory(AppDataDir); } catch { }

            // Single-instance check: focus already running native desktop window instead of spawning duplicates
            if (!forceNew)
            {
                int existingPort = TryDetectRunningPort();
                if (existingPort > 0)
                {
                    if (!headless) TryFocusRunningInstance(existingPort);
                    return 0;
                }
            }

            LoadEmbeddedAssets();

            // Bind local in-process HTTP/SSE server for the embedded WebView2 UI
            try
            {
                _listener = new TcpListener(IPAddress.Loopback, PreferredPort);
                _listener.Start();
                _activePort = PreferredPort;
            }
            catch
            {
                _listener = new TcpListener(IPAddress.Loopback, 0);
                _listener.Start();
                _activePort = ((IPEndPoint)_listener.LocalEndpoint).Port;
            }

            try { File.WriteAllText(ActivePortFile, _activePort.ToString(), Encoding.UTF8); } catch { }

            // Start HTTP accept loop
            Task.Run(() => AcceptLoop());

            if (headless)
            {
                while (!_shuttingDown)
                {
                    Thread.Sleep(500);
                }
            }
            else
            {
                // Load embedded/installed WebView2 SDK assemblies and launch true native desktop window
                RuntimeBootstrap.EnsureWebView2Loaded();
                LaunchNativeDesktopWindow(_activePort, enableDevTools);
            }

            ShutdownServer();
            return 0;
        }

        private static void LaunchNativeDesktopWindow(int port, bool enableDevTools)
        {
            DesktopHost.Run(port, enableDevTools);
        }

        private static void ShutdownServer()
        {
            _shuttingDown = true;
            try { if (_scanCts != null) _scanCts.Cancel(); } catch { }
            try { if (_listener != null) _listener.Stop(); } catch { }
            try
            {
                if (File.Exists(ActivePortFile) && File.ReadAllText(ActivePortFile).Trim() == _activePort.ToString())
                    File.Delete(ActivePortFile);
            }
            catch { }
        }

        private static int TryDetectRunningPort()
        {
            var portsToCheck = new List<int>();
            try
            {
                if (File.Exists(ActivePortFile))
                {
                    int saved;
                    if (int.TryParse(File.ReadAllText(ActivePortFile).Trim(), out saved) && saved > 0)
                        portsToCheck.Add(saved);
                }
            }
            catch { }
            if (!portsToCheck.Contains(PreferredPort)) portsToCheck.Add(PreferredPort);

            foreach (int p in portsToCheck)
            {
                if (PingHealth(p)) return p;
            }
            return 0;
        }

        private static bool PingHealth(int port)
        {
            try
            {
                using (var client = new TcpClient())
                {
                    var ar = client.BeginConnect(IPAddress.Loopback, port, null, null);
                    if (!ar.AsyncWaitHandle.WaitOne(280)) return false;
                    client.EndConnect(ar);
                    client.ReceiveTimeout = 400;
                    client.SendTimeout = 400;
                    var stream = client.GetStream();
                    byte[] req = Encoding.ASCII.GetBytes("GET /api/health HTTP/1.1\r\nHost: 127.0.0.1\r\nConnection: close\r\n\r\n");
                    stream.Write(req, 0, req.Length);
                    using (var sr = new StreamReader(stream, Encoding.UTF8))
                    {
                        string resp = sr.ReadToEnd();
                        return resp.Contains("200 OK") && (resp.Contains("\"engine\":\"webview2\"") || resp.Contains("\"engine\":\"exe\""));
                    }
                }
            }
            catch { return false; }
        }

        private static void TryFocusRunningInstance(int port)
        {
            try
            {
                using (var client = new TcpClient())
                {
                    var ar = client.BeginConnect(IPAddress.Loopback, port, null, null);
                    if (!ar.AsyncWaitHandle.WaitOne(500)) return;
                    client.EndConnect(ar);
                    client.SendTimeout = 500;
                    client.ReceiveTimeout = 500;
                    var stream = client.GetStream();
                    byte[] req = Encoding.ASCII.GetBytes("POST /api/window/focus HTTP/1.1\r\nHost: 127.0.0.1\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                    stream.Write(req, 0, req.Length);
                    stream.Flush();
                }
            }
            catch { }
        }

        private static void LoadEmbeddedAssets()
        {
            var asm = Assembly.GetExecutingAssembly();
            foreach (string resName in asm.GetManifestResourceNames())
            {
                if (resName.StartsWith("lib/", StringComparison.OrdinalIgnoreCase)) continue;
                using (var s = asm.GetManifestResourceStream(resName))
                {
                    if (s == null) continue;
                    using (var ms = new MemoryStream())
                    {
                        s.CopyTo(ms);
                        EmbeddedAssets[resName] = ms.ToArray();
                    }
                }
            }
        }

        // =====================================================================
        // HTTP / SSE SERVER
        // =====================================================================
        private static void AcceptLoop()
        {
            while (!_shuttingDown)
            {
                try
                {
                    TcpClient client = _listener.AcceptTcpClient();
                    Task.Run(() => HandleClient(client));
                }
                catch
                {
                    if (_shuttingDown) break;
                }
            }
        }

        private static void HandleClient(TcpClient client)
        {
            bool keepOpenForSse = false;
            try
            {
                client.ReceiveTimeout = 10000;
                client.SendTimeout = 30000;
                NetworkStream stream = client.GetStream();

                // Read HTTP headers
                byte[] headerBuf = ReadHeaders(stream);
                if (headerBuf == null || headerBuf.Length == 0) return;

                int headerEndByte = FindHeaderEnd(headerBuf);
                int headerLen = headerEndByte >= 0 ? headerEndByte : headerBuf.Length;
                string headerPart = Encoding.ASCII.GetString(headerBuf, 0, headerLen);
                string[] lines = headerPart.Split(new[] { "\r\n" }, StringSplitOptions.None);
                if (lines.Length == 0) return;

                string[] reqLine = lines[0].Split(' ');
                if (reqLine.Length < 2) return;
                string method = reqLine[0].ToUpperInvariant();
                string rawTarget = reqLine[1];

                int contentLength = 0;
                for (int i = 1; i < lines.Length; i++)
                {
                    int colon = lines[i].IndexOf(':');
                    if (colon <= 0) continue;
                    string k = lines[i].Substring(0, colon).Trim();
                    string v = lines[i].Substring(colon + 1).Trim();
                    if (k.Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
                        int.TryParse(v, out contentLength);
                }

                // Read any remaining body bytes
                byte[] bodyBytes = new byte[0];
                if (contentLength > 0 && contentLength < 10 * 1024 * 1024)
                {
                    int bodyStartInBuf = headerEndByte >= 0 ? headerEndByte + 4 : headerBuf.Length;
                    int already = Math.Max(0, headerBuf.Length - bodyStartInBuf);
                    bodyBytes = new byte[contentLength];
                    if (already > 0)
                        Buffer.BlockCopy(headerBuf, bodyStartInBuf, bodyBytes, 0, Math.Min(already, contentLength));
                    int offset = Math.Min(already, contentLength);
                    while (offset < contentLength)
                    {
                        int n = stream.Read(bodyBytes, offset, contentLength - offset);
                        if (n <= 0) break;
                        offset += n;
                    }
                }

                string pathOnly = rawTarget;
                string queryStr = "";
                int qIdx = rawTarget.IndexOf('?');
                if (qIdx >= 0)
                {
                    pathOnly = rawTarget.Substring(0, qIdx);
                    queryStr = rawTarget.Substring(qIdx + 1);
                }
                pathOnly = Uri.UnescapeDataString(pathOnly);
                var query = ParseQuery(queryStr);

                _lastActivityUtc = DateTime.UtcNow;

                // SSE endpoint
                if (pathOnly == "/api/scan/stream" && method == "GET")
                {
                    keepOpenForSse = true;
                    HandleSseClient(client, stream);
                    return;
                }

                // API Routes
                if (pathOnly.StartsWith("/api/", StringComparison.OrdinalIgnoreCase))
                {
                    string bodyStr = bodyBytes.Length > 0 ? Encoding.UTF8.GetString(bodyBytes) : "";
                    HandleApi(stream, method, pathOnly, query, bodyStr);
                    return;
                }

                // Static Assets (Embedded first, fallback to disk public/ folder)
                HandleStaticAsset(stream, pathOnly);
            }
            catch { }
            finally
            {
                if (!keepOpenForSse)
                {
                    try { client.Close(); } catch { }
                }
            }
        }

        private static byte[] ReadHeaders(NetworkStream stream)
        {
            using (var ms = new MemoryStream())
            {
                byte[] chunk = new byte[4096];
                int total = 0;
                while (total < 65536)
                {
                    int n = stream.Read(chunk, 0, chunk.Length);
                    if (n <= 0) break;
                    ms.Write(chunk, 0, n);
                    total += n;
                    byte[] arr = ms.ToArray();
                    if (FindHeaderEnd(arr) >= 0) return arr;
                }
                return ms.ToArray();
            }
        }

        private static int FindHeaderEnd(byte[] b)
        {
            for (int i = 0; i <= b.Length - 4; i++)
            {
                if (b[i] == 13 && b[i + 1] == 10 && b[i + 2] == 13 && b[i + 3] == 10) return i;
            }
            return -1;
        }

        private static Dictionary<string, string> ParseQuery(string qs)
        {
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(qs)) return dict;
            foreach (string pair in qs.Split('&'))
            {
                if (string.IsNullOrEmpty(pair)) continue;
                int eq = pair.IndexOf('=');
                if (eq < 0) dict[Uri.UnescapeDataString(pair.Replace('+', ' '))] = "";
                else dict[Uri.UnescapeDataString(pair.Substring(0, eq).Replace('+', ' '))] =
                    Uri.UnescapeDataString(pair.Substring(eq + 1).Replace('+', ' '));
            }
            return dict;
        }

        private static void SendResponse(NetworkStream stream, int statusCode, string statusText, string contentType, byte[] body, string extraHeaders = null)
        {
            var sb = new StringBuilder();
            sb.AppendFormat("HTTP/1.1 {0} {1}\r\n", statusCode, statusText);
            sb.AppendFormat("Content-Type: {0}\r\n", contentType);
            sb.AppendFormat("Content-Length: {0}\r\n", body.Length);
            sb.Append("Cache-Control: no-store\r\n");
            if (!string.IsNullOrEmpty(extraHeaders)) sb.Append(extraHeaders);
            sb.Append("Connection: close\r\n\r\n");

            byte[] headerBytes = Encoding.ASCII.GetBytes(sb.ToString());
            if (body.Length > 0 && body.Length <= 65536)
            {
                byte[] combined = new byte[headerBytes.Length + body.Length];
                Buffer.BlockCopy(headerBytes, 0, combined, 0, headerBytes.Length);
                Buffer.BlockCopy(body, 0, combined, headerBytes.Length, body.Length);
                stream.Write(combined, 0, combined.Length);
            }
            else
            {
                stream.Write(headerBytes, 0, headerBytes.Length);
                if (body.Length > 0) stream.Write(body, 0, body.Length);
            }
            stream.Flush();
        }

        private static void SendJson(NetworkStream stream, int statusCode, object obj)
        {
            string json = CreateJson().Serialize(obj);
            byte[] bytes = Encoding.UTF8.GetBytes(json);
            SendResponse(stream, statusCode, statusCode == 200 ? "OK" : "Error", "application/json; charset=utf-8", bytes);
        }

        private static void HandleSseClient(TcpClient client, NetworkStream stream)
        {
            int id = Interlocked.Increment(ref _nextClientId);
            var sse = new SseClient { Client = client, Stream = stream };
            try
            {
                client.ReceiveTimeout = Timeout.Infinite;
                client.SendTimeout = 5000;
                byte[] hdr = Encoding.ASCII.GetBytes(
                    "HTTP/1.1 200 OK\r\n" +
                    "Content-Type: text/event-stream; charset=utf-8\r\n" +
                    "Cache-Control: no-cache, no-transform\r\n" +
                    "Connection: keep-alive\r\n\r\n");
                stream.Write(hdr, 0, hdr.Length);

                string initPayload = CreateJson().Serialize(new { scanning = _isScanning, progress = _lastProgress });
                byte[] initMsg = Encoding.UTF8.GetBytes("event: connected\ndata: " + initPayload + "\n\n");
                stream.Write(initMsg, 0, initMsg.Length);
                stream.Flush();

                SseClients[id] = sse;
                _lastActivityUtc = DateTime.UtcNow;

                // Keep alive & detect disconnect promptly
                byte[] ping = Encoding.ASCII.GetBytes(": ping\n\n");
                while (!_shuttingDown && client.Connected)
                {
                    Thread.Sleep(2500);
                    if (_shuttingDown) break;
                    lock (sse.WriteLock)
                    {
                        stream.Write(ping, 0, ping.Length);
                        stream.Flush();
                    }
                    // Also check if peer closed via Poll
                    if (client.Client.Poll(0, SelectMode.SelectRead) && client.Client.Available == 0)
                        break;
                }
            }
            catch { }
            finally
            {
                SseClient removed;
                SseClients.TryRemove(id, out removed);
                _lastActivityUtc = DateTime.UtcNow;
                try { client.Close(); } catch { }
            }
        }

        private static void BroadcastSse(string eventName, object payload)
        {
            string json = CreateJson().Serialize(payload);
            byte[] msg = Encoding.UTF8.GetBytes("event: " + eventName + "\ndata: " + json + "\n\n");
            foreach (var kv in SseClients.ToArray())
            {
                try
                {
                    lock (kv.Value.WriteLock)
                    {
                        kv.Value.Stream.Write(msg, 0, msg.Length);
                        kv.Value.Stream.Flush();
                    }
                }
                catch
                {
                    SseClient removed;
                    SseClients.TryRemove(kv.Key, out removed);
                    try { kv.Value.Client.Close(); } catch { }
                }
            }
        }

        private static void HandleStaticAsset(NetworkStream stream, string pathOnly)
        {
            string rel = (pathOnly == "/" || string.IsNullOrEmpty(pathOnly)) ? "index.html" : pathOnly.TrimStart('/');
            string resourceKey = rel.Replace('\\', '/');
            string ext = Path.GetExtension(resourceKey);
            string mime = MimeTypes.ContainsKey(ext) ? MimeTypes[ext] : "application/octet-stream";

            byte[] data;
            if (EmbeddedAssets.TryGetValue(resourceKey, out data))
            {
                SendResponse(stream, 200, "OK", mime, data);
                return;
            }

            // Fallback to local public/ directory beside executable
            try
            {
                string exeDir = Path.GetDirectoryName(Application.ExecutablePath);
                string localFile = Path.Combine(exeDir, "public", rel.Replace('/', '\\'));
                if (File.Exists(localFile))
                {
                    SendResponse(stream, 200, "OK", mime, File.ReadAllBytes(localFile));
                    return;
                }
            }
            catch { }

            SendResponse(stream, 404, "Not Found", "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("Not Found"));
        }

        private static Dictionary<string, object> ParseJsonBody(string body)
        {
            if (string.IsNullOrWhiteSpace(body)) return new Dictionary<string, object>();
            try { return CreateJson().Deserialize<Dictionary<string, object>>(body) ?? new Dictionary<string, object>(); }
            catch { return new Dictionary<string, object>(); }
        }

        private static void HandleApi(NetworkStream stream, string method, string pathOnly, Dictionary<string, string> query, string bodyStr)
        {
            try
            {
                if (pathOnly == "/api/health" && method == "GET")
                {
                    SendJson(stream, 200, new
                    {
                        ok = true,
                        engine = "webview2",
                        version = AppVersion,
                        port = _activePort,
                        scanning = _isScanning,
                        activeScanRoot = _activeScanRoot,
                        hasScan = _scanData != null,
                        isAdmin = IsAdministrator()
                    });
                    return;
                }

                if (pathOnly == "/api/app/info" && method == "GET")
                {
                    string exePath = Application.ExecutablePath;
                    string installDir = Path.GetDirectoryName(exePath) ?? "";
                    bool isInstalled = installDir.IndexOf("Program Files", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                       File.Exists(Path.Combine(installDir, "Uninstall.exe"));
                    SendJson(stream, 200, new
                    {
                        ok = true,
                        version = AppVersion,
                        engine = "webview2",
                        webView2Version = DesktopHost.DetectedWebView2Version ?? "",
                        isAdmin = IsAdministrator(),
                        autoAdminManifest = true,
                        isInstalled = isInstalled,
                        installDir = installDir,
                        exePath = exePath,
                        justUpdatedVersion = UpdateEngine.JustUpdatedVersion,
                        update = UpdateEngine.GetConfigPayload()
                    });
                    return;
                }

                if (pathOnly == "/api/window/focus" && method == "POST")
                {
                    DesktopHost.FocusWindow();
                    SendJson(stream, 200, new { ok = true });
                    return;
                }

                if (pathOnly == "/api/ui/theme" && method == "POST")
                {
                    var body = ParseJsonBody(bodyStr);
                    bool dark = !body.ContainsKey("dark") || Convert.ToBoolean(body["dark"]);
                    DesktopHost.ApplyTitleBarTheme(dark);
                    SendJson(stream, 200, new { ok = true, dark = dark });
                    return;
                }

                if (pathOnly == "/api/update/config" && method == "GET")
                {
                    SendJson(stream, 200, UpdateEngine.GetConfigPayload());
                    return;
                }

                if (pathOnly == "/api/update/config" && method == "POST")
                {
                    var body = ParseJsonBody(bodyStr);
                    SendJson(stream, 200, UpdateEngine.SaveConfigFromBody(body));
                    return;
                }

                if (pathOnly == "/api/update/check" && method == "POST")
                {
                    var body = ParseJsonBody(bodyStr);
                    string overrideUrl = body.ContainsKey("sourceUrl") ? Convert.ToString(body["sourceUrl"] ?? "").Trim() : null;
                    SendJson(stream, 200, UpdateEngine.CheckForUpdates(overrideUrl));
                    return;
                }

                if (pathOnly == "/api/update/pick-package" && method == "POST")
                {
                    SendJson(stream, 200, UpdateEngine.PickLocalUpdatePackageSta());
                    return;
                }

                if (pathOnly == "/api/update/install" && method == "POST")
                {
                    var body = ParseJsonBody(bodyStr);
                    string downloadUrl = body.ContainsKey("downloadUrl") ? Convert.ToString(body["downloadUrl"] ?? "").Trim() : "";
                    string sha256 = body.ContainsKey("sha256") ? Convert.ToString(body["sha256"] ?? "").Trim() : "";
                    string ver = body.ContainsKey("version") ? Convert.ToString(body["version"] ?? "").Trim() : "";
                    var res = UpdateEngine.StartInstallUpdate(downloadUrl, sha256, ver, BroadcastSse, () =>
                    {
                        ShutdownServer();
                        DesktopHost.CloseForUpdate();
                    });
                    SendJson(stream, 200, res);
                    return;
                }

                if (pathOnly == "/api/drives" && method == "GET")
                {
                    SendJson(stream, 200, GetDrivesInfo());
                    return;
                }

                if (pathOnly == "/api/smart-junk" && method == "GET")
                {
                    SendJson(stream, 200, GetSmartJunk());
                    return;
                }

                if (pathOnly == "/api/scan/summary" && method == "GET")
                {
                    SendJson(stream, 200, new
                    {
                        ok = true,
                        scanning = _isScanning,
                        progress = _lastProgress,
                        summary = BuildSummaryPayload()
                    });
                    return;
                }

                if (pathOnly == "/api/scan/start" && method == "POST")
                {
                    var body = ParseJsonBody(bodyStr);
                    string target = body.ContainsKey("path") ? Convert.ToString(body["path"]).Trim() : "";
                    if (string.IsNullOrEmpty(target))
                    {
                        SendJson(stream, 400, new { ok = false, error = "Taranacak yol belirtilmedi" });
                        return;
                    }
                    StartScanAsync(target);
                    SendJson(stream, 200, new { ok = true, started = true, path = target });
                    return;
                }

                if (pathOnly == "/api/scan/cancel" && method == "POST")
                {
                    lock (ScanLock)
                    {
                        if (_scanCts != null) _scanCts.Cancel();
                    }
                    SendJson(stream, 200, new { ok = true });
                    return;
                }

                if (pathOnly == "/api/node" && method == "GET")
                {
                    string target = query.ContainsKey("path") ? query["path"] : (_scanData != null ? _scanData.rootPath : "");
                    string key = NormalizePathKey(target);
                    CachedDirDto cached;
                    if (_scanData != null && _scanData.tree != null && _scanData.tree.TryGetValue(key, out cached))
                    {
                        SendJson(stream, 200, new { ok = true, cached = true, node = cached });
                        return;
                    }
                    if (!string.IsNullOrEmpty(target))
                    {
                        SendJson(stream, 200, ListDirLive(target));
                        return;
                    }
                    SendJson(stream, 404, new { ok = false, error = "Dizin bulunamadı" });
                    return;
                }

                if (pathOnly == "/api/search" && method == "GET")
                {
                    string q = query.ContainsKey("q") ? query["q"] : "";
                    string cat = query.ContainsKey("category") ? query["category"] : "all";
                    long minBytes = 0;
                    if (query.ContainsKey("minBytes")) long.TryParse(query["minBytes"], out minBytes);
                    var items = SearchScanTree(q, cat, minBytes);
                    SendJson(stream, 200, new { ok = true, items = items, total = items.Count });
                    return;
                }

                if (pathOnly == "/api/explorer" && method == "POST")
                {
                    var body = ParseJsonBody(bodyStr);
                    string target = body.ContainsKey("path") ? Convert.ToString(body["path"]).Trim() : "";
                    bool openDirectly = body.ContainsKey("openDirectly") && Convert.ToBoolean(body["openDirectly"]);
                    SendJson(stream, 200, OpenInExplorer(target, openDirectly));
                    return;
                }

                if (pathOnly == "/api/open-file" && method == "POST")
                {
                    var body = ParseJsonBody(bodyStr);
                    string target = body.ContainsKey("path") ? Convert.ToString(body["path"]).Trim() : "";
                    if (!File.Exists(target) && !Directory.Exists(target))
                    {
                        SendJson(stream, 404, new { ok = false, error = "Öğe bulunamadı" });
                        return;
                    }
                    Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
                    SendJson(stream, 200, new { ok = true, path = target });
                    return;
                }

                if (pathOnly == "/api/pick-folder" && method == "POST")
                {
                    SendJson(stream, 200, PickFolderSta());
                    return;
                }

                if (pathOnly == "/api/delete" && method == "POST")
                {
                    var body = ParseJsonBody(bodyStr);
                    bool permanent = body.ContainsKey("permanent") && Convert.ToBoolean(body["permanent"]);
                    var paths = new List<string>();
                    if (body.ContainsKey("paths"))
                    {
                        var arr = body["paths"] as System.Collections.IEnumerable;
                        if (arr != null)
                        {
                            foreach (var o in arr)
                            {
                                string s = Convert.ToString(o ?? "").Trim();
                                if (!string.IsNullOrEmpty(s)) paths.Add(s);
                            }
                        }
                    }
                    SendJson(stream, 200, DeletePaths(paths.ToArray(), !permanent));
                    return;
                }

                if (pathOnly == "/api/clean-contents" && method == "POST")
                {
                    var body = ParseJsonBody(bodyStr);
                    string target = body.ContainsKey("path") ? Convert.ToString(body["path"]).Trim() : "";
                    SendJson(stream, 200, CleanFolderContents(target));
                    return;
                }

                if (pathOnly == "/api/empty-recycle" && method == "POST")
                {
                    int hr = NativeWin32.SHEmptyRecycleBin(IntPtr.Zero, null,
                        NativeWin32.SHERB_NOCONFIRMATION | NativeWin32.SHERB_NOPROGRESSUI | NativeWin32.SHERB_NOSOUND);
                    SendJson(stream, 200, new { ok = (hr == 0 || hr == -2147418113), hresult = hr });
                    return;
                }

                if (pathOnly == "/api/relaunch-admin" && method == "POST")
                {
                    try
                    {
                        var psi = new ProcessStartInfo(Application.ExecutablePath)
                        {
                            Arguments = "--force-new",
                            Verb = "runas",
                            UseShellExecute = true
                        };
                        Process.Start(psi);
                        SendJson(stream, 200, new { ok = true, message = "Yönetici izni başlatıldı." });
                        Task.Run(() =>
                        {
                            Thread.Sleep(500);
                            ShutdownServer();
                            Environment.Exit(0);
                        });
                    }
                    catch (Exception ex)
                    {
                        SendJson(stream, 400, new { ok = false, error = "Yönetici izni iptal edildi: " + ex.Message });
                    }
                    return;
                }

                if (pathOnly == "/api/thumb" && method == "GET")
                {
                    string target = query.ContainsKey("path") ? query["path"] : "";
                    string ext = Path.GetExtension(target);
                    if (string.IsNullOrEmpty(target) || !ImageThumbExts.Contains(ext) || !File.Exists(target))
                    {
                        SendResponse(stream, 404, "Not Found", "text/plain", new byte[0]);
                        return;
                    }
                    var fi = new FileInfo(target);
                    if (fi.Length > 25 * 1024 * 1024)
                    {
                        SendResponse(stream, 413, "Too Large", "text/plain", new byte[0]);
                        return;
                    }
                    string mime = MimeTypes.ContainsKey(ext) ? MimeTypes[ext] : "application/octet-stream";
                    SendResponse(stream, 200, "OK", mime, File.ReadAllBytes(target));
                    return;
                }

                SendJson(stream, 404, new { ok = false, error = "Bilinmeyen API uç noktası" });
            }
            catch (Exception ex)
            {
                SendJson(stream, 500, new { ok = false, error = ex.Message });
            }
        }

        // =====================================================================
        // DISK SCANNER, DRIVES, JUNK, EXPLORER & DELETE ENGINE
        // =====================================================================
        private static object GetDrivesInfo()
        {
            var list = new List<object>();
            foreach (DriveInfo d in DriveInfo.GetDrives())
            {
                try
                {
                    if (!d.IsReady) continue;
                    long total = d.TotalSize;
                    long free = d.AvailableFreeSpace;
                    long used = Math.Max(0, total - free);
                    double pct = total > 0 ? Math.Round((double)used / total * 100.0, 2) : 0;
                    list.Add(new
                    {
                        name = d.Name,
                        letter = d.Name.Substring(0, 1),
                        label = string.IsNullOrWhiteSpace(d.VolumeLabel) ? "Yerel Disk" : d.VolumeLabel,
                        format = d.DriveFormat,
                        type = d.DriveType.ToString(),
                        totalBytes = total,
                        freeBytes = free,
                        usedBytes = used,
                        usedPercent = pct
                    });
                }
                catch { }
            }

            long rbSize = 0, rbItems = 0;
            try
            {
                var info = new NativeWin32.SHQUERYRBINFO { cbSize = Marshal.SizeOf(typeof(NativeWin32.SHQUERYRBINFO)) };
                if (NativeWin32.SHQueryRecycleBin(null, ref info) == 0)
                {
                    rbSize = info.i64Size;
                    rbItems = info.i64NumItems;
                }
            }
            catch { }

            return new
            {
                ok = true,
                isAdmin = IsAdministrator(),
                machineName = Environment.MachineName,
                userName = Environment.UserName,
                userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                recycleBin = new { bytes = rbSize, items = rbItems },
                drives = list
            };
        }

        private static object BuildSummaryPayload()
        {
            var s = _scanData;
            if (s == null) return null;
            return new
            {
                rootPath = s.rootPath,
                isAdmin = s.isAdmin,
                elapsedMs = s.elapsedMs,
                totalBytes = s.totalBytes,
                totalFiles = s.totalFiles,
                totalDirs = s.totalDirs,
                accessDeniedCount = s.accessDeniedCount,
                categories = s.categories,
                extensions = s.extensions,
                largestFiles = s.largestFiles,
                largestFolders = s.largestFolders,
                detectedCaches = s.detectedCaches
            };
        }

        private static void StartScanAsync(string rawRoot)
        {
            string rootPath;
            try { rootPath = NormalizeRootPath(rawRoot); }
            catch { BroadcastSse("scan-error", new { error = "Geçersiz yol: " + rawRoot }); return; }

            if (!Directory.Exists(rootPath))
            {
                BroadcastSse("scan-error", new { error = "Dizin bulunamadı: " + rootPath });
                return;
            }

            CancellationTokenSource cts;
            lock (ScanLock)
            {
                if (_scanCts != null) { try { _scanCts.Cancel(); } catch { } }
                cts = new CancellationTokenSource();
                _scanCts = cts;
                _isScanning = true;
                _activeScanRoot = rootPath;
            }

            BroadcastSse("scan-start", new { rootPath = rootPath });

            Task.Run(() =>
            {
                var token = cts.Token;
                Stopwatch sw = Stopwatch.StartNew();
                _scannedFiles = 0;
                _scannedDirs = 0;
                _scannedBytes = 0;
                _accessDeniedCount = 0;
                _currentScanPath = rootPath;

                var catBytes = new ConcurrentDictionary<string, long>();
                var catCounts = new ConcurrentDictionary<string, long>();
                var extBytes = new ConcurrentDictionary<string, long>(StringComparer.OrdinalIgnoreCase);
                var extCounts = new ConcurrentDictionary<string, long>(StringComparer.OrdinalIgnoreCase);

                bool done = false;
                var progressTask = Task.Run(() =>
                {
                    while (!done && !token.IsCancellationRequested)
                    {
                        Thread.Sleep(180);
                        if (done || token.IsCancellationRequested) break;
                        var prog = new
                        {
                            type = "progress",
                            rootPath = rootPath,
                            files = Interlocked.Read(ref _scannedFiles),
                            dirs = Interlocked.Read(ref _scannedDirs),
                            bytes = Interlocked.Read(ref _scannedBytes),
                            denied = Interlocked.Read(ref _accessDeniedCount),
                            currentPath = _currentScanPath,
                            elapsedMs = sw.ElapsedMilliseconds
                        };
                        _lastProgress = prog;
                        BroadcastSse("scan-progress", prog);
                    }
                });

                try
                {
                    var root = new DirNode
                    {
                        Name = rootPath.Length <= 3 ? rootPath : Path.GetFileName(rootPath),
                        FullPath = rootPath
                    };

                    ScanDirectory(root, catBytes, catCounts, extBytes, extCounts, 0, token);
                    if (token.IsCancellationRequested)
                    {
                        done = true;
                        _isScanning = false;
                        _lastProgress = null;
                        BroadcastSse("scan-cancelled", new { rootPath = rootPath });
                        return;
                    }

                    ComputeTotals(root);
                    done = true;
                    try { progressTask.Wait(400); } catch { }

                    var topFiles = new List<FileEntry>(1024);
                    var topFolders = new List<DirNode>(1024);
                    CollectTopItems(root, topFiles, topFolders, 0);

                    var largestFiles = topFiles
                        .OrderByDescending(f => f.Size)
                        .Take(400)
                        .Select(f => new Dictionary<string, object>
                        {
                            { "name", f.Name },
                            { "path", f.FullPath },
                            { "parent", Path.GetDirectoryName(f.FullPath) ?? rootPath },
                            { "size", f.Size },
                            { "ext", f.Ext },
                            { "category", f.Category },
                            { "modifiedMs", f.LastWriteMs },
                            { "isHidden", f.IsHidden },
                            { "isSystem", f.IsSystem }
                        })
                        .ToList();

                    var largestFolders = topFolders
                        .OrderByDescending(d => d.TotalSize)
                        .Take(250)
                        .Select(d => new Dictionary<string, object>
                        {
                            { "name", d.Name },
                            { "path", d.FullPath },
                            { "parent", Path.GetDirectoryName(d.FullPath) ?? rootPath },
                            { "size", d.TotalSize },
                            { "fileCount", d.TotalFileCount },
                            { "dirCount", d.TotalDirCount },
                            { "modifiedMs", d.LastWriteMs },
                            { "isHidden", d.IsHidden },
                            { "isSystem", d.IsSystem }
                        })
                        .ToList();

                    var dirMap = new ConcurrentDictionary<string, CachedDirDto>(StringComparer.OrdinalIgnoreCase);
                    FlattenDirMap(root, dirMap);

                    var topExts = extBytes
                        .OrderByDescending(kv => kv.Value)
                        .Take(25)
                        .Select(kv => (object)new
                        {
                            ext = string.IsNullOrEmpty(kv.Key) ? "(uzantısız)" : kv.Key,
                            bytes = kv.Value,
                            count = extCounts.ContainsKey(kv.Key) ? extCounts[kv.Key] : 0
                        })
                        .ToList();

                    var categories = new Dictionary<string, object>();
                    foreach (var c in new[] { "video", "image", "audio", "document", "archive", "app", "code", "other" })
                    {
                        categories[c] = new
                        {
                            bytes = catBytes.ContainsKey(c) ? catBytes[c] : 0,
                            count = catCounts.ContainsKey(c) ? catCounts[c] : 0
                        };
                    }

                    var detectedCaches = new List<Dictionary<string, object>>();
                    CollectNotableFolders(root, detectedCaches);
                    detectedCaches = detectedCaches
                        .OrderByDescending(x => Convert.ToInt64(x["size"]))
                        .Take(120)
                        .ToList();

                    sw.Stop();

                    _scanData = new ScanState
                    {
                        rootPath = rootPath,
                        isAdmin = IsAdministrator(),
                        elapsedMs = sw.ElapsedMilliseconds,
                        totalBytes = root.TotalSize,
                        totalFiles = root.TotalFileCount,
                        totalDirs = root.TotalDirCount,
                        accessDeniedCount = Interlocked.Read(ref _accessDeniedCount),
                        categories = categories,
                        extensions = topExts,
                        largestFiles = largestFiles,
                        largestFolders = largestFolders,
                        detectedCaches = detectedCaches,
                        tree = dirMap
                    };

                    _isScanning = false;
                    _lastProgress = null;
                    BroadcastSse("scan-done", BuildSummaryPayload());
                }
                catch (Exception ex)
                {
                    done = true;
                    _isScanning = false;
                    _lastProgress = null;
                    BroadcastSse("scan-error", new { error = ex.Message });
                }
            });
        }

        private static void ScanDirectory(
            DirNode node,
            ConcurrentDictionary<string, long> catBytes,
            ConcurrentDictionary<string, long> catCounts,
            ConcurrentDictionary<string, long> extBytes,
            ConcurrentDictionary<string, long> extCounts,
            int depth,
            CancellationToken token)
        {
            if (token.IsCancellationRequested) return;
            Interlocked.Increment(ref _scannedDirs);
            if ((Interlocked.Read(ref _scannedDirs) & 63) == 0) _currentScanPath = node.FullPath;

            string searchPattern = ToExtendedPath(node.FullPath);
            if (!searchPattern.EndsWith(@"\")) searchPattern += @"\";
            searchPattern += "*";

            NativeWin32.WIN32_FIND_DATAW findData;
            IntPtr hFind = NativeWin32.FindFirstFileExW(
                searchPattern,
                NativeWin32.FINDEX_INFO_LEVELS.FindExInfoBasic,
                out findData,
                NativeWin32.FINDEX_SEARCH_OPS.FindExSearchNameMatch,
                IntPtr.Zero,
                NativeWin32.FIND_FIRST_EX_LARGE_FETCH);

            if (hFind == NativeWin32.INVALID_HANDLE_VALUE)
            {
                if (Marshal.GetLastWin32Error() == 5)
                {
                    node.AccessDenied = true;
                    Interlocked.Increment(ref _accessDeniedCount);
                }
                return;
            }

            var subDirs = new List<DirNode>();
            var files = new List<FileEntry>();
            long localBytes = 0, localFiles = 0;

            try
            {
                do
                {
                    string name = findData.cFileName;
                    if (name == "." || name == "..") continue;

                    FileAttributes attrs = findData.dwFileAttributes;
                    bool isReparse = (attrs & FileAttributes.ReparsePoint) != 0;
                    bool isDir = (attrs & FileAttributes.Directory) != 0;
                    bool isHidden = (attrs & FileAttributes.Hidden) != 0;
                    bool isSystem = (attrs & FileAttributes.System) != 0;

                    string childPath = node.FullPath.EndsWith(@"\") ? node.FullPath + name : node.FullPath + @"\" + name;

                    if (isDir)
                    {
                        if (isReparse) continue;
                        subDirs.Add(new DirNode
                        {
                            Name = name,
                            FullPath = childPath,
                            LastWriteMs = NativeWin32.FileTimeToUnixMs(findData.ftLastWriteTime),
                            IsHidden = isHidden,
                            IsSystem = isSystem
                        });
                    }
                    else
                    {
                        long size = (((long)findData.nFileSizeHigh) << 32) | findData.nFileSizeLow;
                        if (size < 0) size = 0;
                        string ext = "";
                        int dotIdx = name.LastIndexOf('.');
                        if (dotIdx > 0 && dotIdx < name.Length - 1)
                        {
                            ext = name.Substring(dotIdx).ToLowerInvariant();
                            if (ext.Length > 14) ext = "";
                        }
                        string cat = ClassifyExt(ext);
                        files.Add(new FileEntry
                        {
                            Name = name,
                            FullPath = childPath,
                            Size = size,
                            LastWriteMs = NativeWin32.FileTimeToUnixMs(findData.ftLastWriteTime),
                            Ext = ext,
                            Category = cat,
                            IsHidden = isHidden,
                            IsSystem = isSystem
                        });
                        localBytes += size;
                        localFiles++;
                        catBytes.AddOrUpdate(cat, size, (k, v) => v + size);
                        catCounts.AddOrUpdate(cat, 1, (k, v) => v + 1);
                        extBytes.AddOrUpdate(ext, size, (k, v) => v + size);
                        extCounts.AddOrUpdate(ext, 1, (k, v) => v + 1);
                    }
                }
                while (NativeWin32.FindNextFileW(hFind, out findData));
            }
            finally { NativeWin32.FindClose(hFind); }

            node.OwnFilesSize = localBytes;
            node.OwnFileCount = localFiles;
            node.Files = files;
            node.SubDirs = subDirs;

            if (localFiles > 0) Interlocked.Add(ref _scannedFiles, localFiles);
            if (localBytes > 0) Interlocked.Add(ref _scannedBytes, localBytes);
            if (subDirs.Count == 0 || token.IsCancellationRequested) return;

            if (depth <= 1 && subDirs.Count > 1)
            {
                var opts = new ParallelOptions { MaxDegreeOfParallelism = Math.Min(Environment.ProcessorCount * 2, 12) };
                Parallel.ForEach(subDirs, opts, sub => ScanDirectory(sub, catBytes, catCounts, extBytes, extCounts, depth + 1, token));
            }
            else
            {
                for (int i = 0; i < subDirs.Count; i++)
                {
                    if (token.IsCancellationRequested) break;
                    ScanDirectory(subDirs[i], catBytes, catCounts, extBytes, extCounts, depth + 1, token);
                }
            }
        }

        private static void ComputeTotals(DirNode node)
        {
            long totalSize = node.OwnFilesSize;
            long totalFiles = node.OwnFileCount;
            long totalDirs = node.SubDirs.Count;
            for (int i = 0; i < node.SubDirs.Count; i++)
            {
                var sub = node.SubDirs[i];
                ComputeTotals(sub);
                totalSize += sub.TotalSize;
                totalFiles += sub.TotalFileCount;
                totalDirs += sub.TotalDirCount;
            }
            node.TotalSize = totalSize;
            node.TotalFileCount = totalFiles;
            node.TotalDirCount = totalDirs;
        }

        private static void CollectTopItems(DirNode node, List<FileEntry> topFiles, List<DirNode> topFolders, int depth)
        {
            if (depth > 0 && node.TotalSize >= 50 * 1024 * 1024) topFolders.Add(node);
            for (int i = 0; i < node.Files.Count; i++)
                if (node.Files[i].Size >= 10 * 1024 * 1024) topFiles.Add(node.Files[i]);
            for (int i = 0; i < node.SubDirs.Count; i++)
                CollectTopItems(node.SubDirs[i], topFiles, topFolders, depth + 1);
        }

        private static void CollectNotableFolders(DirNode node, List<Dictionary<string, object>> found)
        {
            string lower = node.Name.ToLowerInvariant();
            string reason = null;
            string safety = "safe";
            if (node.TotalSize >= 20 * 1024 * 1024)
            {
                if (lower == "node_modules") { reason = "Node.js paket klasörü (npm install ile geri yüklenebilir)"; safety = "safe"; }
                else if (lower == "temp" || lower == "tmp") { reason = "Geçici (Temp) dosyalar"; safety = "safe"; }
                else if (lower == "cache" || lower == "cache2" || lower == "code cache" || lower == "gpucache" || lower == ".cache") { reason = "Uygulama önbellek klasörü"; safety = "safe"; }
                else if (lower == "__pycache__" || lower == ".venv" || lower == "venv") { reason = "Python önbellek / sanal ortam"; safety = "caution"; }
                else if (lower == "dist" || lower == "build" || lower == ".next" || lower == "target") { reason = "Derleme (build) çıktısı"; safety = "caution"; }
                else if (lower == "downloads") { reason = "İndirilenler klasörü"; safety = "review"; }
                else if (lower == "crashdumps" || lower == "crashpad" || lower == "minidump") { reason = "Çökme döküm (dump) dosyaları"; safety = "safe"; }
                else if (lower == "softwaredistribution" || lower == "deliveryoptimization") { reason = "Windows güncelleme önbelleği"; safety = "caution"; }
            }
            if (reason != null)
            {
                found.Add(new Dictionary<string, object>
                {
                    { "name", node.Name },
                    { "path", node.FullPath },
                    { "size", node.TotalSize },
                    { "fileCount", node.TotalFileCount },
                    { "reason", reason },
                    { "safety", safety }
                });
                if (lower == "node_modules") return;
            }
            for (int i = 0; i < node.SubDirs.Count; i++)
                CollectNotableFolders(node.SubDirs[i], found);
        }

        private static void FlattenDirMap(DirNode node, ConcurrentDictionary<string, CachedDirDto> dirMap)
        {
            var children = new List<Dictionary<string, object>>(node.SubDirs.Count + Math.Min(node.Files.Count, 400));
            var sortedDirs = node.SubDirs.OrderByDescending(d => d.TotalSize).ToList();
            foreach (var d in sortedDirs)
            {
                children.Add(new Dictionary<string, object>
                {
                    { "isDir", true },
                    { "name", d.Name },
                    { "path", d.FullPath },
                    { "size", d.TotalSize },
                    { "fileCount", d.TotalFileCount },
                    { "dirCount", d.TotalDirCount },
                    { "modifiedMs", d.LastWriteMs },
                    { "isHidden", d.IsHidden },
                    { "isSystem", d.IsSystem },
                    { "accessDenied", d.AccessDenied }
                });
            }
            foreach (var f in node.Files.OrderByDescending(f => f.Size).Take(400))
            {
                children.Add(new Dictionary<string, object>
                {
                    { "isDir", false },
                    { "name", f.Name },
                    { "path", f.FullPath },
                    { "size", f.Size },
                    { "ext", f.Ext },
                    { "category", f.Category },
                    { "modifiedMs", f.LastWriteMs },
                    { "isHidden", f.IsHidden },
                    { "isSystem", f.IsSystem }
                });
            }

            dirMap[NormalizePathKey(node.FullPath)] = new CachedDirDto
            {
                name = node.Name,
                path = node.FullPath,
                size = node.TotalSize,
                fileCount = node.TotalFileCount,
                dirCount = node.TotalDirCount,
                ownFileCount = node.OwnFileCount,
                truncatedFiles = node.Files.Count > 400 ? node.Files.Count - 400 : 0,
                accessDenied = node.AccessDenied,
                children = children
            };

            foreach (var d in sortedDirs)
            {
                if ((d.TotalSize >= 128 * 1024 || d.FullPath.Length < 80) && (d.TotalSize >= 256 * 1024 || d.SubDirs.Count > 0 || d.Files.Count > 0))
                    FlattenDirMap(d, dirMap);
            }
        }

        private static List<Dictionary<string, object>> SearchScanTree(string query, string category, long minBytes)
        {
            var results = new List<Dictionary<string, object>>();
            var s = _scanData;
            if (s == null || s.tree == null) return results;

            string q = (query ?? "").Trim().ToLowerInvariant();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var node in s.tree.Values)
            {
                if (node.children == null) continue;
                foreach (var child in node.children)
                {
                    long sz = Convert.ToInt64(child["size"]);
                    if (minBytes > 0 && sz < minBytes) continue;
                    bool isDir = Convert.ToBoolean(child["isDir"]);

                    if (!string.IsNullOrEmpty(category) && category != "all")
                    {
                        if (category == "folders" && !isDir) continue;
                        if (category == "files" && isDir) continue;
                        if (category != "folders" && category != "files")
                        {
                            string c = child.ContainsKey("category") ? Convert.ToString(child["category"]) : "";
                            if (isDir || !string.Equals(c, category, StringComparison.OrdinalIgnoreCase)) continue;
                        }
                    }

                    string path = Convert.ToString(child["path"]);
                    if (!string.IsNullOrEmpty(q))
                    {
                        string name = Convert.ToString(child["name"]);
                        if (name.ToLowerInvariant().IndexOf(q, StringComparison.Ordinal) < 0 &&
                            path.ToLowerInvariant().IndexOf(q, StringComparison.Ordinal) < 0)
                            continue;
                    }

                    if (!seen.Add(path)) continue;
                    results.Add(child);
                    if (results.Count >= 1500) break;
                }
                if (results.Count >= 1500) break;
            }

            return results.OrderByDescending(x => Convert.ToInt64(x["size"])).Take(350).ToList();
        }

        private static long QuickDirSize(string dir)
        {
            long total = 0;
            try
            {
                var stack = new Stack<string>();
                stack.Push(dir);
                while (stack.Count > 0)
                {
                    string cur = stack.Pop();
                    string pattern = ToExtendedPath(cur).TrimEnd('\\') + @"\*";
                    NativeWin32.WIN32_FIND_DATAW fd;
                    IntPtr h = NativeWin32.FindFirstFileExW(pattern, NativeWin32.FINDEX_INFO_LEVELS.FindExInfoBasic, out fd, NativeWin32.FINDEX_SEARCH_OPS.FindExSearchNameMatch, IntPtr.Zero, NativeWin32.FIND_FIRST_EX_LARGE_FETCH);
                    if (h == NativeWin32.INVALID_HANDLE_VALUE) continue;
                    try
                    {
                        do
                        {
                            if (fd.cFileName == "." || fd.cFileName == "..") continue;
                            if ((fd.dwFileAttributes & FileAttributes.ReparsePoint) != 0) continue;
                            if ((fd.dwFileAttributes & FileAttributes.Directory) != 0)
                                stack.Push(cur.TrimEnd('\\') + @"\" + fd.cFileName);
                            else
                                total += (((long)fd.nFileSizeHigh) << 32) | fd.nFileSizeLow;
                        } while (NativeWin32.FindNextFileW(h, out fd));
                    }
                    finally { NativeWin32.FindClose(h); }
                }
            }
            catch { }
            return total;
        }

        private static object GetSmartJunk()
        {
            var items = new List<object>();
            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string roamingApp = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

            var candidates = new[]
            {
                new { id = "user-temp", title = "Kullanıcı Geçici Dosyaları (%TEMP%)", path = Path.GetTempPath().TrimEnd('\\'), desc = "Uygulamaların oluşturduğu geçici dosyalar. Güvenle temizlenebilir.", safety = "safe", category = "temp" },
                new { id = "win-temp", title = "Windows Geçici Klasörü", path = Path.Combine(winDir, "Temp"), desc = "Sistem geçici dosyaları. Yönetici izni gerekebilir.", safety = "safe", category = "temp" },
                new { id = "downloads", title = "İndirilenler (Downloads)", path = Path.Combine(userProfile, "Downloads"), desc = "İndirdiğiniz eski kurulum (.exe/.iso/.zip) dosyaları burada birikir.", safety = "review", category = "user" },
                new { id = "npm-cache", title = "NPM Paket Önbelleği", path = Path.Combine(localApp, "npm-cache"), desc = "Node.js npm indirme önbelleği. Yeniden indirilebilir.", safety = "safe", category = "dev" },
                new { id = "pip-cache", title = "Python Pip Önbelleği", path = Path.Combine(localApp, "pip", "Cache"), desc = "Python paket indirme önbelleği.", safety = "safe", category = "dev" },
                new { id = "nuget-cache", title = "NuGet Paket Önbelleği", path = Path.Combine(userProfile, ".nuget", "packages"), desc = ".NET geliştirme paket önbelleği.", safety = "caution", category = "dev" },
                new { id = "crash-dumps", title = "Uygulama Çökme Dökümleri (CrashDumps)", path = Path.Combine(localApp, "CrashDumps"), desc = "Hata ayıklama .dmp dosyaları. Güvenle silinebilir.", safety = "safe", category = "temp" },
                new { id = "win-update", title = "Windows Update İndirme Önbelleği", path = Path.Combine(winDir, "SoftwareDistribution", "Download"), desc = "Kurulmuş Windows güncellemelerinin eski kurulum paketleri.", safety = "caution", category = "system" },
                new { id = "chrome-cache", title = "Chrome Önbelleği", path = Path.Combine(localApp, @"Google\Chrome\User Data\Default\Cache"), desc = "Tarayıcı web önbelleği.", safety = "safe", category = "browser" },
                new { id = "edge-cache", title = "Edge Önbelleği", path = Path.Combine(localApp, @"Microsoft\Edge\User Data\Default\Cache"), desc = "Tarayıcı web önbelleği.", safety = "safe", category = "browser" },
                new { id = "d3d-cache", title = "DirectX / Shader Önbelleği", path = Path.Combine(localApp, "D3DSCache"), desc = "GPU shader önbelleği (oyunlar gerektiğinde yeniden oluşturur).", safety = "safe", category = "temp" },
                new { id = "vscode-cache", title = "VS Code Önbelleği", path = Path.Combine(roamingApp, @"Code\CachedData"), desc = "VS Code eski derleme önbelleği.", safety = "safe", category = "dev" }
            };

            Parallel.ForEach(candidates, c =>
            {
                if (!Directory.Exists(c.path)) return;
                long sz = QuickDirSize(c.path);
                lock (items)
                {
                    items.Add(new { id = c.id, title = c.title, path = c.path, desc = c.desc, safety = c.safety, category = c.category, bytes = sz });
                }
            });

            long rbSize = 0, rbItems = 0;
            try
            {
                var info = new NativeWin32.SHQUERYRBINFO { cbSize = Marshal.SizeOf(typeof(NativeWin32.SHQUERYRBINFO)) };
                if (NativeWin32.SHQueryRecycleBin(null, ref info) == 0) { rbSize = info.i64Size; rbItems = info.i64NumItems; }
            }
            catch { }

            items.Add(new
            {
                id = "recycle-bin",
                title = "Geri Dönüşüm Kutusu (" + rbItems + " öğe)",
                path = "shell:RecycleBinFolder",
                desc = "Silinmiş ama hâlâ diskte yer kaplayan dosyalar. Boşaltarak anında yer açın.",
                safety = "safe",
                category = "recycle",
                bytes = rbSize,
                itemCount = rbItems,
                isRecycleBin = true
            });

            return new
            {
                ok = true,
                items = items.OrderByDescending(x => (long)x.GetType().GetProperty("bytes").GetValue(x, null)).ToList()
            };
        }

        private static object ListDirLive(string rawPath)
        {
            string fullPath = NormalizeRootPath(rawPath);
            if (!Directory.Exists(fullPath)) return new { ok = false, error = "Klasör bulunamadı: " + fullPath };

            var children = new List<Dictionary<string, object>>();
            long totalSize = 0, fileCount = 0, dirCount = 0;
            string pattern = ToExtendedPath(fullPath).TrimEnd('\\') + @"\*";
            NativeWin32.WIN32_FIND_DATAW fd;
            IntPtr h = NativeWin32.FindFirstFileExW(pattern, NativeWin32.FINDEX_INFO_LEVELS.FindExInfoBasic, out fd, NativeWin32.FINDEX_SEARCH_OPS.FindExSearchNameMatch, IntPtr.Zero, NativeWin32.FIND_FIRST_EX_LARGE_FETCH);
            if (h != NativeWin32.INVALID_HANDLE_VALUE)
            {
                try
                {
                    do
                    {
                        string name = fd.cFileName;
                        if (name == "." || name == "..") continue;
                        bool isReparse = (fd.dwFileAttributes & FileAttributes.ReparsePoint) != 0;
                        bool isDir = (fd.dwFileAttributes & FileAttributes.Directory) != 0;
                        if (isDir && isReparse) continue;

                        string childPath = fullPath.EndsWith(@"\") ? fullPath + name : fullPath + @"\" + name;
                        long modMs = NativeWin32.FileTimeToUnixMs(fd.ftLastWriteTime);
                        if (isDir)
                        {
                            long sz = QuickDirSize(childPath);
                            totalSize += sz; dirCount++;
                            children.Add(new Dictionary<string, object>
                            {
                                { "isDir", true }, { "name", name }, { "path", childPath }, { "size", sz },
                                { "fileCount", 0L }, { "dirCount", 0L }, { "modifiedMs", modMs }
                            });
                        }
                        else
                        {
                            long sz = (((long)fd.nFileSizeHigh) << 32) | fd.nFileSizeLow;
                            if (sz < 0) sz = 0;
                            string ext = "";
                            int dotIdx = name.LastIndexOf('.');
                            if (dotIdx > 0 && dotIdx < name.Length - 1) ext = name.Substring(dotIdx).ToLowerInvariant();
                            totalSize += sz; fileCount++;
                            children.Add(new Dictionary<string, object>
                            {
                                { "isDir", false }, { "name", name }, { "path", childPath }, { "size", sz },
                                { "ext", ext }, { "category", ClassifyExt(ext) }, { "modifiedMs", modMs }
                            });
                        }
                    } while (NativeWin32.FindNextFileW(h, out fd));
                }
                finally { NativeWin32.FindClose(h); }
            }

            children = children.OrderByDescending(x => Convert.ToInt64(x["size"])).ToList();
            return new
            {
                ok = true,
                cached = false,
                node = new CachedDirDto
                {
                    name = fullPath.Length <= 3 ? fullPath : Path.GetFileName(fullPath),
                    path = fullPath,
                    size = totalSize,
                    fileCount = fileCount,
                    dirCount = dirCount,
                    children = children
                }
            };
        }

        private static object OpenInExplorer(string rawPath, bool openDirectly)
        {
            string fullPath = (rawPath ?? "").Trim().Trim('"');
            if (string.IsNullOrEmpty(fullPath)) return new { ok = false, error = "Geçersiz yol" };

            if (openDirectly && Directory.Exists(fullPath))
                Process.Start("explorer.exe", "\"" + fullPath + "\"");
            else if (File.Exists(fullPath) || Directory.Exists(fullPath))
                Process.Start("explorer.exe", "/select,\"" + fullPath + "\"");
            else
            {
                string parent = Path.GetDirectoryName(fullPath);
                if (!string.IsNullOrEmpty(parent) && Directory.Exists(parent))
                    Process.Start("explorer.exe", "\"" + parent + "\"");
                else
                    return new { ok = false, error = "Konum bulunamadı: " + fullPath };
            }
            return new { ok = true, path = fullPath };
        }

        private static object PickFolderSta()
        {
            string selected = "";
            bool cancelled = true;
            var t = new Thread(() =>
            {
                using (var form = new Form { TopMost = true, ShowInTaskbar = false, Opacity = 0, Width = 1, Height = 1 })
                {
                    form.Show();
                    using (var dlg = new FolderBrowserDialog())
                    {
                        dlg.Description = "RED Pc Stroge — Taranacak klasörü seçin";
                        dlg.ShowNewFolderButton = false;
                        if (dlg.ShowDialog(form) == DialogResult.OK && !string.IsNullOrEmpty(dlg.SelectedPath))
                        {
                            selected = dlg.SelectedPath;
                            cancelled = false;
                        }
                    }
                }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            t.Join();
            return new { ok = true, cancelled = cancelled, path = selected };
        }

        private static object DeletePaths(string[] paths, bool toRecycleBin)
        {
            var results = new List<Dictionary<string, object>>();
            long freedTotal = 0;

            foreach (string rawPath in paths)
            {
                string fullPath = (rawPath ?? "").Trim().Trim('"');
                if (string.IsNullOrEmpty(fullPath)) continue;

                string norm = fullPath.TrimEnd('\\').ToLowerInvariant();
                if (norm.Length <= 2 || norm == @"c:\windows" || norm == @"c:\users" || norm == @"c:\program files" || norm == @"c:\program files (x86)")
                {
                    results.Add(new Dictionary<string, object> { { "path", fullPath }, { "ok", false }, { "error", "Kritik Windows sistem dizini silinemez." } });
                    continue;
                }

                try
                {
                    bool isDir = Directory.Exists(fullPath);
                    bool isFile = !isDir && File.Exists(fullPath);
                    if (!isDir && !isFile)
                    {
                        results.Add(new Dictionary<string, object> { { "path", fullPath }, { "ok", false }, { "error", "Öğe bulunamadı." } });
                        continue;
                    }

                    long itemBytes = isFile ? new FileInfo(fullPath).Length : QuickDirSize(fullPath);
                    if (toRecycleBin)
                    {
                        if (isDir) FileSystem.DeleteDirectory(fullPath, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin, UICancelOption.ThrowException);
                        else FileSystem.DeleteFile(fullPath, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin, UICancelOption.ThrowException);
                    }
                    else
                    {
                        if (isDir) ForceDeleteDirectory(fullPath);
                        else
                        {
                            try { File.SetAttributes(fullPath, FileAttributes.Normal); } catch { }
                            File.Delete(fullPath);
                        }
                    }

                    freedTotal += itemBytes;
                    RemovePathFromScanCache(fullPath, itemBytes);
                    results.Add(new Dictionary<string, object> { { "path", fullPath }, { "ok", true }, { "freedBytes", itemBytes }, { "recycled", toRecycleBin } });
                }
                catch (Exception ex)
                {
                    results.Add(new Dictionary<string, object> { { "path", fullPath }, { "ok", false }, { "error", ex.Message } });
                }
            }

            return new { ok = true, freedBytes = freedTotal, results = results };
        }

        private static void RemovePathFromScanCache(string deletedPath, long freedBytes)
        {
            var s = _scanData;
            if (s == null) return;
            string delKey = NormalizePathKey(deletedPath);

            if (s.largestFiles != null)
                s.largestFiles = s.largestFiles.Where(f => { string k = NormalizePathKey(Convert.ToString(f["path"])); return k != delKey && !k.StartsWith(delKey + @"\"); }).ToList();
            if (s.largestFolders != null)
                s.largestFolders = s.largestFolders.Where(d => { string k = NormalizePathKey(Convert.ToString(d["path"])); return k != delKey && !k.StartsWith(delKey + @"\"); }).ToList();
            if (s.detectedCaches != null)
                s.detectedCaches = s.detectedCaches.Where(c => { string k = NormalizePathKey(Convert.ToString(c["path"])); return k != delKey && !k.StartsWith(delKey + @"\"); }).ToList();

            if (s.tree != null)
            {
                foreach (string k in s.tree.Keys.ToList())
                {
                    if (k == delKey || k.StartsWith(delKey + @"\"))
                    {
                        CachedDirDto removed;
                        s.tree.TryRemove(k, out removed);
                    }
                }

                string parentPath = Path.GetDirectoryName(deletedPath);
                CachedDirDto parentNode;
                if (!string.IsNullOrEmpty(parentPath) && s.tree.TryGetValue(NormalizePathKey(parentPath), out parentNode) && parentNode.children != null)
                {
                    parentNode.children = parentNode.children.Where(c => NormalizePathKey(Convert.ToString(c["path"])) != delKey).ToList();
                }

                string cur = parentPath;
                var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                while (!string.IsNullOrEmpty(cur) && visited.Add(cur))
                {
                    CachedDirDto anc;
                    if (s.tree.TryGetValue(NormalizePathKey(cur), out anc))
                        anc.size = Math.Max(0, anc.size - freedBytes);
                    string next = Path.GetDirectoryName(cur);
                    if (string.IsNullOrEmpty(next) || next == cur) break;
                    CachedDirDto nextNode;
                    if (s.tree.TryGetValue(NormalizePathKey(next), out nextNode) && nextNode.children != null)
                    {
                        string curKey = NormalizePathKey(cur);
                        var childRef = nextNode.children.FirstOrDefault(c => NormalizePathKey(Convert.ToString(c["path"])) == curKey);
                        if (childRef != null) childRef["size"] = Math.Max(0, Convert.ToInt64(childRef["size"]) - freedBytes);
                    }
                    cur = next;
                }
            }

            s.totalBytes = Math.Max(0, s.totalBytes - freedBytes);
        }

        private static object CleanFolderContents(string rawPath)
        {
            string fullPath = (rawPath ?? "").Trim().Trim('"');
            if (string.IsNullOrEmpty(fullPath) || !Directory.Exists(fullPath))
                return new { ok = false, error = "Klasör bulunamadı: " + fullPath };

            string norm = fullPath.TrimEnd('\\').ToLowerInvariant();
            if (norm.Length <= 2 || norm == @"c:\windows" || norm == @"c:\users" || norm == @"c:\program files" || norm == @"c:\program files (x86)")
                return new { ok = false, error = "Kritik sistem dizini temizlenemez." };

            long freed = 0; int deleted = 0; int skipped = 0;
            foreach (string file in Directory.EnumerateFiles(fullPath))
            {
                try
                {
                    long sz = new FileInfo(file).Length;
                    try { File.SetAttributes(file, FileAttributes.Normal); } catch { }
                    File.Delete(file);
                    freed += sz; deleted++;
                }
                catch { skipped++; }
            }
            foreach (string dir in Directory.EnumerateDirectories(fullPath))
            {
                try
                {
                    long sz = QuickDirSize(dir);
                    ForceDeleteDirectory(dir);
                    freed += sz; deleted++;
                }
                catch { skipped++; }
            }

            if (_scanData != null && _scanData.tree != null && freed > 0)
            {
                CachedDirDto node;
                if (_scanData.tree.TryGetValue(NormalizePathKey(fullPath), out node))
                {
                    node.size = Math.Max(0, node.size - freed);
                    node.children = new List<Dictionary<string, object>>();
                }
            }

            return new { ok = true, path = fullPath, freedBytes = freed, deletedCount = deleted, skippedLocked = skipped };
        }

        private static void ForceDeleteDirectory(string path)
        {
            var di = new DirectoryInfo(path);
            foreach (var file in di.EnumerateFiles("*", System.IO.SearchOption.AllDirectories))
                try { file.Attributes = FileAttributes.Normal; } catch { }
            foreach (var dir in di.EnumerateDirectories("*", System.IO.SearchOption.AllDirectories))
                try { dir.Attributes = FileAttributes.Normal; } catch { }
            try { di.Attributes = FileAttributes.Normal; } catch { }
            Directory.Delete(path, true);
        }
    }
}
