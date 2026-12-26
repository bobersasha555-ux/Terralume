using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace TerraLume
{
    internal static class FaviconResolver
    {
        private const string UserAgent = "TerraLumeBrowser/1.0";
        private static readonly string CacheDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "TerraLume", "favicons");

        private static readonly object MemLock = new object();
        private static readonly Dictionary<string, byte[]> MemCache = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> NegativeCache = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private static readonly Regex LinkIconRe = new Regex(
            "<link\\b[^>]*rel\\s*=\\s*[\"'][^\"']*\\b(?:shortcut\\s+icon|icon|apple-touch-icon|mask-icon)\\b[^\"']*[\"'][^>]*>",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex HrefAttrRe = new Regex(
            "href\\s*=\\s*[\"']([^\"']+)[\"']",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Color[] MonogramPalette = new Color[]
        {
            Color.FromArgb(15, 118, 110),
            Color.FromArgb(26, 115, 232),
            Color.FromArgb(124, 58, 237),
            Color.FromArgb(219, 39, 119),
            Color.FromArgb(217, 119, 6),
            Color.FromArgb(5, 150, 105),
            Color.FromArgb(79, 70, 229),
            Color.FromArgb(220, 38, 38),
        };

        public static string GetDomain(string url)
        {
            Uri u;
            if (!Uri.TryCreate(url, UriKind.Absolute, out u))
                return "";
            string h = u.Host.ToLowerInvariant();
            if (h.StartsWith("www."))
                h = h.Substring(4);
            return h;
        }

        public static string GetApexDomain(string domain)
        {
            if (string.IsNullOrEmpty(domain)) return "";
            string[] parts = domain.Split('.');
            if (parts.Length <= 2) return domain;
            return parts[parts.Length - 2] + "." + parts[parts.Length - 1];
        }

        public static byte[] ResolveBytes(string pageUrl, string extraFaviconUrl = null)
        {
            string domain = GetDomain(pageUrl);
            if (string.IsNullOrEmpty(domain))
                return null;

            // 1) Memory cache
            lock (MemLock)
            {
                byte[] mem;
                if (MemCache.TryGetValue(domain, out mem))
                    return mem;
                if (NegativeCache.Contains(domain) && string.IsNullOrEmpty(extraFaviconUrl))
                    return null;
            }

            // 2) Disk cache
            string diskPath = GetDiskPath(domain);
            try
            {
                if (File.Exists(diskPath))
                {
                    byte[] b = File.ReadAllBytes(diskPath);
                    if (b.Length >= 100)
                    {
                        SaveMem(domain, b);
                        return b;
                    }
                }
            }
            catch { }

            string apex = GetApexDomain(domain);
            List<string> candidates = new List<string>();

            if (!string.IsNullOrEmpty(extraFaviconUrl))
                candidates.Add(extraFaviconUrl);

            // 3) Parse <link rel="icon"> from page HTML head (first 48 KB)
            if (!string.IsNullOrEmpty(pageUrl) && pageUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                List<string> htmlIcons = ExtractIconsFromHtml(pageUrl);
                for (int i = 0; i < htmlIcons.Count; i++)
                    candidates.Add(htmlIcons[i]);
            }

            // 4) Standard site paths (on host & apex)
            candidates.Add("https://" + domain + "/favicon.ico");
            candidates.Add("https://" + domain + "/apple-touch-icon.png");
            candidates.Add("https://" + domain + "/favicon.png");
            if (apex != domain)
            {
                candidates.Add("https://" + apex + "/favicon.ico");
                candidates.Add("https://" + apex + "/apple-touch-icon.png");
            }

            // 5) Independent non-Google favicon indexes (cover SVG/WebP/Cloudflare/small RU & global sites)
            candidates.Add("https://icons.duckduckgo.com/ip3/" + domain + ".ico");
            candidates.Add("https://favicon.yandex.net/favicon/v2/https://" + domain + "?size=32");
            if (apex != domain)
            {
                candidates.Add("https://icons.duckduckgo.com/ip3/" + apex + ".ico");
                candidates.Add("https://favicon.yandex.net/favicon/v2/https://" + apex + "?size=32");
            }

            HashSet<string> tried = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < candidates.Count; i++)
            {
                string cand = candidates[i];
                if (string.IsNullOrEmpty(cand) || !tried.Add(cand))
                    continue;
                if (!cand.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                    !cand.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                    continue;

                byte[] data = DownloadIcon(cand);
                if (data != null && IsValidRasterIcon(data))
                {
                    SaveCache(domain, data);
                    return data;
                }
            }

            lock (MemLock) { NegativeCache.Add(domain); }
            return null;
        }

        public static string TryGetCachedDataUri(string pageUrl)
        {
            string domain = GetDomain(pageUrl);
            if (string.IsNullOrEmpty(domain))
                return "";

            byte[] data = null;
            lock (MemLock)
            {
                MemCache.TryGetValue(domain, out data);
            }
            if (data == null)
            {
                try
                {
                    string diskPath = GetDiskPath(domain);
                    if (File.Exists(diskPath))
                    {
                        byte[] b = File.ReadAllBytes(diskPath);
                        if (b.Length >= 100)
                        {
                            SaveMem(domain, b);
                            data = b;
                        }
                    }
                }
                catch { }
            }
            if (data == null || data.Length == 0)
                return "";
            return "data:" + DetectMime(data) + ";base64," + Convert.ToBase64String(data);
        }

        public static string ResolveDataUri(string pageUrl)
        {
            byte[] b = ResolveBytes(pageUrl);
            if (b == null || b.Length == 0)
                return "";
            string mime = DetectMime(b);
            return "data:" + mime + ";base64," + Convert.ToBase64String(b);
        }

        public static Bitmap BytesToBitmap(byte[] bytes, int size = 16)
        {
            if (bytes == null || bytes.Length == 0)
                return null;
            try
            {
                using (MemoryStream ms = new MemoryStream(bytes))
                using (Image raw = Image.FromStream(ms))
                {
                    return new Bitmap(raw, new Size(size, size));
                }
            }
            catch
            {
                return null;
            }
        }

        public static Bitmap CreateMonogramBitmap(string domain, int size = 16)
        {
            string label = "?";
            if (!string.IsNullOrEmpty(domain))
            {
                string clean = domain.StartsWith("www.") ? domain.Substring(4) : domain;
                if (clean.Length > 0)
                    label = clean.Substring(0, 1).ToUpperInvariant();
            }
            int hash = Math.Abs((domain ?? "").ToLowerInvariant().GetHashCode());
            Color bg = MonogramPalette[hash % MonogramPalette.Length];

            Bitmap bmp = new Bitmap(size, size);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using (GraphicsPath path = new GraphicsPath())
                {
                    int rad = Math.Max(3, size / 4);
                    int d = rad * 2;
                    path.AddArc(0, 0, d, d, 180, 90);
                    path.AddArc(size - d - 1, 0, d, d, 270, 90);
                    path.AddArc(size - d - 1, size - d - 1, d, d, 0, 90);
                    path.AddArc(0, size - d - 1, d, d, 90, 90);
                    path.CloseFigure();
                    using (SolidBrush br = new SolidBrush(bg))
                        g.FillPath(br, path);
                }
                using (Font f = new Font("Segoe UI", size * 0.56f, FontStyle.Bold, GraphicsUnit.Pixel))
                using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                using (SolidBrush tbr = new SolidBrush(Color.White))
                {
                    g.DrawString(label, f, tbr, new RectangleF(0, 0.5f, size, size), sf);
                }
            }
            return bmp;
        }

        private static List<string> ExtractIconsFromHtml(string pageUrl)
        {
            List<string> found = new List<string>();
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(pageUrl);
                req.Method = "GET";
                req.Proxy = null;
                req.UserAgent = UserAgent;
                req.Timeout = 2500;
                req.ReadWriteTimeout = 2500;
                req.AllowAutoRedirect = true;
                req.MaximumAutomaticRedirections = 3;

                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                {
                    string ctype = (resp.ContentType ?? "").ToLowerInvariant();
                    if (ctype.Length > 0 && !ctype.Contains("html"))
                        return found;

                    Uri baseUri = resp.ResponseUri;
                    using (Stream st = resp.GetResponseStream())
                    {
                        byte[] buf = new byte[49152];
                        int total = 0;
                        while (total < buf.Length)
                        {
                            int n = st.Read(buf, total, buf.Length - total);
                            if (n <= 0) break;
                            total += n;
                        }
                        string html = Encoding.UTF8.GetString(buf, 0, total);
                        int headEnd = html.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
                        if (headEnd > 0)
                            html = html.Substring(0, headEnd);

                        MatchCollection tags = LinkIconRe.Matches(html);
                        for (int i = 0; i < tags.Count; i++)
                        {
                            Match hm = HrefAttrRe.Match(tags[i].Value);
                            if (!hm.Success) continue;
                            string rawHref = WebUtility.HtmlDecode(hm.Groups[1].Value.Trim());
                            if (rawHref.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) continue;
                            Uri resolved;
                            if (Uri.TryCreate(baseUri, rawHref, out resolved))
                            {
                                found.Add(resolved.AbsoluteUri);
                            }
                        }
                    }
                }
            }
            catch { }
            return found;
        }

        private static byte[] DownloadIcon(string url)
        {
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "GET";
                req.Proxy = null;
                req.UserAgent = UserAgent;
                req.Timeout = 2500;
                req.ReadWriteTimeout = 2500;
                req.AllowAutoRedirect = true;
                req.MaximumAutomaticRedirections = 3;

                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                {
                    if (resp.StatusCode != HttpStatusCode.OK)
                        return null;
                    string ct = (resp.ContentType ?? "").ToLowerInvariant();
                    if (ct.Contains("text/html"))
                        return null;
                    using (Stream st = resp.GetResponseStream())
                    using (MemoryStream ms = new MemoryStream())
                    {
                        byte[] buf = new byte[8192];
                        int total = 0;
                        while (true)
                        {
                            int n = st.Read(buf, 0, buf.Length);
                            if (n <= 0) break;
                            total += n;
                            if (total > 512 * 1024) return null; // skip huge files
                            ms.Write(buf, 0, n);
                        }
                        byte[] bytes = ms.ToArray();
                        // Отбрасываем пустые 1x1 заглушки (< 100 байт)
                        return bytes.Length >= 100 ? bytes : null;
                    }
                }
            }
            catch
            {
                return null;
            }
        }

        private static bool IsValidRasterIcon(byte[] b)
        {
            if (b == null || b.Length < 100) return false;
            // Проверяем, что System.Drawing реально может декодировать иконку (отсеиваем битые ответы и XML/HTML)
            try
            {
                using (MemoryStream ms = new MemoryStream(b))
                using (Image img = Image.FromStream(ms))
                {
                    return img.Width >= 8 && img.Height >= 8;
                }
            }
            catch
            {
                return false;
            }
        }

        private static string DetectMime(byte[] b)
        {
            if (b.Length >= 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47)
                return "image/png";
            if (b.Length >= 4 && b[0] == 0x00 && b[1] == 0x00 && b[2] == 0x01 && b[3] == 0x00)
                return "image/x-icon";
            if (b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF)
                return "image/jpeg";
            if (b.Length >= 3 && b[0] == 0x47 && b[1] == 0x49 && b[2] == 0x46)
                return "image/gif";
            return "image/png";
        }

        private static string GetDiskPath(string domain)
        {
            string safe = Regex.Replace(domain.ToLowerInvariant(), "[^a-z0-9._-]", "_");
            return Path.Combine(CacheDir, safe + ".bin");
        }

        private static void SaveMem(string domain, byte[] data)
        {
            lock (MemLock)
            {
                if (MemCache.Count > 250)
                    MemCache.Clear();
                MemCache[domain] = data;
                NegativeCache.Remove(domain);
            }
        }

        private static void SaveCache(string domain, byte[] data)
        {
            SaveMem(domain, data);
            try
            {
                Directory.CreateDirectory(CacheDir);
                File.WriteAllBytes(GetDiskPath(domain), data);
            }
            catch { }
        }
    }
}
