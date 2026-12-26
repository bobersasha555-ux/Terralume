using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

namespace TerraLume
{
    internal static class Program
    {
        public static readonly uint WM_SHOW_EXISTING = RegisterWindowMessage("TerraLume_ShowExistingInstance_v1");
        public const int WM_COPYDATA = 0x004A;
        private static readonly IntPtr HWND_BROADCAST = new IntPtr(0xFFFF);
        private const int SW_RESTORE = 9;
        private const int SW_SHOW = 5;

        [StructLayout(LayoutKind.Sequential)]
        public struct COPYDATASTRUCT
        {
            public IntPtr dwData;
            public int cbData;
            public IntPtr lpData;
        }

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern uint RegisterWindowMessage(string lpString);
        [DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int Msg, IntPtr wParam, ref COPYDATASTRUCT lParam);
        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")]
        private static extern bool BringWindowToTop(IntPtr hWnd);
        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hWnd);
        [DllImport("user32.dll")]
        private static extern bool IsWindow(IntPtr hWnd);
        [DllImport("user32.dll")]
        private static extern bool AllowSetForegroundWindow(int dwProcessId);

        private static string _nativeDir;
        private static Mutex _singleInstanceMutex;

        public static string HwndFilePath
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "TerraLume", "hwnd.txt");
            }
        }

        [STAThread]
        private static void Main(string[] args)
        {
            bool createdNew;
            _singleInstanceMutex = new Mutex(true, "Local\\TerraLumeBrowser_SingleInstance", out createdNew);
            if (!createdNew)
            {
                ActivateExistingInstance(args);
                try { _singleInstanceMutex.Dispose(); } catch { }
                return;
            }

            try
            {
                // Распаковываем только крошечный WebView2Loader.dll (~160 КБ) один раз
                _nativeDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "TerraLume", "bin_x64");
                ExtractNativeLoader();

                // Подгружаем встроенные управляемые сборки WebView2 прямо из exe
                AppDomain.CurrentDomain.AssemblyResolve += OnAssemblyResolve;

                TrySetDpi();
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                StartBrowser(args);
            }
            finally
            {
                try { if (File.Exists(HwndFilePath)) File.Delete(HwndFilePath); } catch { }
                try { _singleInstanceMutex.ReleaseMutex(); } catch { }
                try { _singleInstanceMutex.Dispose(); } catch { }
            }
        }

        public static void SaveMainHwnd(IntPtr hwnd)
        {
            try
            {
                string dir = Path.GetDirectoryName(HwndFilePath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(HwndFilePath, hwnd.ToInt64().ToString());
            }
            catch { }
        }

        private static void ActivateExistingInstance(string[] args)
        {
            IntPtr hWnd = IntPtr.Zero;
            int targetPid = -1;

            try
            {
                if (File.Exists(HwndFilePath))
                {
                    long val;
                    if (long.TryParse(File.ReadAllText(HwndFilePath).Trim(), out val) && val != 0)
                    {
                        IntPtr candidate = new IntPtr(val);
                        if (IsWindow(candidate)) hWnd = candidate;
                    }
                }
            }
            catch { }

            try
            {
                Process cur = Process.GetCurrentProcess();
                Process[] procs = Process.GetProcessesByName(cur.ProcessName);
                for (int i = 0; i < procs.Length; i++)
                {
                    if (procs[i].Id == cur.Id) continue;
                    targetPid = procs[i].Id;
                    if (hWnd == IntPtr.Zero && procs[i].MainWindowHandle != IntPtr.Zero)
                        hWnd = procs[i].MainWindowHandle;
                }
            }
            catch { }

            try { if (targetPid > 0) AllowSetForegroundWindow(targetPid); } catch { }

            if (hWnd != IntPtr.Zero)
            {
                try
                {
                    ShowWindow(hWnd, IsIconic(hWnd) ? SW_RESTORE : SW_SHOW);
                    BringWindowToTop(hWnd);
                    SetForegroundWindow(hWnd);
                    PostMessage(hWnd, WM_SHOW_EXISTING, IntPtr.Zero, IntPtr.Zero);
                    string startArg = (args != null && args.Length > 0) ? (args[0] ?? "").Trim() : "";
                    if (!string.IsNullOrEmpty(startArg))
                    {
                        byte[] bytes = Encoding.UTF8.GetBytes(startArg);
                        IntPtr buf = Marshal.AllocHGlobal(bytes.Length);
                        try
                        {
                            Marshal.Copy(bytes, 0, buf, bytes.Length);
                            COPYDATASTRUCT cds = new COPYDATASTRUCT();
                            cds.dwData = new IntPtr(1);
                            cds.cbData = bytes.Length;
                            cds.lpData = buf;
                            SendMessage(hWnd, WM_COPYDATA, IntPtr.Zero, ref cds);
                        }
                        finally { Marshal.FreeHGlobal(buf); }
                    }
                    return;
                }
                catch { }
            }

            try { PostMessage(HWND_BROADCAST, WM_SHOW_EXISTING, IntPtr.Zero, IntPtr.Zero); } catch { }
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void StartBrowser(string[] args)
        {
            try
            {
                CoreWebView2Environment.SetLoaderDllFolderPath(_nativeDir);
            }
            catch { }

            string startArg = (args != null && args.Length > 0) ? args[0] : null;
            Application.Run(new MainForm(startArg));
        }

        private static void TrySetDpi()
        {
            try { SetProcessDPIAware(); } catch { }
        }

        private static void ExtractNativeLoader()
        {
            try
            {
                Directory.CreateDirectory(_nativeDir);
                string dst = Path.Combine(_nativeDir, "WebView2Loader.dll");
                if (File.Exists(dst) && new FileInfo(dst).Length > 100000)
                    return;

                using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("WebView2Loader.dll"))
                {
                    if (s == null) return;
                    using (FileStream fs = File.Create(dst))
                        s.CopyTo(fs);
                }
            }
            catch { }
        }

        private static Assembly OnAssemblyResolve(object sender, ResolveEventArgs args)
        {
            string shortName = new AssemblyName(args.Name).Name;
            string resName = shortName + ".dll";
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(resName))
            {
                if (s == null) return null;
                byte[] data = new byte[s.Length];
                int read = 0;
                while (read < data.Length)
                {
                    int n = s.Read(data, read, data.Length - read);
                    if (n <= 0) break;
                    read += n;
                }
                return Assembly.Load(data);
            }
        }
    }
}
