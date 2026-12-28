using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Web.Script.Serialization;

namespace TerraLume
{
    internal sealed class OnlineMessage
    {
        public long Id;
        public string FromUser;
        public string ToUser;
        public string Body;
        public long TsMs;
        public bool IsRead;
    }

    internal sealed class OnlineUser
    {
        public string Username;
        public string DisplayName;
        public string AvatarUrl = "";
        public long LastSeenMs;
        public string TypingTo = "";
        public long TypingAtMs;
    }

    internal sealed class LinkPreviewInfo
    {
        public string Url = "";
        public string Domain = "";
        public string Title = "";
        public string Description = "";
    }

    internal static class ChatBackend
    {
        public const string SupabaseUrl = "https://qnpxpphqsrwooamplswu.supabase.co";
        public const string PublishableKey = "sb_publishable_Elg7ODH8U9FePFpxoptfKQ_W7DAnECo";
        private static bool _avatarColAvailable = true;
        private static bool _typingColsAvailable = true;
        private static bool _readColAvailable = true;

        static ChatBackend()
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
        }

        private static bool IsMissingColError(WebException wex, string colName)
        {
            try
            {
                if (wex == null || wex.Response == null) return false;
                HttpWebResponse hr = wex.Response as HttpWebResponse;
                if (hr == null || (int)hr.StatusCode != 400) return false;
                using (StreamReader sr = new StreamReader(hr.GetResponseStream(), Encoding.UTF8))
                {
                    string body = sr.ReadToEnd();
                    return body != null && body.IndexOf(colName, StringComparison.OrdinalIgnoreCase) >= 0;
                }
            }
            catch { return false; }
        }

        private static bool IsMissingAvatarColError(WebException wex)
        {
            return IsMissingColError(wex, "avatar_url");
        }

        private static long ParseIsoMs(object val)
        {
            if (val == null) return 0;
            DateTime dt;
            if (DateTime.TryParse(Convert.ToString(val), null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out dt))
                return ToUnixMs(dt);
            return 0;
        }

        private static HttpWebRequest CreateReq(string pathAndQuery, string method)
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(SupabaseUrl + pathAndQuery);
            req.Method = method;
            req.Proxy = null;
            req.KeepAlive = true;
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            req.ServicePoint.Expect100Continue = false;
            req.ServicePoint.UseNagleAlgorithm = false;
            req.Headers.Add("apikey", PublishableKey);
            req.Accept = "application/json";
            req.Timeout = 6000;
            req.ReadWriteTimeout = 6000;
            return req;
        }

        public static bool RegisterOrTouchUser(string username, string displayName)
        {
            return RegisterOrTouchUser(username, displayName, "");
        }

        public static bool RegisterOrTouchUser(string username, string displayName, string avatarUrl)
        {
            string u = AuthService.NormalizeUsername(username);
            if (!AuthService.IsValidUsername(u)) return false;
            string name = (displayName ?? u).Trim();
            if (name.Length > 48) name = name.Substring(0, 48);
            string av = (avatarUrl ?? "").Trim();
            if (av.Length > 26000) av = "";

            for (int attempt = 0; attempt < 2; attempt++)
            {
                bool sendAv = (_avatarColAvailable && attempt == 0 && !string.IsNullOrEmpty(av));
                try
                {
                    JavaScriptSerializer js = new JavaScriptSerializer();
                    Dictionary<string, string> body = new Dictionary<string, string>();
                    body["username"] = u;
                    body["display_name"] = name;
                    body["last_seen_at"] = DateTime.UtcNow.ToString("o");
                    if (sendAv) body["avatar_url"] = av;
                    byte[] bytes = Encoding.UTF8.GetBytes(js.Serialize(body));

                    HttpWebRequest req = CreateReq("/rest/v1/tl_users?on_conflict=username", "POST");
                    req.ContentType = "application/json";
                    req.Headers.Add("Prefer", "resolution=merge-duplicates,return=minimal");
                    req.ContentLength = bytes.Length;
                    using (Stream st = req.GetRequestStream())
                        st.Write(bytes, 0, bytes.Length);
                    using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                    {
                        return (int)resp.StatusCode >= 200 && (int)resp.StatusCode < 300;
                    }
                }
                catch (WebException wex)
                {
                    if (sendAv && IsMissingAvatarColError(wex))
                    {
                        _avatarColAvailable = false;
                        continue;
                    }
                    return false;
                }
                catch
                {
                    return false;
                }
            }
            return false;
        }

        public static OnlineUser GetUser(string username)
        {
            string u = AuthService.NormalizeUsername(username);
            if (!AuthService.IsValidUsername(u)) return null;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                bool wantAv = (_avatarColAvailable && attempt == 0);
                try
                {
                    string sel = wantAv ? "username,display_name,avatar_url" : "username,display_name";
                    string path = "/rest/v1/tl_users?username=eq." + Uri.EscapeDataString(u) + "&select=" + sel + "&limit=1";
                    HttpWebRequest req = CreateReq(path, "GET");
                    string json;
                    using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                    using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                        json = sr.ReadToEnd();
                    JavaScriptSerializer js = new JavaScriptSerializer();
                    object[] arr = js.DeserializeObject(json) as object[];
                    if (arr == null || arr.Length == 0) return null;
                    Dictionary<string, object> d = arr[0] as Dictionary<string, object>;
                    if (d == null) return null;
                    object ou, od, oa;
                    string uname = d.TryGetValue("username", out ou) ? Convert.ToString(ou) : "";
                    if (string.IsNullOrEmpty(uname)) return null;
                    string dname = d.TryGetValue("display_name", out od) ? (Convert.ToString(od) ?? "").Trim() : "";
                    string av = (wantAv && d.TryGetValue("avatar_url", out oa) && oa != null) ? Convert.ToString(oa) : "";
                    return new OnlineUser { Username = uname, DisplayName = string.IsNullOrEmpty(dname) ? uname : dname, AvatarUrl = av ?? "" };
                }
                catch (WebException wex)
                {
                    if (wantAv && IsMissingAvatarColError(wex)) { _avatarColAvailable = false; continue; }
                    return null;
                }
                catch
                {
                    return null;
                }
            }
            return null;
        }

        public static Dictionary<string, string> GetUsersMap(List<string> usernames)
        {
            Dictionary<string, string> avMap;
            return GetUsersInfo(usernames, out avMap);
        }

        public static void SetTyping(string fromUser, string toUser)
        {
            if (!_typingColsAvailable) return;
            string me = AuthService.NormalizeUsername(fromUser);
            if (!AuthService.IsValidUsername(me)) return;
            string peer = AuthService.NormalizeUsername(toUser ?? "");
            try
            {
                JavaScriptSerializer js = new JavaScriptSerializer();
                Dictionary<string, object> body = new Dictionary<string, object>();
                body["typing_to"] = peer;
                body["typing_at"] = string.IsNullOrEmpty(peer) ? (object)null : DateTime.UtcNow.ToString("o");
                body["last_seen_at"] = DateTime.UtcNow.ToString("o");
                byte[] bytes = Encoding.UTF8.GetBytes(js.Serialize(body));

                HttpWebRequest req = CreateReq("/rest/v1/tl_users?username=eq." + Uri.EscapeDataString(me), "PATCH");
                req.ContentType = "application/json";
                req.Headers.Add("Prefer", "return=minimal");
                req.ContentLength = bytes.Length;
                using (Stream st = req.GetRequestStream())
                    st.Write(bytes, 0, bytes.Length);
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse()) { }
            }
            catch (WebException wex)
            {
                if (IsMissingColError(wex, "typing_to") || IsMissingColError(wex, "typing_at"))
                    _typingColsAvailable = false;
            }
            catch { }
        }

        public static void MarkRead(string myUser, string peerUser)
        {
            if (!_readColAvailable) return;
            string me = AuthService.NormalizeUsername(myUser);
            string peer = AuthService.NormalizeUsername(peerUser);
            if (!AuthService.IsValidUsername(me) || !AuthService.IsValidUsername(peer)) return;
            try
            {
                JavaScriptSerializer js = new JavaScriptSerializer();
                Dictionary<string, object> body = new Dictionary<string, object>();
                body["read_at"] = DateTime.UtcNow.ToString("o");
                byte[] bytes = Encoding.UTF8.GetBytes(js.Serialize(body));
                string path = "/rest/v1/tl_messages?from_user=eq." + Uri.EscapeDataString(peer)
                    + "&to_user=eq." + Uri.EscapeDataString(me)
                    + "&read_at=is.null";
                HttpWebRequest req = CreateReq(path, "PATCH");
                req.ContentType = "application/json";
                req.Headers.Add("Prefer", "return=minimal");
                req.ContentLength = bytes.Length;
                using (Stream st = req.GetRequestStream())
                    st.Write(bytes, 0, bytes.Length);
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse()) { }
            }
            catch (WebException wex)
            {
                if (IsMissingColError(wex, "read_at"))
                    _readColAvailable = false;
            }
            catch { }
        }

        public static Dictionary<string, string> GetUsersInfo(List<string> usernames, out Dictionary<string, string> avatarsMap)
        {
            Dictionary<string, object> presMap;
            return GetUsersFull(usernames, out avatarsMap, out presMap);
        }

        public static Dictionary<string, string> GetUsersFull(List<string> usernames, out Dictionary<string, string> avatarsMap, out Dictionary<string, object> presenceMap)
        {
            Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            avatarsMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            presenceMap = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            if (usernames == null || usernames.Count == 0) return map;
            StringBuilder inList = new StringBuilder();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < usernames.Count && i < 100; i++)
            {
                string u = AuthService.NormalizeUsername(usernames[i]);
                if (!AuthService.IsValidUsername(u) || !seen.Add(u)) continue;
                if (inList.Length > 0) inList.Append(',');
                inList.Append(u);
            }
            if (inList.Length == 0) return map;

            for (int attempt = 0; attempt < 3; attempt++)
            {
                bool wantAv = _avatarColAvailable;
                bool wantTy = _typingColsAvailable;
                string sel = "username,display_name,last_seen_at";
                if (wantAv) sel += ",avatar_url";
                if (wantTy) sel += ",typing_to,typing_at";
                try
                {
                    string path = "/rest/v1/tl_users?username=in.(" + Uri.EscapeDataString(inList.ToString()) + ")&select=" + sel;
                    HttpWebRequest req = CreateReq(path, "GET");
                    string json;
                    using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                    using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                        json = sr.ReadToEnd();
                    JavaScriptSerializer js = new JavaScriptSerializer();
                    object[] arr = js.DeserializeObject(json) as object[];
                    if (arr == null) return map;
                    for (int i = 0; i < arr.Length; i++)
                    {
                        Dictionary<string, object> d = arr[i] as Dictionary<string, object>;
                        if (d == null) continue;
                        object ou, od, oa, ols, ott, ota;
                        string uname = d.TryGetValue("username", out ou) ? Convert.ToString(ou) : "";
                        string dname = d.TryGetValue("display_name", out od) ? (Convert.ToString(od) ?? "").Trim() : "";
                        string av = (wantAv && d.TryGetValue("avatar_url", out oa) && oa != null) ? Convert.ToString(oa) : "";
                        long lastSeen = d.TryGetValue("last_seen_at", out ols) ? ParseIsoMs(ols) : 0;
                        string typTo = (wantTy && d.TryGetValue("typing_to", out ott) && ott != null) ? Convert.ToString(ott) : "";
                        long typAt = (wantTy && d.TryGetValue("typing_at", out ota)) ? ParseIsoMs(ota) : 0;
                        if (!string.IsNullOrEmpty(uname))
                        {
                            map[uname] = string.IsNullOrEmpty(dname) ? uname : dname;
                            if (!string.IsNullOrEmpty(av)) avatarsMap[uname] = av;
                            Dictionary<string, object> pd = new Dictionary<string, object>();
                            pd["lastSeenMs"] = lastSeen;
                            pd["typingTo"] = typTo ?? "";
                            pd["typingAtMs"] = typAt;
                            presenceMap[uname] = pd;
                        }
                    }
                    return map;
                }
                catch (WebException wex)
                {
                    if (wantAv && IsMissingAvatarColError(wex)) { _avatarColAvailable = false; continue; }
                    if (wantTy && (IsMissingColError(wex, "typing_to") || IsMissingColError(wex, "typing_at"))) { _typingColsAvailable = false; continue; }
                    break;
                }
                catch { break; }
            }
            return map;
        }

        public static List<OnlineUser> SearchUsers(string query, string excludeMe)
        {
            List<OnlineUser> list = new List<OnlineUser>();
            string q = AuthService.NormalizeUsername(query);
            if (q.Length < 1) return list;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                bool wantAv = (_avatarColAvailable && attempt == 0);
                try
                {
                    string sel = wantAv ? "username,display_name,avatar_url" : "username,display_name";
                    string path = "/rest/v1/tl_users?username=ilike.*" + Uri.EscapeDataString(q) + "*&select=" + sel + "&order=last_seen_at.desc&limit=10";
                    HttpWebRequest req = CreateReq(path, "GET");
                    string json;
                    using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                    using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                        json = sr.ReadToEnd();

                    JavaScriptSerializer js = new JavaScriptSerializer();
                    object[] arr = js.DeserializeObject(json) as object[];
                    if (arr == null) return list;
                    for (int i = 0; i < arr.Length; i++)
                    {
                        Dictionary<string, object> d = arr[i] as Dictionary<string, object>;
                        if (d == null) continue;
                        object ou, od, oa;
                        string u = d.TryGetValue("username", out ou) ? Convert.ToString(ou) : "";
                        if (string.IsNullOrEmpty(u)) continue;
                        if (!string.IsNullOrEmpty(excludeMe) && string.Equals(u, excludeMe, StringComparison.OrdinalIgnoreCase))
                            continue;
                        string av = (wantAv && d.TryGetValue("avatar_url", out oa) && oa != null) ? Convert.ToString(oa) : "";
                        list.Add(new OnlineUser
                        {
                            Username = u,
                            DisplayName = d.TryGetValue("display_name", out od) ? (Convert.ToString(od) ?? u) : u,
                            AvatarUrl = av ?? ""
                        });
                    }
                    return list;
                }
                catch (WebException wex)
                {
                    if (wantAv && IsMissingAvatarColError(wex)) { _avatarColAvailable = false; continue; }
                    return list;
                }
                catch { return list; }
            }
            return list;
        }

        public static OnlineMessage SendMessage(string fromUser, string toUser, string body, out string error)
        {
            error = "";
            string from = AuthService.NormalizeUsername(fromUser);
            string to = AuthService.NormalizeUsername(toUser);
            string text = (body ?? "").Trim();
            if (!AuthService.IsValidUsername(from))
            {
                error = "Сначала задайте свой @username.";
                return null;
            }
            if (!AuthService.IsValidUsername(to))
            {
                error = "Некорректный @username получателя.";
                return null;
            }
            if (text.Length == 0)
            {
                error = "Пустое сообщение.";
                return null;
            }
            bool isRichPayload = text.StartsWith("::TL_IMG::", StringComparison.Ordinal)
                || text.StartsWith("::TL_FILE::", StringComparison.Ordinal);
            if (!isRichPayload && text.Length > 2000) text = text.Substring(0, 2000);
            if (isRichPayload && text.Length > 680000)
            {
                error = "Файл слишком большой для отправки в чат.";
                return null;
            }

            OnlineUser recipient = GetUser(to);
            if (recipient == null)
            {
                error = "Пользователь @" + to + " не найден.";
                return null;
            }

            try
            {
                JavaScriptSerializer js = new JavaScriptSerializer();
                Dictionary<string, string> payload = new Dictionary<string, string>();
                payload["from_user"] = from;
                payload["to_user"] = to;
                payload["body"] = text;
                byte[] bytes = Encoding.UTF8.GetBytes(js.Serialize(payload));

                HttpWebRequest req = CreateReq("/rest/v1/tl_messages", "POST");
                req.ContentType = "application/json";
                req.Headers.Add("Prefer", "return=representation");
                req.ContentLength = bytes.Length;
                using (Stream st = req.GetRequestStream())
                    st.Write(bytes, 0, bytes.Length);

                string json;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    json = sr.ReadToEnd();

                List<OnlineMessage> parsed = ParseMessages(json);
                if (parsed.Count > 0) return parsed[0];
                return new OnlineMessage { FromUser = from, ToUser = to, Body = text, TsMs = ToUnixMs(DateTime.UtcNow) };
            }
            catch (WebException wex)
            {
                string respBody = "";
                try
                {
                    if (wex.Response != null)
                        using (StreamReader sr = new StreamReader(wex.Response.GetResponseStream(), Encoding.UTF8))
                            respBody = sr.ReadToEnd();
                }
                catch { }
                if (respBody.IndexOf("tl_messages_body_check", StringComparison.OrdinalIgnoreCase) >= 0 || respBody.IndexOf("23514", StringComparison.OrdinalIgnoreCase) >= 0)
                    error = "База чата ограничивает длину сообщения (2000 симв.). Обновите CHECK-ограничение в Supabase SQL Editor.";
                else if (!string.IsNullOrEmpty(respBody))
                    error = "Ошибка сервера: " + respBody;
                else
                    error = wex.Message;
                return null;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return null;
            }
        }

        public static List<OnlineMessage> FetchAllForUser(string myUser, out bool ok)
        {
            ok = false;
            List<OnlineMessage> list = new List<OnlineMessage>();
            string me = AuthService.NormalizeUsername(myUser);
            if (!AuthService.IsValidUsername(me)) return list;
            try
            {
                string filter = Uri.EscapeDataString("(from_user.eq." + me + ",to_user.eq." + me + ")");
                string path = "/rest/v1/tl_messages?or=" + filter + "&order=created_at.asc&limit=400";
                HttpWebRequest req = CreateReq(path, "GET");
                string json;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    json = sr.ReadToEnd();
                list = ParseMessages(json);
                ok = true;
            }
            catch { }
            return list;
        }

        private static List<OnlineMessage> ParseMessages(string json)
        {
            List<OnlineMessage> list = new List<OnlineMessage>();
            if (string.IsNullOrEmpty(json)) return list;
            JavaScriptSerializer js = new JavaScriptSerializer();
            js.MaxJsonLength = 8 * 1024 * 1024;
            object[] arr = js.DeserializeObject(json) as object[];
            if (arr == null) return list;
            for (int i = 0; i < arr.Length; i++)
            {
                Dictionary<string, object> d = arr[i] as Dictionary<string, object>;
                if (d == null) continue;
                object oi, of, ot, ob, oc, ora;
                long id = 0;
                if (d.TryGetValue("id", out oi) && oi != null)
                    try { id = Convert.ToInt64(oi); } catch { }
                string from = d.TryGetValue("from_user", out of) ? (Convert.ToString(of) ?? "") : "";
                string to = d.TryGetValue("to_user", out ot) ? (Convert.ToString(ot) ?? "") : "";
                string body = d.TryGetValue("body", out ob) ? (Convert.ToString(ob) ?? "") : "";
                long tsMs = ToUnixMs(DateTime.UtcNow);
                if (d.TryGetValue("created_at", out oc) && oc != null)
                {
                    DateTime dt;
                    if (DateTime.TryParse(Convert.ToString(oc), null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out dt))
                        tsMs = ToUnixMs(dt);
                }
                bool isRead = false;
                if (d.TryGetValue("read_at", out ora) && ora != null && !string.IsNullOrEmpty(Convert.ToString(ora)))
                    isRead = true;
                if (string.IsNullOrEmpty(from) || string.IsNullOrEmpty(to)) continue;
                list.Add(new OnlineMessage
                {
                    Id = id,
                    FromUser = from,
                    ToUser = to,
                    Body = body,
                    TsMs = tsMs,
                    IsRead = isRead
                });
            }
            return list;
        }

        private static readonly object _lpLock = new object();
        private static readonly Dictionary<string, LinkPreviewInfo> _lpCache = new Dictionary<string, LinkPreviewInfo>(StringComparer.OrdinalIgnoreCase);

        public static LinkPreviewInfo FetchLinkPreview(string rawUrl)
        {
            if (string.IsNullOrEmpty(rawUrl)) return null;
            Uri uri;
            if (!Uri.TryCreate(rawUrl.Trim(), UriKind.Absolute, out uri)) return null;
            if (uri.Scheme != "http" && uri.Scheme != "https") return null;
            string host = (uri.Host ?? "").ToLowerInvariant();
            if (string.IsNullOrEmpty(host) || host == "localhost" || host == "127.0.0.1" || host.StartsWith("192.168.") || host.StartsWith("10."))
                return null;
            string key = uri.AbsoluteUri;
            lock (_lpLock)
            {
                LinkPreviewInfo cached;
                if (_lpCache.TryGetValue(key, out cached)) return cached;
            }
            string domain = host.StartsWith("www.") ? host.Substring(4) : host;
            LinkPreviewInfo info = new LinkPreviewInfo { Url = key, Domain = domain, Title = domain, Description = "" };
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(key);
                req.Method = "GET";
                req.Proxy = null;
                req.Timeout = 3500;
                req.ReadWriteTimeout = 3500;
                req.AllowAutoRedirect = true;
                req.MaximumAutomaticRedirections = 3;
                req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/126.0 Safari/537.36";
                req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                {
                    string ct = (resp.ContentType ?? "").ToLowerInvariant();
                    if (ct.Contains("text/html") || ct.Contains("application/xhtml"))
                    {
                        using (Stream st = resp.GetResponseStream())
                        {
                            byte[] buf = new byte[48 * 1024];
                            int total = 0, r;
                            while (total < buf.Length && (r = st.Read(buf, total, buf.Length - total)) > 0)
                                total += r;
                            string html = Encoding.UTF8.GetString(buf, 0, total);
                            string ogT = ExtractMetaContent(html, "og:title");
                            if (string.IsNullOrEmpty(ogT))
                            {
                                System.Text.RegularExpressions.Match mt = System.Text.RegularExpressions.Regex.Match(html, @"<title[^>]*>(.*?)</title>", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Singleline);
                                if (mt.Success) ogT = mt.Groups[1].Value;
                            }
                            string ogD = ExtractMetaContent(html, "og:description");
                            if (string.IsNullOrEmpty(ogD)) ogD = ExtractMetaContent(html, "description");
                            ogT = CleanHtmlText(ogT);
                            ogD = CleanHtmlText(ogD);
                            if (!string.IsNullOrEmpty(ogT)) info.Title = ogT.Length > 84 ? ogT.Substring(0, 84) + "…" : ogT;
                            if (!string.IsNullOrEmpty(ogD)) info.Description = ogD.Length > 130 ? ogD.Substring(0, 130) + "…" : ogD;
                        }
                    }
                }
            }
            catch { }
            lock (_lpLock)
            {
                if (_lpCache.Count > 120) _lpCache.Clear();
                _lpCache[key] = info;
            }
            return info;
        }

        private static string ExtractMetaContent(string html, string name)
        {
            if (string.IsNullOrEmpty(html)) return "";
            string pat1 = "<meta[^>]+(?:property|name)=[\"']" + System.Text.RegularExpressions.Regex.Escape(name) + "[\"'][^>]+content=[\"']([^\"']+)[\"']";
            string pat2 = "<meta[^>]+content=[\"']([^\"']+)[\"'][^>]+(?:property|name)=[\"']" + System.Text.RegularExpressions.Regex.Escape(name) + "[\"']";
            System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(html, pat1, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (!m.Success) m = System.Text.RegularExpressions.Regex.Match(html, pat2, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            return m.Success ? m.Groups[1].Value : "";
        }

        private static string CleanHtmlText(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = System.Net.WebUtility.HtmlDecode(s);
            s = System.Text.RegularExpressions.Regex.Replace(s, @"\s+", " ").Trim();
            return s;
        }

        private static long ToUnixMs(DateTime utc)
        {
            DateTime epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            return (long)(utc.ToUniversalTime() - epoch).TotalMilliseconds;
        }

        private static readonly object _chimeLock = new object();
        private static byte[] _chimeWav;
        private static MemoryStream _chimeStream;
        private static System.Media.SoundPlayer _chimePlayer;

        public static void PlayNotificationChime()
        {
            try
            {
                lock (_chimeLock)
                {
                    if (_chimeWav == null)
                        _chimeWav = BuildChimeWav();
                    if (_chimeStream == null)
                    {
                        _chimeStream = new MemoryStream(_chimeWav);
                        _chimePlayer = new System.Media.SoundPlayer(_chimeStream);
                        _chimePlayer.Load();
                    }
                    else
                    {
                        _chimeStream.Position = 0;
                    }
                    _chimePlayer.Play();
                }
            }
            catch
            {
                try { System.Media.SystemSounds.Asterisk.Play(); } catch { }
            }
        }

        // Чистый, шёлковый стерео-звук уведомления (тёплый перезвон D5–A5–D6, 44.1 кГц, без искажений и «песка»)
        private static byte[] BuildChimeWav()
        {
            int sampleRate = 44100;
            int totalSamples = (int)(sampleRate * 0.72);
            double[] left = new double[totalSamples];
            double[] right = new double[totalSamples];

            // Мягкая открытая квинта + октава (D5 → A5 → D6): чистые синусы без вибрато и резких гармоник
            double[] freqs = new double[] { 587.33, 880.00, 1174.66 }; // D5 -> A5 -> D6 (мягкий кристальный перезвон)
            double[] starts = new double[] { 0.000, 0.068, 0.140 };
            double[] amps = new double[] { 0.52, 0.46, 0.28 };
            double[] decays = new double[] { 5.4, 5.0, 4.6 };
            double[] pans = new double[] { -0.14, 0.06, 0.18 };

            for (int n = 0; n < freqs.Length; n++)
            {
                double f = freqs[n];
                double t0 = starts[n];
                double amp = amps[n];
                double dec = decays[n];
                double pan = pans[n];
                double gL = Math.Sqrt(0.5 * (1.0 - pan));
                double gR = Math.Sqrt(0.5 * (1.0 + pan));

                int iStart = (int)(t0 * sampleRate);
                for (int i = iStart; i < totalSamples; i++)
                {
                    double dt = (i - iStart) / (double)sampleRate;
                    // Плавная округлая атака (16 мс) без щелчков и «песка»
                    double attack = dt < 0.016 ? 0.5 * (1.0 - Math.Cos(Math.PI * dt / 0.016)) : 1.0;
                    double env = attack * Math.Exp(-dt * dec);
                    // Едва заметный тёплый обертон (×2), который быстро гаснет за ~60 мс
                    double envWarm = attack * Math.Exp(-dt * 18.0);
                    double phase = 2.0 * Math.PI * f * dt;
                    double tone = Math.Sin(phase) * env + Math.Sin(phase * 2.0) * envWarm * 0.07;
                    double s = tone * amp;
                    left[i] += s * gL;
                    right[i] += s * gR;
                }
            }

            // Мягкий двухпроходный фильтр нижних частот (сглаживает любые резкие призвуки)
            double alpha = 0.26;
            for (int pass = 0; pass < 2; pass++)
            {
                double lpL = 0.0, lpR = 0.0;
                for (int i = 0; i < totalSamples; i++)
                {
                    lpL += alpha * (left[i] - lpL);
                    lpR += alpha * (right[i] - lpR);
                    left[i] = lpL;
                    right[i] = lpR;
                }
            }

            // Чистая линейная нормализация (без сатурации и tanh-искажений) + длинный плавный хвост
            double peak = 0.001;
            for (int i = 0; i < totalSamples; i++)
            {
                double al = Math.Abs(left[i]);
                double ar = Math.Abs(right[i]);
                if (al > peak) peak = al;
                if (ar > peak) peak = ar;
            }
            double norm = 0.62 / peak;

            byte[] pcm = new byte[totalSamples * 4];
            int fadeLen = (int)(sampleRate * 0.14);
            for (int i = 0; i < totalSamples; i++)
            {
                double fadeOut = (totalSamples - i < fadeLen)
                    ? 0.5 * (1.0 - Math.Cos(Math.PI * (totalSamples - i) / (double)fadeLen))
                    : 1.0;
                double vl = left[i] * norm * fadeOut;
                double vr = right[i] * norm * fadeOut;
                short sl = (short)(Math.Max(-1.0, Math.Min(1.0, vl)) * 32767.0);
                short sr = (short)(Math.Max(-1.0, Math.Min(1.0, vr)) * 32767.0);
                int idx = i * 4;
                pcm[idx] = (byte)(sl & 0xFF);
                pcm[idx + 1] = (byte)((sl >> 8) & 0xFF);
                pcm[idx + 2] = (byte)(sr & 0xFF);
                pcm[idx + 3] = (byte)((sr >> 8) & 0xFF);
            }

            using (MemoryStream ms = new MemoryStream())
            using (BinaryWriter bw = new BinaryWriter(ms))
            {
                bw.Write(Encoding.ASCII.GetBytes("RIFF"));
                bw.Write(36 + pcm.Length);
                bw.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
                bw.Write(16);
                bw.Write((short)1);           // PCM
                bw.Write((short)2);           // Stereo
                bw.Write(sampleRate);
                bw.Write(sampleRate * 4);     // Byte rate
                bw.Write((short)4);           // Block align
                bw.Write((short)16);          // Bits per sample
                bw.Write(Encoding.ASCII.GetBytes("data"));
                bw.Write(pcm.Length);
                bw.Write(pcm);
                return ms.ToArray();
            }
        }
    }
}
