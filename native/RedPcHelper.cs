using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Microsoft.VisualBasic.FileIO;

namespace RedPcHelper
{
    internal static class NativeWin32
    {
        public static readonly IntPtr INVALID_HANDLE_VALUE = new IntPtr(-1);
        public const int FIND_FIRST_EX_LARGE_FETCH = 2;

        public enum FINDEX_INFO_LEVELS
        {
            FindExInfoStandard = 0,
            FindExInfoBasic = 1
        }

        public enum FINDEX_SEARCH_OPS
        {
            FindExSearchNameMatch = 0
        }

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
            catch
            {
                return 0;
            }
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

    internal static class Program
    {
        private static readonly JavaScriptSerializer Json = new JavaScriptSerializer
        {
            MaxJsonLength = int.MaxValue,
            RecursionLimit = 512
        };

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
                {
                    WindowsPrincipal principal = new WindowsPrincipal(id);
                    return principal.IsInRole(WindowsBuiltInRole.Administrator);
                }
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
            p = (p ?? "").Trim().Trim('"');
            if (p.Length == 2 && p[1] == ':') p += @"\";
            if (p.Length > 3 && p.EndsWith(@"\")) p = p.TrimEnd('\\');
            return Path.GetFullPath(p);
        }

        [STAThread]
        private static int Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;
            Console.InputEncoding = Encoding.UTF8;

            if (args.Length == 0)
            {
                WriteJson(new { ok = false, error = "Missing command" });
                return 1;
            }

            string cmd = args[0].ToLowerInvariant();
            try
            {
                switch (cmd)
                {
                    case "drives":
                        return CmdDrives();
                    case "scan":
                        if (args.Length < 3)
                        {
                            WriteJson(new { ok = false, error = "Usage: scan <rootPath> <outputJsonPath>" });
                            return 1;
                        }
                        return CmdScan(args[1], args[2]);
                    case "recycle":
                        return CmdDelete(args.Skip(1).ToArray(), true);
                    case "delete":
                        return CmdDelete(args.Skip(1).ToArray(), false);
                    case "empty-recycle":
                        return CmdEmptyRecycleBin();
                    case "explorer":
                        if (args.Length < 2) return 1;
                        return CmdExplorer(args[1], args.Length > 2 && args[2] == "--open");
                    case "open-file":
                        if (args.Length < 2) return 1;
                        return CmdOpenFile(args[1]);
                    case "pick-folder":
                        return CmdPickFolder();
                    case "smart-junk":
                        return CmdSmartJunk();
                    case "clean-contents":
                        if (args.Length < 2) return 1;
                        return CmdCleanContents(args[1]);
                    case "list-dir":
                        if (args.Length < 2) return 1;
                        return CmdListDir(args[1]);
                    default:
                        WriteJson(new { ok = false, error = "Unknown command: " + cmd });
                        return 1;
                }
            }
            catch (Exception ex)
            {
                WriteJson(new { ok = false, error = ex.Message });
                return 1;
            }
        }

        private static void WriteJson(object obj)
        {
            Console.WriteLine(Json.Serialize(obj));
        }

        private static int CmdDrives()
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

            long rbSize = 0;
            long rbItems = 0;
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

            WriteJson(new
            {
                ok = true,
                isAdmin = IsAdministrator(),
                machineName = Environment.MachineName,
                userName = Environment.UserName,
                userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                recycleBin = new { bytes = rbSize, items = rbItems },
                drives = list
            });
            return 0;
        }

        private static long _scannedFiles = 0;
        private static long _scannedDirs = 0;
        private static long _scannedBytes = 0;
        private static long _accessDeniedCount = 0;
        private static volatile string _currentPath = "";

        private static int CmdScan(string rawRoot, string outputJsonPath)
        {
            string rootPath = NormalizeRootPath(rawRoot);
            if (!Directory.Exists(rootPath))
            {
                WriteJson(new { ok = false, error = "Dizin bulunamadı: " + rootPath });
                return 1;
            }

            Stopwatch sw = Stopwatch.StartNew();
            _scannedFiles = 0;
            _scannedDirs = 0;
            _scannedBytes = 0;
            _accessDeniedCount = 0;
            _currentPath = rootPath;

            var catBytes = new ConcurrentDictionary<string, long>();
            var catCounts = new ConcurrentDictionary<string, long>();
            var extBytes = new ConcurrentDictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            var extCounts = new ConcurrentDictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            var junkDirs = new ConcurrentBag<object>();

            bool done = false;
            var progressTask = Task.Run(() =>
            {
                while (!done)
                {
                    Thread.Sleep(180);
                    if (done) break;
                    WriteJson(new
                    {
                        type = "progress",
                        files = Interlocked.Read(ref _scannedFiles),
                        dirs = Interlocked.Read(ref _scannedDirs),
                        bytes = Interlocked.Read(ref _scannedBytes),
                        denied = Interlocked.Read(ref _accessDeniedCount),
                        currentPath = _currentPath,
                        elapsedMs = sw.ElapsedMilliseconds
                    });
                }
            });

            DirNode root = new DirNode
            {
                Name = rootPath.Length <= 3 ? rootPath : Path.GetFileName(rootPath),
                FullPath = rootPath
            };

            ScanDirectory(root, catBytes, catCounts, extBytes, extCounts, junkDirs, 0);
            ComputeTotals(root);

            done = true;
            try { progressTask.Wait(500); } catch { }

            // Collect Top Largest Files & Top Largest Folders
            var topFiles = new List<FileEntry>(1024);
            var topFolders = new List<DirNode>(1024);
            CollectTopItems(root, topFiles, topFolders, 0);

            var largestFiles = topFiles
                .OrderByDescending(f => f.Size)
                .Take(400)
                .Select(f => new
                {
                    name = f.Name,
                    path = f.FullPath,
                    parent = Path.GetDirectoryName(f.FullPath) ?? rootPath,
                    size = f.Size,
                    ext = f.Ext,
                    category = f.Category,
                    modifiedMs = f.LastWriteMs,
                    isHidden = f.IsHidden,
                    isSystem = f.IsSystem
                })
                .ToList();

            var largestFolders = topFolders
                .OrderByDescending(d => d.TotalSize)
                .Take(250)
                .Select(d => new
                {
                    name = d.Name,
                    path = d.FullPath,
                    parent = Path.GetDirectoryName(d.FullPath) ?? rootPath,
                    size = d.TotalSize,
                    fileCount = d.TotalFileCount,
                    dirCount = d.TotalDirCount,
                    modifiedMs = d.LastWriteMs,
                    isHidden = d.IsHidden,
                    isSystem = d.IsSystem
                })
                .ToList();

            // Build compact flat dictionary of directories for instant O(1) drill-down by path
            // Each directory stores its direct children (sorted by size desc) so navigating ANY folder is instant!
            var dirMap = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            FlattenDirMap(root, dirMap);

            var topExts = extBytes
                .OrderByDescending(kv => kv.Value)
                .Take(25)
                .Select(kv => new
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

            // Detect notable space-hogging dev/cache dirs discovered during scan
            var detectedCaches = new List<object>();
            CollectNotableFolders(root, detectedCaches);

            sw.Stop();

            var resultObj = new
            {
                ok = true,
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
                detectedCaches = detectedCaches.OrderByDescending(x => (long)x.GetType().GetProperty("size").GetValue(x, null)).Take(120).ToList(),
                tree = dirMap
            };

            string outDir = Path.GetDirectoryName(outputJsonPath);
            if (!string.IsNullOrEmpty(outDir) && !Directory.Exists(outDir))
            {
                Directory.CreateDirectory(outDir);
            }

            using (var writer = new StreamWriter(outputJsonPath, false, new UTF8Encoding(false)))
            {
                writer.Write(Json.Serialize(resultObj));
            }

            WriteJson(new
            {
                type = "done",
                ok = true,
                rootPath = rootPath,
                outputPath = outputJsonPath,
                totalBytes = root.TotalSize,
                totalFiles = root.TotalFileCount,
                totalDirs = root.TotalDirCount,
                accessDeniedCount = Interlocked.Read(ref _accessDeniedCount),
                elapsedMs = sw.ElapsedMilliseconds
            });
            return 0;
        }

        private static void ScanDirectory(
            DirNode node,
            ConcurrentDictionary<string, long> catBytes,
            ConcurrentDictionary<string, long> catCounts,
            ConcurrentDictionary<string, long> extBytes,
            ConcurrentDictionary<string, long> extCounts,
            ConcurrentBag<object> junkDirs,
            int depth)
        {
            Interlocked.Increment(ref _scannedDirs);
            if ((Interlocked.Read(ref _scannedDirs) & 63) == 0)
            {
                _currentPath = node.FullPath;
            }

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
                int err = Marshal.GetLastWin32Error();
                if (err == 5) // ERROR_ACCESS_DENIED
                {
                    node.AccessDenied = true;
                    Interlocked.Increment(ref _accessDeniedCount);
                }
                return;
            }

            var subDirs = new List<DirNode>();
            var files = new List<FileEntry>();
            long localBytes = 0;
            long localFiles = 0;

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

                    string childPath = node.FullPath.EndsWith(@"\")
                        ? node.FullPath + name
                        : node.FullPath + @"\" + name;

                    if (isDir)
                    {
                        // Skip junctions/symlinks to avoid infinite loops and double-counting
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
                        long modMs = NativeWin32.FileTimeToUnixMs(findData.ftLastWriteTime);

                        files.Add(new FileEntry
                        {
                            Name = name,
                            FullPath = childPath,
                            Size = size,
                            LastWriteMs = modMs,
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
            finally
            {
                NativeWin32.FindClose(hFind);
            }

            node.OwnFilesSize = localBytes;
            node.OwnFileCount = localFiles;
            node.Files = files;
            node.SubDirs = subDirs;

            if (localFiles > 0) Interlocked.Add(ref _scannedFiles, localFiles);
            if (localBytes > 0) Interlocked.Add(ref _scannedBytes, localBytes);

            if (subDirs.Count == 0) return;

            // Parallelize top 2 levels for multi-core SSD throughput without thread oversubscription
            if (depth <= 1 && subDirs.Count > 1)
            {
                var opts = new ParallelOptions { MaxDegreeOfParallelism = Math.Min(Environment.ProcessorCount * 2, 12) };
                Parallel.ForEach(subDirs, opts, sub =>
                {
                    ScanDirectory(sub, catBytes, catCounts, extBytes, extCounts, junkDirs, depth + 1);
                });
            }
            else
            {
                for (int i = 0; i < subDirs.Count; i++)
                {
                    ScanDirectory(subDirs[i], catBytes, catCounts, extBytes, extCounts, junkDirs, depth + 1);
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
            if (depth > 0 && node.TotalSize >= 50 * 1024 * 1024) // >= 50 MB folders
            {
                topFolders.Add(node);
            }

            for (int i = 0; i < node.Files.Count; i++)
            {
                var f = node.Files[i];
                if (f.Size >= 10 * 1024 * 1024) // >= 10 MB files
                {
                    topFiles.Add(f);
                }
            }

            for (int i = 0; i < node.SubDirs.Count; i++)
            {
                CollectTopItems(node.SubDirs[i], topFiles, topFolders, depth + 1);
            }
        }

        private static void CollectNotableFolders(DirNode node, List<object> found)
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
                else if (lower == "downloads") { reason = "İndirilenler klasörü (eski kurulum dosyalarını kontrol edin)"; safety = "review"; }
                else if (lower == "crashdumps" || lower == "crashpad" || lower == "minidump") { reason = "Çökme döküm (dump) dosyaları"; safety = "safe"; }
                else if (lower == "softwaredistribution" || lower == "deliveryoptimization") { reason = "Windows güncelleme önbelleği"; safety = "caution"; }
            }

            if (reason != null)
            {
                found.Add(new
                {
                    name = node.Name,
                    path = node.FullPath,
                    size = node.TotalSize,
                    fileCount = node.TotalFileCount,
                    reason = reason,
                    safety = safety
                });
                if (lower == "node_modules") return; // Don't recurse inside node_modules for more caches
            }

            for (int i = 0; i < node.SubDirs.Count; i++)
            {
                CollectNotableFolders(node.SubDirs[i], found);
            }
        }

        private static void FlattenDirMap(DirNode node, Dictionary<string, object> dirMap)
        {
            // Only keep directories in map if they are root, have >= 1 MB, or have direct files/subdirs up to reasonable tree size
            // Actually keeping folders with TotalSize >= 100 KB OR depth-friendly ensures crisp instant navigation everywhere!
            var children = new List<object>(node.SubDirs.Count + node.Files.Count);

            var sortedDirs = node.SubDirs.OrderByDescending(d => d.TotalSize).ToList();
            foreach (var d in sortedDirs)
            {
                children.Add(new
                {
                    isDir = true,
                    name = d.Name,
                    path = d.FullPath,
                    size = d.TotalSize,
                    fileCount = d.TotalFileCount,
                    dirCount = d.TotalDirCount,
                    modifiedMs = d.LastWriteMs,
                    isHidden = d.IsHidden,
                    isSystem = d.IsSystem,
                    accessDenied = d.AccessDenied
                });
            }

            // Include top 400 largest files per directory in index (enough for any folder; live FS query covers tiny files if needed)
            var sortedFiles = node.Files.OrderByDescending(f => f.Size).Take(400).ToList();
            foreach (var f in sortedFiles)
            {
                children.Add(new
                {
                    isDir = false,
                    name = f.Name,
                    path = f.FullPath,
                    size = f.Size,
                    ext = f.Ext,
                    category = f.Category,
                    modifiedMs = f.LastWriteMs,
                    isHidden = f.IsHidden,
                    isSystem = f.IsSystem
                });
            }

            dirMap[node.FullPath] = new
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
                // Include every folder >= 256 KB OR any folder with at least 1 child if parent is >= 5 MB
                if (d.TotalSize >= 256 * 1024 || d.SubDirs.Count > 0 || d.Files.Count > 0)
                {
                    // Cap tiny empty/micro leaf folders inside huge node_modules to keep JSON super lean & fast
                    if (d.TotalSize >= 128 * 1024 || d.FullPath.Length < 80)
                    {
                        FlattenDirMap(d, dirMap);
                    }
                }
            }
        }

        private static int CmdDelete(string[] paths, bool toRecycleBin)
        {
            var results = new List<object>();
            long freedTotal = 0;

            foreach (string rawPath in paths)
            {
                string fullPath = (rawPath ?? "").Trim().Trim('"');
                if (string.IsNullOrEmpty(fullPath)) continue;

                // Absolute safety guardrail: never allow deleting root drive or C:\Windows itself
                string norm = fullPath.TrimEnd('\\').ToLowerInvariant();
                if (norm.Length <= 2 || norm == @"c:\windows" || norm == @"c:\users" || norm == @"c:\program files" || norm == @"c:\program files (x86)")
                {
                    results.Add(new { path = fullPath, ok = false, error = "Kritik Windows sistem dizini silinemez." });
                    continue;
                }

                try
                {
                    bool isDir = Directory.Exists(fullPath);
                    bool isFile = !isDir && File.Exists(fullPath);
                    if (!isDir && !isFile)
                    {
                        results.Add(new { path = fullPath, ok = false, error = "Dosya veya klasör bulunamadı." });
                        continue;
                    }

                    long itemBytes = isFile ? new FileInfo(fullPath).Length : QuickDirSize(fullPath);

                    if (toRecycleBin)
                    {
                        if (isDir)
                        {
                            FileSystem.DeleteDirectory(fullPath, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin, UICancelOption.ThrowException);
                        }
                        else
                        {
                            FileSystem.DeleteFile(fullPath, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin, UICancelOption.ThrowException);
                        }
                    }
                    else
                    {
                        if (isDir)
                        {
                            ForceDeleteDirectory(fullPath);
                        }
                        else
                        {
                            try { File.SetAttributes(fullPath, FileAttributes.Normal); } catch { }
                            File.Delete(fullPath);
                        }
                    }

                    freedTotal += itemBytes;
                    results.Add(new { path = fullPath, ok = true, freedBytes = itemBytes, recycled = toRecycleBin });
                }
                catch (Exception ex)
                {
                    results.Add(new { path = fullPath, ok = false, error = ex.Message });
                }
            }

            WriteJson(new { ok = true, freedBytes = freedTotal, results = results });
            return 0;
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
                            {
                                stack.Push(cur.TrimEnd('\\') + @"\" + fd.cFileName);
                            }
                            else
                            {
                                total += (((long)fd.nFileSizeHigh) << 32) | fd.nFileSizeLow;
                            }
                        } while (NativeWin32.FindNextFileW(h, out fd));
                    }
                    finally { NativeWin32.FindClose(h); }
                }
            }
            catch { }
            return total;
        }

        private static void ForceDeleteDirectory(string path)
        {
            var di = new DirectoryInfo(path);
            foreach (var file in di.EnumerateFiles("*", System.IO.SearchOption.AllDirectories))
            {
                try { file.Attributes = FileAttributes.Normal; } catch { }
            }
            foreach (var dir in di.EnumerateDirectories("*", System.IO.SearchOption.AllDirectories))
            {
                try { dir.Attributes = FileAttributes.Normal; } catch { }
            }
            try { di.Attributes = FileAttributes.Normal; } catch { }
            Directory.Delete(path, true);
        }

        private static int CmdEmptyRecycleBin()
        {
            int hr = NativeWin32.SHEmptyRecycleBin(IntPtr.Zero, null,
                NativeWin32.SHERB_NOCONFIRMATION | NativeWin32.SHERB_NOPROGRESSUI | NativeWin32.SHERB_NOSOUND);
            WriteJson(new { ok = (hr == 0 || hr == -2147418113), hresult = hr });
            return 0;
        }

        private static int CmdExplorer(string targetPath, bool openDirectly)
        {
            string fullPath = (targetPath ?? "").Trim().Trim('"');
            if (string.IsNullOrEmpty(fullPath))
            {
                WriteJson(new { ok = false, error = "Geçersiz yol" });
                return 1;
            }

            if (openDirectly && Directory.Exists(fullPath))
            {
                Process.Start("explorer.exe", "\"" + fullPath + "\"");
            }
            else if (File.Exists(fullPath) || Directory.Exists(fullPath))
            {
                Process.Start("explorer.exe", "/select,\"" + fullPath + "\"");
            }
            else
            {
                string parent = Path.GetDirectoryName(fullPath);
                if (!string.IsNullOrEmpty(parent) && Directory.Exists(parent))
                {
                    Process.Start("explorer.exe", "\"" + parent + "\"");
                }
                else
                {
                    WriteJson(new { ok = false, error = "Konum bulunamadı: " + fullPath });
                    return 1;
                }
            }

            WriteJson(new { ok = true, path = fullPath });
            return 0;
        }

        private static int CmdOpenFile(string targetPath)
        {
            string fullPath = (targetPath ?? "").Trim().Trim('"');
            if (!File.Exists(fullPath) && !Directory.Exists(fullPath))
            {
                WriteJson(new { ok = false, error = "Öğe bulunamadı" });
                return 1;
            }
            Process.Start(new ProcessStartInfo(fullPath) { UseShellExecute = true });
            WriteJson(new { ok = true, path = fullPath });
            return 0;
        }

        private static int CmdPickFolder()
        {
            using (var dlg = new System.Windows.Forms.FolderBrowserDialog())
            {
                dlg.Description = "RED Pc Stroge — Taranacak klasörü seçin";
                dlg.ShowNewFolderButton = false;
                var res = dlg.ShowDialog();
                if (res == System.Windows.Forms.DialogResult.OK && !string.IsNullOrEmpty(dlg.SelectedPath))
                {
                    WriteJson(new { ok = true, cancelled = false, path = dlg.SelectedPath });
                }
                else
                {
                    WriteJson(new { ok = true, cancelled = true, path = "" });
                }
            }
            return 0;
        }

        private static int CmdSmartJunk()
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
                    items.Add(new
                    {
                        id = c.id,
                        title = c.title,
                        path = c.path,
                        desc = c.desc,
                        safety = c.safety,
                        category = c.category,
                        bytes = sz
                    });
                }
            });

            // Also include Recycle Bin as a special entry
            long rbSize = 0;
            long rbItems = 0;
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

            WriteJson(new
            {
                ok = true,
                items = items.OrderByDescending(x => (long)x.GetType().GetProperty("bytes").GetValue(x, null)).ToList()
            });
            return 0;
        }

        private static int CmdCleanContents(string rawPath)
        {
            string fullPath = (rawPath ?? "").Trim().Trim('"');
            if (string.IsNullOrEmpty(fullPath) || !Directory.Exists(fullPath))
            {
                WriteJson(new { ok = false, error = "Klasör bulunamadı: " + fullPath });
                return 1;
            }

            string norm = fullPath.TrimEnd('\\').ToLowerInvariant();
            if (norm.Length <= 2 || norm == @"c:\windows" || norm == @"c:\users" || norm == @"c:\program files" || norm == @"c:\program files (x86)")
            {
                WriteJson(new { ok = false, error = "Kritik sistem dizini temizlenemez." });
                return 1;
            }

            long freed = 0;
            int deletedCount = 0;
            int skippedLocked = 0;

            foreach (string file in Directory.EnumerateFiles(fullPath))
            {
                try
                {
                    long sz = new FileInfo(file).Length;
                    try { File.SetAttributes(file, FileAttributes.Normal); } catch { }
                    File.Delete(file);
                    freed += sz;
                    deletedCount++;
                }
                catch { skippedLocked++; }
            }

            foreach (string dir in Directory.EnumerateDirectories(fullPath))
            {
                try
                {
                    long sz = QuickDirSize(dir);
                    ForceDeleteDirectory(dir);
                    freed += sz;
                    deletedCount++;
                }
                catch { skippedLocked++; }
            }

            WriteJson(new
            {
                ok = true,
                path = fullPath,
                freedBytes = freed,
                deletedCount = deletedCount,
                skippedLocked = skippedLocked
            });
            return 0;
        }

        private static int CmdListDir(string rawPath)
        {
            string fullPath = NormalizeRootPath(rawPath);
            if (!Directory.Exists(fullPath))
            {
                WriteJson(new { ok = false, error = "Klasör bulunamadı: " + fullPath });
                return 1;
            }

            var children = new List<object>();
            long totalSize = 0;
            long fileCount = 0;
            long dirCount = 0;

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
                        bool isHidden = (fd.dwFileAttributes & FileAttributes.Hidden) != 0;
                        bool isSystem = (fd.dwFileAttributes & FileAttributes.System) != 0;

                        if (isDir)
                        {
                            long sz = QuickDirSize(childPath);
                            totalSize += sz;
                            dirCount++;
                            children.Add(new
                            {
                                isDir = true,
                                name = name,
                                path = childPath,
                                size = sz,
                                fileCount = 0,
                                dirCount = 0,
                                modifiedMs = modMs,
                                isHidden = isHidden,
                                isSystem = isSystem
                            });
                        }
                        else
                        {
                            long sz = (((long)fd.nFileSizeHigh) << 32) | fd.nFileSizeLow;
                            if (sz < 0) sz = 0;
                            string ext = "";
                            int dotIdx = name.LastIndexOf('.');
                            if (dotIdx > 0 && dotIdx < name.Length - 1) ext = name.Substring(dotIdx).ToLowerInvariant();
                            totalSize += sz;
                            fileCount++;
                            children.Add(new
                            {
                                isDir = false,
                                name = name,
                                path = childPath,
                                size = sz,
                                ext = ext,
                                category = ClassifyExt(ext),
                                modifiedMs = modMs,
                                isHidden = isHidden,
                                isSystem = isSystem
                            });
                        }
                    } while (NativeWin32.FindNextFileW(h, out fd));
                }
                finally { NativeWin32.FindClose(h); }
            }

            children = children.OrderByDescending(x => (long)x.GetType().GetProperty("size").GetValue(x, null)).ToList();

            WriteJson(new
            {
                ok = true,
                node = new
                {
                    name = fullPath.Length <= 3 ? fullPath : Path.GetFileName(fullPath),
                    path = fullPath,
                    size = totalSize,
                    fileCount = fileCount,
                    dirCount = dirCount,
                    children = children
                }
            });
            return 0;
        }
    }
}
