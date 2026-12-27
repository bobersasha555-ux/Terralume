using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Net;
using System.Net.Mail;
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
        public string Login = "";
        public long LoginChangedAtMs = 0;
        public string Username = "";
        public long UsernameChangedAtMs = 0;
        public bool NeedsMessengerUsername = false;
        public string Email = "";
        public string AvatarUrl = "";
        public string AvatarLocalPath = "";
        public string Provider = "local"; // "local" | "google" | "terralume"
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
        private static readonly string AvatarsDir = Path.Combine(DataDir, "avatars");

        private static string GetAccountAvatarKey(string email, string login, string name)
        {
            string k = (email ?? "").Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(k)) k = (login ?? "").Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(k)) k = (name ?? "").Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(k)) return "";
            using (SHA256 sha = SHA256.Create())
            {
                byte[] h = sha.ComputeHash(Encoding.UTF8.GetBytes(k));
                StringBuilder sb = new StringBuilder(16);
                for (int i = 0; i < 8; i++)
                    sb.Append(h[i].ToString("x2"));
                return sb.ToString();
            }
        }

        public static string GetAccountAvatarPath(string email, string login, string name)
        {
            string key = GetAccountAvatarKey(email, login, name);
            return string.IsNullOrEmpty(key) ? "" : Path.Combine(AvatarsDir, key + ".bin");
        }

        public static string ResolveAvatarPath(string email, string login, string name, bool allowLegacyFallback)
        {
            string pEmail = GetAccountAvatarPath(email, "", "");
            if (!string.IsNullOrEmpty(pEmail) && File.Exists(pEmail)) return pEmail;
            string pLogin = GetAccountAvatarPath("", login, "");
            if (!string.IsNullOrEmpty(pLogin) && File.Exists(pLogin)) return pLogin;
            string pName = GetAccountAvatarPath("", "", name);
            if (!string.IsNullOrEmpty(pName) && File.Exists(pName)) return pName;
            if (allowLegacyFallback && File.Exists(AvatarPath)) return AvatarPath;
            return "";
        }

        public static string ResolveAvatarPath(UserProfile p)
        {
            if (p == null) return "";
            string r = ResolveAvatarPath(p.Email, p.Login, p.Name, false);
            if (!string.IsNullOrEmpty(r)) return r;
            if (!string.IsNullOrEmpty(p.AvatarLocalPath) && File.Exists(p.AvatarLocalPath)) return p.AvatarLocalPath;
            return File.Exists(AvatarPath) ? AvatarPath : "";
        }

        public static void SaveAccountAvatarBytes(string email, string login, string name, byte[] bytes)
        {
            if (bytes == null || bytes.Length < 32) return;
            try
            {
                Directory.CreateDirectory(DataDir);
                Directory.CreateDirectory(AvatarsDir);
                File.WriteAllBytes(AvatarPath, bytes);
                string ap = GetAccountAvatarPath(email, login, name);
                if (!string.IsNullOrEmpty(ap))
                    File.WriteAllBytes(ap, bytes);
                // Если задана и почта, и логин — сохраняем также по ключу почты, чтобы вход находил аватар всегда
                if (!string.IsNullOrEmpty(email) && !string.IsNullOrEmpty(login))
                {
                    string lp = GetAccountAvatarPath("", login, "");
                    if (!string.IsNullOrEmpty(lp) && !string.Equals(lp, ap, StringComparison.OrdinalIgnoreCase))
                        File.WriteAllBytes(lp, bytes);
                }
            }
            catch { }
        }

        private static void DeleteAccountAvatar(UserProfile p)
        {
            if (p == null) return;
            try
            {
                string p1 = GetAccountAvatarPath(p.Email, p.Login, p.Name);
                if (!string.IsNullOrEmpty(p1) && File.Exists(p1)) File.Delete(p1);
                string p2 = GetAccountAvatarPath("", p.Login, "");
                if (!string.IsNullOrEmpty(p2) && File.Exists(p2)) File.Delete(p2);
            }
            catch { }
        }

        private static readonly Regex EmailRe = new Regex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$", RegexOptions.Compiled);

        static AuthService()
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
        }

        // ── Local TerraLume accounts (salted PBKDF2 hash, never plaintext) ──
        private sealed class StoredAccount
        {
            public string Email;
            public string Login;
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
                    object e, l, n, s, h;
                    string email = d.TryGetValue("email", out e) ? Convert.ToString(e) : "";
                    string login = d.TryGetValue("login", out l) ? Convert.ToString(l) : "";
                    if (string.IsNullOrEmpty(email) && string.IsNullOrEmpty(login)) continue;
                    list.Add(new StoredAccount
                    {
                        Email = email,
                        Login = login,
                        Name = d.TryGetValue("name", out n) ? Convert.ToString(n) : (string.IsNullOrEmpty(login) ? email : login),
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
                    d["email"] = list[i].Email ?? "";
                    d["login"] = list[i].Login ?? "";
                    d["name"] = list[i].Name ?? "";
                    d["salt"] = list[i].SaltB64 ?? "";
                    d["hash"] = list[i].HashB64 ?? "";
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

        public static bool AccountExistsByLogin(string login)
        {
            string l = NormalizeUsername(login);
            if (string.IsNullOrEmpty(l)) return false;
            List<StoredAccount> list = LoadAccounts();
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i].Email, l, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(NormalizeUsername(list[i].Name), l, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        public static bool IsSameAsLogin(UserProfile p, string username)
        {
            if (p == null || string.IsNullOrEmpty(p.Login)) return false;
            string u = NormalizeUsername(username);
            string l = NormalizeUsername(p.Login);
            return !string.IsNullOrEmpty(u) && !string.IsNullOrEmpty(l) && string.Equals(u, l, StringComparison.OrdinalIgnoreCase);
        }

        public static UserProfile FindAccountByEmail(string email)
        {
            string e = (email ?? "").Trim().ToLowerInvariant();
            if (!IsValidEmail(e)) return null;
            List<UserProfile> saved = LoadSavedProfiles();
            for (int i = 0; i < saved.Count; i++)
            {
                if (!string.IsNullOrEmpty(saved[i].Email) && string.Equals(saved[i].Email.Trim(), e, StringComparison.OrdinalIgnoreCase))
                    return saved[i];
            }
            List<StoredAccount> accs = LoadAccounts();
            for (int i = 0; i < accs.Count; i++)
            {
                if (!string.IsNullOrEmpty(accs[i].Email) && string.Equals(accs[i].Email.Trim(), e, StringComparison.OrdinalIgnoreCase))
                {
                    string av = ResolveAvatarPath(e, accs[i].Login ?? "", accs[i].Name ?? "", false);
                    return new UserProfile
                    {
                        Name = string.IsNullOrEmpty(accs[i].Name) ? e : accs[i].Name,
                        Login = accs[i].Login ?? "",
                        Email = e,
                        AvatarLocalPath = av,
                        Provider = "local"
                    };
                }
            }
            return null;
        }

        public static string BuildAvatarDataUri(UserProfile p)
        {
            if (p == null) return "";
            try
            {
                string ap = ResolveAvatarPath(p);
                if (!string.IsNullOrEmpty(ap) && File.Exists(ap))
                {
                    byte[] b = File.ReadAllBytes(ap);
                    if (b != null && b.Length > 32)
                        return "data:image/jpeg;base64," + Convert.ToBase64String(b);
                }
            }
            catch { }
            return !string.IsNullOrEmpty(p.AvatarUrl) && p.AvatarUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                ? p.AvatarUrl
                : "";
        }

        public static string BuildSmallAvatarDataUri(UserProfile p)
        {
            if (p == null) return "";
            try
            {
                string ap = ResolveAvatarPath(p);
                if (!string.IsNullOrEmpty(ap) && File.Exists(ap))
                {
                    byte[] raw = File.ReadAllBytes(ap);
                    if (raw != null && raw.Length > 32)
                    {
                        using (MemoryStream ms = new MemoryStream(raw))
                        using (Image src = Image.FromStream(ms))
                        using (Bitmap dst = new Bitmap(96, 96))
                        {
                            using (Graphics g = Graphics.FromImage(dst))
                            {
                                g.SmoothingMode = SmoothingMode.AntiAlias;
                                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                                g.Clear(Color.White);
                                float scale = Math.Max(96f / src.Width, 96f / src.Height);
                                float dw = src.Width * scale;
                                float dh = src.Height * scale;
                                g.DrawImage(src, (96f - dw) / 2f, (96f - dh) / 2f, dw, dh);
                            }
                            using (MemoryStream outMs = new MemoryStream())
                            {
                                ImageCodecInfo[] codecs = ImageCodecInfo.GetImageEncoders();
                                ImageCodecInfo jpg = null;
                                for (int i = 0; i < codecs.Length; i++)
                                    if (codecs[i].FormatID == ImageFormat.Jpeg.Guid) { jpg = codecs[i]; break; }
                                if (jpg != null)
                                {
                                    using (EncoderParameters ep = new EncoderParameters(1))
                                    {
                                        ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 78L);
                                        dst.Save(outMs, jpg, ep);
                                    }
                                }
                                else
                                {
                                    dst.Save(outMs, ImageFormat.Jpeg);
                                }
                                byte[] jb = outMs.ToArray();
                                if (jb.Length > 32 && jb.Length <= 24000)
                                    return "data:image/jpeg;base64," + Convert.ToBase64String(jb);
                            }
                        }
                    }
                }
            }
            catch { }
            return !string.IsNullOrEmpty(p.AvatarUrl) && p.AvatarUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                ? p.AvatarUrl
                : "";
        }

        public static void SaveAvatarBytes(byte[] bytes)
        {
            if (bytes == null || bytes.Length < 32) return;
            try
            {
                Directory.CreateDirectory(DataDir);
                File.WriteAllBytes(AvatarPath, bytes);
            }
            catch { }
        }

        public static UserProfile SignInLocalByLogin(string login, string password, out string error)
        {
            return SignInLocalByLogin(login, password, true, out error);
        }

        public static UserProfile SignInLocalByLogin(string login, string password, bool saveImmediately, out string error)
        {
            error = "";
            string raw = (login ?? "").Trim().TrimStart('@');
            string norm = raw.ToLowerInvariant();
            if (string.IsNullOrEmpty(norm))
            {
                error = "Введите логин.";
                return null;
            }
            if (string.IsNullOrEmpty(password))
            {
                error = "Введите пароль.";
                return null;
            }

            List<StoredAccount> list = LoadAccounts();
            for (int i = 0; i < list.Count; i++)
            {
                bool match = (!string.IsNullOrEmpty(list[i].Login) && string.Equals(list[i].Login, norm, StringComparison.OrdinalIgnoreCase))
                    || string.Equals(list[i].Email, norm, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(list[i].Name, raw, StringComparison.OrdinalIgnoreCase);
                if (match)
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
                        string acctLogin = !string.IsNullOrEmpty(list[i].Login) ? list[i].Login : (IsValidEmail(list[i].Email) ? "" : list[i].Email);
                        string acctEmail = IsValidEmail(list[i].Email) ? list[i].Email : "";
                        UserProfile existingProf = !string.IsNullOrEmpty(acctEmail) ? FindAccountByEmail(acctEmail) : null;
                        string acctAv = ResolveAvatarPath(acctEmail, acctLogin, list[i].Name, true);
                        if (!string.IsNullOrEmpty(acctAv) && File.Exists(acctAv))
                        {
                            try
                            {
                                byte[] avBytes = File.ReadAllBytes(acctAv);
                                if (avBytes != null && avBytes.Length > 32)
                                    SaveAccountAvatarBytes(acctEmail, acctLogin, list[i].Name, avBytes);
                            }
                            catch { }
                        }
                        UserProfile prof = new UserProfile
                        {
                            Name = string.IsNullOrEmpty(list[i].Name) ? raw : list[i].Name,
                            Login = acctLogin,
                            Username = (existingProf != null && IsValidUsername(existingProf.Username) && !string.Equals(existingProf.Username, acctLogin, StringComparison.OrdinalIgnoreCase)) ? existingProf.Username : "",
                            NeedsMessengerUsername = (existingProf == null || !IsValidUsername(existingProf.Username) || string.Equals(existingProf.Username, acctLogin, StringComparison.OrdinalIgnoreCase)),
                            Email = acctEmail,
                            AvatarUrl = existingProf != null ? existingProf.AvatarUrl : "",
                            AvatarLocalPath = ResolveAvatarPath(acctEmail, acctLogin, list[i].Name, true),
                            Provider = "terralume"
                        };
                        if (saveImmediately) SaveProfile(prof);
                        return prof;
                    }
                    catch
                    {
                        error = "Не удалось проверить пароль.";
                        return null;
                    }
                }
            }
            error = "Аккаунт с таким логином не найден.";
            return null;
        }

        private static readonly Regex LoginRe = new Regex(@"^[a-z0-9._]{3,10}$", RegexOptions.Compiled);

        public static bool IsValidLogin(string raw)
        {
            string u = (raw ?? "").Trim().TrimStart('@').ToLowerInvariant();
            return LoginRe.IsMatch(u);
        }

        public static UserProfile RegisterLocalByLogin(string login, string password, string confirmPassword, out string error)
        {
            UserProfile mergeDummy;
            return RegisterLocalByLogin(login, password, confirmPassword, "", null, false, out mergeDummy, out error);
        }

        public static void DeleteAccount(UserProfile p)
        {
            if (p == null) return;
            try
            {
                string normLogin = NormalizeUsername(p.Login ?? "");
                string normEmail = (p.Email ?? "").Trim().ToLowerInvariant();
                List<StoredAccount> accs = LoadAccounts();
                int before = accs.Count;
                for (int i = accs.Count - 1; i >= 0; i--)
                {
                    bool matchEmail = !string.IsNullOrEmpty(normEmail) && string.Equals((accs[i].Email ?? "").Trim(), normEmail, StringComparison.OrdinalIgnoreCase);
                    bool matchLogin = !string.IsNullOrEmpty(normLogin) && (string.Equals(accs[i].Login ?? "", normLogin, StringComparison.OrdinalIgnoreCase)
                        || (!IsValidEmail(accs[i].Email) && string.Equals(accs[i].Email ?? "", normLogin, StringComparison.OrdinalIgnoreCase)));
                    if (matchEmail || matchLogin)
                        accs.RemoveAt(i);
                }
                if (accs.Count != before)
                    SaveAccounts(accs);
            }
            catch { }
            try
            {
                if (!string.IsNullOrEmpty(p.Email)) RemoveSavedProfile(p.Email);
                if (!string.IsNullOrEmpty(p.Name)) RemoveSavedProfile(p.Name);
            }
            catch { }
            DeleteAccountAvatar(p);
            try { SignOut(); } catch { }
            try { if (File.Exists(AvatarPath)) File.Delete(AvatarPath); } catch { }
        }

        public static bool IsLoginTaken(string login)
        {
            string norm = (login ?? "").Trim().TrimStart('@').ToLowerInvariant();
            if (string.IsNullOrEmpty(norm)) return false;
            List<StoredAccount> list = LoadAccounts();
            for (int i = 0; i < list.Count; i++)
            {
                if ((!string.IsNullOrEmpty(list[i].Login) && string.Equals(list[i].Login, norm, StringComparison.OrdinalIgnoreCase))
                    || (!IsValidEmail(list[i].Email) && string.Equals(list[i].Email, norm, StringComparison.OrdinalIgnoreCase)))
                    return true;
            }
            return false;
        }

        public static UserProfile RegisterLocalByLogin(string login, string password, string confirmPassword, string email, byte[] avatarBytes, bool allowMerge, out UserProfile mergeCandidate, out string error)
        {
            error = "";
            mergeCandidate = null;
            string raw = (login ?? "").Trim().TrimStart('@');
            if (!IsValidLogin(raw))
            {
                error = "Логин: от 3 до 10 символов (латиница, цифры, точка или _).";
                return null;
            }
            string norm = raw.ToLowerInvariant();
            string emailNorm = (email ?? "").Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(emailNorm))
            {
                error = "Введите почту.";
                return null;
            }
            if (!IsValidEmail(emailNorm))
            {
                error = "Введите корректную почту.";
                return null;
            }
            if (string.IsNullOrEmpty(password) || password.Length < 4)
            {
                error = "Пароль должен содержать минимум 4 символа.";
                return null;
            }
            if (!string.Equals(password, confirmPassword, StringComparison.Ordinal))
            {
                error = "Пароли не совпадают.";
                return null;
            }

            List<StoredAccount> list = LoadAccounts();
            for (int i = 0; i < list.Count; i++)
            {
                bool loginTaken = (!string.IsNullOrEmpty(list[i].Login) && string.Equals(list[i].Login, norm, StringComparison.OrdinalIgnoreCase))
                    || (!IsValidEmail(list[i].Email) && string.Equals(list[i].Email, norm, StringComparison.OrdinalIgnoreCase));
                if (loginTaken && !allowMerge)
                {
                    error = "Этот логин уже занят. Выберите другой.";
                    return null;
                }
            }

            if (!string.IsNullOrEmpty(emailNorm))
            {
                UserProfile found = FindAccountByEmail(emailNorm);
                if (found != null && !allowMerge)
                {
                    mergeCandidate = found;
                    return null;
                }
                if (found != null && allowMerge)
                {
                    // Объединяем: удаляем старые записи по этой почте/логину и сохраняем единый аккаунт
                    byte[] msalt = new byte[16];
                    using (RandomNumberGenerator rng = RandomNumberGenerator.Create())
                        rng.GetBytes(msalt);
                    for (int i = list.Count - 1; i >= 0; i--)
                    {
                        if (string.Equals(list[i].Email, emailNorm, StringComparison.OrdinalIgnoreCase)
                            || string.Equals(list[i].Login, norm, StringComparison.OrdinalIgnoreCase))
                            list.RemoveAt(i);
                    }
                    string mergedName = raw;
                    list.Add(new StoredAccount
                    {
                        Email = emailNorm,
                        Login = norm,
                        Name = mergedName,
                        SaltB64 = Convert.ToBase64String(msalt),
                        HashB64 = HashPassword(password, msalt)
                    });
                    SaveAccounts(list);

                    string mergedAvPath = "";
                    if (avatarBytes != null && avatarBytes.Length > 32)
                    {
                        SaveAccountAvatarBytes(emailNorm, norm, mergedName, avatarBytes);
                        mergedAvPath = GetAccountAvatarPath(emailNorm, norm, mergedName);
                    }
                    else if (!string.IsNullOrEmpty(found.AvatarLocalPath) && File.Exists(found.AvatarLocalPath))
                    {
                        try
                        {
                            byte[] fb = File.ReadAllBytes(found.AvatarLocalPath);
                            SaveAccountAvatarBytes(emailNorm, norm, mergedName, fb);
                            mergedAvPath = GetAccountAvatarPath(emailNorm, norm, mergedName);
                        }
                        catch { mergedAvPath = found.AvatarLocalPath; }
                    }
                    else if (!string.IsNullOrEmpty(found.AvatarUrl))
                    {
                        string dl = DownloadAvatarFromUrl(found.AvatarUrl);
                        if (!string.IsNullOrEmpty(dl) && File.Exists(dl))
                        {
                            try { SaveAccountAvatarBytes(emailNorm, norm, mergedName, File.ReadAllBytes(dl)); } catch { }
                            mergedAvPath = GetAccountAvatarPath(emailNorm, norm, mergedName);
                        }
                    }

                    string mergedUser = (IsValidUsername(found.Username) && !string.Equals(NormalizeUsername(found.Username), norm, StringComparison.OrdinalIgnoreCase))
                        ? found.Username : "";
                    UserProfile mergedProf = new UserProfile
                    {
                        Name = mergedName,
                        Login = norm,
                        Username = mergedUser,
                        UsernameChangedAtMs = !string.IsNullOrEmpty(mergedUser) ? found.UsernameChangedAtMs : 0,
                        NeedsMessengerUsername = string.IsNullOrEmpty(mergedUser),
                        Email = emailNorm,
                        AvatarUrl = (avatarBytes != null && avatarBytes.Length > 32) ? "" : (found.AvatarUrl ?? ""),
                        AvatarLocalPath = mergedAvPath,
                        Provider = "terralume"
                    };
                    RemoveSavedProfile(emailNorm);
                    SaveProfile(mergedProf);
                    return mergedProf;
                }
            }

            byte[] newSalt = new byte[16];
            using (RandomNumberGenerator rng = RandomNumberGenerator.Create())
                rng.GetBytes(newSalt);

            list.Add(new StoredAccount
            {
                Email = emailNorm,
                Login = norm,
                Name = raw,
                SaltB64 = Convert.ToBase64String(newSalt),
                HashB64 = HashPassword(password, newSalt)
            });
            SaveAccounts(list);

            string newAvPath = "";
            if (avatarBytes != null && avatarBytes.Length > 32)
            {
                SaveAccountAvatarBytes(emailNorm, norm, raw, avatarBytes);
                newAvPath = GetAccountAvatarPath(emailNorm, norm, raw);
            }
            else
            {
                try { if (File.Exists(AvatarPath)) File.Delete(AvatarPath); } catch { }
            }

            UserProfile newProf = new UserProfile
            {
                Name = raw,
                Login = norm,
                Username = "",
                NeedsMessengerUsername = true,
                Email = emailNorm,
                AvatarLocalPath = newAvPath,
                Provider = "terralume"
            };
            SaveProfile(newProf);
            return newProf;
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

        public static string GenerateRandomLogin(string avoidUsername)
        {
            const string alpha = "abcdefghjkmnpqrstuvwxyz23456789";
            byte[] buf = new byte[5];
            string avoid = NormalizeUsername(avoidUsername ?? "");
            for (int attempt = 0; attempt < 12; attempt++)
            {
                using (RandomNumberGenerator rng = RandomNumberGenerator.Create())
                    rng.GetBytes(buf);
                StringBuilder sb = new StringBuilder(8);
                sb.Append("tl_");
                for (int i = 0; i < buf.Length; i++)
                    sb.Append(alpha[buf[i] % alpha.Length]);
                string cand = sb.ToString();
                if (!string.Equals(cand, avoid, StringComparison.OrdinalIgnoreCase))
                    return cand;
            }
            return "tl_user1";
        }

        public static long GetLoginNextChangeMs(UserProfile p)
        {
            if (p == null || p.LoginChangedAtMs <= 0) return 0;
            long next = p.LoginChangedAtMs + UsernameCooldownMs;
            return next > NowUnixMs() ? next : 0;
        }

        public static void UpdateAccountLogin(string oldLogin, string email, string newLogin)
        {
            string nl = (newLogin ?? "").Trim().TrimStart('@');
            string nlNorm = nl.ToLowerInvariant();
            string olNorm = (oldLogin ?? "").Trim().TrimStart('@').ToLowerInvariant();
            string emNorm = (email ?? "").Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(nlNorm)) return;
            try
            {
                List<StoredAccount> accs = LoadAccounts();
                bool changed = false;
                for (int i = 0; i < accs.Count; i++)
                {
                    bool match = (!string.IsNullOrEmpty(olNorm) && string.Equals(accs[i].Login ?? "", olNorm, StringComparison.OrdinalIgnoreCase))
                        || (!string.IsNullOrEmpty(emNorm) && string.Equals((accs[i].Email ?? "").Trim(), emNorm, StringComparison.OrdinalIgnoreCase))
                        || (!string.IsNullOrEmpty(olNorm) && !IsValidEmail(accs[i].Email) && string.Equals(accs[i].Email ?? "", olNorm, StringComparison.OrdinalIgnoreCase));
                    if (match)
                    {
                        accs[i].Login = nlNorm;
                        accs[i].Name = nl;
                        if (!IsValidEmail(accs[i].Email) && string.IsNullOrEmpty(emNorm))
                            accs[i].Email = nlNorm;
                        changed = true;
                    }
                }
                if (changed) SaveAccounts(accs);
            }
            catch { }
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
                object oName, oLogin, oUser, oEmail, oPic, oProv, oNeed;
                string email = d.TryGetValue("email", out oEmail) ? Convert.ToString(oEmail) : "";
                string name = d.TryGetValue("name", out oName) ? Convert.ToString(oName) : "";
                string login = d.TryGetValue("login", out oLogin) ? Convert.ToString(oLogin) : "";
                string uname = d.TryGetValue("username", out oUser) ? Convert.ToString(oUser) : "";
                string pic = d.TryGetValue("avatar_url", out oPic) ? Convert.ToString(oPic) : "";
                string prov = d.TryGetValue("provider", out oProv) ? Convert.ToString(oProv) : "local";
                bool needsUser = false;
                if (d.TryGetValue("needs_username", out oNeed) && oNeed is bool) needsUser = (bool)oNeed;
                if (string.IsNullOrEmpty(email) && string.IsNullOrEmpty(name))
                    return null;
                if (needsUser || (prov == "terralume" && string.IsNullOrEmpty(uname)))
                {
                    uname = "";
                    needsUser = true;
                }
                else if (!IsValidUsername(uname))
                    uname = DeriveDefaultUsername(email, name);
                else
                    uname = uname.Trim().TrimStart('@').ToLowerInvariant();
                if (prov == "google" && string.IsNullOrEmpty(login))
                    login = GenerateRandomLogin(uname);
                return new UserProfile
                {
                    Name = string.IsNullOrEmpty(name) ? email : name,
                    Login = login,
                    LoginChangedAtMs = ReadLong(d, "login_changed_at_ms"),
                    Username = uname,
                    NeedsMessengerUsername = needsUser,
                    UsernameChangedAtMs = ReadLong(d, "username_changed_at_ms"),
                    Email = email,
                    AvatarUrl = pic,
                    AvatarLocalPath = ResolveAvatarPath(email, login, string.IsNullOrEmpty(name) ? email : name, true),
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
                if (p.Provider == "google" && string.IsNullOrEmpty(p.Login))
                    p.Login = GenerateRandomLogin(p.Username);
                if (!p.NeedsMessengerUsername && !IsValidUsername(p.Username) && p.Provider != "terralume")
                    p.Username = DeriveDefaultUsername(p.Email, p.Name);
                if (p.Provider == "terralume" && string.IsNullOrEmpty(p.Username))
                    p.NeedsMessengerUsername = true;
                Directory.CreateDirectory(DataDir);
                Dictionary<string, object> d = new Dictionary<string, object>();
                d["name"] = p.Name ?? "";
                d["login"] = p.Login ?? "";
                d["login_changed_at_ms"] = p.LoginChangedAtMs;
                d["username"] = p.Username ?? "";
                d["needs_username"] = p.NeedsMessengerUsername;
                d["username_changed_at_ms"] = p.UsernameChangedAtMs;
                d["email"] = p.Email ?? "";
                d["avatar_url"] = p.AvatarUrl ?? "";
                d["provider"] = p.Provider ?? "local";
                JavaScriptSerializer js = new JavaScriptSerializer();
                string tmp = ProfilePath + ".tmp";
                File.WriteAllText(tmp, js.Serialize(d), new UTF8Encoding(false));
                if (File.Exists(ProfilePath)) File.Delete(ProfilePath);
                File.Move(tmp, ProfilePath);
                // Если в активном avatar.bin лежит аватар, но в avatars\ его ещё нет — сохраняем копию на аккаунт
                if (!string.IsNullOrEmpty(p.AvatarLocalPath) && File.Exists(p.AvatarLocalPath))
                {
                    string acctAv = GetAccountAvatarPath(p.Email, p.Login, p.Name);
                    if (!string.IsNullOrEmpty(acctAv) && !string.Equals(p.AvatarLocalPath, acctAv, StringComparison.OrdinalIgnoreCase) && !File.Exists(acctAv))
                    {
                        try
                        {
                            Directory.CreateDirectory(AvatarsDir);
                            File.Copy(p.AvatarLocalPath, acctAv, false);
                            p.AvatarLocalPath = acctAv;
                        }
                        catch { }
                    }
                }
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
                    object oLogin, oNeed;
                    string login = d.TryGetValue("login", out oLogin) ? Convert.ToString(oLogin) : "";
                    string prov = d.TryGetValue("provider", out oProv) ? Convert.ToString(oProv) : "google";
                    bool needsU = false;
                    if (d.TryGetValue("needs_username", out oNeed) && oNeed is bool) needsU = (bool)oNeed;
                    if (!needsU && !IsValidUsername(uname) && prov != "terralume") uname = DeriveDefaultUsername(email, name);
                    if (prov == "google" && string.IsNullOrEmpty(login)) login = GenerateRandomLogin(uname);
                    list.Add(new UserProfile
                    {
                        Name = string.IsNullOrEmpty(name) ? email : name,
                        Login = login,
                        LoginChangedAtMs = ReadLong(d, "login_changed_at_ms"),
                        Username = uname,
                        NeedsMessengerUsername = needsU,
                        UsernameChangedAtMs = ReadLong(d, "username_changed_at_ms"),
                        Email = email,
                        AvatarUrl = d.TryGetValue("avatar_url", out oPic) ? Convert.ToString(oPic) : "",
                        AvatarLocalPath = ResolveAvatarPath(email, login, string.IsNullOrEmpty(name) ? email : name, false),
                        Provider = prov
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
                d["login"] = list[i].Login ?? "";
                d["login_changed_at_ms"] = list[i].LoginChangedAtMs;
                d["username"] = list[i].Username ?? "";
                d["needs_username"] = list[i].NeedsMessengerUsername;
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
                byte[] bytes = File.ReadAllBytes(sourceFilePath);
                using (MemoryStream ms = new MemoryStream(bytes))
                using (Image test = Image.FromStream(ms))
                {
                    if (profile != null)
                    {
                        SaveAccountAvatarBytes(profile.Email, profile.Login, profile.Name, bytes);
                        profile.AvatarLocalPath = GetAccountAvatarPath(profile.Email, profile.Login, profile.Name);
                    }
                    else
                    {
                        Directory.CreateDirectory(DataDir);
                        File.WriteAllBytes(AvatarPath, bytes);
                    }
                }
                if (profile != null)
                    SaveProfile(profile);
            }
            catch { }
        }

        public static void SignOut()
        {
            // Удаляем только активную сессию — сохранённые аватарки аккаунтов в avatars\ остаются!
            try { if (File.Exists(ProfilePath)) File.Delete(ProfilePath); } catch { }
            try { if (File.Exists(AvatarPath)) File.Delete(AvatarPath); } catch { }
        }

        public static Bitmap LoadAvatarBitmap(UserProfile p, int size, Color accent)
        {
            try
            {
                string ap = ResolveAvatarPath(p);
                if (!string.IsNullOrEmpty(ap) && File.Exists(ap))
                {
                    byte[] bytes = File.ReadAllBytes(ap);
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
                + ".tl-btn{width:100%;height:48px;margin-bottom:10px;border-radius:24px;border:none;background:" + accent + ";color:#FFFFFF;font-size:14.5px;font-weight:600;display:inline-flex;align-items:center;justify-content:center;gap:10px;cursor:pointer;transition:transform .12s,opacity .15s,box-shadow .15s;box-shadow:0 6px 20px color-mix(in srgb," + accent + " 38%,transparent)}"
                + ".tl-btn:hover{transform:translateY(-1px);opacity:0.94}"
                + ".add-btn{width:100%;height:42px;margin-top:10px;border-radius:21px;border:1px solid " + border + ";background:transparent;color:" + fg + ";font-size:13.5px;font-weight:600;cursor:pointer;transition:border-color .14s,background .14s}"
                + ".add-btn:hover{border-color:" + accent + ";background:" + hover + "}"
                + ".or-div{display:flex;align-items:center;gap:10px;margin:12px 0;color:" + muted + ";font-size:11.5px;font-weight:600;text-transform:uppercase;letter-spacing:0.6px}"
                + ".or-div::before,.or-div::after{content:\"\";flex:1;height:1px;background:" + border + "}"
                + ".view{display:none}.view.active{display:block;animation:tlFade .2s ease}"
                + "@keyframes tlFade{from{opacity:0;transform:translateY(6px)}to{opacity:1;transform:translateY(0)}}"
                + ".back-row{display:flex;align-items:center;margin:-10px 0 12px}"
                + ".back-btn{border:none;background:transparent;color:" + muted + ";font-size:13px;font-weight:600;cursor:pointer;padding:4px 8px;border-radius:8px;margin-left:-8px;transition:color .12s,background .12s}"
                + ".back-btn:hover{color:" + fg + ";background:" + hover + "}"
                + ".fld{text-align:left;margin-bottom:12px}"
                + ".fld label{display:block;font-size:12px;font-weight:600;color:" + muted + ";margin:0 0 6px 2px}"
                + ".pw-wrap{position:relative}"
                + ".in{width:100%;height:44px;border-radius:13px;border:1px solid " + border + ";background:" + bg + ";color:" + fg + ";font-family:inherit;font-size:14px;padding:0 14px;outline:none;transition:border-color .14s,box-shadow .14s}"
                + ".pw-wrap .in{padding-right:42px}"
                + ".in:focus{border-color:" + accent + ";box-shadow:0 0 0 3px color-mix(in srgb," + accent + " 20%,transparent)}"
                + ".pw-eye{position:absolute;right:8px;top:50%;transform:translateY(-50%);width:30px;height:30px;border:none;border-radius:8px;background:transparent;color:" + muted + ";cursor:pointer;font-size:15px;display:flex;align-items:center;justify-content:center}"
                + ".pw-eye:hover{color:" + fg + ";background:" + hover + "}"
                + ".sw-row{margin-top:14px;font-size:13px;color:" + muted + "}"
                + ".sw-link{border:none;background:transparent;color:" + accent + ";font-family:inherit;font-size:13px;font-weight:700;cursor:pointer;padding:0 2px}"
                + ".sw-link:hover{text-decoration:underline}"
                + ".form-err{display:none;margin:10px 0 12px;padding:9px 12px;border-radius:10px;background:rgba(220,38,38,0.12);border:1px solid rgba(220,38,38,0.35);color:" + (dark ? "#FCA5A5" : "#B91C1C") + ";font-size:12.5px;text-align:left;line-height:1.4}"
                + ".form-err.show{display:block}"
                + ".reg-av-wrap{display:flex;flex-direction:column;align-items:center;margin:0 0 14px;gap:6px}"
                + ".reg-av{position:relative;width:72px;height:72px;border-radius:50%;border:2px dashed " + border + ";background:" + bg + ";color:" + muted + ";display:flex;align-items:center;justify-content:center;cursor:pointer;overflow:hidden;transition:border-color .15s,transform .15s}"
                + ".reg-av:hover{border-color:" + accent + ";transform:scale(1.04)}"
                + ".reg-av img{width:100%;height:100%;object-fit:cover;display:none}"
                + ".reg-av.has img{display:block}.reg-av.has span{display:none}"
                + ".reg-av-btns{display:flex;align-items:center;gap:10px;font-size:12px}"
                + ".reg-av-lnk{border:none;background:transparent;color:" + accent + ";font-weight:600;cursor:pointer;font-family:inherit;font-size:12px}"
                + ".reg-av-lnk.del{color:" + muted + ";display:none}.reg-av-lnk.del.show{display:inline}"
                + ".merge-stage{position:relative;height:112px;display:flex;align-items:center;justify-content:center;margin:12px 0 10px}"
                + ".m-av{position:relative;width:74px;height:74px;border-radius:50%;border:3px solid " + accent + ";background:" + bg + ";color:" + accent + ";font-size:28px;font-weight:700;display:flex;align-items:center;justify-content:center;overflow:hidden;box-shadow:0 8px 24px rgba(0,0,0,0.28);transition:transform .85s cubic-bezier(.34,1.2,.42,1),opacity .5s ease,box-shadow .4s ease}"
                + ".m-av img{width:100%;height:100%;object-fit:cover;display:none}.m-av.has img{display:block}.m-av.has span{display:none}"
                + ".m-av.left{transform:translateX(-34px)}.m-av.right{transform:translateX(34px)}"
                + ".m-plus{position:absolute;font-size:22px;font-weight:700;color:" + muted + ";transition:opacity .3s ease,transform .4s ease}"
                + ".m-ring{position:absolute;width:82px;height:82px;border-radius:50%;border:3px solid " + accent + ";opacity:0;transform:scale(0.6);pointer-events:none}"
                + ".m-check{position:absolute;width:78px;height:78px;border-radius:50%;background:" + accent + ";color:#FFFFFF;font-size:34px;font-weight:700;display:flex;align-items:center;justify-content:center;opacity:0;transform:scale(0.3);box-shadow:0 0 34px color-mix(in srgb," + accent + " 65%,transparent);transition:opacity .35s ease,transform .45s cubic-bezier(.22,1.4,.36,1)}"
                + ".merge-stage.merging .m-av.left{transform:translateX(37px) scale(0.86);opacity:0.25}"
                + ".merge-stage.merging .m-av.right{transform:translateX(-37px) scale(0.86);opacity:0.25}"
                + ".merge-stage.merging .m-plus{opacity:0;transform:scale(0.4)}"
                + ".merge-stage.merged .m-av{opacity:0;transform:translateX(0) scale(0.4)}"
                + ".merge-stage.merged .m-plus{opacity:0}"
                + ".merge-stage.merged .m-ring{animation:tlBurst .7s ease-out forwards}"
                + ".merge-stage.merged .m-check{opacity:1;transform:scale(1)}"
                + "@keyframes tlBurst{0%{opacity:0.95;transform:scale(0.7)}100%{opacity:0;transform:scale(2.15)}}"
                + ".skip-link{margin-top:16px;background:transparent;border:none;color:" + muted + ";font-size:12.5px;cursor:pointer;text-decoration:underline}"
                + ".skip-link:hover{color:" + fg + "}"
                + ".err{margin:14px 0 0;padding:10px 12px;border-radius:10px;background:rgba(220,38,38,0.12);border:1px solid rgba(220,38,38,0.35);color:" + (dark ? "#FCA5A5" : "#B91C1C") + ";font-size:12.5px;text-align:left;line-height:1.45}"
                + ".note{margin-top:18px;font-size:11.5px;color:" + muted + ";line-height:1.5}"
                + "</style></head><body>"
                + "<div class=\"card\">"
                + "<svg class=\"logo\" viewBox=\"0 0 64 64\"><circle cx=\"32\" cy=\"32\" r=\"29\" fill=\"#0C0C0E\" stroke=\"rgba(255,255,255,0.35)\" stroke-width=\"1.4\"/><ellipse cx=\"32\" cy=\"32\" rx=\"22\" ry=\"7.5\" fill=\"none\" stroke=\"#FFFFFF\" stroke-width=\"3\" stroke-opacity=\"0.78\" transform=\"rotate(-24 32 32)\"/><circle cx=\"32\" cy=\"32\" r=\"14.5\" fill=\"#0C0C0E\"/><circle cx=\"32\" cy=\"32\" r=\"12.2\" fill=\"#FFFFFF\"/><circle cx=\"28.4\" cy=\"34.8\" r=\"9.2\" fill=\"#0C0C0E\"/><path d=\"M11.9 40.9 A22 7.5 -24 0 0 52.1 23.1\" fill=\"none\" stroke=\"#FFFFFF\" stroke-width=\"3.4\" stroke-linecap=\"round\"/></svg>"
                // Экран выбора способа входа
                + "<div class=\"view active\" id=\"v-main\">"
                + "<h1>Добро пожаловать</h1>"
                + "<p class=\"sub\">" + (saved.Count > 0 ? "Зайдите в сохранённый аккаунт или войдите снова." : "Войдите в аккаунт TerraLume или через Google.") + "</p>"
                + savedSb.ToString()
                + "<button class=\"tl-btn\" type=\"button\" onclick=\"showView('login')\">"
                + "<svg width=\"18\" height=\"18\" viewBox=\"0 0 64 64\"><circle cx=\"32\" cy=\"32\" r=\"26\" fill=\"none\" stroke=\"#FFFFFF\" stroke-width=\"5\"/><ellipse cx=\"32\" cy=\"32\" rx=\"22\" ry=\"7\" fill=\"none\" stroke=\"#FFFFFF\" stroke-width=\"4\" transform=\"rotate(-24 32 32)\"/></svg>"
                + "Войти с аккаунтом TerraLume</button>"
                + "<div class=\"or-div\">или</div>"
                + "<button class=\"g-btn\" type=\"button\" onclick=\"openGoogle()\">"
                + "<svg width=\"18\" height=\"18\" viewBox=\"0 0 24 24\"><path fill=\"#4285F4\" d=\"M23.5 12.27c0-.85-.08-1.68-.22-2.48H12v4.69h6.45c-.28 1.5-1.12 2.77-2.38 3.62v3h3.85c2.26-2.08 3.58-5.14 3.58-8.83z\"/><path fill=\"#34A853\" d=\"M12 24c3.24 0 5.95-1.08 7.93-2.91l-3.85-3c-1.08.72-2.45 1.16-4.08 1.16-3.13 0-5.78-2.11-6.73-4.96H1.29v3.1A12 12 0 0 0 12 24z\"/><path fill=\"#FBBC05\" d=\"M5.27 14.29a7.17 7.17 0 0 1 0-4.58v-3.1H1.29a12 12 0 0 0 0 10.78l3.98-3.1z\"/><path fill=\"#EA4335\" d=\"M12 4.75c1.77 0 3.35.61 4.6 1.8l3.42-3.42C17.95 1.19 15.24 0 12 0A12 12 0 0 0 1.29 6.61l3.98 3.1c.95-2.85 3.6-4.96 6.73-4.96z\"/></svg>"
                + (saved.Count > 0 ? "Выбрать аккаунт Google" : "Войти в аккаунт Google") + "</button>"
                + "<button class=\"add-btn\" type=\"button\" onclick=\"addNewGoogle()\">+ Добавить аккаунт Google</button>"
                + msgHtml
                + "<button type=\"button\" class=\"skip-link\" onclick=\"skipLogin()\">Продолжить без входа</button>"
                + "<div class=\"note\">Пароли аккаунтов TerraLume хранятся только в виде защищённого хэша PBKDF2 на вашем устройстве.</div>"
                + "</div>"
                // Экран входа в аккаунт TerraLume
                + "<form class=\"view\" id=\"v-login\" onsubmit=\"event.preventDefault();submitLogin();\">"
                + "<div class=\"back-row\"><button type=\"button\" class=\"back-btn\" onclick=\"showView('main')\">← Назад</button></div>"
                + "<h1>Вход в TerraLume</h1>"
                + "<p class=\"sub\">Введите логин и пароль от вашего аккаунта.</p>"
                + "<div class=\"fld\"><label for=\"liLogin\">Логин</label><input class=\"in\" id=\"liLogin\" type=\"text\" maxlength=\"32\" autocomplete=\"username\" spellcheck=\"false\" placeholder=\"Введите логин\"></div>"
                + "<div class=\"fld\"><label for=\"liPass\">Пароль</label><div class=\"pw-wrap\"><input class=\"in\" id=\"liPass\" type=\"password\" maxlength=\"128\" autocomplete=\"current-password\" placeholder=\"Введите пароль\"><button type=\"button\" class=\"pw-eye\" onclick=\"togglePw('liPass',this)\" title=\"Показать/скрыть\">👁</button></div></div>"
                + "<div class=\"form-err\" id=\"liErr\"></div>"
                + "<button type=\"submit\" class=\"tl-btn\">Войти</button>"
                + "<div class=\"sw-row\">Нет аккаунта? <button type=\"button\" class=\"sw-link\" onclick=\"showView('register')\">Создать</button></div>"
                + "</form>"
                // Экран создания аккаунта TerraLume
                + "<form class=\"view\" id=\"v-register\" onsubmit=\"event.preventDefault();submitRegister();\">"
                + "<div class=\"back-row\"><button type=\"button\" class=\"back-btn\" onclick=\"showView('login')\">← Назад</button></div>"
                + "<h1>Создать аккаунт</h1>"
                + "<p class=\"sub\">Придумайте логин, укажите почту и пароль.</p>"
                + "<div class=\"reg-av-wrap\">"
                + "<div class=\"reg-av\" id=\"rgAvBox\" onclick=\"pickRegAv()\" title=\"Выбрать аватарку\"><img id=\"rgAvImg\" alt=\"\"><span>📷</span></div>"
                + "<div class=\"reg-av-btns\"><button type=\"button\" class=\"reg-av-lnk\" onclick=\"pickRegAv()\">Добавить аватарку</button><button type=\"button\" class=\"reg-av-lnk del\" id=\"rgAvDel\" onclick=\"clearRegAv()\">Убрать</button></div>"
                + "</div>"
                + "<div class=\"fld\"><label for=\"rgLogin\">Впишите логин</label><input class=\"in\" id=\"rgLogin\" type=\"text\" maxlength=\"10\" autocomplete=\"username\" spellcheck=\"false\" placeholder=\"От 3 до 10 символов\"></div>"
                + "<div class=\"fld\"><label for=\"rgEmail\">Почта</label><input class=\"in\" id=\"rgEmail\" type=\"email\" maxlength=\"120\" autocomplete=\"email\" spellcheck=\"false\" placeholder=\"name@example.com\"></div>"
                + "<div class=\"fld\"><label for=\"rgPass\">Пароль</label><div class=\"pw-wrap\"><input class=\"in\" id=\"rgPass\" type=\"password\" maxlength=\"128\" autocomplete=\"new-password\" placeholder=\"Минимум 4 символа\"><button type=\"button\" class=\"pw-eye\" onclick=\"togglePw('rgPass',this)\" title=\"Показать/скрыть\">👁</button></div></div>"
                + "<div class=\"fld\"><label for=\"rgPass2\">Повторите пароль</label><div class=\"pw-wrap\"><input class=\"in\" id=\"rgPass2\" type=\"password\" maxlength=\"128\" autocomplete=\"new-password\" placeholder=\"Введите пароль ещё раз\"><button type=\"button\" class=\"pw-eye\" onclick=\"togglePw('rgPass2',this)\" title=\"Показать/скрыть\">👁</button></div></div>"
                + "<div class=\"form-err\" id=\"rgErr\"></div>"
                + "<button type=\"submit\" class=\"tl-btn\">Создать</button>"
                + "<div class=\"sw-row\">Уже есть аккаунт? <button type=\"button\" class=\"sw-link\" onclick=\"showView('login')\">Войти</button></div>"
                + "</form>"
                + "<div class=\"view\" id=\"v-verify\">"
                + "<div class=\"back-row\"><button type=\"button\" class=\"back-btn\" onclick=\"showView(VF_FLOW==='login'?'login':'register')\">← Назад</button></div>"
                + "<h1 id=\"vfTitle\">Подтвердите почту</h1>"
                + "<p class=\"sub\" id=\"vfSub\">Мы отправили 6-значный код на вашу почту.</p>"
                + "<div class=\"fld\"><label for=\"vfCode\">Код из письма (6 символов)</label><input class=\"in\" id=\"vfCode\" type=\"text\" maxlength=\"6\" autocomplete=\"one-time-code\" spellcheck=\"false\" placeholder=\"000000\" style=\"text-align:center;font-family:Consolas,monospace;font-size:22px;font-weight:700;letter-spacing:8px;height:52px\"></div>"
                + "<div class=\"form-err\" id=\"vfErr\"></div>"
                + "<button type=\"button\" class=\"tl-btn\" id=\"vfOkBtn\" onclick=\"submitVerify()\">Подтвердить</button>"
                + "<div class=\"sw-row\"><button type=\"button\" class=\"sw-link\" id=\"vfResendBtn\" onclick=\"resendCode()\">Отправить код повторно</button></div>"
                + "</div>"
                // Экран предложения объединить аккаунты
                + "<div class=\"view\" id=\"v-merge\">"
                + "<h1 id=\"mgTitle\">Найден аккаунт</h1>"
                + "<p class=\"sub\" id=\"mgSub\">С этой почтой уже есть аккаунт. Объединить их?</p>"
                + "<div class=\"merge-stage\" id=\"mgStage\">"
                + "<div class=\"m-av left\" id=\"mgAv1\"><img id=\"mgImg1\" alt=\"\"><span id=\"mgCh1\">T</span></div>"
                + "<span class=\"m-plus\">+</span>"
                + "<div class=\"m-av right\" id=\"mgAv2\"><img id=\"mgImg2\" alt=\"\"><span id=\"mgCh2\">G</span></div>"
                + "<div class=\"m-ring\"></div>"
                + "<div class=\"m-check\">✓</div>"
                + "</div>"
                + "<div id=\"mgBtns\">"
                + "<button type=\"button\" class=\"tl-btn\" onclick=\"confirmMerge()\">Объединить аккаунты</button>"
                + "<button type=\"button\" class=\"add-btn\" onclick=\"showView('register')\">Отмена</button>"
                + "</div>"
                + "<div class=\"note\" id=\"mgStatus\" style=\"display:none;font-size:13.5px;font-weight:700;color:" + accent + "\">Объединяем аккаунты…</div>"
                + "</div>"
                + "</div>"
                + "<script>"
                + "var REG_AV='';var PENDING_MERGE=null;var VF_TIMER=null;var VF_WAIT=0;var VF_FLOW='register';"
                + "function post(o){if(window.chrome&&window.chrome.webview){window.chrome.webview.postMessage(JSON.stringify(o));}}"
                + "function openGoogle(){post({action:'google_window'});}"
                + "function addNewGoogle(){post({action:'google_add_new'});}"
                + "function useSaved(k){post({action:'use_saved',key:k});}"
                + "function removeSaved(e,k){e.stopPropagation();post({action:'remove_saved',key:k});}"
                + "function skipLogin(){post({action:'skip_login'});}"
                + "function pickRegAv(){post({action:'pick_reg_avatar'});}"
                + "function clearRegAv(){REG_AV='';var box=document.getElementById('rgAvBox'),im=document.getElementById('rgAvImg'),dl=document.getElementById('rgAvDel');if(box)box.classList.remove('has');if(im)im.src='';if(dl)dl.classList.remove('show');post({action:'clear_reg_avatar'});}"
                + "function clearErrs(){var a=document.getElementById('liErr'),b=document.getElementById('rgErr'),c=document.getElementById('vfErr');if(a){a.textContent='';a.classList.remove('show');}if(b){b.textContent='';b.classList.remove('show');}if(c){c.textContent='';c.classList.remove('show');}}"
                + "function showErr(id,txt){var el=document.getElementById(id);if(!el)return;if(txt){el.textContent=txt;el.classList.add('show');}else{el.textContent='';el.classList.remove('show');}}"
                + "function showView(name){clearErrs();var vs=document.querySelectorAll('.view');for(var i=0;i<vs.length;i++)vs[i].classList.toggle('active',vs[i].id==='v-'+name);var st=document.getElementById('mgStage');if(st){st.classList.remove('merging');st.classList.remove('merged');}var mb=document.getElementById('mgBtns'),ms=document.getElementById('mgStatus');if(mb)mb.style.display='block';if(ms)ms.style.display='none';var f=name==='login'?'liLogin':(name==='register'?'rgLogin':(name==='verify'?'vfCode':''));if(f)setTimeout(function(){var el=document.getElementById(f);if(el)el.focus();},40);}"
                + "function togglePw(id,btn){var el=document.getElementById(id);if(!el)return;var show=el.type==='password';el.type=show?'text':'password';btn.style.opacity=show?'1':'0.65';}"
                + "function startResendTimer(){if(VF_TIMER)clearInterval(VF_TIMER);VF_WAIT=60;var btn=document.getElementById('vfResendBtn');if(!btn)return;btn.disabled=true;btn.textContent='Повторно через '+VF_WAIT+' с';VF_TIMER=setInterval(function(){VF_WAIT--;if(VF_WAIT<=0){clearInterval(VF_TIMER);VF_TIMER=null;btn.disabled=false;btn.textContent='Отправить код повторно';}else{btn.textContent='Повторно через '+VF_WAIT+' с';}},1000);}"
                + "function submitLogin(){clearErrs();var l=(document.getElementById('liLogin').value||'').trim(),p=document.getElementById('liPass').value||'';if(!l){showErr('liErr','Введите логин.');return;}if(!p){showErr('liErr','Введите пароль.');return;}post({action:'tl_login',login:l,password:p});}"
                + "function submitRegister(){clearErrs();var l=(document.getElementById('rgLogin').value||'').trim(),em=(document.getElementById('rgEmail').value||'').trim(),p=document.getElementById('rgPass').value||'',p2=document.getElementById('rgPass2').value||'';if(l.length<3||l.length>10){showErr('rgErr','Логин должен быть от 3 до 10 символов.');return;}if(!em){showErr('rgErr','Введите почту.');return;}if(!/^[^@\\s]+@[^@\\s]+\\.[^@\\s]+$/.test(em)){showErr('rgErr','Введите корректную почту.');return;}if(p.length<4){showErr('rgErr','Пароль должен содержать минимум 4 символа.');return;}if(p!==p2){showErr('rgErr','Пароли не совпадают.');return;}PENDING_MERGE={login:l,email:em,password:p,password2:p2};post({action:'tl_register',login:l,email:em,password:p,password2:p2});}"
                + "function submitVerify(){clearErrs();var c=(document.getElementById('vfCode').value||'').trim();if(c.length!==6){showErr('vfErr','Введите 6 символов из письма.');return;}post({action:'tl_verify_code',code:c});}"
                + "function resendCode(){if(VF_WAIT>0)return;clearErrs();post({action:'tl_resend_code'});startResendTimer();}"
                + "function setMergeAv(boxId,imgId,chId,src,ch){var bx=document.getElementById(boxId),im=document.getElementById(imgId),sp=document.getElementById(chId);if(sp)sp.textContent=(ch||'T').charAt(0).toUpperCase();if(src&&im&&bx){im.src=src;bx.classList.add('has');im.onerror=function(){bx.classList.remove('has');};}else if(bx){bx.classList.remove('has');}}"
                + "function confirmMerge(){if(!PENDING_MERGE)return;var st=document.getElementById('mgStage'),mb=document.getElementById('mgBtns'),ms=document.getElementById('mgStatus');if(mb)mb.style.display='none';if(ms){ms.textContent='Объединяем аватарки…';ms.style.display='block';}if(st)st.classList.add('merging');post({action:'tl_register_merge',login:PENDING_MERGE.login,email:PENDING_MERGE.email,password:PENDING_MERGE.password,password2:PENDING_MERGE.password2});setTimeout(function(){if(st){st.classList.remove('merging');st.classList.add('merged');}if(ms)ms.textContent='✓ Аккаунты объединены!';},680);setTimeout(function(){post({action:'tl_merge_done'});},1520);}"
                + "document.addEventListener('keydown',function(e){if(e.key==='Enter'&&document.getElementById('v-verify').classList.contains('active')){e.preventDefault();submitVerify();}});"
                + "if(window.chrome&&window.chrome.webview){window.chrome.webview.addEventListener('message',function(e){var d=e.data;if(typeof d==='string'){try{d=JSON.parse(d);}catch(_){return;}}if(!d)return;if(d.type==='tl_auth_err'){showErr(d.mode==='register'?'rgErr':(d.mode==='verify'?'vfErr':'liErr'),d.error||'Ошибка входа');}else if(d.type==='tl_verify_needed'){VF_FLOW=d.flow==='login'?'login':'register';document.getElementById('vfTitle').textContent=VF_FLOW==='login'?'Подтвердите вход':'Подтвердите почту';document.getElementById('vfSub').textContent=(VF_FLOW==='login'?'Для входа введите 6-значный код из письма, отправленного на ':'Мы отправили 6-значный код на ')+(d.email||'вашу почту')+'.';document.getElementById('vfCode').value='';showView('verify');startResendTimer();}else if(d.type==='tl_reg_avatar'){REG_AV=d.dataUri||'';var box=document.getElementById('rgAvBox'),im=document.getElementById('rgAvImg'),dl=document.getElementById('rgAvDel');if(REG_AV&&im&&box){im.src=REG_AV;box.classList.add('has');if(dl)dl.classList.add('show');}}else if(d.type==='tl_merge_offer'){document.getElementById('mgTitle').textContent='Найден аккаунт';document.getElementById('mgSub').textContent='Почта '+d.email+' уже связана с аккаунтом «'+(d.existingName||'Google')+'». Объединить с «'+(d.newName||'')+'»?';setMergeAv('mgAv1','mgImg1','mgCh1',REG_AV||d.newAvatar||'',d.newName||'T');setMergeAv('mgAv2','mgImg2','mgCh2',d.existingAvatar||'',d.existingName||'G');showView('merge');}});}"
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

    internal static class EmailOtpService
    {
        private static readonly string SmtpConfigPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "TerraLume", "smtp.json");
        private static readonly object OtpLock = new object();
        private static string _pendingEmail = "";
        private static string _pendingCode = "";
        private static DateTime _pendingExpiresUtc = DateTime.MinValue;
        private static bool _useLocalSmtpVerify;

        private static string GenerateSixCharCode()
        {
            const string digits = "0123456789";
            byte[] buf = new byte[6];
            using (RandomNumberGenerator rng = RandomNumberGenerator.Create())
                rng.GetBytes(buf);
            StringBuilder sb = new StringBuilder(6);
            for (int i = 0; i < 6; i++)
                sb.Append(digits[buf[i] % digits.Length]);
            return sb.ToString();
        }

        private static bool TrySendViaLocalSmtp(string toEmail, string code, out string error)
        {
            error = "";
            if (!File.Exists(SmtpConfigPath)) return false;
            try
            {
                string json = File.ReadAllText(SmtpConfigPath, Encoding.UTF8).TrimStart('\uFEFF');
                JavaScriptSerializer js = new JavaScriptSerializer();
                Dictionary<string, object> d = js.DeserializeObject(json) as Dictionary<string, object>;
                if (d == null) return false;
                object oh, op, ou, opw, ofr, ossl;
                string host = d.TryGetValue("host", out oh) ? (Convert.ToString(oh) ?? "").Trim() : "";
                int port = d.TryGetValue("port", out op) ? Convert.ToInt32(op) : 587;
                string user = d.TryGetValue("user", out ou) ? (Convert.ToString(ou) ?? "").Trim() : "";
                string pass = d.TryGetValue("password", out opw) ? (Convert.ToString(opw) ?? "") : "";
                string from = d.TryGetValue("from", out ofr) ? (Convert.ToString(ofr) ?? "").Trim() : user;
                bool ssl = !d.TryGetValue("ssl", out ossl) || Convert.ToBoolean(ossl);
                if (string.IsNullOrEmpty(host) || string.IsNullOrEmpty(user) || string.IsNullOrEmpty(pass))
                    return false;

                using (MailMessage msg = new MailMessage())
                {
                    msg.From = new MailAddress(from, "TerraLume");
                    msg.To.Add(new MailAddress(toEmail));
                    msg.Subject = "Код подтверждения TerraLume: " + code;
                    msg.IsBodyHtml = true;
                    msg.Body = "<div style='font-family:Segoe UI,sans-serif;max-width:440px;margin:0 auto;padding:24px;border:1px solid #e5e7eb;border-radius:16px'>"
                        + "<h2 style='margin:0 0 8px'>Подтверждение почты TerraLume</h2>"
                        + "<p style='color:#64748b;margin:0 0 18px'>Введите этот 6-значный код в браузере:</p>"
                        + "<div style='font-size:32px;font-weight:700;letter-spacing:10px;text-align:center;padding:14px;background:#f1f5f9;border-radius:12px'>" + code + "</div>"
                        + "<p style='color:#94a3b8;font-size:12px;margin:18px 0 0'>Код действует 10 минут. Если вы не запрашивали код — просто проигнорируйте письмо.</p></div>";
                    using (SmtpClient client = new SmtpClient(host, port))
                    {
                        client.EnableSsl = ssl;
                        client.Credentials = new NetworkCredential(user, pass);
                        client.Timeout = 10000;
                        client.Send(msg);
                    }
                }
                lock (OtpLock)
                {
                    _pendingEmail = toEmail.Trim().ToLowerInvariant();
                    _pendingCode = code;
                    _pendingExpiresUtc = DateTime.UtcNow.AddMinutes(10);
                    _useLocalSmtpVerify = true;
                }
                return true;
            }
            catch (Exception ex)
            {
                error = "Ошибка SMTP: " + ex.Message;
                return false;
            }
        }

        public static bool SendCode(string email, out string error)
        {
            error = "";
            string e = (email ?? "").Trim().ToLowerInvariant();
            if (!AuthService.IsValidEmail(e))
            {
                error = "Введите корректную почту.";
                return false;
            }

            // 1) Если пользователь настроил локальный smtp.json — отправляем 6-значный код напрямую
            string smtpErr;
            if (TrySendViaLocalSmtp(e, GenerateSixCharCode(), out smtpErr))
                return true;
            if (!string.IsNullOrEmpty(smtpErr))
            {
                error = smtpErr;
                return false;
            }

            // 2) Иначе используем Supabase Auth Email OTP (POST /auth/v1/otp)
            try
            {
                JavaScriptSerializer js = new JavaScriptSerializer();
                Dictionary<string, object> body = new Dictionary<string, object>();
                body["email"] = e;
                body["create_user"] = true;
                byte[] bytes = Encoding.UTF8.GetBytes(js.Serialize(body));

                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(ChatBackend.SupabaseUrl + "/auth/v1/otp");
                req.Method = "POST";
                req.Proxy = null;
                req.ContentType = "application/json";
                req.Accept = "application/json";
                req.Headers.Add("apikey", ChatBackend.PublishableKey);
                req.Timeout = 10000;
                req.ReadWriteTimeout = 10000;
                req.ContentLength = bytes.Length;
                using (Stream st = req.GetRequestStream())
                    st.Write(bytes, 0, bytes.Length);
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                {
                    if ((int)resp.StatusCode >= 200 && (int)resp.StatusCode < 300)
                    {
                        lock (OtpLock)
                        {
                            _pendingEmail = e;
                            _pendingCode = "";
                            _pendingExpiresUtc = DateTime.UtcNow.AddMinutes(10);
                            _useLocalSmtpVerify = false;
                        }
                        return true;
                    }
                }
                error = "Не удалось отправить код на почту.";
                return false;
            }
            catch (WebException wex)
            {
                string detail = ReadWebErrorMessage(wex);
                error = string.IsNullOrEmpty(detail)
                    ? "Не удалось отправить письмо. Настройте SMTP в Supabase (или %LOCALAPPDATA%\\TerraLume\\smtp.json)."
                    : ("Не удалось отправить письмо: " + detail);
                return false;
            }
            catch (Exception ex)
            {
                error = "Ошибка отправки кода: " + ex.Message;
                return false;
            }
        }

        public static bool VerifyCode(string email, string code, out string error)
        {
            error = "";
            string e = (email ?? "").Trim().ToLowerInvariant();
            string c = (code ?? "").Trim();
            if (c.Length != 6)
            {
                error = "Введите 6 символов из письма.";
                return false;
            }

            bool localMode;
            string expected;
            DateTime exp;
            string pendEmail;
            lock (OtpLock)
            {
                localMode = _useLocalSmtpVerify;
                expected = _pendingCode;
                exp = _pendingExpiresUtc;
                pendEmail = _pendingEmail;
            }

            if (localMode)
            {
                if (!string.Equals(pendEmail, e, StringComparison.OrdinalIgnoreCase) || DateTime.UtcNow > exp)
                {
                    error = "Срок действия кода истёк. Запросите новый.";
                    return false;
                }
                if (!string.Equals(expected, c, StringComparison.OrdinalIgnoreCase))
                {
                    error = "Неверный код. Проверьте письмо и попробуйте ещё раз.";
                    return false;
                }
                return true;
            }

            // Пробуем стандартный тип email, а при несовпадении типа токена в Supabase (неподтверждённый signup / magiclink) — резервные
            string[] tryTypes = new string[] { "email", "magiclink", "signup" };
            string lastDetail = "";
            for (int t = 0; t < tryTypes.Length; t++)
            {
                try
                {
                    JavaScriptSerializer js = new JavaScriptSerializer();
                    Dictionary<string, object> body = new Dictionary<string, object>();
                    body["type"] = tryTypes[t];
                    body["email"] = e;
                    body["token"] = c;
                    byte[] bytes = Encoding.UTF8.GetBytes(js.Serialize(body));

                    HttpWebRequest req = (HttpWebRequest)WebRequest.Create(ChatBackend.SupabaseUrl + "/auth/v1/verify");
                    req.Method = "POST";
                    req.Proxy = null;
                    req.ContentType = "application/json";
                    req.Accept = "application/json";
                    req.Headers.Add("apikey", ChatBackend.PublishableKey);
                    req.Timeout = 10000;
                    req.ReadWriteTimeout = 10000;
                    req.ContentLength = bytes.Length;
                    using (Stream st = req.GetRequestStream())
                        st.Write(bytes, 0, bytes.Length);
                    using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                    {
                        if ((int)resp.StatusCode >= 200 && (int)resp.StatusCode < 300)
                            return true;
                    }
                }
                catch (WebException wex)
                {
                    lastDetail = ReadWebErrorMessage(wex);
                }
                catch (Exception ex)
                {
                    error = "Ошибка проверки кода: " + ex.Message;
                    return false;
                }
            }
            if (!string.IsNullOrEmpty(lastDetail) && lastDetail.IndexOf("expired or is invalid", StringComparison.OrdinalIgnoreCase) >= 0)
                error = "Код неверный или устарел. Возьмите код из самого последнего письма.";
            else
                error = string.IsNullOrEmpty(lastDetail) ? "Неверный или просроченный код." : lastDetail;
            return false;
        }

        private static string ReadWebErrorMessage(WebException wex)
        {
            try
            {
                if (wex.Response == null) return "";
                using (StreamReader sr = new StreamReader(wex.Response.GetResponseStream(), Encoding.UTF8))
                {
                    string raw = sr.ReadToEnd();
                    JavaScriptSerializer js = new JavaScriptSerializer();
                    Dictionary<string, object> d = js.DeserializeObject(raw) as Dictionary<string, object>;
                    if (d != null)
                    {
                        object om;
                        if (d.TryGetValue("msg", out om) && om != null) return Convert.ToString(om);
                        if (d.TryGetValue("error_description", out om) && om != null) return Convert.ToString(om);
                        if (d.TryGetValue("message", out om) && om != null) return Convert.ToString(om);
                    }
                    return raw.Length > 180 ? raw.Substring(0, 180) : raw;
                }
            }
            catch { return ""; }
        }
    }
}
