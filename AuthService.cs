using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace TerraLume
{
    internal sealed class UserProfile
    {
        public string Name = "";
        public string Username = "";
        public long UsernameChangedAtMs = 0;
        public string Email = "";
        public string AvatarUrl = "";
        public string AvatarLocalPath = "";
        public string Provider = "local"; // "local" | "google"
    }

    internal static class AuthService
    {
        private static readonly string DataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "TerraLume");
        private static readonly string ProfilePath = Path.Combine(DataDir, "profile.json");
        private static readonly string SavedProfilesPath = Path.Combine(DataDir, "saved_profiles.json");
        private static readonly string AccountsPath = Path.Combine(DataDir, "accounts.json");
        private static readonly string OAuthPath = Path.Combine(DataDir, "oauth.json");
        private static readonly string AvatarPath = Path.Combine(DataDir, "avatar.bin");

        private static readonly Regex EmailRe = new Regex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$", RegexOptions.Compiled);

        static AuthService()
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
        }

        // ── Local TerraLume accounts (salted PBKDF2 hash, never plaintext) ──
        private sealed class StoredAccount
        {
            public string Email;
            public string Name;
            public string SaltB64;
            public string HashB64;
        }

        private static List<StoredAccount> LoadAccounts()
        {
            List<StoredAccount> list = new List<StoredAccount>();
            try
            {
                if (!File.Exists(AccountsPath)) return list;
                string json = File.ReadAllText(AccountsPath, Encoding.UTF8).TrimStart('\uFEFF');
                JavaScriptSerializer js = new JavaScriptSerializer();
                object[] arr = js.DeserializeObject(json) as object[];
                if (arr == null) return list;
                for (int i = 0; i < arr.Length; i++)
                {
                    Dictionary<string, object> d = arr[i] as Dictionary<string, object>;
                    if (d == null) continue;
                    object e, n, s, h;
                    string email = d.TryGetValue("email", out e) ? Convert.ToString(e) : "";
                    if (string.IsNullOrEmpty(email)) continue;
                    list.Add(new StoredAccount
                    {
                        Email = email,
                        Name = d.TryGetValue("name", out n) ? Convert.ToString(n) : email,
                        SaltB64 = d.TryGetValue("salt", out s) ? Convert.ToString(s) : "",
                        HashB64 = d.TryGetValue("hash", out h) ? Convert.ToString(h) : ""
                    });
                }
            }
            catch { }
            return list;
        }

        private static void SaveAccounts(List<StoredAccount> list)
        {
            try
            {
                Directory.CreateDirectory(DataDir);
                List<Dictionary<string, string>> arr = new List<Dictionary<string, string>>(list.Count);
                for (int i = 0; i < list.Count; i++)
                {
                    Dictionary<string, string> d = new Dictionary<string, string>();
                    d["email"] = list[i].Email;
                    d["name"] = list[i].Name;
                    d["salt"] = list[i].SaltB64;
                    d["hash"] = list[i].HashB64;
                    arr.Add(d);
                }
                JavaScriptSerializer js = new JavaScriptSerializer();
                string tmp = AccountsPath + ".tmp";
                File.WriteAllText(tmp, js.Serialize(arr), new UTF8Encoding(false));
                if (File.Exists(AccountsPath)) File.Delete(AccountsPath);
                File.Move(tmp, AccountsPath);
            }
            catch { }
        }

        private static string HashPassword(string password, byte[] salt)
        {
            using (Rfc2898DeriveBytes pbkdf2 = new Rfc2898DeriveBytes(password, salt, 50000))
            {
                return Convert.ToBase64String(pbkdf2.GetBytes(32));
            }
        }

        public static bool IsValidEmail(string email)
        {
            return !string.IsNullOrEmpty(email) && EmailRe.IsMatch(email.Trim());
        }

        public static bool AccountExists(string email)
        {
            string e = (email ?? "").Trim().ToLowerInvariant();
            List<StoredAccount> list = LoadAccounts();
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i].Email, e, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        public static UserProfile SignInOrRegisterLocal(string email, string password, string name, out string error)
        {
            error = "";
            string e = (email ?? "").Trim().ToLowerInvariant();
            if (!IsValidEmail(e))
            {
                error = "Введите корректную электронную почту.";
                return null;
            }
            if (string.IsNullOrEmpty(password) || password.Length < 4)
            {
                error = "Пароль должен содержать минимум 4 символа.";
                return null;
            }

            List<StoredAccount> list = LoadAccounts();
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i].Email, e, StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        byte[] salt = Convert.FromBase64String(list[i].SaltB64);
                        string computed = HashPassword(password, salt);
                        if (!SlowEquals(computed, list[i].HashB64))
                        {
                            error = "Неверный пароль. Попробуйте ещё раз.";
                            return null;
                        }
                        UserProfile prof = new UserProfile
                        {
                            Name = string.IsNullOrEmpty(list[i].Name) ? e : list[i].Name,
                            Email = e,
                            AvatarLocalPath = File.Exists(AvatarPath) ? AvatarPath : "",
                            Provider = "local"
                        };
                        SaveProfile(prof);
                        return prof;
                    }
                    catch
                    {
                        error = "Не удалось проверить пароль.";
                        return null;
                    }
                }
            }

            // Новый аккаунт TerraLume
            byte[] newSalt = new byte[16];
            using (RandomNumberGenerator rng = RandomNumberGenerator.Create())
                rng.GetBytes(newSalt);
            string displayName = string.IsNullOrEmpty((name ?? "").Trim())
                ? e.Split('@')[0]
                : name.Trim();

            list.Add(new StoredAccount
            {
                Email = e,
                Name = displayName,
                SaltB64 = Convert.ToBase64String(newSalt),
                HashB64 = HashPassword(password, newSalt)
            });
            SaveAccounts(list);

            UserProfile newProf = new UserProfile
            {
                Name = displayName,
                Email = e,
                AvatarLocalPath = File.Exists(AvatarPath) ? AvatarPath : "",
                Provider = "local"
            };
            SaveProfile(newProf);
            return newProf;
        }

        private static bool SlowEquals(string a, string b)
        {
            if (a == null || b == null || a.Length != b.Length)
                return false;
            int diff = 0;
            for (int i = 0; i < a.Length; i++)
                diff |= a[i] ^ b[i];
            return diff == 0;
        }

        private static readonly Regex UsernameRe = new Regex(@"^[a-z0-9._]{3,24}$", RegexOptions.Compiled);
        public const long UsernameCooldownMs = 7L * 24L * 60L * 60L * 1000L;
        private static readonly DateTime UnixEpochUtc = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        public static long NowUnixMs()
        {
            return (long)(DateTime.UtcNow - UnixEpochUtc).TotalMilliseconds;
        }

        public static long GetUsernameNextChangeMs(UserProfile p)
        {
            if (p == null || p.UsernameChangedAtMs <= 0) return 0;
            long next = p.UsernameChangedAtMs + UsernameCooldownMs;
            return next > NowUnixMs() ? next : 0;
        }

        public static string FormatCooldownRemaining(long nextMs)
        {
            long rem = nextMs - NowUnixMs();
            if (rem <= 0) return "";
            long totalMin = (long)Math.Ceiling(rem / 60000.0);
            long days = totalMin / (24 * 60);
            long hours = (totalMin % (24 * 60)) / 60;
            long mins = totalMin % 60;
            if (days > 0) return hours > 0 ? (days + " дн. " + hours + " ч.") : (days + " дн.");
            if (hours > 0) return mins > 0 ? (hours + " ч. " + mins + " мин.") : (hours + " ч.");
            return Math.Max(1, mins) + " мин.";
        }

        public static string FormatNextChangeDateLocal(long nextMs)
        {
            if (nextMs <= 0) return "";
            return UnixEpochUtc.AddMilliseconds(nextMs).ToLocalTime().ToString("dd.MM.yyyy HH:mm");
        }

        private static long ReadLong(Dictionary<string, object> d, string key)
        {
            object v;
            if (d == null || !d.TryGetValue(key, out v) || v == null) return 0;
            try { return Convert.ToInt64(v); } catch { return 0; }
        }

        public static string NormalizeUsername(string raw)
        {
            string s = (raw ?? "").Trim().TrimStart('@').ToLowerInvariant();
            StringBuilder sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char ch = s[i];
                if ((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9') || ch == '_' || ch == '.')
                    sb.Append(ch);
            }
            string cleaned = sb.ToString().Trim('.', '_');
            if (cleaned.Length > 24) cleaned = cleaned.Substring(0, 24);
            return cleaned;
        }

        public static bool IsValidUsername(string raw)
        {
            string u = (raw ?? "").Trim().TrimStart('@').ToLowerInvariant();
            return UsernameRe.IsMatch(u);
        }

        private static string DeriveDefaultUsername(string email, string name)
        {
            string src = "";
            if (!string.IsNullOrEmpty(email))
            {
                int at = email.IndexOf('@');
                src = at > 0 ? email.Substring(0, at) : email;
            }
            if (string.IsNullOrEmpty(src)) src = name ?? "";
            string norm = NormalizeUsername(src);
            if (norm.Length < 3) norm = "user" + Math.Abs((email + name).GetHashCode() % 9000 + 1000);
            return norm;
        }

        // ── Active Profile & Avatar ─────────────────────────────────────────
        public static UserProfile LoadProfile()
        {
            try
            {
                if (!File.Exists(ProfilePath)) return null;
                string json = File.ReadAllText(ProfilePath, Encoding.UTF8).TrimStart('\uFEFF');
                JavaScriptSerializer js = new JavaScriptSerializer();
                Dictionary<string, object> d = js.DeserializeObject(json) as Dictionary<string, object>;
                if (d == null) return null;
                object oName, oUser, oEmail, oPic, oProv;
                string email = d.TryGetValue("email", out oEmail) ? Convert.ToString(oEmail) : "";
                string name = d.TryGetValue("name", out oName) ? Convert.ToString(oName) : "";
                string uname = d.TryGetValue("username", out oUser) ? Convert.ToString(oUser) : "";
                string pic = d.TryGetValue("avatar_url", out oPic) ? Convert.ToString(oPic) : "";
                string prov = d.TryGetValue("provider", out oProv) ? Convert.ToString(oProv) : "local";
                if (string.IsNullOrEmpty(email) && string.IsNullOrEmpty(name))
                    return null;
                if (!IsValidUsername(uname))
                    uname = DeriveDefaultUsername(email, name);
                else
                    uname = uname.Trim().TrimStart('@').ToLowerInvariant();
                return new UserProfile
                {
                    Name = string.IsNullOrEmpty(name) ? email : name,
                    Username = uname,
                    UsernameChangedAtMs = ReadLong(d, "username_changed_at_ms"),
                    Email = email,
                    AvatarUrl = pic,
                    AvatarLocalPath = File.Exists(AvatarPath) ? AvatarPath : "",
                    Provider = prov
                };
            }
            catch
            {
                return null;
            }
        }

        public static void SaveProfile(UserProfile p)
        {
            if (p == null) return;
            try
            {
                if (!IsValidUsername(p.Username))
                    p.Username = DeriveDefaultUsername(p.Email, p.Name);
                Directory.CreateDirectory(DataDir);
                Dictionary<string, object> d = new Dictionary<string, object>();
                d["name"] = p.Name ?? "";
                d["username"] = p.Username ?? "";
                d["username_changed_at_ms"] = p.UsernameChangedAtMs;
                d["email"] = p.Email ?? "";
                d["avatar_url"] = p.AvatarUrl ?? "";
                d["provider"] = p.Provider ?? "local";
                JavaScriptSerializer js = new JavaScriptSerializer();
                string tmp = ProfilePath + ".tmp";
                File.WriteAllText(tmp, js.Serialize(d), new UTF8Encoding(false));
                if (File.Exists(ProfilePath)) File.Delete(ProfilePath);
                File.Move(tmp, ProfilePath);
                RememberSavedProfile(p);
            }
            catch { }
        }

        public static List<UserProfile> LoadSavedProfiles()
        {
            List<UserProfile> list = new List<UserProfile>();
            try
            {
                if (!File.Exists(SavedProfilesPath)) return list;
                string json = File.ReadAllText(SavedProfilesPath, Encoding.UTF8).TrimStart('\uFEFF');
                JavaScriptSerializer js = new JavaScriptSerializer();
                object[] arr = js.DeserializeObject(json) as object[];
                if (arr == null) return list;
                for (int i = 0; i < arr.Length; i++)
                {
                    Dictionary<string, object> d = arr[i] as Dictionary<string, object>;
                    if (d == null) continue;
                    object oName, oUser, oEmail, oPic, oProv;
                    string email = d.TryGetValue("email", out oEmail) ? Convert.ToString(oEmail) : "";
                    string name = d.TryGetValue("name", out oName) ? Convert.ToString(oName) : "";
                    if (string.IsNullOrEmpty(email) && string.IsNullOrEmpty(name)) continue;
                    string uname = d.TryGetValue("username", out oUser) ? Convert.ToString(oUser) : "";
                    if (!IsValidUsername(uname)) uname = DeriveDefaultUsername(email, name);
                    list.Add(new UserProfile
                    {
                        Name = string.IsNullOrEmpty(name) ? email : name,
                        Username = uname,
                        UsernameChangedAtMs = ReadLong(d, "username_changed_at_ms"),
                        Email = email,
                        AvatarUrl = d.TryGetValue("avatar_url", out oPic) ? Convert.ToString(oPic) : "",
                        Provider = d.TryGetValue("provider", out oProv) ? Convert.ToString(oProv) : "google"
                    });
                }
            }
            catch { }
            return list;
        }

        private static void RememberSavedProfile(UserProfile p)
        {
            if (p == null) return;
            if (string.IsNullOrEmpty(p.Email) && string.IsNullOrEmpty(p.Name)) return;
            try
            {
                List<UserProfile> list = LoadSavedProfiles();
                for (int i = list.Count - 1; i >= 0; i--)
                {
                    bool sameEmail = !string.IsNullOrEmpty(p.Email) && string.Equals(list[i].Email, p.Email, StringComparison.OrdinalIgnoreCase);
                    bool sameName = string.IsNullOrEmpty(p.Email) && string.Equals(list[i].Name, p.Name, StringComparison.OrdinalIgnoreCase);
                    if (sameEmail || sameName) list.RemoveAt(i);
                }
                list.Insert(0, p);
                if (list.Count > 10) list.RemoveRange(10, list.Count - 10);
                SaveSavedProfiles(list);
            }
            catch { }
        }

        public static void RemoveSavedProfile(string emailOrName)
        {
            if (string.IsNullOrEmpty(emailOrName)) return;
            try
            {
                List<UserProfile> list = LoadSavedProfiles();
                int before = list.Count;
                for (int i = list.Count - 1; i >= 0; i--)
                {
                    if (string.Equals(list[i].Email, emailOrName, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(list[i].Name, emailOrName, StringComparison.OrdinalIgnoreCase))
                        list.RemoveAt(i);
                }
                if (list.Count != before) SaveSavedProfiles(list);
            }
            catch { }
        }

        private static void SaveSavedProfiles(List<UserProfile> list)
        {
            Directory.CreateDirectory(DataDir);
            List<Dictionary<string, object>> arr = new List<Dictionary<string, object>>(list.Count);
            for (int i = 0; i < list.Count; i++)
            {
                Dictionary<string, object> d = new Dictionary<string, object>();
                d["name"] = list[i].Name ?? "";
                d["username"] = list[i].Username ?? "";
                d["username_changed_at_ms"] = list[i].UsernameChangedAtMs;
                d["email"] = list[i].Email ?? "";
                d["avatar_url"] = list[i].AvatarUrl ?? "";
                d["provider"] = list[i].Provider ?? "google";
                arr.Add(d);
            }
            JavaScriptSerializer js = new JavaScriptSerializer();
            string tmp = SavedProfilesPath + ".tmp";
            File.WriteAllText(tmp, js.Serialize(arr), new UTF8Encoding(false));
            if (File.Exists(SavedProfilesPath)) File.Delete(SavedProfilesPath);
            File.Move(tmp, SavedProfilesPath);
        }

        public static void SaveCustomAvatar(string sourceFilePath, UserProfile profile)
        {
            try
            {
                if (!File.Exists(sourceFilePath)) return;
                Directory.CreateDirectory(DataDir);
                byte[] bytes = File.ReadAllBytes(sourceFilePath);
                using (MemoryStream ms = new MemoryStream(bytes))
                using (Image test = Image.FromStream(ms))
                {
                    File.WriteAllBytes(AvatarPath, bytes);
                }
                if (profile != null)
                {
                    profile.AvatarLocalPath = AvatarPath;
                    SaveProfile(profile);
                }
            }
            catch { }
        }

        public static void SignOut()
        {
            try { if (File.Exists(ProfilePath)) File.Delete(ProfilePath); } catch { }
            try { if (File.Exists(AvatarPath)) File.Delete(AvatarPath); } catch { }
        }

        public static Bitmap LoadAvatarBitmap(UserProfile p, int size, Color accent)
        {
            try
            {
                if (p != null && !string.IsNullOrEmpty(p.AvatarLocalPath) && File.Exists(p.AvatarLocalPath))
                {
                    byte[] bytes = File.ReadAllBytes(p.AvatarLocalPath);
                    using (MemoryStream ms = new MemoryStream(bytes))
                    using (Image raw = Image.FromStream(ms))
                    {
                        return MakeCircularBitmap(raw, size);
                    }
                }
            }
            catch { }

            string letter = "T";
            if (p != null && !string.IsNullOrEmpty(p.Name))
                letter = p.Name.Trim().Substring(0, 1).ToUpperInvariant();
            else if (p != null && !string.IsNullOrEmpty(p.Email))
                letter = p.Email.Trim().Substring(0, 1).ToUpperInvariant();

            Bitmap bmp = new Bitmap(size, size);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using (SolidBrush br = new SolidBrush(accent))
                    g.FillEllipse(br, 1, 1, size - 3, size - 3);
                using (Font f = new Font("Segoe UI", size * 0.44f, FontStyle.Bold, GraphicsUnit.Pixel))
                using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                using (SolidBrush tbr = new SolidBrush(Color.White))
                    g.DrawString(letter, f, tbr, new RectangleF(0, 0.5f, size, size), sf);
            }
            return bmp;
        }

        private static Bitmap MakeCircularBitmap(Image src, int size)
        {
            Bitmap dst = new Bitmap(size, size);
            using (Graphics g = Graphics.FromImage(dst))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.Clear(Color.Transparent);
                using (GraphicsPath path = new GraphicsPath())
                {
                    path.AddEllipse(0, 0, size - 1, size - 1);
                    g.SetClip(path);
                    // Cover-crop по центру для круглого аватара
                    float scale = Math.Max((float)size / src.Width, (float)size / src.Height);
                    float dw = src.Width * scale;
                    float dh = src.Height * scale;
                    float dx = (size - dw) / 2f;
                    float dy = (size - dh) / 2f;
                    g.DrawImage(src, new RectangleF(dx, dy, dw, dh));
                }
            }
            return dst;
        }

        // ── Optional Real Google OAuth 2.0 + PKCE ───────────────────────────
        public static void LoadOAuthConfig(out string clientId, out string clientSecret)
        {
            clientId = "";
            clientSecret = "";
            try
            {
                if (!File.Exists(OAuthPath)) return;
                string json = File.ReadAllText(OAuthPath, Encoding.UTF8).TrimStart('\uFEFF');
                JavaScriptSerializer js = new JavaScriptSerializer();
                Dictionary<string, object> d = js.DeserializeObject(json) as Dictionary<string, object>;
                if (d == null) return;
                object cid, csec;
                if (d.TryGetValue("client_id", out cid) && cid != null)
                    clientId = Convert.ToString(cid).Trim();
                if (d.TryGetValue("client_secret", out csec) && csec != null)
                    clientSecret = Convert.ToString(csec).Trim();
            }
            catch { }
        }

        public static void SaveOAuthConfig(string clientId, string clientSecret)
        {
            try
            {
                Directory.CreateDirectory(DataDir);
                Dictionary<string, string> d = new Dictionary<string, string>();
                d["client_id"] = (clientId ?? "").Trim();
                d["client_secret"] = (clientSecret ?? "").Trim();
                JavaScriptSerializer js = new JavaScriptSerializer();
                string tmp = OAuthPath + ".tmp";
                File.WriteAllText(tmp, js.Serialize(d), new UTF8Encoding(false));
                if (File.Exists(OAuthPath)) File.Delete(OAuthPath);
                File.Move(tmp, OAuthPath);
            }
            catch { }
        }

        private static readonly object ListenerLock = new object();
        private static HttpListener _activeListener;

        public static void CancelPendingGoogleSignIn()
        {
            lock (ListenerLock)
            {
                if (_activeListener != null)
                {
                    try { _activeListener.Abort(); } catch { }
                    _activeListener = null;
                }
            }
        }

        public static UserProfile SignInWithGoogle(string clientId, string clientSecret, out string error)
        {
            error = "";
            if (string.IsNullOrEmpty(clientId))
            {
                error = "Для настоящего входа через Google укажите свой Google OAuth Client ID (тип: Desktop app).";
                return null;
            }

            try
            {
                int port = GetFreePort();
                string redirectUri = "http://127.0.0.1:" + port + "/";
                string state = GenerateRandomBase64Url(16);
                string verifier = GenerateRandomBase64Url(32);
                string challenge = Base64UrlEncode(Sha256(Encoding.ASCII.GetBytes(verifier)));

                string authUrl = "https://accounts.google.com/o/oauth2/v2/auth"
                    + "?client_id=" + Uri.EscapeDataString(clientId)
                    + "&redirect_uri=" + Uri.EscapeDataString(redirectUri)
                    + "&response_type=code"
                    + "&scope=" + Uri.EscapeDataString("openid email profile")
                    + "&code_challenge=" + Uri.EscapeDataString(challenge)
                    + "&code_challenge_method=S256"
                    + "&state=" + Uri.EscapeDataString(state)
                    + "&prompt=select_account";

                using (HttpListener listener = new HttpListener())
                {
                    CancelPendingGoogleSignIn();
                    lock (ListenerLock) { _activeListener = listener; }
                    try
                    {
                    listener.Prefixes.Add(redirectUri);
                    listener.Start();
                    Process.Start(new ProcessStartInfo { FileName = authUrl, UseShellExecute = true });

                    IAsyncResult ar = listener.BeginGetContext(null, null);
                    if (!ar.AsyncWaitHandle.WaitOne(TimeSpan.FromMinutes(3)))
                    {
                        listener.Stop();
                        error = "Время ожидания входа через Google истекло.";
                        return null;
                    }

                    HttpListenerContext ctx = listener.EndGetContext(ar);
                    string code = ctx.Request.QueryString["code"];
                    string retState = ctx.Request.QueryString["state"];
                    string errParam = ctx.Request.QueryString["error"];

                    string respHtml = string.IsNullOrEmpty(errParam) && !string.IsNullOrEmpty(code)
                        ? "<!DOCTYPE html><html lang='ru'><head><meta charset='utf-8'><title>TerraLume</title></head><body style='font-family:Segoe UI,sans-serif;text-align:center;padding:80px'><h2>Вход выполнен!</h2><p>Можете закрыть эту вкладку и вернуться в TerraLume.</p></body></html>"
                        : "<!DOCTYPE html><html lang='ru'><head><meta charset='utf-8'><title>TerraLume</title></head><body style='font-family:Segoe UI,sans-serif;text-align:center;padding:80px'><h2>Вход отменён</h2></body></html>";
                    byte[] rb = Encoding.UTF8.GetBytes(respHtml);
                    ctx.Response.ContentType = "text/html; charset=utf-8";
                    ctx.Response.ContentLength64 = rb.Length;
                    ctx.Response.OutputStream.Write(rb, 0, rb.Length);
                    ctx.Response.OutputStream.Close();
                    listener.Stop();

                    if (!string.IsNullOrEmpty(errParam) || string.IsNullOrEmpty(code) || retState != state)
                    {
                        error = "Вход через Google отменён или завершился ошибкой.";
                        return null;
                    }

                    string tokenPost = "code=" + Uri.EscapeDataString(code)
                        + "&client_id=" + Uri.EscapeDataString(clientId)
                        + "&code_verifier=" + Uri.EscapeDataString(verifier)
                        + "&redirect_uri=" + Uri.EscapeDataString(redirectUri)
                        + "&grant_type=authorization_code";
                    if (!string.IsNullOrEmpty(clientSecret))
                        tokenPost += "&client_secret=" + Uri.EscapeDataString(clientSecret);

                    HttpWebRequest tReq = (HttpWebRequest)WebRequest.Create("https://oauth2.googleapis.com/token");
                    tReq.Method = "POST";
                    tReq.Proxy = null;
                    tReq.ContentType = "application/x-www-form-urlencoded";
                    byte[] tp = Encoding.UTF8.GetBytes(tokenPost);
                    tReq.ContentLength = tp.Length;
                    using (Stream st = tReq.GetRequestStream()) st.Write(tp, 0, tp.Length);

                    string tJson;
                    using (HttpWebResponse tResp = (HttpWebResponse)tReq.GetResponse())
                    using (StreamReader sr = new StreamReader(tResp.GetResponseStream(), Encoding.UTF8))
                        tJson = sr.ReadToEnd();

                    JavaScriptSerializer js = new JavaScriptSerializer();
                    Dictionary<string, object> tDict = js.DeserializeObject(tJson) as Dictionary<string, object>;
                    object atObj;
                    string accessToken = (tDict != null && tDict.TryGetValue("access_token", out atObj)) ? Convert.ToString(atObj) : "";
                    if (string.IsNullOrEmpty(accessToken))
                    {
                        error = "Не удалось получить токен Google.";
                        return null;
                    }

                    HttpWebRequest uReq = (HttpWebRequest)WebRequest.Create("https://www.googleapis.com/oauth2/v3/userinfo");
                    uReq.Method = "GET";
                    uReq.Proxy = null;
                    uReq.Headers.Add("Authorization", "Bearer " + accessToken);
                    string uJson;
                    using (HttpWebResponse uResp = (HttpWebResponse)uReq.GetResponse())
                    using (StreamReader sr = new StreamReader(uResp.GetResponseStream(), Encoding.UTF8))
                        uJson = sr.ReadToEnd();

                    Dictionary<string, object> uDict = js.DeserializeObject(uJson) as Dictionary<string, object>;
                    if (uDict == null) { error = "Не удалось прочитать профиль Google."; return null; }

                    object oName, oEmail, oPic;
                    string name = uDict.TryGetValue("name", out oName) ? Convert.ToString(oName) : "";
                    string email = uDict.TryGetValue("email", out oEmail) ? Convert.ToString(oEmail) : "";
                    string pic = uDict.TryGetValue("picture", out oPic) ? Convert.ToString(oPic) : "";

                    Directory.CreateDirectory(DataDir);
                    string localAvatar = "";
                    if (!string.IsNullOrEmpty(pic))
                    {
                        try
                        {
                            using (WebClient wc = new WebClient())
                            {
                                wc.Proxy = null;
                                byte[] imgBytes = wc.DownloadData(pic);
                                if (imgBytes != null && imgBytes.Length > 100)
                                {
                                    File.WriteAllBytes(AvatarPath, imgBytes);
                                    localAvatar = AvatarPath;
                                }
                            }
                        }
                        catch { }
                    }

                    UserProfile profile = new UserProfile
                    {
                        Name = string.IsNullOrEmpty(name) ? email : name,
                        Email = email,
                        AvatarUrl = pic,
                        AvatarLocalPath = localAvatar,
                        Provider = "google"
                    };
                    SaveProfile(profile);
                    return profile;
                    }
                    finally
                    {
                        lock (ListenerLock)
                        {
                            if (_activeListener == listener) _activeListener = null;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                error = "Ошибка входа через Google: " + ex.Message;
                return null;
            }
        }

        public static string DownloadAvatarFromUrl(string url)
        {
            try
            {
                if (string.IsNullOrEmpty(url)) return "";
                Uri uri;
                if (!Uri.TryCreate(url, UriKind.Absolute, out uri)) return "";
                if (uri.Scheme != "https") return "";
                string host = (uri.Host ?? "").ToLowerInvariant();
                if (!host.EndsWith(".googleusercontent.com") && host != "googleusercontent.com")
                    return "";
                Directory.CreateDirectory(DataDir);
                using (WebClient wc = new WebClient())
                {
                    wc.Proxy = null;
                    byte[] imgBytes = wc.DownloadData(url);
                    if (imgBytes != null && imgBytes.Length > 100)
                    {
                        File.WriteAllBytes(AvatarPath, imgBytes);
                        return AvatarPath;
                    }
                }
            }
            catch { }
            return "";
        }

        public static string RenderWelcomeHtml(AppSettings cfg, string statusMsg)
        {
            bool dark = cfg != null && cfg.IsDark;
            string accent = (cfg != null ? cfg.Accent : "#0F766E");
            string bg = dark ? "#1C1D20" : "#F8FAFC";
            string cardBg = dark ? "#292A2D" : "#FFFFFF";
            string border = dark ? "#3C4043" : "#E5E7EB";
            string fg = dark ? "#E8EAED" : "#202124";
            string muted = dark ? "#9AA0A6" : "#64748B";
            string hover = dark ? "#35363A" : "#F1F5F9";

            List<UserProfile> saved = LoadSavedProfiles();
            StringBuilder savedSb = new StringBuilder();
            if (saved.Count > 0)
            {
                savedSb.Append("<div class=\"saved-box\"><div class=\"saved-lbl\">Выберите аккаунт или добавьте новый</div>");
                for (int i = 0; i < saved.Count; i++)
                {
                    UserProfile sp = saved[i];
                    string key = !string.IsNullOrEmpty(sp.Email) ? sp.Email : sp.Name;
                    string letter = !string.IsNullOrEmpty(sp.Name) ? sp.Name.Substring(0, 1).ToUpperInvariant() : "G";
                    string safeKey = WebUtility.HtmlEncode(key).Replace("'", "&#39;");
                    string subLine = !string.IsNullOrEmpty(sp.Email) ? sp.Email : ("@" + sp.Username);
                    savedSb.Append("<div class=\"saved-row\" onclick=\"useSaved('").Append(safeKey).Append("')\">")
                           .Append("<div class=\"saved-av\">").Append(WebUtility.HtmlEncode(letter)).Append("</div>")
                           .Append("<div class=\"saved-info\"><div class=\"saved-name\">").Append(WebUtility.HtmlEncode(sp.Name))
                           .Append("</div><div class=\"saved-mail\">").Append(WebUtility.HtmlEncode(subLine)).Append("</div></div>")
                           .Append("<button type=\"button\" class=\"saved-del\" title=\"Убрать из списка\" onclick=\"removeSaved(event,'").Append(safeKey).Append("')\">×</button>")
                           .Append("</div>");
                }
                savedSb.Append("</div>");
            }

            string msgHtml = string.IsNullOrEmpty(statusMsg)
                ? ""
                : "<div class=\"err\">" + WebUtility.HtmlEncode(statusMsg) + "</div>";

            return "<!DOCTYPE html><html lang=\"ru\"><head><meta charset=\"utf-8\">"
                + "<meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">"
                + "<title>Добро пожаловать — TerraLume</title>"
                + "<style>"
                + "*{box-sizing:border-box;margin:0;padding:0}"
                + "html,body{min-height:100vh;background:" + bg + ";color:" + fg + ";font-family:\"Segoe UI\",system-ui,sans-serif}"
                + "body{background-image:radial-gradient(circle at 50% 25%,color-mix(in srgb," + accent + " " + (dark ? "20%" : "12%") + ",transparent),transparent 55%);display:flex;align-items:center;justify-content:center;padding:24px}"
                + ".card{width:100%;max-width:430px;background:" + cardBg + ";border:1px solid " + border + ";border-radius:22px;padding:38px 34px 30px;text-align:center;box-shadow:0 20px 60px rgba(0,0,0," + (dark ? "0.42" : "0.08") + ");animation:tlIn .32s cubic-bezier(.22,1,.36,1)}"
                + "@keyframes tlIn{from{opacity:0;transform:translateY(10px) scale(0.98)}to{opacity:1;transform:translateY(0) scale(1)}}"
                + ".logo{width:54px;height:54px;margin:0 auto 14px}"
                + "h1{font-size:26px;font-weight:700;letter-spacing:-0.5px;margin-bottom:8px}"
                + ".sub{font-size:13.5px;color:" + muted + ";margin-bottom:22px;line-height:1.5}"
                + ".saved-box{margin-bottom:16px;text-align:left;display:flex;flex-direction:column;gap:8px}"
                + ".saved-lbl{font-size:12px;font-weight:600;color:" + muted + ";margin-bottom:2px;text-align:center}"
                + ".saved-row{display:flex;align-items:center;gap:12px;padding:10px 12px;border-radius:14px;border:1px solid " + border + ";background:" + bg + ";cursor:pointer;transition:border-color .14s,background .14s}"
                + ".saved-row:hover{border-color:" + accent + ";background:" + hover + "}"
                + ".saved-av{width:36px;height:36px;flex:0 0 36px;border-radius:50%;background:color-mix(in srgb," + accent + " 22%,transparent);color:" + accent + ";font-size:15px;font-weight:700;display:flex;align-items:center;justify-content:center}"
                + ".saved-info{flex:1;min-width:0;line-height:1.25}"
                + ".saved-name{font-size:14px;font-weight:600;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}"
                + ".saved-mail{font-size:12px;color:" + muted + ";white-space:nowrap;overflow:hidden;text-overflow:ellipsis}"
                + ".saved-del{width:24px;height:24px;border:none;border-radius:50%;background:transparent;color:" + muted + ";font-size:16px;cursor:pointer;display:flex;align-items:center;justify-content:center}"
                + ".saved-del:hover{background:#EF4444;color:#FFFFFF}"
                + ".g-btn{width:100%;height:46px;border-radius:23px;border:1px solid " + border + ";background:#FFFFFF;color:#1F2937;font-size:14.5px;font-weight:600;display:inline-flex;align-items:center;justify-content:center;gap:11px;cursor:pointer;transition:transform .12s,box-shadow .15s;box-shadow:0 2px 8px rgba(0,0,0,0.08)}"
                + ".g-btn:hover{transform:translateY(-1px);box-shadow:0 6px 18px rgba(0,0,0,0.14)}"
                + ".add-btn{width:100%;height:42px;margin-top:10px;border-radius:21px;border:1px solid " + border + ";background:transparent;color:" + fg + ";font-size:13.5px;font-weight:600;cursor:pointer;transition:border-color .14s,background .14s}"
                + ".add-btn:hover{border-color:" + accent + ";background:" + hover + "}"
                + ".skip-link{margin-top:16px;background:transparent;border:none;color:" + muted + ";font-size:12.5px;cursor:pointer;text-decoration:underline}"
                + ".skip-link:hover{color:" + fg + "}"
                + ".err{margin:14px 0 0;padding:10px 12px;border-radius:10px;background:rgba(220,38,38,0.12);border:1px solid rgba(220,38,38,0.35);color:" + (dark ? "#FCA5A5" : "#B91C1C") + ";font-size:12.5px;text-align:left;line-height:1.45}"
                + ".note{margin-top:18px;font-size:11.5px;color:" + muted + ";line-height:1.5}"
                + "</style></head><body>"
                + "<div class=\"card\">"
                + "<svg class=\"logo\" viewBox=\"0 0 64 64\"><circle cx=\"32\" cy=\"32\" r=\"29\" fill=\"#0C0C0E\" stroke=\"rgba(255,255,255,0.35)\" stroke-width=\"1.4\"/><ellipse cx=\"32\" cy=\"32\" rx=\"22\" ry=\"7.5\" fill=\"none\" stroke=\"#FFFFFF\" stroke-width=\"3\" stroke-opacity=\"0.78\" transform=\"rotate(-24 32 32)\"/><circle cx=\"32\" cy=\"32\" r=\"14.5\" fill=\"#0C0C0E\"/><circle cx=\"32\" cy=\"32\" r=\"12.2\" fill=\"#FFFFFF\"/><circle cx=\"28.4\" cy=\"34.8\" r=\"9.2\" fill=\"#0C0C0E\"/><path d=\"M11.9 40.9 A22 7.5 -24 0 0 52.1 23.1\" fill=\"none\" stroke=\"#FFFFFF\" stroke-width=\"3.4\" stroke-linecap=\"round\"/></svg>"
                + "<h1>Добро пожаловать</h1>"
                + "<p class=\"sub\">" + (saved.Count > 0 ? "Зайдите в сохранённый аккаунт или добавьте новый." : "Войдите в свой аккаунт Google.<br>Откроется выбор аккаунта accounts.google.com прямо в TerraLume.") + "</p>"
                + savedSb.ToString()
                + "<button class=\"g-btn\" type=\"button\" onclick=\"openGoogle()\">"
                + "<svg width=\"18\" height=\"18\" viewBox=\"0 0 24 24\"><path fill=\"#4285F4\" d=\"M23.5 12.27c0-.85-.08-1.68-.22-2.48H12v4.69h6.45c-.28 1.5-1.12 2.77-2.38 3.62v3h3.85c2.26-2.08 3.58-5.14 3.58-8.83z\"/><path fill=\"#34A853\" d=\"M12 24c3.24 0 5.95-1.08 7.93-2.91l-3.85-3c-1.08.72-2.45 1.16-4.08 1.16-3.13 0-5.78-2.11-6.73-4.96H1.29v3.1A12 12 0 0 0 12 24z\"/><path fill=\"#FBBC05\" d=\"M5.27 14.29a7.17 7.17 0 0 1 0-4.58v-3.1H1.29a12 12 0 0 0 0 10.78l3.98-3.1z\"/><path fill=\"#EA4335\" d=\"M12 4.75c1.77 0 3.35.61 4.6 1.8l3.42-3.42C17.95 1.19 15.24 0 12 0A12 12 0 0 0 1.29 6.61l3.98 3.1c.95-2.85 3.6-4.96 6.73-4.96z\"/></svg>"
                + (saved.Count > 0 ? "Выбрать аккаунт Google" : "Войти в аккаунт Google") + "</button>"
                + "<button class=\"add-btn\" type=\"button\" onclick=\"addNewGoogle()\">+ Добавить новый аккаунт</button>"
                + msgHtml
                + "<button type=\"button\" class=\"skip-link\" onclick=\"skipLogin()\">Продолжить без входа</button>"
                + "<div class=\"note\">TerraLume не видит и не хранит ваш пароль Google — авторизация происходит напрямую на странице Google.</div>"
                + "</div>"
                + "<script>"
                + "function post(o){if(window.chrome&&window.chrome.webview){window.chrome.webview.postMessage(JSON.stringify(o));}}"
                + "function openGoogle(){post({action:'google_window'});}"
                + "function addNewGoogle(){post({action:'google_add_new'});}"
                + "function useSaved(k){post({action:'use_saved',key:k});}"
                + "function removeSaved(e,k){e.stopPropagation();post({action:'remove_saved',key:k});}"
                + "function skipLogin(){post({action:'skip_login'});}"
                + "</script></body></html>";
        }

        private static int GetFreePort()
        {
            TcpListener tl = new TcpListener(IPAddress.Loopback, 0);
            tl.Start();
            int port = ((IPEndPoint)tl.LocalEndpoint).Port;
            tl.Stop();
            return port;
        }

        private static byte[] Sha256(byte[] input)
        {
            using (SHA256 sha = SHA256.Create())
                return sha.ComputeHash(input);
        }

        private static string GenerateRandomBase64Url(int numBytes)
        {
            byte[] buf = new byte[numBytes];
            using (RandomNumberGenerator rng = RandomNumberGenerator.Create())
                rng.GetBytes(buf);
            return Base64UrlEncode(buf);
        }

        private static string Base64UrlEncode(byte[] data)
        {
            return Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }
    }
}
