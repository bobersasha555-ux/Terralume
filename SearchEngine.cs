using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace TerraLume
{
    internal sealed class SearchResult
    {
        public string Title;
        public string Url;
        public string Domain;
        public string Snippet;
        public string FaviconDataUri;
        public double Score;
    }

    internal sealed class WikiCard
    {
        public string Title;
        public string Summary;
        public string Url;
        public string Thumbnail;
        public string Lang;
    }

    internal sealed class SearchResponse
    {
        public string Query;
        public int Page = 1;
        public bool HasNext;
        public List<SearchResult> Results;
        public WikiCard Wiki;
        public int ElapsedMs;
        public string Error;
        public bool Cached;
    }

    internal sealed class ImageResult
    {
        public string Title;
        public string ImageUrl;
        public string ThumbUrl;
        public string PageUrl;
        public string Domain;
        public int Width;
        public int Height;
        public bool IsSensitive;
    }

    internal sealed class ImageSearchResponse
    {
        public string Query;
        public List<ImageResult> Results;
        public string Vqd;
        public string NextPath;
        public int ElapsedMs;
        public string Error;
        public bool Cached;
    }

    internal sealed class VideoResult
    {
        public string Title;
        public string Url;
        public string ThumbUrl;
        public string Author;
        public int DurationSec;
        public long Views;
        public string Domain;
        public bool IsSensitive;
    }

    internal sealed class VideoSearchResponse
    {
        public string Query;
        public List<VideoResult> Results;
        public int ElapsedMs;
        public string Error;
        public bool Cached;
    }

    internal sealed class ShopResult
    {
        public string Title;
        public string Url;
        public string ThumbUrl;
        public string Domain;
        public string StoreName;
        public string Price;
        public string Snippet;
    }

    internal sealed class ShopSearchResponse
    {
        public string Query;
        public List<ShopResult> Results;
        public int ElapsedMs;
        public string Error;
        public bool Cached;
    }

    internal sealed class AiOverviewSource
    {
        public string Domain;
        public string Url;
        public string Title;
    }

    internal sealed class AiOverviewResponse
    {
        public string Query;
        public string Lead;
        public string Summary;
        public string BulletsTitle;
        public List<string> Bullets;
        public List<string> Details;
        public List<AiOverviewSource> Sources;
        public WikiCard Wiki;
        public string Badge;
        public bool Cached;
    }

    internal static class SearchEngine
    {
        private const string UserAgent = "TerraLumeBrowser/1.0 (desktop-app)";
        private const int MaxCacheItems = 64;
        private static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(10);

        private static readonly HashSet<string> TrackingParams = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "utm_source", "utm_medium", "utm_campaign", "utm_term", "utm_content",
            "fbclid", "gclid", "yclid", "ysclid", "mc_cid", "mc_eid", "ref"
        };

        private static readonly Regex LinkRe1 = new Regex(
            "<a[^>]+href=\"([^\"]+)\"[^>]+class=['\"]result-link['\"][^>]*>(.*?)</a>",
            RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);
        private static readonly Regex LinkRe2 = new Regex(
            "<a[^>]+class=['\"]result-link['\"][^>]+href=\"([^\"]+)\"[^>]*>(.*?)</a>",
            RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);
        private static readonly Regex SnipRe = new Regex(
            "<td[^>]+class=['\"]result-snippet['\"][^>]*>(.*?)</td>",
            RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);
        private static readonly Regex TagRe = new Regex("<[^>]+>", RegexOptions.Compiled);
        private static readonly Regex WsRe = new Regex("\\s+", RegexOptions.Compiled);
        private static readonly Regex CyrillicRe = new Regex("[\\u0400-\\u04FF]", RegexOptions.Compiled);
        private static readonly Regex VqdRe = new Regex("vqd=[\"']?([0-9-]+)[\"']?", RegexOptions.Compiled);

        private static readonly Regex AdultMarkerRe = new Regex(
            @"(?:\b18\+|\bnsfw\b|\bxxx\b|\bporn\w*|\bhentai\b|\bnude\w*|\bnaked\b|\berotic\w*|\bboobs?\b|\btits?\b|\bpussy\b|\bdick\b|\bcock\b|\bpenis\b|\bass\b|\basses\b|\bbutt\b|\bbooty\b|\bpawg\b|\bmilf\b|\bsex\b|\bsexy\b|\bshaved\b|\bmasturb\w*|\bspreading\b|\btwerk\w*|\bfuck\w*|\bbabe\b|\brule34\b|\br34\b|\bonlyfans\b|\bpornhub\b|\bxvideos\b|\bxhamster\b|\bxnxx\b|\bredtube\b|\bchaturbate\b|\bbrazzers\b|\bsolofemaleporn\b|\barchiveofsins\b|\bnhentai\b|\bgelbooru\b|\bdanbooru\b|\be621\b|порно|эротик|эротич|голы[йехм]|голо[ей]|обнаж[её]н|нюдс|хентай|интим|сиськ|титьк|письк|жоп|поп[аыуеио]|попул|задниц|булк|тверк|мастурб|шлюш|член|милф|вагин|секс|18\s*\+)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly object ImgCacheLock = new object();
        private static readonly Dictionary<string, ImgCacheEntry> ImgCache = new Dictionary<string, ImgCacheEntry>(StringComparer.OrdinalIgnoreCase);

        private sealed class ImgCacheEntry
        {
            public DateTime Created;
            public ImageSearchResponse Response;
        }

        private static readonly object VidCacheLock = new object();
        private static readonly Dictionary<string, VidCacheEntry> VidCache = new Dictionary<string, VidCacheEntry>(StringComparer.OrdinalIgnoreCase);

        private sealed class VidCacheEntry
        {
            public DateTime Created;
            public VideoSearchResponse Response;
        }

        private static readonly Regex FormRe = new Regex("<form[^>]*>(.*?)</form>", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);
        private static readonly Regex HiddenInputRe = new Regex("<input[^>]+type=[\"']hidden[\"'][^>]+name=[\"']([^\"']+)[\"'][^>]+value=[\"']([^\"']*)[\"']", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex HiddenInputRe2 = new Regex("<input[^>]+name=[\"']([^\"']+)[\"'][^>]+type=[\"']hidden[\"'][^>]+value=[\"']([^\"']*)[\"']", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly object NextFormLock = new object();
        private static readonly Dictionary<string, Dictionary<string, string>> NextForms = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);

        private static readonly object CacheLock = new object();
        private static readonly Dictionary<string, CacheEntry> Cache = new Dictionary<string, CacheEntry>(StringComparer.OrdinalIgnoreCase);
        private static readonly LinkedList<string> CacheOrder = new LinkedList<string>();

        private sealed class CacheEntry
        {
            public DateTime Created;
            public SearchResponse Response;
        }

        private sealed class ShopCacheEntry
        {
            public DateTime Created;
            public ShopSearchResponse Response;
        }

        private static readonly object ShopCacheLock = new object();
        private static readonly Dictionary<string, ShopCacheEntry> ShopCache = new Dictionary<string, ShopCacheEntry>(StringComparer.OrdinalIgnoreCase);
        private static readonly Regex PriceRe = new Regex(
            @"(?:от\s+)?\d{1,3}(?:[\s\u00A0]?\d{3})*(?:[.,]\d{1,2})?\s*(?:₽|руб(?:л(?:ей|я|ь)|\.)?|RUB|\$|€)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex ShopDomainRe = new Regex(
            @"(?:ozon|wildberries|market\.yandex|avito|dns-shop|citilink|mvideo|eldorado|lamoda|sportmaster|megamarket|aliexpress|vseinstrumenti|technopark|re-?store|biggeek|mts\.ru|megafon|beeline|shop|store|market|magaz|kupit|buy|price|catalog|yandex\.ru/products)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static ShopSearchResponse TryGetCachedShopResponse(string query)
        {
            string q = (query ?? "").Trim().ToLowerInvariant();
            if (q.Length == 0) return null;
            lock (ShopCacheLock)
            {
                ShopCacheEntry ce;
                if (ShopCache.TryGetValue(q, out ce) && (DateTime.UtcNow - ce.Created) <= CacheTtl)
                {
                    return new ShopSearchResponse
                    {
                        Query = ce.Response.Query,
                        Results = ce.Response.Results,
                        ElapsedMs = 0,
                        Error = ce.Response.Error,
                        Cached = true
                    };
                }
            }
            return null;
        }

        private static string GetStoreLabel(string domain)
        {
            string d = (domain ?? "").ToLowerInvariant();
            if (d.Contains("wildberries")) return "Wildberries";
            if (d.Contains("ozon")) return "Ozon";
            if (d.Contains("market.yandex")) return "Яндекс Маркет";
            if (d.Contains("avito")) return "Авито";
            if (d.Contains("dns-shop")) return "DNS";
            if (d.Contains("citilink")) return "Ситилинк";
            if (d.Contains("lamoda")) return "Lamoda";
            if (d.Contains("sportmaster")) return "Спортмастер";
            if (d.Contains("mvideo")) return "М.Видео";
            if (d.Contains("eldorado")) return "Эльдорадо";
            if (d.Contains("megamarket")) return "Мегамаркет";
            if (d.Contains("aliexpress")) return "AliExpress";
            if (d.Contains("vseinstrumenti")) return "ВсеИнструменты";
            return string.IsNullOrEmpty(domain) ? "Магазин" : domain;
        }

        private static readonly Regex PriceNumRe = new Regex(@"(?<prefix>от\s+)?(?<num>\d[\d\s\u00A0]*(?:[.,]\d{1,2})?)\s*(?<cur>₽|руб(?:л(?:ей|я|ь)|\.)?|RUB|\$|€)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static string ExtractPrice(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            Match m = PriceNumRe.Match(text);
            if (!m.Success) return "";
            string prefix = m.Groups["prefix"].Value.Trim().ToLowerInvariant();
            string numRaw = m.Groups["num"].Value.Replace('\u00A0', ' ').Replace(" ", "").Replace(',', '.');
            string curRaw = m.Groups["cur"].Value.Trim().ToLowerInvariant();
            string cur = "₽";
            if (curRaw == "$") cur = "$";
            else if (curRaw == "€") cur = "€";

            double val;
            string numFmt = numRaw;
            if (double.TryParse(numRaw, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out val))
            {
                if (val <= 0 || val > 50000000) return "";
                numFmt = (Math.Abs(val - Math.Round(val)) < 0.005)
                    ? ((long)Math.Round(val)).ToString("#,0", System.Globalization.CultureInfo.InvariantCulture).Replace(',', ' ')
                    : val.ToString("#,0.##", System.Globalization.CultureInfo.InvariantCulture).Replace(',', ' ');
            }
            string outStr = (prefix.Length > 0 ? "от " : "") + numFmt + " " + cur;
            if (outStr.Length > 24) return "";
            return outStr;
        }

        public static ShopSearchResponse SearchShopping(string query)
        {
            string q = (query ?? "").Trim();
            if (q.Length == 0)
                return new ShopSearchResponse { Query = "", Results = new List<ShopResult>() };

            ShopSearchResponse cached = TryGetCachedShopResponse(q);
            if (cached != null) return cached;

            Stopwatch sw = Stopwatch.StartNew();
            List<ShopResult> items = new List<ShopResult>();
            string error = "";
            try
            {
                // Независимый от DDG Lite быстрый источник с реальными фото товаров и ссылками на магазины (без rate-limit!)
                bool gotCap = false;
                string errYa = "";
                string shopQuery = q.IndexOf("купить", StringComparison.OrdinalIgnoreCase) >= 0 ? q : ("купить " + q + " цена");
                List<ImageResult> yaItems = FetchYandexImages(shopQuery, 0, false, out gotCap, out errYa);
                error = errYa;

                if (yaItems != null && yaItems.Count > 0)
                {
                    List<ShopResult> preferred = new List<ShopResult>();
                    List<ShopResult> fallback = new List<ShopResult>();
                    HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                    for (int i = 0; i < yaItems.Count; i++)
                    {
                        ImageResult im = yaItems[i];
                        if (im == null || string.IsNullOrEmpty(im.PageUrl)) continue;
                        string key = im.PageUrl.Split('#')[0].TrimEnd('/').ToLowerInvariant();
                        if (!seen.Add(key)) continue;
                        string dom = string.IsNullOrEmpty(im.Domain) ? FaviconResolver.GetDomain(im.PageUrl) : im.Domain;
                        string title = (im.Title ?? "").Trim();
                        if (title.Length == 0) title = dom;
                        string price = ExtractPrice(title);
                        string thumb = !string.IsNullOrEmpty(im.ThumbUrl) ? im.ThumbUrl : (im.ImageUrl ?? "");
                        bool isShop = ShopDomainRe.IsMatch(dom) || !string.IsNullOrEmpty(price);

                        ShopResult sr = new ShopResult
                        {
                            Title = title,
                            Url = im.PageUrl,
                            ThumbUrl = thumb,
                            Domain = dom,
                            StoreName = GetStoreLabel(dom),
                            Price = price,
                            Snippet = ""
                        };
                        if (isShop) preferred.Add(sr);
                        else fallback.Add(sr);
                    }

                    // Сначала карточки с реальной ценой, затем остальные магазины
                    preferred.Sort(delegate (ShopResult a, ShopResult b)
                    {
                        bool pa = !string.IsNullOrEmpty(a.Price);
                        bool pb = !string.IsNullOrEmpty(b.Price);
                        if (pa != pb) return pa ? -1 : 1;
                        return 0;
                    });

                    for (int i = 0; i < preferred.Count && items.Count < 16; i++)
                        items.Add(preferred[i]);
                    if (items.Count < 8)
                    {
                        for (int i = 0; i < fallback.Count && items.Count < 12; i++)
                            items.Add(fallback[i]);
                    }
                    if (items.Count > 0) error = "";
                }
            }
            catch (Exception ex)
            {
                error = ex.Message;
            }
            sw.Stop();

            ShopSearchResponse outResp = new ShopSearchResponse
            {
                Query = q,
                Results = items,
                ElapsedMs = (int)sw.ElapsedMilliseconds,
                Error = error,
                Cached = false
            };

            if (items.Count > 0)
            {
                lock (ShopCacheLock)
                {
                    if (ShopCache.Count >= 64) ShopCache.Clear();
                    ShopCache[q.ToLowerInvariant()] = new ShopCacheEntry { Created = DateTime.UtcNow, Response = outResp };
                }
            }
            return outResp;
        }

        private sealed class AiCacheEntry
        {
            public DateTime Created;
            public AiOverviewResponse Response;
        }

        private static readonly object AiCacheLock = new object();
        private static readonly Dictionary<string, AiCacheEntry> AiCache = new Dictionary<string, AiCacheEntry>(StringComparer.OrdinalIgnoreCase);

        private static void GetSystemLanguageInfo(out string iso2, out string engName, out string nativeName)
        {
            System.Globalization.CultureInfo ci = System.Globalization.CultureInfo.CurrentCulture;
            if (ci == null || ci.IsNeutralCulture || string.IsNullOrEmpty(ci.TwoLetterISOLanguageName) || ci.TwoLetterISOLanguageName == "iv")
                ci = System.Globalization.CultureInfo.InstalledUICulture;
            if (ci == null || string.IsNullOrEmpty(ci.TwoLetterISOLanguageName) || ci.TwoLetterISOLanguageName == "iv")
                ci = System.Globalization.CultureInfo.CurrentUICulture;
            if (ci == null || string.IsNullOrEmpty(ci.TwoLetterISOLanguageName) || ci.TwoLetterISOLanguageName == "iv")
            {
                iso2 = "en";
                engName = "English";
                nativeName = "English";
                return;
            }
            iso2 = (ci.TwoLetterISOLanguageName ?? "en").ToLowerInvariant();
            engName = string.IsNullOrEmpty(ci.EnglishName) ? iso2 : ci.EnglishName;
            nativeName = string.IsNullOrEmpty(ci.NativeName) ? engName : ci.NativeName;
            int paren = engName.IndexOf('(');
            if (paren > 0) engName = engName.Substring(0, paren).Trim();
            int np = nativeName.IndexOf('(');
            if (np > 0) nativeName = nativeName.Substring(0, np).Trim();
        }

        private static string GetAiCacheKey(string query)
        {
            string iso, eng, nat;
            GetSystemLanguageInfo(out iso, out eng, out nat);
            return "v6|" + iso + "|" + (query ?? "").Trim().ToLowerInvariant();
        }

        private static bool IsMemeOrParodySnippet(string query, string title, string snippet)
        {
            string qLow = (query ?? "").ToLowerInvariant();
            if (qLow.Contains("мем") || qLow.Contains("прикол") || qLow.Contains("парод") ||
                qLow.Contains("meme") || qLow.Contains("parody") || qLow.Contains("фейк") ||
                qLow.Contains("переозвуч") || qLow.Contains("пранк"))
                return false;
            string tx = ((title ?? "") + " " + (snippet ?? "")).ToLowerInvariant();
            if (tx.Contains("физрук") || tx.Contains("нагитев") || tx.Contains("прикол") ||
                tx.Contains("пароди") || tx.Contains("рофл") || tx.Contains("угар") ||
                tx.Contains("ржач") || tx.Contains("пранк") || tx.Contains("переозвуч") ||
                tx.Contains("нейросеть озвуч") || tx.Contains("fan dub") || tx.Contains("fandub") ||
                tx.Contains("parody") || tx.Contains("meme"))
                return true;
            // Много хештегов или "watch on" — почти всегда репост/прикол/видео-блог
            if (tx.Contains("#dota") || tx.Contains("#csgo") || tx.Contains("watch on") || tx.Contains("теги: #"))
                return true;
            return false;
        }

        private static int GetSourceTrustScore(string dom, string url, string title, string snippet, string query)
        {
            string d = (dom ?? "").ToLowerInvariant();
            string u = (url ?? "").ToLowerInvariant();
            if (string.IsNullOrEmpty(d)) return 0;
            if (IsAdDomain(d)) return -200;
            if (IsMemeOrParodySnippet(query, title, snippet)) return -140;

            // Высокодоверенные энциклопедии, официальные вики и документация
            if (d.EndsWith("wikipedia.org") || d.EndsWith("britannica.com") || d.EndsWith("wikimedia.org") || d.EndsWith("wikidata.org"))
                return 100;
            if (d.EndsWith(".fandom.com") || d == "liquipedia.net" || d.EndsWith(".liquipedia.net") || d == "uesp.net" || d == "bulbapedia.bulbagarden.net")
                return 96;
            if (d.EndsWith(".gov") || d.EndsWith(".gov.ru") || d.EndsWith(".edu") || d == "nasa.gov" || d == "arxiv.org" || d.Contains("ncbi.nlm.nih.gov"))
                return 95;
            if (d == "behindthevoiceactors.com" || d == "imdb.com" || d.EndsWith(".imdb.com") || d == "kinopoisk.ru" || d.EndsWith(".kinopoisk.ru") || d == "kino-teatr.ru" || d == "shikimori.one" || d == "myanimelist.net")
                return 92;
            if (d == "learn.microsoft.com" || d == "docs.microsoft.com" || d == "developer.mozilla.org" || d == "python.org" || d.EndsWith(".python.org") || d == "github.com" || d == "stackoverflow.com" || d.EndsWith("wikihow.com"))
                return 90;
            if (d == "store.steampowered.com" || d == "steamcommunity.com" || d == "dota2.com" || d == "reuters.com" || d == "bbc.com" || d == "tass.ru" || d == "rbc.ru" || d == "habr.com")
                return 78;

            // Низкое доверие: видео-репосты, форумы ответов, жёлтые игровые/мем-блоги
            if (d == "mmoboom.ru" || d.EndsWith(".mmoboom.ru") || d == "fishki.net" || d == "yaplakal.com" || d == "joyreactor.cc" || d == "pikabu.ru")
                return -90;
            if (d == "rutube.ru" || d == "youtube.com" || d == "youtu.be" || d == "tiktok.com" || d == "dzen.ru" || d == "vk.com" || u.Contains("/video"))
                return -45;
            if (d == "otvet.mail.ru" || d == "znanija.com" || d == "bolshoyvopros.ru" || d == "dobro.press" || d == "life.rambler.ru" || d == "vfokuse.mail.ru" || d == "cian.ru" ||
                d == "enigma-project.ru" || d.Contains("sonnik") || d.Contains("sonarium") || d == "chto.invest82.ru" || d == "izum.ua")
                return -60;
            return 20;
        }

        // Официальный MediaWiki API для любых *.fandom.com вики (обходит 403 при обычном скрапинге и даёт точные факты из инфобокса и статьи!)
        private static string TryFetchFandomWikiFacts(string url, string query)
        {
            if (string.IsNullOrEmpty(url)) return "";
            try
            {
                Uri u;
                if (!Uri.TryCreate(url, UriKind.Absolute, out u)) return "";
                string host = (u.Host ?? "").ToLowerInvariant();
                if (!host.EndsWith(".fandom.com")) return "";
                string path = u.AbsolutePath ?? "";
                int wi = path.IndexOf("/wiki/", StringComparison.OrdinalIgnoreCase);
                if (wi < 0) return "";
                string langPrefix = path.Substring(0, wi); // например "/ru" или ""
                string rawTitle = path.Substring(wi + 6);
                // Пропускаем подстраницы вроде /Реплики или /Галерея
                int sl = rawTitle.IndexOf('/');
                if (sl > 0) rawTitle = rawTitle.Substring(0, sl);
                if (string.IsNullOrEmpty(rawTitle)) return "";
                string title = Uri.UnescapeDataString(rawTitle).Replace(' ', '_');

                string apiUrl = "https://" + host + langPrefix + "/api.php?action=query&prop=revisions&rvprop=content&format=json&redirects=1&titles=" + Uri.EscapeDataString(title);
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(apiUrl);
                req.Method = "GET";
                req.Proxy = null;
                req.Timeout = 2200;
                req.ReadWriteTimeout = 2200;
                req.UserAgent = "TerraLume/0.3";
                string json;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    json = sr.ReadToEnd();
                if (string.IsNullOrEmpty(json)) return "";

                JavaScriptSerializer js = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };
                Dictionary<string, object> root = js.Deserialize<Dictionary<string, object>>(json);
                if (root == null || !root.ContainsKey("query")) return "";
                Dictionary<string, object> qObj = root["query"] as Dictionary<string, object>;
                if (qObj == null || !qObj.ContainsKey("pages")) return "";
                Dictionary<string, object> pages = qObj["pages"] as Dictionary<string, object>;
                if (pages == null) return "";

                string wikiBody = "";
                foreach (KeyValuePair<string, object> kv in pages)
                {
                    Dictionary<string, object> pg = kv.Value as Dictionary<string, object>;
                    if (pg == null || !pg.ContainsKey("revisions")) continue;
                    System.Collections.ArrayList revs = pg["revisions"] as System.Collections.ArrayList;
                    if (revs != null && revs.Count > 0)
                    {
                        Dictionary<string, object> r0 = revs[0] as Dictionary<string, object>;
                        if (r0 != null && r0.ContainsKey("*") && r0["*"] != null)
                        {
                            wikiBody = Convert.ToString(r0["*"]);
                            break;
                        }
                    }
                }
                if (string.IsNullOrEmpty(wikiBody)) return "";

                string qLow = (query ?? "").ToLowerInvariant();
                bool askVoice = qLow.Contains("озвуч") || qLow.Contains("голос") || qLow.Contains("voice") || qLow.Contains("акт") || qLow.Contains("actor");
                List<string> qWords = new List<string>();
                string[] rawWords = qLow.Split(new char[] { ' ', ',', '.', '?', '!', '-', ':', ';' }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < rawWords.Length; i++)
                    if (rawWords[i].Length >= 4) qWords.Add(rawWords[i].Substring(0, Math.Min(rawWords[i].Length, 5)));

                StringBuilder outSb = new StringBuilder();
                string[] lines = wikiBody.Split('\n');
                int hits = 0;
                for (int i = 0; i < lines.Length && hits < 8; i++)
                {
                    string ln = lines[i].Trim();
                    if (ln.Length < 5 || ln.Length > 420) continue;
                    string ll = ln.ToLowerInvariant();
                    bool match = false;
                    if (askVoice && (ll.Contains("voice") || ll.Contains("озвуч") || ll.Contains("актёр дубляжа") || ll.Contains("актер дубляжа")))
                        match = true;
                    if (!match && ln.StartsWith("|") && ln.Contains("="))
                    {
                        for (int w = 0; w < qWords.Count; w++)
                            if (ll.Contains(qWords[w])) { match = true; break; }
                    }
                    if (!match && qWords.Count > 0 && (ln.StartsWith("*") || ln.Length > 40))
                    {
                        int wc = 0;
                        for (int w = 0; w < qWords.Count; w++)
                            if (ll.Contains(qWords[w])) wc++;
                        if (wc >= Math.Min(2, qWords.Count)) match = true;
                    }
                    if (!match) continue;
                    // Чистим простую вики-разметку [[...|...]] и {{...}}
                    string clean = Regex.Replace(ln, @"\[\[[^\]|]+\|([^\]]+)\]\]", "$1");
                    clean = Regex.Replace(clean, @"\[\[([^\]]+)\]\]", "$1");
                    clean = Regex.Replace(clean, @"\{\{[^}]+\}\}", "");
                    clean = clean.Replace("'''", "").Replace("''", "").TrimStart('|', '*', ' ');
                    if (clean.Length < 6) continue;
                    outSb.Append(clean).Append("\n");
                    hits++;
                }
                return outSb.ToString().Trim();
            }
            catch { return ""; }
        }

        public static AiOverviewResponse TryGetCachedAiOverview(string query)
        {
            string rawQ = (query ?? "").Trim();
            if (rawQ.Length == 0) return null;
            string q = GetAiCacheKey(rawQ);
            lock (AiCacheLock)
            {
                AiCacheEntry ce;
                if (AiCache.TryGetValue(q, out ce) && (DateTime.UtcNow - ce.Created) <= TimeSpan.FromMinutes(15))
                {
                    return new AiOverviewResponse
                    {
                        Query = ce.Response.Query,
                        Lead = ce.Response.Lead,
                        Summary = ce.Response.Summary,
                        BulletsTitle = ce.Response.BulletsTitle,
                        Bullets = ce.Response.Bullets,
                        Details = ce.Response.Details,
                        Sources = ce.Response.Sources,
                        Wiki = ce.Response.Wiki,
                        Badge = ce.Response.Badge,
                        Cached = true
                    };
                }
            }
            return null;
        }

        public static AiOverviewResponse BuildAiOverview(string query, SearchResponse webResp)
        {
            string q = (query ?? "").Trim();
            if (q.Length == 0) return null;

            AiOverviewResponse cached = TryGetCachedAiOverview(q);
            if (cached != null) return cached;

            // 1) Мгновенные умные инструменты: математика/проценты, дата/время, конвертер величин, курс валют ЦБ РФ
            AiOverviewResponse toolResp = TryBuildUtilityAnswer(q);
            if (toolResp != null)
            {
                SaveAiCache(q, toolResp);
                return toolResp;
            }

            string cleanQ = StripQueryPrefixes(q);
            bool skipWiki = IsNonWikiQuery(q);
            bool isHowTo = IsHowToQuery(q);
            bool isCompare = IsCompareQuery(q);

            // 2) Параллельно забираем Wikipedia RU (до 5 кандидатов, сортировка по index + картинка) и DDG Instant Answer
            string wikiText = "";
            string wikiTitle = "";
            string wikiUrl = "";
            string wikiThumb = "";
            string wikiLang = "ru";
            string wikiDom = "ru.wikipedia.org";
            string ddgText = "";
            string ddgHeading = "";
            string ddgUrl = "";
            string ddgSrc = "";
            List<string> ddgTopics = new List<string>();

            string sysIso, sysEng, sysNat;
            GetSystemLanguageInfo(out sysIso, out sysEng, out sysNat);
            bool sysRu = (sysIso == "ru");
            bool mostlyLatin = IsMostlyLatin(cleanQ);
            bool wantDeep = (webResp != null && webResp.Results != null && webResp.Results.Count > 0
                && (skipWiki || IsQuestionQuery(q) || isHowTo || isCompare));
            List<SearchResult> pick = new List<SearchResult>();
            if (wantDeep)
            {
                for (int i = 0; i < webResp.Results.Count && pick.Count < 2; i++)
                {
                    SearchResult sr = webResp.Results[i];
                    if (sr == null || string.IsNullOrEmpty(sr.Url)) continue;
                    string dom = string.IsNullOrEmpty(sr.Domain) ? FaviconResolver.GetDomain(sr.Url) : sr.Domain;
                    if (IsAdDomain(dom)) continue;
                    if (sr.Url.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) continue;
                    pick.Add(sr);
                }
            }

            AiPageExtract[] dOut = new AiPageExtract[pick.Count];
            List<Task> dataTasks = new List<Task>();
            Stopwatch aiSw = Stopwatch.StartNew();

            // 2) Сначала быстро параллельно собираем проверенные факты: Википедия (язык системы), DDG и топ-2 страницы (~0.4–0.8с)
            if (!skipWiki && cleanQ.Length > 0)
            {
                dataTasks.Add(Task.Factory.StartNew(delegate
                {
                    string firstLang = sysIso;
                    if (string.IsNullOrEmpty(firstLang) || firstLang.Length != 2) firstLang = mostlyLatin ? "en" : "ru";
                    string secondLang = firstLang == "en" ? "ru" : "en";
                    FetchWikiOverviewLang(firstLang, cleanQ, out wikiTitle, out wikiText, out wikiUrl, out wikiThumb);
                    if (!string.IsNullOrEmpty(wikiText))
                    {
                        wikiLang = firstLang;
                        wikiDom = firstLang + ".wikipedia.org";
                    }
                    else if (aiSw.ElapsedMilliseconds < 600 && secondLang != firstLang)
                    {
                        string et, ex, eu, eth;
                        FetchWikiOverviewLang(secondLang, cleanQ, out et, out ex, out eu, out eth);
                        if (!string.IsNullOrEmpty(ex))
                        {
                            wikiTitle = et;
                            wikiText = ex;
                            wikiUrl = eu;
                            wikiThumb = eth;
                            wikiLang = secondLang;
                            wikiDom = secondLang + ".wikipedia.org";
                        }
                    }
                }));
                dataTasks.Add(Task.Factory.StartNew(delegate
                {
                    FetchDdgInstantAnswer(cleanQ, out ddgHeading, out ddgText, out ddgSrc, out ddgUrl, out ddgTopics);
                }));
            }
            for (int i = 0; i < pick.Count; i++)
            {
                int ci = i;
                SearchResult sr = pick[ci];
                dataTasks.Add(Task.Factory.StartNew(delegate
                {
                    dOut[ci] = FetchReadablePageExtract(sr.Url, sr.Domain, sr.Title);
                }));
            }
            // Параллельно дёргаем официальный MediaWiki API для найденных *.fandom.com вики (даёт точные факты из инфобокса без 403!)
            string fandomFacts = "";
            string fandomDom = "";
            if (webResp != null && webResp.Results != null)
            {
                string bestFandomUrl = "";
                for (int i = 0; i < webResp.Results.Count && i < 6; i++)
                {
                    SearchResult sr = webResp.Results[i];
                    if (sr == null || string.IsNullOrEmpty(sr.Url)) continue;
                    if (sr.Url.IndexOf(".fandom.com/", StringComparison.OrdinalIgnoreCase) >= 0 &&
                        sr.Url.IndexOf("/wiki/", StringComparison.OrdinalIgnoreCase) >= 0 &&
                        sr.Url.IndexOf("Реплики", StringComparison.OrdinalIgnoreCase) < 0 &&
                        sr.Url.IndexOf("Quotes", StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        bestFandomUrl = sr.Url;
                        fandomDom = string.IsNullOrEmpty(sr.Domain) ? FaviconResolver.GetDomain(sr.Url) : sr.Domain;
                        break;
                    }
                }
                if (!string.IsNullOrEmpty(bestFandomUrl))
                {
                    dataTasks.Add(Task.Factory.StartNew(delegate
                    {
                        fandomFacts = TryFetchFandomWikiFacts(bestFandomUrl, q);
                    }));
                }
            }
            if (dataTasks.Count > 0)
            {
                try { Task.WaitAll(dataTasks.ToArray(), 1300); } catch { }
            }

            List<AiPageExtract> deepPages = new List<AiPageExtract>();
            if (!string.IsNullOrEmpty(fandomFacts))
            {
                AiPageExtract fe = new AiPageExtract { Url = "", Domain = fandomDom, Title = fandomDom, Items = new List<AiPageItem>() };
                string[] flines = fandomFacts.Split('\n');
                for (int i = 0; i < flines.Length && i < 6; i++)
                    if (!string.IsNullOrEmpty(flines[i].Trim()))
                        fe.Items.Add(new AiPageItem { Text = flines[i].Trim(), IsStep = false });
                if (fe.Items.Count > 0)
                    deepPages.Add(fe);
            }
            for (int i = 0; i < dOut.Length; i++)
                if (dOut[i] != null && dOut[i].Items != null && dOut[i].Items.Count > 0)
                    deepPages.Add(dOut[i]);

            // Отбрасываем нерелевантный ответ DDG (например, Cold War plan «PYTHON» вместо языка Python)
            if (!string.IsNullOrEmpty(ddgText) && !IsDdgRelevant(cleanQ, ddgHeading, ddgText))
            {
                ddgText = "";
                ddgUrl = "";
                ddgSrc = "";
                ddgTopics.Clear();
            }

            // 2.5) Передаём собранные факты (Википедия + DDG + страницы + сниппеты + сегодняшняя дата) прямо в ИИ — точность резко выше!
            bool llmOk = false;
            string llmLead = "";
            string llmSum = "";
            string llmTitle = "";
            List<string> llmBullets = null;
            string groundText = wikiText ?? "";
            if (!string.IsNullOrEmpty(ddgText) && !string.Equals(ddgText, wikiText, StringComparison.OrdinalIgnoreCase))
            {
                groundText = string.IsNullOrEmpty(groundText) ? ddgText : (groundText + "\n" + ddgText);
            }
            string groundTitle = !string.IsNullOrEmpty(wikiTitle) ? wikiTitle : ddgHeading;
            llmOk = TryGenerateRealAiAnswer(q, cleanQ, groundTitle, groundText, webResp, deepPages, sysIso, sysEng, sysNat, out llmLead, out llmSum, out llmTitle, out llmBullets);

            WikiCard wikiCard = null;
            if (!string.IsNullOrEmpty(wikiText) && !string.IsNullOrEmpty(wikiUrl))
            {
                string wSum = CleanOverviewText(wikiText);
                if (wSum.Length > 520) wSum = TrimOverviewSentence(wSum, 520);
                wikiCard = new WikiCard
                {
                    Title = string.IsNullOrEmpty(wikiTitle) ? cleanQ : wikiTitle,
                    Summary = wSum,
                    Url = wikiUrl,
                    Thumbnail = wikiThumb,
                    Lang = wikiLang
                };
            }

            List<string> bullets = new List<string>();
            List<string> details = new List<string>();
            List<AiOverviewSource> sources = new List<AiOverviewSource>();
            HashSet<string> seenDom = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> seenSent = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string lead = "";
            string summary = "";
            string badge = sysRu ? "Обзор от ИИ" : "AI Overview";

            // 2.5) Используем проверенный ИИ-ответ, построенный с опорой на реальные источники
            if (llmOk && !string.IsNullOrEmpty(llmLead))
            {
                List<string> trIn = new List<string>();
                trIn.Add(llmLead);
                trIn.Add(llmSum ?? "");
                string rawTitle = !string.IsNullOrEmpty(llmTitle) ? llmTitle : (sysRu ? "Ключевые факты" : "Key facts");
                trIn.Add(rawTitle);
                int bStart = trIn.Count;
                if (llmBullets != null)
                {
                    for (int i = 0; i < llmBullets.Count; i++)
                        trIn.Add(llmBullets[i]);
                }
                int wIdx = -1;
                if (wikiCard != null && !string.IsNullOrEmpty(wikiCard.Summary))
                {
                    wIdx = trIn.Count;
                    trIn.Add(wikiCard.Summary);
                }
                EnsureSystemLangBatch(trIn, sysIso);
                lead = trIn[0];
                summary = trIn[1];
                string fTitle = trIn[2];
                for (int i = bStart; i < (wIdx >= 0 ? wIdx : trIn.Count); i++)
                {
                    if (!string.IsNullOrEmpty(trIn[i])) bullets.Add(trIn[i]);
                }
                if (wIdx >= 0 && wikiCard != null) wikiCard.Summary = trIn[wIdx];
                if (!string.IsNullOrEmpty(wikiUrl))
                {
                    sources.Add(new AiOverviewSource { Domain = wikiDom, Url = wikiUrl, Title = string.IsNullOrEmpty(wikiTitle) ? (sysRu ? "Википедия" : "Wikipedia") : wikiTitle });
                    seenDom.Add(wikiDom);
                }
                if (webResp != null && webResp.Results != null)
                {
                    List<KeyValuePair<int, SearchResult>> ranked = new List<KeyValuePair<int, SearchResult>>();
                    for (int i = 0; i < webResp.Results.Count; i++)
                    {
                        SearchResult sr = webResp.Results[i];
                        if (sr == null || string.IsNullOrEmpty(sr.Url)) continue;
                        string dom = string.IsNullOrEmpty(sr.Domain) ? FaviconResolver.GetDomain(sr.Url) : sr.Domain;
                        int score = GetSourceTrustScore(dom, sr.Url, sr.Title, sr.Snippet, q);
                        if (score < 0) continue; // пропускаем мем/пародийные/репост-источники!
                        ranked.Add(new KeyValuePair<int, SearchResult>(score, sr));
                    }
                    ranked.Sort(delegate (KeyValuePair<int, SearchResult> a, KeyValuePair<int, SearchResult> b) { return b.Key.CompareTo(a.Key); });
                    for (int i = 0; i < ranked.Count && sources.Count < 6; i++)
                    {
                        SearchResult sr = ranked[i].Value;
                        string dom = string.IsNullOrEmpty(sr.Domain) ? FaviconResolver.GetDomain(sr.Url) : sr.Domain;
                        if (!string.IsNullOrEmpty(dom) && seenDom.Add(dom))
                            sources.Add(new AiOverviewSource { Domain = dom, Url = sr.Url, Title = sr.Title ?? dom });
                    }
                }
                AiOverviewResponse llmResp = new AiOverviewResponse
                {
                    Query = q,
                    Lead = lead,
                    Summary = summary,
                    BulletsTitle = fTitle,
                    Bullets = bullets,
                    Details = details,
                    Sources = sources,
                    Wiki = wikiCard,
                    Badge = sysRu ? "Обзор от ИИ" : "AI Overview"
                };
                SaveAiCache(q, llmResp);
                return llmResp;
            }

            if (!string.IsNullOrEmpty(wikiText))
            {
                string cleanWiki = CleanOverviewText(wikiText);
                List<string> wSents = SplitSentences(cleanWiki);
                if (wSents.Count > 0)
                {
                    lead = wSents[0];
                    seenSent.Add(NormalizeSentenceKey(wSents[0]));
                    int idx = 1;
                    // Если первое предложение короткое, объединяем его со вторым для сильного вводного абзаца
                    if (lead.Length < 110 && idx < wSents.Count && wSents[idx].Length >= 20)
                    {
                        lead = lead + " " + wSents[idx];
                        seenSent.Add(NormalizeSentenceKey(wSents[idx]));
                        idx++;
                    }
                    // Второй абзац обзора — развёрнутый контекст из статьи
                    if (idx < wSents.Count)
                    {
                        StringBuilder sumSb = new StringBuilder();
                        while (idx < wSents.Count && sumSb.Length < 340)
                        {
                            string s = wSents[idx++];
                            string k = NormalizeSentenceKey(s);
                            if (s.Length < 22 || !seenSent.Add(k)) continue;
                            if (sumSb.Length > 0) sumSb.Append(' ');
                            sumSb.Append(s);
                        }
                        summary = sumSb.ToString().Trim();
                    }
                    // Оставшиеся предложения статьи идут в ключевые факты
                    for (; idx < wSents.Count && bullets.Count < 4; idx++)
                    {
                        string k = NormalizeSentenceKey(wSents[idx]);
                        if (wSents[idx].Length >= 25 && seenSent.Add(k))
                            bullets.Add(TrimOverviewSentence(wSents[idx], 320));
                    }
                    if (!string.IsNullOrEmpty(wikiUrl))
                    {
                        sources.Add(new AiOverviewSource { Domain = wikiDom, Url = wikiUrl, Title = string.IsNullOrEmpty(wikiTitle) ? "Википедия" : wikiTitle });
                        seenDom.Add(wikiDom);
                    }
                }
            }

            if (!string.IsNullOrEmpty(ddgText))
            {
                string cleanDdg = CleanOverviewText(ddgText);
                List<string> dSents = SplitSentences(cleanDdg);
                if (dSents.Count > 0)
                {
                    if (string.IsNullOrEmpty(lead))
                    {
                        lead = dSents[0];
                        seenSent.Add(NormalizeSentenceKey(dSents[0]));
                        for (int i = 1; i < dSents.Count && bullets.Count < 5; i++)
                        {
                            string k = NormalizeSentenceKey(dSents[i]);
                            if (dSents[i].Length >= 25 && seenSent.Add(k))
                                bullets.Add(TrimOverviewSentence(dSents[i], 320));
                        }
                    }
                    else
                    {
                        for (int i = 0; i < dSents.Count && bullets.Count < 5; i++)
                        {
                            string k = NormalizeSentenceKey(dSents[i]);
                            if (dSents[i].Length >= 28 && seenSent.Add(k))
                                bullets.Add(TrimOverviewSentence(dSents[i], 320));
                        }
                    }
                    if (!string.IsNullOrEmpty(ddgUrl))
                    {
                        string dm = FaviconResolver.GetDomain(ddgUrl);
                        if (string.IsNullOrEmpty(dm)) dm = string.IsNullOrEmpty(ddgSrc) ? "Источник" : ddgSrc;
                        if (seenDom.Add(dm) && sources.Count < 8)
                            sources.Add(new AiOverviewSource { Domain = dm, Url = ddgUrl, Title = dm });
                    }
                }
            }

            if (ddgTopics != null && ddgTopics.Count > 0)
            {
                for (int i = 0; i < ddgTopics.Count && details.Count < 3; i++)
                {
                    string tp = CleanOverviewText(ddgTopics[i]);
                    if (tp.Length < 28) continue;
                    string k = NormalizeSentenceKey(tp);
                    if (seenSent.Add(k))
                        details.Add(TrimOverviewSentence(tp, 280));
                }
            }

            // 3) Формируем прямой ответ из уже параллельно прочитанных страниц + сниппетов выдачи
            if (wikiText.Length > 0)
                deepPages.Clear();

            if (webResp != null && webResp.Results != null && webResp.Results.Count > 0)
            {
                List<KeyValuePair<int, string>> scoredSents = new List<KeyValuePair<int, string>>();
                List<KeyValuePair<int, string>> scoredSteps = new List<KeyValuePair<int, string>>();
                HashSet<string> localSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                // Сначала добавляем проверенные абзацы и шаги с реальных открытых страниц (с учётом доверия к источнику)
                List<KeyValuePair<int, SearchResult>> fbRankedResults = new List<KeyValuePair<int, SearchResult>>();
                for (int i = 0; i < webResp.Results.Count; i++)
                {
                    SearchResult sr0 = webResp.Results[i];
                    if (sr0 == null || string.IsNullOrEmpty(sr0.Url)) continue;
                    string dom0 = string.IsNullOrEmpty(sr0.Domain) ? FaviconResolver.GetDomain(sr0.Url) : sr0.Domain;
                    if (IsAdDomain(dom0)) continue;
                    int ts0 = GetSourceTrustScore(dom0, sr0.Url, sr0.Title, sr0.Snippet, q);
                    fbRankedResults.Add(new KeyValuePair<int, SearchResult>(ts0, sr0));
                }
                fbRankedResults.Sort(delegate(KeyValuePair<int, SearchResult> a, KeyValuePair<int, SearchResult> b) { return b.Key.CompareTo(a.Key); });
                bool hasTrustedFb = fbRankedResults.Count > 0 && fbRankedResults[0].Key >= 50;

                bool qAboutDream = Regex.IsMatch((q ?? "").ToLowerInvariant(), @"\b(?:сон|сна|сну|сном|сне|сны|снов|сонник|снится|присни|dream)\b");
                for (int p = 0; p < deepPages.Count; p++)
                {
                    AiPageExtract dp = deepPages[p];
                    string dDom = string.IsNullOrEmpty(dp.Domain) ? FaviconResolver.GetDomain(dp.Url) : dp.Domain;
                    int dTrust = GetSourceTrustScore(dDom, dp.Url, dp.Title, "", q);
                    if (hasTrustedFb && dTrust < 0) continue;
                    int trustBonus = Math.Max(-55, Math.Min(45, dTrust / 2));
                    for (int j = 0; j < dp.Items.Count; j++)
                    {
                        string raw = CleanOverviewText(dp.Items[j].Text);
                        if (raw.Length < 28 || raw.Length > 340 || IsBoilerplateSnippet(raw) || IsSeoFluff(raw) || IsJunkAnswerSentence(raw, qAboutDream)) continue;
                        string key = NormalizeSentenceKey(raw);
                        if (!localSeen.Add(key)) continue;
                        int sc = ScoreAnswerSentence(cleanQ, q, raw, dp.Title ?? "", p, dp.Items[j].IsStep, isHowTo, isCompare) + 18 + trustBonus;
                        if (sc < 5) continue;
                        if (dp.Items[j].IsStep && isHowTo)
                            scoredSteps.Add(new KeyValuePair<int, string>(sc, TrimOverviewSentence(raw, 260)));
                        else
                            scoredSents.Add(new KeyValuePair<int, string>(sc, TrimOverviewSentence(raw, 300)));
                    }
                    if (!string.IsNullOrEmpty(dDom) && dTrust >= 0 && sources.Count < 8 && seenDom.Add(dDom))
                        sources.Add(new AiOverviewSource { Domain = dDom, Url = dp.Url, Title = dp.Title ?? dDom });
                }

                // Затем дополняем сниппетами выдачи в порядке доверия
                for (int i = 0; i < fbRankedResults.Count; i++)
                {
                    int rTrust = fbRankedResults[i].Key;
                    SearchResult sr = fbRankedResults[i].Value;
                    string snip = CleanOverviewText(sr.Snippet ?? "");
                    string dom = string.IsNullOrEmpty(sr.Domain) ? FaviconResolver.GetDomain(sr.Url) : sr.Domain;
                    if (!(hasTrustedFb && rTrust < 0) && rTrust > -80 && snip.Length >= 30 && !IsBoilerplateSnippet(snip) && !IsSeoFluff(snip))
                    {
                        int trustBonus = Math.Max(-55, Math.Min(45, rTrust / 2));
                        List<string> snipSents = SplitSentences(snip);
                        if (snipSents.Count == 0) snipSents.Add(PickBestSnippetSentence(snip));
                        for (int j = 0; j < snipSents.Count && j < 3; j++)
                        {
                            string sent = TrimOverviewSentence(snipSents[j], 300);
                            if (sent.Length < 26 || IsBoilerplateSnippet(sent) || IsSeoFluff(sent) || IsJunkAnswerSentence(sent, qAboutDream)) continue;
                            string key = NormalizeSentenceKey(sent);
                            if (!localSeen.Add(key)) continue;
                            int sc = ScoreAnswerSentence(cleanQ, q, sent, sr.Title ?? "", i, false, isHowTo, isCompare) + trustBonus;
                            if (sc < 5) continue;
                            scoredSents.Add(new KeyValuePair<int, string>(sc, sent));
                        }
                    }
                    if (!string.IsNullOrEmpty(dom) && rTrust >= 0 && sources.Count < 8 && seenDom.Add(dom))
                    {
                        sources.Add(new AiOverviewSource { Domain = dom, Url = sr.Url, Title = sr.Title ?? dom });
                    }
                }

                scoredSents.Sort(delegate(KeyValuePair<int, string> a, KeyValuePair<int, string> b) { return b.Key.CompareTo(a.Key); });
                scoredSteps.Sort(delegate(KeyValuePair<int, string> a, KeyValuePair<int, string> b) { return b.Key.CompareTo(a.Key); });

                if (string.IsNullOrEmpty(lead) && scoredSents.Count > 0)
                {
                    lead = scoredSents[0].Value;
                    seenSent.Add(NormalizeSentenceKey(lead));
                }
                if (string.IsNullOrEmpty(summary) && wikiText.Length == 0 && scoredSents.Count > 1 && scoredSents[1].Key >= 35)
                {
                    string k2 = NormalizeSentenceKey(scoredSents[1].Value);
                    if (seenSent.Add(k2))
                        summary = scoredSents[1].Value;
                }
                if (isHowTo && scoredSteps.Count >= 2)
                {
                    for (int i = 0; i < scoredSteps.Count && bullets.Count < 6; i++)
                    {
                        string k = NormalizeSentenceKey(scoredSteps[i].Value);
                        if (seenSent.Add(k)) bullets.Add(scoredSteps[i].Value);
                    }
                }
                for (int i = 0; i < scoredSents.Count; i++)
                {
                    string sent = scoredSents[i].Value;
                    string key = NormalizeSentenceKey(sent);
                    if (string.IsNullOrEmpty(lead) && sent.Length >= 35)
                    {
                        lead = sent;
                        seenSent.Add(key);
                    }
                    else if (bullets.Count < 6 && seenSent.Add(key))
                    {
                        bullets.Add(sent);
                    }
                    else if (details.Count < 4 && seenSent.Add(key))
                    {
                        details.Add(sent);
                    }
                    if (!string.IsNullOrEmpty(lead) && bullets.Count >= 6 && details.Count >= 4)
                        break;
                }
            }

            if (string.IsNullOrEmpty(lead) && bullets.Count > 0)
            {
                lead = bullets[0];
                bullets.RemoveAt(0);
            }
            if (string.IsNullOrEmpty(lead) && details.Count > 0)
            {
                lead = details[0];
                details.RemoveAt(0);
            }
            if (string.IsNullOrEmpty(lead) && bullets.Count == 0 && details.Count == 0)
                return null;

            // Гарантируем вывод на системном языке одним быстрым пакетным запросом
            List<string> fbTr = new List<string>();
            fbTr.Add(lead ?? "");
            fbTr.Add(summary ?? "");
            int fbBStart = fbTr.Count;
            for (int i = 0; i < bullets.Count; i++) fbTr.Add(bullets[i]);
            int fbDStart = fbTr.Count;
            for (int i = 0; i < details.Count; i++) fbTr.Add(details[i]);
            int fbWIdx = -1;
            if (wikiCard != null && !string.IsNullOrEmpty(wikiCard.Summary))
            {
                fbWIdx = fbTr.Count;
                fbTr.Add(wikiCard.Summary);
            }
            EnsureSystemLangBatch(fbTr, sysIso);
            lead = fbTr[0];
            summary = fbTr[1];
            for (int i = 0; i < bullets.Count; i++) bullets[i] = fbTr[fbBStart + i];
            for (int i = 0; i < details.Count; i++) details[i] = fbTr[fbDStart + i];
            if (fbWIdx >= 0 && wikiCard != null) wikiCard.Summary = fbTr[fbWIdx];

            string bulletsTitle = sysRu ? "Ключевые факты" : "Key facts";
            if (isHowTo && wikiText.Length == 0) bulletsTitle = sysRu ? "Как сделать" : "How to";
            else if (isCompare && wikiText.Length == 0) bulletsTitle = sysRu ? "Сравнение и детали" : "Comparison & details";
            else if (wikiText.Length == 0 && IsQuestionQuery(q)) bulletsTitle = sysRu ? "Главное из ответа" : "Key takeaways";

            if (wikiText.Length == 0 && deepPages.Count > 0)
                badge = sysRu ? (isHowTo ? "Пошаговый ответ" : "Ответ ИИ") : (isHowTo ? "Step-by-step" : "AI Answer");

            AiOverviewResponse outResp = new AiOverviewResponse
            {
                Query = q,
                Lead = lead,
                Summary = summary,
                BulletsTitle = bulletsTitle,
                Bullets = bullets,
                Details = details,
                Sources = sources,
                Wiki = wikiCard,
                Badge = badge
            };
            if (wikiText.Length > 0)
                SaveAiCache(q, outResp);
            return outResp;
        }

        private static DateTime _pollinationsRetryAfterUtc = DateTime.MinValue;

        private static void RecordPollinationsCooldown(WebException wex)
        {
            try
            {
                HttpWebResponse resp = wex.Response as HttpWebResponse;
                if (resp != null && (int)resp.StatusCode == 402)
                {
                    int waitSec = 30;
                    using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    {
                        string body = sr.ReadToEnd() ?? "";
                        Match m = Regex.Match(body, @"Retry after\s+(\d+)\s*s", RegexOptions.IgnoreCase);
                        if (m.Success)
                        {
                            int parsed;
                            if (int.TryParse(m.Groups[1].Value, out parsed) && parsed > 0 && parsed <= 120)
                                waitSec = parsed;
                        }
                    }
                    _pollinationsRetryAfterUtc = DateTime.UtcNow.AddSeconds(waitSec);
                }
            }
            catch { }
        }

        private static bool TryGenerateRealAiAnswer(
            string query, string cleanQ, string wikiTitle, string wikiText,
            SearchResponse webResp, List<AiPageExtract> deepPages,
            string sysIso, string sysEng, string sysNat,
            out string aiLead, out string aiSummary, out string aiTitle, out List<string> aiBullets)
        {
            aiLead = "";
            aiSummary = "";
            aiTitle = "";
            aiBullets = new List<string>();
            if (string.IsNullOrEmpty(query) || query.Trim().Length < 2) return false;
            if (DateTime.UtcNow < _pollinationsRetryAfterUtc) return false;

            try
            {
                StringBuilder ctx = new StringBuilder();
                if (!string.IsNullOrEmpty(wikiText))
                {
                    string wt = CleanOverviewText(wikiText);
                    if (wt.Length > 680) wt = wt.Substring(0, 680);
                    ctx.Append("Wikipedia (").Append(wikiTitle).Append("): ").Append(wt).Append("\n");
                }
                if (deepPages != null && deepPages.Count > 0)
                {
                    int added = 0;
                    for (int i = 0; i < deepPages.Count && added < 6; i++)
                    {
                        AiPageExtract dp = deepPages[i];
                        if (dp == null || dp.Items == null) continue;
                        bool isOfficialWiki = (!string.IsNullOrEmpty(dp.Domain) &&
                            (dp.Domain.EndsWith(".fandom.com", StringComparison.OrdinalIgnoreCase) ||
                             dp.Domain.EndsWith("liquipedia.net", StringComparison.OrdinalIgnoreCase) ||
                             dp.Domain.EndsWith("wikipedia.org", StringComparison.OrdinalIgnoreCase)));
                        string tag = isOfficialWiki ? ("[HIGH TRUST WIKI: " + dp.Domain + "] ") : "Web fact: ";
                        for (int j = 0; j < dp.Items.Count && added < 6; j++)
                        {
                            string t = CleanOverviewText(dp.Items[j].Text);
                            if (t.Length < 10 || IsBoilerplateSnippet(t) || IsSeoFluff(t)) continue;
                            if (!isOfficialWiki && IsMemeOrParodySnippet(query, dp.Title, t)) continue;
                            if (t.Length > 300) t = t.Substring(0, 300);
                            ctx.Append(tag).Append(t).Append("\n");
                            added++;
                        }
                    }
                }
                if (webResp != null && webResp.Results != null)
                {
                    List<KeyValuePair<int, SearchResult>> rankedSnips = new List<KeyValuePair<int, SearchResult>>();
                    for (int i = 0; i < webResp.Results.Count; i++)
                    {
                        SearchResult sr = webResp.Results[i];
                        if (sr == null || string.IsNullOrEmpty(sr.Snippet)) continue;
                        string dom = string.IsNullOrEmpty(sr.Domain) ? FaviconResolver.GetDomain(sr.Url) : sr.Domain;
                        int sc = GetSourceTrustScore(dom, sr.Url, sr.Title, sr.Snippet, query);
                        if (sc < 0) continue; // выкидываем мемы, пародии, фейк-озвучки, репост-блоги
                        rankedSnips.Add(new KeyValuePair<int, SearchResult>(sc, sr));
                    }
                    rankedSnips.Sort(delegate (KeyValuePair<int, SearchResult> a, KeyValuePair<int, SearchResult> b) { return b.Key.CompareTo(a.Key); });
                    int sCount = 0;
                    for (int i = 0; i < rankedSnips.Count && sCount < 6; i++)
                    {
                        SearchResult sr = rankedSnips[i].Value;
                        string dom = string.IsNullOrEmpty(sr.Domain) ? FaviconResolver.GetDomain(sr.Url) : sr.Domain;
                        string sn = CleanOverviewText(sr.Snippet);
                        if (sn.Length < 24 || IsBoilerplateSnippet(sn) || IsSeoFluff(sn)) continue;
                        if (sn.Length > 280) sn = sn.Substring(0, 280);
                        string label = rankedSnips[i].Key >= 80 ? "[TRUSTED " : "Snippet [";
                        ctx.Append(label).Append(dom).Append("]: ").Append(sn).Append("\n");
                        sCount++;
                    }
                }

                string today = DateTime.Now.ToString("yyyy-MM-dd");
                string intentHint = IsHowToQuery(query)
                    ? "Give a direct, calm, immediately actionable lead sentence, then 4-6 clear, concrete, practical step-by-step instructions in bullets (no meta-talk, no teasers, no rhetorical questions)."
                    : (IsCompareQuery(query)
                        ? "Compare the options directly by key differences, pros/cons, and when to choose each."
                        : "Think carefully and give the exact direct answer in lead (names, numbers, dates, clear explanation) and concrete useful facts in bullets.");

                string sysPrompt =
                    "You are a clear, calm, intelligent AI Overview assistant inside the TerraLume browser. Today's date is " + today + ". " +
                    "Answer strictly in " + sysEng + " (" + sysNat + "), the user's Windows system language, even if the query or sources are in another language. " +
                    "CLARITY & QUALITY RULES: Write plain, crystal-clear, well-structured, direct explanations that any person immediately understands. " +
                    "Use 100% pure " + sysEng + " vocabulary — NEVER insert stray foreign words (e.g. Spanish/English nouns). " +
                    "Think for yourself using both sound common sense / general knowledge and reliable facts from the context below. " +
                    "Be calm, practical, matter-of-fact, and respectful — never judgmental, never childish, never preachy. " +
                    "Do NOT repeat the lead in summary (leave summary empty unless there is a distinct extra tip/warning). " +
                    "NEVER repeat article intros ('In this article we...', 'Expert told media...'), forum usernames/posts ('User X wrote...'), dream interpretations (unless the user asked about dreams), or fake statistics (do NOT invent WHO stats, years, or percentages!). " +
                    "For emergencies, safety, health, or practical 'what to do' questions, put the most urgent concrete steps FIRST. " +
                    "For factual questions (people, dates, specs, lore), prioritize [HIGH TRUST WIKI], Wikipedia, and [TRUSTED ...] sources, and never use memes, jokes, parodies, or fan-dubs. " +
                    intentHint + " " +
                    "No greetings, no ads, no typos, no mixed-script words, no markdown **bold** inside JSON strings. " +
                    "Return ONLY valid JSON with no markdown or code fences: " +
                    "{\"lead\":\"clear, direct 1-2 sentence answer in plain language\",\"summary\":\"optional short helpful tip (or empty string)\",\"title\":\"short clear section title in " + sysEng + "\",\"bullets\":[\"crisp self-contained point/step 1\",\"crisp self-contained point/step 2\",\"crisp self-contained point/step 3\",\"crisp self-contained point/step 4\",\"optional point/step 5\"]}";

                string userPrompt = "User query: " + query;
                if (ctx.Length > 0)
                    userPrompt += "\n\nVerified reference context:\n" + ctx.ToString();

                string content = "";
                JavaScriptSerializer jss = new JavaScriptSerializer();

                // Попытка 1: структурированный POST /openai с таймаутом 10 с, чтобы модель успевала додумать полный ответ
                try
                {
                    Dictionary<string, object> payload = new Dictionary<string, object>();
                    payload["model"] = "openai";
                    payload["temperature"] = 0.2;
                    payload["max_tokens"] = 650;
                    payload["messages"] = new object[]
                    {
                        new Dictionary<string, object> { { "role", "system" }, { "content", sysPrompt } },
                        new Dictionary<string, object> { { "role", "user" }, { "content", userPrompt } }
                    };
                    byte[] bodyBytes = Encoding.UTF8.GetBytes(jss.Serialize(payload));

                    HttpWebRequest req = (HttpWebRequest)WebRequest.Create("https://text.pollinations.ai/openai");
                    req.Method = "POST";
                    req.Proxy = null;
                    req.ContentType = "application/json; charset=utf-8";
                    req.UserAgent = "TerraLume/0.3";
                    req.KeepAlive = true;
                    req.Timeout = 10000;
                    req.ReadWriteTimeout = 10000;
                    req.ContentLength = bodyBytes.Length;
                    using (Stream rs = req.GetRequestStream())
                        rs.Write(bodyBytes, 0, bodyBytes.Length);

                    string respText = "";
                    using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                    using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                        respText = sr.ReadToEnd();

                    if (!string.IsNullOrEmpty(respText))
                    {
                        Dictionary<string, object> root = jss.Deserialize<Dictionary<string, object>>(respText);
                        if (root != null && root.ContainsKey("choices"))
                        {
                            System.Collections.ArrayList choices = root["choices"] as System.Collections.ArrayList;
                            if (choices != null && choices.Count > 0)
                            {
                                Dictionary<string, object> ch0 = choices[0] as Dictionary<string, object>;
                                if (ch0 != null && ch0.ContainsKey("message"))
                                {
                                    Dictionary<string, object> msg = ch0["message"] as Dictionary<string, object>;
                                    if (msg != null && msg.ContainsKey("content") && msg["content"] != null)
                                        content = Convert.ToString(msg["content"]).Trim();
                                }
                            }
                        }
                    }
                }
                catch (WebException wex)
                {
                    RecordPollinationsCooldown(wex);
                    content = "";
                }
                catch { content = ""; }

                // Попытка 2 (резервный канал, если POST вернул не-402 ошибку/таймаут): быстрый GET-эндпоинт с тем же контекстом
                if (string.IsNullOrEmpty(content) && DateTime.UtcNow >= _pollinationsRetryAfterUtc)
                {
                    try
                    {
                        string shortCtx = ctx.Length > 750 ? ctx.ToString(0, 750) : ctx.ToString();
                        string flatPrompt = "Answer directly, thoughtfully, and concisely strictly in " + sysEng + " (no greetings, no markdown, no article teasers). "
                            + "Today: " + today + ". Query: " + query
                            + (string.IsNullOrEmpty(shortCtx) ? "" : (" Context: " + shortCtx.Replace('\n', ' ')))
                            + " Give 1-2 clear summary sentences, then 4-5 concise actionable bullet points starting with '- '.";
                        string gUrl = "https://text.pollinations.ai/" + Uri.EscapeDataString(flatPrompt) + "?temperature=0.2";
                        HttpWebRequest greq = (HttpWebRequest)WebRequest.Create(gUrl);
                        greq.Method = "GET";
                        greq.Proxy = null;
                        greq.KeepAlive = true;
                        greq.UserAgent = "TerraLume/0.3";
                        greq.Timeout = 8500;
                        greq.ReadWriteTimeout = 8500;
                        using (HttpWebResponse gresp = (HttpWebResponse)greq.GetResponse())
                        using (StreamReader gsr = new StreamReader(gresp.GetResponseStream(), Encoding.UTF8))
                            content = (gsr.ReadToEnd() ?? "").Trim();
                    }
                    catch (WebException wex)
                    {
                        RecordPollinationsCooldown(wex);
                        content = "";
                    }
                    catch { content = ""; }
                }

                if (string.IsNullOrEmpty(content)) return false;

                // Срезаем возможные ```json ... ``` обёртки
                if (content.StartsWith("```"))
                {
                    int firstNl = content.IndexOf('\n');
                    if (firstNl > 0) content = content.Substring(firstNl + 1);
                    int lastFence = content.LastIndexOf("```");
                    if (lastFence > 0) content = content.Substring(0, lastFence);
                    content = content.Trim();
                }

                // Извлекаем JSON-объект, если вокруг есть лишний текст
                int jb0 = content.IndexOf('{');
                int jb1 = content.LastIndexOf('}');
                if (jb0 >= 0 && jb1 > jb0)
                {
                    string jsonSub = content.Substring(jb0, jb1 - jb0 + 1);
                    Dictionary<string, object> ans = null;
                    try { ans = jss.Deserialize<Dictionary<string, object>>(jsonSub); } catch { ans = null; }
                    if (ans != null)
                    {
                        object o;
                        if (ans.TryGetValue("lead", out o) && o != null) aiLead = Convert.ToString(o).Trim();
                        if (ans.TryGetValue("summary", out o) && o != null) aiSummary = Convert.ToString(o).Trim();
                        if (ans.TryGetValue("title", out o) && o != null) aiTitle = Convert.ToString(o).Trim();
                        string[] bKeys = new string[] { "bullets", "steps", "facts", "points", "items" };
                        for (int bk = 0; bk < bKeys.Length && aiBullets.Count == 0; bk++)
                        {
                            if (!ans.TryGetValue(bKeys[bk], out o) || o == null) continue;
                            System.Collections.IList bl = o as System.Collections.IList;
                            if (bl != null)
                            {
                                for (int i = 0; i < bl.Count && aiBullets.Count < 6; i++)
                                {
                                    object elem = bl[i];
                                    string it = "";
                                    if (elem is Dictionary<string, object>)
                                    {
                                        Dictionary<string, object> ed = (Dictionary<string, object>)elem;
                                        object ev;
                                        if (ed.TryGetValue("text", out ev) && ev != null) it = Convert.ToString(ev);
                                        else if (ed.TryGetValue("step", out ev) && ev != null) it = Convert.ToString(ev);
                                        else if (ed.TryGetValue("action", out ev) && ev != null) it = Convert.ToString(ev);
                                        else if (ed.TryGetValue("description", out ev) && ev != null) it = Convert.ToString(ev);
                                    }
                                    else if (elem != null)
                                    {
                                        it = Convert.ToString(elem);
                                    }
                                    it = (it ?? "").Trim();
                                    if (it.Length >= 8) aiBullets.Add(it);
                                }
                            }
                            else if (o is string)
                            {
                                string[] slines = Convert.ToString(o).Replace("\r", "").Split('\n');
                                for (int i = 0; i < slines.Length && aiBullets.Count < 6; i++)
                                {
                                    string it = CleanBulletPrefix(Regex.Replace(slines[i].Trim(), @"^\d{1,2}[\.\)]\s+", ""));
                                    if (it.Length >= 8) aiBullets.Add(it);
                                }
                            }
                        }
                    }
                }
                else
                {
                    // Простой разбор текстового ответа (поддерживает '- ', '• ', '* ', '1. ', '2) ' и убирает **bold**)
                    string[] lines = content.Replace("\r", "").Split('\n');
                    StringBuilder leadSb = new StringBuilder();
                    for (int li = 0; li < lines.Length; li++)
                    {
                        string ln = lines[li].Trim().Replace("**", "");
                        if (ln.Length == 0) continue;
                        bool isBulletLine = ln.StartsWith("- ") || ln.StartsWith("• ") || ln.StartsWith("* ")
                            || Regex.IsMatch(ln, @"^\d{1,2}[\.\)]\s+");
                        if (isBulletLine)
                        {
                            string b = CleanBulletPrefix(Regex.Replace(ln, @"^\d{1,2}[\.\)]\s+", ""));
                            if (b.Length >= 8 && aiBullets.Count < 6) aiBullets.Add(b);
                        }
                        else if (leadSb.Length < 420)
                        {
                            if (leadSb.Length > 0) leadSb.Append(' ');
                            leadSb.Append(ln);
                        }
                    }
                    aiLead = TrimOverviewSentence(CleanOverviewText(leadSb.ToString()), 440);
                    if (string.IsNullOrEmpty(aiLead) && aiBullets.Count > 0)
                    {
                        aiLead = aiBullets[0];
                        aiBullets.RemoveAt(0);
                    }
                }

                if (string.IsNullOrEmpty(aiLead) || aiLead.Length < 18) return false;
                aiLead = CleanBulletPrefix(aiLead.Replace("**", ""));
                aiSummary = CleanBulletPrefix(aiSummary.Replace("**", ""));
                aiTitle = CleanBulletPrefix(aiTitle.Replace("**", ""));
                if (!IsCleanLlmText(aiLead, sysIso)) return false;
                if (!string.IsNullOrEmpty(aiSummary) && !IsCleanLlmText(aiSummary, sysIso)) aiSummary = "";
                if (!string.IsNullOrEmpty(aiTitle) && !IsCleanLlmText(aiTitle, sysIso)) aiTitle = "";
                List<string> goodBullets = new List<string>();
                for (int i = 0; i < aiBullets.Count; i++)
                {
                    string cb = CleanBulletPrefix(aiBullets[i].Replace("**", ""));
                    if (cb.Length >= 8 && IsCleanLlmText(cb, sysIso))
                        goodBullets.Add(cb);
                }
                aiBullets = goodBullets;
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static string CleanBulletPrefix(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Trim();
            while (s.Length > 0 && (s[0] == '.' || s[0] == '-' || s[0] == '•' || s[0] == '*' || s[0] == '—' || s[0] == ' '))
                s = s.Substring(1).TrimStart();
            return s;
        }

        private static bool HasCjk(string s)
        {
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if ((c >= '\u4E00' && c <= '\u9FFF') ||
                    (c >= '\u3040' && c <= '\u30FF') ||
                    (c >= '\uAC00' && c <= '\uD7AF'))
                    return true;
            }
            return false;
        }

        private static bool HasMixedCyrLatWord(string s)
        {
            bool hasC = false, hasL = false;
            for (int i = 0; i <= s.Length; i++)
            {
                char c = i < s.Length ? s[i] : ' ';
                bool isLetter = char.IsLetter(c);
                if (isLetter)
                {
                    if (c >= '\u0400' && c <= '\u04FF') hasC = true;
                    else if ((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z')) hasL = true;
                }
                else
                {
                    if (hasC && hasL) return true;
                    hasC = false;
                    hasL = false;
                }
            }
            return false;
        }

        private static bool IsCleanLlmText(string s, string sysIso)
        {
            if (string.IsNullOrEmpty(s)) return false;
            string low = s.ToLowerInvariant();
            if (low.Contains("payment required") || low.Contains("rate limit") ||
                low.Contains("service unavailable") || low.Contains("as an ai") ||
                low.Contains("i cannot answer") || low.Contains("bad gateway") ||
                low.Contains("pollinations.ai") || low.Contains("free tier") ||
                low.Contains("api key") || low.Contains("error 402") ||
                low.Contains("error 502") || low.Contains("quota exceeded"))
                return false;
            if (sysIso != "zh" && sysIso != "ja" && sysIso != "ko" && HasCjk(s))
                return false;
            if ((sysIso == "ru" || sysIso == "uk" || sysIso == "be") && Regex.IsMatch(s, @"[áéíóúñçãõàèìòùâêîôû]", RegexOptions.IgnoreCase))
                return false;
            if (HasMixedCyrLatWord(s))
                return false;
            return true;
        }

        private static bool NeedsSystemTranslation(string text, string sysIso)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(sysIso) || sysIso.Length != 2) return false;
            int cyr = 0, lat = 0;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c >= '\u0400' && c <= '\u04FF') cyr++;
                else if ((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z')) lat++;
            }
            int tot = cyr + lat;
            if (tot < 10) return false;
            bool sysCyr = (sysIso == "ru" || sysIso == "uk" || sysIso == "be" || sysIso == "bg" || sysIso == "kk");
            if (sysCyr && lat > cyr * 2) return true;
            if (!sysCyr && sysIso == "en" && cyr > lat * 2) return true;
            return false;
        }

        private static void EnsureSystemLangBatch(List<string> items, string sysIso)
        {
            if (items == null || items.Count == 0 || string.IsNullOrEmpty(sysIso)) return;
            List<int> idxs = new List<int>();
            StringBuilder joined = new StringBuilder();
            for (int i = 0; i < items.Count; i++)
            {
                string s = items[i];
                if (string.IsNullOrEmpty(s) || !NeedsSystemTranslation(s, sysIso)) continue;
                if (joined.Length > 0) joined.Append("\n<<<TL>>>\n");
                joined.Append(s);
                idxs.Add(i);
            }
            if (idxs.Count == 0) return;
            string trAll = TranslateTextGtx(joined.ToString(), sysIso);
            if (string.IsNullOrEmpty(trAll)) return;
            if (idxs.Count == 1)
            {
                items[idxs[0]] = trAll.Trim();
                return;
            }
            string[] parts = trAll.Split(new string[] { "<<<TL>>>" }, StringSplitOptions.None);
            if (parts.Length == idxs.Count)
            {
                for (int i = 0; i < idxs.Count; i++)
                {
                    string pt = (parts[i] ?? "").Trim();
                    if (pt.Length > 0) items[idxs[i]] = pt;
                }
            }
            else
            {
                // Запасной параллельный перевод по частям (всё равно в разы быстрее последовательного!)
                Task[] ts = new Task[idxs.Count];
                for (int i = 0; i < idxs.Count; i++)
                {
                    int ci = idxs[i];
                    ts[i] = Task.Factory.StartNew(delegate { items[ci] = EnsureSystemLang(items[ci], sysIso); });
                }
                try { Task.WaitAll(ts, 2200); } catch { }
            }
        }

        private static string EnsureSystemLang(string text, string sysIso)
        {
            if (string.IsNullOrEmpty(text)) return text;
            if (!NeedsSystemTranslation(text, sysIso)) return text;
            string tr = TranslateTextGtx(text, sysIso);
            return string.IsNullOrEmpty(tr) ? text : tr;
        }

        private static string TranslateTextGtx(string text, string targetIso)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(targetIso)) return "";
            try
            {
                if (text.Length > 2200) text = text.Substring(0, 2200);
                string url = "https://translate.googleapis.com/translate_a/single?client=gtx&sl=auto&tl="
                    + Uri.EscapeDataString(targetIso) + "&dt=t&q=" + Uri.EscapeDataString(text);
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "GET";
                req.UserAgent = "Mozilla/5.0";
                req.Timeout = 2200;
                req.ReadWriteTimeout = 2200;
                string body;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    body = sr.ReadToEnd();
                if (string.IsNullOrEmpty(body)) return "";
                JavaScriptSerializer jss = new JavaScriptSerializer();
                object parsed = jss.DeserializeObject(body);
                object[] root = parsed as object[];
                if (root == null || root.Length == 0) return "";
                object[] segs = root[0] as object[];
                if (segs == null) return "";
                StringBuilder sb = new StringBuilder();
                for (int i = 0; i < segs.Length; i++)
                {
                    object[] pair = segs[i] as object[];
                    if (pair != null && pair.Length > 0 && pair[0] != null)
                        sb.Append(Convert.ToString(pair[0]));
                }
                return sb.ToString().Trim();
            }
            catch
            {
                return "";
            }
        }

        private static void SaveAiCache(string query, AiOverviewResponse resp)
        {
            string key = GetAiCacheKey(query);
            if (string.IsNullOrEmpty(query) || resp == null) return;
            lock (AiCacheLock)
            {
                if (AiCache.Count >= 64) AiCache.Clear();
                AiCache[key] = new AiCacheEntry { Created = DateTime.UtcNow, Response = resp };
            }
        }

        private static bool IsMostlyLatin(string q)
        {
            if (string.IsNullOrEmpty(q)) return false;
            int lat = 0, cyr = 0;
            for (int i = 0; i < q.Length; i++)
            {
                char c = q[i];
                if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z')) lat++;
                else if ((c >= 'а' && c <= 'я') || (c >= 'А' && c <= 'Я') || c == 'ё' || c == 'Ё') cyr++;
            }
            return lat > 0 && lat >= cyr;
        }

        private static string TrimOverviewSentence(string s, int maxLen)
        {
            string t = (s ?? "").Trim().TrimEnd(' ', '·', '-', '—');
            if (t.Length <= maxLen) return t;
            int cut = t.LastIndexOf(' ', maxLen - 2);
            if (cut < maxLen / 2) cut = maxLen - 1;
            return t.Substring(0, cut).TrimEnd(' ', ',', ';', ':') + "…";
        }

        private const string WikiUserAgent = "TerraLumeBrowser/0.1.4 (https://github.com/bobersasha555-ux/Terralume)";

        private static readonly string[] QueryPrefixes = new string[]
        {
            "что такое ", "кто такой ", "кто такая ", "кто такие ",
            "расскажи про ", "расскажи о ", "информация о ", "информация про ",
            "что значит ", "что означает ", "определение ", "википедия ",
            "wikipedia ", "wiki ", "покажи ", "это "
        };

        private static readonly HashSet<string> StopWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "что", "как", "где", "кто", "куда", "откуда", "когда", "почему", "зачем",
            "такое", "такой", "такая", "такие", "это", "этот", "эта", "эти",
            "для", "или", "про", "при", "под", "над", "без", "между", "через",
            "what", "who", "where", "when", "why", "how", "the", "and", "for", "with", "about"
        };

        private static readonly HashSet<string> ShortAcronyms = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "ии", "вк", "рф", "пк", "тв", "жд", "дт", "уф", "мм", "см", "кг", "км", "сша", "оон", "ес", "снг",
            "ai", "os", "js", "ts", "go", "ui", "ux", "vr", "ar", "3d", "ip", "db", "ml", "hr", "it", "pc", "tv", "uk", "us", "eu"
        };

        private static readonly Dictionary<string, string> QueryAliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "ии", "искусственный интеллект" },
            { "пк", "персональный компьютер" },
            { "террария", "terraria" },
            { "майнкрафт", "minecraft" },
            { "айфон", "iphone" },
            { "питон", "python" },
            { "ютуб", "youtube" },
            { "телеграм", "telegram" },
            { "дискорд", "discord" },
            { "стим", "steam" },
            { "виндовс", "windows" },
            { "андроид", "android" },
            { "гугл", "google" },
            { "яндекс", "yandex" },
            { "линукс", "linux" },
            { "фотошоп", "photoshop" }
        };

        private static readonly string[] NonWikiMarkers = new string[]
        {
            "как ", "почему ", "зачем ", "сколько стоит", "где купить", "где скачать",
            "погода", "курс доллара", "курс евро", "курс валют", "курс ", "расписание",
            "купить ", "цена ", "цены ", "скачать ", "смотреть онлайн", "онлайн ",
            "текст песни", "перевод ", "перевести ", "рецепт ", "рецепты ", "время в ",
            "лучшие ", "топ ", "отзывы ", "форум ", "промокод", "доставка ", "авито ", "озон ", "wildberries"
        };

        private static readonly string[] BoilerplateMarkers = new string[]
        {
            "cookie", "куки", "политик", "конфиденциальност", "подпишитесь",
            "войти в аккаунт", "все права защищены", "перейти к содержанию",
            "включить javascript", "мы используем файлы",
            "бесплатно без регистрации", "в хорошем качестве без регистрации",
            "в добрые руки", "объявлений по цене", "объявления частных продавцов",
            "бесплатные объявления", "проверенных отзывов", "доставка и оплата",
            "в наличии", "купить с доставкой", "смотреть видео", "плейлист канала"
        };

        private static readonly HashSet<string> AdDomains = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "avito.ru", "youla.ru", "farpost.ru", "cian.ru", "auto.ru", "drom.ru",
            "ozon.ru", "wildberries.ru", "market.yandex.ru", "rutube.ru", "pinterest.com", "ru.pinterest.com"
        };

        private static readonly string[] RelationPrefixes = new string[]
        {
            "столица ", "президент ", "население ", "площадь ", "валюта ",
            "основатель ", "автор ", "режиссер ", "режиссёр ", "глава ",
            "герб ", "флаг ", "гимн ", "король ", "королева ", "премьер "
        };

        private static bool IsRelationQuery(string q)
        {
            string l = NormalizeForMatch(q).Trim();
            for (int i = 0; i < RelationPrefixes.Length; i++)
                if (l.StartsWith(RelationPrefixes[i], StringComparison.Ordinal)) return true;
            return false;
        }

        private static bool IsAdDomain(string dom)
        {
            if (string.IsNullOrEmpty(dom)) return false;
            string d = dom.ToLowerInvariant();
            if (AdDomains.Contains(d)) return true;
            if (d.EndsWith(".avito.ru") || d.EndsWith(".farpost.ru") || d.EndsWith(".youla.ru")) return true;
            return false;
        }

        private static string StripQueryPrefixes(string q)
        {
            string s = WsRe.Replace((q ?? "").Trim(), " ");
            bool changed = true;
            while (changed)
            {
                changed = false;
                for (int i = 0; i < QueryPrefixes.Length; i++)
                {
                    if (s.StartsWith(QueryPrefixes[i], StringComparison.OrdinalIgnoreCase) && s.Length > QueryPrefixes[i].Length + 1)
                    {
                        s = s.Substring(QueryPrefixes[i].Length).Trim();
                        changed = true;
                        break;
                    }
                }
            }
            return s.TrimEnd('?', '!', '.').Trim();
        }

        private static bool IsNonWikiQuery(string q)
        {
            string l = (q ?? "").Trim().ToLowerInvariant();
            if (l.Length == 0) return true;
            for (int i = 0; i < NonWikiMarkers.Length; i++)
            {
                if (l.StartsWith(NonWikiMarkers[i], StringComparison.Ordinal) || (NonWikiMarkers[i].Length >= 6 && l.Contains(NonWikiMarkers[i])))
                    return true;
            }
            return false;
        }

        private static bool IsBoilerplateSnippet(string s)
        {
            string l = (s ?? "").ToLowerInvariant();
            for (int i = 0; i < BoilerplateMarkers.Length; i++)
                if (l.Contains(BoilerplateMarkers[i])) return true;
            return false;
        }

        private static string NormalizeForMatch(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("\u0301", "").Replace('ё', 'е').Replace('Ё', 'Е').ToLowerInvariant();
        }

        private static string TranslitRuToEn(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            StringBuilder sb = new StringBuilder(s.Length * 2);
            for (int i = 0; i < s.Length; i++)
            {
                char c = char.ToLowerInvariant(s[i]);
                switch (c)
                {
                    case 'а': sb.Append('a'); break;
                    case 'б': sb.Append('b'); break;
                    case 'в': sb.Append('v'); break;
                    case 'г': sb.Append('g'); break;
                    case 'д': sb.Append('d'); break;
                    case 'е': sb.Append('e'); break;
                    case 'ё': sb.Append('e'); break;
                    case 'ж': sb.Append("zh"); break;
                    case 'з': sb.Append('z'); break;
                    case 'и': sb.Append('i'); break;
                    case 'й': sb.Append('i'); break;
                    case 'к': sb.Append('k'); break;
                    case 'л': sb.Append('l'); break;
                    case 'м': sb.Append('m'); break;
                    case 'н': sb.Append('n'); break;
                    case 'о': sb.Append('o'); break;
                    case 'п': sb.Append('p'); break;
                    case 'р': sb.Append('r'); break;
                    case 'с': sb.Append('s'); break;
                    case 'т': sb.Append('t'); break;
                    case 'у': sb.Append('u'); break;
                    case 'ф': sb.Append('f'); break;
                    case 'х': sb.Append('h'); break;
                    case 'ц': sb.Append("ts"); break;
                    case 'ч': sb.Append("ch"); break;
                    case 'ш': sb.Append("sh"); break;
                    case 'щ': sb.Append("sh"); break;
                    case 'ъ': break;
                    case 'ы': sb.Append('y'); break;
                    case 'ь': break;
                    case 'э': sb.Append('e'); break;
                    case 'ю': sb.Append("yu"); break;
                    case 'я': sb.Append("ya"); break;
                    default: sb.Append(c); break;
                }
            }
            return sb.ToString();
        }

        private static List<string> ExtractQueryTerms(string query)
        {
            List<string> terms = new List<string>();
            string norm = NormalizeForMatch(query);
            string[] parts = norm.Split(new char[] { ' ', ',', '.', '?', '!', '-', ':', ';', '"', '«', '»', '(', ')' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string w = parts[i];
                if (StopWords.Contains(w)) continue;
                if (w.Length >= 3 || ShortAcronyms.Contains(w) || (w.Length >= 1 && char.IsDigit(w[0])))
                    terms.Add(w);
            }
            return terms;
        }

        private static bool TermMatchesText(string term, string hayNorm)
        {
            if (string.IsNullOrEmpty(term) || string.IsNullOrEmpty(hayNorm)) return false;
            if (term.Length <= 2 && !char.IsDigit(term[0]))
            {
                return Regex.IsMatch(hayNorm, @"(?:^|[^a-zа-я0-9])" + Regex.Escape(term) + @"(?:$|[^a-zа-я0-9])");
            }
            string stem = term.Length > 5 ? term.Substring(0, term.Length - 2) : (term.Length > 4 ? term.Substring(0, term.Length - 1) : term);
            if (hayNorm.IndexOf(stem, StringComparison.Ordinal) >= 0) return true;
            string alias;
            if (QueryAliases.TryGetValue(term, out alias) && hayNorm.IndexOf(alias, StringComparison.Ordinal) >= 0) return true;
            string tr = TranslitRuToEn(term);
            if (tr != term && tr.Length >= 4)
            {
                string trStem = tr.Length > 5 ? tr.Substring(0, tr.Length - 1) : tr;
                if (hayNorm.IndexOf(trStem, StringComparison.Ordinal) >= 0) return true;
            }
            return false;
        }

        private static string ApplyWordAliases(string query)
        {
            string q = (query ?? "").Trim();
            if (q.Length == 0) return "";
            string whole;
            if (QueryAliases.TryGetValue(q, out whole)) return whole;
            string[] parts = q.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            bool changed = false;
            for (int i = 0; i < parts.Length; i++)
            {
                string al;
                if (QueryAliases.TryGetValue(parts[i], out al))
                {
                    parts[i] = al;
                    changed = true;
                }
            }
            return changed ? string.Join(" ", parts) : q;
        }

        private static string StripParentheticalTitle(string title)
        {
            return WsRe.Replace(Regex.Replace(title ?? "", @"\([^)]*\)", " "), " ").Trim();
        }

        private static int ScoreWikiCandidate(string query, string title, string extract, int rankIndex, bool isDisambig)
        {
            if (isDisambig) return -1000;
            string qNorm = NormalizeForMatch(query).Trim();
            string qSearchNorm = NormalizeForMatch(ApplyWordAliases(query)).Trim();
            string tNorm = NormalizeForMatch(title).Trim();
            string tBase = NormalizeForMatch(StripParentheticalTitle(title)).Trim();
            string exHead = NormalizeForMatch(extract.Length > 260 ? extract.Substring(0, 260) : extract);
            if (exHead.Contains("многозначный термин") || exHead.Contains("может означать:") || exHead.Contains("may refer to:"))
                return -1000;

            List<string> terms = ExtractQueryTerms(qNorm);
            if (terms.Count == 0) return -1;
            string qTr = TranslitRuToEn(qNorm);

            // 1) Точное совпадение заголовка (без скобочного уточнения)
            if (tBase == qNorm || tBase == qSearchNorm || tBase == qTr)
                return 140 + Math.Max(0, 12 - rankIndex * 3);

            string[] titleWords = tBase.Split(new char[] { ' ', ',', '.', '-', '—', ':', ';', '«', '»', '"' }, StringSplitOptions.RemoveEmptyEntries);
            int titleHits = 0;
            int headHits = 0;
            for (int i = 0; i < terms.Count; i++)
            {
                string w = terms[i];
                if (TermMatchesText(w, tBase)) titleHits++;
                else if (TermMatchesText(w, exHead)) headHits++;
            }

            // 2) Однословный запрос (например «котята», «игры», «собаки»):
            //    строго ЗАПРЕЩАЕМ статьи с лишними словами в заголовке (никаких «Взрывные котята», «Голодные игры»!)
            if (terms.Count == 1)
            {
                if (titleHits == 1 && titleWords.Length == 1)
                    return 125 + Math.Max(0, 10 - rankIndex * 3);
                return -1;
            }

            // 3) Многословный запрос: либо все ключевые слова присутствуют в заголовке (допускаем +1 слово для ФИО),
            //    либо это запрос-отношение («столица франции» → «Париж») на #1 месте с совпадением в первом абзаце.
            if (titleHits == terms.Count && titleWords.Length <= terms.Count + 1)
                return 115 + Math.Max(0, 12 - rankIndex * 3);
            if (IsRelationQuery(qNorm) && rankIndex == 0 && (titleHits + headHits) == terms.Count)
                return 100;

            return -1;
        }

        private static bool IsDdgRelevant(string query, string heading, string text)
        {
            if (string.IsNullOrEmpty(query) || string.IsNullOrEmpty(text)) return false;
            string qNorm = NormalizeForMatch(query).Trim();
            string hNorm = NormalizeForMatch(heading).Trim();
            string tHead = NormalizeForMatch(text.Length > 260 ? text.Substring(0, 260) : text);
            if (tHead.Contains("may refer to") || tHead.Contains("может означать")) return false;
            // Защита от абсурдных акронимов/малоизвестных планов (например Cold War plan «PYTHON» вместо языка Python)
            if (hNorm.Length > 0 && hNorm == qNorm && text.StartsWith(query.ToUpperInvariant() + " was ", StringComparison.Ordinal) && query.ToUpperInvariant() != query)
                return false;
            List<string> terms = ExtractQueryTerms(qNorm);
            if (terms.Count == 0) return false;
            int hits = 0;
            for (int i = 0; i < terms.Count; i++)
                if (TermMatchesText(terms[i], hNorm) || TermMatchesText(terms[i], tHead)) hits++;
            return hits == terms.Count && (hNorm.Length == 0 || TermMatchesText(terms[0], hNorm) || hNorm.Contains(qNorm));
        }

        private static int ScoreSentenceRelevance(string cleanQ, string rawQ, string sent, string title, int resultIdx)
        {
            List<string> terms = ExtractQueryTerms(cleanQ.Length > 0 ? cleanQ : rawQ);
            string sNorm = NormalizeForMatch(sent);
            string tNorm = NormalizeForMatch(title);
            int score = Math.Max(0, 14 - resultIdx * 2);
            for (int i = 0; i < terms.Count; i++)
            {
                if (TermMatchesText(terms[i], sNorm)) score += 18;
                else if (TermMatchesText(terms[i], tNorm)) score += 6;
            }
            if (sent.Length >= 80 && sent.Length <= 240) score += 8;
            if (sent.EndsWith(".") || sent.EndsWith("!") || sent.EndsWith("?")) score += 4;
            return score;
        }

        private static string FetchWikiJson(string apiUrl)
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(apiUrl);
            req.Method = "GET";
            req.Proxy = null;
            req.KeepAlive = true;
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            req.UserAgent = WikiUserAgent;
            req.Timeout = 1050;
            req.ReadWriteTimeout = 1050;
            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                return sr.ReadToEnd();
        }

        private static bool TryExtractWikiPage(Dictionary<string, object> pg, out string title, out string extract, out string url, out string thumb, out bool isDisambig, out int rankIdx)
        {
            title = "";
            extract = "";
            url = "";
            thumb = "";
            isDisambig = false;
            rankIdx = 5;
            if (pg == null || pg.ContainsKey("missing")) return false;
            object oT, oE, oU, oTh, oIdx, oPp;
            title = pg.TryGetValue("title", out oT) ? (Convert.ToString(oT) ?? "") : "";
            extract = pg.TryGetValue("extract", out oE) ? (Convert.ToString(oE) ?? "").Trim() : "";
            url = pg.TryGetValue("fullurl", out oU) ? (Convert.ToString(oU) ?? "") : "";
            if (pg.TryGetValue("index", out oIdx) && oIdx != null)
                try { rankIdx = Convert.ToInt32(oIdx) - 1; } catch { }
            if (pg.TryGetValue("pageprops", out oPp))
            {
                Dictionary<string, object> ppDict = oPp as Dictionary<string, object>;
                if (ppDict != null && ppDict.ContainsKey("disambiguation")) isDisambig = true;
            }
            if (pg.TryGetValue("thumbnail", out oTh))
            {
                Dictionary<string, object> thDict = oTh as Dictionary<string, object>;
                object oSrc;
                if (thDict != null && thDict.TryGetValue("source", out oSrc))
                    thumb = Convert.ToString(oSrc) ?? "";
            }
            return extract.Length >= 45 && !string.IsNullOrEmpty(url);
        }

        private static void FetchWikiOverviewLang(string lang, string query, out string title, out string extract, out string url, out string thumb)
        {
            title = "";
            extract = "";
            url = "";
            thumb = "";
            try
            {
                string searchQ = ApplyWordAliases(query);
                JavaScriptSerializer js = new JavaScriptSerializer();

                // 1) Сначала точный заголовок + официальные редиректы Википедии (например «Котята» → «Котёнок», «Собаки» → «Собака», «Игры» → «Игра»)
                if (!IsRelationQuery(query))
                {
                    string capQ = searchQ.Length > 0 ? char.ToUpper(searchQ[0]) + searchQ.Substring(1) : searchQ;
                    string exactUrl = "https://" + lang + ".wikipedia.org/w/api.php?action=query&titles="
                        + Uri.EscapeDataString(capQ)
                        + "&redirects=1&prop=extracts|info|pageimages|pageprops&ppprop=disambiguation&exintro=1&explaintext=1&exsentences=7&inprop=url&piprop=thumbnail&pithumbsize=520&format=json";
                    string exactJson = FetchWikiJson(exactUrl);
                    Dictionary<string, object> eRoot = js.DeserializeObject(exactJson) as Dictionary<string, object>;
                    object eQObj, ePagesObj;
                    if (eRoot != null && eRoot.TryGetValue("query", out eQObj))
                    {
                        Dictionary<string, object> eQ = eQObj as Dictionary<string, object>;
                        if (eQ != null && eQ.TryGetValue("pages", out ePagesObj))
                        {
                            Dictionary<string, object> ePages = ePagesObj as Dictionary<string, object>;
                            if (ePages != null)
                            {
                                foreach (KeyValuePair<string, object> kv in ePages)
                                {
                                    string pt, pex, pu, pth; bool pdis; int pidx;
                                    if (TryExtractWikiPage(kv.Value as Dictionary<string, object>, out pt, out pex, out pu, out pth, out pdis, out pidx))
                                    {
                                        string exHead = NormalizeForMatch(pex.Length > 260 ? pex.Substring(0, 260) : pex);
                                        if (!pdis && !exHead.Contains("многозначный термин") && !exHead.Contains("может означать:") && !exHead.Contains("may refer to:"))
                                        {
                                            title = pt;
                                            extract = pex;
                                            url = pu;
                                            thumb = pth;
                                            return;
                                        }
                                    }
                                }
                            }
                        }
                    }
                }

                // 2) Если точной статьи/редиректа нет — строгий поиск (без подстановки «Взрывных котят» на «котята»)
                string apiUrl = "https://" + lang + ".wikipedia.org/w/api.php?action=query&generator=search&gsrsearch="
                    + Uri.EscapeDataString(searchQ)
                    + "&gsrlimit=5&prop=extracts|info|pageimages|pageprops&ppprop=disambiguation&exintro=1&explaintext=1&exsentences=7&inprop=url&piprop=thumbnail&pithumbsize=520&format=json";
                string json = FetchWikiJson(apiUrl);

                Dictionary<string, object> root = js.DeserializeObject(json) as Dictionary<string, object>;
                if (root == null) return;
                object oQuery;
                if (!root.TryGetValue("query", out oQuery)) return;
                Dictionary<string, object> qDict = oQuery as Dictionary<string, object>;
                if (qDict == null) return;
                object oPages;
                if (!qDict.TryGetValue("pages", out oPages)) return;
                Dictionary<string, object> pages = oPages as Dictionary<string, object>;
                if (pages == null) return;

                int bestScore = 0;
                string bestT = "", bestEx = "", bestUrl = "", bestTh = "";
                foreach (KeyValuePair<string, object> kv in pages)
                {
                    string t, ex, fu, th; bool isDis; int rankIdx;
                    if (!TryExtractWikiPage(kv.Value as Dictionary<string, object>, out t, out ex, out fu, out th, out isDis, out rankIdx))
                        continue;

                    int sc = ScoreWikiCandidate(query, t, ex, Math.Max(0, rankIdx), isDis);
                    if (sc <= bestScore) continue;

                    bestScore = sc;
                    bestT = t;
                    bestEx = ex;
                    bestUrl = fu;
                    bestTh = th;
                }
                if (bestScore > 0 && !string.IsNullOrEmpty(bestEx))
                {
                    title = bestT;
                    extract = bestEx;
                    url = bestUrl;
                    thumb = bestTh;
                }
            }
            catch { }
        }

        private static bool OverviewMatchesQuery(string query, string text)
        {
            List<string> terms = ExtractQueryTerms(query);
            if (terms.Count == 0) return false;
            string hay = NormalizeForMatch(text);
            int hit = 0;
            for (int i = 0; i < terms.Count; i++)
                if (TermMatchesText(terms[i], hay)) hit++;
            return hit >= Math.Max(1, (terms.Count + 1) / 2);
        }

        private static void FetchDdgInstantAnswer(string query, out string heading, out string text, out string src, out string url, out List<string> topics)
        {
            heading = "";
            text = "";
            src = "";
            url = "";
            topics = new List<string>();
            try
            {
                string apiUrl = "https://api.duckduckgo.com/?q=" + Uri.EscapeDataString(query) + "&format=json&no_html=1&skip_disambig=1";
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(apiUrl);
                req.Method = "GET";
                req.Proxy = null;
                req.KeepAlive = true;
                req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
                req.UserAgent = UserAgent;
                req.Timeout = 850;
                req.ReadWriteTimeout = 850;
                string json;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    json = sr.ReadToEnd();
                JavaScriptSerializer js = new JavaScriptSerializer();
                Dictionary<string, object> d = js.DeserializeObject(json) as Dictionary<string, object>;
                if (d == null) return;
                object oAbs, oAns, oDef, oSrc, oUrl, oRel, oHd;
                heading = d.TryGetValue("Heading", out oHd) ? (Convert.ToString(oHd) ?? "").Trim() : "";
                string abs = d.TryGetValue("AbstractText", out oAbs) ? (Convert.ToString(oAbs) ?? "").Trim() : "";
                string ans = d.TryGetValue("Answer", out oAns) ? (Convert.ToString(oAns) ?? "").Trim() : "";
                string def = d.TryGetValue("Definition", out oDef) ? (Convert.ToString(oDef) ?? "").Trim() : "";
                if (!string.IsNullOrEmpty(ans)) text = ans;
                else if (!string.IsNullOrEmpty(abs)) text = abs;
                else if (!string.IsNullOrEmpty(def)) text = def;
                src = d.TryGetValue("AbstractSource", out oSrc) ? (Convert.ToString(oSrc) ?? "") : "";
                url = d.TryGetValue("AbstractURL", out oUrl) ? (Convert.ToString(oUrl) ?? "") : "";
                if (d.TryGetValue("RelatedTopics", out oRel) && oRel is object[])
                {
                    object[] arr = (object[])oRel;
                    for (int i = 0; i < arr.Length && topics.Count < 4; i++)
                    {
                        Dictionary<string, object> td = arr[i] as Dictionary<string, object>;
                        if (td == null) continue;
                        object oTxt;
                        if (td.TryGetValue("Text", out oTxt))
                        {
                            string tx = (Convert.ToString(oTxt) ?? "").Trim();
                            if (tx.Length >= 25) topics.Add(tx);
                        }
                    }
                }
            }
            catch { }
        }

        private static readonly Regex WikiNoiseRe = new Regex(@"(?:\[\d+\]|МФА\s*:\s*|\[\s*источник[^]]*\])", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex EmptyParenRe = new Regex(@"\(\s*[;,:—\-–]*\s*\)", RegexOptions.Compiled);

        private static string CleanOverviewText(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            string t = WebUtility.HtmlDecode(TagRe.Replace(s, " "));
            t = t.Replace("\u0301", "").Replace("\u00AD", "").Replace("\u200B", "").Replace("\uFEFF", "");
            t = WikiNoiseRe.Replace(t, " ");
            t = EmptyParenRe.Replace(t, " ");
            t = WsRe.Replace(t, " ");
            t = Regex.Replace(t, @"\(\s+", "(");
            t = Regex.Replace(t, @"\s+\)", ")");
            t = Regex.Replace(t, @"\(\s*[;,]\s*", "(");
            t = Regex.Replace(t, @"\s+([,;:.!?])", "$1");
            t = EmptyParenRe.Replace(t, " ");
            t = WsRe.Replace(t, " ").Trim().TrimStart(')', ',', ';', ':').Trim();
            return t;
        }

        private static readonly Regex AbbrevEndRe = new Regex(
            @"(?:^|[\s\(«""])(?:англ|лат|греч|фр|нем|исп|итал|рус|яп|кит|тур|азерб|арм|груз|евр|перс|санскр|пол|чеш|швед|фин|гол|нидерл|порт|род|ум|проф|акад|гл|ст|стр|рис|табл|обл|р-н|гг|вв|тыс|млн|млрд|руб|долл|мм|км|кг|мин|сек|ул|пр-т|кв|тел|напр|др|пр|см|им|ср|ок|г|в|т\.е|т\.д|т\.п|т\.к|т\.ч|т\.н|в т\.ч|н\.э|до н\.э|[а-яa-z])\.$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static List<string> SplitSentences(string text)
        {
            List<string> list = new List<string>();
            if (string.IsNullOrEmpty(text)) return list;
            string[] parts = Regex.Split(text, @"(?<=[.!?])\s+");
            StringBuilder cur = new StringBuilder();
            int parenDepth = 0;
            for (int i = 0; i < parts.Length; i++)
            {
                string p = parts[i].Trim();
                if (p.Length == 0) continue;
                if (cur.Length > 0) cur.Append(' ');
                cur.Append(p);
                for (int c = 0; c < p.Length; c++)
                {
                    if (p[c] == '(') parenDepth++;
                    else if (p[c] == ')' && parenDepth > 0) parenDepth--;
                }
                if (parenDepth == 0 && !AbbrevEndRe.IsMatch(p))
                {
                    string sent = cur.ToString().Trim();
                    if (sent.Length >= 20)
                        list.Add(sent);
                    cur.Clear();
                }
            }
            if (cur.Length > 0)
            {
                string tail = cur.ToString().Trim();
                if (tail.Length >= 20)
                    list.Add(tail);
            }
            if (list.Count == 0 && text.Length > 0)
                list.Add(text);
            return list;
        }

        private static string PickBestSnippetSentence(string snip)
        {
            string s = snip.Trim().TrimEnd(' ', '·', '-', '—');
            if (s.EndsWith("..."))
            {
                int lastDot = s.LastIndexOf('.');
                if (lastDot > 45 && lastDot < s.Length - 3)
                    return s.Substring(0, lastDot + 1).Trim();
            }
            return s;
        }

        private static string NormalizeSentenceKey(string s)
        {
            string k = (s ?? "").ToLowerInvariant();
            k = Regex.Replace(k, @"[^a-zа-я0-9]", "");
            if (k.Length > 48) k = k.Substring(0, 48);
            return k;
        }

        private static readonly Regex MathOnlyRe = new Regex(@"^\s*[0-9\(\)\+\-\*/\.,\s]+\s*$", RegexOptions.Compiled);

        private sealed class AiPageItem
        {
            public string Text;
            public bool IsStep;
        }

        private sealed class AiPageExtract
        {
            public string Url;
            public string Domain;
            public string Title;
            public List<AiPageItem> Items = new List<AiPageItem>();
        }

        private static readonly string[] SeoFluffMarkers = new string[]
        {
            "в этой статье мы", "в данной статье", "мы расскажем", "мы расскажет",
            "узнайте как", "узнайте, что считают", "найдите единомышленников",
            "читайте также", "поделиться в соцсетях", "оставьте комментарий",
            "наш телеграм", "подпишитесь на", "реклама", "erid:", "актуально на 20",
            "содержание статьи", "написал пост", "написала пост", "пост пикабушника",
            "получил на него", "в ответах mail", "ответах mail", "главное не паниковать",
            "вот как действовать шаг за шагом", "поделитесь своей точкой зрения"
        };

        private static bool IsJunkAnswerSentence(string s, bool qAboutDream)
        {
            if (string.IsNullOrEmpty(s)) return true;
            string tr = s.Trim();
            if (tr.EndsWith("?") || tr.EndsWith("?»") || tr.EndsWith("?\"")) return true;
            if (tr.Contains("!!!") || tr.Contains("???") || tr.Contains("💙") || tr.Contains("🔥")) return true;
            string l = tr.ToLowerInvariant();
            if (l.StartsWith("пользователь ") || l.Contains("написал пост") || l.Contains("написала пост") ||
                l.Contains("пост пикабушника") || l.Contains("пикабушник") || l.Contains("получил на него ") ||
                l.Contains("в ответах mail") || l.Contains("ответы mail") || l.Contains("вот как действовать") ||
                l.Contains("главное не паниковать") || l.Contains("в данной статье") || l.Contains("в этой статье") ||
                l.Contains("мы расскажет") || l.Contains("мы расскажем") || l.Contains("мы поговорим") ||
                l.Contains("ранее мы ") || l.Contains("прочитайте инструкцию"))
                return true;
            if (!qAboutDream && (l.Contains("во сне") || l.Contains("грёз") || l.Contains("грез") ||
                l.Contains("сонник") || l.Contains("к чему снится") || l.Contains("толкование снов") ||
                l.Contains("наяву")))
                return true;
            return false;
        }

        private static readonly string[] AnswerCueWords = new string[]
        {
            "потому что", "из-за", "так как", "поскольку", "чтобы ", "нужно ",
            "необходимо ", "следует ", "рекомендуется", "пропорци", "минут", "часов",
            "градус", "грамм", "литр", "составляет", "примерно", "около ", "в среднем",
            "можно ", "нельзя ", "разница", "отличие", "преимущество", "лучше всего",
            "промойте", "залейте", "добавьте", "варите", "перемешайте", "доведите до кипения",
            "откройте ", "нажмите ", "выберите ", "перезагрузите"
        };

        private static bool IsHowToQuery(string q)
        {
            string l = NormalizeForMatch(q).Trim();
            return l.StartsWith("как ") || l.Contains(" как ") || l.StartsWith("рецепт") || l.Contains("пошагово") || l.StartsWith("инструкция");
        }

        private static bool IsCompareQuery(string q)
        {
            string l = NormalizeForMatch(q).Trim();
            return l.Contains(" лучше") || l.Contains(" или ") || l.Contains("разниц") || l.Contains("отличи") || l.Contains(" vs ") || l.Contains("сравнен");
        }

        private static bool IsQuestionQuery(string q)
        {
            string l = NormalizeForMatch(q).Trim();
            if (l.EndsWith("?")) return true;
            string[] starts = new string[] { "как ", "почему ", "зачем ", "когда ", "где ", "сколько ", "какой ", "какая ", "какие ", "можно ли", "нужно ли", "чем ", "в чем ", "в чём ", "стоит ли ", "что лучше" };
            for (int i = 0; i < starts.Length; i++)
                if (l.StartsWith(starts[i], StringComparison.Ordinal)) return true;
            return false;
        }

        private static bool IsSeoFluff(string s)
        {
            string l = (s ?? "").ToLowerInvariant();
            if (l.Contains("карте «мир»") || l.Contains("кэшбэк") || l.Contains("промокод") || l.Contains("акции и скидки") || l.Contains("выбирайте выгодные покупки"))
                return true;
            if (l.Contains("статья автора") || l.Contains("в дзене") || l.Contains("к сожалению, не редкость") ||
                l.Contains("рассказал ") || l.Contains("рассказала ") || l.Contains("рассказываем,") ||
                l.Contains("а что делать, если") || l.Contains("добро.медиа") || l.Contains("читать далее") ||
                l.Contains("если ваше имущество пострадало") || l.Contains("необходимо разъяснить") ||
                l.Contains("снизилось на ") || l.Contains("выросло на ") || l.Contains("при этом чаще всего"))
                return true;
            for (int i = 0; i < SeoFluffMarkers.Length; i++)
                if (l.Contains(SeoFluffMarkers[i])) return true;
            return false;
        }

        private static int ScoreAnswerSentence(string cleanQ, string rawQ, string sent, string title, int resultIdx, bool isStep, bool isHowTo, bool isCompare)
        {
            int sc = ScoreSentenceRelevance(cleanQ, rawQ, sent, title, resultIdx);
            string sl = NormalizeForMatch(sent);
            for (int i = 0; i < AnswerCueWords.Length; i++)
            {
                if (sl.Contains(AnswerCueWords[i]))
                {
                    sc += (isHowTo ? 10 : 6);
                    break;
                }
            }
            if (isHowTo && isStep) sc += 20;
            if (isHowTo)
            {
                if (Regex.IsMatch(sl, @"\b(?:вызовите|позвоните|сообщите|наберите|уходите|выйдите|покиньте|закройте|перекройте|обесточьте|отключите|дышите|пригнитесь|эвакуируйте|не пользуйтесь|не открывайте|не заходите|не возвращайтесь|не тушите|call|leave|evacuate|close|avoid|never use|dial)\b"))
                    sc += 26;
                string rqLow = (rawQ ?? "").ToLowerInvariant();
                bool isEmergQ = Regex.IsMatch(rqLow, @"пожар|горит|дым|газ|кров|инсульт|инфаркт|отрав|утоп|сознани|дтп|взрыв|авар|fire|burn|bleed|emergency|poison|chok");
                if (isEmergQ && Regex.IsMatch(sl, @"\b(?:101|112|01|911|103|102|104)\b"))
                    sc += 24;
            }
            if (isHowTo && Regex.IsMatch(sent, @"\b\d+\s*(?:мин|сек|ч|час|гр|г|кг|мл|л|ст\.?\s*л|ч\.?\s*л|°|пропорц|1\s*[:/]\s*2)", RegexOptions.IgnoreCase))
                sc += 16;
            // Понижаем обрывочные вводные фразы, чтобы в главном ответе всегда стояла цельная ясная мысль
            if (Regex.IsMatch(sl, @"^(?:это следует|так что|вот как|при этом|однако|кроме того|в свою очередь|кстати|итак)\b"))
                sc -= 26;
            if (isCompare && (sl.Contains("быстрее") || sl.Contains("проще") || sl.Contains("лучше") || sl.Contains("минус") || sl.Contains("плюс") || sl.Contains("подходит")))
                sc += 12;
            if (sent.EndsWith("?")) sc -= 12;
            if (sent.Length < 45) sc -= 8;
            return sc;
        }

        private static readonly Regex StripBlockRe = new Regex(
            @"<(script|style|noscript|svg|nav|header|footer|aside|form)[^>]*>.*?</\1>",
            RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);
        private static readonly Regex PTagRe = new Regex(@"<(p|li)[^>]*>(.*?)</\1>", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);

        private static AiPageExtract FetchReadablePageExtract(string url, string domain, string title)
        {
            try
            {
                if (string.IsNullOrEmpty(url) || !url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                    return null;
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "GET";
                req.Proxy = null;
                req.KeepAlive = true;
                req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
                req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0.0.0 Safari/537.36";
                req.Accept = "text/html,application/xhtml+xml";
                req.Timeout = 850;
                req.ReadWriteTimeout = 850;
                string html = "";
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                {
                    string ct = (resp.ContentType ?? "").ToLowerInvariant();
                    if (ct.Length > 0 && !ct.Contains("html")) return null;
                    Encoding enc = Encoding.UTF8;
                    if (ct.Contains("windows-1251") || ct.Contains("cp1251"))
                    {
                        try { enc = Encoding.GetEncoding(1251); } catch { enc = Encoding.UTF8; }
                    }
                    using (Stream st = resp.GetResponseStream())
                    {
                        if (st == null) return null;
                        MemoryStream ms = new MemoryStream();
                        byte[] buf = new byte[8192];
                        int total = 0;
                        int n;
                        while (total < 65536 && (n = st.Read(buf, 0, Math.Min(buf.Length, 65536 - total))) > 0)
                        {
                            ms.Write(buf, 0, n);
                            total += n;
                        }
                        html = enc.GetString(ms.ToArray());
                    }
                }
                if (html.Length < 200) return null;
                html = StripBlockRe.Replace(html, " ");
                AiPageExtract ext = new AiPageExtract { Url = url, Domain = domain, Title = title };
                MatchCollection mc = PTagRe.Matches(html);
                for (int i = 0; i < mc.Count && ext.Items.Count < 14; i++)
                {
                    string tag = mc[i].Groups[1].Value.ToLowerInvariant();
                    string txt = CleanOverviewText(mc[i].Groups[2].Value);
                    if (txt.Length < 35 || txt.Length > 380) continue;
                    if (IsBoilerplateSnippet(txt) || IsSeoFluff(txt)) continue;
                    ext.Items.Add(new AiPageItem { Text = txt, IsStep = (tag == "li") });
                }
                return ext;
            }
            catch { return null; }
        }

        // ── Умные мгновенные утилиты для ИИ-обзора ──────────────────────────
        private static readonly object CbrLock = new object();
        private static DateTime CbrFetchedUtc = DateTime.MinValue;
        private static string CbrDateText = "";
        private static Dictionary<string, double> CbrRatesToRub = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

        private static Dictionary<string, double> GetCbrRates(out string dateTxt)
        {
            dateTxt = CbrDateText;
            lock (CbrLock)
            {
                if (CbrRatesToRub.Count > 0 && (DateTime.UtcNow - CbrFetchedUtc).TotalMinutes < 30)
                {
                    dateTxt = CbrDateText;
                    return new Dictionary<string, double>(CbrRatesToRub, StringComparer.OrdinalIgnoreCase);
                }
            }
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create("https://www.cbr-xml-daily.ru/daily_json.js");
                req.Method = "GET";
                req.Proxy = null;
                req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
                req.UserAgent = UserAgent;
                req.Timeout = 1800;
                req.ReadWriteTimeout = 1800;
                string json;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    json = sr.ReadToEnd();
                JavaScriptSerializer js = new JavaScriptSerializer();
                Dictionary<string, object> root = js.DeserializeObject(json) as Dictionary<string, object>;
                if (root == null) return null;
                object oVal, oDate;
                string dt = root.TryGetValue("Date", out oDate) ? (Convert.ToString(oDate) ?? "") : "";
                DateTime parsedDt;
                if (DateTime.TryParse(dt, out parsedDt))
                    dt = parsedDt.ToString("dd.MM.yyyy");
                Dictionary<string, object> valute = root.TryGetValue("Valute", out oVal) ? (oVal as Dictionary<string, object>) : null;
                if (valute == null) return null;
                Dictionary<string, double> map = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                map["RUB"] = 1.0;
                foreach (KeyValuePair<string, object> kv in valute)
                {
                    Dictionary<string, object> cur = kv.Value as Dictionary<string, object>;
                    if (cur == null) continue;
                    object oV, oN;
                    if (cur.TryGetValue("Value", out oV) && cur.TryGetValue("Nominal", out oN))
                    {
                        double val = Convert.ToDouble(oV);
                        double nom = Convert.ToDouble(oN);
                        if (nom > 0 && val > 0)
                            map[kv.Key] = val / nom;
                    }
                }
                lock (CbrLock)
                {
                    CbrRatesToRub = map;
                    CbrDateText = dt;
                    CbrFetchedUtc = DateTime.UtcNow;
                }
                dateTxt = dt;
                return map;
            }
            catch { return null; }
        }

        private static string MapCurrencyCode(string word)
        {
            string w = NormalizeForMatch(word).Trim('.', ',', '?', '!');
            if (w == "usd" || w == "$" || w.StartsWith("доллар") || w.StartsWith("бакс")) return "USD";
            if (w == "eur" || w == "€" || w.StartsWith("евро")) return "EUR";
            if (w == "rub" || w == "₽" || w.StartsWith("рубл") || w == "руб" || w == "р") return "RUB";
            if (w == "cny" || w.StartsWith("юан")) return "CNY";
            if (w == "gbp" || w == "£" || w.StartsWith("фунт")) return "GBP";
            if (w == "kzt" || w.StartsWith("тенге")) return "KZT";
            if (w == "byn" || w.StartsWith("белорус")) return "BYN";
            if (w == "try" || w.StartsWith("лир")) return "TRY";
            if (w == "jpy" || w.StartsWith("иен") || w.StartsWith("йен")) return "JPY";
            if (w == "uah" || w.StartsWith("грив")) return "UAH";
            return "";
        }

        public static AiOverviewResponse TryBuildUtilityAnswer(string q)
        {
            string ql = NormalizeForMatch(q).Trim().TrimEnd('?', '!', '.');

            // A) Проценты и расширенный калькулятор
            Match mPctOf = Regex.Match(ql, @"^(\d+(?:[.,]\d+)?)\s*%\s*(?:от|of)\s*(\d+(?:[.,]\d+)?)$");
            if (mPctOf.Success)
            {
                double pct = double.Parse(mPctOf.Groups[1].Value.Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture);
                double baseV = double.Parse(mPctOf.Groups[2].Value.Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture);
                double ans = baseV * pct / 100.0;
                return new AiOverviewResponse
                {
                    Query = q,
                    Lead = pct.ToString("0.####") + "% от " + baseV.ToString("0.####") + " = " + ans.ToString("0.######"),
                    Bullets = new List<string>(),
                    Sources = new List<AiOverviewSource>(),
                    Badge = "Калькулятор"
                };
            }
            Match mPctAdd = Regex.Match(ql, @"^(\d+(?:[.,]\d+)?)\s*([+-])\s*(\d+(?:[.,]\d+)?)\s*%$");
            if (mPctAdd.Success)
            {
                double baseV = double.Parse(mPctAdd.Groups[1].Value.Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture);
                string op = mPctAdd.Groups[2].Value;
                double pct = double.Parse(mPctAdd.Groups[3].Value.Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture);
                double delta = baseV * pct / 100.0;
                double ans = op == "+" ? (baseV + delta) : (baseV - delta);
                return new AiOverviewResponse
                {
                    Query = q,
                    Lead = baseV.ToString("0.####") + " " + op + " " + pct.ToString("0.####") + "% = " + ans.ToString("0.######"),
                    Summary = "Разница: " + (op == "+" ? "+" : "−") + delta.ToString("0.######"),
                    Bullets = new List<string>(),
                    Sources = new List<AiOverviewSource>(),
                    Badge = "Калькулятор"
                };
            }
            Match mSqrt = Regex.Match(ql, @"^(?:корень из|sqrt\(?)\s*(\d+(?:[.,]\d+)?)\)?$");
            if (mSqrt.Success)
            {
                double val = double.Parse(mSqrt.Groups[1].Value.Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture);
                if (val >= 0)
                {
                    return new AiOverviewResponse
                    {
                        Query = q,
                        Lead = "√" + val.ToString("0.####") + " = " + Math.Sqrt(val).ToString("0.########"),
                        Bullets = new List<string>(),
                        Sources = new List<AiOverviewSource>(),
                        Badge = "Калькулятор"
                    };
                }
            }
            Match mPow = Regex.Match(ql, @"^(\d+(?:[.,]\d+)?)\s*(?:\^|в степени)\s*(\d+(?:[.,]\d+)?)$");
            if (mPow.Success)
            {
                double a = double.Parse(mPow.Groups[1].Value.Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture);
                double b = double.Parse(mPow.Groups[2].Value.Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture);
                double res = Math.Pow(a, b);
                if (!double.IsNaN(res) && !double.IsInfinity(res))
                {
                    return new AiOverviewResponse
                    {
                        Query = q,
                        Lead = a.ToString("0.####") + "^" + b.ToString("0.####") + " = " + res.ToString("0.##########"),
                        Bullets = new List<string>(),
                        Sources = new List<AiOverviewSource>(),
                        Badge = "Калькулятор"
                    };
                }
            }
            double mathVal;
            if (TryEvaluateMath(q, out mathVal))
            {
                string valStr = mathVal.ToString("0.##########", System.Globalization.CultureInfo.InvariantCulture).Replace('.', ',');
                return new AiOverviewResponse
                {
                    Query = q,
                    Lead = q + " = " + valStr,
                    Bullets = new List<string>(),
                    Sources = new List<AiOverviewSource>(),
                    Badge = "Калькулятор"
                };
            }

            // B) Дата, время, обратный отсчёт
            DateTime now = DateTime.Now;
            System.Globalization.CultureInfo ru = new System.Globalization.CultureInfo("ru-RU");
            if (ql == "какой сейчас год" || ql == "какой год" || ql == "текущий год")
            {
                return new AiOverviewResponse { Query = q, Lead = "Сейчас " + now.Year + " год.", Bullets = new List<string>(), Sources = new List<AiOverviewSource>(), Badge = "Дата и время" };
            }
            if (ql.Contains("какое сегодня число") || ql == "дата сегодня" || ql == "какая сегодня дата" || ql == "сегодняшняя дата")
            {
                return new AiOverviewResponse { Query = q, Lead = "Сегодня " + now.ToString("d MMMM yyyy, dddd", ru) + ".", Bullets = new List<string>(), Sources = new List<AiOverviewSource>(), Badge = "Дата и время" };
            }
            if (ql.Contains("какой сегодня день недели") || ql == "день недели")
            {
                return new AiOverviewResponse { Query = q, Lead = "Сегодня " + now.ToString("dddd", ru) + " (" + now.ToString("dd.MM.yyyy") + ").", Bullets = new List<string>(), Sources = new List<AiOverviewSource>(), Badge = "Дата и время" };
            }
            if (ql == "который час" || ql == "сколько времени" || ql == "время сейчас" || ql == "текущее время")
            {
                return new AiOverviewResponse { Query = q, Lead = "Сейчас " + now.ToString("HH:mm") + " (" + now.ToString("d MMMM yyyy", ru) + ").", Bullets = new List<string>(), Sources = new List<AiOverviewSource>(), Badge = "Дата и время" };
            }
            if (ql.Contains("сколько дней до нового года") || ql.Contains("дней до нового года"))
            {
                DateTime target = new DateTime(now.Year + 1, 1, 1);
                int days = (int)Math.Ceiling((target - now.Date).TotalDays);
                return new AiOverviewResponse { Query = q, Lead = "До Нового " + target.Year + " года осталось " + days + " дн.", Bullets = new List<string>(), Sources = new List<AiOverviewSource>(), Badge = "Календарь" };
            }
            if (ql.Contains("сколько дней до лета"))
            {
                DateTime target = new DateTime(now.Month >= 6 ? now.Year + 1 : now.Year, 6, 1);
                int days = (int)Math.Ceiling((target - now.Date).TotalDays);
                return new AiOverviewResponse { Query = q, Lead = "До лета осталось " + days + " дн. (1 июня " + target.Year + ").", Bullets = new List<string>(), Sources = new List<AiOverviewSource>(), Badge = "Календарь" };
            }

            // C) Конвертер валют и курс ЦБ РФ
            Match mCur = Regex.Match(ql, @"^(?:(\d+(?:[.,]\d+)?)\s+)?([a-zа-я$€₽£]+)\s+(?:в|to|in)\s+([a-zа-я$€₽£]+)$");
            if (mCur.Success)
            {
                string c1 = MapCurrencyCode(mCur.Groups[2].Value);
                string c2 = MapCurrencyCode(mCur.Groups[3].Value);
                if (c1.Length > 0 && c2.Length > 0 && c1 != c2)
                {
                    string dt;
                    Dictionary<string, double> rates = GetCbrRates(out dt);
                    double r1, r2;
                    if (rates != null && rates.TryGetValue(c1, out r1) && rates.TryGetValue(c2, out r2) && r2 > 0)
                    {
                        double amt = mCur.Groups[1].Success ? double.Parse(mCur.Groups[1].Value.Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture) : 1.0;
                        double res = amt * r1 / r2;
                        return new AiOverviewResponse
                        {
                            Query = q,
                            Lead = amt.ToString("0.##") + " " + c1 + " = " + res.ToString("0.##") + " " + c2,
                            Summary = "По официальному курсу ЦБ РФ" + (dt.Length > 0 ? (" на " + dt) : "") + ".",
                            Bullets = new List<string>(),
                            Sources = new List<AiOverviewSource> { new AiOverviewSource { Domain = "cbr.ru", Url = "https://www.cbr.ru/currency_base/daily/", Title = "Курсы валют ЦБ РФ" } },
                            Badge = "Курс валют ЦБ РФ"
                        };
                    }
                }
            }
            if (ql.StartsWith("курс "))
            {
                string cur = MapCurrencyCode(ql.Substring(5).Trim());
                if (cur.Length == 0) cur = "USD";
                if (cur != "RUB")
                {
                    string dt;
                    Dictionary<string, double> rates = GetCbrRates(out dt);
                    double rv;
                    if (rates != null && rates.TryGetValue(cur, out rv))
                    {
                        List<string> bl = new List<string>();
                        double x;
                        if (cur != "USD" && rates.TryGetValue("USD", out x)) bl.Add("1 USD = " + x.ToString("0.00") + " ₽");
                        if (cur != "EUR" && rates.TryGetValue("EUR", out x)) bl.Add("1 EUR = " + x.ToString("0.00") + " ₽");
                        if (cur != "CNY" && rates.TryGetValue("CNY", out x)) bl.Add("1 CNY = " + x.ToString("0.00") + " ₽");
                        return new AiOverviewResponse
                        {
                            Query = q,
                            Lead = "1 " + cur + " = " + rv.ToString("0.00") + " ₽",
                            Summary = "Официальный курс ЦБ РФ" + (dt.Length > 0 ? (" на " + dt) : "") + ".",
                            BulletsTitle = "Другие валюты",
                            Bullets = bl,
                            Sources = new List<AiOverviewSource> { new AiOverviewSource { Domain = "cbr.ru", Url = "https://www.cbr.ru/currency_base/daily/", Title = "Курсы валют ЦБ РФ" } },
                            Badge = "Курс валют ЦБ РФ"
                        };
                    }
                }
            }

            // D) Простой конвертер величин (длина, вес, температура, память, время)
            Match mUnit = Regex.Match(ql, @"^(\d+(?:[.,]\d+)?)\s*([a-zа-я°/]+)\s+(?:в|to|in)\s+([a-zа-я°/]+)$");
            if (mUnit.Success)
            {
                double v = double.Parse(mUnit.Groups[1].Value.Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture);
                string u1 = mUnit.Groups[2].Value.TrimStart('°');
                string u2 = mUnit.Groups[3].Value.TrimStart('°');
                double? converted = ConvertSimpleUnit(v, u1, u2);
                if (converted.HasValue)
                {
                    return new AiOverviewResponse
                    {
                        Query = q,
                        Lead = v.ToString("0.####") + " " + u1 + " = " + converted.Value.ToString("0.####") + " " + u2,
                        Bullets = new List<string>(),
                        Sources = new List<AiOverviewSource>(),
                        Badge = "Конвертер"
                    };
                }
            }

            return null;
        }

        private static double? ConvertSimpleUnit(double v, string u1, string u2)
        {
            // Температура
            bool c1 = (u1 == "c" || u1 == "с" || u1.StartsWith("цельс"));
            bool f1 = (u1 == "f" || u1.StartsWith("фаренг"));
            bool k1 = (u1 == "k" || u1 == "к" || u1.StartsWith("кельв"));
            bool c2 = (u2 == "c" || u2 == "с" || u2.StartsWith("цельс"));
            bool f2 = (u2 == "f" || u2.StartsWith("фаренг"));
            bool k2 = (u2 == "k" || u2 == "к" || u2.StartsWith("кельв"));
            if (c1 && f2) return v * 9.0 / 5.0 + 32.0;
            if (f1 && c2) return (v - 32.0) * 5.0 / 9.0;
            if (c1 && k2) return v + 273.15;
            if (k1 && c2) return v - 273.15;

            // Линейные коэффициенты по группам
            Dictionary<string, double> len = new Dictionary<string, double> { { "мм", 0.001 }, { "mm", 0.001 }, { "см", 0.01 }, { "cm", 0.01 }, { "м", 1.0 }, { "m", 1.0 }, { "км", 1000.0 }, { "km", 1000.0 }, { "дюйм", 0.0254 }, { "дюймов", 0.0254 }, { "дюймах", 0.0254 }, { "in", 0.0254 }, { "фут", 0.3048 }, { "футов", 0.3048 }, { "ft", 0.3048 }, { "миля", 1609.344 }, { "миль", 1609.344 }, { "милях", 1609.344 }, { "mi", 1609.344 } };
            Dictionary<string, double> mass = new Dictionary<string, double> { { "г", 1.0 }, { "гр", 1.0 }, { "g", 1.0 }, { "кг", 1000.0 }, { "kg", 1000.0 }, { "т", 1000000.0 }, { "тонн", 1000000.0 }, { "фунт", 453.59237 }, { "фунтов", 453.59237 }, { "фунтах", 453.59237 }, { "lb", 453.59237 }, { "унц", 28.3495 }, { "oz", 28.3495 } };
            Dictionary<string, double> data = new Dictionary<string, double> { { "байт", 1.0 }, { "b", 1.0 }, { "кб", 1024.0 }, { "kb", 1024.0 }, { "мб", 1024.0 * 1024.0 }, { "mb", 1024.0 * 1024.0 }, { "гб", 1024.0 * 1024.0 * 1024.0 }, { "gb", 1024.0 * 1024.0 * 1024.0 }, { "тб", 1024.0 * 1024.0 * 1024.0 * 1024.0 }, { "tb", 1024.0 * 1024.0 * 1024.0 * 1024.0 } };
            Dictionary<string, double> time = new Dictionary<string, double> { { "сек", 1.0 }, { "с", 1.0 }, { "sec", 1.0 }, { "мин", 60.0 }, { "минут", 60.0 }, { "минутах", 60.0 }, { "min", 60.0 }, { "ч", 3600.0 }, { "час", 3600.0 }, { "часа", 3600.0 }, { "часов", 3600.0 }, { "h", 3600.0 }, { "дн", 86400.0 }, { "дней", 86400.0 }, { "сут", 86400.0 }, { "d", 86400.0 } };
            Dictionary<string, double> spd = new Dictionary<string, double> { { "м/с", 1.0 }, { "км/ч", 1.0 / 3.6 }, { "миль/ч", 0.44704 }, { "mph", 0.44704 } };

            Dictionary<string, double>[] groups = new Dictionary<string, double>[] { len, mass, data, time, spd };
            for (int i = 0; i < groups.Length; i++)
            {
                double kA, kB;
                if (groups[i].TryGetValue(u1, out kA) && groups[i].TryGetValue(u2, out kB))
                    return v * kA / kB;
            }
            return null;
        }

        private static bool TryEvaluateMath(string expr, out double result)
        {
            result = 0;
            if (string.IsNullOrEmpty(expr) || !MathOnlyRe.IsMatch(expr)) return false;
            if (expr.IndexOfAny(new char[] { '+', '-', '*', '/' }) < 0) return false;
            string s = expr.Replace(" ", "").Replace(',', '.');
            int pos = 0;
            try
            {
                double val = ParseAddSub(s, ref pos);
                if (pos != s.Length || double.IsNaN(val) || double.IsInfinity(val)) return false;
                result = val;
                return true;
            }
            catch { return false; }
        }

        private static double ParseAddSub(string s, ref int pos)
        {
            double left = ParseMulDiv(s, ref pos);
            while (pos < s.Length && (s[pos] == '+' || s[pos] == '-'))
            {
                char op = s[pos++];
                double right = ParseMulDiv(s, ref pos);
                left = (op == '+') ? (left + right) : (left - right);
            }
            return left;
        }

        private static double ParseMulDiv(string s, ref int pos)
        {
            double left = ParseAtom(s, ref pos);
            while (pos < s.Length && (s[pos] == '*' || s[pos] == '/'))
            {
                char op = s[pos++];
                double right = ParseAtom(s, ref pos);
                if (op == '/')
                {
                    if (right == 0) throw new DivideByZeroException();
                    left /= right;
                }
                else left *= right;
            }
            return left;
        }

        private static double ParseAtom(string s, ref int pos)
        {
            if (pos >= s.Length) throw new FormatException();
            if (s[pos] == '-') { pos++; return -ParseAtom(s, ref pos); }
            if (s[pos] == '+') { pos++; return ParseAtom(s, ref pos); }
            if (s[pos] == '(')
            {
                pos++;
                double inner = ParseAddSub(s, ref pos);
                if (pos >= s.Length || s[pos] != ')') throw new FormatException();
                pos++;
                return inner;
            }
            int start = pos;
            while (pos < s.Length && (char.IsDigit(s[pos]) || s[pos] == '.')) pos++;
            if (start == pos) throw new FormatException();
            return double.Parse(s.Substring(start, pos - start), System.Globalization.CultureInfo.InvariantCulture);
        }

        public static string RenderAiOverviewInnerHtml(AiOverviewResponse ai)
        {
            if (ai == null || (string.IsNullOrEmpty(ai.Lead) && string.IsNullOrEmpty(ai.Summary)
                && (ai.Bullets == null || ai.Bullets.Count == 0)
                && (ai.Details == null || ai.Details.Count == 0)))
                return "";
            StringBuilder sb = new StringBuilder();
            if (!string.IsNullOrEmpty(ai.Lead))
                sb.Append("<p class=\"ai-lead\">").Append(Esc(ai.Lead)).Append("</p>");
            if (!string.IsNullOrEmpty(ai.Summary))
                sb.Append("<p class=\"ai-sum\">").Append(Esc(ai.Summary)).Append("</p>");
            if (ai.Bullets != null && ai.Bullets.Count > 0)
            {
                string iso, eng, nat;
                GetSystemLanguageInfo(out iso, out eng, out nat);
                string defSec = iso == "ru" ? "Ключевые факты" : "Key facts";
                string secTitle = string.IsNullOrEmpty(ai.BulletsTitle) ? defSec : ai.BulletsTitle;
                sb.Append("<div class=\"ai-sec\">").Append(Esc(secTitle)).Append("</div><ul class=\"ai-list\">");
                for (int i = 0; i < ai.Bullets.Count; i++)
                    sb.Append("<li>").Append(Esc(ai.Bullets[i])).Append("</li>");
                sb.Append("</ul>");
            }
            if (ai.Details != null && ai.Details.Count > 0)
            {
                string iso2, eng2, nat2;
                GetSystemLanguageInfo(out iso2, out eng2, out nat2);
                string detTitle = iso2 == "ru" ? "Из источников" : "From sources";
                sb.Append("<div class=\"ai-sec\">").Append(Esc(detTitle)).Append("</div><ul class=\"ai-list ai-list-sub\">");
                for (int i = 0; i < ai.Details.Count; i++)
                    sb.Append("<li>").Append(Esc(ai.Details[i])).Append("</li>");
                sb.Append("</ul>");
            }
            if (ai.Sources != null && ai.Sources.Count > 0)
            {
                sb.Append("<div class=\"ai-srcs\">");
                for (int i = 0; i < ai.Sources.Count; i++)
                {
                    AiOverviewSource src = ai.Sources[i];
                    sb.Append("<a class=\"ai-src\" href=\"").Append(Esc(src.Url)).Append("\" title=\"").Append(Esc(src.Title)).Append("\">").Append(Esc(src.Domain)).Append("</a>");
                }
                sb.Append("</div>");
            }
            return sb.ToString();
        }

        static SearchEngine()
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            ServicePointManager.DefaultConnectionLimit = 64;
            ServicePointManager.Expect100Continue = false;
            ServicePointManager.UseNagleAlgorithm = false;
            ServicePointManager.MaxServicePointIdleTime = 300000;
        }

        public static void WarmUp()
        {
            Task.Factory.StartNew(delegate
            {
                try
                {
                    // Прогреваем TLS-соединения с DuckDuckGo Lite и Yandex Images до первого поиска
                    Task.Factory.StartNew(delegate
                    {
                        try
                        {
                            HttpWebRequest req = (HttpWebRequest)WebRequest.Create("https://lite.duckduckgo.com/lite/");
                            req.Method = "HEAD";
                            req.Proxy = null;
                            req.KeepAlive = true;
                            req.ServicePoint.Expect100Continue = false;
                            req.ServicePoint.UseNagleAlgorithm = false;
                            req.UserAgent = UserAgent;
                            req.Timeout = 3000;
                            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse()) { }
                        }
                        catch { }
                    });
                    Task.Factory.StartNew(delegate
                    {
                        try
                        {
                            HttpWebRequest req = (HttpWebRequest)WebRequest.Create("https://yandex.ru/images/");
                            req.Method = "HEAD";
                            req.Proxy = null;
                            req.KeepAlive = true;
                            req.ServicePoint.Expect100Continue = false;
                            req.ServicePoint.UseNagleAlgorithm = false;
                            req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0.0.0 Safari/537.36";
                            req.Timeout = 3000;
                            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse()) { }
                        }
                        catch { }
                    });
                    Task.Factory.StartNew(delegate
                    {
                        try
                        {
                            HttpWebRequest req = (HttpWebRequest)WebRequest.Create("https://rutube.ru/");
                            req.Method = "HEAD";
                            req.Proxy = null;
                            req.KeepAlive = true;
                            req.ServicePoint.Expect100Continue = false;
                            req.ServicePoint.UseNagleAlgorithm = false;
                            req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0.0.0 Safari/537.36";
                            req.Timeout = 3000;
                            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse()) { }
                        }
                        catch { }
                    });
                    Task.Factory.StartNew(delegate
                    {
                        try
                        {
                            HttpWebRequest req = (HttpWebRequest)WebRequest.Create("https://avatars.mds.yandex.net/");
                            req.Method = "HEAD";
                            req.Proxy = null;
                            req.KeepAlive = true;
                            req.Timeout = 2500;
                            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse()) { }
                        }
                        catch { }
                    });
                    Task.Factory.StartNew(delegate
                    {
                        try
                        {
                            HttpWebRequest req = (HttpWebRequest)WebRequest.Create("https://pic.rtbcdn.ru/");
                            req.Method = "HEAD";
                            req.Proxy = null;
                            req.KeepAlive = true;
                            req.Timeout = 2500;
                            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse()) { }
                        }
                        catch { }
                    });
                }
                catch { }
            });
        }

        public static SearchResponse Search(string query)
        {
            return Search(query, 1);
        }

        public static SearchResponse Search(string query, int page)
        {
            string q = (query ?? "").Trim();
            if (page < 1) page = 1;
            if (q.Length == 0)
            {
                return new SearchResponse { Query = "", Page = page, Results = new List<SearchResult>() };
            }

            string cacheKey = q.ToLowerInvariant() + "#p" + page;
            SearchResponse cached = GetCached(cacheKey);
            if (cached != null)
            {
                cached.Page = page;
                return cached;
            }

            Stopwatch sw = Stopwatch.StartNew();
            string webError = "";
            List<SearchResult> results = null;
            bool hasNext = false;
            WikiCard wiki = null;

            Task webTask = Task.Factory.StartNew(delegate
            {
                results = FetchWebResults(q, page, out hasNext, out webError);
            });
            // Берём карточку Википедии из кэша ИИ-обзора (чтобы не бить API Википедии дважды за один поиск)
            AiOverviewResponse cachedAi = (page == 1) ? TryGetCachedAiOverview(q) : null;
            if (cachedAi != null && cachedAi.Wiki != null)
                wiki = cachedAi.Wiki;

            Task.WaitAny(new Task[] { webTask }, 4500);

            if (results != null && results.Count > 0)
            {
                for (int i = 0; i < results.Count; i++)
                {
                    results[i].FaviconDataUri = FaviconResolver.TryGetCachedDataUri(results[i].Url);
                }

                List<SearchResult> bgCopy = new List<SearchResult>(results);
                Task.Factory.StartNew(delegate
                {
                    for (int i = 0; i < bgCopy.Count; i++)
                    {
                        if (string.IsNullOrEmpty(bgCopy[i].FaviconDataUri))
                        {
                            try { FaviconResolver.ResolveBytes(bgCopy[i].Url); } catch { }
                        }
                    }
                });
            }
            sw.Stop();

            if (results == null)
            {
                results = new List<SearchResult>();
                if (string.IsNullOrEmpty(webError))
                    webError = "Время ожидания поиска истекло.";
            }

            SearchResponse resp = new SearchResponse
            {
                Query = q,
                Page = page,
                HasNext = hasNext,
                Results = results,
                Wiki = wiki,
                ElapsedMs = (int)sw.ElapsedMilliseconds,
                Error = webError,
                Cached = false
            };

            if (results.Count > 0 || string.IsNullOrEmpty(webError))
            {
                PutCached(cacheKey, resp);
            }
            return resp;
        }

        public static SearchResponse TryGetCachedWebResponse(string query, int page)
        {
            string q = (query ?? "").Trim();
            if (page < 1) page = 1;
            if (q.Length == 0) return null;
            string cacheKey = q.ToLowerInvariant() + "#p" + page;
            SearchResponse cached = GetCached(cacheKey);
            if (cached != null) cached.Page = page;
            return cached;
        }

        private static SearchResponse GetCached(string key)
        {
            lock (CacheLock)
            {
                CacheEntry entry;
                if (!Cache.TryGetValue(key, out entry))
                    return null;
                if (DateTime.UtcNow - entry.Created > CacheTtl)
                {
                    Cache.Remove(key);
                    CacheOrder.Remove(key);
                    return null;
                }
                CacheOrder.Remove(key);
                CacheOrder.AddLast(key);
                return new SearchResponse
                {
                    Query = entry.Response.Query,
                    Page = entry.Response.Page,
                    HasNext = entry.Response.HasNext,
                    Results = entry.Response.Results,
                    Wiki = entry.Response.Wiki,
                    ElapsedMs = 0,
                    Error = entry.Response.Error,
                    Cached = true
                };
            }
        }

        private static void PutCached(string key, SearchResponse resp)
        {
            lock (CacheLock)
            {
                if (Cache.ContainsKey(key))
                {
                    CacheOrder.Remove(key);
                }
                Cache[key] = new CacheEntry { Created = DateTime.UtcNow, Response = resp };
                CacheOrder.AddLast(key);
                while (CacheOrder.Count > MaxCacheItems)
                {
                    string oldest = CacheOrder.First.Value;
                    CacheOrder.RemoveFirst();
                    Cache.Remove(oldest);
                }
            }
        }

        public static VideoSearchResponse TryGetCachedVideoResponse(string query)
        {
            string q = (query ?? "").Trim();
            if (q.Length == 0) return null;
            lock (VidCacheLock)
            {
                VidCacheEntry ce;
                if (VidCache.TryGetValue(q, out ce) && (DateTime.UtcNow - ce.Created) <= CacheTtl)
                    return ce.Response;
            }
            return null;
        }

        public static VideoSearchResponse SearchVideos(string query)
        {
            string q = (query ?? "").Trim();
            if (q.Length == 0)
                return new VideoSearchResponse { Query = "", Results = new List<VideoResult>() };

            lock (VidCacheLock)
            {
                VidCacheEntry ce;
                if (VidCache.TryGetValue(q, out ce) && (DateTime.UtcNow - ce.Created) <= CacheTtl)
                {
                    return new VideoSearchResponse
                    {
                        Query = ce.Response.Query,
                        Results = ce.Response.Results,
                        ElapsedMs = 0,
                        Error = ce.Response.Error,
                        Cached = true
                    };
                }
            }

            Stopwatch sw = Stopwatch.StartNew();
            List<VideoResult> items = new List<VideoResult>();
            string error = "";
            try
            {
                string apiUrl = "https://rutube.ru/api/search/video/?query=" + Uri.EscapeDataString(q) + "&page=1&format=json";
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(apiUrl);
                req.Method = "GET";
                req.Proxy = null;
                req.KeepAlive = true;
                req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
                req.ServicePoint.UseNagleAlgorithm = false;
                req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0.0.0 Safari/537.36";
                req.Headers.Add("Accept-Language", "ru-RU,ru;q=0.9,en;q=0.8");
                req.Timeout = 3800;
                req.ReadWriteTimeout = 3800;

                string json;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    json = sr.ReadToEnd();

                JavaScriptSerializer js = new JavaScriptSerializer();
                js.MaxJsonLength = 20 * 1024 * 1024;
                Dictionary<string, object> root = js.DeserializeObject(json) as Dictionary<string, object>;
                if (root != null)
                {
                    object resObj;
                    if (root.TryGetValue("results", out resObj))
                    {
                        object[] arr = resObj as object[];
                        if (arr != null)
                        {
                            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                            for (int i = 0; i < arr.Length; i++)
                            {
                                Dictionary<string, object> r = arr[i] as Dictionary<string, object>;
                                if (r == null) continue;
                                object oDel, oHid, oUrl, oThumb, oTitle, oDur, oHits, oAu, oAd;
                                if (r.TryGetValue("is_deleted", out oDel) && oDel is bool && (bool)oDel) continue;
                                if (r.TryGetValue("is_hidden", out oHid) && oHid is bool && (bool)oHid) continue;

                                string url = r.TryGetValue("video_url", out oUrl) ? (Convert.ToString(oUrl) ?? "") : "";
                                if (string.IsNullOrEmpty(url) || !seen.Add(url)) continue;
                                string thumb = r.TryGetValue("thumbnail_url", out oThumb) ? (Convert.ToString(oThumb) ?? "") : "";
                                if (!string.IsNullOrEmpty(thumb) && thumb.IndexOf("pic.rtbcdn.ru", StringComparison.OrdinalIgnoreCase) >= 0 && thumb.IndexOf('?') < 0)
                                    thumb += "?width=360";
                                string title = r.TryGetValue("title", out oTitle) ? (Convert.ToString(oTitle) ?? "").Trim() : "";
                                int dur = 0;
                                if (r.TryGetValue("duration", out oDur) && oDur != null)
                                    try { dur = Convert.ToInt32(oDur); } catch { }
                                long views = 0;
                                if (r.TryGetValue("hits", out oHits) && oHits != null)
                                    try { views = Convert.ToInt64(oHits); } catch { }
                                string author = "";
                                if (r.TryGetValue("author", out oAu))
                                {
                                    Dictionary<string, object> au = oAu as Dictionary<string, object>;
                                    if (au != null)
                                    {
                                        object oName;
                                        if (au.TryGetValue("name", out oName))
                                            author = Convert.ToString(oName) ?? "";
                                    }
                                }
                                bool isSens = (r.TryGetValue("is_adult", out oAd) && oAd is bool && (bool)oAd)
                                    || AdultMarkerRe.IsMatch(title);

                                items.Add(new VideoResult
                                {
                                    Title = title,
                                    Url = url,
                                    ThumbUrl = thumb,
                                    Author = author,
                                    DurationSec = dur,
                                    Views = views,
                                    Domain = "rutube.ru",
                                    IsSensitive = isSens
                                });
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                error = ex.Message;
            }
            sw.Stop();

            VideoSearchResponse outResp = new VideoSearchResponse
            {
                Query = q,
                Results = items,
                ElapsedMs = (int)sw.ElapsedMilliseconds,
                Error = error,
                Cached = false
            };

            if (items.Count > 0)
            {
                lock (VidCacheLock)
                {
                    if (VidCache.Count > 32) VidCache.Clear();
                    VidCache[q] = new VidCacheEntry { Created = DateTime.UtcNow, Response = outResp };
                }
            }
            return outResp;
        }

        public static string FormatDuration(int sec)
        {
            if (sec <= 0) return "";
            int h = sec / 3600;
            int m = (sec % 3600) / 60;
            int s = sec % 60;
            if (h > 0) return h + ":" + m.ToString("00") + ":" + s.ToString("00");
            return m + ":" + s.ToString("00");
        }

        public static string FormatViews(long views)
        {
            if (views <= 0) return "";
            if (views >= 1000000) return (views / 1000000.0).ToString("0.#") + " млн просм.";
            if (views >= 1000) return (views / 1000.0).ToString("0.#") + " тыс. просм.";
            return views + " просм.";
        }

        public static ImageSearchResponse TryGetCachedImageResponse(string query, bool safeSearch)
        {
            string q = (query ?? "").Trim();
            if (q.Length == 0) return null;
            string cacheKey = (safeSearch ? "safe:" : "all:") + q;
            lock (ImgCacheLock)
            {
                ImgCacheEntry ce;
                if (ImgCache.TryGetValue(cacheKey, out ce) && (DateTime.UtcNow - ce.Created) <= CacheTtl)
                    return ce.Response;
            }
            return null;
        }

        public static List<ImageResult> TryGetCachedImages(string query, bool safeSearch)
        {
            ImageSearchResponse r = TryGetCachedImageResponse(query, safeSearch);
            return r != null ? r.Results : null;
        }

        public static ImageSearchResponse SearchImages(string query)
        {
            return SearchImages(query, true);
        }

        public static ImageSearchResponse SearchImages(string query, bool safeSearch)
        {
            string q = (query ?? "").Trim();
            if (q.Length == 0)
                return new ImageSearchResponse { Query = "", Results = new List<ImageResult>() };

            string cacheKey = (safeSearch ? "safe:" : "all:") + q;
            lock (ImgCacheLock)
            {
                ImgCacheEntry ce;
                if (ImgCache.TryGetValue(cacheKey, out ce) && (DateTime.UtcNow - ce.Created) <= CacheTtl)
                {
                    return new ImageSearchResponse
                    {
                        Query = ce.Response.Query,
                        Results = ce.Response.Results,
                        Vqd = ce.Response.Vqd,
                        NextPath = ce.Response.NextPath,
                        ElapsedMs = 0,
                        Error = ce.Response.Error,
                        Cached = true
                    };
                }
            }

            Stopwatch sw = Stopwatch.StartNew();
            List<ImageResult> items = new List<ImageResult>();
            string error = "";
            string vqd = "";
            string nextPath = "";
            bool isRu = CyrillicRe.IsMatch(q);

            // Загружаем выдачу без фильтра (fyandex=0); разметку 18+ делаем локально без лишнего второго запроса
            bool gotCaptchaAll = false;
            string errAll = "";
            List<ImageResult> allItems = FetchYandexImages(q, 0, false, out gotCaptchaAll, out errAll);

            if (allItems != null && allItems.Count > 0)
            {
                MarkSensitiveByDiff(q, allItems, null);
                items = allItems;
                vqd = "ya";
                nextPath = "ya:1";
                error = "";
            }
            else
            {
                error = errAll;
            }

            // 2) Резервный источник: DuckDuckGo i.js (p=-1 все, p=1 безопасные)
            if (items.Count == 0)
            {
                try
                {
                    string tokUrl = "https://duckduckgo.com/?q=" + Uri.EscapeDataString(q);
                    HttpWebRequest req1 = (HttpWebRequest)WebRequest.Create(tokUrl);
                    req1.Method = "GET";
                    req1.Proxy = null;
                    req1.KeepAlive = true;
                    req1.UserAgent = UserAgent;
                    req1.Timeout = 5000;
                    req1.ReadWriteTimeout = 5000;
                    string tokHtml;
                    using (HttpWebResponse r1 = (HttpWebResponse)req1.GetResponse())
                    using (StreamReader sr1 = new StreamReader(r1.GetResponseStream(), Encoding.UTF8))
                        tokHtml = sr1.ReadToEnd();

                    Match m = VqdRe.Match(tokHtml);
                    if (m.Success)
                    {
                        vqd = m.Groups[1].Value;
                        string pVal = safeSearch ? "1" : "-1";
                        string api = "https://duckduckgo.com/i.js?q=" + Uri.EscapeDataString(q)
                            + "&vqd=" + Uri.EscapeDataString(vqd)
                            + "&o=json&p=" + pVal
                            + (isRu ? "&l=ru-ru" : "&l=us-en");
                        items = FetchImagePage(api, out nextPath);
                        if (items.Count > 0)
                            error = "";
                    }
                }
                catch (Exception ex)
                {
                    if (string.IsNullOrEmpty(error))
                        error = ex.Message;
                }
            }

            sw.Stop();
            ImageSearchResponse resp = new ImageSearchResponse
            {
                Query = q,
                Results = items,
                Vqd = vqd,
                NextPath = nextPath,
                ElapsedMs = (int)sw.ElapsedMilliseconds,
                Error = error,
                Cached = false
            };

            if (items.Count > 0)
            {
                lock (ImgCacheLock)
                {
                    if (ImgCache.Count > 32) ImgCache.Clear();
                    ImgCache[cacheKey] = new ImgCacheEntry { Created = DateTime.UtcNow, Response = resp };
                }
            }
            return resp;
        }

        private static readonly Regex YandexStateRe = new Regex(
            "data-state=\"([^\"]+)\"",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static void MarkSensitiveByDiff(string query, List<ImageResult> allItems, List<ImageResult> safeItems)
        {
            if (allItems == null || allItems.Count == 0)
                return;

            bool queryIsAdult = AdultMarkerRe.IsMatch(query ?? "");
            int adultHits = 0;
            for (int i = 0; i < allItems.Count; i++)
            {
                ImageResult r = allItems[i];
                string meta = (r.Title ?? "") + " " + (r.Domain ?? "") + " " + (r.PageUrl ?? "");
                if (AdultMarkerRe.IsMatch(meta))
                {
                    r.IsSensitive = true;
                    adultHits++;
                }
            }

            // Если запрос 18+ ИЛИ хотя бы ~20% карточек на странице содержат 18+ маркеры —
            // блюрим всю выдачу этой страницы в режиме "Скрыть", чтобы не проскочило ни одно фото!
            if (queryIsAdult || adultHits >= Math.Max(3, allItems.Count / 5))
            {
                for (int i = 0; i < allItems.Count; i++)
                    allItems[i].IsSensitive = true;
            }
        }

        public static ImageSearchResponse SearchMoreImages(string query, string vqd, string nextPath)
        {
            List<ImageResult> items = new List<ImageResult>();
            string nextOut = "";
            string error = "";
            if (string.IsNullOrEmpty(nextPath))
                return new ImageSearchResponse { Query = query, Results = items, NextPath = "" };

            // Пагинация основного источника (ya:<page>) с параллельной разметкой 18+
            if (nextPath.StartsWith("ya1:", StringComparison.OrdinalIgnoreCase) ||
                nextPath.StartsWith("ya0:", StringComparison.OrdinalIgnoreCase) ||
                nextPath.StartsWith("ya:", StringComparison.OrdinalIgnoreCase))
            {
                int colon = nextPath.IndexOf(':');
                int page = 1;
                int.TryParse(nextPath.Substring(colon + 1), out page);
                if (page < 1) page = 1;

                bool cAll = false;
                string eAll = "";
                List<ImageResult> allItems = FetchYandexImages(query, page, false, out cAll, out eAll);

                if (allItems != null && allItems.Count > 0)
                {
                    MarkSensitiveByDiff(query, allItems, null);
                    items = allItems;
                }
                error = eAll;

                if (items.Count > 0 && !cAll && page < 15)
                    nextOut = "ya:" + (page + 1);
                return new ImageSearchResponse
                {
                    Query = query,
                    Results = items,
                    Vqd = "ya",
                    NextPath = nextOut,
                    Error = error
                };
            }

            if (string.IsNullOrEmpty(vqd))
                return new ImageSearchResponse { Query = query, Results = items, NextPath = "" };

            string cleanNext = nextPath.TrimStart('/');
            if (!cleanNext.StartsWith("i.js?", StringComparison.OrdinalIgnoreCase))
                return new ImageSearchResponse { Query = query, Results = items, NextPath = "" };

            try
            {
                string api = "https://duckduckgo.com/" + cleanNext;
                if (api.IndexOf("vqd=", StringComparison.OrdinalIgnoreCase) < 0)
                    api += "&vqd=" + Uri.EscapeDataString(vqd);
                try
                {
                    items = FetchImagePage(api, out nextOut);
                }
                catch (WebException)
                {
                    System.Threading.Thread.Sleep(700);
                    items = FetchImagePage(api, out nextOut);
                }
            }
            catch (Exception ex)
            {
                error = ex.Message;
                nextOut = "";
            }

            return new ImageSearchResponse
            {
                Query = query,
                Results = items,
                Vqd = vqd,
                NextPath = nextOut,
                Error = error
            };
        }

        private static List<ImageResult> FetchYandexImages(string query, int page, bool safeSearch, out bool gotCaptcha, out string error)
        {
            gotCaptcha = false;
            error = "";
            List<ImageResult> items = new List<ImageResult>();
            try
            {
                string fy = safeSearch ? "1" : "0";
                string url = "https://yandex.ru/images/search?text=" + Uri.EscapeDataString(query) + "&p=" + page + "&fyandex=" + fy;
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "GET";
                req.Proxy = null;
                req.KeepAlive = true;
                req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
                req.ServicePoint.UseNagleAlgorithm = false;
                req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0.0.0 Safari/537.36";
                req.Headers.Add("Accept-Language", "ru-RU,ru;q=0.9,en;q=0.8");
                req.Timeout = 4500;
                req.ReadWriteTimeout = 4500;

                string body;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                {
                    string finalUrl = resp.ResponseUri != null ? resp.ResponseUri.AbsoluteUri : "";
                    if (finalUrl.IndexOf("showcaptcha", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        gotCaptcha = true;
                        error = "Сервер запросил проверку.";
                        return items;
                    }
                    using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                        body = sr.ReadToEnd();
                }

                if (body.Length < 40000 && body.IndexOf("showcaptcha", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    gotCaptcha = true;
                    error = "Сервер запросил проверку.";
                    return items;
                }

                JavaScriptSerializer js = new JavaScriptSerializer();
                js.MaxJsonLength = 20 * 1024 * 1024;
                HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                MatchCollection matches = YandexStateRe.Matches(body);
                for (int i = 0; i < matches.Count; i++)
                {
                    string raw = WebUtility.HtmlDecode(matches[i].Groups[1].Value);
                    if (raw.IndexOf("\"origUrl\"", StringComparison.Ordinal) < 0)
                        continue;

                    Dictionary<string, object> root = js.DeserializeObject(raw) as Dictionary<string, object>;
                    if (root == null) continue;
                    object initObj, listObj, itemsObj, entObj;
                    if (!root.TryGetValue("initialState", out initObj)) continue;
                    Dictionary<string, object> init = initObj as Dictionary<string, object>;
                    if (init == null || !init.TryGetValue("serpList", out listObj)) continue;
                    Dictionary<string, object> serp = listObj as Dictionary<string, object>;
                    if (serp == null || !serp.TryGetValue("items", out itemsObj)) continue;
                    Dictionary<string, object> itDict = itemsObj as Dictionary<string, object>;
                    if (itDict == null || !itDict.TryGetValue("entities", out entObj)) continue;
                    Dictionary<string, object> entities = entObj as Dictionary<string, object>;
                    if (entities == null) continue;

                    foreach (KeyValuePair<string, object> kv in entities)
                    {
                        Dictionary<string, object> v = kv.Value as Dictionary<string, object>;
                        if (v == null) continue;
                        object oOrig, oThumb, oAlt, oSnip, oW, oH;
                        string orig = v.TryGetValue("origUrl", out oOrig) ? Convert.ToString(oOrig) : "";
                        string thumb = v.TryGetValue("image", out oThumb) ? Convert.ToString(oThumb) : "";
                        if (thumb.StartsWith("//")) thumb = "https:" + thumb;
                        if (orig.StartsWith("//")) orig = "https:" + orig;
                        if (string.IsNullOrEmpty(orig) && string.IsNullOrEmpty(thumb)) continue;
                        if (string.IsNullOrEmpty(orig)) orig = thumb;
                        if (string.IsNullOrEmpty(thumb)) thumb = orig;
                        if (!seen.Add(orig)) continue;

                        string pageUrl = orig;
                        string title = v.TryGetValue("alt", out oAlt) ? Convert.ToString(oAlt) : "";
                        if (v.TryGetValue("snippet", out oSnip))
                        {
                            Dictionary<string, object> sn = oSnip as Dictionary<string, object>;
                            if (sn != null)
                            {
                                object sUrl, sTitle;
                                if (sn.TryGetValue("url", out sUrl) && !string.IsNullOrEmpty(Convert.ToString(sUrl)))
                                    pageUrl = Convert.ToString(sUrl);
                                if (sn.TryGetValue("title", out sTitle) && !string.IsNullOrEmpty(Convert.ToString(sTitle)))
                                    title = Convert.ToString(sTitle);
                            }
                        }
                        int w = (v.TryGetValue("origWidth", out oW) && oW != null) ? Convert.ToInt32(oW) : 0;
                        int h = (v.TryGetValue("origHeight", out oH) && oH != null) ? Convert.ToInt32(oH) : 0;
                        string dom = FaviconResolver.GetDomain(pageUrl);
                        if (string.IsNullOrEmpty(dom))
                            dom = FaviconResolver.GetDomain(orig);

                        items.Add(new ImageResult
                        {
                            Title = title ?? "",
                            ImageUrl = orig,
                            ThumbUrl = thumb,
                            PageUrl = pageUrl,
                            Domain = dom,
                            Width = w,
                            Height = h
                        });
                    }
                    if (items.Count > 0)
                        break;
                }
            }
            catch (Exception ex)
            {
                error = ex.Message;
            }
            return items;
        }

        private static List<ImageResult> FetchImagePage(string apiUrl, out string nextPath)
        {
            nextPath = "";
            List<ImageResult> items = new List<ImageResult>();
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(apiUrl);
            req.Method = "GET";
            req.Proxy = null;
            req.KeepAlive = true;
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            req.ServicePoint.UseNagleAlgorithm = false;
            req.UserAgent = UserAgent;
            req.Referer = "https://duckduckgo.com/";
            req.Timeout = 6000;
            req.ReadWriteTimeout = 6000;

            string json;
            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                json = sr.ReadToEnd();

            JavaScriptSerializer js = new JavaScriptSerializer();
            js.MaxJsonLength = 12 * 1024 * 1024;
            Dictionary<string, object> dict = js.DeserializeObject(json) as Dictionary<string, object>;
            if (dict == null)
                return items;

            object nextObj;
            if (dict.TryGetValue("next", out nextObj) && nextObj != null)
                nextPath = Convert.ToString(nextObj) ?? "";

            object resObj;
            if (dict.TryGetValue("results", out resObj))
            {
                object[] arr = resObj as object[];
                if (arr != null)
                {
                    HashSet<string> seenImg = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < arr.Length; i++)
                    {
                        Dictionary<string, object> row = arr[i] as Dictionary<string, object>;
                        if (row == null) continue;
                        object oImg, oThumb, oPage, oTitle, oW, oH;
                        string imgUrl = row.TryGetValue("image", out oImg) ? Convert.ToString(oImg) : "";
                        string thumbUrl = row.TryGetValue("thumbnail", out oThumb) ? Convert.ToString(oThumb) : imgUrl;
                        string pageUrl = row.TryGetValue("url", out oPage) ? Convert.ToString(oPage) : imgUrl;
                        string title = row.TryGetValue("title", out oTitle) ? Convert.ToString(oTitle) : "";
                        int w = row.TryGetValue("width", out oW) ? Convert.ToInt32(oW) : 0;
                        int h = row.TryGetValue("height", out oH) ? Convert.ToInt32(oH) : 0;
                        if (string.IsNullOrEmpty(imgUrl) && string.IsNullOrEmpty(thumbUrl))
                            continue;
                        if (string.IsNullOrEmpty(thumbUrl)) thumbUrl = imgUrl;
                        if (string.IsNullOrEmpty(imgUrl)) imgUrl = thumbUrl;
                        if (!seenImg.Add(imgUrl))
                            continue;
                        string dom = FaviconResolver.GetDomain(pageUrl);
                        if (string.IsNullOrEmpty(dom))
                            dom = FaviconResolver.GetDomain(imgUrl);
                        items.Add(new ImageResult
                        {
                            Title = title,
                            ImageUrl = imgUrl,
                            ThumbUrl = thumbUrl,
                            PageUrl = pageUrl,
                            Domain = dom,
                            Width = w,
                            Height = h
                        });
                    }
                }
            }
            return items;
        }

        public static string BuildImageCardsJson(List<ImageResult> items)
        {
            List<Dictionary<string, object>> list = new List<Dictionary<string, object>>(items.Count);
            for (int i = 0; i < items.Count; i++)
            {
                ImageResult r = items[i];
                Dictionary<string, object> d = new Dictionary<string, object>();
                d["title"] = r.Title ?? "";
                d["img"] = r.ImageUrl ?? "";
                d["thumb"] = r.ThumbUrl ?? "";
                d["page"] = r.PageUrl ?? "";
                d["dom"] = r.Domain ?? "";
                d["dim"] = (r.Width > 0 && r.Height > 0) ? (r.Width + "×" + r.Height) : "";
                d["nsfw"] = r.IsSensitive;
                list.Add(d);
            }
            JavaScriptSerializer js = new JavaScriptSerializer();
            js.MaxJsonLength = 12 * 1024 * 1024;
            return js.Serialize(list);
        }

        private static string FetchDdgLiteOnce(string query, int page, bool isRu, string postData)
        {
            HttpWebRequest req;
            if (page == 1)
            {
                string getUrl = "https://lite.duckduckgo.com/lite/?q=" + Uri.EscapeDataString(query) + (isRu ? "&kl=ru-ru" : "");
                req = (HttpWebRequest)WebRequest.Create(getUrl);
                req.Method = "GET";
            }
            else
            {
                req = (HttpWebRequest)WebRequest.Create("https://lite.duckduckgo.com/lite/");
                req.Method = "POST";
                req.ContentType = "application/x-www-form-urlencoded";
                req.Referer = "https://lite.duckduckgo.com/";
            }
            req.Proxy = null;
            req.KeepAlive = true;
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            req.ServicePoint.Expect100Continue = false;
            req.ServicePoint.UseNagleAlgorithm = false;
            req.UserAgent = UserAgent;
            req.Headers.Add("Accept-Language", isRu ? "ru-RU,ru;q=0.9,en;q=0.8" : "en-US,en;q=0.9,ru;q=0.7");
            req.Timeout = 3500;
            req.ReadWriteTimeout = 3500;

            if (page != 1)
            {
                byte[] payload = Encoding.UTF8.GetBytes(postData);
                req.ContentLength = payload.Length;
                using (Stream reqStream = req.GetRequestStream())
                    reqStream.Write(payload, 0, payload.Length);
            }

            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                return sr.ReadToEnd();
        }

        private static string FetchDdgLiteBody(string query, int page, bool isRu, string postData)
        {
            // Быстрый GET на 1-й странице + hedged-повтор, если первый запрос завис дольше 900 мс
            Task<string> t1 = Task.Factory.StartNew<string>(delegate { return FetchDdgLiteOnce(query, page, isRu, postData); });
            if (t1.Wait(900))
                return t1.Result;

            Task<string> t2 = Task.Factory.StartNew<string>(delegate { return FetchDdgLiteOnce(query, page, isRu, postData); });
            int idx = Task.WaitAny(new Task[] { t1, t2 }, 3500);
            if (idx == 0 && !t1.IsFaulted && !t1.IsCanceled)
                return t1.Result;
            if (idx == 1 && !t2.IsFaulted && !t2.IsCanceled)
                return t2.Result;
            if (t1.Wait(400))
                return t1.Result;
            return t2.Result;
        }

        private static List<SearchResult> FetchWebResults(string query, int page, out bool hasNext, out string error)
        {
            hasNext = false;
            error = "";
            bool isRu = CyrillicRe.IsMatch(query);

            Dictionary<string, string> postParams = null;
            if (page > 1)
            {
                lock (NextFormLock)
                {
                    Dictionary<string, string> saved;
                    if (NextForms.TryGetValue(query.ToLowerInvariant() + "#p" + page, out saved))
                        postParams = new Dictionary<string, string>(saved);
                }
                // Если пользователь сразу перескочил на страницу > 1 без кэша — подгружаем последовательно
                if (postParams == null)
                {
                    int cur = 1;
                    bool tmpNext = false;
                    string tmpErr = "";
                    while (cur < page)
                    {
                        string nextKey = query.ToLowerInvariant() + "#p" + (cur + 1);
                        bool exists;
                        lock (NextFormLock) { exists = NextForms.ContainsKey(nextKey); }
                        if (!exists)
                        {
                            FetchWebResults(query, cur, out tmpNext, out tmpErr);
                            if (!tmpNext) break;
                        }
                        cur++;
                    }
                    lock (NextFormLock)
                    {
                        Dictionary<string, string> saved;
                        if (NextForms.TryGetValue(query.ToLowerInvariant() + "#p" + page, out saved))
                            postParams = new Dictionary<string, string>(saved);
                    }
                }
            }

            if (postParams == null)
            {
                postParams = new Dictionary<string, string>();
                postParams["q"] = query;
                if (isRu) postParams["kl"] = "ru-ru";
                if (page > 1)
                {
                    int sVal = (page - 1) * 10;
                    postParams["s"] = sVal.ToString();
                    postParams["dc"] = (sVal + 1).ToString();
                }
            }

            StringBuilder pb = new StringBuilder();
            foreach (KeyValuePair<string, string> kv in postParams)
            {
                if (pb.Length > 0) pb.Append('&');
                pb.Append(Uri.EscapeDataString(kv.Key)).Append('=').Append(Uri.EscapeDataString(kv.Value ?? ""));
            }
            string postData = pb.ToString();

            string body = "";
            try
            {
                body = FetchDdgLiteBody(query, page, isRu, postData);
            }
            catch (WebException ex)
            {
                error = "Нет соединения с поисковой сетью (" + ex.Message + ").";
                return new List<SearchResult>();
            }
            catch (Exception ex)
            {
                error = "Ошибка поиска: " + ex.Message;
                return new List<SearchResult>();
            }

            // Извлекаем форму "Next" для следующей страницы (с точным vqd!)
            MatchCollection forms = FormRe.Matches(body);
            for (int f = 0; f < forms.Count; f++)
            {
                string fm = forms[f].Groups[1].Value;
                if (fm.IndexOf("nextParams", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    fm.IndexOf("value=\"Next\"", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    Dictionary<string, string> nextDict = new Dictionary<string, string>();
                    MatchCollection hi1 = HiddenInputRe.Matches(fm);
                    for (int h = 0; h < hi1.Count; h++)
                        nextDict[hi1[h].Groups[1].Value] = WebUtility.HtmlDecode(hi1[h].Groups[2].Value);
                    MatchCollection hi2 = HiddenInputRe2.Matches(fm);
                    for (int h = 0; h < hi2.Count; h++)
                        nextDict[hi2[h].Groups[1].Value] = WebUtility.HtmlDecode(hi2[h].Groups[2].Value);
                    if (nextDict.ContainsKey("q") && nextDict.ContainsKey("vqd"))
                    {
                        hasNext = true;
                        lock (NextFormLock)
                        {
                            if (NextForms.Count > 200) NextForms.Clear();
                            NextForms[query.ToLowerInvariant() + "#p" + (page + 1)] = nextDict;
                        }
                        break;
                    }
                }
            }

            MatchCollection links = LinkRe1.Matches(body);
            if (links.Count == 0)
                links = LinkRe2.Matches(body);
            MatchCollection snips = SnipRe.Matches(body);

            List<SearchResult> results = new List<SearchResult>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            string qLow = query.ToLowerInvariant();
            string[] rawTerms = qLow.Split(new char[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            List<string> terms = new List<string>();
            for (int i = 0; i < rawTerms.Length; i++)
            {
                if (rawTerms[i].Length >= 2)
                    terms.Add(rawTerms[i]);
            }

            for (int i = 0; i < links.Count; i++)
            {
                string rawHref = links[i].Groups[1].Value;
                string rawTitle = links[i].Groups[2].Value;
                string url = CleanUrl(rawHref);
                if (url.Length == 0)
                    continue;

                string norm = url.TrimEnd('/').ToLowerInvariant();
                if (!seen.Add(norm))
                    continue;

                string title = CleanText(rawTitle);
                if (title.Length == 0)
                    continue;

                string snippet = (i < snips.Count) ? CleanText(snips[i].Groups[1].Value) : "";
                Uri uri;
                if (!Uri.TryCreate(url, UriKind.Absolute, out uri))
                    continue;

                string domain = uri.Host.ToLowerInvariant();
                if (domain.StartsWith("www."))
                    domain = domain.Substring(4);

                double score = Math.Max(0.0, 20.0 - i * 1.2);
                string tLow = title.ToLowerInvariant();
                string sLow = snippet.ToLowerInvariant();
                if (tLow.Contains(qLow)) score += 8.0;
                if (sLow.Contains(qLow)) score += 3.0;
                for (int t = 0; t < terms.Count; t++)
                {
                    if (tLow.Contains(terms[t]) || domain.Contains(terms[t]))
                        score += 2.5;
                }
                if (url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) score += 1.0;
                if (uri.AbsolutePath == "/" || uri.AbsolutePath.Length == 0) score += 1.2;

                results.Add(new SearchResult
                {
                    Title = title,
                    Url = url,
                    Domain = domain,
                    Snippet = snippet,
                    Score = score
                });
            }

            results.Sort(delegate (SearchResult a, SearchResult b)
            {
                return b.Score.CompareTo(a.Score);
            });

            // Ровно 10 сайтов на страницу
            if (results.Count > 10)
                results = results.GetRange(0, 10);
            return results;
        }

        private static WikiCard FetchWikiCard(string query)
        {
            string cleanQ = query.Trim();
            if (cleanQ.Length == 0 || cleanQ.Length > 80)
                return null;

            string[] langs = new string[] { "ru", "en" };
            JavaScriptSerializer js = new JavaScriptSerializer();

            for (int i = 0; i < langs.Length; i++)
            {
                string lang = langs[i];
                try
                {
                    string url = "https://" + lang + ".wikipedia.org/api/rest_v1/page/summary/" + Uri.EscapeDataString(cleanQ);
                    HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                    req.Method = "GET";
                    req.Proxy = null;
                    req.KeepAlive = true;
                    req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
                    req.ServicePoint.UseNagleAlgorithm = false;
                    req.UserAgent = UserAgent;
                    req.Accept = "application/json";
                    req.Timeout = 1500;
                    req.ReadWriteTimeout = 1500;

                    using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                    {
                        if (resp.StatusCode != HttpStatusCode.OK)
                            continue;
                        using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                        {
                            string json = sr.ReadToEnd();
                            Dictionary<string, object> dict = js.DeserializeObject(json) as Dictionary<string, object>;
                            if (dict == null)
                                continue;
                            object typeObj;
                            if (dict.TryGetValue("type", out typeObj) && string.Equals(Convert.ToString(typeObj), "disambiguation", StringComparison.OrdinalIgnoreCase))
                                continue;

                            object extObj;
                            string extract = dict.TryGetValue("extract", out extObj) ? (Convert.ToString(extObj) ?? "").Trim() : "";
                            if (extract.Length < 40)
                                continue;
                            if (extract.Length > 420)
                            {
                                extract = extract.Substring(0, 417);
                                int lastSpace = extract.LastIndexOf(' ');
                                if (lastSpace > 200)
                                    extract = extract.Substring(0, lastSpace);
                                extract += "…";
                            }

                            string title = cleanQ;
                            object titleObj;
                            if (dict.TryGetValue("title", out titleObj) && !string.IsNullOrEmpty(Convert.ToString(titleObj)))
                                title = Convert.ToString(titleObj);

                            string pageUrl = "";
                            object cuObj;
                            if (dict.TryGetValue("content_urls", out cuObj))
                            {
                                Dictionary<string, object> cu = cuObj as Dictionary<string, object>;
                                object desktopObj;
                                if (cu != null && cu.TryGetValue("desktop", out desktopObj))
                                {
                                    Dictionary<string, object> desktop = desktopObj as Dictionary<string, object>;
                                    object pageObj;
                                    if (desktop != null && desktop.TryGetValue("page", out pageObj))
                                        pageUrl = Convert.ToString(pageObj) ?? "";
                                }
                            }

                            string thumb = "";
                            object thObj;
                            if (dict.TryGetValue("thumbnail", out thObj))
                            {
                                Dictionary<string, object> th = thObj as Dictionary<string, object>;
                                object srcObj;
                                if (th != null && th.TryGetValue("source", out srcObj))
                                    thumb = Convert.ToString(srcObj) ?? "";
                            }

                            return new WikiCard
                            {
                                Title = title,
                                Summary = extract,
                                Url = pageUrl,
                                Thumbnail = thumb,
                                Lang = lang
                            };
                        }
                    }
                }
                catch
                {
                }
            }
            return null;
        }

        private static string CleanText(string raw)
        {
            if (string.IsNullOrEmpty(raw))
                return "";
            string noTags = TagRe.Replace(raw, "");
            string decoded = WebUtility.HtmlDecode(noTags);
            return WsRe.Replace(decoded, " ").Trim();
        }

        private static string CleanUrl(string rawUrl)
        {
            if (string.IsNullOrEmpty(rawUrl))
                return "";
            string url = WebUtility.HtmlDecode(rawUrl.Trim());
            if (url.StartsWith("//"))
                url = "https:" + url;

            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri))
                return "";

            string query = uri.Query;
            if (!string.IsNullOrEmpty(query) && query.IndexOf("uddg=", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                string[] parts = query.TrimStart('?').Split('&');
                for (int i = 0; i < parts.Length; i++)
                {
                    if (parts[i].StartsWith("uddg=", StringComparison.OrdinalIgnoreCase))
                    {
                        url = Uri.UnescapeDataString(parts[i].Substring(5));
                        if (!Uri.TryCreate(url, UriKind.Absolute, out uri))
                            return "";
                        break;
                    }
                }
            }

            if (uri.Scheme != "http" && uri.Scheme != "https")
                return "";

            StringBuilder cleanQ = new StringBuilder();
            if (!string.IsNullOrEmpty(uri.Query))
            {
                string[] pairs = uri.Query.TrimStart('?').Split('&');
                for (int i = 0; i < pairs.Length; i++)
                {
                    if (pairs[i].Length == 0) continue;
                    int eq = pairs[i].IndexOf('=');
                    string k = eq >= 0 ? pairs[i].Substring(0, eq) : pairs[i];
                    if (TrackingParams.Contains(Uri.UnescapeDataString(k)))
                        continue;
                    if (cleanQ.Length > 0) cleanQ.Append('&');
                    cleanQ.Append(pairs[i]);
                }
            }

            UriBuilder ub = new UriBuilder(uri);
            ub.Query = cleanQ.ToString();
            ub.Fragment = "";
            return ub.Uri.AbsoluteUri;
        }

        private static string Esc(string s)
        {
            return WebUtility.HtmlEncode(s ?? "");
        }

        public static string RenderHistoryHtml(AppSettings cfg, List<SuggestItem> items)
        {
            bool dark = cfg != null && cfg.IsDark;
            string bg = dark ? "#202124" : "#FFFFFF";
            string cardBg = dark ? "#292A2D" : "#FFFFFF";
            string border = dark ? "#3C4043" : "#E5E7EB";
            string fg = dark ? "#E8EAED" : "#202124";
            string muted = dark ? "#9AA0A6" : "#64748B";
            string hover = dark ? "#35363A" : "#F1F5F9";
            string accent = (cfg != null ? cfg.Accent : "#0F766E");

            List<Dictionary<string, string>> arr = new List<Dictionary<string, string>>();
            if (items != null)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    SuggestItem it = items[i];
                    if (string.IsNullOrEmpty(it.Target)) continue;
                    string dom = it.Kind == "search" ? "" : FaviconResolver.GetDomain(it.Target);
                    Dictionary<string, string> d = new Dictionary<string, string>();
                    d["kind"] = it.Kind ?? "history";
                    d["label"] = string.IsNullOrEmpty(it.Label) ? it.Target : it.Label;
                    d["sub"] = it.Kind == "search" ? "Поиск TerraLume" : (string.IsNullOrEmpty(dom) ? it.Target : dom);
                    d["target"] = it.Target;
                    d["dom"] = dom;
                    arr.Add(d);
                }
            }
            string itemsJson = new JavaScriptSerializer().Serialize(arr).Replace("</", "<\\/");

            return "<!DOCTYPE html><html lang=\"ru\"><head><meta charset=\"utf-8\"><title>История — TerraLume</title>"
                + "<style>*{box-sizing:border-box;margin:0;padding:0}"
                + "html,body{background:" + bg + ";color:" + fg + ";font-family:\"Segoe UI\",system-ui,sans-serif;font-size:14px}"
                + ".top{position:sticky;top:0;z-index:10;background:" + bg + ";border-bottom:1px solid " + border + ";padding:14px 24px;display:flex;align-items:center;gap:16px;flex-wrap:wrap}"
                + ".brand{font-size:19px;font-weight:700;letter-spacing:-0.4px;color:" + fg + ";text-decoration:none;white-space:nowrap}"
                + ".brand span{color:" + accent + "}"
                + ".h-title{font-size:17px;font-weight:600;color:" + fg + ";white-space:nowrap}"
                + ".h-search{flex:1;min-width:200px;max-width:440px;height:38px;border-radius:19px;border:1px solid " + border + ";background:" + cardBg + ";color:" + fg + ";padding:0 16px;font-size:14px;outline:none;transition:border-color .15s}"
                + ".h-search:focus{border-color:" + accent + "}"
                + ".h-clear{margin-left:auto;height:36px;padding:0 16px;border-radius:18px;border:1px solid " + border + ";background:" + cardBg + ";color:" + fg + ";font-size:13px;font-weight:500;cursor:pointer;transition:all .15s;white-space:nowrap}"
                + ".h-clear:hover{border-color:#EF4444;color:#EF4444}"
                + ".h-clear.arm{background:#EF4444;border-color:#EF4444;color:#FFFFFF}"
                + ".wrap{max-width:860px;margin:0 auto;padding:20px 24px 56px;animation:tlIn .25s cubic-bezier(.22,1,.36,1)}"
                + "@keyframes tlIn{from{opacity:0;transform:translateY(6px)}to{opacity:1;transform:translateY(0)}}"
                + ".h-bar{display:flex;align-items:center;justify-content:space-between;gap:12px;margin-bottom:14px;flex-wrap:wrap}"
                + ".h-tabs{display:inline-flex;gap:6px}"
                + ".h-tab{border:1px solid " + border + ";background:" + cardBg + ";color:" + muted + ";padding:6px 14px;border-radius:16px;font-size:13px;font-weight:500;cursor:pointer;transition:all .15s}"
                + ".h-tab:hover{color:" + fg + ";background:" + hover + "}"
                + ".h-tab.act{background:" + accent + ";border-color:" + accent + ";color:#FFFFFF}"
                + ".h-cnt{font-size:12.5px;color:" + muted + "}"
                + ".h-list{background:" + cardBg + ";border:1px solid " + border + ";border-radius:16px;overflow:hidden}"
                + ".h-row{display:flex;align-items:center;gap:12px;padding:11px 16px;border-bottom:1px solid " + border + ";transition:background .12s,opacity .15s}"
                + ".h-row:last-child{border-bottom:none}"
                + ".h-row:hover{background:" + hover + "}"
                + ".h-row.rem{opacity:0}"
                + ".h-ic{width:28px;height:28px;flex:0 0 28px;border-radius:8px;background:" + hover + ";display:flex;align-items:center;justify-content:center;color:" + muted + ";overflow:hidden}"
                + ".h-ic img{width:18px;height:18px;object-fit:contain}"
                + ".h-link{flex:1;min-width:0;text-decoration:none;color:" + fg + ";display:flex;flex-direction:column;gap:1px}"
                + ".h-lbl{font-size:14px;font-weight:500;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}"
                + ".h-sub{font-size:12px;color:" + muted + ";white-space:nowrap;overflow:hidden;text-overflow:ellipsis}"
                + ".h-del{width:26px;height:26px;flex:0 0 26px;border:none;border-radius:50%;background:transparent;color:" + muted + ";font-size:15px;cursor:pointer;opacity:0;transition:opacity .12s,background .12s,color .12s;display:flex;align-items:center;justify-content:center}"
                + ".h-row:hover .h-del{opacity:1}"
                + ".h-del:hover{background:#EF4444;color:#FFFFFF}"
                + ".h-empty{padding:48px 20px;text-align:center;color:" + muted + ";font-size:14.5px}"
                + "</style></head><body>"
                + "<header class=\"top\">"
                + "<a class=\"brand\" href=\"terralume://home\">Terra<span>Lume</span></a>"
                + "<span class=\"h-title\">История</span>"
                + "<input class=\"h-search\" id=\"hq\" type=\"text\" placeholder=\"Поиск по истории…\" autocomplete=\"off\" spellcheck=\"false\">"
                + "<button type=\"button\" class=\"h-clear\" id=\"hClear\">Очистить историю</button>"
                + "</header>"
                + "<main class=\"wrap\">"
                + "<div class=\"h-bar\"><div class=\"h-tabs\">"
                + "<button type=\"button\" class=\"h-tab act\" data-f=\"all\">Всё</button>"
                + "<button type=\"button\" class=\"h-tab\" data-f=\"site\">Сайты</button>"
                + "<button type=\"button\" class=\"h-tab\" data-f=\"search\">Поиски</button>"
                + "</div><span class=\"h-cnt\" id=\"hCnt\"></span></div>"
                + "<div class=\"h-list\" id=\"hList\"></div>"
                + "</main>"
                + "<script>"
                + "var ITEMS=" + itemsJson + ",FILTER='all',ARMED=false,armTimer=null;"
                + "var hList=document.getElementById('hList'),hq=document.getElementById('hq'),hCnt=document.getElementById('hCnt'),hClear=document.getElementById('hClear');"
                + "function post(o){if(window.chrome&&window.chrome.webview)window.chrome.webview.postMessage(JSON.stringify(o));}"
                + "function render(){var q=(hq.value||'').trim().toLowerCase();var shown=0;hList.innerHTML='';var frag=document.createDocumentFragment();"
                + "for(var i=0;i<ITEMS.length;i++){var it=ITEMS[i];if(FILTER==='site'&&it.kind==='search')continue;if(FILTER==='search'&&it.kind!=='search')continue;"
                + "if(q&&(it.label||'').toLowerCase().indexOf(q)<0&&(it.target||'').toLowerCase().indexOf(q)<0)continue;"
                + "shown++;(function(item){var row=document.createElement('div');row.className='h-row';"
                + "var ic=document.createElement('div');ic.className='h-ic';"
                + "if(item.kind==='search'){ic.innerHTML='<svg width=\"14\" height=\"14\" viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"2\" stroke-linecap=\"round\"><circle cx=\"11\" cy=\"11\" r=\"7\"/><path d=\"M20 20l-3.5-3.5\"/></svg>';}"
                + "else if(item.dom){var im=document.createElement('img');im.loading='lazy';im.src='https://favicon.yandex.net/favicon/v2/https://'+encodeURIComponent(item.dom)+'?size=32';im.onerror=function(){im.style.display='none';ic.textContent=(item.dom[0]||'T').toUpperCase();};ic.appendChild(im);}"
                + "else{ic.textContent='T';}"
                + "var a=document.createElement('a');a.className='h-link';a.href=item.target;"
                + "var l=document.createElement('div');l.className='h-lbl';l.textContent=item.label;"
                + "var s=document.createElement('div');s.className='h-sub';s.textContent=item.sub;"
                + "a.appendChild(l);a.appendChild(s);"
                + "var del=document.createElement('button');del.type='button';del.className='h-del';del.title='Удалить';del.textContent='×';"
                + "del.onclick=function(){post({action:'remove_history',target:item.target});ITEMS=ITEMS.filter(function(x){return (x.target||'').toLowerCase()!==(item.target||'').toLowerCase();});row.classList.add('rem');setTimeout(render,140);};"
                + "row.appendChild(ic);row.appendChild(a);row.appendChild(del);frag.appendChild(row);})(it);}"
                + "if(!shown){var em=document.createElement('div');em.className='h-empty';em.textContent=ITEMS.length?'Ничего не найдено':'История пуста';hList.appendChild(em);}else{hList.appendChild(frag);}"
                + "hCnt.textContent=shown+' запис.';hClear.style.display=ITEMS.length?'inline-flex':'none';}"
                + "hq.addEventListener('input',render);"
                + "var tabs=document.querySelectorAll('.h-tab');for(var ti=0;ti<tabs.length;ti++){(function(tb){tb.onclick=function(){FILTER=tb.dataset.f;for(var j=0;j<tabs.length;j++)tabs[j].classList.toggle('act',tabs[j]===tb);render();};})(tabs[ti]);}"
                + "hClear.onclick=function(){if(!ARMED){ARMED=true;hClear.classList.add('arm');hClear.textContent='Подтвердить очистку';armTimer=setTimeout(function(){ARMED=false;hClear.classList.remove('arm');hClear.textContent='Очистить историю';},3500);return;}clearTimeout(armTimer);ARMED=false;hClear.classList.remove('arm');hClear.textContent='Очистить историю';post({action:'clear_history'});ITEMS=[];render();};"
                + "render();"
                + "</script></body></html>";
        }

        public static string RenderNewTabHtml()
        {
            return RenderNewTabHtml(new AppSettings(), null);
        }

        public static string RenderNewTabHtml(AppSettings cfg)
        {
            return RenderNewTabHtml(cfg, null);
        }

        public static string RenderNewTabHtml(AppSettings cfg, List<SuggestItem> recent)
        {
            bool dark = cfg != null && cfg.IsDark;
            string bg = dark ? "#202124" : "#FFFFFF";
            string cardBg = dark ? "#292A2D" : "#FFFFFF";
            string border = dark ? "#3C4043" : "#E5E7EB";
            string fg = dark ? "#E8EAED" : "#202124";
            string muted = dark ? "#9AA0A6" : "#64748B";
            string hover = dark ? "#35363A" : "#F1F5F9";
            string accent = (cfg != null ? cfg.Accent : "#0F766E");
            string titleHtml = "<div class=\"title\">Новая вкладка</div>";

            // Последние открытые сайты/вкладки (до 10 карточек с кнопкой удаления ×)
            StringBuilder tilesSb = new StringBuilder();
            HashSet<string> seenSites = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int tileCnt = 0;
            if (recent != null)
            {
                for (int i = 0; i < recent.Count && tileCnt < 10; i++)
                {
                    if (recent[i].Kind == "search") continue;
                    string u = recent[i].Target ?? "";
                    if (string.IsNullOrEmpty(u) || !u.StartsWith("http", StringComparison.OrdinalIgnoreCase) || !seenSites.Add(u))
                        continue;
                    string dom = FaviconResolver.GetDomain(u);
                    string lbl = string.IsNullOrEmpty(recent[i].Label) ? dom : recent[i].Label.Trim();
                    if (lbl.Length > 26) lbl = lbl.Substring(0, 25) + "…";
                    string ch = dom.Length > 0 ? dom.Substring(0, 1).ToUpperInvariant() : "T";
                    string fav = !string.IsNullOrEmpty(dom)
                        ? "https://favicon.yandex.net/favicon/v2/https://" + Uri.EscapeDataString(dom) + "?size=32"
                        : "";
                    string uAttr = Esc(u).Replace("'", "&#39;");
                    tilesSb.Append("<div class=\"rt-card\" data-url=\"").Append(Esc(u)).Append("\">")
                           .Append("<button type=\"button\" class=\"rt-del\" title=\"Удалить\" onclick=\"delRecent(event,this)\">×</button>")
                           .Append("<a class=\"rt-link\" href=\"").Append(Esc(u)).Append("\"><div class=\"rt-ic\">");
                    if (!string.IsNullOrEmpty(fav))
                    {
                        tilesSb.Append("<img src=\"").Append(Esc(fav))
                               .Append("\" alt=\"\" onerror=\"this.style.display='none';this.nextElementSibling.style.display='inline';\">")
                               .Append("<span class=\"rt-ch\" style=\"display:none\">").Append(Esc(ch)).Append("</span>");
                    }
                    else
                    {
                        tilesSb.Append("<span class=\"rt-ch\">").Append(Esc(ch)).Append("</span>");
                    }
                    tilesSb.Append("</div><div class=\"rt-t\">").Append(Esc(lbl)).Append("</div></a></div>");
                    tileCnt++;
                }
            }
            bool hasAnyHistory = (recent != null && recent.Count > 0);
            string recentSection = tileCnt > 0
                ? "<div class=\"rt-sec\" id=\"rtSec\"><div class=\"rt-lbl\" id=\"rtLbl\">Последние вкладки</div><div class=\"rt-grid\" id=\"rtGrid\">" + tilesSb.ToString() + "</div><div class=\"rt-hist-wrap\"><a class=\"rt-hist-btn\" href=\"terralume://history\">Смотреть историю</a></div></div>"
                : (hasAnyHistory ? "<div class=\"rt-sec\" id=\"rtSec\"><div class=\"rt-hist-wrap\"><a class=\"rt-hist-btn\" href=\"terralume://history\">Смотреть историю</a></div></div>" : "");

            List<Dictionary<string, string>> histJsonList = new List<Dictionary<string, string>>();
            if (recent != null)
            {
                for (int i = 0; i < recent.Count && i < 40; i++)
                {
                    Dictionary<string, string> hd = new Dictionary<string, string>();
                    hd["kind"] = recent[i].Kind ?? "search";
                    hd["label"] = recent[i].Label ?? "";
                    hd["sub"] = recent[i].SubText ?? "";
                    hd["target"] = recent[i].Target ?? "";
                    histJsonList.Add(hd);
                }
            }
            string localHistJson = new JavaScriptSerializer().Serialize(histJsonList).Replace("</", "<\\/");

            return "<!DOCTYPE html><html lang=\"ru\"><head><meta charset=\"utf-8\"><title>Новая вкладка</title>"
                + "<style>*{box-sizing:border-box;margin:0;padding:0}"
                + "html,body{width:100%;height:100%;background:" + bg + ";color:" + fg + ";font-family:\"Segoe UI\",system-ui,sans-serif}"
                + "body{display:flex;align-items:center;justify-content:center;padding:24px}"
                + ".nt-shell{width:100%;max-width:740px;text-align:center;margin-top:-24px;animation:tlIn .32s cubic-bezier(.22,1,.36,1)}"
                + ".title{font-size:32px;font-weight:600;letter-spacing:-0.6px;color:" + fg + ";user-select:none;margin-bottom:22px}"
                + "@keyframes tlIn{from{opacity:0;transform:translateY(6px)}to{opacity:1;transform:translateY(0)}}"
                + ".search-box{position:relative;z-index:20}"
                + ".search-in{width:100%;height:48px;border-radius:24px;border:1px solid " + border + ";background:" + cardBg + ";color:" + fg + ";font-size:15.5px;padding:0 92px 0 22px;outline:none;box-shadow:0 4px 18px rgba(0,0,0," + (dark ? "0.28" : "0.06") + ");transition:border-color .16s,box-shadow .16s}"
                + ".search-in:focus{border-color:" + accent + ";box-shadow:0 6px 24px rgba(0,0,0," + (dark ? "0.36" : "0.10") + "),0 0 0 3px color-mix(in srgb," + accent + " 18%,transparent)}"
                + ".search-actions{position:absolute;right:6px;top:6px;bottom:6px;display:flex}"
                + ".s-btn{border:none;border-radius:18px;padding:0 16px;font-size:13px;font-weight:500;cursor:pointer;background:" + accent + ";color:#FFFFFF;transition:opacity .15s}"
                + ".s-btn:hover{opacity:0.88}"
                + ".sug-box{position:absolute;left:0;right:0;top:calc(100% + 6px);background:" + cardBg + ";border:1px solid " + border + ";border-radius:18px;box-shadow:0 14px 36px rgba(0,0,0," + (dark ? "0.46" : "0.14") + ");overflow:hidden;text-align:left;padding:6px 0;z-index:40;opacity:0;transform:translateY(-7px) scale(0.992);transform-origin:top center;visibility:hidden;pointer-events:none;will-change:opacity,transform;transition:opacity .15s cubic-bezier(.22,1,.36,1),transform .17s cubic-bezier(.22,1,.36,1),visibility .15s}"
                + ".sug-box.open{opacity:1;transform:translateY(0) scale(1);visibility:visible;pointer-events:auto}"
                + ".sug-row{display:flex;align-items:center;gap:12px;padding:9px 18px;cursor:pointer;transition:background .1s}"
                + ".sug-row:hover,.sug-row.act{background:" + hover + "}"
                + ".sug-ic{width:16px;height:16px;flex:0 0 16px;color:" + muted + ";display:flex;align-items:center;justify-content:center}"
                + ".sug-row.act .sug-ic{color:" + accent + "}"
                + ".sug-main{flex:1;min-width:0;display:flex;align-items:baseline;gap:8px}"
                + ".sug-lbl{font-size:14px;color:" + fg + ";white-space:nowrap;overflow:hidden;text-overflow:ellipsis}"
                + ".sug-sub{font-size:12px;color:" + muted + ";white-space:nowrap;flex-shrink:0}"
                + ".sug-del{margin-left:auto;flex-shrink:0;width:24px;height:24px;border:none;border-radius:50%;background:transparent;color:" + muted + ";font-size:16px;line-height:1;display:inline-flex;align-items:center;justify-content:center;cursor:pointer;opacity:0.55;transition:opacity .12s,background .12s,color .12s}"
                + ".sug-del:hover{opacity:1;background:rgba(239,68,68,0.16);color:#F87171}"
                + ".rt-sec{margin-top:26px;text-align:center}"
                + ".rt-lbl{font-size:11.5px;font-weight:600;color:" + muted + ";text-transform:uppercase;letter-spacing:0.6px;margin-bottom:12px}"
                + ".rt-grid{display:grid;grid-template-columns:repeat(5,minmax(0,1fr));gap:10px}"
                + "@media(max-width:720px){.rt-grid{grid-template-columns:repeat(2,minmax(0,1fr))}}"
                + ".rt-hist-wrap{margin-top:18px;display:flex;justify-content:center}"
                + ".rt-hist-btn{display:inline-flex;align-items:center;justify-content:center;padding:8px 20px;border-radius:18px;border:1px solid " + border + ";background:" + cardBg + ";color:" + fg + ";font-size:13px;font-weight:500;text-decoration:none;transition:border-color .15s,background .15s,color .15s}"
                + ".rt-hist-btn:hover{border-color:" + accent + ";background:" + hover + ";color:" + accent + "}"
                + ".rt-card{position:relative;border-radius:14px;background:" + cardBg + ";border:1px solid " + border + ";transition:transform .14s,border-color .14s,opacity .16s}"
                + ".rt-card:hover{transform:translateY(-2px);border-color:" + accent + "}"
                + ".rt-card.rem{opacity:0;transform:scale(0.92)}"
                + ".rt-link{display:flex;flex-direction:column;align-items:center;gap:8px;padding:14px 10px;text-decoration:none;color:" + fg + "}"
                + ".rt-ic{width:36px;height:36px;border-radius:10px;background:" + hover + ";display:flex;align-items:center;justify-content:center;overflow:hidden}"
                + ".rt-ic img{width:22px;height:22px;object-fit:contain}"
                + ".rt-ch{font-size:15px;font-weight:700;color:" + accent + "}"
                + ".rt-t{font-size:12px;max-width:100%;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}"
                + ".rt-del{position:absolute;top:5px;right:5px;width:20px;height:20px;border:none;border-radius:50%;background:" + hover + ";color:" + muted + ";font-size:13px;line-height:1;cursor:pointer;opacity:0;transition:opacity .12s,background .12s,color .12s;display:flex;align-items:center;justify-content:center}"
                + ".rt-card:hover .rt-del{opacity:1}"
                + ".rt-del:hover{background:#EF4444;color:#FFFFFF}"
                + "</style></head>"
                + "<body><div class=\"nt-shell\">" + titleHtml
                + "<form class=\"search-box\" id=\"hform\" onsubmit=\"event.preventDefault();submitNt();\">"
                + "<input class=\"search-in\" id=\"hq\" type=\"text\" autofocus autocomplete=\"off\" spellcheck=\"false\" placeholder=\"Поиск в TerraLume или адрес сайта\">"
                + "<div class=\"search-actions\"><button type=\"submit\" class=\"s-btn\">Найти</button></div>"
                + "<div class=\"sug-box\" id=\"hsug\"></div>"
                + "</form>"
                + recentSection
                + "</div>"
                + "<script>"
                + "var hq=document.getElementById('hq'),hsug=document.getElementById('hsug'),hform=document.getElementById('hform');"
                + "var LOCAL_HIST=" + localHistJson + ";"
                + "var sugItems=[],sugIdx=-1,sugSeq=0,userTyped='';"
                + "function post(o){if(window.chrome&&window.chrome.webview)window.chrome.webview.postMessage(JSON.stringify(o));}"
                + "function delRecent(e,btn){e.preventDefault();e.stopPropagation();var card=btn.parentNode;var u=card.dataset.url||'';if(!u)return;post({action:'remove_recent',target:u});LOCAL_HIST=LOCAL_HIST.filter(function(it){return (it.target||'').toLowerCase()!==u.toLowerCase();});card.classList.add('rem');setTimeout(function(){if(card.parentNode)card.parentNode.removeChild(card);var g=document.getElementById('rtGrid'),l=document.getElementById('rtLbl');if(g&&g.children.length===0){g.style.display='none';if(l)l.style.display='none';}},160);}"
                + "function isHost(v){return v.indexOf(' ')<0&&/^[a-z0-9-]+(\\.[a-z0-9-]+)+(:\\d+)?(\\/.*)?$/i.test(v);}"
                + "function toTarget(v){if(/^https?:\\/\\//i.test(v))return v;if(isHost(v))return 'https://'+v;return 'terralume://search?q='+encodeURIComponent(v)+'&tab=web';}"
                + "function submitNt(){if(sugIdx>=0&&sugItems[sugIdx]&&sugItems[sugIdx].target){var t=sugItems[sugIdx].target;hideSug();location.href=t;return;}var v=hq.value.trim();if(!v)return;hideSug();location.href=toTarget(v);}"
                + "function hideSug(){hsug.classList.remove('open');sugIdx=-1;if(window.tlReportStage)window.tlReportStage();}"
                + "function instantLocal(v){var res=[],seen={},ql=v.toLowerCase();if(v){var u=isHost(v);res.push({kind:u?'url':'search',label:v,sub:u?'Перейти на сайт':'Поиск TerraLume',target:toTarget(v)});seen[ql]=1;}for(var i=0;i<LOCAL_HIST.length&&res.length<8;i++){var it=LOCAL_HIST[i],ll=(it.label||'').toLowerCase();if(!ql||ll.indexOf(ql)>=0||(it.target||'').toLowerCase().indexOf(ql)>=0){if(!seen[ll]){seen[ll]=1;res.push(it);}}}return res;}"
                + "function iconSvg(kind){if(kind==='history')return '<svg width=\"15\" height=\"15\" viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"2\" stroke-linecap=\"round\"><circle cx=\"12\" cy=\"12\" r=\"9\"/><path d=\"M12 7v5l3 2\"/></svg>';if(kind==='url')return '<svg width=\"15\" height=\"15\" viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"2\" stroke-linecap=\"round\"><circle cx=\"12\" cy=\"12\" r=\"9\"/><path d=\"M3 12h18M12 3a14 14 0 0 1 0 18M12 3a14 14 0 0 0 0 18\"/></svg>';return '<svg width=\"15\" height=\"15\" viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"2\" stroke-linecap=\"round\"><circle cx=\"11\" cy=\"11\" r=\"7\"/><path d=\"M20 20l-3.5-3.5\"/></svg>';}"
                + "function delSugItem(e,it,row){e.preventDefault();e.stopPropagation();var t=(it.target||'').trim();if(!t)return;post({action:'remove_recent',target:t});LOCAL_HIST=LOCAL_HIST.filter(function(h){return (h.target||'').toLowerCase()!==t.toLowerCase();});sugItems=sugItems.filter(function(x){return (x.target||'').toLowerCase()!==t.toLowerCase();});if(row&&row.parentNode)row.parentNode.removeChild(row);if(!hsug.children.length)hsug.classList.remove('open');}"
                + "function renderSug(items){sugItems=items||[];sugIdx=-1;hsug.innerHTML='';if(!sugItems.length){hsug.classList.remove('open');return;}var frag=document.createDocumentFragment();for(var i=0;i<sugItems.length;i++){(function(idx,it){var row=document.createElement('div');row.className='sug-row';row.onmousedown=function(e){e.preventDefault();hideSug();location.href=it.target;};row.onmouseenter=function(){setAct(idx,false);};var ic=document.createElement('span');ic.className='sug-ic';ic.innerHTML=iconSvg(it.kind);var m=document.createElement('div');m.className='sug-main';var l=document.createElement('span');l.className='sug-lbl';l.textContent=it.label||'';m.appendChild(l);if(it.sub){var s=document.createElement('span');s.className='sug-sub';s.textContent='— '+it.sub;m.appendChild(s);}row.appendChild(ic);row.appendChild(m);var rem=!!(it.target&&(it.sub==='Недавний поиск'||it.kind==='history'||LOCAL_HIST.some(function(h){return (h.target||'').toLowerCase()===(it.target||'').toLowerCase();})));if(rem){var del=document.createElement('button');del.type='button';del.className='sug-del';del.title='Удалить из истории';del.textContent='×';del.onmousedown=function(e){delSugItem(e,it,row);};row.appendChild(del);}frag.appendChild(row);})(i,sugItems[i]);}hsug.appendChild(frag);hsug.classList.add('open');if(window.tlReportStage)window.tlReportStage(true);}"
                + "function setAct(idx,preview){var rows=hsug.children;for(var i=0;i<rows.length;i++)rows[i].classList.toggle('act',i===idx);sugIdx=idx;if(preview){hq.value=(idx>=0&&sugItems[idx])?(sugItems[idx].label||''):userTyped;}}"
                + "function askSug(remote){var v=hq.value.trim();userTyped=hq.value;var mySeq=++sugSeq;renderSug(instantLocal(v));if(remote&&v.length>=1&&!isHost(v)){post({action:'suggest',q:v,seq:mySeq,remote:true});}else{post({action:'suggest',q:v,seq:mySeq,remote:false});}}"
                + "hq.addEventListener('input',function(){askSug(true);});"
                + "hq.addEventListener('click',function(){if(!hsug.classList.contains('open'))askSug(hq.value.trim().length>=1);});"
                + "hq.addEventListener('keydown',function(e){var open=hsug.classList.contains('open')&&sugItems.length>0;if(e.key==='ArrowDown'){e.preventDefault();if(!open){askSug(hq.value.trim().length>=1);return;}setAct((sugIdx+1)%sugItems.length,true);}else if(e.key==='ArrowUp'){if(!open)return;e.preventDefault();setAct(sugIdx<=0?-1:sugIdx-1,true);}else if(e.key==='Escape'){if(open){e.preventDefault();hideSug();hq.value=userTyped;}}});"
                + "document.addEventListener('mousedown',function(e){if(!hform.contains(e.target))hideSug();});"
                + "if(window.chrome&&window.chrome.webview){window.chrome.webview.addEventListener('message',function(e){var d=e.data;if(typeof d==='string'){try{d=JSON.parse(d);}catch(_){return;}}if(!d||d.type!=='suggestions')return;if(d.seq!==sugSeq)return;if(document.activeElement!==hq)return;renderSug(d.items);});}"
                + "</script></body></html>";
        }

        public static string RenderHomeHtml(AppSettings cfg, List<PinnedItem> pinned, List<SuggestItem> recent)
        {
            return RenderHomeHtml(cfg, pinned, recent, null);
        }

        private static string BuildGreetingText(string name, DateTime now)
        {
            int h = now.Hour;
            string g = (h >= 5 && h < 12) ? "Доброе утро" : (h >= 12 && h < 18) ? "Добрый день" : (h >= 18 && h < 23) ? "Добрый вечер" : "Доброй ночи";
            string cleanName = (name ?? "").Trim();
            return cleanName.Length > 0 ? (g + ", " + cleanName + "!") : (g + "!");
        }

        private static string GetLiveWallpaperScript(string liveId, string canvasId, string accent, string accent2, bool dark)
        {
            string id = string.IsNullOrEmpty(liveId) ? "stars" : liveId.ToLowerInvariant();
            JavaScriptSerializer js = new JavaScriptSerializer();
            return "(function(){"
                + "var cv=document.getElementById(" + js.Serialize(canvasId) + ");if(!cv)return;"
                + "var ctx=cv.getContext('2d');if(!ctx)return;"
                + "var MODE=" + js.Serialize(id) + ",AC=" + js.Serialize(accent) + ",AC2=" + js.Serialize(accent2) + ",DARK=" + (dark ? "true" : "false") + ";"
                + "var W=0,H=0,DPR=Math.min(window.devicePixelRatio||1,2),mx=-9999,my=-9999,t=0,ready=false;"
                + "function getSz(){if(cv.id==='liveWpCanvas'){var dw=document.documentElement?document.documentElement.clientWidth:0,dh=document.documentElement?document.documentElement.clientHeight:0;return {w:Math.max(100,dw||window.innerWidth||100),h:Math.max(100,dh||window.innerHeight||100)};}var r=cv.parentNode?cv.parentNode.getBoundingClientRect():{width:window.innerWidth,height:window.innerHeight};return {w:Math.max(100,r.width||window.innerWidth||100),h:Math.max(100,r.height||window.innerHeight||100)};}"
                + "function rsz(force){var s=getSz(),nd=Math.min(window.devicePixelRatio||1,2);var changed=force||Math.abs(s.w-W)>2||Math.abs(s.h-H)>2||nd!==DPR;if(!changed)return;var reInit=ready&&(Math.abs(s.w-W)>16||Math.abs(s.h-H)>16);W=s.w;H=s.h;DPR=nd;cv.width=Math.round(W*DPR);cv.height=Math.round(H*DPR);ctx.setTransform(DPR,0,0,DPR,0,0);if(reInit)init();}"
                + "window.addEventListener('resize',function(){rsz(false);});"
                + "window.addEventListener('load',function(){rsz(false);});"
                + "if(window.ResizeObserver){try{new ResizeObserver(function(){rsz(false);}).observe(cv.parentNode||document.documentElement);}catch(e){}}"
                + "document.addEventListener('mousemove',function(e){var r=cv.getBoundingClientRect();mx=e.clientX-r.left;my=e.clientY-r.top;});"
                + "document.addEventListener('mouseleave',function(){mx=-9999;my=-9999;});"
                + "function hexRgb(h){h=(h||'#0F766E').replace('#','');if(h.length===3)h=h[0]+h[0]+h[1]+h[1]+h[2]+h[2];var n=parseInt(h,16);return [(n>>16)&255,(n>>8)&255,n&255];}"
                + "var c1=hexRgb(AC),c2=hexRgb(AC2);"
                + "var stars=[],orbs=[],drops=[],pts=[],cols=[],petals=[],snow=[],flies=[],bubs=[],mets=[],bok=[],tun=[],conf=[],emb=[],blips=[];"
                + "function init(){"
                + "stars=[];for(var i=0;i<110;i++)stars.push({x:Math.random()*W,y:Math.random()*H,r:0.6+Math.random()*1.8,p:Math.random()*6.28,s:0.015+Math.random()*0.03,vy:0.08+Math.random()*0.25});"
                + "orbs=[];for(var i=0;i<6;i++)orbs.push({x:Math.random()*W,y:Math.random()*H,r:130+Math.random()*150,vx:(Math.random()-0.5)*0.45,vy:(Math.random()-0.5)*0.35,c:i%2?AC2:AC});"
                + "drops=[];for(var i=0;i<90;i++)drops.push({x:Math.random()*W,y:Math.random()*H,l:14+Math.random()*26,s:6+Math.random()*7,a:0.18+Math.random()*0.42});"
                + "pts=[];for(var i=0;i<58;i++)pts.push({x:Math.random()*W,y:Math.random()*H,vx:(Math.random()-0.5)*0.65,vy:(Math.random()-0.5)*0.65,r:1.4+Math.random()*2});"
                + "cols=[];var cc=Math.max(12,Math.floor(W/18));for(var i=0;i<cc;i++)cols.push(Math.random()*H/18);"
                + "petals=[];for(var i=0;i<36;i++)petals.push({x:Math.random()*W,y:Math.random()*H,r:5+Math.random()*7,vx:0.5+Math.random()*0.9,vy:0.8+Math.random()*1.1,a:Math.random()*6.28,va:(Math.random()-0.5)*0.04,sw:Math.random()*6.28});"
                + "snow=[];for(var i=0;i<95;i++)snow.push({x:Math.random()*W,y:Math.random()*H,r:1+Math.random()*3.2,vy:0.4+Math.random()*1.2,sw:Math.random()*6.28,sp:0.01+Math.random()*0.025,a:0.35+Math.random()*0.55});"
                + "flies=[];for(var i=0;i<42;i++)flies.push({x:Math.random()*W,y:Math.random()*H,vx:(Math.random()-0.5)*0.55,vy:(Math.random()-0.5)*0.45,r:1.8+Math.random()*2.5,p:Math.random()*6.28});"
                + "bubs=[];for(var i=0;i<30;i++)bubs.push({x:Math.random()*W,y:Math.random()*H,r:8+Math.random()*26,vy:0.35+Math.random()*0.9,sw:Math.random()*6.28,a:0.12+Math.random()*0.25});"
                + "mets=[];for(var i=0;i<7;i++)mets.push({x:Math.random()*W*1.2,y:-Math.random()*H*0.6,l:70+Math.random()*110,s:7+Math.random()*6,w:Math.random()*120});"
                + "bok=[];for(var i=0;i<22;i++)bok.push({x:Math.random()*W,y:Math.random()*H,r:24+Math.random()*64,vx:(Math.random()-0.5)*0.25,vy:(Math.random()-0.5)*0.2,a:0.06+Math.random()*0.13,c:i%3});"
                + "tun=[];for(var i=0;i<120;i++)tun.push({x:(Math.random()-0.5)*2,y:(Math.random()-0.5)*2,z:0.1+Math.random()*1.9});"
                + "var ccols=['#F43F5E','#F59E0B','#10B981','#3B82F6','#A855F7','#EC4899'];"
                + "conf=[];for(var i=0;i<48;i++)conf.push({x:Math.random()*W,y:Math.random()*H,w:6+Math.random()*6,h:3+Math.random()*4,vx:(Math.random()-0.5)*0.9,vy:0.9+Math.random()*1.6,a:Math.random()*6.28,va:(Math.random()-0.5)*0.09,c:ccols[i%ccols.length]});"
                + "emb=[];for(var i=0;i<75;i++)emb.push({x:Math.random()*W,y:Math.random()*H,r:1+Math.random()*2.8,vy:0.8+Math.random()*2.1,sw:Math.random()*6.28,a:0.35+Math.random()*0.65,warm:Math.random()});"
                + "blips=[];for(var i=0;i<10;i++){var ang=Math.random()*6.283,rad=0.18+Math.random()*0.72;blips.push({ang:ang,rad:rad,life:Math.random()});}"
                + "}"
                + "rsz(true);init();ready=true;"
                + "function drawStars(){"
                + "ctx.fillStyle=DARK?'#070A14':'#EBF1FA';ctx.fillRect(0,0,W,H);"
                + "var g=ctx.createRadialGradient(W*0.5,H*0.25,20,W*0.5,H*0.25,Math.max(W,H)*0.75);g.addColorStop(0,'rgba('+c1[0]+','+c1[1]+','+c1[2]+','+(DARK?'0.20':'0.12')+')');g.addColorStop(1,'transparent');ctx.fillStyle=g;ctx.fillRect(0,0,W,H);"
                + "for(var i=0;i<stars.length;i++){var s=stars[i];s.y-=s.vy;if(s.y<-4){s.y=H+4;s.x=Math.random()*W;}var al=0.35+0.65*(0.5+0.5*Math.sin(t*s.s*2+s.p));ctx.fillStyle=DARK?('rgba(255,255,255,'+al+')'):('rgba('+c1[0]+','+c1[1]+','+c1[2]+','+(al*0.65)+')');ctx.beginPath();ctx.arc(s.x,s.y,s.r,0,6.283);ctx.fill();}"
                + "}"
                + "function drawNebula(){"
                + "ctx.fillStyle=DARK?'#0B0B14':'#F3F4F8';ctx.fillRect(0,0,W,H);"
                + "ctx.globalCompositeOperation=DARK?'screen':'multiply';"
                + "for(var i=0;i<orbs.length;i++){var o=orbs[i];o.x+=o.vx;o.y+=o.vy;if(o.x<-o.r||o.x>W+o.r)o.vx*=-1;if(o.y<-o.r||o.y>H+o.r)o.vy*=-1;var rgb=(i%2)?c2:c1;var g=ctx.createRadialGradient(o.x,o.y,0,o.x,o.y,o.r);g.addColorStop(0,'rgba('+rgb[0]+','+rgb[1]+','+rgb[2]+','+(DARK?'0.34':'0.18')+')');g.addColorStop(1,'transparent');ctx.fillStyle=g;ctx.beginPath();ctx.arc(o.x,o.y,o.r,0,6.283);ctx.fill();}"
                + "ctx.globalCompositeOperation='source-over';"
                + "}"
                + "function drawRain(){"
                + "ctx.fillStyle=DARK?'#0C111C':'#E6EEF8';ctx.fillRect(0,0,W,H);ctx.lineCap='round';"
                + "for(var i=0;i<drops.length;i++){var d=drops[i];d.y+=d.s;d.x-=d.s*0.18;if(d.y>H+30){d.y=-30;d.x=Math.random()*(W+120);}ctx.strokeStyle='rgba('+c1[0]+','+c1[1]+','+c1[2]+','+(DARK?d.a:(d.a*0.75))+')';ctx.lineWidth=1.4;ctx.beginPath();ctx.moveTo(d.x,d.y);ctx.lineTo(d.x-d.l*0.18,d.y+d.l);ctx.stroke();}"
                + "}"
                + "function drawParticles(){"
                + "ctx.fillStyle=DARK?'#101218':'#F4F6FA';ctx.fillRect(0,0,W,H);"
                + "for(var i=0;i<pts.length;i++){var p=pts[i];p.x+=p.vx;p.y+=p.vy;if(p.x<0||p.x>W)p.vx*=-1;if(p.y<0||p.y>H)p.vy*=-1;var dx=mx-p.x,dy=my-p.y,md=dx*dx+dy*dy;if(md<18000&&md>100){p.x+=dx*0.008;p.y+=dy*0.008;}}"
                + "for(var i=0;i<pts.length;i++){var a=pts[i];for(var j=i+1;j<pts.length;j++){var b=pts[j],dd=(a.x-b.x)*(a.x-b.x)+(a.y-b.y)*(a.y-b.y);if(dd<13500){var al=(1-dd/13500)*(DARK?0.36:0.24);ctx.strokeStyle='rgba('+c1[0]+','+c1[1]+','+c1[2]+','+al+')';ctx.lineWidth=1;ctx.beginPath();ctx.moveTo(a.x,a.y);ctx.lineTo(b.x,b.y);ctx.stroke();}}ctx.fillStyle='rgba('+c2[0]+','+c2[1]+','+c2[2]+','+(DARK?'0.78':'0.62')+')';ctx.beginPath();ctx.arc(a.x,a.y,a.r,0,6.283);ctx.fill();}"
                + "}"
                + "function drawMatrix(){"
                + "ctx.fillStyle=DARK?'rgba(5,10,8,0.16)':'rgba(240,248,244,0.22)';ctx.fillRect(0,0,W,H);"
                + "ctx.fillStyle='rgba('+c1[0]+','+c1[1]+','+c1[2]+','+(DARK?'0.72':'0.52')+')';ctx.font='14px Consolas,monospace';"
                + "var ch='01アイウエオカキクケコABCDEF';"
                + "for(var i=0;i<cols.length;i++){var tx=ch.charAt(Math.floor(Math.random()*ch.length));ctx.fillText(tx,i*18,cols[i]*18);if(cols[i]*18>H&&Math.random()>0.965)cols[i]=0;cols[i]+=0.55;}"
                + "}"
                + "function drawSakura(){"
                + "ctx.fillStyle=DARK?'#18121B':'#FFF5F7';ctx.fillRect(0,0,W,H);"
                + "for(var i=0;i<petals.length;i++){var p=petals[i];p.sw+=0.03;p.x+=p.vx+Math.sin(p.sw)*0.6;p.y+=p.vy;p.a+=p.va;if(p.y>H+20){p.y=-20;p.x=Math.random()*W;}if(p.x>W+20)p.x=-20;ctx.save();ctx.translate(p.x,p.y);ctx.rotate(p.a);ctx.fillStyle=DARK?'rgba(244,114,182,0.58)':'rgba(236,72,153,0.45)';ctx.beginPath();ctx.ellipse(0,0,p.r,p.r*0.58,0,0,6.283);ctx.fill();ctx.restore();}"
                + "}"
                + "function drawAurora(){"
                + "ctx.fillStyle=DARK?'#061018':'#EEF6FB';ctx.fillRect(0,0,W,H);"
                + "for(var k=0;k<3;k++){var rgb=k%2?c2:c1;ctx.beginPath();var baseY=H*(0.30+k*0.18);ctx.moveTo(0,H);for(var x=0;x<=W;x+=28){var y=baseY+Math.sin(x*0.004+t*0.018+k*1.7)*48+Math.cos(x*0.008-t*0.012+k)*24;ctx.lineTo(x,y);}ctx.lineTo(W,H);ctx.closePath();var g=ctx.createLinearGradient(0,baseY-70,0,H);g.addColorStop(0,'rgba('+rgb[0]+','+rgb[1]+','+rgb[2]+','+(DARK?'0.24':'0.14')+')');g.addColorStop(1,'transparent');ctx.fillStyle=g;ctx.fill();}"
                + "}"
                + "function drawOcean(){"
                + "ctx.fillStyle=DARK?'#071726':'#EBF5FF';ctx.fillRect(0,0,W,H);"
                + "for(var k=0;k<4;k++){var rgb=k%2?c1:c2;ctx.beginPath();var by=H*(0.52+k*0.11);ctx.moveTo(0,H);for(var x=0;x<=W;x+=24){var y=by+Math.sin(x*0.007+t*(0.02+k*0.004)+k*1.2)*(18+k*4);ctx.lineTo(x,y);}ctx.lineTo(W,H);ctx.closePath();ctx.fillStyle='rgba('+rgb[0]+','+rgb[1]+','+rgb[2]+','+(DARK?(0.13+k*0.03):(0.10+k*0.03))+')';ctx.fill();}"
                + "}"
                + "function drawSnow(){"
                + "ctx.fillStyle=DARK?'#0B1220':'#E4EEF8';ctx.fillRect(0,0,W,H);"
                + "var g=ctx.createLinearGradient(0,0,0,H);g.addColorStop(0,'rgba('+c1[0]+','+c1[1]+','+c1[2]+','+(DARK?'0.14':'0.08')+')');g.addColorStop(1,'transparent');ctx.fillStyle=g;ctx.fillRect(0,0,W,H);"
                + "for(var i=0;i<snow.length;i++){var f=snow[i];f.sw+=f.sp;f.x+=Math.sin(f.sw)*0.45;f.y+=f.vy;if(f.y>H+6){f.y=-6;f.x=Math.random()*W;}ctx.fillStyle=DARK?('rgba(241,245,249,'+f.a+')'):('rgba(100,116,139,'+(f.a*0.55)+')');ctx.beginPath();ctx.arc(f.x,f.y,f.r,0,6.283);ctx.fill();}"
                + "}"
                + "function drawFireflies(){"
                + "ctx.fillStyle=DARK?'#080E0B':'#F0F7F2';ctx.fillRect(0,0,W,H);"
                + "for(var i=0;i<flies.length;i++){var f=flies[i];f.x+=f.vx;f.y+=f.vy;if(f.x<-20)f.x=W+20;if(f.x>W+20)f.x=-20;if(f.y<-20)f.y=H+20;if(f.y>H+20)f.y=-20;var pulse=0.25+0.75*(0.5+0.5*Math.sin(t*0.04+f.p));var g=ctx.createRadialGradient(f.x,f.y,0,f.x,f.y,f.r*8);g.addColorStop(0,'rgba(250,204,21,'+(pulse*(DARK?0.85:0.55))+')');g.addColorStop(0.35,'rgba(163,230,53,'+(pulse*0.28)+')');g.addColorStop(1,'transparent');ctx.fillStyle=g;ctx.beginPath();ctx.arc(f.x,f.y,f.r*8,0,6.283);ctx.fill();}"
                + "}"
                + "function drawBubbles(){"
                + "ctx.fillStyle=DARK?'#071422':'#EDF6FF';ctx.fillRect(0,0,W,H);"
                + "for(var i=0;i<bubs.length;i++){var b=bubs[i];b.sw+=0.02;b.y-=b.vy;b.x+=Math.sin(b.sw)*0.35;if(b.y<-b.r*2){b.y=H+b.r*2;b.x=Math.random()*W;}var rgb=i%2?c1:c2;ctx.strokeStyle='rgba('+rgb[0]+','+rgb[1]+','+rgb[2]+','+(b.a+(DARK?0.12:0.08))+')';ctx.fillStyle='rgba('+rgb[0]+','+rgb[1]+','+rgb[2]+','+(b.a*0.32)+')';ctx.lineWidth=1.4;ctx.beginPath();ctx.arc(b.x,b.y,b.r,0,6.283);ctx.fill();ctx.stroke();ctx.fillStyle='rgba(255,255,255,'+(DARK?'0.28':'0.55')+')';ctx.beginPath();ctx.arc(b.x-b.r*0.3,b.y-b.r*0.3,b.r*0.18,0,6.283);ctx.fill();}"
                + "}"
                + "function drawMeteors(){"
                + "ctx.fillStyle=DARK?'#060711':'#EBF0FA';ctx.fillRect(0,0,W,H);"
                + "for(var i=0;i<stars.length;i+=2){var s=stars[i];var al=0.25+0.45*(0.5+0.5*Math.sin(t*0.025+s.p));ctx.fillStyle=DARK?('rgba(255,255,255,'+al+')'):('rgba('+c1[0]+','+c1[1]+','+c1[2]+','+(al*0.5)+')');ctx.fillRect(s.x,s.y,1.5,1.5);}"
                + "for(var i=0;i<mets.length;i++){var m=mets[i];if(m.w>0){m.w--;continue;}m.x-=m.s;m.y+=m.s*0.62;var gr=ctx.createLinearGradient(m.x,m.y,m.x+m.l,m.y-m.l*0.62);gr.addColorStop(0,DARK?'rgba(255,255,255,0.95)':('rgba('+c1[0]+','+c1[1]+','+c1[2]+',0.85)'));gr.addColorStop(0.35,'rgba('+c2[0]+','+c2[1]+','+c2[2]+',0.45)');gr.addColorStop(1,'transparent');ctx.strokeStyle=gr;ctx.lineWidth=2.2;ctx.lineCap='round';ctx.beginPath();ctx.moveTo(m.x,m.y);ctx.lineTo(m.x+m.l,m.y-m.l*0.62);ctx.stroke();if(m.x<-m.l||m.y>H+m.l){m.x=W*0.3+Math.random()*W*0.95;m.y=-Math.random()*140;m.w=25+Math.random()*120;}}"
                + "}"
                + "function drawBokeh(){"
                + "ctx.fillStyle=DARK?'#0F0D18':'#F5F3FA';ctx.fillRect(0,0,W,H);"
                + "for(var i=0;i<bok.length;i++){var b=bok[i];b.x+=b.vx;b.y+=b.vy;if(b.x<-b.r)b.x=W+b.r;if(b.x>W+b.r)b.x=-b.r;if(b.y<-b.r)b.y=H+b.r;if(b.y>H+b.r)b.y=-b.r;var rgb=b.c===0?c1:(b.c===1?c2:[244,114,182]);ctx.fillStyle='rgba('+rgb[0]+','+rgb[1]+','+rgb[2]+','+(DARK?b.a:(b.a*0.85))+')';ctx.beginPath();ctx.arc(b.x,b.y,b.r,0,6.283);ctx.fill();}"
                + "}"
                + "function drawHexLive(){"
                + "ctx.fillStyle=DARK?'#090C14':'#F2F5FB';ctx.fillRect(0,0,W,H);"
                + "var R=30,dx=R*1.5,dy=R*1.732;"
                + "for(var col=0;col*dx<W+R*2;col++){for(var row=0;row*dy<H+R*2;row++){var cx=col*dx,cy=row*dy+(col%2?dy*0.5:0);var d=Math.hypot(cx-W*0.5,cy-H*0.5);var wave=0.5+0.5*Math.sin(d*0.015-t*0.055);var al=(DARK?0.05:0.06)+wave*(DARK?0.22:0.15);ctx.strokeStyle='rgba('+c1[0]+','+c1[1]+','+c1[2]+','+al+')';ctx.lineWidth=1.2;ctx.beginPath();for(var k=0;k<6;k++){var a=k*1.0472;var px=cx+Math.cos(a)*(R-2),py=cy+Math.sin(a)*(R-2);if(k===0)ctx.moveTo(px,py);else ctx.lineTo(px,py);}ctx.closePath();ctx.stroke();}}"
                + "}"
                + "function drawTunnel(){"
                + "ctx.fillStyle=DARK?'rgba(6,8,16,0.34)':'rgba(241,245,252,0.34)';ctx.fillRect(0,0,W,H);"
                + "var cx=W*0.5,cy=H*0.5,fov=Math.min(W,H)*0.48;"
                + "for(var i=0;i<tun.length;i++){var s=tun[i];var oz=s.z;s.z-=0.022;if(s.z<=0.06){s.x=(Math.random()-0.5)*2;s.y=(Math.random()-0.5)*2;s.z=1.9;oz=s.z;}var x1=cx+s.x/oz*fov,y1=cy+s.y/oz*fov,x2=cx+s.x/s.z*fov,y2=cy+s.y/s.z*fov;var al=Math.min(1,(1.9-s.z)/1.4);var rgb=i%2?c1:c2;ctx.strokeStyle='rgba('+rgb[0]+','+rgb[1]+','+rgb[2]+','+(al*(DARK?0.85:0.65))+')';ctx.lineWidth=0.8+al*1.9;ctx.beginPath();ctx.moveTo(x1,y1);ctx.lineTo(x2,y2);ctx.stroke();}"
                + "}"
                + "function drawConfetti(){"
                + "ctx.fillStyle=DARK?'#111118':'#FAF9FC';ctx.fillRect(0,0,W,H);"
                + "for(var i=0;i<conf.length;i++){var p=conf[i];p.x+=p.vx+Math.sin(t*0.03+i)*0.4;p.y+=p.vy;p.a+=p.va;if(p.y>H+16){p.y=-16;p.x=Math.random()*W;}ctx.save();ctx.translate(p.x,p.y);ctx.rotate(p.a);ctx.globalAlpha=DARK?0.62:0.55;ctx.fillStyle=p.c;ctx.fillRect(-p.w*0.5,-p.h*0.5,p.w,p.h);ctx.restore();}"
                + "}"
                + "function drawEmber(){"
                + "ctx.fillStyle=DARK?'#120907':'#FFF5EE';ctx.fillRect(0,0,W,H);"
                + "var g=ctx.createLinearGradient(0,H,0,H*0.35);g.addColorStop(0,'rgba(234,88,12,'+(DARK?'0.26':'0.14')+')');g.addColorStop(1,'transparent');ctx.fillStyle=g;ctx.fillRect(0,0,W,H);"
                + "for(var i=0;i<emb.length;i++){var e=emb[i];e.sw+=0.03;e.y-=e.vy;e.x+=Math.sin(e.sw)*0.55;if(e.y<-10){e.y=H+10;e.x=Math.random()*W;}var rr=255,gg=Math.round(90+e.warm*125),bb=Math.round(15+e.warm*35);ctx.fillStyle='rgba('+rr+','+gg+','+bb+','+e.a+')';ctx.beginPath();ctx.arc(e.x,e.y,e.r,0,6.283);ctx.fill();}"
                + "}"
                + "function drawRadar(){"
                + "ctx.fillStyle=DARK?'#061012':'#EFF7F5';ctx.fillRect(0,0,W,H);"
                + "var cx=W*0.5,cy=H*0.5,R=Math.min(W,H)*0.44;"
                + "for(var k=1;k<=4;k++){ctx.strokeStyle='rgba('+c1[0]+','+c1[1]+','+c1[2]+','+(DARK?'0.22':'0.18')+')';ctx.lineWidth=1;ctx.beginPath();ctx.arc(cx,cy,R*k*0.25,0,6.283);ctx.stroke();}"
                + "ctx.beginPath();ctx.moveTo(cx-R,cy);ctx.lineTo(cx+R,cy);ctx.moveTo(cx,cy-R);ctx.lineTo(cx,cy+R);ctx.stroke();"
                + "var ang=t*0.024;"
                + "for(var s=0;s<18;s++){var a0=ang-s*0.045;ctx.strokeStyle='rgba('+c1[0]+','+c1[1]+','+c1[2]+','+((1-s/18)*(DARK?0.24:0.14))+')';ctx.lineWidth=4;ctx.beginPath();ctx.moveTo(cx,cy);ctx.lineTo(cx+Math.cos(a0)*R,cy+Math.sin(a0)*R);ctx.stroke();}"
                + "for(var i=0;i<blips.length;i++){var b=blips[i];var diff=((ang-b.ang)%6.283+6.283)%6.283;var al=diff<1.6?(1-diff/1.6):0.08;ctx.fillStyle='rgba('+c2[0]+','+c2[1]+','+c2[2]+','+al+')';ctx.beginPath();ctx.arc(cx+Math.cos(b.ang)*R*b.rad,cy+Math.sin(b.ang)*R*b.rad,3.6,0,6.283);ctx.fill();}"
                + "}"
                + "function drawNetGrid(){"
                + "ctx.fillStyle=DARK?'#0B0718':'#F3EFFC';ctx.fillRect(0,0,W,H);"
                + "var hy=H*0.52;"
                + "var sg=ctx.createRadialGradient(W*0.5,hy,10,W*0.5,hy,Math.min(W,H)*0.36);sg.addColorStop(0,'rgba('+c2[0]+','+c2[1]+','+c2[2]+','+(DARK?'0.38':'0.22')+')');sg.addColorStop(1,'transparent');ctx.fillStyle=sg;ctx.fillRect(0,0,W,hy+40);"
                + "ctx.strokeStyle='rgba('+c1[0]+','+c1[1]+','+c1[2]+','+(DARK?'0.38':'0.26')+')';ctx.lineWidth=1.1;"
                + "for(var x=-10;x<=10;x++){ctx.beginPath();ctx.moveTo(W*0.5+x*24,hy);ctx.lineTo(W*0.5+x*165,H);ctx.stroke();}"
                + "var off=(t*0.015)%1;for(var r=0;r<12;r++){var f=(r+off)/12;var y=hy+f*f*(H-hy);ctx.beginPath();ctx.moveTo(0,y);ctx.lineTo(W,y);ctx.stroke();}"
                + "}"
                + "function drawEqualizer(){"
                + "ctx.fillStyle=DARK?'#0C0E18':'#F2F4FB';ctx.fillRect(0,0,W,H);"
                + "var n=36,bw=W/n;"
                + "for(var i=0;i<n;i++){var v=0.2+0.8*Math.abs(Math.sin(t*0.045+i*0.32)*Math.cos(t*0.025+i*0.18));var bh=v*H*0.55;var x=i*bw+bw*0.22,y=H-bh;var g=ctx.createLinearGradient(0,y,0,H);g.addColorStop(0,'rgba('+c2[0]+','+c2[1]+','+c2[2]+','+(DARK?'0.52':'0.34')+')');g.addColorStop(1,'rgba('+c1[0]+','+c1[1]+','+c1[2]+','+(DARK?'0.14':'0.10')+')');ctx.fillStyle=g;ctx.fillRect(x,y,Math.max(4,bw*0.56),bh);}"
                + "}"
                + "if(MODE==='matrix'){ctx.fillStyle=DARK?'#050A08':'#F0F8F4';ctx.fillRect(0,0,W,H);}"
                + "if(MODE==='tunnel'){ctx.fillStyle=DARK?'#060810':'#F1F5FC';ctx.fillRect(0,0,W,H);}"
                + "function tick(){if(t%15===0)rsz(false);t++;"
                + "if(MODE==='nebula')drawNebula();"
                + "else if(MODE==='rain')drawRain();"
                + "else if(MODE==='particles')drawParticles();"
                + "else if(MODE==='matrix')drawMatrix();"
                + "else if(MODE==='sakura')drawSakura();"
                + "else if(MODE==='aurora_live')drawAurora();"
                + "else if(MODE==='ocean_live')drawOcean();"
                + "else if(MODE==='snow')drawSnow();"
                + "else if(MODE==='fireflies')drawFireflies();"
                + "else if(MODE==='bubbles')drawBubbles();"
                + "else if(MODE==='meteors')drawMeteors();"
                + "else if(MODE==='bokeh')drawBokeh();"
                + "else if(MODE==='hex_live')drawHexLive();"
                + "else if(MODE==='tunnel')drawTunnel();"
                + "else if(MODE==='confetti')drawConfetti();"
                + "else if(MODE==='ember')drawEmber();"
                + "else if(MODE==='radar')drawRadar();"
                + "else if(MODE==='net_grid')drawNetGrid();"
                + "else if(MODE==='equalizer')drawEqualizer();"
                + "else drawStars();"
                + "requestAnimationFrame(tick);}"
                + "tick();"
                + "})();";
        }

        private static string GetCursorWallpaperScript(string curId, string canvasId, string accent, string accent2, bool dark)
        {
            string id = string.IsNullOrEmpty(curId) ? "cur_spotlight" : curId.ToLowerInvariant();
            JavaScriptSerializer js = new JavaScriptSerializer();
            return "(function(){"
                + "var cv=document.getElementById(" + js.Serialize(canvasId) + ");if(!cv)return;"
                + "var ctx=cv.getContext('2d');if(!ctx)return;"
                + "var MODE=" + js.Serialize(id) + ",AC=" + js.Serialize(accent) + ",AC2=" + js.Serialize(accent2) + ",DARK=" + (dark ? "true" : "false") + ";"
                + "var W=0,H=0,DPR=Math.min(window.devicePixelRatio||1,2),t=0,active=false,ready=false;"
                + "var mx=0,my=0,sx=0,sy=0,pmx=0,pmy=0,vx=0,vy=0;"
                + "function getSz(){if(cv.id==='liveWpCanvas'){var dw=document.documentElement?document.documentElement.clientWidth:0,dh=document.documentElement?document.documentElement.clientHeight:0;return {w:Math.max(100,dw||window.innerWidth||100),h:Math.max(100,dh||window.innerHeight||100)};}var r=cv.parentNode?cv.parentNode.getBoundingClientRect():{width:window.innerWidth,height:window.innerHeight};return {w:Math.max(100,r.width||window.innerWidth||100),h:Math.max(100,r.height||window.innerHeight||100)};}"
                + "function rsz(force){var s=getSz(),nd=Math.min(window.devicePixelRatio||1,2);var changed=force||Math.abs(s.w-W)>2||Math.abs(s.h-H)>2||nd!==DPR;if(!changed)return;var reInit=ready&&(Math.abs(s.w-W)>16||Math.abs(s.h-H)>16);W=s.w;H=s.h;DPR=nd;cv.width=Math.round(W*DPR);cv.height=Math.round(H*DPR);ctx.setTransform(DPR,0,0,DPR,0,0);if(!active){mx=sx=pmx=W*0.5;my=sy=pmy=H*0.5;}if(reInit)init();}"
                + "window.addEventListener('resize',function(){rsz(false);});"
                + "window.addEventListener('load',function(){rsz(false);});"
                + "if(window.ResizeObserver){try{new ResizeObserver(function(){rsz(false);}).observe(cv.parentNode||document.documentElement);}catch(e){}}"
                + "function hexRgb(h){h=(h||'#0F766E').replace('#','');if(h.length===3)h=h[0]+h[0]+h[1]+h[1]+h[2]+h[2];var n=parseInt(h,16);return [(n>>16)&255,(n>>8)&255,n&255];}"
                + "var c1=hexRgb(AC),c2=hexRgb(AC2);"
                + "var trail=[],ripples=[],sparks=[],bubbles=[],gridMap={},dots=[],pts=[],orbs=[],petals=[],orbiter=[];"
                + "function init(){"
                + "dots=[];var st=44;for(var x=22;x<W;x+=st)for(var y=22;y<H;y+=st)dots.push({ox:x,oy:y,x:x,y:y,vx:0,vy:0});"
                + "pts=[];for(var i=0;i<62;i++)pts.push({x:Math.random()*W,y:Math.random()*H,vx:(Math.random()-0.5)*0.6,vy:(Math.random()-0.5)*0.6,r:1.5+Math.random()*2});"
                + "orbs=[];for(var i=0;i<22;i++)orbs.push({x:Math.random()*W,y:Math.random()*H,r:8+Math.random()*36,z:0.2+Math.random()*0.9,c:i%2?c1:c2});"
                + "petals=[];for(var i=0;i<40;i++)petals.push({x:Math.random()*W,y:Math.random()*H,vx:0.2+Math.random()*0.5,vy:0.4+Math.random()*0.7,r:5+Math.random()*7,a:Math.random()*6.28,va:(Math.random()-0.5)*0.04});"
                + "orbiter=[];for(var i=0;i<18;i++){var rad=45+Math.random()*135,an=Math.random()*6.283;orbiter.push({a:an,r:rad,sp:0.015+Math.random()*0.028,sz:2.2+Math.random()*3.2,c:i%2?c1:c2});}"
                + "}"
                + "rsz(true);init();ready=true;"
                + "function onMove(cx,cy){var r=cv.getBoundingClientRect();var nx=cx-r.left,ny=cy-r.top;if(nx<-80||ny<-80||nx>W+80||ny>H+80)return;active=true;pmx=mx;pmy=my;mx=nx;my=ny;vx=mx-pmx;vy=my-pmy;"
                + "if(MODE==='cur_trail'||MODE==='cur_vortex'){trail.push({x:mx,y:my,life:1});if(trail.length>38)trail.shift();}"
                + "if(MODE==='cur_ripples'&&Math.hypot(vx,vy)>3&&ripples.length<24)ripples.push({x:mx,y:my,r:8,a:0.65});"
                + "if(MODE==='cur_sparks'){var cnt=Math.min(5,1+Math.floor(Math.hypot(vx,vy)/8));for(var i=0;i<cnt&&sparks.length<120;i++)sparks.push({x:mx,y:my,vx:(Math.random()-0.5)*4.2+vx*0.18,vy:(Math.random()-0.5)*4.2+vy*0.18,life:1,r:1.6+Math.random()*2.5});}"
                + "if(MODE==='cur_bubbles'&&Math.random()<0.42&&bubbles.length<45)bubbles.push({x:mx+(Math.random()-0.5)*16,y:my+(Math.random()-0.5)*16,r:6+Math.random()*18,vy:0.6+Math.random()*1.4,life:1});"
                + "if(MODE==='cur_glowgrid'){var s=48,dx=mx-pmx,dy=my-pmy,dist=Math.hypot(dx,dy),steps=Math.max(1,Math.min(20,Math.ceil(dist/16)));for(var stp=0;stp<=steps;stp++){var px=pmx+dx*(stp/steps),py=pmy+dy*(stp/steps);gridMap[Math.floor(px/s)+','+Math.floor(py/s)]=1;}}"
                + "}"
                + "document.addEventListener('mousemove',function(e){onMove(e.clientX,e.clientY);});"
                + "document.addEventListener('mousedown',function(e){var r=cv.getBoundingClientRect();var x=e.clientX-r.left,y=e.clientY-r.top;ripples.push({x:x,y:y,r:10,a:0.85});for(var i=0;i<10&&sparks.length<120;i++){var a=Math.random()*6.283,sp=1.5+Math.random()*4;sparks.push({x:x,y:y,vx:Math.cos(a)*sp,vy:Math.sin(a)*sp,life:1,r:2+Math.random()*2});}});"
                + "function bg(c){ctx.fillStyle=c;ctx.fillRect(0,0,W,H);}"
                + "function dSpotlight(){bg(DARK?'#090A12':'#EFF3F9');var st=36;ctx.fillStyle=DARK?'rgba(255,255,255,0.06)':'rgba(15,23,42,0.08)';for(var x=18;x<W;x+=st)for(var y=18;y<H;y+=st){var dd=Math.hypot(x-sx,y-sy);if(dd<260){var f=1-dd/260;ctx.fillStyle='rgba('+c1[0]+','+c1[1]+','+c1[2]+','+(0.12+f*0.72)+')';ctx.beginPath();ctx.arc(x,y,1.5+f*2.6,0,6.283);ctx.fill();}else{ctx.fillStyle=DARK?'rgba(255,255,255,0.05)':'rgba(15,23,42,0.06)';ctx.fillRect(x-1,y-1,2,2);}}var g=ctx.createRadialGradient(sx,sy,0,sx,sy,260);g.addColorStop(0,'rgba('+c1[0]+','+c1[1]+','+c1[2]+','+(DARK?'0.28':'0.16')+')');g.addColorStop(1,'transparent');ctx.fillStyle=g;ctx.fillRect(0,0,W,H);}"
                + "function dRepel(){bg(DARK?'#0C0D16':'#F2F5FA');for(var i=0;i<dots.length;i++){var o=dots[i];var dx=o.x-sx,dy=o.y-sy,d=Math.hypot(dx,dy);if(d<155&&d>1){var f=(155-d)/155;o.vx+=dx/d*f*1.8;o.vy+=dy/d*f*1.8;}o.vx+=(o.ox-o.x)*0.08;o.vy+=(o.oy-o.y)*0.08;o.vx*=0.82;o.vy*=0.82;o.x+=o.vx;o.y+=o.vy;var disp=Math.min(1,Math.hypot(o.x-o.ox,o.y-o.oy)/45);ctx.fillStyle='rgba('+(Math.round(c1[0]+(c2[0]-c1[0])*disp))+','+(Math.round(c1[1]+(c2[1]-c1[1])*disp))+','+(Math.round(c1[2]+(c2[2]-c1[2])*disp))+','+(0.28+disp*0.65)+')';ctx.beginPath();ctx.arc(o.x,o.y,2.2+disp*2.6,0,6.283);ctx.fill();}}"
                + "function dAttract(){bg(DARK?'#0B0B14':'#F3F4F9');for(var i=0;i<pts.length;i++){var p=pts[i];var dx=sx-p.x,dy=sy-p.y,d=Math.hypot(dx,dy)||1;if(d<280){p.vx+=dx/d*0.22;p.vy+=dy/d*0.22;}p.vx*=0.95;p.vy*=0.95;p.x+=p.vx;p.y+=p.vy;if(p.x<0||p.x>W)p.vx*=-1;if(p.y<0||p.y>H)p.vy*=-1;var al=d<280?0.35+(1-d/280)*0.6:0.25;ctx.fillStyle='rgba('+c1[0]+','+c1[1]+','+c1[2]+','+al+')';ctx.beginPath();ctx.arc(p.x,p.y,p.r+(d<180?1.2:0),0,6.283);ctx.fill();}}"
                + "function dTrail(){ctx.fillStyle=DARK?'rgba(10,11,18,0.22)':'rgba(244,246,251,0.22)';ctx.fillRect(0,0,W,H);for(var i=1;i<trail.length;i++){var a=trail[i-1],b=trail[i];b.life-=0.026;var al=Math.max(0,b.life);ctx.strokeStyle='rgba('+c1[0]+','+c1[1]+','+c1[2]+','+al+')';ctx.lineWidth=1+al*11;ctx.lineCap='round';ctx.beginPath();ctx.moveTo(a.x,a.y);ctx.lineTo(b.x,b.y);ctx.stroke();}trail=trail.filter(function(p){return p.life>0;});var g=ctx.createRadialGradient(sx,sy,0,sx,sy,42);g.addColorStop(0,'rgba('+c2[0]+','+c2[1]+','+c2[2]+',0.55)');g.addColorStop(1,'transparent');ctx.fillStyle=g;ctx.beginPath();ctx.arc(sx,sy,42,0,6.283);ctx.fill();}"
                + "function dRipples(){bg(DARK?'#08101C':'#EBF4FC');if(!active&&t%42===0)ripples.push({x:sx,y:sy,r:8,a:0.6});for(var i=ripples.length-1;i>=0;i--){var r=ripples[i];r.r+=2.6;r.a-=0.012;if(r.a<=0){ripples.splice(i,1);continue;}ctx.strokeStyle='rgba('+c1[0]+','+c1[1]+','+c1[2]+','+r.a+')';ctx.lineWidth=2;ctx.beginPath();ctx.arc(r.x,r.y,r.r,0,6.283);ctx.stroke();}}"
                + "function dConstellation(){bg(DARK?'#080A14':'#EEF2FA');for(var i=0;i<pts.length;i++){var p=pts[i];p.x+=p.vx;p.y+=p.vy;if(p.x<0||p.x>W)p.vx*=-1;if(p.y<0||p.y>H)p.vy*=-1;var d=Math.hypot(p.x-sx,p.y-sy);if(d<195){ctx.strokeStyle='rgba('+c1[0]+','+c1[1]+','+c1[2]+','+(1-d/195)*0.65+')';ctx.lineWidth=1.2;ctx.beginPath();ctx.moveTo(p.x,p.y);ctx.lineTo(sx,sy);ctx.stroke();}ctx.fillStyle='rgba('+c2[0]+','+c2[1]+','+c2[2]+',0.78)';ctx.beginPath();ctx.arc(p.x,p.y,p.r,0,6.283);ctx.fill();}}"
                + "function dParallax(){bg(DARK?'#0A0B16':'#F0F3FA');var ox=(sx-W*0.5)*0.08,oy=(sy-H*0.5)*0.08;for(var i=0;i<orbs.length;i++){var o=orbs[i];var px=(o.x-ox*o.z+W*2)%W,py=(o.y-oy*o.z+H*2)%H;var g=ctx.createRadialGradient(px,py,0,px,py,o.r*2.2);g.addColorStop(0,'rgba('+o.c[0]+','+o.c[1]+','+o.c[2]+','+(0.16+o.z*0.18)+')');g.addColorStop(1,'transparent');ctx.fillStyle=g;ctx.beginPath();ctx.arc(px,py,o.r*2.2,0,6.283);ctx.fill();}}"
                + "function dTiltGrid(){bg(DARK?'#090B14':'#F1F4FA');var ox=(sx-W*0.5)/W,oy=(sy-H*0.5)/H;ctx.strokeStyle='rgba('+c1[0]+','+c1[1]+','+c1[2]+','+(DARK?'0.22':'0.16')+')';ctx.lineWidth=1;var nx=Math.ceil(W/140)+3,ny=Math.ceil(H/120)+3;for(var i=-nx;i<=nx;i++){var bx=W*0.5+i*75;ctx.beginPath();ctx.moveTo(bx-ox*140,0);ctx.lineTo(bx+ox*140,H);ctx.stroke();}for(var j=-ny;j<=ny;j++){var by=H*0.5+j*65;ctx.beginPath();ctx.moveTo(0,by-oy*120);ctx.lineTo(W,by+oy*120);ctx.stroke();}}"
                + "function dSparks(){bg(DARK?'#100909':'#FDF4F0');for(var i=sparks.length-1;i>=0;i--){var s=sparks[i];s.x+=s.vx;s.y+=s.vy;s.vy+=0.08;s.life-=0.022;if(s.life<=0){sparks.splice(i,1);continue;}ctx.fillStyle='rgba(255,'+Math.round(120+s.life*120)+',40,'+s.life+')';ctx.beginPath();ctx.arc(s.x,s.y,s.r*s.life,0,6.283);ctx.fill();}if(!active&&t%4===0)sparks.push({x:sx,y:sy,vx:(Math.random()-0.5)*3,vy:(Math.random()-0.5)*3,life:1,r:2.2});}"
                + "function dBubbles(){bg(DARK?'#071422':'#EDF6FF');if(!active&&t%10===0&&bubbles.length<40)bubbles.push({x:sx+(Math.random()-0.5)*20,y:sy,r:8+Math.random()*16,vy:0.9+Math.random()*1.1,life:1});for(var i=bubbles.length-1;i>=0;i--){var b=bubbles[i];b.y-=b.vy;b.x+=Math.sin(t*0.05+i)*0.4;b.life-=0.008;if(b.life<=0){bubbles.splice(i,1);continue;}ctx.strokeStyle='rgba('+c1[0]+','+c1[1]+','+c1[2]+','+(b.life*0.55)+')';ctx.fillStyle='rgba('+c2[0]+','+c2[1]+','+c2[2]+','+(b.life*0.18)+')';ctx.lineWidth=1.5;ctx.beginPath();ctx.arc(b.x,b.y,b.r,0,6.283);ctx.fill();ctx.stroke();}}"
                + "function dGravity(){bg(DARK?'#070912':'#EFF3FA');var g=ctx.createRadialGradient(sx,sy,0,sx,sy,85);g.addColorStop(0,'rgba('+c1[0]+','+c1[1]+','+c1[2]+',0.42)');g.addColorStop(1,'transparent');ctx.fillStyle=g;ctx.beginPath();ctx.arc(sx,sy,85,0,6.283);ctx.fill();for(var i=0;i<orbiter.length;i++){var o=orbiter[i];o.a+=o.sp;var ox=sx+Math.cos(o.a)*o.r,oy=sy+Math.sin(o.a)*o.r*0.72;ctx.fillStyle='rgba('+o.c[0]+','+o.c[1]+','+o.c[2]+',0.85)';ctx.beginPath();ctx.arc(ox,oy,o.sz,0,6.283);ctx.fill();}}"
                + "function dLens(){bg(DARK?'#0B0C16':'#F2F4FA');var st=48;for(var x=24;x<W;x+=st)for(var y=24;y<H;y+=st){var d=Math.hypot(x-sx,y-sy);var f=Math.max(0,1-d/220);var r=2.4+f*11;ctx.strokeStyle='rgba('+c1[0]+','+c1[1]+','+c1[2]+','+(0.16+f*0.65)+')';ctx.lineWidth=1.4;ctx.beginPath();ctx.arc(x,y,r,0,6.283);ctx.stroke();}}"
                + "function dCompass(){bg(DARK?'#0A0D14':'#F1F5FA');var st=54;ctx.lineCap='round';for(var x=27;x<W;x+=st)for(var y=27;y<H;y+=st){var a=Math.atan2(sy-y,sx-x),d=Math.hypot(sx-x,sy-y),f=Math.max(0,1-d/320);ctx.strokeStyle='rgba('+c1[0]+','+c1[1]+','+c1[2]+','+(0.22+f*0.7)+')';ctx.lineWidth=1.6+f*1.4;ctx.beginPath();ctx.moveTo(x-Math.cos(a)*11,y-Math.sin(a)*11);ctx.lineTo(x+Math.cos(a)*13,y+Math.sin(a)*13);ctx.stroke();}}"
                + "function dWave(){bg(DARK?'#080C18':'#EFF4FC');for(var row=0;row<12;row++){var by=H*(0.08+row*0.075);ctx.strokeStyle='rgba('+(row%2?c2[0]:c1[0])+','+(row%2?c2[1]:c1[1])+','+(row%2?c2[2]:c1[2])+','+(DARK?'0.38':'0.26')+')';ctx.lineWidth=1.8;ctx.beginPath();for(var x=0;x<=W;x+=20){var d=Math.hypot(x-sx,by-sy);var pull=Math.exp(-d*d/18000)*(sy-by)*0.42;var y=by+pull+Math.sin(x*0.01+t*0.03+row)*4;if(x===0)ctx.moveTo(x,y);else ctx.lineTo(x,y);}ctx.stroke();}}"
                + "function dGlowGrid(){bg(DARK?'#0A0B12':'#F2F4F9');var s=48;if(active){var gx=Math.floor(mx/s),gy=Math.floor(my/s);gridMap[gx+','+gy]=1;}else{var ax=Math.floor(sx/s),ay=Math.floor(sy/s);gridMap[ax+','+ay]=1;}Object.keys(gridMap).forEach(function(k){gridMap[k]-=0.014;if(gridMap[k]<=0){delete gridMap[k];return;}var ps=k.split(',');var x=parseInt(ps[0],10)*s,y=parseInt(ps[1],10)*s;ctx.fillStyle='rgba('+c1[0]+','+c1[1]+','+c1[2]+','+(gridMap[k]*(DARK?0.45:0.28))+')';ctx.fillRect(x+2,y+2,s-4,s-4);});ctx.strokeStyle=DARK?'rgba(255,255,255,0.035)':'rgba(15,23,42,0.045)';ctx.lineWidth=1;for(var x=0;x<W;x+=s){ctx.beginPath();ctx.moveTo(x,0);ctx.lineTo(x,H);ctx.stroke();}for(var y=0;y<H;y+=s){ctx.beginPath();ctx.moveTo(0,y);ctx.lineTo(W,y);ctx.stroke();}}"
                + "function dPetals(){bg(DARK?'#18121B':'#FFF5F7');for(var i=0;i<petals.length;i++){var p=petals[i];var dx=p.x-sx,dy=p.y-sy,d=Math.hypot(dx,dy);if(d<150&&d>1){p.vx+=dx/d*0.25;p.vy+=dy/d*0.25;}p.vx*=0.98;p.vy*=0.98;p.x+=p.vx+0.35;p.y+=p.vy+0.6;p.a+=p.va;if(p.y>H+20){p.y=-20;p.x=Math.random()*W;}if(p.x>W+20)p.x=-20;if(p.x<-20)p.x=W+20;ctx.save();ctx.translate(p.x,p.y);ctx.rotate(p.a);ctx.fillStyle=DARK?'rgba(244,114,182,0.62)':'rgba(236,72,153,0.48)';ctx.beginPath();ctx.ellipse(0,0,p.r,p.r*0.58,0,0,6.283);ctx.fill();ctx.restore();}}"
                + "function dVortex(){ctx.fillStyle=DARK?'rgba(8,9,18,0.22)':'rgba(242,245,252,0.22)';ctx.fillRect(0,0,W,H);for(var i=0;i<6;i++){var a=t*0.045+i*1.0472,rad=22+i*16+Math.sin(t*0.05+i)*8;var x=sx+Math.cos(a)*rad,y=sy+Math.sin(a)*rad;ctx.strokeStyle='rgba('+(i%2?c2[0]:c1[0])+','+(i%2?c2[1]:c1[1])+','+(i%2?c2[2]:c1[2])+',0.55)';ctx.lineWidth=3;ctx.beginPath();ctx.arc(sx,sy,rad,a,a+1.3);ctx.stroke();ctx.fillStyle='#fff';ctx.beginPath();ctx.arc(x,y,2.2,0,6.283);ctx.fill();}}"
                + "function dAurora(){bg(DARK?'#080912':'#F0F4FA');var g1=ctx.createRadialGradient(sx,sy,0,sx,sy,Math.max(W,H)*0.48);g1.addColorStop(0,'rgba('+c1[0]+','+c1[1]+','+c1[2]+','+(DARK?'0.42':'0.26')+')');g1.addColorStop(0.55,'rgba('+c2[0]+','+c2[1]+','+c2[2]+','+(DARK?'0.18':'0.12')+')');g1.addColorStop(1,'transparent');ctx.fillStyle=g1;ctx.fillRect(0,0,W,H);}"
                + "function dCrosshair(){bg(DARK?'#090C12':'#F1F5F9');ctx.strokeStyle='rgba('+c1[0]+','+c1[1]+','+c1[2]+','+(DARK?'0.32':'0.26')+')';ctx.lineWidth=1.2;ctx.setLineDash([6,6]);ctx.beginPath();ctx.moveTo(sx,0);ctx.lineTo(sx,H);ctx.moveTo(0,sy);ctx.lineTo(W,sy);ctx.stroke();ctx.setLineDash([]);ctx.strokeStyle='rgba('+c2[0]+','+c2[1]+','+c2[2]+',0.75)';ctx.lineWidth=1.8;ctx.beginPath();ctx.arc(sx,sy,24,0,6.283);ctx.stroke();ctx.fillStyle='rgba('+c1[0]+','+c1[1]+','+c1[2]+',0.85)';ctx.font='11px Consolas,monospace';ctx.fillText(Math.round(sx)+', '+Math.round(sy),sx+32,sy-10);}"
                + "function dPrism(){bg(DARK?'#0B0A14':'#F3F2FA');var ang=Math.atan2(sy-H*0.5,sx-W*0.5);for(var k=0;k<6;k++){ctx.save();ctx.translate(sx,sy);ctx.rotate(ang+t*0.01*(k%2?1:-1)+k*0.25);var sz=28+k*36;ctx.strokeStyle='rgba('+(k%2?c2[0]:c1[0])+','+(k%2?c2[1]:c1[1])+','+(k%2?c2[2]:c1[2])+','+(0.55-k*0.07)+')';ctx.lineWidth=2;ctx.beginPath();for(var s=0;s<6;s++){var a=s*1.0472;var px=Math.cos(a)*sz,py=Math.sin(a)*sz;if(s===0)ctx.moveTo(px,py);else ctx.lineTo(px,py);}ctx.closePath();ctx.stroke();ctx.restore();}}"
                + "function tick(){if(t%15===0)rsz(false);t++;if(!active){mx=W*0.5+Math.sin(t*0.014)*W*0.24;my=H*0.5+Math.cos(t*0.019)*H*0.20;}sx+=(mx-sx)*0.16;sy+=(my-sy)*0.16;"
                + "if(MODE==='cur_repel')dRepel();"
                + "else if(MODE==='cur_attract')dAttract();"
                + "else if(MODE==='cur_trail')dTrail();"
                + "else if(MODE==='cur_ripples')dRipples();"
                + "else if(MODE==='cur_constellation')dConstellation();"
                + "else if(MODE==='cur_parallax')dParallax();"
                + "else if(MODE==='cur_tiltgrid')dTiltGrid();"
                + "else if(MODE==='cur_sparks')dSparks();"
                + "else if(MODE==='cur_bubbles')dBubbles();"
                + "else if(MODE==='cur_gravity')dGravity();"
                + "else if(MODE==='cur_lens')dLens();"
                + "else if(MODE==='cur_compass')dCompass();"
                + "else if(MODE==='cur_wave')dWave();"
                + "else if(MODE==='cur_glowgrid')dGlowGrid();"
                + "else if(MODE==='cur_petals')dPetals();"
                + "else if(MODE==='cur_vortex')dVortex();"
                + "else if(MODE==='cur_aurora')dAurora();"
                + "else if(MODE==='cur_crosshair')dCrosshair();"
                + "else if(MODE==='cur_prism')dPrism();"
                + "else dSpotlight();"
                + "requestAnimationFrame(tick);}"
                + "tick();"
                + "})();";
        }

        private static string GetSeasonWallpaperScript(string seasonId, string canvasId, string accent, string accent2, bool dark)
        {
            return SeasonWallpapers.GetCanvasScript(seasonId, canvasId, dark);
        }

        private static string GetHomeBgCss(string bgStyle, string accent, string accent2, bool dark, string wpDataUri, int wpDim, string wpFit)
        {
            if (bgStyle == "live" || bgStyle == "cursor" || bgStyle == "season")
                return "background-image:none";
            if (bgStyle == "image" && !string.IsNullOrEmpty(wpDataUri))
                return "background-image:none";
            if (bgStyle == "aurora")
                return "background-image:radial-gradient(circle at 18% 22%,color-mix(in srgb," + accent + " " + (dark ? "38%" : "24%") + ",transparent),transparent 46%),radial-gradient(circle at 82% 26%,color-mix(in srgb," + accent2 + " " + (dark ? "32%" : "20%") + ",transparent),transparent 44%),radial-gradient(circle at 52% 86%,rgba(236,72,153," + (dark ? "0.22" : "0.13") + "),transparent 48%)";
            if (bgStyle == "sunset")
                return "background-image:radial-gradient(circle at 20% 88%,color-mix(in srgb," + accent + " " + (dark ? "44%" : "28%") + ",transparent),transparent 52%),radial-gradient(circle at 82% 76%,color-mix(in srgb," + accent2 + " " + (dark ? "40%" : "26%") + ",transparent),transparent 50%),linear-gradient(180deg,transparent 0%,color-mix(in srgb," + accent + " " + (dark ? "14%" : "8%") + ",transparent) 100%)";
            if (bgStyle == "mesh")
                return "background-image:radial-gradient(at 0% 0%,color-mix(in srgb," + accent + " " + (dark ? "34%" : "22%") + ",transparent) 0px,transparent 50%),radial-gradient(at 100% 0%,color-mix(in srgb," + accent2 + " " + (dark ? "28%" : "18%") + ",transparent) 0px,transparent 48%),radial-gradient(at 100% 100%,color-mix(in srgb," + accent + " " + (dark ? "26%" : "16%") + ",transparent) 0px,transparent 50%),radial-gradient(at 0% 100%,rgba(56,189,248," + (dark ? "0.20" : "0.14") + ") 0px,transparent 50%)";
            if (bgStyle == "dots")
                return "background-image:radial-gradient(" + (dark ? "rgba(255,255,255,0.11)" : "rgba(15,23,42,0.12)") + " 1.3px,transparent 1.3px);background-size:22px 22px";
            if (bgStyle == "grid")
                return "background-image:linear-gradient(" + (dark ? "rgba(255,255,255,0.055)" : "rgba(15,23,42,0.06)") + " 1px,transparent 1px),linear-gradient(90deg," + (dark ? "rgba(255,255,255,0.055)" : "rgba(15,23,42,0.06)") + " 1px,transparent 1px);background-size:34px 34px";
            if (bgStyle == "waves")
                return "background-image:repeating-radial-gradient(circle at 50% 110%,transparent 0,transparent 26px,color-mix(in srgb," + accent + " " + (dark ? "15%" : "11%") + ",transparent) 27px,transparent 29px)";
            if (bgStyle == "solid")
                return "background-image:none";
            if (bgStyle == "spotlight")
                return "background-image:radial-gradient(ellipse 65% 50% at 50% -6%,color-mix(in srgb," + accent + " " + (dark ? "44%" : "28%") + ",transparent),transparent 72%),radial-gradient(ellipse 80% 45% at 50% 105%,rgba(0,0,0," + (dark ? "0.45" : "0.06") + "),transparent 65%)";
            if (bgStyle == "horizon")
                return "background-image:linear-gradient(180deg,transparent 0%,color-mix(in srgb," + accent + " " + (dark ? "18%" : "10%") + ",transparent) 48%,color-mix(in srgb," + accent2 + " " + (dark ? "34%" : "20%") + ",transparent) 52%,transparent 76%)";
            if (bgStyle == "diagonal")
                return "background-image:linear-gradient(135deg,color-mix(in srgb," + accent + " " + (dark ? "34%" : "20%") + ",transparent) 0%,transparent 48%,color-mix(in srgb," + accent2 + " " + (dark ? "30%" : "18%") + ",transparent) 100%)";
            if (bgStyle == "rings")
                return "background-image:repeating-radial-gradient(circle at 50% 50%,transparent 0,transparent 56px,color-mix(in srgb," + accent + " " + (dark ? "13%" : "10%") + ",transparent) 57px,transparent 59px)";
            if (bgStyle == "blueprint")
                return "background-image:linear-gradient(" + (dark ? "rgba(96,165,250,0.12)" : "rgba(37,99,235,0.10)") + " 1px,transparent 1px),linear-gradient(90deg," + (dark ? "rgba(96,165,250,0.12)" : "rgba(37,99,235,0.10)") + " 1px,transparent 1px),linear-gradient(" + (dark ? "rgba(96,165,250,0.05)" : "rgba(37,99,235,0.04)") + " 1px,transparent 1px),linear-gradient(90deg," + (dark ? "rgba(96,165,250,0.05)" : "rgba(37,99,235,0.04)") + " 1px,transparent 1px);background-size:80px 80px,80px 80px,16px 16px,16px 16px";
            if (bgStyle == "stripes")
                return "background-image:repeating-linear-gradient(-45deg,transparent 0,transparent 18px,color-mix(in srgb," + accent + " " + (dark ? "10%" : "7%") + ",transparent) 18px,color-mix(in srgb," + accent + " " + (dark ? "10%" : "7%") + ",transparent) 32px)";
            if (bgStyle == "hex")
                return "background-image:linear-gradient(30deg," + (dark ? "rgba(255,255,255,0.055)" : "rgba(15,23,42,0.06)") + " 12%,transparent 12.5%,transparent 87%," + (dark ? "rgba(255,255,255,0.055)" : "rgba(15,23,42,0.06)") + " 87.5%),linear-gradient(150deg," + (dark ? "rgba(255,255,255,0.055)" : "rgba(15,23,42,0.06)") + " 12%,transparent 12.5%,transparent 87%," + (dark ? "rgba(255,255,255,0.055)" : "rgba(15,23,42,0.06)") + " 87.5%),linear-gradient(60deg,color-mix(in srgb," + accent + " " + (dark ? "10%" : "7%") + ",transparent) 25%,transparent 25.5%,transparent 75%,color-mix(in srgb," + accent + " " + (dark ? "10%" : "7%") + ",transparent) 75%);background-size:40px 70px";
            if (bgStyle == "cosmos")
                return "background-image:radial-gradient(rgba(255,255,255," + (dark ? "0.42" : "0.18") + ") 1px,transparent 1.2px),radial-gradient(circle at 75% 22%,rgba(124,58,237," + (dark ? "0.34" : "0.18") + "),transparent 48%),radial-gradient(circle at 22% 78%,rgba(14,165,233," + (dark ? "0.28" : "0.15") + "),transparent 52%);background-size:54px 54px,100% 100%,100% 100%";
            if (bgStyle == "emerald")
                return "background-image:radial-gradient(circle at 18% 18%,rgba(16,185,129," + (dark ? "0.34" : "0.22") + "),transparent 52%),radial-gradient(circle at 84% 82%,rgba(13,148,136," + (dark ? "0.30" : "0.18") + "),transparent 54%),linear-gradient(160deg,rgba(6,78,59," + (dark ? "0.32" : "0.08") + "),transparent)";
            if (bgStyle == "crimson")
                return "background-image:radial-gradient(circle at 82% 16%,rgba(225,29,72," + (dark ? "0.34" : "0.20") + "),transparent 50%),radial-gradient(circle at 16% 86%,rgba(244,63,94," + (dark ? "0.24" : "0.14") + "),transparent 52%),linear-gradient(145deg,rgba(136,19,55," + (dark ? "0.24" : "0.06") + "),transparent)";
            if (bgStyle == "ocean")
                return "background-image:radial-gradient(circle at 50% 0%,rgba(56,189,248," + (dark ? "0.30" : "0.20") + "),transparent 55%),radial-gradient(circle at 15% 88%,rgba(37,99,235," + (dark ? "0.30" : "0.16") + "),transparent 52%),linear-gradient(180deg,rgba(8,47,73," + (dark ? "0.36" : "0.08") + "),transparent)";
            if (bgStyle == "paper")
                return "background-image:linear-gradient(180deg," + (dark ? "rgba(255,255,255,0.05)" : "rgba(255,255,255,0.65)") + " 0%,transparent 35%),radial-gradient(" + (dark ? "rgba(255,255,255,0.045)" : "rgba(15,23,42,0.045)") + " 1px,transparent 1px);background-size:100% 100%,10px 10px";
            return "background-image:radial-gradient(circle at 50% 18%,color-mix(in srgb," + accent + " " + (dark ? "18%" : "11%") + ",transparent),transparent 54%)";
        }

        public static string RenderHomeHtml(AppSettings cfg, List<PinnedItem> pinned, List<SuggestItem> recent, UserProfile profile)
        {
            bool dark = cfg != null && cfg.IsDark;
            string accent = (cfg != null ? cfg.Accent : "#0F766E");
            string accent2 = (cfg != null ? cfg.EffectiveAccent2 : accent);
            string customBg = (cfg != null ? AppSettings.CleanHex(cfg.CustomBgHex) : "");
            string bg = !string.IsNullOrEmpty(customBg) ? customBg : (dark ? "#1C1D20" : "#F8FAFC");
            string cardBg = dark ? "#292A2D" : "#FFFFFF";
            string border = dark ? "#3C4043" : "#E5E7EB";
            string fg = dark ? "#E8EAED" : "#202124";
            string muted = dark ? "#9AA0A6" : "#64748B";
            string hover = dark ? "#35363A" : "#F1F5F9";
            string myUsername = (profile != null && !string.IsNullOrEmpty(profile.Username)) ? profile.Username : "";
            string myLogin = (profile != null && !string.IsNullOrEmpty(profile.Login)) ? profile.Login : "";
            string myLoginJs = new JavaScriptSerializer().Serialize(myLogin);
            string myUsernameJs = new JavaScriptSerializer().Serialize(myUsername);
            string myAvatarJs = new JavaScriptSerializer().Serialize(AuthService.BuildSmallAvatarDataUri(profile)).Replace("</", "<\\/");
            long nextUserChangeMs = AuthService.GetUsernameNextChangeMs(profile);
            DateTime hostNow = DateTime.Now;
            string initClockStr = hostNow.ToString("HH:mm");
            string initDateStr = hostNow.ToString("dddd, d MMMM", System.Globalization.CultureInfo.GetCultureInfo("ru-RU"));
            string hostTimeInitJs = hostNow.Year + "," + (hostNow.Month - 1) + "," + hostNow.Day + "," + hostNow.Hour + "," + hostNow.Minute + "," + hostNow.Second + "," + hostNow.Millisecond;

            // Снимок истории прямо в HTML — 0 мс показ подсказок без ожидания IPC!
            List<Dictionary<string, string>> histJsonList = new List<Dictionary<string, string>>();
            if (recent != null)
            {
                for (int i = 0; i < recent.Count && i < 40; i++)
                {
                    Dictionary<string, string> hd = new Dictionary<string, string>();
                    hd["kind"] = recent[i].Kind ?? "search";
                    hd["label"] = recent[i].Label ?? "";
                    hd["sub"] = recent[i].SubText ?? "";
                    hd["target"] = recent[i].Target ?? "";
                    histJsonList.Add(hd);
                }
            }
            string localHistJson = new JavaScriptSerializer().Serialize(histJsonList).Replace("</", "<\\/");
            string acctKey = (profile != null) ? (!string.IsNullOrEmpty(profile.Email) ? profile.Email : profile.Username) : "";
            string chatsJson = ChatStore.LoadJson(acctKey).Replace("</", "<\\/");
            string homeSitesJson = HomeShortcutsStore.LoadJson().Replace("</", "<\\/");

            string bgStyle = (cfg != null && !string.IsNullOrEmpty(cfg.HomeBgStyle)) ? cfg.HomeBgStyle : "glow";
            string liveWp = (cfg != null && !string.IsNullOrEmpty(cfg.LiveWallpaper)) ? cfg.LiveWallpaper : "stars";
            string curWp = (cfg != null && !string.IsNullOrEmpty(cfg.CursorWallpaper)) ? cfg.CursorWallpaper : "cur_spotlight";
            string seasonWp = (cfg != null && !string.IsNullOrEmpty(cfg.SeasonWallpaper)) ? cfg.SeasonWallpaper : "s_win_lv_01";
            bool seasonIsStatic = (bgStyle == "season" && SeasonWallpapers.IsStatic(seasonWp));
            string liveHomeJs = (bgStyle == "live")
                ? ("<script>" + GetLiveWallpaperScript(liveWp, "liveWpCanvas", accent, accent2, dark) + "</script>")
                : ((bgStyle == "cursor")
                    ? ("<script>" + GetCursorWallpaperScript(curWp, "liveWpCanvas", accent, accent2, dark) + "</script>")
                    : ((bgStyle == "season" && !seasonIsStatic)
                        ? ("<script>" + GetSeasonWallpaperScript(seasonWp, "liveWpCanvas", accent, accent2, dark) + "</script>")
                        : ""));
            int wpDim = cfg != null ? cfg.WallpaperDim : 45;
            int wpBlur = cfg != null ? cfg.WallpaperBlur : 0;
            string wpFit = (cfg != null && !string.IsNullOrEmpty(cfg.WallpaperFit)) ? cfg.WallpaperFit : "cover";
            bool bgAnim = cfg == null || cfg.HomeBgAnimate;
            bool vignette = cfg != null && cfg.HomeVignette;
            bool glass = cfg == null || cfg.GlassCards;
            int cardOp = cfg != null ? cfg.HomeCardOpacity : 100;
            string shDepth = (cfg != null && !string.IsNullOrEmpty(cfg.ShadowDepth)) ? cfg.ShadowDepth : "soft";
            bool animOn = cfg == null || cfg.EnableAnimations;
            string fontFam = (cfg != null && !string.IsNullOrEmpty(cfg.FontFamily)) ? cfg.FontFamily : "Segoe UI";
            int fontScale = cfg != null ? cfg.FontScale : 100;
            string density = (cfg != null && !string.IsNullOrEmpty(cfg.UiDensity)) ? cfg.UiDensity : "normal";
            int addrRad = cfg != null ? cfg.AddressRadius : 18;
            string searchRadCss = addrRad == 4 ? "6px" : (addrRad == 10 ? "14px" : "24px");
            string searchBtnRadCss = addrRad == 4 ? "4px" : (addrRad == 10 ? "10px" : "18px");

            string clockStyle = (cfg != null && !string.IsNullOrEmpty(cfg.ClockStyle)) ? cfg.ClockStyle : "large";
            string clockFont = (cfg != null && !string.IsNullOrEmpty(cfg.ClockFont)) ? cfg.ClockFont : "same";
            bool showDate = cfg == null || cfg.ShowClockDate;
            bool showGreeting = cfg != null && cfg.HomeGreeting;
            string greetText = showGreeting ? BuildGreetingText(myUsername, hostNow) : "";
            bool showLogo = cfg == null || cfg.ShowHomeLogo;
            string customTitle = (cfg != null && !string.IsNullOrEmpty(cfg.HomeCustomTitle)) ? cfg.HomeCustomTitle : "";
            string brandHtml = string.IsNullOrEmpty(customTitle)
                ? ("Terra<span class=\"b-acc\">Lume</span>")
                : ("<span class=\"b-acc\">" + Esc(customTitle) + "</span>");
            string searchPh = (cfg != null && !string.IsNullOrEmpty(cfg.HomeSearchPlaceholder)) ? cfg.HomeSearchPlaceholder : "Поиск в TerraLume или адрес сайта";

            string scShape = (cfg != null && !string.IsNullOrEmpty(cfg.ShortcutShape)) ? cfg.ShortcutShape : "rounded";
            string scSize = (cfg != null && !string.IsNullOrEmpty(cfg.ShortcutSize)) ? cfg.ShortcutSize : "md";
            bool scLabels = cfg == null || cfg.ShortcutLabels;
            string playerPos = (cfg != null && !string.IsNullOrEmpty(cfg.HomePlayerPos)) ? cfg.HomePlayerPos : "bottom";
            string videoCorner = (cfg != null && !string.IsNullOrEmpty(cfg.HomeVideoCorner)) ? cfg.HomeVideoCorner : "center";
            if (videoCorner != "center" && videoCorner != "tl" && videoCorner != "tr" && videoCorner != "bl" && videoCorner != "br")
                videoCorner = "center";

            bool showPlayer = cfg == null || cfg.ShowHomePlayer;
            bool showShortcuts = cfg == null || cfg.ShowHomeShortcuts;
            bool showChats = cfg == null || cfg.ShowHomeChats;

            string wpDataUri = (bgStyle == "image") ? AppSettings.LoadWallpaperDataUri() : "";
            bool hasWp = (bgStyle == "image" && !string.IsNullOrEmpty(wpDataUri));
            string bgLayerCss = seasonIsStatic
                ? SeasonWallpapers.GetStaticCss(seasonWp, dark)
                : GetHomeBgCss(bgStyle, accent, accent2, dark, wpDataUri, wpDim, wpFit);
            double dimAlpha = Math.Max(0.0, Math.Min(0.85, wpDim / 100.0));
            string dimStr = dimAlpha.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
            string wpSizeCss = wpFit == "contain" ? "contain" : (wpFit == "tile" ? "auto" : "cover");
            string wpRepeatCss = wpFit == "tile" ? "repeat" : "no-repeat";
            string wpLayerHtml = hasWp
                ? ("<div class=\"wp-layer\" style=\"background-image:url('" + wpDataUri + "');background-size:" + wpSizeCss + ";background-repeat:" + wpRepeatCss + (wpBlur > 0 ? (";filter:blur(" + wpBlur + "px);transform:scale(1.06)") : "") + "\"></div><div class=\"wp-dim\" style=\"background:rgba(0,0,0," + dimStr + ")\"></div>")
                : ((bgStyle == "live" || bgStyle == "cursor" || (bgStyle == "season" && !seasonIsStatic))
                    ? "<canvas class=\"wp-layer\" id=\"liveWpCanvas\"></canvas>"
                    : ("<div class=\"wp-layer bg-fx" + (bgAnim && animOn && (bgStyle == "aurora" || bgStyle == "glow" || bgStyle == "sunset" || bgStyle == "mesh") ? " anim" : "") + "\" style=\"" + bgLayerCss + "\"></div>"));
            string vigHtml = vignette ? "<div class=\"vig-layer\"></div>" : "";

            string clkSizeCss = clockStyle == "compact" ? "34px" : (clockStyle == "minimal" ? "26px" : "52px");
            string clkWeightCss = clockFont == "bold" ? "700" : (clockFont == "thin" ? "200" : "300");
            string clkFamCss = clockFont == "mono" ? "Consolas,monospace" : (clockFont == "serif" ? "Georgia,serif" : "inherit");
            string clkHideCss = (clockStyle == "hidden" ? ".clock,.date{display:none}" : "") + (!showDate ? ".date{display:none}" : "");
            string clkPosCss = ".clk-wrap{margin-bottom:22px}";
            string homeVisCss = (!showPlayer ? ".tl-player,.pl-pop{display:none!important}" : "")
                + (!showShortcuts ? "#hsWrap{display:none!important}" : "")
                + (!showChats ? "#chatFab{display:none!important}" : "")
                + (!showLogo ? ".brand{display:none!important}" : "");
            string padBotCss = showPlayer ? "104px" : "64px";
            bool clkSeconds = (clockStyle == "seconds");
            if (clkSeconds) initClockStr = hostNow.ToString("HH:mm:ss");
            string clkColorCss = hasWp ? "#FFFFFF" : fg;
            string dtColorCss = hasWp ? "rgba(255,255,255,0.88)" : muted;
            string fontCss = "\"" + Esc(fontFam) + "\",\"Segoe UI\",system-ui,sans-serif";
            string scaleZoom = (fontScale / 100.0).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);

            string cardBgEff = glass ? ("color-mix(in srgb," + cardBg + " " + cardOp + "%,transparent)") : cardBg;
            string glassBlurCss = glass ? "backdrop-filter:blur(14px);-webkit-backdrop-filter:blur(14px);" : "";
            string shadowMain = shDepth == "none" ? "none" : (shDepth == "deep" ? "0 16px 40px rgba(0,0,0," + (dark ? "0.52" : "0.18") + ")" : "0 6px 20px rgba(0,0,0," + (dark ? "0.28" : "0.07") + ")");
            string shadowTile = shDepth == "none" ? "none" : (shDepth == "deep" ? "0 10px 24px rgba(0,0,0," + (dark ? "0.45" : "0.14") + ")" : "0 3px 10px rgba(0,0,0," + (dark ? "0.26" : "0.05") + ")");

            string scIcSize = scSize == "sm" ? "38px" : (scSize == "lg" ? "58px" : "46px");
            string scTileW = scSize == "sm" ? "82px" : (scSize == "lg" ? "112px" : "96px");
            string scRad = scShape == "circle" ? "50%" : (scShape == "square" ? "6px" : (scShape == "pill" ? "26px" : "14px"));
            string scGap = density == "compact" ? "8px" : (density == "spacious" ? "18px" : "12px");
            string shellMaxW = density == "compact" ? "560px" : (density == "spacious" ? "760px" : "660px");
            string searchH = density == "compact" ? "44px" : (density == "spacious" ? "54px" : "48px");

            string plPosCss = playerPos == "bottom-right"
                ? ".tl-player{left:auto;right:18px;bottom:16px;transform:none;width:min(410px,calc(100vw - 36px))}.tl-player.show{transform:none}"
                : (playerPos == "top-left"
                    ? ".tl-player{left:18px;bottom:auto;top:16px;transform:none;width:min(410px,calc(100vw - 36px))}.tl-player.show{transform:none}"
                    : "");
            string vidCornerJson = "'" + videoCorner + "'";
            string noAnimCss = animOn ? "" : "*,*::before,*::after{animation:none!important;transition:none!important}";

            return "<!DOCTYPE html><html lang=\"ru\"><head><meta charset=\"utf-8\">"
                + "<meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">"
                + "<title>Главная</title>"
                + "<style>"
                + "*{box-sizing:border-box;margin:0;padding:0}"
                + "html,body{min-height:100vh;background:" + bg + ";color:" + fg + ";font-family:" + fontCss + "}"
                + "body{position:relative;display:flex;flex-direction:column;align-items:center;justify-content:center;padding:32px 24px " + padBotCss + ";overflow-x:hidden}"
                + ".wp-layer{position:fixed;inset:0;width:100%;height:100%;z-index:0;background-position:center;pointer-events:none}"
                + ".wp-layer.bg-fx.anim{animation:tlBgDrift 16s ease-in-out infinite alternate}"
                + "@keyframes tlBgDrift{0%{transform:scale(1) translate3d(0,0,0)}100%{transform:scale(1.06) translate3d(-1.2%,1.2%,0)}}"
                + ".wp-dim{position:fixed;inset:0;z-index:0;pointer-events:none}"
                + ".vig-layer{position:fixed;inset:0;z-index:1;pointer-events:none;background:radial-gradient(circle at center,transparent 48%,rgba(0,0,0," + (dark ? "0.52" : "0.22") + ") 100%)}"
                + ".shell{position:relative;z-index:4;width:100%;max-width:" + shellMaxW + ";zoom:" + scaleZoom + ";text-align:center;animation:tlIn .32s cubic-bezier(.22,1,.36,1)}"
                + "@keyframes tlIn{from{opacity:0;transform:translateY(8px)}to{opacity:1;transform:translateY(0)}}"
                + clkPosCss
                + ".greet{font-size:14.5px;font-weight:500;color:" + dtColorCss + ";margin-bottom:6px;letter-spacing:0.1px}"
                + ".clock{font-size:" + clkSizeCss + ";font-weight:" + clkWeightCss + ";font-family:" + clkFamCss + ";letter-spacing:-1.5px;color:" + clkColorCss + ";line-height:1;font-variant-numeric:tabular-nums}" + (hasWp ? ".clock,.date,.greet,.brand{text-shadow:0 2px 16px rgba(0,0,0,0.48)}" : "")
                + ".date{font-size:13.5px;color:" + dtColorCss + ";margin-top:6px;text-transform:capitalize}"
                + ".brand{font-size:34px;font-weight:700;letter-spacing:-0.8px;margin-bottom:20px" + (hasWp ? ";color:#FFFFFF" : "") + "}"
                + ".brand .b-acc{background:linear-gradient(120deg," + accent + "," + accent2 + ");-webkit-background-clip:text;-webkit-text-fill-color:transparent;background-clip:text;color:" + accent + "}"
                + clkHideCss + homeVisCss
                + ".search-box{position:relative;margin-bottom:24px;z-index:20}"
                + ".search-in{width:100%;height:" + searchH + ";border-radius:" + searchRadCss + ";border:1px solid " + border + ";background:" + cardBgEff + ";" + glassBlurCss + "color:" + fg + ";font-family:inherit;font-size:15.5px;padding:0 88px 0 22px;outline:none;box-shadow:" + shadowMain + ";transition:border-color .16s,box-shadow .16s}"
                + ".search-in:focus{border-color:" + accent + ";box-shadow:" + shadowMain + ",0 0 0 3px color-mix(in srgb," + accent + " 20%,transparent)}"
                + ".search-actions{position:absolute;right:6px;top:6px;bottom:6px;display:flex;gap:4px}"
                + ".s-btn{border:none;border-radius:" + searchBtnRadCss + ";padding:0 16px;font-size:13px;font-weight:600;font-family:inherit;cursor:pointer;transition:opacity .15s,background .15s}"
                + ".s-btn.pri{background:" + accent + ";color:#FFFFFF}"
                + ".s-btn:hover{opacity:0.88}"
                + ".sug-box{position:absolute;left:0;right:0;top:calc(100% + 6px);background:" + cardBg + ";border:1px solid " + border + ";border-radius:18px;box-shadow:0 14px 36px rgba(0,0,0," + (dark ? "0.46" : "0.14") + ");overflow:hidden;text-align:left;padding:6px 0;z-index:40;opacity:0;transform:translateY(-7px) scale(0.992);transform-origin:top center;visibility:hidden;pointer-events:none;will-change:opacity,transform;transition:opacity .15s cubic-bezier(.22,1,.36,1),transform .17s cubic-bezier(.22,1,.36,1),visibility .15s}"
                + ".sug-box.open{opacity:1;transform:translateY(0) scale(1);visibility:visible;pointer-events:auto}"
                + ".sug-row{display:flex;align-items:center;gap:12px;padding:9px 18px;cursor:pointer;transition:background .1s}"
                + ".sug-row:hover,.sug-row.act{background:" + hover + "}"
                + ".sug-ic{width:16px;height:16px;flex:0 0 16px;color:" + muted + ";display:flex;align-items:center;justify-content:center}"
                + ".sug-row.act .sug-ic{color:" + accent + "}"
                + ".sug-main{flex:1;min-width:0;display:flex;align-items:baseline;gap:8px}"
                + ".sug-lbl{font-size:14px;color:" + fg + ";white-space:nowrap;overflow:hidden;text-overflow:ellipsis}"
                + ".sug-sub{font-size:12px;color:" + muted + ";white-space:nowrap;flex-shrink:0}"
                + ".sug-del{margin-left:auto;flex-shrink:0;width:24px;height:24px;border:none;border-radius:50%;background:transparent;color:" + muted + ";font-size:16px;line-height:1;display:inline-flex;align-items:center;justify-content:center;cursor:pointer;opacity:0.55;transition:opacity .12s,background .12s,color .12s}"
                + ".sug-del:hover{opacity:1;background:rgba(239,68,68,0.16);color:#F87171}"
                + ".hs-wrap{margin-top:2px;display:flex;flex-wrap:wrap;justify-content:center;gap:" + scGap + ";position:relative;z-index:5}"
                + ".hs-tile{position:relative;width:" + scTileW + ";border-radius:16px;border:1px solid transparent;background:transparent;transition:transform .16s cubic-bezier(.22,1,.36,1),background .16s,border-color .16s}"
                + ".hs-tile:hover{background:" + cardBgEff + ";" + glassBlurCss + "border-color:" + border + ";transform:translateY(-2px);box-shadow:" + shadowMain + "}"
                + ".hs-link{display:flex;flex-direction:column;align-items:center;gap:8px;padding:10px 6px;text-decoration:none;color:" + fg + "}"
                + ".hs-ic{width:" + scIcSize + ";height:" + scIcSize + ";border-radius:" + scRad + ";background:" + cardBgEff + ";" + glassBlurCss + "border:1px solid " + border + ";display:flex;align-items:center;justify-content:center;overflow:hidden;box-shadow:" + shadowTile + "}"
                + ".hs-ic img{width:24px;height:24px;object-fit:contain}"
                + ".hs-ch{font-size:17px;font-weight:700;color:" + accent + "}"
                + ".hs-t{font-size:12px;font-weight:500;max-width:calc(" + scTileW + " - 10px);white-space:nowrap;overflow:hidden;text-overflow:ellipsis;color:" + (hasWp ? "#FFFFFF" : fg) + (scLabels ? "" : ";display:none") + "}"
                + ".hs-act{position:absolute;top:4px;width:20px;height:20px;border:none;border-radius:50%;background:" + hover + ";color:" + muted + ";font-size:12px;line-height:1;cursor:pointer;opacity:0;display:flex;align-items:center;justify-content:center;transition:opacity .12s,background .12s,color .12s;z-index:2}"
                + ".hs-tile:hover .hs-act{opacity:1}"
                + ".hs-del{right:4px}"
                + ".hs-del:hover{background:#EF4444;color:#FFFFFF}"
                + ".hs-edit{left:4px;font-size:11px}"
                + ".hs-edit:hover{background:" + accent + ";color:#FFFFFF}"
                + ".hs-add{display:flex;flex-direction:column;align-items:center;gap:8px;padding:12px 6px 10px;cursor:pointer;border:none;font-family:inherit;color:" + muted + "}"
                + ".hs-add:hover{color:" + fg + "}"
                + ".hs-add-ic{width:46px;height:46px;border-radius:14px;border:1.5px dashed " + border + ";background:color-mix(in srgb," + accent + " " + (dark ? "10%" : "6%") + ",transparent);color:" + accent + ";font-size:22px;font-weight:300;display:flex;align-items:center;justify-content:center;transition:border-color .15s,background .15s}"
                + ".hs-add:hover .hs-add-ic{border-color:" + accent + ";background:color-mix(in srgb," + accent + " 18%,transparent)}"
                + ".hs-bg{position:fixed;inset:0;z-index:80;background:rgba(0,0,0," + (dark ? "0.52" : "0.24") + ");backdrop-filter:blur(3px);display:flex;align-items:center;justify-content:center;padding:16px;opacity:0;visibility:hidden;pointer-events:none;transition:opacity .2s ease,visibility .2s}"
                + ".hs-bg.open{opacity:1;visibility:visible;pointer-events:auto}"
                + ".hs-modal{width:100%;max-width:360px;background:" + cardBg + ";border:1px solid " + border + ";border-radius:20px;padding:20px;box-shadow:0 22px 54px rgba(0,0,0," + (dark ? "0.56" : "0.18") + ");text-align:left;transform:scale(0.95) translateY(6px);transition:transform .22s cubic-bezier(.22,1,.36,1)}"
                + ".hs-bg.open .hs-modal{transform:scale(1) translateY(0)}"
                + ".hs-m-title{font-size:17px;font-weight:700;color:" + fg + ";margin-bottom:14px}"
                + ".hs-lbl{display:block;font-size:12px;font-weight:600;color:" + muted + ";margin:0 0 6px}"
                + ".hs-in{width:100%;height:40px;border-radius:12px;border:1px solid " + border + ";background:" + bg + ";color:" + fg + ";font-family:inherit;font-size:13.5px;padding:0 13px;outline:none;margin-bottom:12px;transition:border-color .14s}"
                + ".hs-in:focus{border-color:" + accent + "}"
                + ".hs-err{min-height:16px;font-size:12px;color:#F87171;margin:-4px 0 10px}"
                + ".hs-btns{display:flex;justify-content:flex-end;gap:8px}"
                + ".hs-btn{height:36px;padding:0 16px;border-radius:18px;border:1px solid " + border + ";background:transparent;color:" + fg + ";font-family:inherit;font-size:13px;font-weight:600;cursor:pointer;transition:background .13s,opacity .13s}"
                + ".hs-btn:hover{background:" + hover + "}"
                + ".hs-btn.pri{border:none;background:" + accent + ";color:#FFFFFF}"
                + ".hs-btn.pri:hover{opacity:0.9;background:" + accent + "}"
                + ".tl-player{position:fixed;left:50%;bottom:16px;transform:translateX(-50%);z-index:45;width:min(760px,calc(100vw - 32px));display:flex;flex-direction:column;align-items:center;gap:10px;opacity:0;visibility:hidden;pointer-events:none;transition:opacity .2s ease,visibility .2s}"
                + ".tl-player.show{opacity:1;visibility:visible;pointer-events:auto}"
                + ".pl-stage{position:fixed;z-index:41;display:none;flex-direction:column;width:min(460px,calc(100vw - 32px));left:50%;bottom:132px;transform:translateX(-50%);opacity:0;pointer-events:none}"
                + ".pl-stage.open{display:flex}"
                + ".pl-stage.corner-tl{top:18px;left:18px;right:auto;bottom:auto;transform:none;width:min(460px,32vw);min-width:260px}"
                + ".pl-stage.corner-tr{top:18px;right:18px;left:auto;bottom:auto;transform:none;width:min(460px,32vw);min-width:260px}"
                + ".pl-stage.corner-bl{bottom:18px;left:18px;right:auto;top:auto;transform:none;width:min(460px,32vw);min-width:260px}"
                + ".pl-stage.corner-br{bottom:18px;right:18px;left:auto;top:auto;transform:none;width:min(460px,32vw);min-width:260px}"
                + ".pl-stage.dragging{transition:none!important;opacity:0.94;cursor:grabbing!important;z-index:72}"
                + ".pl-stage.snapping{transition:none!important;z-index:72}"
                + ".pl-stage.dragging .pl-stage-hdr{cursor:grabbing!important}"
                + "body.pl-dragging{user-select:none!important;cursor:grabbing!important}"
                + ".pl-zone{position:fixed;z-index:42;border-radius:16px;border:2px dashed rgba(255,255,255," + (dark ? "0.26" : "0.34") + ");background:rgba(10,12,18," + (dark ? "0.48" : "0.36") + ");backdrop-filter:blur(8px);-webkit-backdrop-filter:blur(8px);display:flex;flex-direction:column;align-items:center;justify-content:center;gap:5px;color:rgba(255,255,255,0.88);font-size:12.5px;font-weight:600;text-align:center;padding:10px;opacity:0;visibility:hidden;pointer-events:none;transition:opacity .18s ease,border-color .14s ease,background .14s ease,transform .14s ease,visibility .18s;user-select:none}"
                + ".pl-zone-ic{font-size:22px;line-height:1;opacity:0.92}"
                + ".pl-zone-tl{top:18px;left:18px;width:min(460px,32vw);min-width:260px;height:calc(max(260px,min(460px,32vw)) * 9 / 16 + 30px)}"
                + ".pl-zone-tr{top:18px;right:18px;width:min(460px,32vw);min-width:260px;height:calc(max(260px,min(460px,32vw)) * 9 / 16 + 30px)}"
                + ".pl-zone-bl{bottom:18px;left:18px;width:min(460px,32vw);min-width:260px;height:calc(max(260px,min(460px,32vw)) * 9 / 16 + 30px)}"
                + ".pl-zone-br{bottom:18px;right:18px;width:min(460px,32vw);min-width:260px;height:calc(max(260px,min(460px,32vw)) * 9 / 16 + 30px)}"
                + ".pl-zone-c{left:50%;bottom:132px;transform:translateX(-50%);width:min(460px,46vw);height:66px;flex-direction:row;gap:8px}"
                + "body.pl-dragging .pl-zone-tl,body.pl-dragging .pl-zone-tr,body.pl-dragging .pl-zone-bl,body.pl-dragging .pl-zone-br,body.pl-dragging .pl-zone-c{opacity:0.96!important;visibility:visible!important;pointer-events:auto!important}"
                + ".pl-zone.hot{opacity:1!important;border-color:" + accent + "!important;background:color-mix(in srgb," + accent + " 28%,rgba(10,12,18,0.62))!important;box-shadow:0 0 0 3px color-mix(in srgb," + accent + " 30%,transparent),0 16px 40px rgba(0,0,0,0.42);transform:scale(1.02)}"
                + ".pl-zone-c.hot{transform:translateX(-50%) scale(1.02)}"
                + "@media(max-width:1680px){.pl-stage.corner-bl,.pl-stage.corner-br,.pl-zone-bl,.pl-zone-br{bottom:132px}}"
                + ".pl-stage-hdr{height:30px;flex-shrink:0;display:flex;align-items:center;justify-content:space-between;gap:8px;padding:0 6px 0 10px;background:rgba(16,17,22,0.96);border-bottom:1px solid rgba(255,255,255,0.09);cursor:grab;user-select:none}"
                + ".pl-stage-grip{font-size:13px;color:rgba(255,255,255,0.42);letter-spacing:-1px;flex-shrink:0}"
                + ".pl-stage-lbl{font-size:11.5px;font-weight:600;color:rgba(255,255,255,0.88);white-space:nowrap;overflow:hidden;text-overflow:ellipsis;flex:1;text-align:left}"
                + ".pl-stage-lbl:hover{color:#fff}"
                + ".pl-stage-btns{display:flex;align-items:center;gap:4px;flex-shrink:0}"
                + ".pl-stage-x{width:22px;height:22px;border:none;border-radius:50%;background:rgba(255,255,255,0.10);color:#fff;font-size:12.5px;line-height:1;cursor:pointer;display:flex;align-items:center;justify-content:center;transition:background .14s}"
                + ".pl-stage-x:hover{background:rgba(255,255,255,0.24)}"
                + ".pl-stage-slot{position:relative;width:100%;aspect-ratio:16/9;background:#000;overflow:hidden}"
                + ".pl-stage-slot img{width:100%;height:100%;object-fit:contain;display:block;opacity:0.9}"
                + ".pl-bar{width:100%;display:flex;align-items:center;gap:14px;padding:12px 16px;border-radius:24px;border:1px solid " + border + ";background:color-mix(in srgb," + cardBg + " 92%,transparent);backdrop-filter:blur(14px);box-shadow:0 14px 36px rgba(0,0,0," + (dark ? "0.48" : "0.14") + ")}"
                + ".pl-disc{width:44px;height:44px;flex:0 0 44px;border-radius:12px;background:radial-gradient(circle at 35% 35%,color-mix(in srgb," + accent + " 75%,#FFFFFF)," + accent + ");color:#FFFFFF;display:flex;align-items:center;justify-content:center;font-size:18px;overflow:hidden;cursor:pointer;box-shadow:0 4px 14px color-mix(in srgb," + accent + " 38%,transparent);transition:width .18s ease,height .18s ease,flex-basis .18s ease,border-radius .18s ease}"
                + ".pl-disc.is-video{width:144px;height:81px;flex:0 0 144px;border-radius:12px;background:#000;border:1px solid rgba(255,255,255,0.20);box-shadow:0 6px 18px rgba(0,0,0,0.38)}"
                + ".pl-disc img{width:100%;height:100%;object-fit:cover;display:none}"
                + ".pl-disc.has-art img{display:block}.pl-disc.has-art span{display:none}"
                + ".pl-main{flex:1;min-width:0;display:flex;flex-direction:column;gap:4px;text-align:left}"
                + ".pl-top{display:flex;align-items:center;justify-content:space-between;gap:10px}"
                + ".pl-meta{flex:1;min-width:0;cursor:pointer}"
                + ".pl-title{font-size:13px;font-weight:700;color:" + fg + ";white-space:nowrap;overflow:hidden;text-overflow:ellipsis}"
                + ".pl-sub{font-size:11px;color:" + muted + ";white-space:nowrap;overflow:hidden;text-overflow:ellipsis}"
                + ".pl-time{font-size:11px;color:" + muted + ";white-space:nowrap;font-variant-numeric:tabular-nums}"
                + ".pl-seek{width:100%;height:4px;appearance:none;-webkit-appearance:none;background:" + border + ";border-radius:2px;outline:none;cursor:pointer;accent-color:" + accent + "}"
                + ".pl-ctrl{display:flex;align-items:center;gap:4px;flex-shrink:0}"
                + ".pl-btn{width:30px;height:30px;border:none;border-radius:50%;background:transparent;color:" + fg + ";font-size:13px;cursor:pointer;display:flex;align-items:center;justify-content:center;transition:background .13s,color .13s}"
                + ".pl-btn:hover{background:" + hover + "}"
                + ".pl-play{width:36px;height:36px;border:none;border-radius:50%;background:" + accent + ";color:#FFFFFF;font-size:14px;cursor:pointer;display:flex;align-items:center;justify-content:center;box-shadow:0 4px 12px color-mix(in srgb," + accent + " 35%,transparent);transition:transform .12s,opacity .13s}"
                + ".pl-play:hover{transform:scale(1.06);opacity:0.94}"
                + ".pl-vol{width:62px;height:4px;cursor:pointer;accent-color:" + accent + "}"
                + ".pl-x{width:24px;height:24px;border:none;border-radius:50%;background:transparent;color:" + muted + ";font-size:16px;cursor:pointer;display:flex;align-items:center;justify-content:center}"
                + ".pl-x:hover{background:" + hover + ";color:" + fg + "}"
                + plPosCss + noAnimCss + "@media(max-width:640px){.pl-vol{display:none}}"
                + ".chat-fab{position:fixed;right:20px;top:50%;transform:translateY(-50%);z-index:50;display:inline-flex;align-items:center;gap:8px;height:44px;padding:0 16px 0 14px;border-radius:22px;border:1px solid " + border + ";background:" + cardBg + ";color:" + fg + ";font-family:inherit;font-size:13.5px;font-weight:600;cursor:pointer;box-shadow:0 10px 28px rgba(0,0,0," + (dark ? "0.38" : "0.10") + ");transition:transform .22s cubic-bezier(.22,1,.36,1),border-color .16s,background .16s,opacity .2s}"
                + ".chat-fab:hover{border-color:" + accent + ";transform:translateY(-50%) translateX(-3px)}"
                + ".chat-fab svg{color:" + accent + ";flex-shrink:0}"
                + ".chat-fab.hid{opacity:0;pointer-events:none;transform:translateY(-50%) translateX(24px)}"
                + ".chat-bg{position:fixed;inset:0;z-index:55;background:rgba(0,0,0," + (dark ? "0.42" : "0.18") + ");backdrop-filter:blur(2px);opacity:0;visibility:hidden;pointer-events:none;transition:opacity .26s ease,visibility .26s}"
                + ".chat-bg.open{opacity:1;visibility:visible;pointer-events:auto}"
                + ".chat-drawer{position:fixed;top:0;right:0;bottom:0;z-index:60;width:390px;max-width:92vw;background:" + cardBg + ";border-left:1px solid " + border + ";box-shadow:-18px 0 48px rgba(0,0,0," + (dark ? "0.50" : "0.14") + ");display:flex;flex-direction:column;transform:translateX(100%);will-change:transform;transition:transform .32s cubic-bezier(.22,1,.36,1)}"
                + ".chat-drawer.open{transform:translateX(0)}"
                + ".ch-hd{height:58px;flex-shrink:0;padding:0 14px 0 16px;border-bottom:1px solid " + border + ";display:flex;align-items:center;gap:10px}"
                + ".ch-title{font-size:16px;font-weight:700;flex:1;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}"
                + ".ch-stat{font-size:11px;font-weight:600;color:" + muted + ";white-space:nowrap;display:inline-flex;align-items:center;gap:5px}"
                + ".ch-stat i{display:inline-block;width:7px;height:7px;border-radius:50%;background:#6B7280}"
                + ".ch-stat.on{color:#10B981}.ch-stat.on i{background:#10B981}"
                + ".chat-badge{display:none;min-width:19px;height:19px;padding:0 5px;border-radius:10px;background:#EF4444;color:#FFFFFF;font-size:11px;font-weight:700;line-height:1;align-items:center;justify-content:center}"
                + ".chat-badge.show{display:inline-flex}"
                + ".ch-found{display:flex;flex-direction:column;gap:4px;margin-top:6px}"
                + ".ch-found:empty{display:none}"
                + ".ch-fitem{display:flex;align-items:center;gap:8px;padding:6px 8px;border-radius:9px;background:" + cardBg + ";border:1px solid " + border + ";cursor:pointer;font-size:12.5px;transition:border-color .12s}"
                + ".ch-fitem:hover{border-color:" + accent + "}"
                + ".ch-fitem span{color:" + accent + ";font-weight:600}"
                + ".ch-icon-btn{width:32px;height:32px;flex:0 0 32px;border:none;border-radius:10px;background:transparent;color:" + muted + ";font-size:18px;cursor:pointer;display:flex;align-items:center;justify-content:center;transition:background .13s,color .13s}"
                + ".ch-icon-btn:hover{background:" + hover + ";color:" + fg + "}"
                + ".ch-new-btn{height:30px;padding:0 11px;border:none;border-radius:10px;background:" + accent + ";color:#FFFFFF;font-family:inherit;font-size:12.5px;font-weight:600;cursor:pointer;transition:opacity .14s;white-space:nowrap}"
                + ".ch-new-btn:hover{opacity:0.88}"
                + ".ch-view{flex:1;min-height:0;display:none;flex-direction:column}"
                + ".ch-view.active{display:flex}"
                + ".ch-search-wrap{padding:10px 14px;border-bottom:1px solid " + border + ";flex-shrink:0}"
                + ".ch-search{width:100%;height:36px;border-radius:12px;border:1px solid " + border + ";background:" + bg + ";color:" + fg + ";font-family:inherit;font-size:13.5px;padding:0 12px;outline:none;transition:border-color .14s}"
                + ".ch-search:focus{border-color:" + accent + "}"
                + ".ch-create{display:none;padding:10px 14px;gap:8px;border-bottom:1px solid " + border + ";flex-shrink:0;background:" + hover + ";flex-direction:column}"
                + ".ch-create.open{display:flex}"
                + ".ch-create-row{display:flex;gap:8px}"
                + ".ch-create input{flex:1;height:34px;border-radius:10px;border:1px solid " + border + ";background:" + cardBg + ";color:" + fg + ";font-family:inherit;font-size:13px;padding:0 10px;outline:none}"
                + ".ch-create input:focus{border-color:" + accent + "}"
                + ".ch-err{font-size:11.5px;color:#F87171;min-height:14px}"
                + ".ch-me{padding:8px 14px;border-bottom:1px solid " + border + ";background:" + bg + ";display:flex;align-items:center;gap:8px;flex-shrink:0;font-size:12.5px}"
                + ".ch-me-lbl{color:" + muted + ";white-space:nowrap}"
                + ".ch-me-tag{font-weight:600;color:" + accent + ";overflow:hidden;text-overflow:ellipsis;white-space:nowrap;flex:1}"
                + ".ch-me-edit{border:1px solid " + border + ";background:" + cardBg + ";color:" + fg + ";border-radius:8px;padding:3px 9px;font-family:inherit;font-size:11.5px;cursor:pointer;white-space:nowrap}"
                + ".ch-me-edit:hover{border-color:" + accent + ";color:" + accent + "}"
                + ".ch-room-meta{flex:1;min-width:0;display:flex;flex-direction:column;line-height:1.2}"
                + ".ch-room-sub{font-size:11.5px;color:" + accent + ";white-space:nowrap;overflow:hidden;text-overflow:ellipsis}"
                + ".ch-handle{font-size:11.5px;color:" + accent + ";font-weight:500;margin-left:4px}"
                + ".ch-list{flex:1;overflow-y:auto;padding:8px}"
                + ".ch-list::-webkit-scrollbar,.ch-msgs::-webkit-scrollbar{width:7px}"
                + ".ch-list::-webkit-scrollbar-thumb,.ch-msgs::-webkit-scrollbar-thumb{background:" + border + ";border-radius:4px}"
                + ".ch-row{position:relative;display:flex;align-items:center;gap:11px;padding:10px 11px;border-radius:13px;cursor:pointer;transition:background .12s;margin-bottom:2px}"
                + ".ch-row:hover{background:" + hover + "}"
                + ".ch-av{position:relative;width:38px;height:38px;flex:0 0 38px;border-radius:50%;background:color-mix(in srgb," + accent + " 20%,transparent);color:" + accent + ";font-size:15px;font-weight:700;display:flex;align-items:center;justify-content:center}"
                + ".ch-av img,.ch-me-av img,.ch-fav img,.ch-mav img{width:100%;height:100%;object-fit:cover;display:block;border-radius:50%}"
                + ".ch-od{position:absolute;right:0;bottom:0;width:11px;height:11px;border-radius:50%;background:#22C55E;border:2px solid " + cardBg + ";display:none}"
                + ".ch-av.online .ch-od{display:block}"
                + ".ch-room-sub.on{color:#22C55E;font-weight:600}"
                + ".ch-room-sub.typ{color:" + accent + ";font-weight:600}"
                + ".ch-att-btn{width:34px;height:34px;flex:0 0 34px;border:1px solid " + border + ";border-radius:50%;background:" + bg + ";color:" + muted + ";cursor:pointer;display:flex;align-items:center;justify-content:center;font-size:15px;transition:border-color .13s,color .13s}"
                + ".ch-att-btn:hover{border-color:" + accent + ";color:" + accent + "}"
                + ".ch-img-msg{max-width:224px;max-height:260px;border-radius:11px;display:block;cursor:zoom-in;object-fit:cover;margin-bottom:3px}"
                + ".ch-file-card{display:flex;align-items:center;gap:9px;padding:8px 10px;border-radius:10px;background:rgba(0,0,0,0.20);cursor:pointer;text-align:left;min-width:170px;margin-bottom:2px;transition:background .13s}"
                + ".ch-file-card:hover{background:rgba(0,0,0,0.32)}"
                + ".ch-bub.in .ch-file-card{background:" + hover + "}"
                + ".ch-file-ic{width:32px;height:32px;border-radius:8px;background:color-mix(in srgb," + accent + " 24%,transparent);color:" + accent + ";display:flex;align-items:center;justify-content:center;flex-shrink:0;font-size:15px}"
                + ".ch-bub:not(.in) .ch-file-ic{background:rgba(255,255,255,0.22);color:#fff}"
                + ".ch-file-meta{flex:1;min-width:0}"
                + ".ch-file-name{font-size:12.5px;font-weight:600;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}"
                + ".ch-file-sz{font-size:10.5px;opacity:0.78}"
                + ".ch-link{color:#93C5FD;text-decoration:underline;cursor:pointer;word-break:break-all}"
                + ".ch-bub.in .ch-link{color:" + accent + "}"
                + ".ch-lprev{margin-top:6px;padding:7px 9px;border-radius:9px;border-left:3px solid " + accent + ";background:rgba(0,0,0,0.18);cursor:pointer;text-align:left}"
                + ".ch-bub.in .ch-lprev{background:" + hover + "}"
                + ".ch-lp-d{font-size:10.5px;opacity:0.76;font-weight:600;text-transform:uppercase;letter-spacing:0.3px}"
                + ".ch-lp-t{font-size:12px;font-weight:600;margin-top:1px;line-height:1.25}"
                + ".ch-lp-s{font-size:11px;opacity:0.78;margin-top:2px;line-height:1.25;display:-webkit-box;-webkit-line-clamp:2;-webkit-box-orient:vertical;overflow:hidden}"
                + ".ch-bub-t .chk-r{color:#7DD3FC;font-weight:700}"
                + ".ch-lb{position:fixed;inset:0;z-index:9999;background:rgba(0,0,0,0.84);display:none;align-items:center;justify-content:center;flex-direction:column;gap:12px;backdrop-filter:blur(6px)}"
                + ".ch-lb.open{display:flex}"
                + ".ch-lb img{max-width:88vw;max-height:80vh;border-radius:12px;box-shadow:0 20px 60px rgba(0,0,0,0.6)}"
                + ".ch-lb-acts{display:flex;gap:10px}"
                + ".ch-lb-btn{border:none;border-radius:10px;padding:8px 16px;font-family:inherit;font-size:13px;font-weight:600;cursor:pointer;background:" + cardBg + ";color:" + fg + "}"
                + ".ch-lb-btn.pri{background:" + accent + ";color:#fff}"
                + ".ch-me-av{width:28px;height:28px;flex:0 0 28px;border-radius:50%;background:color-mix(in srgb," + accent + " 20%,transparent);color:" + accent + ";font-size:12px;font-weight:700;display:flex;align-items:center;justify-content:center;overflow:hidden;border:1.5px solid color-mix(in srgb," + accent + " 55%,transparent)}"
                + ".ch-fav{width:26px;height:26px;flex:0 0 26px;border-radius:50%;background:color-mix(in srgb," + accent + " 20%,transparent);color:" + accent + ";font-size:11px;font-weight:700;display:flex;align-items:center;justify-content:center;overflow:hidden}"
                + ".ch-mrow{display:flex;align-items:flex-end;gap:7px;width:100%;animation:chMsgIn .18s ease}"
                + ".ch-mrow.out{justify-content:flex-end}"
                + ".ch-mrow.in{justify-content:flex-start}"
                + ".ch-mav{width:24px;height:24px;flex:0 0 24px;border-radius:50%;background:color-mix(in srgb," + accent + " 18%,transparent);color:" + accent + ";font-size:10.5px;font-weight:700;display:flex;align-items:center;justify-content:center;overflow:hidden;margin-bottom:2px}"
                + ".ch-meta{flex:1;min-width:0;text-align:left}"
                + ".ch-top{display:flex;align-items:center;gap:8px}"
                + ".ch-name{flex:1;font-size:14px;font-weight:600;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}"
                + ".ch-time{font-size:11px;color:" + muted + ";flex-shrink:0}"
                + ".ch-bottom{display:flex;align-items:center;gap:8px;margin-top:2px}"
                + ".ch-prev{flex:1;min-width:0;font-size:12.5px;color:" + muted + ";white-space:nowrap;overflow:hidden;text-overflow:ellipsis}"
                + ".ch-unread{flex-shrink:0;min-width:19px;height:19px;padding:0 5px;border-radius:10px;background:#EF4444;color:#FFFFFF;font-size:11px;font-weight:700;line-height:1;display:inline-flex;align-items:center;justify-content:center;transition:opacity .12s}"
                + ".ch-row:hover .ch-unread{opacity:0}"
                + ".ch-del{position:absolute;right:8px;top:50%;transform:translateY(-50%);width:24px;height:24px;border:none;border-radius:50%;background:" + cardBg + ";color:" + muted + ";font-size:14px;cursor:pointer;opacity:0;display:flex;align-items:center;justify-content:center;transition:opacity .12s,background .12s,color .12s}"
                + ".ch-row:hover .ch-del{opacity:1}"
                + ".ch-del:hover{background:#EF4444;color:#FFFFFF}"
                + ".ch-empty{padding:44px 18px;text-align:center;color:" + muted + ";font-size:13.5px}"
                + ".ch-onboard{display:none;flex:1;padding:34px 20px;flex-direction:column;align-items:center;justify-content:center;text-align:center;gap:12px}"
                + ".ch-onboard.show{display:flex}"
                + ".ch-ob-ic{width:54px;height:54px;border-radius:18px;background:color-mix(in srgb," + accent + " 18%,transparent);color:" + accent + ";font-size:26px;font-weight:700;display:flex;align-items:center;justify-content:center}"
                + ".ch-ob-t{font-size:17px;font-weight:700;color:" + fg + "}"
                + ".ch-ob-s{font-size:12.5px;color:" + muted + ";line-height:1.45;max-width:280px}"
                + ".ch-ob-in{width:100%;max-width:280px;height:40px;border-radius:12px;border:1px solid " + border + ";background:" + bg + ";color:" + fg + ";font-family:inherit;font-size:14px;padding:0 13px;outline:none;text-align:center}"
                + ".ch-ob-in:focus{border-color:" + accent + "}"
                + ".ch-ob-btn{width:100%;max-width:280px;height:40px;border:none;border-radius:12px;background:" + accent + ";color:#FFFFFF;font-family:inherit;font-size:13.5px;font-weight:700;cursor:pointer}"
                + ".ch-ob-btn:hover{opacity:0.92}"
                + ".ch-msgs{flex:1;overflow-y:auto;padding:14px;display:flex;flex-direction:column;gap:8px;background:" + bg + "}"
                + ".ch-bub{max-width:84%;align-self:flex-end;background:" + accent + ";color:#FFFFFF;padding:8px 12px 6px;border-radius:15px 15px 4px 15px;font-size:13.5px;line-height:1.42;word-wrap:break-word;text-align:left;animation:chMsgIn .18s ease}"
                + ".ch-bub.in{align-self:flex-start;background:" + cardBg + ";color:" + fg + ";border:1px solid " + border + ";border-radius:15px 15px 15px 4px}"
                + ".ch-bub.err{background:rgba(239,68,68,0.18);color:#FCA5A5;border:1px solid rgba(239,68,68,0.45)}"
                + ".ch-room-err{display:none;padding:6px 12px;background:rgba(239,68,68,0.14);border-top:1px solid rgba(239,68,68,0.35);color:#FCA5A5;font-size:12px;text-align:center}"
                + ".ch-room-err.show{display:block}"
                + "@keyframes chMsgIn{from{opacity:0;transform:translateY(5px)}to{opacity:1;transform:translateY(0)}}"
                + ".ch-bub-t{font-size:10.5px;opacity:0.78;text-align:right;margin-top:2px}"
                + ".ch-send-bar{flex-shrink:0;display:flex;align-items:center;gap:8px;padding:10px 12px;border-top:1px solid " + border + ";background:" + cardBg + "}"
                + ".ch-msg-in{flex:1;height:38px;border-radius:19px;border:1px solid " + border + ";background:" + bg + ";color:" + fg + ";font-family:inherit;font-size:13.5px;padding:0 14px;outline:none}"
                + ".ch-msg-in:focus{border-color:" + accent + "}"
                + ".ch-send-btn{width:38px;height:38px;flex:0 0 38px;border:none;border-radius:50%;background:" + accent + ";color:#FFFFFF;cursor:pointer;display:flex;align-items:center;justify-content:center;transition:opacity .14s,transform .12s}"
                + ".ch-send-btn:hover{opacity:0.9;transform:scale(1.04)}"
                + "</style></head><body>"
                + wpLayerHtml + vigHtml
                + "<div class=\"shell\">"
                + "<div class=\"clk-wrap\">" + (showGreeting ? ("<div class=\"greet\" id=\"grt\">" + Esc(greetText) + "</div>") : "") + "<div class=\"clock\" id=\"clk\">" + Esc(initClockStr) + "</div><div class=\"date\" id=\"dt\">" + Esc(initDateStr) + "</div></div>"
                + "<div class=\"brand\">" + brandHtml + "</div>"
                + "<form class=\"search-box\" id=\"hform\" onsubmit=\"event.preventDefault();submitHome();\">"
                + "<input class=\"search-in\" id=\"hq\" type=\"text\" autofocus autocomplete=\"off\" spellcheck=\"false\" placeholder=\"" + Esc(searchPh) + "\">"
                + "<div class=\"search-actions\">"
                + "<button type=\"submit\" class=\"s-btn pri\">Найти</button>"
                + "</div>"
                + "<div class=\"sug-box\" id=\"hsug\"></div>"
                + "</form>"
                + "<div class=\"hs-wrap\" id=\"hsWrap\"></div>"
                + "</div>"
                + "<div class=\"hs-bg\" id=\"hsBg\">"
                + "<form class=\"hs-modal\" id=\"hsForm\" onsubmit=\"event.preventDefault();saveHomeSite();\">"
                + "<div class=\"hs-m-title\" id=\"hsMTitle\">Добавить сайт</div>"
                + "<label class=\"hs-lbl\" for=\"hsName\">Название (необязательно)</label>"
                + "<input class=\"hs-in\" id=\"hsName\" type=\"text\" maxlength=\"32\" autocomplete=\"off\" placeholder=\"Например, YouTube\">"
                + "<label class=\"hs-lbl\" for=\"hsUrl\">Адрес сайта</label>"
                + "<input class=\"hs-in\" id=\"hsUrl\" type=\"text\" maxlength=\"300\" autocomplete=\"off\" spellcheck=\"false\" placeholder=\"youtube.com\">"
                + "<div class=\"hs-err\" id=\"hsErr\"></div>"
                + "<div class=\"hs-btns\">"
                + "<button type=\"button\" class=\"hs-btn\" id=\"hsCancel\">Отмена</button>"
                + "<button type=\"submit\" class=\"hs-btn pri\" id=\"hsOk\">Добавить</button>"
                + "</div></form></div>"
                + "<div class=\"pl-zone pl-zone-tl\" id=\"plZoneTL\" title=\"Прикрепить видео в левый верхний угол\"><div class=\"pl-zone-ic\">↖</div><div>Левый верхний</div></div>"
                + "<div class=\"pl-zone pl-zone-tr\" id=\"plZoneTR\" title=\"Прикрепить видео в правый верхний угол\"><div class=\"pl-zone-ic\">↗</div><div>Правый верхний</div></div>"
                + "<div class=\"pl-zone pl-zone-bl\" id=\"plZoneBL\" title=\"Прикрепить видео в левый нижний угол\"><div class=\"pl-zone-ic\">↙</div><div>Левый нижний</div></div>"
                + "<div class=\"pl-zone pl-zone-br\" id=\"plZoneBR\" title=\"Прикрепить видео в правый нижний угол\"><div class=\"pl-zone-ic\">↘</div><div>Правый нижний</div></div>"
                + "<div class=\"pl-zone pl-zone-c\" id=\"plZoneC\" title=\"Вернуть видео над плеером\"><span class=\"pl-zone-ic\" style=\"font-size:18px\">⬓</span><span>Над плеером</span></div>"
                + "<div class=\"pl-stage\" id=\"plStage\">"
                + "<div class=\"pl-stage-hdr\" id=\"plStageHdr\" title=\"Перетащите видео в любой угол · Клик — открыть вкладку\"><span class=\"pl-stage-grip\">⠿</span><span class=\"pl-stage-lbl\" id=\"plStageLbl\">Видео · Открыть вкладку ↗</span><div class=\"pl-stage-btns\"><button type=\"button\" class=\"pl-stage-x\" id=\"plStagePip\" title=\"Картинка в картинке (поверх окон)\">⧉</button><button type=\"button\" class=\"pl-stage-x\" id=\"plStageTog\" title=\"Свернуть экран\">⌄</button></div></div>"
                + "<div class=\"pl-stage-slot\" id=\"plStageSlot\"><img id=\"plStageImg\" alt=\"\" referrerpolicy=\"no-referrer\"></div>"
                + "</div>"
                + "<div class=\"tl-player\" id=\"tlPlayer\">"
                + "<div class=\"pl-bar\">"
                + "<div class=\"pl-disc\" id=\"plDisc\" title=\"Показать/скрыть экран видео\"><img id=\"plArt\" alt=\"\" referrerpolicy=\"no-referrer\"><span>♪</span></div>"
                + "<div class=\"pl-main\">"
                + "<div class=\"pl-top\"><div class=\"pl-meta\" id=\"plMeta\" title=\"Открыть вкладку\"><div class=\"pl-title\" id=\"plTitle\"></div><div class=\"pl-sub\" id=\"plSub\"></div></div><span class=\"pl-time\" id=\"plTime\">00:00 / 00:00</span></div>"
                + "<input type=\"range\" class=\"pl-seek\" id=\"plSeek\" min=\"0\" max=\"1000\" value=\"0\">"
                + "</div>"
                + "<div class=\"pl-ctrl\">"
                + "<button type=\"button\" class=\"pl-btn\" id=\"plPrev\" title=\"Предыдущий\">⏮</button>"
                + "<button type=\"button\" class=\"pl-play\" id=\"plPlay\" title=\"Пуск / Пауза\">⏸</button>"
                + "<button type=\"button\" class=\"pl-btn\" id=\"plNext\" title=\"Следующий\">⏭</button>"
                + "<button type=\"button\" class=\"pl-btn\" id=\"plMute\" title=\"Звук\">🔊</button>"
                + "<input type=\"range\" class=\"pl-vol\" id=\"plVol\" min=\"0\" max=\"1\" step=\"0.02\" value=\"1\" title=\"Громкость\">"
                + "<button type=\"button\" class=\"pl-x\" id=\"plDismiss\" title=\"Скрыть плеер\">×</button>"
                + "</div></div></div>"
                + "<button type=\"button\" class=\"chat-fab\" id=\"chatFab\" title=\"Открыть чаты\">"
                + "<svg width=\"18\" height=\"18\" viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"2\" stroke-linecap=\"round\" stroke-linejoin=\"round\"><path d=\"M21 15a2 2 0 0 1-2 2H7l-4 4V5a2 2 0 0 1 2-2h14a2 2 0 0 1 2 2z\"/></svg>"
                + "<span>Чаты</span><span class=\"chat-badge\" id=\"chatBadge\"></span></button>"
                + "<div class=\"chat-bg\" id=\"chatBg\"></div>"
                + "<aside class=\"chat-drawer\" id=\"chatDrawer\" aria-label=\"Чаты\">"
                + "<div class=\"ch-view active\" id=\"chListView\">"
                + "<div class=\"ch-hd\"><span class=\"ch-title\">Чаты</span><span class=\"ch-stat\" id=\"chStat\"><i></i>связь…</span><button type=\"button\" class=\"ch-icon-btn\" id=\"chMuteBtn\" title=\"Звук уведомлений\" style=\"font-size:15px\">🔔</button><button type=\"button\" class=\"ch-icon-btn\" id=\"chClose1\" title=\"Закрыть\">×</button></div>"
                + "<div class=\"ch-me\" id=\"chMeBar\"><div class=\"ch-me-av\" id=\"chMyAv\"></div><span class=\"ch-me-lbl\">Вы:</span><span class=\"ch-me-tag\" id=\"chMyTag\">" + (string.IsNullOrEmpty(myUsername) ? "не задан" : ("@" + Esc(myUsername))) + "</span><button type=\"button\" class=\"ch-me-edit\" id=\"chEditMeBtn\">Изменить</button></div>"
                + "<div class=\"ch-create\" id=\"chMeBox\"><div class=\"ch-create-row\"><input type=\"text\" id=\"chMeIn\" placeholder=\"Ваш юзернейм (напр. alex)\" maxlength=\"24\"><button type=\"button\" class=\"ch-new-btn\" id=\"chMeSave\">Сохранить</button></div><div class=\"ch-err\" id=\"chMeErr\"></div></div>"
                + "<div class=\"ch-search-wrap\" id=\"chSearchWrap\"><input class=\"ch-search\" id=\"chSearch\" type=\"text\" autocomplete=\"off\" spellcheck=\"false\" placeholder=\"Поиск чатов или @username…\"><div class=\"ch-found\" id=\"chFound\"></div><div class=\"ch-err\" id=\"chCreateErr\"></div></div>"
                + "<div class=\"ch-onboard\" id=\"chOnboard\"><div class=\"ch-ob-ic\">@</div><div class=\"ch-ob-t\">Задайте юзернейм</div><div class=\"ch-ob-s\">Для общения в чатах придумайте уникальный @username (не должен совпадать с логином).</div><input class=\"ch-ob-in\" id=\"chObIn\" type=\"text\" maxlength=\"24\" autocomplete=\"off\" spellcheck=\"false\" placeholder=\"Например, alex_chat\"><div class=\"ch-err\" id=\"chObErr\"></div><button type=\"button\" class=\"ch-ob-btn\" id=\"chObSave\">Сохранить и начать</button></div>"
                + "<div class=\"ch-list\" id=\"chList\"></div>"
                + "</div>"
                + "<div class=\"ch-view\" id=\"chRoomView\">"
                + "<div class=\"ch-hd\"><button type=\"button\" class=\"ch-icon-btn\" id=\"chBack\" title=\"К списку чатов\">←</button><div class=\"ch-av\" id=\"chRoomAv\" style=\"width:30px;height:30px;flex:0 0 30px;font-size:13px\">Ч</div><div class=\"ch-room-meta\"><span class=\"ch-title\" id=\"chRoomTitle\" style=\"font-size:14.5px\">Чат</span><span class=\"ch-room-sub\" id=\"chRoomSub\"></span></div><button type=\"button\" class=\"ch-icon-btn\" id=\"chClose2\" title=\"Закрыть\">×</button></div>"
                + "<div class=\"ch-msgs\" id=\"chMsgs\"></div>"
                + "<div class=\"ch-room-err\" id=\"chRoomErr\"></div>"
                + "<form class=\"ch-send-bar\" id=\"chSendForm\" onsubmit=\"event.preventDefault();sendChatMsg();\">"
                + "<button type=\"button\" class=\"ch-att-btn\" id=\"chAttachBtn\" title=\"Прикрепить фото или файл\"><svg width=\"16\" height=\"16\" viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"2\" stroke-linecap=\"round\" stroke-linejoin=\"round\"><path d=\"M21.44 11.05l-9.19 9.19a6 6 0 0 1-8.49-8.49l9.19-9.19a4 4 0 0 1 5.66 5.66l-9.2 9.19a2 2 0 0 1-2.83-2.83l8.49-8.48\"/></svg></button>"
                + "<input class=\"ch-msg-in\" id=\"chMsgIn\" type=\"text\" autocomplete=\"off\" placeholder=\"Сообщение…\">"
                + "<button type=\"submit\" class=\"ch-send-btn\" title=\"Отправить\"><svg width=\"16\" height=\"16\" viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"2.2\" stroke-linecap=\"round\" stroke-linejoin=\"round\"><line x1=\"22\" y1=\"2\" x2=\"11\" y2=\"13\"/><polygon points=\"22 2 15 22 11 13 2 9 22 2\"/></svg></button>"
                + "</form></div></aside>"
                + "<div class=\"ch-lb\" id=\"chLb\"><img id=\"chLbImg\" alt=\"\"><div class=\"ch-lb-acts\"><button type=\"button\" class=\"ch-lb-btn pri\" id=\"chLbSave\">Сохранить</button><button type=\"button\" class=\"ch-lb-btn\" id=\"chLbClose\">Закрыть</button></div></div>"
                + "<script>"
                + "var RU_DAYS=['воскресенье','понедельник','вторник','среда','четверг','пятница','суббота'];"
                + "var RU_MONS=['января','февраля','марта','апреля','мая','июня','июля','августа','сентября','октября','ноября','декабря'];"
                + "var HOST_SHIFT_MS=Date.UTC(" + hostTimeInitJs + ")-Date.now();"
                + "var _lastClk='',_lastDt='';"
                + "function syncHostClock(y,mo,d,h,mi,s,ms){HOST_SHIFT_MS=Date.UTC(y,mo-1,d,h,mi,s,ms||0)-Date.now();tick();}"
                + "var CLK_SEC=" + (clkSeconds ? "true" : "false") + ";"
                + "function tick(){var now=new Date(Date.now()+HOST_SHIFT_MS);var hh=String(now.getUTCHours()).padStart(2,'0');var mm=String(now.getUTCMinutes()).padStart(2,'0');var ss=String(now.getUTCSeconds()).padStart(2,'0');var c=CLK_SEC?(hh+':'+mm+':'+ss):(hh+':'+mm);var dt=RU_DAYS[now.getUTCDay()]+', '+now.getUTCDate()+' '+RU_MONS[now.getUTCMonth()];if(c!==_lastClk){_lastClk=c;document.getElementById('clk').textContent=c;}if(dt!==_lastDt){_lastDt=dt;document.getElementById('dt').textContent=dt;}var grEl=document.getElementById('grt');if(grEl){var gh=now.getUTCHours();var gn=" + (new JavaScriptSerializer().Serialize(myUsername)) + ";var gg=(gh>=5&&gh<12)?'Доброе утро':(gh>=12&&gh<18)?'Добрый день':(gh>=18&&gh<23)?'Добрый вечер':'Доброй ночи';var gf=gn?(gg+', '+gn+'!'):(gg+'!');if(grEl.textContent!==gf)grEl.textContent=gf;}}"
                + "tick();setInterval(tick,1000);"
                + "document.addEventListener('visibilitychange',function(){if(!document.hidden)post({action:'get_host_time'});});"
                + "var hq=document.getElementById('hq'),hsug=document.getElementById('hsug'),hform=document.getElementById('hform');"
                + "var LOCAL_HIST=" + localHistJson + ";"
                + "var sugItems=[],sugIdx=-1,sugSeq=0,userTyped='';"
                + "function post(o){if(window.chrome&&window.chrome.webview){window.chrome.webview.postMessage(JSON.stringify(o));}}"
                + "function isHost(v){return v.indexOf(' ')<0&&/^[a-z0-9-]+(\\.[a-z0-9-]+)+(:\\d+)?(\\/.*)?$/i.test(v);}"
                + "function toTarget(v){if(/^https?:\\/\\//i.test(v))return v;if(isHost(v))return 'https://'+v;return 'terralume://search?q='+encodeURIComponent(v)+'&tab=web';}"
                + "function goSearch(tab){var v=hq.value.trim();if(!v)return;hideSug();if(/^https?:\\/\\//i.test(v)){location.href=v;return;}if(isHost(v)){location.href='https://'+v;return;}location.href='terralume://search?q='+encodeURIComponent(v)+'&tab='+tab;}"
                + "function submitHome(){if(sugIdx>=0&&sugItems[sugIdx]&&sugItems[sugIdx].target){var t=sugItems[sugIdx].target;hideSug();location.href=t;return;}goSearch('web');}"
                + "function hideSug(){hsug.classList.remove('open');sugIdx=-1;if(window.tlReportStage)window.tlReportStage();}"
                + "function instantLocal(v){var res=[],seen={},ql=v.toLowerCase();if(v){var u=isHost(v);res.push({kind:u?'url':'search',label:v,sub:u?'Перейти на сайт':'Поиск TerraLume',target:toTarget(v)});seen[ql]=1;}for(var i=0;i<LOCAL_HIST.length&&res.length<8;i++){var it=LOCAL_HIST[i],ll=(it.label||'').toLowerCase();if(!ql||ll.indexOf(ql)>=0||(it.target||'').toLowerCase().indexOf(ql)>=0){if(!seen[ll]){seen[ll]=1;res.push(it);}}}return res;}"
                + "function iconSvg(kind){if(kind==='history')return '<svg width=\"15\" height=\"15\" viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"2\" stroke-linecap=\"round\"><circle cx=\"12\" cy=\"12\" r=\"9\"/><path d=\"M12 7v5l3 2\"/></svg>';if(kind==='url')return '<svg width=\"15\" height=\"15\" viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"2\" stroke-linecap=\"round\"><circle cx=\"12\" cy=\"12\" r=\"9\"/><path d=\"M3 12h18M12 3a14 14 0 0 1 0 18M12 3a14 14 0 0 0 0 18\"/></svg>';return '<svg width=\"15\" height=\"15\" viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"2\" stroke-linecap=\"round\"><circle cx=\"11\" cy=\"11\" r=\"7\"/><path d=\"M20 20l-3.5-3.5\"/></svg>';}"
                + "function delSugItem(e,it,row){e.preventDefault();e.stopPropagation();var t=(it.target||'').trim();if(!t)return;post({action:'remove_recent',target:t});LOCAL_HIST=LOCAL_HIST.filter(function(h){return (h.target||'').toLowerCase()!==t.toLowerCase();});sugItems=sugItems.filter(function(x){return (x.target||'').toLowerCase()!==t.toLowerCase();});if(row&&row.parentNode)row.parentNode.removeChild(row);if(!hsug.children.length)hsug.classList.remove('open');}"
                + "function renderSug(items){sugItems=items||[];sugIdx=-1;hsug.innerHTML='';if(!sugItems.length){hsug.classList.remove('open');return;}var frag=document.createDocumentFragment();for(var i=0;i<sugItems.length;i++){(function(idx,it){var row=document.createElement('div');row.className='sug-row';row.onmousedown=function(e){e.preventDefault();hideSug();location.href=it.target;};row.onmouseenter=function(){setAct(idx,false);};var ic=document.createElement('span');ic.className='sug-ic';ic.innerHTML=iconSvg(it.kind);var m=document.createElement('div');m.className='sug-main';var l=document.createElement('span');l.className='sug-lbl';l.textContent=it.label||'';m.appendChild(l);if(it.sub){var s=document.createElement('span');s.className='sug-sub';s.textContent='— '+it.sub;m.appendChild(s);}row.appendChild(ic);row.appendChild(m);var rem=!!(it.target&&(it.sub==='Недавний поиск'||it.kind==='history'||LOCAL_HIST.some(function(h){return (h.target||'').toLowerCase()===(it.target||'').toLowerCase();})));if(rem){var del=document.createElement('button');del.type='button';del.className='sug-del';del.title='Удалить из истории';del.textContent='×';del.onmousedown=function(e){delSugItem(e,it,row);};row.appendChild(del);}frag.appendChild(row);})(i,sugItems[i]);}hsug.appendChild(frag);hsug.classList.add('open');if(window.tlReportStage)window.tlReportStage(true);}"
                + "function setAct(idx,preview){var rows=hsug.children;for(var i=0;i<rows.length;i++)rows[i].classList.toggle('act',i===idx);sugIdx=idx;if(preview){hq.value=(idx>=0&&sugItems[idx])?(sugItems[idx].label||''):userTyped;}}"
                + "function askSug(remote){var v=hq.value.trim();userTyped=hq.value;var mySeq=++sugSeq;renderSug(instantLocal(v));if(remote&&v.length>=1&&!isHost(v)){post({action:'suggest',q:v,seq:mySeq,remote:true});}else{post({action:'suggest',q:v,seq:mySeq,remote:false});}}"
                + "hq.addEventListener('input',function(){askSug(true);});"
                + "hq.addEventListener('click',function(){if(!hsug.classList.contains('open'))askSug(hq.value.trim().length>=1);});"
                + "hq.addEventListener('keydown',function(e){var open=hsug.classList.contains('open')&&sugItems.length>0;if(e.key==='ArrowDown'){e.preventDefault();if(!open){askSug(hq.value.trim().length>=1);return;}setAct((sugIdx+1)%sugItems.length,true);}else if(e.key==='ArrowUp'){if(!open)return;e.preventDefault();setAct(sugIdx<=0?-1:sugIdx-1,true);}else if(e.key==='Escape'){if(open){e.preventDefault();hideSug();hq.value=userTyped;}}});"
                + "document.addEventListener('mousedown',function(e){if(!hform.contains(e.target))hideSug();});"
                + "if(window.chrome&&window.chrome.webview){window.chrome.webview.addEventListener('message',function(e){var d=e.data;if(typeof d==='string'){try{d=JSON.parse(d);}catch(_){return;}}if(!d)return;if(d.type==='suggestions'){if(d.seq!==sugSeq)return;if(document.activeElement!==hq)return;renderSug(d.items);}else if(d.type==='host_time'){syncHostClock(d.y,d.mo,d.d,d.h,d.mi,d.s,d.ms);}else if(d.type==='username_saved'){MY_USER=d.username||'';NEXT_USER_CHANGE_MS=Number(d.nextChangeMs)||0;updateMyTag();updateMeBoxCooldown();syncChatOnboard();var err=document.getElementById('chMeErr'),oerr=document.getElementById('chObErr');if(d.error){err.textContent=d.error;if(oerr)oerr.textContent=d.error;}else{err.textContent='';if(oerr)oerr.textContent='';chMeBox.classList.remove('open');requestSync();}}else if(d.type==='my_avatar'){MY_AV=d.dataUri||'';updateMyAv();if(ACTIVE_CHAT){var acm=findChat(ACTIVE_CHAT);if(acm)renderChatMsgs(acm);}}else if(d.type==='chat_attach_payload'){if(d.body)sendChatPayload(d.body);}else if(d.type==='link_preview'){onLinkPreview(d);}else if(d.type==='chat_sync'){onChatSync(d);}else if(d.type==='chat_sent'){onChatSent(d);}else if(d.type==='chat_users'){renderFoundUsers(d.users||[]);}else if(d.type==='chat_user_check'){onUserCheck(d);}else if(d.type==='sound_state'){var mb=document.getElementById('chMuteBtn');if(mb)mb.textContent=d.enabled?'🔔':'🔕';}else if(d.type==='media_state'){onMediaState(d);}});}"
                + "var CHATS=" + chatsJson + ",ACTIVE_CHAT=null,MY_USER=" + myUsernameJs + ",MY_LOGIN=" + myLoginJs + ",MY_AV=" + myAvatarJs + ",USER_AVATARS={},USER_PRES={},LP_CACHE={},LP_ASKED={},LAST_TYPING_SENT=0,SRV_NOW_OFFSET=0,NEXT_USER_CHANGE_MS=" + nextUserChangeMs + ",SYNC_TIMER=null,INITIAL_SYNC_DONE=false,LAST_BADGE_TOTAL=-1,ONLINE_OK=false,FIND_TIMER=null,CHECK_PENDING=false;"
                + "var chatFab=document.getElementById('chatFab'),chatBg=document.getElementById('chatBg'),chatDrawer=document.getElementById('chatDrawer'),chatBadge=document.getElementById('chatBadge'),chStat=document.getElementById('chStat');"
                + "var chListView=document.getElementById('chListView'),chRoomView=document.getElementById('chRoomView'),chList=document.getElementById('chList'),chSearch=document.getElementById('chSearch');"
                + "var chCreateBox=document.getElementById('chCreateBox'),chNewName=document.getElementById('chNewName'),chCreateErr=document.getElementById('chCreateErr'),chFound=document.getElementById('chFound'),chMsgs=document.getElementById('chMsgs'),chMsgIn=document.getElementById('chMsgIn'),chRoomErr=document.getElementById('chRoomErr');"
                + "var chMeBox=document.getElementById('chMeBox'),chMeIn=document.getElementById('chMeIn'),chMeErr=document.getElementById('chMeErr'),chMyTag=document.getElementById('chMyTag');"
                + "function safeAv(s){return (typeof s==='string'&&(s.indexOf('data:image/')===0||s.indexOf('https://')===0))?s:'';}"
                + "function setAvEl(el,src,ch,isOn){if(!el)return;el.innerHTML='';var u=safeAv(src);var ltr=(ch||'Ч').replace(/^@+/,'').trim().charAt(0).toUpperCase()||'Ч';if(u){var im=document.createElement('img');im.src=u;im.alt='';im.onerror=function(){el.innerHTML='';el.textContent=ltr;if(el.classList.contains('ch-av')){var od=document.createElement('i');od.className='ch-od';el.appendChild(od);}};el.appendChild(im);}else{el.textContent=ltr;}if(el.classList.contains('ch-av')){el.classList.toggle('online',!!isOn);var dot=document.createElement('i');dot.className='ch-od';el.appendChild(dot);}}"
                + "function srvNow(){return Date.now()+SRV_NOW_OFFSET;}"
                + "function isPeerOnline(u){var k=(u||'').toLowerCase(),p=USER_PRES[k];return !!(p&&p.lastSeenMs&&(srvNow()-p.lastSeenMs)<48000);}"
                + "function isPeerTyping(u){var k=(u||'').toLowerCase(),p=USER_PRES[k],me=(MY_USER||'').toLowerCase();return !!(p&&p.typingTo&&p.typingTo.toLowerCase()===me&&p.typingAtMs&&(srvNow()-p.typingAtMs)<6500);}"
                + "function fmtLastSeen(u){if(isPeerTyping(u))return 'печатает…';if(isPeerOnline(u))return 'в сети';var k=(u||'').toLowerCase(),p=USER_PRES[k];if(!p||!p.lastSeenMs)return '';var diff=Math.max(0,srvNow()-p.lastSeenMs),mins=Math.floor(diff/60000);if(mins<2)return 'был(а) только что';if(mins<60)return 'был(а) '+mins+' мин. назад';var dt=new Date(p.lastSeenMs+HOST_SHIFT_MS);return 'был(а) в '+String(dt.getUTCHours()).padStart(2,'0')+':'+String(dt.getUTCMinutes()).padStart(2,'0');}"
                + "function updateRoomStatus(c){var sub=document.getElementById('chRoomSub');if(!sub||!c)return;var u=c.username||'';var st=u?fmtLastSeen(u):'';var typ=u&&isPeerTyping(u);var on=u&&isPeerOnline(u);sub.classList.toggle('typ',typ);sub.classList.toggle('on',on&&!typ);if(st){sub.textContent=st;sub.style.display='block';}else if(u&&c.title!==('@'+u)){sub.textContent='@'+u;sub.style.display='block';}else{sub.textContent='';sub.style.display='none';}var rav=document.getElementById('chRoomAv');if(rav)rav.classList.toggle('online',on);}"
                + "function fmtBytes(n){n=Number(n)||0;if(n<1024)return n+' Б';if(n<1048576)return Math.round(n/1024)+' КБ';return (n/1048576).toFixed(1)+' МБ';}"
                + "function msgPreviewText(tx){tx=tx||'';if(tx.indexOf('::TL_IMG::')===0)return '📷 Фото';if(tx.indexOf('::TL_FILE::')===0){var ps=tx.substring(11).split('::');return '📎 '+(ps[0]||'Файл');}return tx;}"
                + "function openLb(src){var lb=document.getElementById('chLb'),im=document.getElementById('chLbImg');if(!lb||!im)return;im.src=src;lb.classList.add('open');if(window.tlReportStage)window.tlReportStage(true);}"
                + "function closeLb(){var lb=document.getElementById('chLb');if(lb)lb.classList.remove('open');if(window.tlReportStage)window.tlReportStage(true);}"
                + "function onLinkPreview(d){if(!d||!d.url)return;LP_CACHE[d.url]=d;if(ACTIVE_CHAT){var ac=findChat(ACTIVE_CHAT);if(ac)renderChatMsgs(ac);}}"
                + "function getPeerAv(uname,fallback){var k=(uname||'').toLowerCase();return safeAv((k&&USER_AVATARS[k])||fallback||'');}"
                + "function updateMyAv(){var el=document.getElementById('chMyAv');setAvEl(el,MY_AV,MY_USER||MY_LOGIN||'T');}"
                + "function updateMyTag(){chMyTag.textContent=MY_USER?('@'+MY_USER):'не задан';updateMyAv();}"
                + "function saveChats(){post({action:'save_chats',data:JSON.stringify(CHATS)});}"
                + "function requestSync(){if(MY_USER)post({action:'sync_chats'});}"
                + "function setStat(ok){ONLINE_OK=!!ok;if(!chStat)return;chStat.classList.toggle('on',ONLINE_OK);chStat.innerHTML='<i></i>'+(ONLINE_OK?'онлайн':'оффлайн');}"
                + "function startPoll(fast){if(SYNC_TIMER)clearInterval(SYNC_TIMER);SYNC_TIMER=setInterval(requestSync,fast?2500:8000);}"
                + "function showRoomErr(txt){if(!chRoomErr)return;chRoomErr.textContent=txt||'';chRoomErr.classList.toggle('show',!!txt);}"
                + "function isIncomingMsg(ms){return !!(ms&&(ms.incoming||(ms.from&&MY_USER&&ms.from.toLowerCase()!==MY_USER.toLowerCase())));}"
                + "function maxIncomingId(c){var mx=0,ms=(c&&c.messages)||[];for(var i=0;i<ms.length;i++){var id=Number(ms[i].id)||0;if(isIncomingMsg(ms[i])&&id>mx)mx=id;}return mx;}"
                + "function unreadCountForChat(c){var lr=Number(c&&c.lastReadId)||0,cnt=0,ms=(c&&c.messages)||[];for(var i=0;i<ms.length;i++){var id=Number(ms[i].id)||0;if(isIncomingMsg(ms[i])&&id>lr)cnt++;}return cnt;}"
                + "function formatBadge(n){return n>99?'99+':String(n);}"
                + "function markChatRead(c){if(!c)return false;var mx=maxIncomingId(c);if(c.lastReadId===undefined||mx>(Number(c.lastReadId)||0)){c.lastReadId=Math.max(Number(c.lastReadId)||0,mx);return true;}return false;}"
                + "function updateUnreadBadges(){var total=0;for(var i=0;i<CHATS.length;i++)total+=unreadCountForChat(CHATS[i]);if(chatBadge){if(total>0){chatBadge.textContent=formatBadge(total);chatBadge.classList.add('show');}else{chatBadge.textContent='';chatBadge.classList.remove('show');}}if(total!==LAST_BADGE_TOTAL){LAST_BADGE_TOTAL=total;post({action:'unread_count',count:total});}}"
                + "function onChatSync(d){setStat(d.ok);if(!d.ok||!d.messages)return;if(d.nowMs)SRV_NOW_OFFSET=Number(d.nowMs)-Date.now();var umap=d.users||{};var amap=d.avatars||{};var pmap=d.presence||{};Object.keys(amap).forEach(function(k){var avv=safeAv(amap[k]);if(avv)USER_AVATARS[k.toLowerCase()]=avv;});Object.keys(pmap).forEach(function(k){USER_PRES[k.toLowerCase()]=pmap[k];});var me=(MY_USER||'').toLowerCase();var byPeer={};for(var i=0;i<d.messages.length;i++){var m=d.messages[i];var isFromMe=(m.from||'').toLowerCase()===me;var peer=(isFromMe?m.to:m.from)||'';if(!peer)continue;var pk=peer.toLowerCase();if(!byPeer[pk])byPeer[pk]=[];byPeer[pk].push({id:m.id,from:m.from,to:m.to,text:m.text,ts:m.ts,incoming:!isFromMe,sent:true,read:!!m.read});}"
                + "var changed=false;var drawerOpen=chatDrawer.classList.contains('open');Object.keys(byPeer).forEach(function(pk){var dname=umap[pk]||(''+pk);var titleNice=(dname&&dname.toLowerCase()!==pk)?dname:('@'+pk);var pav=getPeerAv(pk,'');var remote=byPeer[pk];var remoteMaxIn=0;for(var r=0;r<remote.length;r++){var rid=Number(remote[r].id)||0;if(remote[r].incoming&&rid>remoteMaxIn)remoteMaxIn=rid;}var existing=findChatByUser(pk);if(!existing){existing={id:'u_'+pk,title:titleNice,username:pk,avatar:pav,messages:remote,lastReadId:INITIAL_SYNC_DONE?0:remoteMaxIn};CHATS.push(existing);changed=true;}else{if(existing.title!==titleNice&&titleNice!=='@'+pk){existing.title=titleNice;changed=true;}if(pav&&existing.avatar!==pav){existing.avatar=pav;changed=true;}var prevMs=existing.messages||[];var prevLen=prevMs.length;var prevLast=(prevLen>0&&prevMs[prevLen-1].id)?prevMs[prevLen-1].id:0;var newLast=remote.length?remote[remote.length-1].id:0;var readDiff=false;if(prevLen===remote.length){for(var ri=0;ri<remote.length;ri++){if(!!prevMs[ri].read!==!!remote[ri].read){readDiff=true;break;}}}if(prevLen!==remote.length||prevLast!==newLast||readDiff){existing.messages=remote;changed=true;}if(existing.lastReadId===undefined){existing.lastReadId=INITIAL_SYNC_DONE?0:remoteMaxIn;changed=true;}}if(drawerOpen&&ACTIVE_CHAT===existing.id){var hadNew=markChatRead(existing);if(hadNew){changed=true;post({action:'chat_mark_read',peer:pk});}}});"
                + "INITIAL_SYNC_DONE=true;"
                + "CHATS.sort(function(a,b){var ma=a.messages||[],mb=b.messages||[];var ta=ma.length?ma[ma.length-1].ts:0,tb=mb.length?mb[mb.length-1].ts:0;return tb-ta;});"
                + "renderChatList();if(ACTIVE_CHAT){var ac=findChat(ACTIVE_CHAT);if(ac){updateRoomStatus(ac);if(changed)renderChatMsgs(ac);}}"
                + "if(changed)saveChats();updateUnreadBadges();}"
                + "function onChatSent(d){var c=findChatByUser(d.to||'');if(!d.ok){if(c&&c.messages){for(var k=c.messages.length-1;k>=0;k--){if(c.messages[k].tmpId&&c.messages[k].tmpId===d.tmpId){c.messages[k].failed=true;c.messages[k].sent=false;break;}}saveChats();if(ACTIVE_CHAT===c.id)renderChatMsgs(c);}showRoomErr(d.error||'Не удалось отправить');return;}showRoomErr('');setStat(true);if(c&&c.messages){for(var i=c.messages.length-1;i>=0;i--){if(c.messages[i].tmpId&&c.messages[i].tmpId===d.tmpId){c.messages[i].id=d.id;c.messages[i].ts=d.ts||c.messages[i].ts;c.messages[i].sent=true;delete c.messages[i].tmpId;break;}}saveChats();if(ACTIVE_CHAT===c.id)renderChatMsgs(c);}requestSync();}"
                + "function onUserCheck(d){CHECK_PENDING=false;if(!d||!d.exists){if(chCreateErr)chCreateErr.textContent=(d&&d.error)?d.error:'Пользователь не найден';return;}if(d.avatar&&d.username)USER_AVATARS[normUser(d.username)]=safeAv(d.avatar);if(chCreateErr)chCreateErr.textContent='';if(chFound)chFound.innerHTML='';openVerifiedChat(d.username,d.name,d.avatar||'');}"
                + "function openVerifiedChat(uname,dname,uav){var u=normUser(uname);var pav=getPeerAv(u,uav||'');if(pav)USER_AVATARS[u]=pav;var titleNice=(dname&&dname.toLowerCase()!==u)?dname:('@'+u);var ex=findChatByUser(u);if(chSearch)chSearch.value='';if(chFound)chFound.innerHTML='';if(chCreateErr)chCreateErr.textContent='';if(ex){if(titleNice!=='@'+u)ex.title=titleNice;if(pav)ex.avatar=pav;saveChats();renderChatList();openChatRoom(ex.id);return;}var c={id:'u_'+u,title:titleNice,username:u,avatar:pav,messages:[]};CHATS.unshift(c);saveChats();renderChatList();openChatRoom(c.id);}"
                + "function renderFoundUsers(users){if(!chFound)return;chFound.innerHTML='';var q=normUser(chSearch?chSearch.value:'');if(!q)return;for(var i=0;i<users.length;i++){(function(u){var avu=safeAv(u.avatar||'');if(avu&&u.username)USER_AVATARS[normUser(u.username)]=avu;var it=document.createElement('div');it.className='ch-fitem';var fav=document.createElement('div');fav.className='ch-fav';setAvEl(fav,avu,u.username||u.name||'U');it.appendChild(fav);var sp=document.createElement('span');sp.textContent='@'+(u.username||'').replace(/[^a-z0-9._]/gi,'');it.appendChild(sp);if(u.name&&u.name.toLowerCase()!==(u.username||'').toLowerCase()){var nm=document.createElement('b');nm.style.fontWeight='500';nm.textContent=' · '+u.name;it.appendChild(nm);}it.onclick=function(){openVerifiedChat(u.username,u.name,avu);};chFound.appendChild(it);})(users[i]);}}"
                + "function normUser(s){return (s||'').trim().replace(/^@+/,'').toLowerCase().replace(/[^a-z0-9._]/g,'');}"
                + "function isValidUser(s){return /^[a-z0-9._]{3,24}$/.test(s);}"
                + "function fmtChatTime(ts){if(!ts)return '';var d=new Date(ts),n=new Date();if(d.toDateString()===n.toDateString())return String(d.getHours()).padStart(2,'0')+':'+String(d.getMinutes()).padStart(2,'0');return String(d.getDate()).padStart(2,'0')+'.'+String(d.getMonth()+1).padStart(2,'0');}"
                + "function syncChatOnboard(){var need=!MY_USER;var ob=document.getElementById('chOnboard'),cl=document.getElementById('chList'),sw=document.getElementById('chSearchWrap'),mb=document.getElementById('chMeBar');if(ob)ob.classList.toggle('show',need);if(cl)cl.style.display=need?'none':'block';if(sw)sw.style.display=need?'none':'block';if(mb)mb.style.display=need?'none':'flex';if(need){chMeBox.classList.remove('open');setTimeout(function(){var oi=document.getElementById('chObIn');if(oi&&chatDrawer.classList.contains('open'))oi.focus();},60);}}"
                + "function openChats(){hideSug();chatDrawer.classList.add('open');chatBg.classList.add('open');chatFab.classList.add('hid');if(window.tlReportStage)window.tlReportStage(true);syncChatOnboard();if(ACTIVE_CHAT){var ac=findChat(ACTIVE_CHAT);if(ac&&markChatRead(ac))saveChats();}renderChatList();updateUnreadBadges();if(MY_USER){requestSync();startPoll(true);}}"
                + "function closeChats(){chatDrawer.classList.remove('open');chatBg.classList.remove('open');chatFab.classList.remove('hid');chMeBox.classList.remove('open');if(chFound)chFound.innerHTML='';if(chCreateErr)chCreateErr.textContent='';startPoll(false);if(window.tlReportStage)window.tlReportStage(true);}"
                + "function findChat(id){for(var i=0;i<CHATS.length;i++)if(CHATS[i].id===id)return CHATS[i];return null;}"
                + "function findChatByUser(u){for(var i=0;i<CHATS.length;i++)if(CHATS[i].username&&CHATS[i].username.toLowerCase()===u.toLowerCase())return CHATS[i];return null;}"
                + "function chatInitial(c){var s=(c.username||c.title||'Ч').replace(/^@+/,'').trim();return (s||'Ч').charAt(0).toUpperCase();}"
                + "function renderChatList(){var q=(chSearch.value||'').trim().toLowerCase().replace(/^@+/,'');chList.innerHTML='';var shown=0;var frag=document.createDocumentFragment();"
                + "for(var i=0;i<CHATS.length;i++){(function(c){var hay=((c.title||'')+' '+(c.username||'')).toLowerCase();if(q&&hay.indexOf(q)<0)return;shown++;var row=document.createElement('div');row.className='ch-row';row.onclick=function(){openChatRoom(c.id);};"
                + "var av=document.createElement('div');av.className='ch-av';setAvEl(av,getPeerAv(c.username,c.avatar||''),chatInitial(c),c.username&&isPeerOnline(c.username));"
                + "var meta=document.createElement('div');meta.className='ch-meta';var top=document.createElement('div');top.className='ch-top';"
                + "var nm=document.createElement('div');nm.className='ch-name';nm.textContent=c.title||(c.username?('@'+c.username):'Чат');if(c.username&&c.title!==('@'+c.username)){var hd=document.createElement('span');hd.className='ch-handle';hd.textContent='@'+c.username;nm.appendChild(hd);}var msgs=c.messages||[],last=msgs.length?msgs[msgs.length-1]:null;"
                + "var tm=document.createElement('span');tm.className='ch-time';tm.textContent=last?fmtChatTime(last.ts):'';top.appendChild(nm);top.appendChild(tm);"
                + "var bot=document.createElement('div');bot.className='ch-bottom';"
                + "var pv=document.createElement('div');pv.className='ch-prev';if(c.username&&isPeerTyping(c.username)){pv.textContent='печатает…';pv.style.color='" + accent + "';pv.style.fontWeight='600';}else{pv.textContent=last?msgPreviewText(last.text):'Нет сообщений';}bot.appendChild(pv);"
                + "var uc=unreadCountForChat(c);if(uc>0){var ub=document.createElement('span');ub.className='ch-unread';ub.textContent=formatBadge(uc);bot.appendChild(ub);}"
                + "meta.appendChild(top);meta.appendChild(bot);"
                + "var del=document.createElement('button');del.type='button';del.className='ch-del';del.title='Удалить чат';del.textContent='×';del.onclick=function(e){e.stopPropagation();CHATS=CHATS.filter(function(x){return x.id!==c.id;});saveChats();renderChatList();updateUnreadBadges();};"
                + "row.appendChild(av);row.appendChild(meta);row.appendChild(del);frag.appendChild(row);})(CHATS[i]);}"
                + "if(!shown){var em=document.createElement('div');em.className='ch-empty';em.textContent=CHATS.length?'Ничего не найдено':'Введите @username в поиск сверху, чтобы найти пользователя';chList.appendChild(em);}else{chList.appendChild(frag);}}"
                + "function appendRichText(parent,text){var re=/(https?:\\/\\/[^\\s<>\"']+)/gi;var parts=String(text||'').split(re);var firstUrl='';for(var pi=0;pi<parts.length;pi++){var seg=parts[pi];if(!seg)continue;if(/^https?:\\/\\//i.test(seg)){if(!firstUrl)firstUrl=seg;var al=document.createElement('a');al.className='ch-link';al.textContent=seg;al.href=seg;al.onclick=function(ev){ev.preventDefault();post({action:'open_chat_link',url:this.getAttribute('href')});};parent.appendChild(al);}else{parent.appendChild(document.createTextNode(seg));}}if(firstUrl){var lp=LP_CACHE[firstUrl];if(lp){var pc=document.createElement('div');pc.className='ch-lprev';pc.onclick=function(){post({action:'open_chat_link',url:firstUrl});};var pd=document.createElement('div');pd.className='ch-lp-d';pd.textContent=lp.domain||'';var pt=document.createElement('div');pt.className='ch-lp-t';pt.textContent=lp.title||lp.domain;pc.appendChild(pd);pc.appendChild(pt);if(lp.desc){var ps=document.createElement('div');ps.className='ch-lp-s';ps.textContent=lp.desc;pc.appendChild(ps);}parent.appendChild(pc);}else if(!LP_ASKED[firstUrl]){LP_ASKED[firstUrl]=1;post({action:'fetch_link_preview',url:firstUrl});}}}"
                + "function renderChatMsgs(c){var atBottom=(chMsgs.scrollHeight-chMsgs.scrollTop-chMsgs.clientHeight)<80;chMsgs.innerHTML='';var msgs=c.messages||[];if(!msgs.length){var em=document.createElement('div');em.className='ch-empty';em.textContent=c.username?('Напишите сообщение для @'+c.username):'Напишите первое сообщение';chMsgs.appendChild(em);return;}var frag=document.createDocumentFragment();for(var i=0;i<msgs.length;i++){(function(ms){var isIn=!!(ms.incoming||(ms.from&&MY_USER&&ms.from.toLowerCase()!==MY_USER.toLowerCase()));var mr=document.createElement('div');mr.className='ch-mrow '+(isIn?'in':'out');var mav=document.createElement('div');mav.className='ch-mav';if(isIn)setAvEl(mav,getPeerAv(ms.from||c.username,c.avatar||''),ms.from||chatInitial(c),false);else setAvEl(mav,MY_AV,MY_USER||MY_LOGIN||'T',false);var b=document.createElement('div');b.className='ch-bub'+(isIn?' in':'')+(ms.failed?' err':'');var rawTx=ms.text||'';var tx=document.createElement('div');if(rawTx.indexOf('::TL_IMG::')===0){var rest=rawTx.substring(10),sep=rest.indexOf('::::'),src=sep>=0?rest.substring(0,sep):rest,cap=sep>=0?rest.substring(sep+4):'';if(safeAv(src)){var im=document.createElement('img');im.className='ch-img-msg';im.src=src;im.alt='';im.onclick=function(){openLb(src);};tx.appendChild(im);}if(cap)appendRichText(tx,cap);}else if(rawTx.indexOf('::TL_FILE::')===0){var fp=rawTx.substring(11).split('::');var fn=fp[0]||'file',fs=Number(fp[1])||0,fb=fp.slice(3).join('::');var fc=document.createElement('div');fc.className='ch-file-card';fc.innerHTML='<div class=\"ch-file-ic\">📄</div><div class=\"ch-file-meta\"><div class=\"ch-file-name\"></div><div class=\"ch-file-sz\"></div></div><span style=\"font-size:14px;opacity:0.85\">↓</span>';fc.querySelector('.ch-file-name').textContent=fn;fc.querySelector('.ch-file-sz').textContent=fmtBytes(fs);fc.onclick=function(){post({action:'save_chat_file',name:fn,b64:fb});};tx.appendChild(fc);}else{appendRichText(tx,rawTx);}var tt=document.createElement('div');tt.className='ch-bub-t';var timeStr=(isIn&&ms.from?('@'+ms.from+' · '):'')+fmtChatTime(ms.ts);tt.appendChild(document.createTextNode(timeStr));if(!isIn&&c.username){var mk=document.createElement('span');if(ms.failed){mk.textContent=' ⚠';}else if(ms.read){mk.className='chk-r';mk.textContent=' ✓✓';}else if(ms.sent){mk.textContent=' ✓';}else{mk.textContent=' …';}tt.appendChild(mk);}b.appendChild(tx);b.appendChild(tt);if(isIn){mr.appendChild(mav);mr.appendChild(b);}else{mr.appendChild(b);mr.appendChild(mav);}frag.appendChild(mr);})(msgs[i]);}chMsgs.appendChild(frag);if(atBottom||msgs.length<12)chMsgs.scrollTop=chMsgs.scrollHeight;}"
                + "function openChatRoom(id){var c=findChat(id);if(!c)return;ACTIVE_CHAT=id;showRoomErr('');if(markChatRead(c))saveChats();if(c.username)post({action:'chat_mark_read',peer:c.username});var titleText=c.title||(c.username?('@'+c.username):'Чат');document.getElementById('chRoomTitle').textContent=titleText;setAvEl(document.getElementById('chRoomAv'),getPeerAv(c.username,c.avatar||''),chatInitial(c),c.username&&isPeerOnline(c.username));updateRoomStatus(c);chListView.classList.remove('active');chRoomView.classList.add('active');renderChatMsgs(c);renderChatList();updateUnreadBadges();setTimeout(function(){chMsgIn.focus();},60);}"
                + "function sendChatPayload(raw){if(!raw||!ACTIVE_CHAT)return;var c=findChat(ACTIVE_CHAT);if(!c)return;showRoomErr('');if(!c.messages)c.messages=[];var tmpId='tmp_'+Date.now()+'_'+Math.floor(Math.random()*9999);var msgObj={text:raw,ts:Date.now(),from:MY_USER||'',tmpId:tmpId,sent:!c.username,read:false};c.messages.push(msgObj);CHATS=CHATS.filter(function(x){return x.id!==c.id;});CHATS.unshift(c);saveChats();renderChatMsgs(c);renderChatList();if(c.username){post({action:'send_online_msg',to:c.username,text:raw,tmpId:tmpId});post({action:'chat_typing',to:''});}}"
                + "function sendChatMsg(){var t=(chMsgIn.value||'').trim();if(!t||!ACTIVE_CHAT)return;chMsgIn.value='';sendChatPayload(t);}"
                + "function fmtCooldown(ms){var rem=ms-Date.now();if(rem<=0)return '';var tm=Math.ceil(rem/60000);var dd=Math.floor(tm/1440),hh=Math.floor((tm%1440)/60),mm=tm%60;if(dd>0)return hh>0?(dd+' дн. '+hh+' ч.'):(dd+' дн.');if(hh>0)return mm>0?(hh+' ч. '+mm+' мин.'):(hh+' ч.');return Math.max(1,mm)+' мин.';}"
                + "function updateMeBoxCooldown(){var sb=document.getElementById('chMeSave');var locked=NEXT_USER_CHANGE_MS>Date.now();if(sb){sb.disabled=locked;sb.style.opacity=locked?'0.5':'1';sb.style.cursor=locked?'not-allowed':'pointer';}if(locked){var dt=new Date(NEXT_USER_CHANGE_MS+HOST_SHIFT_MS);var ds=String(dt.getUTCDate()).padStart(2,'0')+'.'+String(dt.getUTCMonth()+1).padStart(2,'0')+'.'+dt.getUTCFullYear()+' '+String(dt.getUTCHours()).padStart(2,'0')+':'+String(dt.getUTCMinutes()).padStart(2,'0');chMeErr.textContent='Менять юзернейм можно раз в 7 дней. Осталось: '+fmtCooldown(NEXT_USER_CHANGE_MS)+' (до '+ds+').';}else{chMeErr.textContent='';}}"
                + "function saveMyUser(){var u=normUser(chMeIn.value);if(!isValidUser(u)){chMeErr.textContent='Латиница, цифры, точка или _ (3–24 симв.)';return;}if(MY_LOGIN&&u===MY_LOGIN.toLowerCase()){chMeErr.textContent='Юзернейм не может совпадать с логином.';return;}if(MY_USER&&u===MY_USER.toLowerCase()){chMeErr.textContent='';chMeBox.classList.remove('open');return;}if(NEXT_USER_CHANGE_MS>Date.now()){updateMeBoxCooldown();return;}chMeErr.textContent='';post({action:'save_username',username:u});}"
                + "function saveObUser(){var oi=document.getElementById('chObIn'),oe=document.getElementById('chObErr');if(!oi||!oe)return;var u=normUser(oi.value);if(!isValidUser(u)){oe.textContent='Латиница, цифры, точка или _ (3–24 симв.)';return;}if(MY_LOGIN&&u===MY_LOGIN.toLowerCase()){oe.textContent='Юзернейм не может совпадать с логином.';return;}oe.textContent='';post({action:'save_username',username:u});}"
                + "var chObSave=document.getElementById('chObSave'),chObIn=document.getElementById('chObIn');if(chObSave)chObSave.onclick=saveObUser;if(chObIn)chObIn.addEventListener('keydown',function(e){if(e.key==='Enter'){e.preventDefault();saveObUser();}});"
                + "updateMyAv();syncChatOnboard();"
                + "chatFab.onclick=openChats;chatBg.onclick=closeChats;document.getElementById('chClose1').onclick=closeChats;document.getElementById('chClose2').onclick=closeChats;"
                + "document.getElementById('chBack').onclick=function(){ACTIVE_CHAT=null;chRoomView.classList.remove('active');chListView.classList.add('active');renderChatList();};"
                + "document.getElementById('chEditMeBtn').onclick=function(){if(chFound)chFound.innerHTML='';if(chCreateErr)chCreateErr.textContent='';var op=chMeBox.classList.toggle('open');if(op){chMeIn.value=MY_USER||'';updateMeBoxCooldown();if(!(NEXT_USER_CHANGE_MS>Date.now()))setTimeout(function(){chMeIn.focus();chMeIn.select();},30);}};"
                + "document.getElementById('chMeSave').onclick=saveMyUser;chMeIn.addEventListener('keydown',function(e){if(e.key==='Enter'){e.preventDefault();saveMyUser();}});"
                + "chSearch.addEventListener('input',function(){renderChatList();if(chCreateErr)chCreateErr.textContent='';if(FIND_TIMER)clearTimeout(FIND_TIMER);var v=normUser(chSearch.value);if(v.length<1){if(chFound)chFound.innerHTML='';return;}FIND_TIMER=setTimeout(function(){post({action:'find_users',q:v});},180);});"
                + "chSearch.addEventListener('keydown',function(e){if(e.key==='Enter'){e.preventDefault();createChat();}});"
                + "document.addEventListener('keydown',function(e){if(e.key==='Escape'&&chatDrawer.classList.contains('open')){e.stopPropagation();closeChats();}});"
                + "window.openChatFromNotify=function(peer){openChats();if(peer){var c=findChatByUser(peer);if(c)openChatRoom(c.id);}};"
                + "var chMute=document.getElementById('chMuteBtn');if(chMute)chMute.onclick=function(){post({action:'toggle_sound'});};"
                + "var chAtt=document.getElementById('chAttachBtn');if(chAtt)chAtt.onclick=function(){if(ACTIVE_CHAT)post({action:'pick_chat_attachment'});};"
                + "var chLb=document.getElementById('chLb'),chLbClose=document.getElementById('chLbClose'),chLbSave=document.getElementById('chLbSave');"
                + "if(chLbClose)chLbClose.onclick=closeLb;"
                + "if(chLb)chLb.onclick=function(e){if(e.target===chLb)closeLb();};"
                + "if(chLbSave)chLbSave.onclick=function(){var im=document.getElementById('chLbImg');if(im&&im.src)post({action:'save_chat_file',name:'terralume_photo.jpg',b64:im.src});};"
                + "if(chMsgIn)chMsgIn.addEventListener('input',function(){if(!ACTIVE_CHAT)return;var c=findChat(ACTIVE_CHAT);if(!c||!c.username)return;var now=Date.now();if(now-LAST_TYPING_SENT>2200){LAST_TYPING_SENT=now;post({action:'chat_typing',to:c.username});}});"
                + "function createChat(){var raw=(chSearch?chSearch.value:'').trim();if(!raw){if(chCreateErr)chCreateErr.textContent='Введите @username друга';return;}var u=normUser(raw);if(!isValidUser(u)){if(chCreateErr)chCreateErr.textContent='Юзернейм: латиница, цифры, точка или _ (3–24 симв.)';return;}if(CHECK_PENDING)return;CHECK_PENDING=true;if(chCreateErr)chCreateErr.textContent='';post({action:'check_user',username:u});}"
                + "var HOME_SITES=" + homeSitesJson + ",HS_EDIT_IDX=-1;"
                + "var hsWrap=document.getElementById('hsWrap'),hsBg=document.getElementById('hsBg'),hsName=document.getElementById('hsName'),hsUrl=document.getElementById('hsUrl'),hsErr=document.getElementById('hsErr'),hsMTitle=document.getElementById('hsMTitle'),hsOk=document.getElementById('hsOk');"
                + "function getSiteDom(u){try{var p=new URL(u);return p.hostname.replace(/^www\\./i,'');}catch(_){return '';}}"
                + "function normSiteUrl(raw){var s=(raw||'').trim();if(!s)return '';if(/^javascript:/i.test(s)||/^vbscript:/i.test(s)||/^data:/i.test(s))return '';if(!/^https?:\\/\\//i.test(s))s='https://'+s;try{var p=new URL(s);if((p.protocol!=='http:'&&p.protocol!=='https:')||!p.hostname||p.hostname.indexOf('.')<0&&p.hostname!=='localhost')return '';return p.href;}catch(_){return '';}}"
                + "function persistHomeSites(){post({action:'save_home_shortcuts',data:JSON.stringify(HOME_SITES)});}"
                + "function openHomeSiteModal(idx){hideSug();HS_EDIT_IDX=(typeof idx==='number'?idx:-1);hsErr.textContent='';if(HS_EDIT_IDX>=0&&HOME_SITES[HS_EDIT_IDX]){hsMTitle.textContent='Изменить сайт';hsOk.textContent='Сохранить';hsName.value=HOME_SITES[HS_EDIT_IDX].title||'';hsUrl.value=HOME_SITES[HS_EDIT_IDX].url||'';}else{hsMTitle.textContent='Добавить сайт';hsOk.textContent='Добавить';hsName.value='';hsUrl.value='';}hsBg.classList.add('open');if(window.tlReportStage)window.tlReportStage(true);setTimeout(function(){(HS_EDIT_IDX>=0?hsName:hsUrl).focus();},40);}"
                + "function closeHomeSiteModal(){hsBg.classList.remove('open');HS_EDIT_IDX=-1;hsErr.textContent='';if(window.tlReportStage)window.tlReportStage(true);}"
                + "function saveHomeSite(){var u=normSiteUrl(hsUrl.value);if(!u){hsErr.textContent='Введите корректный адрес (например, youtube.com)';hsUrl.focus();return;}var dom=getSiteDom(u);var t=(hsName.value||'').trim()||dom||u;if(HS_EDIT_IDX>=0&&HOME_SITES[HS_EDIT_IDX]){HOME_SITES[HS_EDIT_IDX]={title:t,url:u};}else{if(HOME_SITES.length>=12){hsErr.textContent='Можно добавить до 12 сайтов';return;}HOME_SITES.push({title:t,url:u});}persistHomeSites();renderHomeSites();closeHomeSiteModal();}"
                + "function renderHomeSites(){if(!hsWrap)return;hsWrap.innerHTML='';var frag=document.createDocumentFragment();for(var i=0;i<HOME_SITES.length;i++){(function(idx,st){if(!st||!st.url)return;var dom=getSiteDom(st.url);var lbl=st.title||dom||st.url;var tile=document.createElement('div');tile.className='hs-tile';"
                + "var ed=document.createElement('button');ed.type='button';ed.className='hs-act hs-edit';ed.title='Изменить';ed.textContent='✎';ed.onclick=function(e){e.preventDefault();e.stopPropagation();openHomeSiteModal(idx);};"
                + "var dl=document.createElement('button');dl.type='button';dl.className='hs-act hs-del';dl.title='Удалить';dl.textContent='×';dl.onclick=function(e){e.preventDefault();e.stopPropagation();HOME_SITES.splice(idx,1);persistHomeSites();renderHomeSites();};"
                + "var a=document.createElement('a');a.className='hs-link';a.href=st.url;a.title=st.url;"
                + "var ic=document.createElement('div');ic.className='hs-ic';"
                + "var ch=document.createElement('span');ch.className='hs-ch';ch.textContent=((dom||lbl||'S').charAt(0)||'S').toUpperCase();"
                + "if(dom){var im=document.createElement('img');im.loading='eager';im.src='https://favicon.yandex.net/favicon/v2/https://'+encodeURIComponent(dom)+'?size=32';ch.style.display='none';im.onerror=function(){im.style.display='none';ch.style.display='inline';};ic.appendChild(im);}ic.appendChild(ch);"
                + "var nm=document.createElement('div');nm.className='hs-t';nm.textContent=lbl;"
                + "a.appendChild(ic);a.appendChild(nm);tile.appendChild(ed);tile.appendChild(dl);tile.appendChild(a);frag.appendChild(tile);})(i,HOME_SITES[i]);}"
                + "if(HOME_SITES.length<12){var addBtn=document.createElement('button');addBtn.type='button';addBtn.className='hs-tile hs-add';addBtn.title='Добавить сайт на главную';addBtn.innerHTML='<div class=\"hs-add-ic\">+</div><div class=\"hs-t\" style=\"color:inherit\">Добавить</div>';addBtn.onclick=function(){openHomeSiteModal(-1);};frag.appendChild(addBtn);}"
                + "hsWrap.appendChild(frag);}"
                + "document.getElementById('hsCancel').onclick=closeHomeSiteModal;"
                + "hsBg.addEventListener('mousedown',function(e){if(e.target===hsBg)closeHomeSiteModal();});"
                + "document.addEventListener('keydown',function(e){if(e.key==='Escape'&&hsBg.classList.contains('open')){e.stopPropagation();closeHomeSiteModal();}},true);"
                + "renderHomeSites();"
                + "var plBox=document.getElementById('tlPlayer'),plZoneTL=document.getElementById('plZoneTL'),plZoneTR=document.getElementById('plZoneTR'),plZoneBL=document.getElementById('plZoneBL'),plZoneBR=document.getElementById('plZoneBR'),plZoneC=document.getElementById('plZoneC'),plStage=document.getElementById('plStage'),plStageHdr=document.getElementById('plStageHdr'),plStageLbl=document.getElementById('plStageLbl'),plStageSlot=document.getElementById('plStageSlot'),plStageImg=document.getElementById('plStageImg'),plStageTog=document.getElementById('plStageTog'),plStagePip=document.getElementById('plStagePip'),plStageHidden=false,plHasVideo=false,plDragging=false,plMoved=false,plSnapRaf=0,plCorner=" + vidCornerJson + ",plLastStageSig='',plDisc=document.getElementById('plDisc'),plArt=document.getElementById('plArt'),plTitle=document.getElementById('plTitle'),plSub=document.getElementById('plSub'),plTime=document.getElementById('plTime'),plSeek=document.getElementById('plSeek'),plPlay=document.getElementById('plPlay'),plMute=document.getElementById('plMute'),plVol=document.getElementById('plVol'),plSeekBusy=false,plDur=0;"
                + "function plFmt(s){if(!isFinite(s)||s<0)return '00:00';var m=Math.floor(s/60),ss=Math.floor(s%60);return String(m).padStart(2,'0')+':'+String(ss).padStart(2,'0');}"
                + "function applyVidCorner(cor,save){if(cor!=='tl'&&cor!=='tr'&&cor!=='bl'&&cor!=='br'&&cor!=='center')cor='center';plCorner=cor;var cs=['tl','tr','bl','br'];for(var i=0;i<cs.length;i++){if(plStage)plStage.classList.toggle('corner-'+cs[i],cor===cs[i]);document.body.classList.toggle('pl-vc-'+cs[i],cor===cs[i]);}if(save)post({action:'set_video_corner',corner:cor});requestAnimationFrame(function(){reportStage(true);});}"
                + "applyVidCorner(plCorner,false);"
                + "function reportStage(force){var ov=!!((hsBg&&hsBg.classList.contains('open'))||(chatDrawer&&chatDrawer.classList.contains('open'))||(hsug&&hsug.classList.contains('open')));var vis=!!(plHasVideo&&!plStageHidden&&plBox&&plBox.classList.contains('show'));var r=plStageSlot?plStageSlot.getBoundingClientRect():null;var x=r?Math.round(r.left):0,y=r?Math.round(r.top):0,w=r?Math.round(r.width):0,h=r?Math.round(r.height):0;var iw=window.innerWidth||1,ih=window.innerHeight||1;var sig=(vis?1:0)+'|'+(ov?1:0)+'|'+x+'|'+y+'|'+w+'|'+h+'|'+iw+'|'+ih;if(!force&&sig===plLastStageSig)return;plLastStageSig=sig;post({action:'stage_rect',vis:vis&&w>40&&h>24,ov:ov,x:x,y:y,w:w,h:h,iw:iw,ih:ih});}"
                + "window.tlReportStage=reportStage;"
                + "function updatePlStage(){var openVid=!!(plHasVideo&&!plStageHidden&&plBox&&plBox.classList.contains('show'));if(plStage)plStage.classList.toggle('open',openVid);document.body.classList.toggle('pl-has-video',openVid);requestAnimationFrame(function(){reportStage(false);});}"
                + "var plZones=[{el:plZoneTL,c:'tl'},{el:plZoneTR,c:'tr'},{el:plZoneBL,c:'bl'},{el:plZoneBR,c:'br'},{el:plZoneC,c:'center'}];"
                + "function clearZoneHot(){for(var i=0;i<plZones.length;i++)if(plZones[i].el)plZones[i].el.classList.remove('hot');}"
                + "function getCornerRect(cor){if(cor==='center'){var tw=Math.min(460,window.innerWidth-32),th=Math.round(tw*9/16+30);return {x:Math.round((window.innerWidth-tw)/2),y:Math.round(window.innerHeight-132-th),w:tw};}for(var i=0;i<plZones.length;i++){if(plZones[i].c===cor&&plZones[i].el){var zr=plZones[i].el.getBoundingClientRect();if(zr.width>0)return {x:Math.round(zr.left),y:Math.round(zr.top),w:Math.round(zr.width)};}}return {x:18,y:18,w:Math.min(460,Math.round(window.innerWidth*0.32))};}"
                + "function findNearestZone(){if(!plStage)return plCorner;var sr=plStage.getBoundingClientRect(),cx=sr.left+sr.width/2,cy=sr.top+sr.height/2,best=null,bestD=1e12;for(var i=0;i<plZones.length;i++){var z=plZones[i];if(!z.el)continue;var r=z.el.getBoundingClientRect();if(r.width<=0)continue;var dx=cx-(r.left+r.width/2),dy=cy-(r.top+r.height/2),d=dx*dx+dy*dy;if(d<bestD){bestD=d;best=z;}}return best?best.c:plCorner;}"
                + "function highlightNearest(){clearZoneHot();var nc=findNearestZone();for(var i=0;i<plZones.length;i++){if(plZones[i].c===nc&&plZones[i].el){plZones[i].el.classList.add('hot');break;}}return nc;}"
                + "function animateSnapTo(cor,save){if(plSnapRaf){cancelAnimationFrame(plSnapRaf);plSnapRaf=0;}if(!plStage){plDragging=false;applyVidCorner(cor,save);return;}var sr=plStage.getBoundingClientRect(),fx=sr.left,fy=sr.top,fw=sr.width,tgt=getCornerRect(cor),t0=performance.now(),dur=280;plStage.classList.remove('dragging');plStage.classList.add('snapping');plStage.style.right='auto';plStage.style.bottom='auto';plStage.style.transform='none';"
                + "function step(now){var p=Math.min(1,(now-t0)/dur),e=1-Math.pow(1-p,3);plStage.style.left=Math.round(fx+(tgt.x-fx)*e)+'px';plStage.style.top=Math.round(fy+(tgt.y-fy)*e)+'px';plStage.style.width=Math.round(fw+(tgt.w-fw)*e)+'px';reportStage(false);if(p<1){plSnapRaf=requestAnimationFrame(step);}else{plSnapRaf=0;plDragging=false;plStage.classList.remove('snapping');plStage.style.left='';plStage.style.top='';plStage.style.right='';plStage.style.bottom='';plStage.style.transform='';plStage.style.width='';applyVidCorner(cor,save);}}plSnapRaf=requestAnimationFrame(step);}"
                + "window.tlNativeDragState=function(on){document.body.classList.toggle('pl-dragging',!!on);if(!on)clearZoneHot();};"
                + "window.tlNativeHotCorner=function(cor){clearZoneHot();for(var i=0;i<plZones.length;i++){if(plZones[i].c===cor&&plZones[i].el){plZones[i].el.classList.add('hot');break;}}};"
                + "window.tlSetCornerQuiet=function(cor){if(cor!=='tl'&&cor!=='tr'&&cor!=='bl'&&cor!=='br'&&cor!=='center')cor='center';plCorner=cor;var cs=['tl','tr','bl','br'];for(var i=0;i<cs.length;i++){if(plStage)plStage.classList.toggle('corner-'+cs[i],cor===cs[i]);document.body.classList.toggle('pl-vc-'+cs[i],cor===cs[i]);}requestAnimationFrame(function(){reportStage(true);});};"
                + "window.tlSetStageHidden=function(hid){plStageHidden=!!hid;updatePlStage();};"
                + "for(var zi=0;zi<plZones.length;zi++){(function(z){if(z.el)z.el.onclick=function(){if(!plDragging)applyVidCorner(z.c,true);};})(plZones[zi]);}"
                + "function onMediaState(d){if(!plBox)return;if(!d||!d.active){plBox.classList.remove('show');plDisc.classList.remove('is-video');plHasVideo=false;if(plStageImg)plStageImg.src='';updatePlStage();return;}plBox.classList.add('show');plTitle.textContent=d.title||'Воспроизведение';var sub=(d.artist?d.artist+' · ':'')+(d.site||'Браузер');plSub.textContent=sub;if(plStageLbl)plStageLbl.textContent=(d.site||'Видео')+' · Открыть вкладку ↗';plPlay.textContent=d.playing?'⏸':'▶';plMute.textContent=d.muted?'🔇':'🔊';var thumbPic=d.artwork||'';plHasVideo=!!d.isVideo;if(plStageImg&&thumbPic&&plStageImg.src!==thumbPic)plStageImg.src=thumbPic;updatePlStage();if(thumbPic){if(plArt.src!==thumbPic)plArt.src=thumbPic;plDisc.classList.add('has-art');plDisc.classList.toggle('is-video',plHasVideo);plArt.onerror=function(){plDisc.classList.remove('has-art');};}else{plDisc.classList.remove('has-art');plDisc.classList.toggle('is-video',plHasVideo);}plDur=Number(d.dur)||0;var cur=Number(d.cur)||0;plTime.textContent=plDur>0?(plFmt(cur)+' / '+plFmt(plDur)):(cur>0?plFmt(cur):'');plSeek.style.visibility=plDur>0?'visible':'hidden';if(!plSeekBusy&&plDur>0)plSeek.value=Math.min(1000,Math.round(cur/plDur*1000));if(typeof d.vol==='number'&&document.activeElement!==plVol)plVol.value=Math.max(0,Math.min(1,d.vol));}"
                + "function mCmd(c,v){post({action:'media_cmd',cmd:c,val:v||0});}"
                + "document.getElementById('plPlay').onclick=function(){mCmd('play_pause');};"
                + "document.getElementById('plPrev').onclick=function(){mCmd('prev');};"
                + "document.getElementById('plNext').onclick=function(){mCmd('next');};"
                + "document.getElementById('plMute').onclick=function(){mCmd('mute');};"
                + "document.getElementById('plDismiss').onclick=function(){mCmd('dismiss');};"
                + "if(plStageHdr)plStageHdr.onclick=function(){if(plMoved){plMoved=false;return;}mCmd('open_tab');};"
                + "if(plStagePip)plStagePip.onclick=function(e){e.stopPropagation();mCmd('pip');};"
                + "if(plStageTog)plStageTog.onclick=function(e){e.stopPropagation();plStageHidden=true;updatePlStage();mCmd('stage_state',1);};"
                + "document.getElementById('plDisc').onclick=function(){if(plHasVideo){plStageHidden=!plStageHidden;updatePlStage();mCmd('stage_state',plStageHidden?1:0);}else{mCmd('open_tab');}};"
                + "document.getElementById('plMeta').onclick=function(){if(plMoved){plMoved=false;return;}mCmd('open_tab');};"
                + "window.addEventListener('resize',function(){requestAnimationFrame(function(){reportStage(true);});});"
                + "if(window.ResizeObserver&&plStage){try{new ResizeObserver(function(){requestAnimationFrame(function(){reportStage(false);});}).observe(plStage);}catch(_){}}"
                + "plVol.addEventListener('input',function(){mCmd('volume',Number(plVol.value));});"
                + "plSeek.addEventListener('input',function(){plSeekBusy=true;if(plDur>0)plTime.textContent=plFmt(plDur*(plSeek.value/1000))+' / '+plFmt(plDur);});"
                + "plSeek.addEventListener('change',function(){mCmd('seek',Number(plSeek.value)/1000);plSeekBusy=false;});"
                + "document.addEventListener('keydown',function(e){if(e.key==='F11'){e.preventDefault();post({action:'toggle_fullscreen'});}});"
                + "post({action:'media_ready'});"
                + "updateUnreadBadges();setTimeout(requestSync,400);startPoll(false);"
                + "</script>" + liveHomeJs + "</body></html>";
        }

        internal static class HomeShortcutsStore
        {
            private static readonly string FilePath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "TerraLume", "home_shortcuts.json");
            private static readonly object LockObj = new object();

            public static string LoadJson()
            {
                lock (LockObj)
                {
                    try
                    {
                        if (File.Exists(FilePath))
                        {
                            string raw = File.ReadAllText(FilePath, Encoding.UTF8).TrimStart('\uFEFF').Trim();
                            if (raw.StartsWith("[") && raw.EndsWith("]"))
                                return raw;
                        }
                    }
                    catch { }
                    return "[]";
                }
            }

            public static void SaveJson(string raw)
            {
                if (string.IsNullOrEmpty(raw)) return;
                string trimmed = raw.Trim();
                if (!trimmed.StartsWith("[") || !trimmed.EndsWith("]") || trimmed.Length > 256 * 1024)
                    return;
                lock (LockObj)
                {
                    try
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                        string tmp = FilePath + ".tmp";
                        File.WriteAllText(tmp, trimmed, new UTF8Encoding(false));
                        if (File.Exists(FilePath)) File.Delete(FilePath);
                        File.Move(tmp, FilePath);
                    }
                    catch { }
                }
            }
        }

        internal static class ChatStore
        {
            private static readonly string DataDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "TerraLume");
            private static readonly object LockObj = new object();

            private static string GetAccountPath(string accountKey)
            {
                string raw = (accountKey ?? "").Trim().ToLowerInvariant();
                if (raw.Length == 0) return Path.Combine(DataDir, "chats_guest.json");
                StringBuilder sb = new StringBuilder(raw.Length);
                for (int i = 0; i < raw.Length; i++)
                {
                    char c = raw[i];
                    if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_' || c == '-')
                        sb.Append(c);
                    else
                        sb.Append('_');
                }
                string safe = sb.ToString();
                if (safe.Length > 64) safe = safe.Substring(0, 64);
                return Path.Combine(DataDir, "chats_" + safe + ".json");
            }

            public static string LoadJson()
            {
                return LoadJson("");
            }

            public static string LoadJson(string accountKey)
            {
                string path = GetAccountPath(accountKey);
                lock (LockObj)
                {
                    try
                    {
                        if (File.Exists(path))
                        {
                            string raw = File.ReadAllText(path, Encoding.UTF8).TrimStart('\uFEFF').Trim();
                            if (raw.StartsWith("[") && raw.EndsWith("]"))
                                return raw;
                        }
                    }
                    catch { }
                    return "[]";
                }
            }

            public static void SaveJson(string accountKey, string raw)
            {
                if (string.IsNullOrEmpty(raw)) return;
                string trimmed = raw.Trim();
                if (!trimmed.StartsWith("[") || !trimmed.EndsWith("]") || trimmed.Length > 2 * 1024 * 1024)
                    return;
                string path = GetAccountPath(accountKey);
                lock (LockObj)
                {
                    try
                    {
                        Directory.CreateDirectory(DataDir);
                        string tmp = path + ".tmp";
                        File.WriteAllText(tmp, trimmed, new UTF8Encoding(false));
                        if (File.Exists(path)) File.Delete(path);
                        File.Move(tmp, path);
                    }
                    catch { }
                }
            }
        }

        private static void AppendHomeTile(StringBuilder sb, string title, string url)
        {
            string dom = FaviconResolver.GetDomain(url);
            string label = string.IsNullOrEmpty(title) ? dom : title.Trim();
            if (label.Length > 24) label = label.Substring(0, 23) + "…";
            string ch = dom.Length > 0 ? dom.Substring(0, 1).ToUpperInvariant() : "T";
            string fav = !string.IsNullOrEmpty(dom)
                ? "https://favicon.yandex.net/favicon/v2/https://" + Uri.EscapeDataString(dom) + "?size=32"
                : "";
            sb.Append("<a class=\"tile\" href=\"").Append(Esc(url)).Append("\"><div class=\"tile-ic\">");
            if (!string.IsNullOrEmpty(fav))
            {
                sb.Append("<img src=\"").Append(Esc(fav))
                  .Append("\" alt=\"\" onerror=\"this.style.display='none';this.nextElementSibling.style.display='inline';\">")
                  .Append("<span class=\"tile-ch\" style=\"display:none\">").Append(Esc(ch)).Append("</span>");
            }
            else
            {
                sb.Append("<span class=\"tile-ch\">").Append(Esc(ch)).Append("</span>");
            }
            sb.Append("</div><div class=\"tile-t\">").Append(Esc(label)).Append("</div></a>");
        }

        public static int PendingSettingsScrollY;
        public static bool PendingSeasonOpen;
        public static string PendingSeasonTab = "";

        public static string RenderSettingsHtml()
        {
            return RenderSettingsHtml(new AppSettings(), "general", "themes");
        }

        public static string RenderSettingsHtml(AppSettings cfg)
        {
            return RenderSettingsHtml(cfg, "general", "themes");
        }

        public static string RenderSettingsHtml(AppSettings cfg, string initialSection)
        {
            return RenderSettingsHtml(cfg, initialSection, "themes");
        }

        private static string WpBtn(string optKey, string id, string label, bool active, string swatchCss)
        {
            return "<button type=\"button\" class=\"wp-btn" + (active ? " active" : "") + "\" onclick=\"setOpt('" + optKey + "','" + id + "')\">"
                + "<span class=\"wp-dot\" style=\"background:" + swatchCss + "\"></span>"
                + "<span>" + Esc(label) + "</span></button>";
        }

        private static string PresetCard(string id, string title, string sub, string bg, string a1, string a2, string fg)
        {
            return "<button type=\"button\" class=\"preset-card\" onclick=\"sendMsg({action:'preset',id:'" + id + "'})\">"
                + "<div class=\"pc-prev\" style=\"background:radial-gradient(circle at 22% 25%," + a1 + "88,transparent 55%),radial-gradient(circle at 82% 75%," + a2 + "77,transparent 55%)," + bg + "\">"
                + "<div class=\"pc-dot\" style=\"background:" + a1 + "\"></div><div class=\"pc-bar\" style=\"background:rgba(255,255,255,0.22);border:1px solid rgba(255,255,255,0.18)\"></div></div>"
                + "<div class=\"pc-meta\"><div class=\"pc-t\">" + title + "</div><div class=\"pc-s\">" + sub + "</div></div>"
                + "</button>";
        }

        public static string RenderSettingsHtml(AppSettings cfg, string initialSection, string initialCustomTab)
        {
            if (cfg == null) cfg = new AppSettings();
            bool dark = cfg.IsDark;
            string accent = cfg.Accent;
            string accent2 = cfg.EffectiveAccent2;
            string customBg = AppSettings.CleanHex(cfg.CustomBgHex);
            int radius = cfg.AddressRadius;
            string density = cfg.UiDensity;
            bool showLogo = cfg.ShowNewTabLogo;
            bool showFav = cfg.ShowTabFavicons;
            bool allowNewTabs = cfg.AllowNewTabs;
            bool searchCellMode = cfg.SearchCellMode;

            string bgStyle = cfg.HomeBgStyle;
            string liveWp = string.IsNullOrEmpty(cfg.LiveWallpaper) ? "stars" : cfg.LiveWallpaper;
            string curWp = string.IsNullOrEmpty(cfg.CursorWallpaper) ? "cur_spotlight" : cfg.CursorWallpaper;
            string seasonWp = string.IsNullOrEmpty(cfg.SeasonWallpaper) ? "s_win_lv_01" : cfg.SeasonWallpaper;
            bool seasonIsStaticPv = (bgStyle == "season" && SeasonWallpapers.IsStatic(seasonWp));
            string livePvJs = (bgStyle == "live")
                ? ("<script>" + GetLiveWallpaperScript(liveWp, "pvLiveCanvas", accent, accent2, dark) + "</script>")
                : ((bgStyle == "cursor")
                    ? ("<script>" + GetCursorWallpaperScript(curWp, "pvLiveCanvas", accent, accent2, dark) + "</script>")
                    : ((bgStyle == "season" && !seasonIsStaticPv)
                        ? ("<script>" + GetSeasonWallpaperScript(seasonWp, "pvLiveCanvas", accent, accent2, dark) + "</script>")
                        : ""));
            int wpDim = cfg.WallpaperDim;
            int wpBlur = cfg.WallpaperBlur;
            string wpFit = cfg.WallpaperFit;
            bool bgAnim = cfg.HomeBgAnimate;
            bool vignette = cfg.HomeVignette;

            bool glass = cfg.GlassCards;
            int cardOp = cfg.HomeCardOpacity;
            string shDepth = cfg.ShadowDepth;
            bool animOn = cfg.EnableAnimations;

            string fontFam = cfg.FontFamily;
            int fontScale = cfg.FontScale;

            string clockStyle = cfg.ClockStyle;
            string clockFont = cfg.ClockFont;
            bool showDate = cfg.ShowClockDate;
            string clockPos = cfg.HomeClockPos;
            bool showGreeting = cfg.HomeGreeting;
            UserProfile _gp = AuthService.LoadProfile();
            string greetName = (_gp != null && !string.IsNullOrEmpty(_gp.Username)) ? _gp.Username : "";
            string customTitle = cfg.HomeCustomTitle ?? "";
            bool showHomeLogo = cfg.ShowHomeLogo;
            string searchPh = cfg.HomeSearchPlaceholder ?? "";

            string scShape = cfg.ShortcutShape;
            string scSize = cfg.ShortcutSize;
            bool scLabels = cfg.ShortcutLabels;
            bool showPlayer = cfg.ShowHomePlayer;
            string playerPos = cfg.HomePlayerPos;
            bool showShortcuts = cfg.ShowHomeShortcuts;
            bool showChats = cfg.ShowHomeChats;
            bool showAi = cfg.ShowAiOverview;
            bool showPinned = cfg.ShowPinnedBar;
            bool showAiRail = cfg.ShowAiRail;

            bool hasWp = AppSettings.HasWallpaper();
            string wpUri = (bgStyle == "image" && hasWp) ? AppSettings.LoadWallpaperDataUri() : "";
            bool openCustom = string.Equals(initialSection, "custom", StringComparison.OrdinalIgnoreCase);
            bool openBinds = string.Equals(initialSection, "binds", StringComparison.OrdinalIgnoreCase);
            bool openGeneral = !openCustom && !openBinds;
            string initSecStr = openBinds ? "binds" : (openCustom ? "custom" : "general");
            string cTab = string.IsNullOrEmpty(initialCustomTab) ? "themes" : initialCustomTab.ToLowerInvariant();
            if (cTab != "themes" && cTab != "colors" && cTab != "bg" && cTab != "clock" && cTab != "widgets" && cTab != "music") cTab = "themes";

            string bg = !string.IsNullOrEmpty(customBg) ? customBg : (dark ? "#202124" : "#FFFFFF");
            string sideBg = dark ? "rgba(0,0,0,0.22)" : "#F8F9FA";
            string cardBg = dark ? "#292A2D" : "#FFFFFF";
            string border = dark ? "#3C4043" : "#E5E7EB";
            string fg = dark ? "#E8EAED" : "#202124";
            string muted = dark ? "#9AA0A6" : "#5F6368";
            string hover = dark ? "#35363A" : "#F1F3F4";

            string[] swatches = new string[]
            {
                "#0F766E", "#10B981", "#059669", "#65A30D", "#0891B2", "#06B6D4", "#0EA5E9", "#1A73E8",
                "#2563EB", "#4F46E5", "#7C3AED", "#8B5CF6", "#9333EA", "#C026D3", "#EC4899", "#DB2777",
                "#F43F5E", "#DC2626", "#EA580C", "#D97706", "#F59E0B", "#EAB308", "#374151", "#64748B"
            };
            StringBuilder swHtml = new StringBuilder();
            for (int i = 0; i < swatches.Length; i++)
            {
                bool active = string.Equals(swatches[i], accent, StringComparison.OrdinalIgnoreCase);
                swHtml.Append("<button type=\"button\" class=\"swatch").Append(active ? " active" : "")
                      .Append("\" style=\"background:").Append(swatches[i])
                      .Append("\" onclick=\"setOpt('accent','").Append(swatches[i]).Append("')\"></button>");
            }
            swHtml.Append("<label class=\"swatch-pick\" title=\"Свой цвет\"><input type=\"color\" value=\"").Append(Esc(accent)).Append("\" onchange=\"setOpt('accent',this.value)\"></label>");

            StringBuilder fontBtns = new StringBuilder();
            for (int i = 0; i < AppSettings.AllowedFonts.Length; i++)
            {
                string f = AppSettings.AllowedFonts[i];
                fontBtns.Append("<button type=\"button\" class=\"").Append(fontFam == f ? "active" : "")
                        .Append("\" style=\"font-family:'").Append(Esc(f)).Append("'\" onclick=\"setOpt('font_family','").Append(Esc(f)).Append("')\">").Append(Esc(f)).Append("</button>");
            }

            string prevBgCss = seasonIsStaticPv
                ? SeasonWallpapers.GetStaticCss(seasonWp, dark)
                : GetHomeBgCss(bgStyle, accent, accent2, dark, wpUri, wpDim, wpFit);
            string prevTitle = string.IsNullOrEmpty(customTitle) ? "TerraLume" : customTitle;
            string prevGreet = showGreeting ? BuildGreetingText(greetName, DateTime.Now) : "";
            string prevRad = radius == 4 ? "4px" : (radius == 10 ? "9px" : "14px");
            string prevScRad = scShape == "circle" ? "50%" : (scShape == "square" ? "4px" : (scShape == "pill" ? "12px" : "8px"));
            double pvDimA = Math.Max(0.0, Math.Min(0.85, wpDim / 100.0));
            string pvDimS = pvDimA.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);

            List<UserTheme> userThemes = UserThemesStore.Load();
            StringBuilder utHtml = new StringBuilder();
            for (int i = 0; i < userThemes.Count; i++)
            {
                UserTheme ut = userThemes[i];
                utHtml.Append("<div class=\"preset-wrap\">")
                      .Append("<button type=\"button\" class=\"preset-card\" onclick=\"sendMsg({action:'apply_user_theme',id:'").Append(Esc(ut.Id)).Append("'})\">")
                      .Append("<div class=\"pc-prev\" style=\"background:radial-gradient(circle at 22% 25%,").Append(Esc(ut.A1)).Append("88,transparent 55%),radial-gradient(circle at 82% 75%,").Append(Esc(ut.A2)).Append("77,transparent 55%),").Append(Esc(ut.Bg)).Append("\">")
                      .Append("<div class=\"pc-dot\" style=\"background:").Append(Esc(ut.A1)).Append("\"></div><div class=\"pc-bar\" style=\"background:rgba(255,255,255,0.22);border:1px solid rgba(255,255,255,0.18)\"></div></div>")
                      .Append("<div class=\"pc-meta\"><div class=\"pc-t\">").Append(Esc(ut.Name)).Append("</div><div class=\"pc-s\">Моя тема</div></div>")
                      .Append("</button>")
                      .Append("<button type=\"button\" class=\"pc-del\" title=\"Удалить\" onclick=\"event.stopPropagation();sendMsg({action:'delete_user_theme',id:'").Append(Esc(ut.Id)).Append("'})\">×</button>")
                      .Append("</div>");
            }
            string addThemeCard = "<button type=\"button\" class=\"preset-card preset-add\" onclick=\"openUtModal()\">"
                + "<div class=\"pc-add-ic\">+</div>"
                + "<div class=\"pc-meta\" style=\"text-align:center\"><div class=\"pc-t\">Своя тема</div><div class=\"pc-s\">Сохранить текущую</div></div>"
                + "</button>";

            string themeMode = string.IsNullOrEmpty(cfg.Theme) ? "system" : cfg.Theme.ToLowerInvariant();
            bool sysDark = AppSettings.DetectSystemDark();
            string sysThemeDesc = "Сейчас в Windows: " + (sysDark ? "тёмная" : "светлая");
            string themeSegHtml = "<div class=\"seg\">"
                + "<button type=\"button\" class=\"" + (themeMode == "system" ? "active" : "") + "\" onclick=\"setOpt('theme','system')\">Как в системе</button>"
                + "<button type=\"button\" class=\"" + (themeMode == "light" ? "active" : "") + "\" onclick=\"setOpt('theme','light')\">Светлая</button>"
                + "<button type=\"button\" class=\"" + (themeMode == "dark" ? "active" : "") + "\" onclick=\"setOpt('theme','dark')\">Тёмная</button>"
                + "</div>";

            string readyThemesHtml = PresetCard("default", "Default", "Как в системе", sysDark ? "#1C1D20" : "#F8FAFC", "#0F766E", "#14B8A6", sysDark ? "#fff" : "#1f2937")
                + PresetCard("ocean",    "Глубина",  "Океан · Волны",   "#071726", "#0EA5E9", "#2DD4BF", "#fff")
                + PresetCard("lavender", "Лаванда",  "Аврора · Мягкая", "#161226", "#A78BFA", "#F472B6", "#fff")
                + PresetCard("matcha",   "Матча",    "Светлая · Точки", "#F4F8EC", "#4D7C0F", "#10B981", "#1f2937")
                + PresetCard("volcano",  "Вулкан",   "Красный · Закат", "#180C0C", "#EF4444", "#F97316", "#fff")
                + PresetCard("arctic",   "Арктика",  "Светлая · Меш",   "#EFF6FF", "#0284C7", "#6366F1", "#1f2937")
                + PresetCard("coffee",   "Эспрессо", "Тёплая · Сериф",  "#1A130F", "#D97706", "#92400E", "#fff")
                + PresetCard("synth",    "Синтвейв", "Сетка · Неон",    "#12071F", "#F43F5E", "#8B5CF6", "#fff")
                + PresetCard("mint",     "Мята",     "Светлая · Волны", "#ECFDF5", "#0D9488", "#06B6D4", "#1f2937")
                + PresetCard("gold",     "Обсидиан", "Золото · Тёмная", "#0F0F12", "#EAB308", "#F59E0B", "#fff")
                + PresetCard("coral",    "Коралл",   "Светлая · Закат", "#FFF5F2", "#F97316", "#EC4899", "#1f2937")
                + PresetCard("matrix",   "Терминал", "Зелёный · Моно",  "#050D07", "#22C55E", "#15803D", "#fff")
                + PresetCard("velvet",   "Бархат",   "Рубин · Меш",     "#170B14", "#E11D48", "#9333EA", "#fff")
                + PresetCard("sand",     "Песок",    "Светлая · Точки", "#FBF6EE", "#B45309", "#D97706", "#1f2937")
                + PresetCard("cobalt",   "Кобальт",  "Синий · Аврора",  "#0A1224", "#3B82F6", "#06B6D4", "#fff")
                + PresetCard("plum",     "Слива",    "Фиолет · Волны",  "#1B0F22", "#C084FC", "#FB7185", "#fff")
                + PresetCard("graphite", "Графит",   "Строгий · Чистый","#15181C", "#94A3B8", "#38BDF8", "#fff")
                + PresetCard("peach",    "Персик",   "Светлая · Сияние","#FFF8F0", "#EA580C", "#FACC15", "#1f2937")
                + PresetCard("jade",     "Нефрит",   "Бирюза · Меш",    "#091817", "#10B981", "#06B6D4", "#fff")
                + PresetCard("frost",    "Иней",     "Светлая · Сетка", "#F1F5F9", "#64748B", "#0EA5E9", "#1f2937")
                + PresetCard("cosmic",   "Космос",   "Индиго · Точки",  "#09091A", "#818CF8", "#22D3EE", "#fff");
            string myThemesHtml = utHtml.ToString() + addThemeCard;

            return "<!DOCTYPE html><html lang=\"ru\"><head><meta charset=\"utf-8\"><title>Настройки</title>"
                + "<style>"
                + "*{box-sizing:border-box;margin:0;padding:0}"
                + ":root{--bg:" + bg + ";--side:" + sideBg + ";--card:" + cardBg + ";--border:" + border + ";--fg:" + fg + ";--muted:" + muted + ";--hover:" + hover + ";--accent:" + accent + ";--accent2:" + accent2 + "}"
                + "html,body{min-height:100vh;background:var(--bg);color:var(--fg);font-family:\"" + Esc(fontFam) + "\",\"Segoe UI\",system-ui,sans-serif;font-size:14px}"
                + ".layout{display:grid;grid-template-columns:196px 1fr;min-height:100vh}"
                + ".sidebar{background:var(--side);border-right:1px solid var(--border);padding:14px 10px}"
                + ".side-title{font-size:16px;font-weight:700;padding:4px 12px 12px;color:var(--fg)}"
                + ".sec{display:none}.sec.active{display:block;animation:tlSetIn .14s ease}"
                + "@keyframes tlSetIn{from{opacity:0;transform:translateY(3px)}to{opacity:1;transform:translateY(0)}}"
                + ".nav-item{display:flex;align-items:center;gap:8px;width:100%;padding:8px 12px;border:none;border-radius:9px;background:transparent;color:var(--fg);font-size:13px;font-weight:500;cursor:pointer;text-align:left;transition:background .14s;font-family:inherit;margin-bottom:2px}"
                + ".nav-item:hover{background:var(--hover)}"
                + ".nav-item.active{background:color-mix(in srgb,var(--accent) 16%,transparent);color:var(--accent)}"
                + ".content{padding:22px 26px 28px;max-width:none;min-width:0}"
                + "#sec-general{max-width:820px}"
                + ".cust-split{display:grid;grid-template-columns:minmax(480px,565px) minmax(0,1fr);gap:24px;align-items:start}"
                + ".cust-left{min-width:0}"
                + ".page-hd{display:flex;align-items:center;justify-content:space-between;gap:12px;margin-bottom:14px;flex-wrap:wrap}"
                + ".page-h{font-size:24px;font-weight:700;letter-spacing:-0.3px}"
                + ".hd-acts{display:flex;gap:8px;flex-wrap:wrap}"
                + ".preview{position:sticky;top:22px;height:calc(100vh - 44px);min-height:500px;border-radius:22px;overflow:hidden;border:1px solid var(--border);background:" + bg + ";display:flex;flex-direction:column;align-items:center;justify-content:center;padding:30px;box-shadow:0 16px 40px rgba(0,0,0," + (dark ? "0.38" : "0.10") + ")}"
                + ".pv-bg{position:absolute;inset:0;width:100%;height:100%;background-position:center;background-size:cover}"
                + ".pv-dim{position:absolute;inset:0;background:rgba(0,0,0," + pvDimS + ");display:" + (bgStyle == "image" && hasWp ? "block" : "none") + "}"
                + ".pv-vig{position:absolute;inset:0;background:radial-gradient(circle,transparent 46%,rgba(0,0,0,0.48) 100%);display:" + (vignette ? "block" : "none") + "}"
                + ".pv-in{position:relative;z-index:2;width:100%;max-width:540px;text-align:center;display:flex;flex-direction:column;align-items:center;gap:12px}"
                + ".pv-grt{font-size:15px;font-weight:500;color:" + (bgStyle == "image" && hasWp ? "#fff" : "var(--muted)") + ";opacity:0.92}"
                + ".pv-clk{font-size:62px;font-weight:200;letter-spacing:-2px;line-height:1;color:" + (bgStyle == "image" && hasWp ? "#fff" : "var(--fg)") + ";font-variant-numeric:tabular-nums}"
                + ".pv-brand{font-size:32px;font-weight:800;letter-spacing:-0.8px;background:linear-gradient(120deg,var(--accent),var(--accent2));-webkit-background-clip:text;-webkit-text-fill-color:transparent;background-clip:text}"
                + ".pv-bar{width:min(480px,92%);height:46px;border-radius:" + prevRad + ";background:color-mix(in srgb,var(--card) " + (glass ? cardOp : 100) + "%,transparent);border:1px solid rgba(255,255,255,0.22);backdrop-filter:blur(10px);display:flex;align-items:center;justify-content:space-between;padding:5px 5px 5px 18px;box-shadow:0 10px 26px rgba(0,0,0,0.18)}"
                + ".pv-ph{font-size:13px;color:" + (bgStyle == "image" && hasWp ? "rgba(255,255,255,0.75)" : "var(--muted)") + ";white-space:nowrap;overflow:hidden;text-overflow:ellipsis}"
                + ".pv-go{height:100%;padding:0 18px;border-radius:calc(" + prevRad + " - 4px);background:var(--accent);color:#fff;font-size:12.5px;font-weight:600;display:inline-flex;align-items:center;justify-content:center;flex-shrink:0}"
                + ".pv-scs{display:flex;gap:14px;margin-top:8px;flex-wrap:wrap;justify-content:center}"
                + ".pv-sc{width:52px;height:52px;border-radius:" + prevScRad + ";background:color-mix(in srgb,var(--card) " + (glass ? cardOp : 100) + "%,transparent);border:1px solid rgba(255,255,255,0.2);backdrop-filter:blur(8px);display:flex;align-items:center;justify-content:center;box-shadow:0 4px 14px rgba(0,0,0,0.12)}"
                + ".pv-sc::after{content:\"\";width:18px;height:18px;border-radius:50%;background:color-mix(in srgb,var(--accent) 55%,transparent)}"
                + ".pv-tag{position:absolute;top:14px;left:16px;z-index:3;font-size:10px;font-weight:700;text-transform:uppercase;letter-spacing:0.6px;padding:4px 9px;border-radius:8px;background:rgba(0,0,0,0.48);color:#fff;backdrop-filter:blur(6px)}"
                + "@media(max-width:1120px){.cust-split{grid-template-columns:1fr}.preview{position:relative;top:0;height:340px;min-height:280px;order:-1}}"
                + ".tabs{display:flex;gap:6px;flex-wrap:wrap;margin-bottom:16px}"
                + ".tab{border:1px solid var(--border);background:var(--card);color:var(--muted);padding:8px 13px;border-radius:11px;font-size:13px;font-weight:600;cursor:pointer;font-family:inherit;white-space:nowrap;transition:all .14s}"
                + ".tab:hover{border-color:var(--accent);color:var(--fg)}"
                + ".tab.active{background:var(--accent);border-color:var(--accent);color:#FFFFFF}"
                + ".cpane{display:none}.cpane.active{display:block;animation:tlSetIn .14s ease}"
                + ".t-cell{background:var(--card);border:1px solid var(--border);border-radius:16px;padding:14px 16px;margin-bottom:14px}"
                + ".t-cell-h{display:flex;align-items:center;justify-content:space-between;font-size:13.5px;font-weight:700;color:var(--fg);margin:0 2px 11px;letter-spacing:0.2px}"
                + ".t-cnt{font-size:11.5px;font-weight:600;padding:2px 8px;border-radius:9px;background:var(--hover);color:var(--muted)}"
                + ".preset-grid{display:grid;grid-template-columns:repeat(auto-fill,minmax(144px,1fr));gap:9px}"
                + ".preset-wrap{position:relative;display:flex}"
                + ".preset-wrap .preset-card{width:100%}"
                + ".pc-del{position:absolute;top:6px;right:6px;width:21px;height:21px;border:none;border-radius:50%;background:rgba(0,0,0,0.58);color:#fff;font-size:14px;line-height:1;cursor:pointer;opacity:0;transition:opacity .12s,background .12s;display:flex;align-items:center;justify-content:center}"
                + ".preset-wrap:hover .pc-del{opacity:1}"
                + ".pc-del:hover{background:#EF4444}"
                + ".preset-card{border:1px solid var(--border);border-radius:13px;background:var(--card);padding:8px;cursor:pointer;text-align:left;font-family:inherit;color:var(--fg);transition:transform .12s,border-color .12s}"
                + ".preset-card:hover{border-color:var(--accent);transform:translateY(-1px)}"
                + ".preset-add{display:flex;flex-direction:column;align-items:center;justify-content:center;border-style:dashed;gap:4px;min-height:102px}"
                + ".pc-add-ic{width:34px;height:34px;border-radius:50%;background:color-mix(in srgb,var(--accent) 16%,transparent);color:var(--accent);font-size:22px;line-height:1;display:flex;align-items:center;justify-content:center}"
                + ".pc-prev{height:54px;border-radius:9px;position:relative;display:flex;flex-direction:column;align-items:center;justify-content:center;gap:5px;overflow:hidden;border:1px solid rgba(255,255,255,0.08)}"
                + ".pc-dot{width:14px;height:14px;border-radius:50%}"
                + ".pc-bar{width:66%;height:8px;border-radius:4px}"
                + ".pc-meta{padding:6px 2px 1px}"
                + ".pc-t{font-size:13px;font-weight:700;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}"
                + ".pc-s{font-size:11.5px;color:var(--muted)}"
                + ".ut-bg{position:fixed;inset:0;z-index:90;background:rgba(0,0,0,0.48);backdrop-filter:blur(3px);display:none;align-items:center;justify-content:center;padding:16px}"
                + ".ut-bg.open{display:flex}"
                + ".ut-modal{width:100%;max-width:340px;background:var(--card);border:1px solid var(--border);border-radius:16px;padding:18px;display:flex;flex-direction:column;gap:12px;box-shadow:0 20px 50px rgba(0,0,0,0.4)}"
                + ".ut-t{font-size:16px;font-weight:700}"
                + ".card{background:var(--card);border:1px solid var(--border);border-radius:16px;overflow:hidden;margin-bottom:14px}"
                + ".row{display:flex;align-items:center;justify-content:space-between;gap:14px;padding:13px 18px;border-bottom:1px solid var(--border);flex-wrap:wrap}"
                + ".row:not(:has(.switch)){flex-direction:column;align-items:flex-start;gap:9px}"
                + ".row:last-child{border-bottom:none}"
                + ".row-title{font-size:14px;font-weight:600;color:var(--fg)}"
                + ".row-desc{font-size:12px;color:var(--muted);margin-top:2px}"
                + ".seg{display:inline-flex;background:var(--hover);border-radius:11px;padding:4px;gap:3px;flex-wrap:wrap}"
                + ".seg button{border:none;background:transparent;color:var(--muted);padding:6px 12px;border-radius:8px;font-size:13px;font-weight:500;cursor:pointer;transition:all .14s;white-space:nowrap;font-family:inherit}"
                + ".seg button.active{background:var(--card);color:var(--fg);box-shadow:0 1px 4px rgba(0,0,0,0.18)}"
                + ".wp-hd{display:flex;align-items:center;justify-content:space-between;width:100%;gap:10px}"
                + ".wp-grid{display:grid;grid-template-columns:repeat(4,minmax(0,1fr));gap:6px;width:100%}"
                + ".wp-folder-btn{display:flex;align-items:center;justify-content:space-between;width:100%;padding:10px 12px;border-radius:11px;border:1px solid var(--border);background:color-mix(in srgb,var(--bg) 52%,transparent);color:var(--fg);font-family:inherit;font-size:13.5px;font-weight:700;cursor:pointer;transition:border-color .14s,background .14s}"
                + ".wp-folder-btn:hover{border-color:var(--accent);background:color-mix(in srgb,var(--accent) 8%,transparent)}"
                + ".wp-folder-l{display:flex;align-items:center;gap:9px}"
                + ".wp-folder-r{display:flex;align-items:center;gap:8px;font-size:11.5px;font-weight:600;color:var(--muted)}"
                + ".wp-folder-chev{display:inline-block;transition:transform .18s ease}"
                + ".wp-folder.open .wp-folder-chev{transform:rotate(90deg)}"
                + ".wp-folder-body{display:none;flex-direction:column;gap:8px;padding-top:10px;width:100%}"
                + ".wp-folder.open .wp-folder-body{display:flex}"
                + ".sea-tabs{display:grid;grid-template-columns:repeat(4,1fr);gap:6px;width:100%;margin-top:2px}"
                + ".sea-tab{padding:7px 8px;border-radius:9px;border:1px solid var(--border);background:color-mix(in srgb,var(--bg) 52%,transparent);color:var(--muted);font-family:inherit;font-size:12.5px;font-weight:700;cursor:pointer;transition:all .14s}"
                + ".sea-tab:hover{color:var(--fg);border-color:var(--accent)}"
                + ".sea-tab.active{background:var(--accent);color:#fff;border-color:var(--accent)}"
                + ".sea-pane{display:none;flex-direction:column;gap:8px;width:100%}"
                + ".sea-pane.active{display:flex}"
                + ".sea-sub{font-size:11.5px;font-weight:700;color:var(--muted);margin-top:4px;letter-spacing:.2px}"
                + ".wp-btn{display:flex;align-items:center;justify-content:center;gap:6px;border:1px solid var(--border);background:var(--hover);color:var(--muted);padding:7px 8px;border-radius:9px;font-size:12px;font-weight:500;cursor:pointer;transition:all .14s;white-space:nowrap;overflow:hidden;text-overflow:ellipsis;font-family:inherit}"
                + ".wp-btn:hover{border-color:color-mix(in srgb,var(--accent) 55%,var(--border));color:var(--fg)}"
                + ".wp-btn.active{background:color-mix(in srgb,var(--accent) 18%,var(--card));border-color:var(--accent);color:var(--fg);font-weight:600;box-shadow:0 0 0 1px color-mix(in srgb,var(--accent) 30%,transparent)}"
                + ".wp-dot{width:8px;height:8px;border-radius:50%;flex-shrink:0}"
                + "@media(max-width:980px){.wp-grid{grid-template-columns:repeat(3,minmax(0,1fr))}}"
                + "@media(max-width:740px){.wp-grid{grid-template-columns:repeat(2,minmax(0,1fr))}}"
                + ".swatches{display:flex;gap:9px;align-items:center;flex-wrap:wrap}"
                + ".swatch{width:28px;height:28px;border-radius:50%;border:2px solid transparent;cursor:pointer;transition:transform .12s}"
                + ".swatch:hover{transform:scale(1.14)}"
                + ".swatch.active{box-shadow:0 0 0 2px var(--card),0 0 0 4px var(--accent)}"
                + ".swatch-pick{width:30px;height:30px;border-radius:50%;border:2px dashed var(--border);cursor:pointer;overflow:hidden;display:inline-flex;align-items:center;justify-content:center;background:conic-gradient(#ef4444,#f59e0b,#10b981,#3b82f6,#8b5cf6,#ef4444)}"
                + ".swatch-pick input{opacity:0;width:100%;height:100%;cursor:pointer}"
                + ".clr-wrap{display:flex;align-items:center;gap:10px}"
                + ".clr-box{width:42px;height:34px;border:1px solid var(--border);border-radius:9px;cursor:pointer;background:transparent;padding:0}"
                + ".rng-wrap{display:flex;align-items:center;gap:12px;width:100%;max-width:100%}"
                + ".rng{flex:1;accent-color:var(--accent);cursor:pointer}"
                + ".rng-v{width:48px;text-align:right;font-size:13px;font-weight:600;color:var(--muted);font-variant-numeric:tabular-nums}"
                + ".txt-in{height:40px;width:100%;max-width:100%;border-radius:11px;border:1px solid var(--border);background:var(--bg);color:var(--fg);font-family:inherit;font-size:14px;padding:0 13px;outline:none}"
                + ".txt-in:focus{border-color:var(--accent)}"
                + ".css-ta{width:100%;min-height:110px;resize:vertical;border-radius:11px;border:1px solid var(--border);background:var(--bg);color:var(--fg);font-family:Consolas,monospace;font-size:12px;line-height:1.4;padding:10px;outline:none;margin-top:8px}"
                + ".css-ta:focus{border-color:var(--accent)}"
                + ".switch{position:relative;display:inline-block;width:48px;height:26px;flex-shrink:0}"
                + ".switch input{opacity:0;width:0;height:0}"
                + ".slider{position:absolute;inset:0;background:var(--border);border-radius:26px;cursor:pointer;transition:.2s}"
                + ".slider:before{content:\"\";position:absolute;width:20px;height:20px;left:3px;bottom:3px;background:#fff;border-radius:50%;transition:.2s}"
                + ".switch input:checked+.slider{background:var(--accent)}"
                + ".switch input:checked+.slider:before{transform:translateX(22px)}"
                + ".btn-reset{border:1px solid var(--border);background:var(--card);color:var(--fg);padding:7px 14px;border-radius:10px;font-size:13px;font-weight:500;cursor:pointer;font-family:inherit}"
                + ".btn-reset:hover{background:var(--hover)}"
                + ".btn-pri{border:none;background:var(--accent);color:#FFFFFF;padding:8px 15px;border-radius:10px;font-size:13px;font-weight:600;cursor:pointer;font-family:inherit}"
                + ".btn-pri:hover{opacity:0.9}"
                + ".bind-grp{font-size:12px;font-weight:700;text-transform:uppercase;letter-spacing:0.6px;color:var(--muted);margin:18px 0 8px 2px}"
                + "#sec-binds .row{flex-direction:row;align-items:center;justify-content:space-between;gap:16px}"
                + ".bind-btn{min-width:128px;height:34px;padding:0 12px;border-radius:10px;border:1px solid var(--border);background:" + (dark ? "rgba(255,255,255,0.05)" : "#F8F9FA") + ";color:var(--fg);font-family:Consolas,\"Segoe UI\",monospace;font-size:12.5px;font-weight:600;cursor:pointer;transition:border-color .14s,background .14s,color .14s,box-shadow .14s;white-space:nowrap}"
                + ".bind-btn:hover{border-color:var(--accent);background:color-mix(in srgb,var(--accent) 12%,transparent)}"
                + ".bind-btn.rec{border-color:var(--accent);background:color-mix(in srgb,var(--accent) 20%,transparent);color:var(--accent);box-shadow:0 0 0 3px color-mix(in srgb,var(--accent) 24%,transparent)}"
                + ".bind-btn.off{color:var(--muted);font-family:inherit;font-weight:500}"
                + ".bind-hint{font-size:12.5px;color:var(--muted);margin:-6px 0 14px}"
                + ".toast{position:fixed;bottom:22px;right:26px;background:var(--accent);color:#fff;padding:10px 16px;border-radius:12px;font-size:13px;font-weight:600;box-shadow:0 10px 26px rgba(0,0,0,0.3);opacity:0;transform:translateY(10px);transition:all .2s;pointer-events:none;z-index:99}"
                + ".toast.show{opacity:1;transform:translateY(0)}"
                + "@media(max-width:740px){.layout{grid-template-columns:1fr}.sidebar{border-right:none;border-bottom:1px solid var(--border)}.content{padding:20px 16px}}"
                + "</style></head><body>"
                + "<div class=\"layout\">"
                + "<aside class=\"sidebar\">"
                + "<div class=\"side-title\">Настройки</div>"
                + "<button class=\"nav-item" + (openGeneral ? " active" : "") + "\" id=\"nav-general\" type=\"button\" onclick=\"showSec('general')\">Основные настройки</button>"
                + "<button class=\"nav-item" + (openCustom ? " active" : "") + "\" id=\"nav-custom\" type=\"button\" onclick=\"showSec('custom')\">Кастомизация</button>"
                + "<button class=\"nav-item" + (openBinds ? " active" : "") + "\" id=\"nav-binds\" type=\"button\" onclick=\"showSec('binds')\">Бинды</button>"
                + "</aside>"
                + "<main class=\"content\">"
                + "<section class=\"sec" + (openGeneral ? " active" : "") + "\" id=\"sec-general\">"
                + "<div class=\"page-hd\"><h1 class=\"page-h\">Основные настройки</h1></div>"
                + "<div class=\"card\">"
                + "<div class=\"row\"><div><div class=\"row-title\">Тема оформления</div><div class=\"row-desc\">" + Esc(sysThemeDesc) + "</div></div>"
                + themeSegHtml + "</div>"
                + "<div class=\"row\"><div><div class=\"row-title\">Режим ячеек</div><div class=\"row-desc\">Показывать сайты, картинки, видео и покупки одновременно в 4 колонках</div></div>"
                + "<label class=\"switch\"><input type=\"checkbox\"" + (searchCellMode ? " checked" : "") + " onchange=\"setOpt('search_cell_mode',this.checked)\"><span class=\"slider\"></span></label></div>"
                + "<div class=\"row\"><div><div class=\"row-title\">Включить новые вкладки</div><div class=\"row-desc\">Кнопка «+» во вкладках и создание через F1</div></div>"
                + "<label class=\"switch\"><input type=\"checkbox\"" + (allowNewTabs ? " checked" : "") + " onchange=\"setOpt('allow_new_tabs',this.checked)\"><span class=\"slider\"></span></label></div>"
                + "<div class=\"row\"><div><div class=\"row-title\">Панель с ИИ</div><div class=\"row-desc\">Боковая панель с Gemini, DeepSeek, ChatGPT, Perplexity — выключите, чтобы убрать</div></div>"
                + "<label class=\"switch\"><input type=\"checkbox\"" + (showAiRail ? " checked" : "") + " onchange=\"setOpt('show_ai_rail',this.checked)\"><span class=\"slider\"></span></label></div>"
                + "<div class=\"row\"><div><div class=\"row-title\">Автозапуск в фоне (для Win+W)</div><div class=\"row-desc\">Запускать скрыто при входе в Windows, чтобы Win+W сразу открывал браузер</div></div>"
                + "<label class=\"switch\"><input type=\"checkbox\"" + (cfg.AutoStartBackground ? " checked" : "") + " onchange=\"setOpt('autostart_bg',this.checked)\"><span class=\"slider\"></span></label></div>"
                + "<div class=\"row\"><div><div class=\"row-title\">Версия TerraLume</div><div class=\"row-desc\">Текущая версия: v" + Esc(AutoUpdater.CurrentVersion) + "</div></div>"
                + "<button type=\"button\" class=\"btn-reset\" onclick=\"sendMsg({action:'check_update'})\">Проверить обновления</button></div>"
                + "</div></section>"
                + "<section class=\"sec" + (openCustom ? " active" : "") + "\" id=\"sec-custom\">"
                + "<div class=\"cust-split\">"
                + "<div class=\"cust-left\">"
                + "<div class=\"page-hd\"><h1 class=\"page-h\">Кастомизация</h1>"
                + "<div class=\"hd-acts\">"
                + "<button type=\"button\" class=\"btn-reset\" onclick=\"sendMsg({action:'reset'})\">Сбросить</button>"
                + "</div></div>"
                // Вкладки разделов
                + "<div class=\"tabs\">"
                + "<button type=\"button\" class=\"tab" + (cTab == "themes" ? " active" : "") + "\" data-t=\"themes\" onclick=\"showCTab('themes')\">Темы</button>"
                + "<button type=\"button\" class=\"tab" + (cTab == "colors" ? " active" : "") + "\" data-t=\"colors\" onclick=\"showCTab('colors')\">Цвета и шрифт</button>"
                + "<button type=\"button\" class=\"tab" + (cTab == "bg" ? " active" : "") + "\" data-t=\"bg\" onclick=\"showCTab('bg')\">Фон и обои</button>"
                + "<button type=\"button\" class=\"tab" + (cTab == "clock" ? " active" : "") + "\" data-t=\"clock\" onclick=\"showCTab('clock')\">Часы и текст</button>"
                + "<button type=\"button\" class=\"tab" + (cTab == "widgets" ? " active" : "") + "\" data-t=\"widgets\" onclick=\"showCTab('widgets')\">Ярлыки и блоки</button>"
                + "<button type=\"button\" class=\"tab" + (cTab == "music" ? " active" : "") + "\" data-t=\"music\" onclick=\"showCTab('music')\">Фоновая музыка</button>"
                + "</div>"
                // 1. Темы
                + "<div class=\"cpane" + (cTab == "themes" ? " active" : "") + "\" id=\"cp-themes\">"
                + "<div class=\"t-cell\"><div class=\"t-cell-h\"><span>Готовые темы</span><span class=\"t-cnt\">21</span></div><div class=\"preset-grid\">" + readyThemesHtml + "</div></div>"
                + "<div class=\"t-cell\"><div class=\"t-cell-h\"><span>Свои темы</span><span class=\"t-cnt\">" + userThemes.Count + "</span></div><div class=\"preset-grid\">" + myThemesHtml + "</div></div>"
                + "</div>"
                // 2. Цвета и шрифт
                + "<div class=\"cpane" + (cTab == "colors" ? " active" : "") + "\" id=\"cp-colors\"><div class=\"card\">"
                + "<div class=\"row\"><div><div class=\"row-title\">Тема оформления</div><div class=\"row-desc\">" + Esc(sysThemeDesc) + "</div></div>"
                + themeSegHtml + "</div>"
                + "<div class=\"row\"><div><div class=\"row-title\">Основной акцент</div><div class=\"row-desc\">24 готовых цвета или любой свой</div></div><div class=\"swatches\">" + swHtml.ToString() + "</div></div>"
                + "<div class=\"row\"><div><div class=\"row-title\">Шрифт</div><div class=\"row-desc\">20 системных шрифтов для интерфейса</div></div><div class=\"seg\">" + fontBtns.ToString() + "</div></div>"
                + "<div class=\"row\"><div><div class=\"row-title\">Масштаб главной</div><div class=\"row-desc\">Размер текста, часов и поиска</div></div>"
                + "<div class=\"seg\">"
                + "<button type=\"button\" class=\"" + (fontScale == 90 ? "active" : "") + "\" onclick=\"setOpt('font_scale',90)\">90%</button>"
                + "<button type=\"button\" class=\"" + (fontScale == 100 ? "active" : "") + "\" onclick=\"setOpt('font_scale',100)\">100%</button>"
                + "<button type=\"button\" class=\"" + (fontScale == 110 ? "active" : "") + "\" onclick=\"setOpt('font_scale',110)\">110%</button>"
                + "<button type=\"button\" class=\"" + (fontScale == 120 ? "active" : "") + "\" onclick=\"setOpt('font_scale',120)\">120%</button>"
                + "</div></div>"
                + "</div></div>"
                // 3. Фон и обои
                + "<div class=\"cpane" + (cTab == "bg" ? " active" : "") + "\" id=\"cp-bg\"><div class=\"card\">"
                + "<div class=\"row\"><div class=\"wp-hd\"><div><div class=\"row-title\">Стиль фона</div><div class=\"row-desc\">20 обычных фонов для главной страницы</div></div></div>"
                + "<div class=\"wp-grid\">"
                + WpBtn("home_bg_style", "glow", "Сияние", bgStyle == "glow", "radial-gradient(circle," + accent + ",#1e1b4b)")
                + WpBtn("home_bg_style", "aurora", "Аврора", bgStyle == "aurora", "linear-gradient(135deg," + accent + "," + accent2 + ",#ec4899)")
                + WpBtn("home_bg_style", "sunset", "Закат", bgStyle == "sunset", "linear-gradient(180deg,#fb923c,#e11d48)")
                + WpBtn("home_bg_style", "mesh", "Меш", bgStyle == "mesh", "linear-gradient(135deg," + accent + ",#38bdf8," + accent2 + ")")
                + WpBtn("home_bg_style", "dots", "Точки", bgStyle == "dots", "#94a3b8")
                + WpBtn("home_bg_style", "grid", "Сетка", bgStyle == "grid", "#64748b")
                + WpBtn("home_bg_style", "waves", "Волны", bgStyle == "waves", "linear-gradient(135deg," + accent + ",#0ea5e9)")
                + WpBtn("home_bg_style", "solid", "Чистый", bgStyle == "solid", dark ? "#2a2d35" : "#e2e8f0")
                + WpBtn("home_bg_style", "spotlight", "Прожектор", bgStyle == "spotlight", "radial-gradient(circle at 50% 20%," + accent + ",#09090b)")
                + WpBtn("home_bg_style", "horizon", "Горизонт", bgStyle == "horizon", "linear-gradient(180deg,#0f172a," + accent2 + ",#0f172a)")
                + WpBtn("home_bg_style", "diagonal", "Диагональ", bgStyle == "diagonal", "linear-gradient(135deg," + accent + "," + accent2 + ")")
                + WpBtn("home_bg_style", "rings", "Кольца", bgStyle == "rings", "radial-gradient(circle,transparent 35%," + accent + " 55%,transparent 70%)")
                + WpBtn("home_bg_style", "blueprint", "Чертёж", bgStyle == "blueprint", "#3b82f6")
                + WpBtn("home_bg_style", "stripes", "Полосы", bgStyle == "stripes", "repeating-linear-gradient(-45deg," + accent + " 0 3px,transparent 3px 6px)")
                + WpBtn("home_bg_style", "hex", "Соты", bgStyle == "hex", "#818cf8")
                + WpBtn("home_bg_style", "cosmos", "Космос", bgStyle == "cosmos", "linear-gradient(135deg,#7c3aed,#0ea5e9)")
                + WpBtn("home_bg_style", "emerald", "Изумруд", bgStyle == "emerald", "linear-gradient(135deg,#10b981,#0d9488)")
                + WpBtn("home_bg_style", "crimson", "Рубин", bgStyle == "crimson", "linear-gradient(135deg,#e11d48,#f43f5e)")
                + WpBtn("home_bg_style", "ocean", "Океан", bgStyle == "ocean", "linear-gradient(135deg,#38bdf8,#2563eb)")
                + WpBtn("home_bg_style", "paper", "Графит", bgStyle == "paper", "#6b7280")
                + "</div></div>"
                + "<div class=\"row\"><div class=\"wp-hd\"><div><div class=\"row-title\">Живые обои</div><div class=\"row-desc\">20 анимированных фонов (60 FPS)</div></div>"
                + "<button type=\"button\" class=\"" + (bgStyle != "live" ? "btn-pri" : "btn-reset") + "\" onclick=\"setOpt('live_wallpaper','off')\">" + (bgStyle != "live" ? "Выключено" : "Выкл") + "</button></div>"
                + "<div class=\"wp-grid\">"
                + WpBtn("live_wallpaper", "stars", "Звёзды", bgStyle == "live" && liveWp == "stars", "radial-gradient(circle,#fff,#312e81)")
                + WpBtn("live_wallpaper", "nebula", "Туманность", bgStyle == "live" && liveWp == "nebula", "linear-gradient(135deg," + accent + "," + accent2 + ")")
                + WpBtn("live_wallpaper", "rain", "Дождь", bgStyle == "live" && liveWp == "rain", "#38bdf8")
                + WpBtn("live_wallpaper", "particles", "Частицы", bgStyle == "live" && liveWp == "particles", accent2)
                + WpBtn("live_wallpaper", "matrix", "Матрица", bgStyle == "live" && liveWp == "matrix", "#22c55e")
                + WpBtn("live_wallpaper", "sakura", "Сакура", bgStyle == "live" && liveWp == "sakura", "#f472b6")
                + WpBtn("live_wallpaper", "aurora_live", "Сияние", bgStyle == "live" && liveWp == "aurora_live", "linear-gradient(135deg,#2dd4bf,#818cf8)")
                + WpBtn("live_wallpaper", "ocean_live", "Волны", bgStyle == "live" && liveWp == "ocean_live", "#0284c7")
                + WpBtn("live_wallpaper", "snow", "Снег", bgStyle == "live" && liveWp == "snow", "#e2e8f0")
                + WpBtn("live_wallpaper", "fireflies", "Светлячки", bgStyle == "live" && liveWp == "fireflies", "#facc15")
                + WpBtn("live_wallpaper", "bubbles", "Пузырьки", bgStyle == "live" && liveWp == "bubbles", "#67e8f9")
                + WpBtn("live_wallpaper", "meteors", "Метеоры", bgStyle == "live" && liveWp == "meteors", "linear-gradient(135deg,#fff,#818cf8)")
                + WpBtn("live_wallpaper", "bokeh", "Боке", bgStyle == "live" && liveWp == "bokeh", "linear-gradient(135deg,#f472b6,#a78bfa)")
                + WpBtn("live_wallpaper", "hex_live", "Соты", bgStyle == "live" && liveWp == "hex_live", accent)
                + WpBtn("live_wallpaper", "tunnel", "Туннель", bgStyle == "live" && liveWp == "tunnel", "radial-gradient(circle,#fff," + accent + ")")
                + WpBtn("live_wallpaper", "confetti", "Конфетти", bgStyle == "live" && liveWp == "confetti", "conic-gradient(#f43f5e,#f59e0b,#10b981,#3b82f6,#a855f7)")
                + WpBtn("live_wallpaper", "ember", "Искры", bgStyle == "live" && liveWp == "ember", "linear-gradient(180deg,#facc15,#ea580c)")
                + WpBtn("live_wallpaper", "radar", "Радар", bgStyle == "live" && liveWp == "radar", "#10b981")
                + WpBtn("live_wallpaper", "net_grid", "Сетка", bgStyle == "live" && liveWp == "net_grid", "linear-gradient(180deg," + accent2 + "," + accent + ")")
                + WpBtn("live_wallpaper", "equalizer", "Ритм", bgStyle == "live" && liveWp == "equalizer", "linear-gradient(180deg," + accent2 + "," + accent + ")")
                + "</div></div>"
                + "<div class=\"row\"><div class=\"wp-hd\"><div><div class=\"row-title\">Интерактивные обои (курсор)</div><div class=\"row-desc\">20 фонов, которые реагируют на движение и клики мыши (60 FPS)</div></div>"
                + "<button type=\"button\" class=\"" + (bgStyle != "cursor" ? "btn-pri" : "btn-reset") + "\" onclick=\"setOpt('cursor_wallpaper','off')\">" + (bgStyle != "cursor" ? "Выключено" : "Выкл") + "</button></div>"
                + "<div class=\"wp-grid\">"
                + WpBtn("cursor_wallpaper", "cur_spotlight", "Фонарь", bgStyle == "cursor" && curWp == "cur_spotlight", "radial-gradient(circle," + accent + ",#090a12)")
                + WpBtn("cursor_wallpaper", "cur_repel", "Отталкивание", bgStyle == "cursor" && curWp == "cur_repel", "linear-gradient(135deg," + accent + "," + accent2 + ")")
                + WpBtn("cursor_wallpaper", "cur_attract", "Магнит", bgStyle == "cursor" && curWp == "cur_attract", accent)
                + WpBtn("cursor_wallpaper", "cur_trail", "След", bgStyle == "cursor" && curWp == "cur_trail", "linear-gradient(90deg,transparent," + accent + "," + accent2 + ")")
                + WpBtn("cursor_wallpaper", "cur_ripples", "Круги", bgStyle == "cursor" && curWp == "cur_ripples", "#38bdf8")
                + WpBtn("cursor_wallpaper", "cur_constellation", "Паутина", bgStyle == "cursor" && curWp == "cur_constellation", "#818cf8")
                + WpBtn("cursor_wallpaper", "cur_parallax", "Параллакс", bgStyle == "cursor" && curWp == "cur_parallax", "linear-gradient(135deg," + accent2 + "," + accent + ")")
                + WpBtn("cursor_wallpaper", "cur_tiltgrid", "Наклон", bgStyle == "cursor" && curWp == "cur_tiltgrid", "#64748b")
                + WpBtn("cursor_wallpaper", "cur_sparks", "Искры", bgStyle == "cursor" && curWp == "cur_sparks", "linear-gradient(180deg,#facc15,#f97316)")
                + WpBtn("cursor_wallpaper", "cur_bubbles", "Пузыри", bgStyle == "cursor" && curWp == "cur_bubbles", "#67e8f9")
                + WpBtn("cursor_wallpaper", "cur_gravity", "Гравитация", bgStyle == "cursor" && curWp == "cur_gravity", "radial-gradient(circle,#fff," + accent + ")")
                + WpBtn("cursor_wallpaper", "cur_lens", "Линза", bgStyle == "cursor" && curWp == "cur_lens", "#a78bfa")
                + WpBtn("cursor_wallpaper", "cur_compass", "Компас", bgStyle == "cursor" && curWp == "cur_compass", "#2dd4bf")
                + WpBtn("cursor_wallpaper", "cur_wave", "Волна", bgStyle == "cursor" && curWp == "cur_wave", "linear-gradient(90deg," + accent + "," + accent2 + ")")
                + WpBtn("cursor_wallpaper", "cur_glowgrid", "Неон-сетка", bgStyle == "cursor" && curWp == "cur_glowgrid", "#c084fc")
                + WpBtn("cursor_wallpaper", "cur_petals", "Лепестки", bgStyle == "cursor" && curWp == "cur_petals", "#f472b6")
                + WpBtn("cursor_wallpaper", "cur_vortex", "Вихрь", bgStyle == "cursor" && curWp == "cur_vortex", "conic-gradient(" + accent + "," + accent2 + "," + accent + ")")
                + WpBtn("cursor_wallpaper", "cur_aurora", "Шлейф", bgStyle == "cursor" && curWp == "cur_aurora", "radial-gradient(circle," + accent2 + "," + accent + ",#090a12)")
                + WpBtn("cursor_wallpaper", "cur_crosshair", "Прицел", bgStyle == "cursor" && curWp == "cur_crosshair", "#10b981")
                + WpBtn("cursor_wallpaper", "cur_prism", "Призма", bgStyle == "cursor" && curWp == "cur_prism", "linear-gradient(135deg,#f472b6,#818cf8)")
                + "</div></div>"
                + "<div class=\"row\"><div class=\"wp-folder" + (bgStyle == "season" ? " open" : "") + "\" id=\"seasonFolder\" style=\"width:100%\">"
                + "<button type=\"button\" class=\"wp-folder-btn\" onclick=\"document.getElementById('seasonFolder').classList.toggle('open')\">"
                + "<span class=\"wp-folder-l\"><svg width=\"16\" height=\"16\" viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"" + accent + "\" stroke-width=\"2\" stroke-linejoin=\"round\"><path d=\"M3 7a2 2 0 0 1 2-2h4l2 2h8a2 2 0 0 1 2 2v8a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V7z\"/></svg><span>Сезоны</span></span>"
                + "<span class=\"wp-folder-r\"><span>120 обоев</span><span class=\"wp-folder-chev\">▸</span></span>"
                + "</button>"
                + "<div class=\"wp-folder-body\">"
                + "<div class=\"wp-hd\"><div class=\"row-desc\">По 10 обычных, живых и интерактивных в каждом сезоне</div>"
                + "<button type=\"button\" class=\"" + (bgStyle != "season" ? "btn-pri" : "btn-reset") + "\" onclick=\"setOpt('season_wallpaper','off')\">Выкл</button></div>"
                + SeasonWallpapers.RenderSeasonTabsHtml(bgStyle, seasonWp)
                + "</div></div></div>"
                + "<div class=\"row\"><div><div class=\"row-title\">Второй цвет градиента</div><div class=\"row-desc\">Для Авроры, Заката, Меша и логотипа</div></div>"
                + "<div class=\"clr-wrap\"><input type=\"color\" class=\"clr-box\" value=\"" + Esc(accent2) + "\" onchange=\"setOpt('accent2',this.value)\">" + (!string.IsNullOrEmpty(cfg.Accent2) ? "<button type=\"button\" class=\"btn-reset\" onclick=\"setOpt('accent2','')\">Сброс</button>" : "") + "</div></div>"
                + "<div class=\"row\"><div><div class=\"row-title\">Свой цвет фона</div><div class=\"row-desc\">Переопределяет фон главной, настроек и загрузки</div></div>"
                + "<div class=\"clr-wrap\"><input type=\"color\" class=\"clr-box\" value=\"" + Esc(string.IsNullOrEmpty(customBg) ? (dark ? "#1C1D20" : "#F8FAFC") : customBg) + "\" onchange=\"setOpt('custom_bg',this.value)\">" + (!string.IsNullOrEmpty(customBg) ? "<button type=\"button\" class=\"btn-reset\" onclick=\"setOpt('custom_bg','')\">По умолчанию</button>" : "") + "</div></div>"
                + "<div class=\"row\"><div><div class=\"row-title\">Свои обои</div><div class=\"row-desc\">" + (hasWp ? "Фото загружено (PNG/JPG/WebP/GIF, до 6 МБ)" : "Загрузите любую картинку с ПК") + "</div></div>"
                + "<div class=\"hd-acts\"><button type=\"button\" class=\"btn-pri\" onclick=\"sendMsg({action:'pick_wallpaper'})\">Выбрать фото…</button>" + (hasWp ? "<button type=\"button\" class=\"btn-reset\" onclick=\"sendMsg({action:'clear_wallpaper'})\">Убрать</button>" : "") + "</div></div>"
                + "<div class=\"row\"><div><div class=\"row-title\">Масштаб обоев</div><div class=\"row-desc\">Как заполнять экран картинкой</div></div>"
                + "<div class=\"seg\">"
                + "<button type=\"button\" class=\"" + (wpFit == "cover" ? "active" : "") + "\" onclick=\"setOpt('wallpaper_fit','cover')\">Заполнить</button>"
                + "<button type=\"button\" class=\"" + (wpFit == "contain" ? "active" : "") + "\" onclick=\"setOpt('wallpaper_fit','contain')\">Вписать</button>"
                + "<button type=\"button\" class=\"" + (wpFit == "tile" ? "active" : "") + "\" onclick=\"setOpt('wallpaper_fit','tile')\">Плитка</button>"
                + "</div></div>"
                + "<div class=\"row\"><div><div class=\"row-title\">Затемнение обоев</div><div class=\"row-desc\">Для контрастности часов и текста</div></div>"
                + "<div class=\"rng-wrap\"><input type=\"range\" class=\"rng\" min=\"0\" max=\"85\" step=\"5\" value=\"" + wpDim + "\" oninput=\"document.getElementById('dimV').textContent=this.value+'%';var d=document.getElementById('pvDim');if(d){d.style.display='block';d.style.background='rgba(0,0,0,'+(this.value/100)+')';}\" onchange=\"setOpt('wallpaper_dim',parseInt(this.value))\"><span class=\"rng-v\" id=\"dimV\">" + wpDim + "%</span></div></div>"
                + "<div class=\"row\"><div><div class=\"row-title\">Размытие обоев</div><div class=\"row-desc\">Эффект мягкого фокуса на фоне</div></div>"
                + "<div class=\"rng-wrap\"><input type=\"range\" class=\"rng\" min=\"0\" max=\"20\" step=\"1\" value=\"" + wpBlur + "\" oninput=\"document.getElementById('blurV').textContent=this.value+'px';var b=document.getElementById('pvBg');if(b){b.style.filter='blur('+this.value+'px)';b.style.transform='scale(1.06)';}\" onchange=\"setOpt('wallpaper_blur',parseInt(this.value))\"><span class=\"rng-v\" id=\"blurV\">" + wpBlur + "px</span></div></div>"
                + "</div></div>"
                // 4. Часы и текст
                + "<div class=\"cpane" + (cTab == "clock" ? " active" : "") + "\" id=\"cp-clock\"><div class=\"card\">"
                + "<div class=\"row\"><div><div class=\"row-title\">Свой текст заголовка</div><div class=\"row-desc\">Заменяет «TerraLume» на главной</div></div>"
                + "<input type=\"text\" class=\"txt-in\" maxlength=\"32\" placeholder=\"TerraLume\" value=\"" + Esc(customTitle) + "\" onchange=\"setOpt('home_custom_title',this.value)\"></div>"
                + "<div class=\"row\"><div><div class=\"row-title\">Подсказка в поиске</div><div class=\"row-desc\">Текст внутри пустой строки поиска</div></div>"
                + "<input type=\"text\" class=\"txt-in\" maxlength=\"48\" placeholder=\"Поиск в TerraLume или адрес сайта\" value=\"" + Esc(searchPh) + "\" onchange=\"setOpt('home_search_placeholder',this.value)\"></div>"
                + "<div class=\"row\"><div><div class=\"row-title\">Стиль часов</div><div class=\"row-desc\">Размер, секунды или скрытие</div></div>"
                + "<div class=\"seg\">"
                + "<button type=\"button\" class=\"" + (clockStyle == "large" ? "active" : "") + "\" onclick=\"setOpt('clock_style','large')\">Крупные</button>"
                + "<button type=\"button\" class=\"" + (clockStyle == "compact" ? "active" : "") + "\" onclick=\"setOpt('clock_style','compact')\">Компакт</button>"
                + "<button type=\"button\" class=\"" + (clockStyle == "seconds" ? "active" : "") + "\" onclick=\"setOpt('clock_style','seconds')\">Секунды</button>"
                + "<button type=\"button\" class=\"" + (clockStyle == "minimal" ? "active" : "") + "\" onclick=\"setOpt('clock_style','minimal')\">Мини</button>"
                + "<button type=\"button\" class=\"" + (clockStyle == "hidden" ? "active" : "") + "\" onclick=\"setOpt('clock_style','hidden')\">Скрыть</button>"
                + "</div></div>"
                + "<div class=\"row\"><div><div class=\"row-title\">Начертание часов</div><div class=\"row-desc\">Стиль шрифта для цифр времени</div></div>"
                + "<div class=\"seg\">"
                + "<button type=\"button\" class=\"" + (clockFont == "same" ? "active" : "") + "\" onclick=\"setOpt('clock_font','same')\">Как везде</button>"
                + "<button type=\"button\" class=\"" + (clockFont == "thin" ? "active" : "") + "\" onclick=\"setOpt('clock_font','thin')\">Тонкий</button>"
                + "<button type=\"button\" class=\"" + (clockFont == "bold" ? "active" : "") + "\" onclick=\"setOpt('clock_font','bold')\">Жирный</button>"
                + "<button type=\"button\" class=\"" + (clockFont == "mono" ? "active" : "") + "\" onclick=\"setOpt('clock_font','mono')\">Моно</button>"
                + "<button type=\"button\" class=\"" + (clockFont == "serif" ? "active" : "") + "\" onclick=\"setOpt('clock_font','serif')\">С засечками</button>"
                + "</div></div>"
                + "<div class=\"row\"><div><div class=\"row-title\">Показывать дату</div><div class=\"row-desc\">День недели и число под часами</div></div>"
                + "<label class=\"switch\"><input type=\"checkbox\"" + (showDate ? " checked" : "") + " onchange=\"setOpt('show_clock_date',this.checked)\"><span class=\"slider\"></span></label></div>"
                + "<div class=\"row\"><div><div class=\"row-title\">Приветствие</div><div class=\"row-desc\">Доброе утро / день / вечер / ночи + ваш юзернейм</div></div>"
                + "<label class=\"switch\"><input type=\"checkbox\"" + (showGreeting ? " checked" : "") + " onchange=\"setOpt('home_greeting',this.checked)\"><span class=\"slider\"></span></label></div>"
                + "<div class=\"row\"><div><div class=\"row-title\">Показывать заголовок</div><div class=\"row-desc\">Логотип над строкой поиска на главной</div></div>"
                + "<label class=\"switch\"><input type=\"checkbox\"" + (showHomeLogo ? " checked" : "") + " onchange=\"setOpt('show_home_logo',this.checked)\"><span class=\"slider\"></span></label></div>"
                + "</div></div>"
                // 5. Ярлыки и блоки
                + "<div class=\"cpane" + (cTab == "widgets" ? " active" : "") + "\" id=\"cp-widgets\"><div class=\"card\">"
                + "<div class=\"row\"><div><div class=\"row-title\">Форма ярлыков</div><div class=\"row-desc\">Внешний вид плиток сайтов</div></div>"
                + "<div class=\"seg\">"
                + "<button type=\"button\" class=\"" + (scShape == "rounded" ? "active" : "") + "\" onclick=\"setOpt('shortcut_shape','rounded')\">Скруглённые</button>"
                + "<button type=\"button\" class=\"" + (scShape == "circle" ? "active" : "") + "\" onclick=\"setOpt('shortcut_shape','circle')\">Круглые</button>"
                + "<button type=\"button\" class=\"" + (scShape == "pill" ? "active" : "") + "\" onclick=\"setOpt('shortcut_shape','pill')\">Капсулы</button>"
                + "<button type=\"button\" class=\"" + (scShape == "square" ? "active" : "") + "\" onclick=\"setOpt('shortcut_shape','square')\">Квадратные</button>"
                + "</div></div>"
                + "<div class=\"row\"><div><div class=\"row-title\">Размер ярлыков</div><div class=\"row-desc\">Компактные, средние или крупные иконки</div></div>"
                + "<div class=\"seg\">"
                + "<button type=\"button\" class=\"" + (scSize == "sm" ? "active" : "") + "\" onclick=\"setOpt('shortcut_size','sm')\">Малые</button>"
                + "<button type=\"button\" class=\"" + (scSize == "md" ? "active" : "") + "\" onclick=\"setOpt('shortcut_size','md')\">Средние</button>"
                + "<button type=\"button\" class=\"" + (scSize == "lg" ? "active" : "") + "\" onclick=\"setOpt('shortcut_size','lg')\">Крупные</button>"
                + "</div></div>"
                + "<div class=\"row\"><div><div class=\"row-title\">Подписи под ярлыками</div><div class=\"row-desc\">Показывать названия сайтов</div></div>"
                + "<label class=\"switch\"><input type=\"checkbox\"" + (scLabels ? " checked" : "") + " onchange=\"setOpt('shortcut_labels',this.checked)\"><span class=\"slider\"></span></label></div>"
                + "<div class=\"row\"><div><div class=\"row-title\">Позиция плеера</div><div class=\"row-desc\">Где показывать плеер во время музыки</div></div>"
                + "<div class=\"seg\">"
                + "<button type=\"button\" class=\"" + (playerPos == "bottom" ? "active" : "") + "\" onclick=\"setOpt('home_player_pos','bottom')\">Внизу по центру</button>"
                + "<button type=\"button\" class=\"" + (playerPos == "bottom-right" ? "active" : "") + "\" onclick=\"setOpt('home_player_pos','bottom-right')\">Справа внизу</button>"
                + "<button type=\"button\" class=\"" + (playerPos == "top-left" ? "active" : "") + "\" onclick=\"setOpt('home_player_pos','top-left')\">Слева сверху</button>"
                + "</div></div>"
                + "<div class=\"row\"><div><div class=\"row-title\">Плеер музыки</div><div class=\"row-desc\">Появляется, когда играет аудио во вкладке</div></div>"
                + "<label class=\"switch\"><input type=\"checkbox\"" + (showPlayer ? " checked" : "") + " onchange=\"setOpt('show_home_player',this.checked)\"><span class=\"slider\"></span></label></div>"
                + "<div class=\"row\"><div><div class=\"row-title\">Ярлыки сайтов</div><div class=\"row-desc\">Плитки быстрого доступа под поиском</div></div>"
                + "<label class=\"switch\"><input type=\"checkbox\"" + (showShortcuts ? " checked" : "") + " onchange=\"setOpt('show_home_shortcuts',this.checked)\"><span class=\"slider\"></span></label></div>"
                + "<div class=\"row\"><div><div class=\"row-title\">Обзор от ИИ в поиске</div><div class=\"row-desc\">Карточка с кратким ответом над сайтами</div></div>"
                + "<label class=\"switch\"><input type=\"checkbox\"" + (showAi ? " checked" : "") + " onchange=\"setOpt('show_ai_overview',this.checked)\"><span class=\"slider\"></span></label></div>"
                + "<div class=\"row\"><div><div class=\"row-title\">Панель закреплённых</div><div class=\"row-desc\">Полоса закладок под строкой адреса</div></div>"
                + "<label class=\"switch\"><input type=\"checkbox\"" + (showPinned ? " checked" : "") + " onchange=\"setOpt('show_pinned_bar',this.checked)\"><span class=\"slider\"></span></label></div>"
                + "<div class=\"row\"><div><div class=\"row-title\">Левая панель ИИ</div><div class=\"row-desc\">Боковые кнопки Gemini, DeepSeek, ChatGPT, Perplexity</div></div>"
                + "<label class=\"switch\"><input type=\"checkbox\"" + (showAiRail ? " checked" : "") + " onchange=\"setOpt('show_ai_rail',this.checked)\"><span class=\"slider\"></span></label></div>"
                + "</div></div>"
                // 6. Фоновая музыка (20 процедурных эмбиент-треков + своя музыка файлом или ссылкой)
                + "<div class=\"cpane" + (cTab == "music" ? " active" : "") + "\" id=\"cp-music\"><div class=\"card\">"
                + "<div class=\"row\"><div><div class=\"row-title\">Фоновая музыка</div><div class=\"row-desc\">"
                + (cfg.BgMusicEnabled
                    ? ("Сейчас играет: " + Esc(CustomMusicStore.IsCustomId(cfg.BgMusicTrack) && CustomMusicStore.Get(cfg.BgMusicTrack) != null
                        ? CustomMusicStore.Get(cfg.BgMusicTrack).Title
                        : BgMusicCatalog.Get(cfg.BgMusicTrack).Title))
                    : "20 встроенных атмосфер + свои аудиофайлы и ссылки")
                + "</div></div>"
                + "<label class=\"switch\"><input type=\"checkbox\"" + (cfg.BgMusicEnabled ? " checked" : "") + " onchange=\"setOpt('bg_music_enabled',this.checked)\"><span class=\"slider\"></span></label></div>"
                + "<div class=\"row\"><div><div class=\"row-title\">Громкость</div><div class=\"row-desc\">Регулируется плавно в реальном времени</div></div>"
                + "<div class=\"rng-wrap\"><input type=\"range\" class=\"rng\" min=\"0\" max=\"100\" step=\"1\" value=\"" + cfg.BgMusicVolume + "\" oninput=\"document.getElementById('bgmV').textContent=this.value+'%';setOpt('bg_music_volume',parseInt(this.value));\"><span class=\"rng-v\" id=\"bgmV\">" + cfg.BgMusicVolume + "%</span></div></div>"
                + "<div class=\"row\" style=\"flex-direction:column;align-items:stretch;gap:8px\">"
                + "<div class=\"wp-hd\"><div><div class=\"row-title\">Своя музыка</div><div class=\"row-desc\">MP3, WAV, M4A, OGG, FLAC, прямая ссылка или YouTube (играет фоном)</div></div>"
                + "<button type=\"button\" class=\"btn-pri\" style=\"padding:6px 12px;font-size:12px\" onclick=\"sendMsg({action:'bgm_add_file'})\">Добавить файл</button></div>"
                + "<div style=\"display:flex;gap:6px;flex-wrap:wrap\">"
                + "<input type=\"text\" id=\"bgmUrlInp\" class=\"txt-in\" style=\"flex:2;min-width:170px\" placeholder=\"https://...mp3, поток или ссылка на YouTube\">"
                + "<input type=\"text\" id=\"bgmNameInp\" class=\"txt-in\" style=\"flex:1;min-width:110px\" placeholder=\"Название (необяз.)\">"
                + "<button type=\"button\" class=\"btn-reset\" style=\"padding:6px 14px;font-size:12px\" onclick=\"var u=(document.getElementById('bgmUrlInp').value||'').trim();if(u)sendMsg({action:'bgm_add_url',url:u,title:(document.getElementById('bgmNameInp').value||'').trim()});\">Добавить</button>"
                + "</div>"
                + CustomMusicStore.RenderCustomListHtml(cfg.BgMusicTrack, cfg.BgMusicEnabled)
                + "</div>"
                + "<div class=\"row\"><div class=\"wp-hd\"><div><div class=\"row-title\">Выберите атмосферу</div><div class=\"row-desc\">20 треков · играет на всех вкладках без интернета</div></div>"
                + "<button type=\"button\" class=\"btn-reset\" style=\"padding:5px 12px;font-size:12px\" onclick=\"setOpt('bg_music_enabled',false)\">Выкл</button></div>"
                + BgMusicCatalog.RenderGridHtml(cfg.BgMusicTrack, cfg.BgMusicEnabled)
                + "</div></div></div>"
                + "</div>"
                // Полноэкранный живой предпросмотр главной справа
                + "<div class=\"preview\" id=\"pv\">"
                + ((bgStyle == "live" || bgStyle == "cursor" || (bgStyle == "season" && !seasonIsStaticPv))
                    ? "<canvas class=\"pv-bg\" id=\"pvLiveCanvas\"></canvas>"
                    : ("<div class=\"pv-bg\" id=\"pvBg\" style=\"" + (bgStyle == "image" && !string.IsNullOrEmpty(wpUri) ? ("background-image:url('" + wpUri + "');filter:blur(" + wpBlur + "px);transform:scale(1.06)") : prevBgCss) + "\"></div>"))
                + "<div class=\"pv-dim\" id=\"pvDim\"></div><div class=\"pv-vig\" id=\"pvVig\"></div>"
                + "<span class=\"pv-tag\">Предпросмотр главной</span>"
                + "<div class=\"pv-in\">"
                + (showGreeting ? "<div class=\"pv-grt\" id=\"pvGrt\">" + Esc(prevGreet) + "</div>" : "")
                + (clockStyle != "hidden" ? "<div class=\"pv-clk\">18:45" + (clockStyle == "seconds" ? ":12" : "") + "</div>" : "")
                + (showHomeLogo ? "<div class=\"pv-brand\">" + Esc(prevTitle) + "</div>" : "")
                + "<div class=\"pv-bar\" id=\"pvBar\"><span class=\"pv-ph\">" + Esc(string.IsNullOrEmpty(cfg.HomeSearchPlaceholder) ? "Поиск в TerraLume или адрес сайта" : cfg.HomeSearchPlaceholder) + "</span><div class=\"pv-go\">Найти</div></div>"
                + (showShortcuts ? "<div class=\"pv-scs\"><div class=\"pv-sc\"></div><div class=\"pv-sc\"></div><div class=\"pv-sc\"></div><div class=\"pv-sc\"></div></div>" : "")
                + "</div></div>"
                + "</div>"
                + "</section>"
                + "<section class=\"sec" + (openBinds ? " active" : "") + "\" id=\"sec-binds\">"
                + "<div class=\"page-hd\"><h1 class=\"page-h\">Бинды</h1>"
                + "<div class=\"hd-acts\"><button type=\"button\" class=\"btn-reset\" onclick=\"resetBinds()\">Сбросить бинды</button></div></div>"
                + "<p class=\"bind-hint\">Нажмите на сочетание клавиш и задайте новое. Backspace/Delete — отключить бинд, Escape — отмена.</p>"
                + "<div class=\"bind-grp\">Браузер</div>"
                + "<div class=\"card\">"
                + RenderBindRow("open_browser", "Открыть браузер", "Развернуть и показать окно из любого приложения", cfg.GetBind("open_browser"))
                + "</div>"
                + "<div class=\"bind-grp\">Вкладки и окна</div>"
                + "<div class=\"card\">"
                + RenderBindRow("new_tab", "Новая вкладка", "Создать новую вкладку", cfg.GetBind("new_tab"))
                + RenderBindRow("close_tab", "Закрыть вкладку", "Закрыть текущую вкладку", cfg.GetBind("close_tab"))
                + RenderBindRow("next_tab", "Следующая вкладка", "Переключиться вправо", cfg.GetBind("next_tab"))
                + RenderBindRow("prev_tab", "Предыдущая вкладка", "Переключиться влево", cfg.GetBind("prev_tab"))
                + RenderBindRow("open_home", "Главная страница", "Вернуться на главную", cfg.GetBind("open_home"))
                + RenderBindRow("open_settings", "Настройки", "Открыть вкладку настроек", cfg.GetBind("open_settings"))
                + "</div>"
                + "<div class=\"bind-grp\">Навигация</div>"
                + "<div class=\"card\">"
                + RenderBindRow("reload", "Обновить страницу", "Перезагрузить текущую вкладку", cfg.GetBind("reload"))
                + RenderBindRow("back", "Назад", "Предыдущая страница", cfg.GetBind("back"))
                + RenderBindRow("forward", "Вперёд", "Следующая страница", cfg.GetBind("forward"))
                + "</div>"
                + "<div class=\"bind-grp\">Плеер</div>"
                + "<div class=\"card\">"
                + RenderBindRow("media_play", "Плеер: Пауза / Пуск", "Управлять активным аудио или видео", cfg.GetBind("media_play"))
                + RenderBindRow("media_mute", "Плеер: Звук вкл / выкл", "Заглушить или вернуть звук вкладки", cfg.GetBind("media_mute"))
                + "</div>"
                + "</section></main></div>"
                + "<div class=\"ut-bg\" id=\"utBg\" onclick=\"if(event.target===this)closeUtModal();\">"
                + "<form class=\"ut-modal\" onsubmit=\"event.preventDefault();saveUt();\">"
                + "<div class=\"ut-t\">Сохранить свою тему</div>"
                + "<input type=\"text\" class=\"txt-in\" id=\"utName\" maxlength=\"28\" placeholder=\"Например, Мой неон\">"
                + "<div style=\"display:flex;justify-content:flex-end;gap:8px\">"
                + "<button type=\"button\" class=\"btn-reset\" onclick=\"closeUtModal()\">Отмена</button>"
                + "<button type=\"submit\" class=\"btn-pri\">Сохранить</button>"
                + "</div></form></div>"
                + "<div class=\"toast\" id=\"toast\"></div>"
                + "<script>"
                + "var CUR_SEC='" + initSecStr + "',CUR_CTAB='" + cTab + "',REC_BIND=null;"
                + "var __tlInitSy=" + Math.Max(0, PendingSettingsScrollY) + ",__tlInitSfOpen=" + (PendingSeasonOpen ? "1" : "0") + ",__tlInitSea='" + (PendingSeasonTab ?? "").Replace("'", "") + "';"
                + "function sendMsg(obj){obj.sec=CUR_SEC;obj.ctab=CUR_CTAB;obj.sy=Math.round(window.scrollY||document.documentElement.scrollTop||document.body.scrollTop||0);try{var f=document.getElementById('seasonFolder');obj.sfopen=(f&&f.classList.contains('open'))?1:0;var st=document.querySelector('.sea-tab.active');obj.seatab=st?(st.getAttribute('data-sea')||''):'';}catch(e){}if(window.chrome&&window.chrome.webview){window.chrome.webview.postMessage(JSON.stringify(obj));}}"
                + "window.tlSyncBgm=function(on,trackId,label){try{var cb=document.querySelector('#cp-music input[type=\"checkbox\"]');if(cb)cb.checked=!!on;var bs=document.querySelectorAll('#cp-music .wp-btn');for(var i=0;i<bs.length;i++){var oc=bs[i].getAttribute('onclick')||'';bs[i].classList.toggle('active',!!on&&oc.indexOf(\"'\"+trackId+\"'\")>=0);}var desc=document.querySelector('#cp-music .row .row-desc');if(desc)desc.textContent=on?('Сейчас играет: '+label):'20 встроенных атмосфер + свои аудиофайлы и ссылки';}catch(e){}};"
                + "function setOpt(k,v){sendMsg({action:'set',key:k,value:v});}"
                + "function showSec(id){CUR_SEC=id;var s=document.querySelectorAll('.sec');for(var i=0;i<s.length;i++)s[i].classList.toggle('active',s[i].id==='sec-'+id);var n=document.querySelectorAll('.nav-item');for(var j=0;j<n.length;j++)n[j].classList.toggle('active',n[j].id==='nav-'+id);}"
                + "function showCTab(id){CUR_CTAB=id;var p=document.querySelectorAll('.cpane');for(var i=0;i<p.length;i++)p[i].classList.toggle('active',p[i].id==='cp-'+id);var b=document.querySelectorAll('.tab');for(var j=0;j<b.length;j++)b[j].classList.toggle('active',b[j].getAttribute('data-t')===id);}"
                + "function showSeaTab(id){var p=document.querySelectorAll('.sea-pane');for(var i=0;i<p.length;i++)p[i].classList.toggle('active',p[i].id==='sea-'+id);var b=document.querySelectorAll('.sea-tab');for(var j=0;j<b.length;j++)b[j].classList.toggle('active',b[j].getAttribute('data-sea')===id);}"
                + "function openUtModal(){var m=document.getElementById('utBg'),i=document.getElementById('utName');if(!m)return;m.classList.add('open');if(i){i.value='';setTimeout(function(){i.focus();},30);}}"
                + "function closeUtModal(){var m=document.getElementById('utBg');if(m)m.classList.remove('open');}"
                + "function saveUt(){var i=document.getElementById('utName');var v=i?(i.value||'').trim():'';if(!v)v='Моя тема';closeUtModal();sendMsg({action:'save_user_theme',name:v});}"
                + "function showToast(msg){var t=document.getElementById('toast');if(!t)return;t.textContent=msg;t.classList.add('show');setTimeout(function(){t.classList.remove('show');},2200);}"
                + "function formatKeyEvent(e){var k=e.key;if(k==='Control'||k==='Shift'||k==='Alt'||k==='Meta')return null;var parts=[];if(e.ctrlKey)parts.push('Ctrl');if(e.altKey)parts.push('Alt');if(e.shiftKey)parts.push('Shift');if(e.metaKey)parts.push('Win');var c=e.code||'';var main='';if(c.indexOf('Key')===0&&c.length===4)main=c.charAt(3).toUpperCase();else if(c.indexOf('Digit')===0&&c.length===6)main=c.charAt(5);else if(/^F([1-9]|1[0-2])$/.test(k))main=k;else if(k==='Escape')main='Esc';else if(k==='Tab')main='Tab';else if(k==='Home')main='Home';else if(k==='End')main='End';else if(k==='Insert')main='Insert';else if(k==='PageUp')main='PageUp';else if(k==='PageDown')main='PageDown';else if(k==='ArrowLeft')main='Left';else if(k==='ArrowRight')main='Right';else if(k==='ArrowUp')main='Up';else if(k==='ArrowDown')main='Down';else if(k===' ')main='Space';else if(k==='Enter')main='Enter';else if(c==='Comma')main=',';else if(c==='Period')main='.';else if(c==='Minus')main='-';else if(c==='Equal')main='=';else if(c==='Semicolon')main=';';else if(c==='Quote')main=\"'\";else if(c==='Slash')main='/';else if(c==='Backslash')main='\\\\';else if(c==='BracketLeft')main='[';else if(c==='BracketRight')main=']';else if(c==='Backquote')main='`';if(!main)return null;var isFn=/^F([1-9]|1[0-2])$/.test(main);if(!isFn&&parts.length===0&&main!=='Home'&&main!=='End'&&main!=='Insert'&&main!=='PageUp'&&main!=='PageDown')return null;parts.push(main);return parts.join('+');}"
                + "function setRecState(on){sendMsg({action:'bind_rec_state',on:!!on});}"
                + "function startBindRec(btn){if(REC_BIND&&REC_BIND!==btn){setBindBtnText(REC_BIND,REC_BIND.getAttribute('data-val')||'');REC_BIND.classList.remove('rec');}if(REC_BIND===btn){setBindBtnText(btn,btn.getAttribute('data-val')||'');btn.classList.remove('rec');REC_BIND=null;setRecState(false);return;}REC_BIND=btn;btn.classList.remove('off');btn.classList.add('rec');btn.textContent='Нажмите клавиши…';setRecState(true);}"
                + "function setBindBtnText(btn,val){btn.setAttribute('data-val',val||'');if(!val){btn.textContent='Отключено';btn.classList.add('off');}else{btn.textContent=val;btn.classList.remove('off');}}"
                + "function resetBinds(){if(REC_BIND){REC_BIND.classList.remove('rec');REC_BIND=null;setRecState(false);}sendMsg({action:'reset_binds'});}"
                + "document.addEventListener('keydown',function(e){if(REC_BIND){e.preventDefault();e.stopPropagation();if(e.key==='Escape'&&!e.ctrlKey&&!e.altKey&&!e.shiftKey&&!e.metaKey){setBindBtnText(REC_BIND,REC_BIND.getAttribute('data-val')||'');REC_BIND.classList.remove('rec');REC_BIND=null;setRecState(false);return;}if(e.key==='Backspace'||e.key==='Delete'){var cid=REC_BIND.getAttribute('data-bind');setBindBtnText(REC_BIND,'');REC_BIND.classList.remove('rec');REC_BIND=null;setRecState(false);sendMsg({action:'set_bind',id:cid,value:''});showToast('Бинд отключён');return;}var combo=formatKeyEvent(e);if(!combo)return;var id=REC_BIND.getAttribute('data-bind');var btns=document.querySelectorAll('.bind-btn');for(var i=0;i<btns.length;i++){var b=btns[i];if(b!==REC_BIND&&(b.getAttribute('data-val')||'').toLowerCase()===combo.toLowerCase()){showToast('Уже занято: '+(b.getAttribute('data-title')||'другим действием'));return;}}setBindBtnText(REC_BIND,combo);REC_BIND.classList.remove('rec');REC_BIND=null;setRecState(false);sendMsg({action:'set_bind',id:id,value:combo});showToast('Сохранено: '+combo);return;}if(e.key==='Escape')closeUtModal();},true);"
                + "(function(){try{if(__tlInitSfOpen){var sf=document.getElementById('seasonFolder');if(sf)sf.classList.add('open');}if(__tlInitSea)showSeaTab(__tlInitSea);if(__tlInitSy>0){var stN=document.createElement('style');stN.textContent='.sec.active,.cpane.active{animation:none!important}';(document.head||document.documentElement).appendChild(stN);window.scrollTo(0,__tlInitSy);requestAnimationFrame(function(){window.scrollTo(0,__tlInitSy);});setTimeout(function(){window.scrollTo(0,__tlInitSy);},20);}}catch(e){}})();"
                + "</script>" + livePvJs + "</body></html>";
        }
        private static string RenderBindRow(string id, string title, string desc, string val)
        {
            string v = val ?? "";
            string disp = string.IsNullOrEmpty(v) ? "Отключено" : v;
            string offCls = string.IsNullOrEmpty(v) ? " off" : "";
            return "<div class=\"row\"><div><div class=\"row-title\">" + Esc(title) + "</div><div class=\"row-desc\">" + Esc(desc) + "</div></div>"
                + "<button type=\"button\" class=\"bind-btn" + offCls + "\" data-bind=\"" + Esc(id) + "\" data-title=\"" + Esc(title) + "\" data-val=\"" + Esc(v) + "\" onclick=\"startBindRec(this)\">" + Esc(disp) + "</button></div>";
        }

        public static string RenderLoadingHtml(string query)
        {
            return RenderLoadingHtml(query, new AppSettings());
        }

        public static string RenderLoadingHtml(string query, AppSettings cfg)
        {
            bool dark = cfg != null && cfg.IsDark;
            string cbg = cfg != null ? AppSettings.CleanHex(cfg.CustomBgHex) : "";
            string bg = !string.IsNullOrEmpty(cbg) ? cbg : (dark ? "#202124" : "#FFFFFF");
            string fg = dark ? "#E8EAED" : "#202124";
            string accent = (cfg != null ? cfg.Accent : "#0F766E");
            string ff = (cfg != null && !string.IsNullOrEmpty(cfg.FontFamily)) ? cfg.FontFamily : "Segoe UI";
            return "<!DOCTYPE html><html lang=\"ru\"><head><meta charset=\"utf-8\"><title>" + Esc(query) + " — Поиск TerraLume</title>"
                + "<style>"
                + "*{box-sizing:border-box;margin:0;padding:0}"
                + "html,body{width:100%;height:100%;background:" + bg + ";color:" + fg + ";font-family:\"" + Esc(ff) + "\",\"Segoe UI\",system-ui,sans-serif;overflow:hidden}"
                + "body{display:flex;align-items:center;justify-content:center}"
                + ".loader{display:inline-flex;align-items:center;gap:12px;font-size:28px;font-weight:500;letter-spacing:-0.4px;padding-bottom:48px;user-select:none;animation:tlFade .24s cubic-bezier(.22,1,.36,1)}"
                + ".label{animation:tlBreath 1.8s ease-in-out infinite}"
                + ".dots{display:inline-flex;align-items:center;gap:6px;padding-top:6px}"
                + ".dots span{width:7px;height:7px;border-radius:50%;background:" + accent + ";will-change:transform,opacity;animation:tlWave 1.35s cubic-bezier(.45,.05,.55,.95) infinite}"
                + ".dots span:nth-child(2){animation-delay:0.18s}"
                + ".dots span:nth-child(3){animation-delay:0.36s}"
                + "@keyframes tlWave{0%,100%{opacity:0.25;transform:translateY(0) scale(0.78)}45%{opacity:1;transform:translateY(-5px) scale(1.12)}}"
                + "@keyframes tlBreath{0%,100%{opacity:0.88}50%{opacity:1}}"
                + "@keyframes tlFade{from{opacity:0;transform:translateY(4px)}to{opacity:1;transform:translateY(0)}}"
                + "</style></head>"
                + "<body><div class=\"loader\"><span class=\"label\">Поиск</span><span class=\"dots\"><span></span><span></span><span></span></span></div></body></html>";
        }

        public static string RenderSearchHtml(SearchResponse resp)
        {
            return RenderSearchHtml(resp, new AppSettings());
        }

        public static string RenderWikiCardHtml(WikiCard w)
        {
            if (w == null || string.IsNullOrEmpty(w.Summary))
                return "";
            StringBuilder wikiSb = new StringBuilder();
            string lang = string.IsNullOrEmpty(w.Lang) ? "RU" : w.Lang.ToUpperInvariant();
            wikiSb.Append("<aside class=\"wiki-card\">");
            if (!string.IsNullOrEmpty(w.Thumbnail))
                wikiSb.Append("<img src=\"").Append(Esc(w.Thumbnail)).Append("\" alt=\"\" class=\"wiki-img\">");
            wikiSb.Append("<div class=\"wiki-label\">Справка · Википедия (").Append(Esc(lang)).Append(")</div>");
            wikiSb.Append("<a class=\"wiki-title\" href=\"").Append(Esc(w.Url)).Append("\">").Append(Esc(w.Title)).Append("</a>");
            wikiSb.Append("<p class=\"wiki-text\">").Append(Esc(w.Summary)).Append("</p>");
            wikiSb.Append("<a class=\"wiki-more\" href=\"").Append(Esc(w.Url)).Append("\">Читать полностью →</a>");
            wikiSb.Append("</aside>");
            return wikiSb.ToString();
        }

        public static string RenderSitesInnerHtml(SearchResponse resp, out string metaLine)
        {
            metaLine = "";
            if (resp == null || resp.Results == null)
            {
                metaLine = "<div class=\"stats\" id=\"sideSitesMeta\">загрузка…</div>";
                StringBuilder sk = new StringBuilder();
                for (int i = 0; i < 6; i++)
                    sk.Append("<div class=\"site-sk\"></div>");
                return sk.ToString();
            }

            string qEsc = Esc(resp.Query);
            string wikiBlock = RenderWikiCardHtml(resp.Wiki);

            StringBuilder resSb = new StringBuilder();
            if (!string.IsNullOrEmpty(resp.Error) && resp.Results.Count == 0)
            {
                resSb.Append("<div class=\"empty\"><h3>Не удалось выполнить поиск</h3><p>")
                     .Append(Esc(resp.Error)).Append("</p></div>");
            }
            else if (resp.Results.Count == 0)
            {
                resSb.Append("<div class=\"empty\"><h3>По запросу «").Append(qEsc)
                     .Append("» ничего не найдено</h3><p>Попробуйте изменить формулировку или ввести адрес сайта напрямую.</p></div>");
            }
            else
            {
                for (int i = 0; i < resp.Results.Count; i++)
                {
                    SearchResult r = resp.Results[i];
                    string letter = r.Domain.Length > 0 ? r.Domain.Substring(0, 1).ToUpperInvariant() : "?";
                    string shownUrl = r.Url.Length <= 78 ? r.Url : r.Url.Substring(0, 75) + "…";
                    string favImgTag;
                    if (!string.IsNullOrEmpty(r.FaviconDataUri))
                    {
                        favImgTag = "<img class=\"res-fav\" src=\"" + r.FaviconDataUri + "\" alt=\"\">";
                    }
                    else
                    {
                        string ddgUrl = "https://icons.duckduckgo.com/ip3/" + Uri.EscapeDataString(r.Domain) + ".ico";
                        string yndUrl = "https://favicon.yandex.net/favicon/v2/https://" + Uri.EscapeDataString(r.Domain) + "?size=32";
                        string directUrl = "https://" + r.Domain + "/favicon.ico";
                        favImgTag = "<img class=\"res-fav\" src=\"" + Esc(yndUrl)
                            + "\" data-f1=\"" + Esc(ddgUrl)
                            + "\" data-f2=\"" + Esc(directUrl)
                            + "\" alt=\"\" loading=\"eager\" onload=\"if(this.naturalWidth<8){this.onerror();}\" "
                            + "onerror=\"if(this.dataset.f1){var u=this.dataset.f1;this.dataset.f1='';this.src=u;}"
                            + "else if(this.dataset.f2){var u2=this.dataset.f2;this.dataset.f2='';this.src=u2;}"
                            + "else{this.style.display='none';this.nextElementSibling.style.display='inline-flex';}\">";
                    }
                    resSb.Append("<article class=\"res-item\">")
                         .Append("<div class=\"res-meta\">")
                         .Append(favImgTag)
                         .Append("<span class=\"res-dot\" style=\"display:none\">").Append(Esc(letter))
                         .Append("</span><span class=\"res-domain\">").Append(Esc(r.Domain))
                         .Append("</span><span class=\"res-url\">").Append(Esc(shownUrl)).Append("</span></div>")
                         .Append("<a class=\"res-title\" href=\"").Append(Esc(r.Url)).Append("\">").Append(Esc(r.Title)).Append("</a>");
                    if (!string.IsNullOrEmpty(r.Snippet))
                        resSb.Append("<p class=\"res-snip\">").Append(Esc(r.Snippet)).Append("</p>");
                    resSb.Append("</article>");
                }
            }

            if (resp.Results.Count > 0)
            {
                int curPg = Math.Max(1, resp.Page);
                string timeTxt = resp.Cached ? "из кэша" : (resp.ElapsedMs / 1000.0).ToString("0.00") + " с";
                metaLine = "<div class=\"stats\" id=\"sideSitesMeta\">Стр. " + curPg + " · " + resp.Results.Count
                    + " сайтов (" + timeTxt + ")</div>";
            }

            StringBuilder pagerSb = new StringBuilder();
            if (resp.Results.Count > 0 && (resp.Page > 1 || resp.HasNext))
            {
                int curPg = Math.Max(1, resp.Page);
                string encQ = Uri.EscapeDataString(resp.Query);
                int startPg = Math.Max(1, curPg - 2);
                int endPg = resp.HasNext ? Math.Max(curPg + 2, startPg + 4) : curPg;
                pagerSb.Append("<nav class=\"pager\">");
                if (curPg > 1)
                    pagerSb.Append("<a class=\"pg-btn\" href=\"terralume://search?q=").Append(encQ).Append("&tab=web&page=").Append(curPg - 1).Append("\">← Назад</a>");
                for (int pn = startPg; pn <= endPg; pn++)
                {
                    string cls = (pn == curPg) ? "pg-num active" : "pg-num";
                    pagerSb.Append("<a class=\"").Append(cls).Append("\" href=\"terralume://search?q=").Append(encQ).Append("&tab=web&page=").Append(pn).Append("\">").Append(pn).Append("</a>");
                }
                if (resp.HasNext)
                    pagerSb.Append("<a class=\"pg-btn next\" href=\"terralume://search?q=").Append(encQ).Append("&tab=web&page=").Append(curPg + 1).Append("\">Следующая страница (").Append(curPg + 1).Append(") →</a>");
                pagerSb.Append("</nav>");
            }

            return wikiBlock + resSb.ToString() + pagerSb.ToString();
        }

        private static string _catEggUri;
        private static string GetCatEggHtml(string query)
        {
            string n = (query ?? "").Trim().Trim('!', '?', '.', ',', '"', '\'', '«', '»').ToLowerInvariant();
            if (n != "кот") return "";
            if (_catEggUri == null)
            {
                try
                {
                    using (System.IO.Stream st = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("cat_easter.jpg"))
                    {
                        if (st != null)
                        {
                            using (System.IO.MemoryStream ms = new System.IO.MemoryStream())
                            {
                                st.CopyTo(ms);
                                _catEggUri = "data:image/jpeg;base64," + Convert.ToBase64String(ms.ToArray());
                            }
                        }
                        else _catEggUri = "";
                    }
                }
                catch { _catEggUri = ""; }
            }
            if (string.IsNullOrEmpty(_catEggUri)) return "";
            return "<style>"
                + "#tlCatEgg{position:fixed;inset:0;z-index:99999;pointer-events:none;overflow:hidden;transition:opacity .26s ease}"
                + "#tlCatEgg.hide{opacity:0}"
                + ".tl-cat-pop{position:absolute;border-radius:14px;box-shadow:0 12px 34px rgba(0,0,0,.48);object-fit:cover;opacity:0;transform:scale(0.15) rotate(var(--r,0deg));transition:transform .24s cubic-bezier(.18,1.35,.4,1),opacity .18s ease}"
                + ".tl-cat-pop.on{opacity:1;transform:scale(1) rotate(var(--r,0deg))}"
                + "#tlCatEgg.hide .tl-cat-pop{transform:scale(0.65) rotate(var(--r,0deg));transition:transform .24s ease,opacity .24s ease;opacity:0}"
                + "</style>"
                + "<div id=\"tlCatEgg\"></div>"
                + "<script>(function(){"
                + "var wrap=document.getElementById('tlCatEgg');if(!wrap)return;"
                + "var src=" + new JavaScriptSerializer().Serialize(_catEggUri) + ";"
                + "var cnt=32,frag=document.createDocumentFragment(),els=[];"
                + "for(var i=0;i<cnt;i++){var im=document.createElement('img');im.className='tl-cat-pop';im.src=src;var sz=92+Math.floor(Math.random()*148);im.style.width=sz+'px';im.style.height=sz+'px';im.style.left=(-3+Math.random()*94)+'%';im.style.top=(-4+Math.random()*90)+'%';im.style.setProperty('--r',(-24+Math.random()*48).toFixed(1)+'deg');frag.appendChild(im);els.push(im);}"
                + "wrap.appendChild(frag);"
                + "for(var j=0;j<els.length;j++){(function(el,d){setTimeout(function(){el.classList.add('on');},d);})(els[j],Math.floor(Math.random()*190));}"
                + "setTimeout(function(){wrap.classList.add('hide');setTimeout(function(){if(wrap.parentNode)wrap.parentNode.removeChild(wrap);},300);},1000);"
                + "})();</script>";
        }

        public static string RenderSearchHtml(SearchResponse resp, AppSettings cfg)
        {
            bool dark = cfg != null && cfg.IsDark;
            string accent = (cfg != null ? cfg.Accent : "#0F766E");
            string bg = dark ? "#202124" : "#FFFFFF";
            string fg = dark ? "#E8EAED" : "#202124";
            string border = dark ? "#3C4043" : "#ECEEF0";
            string inputBg = dark ? "#292A2D" : "#F8F9FA";
            string inputBorder = dark ? "#4A4C50" : "#DADCE0";
            string muted = dark ? "#9AA0A6" : "#70757A";
            string snipCol = dark ? "#BDC1C6" : "#4D5156";
            string linkCol = dark ? "#FFFFFF" : "#202124";
            string visitedCol = dark ? "color-mix(in srgb," + accent + " 74%,#FFFFFF)" : accent;
            string cardBg = dark ? "#292A2D" : "#FFFFFF";
            string qEsc = Esc(resp.Query);
            string metaLine;
            string sitesInner = RenderSitesInnerHtml(resp, out metaLine);
            bool showAiBox = (cfg == null || cfg.ShowAiOverview) && (resp.Page <= 1 && !string.IsNullOrEmpty(resp.Query));
            AiOverviewResponse cachedAi = (resp.Page <= 1 && !string.IsNullOrEmpty(resp.Query))
                ? TryGetCachedAiOverview(resp.Query)
                : null;
            string aiBoxHtml = "";
            if (showAiBox)
            {
                string aiInner = cachedAi != null
                    ? RenderAiOverviewInnerHtml(cachedAi)
                    : "<div class=\"ai-sk-wrap\"><div class=\"ai-sk\" style=\"width:92%\"></div><div class=\"ai-sk\" style=\"width:78%\"></div><div class=\"ai-sk\" style=\"width:54%\"></div></div>";
                string aiBadge = (cachedAi != null && !string.IsNullOrEmpty(cachedAi.Badge)) ? cachedAi.Badge : "Обзор от ИИ";
                string aiStateAttr = cachedAi != null ? " data-done=\"1\"" : "";
                aiBoxHtml = "<section class=\"ai-ov\" id=\"aiOverview\"" + aiStateAttr + ">"
                    + "<div class=\"ai-hd\"><span class=\"ai-title\"><span class=\"ai-star\">✦</span><span id=\"aiBadge\">" + Esc(aiBadge) + "</span></span>"
                    + "<div class=\"ai-acts\"><button type=\"button\" class=\"ai-tog\" title=\"Открыть обзор от ИИ в новой вкладке\" onclick=\"openAiInNewTab()\">В новой вкладке ↗</button>"
                    + "<button type=\"button\" class=\"ai-tog\" id=\"aiTog\" onclick=\"toggleAiOv()\">Свернуть</button></div></div>"
                    + "<div class=\"ai-body\" id=\"aiBody\">" + aiInner + "</div>"
                    + "</section>";
            }
            bool safePref = cfg == null || cfg.SafeSearch;
            bool showSideCols = (resp.Results == null || resp.Results.Count > 0);
            string sideImgHtml = "";
            string initVqd = "";
            string initNext = "";
            bool initHasSens = false;
            int initCnt = 0;
            if (showSideCols)
            {
                ImageSearchResponse cachedResp = TryGetCachedImageResponse(resp.Query, true);
                List<ImageResult> cachedImgs = (cachedResp != null) ? cachedResp.Results : null;
                if (cachedResp != null)
                {
                    initVqd = cachedResp.Vqd ?? "";
                    initNext = cachedResp.NextPath ?? "";
                }
                StringBuilder sg = new StringBuilder();
                bool hasCached = (cachedImgs != null && cachedImgs.Count > 0);
                if (hasCached)
                {
                    int lim = Math.Min(30, cachedImgs.Count);
                    for (int i = 0; i < lim; i++)
                    {
                        ImageResult im = cachedImgs[i];
                        string src = !string.IsNullOrEmpty(im.ThumbUrl) ? im.ThumbUrl : im.ImageUrl;
                        if (string.IsNullOrEmpty(src)) continue;
                        if (im.IsSensitive) initHasSens = true;
                        initCnt++;
                        string fb = im.ImageUrl ?? "";
                        string safeFb = Esc(fb).Replace("'", "");
                        string safeTitle = Esc(im.Title);
                        string safeDom = Esc(im.Domain);
                        string safePage = Esc(im.PageUrl);
                        string loadAttr = initCnt <= 9 ? "eager\" fetchpriority=\"high" : "lazy";
                        sg.Append("<div class=\"img-tile").Append(im.IsSensitive ? " sens" : "")
                          .Append("\" data-img=\"").Append(Esc(fb)).Append("\" data-thumb=\"").Append(Esc(src))
                          .Append("\" data-page=\"").Append(safePage)
                          .Append("\" data-title=\"").Append(safeTitle).Append("\" data-dom=\"").Append(safeDom)
                          .Append("\" onclick=\"openSideLb(this)\" title=\"").Append(safeTitle).Append("\">")
                          .Append("<img src=\"").Append(Esc(src)).Append("\" alt=\"\" loading=\"").Append(loadAttr).Append("\" decoding=\"async\" referrerpolicy=\"no-referrer\"")
                          .Append(" onerror=\"if(!this.dataset.fb&&'").Append(safeFb).Append("'){this.dataset.fb='1';this.src='").Append(safeFb).Append("';}else{this.parentNode.style.display='none';}\">")
                          .Append(im.IsSensitive ? "<span class=\"sens-b\">18+</span>" : "")
                          .Append(!string.IsNullOrEmpty(im.Domain) ? "<div class=\"img-cap\">" + safeDom + "</div>" : "")
                          .Append("</div>");
                    }
                }
                else
                {
                    for (int i = 0; i < 12; i++)
                        sg.Append("<div class=\"img-sk\"></div>");
                }
                string sideCls = "panel-cell img-side" + (safePref ? " blur-18" : "");
                string safeStyle = initHasSens ? "" : " style=\"display:none\"";
                string moreStyle = !string.IsNullOrEmpty(initNext) ? "" : " style=\"display:none\"";
                string cntTxt = initCnt > 0 ? (initCnt + " фото") : "загрузка…";
                sideImgHtml = "<section class=\"" + sideCls + "\" id=\"imgSide\">"
                    + "<div class=\"cell-hd\"><div style=\"display:flex;align-items:center;gap:10px\"><span>Картинки</span><span class=\"stats\" id=\"sideImgCnt\">" + cntTxt + "</span></div>"
                    + "<div class=\"safe-wrap\" id=\"sideSafe\"" + safeStyle + "><span class=\"safe-lbl\">18+:</span>"
                    + "<div class=\"safe-seg\"><button type=\"button\" id=\"sShow\" class=\"" + (safePref ? "" : "active") + "\" onclick=\"setSideSafe(false)\">Показать</button>"
                    + "<button type=\"button\" id=\"sHide\" class=\"" + (safePref ? "active" : "") + "\" onclick=\"setSideSafe(true)\">Скрыть</button></div></div>"
                    + "</div>"
                    + "<div class=\"cell-body\" id=\"imgSideBody\">"
                    + "<div class=\"img-side-grid\" id=\"imgSideGrid\">" + sg.ToString() + "</div>"
                    + "<div id=\"sideSentinel\" style=\"height:1px\"></div>"
                    + "<button type=\"button\" class=\"img-more\" id=\"sideImgMore\"" + moreStyle + " onclick=\"loadMoreSide()\">Загрузить ещё 30</button>"
                    + "</div></section>";
            }
            string sideVidHtml = "";
            string vidPoolJson = "[]";
            if (showSideCols)
            {
                VideoSearchResponse cachedVid = TryGetCachedVideoResponse(resp.Query);
                List<VideoResult> cachedVids = (cachedVid != null) ? cachedVid.Results : null;
                StringBuilder vg = new StringBuilder();
                int vInit = 0;
                int vTotal = (cachedVids != null) ? cachedVids.Count : 0;
                if (vTotal > 0)
                {
                    int vLim = Math.Min(20, vTotal);
                    for (int i = 0; i < vLim; i++)
                    {
                        VideoResult v = cachedVids[i];
                        if (string.IsNullOrEmpty(v.Url)) continue;
                        vInit++;
                        string durTxt = FormatDuration(v.DurationSec);
                        string viewTxt = FormatViews(v.Views);
                        string metaTxt = !string.IsNullOrEmpty(v.Author) ? v.Author : v.Domain;
                        if (!string.IsNullOrEmpty(viewTxt))
                            metaTxt = string.IsNullOrEmpty(metaTxt) ? viewTxt : (metaTxt + " · " + viewTxt);
                        string vLoad = vInit <= 6 ? "eager\" fetchpriority=\"high" : "lazy";
                        vg.Append("<a class=\"vid-card").Append(v.IsSensitive ? " sens" : "")
                          .Append("\" href=\"").Append(Esc(v.Url)).Append("\" title=\"").Append(Esc(v.Title)).Append("\">")
                          .Append("<div class=\"vid-th\">");
                        if (!string.IsNullOrEmpty(v.ThumbUrl))
                            vg.Append("<img src=\"").Append(Esc(v.ThumbUrl)).Append("\" alt=\"\" loading=\"").Append(vLoad).Append("\" decoding=\"async\" referrerpolicy=\"no-referrer\" onerror=\"this.style.display='none';\">");
                        vg.Append("<span class=\"vid-play\">▶</span>");
                        if (!string.IsNullOrEmpty(durTxt))
                            vg.Append("<span class=\"vid-dur\">").Append(Esc(durTxt)).Append("</span>");
                        if (v.IsSensitive)
                            vg.Append("<span class=\"sens-b\">18+</span>");
                        vg.Append("</div><div class=\"vid-info\"><div class=\"vid-t\">").Append(Esc(v.Title))
                          .Append("</div><div class=\"vid-m\">").Append(Esc(metaTxt)).Append("</div></div></a>");
                    }
                    if (vTotal > vLim)
                    {
                        List<Dictionary<string, object>> pool = new List<Dictionary<string, object>>(vTotal - vLim);
                        for (int i = vLim; i < vTotal; i++)
                        {
                            VideoResult v = cachedVids[i];
                            Dictionary<string, object> d = new Dictionary<string, object>();
                            d["title"] = v.Title ?? "";
                            d["url"] = v.Url ?? "";
                            d["thumb"] = v.ThumbUrl ?? "";
                            d["author"] = v.Author ?? "";
                            d["dur"] = FormatDuration(v.DurationSec);
                            d["views"] = FormatViews(v.Views);
                            d["dom"] = v.Domain ?? "rutube.ru";
                            d["nsfw"] = v.IsSensitive;
                            pool.Add(d);
                        }
                        vidPoolJson = new JavaScriptSerializer().Serialize(pool).Replace("</", "<\\/");
                    }
                }
                else
                {
                    for (int i = 0; i < 6; i++)
                        vg.Append("<div class=\"vid-sk\"></div>");
                }
                string vidCls = "panel-cell vid-side" + (safePref ? " blur-18" : "");
                string vidCntTxt = vInit > 0 ? (vInit + " видео") : "загрузка…";
                string vidMoreStyle = (vTotal > 20) ? "" : " style=\"display:none\"";
                sideVidHtml = "<section class=\"" + vidCls + "\" id=\"vidSide\">"
                    + "<div class=\"cell-hd\"><div style=\"display:flex;align-items:center;gap:10px\"><span>Видео</span><span class=\"stats\" id=\"sideVidCnt\">" + vidCntTxt + "</span></div></div>"
                    + "<div class=\"cell-body\" id=\"vidSideBody\">"
                    + "<div class=\"vid-side-list\" id=\"vidSideList\">" + vg.ToString() + "</div>"
                    + "<div id=\"vidSentinel\" style=\"height:1px\"></div>"
                    + "<button type=\"button\" class=\"img-more\" id=\"sideVidMore\"" + vidMoreStyle + " onclick=\"loadMoreVid()\">Загрузить ещё 20</button>"
                    + "</div></section>";
            }
            string sideShopHtml = "";
            if (showSideCols)
            {
                string eq = Uri.EscapeDataString(resp.Query ?? "");
                ShopSearchResponse cachedShop = TryGetCachedShopResponse(resp.Query);
                StringBuilder shg = new StringBuilder();
                int sCnt = 0;
                if (cachedShop != null && cachedShop.Results != null && cachedShop.Results.Count > 0)
                {
                    for (int i = 0; i < cachedShop.Results.Count; i++)
                    {
                        ShopResult sr = cachedShop.Results[i];
                        if (string.IsNullOrEmpty(sr.Url)) continue;
                        sCnt++;
                        string stCls = "shop-st";
                        string sl = (sr.StoreName ?? "").ToLowerInvariant();
                        if (sl.Contains("ozon")) stCls += " ozon";
                        else if (sl.Contains("wildberries")) stCls += " wb";
                        else if (sl.Contains("яндекс")) stCls += " ym";
                        else if (sl.Contains("авито")) stCls += " av";
                        shg.Append("<a class=\"shop-card\" href=\"").Append(Esc(sr.Url)).Append("\" title=\"").Append(Esc(sr.Title)).Append("\">");
                        shg.Append("<div class=\"shop-th\">");
                        if (!string.IsNullOrEmpty(sr.ThumbUrl))
                            shg.Append("<img src=\"").Append(Esc(sr.ThumbUrl)).Append("\" alt=\"\" loading=\"").Append(sCnt <= 4 ? "eager" : "lazy").Append("\" decoding=\"async\" referrerpolicy=\"no-referrer\" onerror=\"this.style.display='none';\">");
                        shg.Append("<span class=\"").Append(stCls).Append("\">").Append(Esc(sr.StoreName)).Append("</span></div>");
                        shg.Append("<div class=\"shop-body\">");
                        if (!string.IsNullOrEmpty(sr.Price))
                            shg.Append("<div class=\"shop-price\">").Append(Esc(sr.Price)).Append("</div>");
                        else
                            shg.Append("<div class=\"shop-price-miss\">Узнать цену →</div>");
                        shg.Append("<div class=\"shop-t\">").Append(Esc(sr.Title)).Append("</div></div></a>");
                    }
                }
                else
                {
                    for (int i = 0; i < 6; i++)
                        shg.Append("<div class=\"shop-sk\"></div>");
                }
                string shopCntTxt = sCnt > 0 ? (sCnt + " предл.") : "загрузка…";
                sideShopHtml = "<section class=\"panel-cell shop-side\" id=\"shopSide\">"
                    + "<div class=\"cell-hd\"><div style=\"display:flex;align-items:center;gap:10px\"><span>Покупки</span><span class=\"stats\" id=\"sideShopCnt\">" + shopCntTxt + "</span></div></div>"
                    + "<div class=\"cell-body\" id=\"shopSideBody\">"
                    + "<div class=\"shop-mps\">"
                    + "<a class=\"shop-mp ozon\" href=\"https://www.ozon.ru/search/?text=" + eq + "\">Ozon</a>"
                    + "<a class=\"shop-mp wb\" href=\"https://www.wildberries.ru/catalog/0/search.aspx?search=" + eq + "\">Wildberries</a>"
                    + "<a class=\"shop-mp ym\" href=\"https://market.yandex.ru/search?text=" + eq + "\">Маркет</a>"
                    + "<a class=\"shop-mp av\" href=\"https://www.avito.ru/rossiya?q=" + eq + "\">Авито</a>"
                    + "</div>"
                    + "<div class=\"shop-list\" id=\"shopSideList\">" + shg.ToString() + "</div>"
                    + "</div></section>";
            }
            bool cellMode = cfg != null && cfg.SearchCellMode;
            WikiCard initWiki = resp.Wiki ?? (cachedAi != null ? cachedAi.Wiki : null);
            string wikiSideInner = (!cellMode && resp.Page <= 1) ? RenderWikiCardHtml(initWiki) : "";
            string wikiSideHtml = !cellMode ? "<div class=\"wiki-side\" id=\"wikiSide\">" + wikiSideInner + "</div>" : "";
            string initView = "all";
            string pageCls = cellMode
                ? ((sideImgHtml.Length == 0 && sideVidHtml.Length == 0 && sideShopHtml.Length == 0) ? "page no-side" : "page")
                : "page tab-mode";
            string gTabsHtml = "";
            if (!cellMode && showSideCols)
            {
                gTabsHtml = "<nav class=\"g-tabs\" id=\"gTabs\">"
                    + "<button type=\"button\" class=\"g-tab active\" data-tab=\"all\" onclick=\"setSearchTab('all')\">Все</button>"
                    + "<button type=\"button\" class=\"g-tab\" data-tab=\"images\" onclick=\"setSearchTab('images')\">Картинки</button>"
                    + "<button type=\"button\" class=\"g-tab\" data-tab=\"videos\" onclick=\"setSearchTab('videos')\">Видео</button>"
                    + "<button type=\"button\" class=\"g-tab\" data-tab=\"shopping\" onclick=\"setSearchTab('shopping')\">Покупки</button>"
                    + "</nav>";
            }
            JavaScriptSerializer jsSer = new JavaScriptSerializer();
            string qJs = jsSer.Serialize(resp.Query ?? "");
            string vqdJs = jsSer.Serialize(initVqd);
            string nextJs = jsSer.Serialize(initNext);

            return "<!DOCTYPE html><html lang=\"ru\"><head><meta charset=\"utf-8\">"
                + "<meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">"
                + "<link rel=\"preconnect\" href=\"https://avatars.mds.yandex.net\" crossorigin>"
                + "<link rel=\"dns-prefetch\" href=\"https://avatars.mds.yandex.net\">"
                + "<link rel=\"preconnect\" href=\"https://pic.rtbcdn.ru\" crossorigin>"
                + "<link rel=\"dns-prefetch\" href=\"https://pic.rtbcdn.ru\">"
                + "<title>" + qEsc + " — Поиск TerraLume</title>"
                + "<style>"
                + "*{box-sizing:border-box;margin:0;padding:0}"
                + "html,body{height:100%;overflow:hidden;background:" + bg + ";color:" + fg + ";font-family:\"Segoe UI\",system-ui,sans-serif;font-size:14px;line-height:1.5}"
                + "body{display:flex;flex-direction:column}"
                + ".top{flex-shrink:0;z-index:10;background:" + bg + ";border-bottom:1px solid " + border + ";padding:12px 24px;display:flex;align-items:center;gap:18px;flex-wrap:wrap}"
                + ".brand{font-size:19px;font-weight:700;letter-spacing:-0.4px;color:" + fg + ";text-decoration:none;white-space:nowrap}"
                + ".brand span{color:" + accent + "}"
                + ".search-form{flex:1;min-width:220px;max-width:560px}"
                + ".tabs{display:inline-flex;align-items:center;gap:6px;margin-left:2px}"
                + ".tab{padding:7px 14px;border-radius:18px;font-size:13.5px;font-weight:500;color:" + muted + ";text-decoration:none;transition:background .15s,color .15s;white-space:nowrap}"
                + ".tab:hover{background:" + inputBg + ";color:" + fg + "}"
                + ".tab.active{background:color-mix(in srgb," + accent + " 14%,transparent);color:" + accent + "}"
                + ".safe-wrap{margin-left:auto;display:inline-flex;align-items:center;gap:8px;white-space:nowrap}"
                + ".safe-lbl{font-size:12.5px;font-weight:600;color:" + muted + "}"
                + ".safe-seg{display:inline-flex;background:" + inputBg + ";border:1px solid " + border + ";border-radius:18px;padding:3px;gap:2px}"
                + ".safe-seg button{border:none;background:transparent;color:" + muted + ";padding:5px 12px;border-radius:14px;font-size:12.5px;font-weight:500;cursor:pointer;transition:all .15s}"
                + ".safe-seg button:hover{color:" + fg + "}"
                + ".safe-seg button.active{background:" + accent + ";color:#FFFFFF}"
                + ".search-input{width:100%;height:40px;border-radius:20px;border:1px solid " + inputBorder + ";background:" + inputBg + ";padding:0 18px;font-size:14.5px;color:" + fg + ";outline:none;transition:background .18s ease,border-color .18s ease,box-shadow .18s ease}"
                + ".search-input:focus{background:" + bg + ";border-color:" + accent + ";box-shadow:0 2px 10px rgba(0,0,0,0.08)}"
                + ".page{flex:1;min-height:0;overflow:hidden;width:100%;margin:0;padding:12px 16px 14px;display:grid;grid-template-columns:repeat(4,minmax(0,1fr));gap:12px;align-items:stretch;animation:tlPageIn .28s cubic-bezier(.22,1,.36,1)}"
                + "@keyframes tlPageIn{from{opacity:0;transform:translateY(8px)}to{opacity:1;transform:translateY(0)}}"
                + ".page.no-side{grid-template-columns:minmax(0,780px)}"
                // Классический режим вкладок (по умолчанию, когда «Режим ячеек» выключен)
                + ".g-tabs{flex-shrink:0;display:inline-flex;align-items:center;gap:4px;margin-left:2px;padding:0;background:transparent;border-bottom:none;overflow-x:auto}"
                + ".g-tab{position:relative;border:none;background:transparent;color:" + muted + ";font-family:inherit;font-size:13.5px;font-weight:500;padding:9px 11px 11px;cursor:pointer;white-space:nowrap;transition:color .14s}"
                + ".g-tab:hover{color:" + fg + "}"
                + ".g-tab.active{color:" + fg + ";font-weight:600}"
                + ".g-tab.active::after{content:\"\";position:absolute;left:10px;right:10px;bottom:2px;height:3px;border-radius:3px;background:" + fg + "}"
                + ".page.tab-mode{display:block;overflow-y:auto;overflow-x:hidden;padding:18px 24px 56px;scrollbar-width:thin}"
                + ".page.tab-mode[data-view=\"all\"]{display:grid;grid-template-columns:minmax(0,860px) minmax(270px,360px);gap:28px;align-items:start;justify-content:start}"
                + ".page.tab-mode:not([data-view=\"all\"]) .left-col{display:none}"
                + ".page.tab-mode:not([data-view=\"all\"]) .wiki-side{display:none}"
                + ".page.tab-mode:not([data-view=\"images\"]) #imgSide{display:none}"
                + ".page.tab-mode:not([data-view=\"videos\"]) #vidSide{display:none}"
                + ".page.tab-mode:not([data-view=\"shopping\"]) #shopSide{display:none}"
                + ".page.tab-mode .sites-cell .wiki-card{display:none}"
                + ".wiki-side{display:none}"
                + ".page.tab-mode[data-view=\"all\"] .wiki-side{display:block;position:sticky;top:16px}"
                + ".page.tab-mode .wiki-side:empty{display:none}"
                + ".page.tab-mode .wiki-side .wiki-card{padding:18px;border-radius:18px}"
                + ".page.tab-mode .wiki-side .wiki-img{max-height:240px;border-radius:12px}"
                + "@media(max-width:1120px){.page.tab-mode[data-view=\"all\"]{grid-template-columns:minmax(0,1fr)}.page.tab-mode[data-view=\"all\"] .wiki-side{position:static}}"
                + ".page.tab-mode .left-col{height:auto;max-width:860px;gap:20px}"
                + ".page.tab-mode .panel-cell{height:auto;min-height:0;overflow:visible;border:none;border-radius:0;background:transparent;box-shadow:none}"
                + ".page.tab-mode .cell-hd{padding:0 0 12px;border-bottom:none;background:transparent;font-size:14px}"
                + ".page.tab-mode .sites-cell .cell-hd{display:none}"
                + ".page.tab-mode .cell-body{overflow:visible;padding:0}"
                + ".page.tab-mode .ai-ov{max-height:none;padding:16px 20px;gap:10px}"
                + ".page.tab-mode .img-side-grid{grid-template-columns:repeat(auto-fill,minmax(175px,1fr));gap:10px}"
                + ".page.tab-mode .vid-side-list{display:grid;grid-template-columns:repeat(auto-fill,minmax(300px,1fr));gap:18px}"
                + ".page.tab-mode .shop-list{display:grid;grid-template-columns:repeat(auto-fill,minmax(230px,1fr));gap:16px}"
                + ".page.tab-mode .shop-mps{margin-bottom:14px}"
                + ".left-col{height:100%;min-height:0;display:flex;flex-direction:column;gap:12px}"
                + ".left-col .sites-cell{flex:1;min-height:0;height:auto}"
                + ".ai-ov{flex-shrink:0;border-radius:18px;border:1px solid color-mix(in srgb," + accent + " 34%," + border + ");background:linear-gradient(135deg,color-mix(in srgb," + accent + " " + (dark ? "13%" : "8%") + "," + cardBg + ")," + cardBg + ");padding:14px 17px;display:flex;flex-direction:column;gap:9px;max-height:380px;overflow:hidden}"
                + ".ai-ov.col .ai-body{display:none}"
                + ".ai-hd{display:flex;align-items:center;justify-content:space-between;gap:10px;flex-shrink:0}"
                + ".ai-acts{display:inline-flex;align-items:center;gap:6px;flex-shrink:0}"
                + ".ai-title{display:inline-flex;align-items:center;gap:7px;font-size:13.5px;font-weight:700;color:" + fg + "}"
                + ".ai-star{display:inline-flex;align-items:center;justify-content:center;width:21px;height:21px;border-radius:7px;background:" + accent + ";color:#FFFFFF;font-size:12px}"
                + ".ai-tog{border:1px solid " + border + ";background:transparent;color:" + muted + ";border-radius:12px;padding:2px 9px;font-family:inherit;font-size:11px;font-weight:600;cursor:pointer}"
                + ".ai-tog:hover{border-color:" + accent + ";color:" + fg + "}"
                + ".ai-body{overflow-y:auto;padding-right:6px;font-size:13.4px;line-height:1.54;color:" + snipCol + "}"
                + ".ai-body::-webkit-scrollbar{width:6px}"
                + ".ai-body::-webkit-scrollbar-thumb{background:" + border + ";border-radius:3px}"
                + ".ai-lead{color:" + fg + ";font-size:13.8px;font-weight:500;margin-bottom:7px;line-height:1.52}"
                + ".ai-sum{color:" + snipCol + ";margin-bottom:10px;line-height:1.54}"
                + ".ai-sec{font-size:11.5px;font-weight:700;text-transform:uppercase;letter-spacing:0.35px;color:" + accent + ";margin:8px 0 5px}"
                + ".ai-list{margin:0 0 9px 17px;display:flex;flex-direction:column;gap:5px}"
                + ".ai-list-sub{color:" + muted + ";font-size:12.9px}"
                + ".ai-srcs{display:flex;flex-wrap:wrap;gap:6px;margin-top:2px}"
                + ".ai-src{display:inline-flex;align-items:center;padding:3px 9px;border-radius:11px;background:" + inputBg + ";border:1px solid " + border + ";color:" + accent + ";font-size:11px;font-weight:600;text-decoration:none}"
                + ".ai-src:hover{border-color:" + accent + "}"
                + ".ai-sk-wrap{display:flex;flex-direction:column;gap:7px;padding:2px 0}"
                + ".ai-sk{height:12px;border-radius:6px;background:linear-gradient(90deg," + inputBg + " 25%," + border + " 50%," + inputBg + " 75%);background-size:200% 100%;animation:tlSk 1.2s ease-in-out infinite}"
                + "@media(max-width:1280px){.page{grid-template-columns:repeat(2,minmax(0,1fr))}}"
                + "@media(max-width:780px){html,body{height:auto;overflow-y:auto}.page{flex:none;overflow:visible;grid-template-columns:1fr}.panel-cell{height:auto}.cell-body{overflow-y:visible}}"
                + ".shop-mps{display:flex;flex-wrap:wrap;gap:6px;margin-bottom:12px}"
                + ".shop-mp{display:inline-flex;align-items:center;padding:5px 10px;border-radius:12px;font-size:11.5px;font-weight:700;text-decoration:none;border:1px solid " + border + ";background:" + cardBg + ";color:" + fg + ";transition:transform .12s,border-color .14s}"
                + ".shop-mp:hover{transform:translateY(-1px)}"
                + ".shop-mp.ozon{border-color:rgba(0,91,255,0.45);color:#3B82F6}"
                + ".shop-mp.wb{border-color:rgba(203,17,171,0.45);color:#E879F9}"
                + ".shop-mp.ym{border-color:rgba(245,158,11,0.45);color:#FBBF24}"
                + ".shop-mp.av{border-color:rgba(16,185,129,0.45);color:#34D399}"
                + ".shop-list{display:flex;flex-direction:column;gap:12px}"
                + ".shop-card{display:flex;flex-direction:column;gap:9px;padding:10px;border-radius:16px;border:1px solid " + border + ";background:" + cardBg + ";text-decoration:none;color:" + fg + ";transition:border-color .14s,transform .15s,box-shadow .15s}"
                + ".shop-card:hover{border-color:" + accent + ";transform:translateY(-2px);box-shadow:0 10px 24px rgba(0,0,0," + (dark ? "0.34" : "0.10") + ")}"
                + ".shop-th{position:relative;width:100%;aspect-ratio:4/3;border-radius:12px;overflow:hidden;background:#FFFFFF;border:1px solid " + border + ";padding:6px;display:flex;align-items:center;justify-content:center}"
                + ".shop-th img{width:100%;height:100%;object-fit:contain;display:block;transition:transform .2s ease}"
                + ".shop-card:hover .shop-th img{transform:scale(1.03)}"
                + ".shop-body{display:flex;flex-direction:column;gap:5px;padding:0 2px 2px}"
                + ".shop-st{position:absolute;left:8px;bottom:8px;font-size:11px;font-weight:700;padding:3px 9px;border-radius:9px;background:rgba(24,25,28,0.84);color:#FFFFFF;backdrop-filter:blur(6px);max-width:calc(100% - 16px);white-space:nowrap;overflow:hidden;text-overflow:ellipsis;box-shadow:0 2px 8px rgba(0,0,0,0.25)}"
                + ".shop-st.ozon{background:rgba(0,91,255,0.92);color:#FFFFFF}"
                + ".shop-st.wb{background:rgba(203,17,171,0.92);color:#FFFFFF}"
                + ".shop-st.ym{background:rgba(245,158,11,0.94);color:#111827}"
                + ".shop-st.av{background:rgba(16,185,129,0.92);color:#FFFFFF}"
                + ".shop-price{font-size:19px;font-weight:800;letter-spacing:-0.3px;line-height:1.15;color:#10B981}"
                + ".shop-price-miss{font-size:12.5px;font-weight:600;color:" + accent + ";line-height:1.2}"
                + ".shop-t{font-size:13.2px;font-weight:600;line-height:1.35;color:" + fg + ";display:-webkit-box;-webkit-line-clamp:2;-webkit-box-orient:vertical;overflow:hidden}"
                + ".shop-sk{height:230px;border-radius:16px;background:linear-gradient(90deg," + inputBg + " 25%," + border + " 50%," + inputBg + " 75%);background-size:200% 100%;animation:tlSk 1.2s ease-in-out infinite}"
                + ".panel-cell{height:100%;min-height:0;display:flex;flex-direction:column;overflow:hidden;background:" + (dark ? "rgba(41,42,45,0.55)" : "#F8F9FA") + ";border:1px solid " + border + ";border-radius:18px;padding:0}"
                + ".cell-hd{flex-shrink:0;display:flex;align-items:center;justify-content:space-between;gap:12px;margin:0;padding:14px 16px 10px;border-bottom:1px solid " + border + ";font-size:15px;font-weight:600;color:" + fg + "}"
                + ".cell-hd .stats{margin:0;font-size:12px;font-weight:400;color:" + muted + "}"
                + ".cell-body{flex:1;min-height:0;overflow-y:auto;overflow-x:hidden;overscroll-behavior:contain;padding:14px 10px 18px 16px;scrollbar-gutter:stable}"
                + ".cell-body::-webkit-scrollbar{width:14px}"
                + ".cell-body::-webkit-scrollbar-track{background:" + (dark ? "rgba(255,255,255,0.05)" : "rgba(0,0,0,0.05)") + ";border-radius:7px;margin:6px 2px}"
                + ".cell-body::-webkit-scrollbar-thumb{background:" + (dark ? "#6B7280" : "#9CA3AF") + ";border-radius:7px;min-height:48px;border:3px solid transparent;background-clip:content-box;cursor:grab}"
                + ".cell-body::-webkit-scrollbar-thumb:hover{background:" + accent + ";background-clip:content-box}"
                + ".cell-body::-webkit-scrollbar-thumb:active{background:" + accent + ";border-width:2px;background-clip:content-box;cursor:grabbing}"
                + ".sites-cell .wiki-card{margin-bottom:14px}"
                + ".img-side{}"
                + ".img-side-all{font-size:12.5px;font-weight:500;color:" + accent + ";text-decoration:none;white-space:nowrap}"
                + ".img-side-all:hover{text-decoration:underline}"
                + ".img-side-grid{display:grid;grid-template-columns:repeat(auto-fill,minmax(130px,1fr));gap:9px}"
                + ".img-tile{position:relative;display:block;aspect-ratio:4/3;border-radius:12px;overflow:hidden;background:" + inputBg + ";border:1px solid " + border + ";cursor:pointer;transition:border-color .15s,transform .15s,box-shadow .15s}"
                + ".img-tile:hover{border-color:" + accent + ";transform:translateY(-2px);box-shadow:0 8px 20px rgba(0,0,0," + (dark ? "0.35" : "0.10") + ")}"
                + ".img-tile img{width:100%;height:100%;object-fit:cover;display:block;transition:transform .22s ease}"
                + ".img-tile:hover img{transform:scale(1.04)}"
                + ".img-cap{position:absolute;left:0;right:0;bottom:0;padding:18px 8px 6px;font-size:11px;font-weight:500;color:#FFFFFF;background:linear-gradient(transparent,rgba(0,0,0,0.72));white-space:nowrap;overflow:hidden;text-overflow:ellipsis;opacity:0;transition:opacity .15s}"
                + ".img-tile:hover .img-cap{opacity:1}"
                + ".img-tile.sens img{filter:none;transform:none}"
                + ".img-side.blur-18 .img-tile.sens img{filter:blur(22px);transform:scale(1.08)}"
                + ".sens-b{display:none;position:absolute;inset:0;align-items:center;justify-content:center;font-size:13px;font-weight:700;color:#FFFFFF;background:rgba(0,0,0,0.38)}"
                + ".img-side.blur-18 .img-tile.sens .sens-b{display:flex}"
                + ".img-more{display:block;width:100%;height:40px;margin-top:14px;border-radius:20px;border:1px solid " + accent + ";background:transparent;color:" + accent + ";font-size:13.5px;font-weight:600;cursor:pointer;transition:background .15s,color .15s,opacity .15s}"
                + ".img-more:hover:not(:disabled){background:" + accent + ";color:#FFFFFF}"
                + ".img-more:disabled{opacity:0.6;cursor:default}"
                + ".img-sk{aspect-ratio:4/3;border-radius:12px;background:linear-gradient(90deg," + inputBg + " 25%," + border + " 50%," + inputBg + " 75%);background-size:200% 100%;animation:tlSk 1.2s ease-in-out infinite}"
                + ".vid-side{}"
                + ".vid-side-list{display:flex;flex-direction:column;gap:12px}"
                + ".vid-card{display:flex;flex-direction:column;border-radius:12px;overflow:hidden;background:" + cardBg + ";border:1px solid " + border + ";text-decoration:none;color:" + fg + ";transition:border-color .15s,transform .15s,box-shadow .15s}"
                + ".vid-card:hover{border-color:" + accent + ";transform:translateY(-2px);box-shadow:0 8px 20px rgba(0,0,0," + (dark ? "0.35" : "0.10") + ")}"
                + ".vid-th{position:relative;aspect-ratio:16/9;background:" + inputBg + ";overflow:hidden}"
                + ".vid-th img{width:100%;height:100%;object-fit:cover;display:block;transition:transform .22s ease}"
                + ".vid-card:hover .vid-th img{transform:scale(1.04)}"
                + ".vid-play{position:absolute;left:50%;top:50%;transform:translate(-50%,-50%);width:42px;height:42px;border-radius:50%;background:rgba(0,0,0,0.62);color:#FFFFFF;font-size:15px;display:flex;align-items:center;justify-content:center;padding-left:3px;opacity:0.85;transition:transform .15s,background .15s,opacity .15s}"
                + ".vid-card:hover .vid-play{opacity:1;background:" + accent + ";transform:translate(-50%,-50%) scale(1.08)}"
                + ".vid-dur{position:absolute;right:8px;bottom:8px;padding:2px 6px;border-radius:6px;background:rgba(0,0,0,0.78);color:#FFFFFF;font-size:11.5px;font-weight:600;line-height:1.25}"
                + ".vid-side.blur-18 .vid-card.sens .vid-th img{filter:blur(20px);transform:scale(1.08)}"
                + ".vid-side.blur-18 .vid-card.sens .sens-b{display:flex}"
                + ".vid-info{padding:10px 12px;display:flex;flex-direction:column;gap:4px}"
                + ".vid-t{font-size:13.5px;font-weight:600;line-height:1.35;color:" + fg + ";display:-webkit-box;-webkit-line-clamp:2;-webkit-box-orient:vertical;overflow:hidden}"
                + ".vid-m{font-size:11.5px;color:" + muted + ";white-space:nowrap;overflow:hidden;text-overflow:ellipsis}"
                + ".vid-sk{aspect-ratio:16/9;border-radius:12px;background:linear-gradient(90deg," + inputBg + " 25%," + border + " 50%," + inputBg + " 75%);background-size:200% 100%;animation:tlSk 1.2s ease-in-out infinite}"
                + ".site-sk{height:92px;margin-bottom:12px;border-radius:14px;background:linear-gradient(90deg," + inputBg + " 25%," + border + " 50%," + inputBg + " 75%);background-size:200% 100%;animation:tlSk 1.2s ease-in-out infinite}"
                + "@keyframes tlSk{from{background-position:200% 0}to{background-position:-200% 0}}"
                + ".lb{display:none;position:fixed;inset:0;z-index:100;background:rgba(0,0,0,0.82);backdrop-filter:blur(6px);align-items:center;justify-content:center;padding:28px}"
                + ".lb.open{display:flex}"
                + ".lb-card{max-width:90vw;max-height:90vh;background:" + cardBg + ";border:1px solid " + border + ";border-radius:16px;padding:14px;display:flex;flex-direction:column;gap:10px;box-shadow:0 24px 64px rgba(0,0,0,0.5)}"
                + ".lb-card img{max-width:82vw;max-height:74vh;object-fit:contain;border-radius:10px;background:#000}"
                + ".lb-bar{display:flex;align-items:center;justify-content:space-between;gap:14px}"
                + ".lb-t{font-size:13.5px;color:" + fg + ";white-space:nowrap;overflow:hidden;text-overflow:ellipsis}"
                + ".lb-btn{padding:6px 14px;border-radius:16px;background:" + accent + ";color:#FFFFFF;text-decoration:none;font-size:12.5px;font-weight:500;white-space:nowrap}"
                + ".stats{font-size:12px;color:" + muted + ";margin-bottom:14px}"
                + ".res-item{position:relative;background:" + cardBg + ";border:1px solid " + border + ";border-radius:14px;padding:14px 18px;margin-bottom:12px;transition:border-color .15s ease,box-shadow .15s ease,transform .14s ease}"
                + ".res-item:hover{border-color:" + accent + ";box-shadow:0 6px 20px rgba(0,0,0," + (dark ? "0.28" : "0.08") + ");transform:translateY(-1px)}"
                + ".res-meta{display:flex;align-items:center;gap:8px;font-size:12px;color:" + muted + ";margin-bottom:5px;overflow:hidden}"
                + ".res-fav{width:16px;height:16px;border-radius:3px;object-fit:contain;flex-shrink:0}"
                + ".res-dot{width:18px;height:18px;border-radius:50%;background:" + inputBg + ";color:" + accent + ";display:inline-flex;align-items:center;justify-content:center;font-size:10.5px;font-weight:700;flex-shrink:0}"
                + ".res-domain{color:" + fg + ";font-weight:500;white-space:nowrap}"
                + ".res-url{color:" + muted + ";white-space:nowrap;overflow:hidden;text-overflow:ellipsis}"
                + ".res-title{display:inline-block;font-size:17.5px;font-weight:600;color:" + linkCol + ";text-decoration:none;line-height:1.3;margin-bottom:4px;transition:color .14s ease}"
                + ".res-title::after{content:\"\";position:absolute;inset:0;border-radius:14px}"
                + ".res-title:hover{text-decoration:underline}"
                + ".res-title:visited{color:" + visitedCol + "}"
                + ".res-snip{font-size:13.5px;color:" + snipCol + ";line-height:1.5}"
                + ".wiki-card{border:1px solid " + border + ";border-radius:14px;padding:16px;background:" + cardBg + "}"
                + ".wiki-img{width:100%;max-height:180px;object-fit:cover;border-radius:10px;margin-bottom:12px}"
                + ".wiki-label{font-size:11px;color:" + accent + ";font-weight:600;margin-bottom:4px;text-transform:uppercase;letter-spacing:0.4px}"
                + ".wiki-title{display:block;font-size:19px;font-weight:600;color:" + fg + ";text-decoration:none;margin-bottom:8px}"
                + ".wiki-title:hover{color:" + accent + "}"
                + ".wiki-text{font-size:13px;color:" + snipCol + ";line-height:1.55;margin-bottom:10px}"
                + ".wiki-more{font-size:12.5px;color:" + accent + ";text-decoration:none;font-weight:500}"
                + ".empty{padding:48px 0;color:" + muted + "}"
                + ".empty h3{color:" + fg + ";font-size:18px;font-weight:500;margin-bottom:8px}"
                + ".pager{display:flex;align-items:center;gap:8px;flex-wrap:wrap;margin-top:34px;padding-top:20px;border-top:1px solid " + border + "}"
                + ".pg-num,.pg-btn{display:inline-flex;align-items:center;justify-content:center;height:36px;padding:0 13px;border-radius:18px;font-size:13.5px;font-weight:500;text-decoration:none;border:1px solid " + border + ";background:" + cardBg + ";color:" + fg + ";transition:all .15s}"
                + ".pg-num{min-width:36px;padding:0 10px}"
                + ".pg-num:hover,.pg-btn:hover{background:" + inputBg + ";border-color:" + accent + ";color:" + accent + "}"
                + ".pg-num.active{background:" + accent + ";border-color:" + accent + ";color:#FFFFFF}"
                + ".pg-btn.next{border-color:" + accent + ";color:" + accent + ";padding:0 18px}"
                + ".pg-btn.next:hover{background:" + accent + ";color:#FFFFFF}"
                + "</style></head><body>"
                + "<header class=\"top\">"
                + "<a class=\"brand\" href=\"terralume://home\">Terra<span>Lume</span></a>"
                + "<form class=\"search-form\" onsubmit=\"event.preventDefault();var v=this.q.value.trim();if(v)location.href='terralume://search?q='+encodeURIComponent(v);\">"
                + "<input class=\"search-input\" name=\"q\" type=\"text\" value=\"" + qEsc + "\" placeholder=\"Поиск в TerraLume…\">"
                + "</form>"
                + gTabsHtml
                + "</header>"
                + "<main class=\"" + pageCls + "\" id=\"searchPage\" data-view=\"" + initView + "\">"
                + "<div class=\"left-col\">"
                + aiBoxHtml
                + "<section class=\"panel-cell sites-cell\">"
                + "<div class=\"cell-hd\"><span>Сайты</span>" + metaLine + "</div>"
                + "<div class=\"cell-body\" id=\"sitesSideBody\">"
                + sitesInner
                + "</div></section></div>"
                + wikiSideHtml
                + sideImgHtml
                + sideVidHtml
                + sideShopHtml
                + "</main>"
                + "<div class=\"lb\" id=\"sideLb\" onclick=\"if(event.target===this)closeSideLb();\">"
                + "<div class=\"lb-card\"><img id=\"lbImg\" src=\"\" alt=\"\" referrerpolicy=\"no-referrer\">"
                + "<div class=\"lb-bar\"><div class=\"lb-t\" id=\"lbT\"></div><div style=\"display:flex;gap:8px;flex-shrink:0\"><button type=\"button\" class=\"lb-btn\" id=\"lbSaveJpg\" style=\"cursor:pointer\" onclick=\"saveSideLbJpg()\">Сохранить JPG</button><a class=\"lb-btn\" id=\"lbLink\" href=\"#\">Открыть сайт →</a></div></div>"
                + "</div></div>"
                + "<script>"
                + "var SIDE_Q=" + qJs + ",SIDE_VQD=" + vqdJs + ",SIDE_NEXT=" + nextJs + ",SIDE_LOADING=false,SIDE_SEEN={};"
                + "(function(){var ex=document.querySelectorAll('#imgSideGrid .img-tile');for(var i=0;i<ex.length;i++){var k=ex[i].dataset.img||ex[i].dataset.thumb||'';if(k)SIDE_SEEN[k]=1;}})();"
                + "function postMsg(o){if(window.chrome&&window.chrome.webview)window.chrome.webview.postMessage(JSON.stringify(o));}"
                + "function openSideLb(el){var src=el.dataset.img||'',im=el.querySelector('img');if(!src&&im)src=im.src;document.getElementById('lbImg').src=src;document.getElementById('lbT').textContent=el.dataset.title||el.dataset.dom||'';var lnk=document.getElementById('lbLink');lnk.href=el.dataset.page||src;lnk.style.display=el.dataset.page?'inline-block':'none';document.getElementById('sideLb').classList.add('open');}"
                + "function closeSideLb(){document.getElementById('sideLb').classList.remove('open');document.getElementById('lbImg').src='';}"
                + "function saveSideLbJpg(){var im=document.getElementById('lbImg'),t=document.getElementById('lbT'),b=document.getElementById('lbSaveJpg');if(!im||!im.src)return;if(b)b.textContent='Сохранение…';postMsg({action:'save_jpg',url:im.src,title:t?t.textContent:''});}"
                + "window.tlJpgSaved=function(ok){var b=document.getElementById('lbSaveJpg');if(b){b.textContent=ok?'Сохранено JPG ✓':'Ошибка';setTimeout(function(){b.textContent='Сохранить JPG';},2000);}};"
                + "document.addEventListener('keydown',function(e){if(e.key==='Escape')closeSideLb();});"
                + "var VID_POOL=" + vidPoolJson + ",VID_SHOWN=0;"
                + "function setSideSafe(hide){var box=document.getElementById('imgSide');if(box)box.classList.toggle('blur-18',hide);var vbox=document.getElementById('vidSide');if(vbox)vbox.classList.toggle('blur-18',hide);var bS=document.getElementById('sShow'),bH=document.getElementById('sHide');if(bS)bS.classList.toggle('active',!hide);if(bH)bH.classList.toggle('active',hide);postMsg({action:'set_safe',value:hide});}"
                + "function makeSideCard(it,idx){var card=document.createElement('div');var isSens=!!(it.nsfw||it.sens);card.className='img-tile'+(isSens?' sens':'');card.title=it.title||'';card.dataset.img=it.img||it.thumb||'';card.dataset.thumb=it.thumb||it.img||'';card.dataset.page=it.page||'';card.dataset.title=it.title||'';card.dataset.dom=it.dom||'';card.onclick=function(){openSideLb(card);};var im=document.createElement('img');var isEager=(typeof idx==='number'&&idx<9);im.loading=isEager?'eager':'lazy';if(isEager)im.fetchPriority='high';im.decoding='async';im.referrerPolicy='no-referrer';im.src=it.thumb||it.img||'';im.onerror=function(){if(!this.dataset.fb&&it.img&&this.src!==it.img){this.dataset.fb='1';this.src=it.img;}else{card.style.display='none';}};card.appendChild(im);if(isSens){var b=document.createElement('span');b.className='sens-b';b.textContent='18+';card.appendChild(b);}if(it.dom){var cp=document.createElement('div');cp.className='img-cap';cp.textContent=it.dom;card.appendChild(cp);}return card;}"
                + "function updateSideMeta(hasSens){var c=document.getElementById('sideImgCnt');if(c){var n=document.querySelectorAll('#imgSideGrid .img-tile').length;c.textContent=n+' фото';}if(hasSens){var sw=document.getElementById('sideSafe');if(sw)sw.style.display='inline-flex';}var btn=document.getElementById('sideImgMore');if(btn){if(SIDE_NEXT){btn.style.display='block';btn.disabled=false;btn.textContent='Загрузить ещё 30';}else{btn.style.display='none';}}}"
                + "function tlApplySideImages(data){var box=document.getElementById('imgSide'),grid=document.getElementById('imgSideGrid');if(!box||!grid)return;var items=Array.isArray(data)?data:(data&&data.items?data.items:[]);if(data&&!Array.isArray(data)){SIDE_VqdSet(data.vqd,data.next);}if(!items.length){var _pg=document.getElementById('searchPage');if(_pg&&_pg.classList.contains('tab-mode')){grid.innerHTML='<div class=\"empty\" style=\"grid-column:1/-1\">Картинки не найдены</div>';var _ic=document.getElementById('sideImgCnt');if(_ic)_ic.textContent='0 фото';}else{box.style.display='none';}return;}SIDE_SEEN={};var frag=document.createDocumentFragment(),hasSens=false,added=0;for(var i=0;i<items.length&&i<30;i++){var it=items[i],k=it.img||it.thumb||'';if(!k||SIDE_SEEN[k])continue;SIDE_SEEN[k]=1;if(it.nsfw||it.sens)hasSens=true;frag.appendChild(makeSideCard(it,added++));}grid.innerHTML='';grid.appendChild(frag);updateSideMeta(hasSens);}"
                + "function SIDE_VqdSet(v,n){if(typeof v==='string')SIDE_VQD=v;if(typeof n==='string')SIDE_NEXT=n;}"
                + "function loadMoreSide(){if(SIDE_LOADING||!SIDE_NEXT)return;SIDE_LOADING=true;var btn=document.getElementById('sideImgMore');if(btn){btn.disabled=true;btn.textContent='Загрузка…';}postMsg({action:'more_images',query:SIDE_Q,vqd:SIDE_VQD,next:SIDE_NEXT});}"
                + "window.tlAppendImages=function(cards,nextPath){SIDE_LOADING=false;SIDE_NEXT=nextPath||'';var grid=document.getElementById('imgSideGrid');if(!grid)return;var frag=document.createDocumentFragment(),hasSens=false;if(cards&&cards.length){for(var i=0;i<cards.length;i++){var it=cards[i],k=it.img||it.thumb||'';if(!k||SIDE_SEEN[k])continue;SIDE_SEEN[k]=1;if(it.nsfw||it.sens)hasSens=true;frag.appendChild(makeSideCard(it,99));}grid.appendChild(frag);}updateSideMeta(hasSens);};"
                + "function setSearchTab(t){var pg=document.getElementById('searchPage');if(!pg)return;pg.setAttribute('data-view',t);pg.scrollTop=0;var bs=document.querySelectorAll('#gTabs .g-tab');for(var i=0;i<bs.length;i++)bs[i].classList.toggle('active',bs[i].getAttribute('data-tab')===t);if(window.tlRequestMissingCells)window.tlRequestMissingCells();}"
                + "(function(){var pg=document.getElementById('searchPage'),tabM=pg&&pg.classList.contains('tab-mode'),root=tabM?pg:document.getElementById('imgSideBody'),sent=document.getElementById('sideSentinel');if(root&&sent&&window.IntersectionObserver){var ob=new IntersectionObserver(function(es){for(var i=0;i<es.length;i++){if(es[i].isIntersecting)loadMoreSide();}},{root:root,rootMargin:'220px'});ob.observe(sent);}})();"
                + "function makeVidCard(it,idx){var a=document.createElement('a');a.className='vid-card'+(it.nsfw?' sens':'');a.href=it.url||'#';a.title=it.title||'';var th=document.createElement('div');th.className='vid-th';if(it.thumb){var im=document.createElement('img');var isEager=(typeof idx==='number'&&idx<6);im.loading=isEager?'eager':'lazy';if(isEager)im.fetchPriority='high';im.decoding='async';im.referrerPolicy='no-referrer';im.src=it.thumb;im.onerror=function(){this.style.display='none';};th.appendChild(im);}var pl=document.createElement('span');pl.className='vid-play';pl.textContent='▶';th.appendChild(pl);if(it.dur){var dr=document.createElement('span');dr.className='vid-dur';dr.textContent=it.dur;th.appendChild(dr);}if(it.nsfw){var sb=document.createElement('span');sb.className='sens-b';sb.textContent='18+';th.appendChild(sb);}var inf=document.createElement('div');inf.className='vid-info';var tt=document.createElement('div');tt.className='vid-t';tt.textContent=it.title||'';var mm=document.createElement('div');mm.className='vid-m';var mtxt=it.author||it.dom||'';if(it.views)mtxt=mtxt?(mtxt+' · '+it.views):it.views;mm.textContent=mtxt;inf.appendChild(tt);inf.appendChild(mm);a.appendChild(th);a.appendChild(inf);return a;}"
                + "function updateVidMeta(){var c=document.getElementById('sideVidCnt');if(c){var n=document.querySelectorAll('#vidSideList .vid-card').length;c.textContent=n+' видео';}var btn=document.getElementById('sideVidMore');if(btn){btn.style.display=VID_POOL.length>0?'block':'none';btn.disabled=false;btn.textContent='Загрузить ещё '+Math.min(20,VID_POOL.length);}}"
                + "function loadMoreVid(){var list=document.getElementById('vidSideList');if(!list||!VID_POOL.length)return;var chunk=VID_POOL.splice(0,20);var frag=document.createDocumentFragment();for(var i=0;i<chunk.length;i++)frag.appendChild(makeVidCard(chunk[i],99));list.appendChild(frag);updateVidMeta();}"
                + "function tlApplySideVideos(data){var box=document.getElementById('vidSide'),list=document.getElementById('vidSideList');if(!box||!list)return;var items=data&&data.items?data.items:[];if(!items.length){var _pg=document.getElementById('searchPage');if(_pg&&_pg.classList.contains('tab-mode')){list.innerHTML='<div class=\"empty\" style=\"grid-column:1/-1\">Видео не найдено</div>';var _vc=document.getElementById('sideVidCnt');if(_vc)_vc.textContent='0 видео';}else{box.style.display='none';}return;}var first=items.slice(0,20);VID_POOL=items.slice(20);var frag=document.createDocumentFragment();for(var i=0;i<first.length;i++)frag.appendChild(makeVidCard(first[i],i));list.innerHTML='';list.appendChild(frag);updateVidMeta();}"
                + "(function(){var pg=document.getElementById('searchPage'),tabM=pg&&pg.classList.contains('tab-mode'),vr=tabM?pg:document.getElementById('vidSideBody'),vs=document.getElementById('vidSentinel');if(vr&&vs&&window.IntersectionObserver){var vob=new IntersectionObserver(function(es){for(var i=0;i<es.length;i++){if(es[i].isIntersecting)loadMoreVid();}},{root:vr,rootMargin:'220px'});vob.observe(vs);}})();"
                + "function toggleAiOv(){var box=document.getElementById('aiOverview'),b=document.getElementById('aiTog');if(!box)return;var c=box.classList.toggle('col');if(b)b.textContent=c?'Развернуть':'Свернуть';}"
                + "function openAiInNewTab(){if(SIDE_Q)postMsg({action:'open_ai_tab',query:SIDE_Q});}"
                + "function tlApplySideWiki(html){var w=document.getElementById('wikiSide');if(!w)return;w.innerHTML=html||'';}"
                + "function tlApplySideAi(data){var box=document.getElementById('aiOverview'),body=document.getElementById('aiBody'),bdg=document.getElementById('aiBadge');tlApplySideWiki(data&&data.wikiHtml?data.wikiHtml:'');if(!box||!body)return;box.dataset.done='1';if(!data||!data.html){box.style.display='none';return;}body.innerHTML=data.html;if(bdg&&data.badge)bdg.textContent=data.badge;box.style.display='flex';}"
                + "function shopStoreCls(s){var l=(s||'').toLowerCase();if(l.indexOf('ozon')>=0)return ' ozon';if(l.indexOf('wildberries')>=0)return ' wb';if(l.indexOf('яндекс')>=0)return ' ym';if(l.indexOf('авито')>=0)return ' av';return '';}"
                + "function tlApplySideShop(data){var list=document.getElementById('shopSideList'),cnt=document.getElementById('sideShopCnt');if(!list)return;var items=data&&data.items?data.items:[];if(!items.length){list.innerHTML='<div class=\"empty\" style=\"padding:20px 4px;font-size:12.5px\">Откройте поиск на маркетплейсах выше</div>';if(cnt)cnt.textContent='0 предл.';return;}var frag=document.createDocumentFragment();for(var i=0;i<items.length;i++){var it=items[i];var a=document.createElement('a');a.className='shop-card';a.href=it.url||'#';a.title=it.title||'';var th=document.createElement('div');th.className='shop-th';if(it.thumb){var im=document.createElement('img');im.loading=i<4?'eager':'lazy';im.decoding='async';im.referrerPolicy='no-referrer';im.src=it.thumb;im.onerror=function(){this.style.display='none';};th.appendChild(im);}var st=document.createElement('span');st.className='shop-st'+shopStoreCls(it.store);st.textContent=it.store||it.dom||'Магазин';th.appendChild(st);a.appendChild(th);var bd=document.createElement('div');bd.className='shop-body';if(it.price){var pr=document.createElement('div');pr.className='shop-price';pr.textContent=it.price;bd.appendChild(pr);}else{var pm=document.createElement('div');pm.className='shop-price-miss';pm.textContent='Узнать цену →';bd.appendChild(pm);}var tt=document.createElement('div');tt.className='shop-t';tt.textContent=it.title||'';bd.appendChild(tt);a.appendChild(bd);frag.appendChild(a);}list.innerHTML='';list.appendChild(frag);if(cnt)cnt.textContent=items.length+' предл.';}"
                + "function tlApplySideSites(data){var b=document.getElementById('sitesSideBody');if(b&&typeof data.html==='string')b.innerHTML=data.html;var m=document.getElementById('sideSitesMeta');if(m&&typeof data.meta==='string')m.outerHTML=data.meta;if(data&&data.wikiHtml)tlApplySideWiki(data.wikiHtml);}"
                + "window.tlRequestMissingCells=function(){if(document.querySelector('#sitesSideBody .site-sk'))postMsg({action:'side_sites_ready',query:SIDE_Q,page:" + Math.Max(1, resp.Page) + "});if(document.querySelector('#imgSideGrid .img-sk'))postMsg({action:'side_images_ready',query:SIDE_Q});if(document.querySelector('#vidSideList .vid-sk'))postMsg({action:'side_videos_ready',query:SIDE_Q});if(document.querySelector('#aiOverview .ai-sk'))postMsg({action:'side_ai_ready',query:SIDE_Q});if(document.querySelector('#shopSideList .shop-sk'))postMsg({action:'side_shop_ready',query:SIDE_Q});};"
                + "if(window.chrome&&window.chrome.webview){window.chrome.webview.addEventListener('message',function(e){var d=e.data;if(typeof d==='string'){try{d=JSON.parse(d);}catch(_){return;}}if(d&&d.type==='side_sites')tlApplySideSites(d);else if(d&&d.type==='side_images')tlApplySideImages(d);else if(d&&d.type==='side_videos')tlApplySideVideos(d);else if(d&&d.type==='side_ai')tlApplySideAi(d);else if(d&&d.type==='side_shop')tlApplySideShop(d);});window.tlRequestMissingCells();window.addEventListener('pageshow',function(){window.tlRequestMissingCells();});setTimeout(function(){var ss=document.querySelector('#sitesSideBody .site-sk');if(ss){var b=document.getElementById('sitesSideBody');if(b)b.innerHTML='<div class=\"empty\"><h3>Загрузка затянулась</h3><p><a class=\"pg-btn next\" href=\"'+location.href+'\" onclick=\"location.reload();return false;\">Повторить</a></p></div>';var m=document.getElementById('sideSitesMeta');if(m)m.textContent='';}var is=document.querySelector('#imgSideGrid .img-sk');if(is){var g=document.getElementById('imgSideGrid');if(g)g.innerHTML='';var sc=document.getElementById('sideImgCnt');if(sc)sc.textContent='нет данных';}var vs=document.querySelector('#vidSideList .vid-sk');if(vs){var vl=document.getElementById('vidSideList');if(vl)vl.innerHTML='';var vc=document.getElementById('sideVidCnt');if(vc)vc.textContent='нет данных';}var shs=document.querySelector('#shopSideList .shop-sk');if(shs){var sl=document.getElementById('shopSideList');if(sl)sl.innerHTML='<div class=\"empty\" style=\"padding:20px 4px;font-size:12.5px\">Откройте поиск на маркетплейсах выше</div>';var shc=document.getElementById('sideShopCnt');if(shc)shc.textContent='0 предл.';}var ab=document.getElementById('aiOverview');if(ab&&!ab.dataset.done){ab.style.display='none';}},6500);}"
                + "</script>"
                + GetCatEggHtml(resp.Query)
                + "</body></html>";
        }

        public static string RenderAiTabHtml(string query, AiOverviewResponse aiResp, AppSettings cfg)
        {
            bool dark = cfg != null && cfg.IsDark;
            string accent = (cfg != null ? cfg.Accent : "#0F766E");
            string bg = dark ? "#202124" : "#FFFFFF";
            string cardBg = dark ? "#292A2D" : "#F8F9FA";
            string fg = dark ? "#E8EAED" : "#202124";
            string muted = dark ? "#9AA0A6" : "#64748B";
            string snipCol = dark ? "#BDC1C6" : "#4D5156";
            string border = dark ? "#3C4043" : "#E5E7EB";
            string inputBg = dark ? "#292A2D" : "#F1F3F4";
            string q = (query ?? "").Trim();
            string qEsc = Esc(q);
            string qJs = new JavaScriptSerializer().Serialize(q);
            bool hasQ = q.Length > 0;
            string aiInner = (aiResp != null)
                ? RenderAiOverviewInnerHtml(aiResp)
                : "<div class=\"ai-sk-wrap\"><div class=\"ai-sk\" style=\"width:92%\"></div><div class=\"ai-sk\" style=\"width:80%\"></div><div class=\"ai-sk\" style=\"width:62%\"></div></div>";
            string badge = (aiResp != null && !string.IsNullOrEmpty(aiResp.Badge)) ? aiResp.Badge : "Обзор от ИИ";
            string wikiHtml = (aiResp != null && aiResp.Wiki != null) ? RenderWikiCardHtml(aiResp.Wiki) : "";
            string stateAttr = (aiResp != null) ? " data-done=\"1\"" : "";

            string mainContent;
            if (!hasQ)
            {
                mainContent = "<main class=\"ai-empty\">"
                    + "<div class=\"ai-hero-ic\">✦</div>"
                    + "<h1>Обзор от ИИ TerraLume</h1>"
                    + "<p>Задай вопрос — покажу развёрнутый ответ с фактами, источниками и справкой из Википедии в отдельной вкладке.</p>"
                    + "<form class=\"ai-hero-form\" onsubmit=\"event.preventDefault();var v=this.q.value.trim();if(v)location.href='terralume://ai?q='+encodeURIComponent(v);\">"
                    + "<input class=\"ai-hero-in\" name=\"q\" type=\"text\" placeholder=\"Например: что такое квантовая физика\" autofocus>"
                    + "<button class=\"ai-hero-btn\" type=\"submit\">Спросить</button>"
                    + "</form>"
                    + "<div class=\"ai-prov-row\">"
                    + "<a class=\"ai-prov\" href=\"https://gemini.google.com/app\">✦ Gemini</a>"
                    + "<a class=\"ai-prov\" href=\"https://chat.deepseek.com/\">D DeepSeek</a>"
                    + "<a class=\"ai-prov\" href=\"https://chatgpt.com/\">G ChatGPT</a>"
                    + "<a class=\"ai-prov\" href=\"https://www.perplexity.ai/\">P Perplexity</a>"
                    + "</div></main>";
            }
            else
            {
                mainContent = "<main class=\"ai-page\">"
                    + "<section class=\"ai-ov\" id=\"aiOverview\"" + stateAttr + ">"
                    + "<div class=\"ai-hd\"><span class=\"ai-title\"><span class=\"ai-star\">✦</span><span id=\"aiBadge\">" + Esc(badge) + "</span></span>"
                    + "<span class=\"ai-q-tag\">" + qEsc + "</span></div>"
                    + "<div class=\"ai-body\" id=\"aiBody\">" + aiInner + "</div>"
                    + "<div class=\"ai-foot\"><a class=\"ai-back\" href=\"terralume://search?q=" + Uri.EscapeDataString(q) + "\">← Все результаты поиска</a>"
                    + "<a class=\"ai-prov-mini\" href=\"https://gemini.google.com/app\">Gemini</a>"
                    + "<a class=\"ai-prov-mini\" href=\"https://chat.deepseek.com/\">DeepSeek</a>"
                    + "<a class=\"ai-prov-mini\" href=\"https://chatgpt.com/\">ChatGPT</a>"
                    + "<a class=\"ai-prov-mini\" href=\"https://www.perplexity.ai/\">Perplexity</a></div>"
                    + "</section>"
                    + "<div class=\"wiki-side\" id=\"wikiSide\">" + wikiHtml + "</div>"
                    + "</main>";
            }

            return "<!DOCTYPE html><html lang=\"ru\"><head><meta charset=\"utf-8\">"
                + "<meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">"
                + "<title>" + (hasQ ? (qEsc + " — ИИ TerraLume") : "ИИ — TerraLume") + "</title>"
                + "<style>"
                + "*{box-sizing:border-box;margin:0;padding:0}"
                + "html,body{min-height:100%;background:" + bg + ";color:" + fg + ";font-family:\"Segoe UI\",system-ui,sans-serif;font-size:14.5px;line-height:1.58}"
                + ".top{position:sticky;top:0;z-index:10;background:" + bg + ";border-bottom:1px solid " + border + ";padding:12px 24px;display:flex;align-items:center;gap:18px;flex-wrap:wrap}"
                + ".brand{font-size:19px;font-weight:700;letter-spacing:-0.4px;color:" + fg + ";text-decoration:none;white-space:nowrap}"
                + ".brand span{color:" + accent + "}"
                + ".search-form{flex:1;min-width:220px;max-width:600px;display:flex;gap:8px}"
                + ".search-input{flex:1;height:40px;border-radius:20px;border:1px solid " + border + ";background:" + inputBg + ";padding:0 18px;font-size:14.5px;color:" + fg + ";outline:none}"
                + ".search-input:focus{background:" + bg + ";border-color:" + accent + "}"
                + ".search-btn{height:40px;padding:0 18px;border-radius:20px;border:none;background:" + accent + ";color:#FFFFFF;font-size:13.5px;font-weight:600;cursor:pointer}"
                + ".ai-empty{max-width:680px;margin:10vh auto 40px;padding:0 24px;text-align:center}"
                + ".ai-hero-ic{width:54px;height:54px;border-radius:16px;background:" + accent + ";color:#FFFFFF;font-size:26px;display:inline-flex;align-items:center;justify-content:center;margin-bottom:16px}"
                + ".ai-empty h1{font-size:28px;font-weight:700;margin-bottom:8px}"
                + ".ai-empty p{color:" + muted + ";margin-bottom:24px;font-size:15px}"
                + ".ai-hero-form{display:flex;gap:10px;margin-bottom:22px}"
                + ".ai-hero-in{flex:1;height:46px;border-radius:23px;border:1px solid " + border + ";background:" + inputBg + ";padding:0 20px;font-size:15px;color:" + fg + ";outline:none}"
                + ".ai-hero-in:focus{background:" + bg + ";border-color:" + accent + "}"
                + ".ai-hero-btn{height:46px;padding:0 22px;border-radius:23px;border:none;background:" + accent + ";color:#FFFFFF;font-size:14.5px;font-weight:600;cursor:pointer}"
                + ".ai-prov-row{display:flex;flex-wrap:wrap;justify-content:center;gap:10px}"
                + ".ai-prov{padding:9px 16px;border-radius:16px;border:1px solid " + border + ";background:" + cardBg + ";color:" + fg + ";text-decoration:none;font-size:13.5px;font-weight:600;transition:border-color .14s,transform .14s}"
                + ".ai-prov:hover{border-color:" + accent + ";transform:translateY(-1px)}"
                + ".ai-page{max-width:1280px;margin:0 auto;padding:24px;display:grid;grid-template-columns:minmax(0,1fr) minmax(280px,360px);gap:28px;align-items:start}"
                + "@media(max-width:980px){.ai-page{grid-template-columns:1fr}}"
                + ".ai-ov{border-radius:20px;border:1px solid color-mix(in srgb," + accent + " 36%," + border + ");background:linear-gradient(135deg,color-mix(in srgb," + accent + " " + (dark ? "13%" : "7%") + "," + cardBg + ")," + cardBg + ");padding:22px 26px;display:flex;flex-direction:column;gap:14px}"
                + ".ai-hd{display:flex;align-items:center;justify-content:space-between;gap:12px;flex-wrap:wrap}"
                + ".ai-title{display:inline-flex;align-items:center;gap:9px;font-size:16px;font-weight:700;color:" + fg + "}"
                + ".ai-star{display:inline-flex;align-items:center;justify-content:center;width:26px;height:26px;border-radius:8px;background:" + accent + ";color:#FFFFFF;font-size:14px}"
                + ".ai-q-tag{font-size:12.5px;color:" + muted + ";max-width:420px;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}"
                + ".ai-body{font-size:15px;line-height:1.62;color:" + snipCol + "}"
                + ".ai-lead{color:" + fg + ";font-size:16px;font-weight:500;margin-bottom:10px}"
                + ".ai-sum{color:" + snipCol + ";margin-bottom:14px}"
                + ".ai-sec{font-size:12px;font-weight:700;text-transform:uppercase;letter-spacing:0.4px;color:" + accent + ";margin:12px 0 6px}"
                + ".ai-list{margin:0 0 12px 20px;display:flex;flex-direction:column;gap:6px}"
                + ".ai-list-sub{color:" + muted + ";font-size:14px}"
                + ".ai-srcs{display:flex;flex-wrap:wrap;gap:7px;margin-top:8px}"
                + ".ai-src{display:inline-flex;align-items:center;padding:4px 11px;border-radius:12px;background:" + inputBg + ";border:1px solid " + border + ";color:" + accent + ";font-size:12px;font-weight:600;text-decoration:none}"
                + ".ai-src:hover{border-color:" + accent + "}"
                + ".ai-foot{display:flex;flex-wrap:wrap;align-items:center;gap:10px;padding-top:12px;border-top:1px solid " + border + "}"
                + ".ai-back{font-size:13px;font-weight:600;color:" + accent + ";text-decoration:none;margin-right:auto}"
                + ".ai-back:hover{text-decoration:underline}"
                + ".ai-prov-mini{padding:5px 12px;border-radius:12px;border:1px solid " + border + ";color:" + muted + ";text-decoration:none;font-size:12px;font-weight:600}"
                + ".ai-prov-mini:hover{border-color:" + accent + ";color:" + fg + "}"
                + ".ai-sk-wrap{display:flex;flex-direction:column;gap:9px;padding:6px 0}"
                + ".ai-sk{height:14px;border-radius:7px;background:linear-gradient(90deg," + inputBg + " 25%," + border + " 50%," + inputBg + " 75%);background-size:200% 100%;animation:tlSk 1.2s ease-in-out infinite}"
                + "@keyframes tlSk{from{background-position:200% 0}to{background-position:-200% 0}}"
                + ".wiki-side:empty{display:none}"
                + ".wiki-card{position:sticky;top:76px;border:1px solid " + border + ";border-radius:18px;padding:18px;background:" + cardBg + "}"
                + ".wiki-img{width:100%;max-height:240px;object-fit:cover;border-radius:12px;margin-bottom:12px}"
                + ".wiki-label{font-size:11px;color:" + accent + ";font-weight:600;margin-bottom:4px;text-transform:uppercase;letter-spacing:0.4px}"
                + ".wiki-title{display:block;font-size:19px;font-weight:600;color:" + fg + ";text-decoration:none;margin-bottom:8px}"
                + ".wiki-title:hover{color:" + accent + "}"
                + ".wiki-text{font-size:13.5px;color:" + snipCol + ";line-height:1.55;margin-bottom:10px}"
                + ".wiki-more{font-size:12.5px;color:" + accent + ";text-decoration:none;font-weight:500}"
                + "</style></head><body>"
                + "<header class=\"top\">"
                + "<a class=\"brand\" href=\"terralume://home\">Terra<span>Lume</span></a>"
                + "<form class=\"search-form\" onsubmit=\"event.preventDefault();var v=this.q.value.trim();if(v)location.href='terralume://ai?q='+encodeURIComponent(v);\">"
                + "<input class=\"search-input\" name=\"q\" type=\"text\" value=\"" + qEsc + "\" placeholder=\"Спросить у ИИ TerraLume…\">"
                + "<button class=\"search-btn\" type=\"submit\">Спросить</button>"
                + "</form></header>"
                + mainContent
                + "<script>"
                + "var AI_Q=" + qJs + ";"
                + "function postMsg(o){if(window.chrome&&window.chrome.webview)window.chrome.webview.postMessage(JSON.stringify(o));}"
                + "function applyAi(d){var box=document.getElementById('aiOverview'),b=document.getElementById('aiBody'),bdg=document.getElementById('aiBadge'),w=document.getElementById('wikiSide');if(w)w.innerHTML=(d&&d.wikiHtml)?d.wikiHtml:'';if(!box||!b)return;box.dataset.done='1';if(!d||!d.html){b.innerHTML='<p>Не удалось сформировать ответ. Попробуйте <a class=\"ai-back\" href=\"terralume://search?q='+encodeURIComponent(AI_Q)+'\">открыть обычный поиск</a>.</p>';return;}b.innerHTML=d.html;if(bdg&&d.badge)bdg.textContent=d.badge;}"
                + "if(AI_Q&&window.chrome&&window.chrome.webview){window.chrome.webview.addEventListener('message',function(e){var d=e.data;if(typeof d==='string'){try{d=JSON.parse(d);}catch(_){return;}}if(d&&d.type==='side_ai')applyAi(d);});if(document.querySelector('#aiOverview .ai-sk'))postMsg({action:'side_ai_ready',query:AI_Q});}"
                + "</script>" + GetCatEggHtml(query) + "</body></html>";
        }

        public static string RenderImagesHtml(ImageSearchResponse resp, AppSettings cfg)
        {
            bool dark = cfg != null && cfg.IsDark;
            string accent = (cfg != null ? cfg.Accent : "#0F766E");
            string bg = dark ? "#202124" : "#FFFFFF";
            string fg = dark ? "#E8EAED" : "#202124";
            string border = dark ? "#3C4043" : "#ECEEF0";
            string inputBg = dark ? "#292A2D" : "#F8F9FA";
            string inputBorder = dark ? "#4A4C50" : "#DADCE0";
            string muted = dark ? "#9AA0A6" : "#70757A";
            string cardBg = dark ? "#292A2D" : "#F8F9FA";
            bool safe = cfg == null || cfg.SafeSearch;
            bool hasNsfw = false;
            for (int i = 0; i < resp.Results.Count; i++)
            {
                if (resp.Results[i].IsSensitive) { hasNsfw = true; break; }
            }
            string qEsc = Esc(resp.Query);

            StringBuilder gridSb = new StringBuilder();
            if (!string.IsNullOrEmpty(resp.Error) && resp.Results.Count == 0)
            {
                gridSb.Append("<div class=\"empty\"><h3>Не удалось загрузить картинки</h3><p>")
                      .Append(Esc(resp.Error)).Append("</p></div>");
            }
            else if (resp.Results.Count == 0)
            {
                gridSb.Append("<div class=\"empty\"><h3>По запросу «").Append(qEsc)
                      .Append("» картинки не найдены</h3></div>");
            }
            else
            {
                string timeTxt = resp.Cached ? "из кэша" : (resp.ElapsedMs / 1000.0).ToString("0.00") + " с";
                gridSb.Append("<div class=\"stats\" id=\"imgStats\">TerraLume Картинки · <span id=\"imgCount\">").Append(resp.Results.Count)
                      .Append("</span>+ шт. со всех сайтов (").Append(timeTxt).Append(") · без Google</div>");
                gridSb.Append("<div class=\"img-grid\" id=\"imgGrid\"></div>");
            }

            string initialJson = BuildImageCardsJson(resp.Results);
            string vqdEsc = Esc(resp.Vqd ?? "");
            string nextEsc = Esc(resp.NextPath ?? "");

            return "<!DOCTYPE html><html lang=\"ru\"><head><meta charset=\"utf-8\">"
                + "<meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">"
                + "<link rel=\"preconnect\" href=\"https://avatars.mds.yandex.net\" crossorigin>"
                + "<link rel=\"dns-prefetch\" href=\"https://avatars.mds.yandex.net\">"
                + "<link rel=\"preconnect\" href=\"https://pic.rtbcdn.ru\" crossorigin>"
                + "<link rel=\"dns-prefetch\" href=\"https://pic.rtbcdn.ru\">"
                + "<title>" + qEsc + " — Картинки TerraLume</title>"
                + "<style>"
                + "*{box-sizing:border-box;margin:0;padding:0}"
                + "html,body{background:" + bg + ";color:" + fg + ";font-family:\"Segoe UI\",system-ui,sans-serif;font-size:14px}"
                + ".top{position:sticky;top:0;z-index:10;background:" + bg + ";border-bottom:1px solid " + border + ";padding:12px 24px;display:flex;align-items:center;gap:18px;flex-wrap:wrap}"
                + ".brand{font-size:19px;font-weight:700;letter-spacing:-0.4px;color:" + fg + ";text-decoration:none;white-space:nowrap}"
                + ".brand span{color:" + accent + "}"
                + ".search-form{flex:1;min-width:220px;max-width:560px}"
                + ".search-input{width:100%;height:40px;border-radius:20px;border:1px solid " + inputBorder + ";background:" + inputBg + ";padding:0 18px;font-size:14.5px;color:" + fg + ";outline:none;transition:background .18s,border-color .18s}"
                + ".search-input:focus{background:" + bg + ";border-color:" + accent + "}"
                + ".tabs{display:inline-flex;align-items:center;gap:6px;margin-left:2px}"
                + ".tab{padding:7px 14px;border-radius:18px;font-size:13.5px;font-weight:500;color:" + muted + ";text-decoration:none;transition:background .15s,color .15s;white-space:nowrap}"
                + ".tab:hover{background:" + inputBg + ";color:" + fg + "}"
                + ".tab.active{background:color-mix(in srgb," + accent + " 14%,transparent);color:" + accent + "}"
                + ".safe-wrap{margin-left:auto;display:inline-flex;align-items:center;gap:8px;white-space:nowrap}"
                + ".safe-lbl{font-size:12.5px;font-weight:600;color:" + muted + "}"
                + ".safe-seg{display:inline-flex;background:" + inputBg + ";border:1px solid " + border + ";border-radius:18px;padding:3px;gap:2px}"
                + ".safe-seg button{border:none;background:transparent;color:" + muted + ";padding:5px 12px;border-radius:14px;font-size:12.5px;font-weight:500;cursor:pointer;transition:all .15s}"
                + ".safe-seg button:hover{color:" + fg + "}"
                + ".safe-seg button.active{background:" + accent + ";color:#FFFFFF}"
                + ".wrap{padding:18px 24px 60px;animation:tlPageIn .28s cubic-bezier(.22,1,.36,1)}"
                + "@keyframes tlPageIn{from{opacity:0;transform:translateY(8px)}to{opacity:1;transform:translateY(0)}}"
                + ".stats{font-size:12px;color:" + muted + ";margin-bottom:16px}"
                + ".img-grid{display:grid;grid-template-columns:repeat(auto-fill,minmax(210px,1fr));gap:14px}"
                + ".img-card{cursor:pointer;border-radius:12px;overflow:hidden;background:" + cardBg + ";border:1px solid " + border + ";transition:transform .16s ease,box-shadow .16s ease}"
                + ".img-card:hover{transform:translateY(-2px);box-shadow:0 8px 20px rgba(0,0,0,0.14)}"
                + ".img-wrap{position:relative;width:100%;aspect-ratio:4/3;overflow:hidden;background:" + inputBg + "}"
                + ".img-wrap img{width:100%;height:100%;object-fit:cover;display:block;transition:transform .24s ease,filter .28s ease}"
                + ".img-card:hover .img-wrap img{transform:scale(1.04)}"
                + "body.blur-18 .img-card.nsfw:not(.revealed) .img-wrap img{filter:blur(24px) saturate(0.85);transform:scale(1.16)}"
                + ".nsfw-badge{position:absolute;inset:0;display:none;align-items:center;justify-content:center;flex-direction:column;gap:4px;background:rgba(0,0,0,0.28);color:#FFFFFF;font-weight:700;font-size:15px;letter-spacing:0.3px;pointer-events:none;transition:opacity .2s ease}"
                + ".nsfw-sub{font-size:11px;font-weight:500;opacity:0.88}"
                + "body.blur-18 .img-card.nsfw:not(.revealed) .nsfw-badge{display:flex}"
                + ".img-cap{padding:8px 10px}"
                + ".img-title{font-size:12.5px;font-weight:500;color:" + fg + ";white-space:nowrap;overflow:hidden;text-overflow:ellipsis}"
                + ".img-dom-row{display:flex;align-items:center;gap:5px;margin-top:3px}"
                + ".img-fav{width:13px;height:13px;border-radius:2px;flex-shrink:0;object-fit:contain}"
                + ".img-dom{font-size:11px;color:" + muted + ";white-space:nowrap;overflow:hidden;text-overflow:ellipsis}"
                + ".more-wrap{text-align:center;padding:28px 0 10px}"
                + ".more-btn{padding:10px 26px;border-radius:22px;border:1px solid " + border + ";background:" + cardBg + ";color:" + fg + ";font-size:13.5px;font-weight:500;cursor:pointer;transition:background .15s}"
                + ".more-btn:hover{background:" + inputBg + "}"
                + ".more-btn:disabled{opacity:.6;cursor:default}"
                + ".empty{padding:48px 0;color:" + muted + "}"
                + ".empty h3{color:" + fg + ";font-size:18px;font-weight:500;margin-bottom:8px}"
                + ".pager{display:flex;align-items:center;gap:8px;flex-wrap:wrap;margin-top:34px;padding-top:20px;border-top:1px solid " + border + "}"
                + ".pg-num,.pg-btn{display:inline-flex;align-items:center;justify-content:center;height:36px;padding:0 13px;border-radius:18px;font-size:13.5px;font-weight:500;text-decoration:none;border:1px solid " + border + ";background:" + cardBg + ";color:" + fg + ";transition:all .15s}"
                + ".pg-num{min-width:36px;padding:0 10px}"
                + ".pg-num:hover,.pg-btn:hover{background:" + inputBg + ";border-color:" + accent + ";color:" + accent + "}"
                + ".pg-num.active{background:" + accent + ";border-color:" + accent + ";color:#FFFFFF}"
                + ".pg-btn.next{border-color:" + accent + ";color:" + accent + ";padding:0 18px}"
                + ".pg-btn.next:hover{background:" + accent + ";color:#FFFFFF}"
                + ".lb{position:fixed;inset:0;background:rgba(0,0,0,0.82);display:none;align-items:center;justify-content:center;z-index:100;padding:24px}"
                + ".lb.open{display:flex}"
                + ".lb-box{max-width:90vw;max-height:90vh;background:" + bg + ";border-radius:16px;padding:18px;display:flex;flex-direction:column;gap:12px;box-shadow:0 20px 60px rgba(0,0,0,0.5)}"
                + ".lb-img{max-width:82vw;max-height:68vh;object-fit:contain;border-radius:10px;background:#000}"
                + ".lb-bar{display:flex;align-items:center;gap:12px;flex-wrap:wrap}"
                + ".lb-title{flex:1;min-width:160px;font-size:14px;font-weight:500;color:" + fg + ";overflow:hidden;text-overflow:ellipsis;white-space:nowrap}"
                + ".lb-dim{font-size:12px;color:" + muted + "}"
                + ".lb-btn{padding:7px 14px;border-radius:18px;font-size:13px;font-weight:500;text-decoration:none;background:" + inputBg + ";color:" + fg + ";border:1px solid " + border + "}"
                + ".lb-btn.pri{background:" + accent + ";color:#fff;border-color:transparent}"
                + "</style></head><body class=\"" + (safe ? "blur-18" : "") + "\">"
                + "<header class=\"top\">"
                + "<a class=\"brand\" href=\"terralume://home\">Terra<span>Lume</span></a>"
                + "<form class=\"search-form\" onsubmit=\"event.preventDefault();var v=this.q.value.trim();if(v)location.href='terralume://search?q='+encodeURIComponent(v)+'&tab=images';\">"
                + "<input class=\"search-input\" name=\"q\" type=\"text\" value=\"" + qEsc + "\" placeholder=\"Поиск картинок…\">"
                + "</form>"
                + "<nav class=\"tabs\">"
                + "<a class=\"tab\" href=\"terralume://search?q=" + Uri.EscapeDataString(resp.Query) + "&tab=web\">Сайты</a>"
                + "<a class=\"tab active\" href=\"terralume://search?q=" + Uri.EscapeDataString(resp.Query) + "&tab=images\">Картинки</a>"
                + "</nav>"
                + "<div class=\"safe-wrap\" id=\"safeWrap\" style=\"display:" + (hasNsfw ? "inline-flex" : "none") + "\">"
                + "<span class=\"safe-lbl\">18+:</span>"
                + "<div class=\"safe-seg\">"
                + "<button type=\"button\" id=\"btnShow\" class=\"" + (!safe ? "active" : "") + "\" onclick=\"setSafe(false)\">Показать</button>"
                + "<button type=\"button\" id=\"btnHide\" class=\"" + (safe ? "active" : "") + "\" onclick=\"setSafe(true)\">Скрыть</button>"
                + "</div></div></header>"
                + "<main class=\"wrap\">" + gridSb.ToString()
                + "<div class=\"more-wrap\" id=\"moreWrap\" style=\"display:none\"><button type=\"button\" class=\"more-btn\" id=\"moreBtn\" onclick=\"loadMore()\">Загрузить ещё</button></div>"
                + "</main>"
                + "<div class=\"lb\" id=\"lb\" onclick=\"if(event.target===this)closeLb()\">"
                + "<div class=\"lb-box\">"
                + "<img id=\"lbImg\" class=\"lb-img\" src=\"\" alt=\"\">"
                + "<div class=\"lb-bar\">"
                + "<div id=\"lbTitle\" class=\"lb-title\"></div>"
                + "<span id=\"lbDim\" class=\"lb-dim\"></span>"
                + "<button type=\"button\" class=\"lb-btn\" id=\"lbSaveJpg\" style=\"cursor:pointer\" onclick=\"saveLbJpg()\">Сохранить JPG</button>"
                + "<a id=\"lbOrig\" class=\"lb-btn\" target=\"_blank\" href=\"#\">Оригинал</a>"
                + "<a id=\"lbPage\" class=\"lb-btn pri\" href=\"#\">Открыть сайт</a>"
                + "<button class=\"lb-btn\" style=\"cursor:pointer\" onclick=\"closeLb()\">Закрыть</button>"
                + "</div></div></div>"
                + "<script>"
                + "var TL_Q=" + new JavaScriptSerializer().Serialize(resp.Query) + ";"
                + "var TL_VQD=" + new JavaScriptSerializer().Serialize(resp.Vqd ?? "") + ";"
                + "var TL_NEXT=" + new JavaScriptSerializer().Serialize(resp.NextPath ?? "") + ";"
                + "var TL_LOADING=false;var TL_COUNT=0;"
                + "function escA(s){return String(s||'').replace(/[&<>\"']/g,function(c){return({'&':'&amp;','<':'&lt;','>':'&gt;','\"':'&quot;',\"'\":'&#39;'}[c]);});}"
                + "function saveLbJpg(){var im=document.getElementById('lbImg'),t=document.getElementById('lbTitle'),b=document.getElementById('lbSaveJpg');if(!im||!im.src||!window.chrome||!window.chrome.webview)return;if(b)b.textContent='Сохранение…';window.chrome.webview.postMessage(JSON.stringify({action:'save_jpg',url:im.src,title:t?t.textContent:''}));}"
                + "window.tlJpgSaved=function(ok){var b=document.getElementById('lbSaveJpg');if(b){b.textContent=ok?'Сохранено JPG ✓':'Ошибка';setTimeout(function(){b.textContent='Сохранить JPG';},2000);}};"
                + "window.tlAppendImages=function(items,nextPath){"
                + "  TL_LOADING=false;"
                + "  TL_NEXT=nextPath||'';"
                + "  var grid=document.getElementById('imgGrid');"
                + "  if(grid&&items&&items.length){"
                + "    var frag=document.createDocumentFragment();"
                + "    for(var i=0;i<items.length;i++){"
                + "      (function(r){"
                + "        var card=document.createElement('div');"
                + "        card.className='img-card'+(r.nsfw?' nsfw':'');"
                + "        card.dataset.img=r.img||'';"
                + "        card.dataset.page=r.page||r.img||'';"
                + "        card.dataset.title=r.title||'';"
                + "        card.dataset.dim=r.dim||'';"
                + "        card.addEventListener('click',function(){"
                + "          if(document.body.classList.contains('blur-18')&&card.classList.contains('nsfw')&&!card.classList.contains('revealed')){"
                + "            card.classList.add('revealed');"
                + "            var ci=card.querySelector('.img-wrap img');if(ci&&ci.dataset.orig&&ci.src!==ci.dataset.orig){ci.src=ci.dataset.orig;}"
                + "            return;"
                + "          }"
                + "          openLb(card);"
                + "        });"
                + "        var wrap=document.createElement('div');wrap.className='img-wrap';"
                + "        var im=document.createElement('img');var eager=TL_COUNT<12;im.loading=eager?'eager':'lazy';if(eager)im.fetchPriority='high';im.decoding='async';im.referrerPolicy='no-referrer';im.alt=r.title||'';"
                + "        var primary=r.thumb||r.img;"
                + "        var fallback=r.img||'';"
                + "        im.src=primary||'';"
                + "        im.dataset.thumb=r.thumb||'';"
                + "        im.dataset.orig=r.img||'';"
                + "        var triedFb=false;"
                + "        im.onerror=function(){if(!triedFb&&fallback&&im.src!==fallback){triedFb=true;im.src=fallback;}else{card.style.display='none';}};"
                + "        wrap.appendChild(im);"
                + "        if(r.nsfw){var bg=document.createElement('div');bg.className='nsfw-badge';bg.innerHTML='18+<span class=\"nsfw-sub\">Нажмите, чтобы открыть</span>';wrap.appendChild(bg);}"
                + "        var cap=document.createElement('div');cap.className='img-cap';"
                + "        var dom=r.dom||'';"
                + "        var tEl=document.createElement('div');tEl.className='img-title';tEl.textContent=r.title||dom;"
                + "        var dRow=document.createElement('div');dRow.className='img-dom-row';"
                + "        if(dom){var fv=document.createElement('img');fv.className='img-fav';fv.loading='lazy';fv.src='https://favicon.yandex.net/favicon/v2/https://'+encodeURIComponent(dom)+'?size=16';fv.onerror=function(){fv.style.display='none';};dRow.appendChild(fv);}"
                + "        var dEl=document.createElement('div');dEl.className='img-dom';dEl.textContent=dom;dRow.appendChild(dEl);"
                + "        cap.appendChild(tEl);cap.appendChild(dRow);"
                + "        card.appendChild(wrap);card.appendChild(cap);"
                + "        frag.appendChild(card);TL_COUNT++;"
                + "      })(items[i]);"
                + "    }"
                + "    grid.appendChild(frag);"
                + "    var cnt=document.getElementById('imgCount');if(cnt)cnt.textContent=TL_COUNT;"
                + "    var sw=document.getElementById('safeWrap');if(sw&&grid.querySelector('.img-card.nsfw'))sw.style.display='inline-flex';"
                + "  }"
                + "  var mw=document.getElementById('moreWrap');var mb=document.getElementById('moreBtn');"
                + "  if(mw){mw.style.display=TL_NEXT?'block':'none';}"
                + "  if(mb){mb.disabled=false;mb.textContent='Загрузить ещё';}"
                + "};"
                + "function loadMore(){"
                + "  if(TL_LOADING||!TL_NEXT||!window.chrome||!window.chrome.webview)return;"
                + "  TL_LOADING=true;"
                + "  var mb=document.getElementById('moreBtn');if(mb){mb.disabled=true;mb.textContent='Загрузка…';}"
                + "  window.chrome.webview.postMessage(JSON.stringify({action:'more_images',query:TL_Q,vqd:TL_VQD,next:TL_NEXT}));"
                + "}"
                + "function setSafe(val){"
                + "  document.body.classList.toggle('blur-18',!!val);"
                + "  var allCards=document.querySelectorAll('.img-card');"
                + "  for(var i=0;i<allCards.length;i++){"
                + "    var c=allCards[i];"
                + "    if(val){c.classList.remove('revealed');}"
                + "  }"
                + "  document.getElementById('btnHide').classList.toggle('active',!!val);"
                + "  document.getElementById('btnShow').classList.toggle('active',!val);"
                + "  if(window.chrome&&window.chrome.webview){window.chrome.webview.postMessage(JSON.stringify({action:'set_safe',value:val}));}"
                + "}"
                + "function openLb(el){document.getElementById('lbImg').src=el.dataset.img;document.getElementById('lbTitle').textContent=el.dataset.title||'';document.getElementById('lbDim').textContent=el.dataset.dim||'';document.getElementById('lbOrig').href=el.dataset.img;document.getElementById('lbPage').href=el.dataset.page;document.getElementById('lb').classList.add('open');}"
                + "function closeLb(){document.getElementById('lb').classList.remove('open');document.getElementById('lbImg').src='';}"
                + "document.addEventListener('keydown',function(e){if(e.key==='Escape')closeLb();});"
                + "window.tlAppendImages(" + initialJson + ",TL_NEXT);"
                + "if(window.IntersectionObserver){var io=new IntersectionObserver(function(es){if(es[0].isIntersecting)loadMore();},{rootMargin:'600px'});var mw=document.getElementById('moreWrap');if(mw)io.observe(mw);}"
                + "</script>" + GetCatEggHtml(resp != null ? resp.Query : "") + "</body></html>";
        }
    }
}
