using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace RedPcStroge
{
    internal static class RuntimeBootstrap
    {
        private static readonly string RuntimeDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "RedPcStroge",
            "runtime");

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetDllDirectory(string lpPathName);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibrary(string lpFileName);

        public static string ResolvedDllFolder { get; private set; }

        public static void EnsureWebView2Loaded()
        {
            string exeDir = Path.GetDirectoryName(Application.ExecutablePath) ?? "";
            string devLibDir = Path.Combine(exeDir, "native", "lib");

            string folder = null;
            if (HasWebView2Files(exeDir))
            {
                folder = exeDir;
            }
            else if (HasWebView2Files(devLibDir))
            {
                folder = devLibDir;
            }
            else
            {
                // Extract embedded WebView2 SDK assemblies for portable standalone execution
                Directory.CreateDirectory(RuntimeDir);
                ExtractEmbeddedDll("lib/Microsoft.Web.WebView2.Core.dll", Path.Combine(RuntimeDir, "Microsoft.Web.WebView2.Core.dll"));
                ExtractEmbeddedDll("lib/Microsoft.Web.WebView2.WinForms.dll", Path.Combine(RuntimeDir, "Microsoft.Web.WebView2.WinForms.dll"));
                ExtractEmbeddedDll("lib/WebView2Loader.dll", Path.Combine(RuntimeDir, "WebView2Loader.dll"));
                if (HasWebView2Files(RuntimeDir))
                    folder = RuntimeDir;
            }

            ResolvedDllFolder = folder ?? exeDir;

            if (!string.IsNullOrEmpty(folder))
            {
                try { SetDllDirectory(folder); } catch { }
                string loaderPath = Path.Combine(folder, "WebView2Loader.dll");
                if (File.Exists(loaderPath))
                {
                    try { LoadLibrary(loaderPath); } catch { }
                }
            }

            AppDomain.CurrentDomain.AssemblyResolve += (sender, args) =>
            {
                try
                {
                    string name = new AssemblyName(args.Name).Name + ".dll";
                    string[] searchDirs = new[] { ResolvedDllFolder, exeDir, devLibDir, RuntimeDir };
                    foreach (string dir in searchDirs)
                    {
                        if (string.IsNullOrEmpty(dir)) continue;
                        string candidate = Path.Combine(dir, name);
                        if (File.Exists(candidate))
                            return Assembly.LoadFrom(candidate);
                    }
                }
                catch { }
                return null;
            };
        }

        private static bool HasWebView2Files(string dir)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return false;
            return File.Exists(Path.Combine(dir, "Microsoft.Web.WebView2.Core.dll")) &&
                   File.Exists(Path.Combine(dir, "Microsoft.Web.WebView2.WinForms.dll")) &&
                   File.Exists(Path.Combine(dir, "WebView2Loader.dll"));
        }

        private static void ExtractEmbeddedDll(string resourceName, string targetPath)
        {
            try
            {
                var asm = Assembly.GetExecutingAssembly();
                using (var s = asm.GetManifestResourceStream(resourceName))
                {
                    if (s == null) return;
                    if (File.Exists(targetPath) && new FileInfo(targetPath).Length == s.Length)
                        return;
                    using (var fs = File.Create(targetPath))
                    {
                        s.CopyTo(fs);
                    }
                }
            }
            catch { }
        }
    }

    internal static class DesktopHost
    {
        public static MainDesktopForm CurrentForm { get; private set; }
        public static string DetectedWebView2Version { get; private set; }

        public static void Run(int port, bool enableDevTools)
        {
            try
            {
                DetectedWebView2Version = CoreWebView2Environment.GetAvailableBrowserVersionString();
            }
            catch
            {
                DetectedWebView2Version = "";
            }

            if (string.IsNullOrWhiteSpace(DetectedWebView2Version))
            {
                var res = MessageBox.Show(
                    "RED Pc Stroge'un yerleşik masaüstü arayüzü için Microsoft Edge WebView2 Çalışma Zamanı gereklidir.\n\n" +
                    "Microsoft'un resmi indirme sayfasını açmak ister misiniz?",
                    "RED Pc Stroge — WebView2 Gerekli",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning);
                if (res == DialogResult.Yes)
                {
                    try { Process.Start(new ProcessStartInfo("https://go.microsoft.com/fwlink/p/?LinkId=2124703") { UseShellExecute = true }); } catch { }
                }
                return;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            CurrentForm = new MainDesktopForm(port, enableDevTools);
            Application.Run(CurrentForm);
        }

        public static void FocusWindow()
        {
            var f = CurrentForm;
            if (f == null || f.IsDisposed) return;
            try
            {
                f.BeginInvoke(new Action(() =>
                {
                    if (f.WindowState == FormWindowState.Minimized)
                        f.WindowState = FormWindowState.Normal;
                    f.TopMost = true;
                    f.Activate();
                    f.BringToFront();
                    f.TopMost = false;
                }));
            }
            catch { }
        }

        public static void ApplyTitleBarTheme(bool dark)
        {
            var f = CurrentForm;
            if (f == null || f.IsDisposed) return;
            try
            {
                f.BeginInvoke(new Action(() => f.SetImmersiveDarkTitleBar(dark)));
            }
            catch { }
        }

        public static void CloseForUpdate()
        {
            var f = CurrentForm;
            if (f == null || f.IsDisposed)
            {
                Environment.Exit(0);
                return;
            }
            try
            {
                f.BeginInvoke(new Action(() =>
                {
                    f.Close();
                    Application.Exit();
                }));
            }
            catch
            {
                Environment.Exit(0);
            }
        }
    }

    internal sealed class MainDesktopForm : Form
    {
        private readonly int _port;
        private readonly bool _enableDevTools;
        private readonly WebView2 _webView;
        private readonly Panel _splashPanel;
        private readonly Label _splashStatus;

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        private const int DWMWA_USE_IMMERSIVE_DARK_MODE_20 = 20;
        private const int DWMWA_USE_IMMERSIVE_DARK_MODE_19 = 19;

        public MainDesktopForm(int port, bool enableDevTools)
        {
            _port = port;
            _enableDevTools = enableDevTools;

            Text = "RED Pc Stroge";
            StartPosition = FormStartPosition.CenterScreen;
            Size = new Size(1380, 860);
            MinimumSize = new Size(920, 620);
            BackColor = Color.FromArgb(9, 11, 16);

            try
            {
                Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            }
            catch { }

            _webView = new WebView2
            {
                Dock = DockStyle.Fill,
                DefaultBackgroundColor = Color.FromArgb(255, 9, 11, 16)
            };

            _splashPanel = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Color.FromArgb(9, 11, 16)
            };

            var titleLbl = new Label
            {
                Text = "RED Pc Stroge",
                ForeColor = Color.FromArgb(241, 245, 249),
                Font = new Font("Segoe UI Semibold", 20f, FontStyle.Bold),
                AutoSize = true
            };
            _splashStatus = new Label
            {
                Text = "Yerel masaüstü arayüzü başlatılıyor...",
                ForeColor = Color.FromArgb(148, 163, 184),
                Font = new Font("Segoe UI", 10f),
                AutoSize = true
            };

            _splashPanel.Controls.Add(titleLbl);
            _splashPanel.Controls.Add(_splashStatus);
            _splashPanel.Resize += (s, e) =>
            {
                titleLbl.Location = new Point((_splashPanel.Width - titleLbl.Width) / 2, (_splashPanel.Height / 2) - 34);
                _splashStatus.Location = new Point((_splashPanel.Width - _splashStatus.Width) / 2, (_splashPanel.Height / 2) + 10);
            };

            Controls.Add(_webView);
            Controls.Add(_splashPanel);
            _splashPanel.BringToFront();

            Load += async (s, e) =>
            {
                SetImmersiveDarkTitleBar(true);
                await InitializeWebViewAsync();
            };

            FormClosed += (s, e) =>
            {
                try { _webView.Dispose(); } catch { }
            };
        }

        public void SetImmersiveDarkTitleBar(bool dark)
        {
            try
            {
                int val = dark ? 1 : 0;
                if (DwmSetWindowAttribute(Handle, DWMWA_USE_IMMERSIVE_DARK_MODE_20, ref val, sizeof(int)) != 0)
                {
                    DwmSetWindowAttribute(Handle, DWMWA_USE_IMMERSIVE_DARK_MODE_19, ref val, sizeof(int));
                }
            }
            catch { }
        }

        private async Task InitializeWebViewAsync()
        {
            try
            {
                // Dedicated per-user writable folder so elevated (Admin) WebView2 always works cleanly
                string userDataDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "RedPcStroge",
                    "WebView2Data");
                Directory.CreateDirectory(userDataDir);

                var envOptions = new CoreWebView2EnvironmentOptions();
                var env = await CoreWebView2Environment.CreateAsync(null, userDataDir, envOptions);
                await _webView.EnsureCoreWebView2Async(env);

                var settings = _webView.CoreWebView2.Settings;
                settings.AreDefaultContextMenusEnabled = false;
                settings.IsStatusBarEnabled = false;
                settings.IsZoomControlEnabled = false;
                settings.AreBrowserAcceleratorKeysEnabled = _enableDevTools;
                settings.AreDevToolsEnabled = _enableDevTools;
                settings.IsBuiltInErrorPageEnabled = true;

                // Open external links in default system browser instead of spawning WebView popup windows
                _webView.CoreWebView2.NewWindowRequested += (sender, args) =>
                {
                    try
                    {
                        string uri = args.Uri ?? "";
                        if (uri.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                            uri.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                        {
                            args.Handled = true;
                            Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
                        }
                    }
                    catch { }
                };

                _webView.NavigationCompleted += (sender, args) =>
                {
                    if (_splashPanel.Visible)
                    {
                        _splashPanel.Visible = false;
                    }
                };

                string url = "http://127.0.0.1:" + _port + "/";
                _webView.CoreWebView2.Navigate(url);
            }
            catch (Exception ex)
            {
                _splashStatus.Text = "WebView2 başlatılamadı: " + ex.Message;
                MessageBox.Show(
                    "Yerleşik masaüstü motoru (WebView2) başlatılamadı:\n\n" + ex.Message,
                    "RED Pc Stroge",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
        }
    }
}
