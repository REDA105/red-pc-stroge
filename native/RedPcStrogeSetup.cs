using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("RED Pc Stroge Setup")]
[assembly: AssemblyDescription("RED Pc Stroge Windows Kurulum ve Kaldırma Sihirbazı")]
[assembly: AssemblyCompany("REDA AI")]
[assembly: AssemblyProduct("RED Pc Stroge")]
[assembly: AssemblyVersion("2.0.1.0")]
[assembly: AssemblyFileVersion("2.0.1.0")]

namespace RedPcStrogeSetup
{
    internal static class Program
    {
        public const string AppName = "RED Pc Stroge";
        public const string AppVersion = "2.0.1";
        public const string Publisher = "REDA AI";
        public const string UninstallRegPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\RedPcStroge";
        public const string ExeName = "RED Pc Stroge.exe";

        [STAThread]
        private static int Main(string[] args)
        {
            bool isUninstall = args.Any(a => a.Equals("/UNINSTALL", StringComparison.OrdinalIgnoreCase) || a.Equals("--uninstall", StringComparison.OrdinalIgnoreCase));
            bool isSilent = args.Any(a => a.Equals("/SILENT", StringComparison.OrdinalIgnoreCase) || a.Equals("/S", StringComparison.OrdinalIgnoreCase) || a.Equals("--silent", StringComparison.OrdinalIgnoreCase));
            bool isUpdate = args.Any(a => a.Equals("/UPDATE", StringComparison.OrdinalIgnoreCase) || a.Equals("--update", StringComparison.OrdinalIgnoreCase));
            bool shouldLaunch = args.Any(a => a.Equals("/LAUNCH", StringComparison.OrdinalIgnoreCase) || a.Equals("--launch", StringComparison.OrdinalIgnoreCase));

            string customDir = null;
            foreach (string a in args)
            {
                if (a.StartsWith("/DIR=", StringComparison.OrdinalIgnoreCase))
                    customDir = a.Substring(5).Trim('"');
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            if (isUninstall)
            {
                return RunUninstall(isSilent);
            }

            if (isSilent || isUpdate)
            {
                string dir = !string.IsNullOrWhiteSpace(customDir) ? customDir : DetectExistingInstallDir();
                try
                {
                    PerformInstall(dir, !isUpdate, !isUpdate, null);
                    if (shouldLaunch || isUpdate)
                    {
                        string exe = Path.Combine(dir, ExeName);
                        if (File.Exists(exe))
                        {
                            Process.Start(new ProcessStartInfo(exe)
                            {
                                Arguments = isUpdate ? "--updated \"" + AppVersion + "\"" : "",
                                WorkingDirectory = dir,
                                UseShellExecute = true
                            });
                        }
                    }
                    return 0;
                }
                catch (Exception ex)
                {
                    if (!isSilent)
                        MessageBox.Show("Kurulum hatası:\n" + ex.Message, AppName + " Setup", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return 1;
                }
            }

            Application.Run(new SetupForm(DetectExistingInstallDir()));
            return 0;
        }

        public static string DetectExistingInstallDir()
        {
            try
            {
                using (var key = Registry.LocalMachine.OpenSubKey(UninstallRegPath))
                {
                    if (key != null)
                    {
                        string loc = Convert.ToString(key.GetValue("InstallLocation") ?? "").Trim();
                        if (!string.IsNullOrEmpty(loc)) return loc;
                    }
                }
            }
            catch { }
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), AppName);
        }

        public static string DetectWebView2Version()
        {
            string[] paths = new[]
            {
                @"SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}",
                @"SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}"
            };
            foreach (string p in paths)
            {
                try
                {
                    using (var k = Registry.LocalMachine.OpenSubKey(p))
                    {
                        if (k != null)
                        {
                            string pv = Convert.ToString(k.GetValue("pv") ?? "").Trim();
                            if (!string.IsNullOrEmpty(pv) && pv != "0.0.0.0") return pv;
                        }
                    }
                }
                catch { }
                try
                {
                    using (var k = Registry.CurrentUser.OpenSubKey(p))
                    {
                        if (k != null)
                        {
                            string pv = Convert.ToString(k.GetValue("pv") ?? "").Trim();
                            if (!string.IsNullOrEmpty(pv) && pv != "0.0.0.0") return pv;
                        }
                    }
                }
                catch { }
            }
            return "";
        }

        public static void StopRunningApp()
        {
            try
            {
                foreach (var p in Process.GetProcessesByName("RED Pc Stroge"))
                {
                    try
                    {
                        p.CloseMainWindow();
                        if (!p.WaitForExit(2500)) p.Kill();
                        p.WaitForExit(3000);
                    }
                    catch { }
                }
            }
            catch { }
            Thread.Sleep(350);
        }

        public static void PerformInstall(string installDir, bool createDesktopShortcut, bool createStartMenuShortcut, Action<int, string> onProgress)
        {
            Action<int, string> report = (pct, msg) => { if (onProgress != null) onProgress(pct, msg); };

            report(10, "Çalışan uygulama örnekleri kontrol ediliyor...");
            StopRunningApp();

            report(22, "Kurulum klasörü hazırlanıyor...");
            Directory.CreateDirectory(installDir);

            report(40, "Uygulama dosyaları ve yerleşik WebView2 bileşenleri çıkarılıyor...");
            var asm = Assembly.GetExecutingAssembly();
            using (var payloadStream = asm.GetManifestResourceStream("payload.zip"))
            {
                if (payloadStream == null)
                    throw new InvalidOperationException("Kurulum paketi içinde payload.zip bulunamadı!");

                string tmpZip = Path.Combine(Path.GetTempPath(), "redpc_payload_" + Guid.NewGuid().ToString("N") + ".zip");
                try
                {
                    using (var fs = File.Create(tmpZip))
                        payloadStream.CopyTo(fs);

                    using (var archive = ZipFile.OpenRead(tmpZip))
                    {
                        int total = Math.Max(1, archive.Entries.Count);
                        int idx = 0;
                        foreach (var entry in archive.Entries)
                        {
                            idx++;
                            if (string.IsNullOrEmpty(entry.Name)) continue;
                            string dest = Path.Combine(installDir, entry.FullName.Replace('/', '\\'));
                            string destDir = Path.GetDirectoryName(dest);
                            if (!string.IsNullOrEmpty(destDir)) Directory.CreateDirectory(destDir);
                            ExtractEntryWithRetry(entry, dest);
                            report(40 + (int)(idx * 30.0 / total), "Çıkarılıyor: " + entry.Name);
                        }
                    }
                }
                finally
                {
                    try { if (File.Exists(tmpZip)) File.Delete(tmpZip); } catch { }
                }
            }

            report(76, "Kaldırma aracı (Uninstall.exe) yapılandırılıyor...");
            string uninstallerPath = Path.Combine(installDir, "Uninstall.exe");
            string selfExe = Application.ExecutablePath;
            if (!string.Equals(Path.GetFullPath(selfExe), Path.GetFullPath(uninstallerPath), StringComparison.OrdinalIgnoreCase))
            {
                CopyFileWithRetry(selfExe, uninstallerPath);
            }

            string mainExe = Path.Combine(installDir, ExeName);
            string iconPath = Path.Combine(installDir, "app.ico");
            if (!File.Exists(iconPath)) iconPath = mainExe;

            report(84, "Kısayollar oluşturuluyor...");
            if (createDesktopShortcut)
            {
                string desktopLnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), AppName + ".lnk");
                CreateShortcut(desktopLnk, mainExe, installDir, iconPath, "RED Pc Stroge — Disk Analizi & Temizlik");
            }

            if (createStartMenuShortcut)
            {
                string startDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), AppName);
                Directory.CreateDirectory(startDir);
                CreateShortcut(Path.Combine(startDir, AppName + ".lnk"), mainExe, installDir, iconPath, "RED Pc Stroge — Disk Analizi & Temizlik");
                CreateShortcut(Path.Combine(startDir, AppName + " Kaldır.lnk"), uninstallerPath, installDir, iconPath, "RED Pc Stroge uygulamasını kaldır", "/UNINSTALL");
            }

            report(92, "Windows Yüklü Uygulamalar kaydı yazılıyor...");
            long totalBytes = 0;
            try
            {
                foreach (string f in Directory.GetFiles(installDir, "*", SearchOption.AllDirectories))
                    totalBytes += new FileInfo(f).Length;
            }
            catch { }

            using (var key = Registry.LocalMachine.CreateSubKey(UninstallRegPath))
            {
                if (key != null)
                {
                    key.SetValue("DisplayName", AppName);
                    key.SetValue("DisplayVersion", AppVersion);
                    key.SetValue("Publisher", Publisher);
                    key.SetValue("InstallLocation", installDir);
                    key.SetValue("DisplayIcon", mainExe + ",0");
                    key.SetValue("UninstallString", "\"" + uninstallerPath + "\" /UNINSTALL");
                    key.SetValue("QuietUninstallString", "\"" + uninstallerPath + "\" /UNINSTALL /SILENT");
                    key.SetValue("EstimatedSize", (int)Math.Max(1, totalBytes / 1024), RegistryValueKind.DWord);
                    key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                    key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                    key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
                }
            }

            report(100, "Kurulum başarıyla tamamlandı!");
        }

        private static void ExtractEntryWithRetry(ZipArchiveEntry entry, string dest)
        {
            for (int i = 0; i < 10; i++)
            {
                try { entry.ExtractToFile(dest, true); return; }
                catch { if (i == 9) throw; Thread.Sleep(300); }
            }
        }

        private static void CopyFileWithRetry(string src, string dst)
        {
            for (int i = 0; i < 10; i++)
            {
                try { File.Copy(src, dst, true); return; }
                catch { if (i == 9) throw; Thread.Sleep(300); }
            }
        }

        private static void CreateShortcut(string shortcutPath, string targetPath, string workingDir, string iconLocation, string description, string arguments = "")
        {
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) return;
            object shell = Activator.CreateInstance(shellType);
            object shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { shortcutPath });
            Type scType = shortcut.GetType();
            scType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { targetPath });
            scType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, new object[] { workingDir });
            scType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut, new object[] { iconLocation + ",0" });
            scType.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut, new object[] { description });
            if (!string.IsNullOrEmpty(arguments))
                scType.InvokeMember("Arguments", BindingFlags.SetProperty, null, shortcut, new object[] { arguments });
            scType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
        }

        private static int RunUninstall(bool silent)
        {
            string installDir = DetectExistingInstallDir();
            if (!silent)
            {
                var confirm = MessageBox.Show(
                    "RED Pc Stroge (v" + AppVersion + ") bilgisayarınızdan tamamen kaldırılsın mı?\n\nKurulum konumu: " + installDir,
                    AppName + " — Kaldırma",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question);
                if (confirm != DialogResult.Yes) return 0;
            }

            try
            {
                StopRunningApp();

                // Remove shortcuts
                string desktopLnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), AppName + ".lnk");
                try { if (File.Exists(desktopLnk)) File.Delete(desktopLnk); } catch { }

                string userDesktopLnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), AppName + ".lnk");
                try { if (File.Exists(userDesktopLnk)) File.Delete(userDesktopLnk); } catch { }

                string startDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), AppName);
                try { if (Directory.Exists(startDir)) Directory.Delete(startDir, true); } catch { }

                // Remove registry key
                try { Registry.LocalMachine.DeleteSubKeyTree(UninstallRegPath, false); } catch { }

                // Schedule self-cleanup of install folder after Uninstall.exe exits
                if (Directory.Exists(installDir))
                {
                    string cmdArgs = "/c ping 127.0.0.1 -n 3 > nul & rmdir /s /q \"" + installDir.TrimEnd('\\') + "\"";
                    Process.Start(new ProcessStartInfo("cmd.exe", cmdArgs)
                    {
                        WindowStyle = ProcessWindowStyle.Hidden,
                        CreateNoWindow = true,
                        UseShellExecute = false
                    });
                }

                if (!silent)
                {
                    MessageBox.Show("RED Pc Stroge bilgisayarınızdan başarıyla kaldırıldı.", AppName + " — Kaldırıldı", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                return 0;
            }
            catch (Exception ex)
            {
                if (!silent)
                    MessageBox.Show("Kaldırma sırasında hata oluştu:\n" + ex.Message, AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }
    }

    internal sealed class SetupForm : Form
    {
        private readonly TextBox _dirBox;
        private readonly CheckBox _chkDesktop;
        private readonly CheckBox _chkStartMenu;
        private readonly CheckBox _chkLaunch;
        private readonly ProgressBar _progress;
        private readonly Label _statusLbl;
        private readonly Button _btnInstall;
        private readonly Button _btnBrowse;
        private readonly Button _btnCancel;
        private bool _installing = false;
        private bool _completed = false;

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        public SetupForm(string defaultDir)
        {
            Text = Program.AppName + " Kurulum Sihirbazı (v" + Program.AppVersion + ")";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(560, 468);
            BackColor = Color.FromArgb(13, 17, 26);
            ForeColor = Color.FromArgb(241, 245, 249);
            Font = new Font("Segoe UI", 9.5f);

            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            // Header panel
            var header = new Panel
            {
                Dock = DockStyle.Top,
                Height = 104,
                BackColor = Color.FromArgb(18, 24, 38)
            };

            var iconBox = new PictureBox
            {
                Size = new Size(52, 52),
                Location = new Point(24, 26),
                SizeMode = PictureBoxSizeMode.StretchImage
            };
            try
            {
                var ic = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (ic != null) iconBox.Image = ic.ToBitmap();
            }
            catch { }

            var titleLbl = new Label
            {
                Text = "RED Pc Stroge",
                Font = new Font("Segoe UI Semibold", 17f, FontStyle.Bold),
                ForeColor = Color.White,
                AutoSize = true,
                Location = new Point(88, 22)
            };
            var subLbl = new Label
            {
                Text = "Sürüm " + Program.AppVersion + "  •  Yerleşik Masaüstü Kurulum Sihirbazı",
                Font = new Font("Segoe UI", 9.5f),
                ForeColor = Color.FromArgb(148, 163, 184),
                AutoSize = true,
                Location = new Point(90, 56)
            };

            header.Controls.Add(iconBox);
            header.Controls.Add(titleLbl);
            header.Controls.Add(subLbl);

            // Feature highlights card
            var featPanel = new Panel
            {
                Location = new Point(24, 120),
                Size = new Size(512, 92),
                BackColor = Color.FromArgb(20, 26, 40)
            };
            string wv2 = Program.DetectWebView2Version();
            string wv2Line = string.IsNullOrEmpty(wv2)
                ? "! Microsoft Edge WebView2 algılanmadı (kurulum sonrası gerekli)"
                : "✓ Tarayıcısız Yerleşik Masaüstü Motoru hazır (WebView2 " + wv2 + ")";

            var featLbl = new Label
            {
                Text = wv2Line + "\r\n" +
                       "✓ Her açılışta Otomatik Yönetici Modu (tam disk erişimi)\r\n" +
                       "✓ Yerleşik Güncelleme Merkezi (yeniden kurulum gerektirmez)",
                Location = new Point(14, 12),
                Size = new Size(484, 70),
                ForeColor = string.IsNullOrEmpty(wv2) ? Color.FromArgb(251, 191, 36) : Color.FromArgb(167, 243, 208),
                Font = new Font("Segoe UI", 9.2f)
            };
            featPanel.Controls.Add(featLbl);

            // Install path section
            var dirLbl = new Label
            {
                Text = "Kurulum Klasörü:",
                Location = new Point(24, 226),
                AutoSize = true,
                ForeColor = Color.FromArgb(203, 213, 225),
                Font = new Font("Segoe UI Semibold", 9.5f)
            };

            _dirBox = new TextBox
            {
                Text = defaultDir,
                Location = new Point(24, 250),
                Size = new Size(418, 28),
                BackColor = Color.FromArgb(24, 31, 46),
                ForeColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Consolas", 9.5f)
            };

            _btnBrowse = new Button
            {
                Text = "Gözat...",
                Location = new Point(450, 249),
                Size = new Size(86, 28),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(30, 41, 59),
                ForeColor = Color.White,
                Cursor = Cursors.Hand
            };
            _btnBrowse.FlatAppearance.BorderColor = Color.FromArgb(51, 65, 85);
            _btnBrowse.Click += (s, e) =>
            {
                using (var dlg = new FolderBrowserDialog { Description = "Kurulum klasörünü seçin", SelectedPath = _dirBox.Text })
                {
                    if (dlg.ShowDialog(this) == DialogResult.OK && !string.IsNullOrEmpty(dlg.SelectedPath))
                    {
                        string p = dlg.SelectedPath;
                        if (!p.EndsWith(Program.AppName, StringComparison.OrdinalIgnoreCase))
                            p = Path.Combine(p, Program.AppName);
                        _dirBox.Text = p;
                    }
                }
            };

            // Checkboxes
            _chkDesktop = new CheckBox
            {
                Text = "Masaüstü kısayolu oluştur",
                Checked = true,
                Location = new Point(26, 290),
                AutoSize = true,
                ForeColor = Color.FromArgb(226, 232, 240)
            };
            _chkStartMenu = new CheckBox
            {
                Text = "Başlat Menüsü kısayolu oluştur",
                Checked = true,
                Location = new Point(26, 316),
                AutoSize = true,
                ForeColor = Color.FromArgb(226, 232, 240)
            };
            _chkLaunch = new CheckBox
            {
                Text = "Kurulum tamamlandığında RED Pc Stroge'u başlat",
                Checked = true,
                Location = new Point(26, 342),
                AutoSize = true,
                ForeColor = Color.FromArgb(226, 232, 240)
            };

            // Progress & status
            _statusLbl = new Label
            {
                Text = "Kuruluma hazır. Başlamak için 'Kurulumu Başlat' butonuna tıklayın.",
                Location = new Point(24, 378),
                Size = new Size(512, 20),
                ForeColor = Color.FromArgb(148, 163, 184),
                Font = new Font("Segoe UI", 8.8f)
            };

            _progress = new ProgressBar
            {
                Location = new Point(24, 400),
                Size = new Size(512, 10),
                Style = ProgressBarStyle.Continuous,
                Maximum = 100,
                Value = 0
            };

            // Action buttons
            _btnInstall = new Button
            {
                Text = "Kurulumu Başlat",
                Location = new Point(366, 422),
                Size = new Size(170, 34),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(37, 99, 235),
                ForeColor = Color.White,
                Font = new Font("Segoe UI Semibold", 9.5f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            _btnInstall.FlatAppearance.BorderSize = 0;
            _btnInstall.Click += OnInstallClick;

            _btnCancel = new Button
            {
                Text = "İptal",
                Location = new Point(268, 422),
                Size = new Size(88, 34),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(30, 41, 59),
                ForeColor = Color.FromArgb(203, 213, 225),
                Cursor = Cursors.Hand
            };
            _btnCancel.FlatAppearance.BorderColor = Color.FromArgb(51, 65, 85);
            _btnCancel.Click += (s, e) => { if (!_installing) Close(); };

            Controls.AddRange(new Control[]
            {
                header, featPanel, dirLbl, _dirBox, _btnBrowse,
                _chkDesktop, _chkStartMenu, _chkLaunch,
                _statusLbl, _progress, _btnInstall, _btnCancel
            });

            Load += (s, e) =>
            {
                try
                {
                    int val = 1;
                    DwmSetWindowAttribute(Handle, 20, ref val, sizeof(int));
                }
                catch { }
            };
        }

        private async void OnInstallClick(object sender, EventArgs e)
        {
            if (_completed)
            {
                if (_chkLaunch.Checked)
                {
                    string exe = Path.Combine(_dirBox.Text.Trim(), Program.ExeName);
                    if (File.Exists(exe))
                    {
                        try
                        {
                            Process.Start(new ProcessStartInfo(exe)
                            {
                                WorkingDirectory = _dirBox.Text.Trim(),
                                UseShellExecute = true
                            });
                        }
                        catch { }
                    }
                }
                Close();
                return;
            }

            if (_installing) return;
            string targetDir = _dirBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(targetDir))
            {
                MessageBox.Show("Lütfen geçerli bir kurulum klasörü seçin.", Program.AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            _installing = true;
            _btnInstall.Enabled = false;
            _btnBrowse.Enabled = false;
            _btnCancel.Enabled = false;
            _dirBox.Enabled = false;
            _chkDesktop.Enabled = false;
            _chkStartMenu.Enabled = false;

            bool mkDesk = _chkDesktop.Checked;
            bool mkStart = _chkStartMenu.Checked;

            try
            {
                await Task.Run(() =>
                {
                    Program.PerformInstall(targetDir, mkDesk, mkStart, (pct, msg) =>
                    {
                        BeginInvoke(new Action(() =>
                        {
                            _progress.Value = Math.Max(0, Math.Min(100, pct));
                            _statusLbl.Text = msg;
                        }));
                    });
                });

                _completed = true;
                _installing = false;
                _statusLbl.ForeColor = Color.FromArgb(52, 211, 153);
                _statusLbl.Text = "RED Pc Stroge başarıyla kuruldu!";
                _btnInstall.BackColor = Color.FromArgb(16, 185, 129);
                _btnInstall.Text = _chkLaunch.Checked ? "Bitir ve Başlat" : "Bitir";
                _btnInstall.Enabled = true;
                _btnCancel.Visible = false;
            }
            catch (Exception ex)
            {
                _installing = false;
                _btnInstall.Enabled = true;
                _btnBrowse.Enabled = true;
                _btnCancel.Enabled = true;
                _dirBox.Enabled = true;
                _chkDesktop.Enabled = true;
                _chkStartMenu.Enabled = true;
                _statusLbl.ForeColor = Color.FromArgb(248, 113, 113);
                _statusLbl.Text = "Kurulum hatası: " + ex.Message;
                MessageBox.Show("Kurulum sırasında hata oluştu:\n\n" + ex.Message, Program.AppName + " Setup", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}
