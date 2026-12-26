using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace TerraLumeSetup
{
    internal static class InstallerMeta
    {
        public const string AppName = "TerraLume";
        public const string Version = "0.1.5";
        public const string Publisher = "TerraLume";
    }

    internal static class Program
    {
        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [STAThread]
        private static void Main(string[] args)
        {
            try { SetProcessDPIAware(); } catch { }

            bool silent = false;
            bool runAfter = false;
            string customDir = null;
            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    string a = (args[i] ?? "").Trim();
                    if (string.Equals(a, "/S", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(a, "--silent", StringComparison.OrdinalIgnoreCase))
                        silent = true;
                    else if (string.Equals(a, "/RUN", StringComparison.OrdinalIgnoreCase))
                        runAfter = true;
                    else if (a.StartsWith("/DIR=", StringComparison.OrdinalIgnoreCase))
                        customDir = a.Substring(5).Trim().Trim('"');
                }
            }

            if (silent)
            {
                string dir = string.IsNullOrEmpty(customDir) ? InstallerEngine.GetDefaultDir() : customDir;
                try
                {
                    InstallerEngine.WaitForAppExit();
                    string exePath = InstallerEngine.Install(dir, false, true, null);
                    if (runAfter && File.Exists(exePath))
                        Process.Start(new ProcessStartInfo(exePath) { UseShellExecute = true });
                }
                catch { }
                return;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new SetupForm(customDir));
        }
    }

    internal static class InstallerEngine
    {
        public static string GetDefaultDir()
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(local, "Programs", InstallerMeta.AppName);
        }

        public static void WaitForAppExit()
        {
            try
            {
                for (int i = 0; i < 20; i++)
                {
                    Process[] procs = Process.GetProcessesByName("TerraLume");
                    if (procs == null || procs.Length == 0) return;
                    Thread.Sleep(250);
                }
            }
            catch { }
        }

        public static string Install(string targetDir, bool desktopShortcut, bool startMenuShortcut, Action<int, string> onProgress)
        {
            Action<int, string> report = delegate (int pct, string txt)
            {
                if (onProgress != null) onProgress(pct, txt);
            };

            report(10, "Подготовка папки установки…");
            string dir = Path.GetFullPath(targetDir.Trim().Trim('"'));
            Directory.CreateDirectory(dir);

            // Проверка записи
            string probe = Path.Combine(dir, ".tl_write_test");
            File.WriteAllText(probe, "ok");
            File.Delete(probe);

            report(25, "Закрытие запущенных копий TerraLume…");
            try
            {
                Process[] procs = Process.GetProcessesByName("TerraLume");
                for (int i = 0; i < procs.Length; i++)
                {
                    try { procs[i].CloseMainWindow(); } catch { }
                }
                Thread.Sleep(500);
                procs = Process.GetProcessesByName("TerraLume");
                for (int i = 0; i < procs.Length; i++)
                {
                    try { procs[i].Kill(); } catch { }
                }
            }
            catch { }

            report(45, "Копирование файлов TerraLume…");
            string exePath = Path.Combine(dir, "TerraLume.exe");
            using (Stream src = Assembly.GetExecutingAssembly().GetManifestResourceStream("TerraLume.exe"))
            {
                if (src == null)
                    throw new InvalidOperationException("В инсталлятор не встроен файл TerraLume.exe.");
                string tmp = exePath + ".new";
                using (FileStream dst = File.Create(tmp))
                    src.CopyTo(dst);
                if (File.Exists(exePath)) File.Delete(exePath);
                File.Move(tmp, exePath);
            }

            report(70, "Создание деинсталлятора…");
            string uninstCmd = Path.Combine(dir, "Uninstall.cmd");
            string desktopLnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "TerraLume.lnk");
            string startDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "TerraLume");
            string startLnk = Path.Combine(startDir, "TerraLume.lnk");
            string uninstScript = "@echo off\r\n"
                + "chcp 65001 >NUL\r\n"
                + "echo Удаление TerraLume...\r\n"
                + "taskkill /F /IM TerraLume.exe >NUL 2>&1\r\n"
                + "del /Q \"" + desktopLnk + "\" >NUL 2>&1\r\n"
                + "rmdir /S /Q \"" + startDir + "\" >NUL 2>&1\r\n"
                + "reg delete \"HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\TerraLume\" /f >NUL 2>&1\r\n"
                + "reg delete \"HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\App Paths\\TerraLume.exe\" /f >NUL 2>&1\r\n"
                + "timeout /t 1 /nobreak >NUL\r\n"
                + "del /Q \"" + exePath + "\" >NUL 2>&1\r\n"
                + "start /b \"\" cmd /c \"timeout /t 1 /nobreak >NUL & rmdir /S /Q \\\"" + dir + "\\\"\"\r\n"
                + "echo TerraLume удалён.\r\n";
            File.WriteAllText(uninstCmd, uninstScript, new UTF8Encoding(false));

            report(82, "Создание ярлыков…");
            if (desktopShortcut)
                CreateShortcut(desktopLnk, exePath, dir, "Браузер TerraLume");
            if (startMenuShortcut)
            {
                Directory.CreateDirectory(startDir);
                CreateShortcut(startLnk, exePath, dir, "Браузер TerraLume");
            }

            report(92, "Регистрация программы в Windows…");
            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\App Paths\TerraLume.exe"))
                {
                    if (k != null)
                    {
                        k.SetValue("", exePath);
                        k.SetValue("Path", dir);
                    }
                }
                using (RegistryKey u = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\TerraLume"))
                {
                    if (u != null)
                    {
                        u.SetValue("DisplayName", InstallerMeta.AppName);
                        u.SetValue("DisplayVersion", InstallerMeta.Version);
                        u.SetValue("Publisher", InstallerMeta.Publisher);
                        u.SetValue("InstallLocation", dir);
                        u.SetValue("DisplayIcon", exePath);
                        u.SetValue("UninstallString", "cmd.exe /c \"" + uninstCmd + "\"");
                        u.SetValue("NoModify", 1, RegistryValueKind.DWord);
                        u.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                        long kb = 0;
                        try { kb = new FileInfo(exePath).Length / 1024; } catch { }
                        u.SetValue("EstimatedSize", (int)Math.Max(1024, kb), RegistryValueKind.DWord);
                    }
                }
            }
            catch { }

            report(100, "Установка успешно завершена!");
            return exePath;
        }

        private static void CreateShortcut(string lnkPath, string targetExe, string workDir, string desc)
        {
            try
            {
                Type t = Type.GetTypeFromProgID("WScript.Shell");
                if (t == null) return;
                object shell = Activator.CreateInstance(t);
                object sc = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
                Type st = sc.GetType();
                st.InvokeMember("TargetPath", BindingFlags.SetProperty, null, sc, new object[] { targetExe });
                st.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, sc, new object[] { workDir });
                st.InvokeMember("Description", BindingFlags.SetProperty, null, sc, new object[] { desc });
                st.InvokeMember("IconLocation", BindingFlags.SetProperty, null, sc, new object[] { targetExe + ",0" });
                st.InvokeMember("Save", BindingFlags.InvokeMethod, null, sc, null);
            }
            catch { }
        }
    }

    internal sealed class SetupForm : Form
    {
        private readonly TextBox _pathBox;
        private readonly Button _browseBtn;
        private readonly CheckBox _chkDesktop;
        private readonly CheckBox _chkStart;
        private readonly CheckBox _chkLaunch;
        private readonly ProgressBar _progress;
        private readonly Label _statusLbl;
        private readonly Button _installBtn;
        private readonly Button _cancelBtn;
        private string _installedExe = "";
        private bool _done;

        public SetupForm(string initialDir)
        {
            Text = "Установка " + InstallerMeta.AppName + " v" + InstallerMeta.Version;
            Size = new Size(560, 440);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(24, 25, 29);
            ForeColor = Color.FromArgb(236, 238, 242);
            Font = new Font("Segoe UI", 9.5f);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            // Верхняя шапка с логотипом
            Panel header = new Panel { Dock = DockStyle.Top, Height = 96, BackColor = Color.FromArgb(32, 34, 40) };
            PictureBox logo = new PictureBox { Size = new Size(52, 52), Location = new Point(26, 22), BackColor = Color.Transparent };
            logo.Paint += PaintLogo;
            Label title = new Label
            {
                Text = "Установка TerraLume",
                Font = new Font("Segoe UI", 17f, FontStyle.Bold),
                ForeColor = Color.White,
                Location = new Point(92, 22),
                AutoSize = true
            };
            Label sub = new Label
            {
                Text = "Версия " + InstallerMeta.Version + " · Быстрый браузер с поиском, ИИ и чатами",
                Font = new Font("Segoe UI", 9.25f),
                ForeColor = Color.FromArgb(165, 172, 185),
                Location = new Point(94, 56),
                AutoSize = true
            };
            header.Controls.Add(logo);
            header.Controls.Add(title);
            header.Controls.Add(sub);
            Controls.Add(header);

            // Путь установки (обязательное поле)
            Label pathLbl = new Label
            {
                Text = "Папка установки:",
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                ForeColor = Color.FromArgb(220, 224, 230),
                Location = new Point(26, 118),
                AutoSize = true
            };
            Controls.Add(pathLbl);

            _pathBox = new TextBox
            {
                Location = new Point(26, 144),
                Size = new Size(388, 28),
                Font = new Font("Segoe UI", 9.75f),
                BackColor = Color.FromArgb(38, 40, 46),
                ForeColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle,
                Text = string.IsNullOrEmpty(initialDir) ? InstallerEngine.GetDefaultDir() : initialDir
            };
            Controls.Add(_pathBox);

            _browseBtn = new Button
            {
                Text = "Обзор…",
                Location = new Point(422, 142),
                Size = new Size(100, 30),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(48, 51, 59),
                ForeColor = Color.White,
                Cursor = Cursors.Hand
            };
            _browseBtn.FlatAppearance.BorderColor = Color.FromArgb(80, 84, 96);
            _browseBtn.Click += delegate
            {
                using (FolderBrowserDialog fbd = new FolderBrowserDialog())
                {
                    fbd.Description = "Выберите папку для установки TerraLume";
                    fbd.SelectedPath = _pathBox.Text;
                    fbd.ShowNewFolderButton = true;
                    if (fbd.ShowDialog(this) == DialogResult.OK && !string.IsNullOrEmpty(fbd.SelectedPath))
                    {
                        string chosen = fbd.SelectedPath;
                        if (!chosen.EndsWith("\\TerraLume", StringComparison.OrdinalIgnoreCase) &&
                            !chosen.EndsWith("/TerraLume", StringComparison.OrdinalIgnoreCase))
                        {
                            // Если выбрана общая папка вроде C:\Program Files или D:\, добавляем \TerraLume
                            string name = Path.GetFileName(chosen.TrimEnd('\\', '/'));
                            if (!string.Equals(name, "TerraLume", StringComparison.OrdinalIgnoreCase))
                                chosen = Path.Combine(chosen, "TerraLume");
                        }
                        _pathBox.Text = chosen;
                    }
                }
            };
            Controls.Add(_browseBtn);

            // Опции ярлыков
            _chkDesktop = new CheckBox
            {
                Text = "Создать ярлык на рабочем столе",
                Location = new Point(26, 194),
                AutoSize = true,
                Checked = true,
                ForeColor = Color.FromArgb(225, 228, 235)
            };
            _chkStart = new CheckBox
            {
                Text = "Добавить в меню «Пуск» и поиск Windows",
                Location = new Point(26, 222),
                AutoSize = true,
                Checked = true,
                ForeColor = Color.FromArgb(225, 228, 235)
            };
            _chkLaunch = new CheckBox
            {
                Text = "Запустить TerraLume после установки",
                Location = new Point(26, 250),
                AutoSize = true,
                Checked = true,
                ForeColor = Color.FromArgb(225, 228, 235)
            };
            Controls.Add(_chkDesktop);
            Controls.Add(_chkStart);
            Controls.Add(_chkLaunch);

            _statusLbl = new Label
            {
                Text = "Выберите папку и нажмите «Установить».",
                Location = new Point(26, 294),
                Size = new Size(496, 22),
                ForeColor = Color.FromArgb(165, 172, 185)
            };
            Controls.Add(_statusLbl);

            _progress = new ProgressBar
            {
                Location = new Point(26, 318),
                Size = new Size(496, 14),
                Minimum = 0,
                Maximum = 100,
                Value = 0
            };
            Controls.Add(_progress);

            _cancelBtn = new Button
            {
                Text = "Отмена",
                Location = new Point(292, 352),
                Size = new Size(106, 34),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(44, 46, 54),
                ForeColor = Color.White,
                Cursor = Cursors.Hand
            };
            _cancelBtn.FlatAppearance.BorderColor = Color.FromArgb(78, 82, 92);
            _cancelBtn.Click += delegate { Close(); };
            Controls.Add(_cancelBtn);

            _installBtn = new Button
            {
                Text = "Установить",
                Location = new Point(408, 352),
                Size = new Size(114, 34),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(124, 58, 237),
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            _installBtn.FlatAppearance.BorderSize = 0;
            _installBtn.Click += OnInstallClicked;
            Controls.Add(_installBtn);
        }

        private void PaintLogo(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (SolidBrush br = new SolidBrush(Color.FromArgb(18, 19, 22)))
                g.FillEllipse(br, 2, 2, 48, 48);
            using (Pen op = new Pen(Color.FromArgb(242, 244, 248), 2.5f))
            {
                op.StartCap = LineCap.Round;
                op.EndCap = LineCap.Round;
                g.TranslateTransform(26, 26);
                g.RotateTransform(-18);
                g.DrawEllipse(op, -21, -7, 42, 14);
                g.ResetTransform();
            }
            using (SolidBrush wb = new SolidBrush(Color.FromArgb(246, 248, 252)))
                g.FillEllipse(wb, 14, 14, 24, 24);
            using (SolidBrush cb = new SolidBrush(Color.FromArgb(18, 19, 22)))
                g.FillEllipse(cb, 20, 11, 18, 18);
        }

        private void OnInstallClicked(object sender, EventArgs e)
        {
            if (_done)
            {
                if (_chkLaunch.Checked && File.Exists(_installedExe))
                {
                    try { Process.Start(new ProcessStartInfo(_installedExe) { UseShellExecute = true }); } catch { }
                }
                Close();
                return;
            }

            string dir = (_pathBox.Text ?? "").Trim();
            if (dir.Length < 3 || dir.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
            {
                MessageBox.Show(this, "Укажите корректный путь к папке установки.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            _pathBox.Enabled = false;
            _browseBtn.Enabled = false;
            _chkDesktop.Enabled = false;
            _chkStart.Enabled = false;
            _installBtn.Enabled = false;
            _cancelBtn.Enabled = false;

            bool desk = _chkDesktop.Checked;
            bool start = _chkStart.Checked;

            Thread worker = new Thread((ThreadStart)(delegate
            {
                try
                {
                    string exe = InstallerEngine.Install(dir, desk, start, delegate (int pct, string msg)
                    {
                        try
                        {
                            BeginInvoke((Action)(delegate
                            {
                                _progress.Value = Math.Max(0, Math.Min(100, pct));
                                _statusLbl.Text = msg;
                            }));
                        }
                        catch { }
                    });
                    BeginInvoke((Action)(delegate
                    {
                        _installedExe = exe;
                        _done = true;
                        _statusLbl.ForeColor = Color.FromArgb(52, 211, 153);
                        _statusLbl.Text = "Готово! Установлено в: " + dir;
                        _installBtn.Text = "Готово";
                        _installBtn.Enabled = true;
                        _cancelBtn.Visible = false;
                    }));
                }
                catch (Exception ex)
                {
                    BeginInvoke((Action)(delegate
                    {
                        _statusLbl.ForeColor = Color.FromArgb(248, 113, 113);
                        _statusLbl.Text = "Ошибка: " + ex.Message;
                        _pathBox.Enabled = true;
                        _browseBtn.Enabled = true;
                        _chkDesktop.Enabled = true;
                        _chkStart.Enabled = true;
                        _installBtn.Enabled = true;
                        _cancelBtn.Enabled = true;
                        MessageBox.Show(this, "Не удалось установить TerraLume:\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }));
                }
            }));
            worker.IsBackground = true;
            worker.Start();
        }
    }
}
