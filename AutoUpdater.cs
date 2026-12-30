using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace TerraLume
{
    internal sealed class UpdateManifest
    {
        public string Version;
        public string Url;
        public string Sha256;
        public string Notes;
    }

    internal static class AutoUpdater
    {
        public const string CurrentVersion = "0.3.1";
        // Укажите публичный HTTPS URL файла version.json (например, GitHub Releases),
        // чтобы все установленные клиенты автоматически получали обновления при новом релизе.
        public const string DefaultUpdateUrl = "https://github.com/bobersasha555-ux/Terralume/releases/download/Terralume/version.json";

        private static readonly string UrlOverrideFile = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "TerraLume", "update_url.txt");

        public static string GetConfiguredUrl()
        {
            try
            {
                if (File.Exists(UrlOverrideFile))
                {
                    string custom = File.ReadAllText(UrlOverrideFile, Encoding.UTF8).Trim();
                    if (custom.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                        custom.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                        return custom;
                }
            }
            catch { }
            return DefaultUpdateUrl;
        }

        public static bool IsNewerVersion(string remoteVer, string localVer)
        {
            Version r, l;
            if (!Version.TryParse(CleanVer(remoteVer), out r)) return false;
            if (!Version.TryParse(CleanVer(localVer), out l)) return false;
            return r.CompareTo(l) > 0;
        }

        private static string CleanVer(string s)
        {
            string v = (s ?? "").Trim();
            if (v.StartsWith("v", StringComparison.OrdinalIgnoreCase))
                v = v.Substring(1);
            return v;
        }

        public static void CheckInBackground(Form owner, bool manual)
        {
            string url = GetConfiguredUrl();
            if (string.IsNullOrEmpty(url))
            {
                if (manual && owner != null && !owner.IsDisposed)
                {
                    MessageBox.Show(
                        owner,
                        "Установлена актуальная версия TerraLume v" + CurrentVersion + ".\n\nСервер обновлений пока не подключён — вы пользуетесь обычным клиентом.",
                        "Обновления TerraLume",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                }
                return;
            }

            Task.Factory.StartNew(delegate
            {
                UpdateManifest m = FetchManifest(url);
                if (owner == null || owner.IsDisposed) return;

                if (m == null)
                {
                    if (manual)
                    {
                        try
                        {
                            owner.BeginInvoke((Action)(delegate
                            {
                                MessageBox.Show(owner, "Не удалось проверить обновления. Попробуйте позже.", "Обновления TerraLume", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                            }));
                        }
                        catch { }
                    }
                    return;
                }

                if (!IsNewerVersion(m.Version, CurrentVersion))
                {
                    if (manual)
                    {
                        try
                        {
                            owner.BeginInvoke((Action)(delegate
                            {
                                MessageBox.Show(owner, "У вас установлена последняя версия TerraLume v" + CurrentVersion + ".", "Обновления TerraLume", MessageBoxButtons.OK, MessageBoxIcon.Information);
                            }));
                        }
                        catch { }
                    }
                    return;
                }

                try
                {
                    owner.BeginInvoke((Action)(delegate
                    {
                        PromptAndInstall(owner, m);
                    }));
                }
                catch { }
            });
        }

        private static UpdateManifest FetchManifest(string url)
        {
            try
            {
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
                long ts = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds;
                string reqUrl = url + (url.IndexOf('?') >= 0 ? "&t=" : "?t=") + ts;
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(reqUrl);
                req.Method = "GET";
                req.Proxy = null;
                req.Timeout = 5000;
                req.ReadWriteTimeout = 5000;
                req.UserAgent = "TerraLumeUpdater/" + CurrentVersion;
                string json;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    json = sr.ReadToEnd().TrimStart('\uFEFF');

                JavaScriptSerializer js = new JavaScriptSerializer();
                Dictionary<string, object> d = js.DeserializeObject(json) as Dictionary<string, object>;
                if (d == null) return null;
                object ov, ou, os, on;
                string ver = d.TryGetValue("version", out ov) ? Convert.ToString(ov) : "";
                string dl = d.TryGetValue("url", out ou) ? Convert.ToString(ou) : "";
                if (string.IsNullOrEmpty(ver) || string.IsNullOrEmpty(dl)) return null;
                return new UpdateManifest
                {
                    Version = ver.Trim(),
                    Url = dl.Trim(),
                    Sha256 = d.TryGetValue("sha256", out os) ? (Convert.ToString(os) ?? "").Trim() : "",
                    Notes = d.TryGetValue("notes", out on) ? (Convert.ToString(on) ?? "").Trim() : ""
                };
            }
            catch
            {
                return null;
            }
        }

        private static void PromptAndInstall(Form owner, UpdateManifest m)
        {
            if (owner == null || owner.IsDisposed) return;
            string notes = string.IsNullOrEmpty(m.Notes) ? "" : ("\n\nЧто нового:\n" + m.Notes);
            DialogResult res = MessageBox.Show(
                owner,
                "Доступно обновление TerraLume v" + m.Version + " (сейчас v" + CurrentVersion + ")." + notes + "\n\nСкачать и установить сейчас?",
                "Обновление TerraLume",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Information);
            if (res != DialogResult.Yes) return;

            Task.Factory.StartNew(delegate
            {
                try
                {
                    string ext = m.Url.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? ".exe" : ".bin";
                    bool isSetup = m.Url.IndexOf("Setup", StringComparison.OrdinalIgnoreCase) >= 0;
                    string tmpDir = Path.Combine(Path.GetTempPath(), "TerraLumeUpdate");
                    Directory.CreateDirectory(tmpDir);
                    string tmpFile = Path.Combine(tmpDir, (isSetup ? "TerraLumeSetup_" : "TerraLume_") + CleanVer(m.Version) + ext);

                    ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
                    HttpWebRequest req = (HttpWebRequest)WebRequest.Create(m.Url);
                    req.Method = "GET";
                    req.Proxy = null;
                    req.Timeout = 30000;
                    req.ReadWriteTimeout = 30000;
                    using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                    using (Stream src = resp.GetResponseStream())
                    using (FileStream dst = File.Create(tmpFile))
                        src.CopyTo(dst);

                    if (!string.IsNullOrEmpty(m.Sha256))
                    {
                        string actual = ComputeSha256(tmpFile);
                        if (!string.Equals(actual, m.Sha256, StringComparison.OrdinalIgnoreCase))
                        {
                            try { File.Delete(tmpFile); } catch { }
                            owner.BeginInvoke((Action)(delegate
                            {
                                MessageBox.Show(owner, "Контрольная сумма обновления не совпала. Установка отменена.", "Обновление TerraLume", MessageBoxButtons.OK, MessageBoxIcon.Error);
                            }));
                            return;
                        }
                    }

                    string curExe = Application.ExecutablePath;
                    string installDir = Path.GetDirectoryName(curExe);
                    if (isSetup)
                    {
                        ProcessStartInfo psi = new ProcessStartInfo();
                        psi.FileName = tmpFile;
                        psi.Arguments = "/S /RUN /DIR=\"" + installDir + "\"";
                        psi.UseShellExecute = true;
                        Process.Start(psi);
                    }
                    else
                    {
                        string cmdPath = Path.Combine(tmpDir, "apply_update.cmd");
                        int pid = Process.GetCurrentProcess().Id;
                        string script = "@echo off\r\n"
                            + ":wait\r\n"
                            + "tasklist /FI \"PID eq " + pid + "\" 2>NUL | find \"" + pid + "\" >NUL\r\n"
                            + "if not errorlevel 1 (timeout /t 1 /nobreak >NUL & goto wait)\r\n"
                            + "copy /Y \"" + tmpFile + "\" \"" + curExe + "\" >NUL\r\n"
                            + "start \"\" \"" + curExe + "\"\r\n"
                            + "del /Q \"" + tmpFile + "\" >NUL 2>&1\r\n";
                        File.WriteAllText(cmdPath, script, Encoding.Default);
                        ProcessStartInfo psi = new ProcessStartInfo("cmd.exe", "/C \"" + cmdPath + "\"");
                        psi.WindowStyle = ProcessWindowStyle.Hidden;
                        psi.CreateNoWindow = true;
                        psi.UseShellExecute = false;
                        Process.Start(psi);
                    }

                    owner.BeginInvoke((Action)(delegate { Application.Exit(); }));
                }
                catch (Exception ex)
                {
                    try
                    {
                        owner.BeginInvoke((Action)(delegate
                        {
                            MessageBox.Show(owner, "Ошибка при загрузке обновления:\n" + ex.Message, "Обновление TerraLume", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        }));
                    }
                    catch { }
                }
            });
        }

        private static string ComputeSha256(string path)
        {
            using (FileStream fs = File.OpenRead(path))
            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(fs);
                StringBuilder sb = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++)
                    sb.Append(hash[i].ToString("x2"));
                return sb.ToString();
            }
        }
    }
}
