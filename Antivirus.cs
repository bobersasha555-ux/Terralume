using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace TerraLume
{
    internal sealed class AvScanRecord
    {
        public string Time = "";
        public string Kind = "file";     // "file" | "site" | "req"
        public string Target = "";
        public string Verdict = "clean"; // "clean" | "warning" | "threat" | "blocked" | "scanning"
        public string Detail = "";
        public string Engine = "";
        public string Sha256 = "";
    }

    internal static class BrowserAntivirus
    {
        private static readonly object LockObj = new object();
        private static readonly List<AvScanRecord> _history = new List<AvScanRecord>();
        private static readonly HashSet<string> _allowOnceHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public static int ThreatsBlocked;
        public static int FilesScanned;
        public static bool AlertActive;
        public static bool Scanning;
        public static bool SoundEnabled = true;
        public static AvScanRecord LastScan;
        public static event Action StateChanged;
        public static event Action<string, string> AlertRaised; // (target, reason)
        private static DateTime _lastBeepUtc = DateTime.MinValue;
        private static byte[] _alertWavBytes;

        // Автосканер ссылок и файлов на открытой странице: подсвечивает опасные ссылки и шлёт сигнал в TerraLume
        public const string PageScanScript =
            "(function(){try{" +
            "if(window.__tlAvScanOn)return;window.__tlAvScanOn=true;" +
            "var badExts=/\\.(scr|pif|hta|vbs|vbe|jse|wsf)(\\?|#|$)/i;" +
            "var exeExts=/\\.(exe|msi|bat|cmd|ps1|jar)(\\?|#|$)/i;" +
            "var dblExts=/\\.(pdf|jpe?g|png|gif|webp|bmp|txt|docx?|xlsx?|pptx?|mp3|mp4|avi|mkv|zip|rar)\\.(exe|scr|bat|cmd|ps1|vbs|vbe|jse|wsf|hta|msi|pif|jar)(\\?|#|$)/i;" +
            "var riskyKw=/(crack|keygen|stealer|trojan|malware|ransom|free[-_]?nitro|discord[-_]?gift|steam[-_]?gift|cheat[-_]?loader|hack[-_]?tool)/i;" +
            "var badHost=/(^|\\.)(grabify\\.link|iplogger\\.(org|com|ru)|2no\\.co|yip\\.su|blasze\\.(com|tk)|coinhive\\.com|coin-hive\\.com|cryptoloot\\.pro|webmine\\.pro|steamcommunlty\\.com|dlscord\\.(com|org)|discorcl\\.com|paypa1\\.com|g00gle\\.(com|ru)|gosuslug1\\.ru|gosuslugl\\.ru)$/i;" +
            "var ipHost=/^\\d{1,3}(\\.\\d{1,3}){3}$/;" +
            "var flagged={};" +
            "var scan=function(){" +
            "var found=[];" +
            "var as=document.querySelectorAll('a[href]');" +
            "for(var i=0;i<as.length;i++){" +
            "var a=as[i],u='';try{u=a.href||'';}catch(e){continue;}" +
            "if(!u||u.indexOf('http')!==0||flagged[u])continue;" +
            "var lu=u.toLowerCase(),host='',path='';try{var pu=new URL(u);host=pu.hostname.toLowerCase();path=pu.pathname.toLowerCase();}catch(e){continue;}" +
            "var reason='';" +
            "if(badHost.test(host))reason='Опасный домен / ловушка';" +
            "else if(dblExts.test(path)||dblExts.test(lu))reason='Двойное расширение файла';" +
            "else if(badExts.test(path))reason='Опасный скрипт или исполняемый файл';" +
            "else if(exeExts.test(path)){if(ipHost.test(host))reason='Загрузка программы с IP-адреса';else if(lu.indexOf('http://')===0)reason='Незащищённая загрузка программы (HTTP)';else if(riskyKw.test(lu))reason='Подозрительное имя файла';}" +
            "if(reason){flagged[u]=1;a.style.setProperty('outline','2px dashed #ef4444','important');a.style.setProperty('outline-offset','2px','important');a.setAttribute('title','⚠ TerraLume Антивирус: '+reason);found.push({u:path.split('/').pop()||host,r:reason});}" +
            "}" +
            "var ss=document.querySelectorAll('script[src]');" +
            "for(var j=0;j<ss.length;j++){var su=(ss[j].src||'').toLowerCase();if(flagged[su])continue;if(su.indexOf('coinhive')>=0||su.indexOf('cryptonight')>=0||su.indexOf('webminer')>=0||su.indexOf('monero-miner')>=0){flagged[su]=1;found.push({u:'майнер-скрипт',r:'Скрытый браузерный майнер'});}}" +
            "if(found.length>0&&window.chrome&&window.chrome.webview){try{window.chrome.webview.postMessage(JSON.stringify({action:'tl_av_page_alert',count:found.length,target:found[0].u,reason:found[0].r}));}catch(e){}}" +
            "};" +
            "scan();" +
            "var pt=false;try{new MutationObserver(function(){if(pt)return;pt=true;setTimeout(function(){pt=false;scan();},700);}).observe(document.documentElement||document.body,{childList:true,subtree:true});}catch(e){}" +
            "}catch(e){}})();";

        public static void PlayAlertBeep()
        {
            if (!SoundEnabled) return;
            DateTime now = DateTime.UtcNow;
            if ((now - _lastBeepUtc).TotalSeconds < 5.0) return;
            _lastBeepUtc = now;

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    if (_alertWavBytes == null)
                        _alertWavBytes = BuildAlertWav();
                    using (MemoryStream ms = new MemoryStream(_alertWavBytes))
                    using (System.Media.SoundPlayer sp = new System.Media.SoundPlayer(ms))
                    {
                        sp.PlaySync();
                    }
                }
                catch { }
            });
        }

        private static byte[] BuildAlertWav()
        {
            const int sr = 44100;
            const double dur = 0.56;
            int n = (int)(sr * dur);
            byte[] wav = new byte[44 + n * 2];
            using (MemoryStream ms = new MemoryStream(wav))
            using (BinaryWriter bw = new BinaryWriter(ms))
            {
                bw.Write(Encoding.ASCII.GetBytes("RIFF"));
                bw.Write(36 + n * 2);
                bw.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
                bw.Write(16);
                bw.Write((short)1);     // PCM
                bw.Write((short)1);     // mono
                bw.Write(sr);
                bw.Write(sr * 2);
                bw.Write((short)2);
                bw.Write((short)16);
                bw.Write(Encoding.ASCII.GetBytes("data"));
                bw.Write(n * 2);

                double twoPi = Math.PI * 2.0;
                for (int i = 0; i < n; i++)
                {
                    double t = (double)i / sr;
                    double s = 0.0;
                    // 3 коротких тревожных импульса (чёткий, но не резкий «пик-пик-пик»!)
                    if (t < 0.14)
                    {
                        double env = Math.Sin(t / 0.14 * Math.PI);
                        s = (Math.Sin(twoPi * 880.0 * t) + 0.25 * Math.Sin(twoPi * 1760.0 * t)) * env * 0.42;
                    }
                    else if (t >= 0.20 && t < 0.34)
                    {
                        double lt = t - 0.20;
                        double env = Math.Sin(lt / 0.14 * Math.PI);
                        s = (Math.Sin(twoPi * 740.0 * lt) + 0.25 * Math.Sin(twoPi * 1480.0 * lt)) * env * 0.42;
                    }
                    else if (t >= 0.40 && t < 0.56)
                    {
                        double lt = t - 0.40;
                        double env = Math.Sin(lt / 0.16 * Math.PI);
                        s = (Math.Sin(twoPi * 1046.5 * lt) + 0.25 * Math.Sin(twoPi * 2093.0 * lt)) * env * 0.46;
                    }
                    short smp = (short)Math.Max(-32767, Math.Min(32767, (int)(s * 32767.0)));
                    bw.Write(smp);
                }
            }
            return wav;
        }

        private static void RaiseAlert(string target, string reason)
        {
            AlertActive = true;
            PlayAlertBeep();
            Action<string, string> h = AlertRaised;
            if (h != null)
            {
                try { h(target, reason); } catch { }
            }
        }

        public static bool CheckDownloadStart(string url, string filePath, out string reason)
        {
            reason = "";
            string name = "";
            try { name = Path.GetFileName(filePath ?? "") ?? ""; } catch { name = ""; }
            string lowName = name.ToLowerInvariant();
            string lowUrl = (url ?? "").ToLowerInvariant();

            string ext = "";
            string innerExt = "";
            try
            {
                ext = (Path.GetExtension(name) ?? "").ToLowerInvariant();
                string noExt = Path.GetFileNameWithoutExtension(name) ?? "";
                innerExt = (Path.GetExtension(noExt) ?? "").ToLowerInvariant();
            }
            catch { }

            if (!string.IsNullOrEmpty(innerExt) && SafeDocExts.Contains(innerExt) && RiskyExeExts.Contains(ext))
            {
                reason = "Двойное расширение (" + innerExt + ext + ")";
                return true;
            }
            if (ext == ".scr" || ext == ".pif" || ext == ".hta" || ext == ".vbs" || ext == ".vbe" || ext == ".jse" || ext == ".wsf")
            {
                reason = "Опасный тип файла (" + ext + ")";
                return true;
            }
            if (!string.IsNullOrEmpty(url))
            {
                string host = GetHost(url);
                if (!string.IsNullOrEmpty(host) && !IsPrivateOrLocalHost(host))
                {
                    if (IsKnownBadDomain(host))
                    {
                        reason = "Загрузка с вредоносного сайта";
                        return true;
                    }
                    IPAddress ip;
                    if (IPAddress.TryParse(host, out ip) && RiskyExeExts.Contains(ext))
                    {
                        reason = "Программа загружается напрямую с IP";
                        return true;
                    }
                    if (lowUrl.StartsWith("http://") && RiskyExeExts.Contains(ext))
                    {
                        reason = "Незащищённая загрузка программы (HTTP)";
                        return true;
                    }
                }
            }
            if (RiskyExeExts.Contains(ext) &&
                (lowName.Contains("crack") || lowName.Contains("keygen") || lowName.Contains("stealer") ||
                 lowName.Contains("trojan") || lowName.Contains("cheat_loader") || lowName.Contains("free_nitro")))
            {
                reason = "Подозрительное имя файла";
                return true;
            }
            return false;
        }

        public static void RecordPageAlert(string target, string reason, int count)
        {
            string t = string.IsNullOrEmpty(target) ? "подозрительный файл" : target;
            string r = string.IsNullOrEmpty(reason) ? "Подозрительная ссылка на сайте" : reason;
            Interlocked.Add(ref ThreatsBlocked, Math.Max(1, count));
            AddRecord(new AvScanRecord
            {
                Time = DateTime.Now.ToString("HH:mm"),
                Kind = "site",
                Target = t,
                Verdict = "warning",
                Detail = r,
                Engine = "Сканер сайта"
            });
            RaiseAlert(t, r);
        }

        public static void RecordDownloadWarning(string fileName, string reason)
        {
            string t = string.IsNullOrEmpty(fileName) ? "загрузка" : fileName;
            AddRecord(new AvScanRecord
            {
                Time = DateTime.Now.ToString("HH:mm"),
                Kind = "file",
                Target = t,
                Verdict = "warning",
                Detail = reason,
                Engine = "Контроль загрузок"
            });
            RaiseAlert(t, reason);
        }

        private static readonly HashSet<string> MaliciousDomains = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            // Browser cryptominers
            "coinhive.com",
            "coin-hive.com",
            "authedmine.com",
            "cryptoloot.pro",
            "crypto-loot.com",
            "jsecoin.com",
            "minero.cc",
            "webmine.pro",
            "webminepool.com",
            "mineralt.io",
            "coinimp.com",
            "monerominer.rocks",
            "deepminer.com",
            "papoto.com",
            "projectpoi.com",

            // IP grabbers & known trap redirectors
            "grabify.link",
            "iplogger.org",
            "iplogger.com",
            "iplogger.ru",
            "2no.co",
            "yip.su",
            "blasze.com",
            "blasze.tk",
            "ezstat.ru",
            "bmwforum.co",
            "stopify.co",
            "lovebird.guru",
            "trulove.guru",
            "dateing.club",
            "shrekis.life",
            "gaming-at-my.best",
            "progaming.monster",
            "yourmy.monster",
            "imageshare.best",
            "screenshot.best",
            "gamingfun.me",
            "catsnthing.com",
            "catsnthings.fun",
            "curiouscat.club",
            "joinmy.site",
            "fortnitechat.site",
            "fortnight.space",
            "freegiftcards.co",

            // Known scam / fake-support / malware distribution hosts
            "freediscordnitro.org",
            "dlscord.com",
            "dlscord.org",
            "discorcl.com",
            "steamcommunlty.com",
            "steampowereds.com",
            "steancommunity.com",
            "paypa1.com",
            "g00gle.com",
            "g00gle.ru",
            "gosuslug1.ru",
            "gosuslugl.ru"
        };

        private static readonly string[] PhishKeywords = new string[]
        {
            "free-nitro", "discord-gift", "discord-nitro", "steam-gift", "steamcommunlty",
            "steancommunity", "steamc0mmunity", "dlscord", "discorcl", "paypa1", "g00gle",
            "gosuslug1", "gosuslugl", "sber-bonus", "sberbank-bonus", "tbank-prize",
            "tinkoff-prize", "tg-verify", "telegram-verify", "claim-airdrop", "verify-wallet",
            "wallet-drainer", "apple-id-locked", "microsoft-security-alert"
        };

        private static readonly string[] BrandKeywords = new string[]
        {
            "paypal", "google", "apple", "steam", "discord", "telegram", "sber",
            "tinkoff", "tbank", "gosuslugi", "yandex", "github", "binance",
            "metamask", "roblox", "microsoft"
        };

        private static readonly HashSet<string> RiskyExeExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".exe", ".scr", ".pif", ".bat", ".cmd", ".ps1", ".vbs", ".vbe", ".jse", ".wsf", ".hta", ".msi", ".jar"
        };

        private static readonly HashSet<string> SafeDocExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".pdf", ".jpg", ".jpeg", ".png", ".gif", ".webp", ".bmp", ".svg",
            ".txt", ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx",
            ".mp3", ".wav", ".mp4", ".avi", ".mkv", ".mov"
        };

        private static void RaiseChanged()
        {
            Action h = StateChanged;
            if (h != null)
            {
                try { h(); } catch { }
            }
        }

        public static void AllowHostOnce(string url)
        {
            string host = GetHost(url);
            if (string.IsNullOrEmpty(host)) return;
            lock (LockObj)
            {
                _allowOnceHosts.Add(host);
            }
        }

        public static void ClearAlert()
        {
            AlertActive = false;
            RaiseChanged();
        }

        public static List<AvScanRecord> GetHistory()
        {
            lock (LockObj)
            {
                return new List<AvScanRecord>(_history);
            }
        }

        private static void AddRecord(AvScanRecord rec)
        {
            lock (LockObj)
            {
                _history.Insert(0, rec);
                if (_history.Count > 30)
                    _history.RemoveRange(30, _history.Count - 30);
                LastScan = rec;
            }
            RaiseChanged();
        }

        private static string GetHost(string url)
        {
            if (string.IsNullOrEmpty(url)) return "";
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri)) return "";
            return (uri.Host ?? "").TrimEnd('.').ToLowerInvariant();
        }

        private static bool IsPrivateOrLocalHost(string host)
        {
            if (string.IsNullOrEmpty(host)) return true;
            if (host == "localhost" || host.EndsWith(".local")) return true;
            IPAddress ip;
            if (IPAddress.TryParse(host, out ip))
            {
                if (IPAddress.IsLoopback(ip)) return true;
                byte[] b = ip.GetAddressBytes();
                if (b.Length == 4)
                {
                    if (b[0] == 10) return true;
                    if (b[0] == 192 && b[1] == 168) return true;
                    if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return true;
                }
            }
            return false;
        }

        private static bool IsKnownBadDomain(string host)
        {
            int idx = 0;
            while (true)
            {
                string cand = idx == 0 ? host : host.Substring(idx);
                if (MaliciousDomains.Contains(cand)) return true;
                int dot = host.IndexOf('.', idx);
                if (dot < 0 || dot + 1 >= host.Length) break;
                idx = dot + 1;
            }
            return false;
        }

        public static bool CheckResource(string url, out string reason)
        {
            reason = "";
            if (string.IsNullOrEmpty(url)) return false;
            if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                return false;

            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri)) return false;
            string host = (uri.Host ?? "").TrimEnd('.').ToLowerInvariant();
            if (IsPrivateOrLocalHost(host)) return false;

            lock (LockObj)
            {
                if (_allowOnceHosts.Contains(host)) return false;
            }

            if (IsKnownBadDomain(host))
            {
                reason = "Вредоносный домен / майнер / IP-логгер";
                Interlocked.Increment(ref ThreatsBlocked);
                AddRecord(new AvScanRecord
                {
                    Time = DateTime.Now.ToString("HH:mm"),
                    Kind = "req",
                    Target = host,
                    Verdict = "blocked",
                    Detail = reason,
                    Engine = "База угроз"
                });
                RaiseAlert(host, reason);
                return true;
            }

            string path = (uri.AbsolutePath ?? "").ToLowerInvariant();
            if (path.Contains("coinhive.min.js") || path.Contains("cryptonight.js") ||
                path.Contains("/webminer") || path.Contains("/monero-miner"))
            {
                reason = "Скрипт скрытого майнинга";
                Interlocked.Increment(ref ThreatsBlocked);
                AddRecord(new AvScanRecord
                {
                    Time = DateTime.Now.ToString("HH:mm"),
                    Kind = "req",
                    Target = host,
                    Verdict = "blocked",
                    Detail = reason,
                    Engine = "Эвристика"
                });
                RaiseAlert(host, reason);
                return true;
            }

            return false;
        }

        public static bool CheckUrl(string url, out string reason)
        {
            reason = "";
            if (string.IsNullOrEmpty(url)) return false;
            if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                return false;

            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri)) return false;
            string host = (uri.Host ?? "").TrimEnd('.').ToLowerInvariant();
            if (IsPrivateOrLocalHost(host)) return false;

            lock (LockObj)
            {
                if (_allowOnceHosts.Contains(host)) return false;
            }

            if (IsKnownBadDomain(host))
            {
                reason = "Сайт найден в базе вредоносных, майнеров или IP-логгеров";
                return true;
            }

            for (int i = 0; i < PhishKeywords.Length; i++)
            {
                if (host.Contains(PhishKeywords[i]))
                {
                    reason = "Подозрение на фишинг (поддельный домен)";
                    return true;
                }
            }

            if (host.Contains("xn--"))
            {
                for (int i = 0; i < BrandKeywords.Length; i++)
                {
                    if (host.Contains(BrandKeywords[i]))
                    {
                        reason = "Подозрение на подмену домена (punycode-фишинг)";
                        return true;
                    }
                }
            }

            IPAddress ip;
            if (IPAddress.TryParse(host, out ip))
            {
                string ext = "";
                try { ext = Path.GetExtension(uri.AbsolutePath ?? ""); } catch { ext = ""; }
                if (!string.IsNullOrEmpty(ext) && RiskyExeExts.Contains(ext))
                {
                    reason = "Прямая загрузка исполняемого файла с IP-адреса";
                    return true;
                }
            }

            return false;
        }

        public static void RecordBlockedSite(string url, string reason)
        {
            string host = GetHost(url);
            if (string.IsNullOrEmpty(host)) host = url;
            Interlocked.Increment(ref ThreatsBlocked);
            AddRecord(new AvScanRecord
            {
                Time = DateTime.Now.ToString("HH:mm"),
                Kind = "site",
                Target = host,
                Verdict = "blocked",
                Detail = reason,
                Engine = "Веб-щит"
            });
            RaiseAlert(host, reason);
        }

        public static string FindDefenderCli()
        {
            try
            {
                string platRoot = @"C:\ProgramData\Microsoft\Windows Defender\Platform";
                if (Directory.Exists(platRoot))
                {
                    string[] dirs = Directory.GetDirectories(platRoot);
                    Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
                    for (int i = dirs.Length - 1; i >= 0; i--)
                    {
                        string cand = Path.Combine(dirs[i], "MpCmdRun.exe");
                        if (File.Exists(cand)) return cand;
                    }
                }
            }
            catch { }
            string[] fallbacks = new string[]
            {
                @"C:\Program Files\Windows Defender\MpCmdRun.exe",
                @"C:\Program Files (x86)\Windows Defender\MpCmdRun.exe"
            };
            for (int i = 0; i < fallbacks.Length; i++)
            {
                if (File.Exists(fallbacks[i])) return fallbacks[i];
            }
            return null;
        }

        private static string ComputeSha256(string path)
        {
            try
            {
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (SHA256 sha = SHA256.Create())
                {
                    byte[] h = sha.ComputeHash(fs);
                    StringBuilder sb = new StringBuilder(64);
                    for (int i = 0; i < h.Length; i++)
                        sb.Append(h[i].ToString("x2"));
                    return sb.ToString();
                }
            }
            catch { return ""; }
        }

        private static string CheckFileHeuristics(string path)
        {
            try
            {
                string name = Path.GetFileName(path) ?? "";
                string ext = (Path.GetExtension(name) ?? "").ToLowerInvariant();
                string withoutExt = Path.GetFileNameWithoutExtension(name) ?? "";
                string innerExt = (Path.GetExtension(withoutExt) ?? "").ToLowerInvariant();

                // Двойное расширение (например, photo.jpg.exe)
                if (!string.IsNullOrEmpty(innerExt) && SafeDocExts.Contains(innerExt) && RiskyExeExts.Contains(ext))
                    return "Двойное расширение (" + innerExt + ext + ")";

                // Замаскированный исполняемый файл под документ/картинку (заголовок MZ)
                if (SafeDocExts.Contains(ext))
                {
                    using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    {
                        if (fs.Length >= 2)
                        {
                            int b0 = fs.ReadByte();
                            int b1 = fs.ReadByte();
                            if (b0 == 0x4D && b1 == 0x5A) // 'MZ'
                                return "Исполняемый файл замаскирован под " + ext;
                        }
                    }
                }

                // Скрипты повышенного риска
                if (ext == ".scr" || ext == ".pif" || ext == ".hta" || ext == ".vbs" || ext == ".vbe" || ext == ".jse" || ext == ".wsf")
                    return "Потенциально опасный скрипт (" + ext + ")";
            }
            catch { }
            return "";
        }

        public static void ScanFileAsync(string filePath, Action<AvScanRecord> onDone)
        {
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath)) return;
            string fileName = Path.GetFileName(filePath) ?? filePath;
            Scanning = true;
            AvScanRecord pending = new AvScanRecord
            {
                Time = DateTime.Now.ToString("HH:mm"),
                Kind = "file",
                Target = fileName,
                Verdict = "scanning",
                Detail = "Проверка файла…",
                Engine = FindDefenderCli() != null ? "Defender" : "Эвристика"
            };
            LastScan = pending;
            RaiseChanged();

            ThreadPool.QueueUserWorkItem(delegate
            {
                AvScanRecord rec = new AvScanRecord
                {
                    Time = DateTime.Now.ToString("HH:mm"),
                    Kind = "file",
                    Target = fileName,
                    Verdict = "clean",
                    Detail = "Угроз не обнаружено",
                    Engine = "Эвристика"
                };

                try
                {
                    rec.Sha256 = ComputeSha256(filePath);
                    string heur = CheckFileHeuristics(filePath);

                    string mp = FindDefenderCli();
                    int defCode = -1;
                    if (!string.IsNullOrEmpty(mp))
                    {
                        try
                        {
                            ProcessStartInfo psi = new ProcessStartInfo();
                            psi.FileName = mp;
                            psi.Arguments = "-Scan -ScanType 3 -File \"" + filePath.Replace("\"", "") + "\" -DisableRemediation";
                            psi.UseShellExecute = false;
                            psi.CreateNoWindow = true;
                            psi.RedirectStandardOutput = true;
                            psi.RedirectStandardError = true;
                            using (Process pr = Process.Start(psi))
                            {
                                if (pr != null)
                                {
                                    bool ok = pr.WaitForExit(25000);
                                    if (ok) defCode = pr.ExitCode;
                                    else { try { pr.Kill(); } catch { } }
                                }
                            }
                        }
                        catch { defCode = -1; }
                    }

                    if (defCode == 2)
                    {
                        rec.Verdict = "threat";
                        rec.Engine = "Windows Defender";
                        rec.Detail = "Обнаружена угроза!";
                        Interlocked.Increment(ref ThreatsBlocked);
                        RaiseAlert(fileName, "Windows Defender обнаружил угрозу!");
                    }
                    else if (!string.IsNullOrEmpty(heur))
                    {
                        rec.Verdict = "warning";
                        rec.Engine = defCode == 0 ? "Defender + Эвристика" : "Эвристика";
                        rec.Detail = heur;
                        RaiseAlert(fileName, heur);
                    }
                    else if (defCode == 0)
                    {
                        rec.Verdict = "clean";
                        rec.Engine = "Windows Defender";
                        rec.Detail = "Чисто · угроз не найдено";
                    }
                    else
                    {
                        rec.Verdict = "clean";
                        rec.Engine = "Эвристика";
                        rec.Detail = "Подозрительного не найдено";
                    }

                    Interlocked.Increment(ref FilesScanned);
                }
                catch
                {
                    rec.Verdict = "warning";
                    rec.Detail = "Не удалось прочитать файл";
                }
                finally
                {
                    Scanning = false;
                    AddRecord(rec);
                    if (onDone != null)
                    {
                        try { onDone(rec); } catch { }
                    }
                }
            });
        }

        private static string HtmlEnc(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
        }

        public static string BuildWarningHtml(string url, string reason, bool dark, Color accent)
        {
            string bg = dark ? "#0f1117" : "#f4f6fa";
            string card = dark ? "#181b24" : "#ffffff";
            string fg = dark ? "#f1f5f9" : "#111827";
            string mut = dark ? "#94a3b8" : "#4b5563";
            string border = dark ? "#2d3342" : "#e2e8f0";
            string accHex = "#" + accent.R.ToString("X2") + accent.G.ToString("X2") + accent.B.ToString("X2");
            string urlJson = new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(url ?? "");
            string host = HtmlEnc(GetHost(url));
            if (string.IsNullOrEmpty(host)) host = HtmlEnc(url);
            string rEnc = HtmlEnc(reason);

            return "<!doctype html><html lang='ru'><head><meta charset='utf-8'><title>Угроза заблокирована — TerraLume</title>" +
                "<style>" +
                "*{box-sizing:border-box;margin:0;padding:0;font-family:'Segoe UI',system-ui,sans-serif}" +
                "body{background:" + bg + ";color:" + fg + ";min-height:100vh;display:flex;align-items:center;justify-content:center;padding:24px}" +
                ".card{background:" + card + ";border:1px solid " + border + ";border-radius:18px;max-width:520px;width:100%;padding:34px 32px;box-shadow:0 20px 60px rgba(0,0,0,.32)}" +
                ".ico{width:56px;height:56px;border-radius:16px;background:rgba(239,68,68,.15);border:1px solid rgba(239,68,68,.4);display:flex;align-items:center;justify-content:center;margin-bottom:20px}" +
                "h1{font-size:22px;font-weight:700;margin-bottom:10px}" +
                ".reason{font-size:14px;color:#f87171;font-weight:600;margin-bottom:10px}" +
                ".desc{font-size:14px;line-height:1.55;color:" + mut + ";margin-bottom:14px}" +
                ".host{font-family:Consolas,monospace;font-size:13px;background:" + (dark ? "#11131a" : "#f1f5f9") + ";border:1px solid " + border + ";border-radius:10px;padding:10px 12px;margin-bottom:22px;word-break:break-all}" +
                ".row{display:flex;gap:10px;flex-wrap:wrap}" +
                "button{border:none;border-radius:10px;padding:11px 18px;font-size:14px;font-weight:600;cursor:pointer;transition:opacity .15s}" +
                "button:hover{opacity:.88}" +
                ".btn-safe{background:" + accHex + ";color:#fff;flex:1}" +
                ".btn-risk{background:transparent;color:" + mut + ";border:1px solid " + border + "}" +
                "</style></head><body><div class='card'>" +
                "<div class='ico'><svg width='28' height='28' viewBox='0 0 24 24' fill='none' stroke='#ef4444' stroke-width='2.1' stroke-linecap='round' stroke-linejoin='round'><path d='M12 2l7 3v6c0 5-3.5 9-7 11-3.5-2-7-6-7-11V5l7-3z'/><line x1='12' y1='8' x2='12' y2='13'/><circle cx='12' cy='16.5' r='0.6' fill='#ef4444'/></svg></div>" +
                "<h1>Переход заблокирован</h1>" +
                "<div class='reason'>" + rEnc + "</div>" +
                "<p class='desc'>Антивирус TerraLume остановил загрузку этой страницы, чтобы защитить ваши данные и компьютер.</p>" +
                "<div class='host'>" + host + "</div>" +
                "<div class='row'>" +
                "<button class='btn-safe' onclick='goBack()'>Назад в безопасность</button>" +
                "<button class='btn-risk' onclick='goRisk()'>Открыть всё равно</button>" +
                "</div></div>" +
                "<script>" +
                "function goBack(){try{window.chrome.webview.postMessage(JSON.stringify({action:'tl_av_back'}));}catch(e){history.back();}}" +
                "function goRisk(){try{window.chrome.webview.postMessage(JSON.stringify({action:'tl_av_proceed',url:" + urlJson + "}));}catch(e){}}" +
                "</script></body></html>";
        }
    }

    internal sealed class AntivirusAlertToast : Form
    {
        public event Action Clicked;

        [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        private string _target = "";
        private string _reason = "";
        private bool _dark = true;
        private readonly System.Windows.Forms.Timer _hideTimer;

        public AntivirusAlertToast()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            DoubleBuffered = true;
            Cursor = Cursors.Hand;
            Size = new Size(320, 66);
            _hideTimer = new System.Windows.Forms.Timer { Interval = 6500 };
            _hideTimer.Tick += delegate { _hideTimer.Stop(); if (Visible) Hide(); };
            Click += delegate
            {
                _hideTimer.Stop();
                Hide();
                Action h = Clicked;
                if (h != null) h();
            };
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x08000000 | 0x00000080; // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW
                return cp;
            }
        }

        public void ShowAlert(Control anchor, string target, string reason, bool dark)
        {
            _target = target ?? "Подозрительный файл";
            _reason = reason ?? "Обнаружена угроза";
            _dark = dark;
            if (anchor != null && anchor.IsHandleCreated)
            {
                Point pt = anchor.PointToScreen(new Point(anchor.Width / 2, anchor.Height));
                Rectangle wa = Screen.FromControl(anchor).WorkingArea;
                int barBottom = anchor.Parent != null
                    ? anchor.Parent.PointToScreen(new Point(0, anchor.Parent.Height)).Y
                    : pt.Y;
                int x = pt.X - Width / 2;
                int y = barBottom + 8;
                if (x < wa.Left + 8) x = wa.Left + 8;
                if (x + Width > wa.Right - 8) x = wa.Right - Width - 8;
                Location = new Point(x, y);
            }
            if (!Visible) Show();
            try
            {
                int pref = 2;
                DwmSetWindowAttribute(Handle, 33, ref pref, sizeof(int));
                SetWindowPos(Handle, new IntPtr(-1), Left, Top, Width, Height, 0x0010 | 0x0040);
            }
            catch { }
            Invalidate();
            _hideTimer.Stop();
            _hideTimer.Start();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            Color bg = _dark ? Color.FromArgb(40, 18, 22) : Color.FromArgb(254, 242, 242);
            Color fg = _dark ? Color.FromArgb(254, 242, 242) : Color.FromArgb(127, 29, 29);
            Color sub = _dark ? Color.FromArgb(252, 165, 165) : Color.FromArgb(185, 28, 28);
            g.Clear(bg);
            using (Pen p = new Pen(Color.FromArgb(239, 68, 68), 2f))
                g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
            // Красный кружок с восклицательным знаком
            using (SolidBrush rb = new SolidBrush(Color.FromArgb(239, 68, 68)))
                g.FillEllipse(rb, 14, 15, 36, 36);
            using (Font ef = new Font("Segoe UI", 15f, FontStyle.Bold))
            using (SolidBrush wb = new SolidBrush(Color.White))
            using (StringFormat csf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString("!", ef, wb, new Rectangle(14, 15, 36, 36), csf);

            string t = _target.Length > 30 ? _target.Substring(0, 28) + "…" : _target;
            string r = _reason.Length > 36 ? _reason.Substring(0, 34) + "…" : _reason;
            using (Font tf = new Font("Segoe UI", 9.0f, FontStyle.Bold))
            using (Font rf = new Font("Segoe UI", 8.0f, FontStyle.Regular))
            using (SolidBrush fb = new SolidBrush(fg))
            using (SolidBrush sb = new SolidBrush(sub))
            {
                g.DrawString("Подозрительный файл: " + t, tf, fb, 60, 13);
                g.DrawString(r, rf, sb, 60, 35);
            }
        }
    }

    internal sealed class AntivirusPopover : Form
    {
        public event Action ToggleRequested;
        public event Action SoundToggleRequested;
        public event Action<string> OpenUrlRequested;

        [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
        private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        private const int DWMWCP_ROUND = 2;

        private const int PopW = 304;
        private const int PopH = 308;

        private bool _enabled = true;
        private bool _dark = true;
        private Color _accent = Color.FromArgb(6, 182, 212);
        private DateTime _lastHideUtc = DateTime.MinValue;
        private int _hoverIdx = -1; // 0=toggle, 1=scan, 2=vt, 3=sound

        private Rectangle _toggleRect = new Rectangle(16, PopH - 54, 126, 38);
        private Rectangle _scanRect = new Rectangle(150, PopH - 54, 138, 38);
        private Rectangle _vtRect = Rectangle.Empty;
        private Rectangle _soundRect = new Rectangle(112, 15, 76, 22);

        public AntivirusPopover()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            DoubleBuffered = true;
            KeyPreview = true;
            Size = new Size(PopW, PopH);
            Deactivate += delegate
            {
                if (Visible)
                {
                    _lastHideUtc = DateTime.UtcNow;
                    Hide();
                }
            };
            KeyDown += delegate (object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Escape && Visible)
                {
                    _lastHideUtc = DateTime.UtcNow;
                    Hide();
                }
            };
            BrowserAntivirus.StateChanged += delegate
            {
                try
                {
                    if (IsHandleCreated && !IsDisposed && Visible)
                        BeginInvoke((Action)(delegate { if (!IsDisposed) Invalidate(); }));
                }
                catch { }
            };
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x00000080; // WS_EX_TOOLWINDOW
                return cp;
            }
        }

        private void ApplyRounded()
        {
            try
            {
                int pref = DWMWCP_ROUND;
                DwmSetWindowAttribute(Handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int));
            }
            catch { }
        }

        public void HideQuiet()
        {
            if (Visible)
            {
                _lastHideUtc = DateTime.UtcNow;
                PopoverAnimator.HideSmooth(this);
            }
        }

        public void ToggleFromAnchor(Control anchor, Form owner, bool enabled, bool dark, Color accent)
        {
            if (Visible)
            {
                HideQuiet();
                return;
            }
            if ((DateTime.UtcNow - _lastHideUtc).TotalMilliseconds < 220)
                return;

            UpdateState(enabled, dark, accent);
            BrowserAntivirus.ClearAlert();
            if (owner != null && Owner != owner) Owner = owner;

            Point pt = anchor.PointToScreen(new Point(anchor.Width / 2, anchor.Height));
            Rectangle wa = Screen.FromControl(anchor).WorkingArea;
            int barBottom = anchor.Parent != null
                ? anchor.Parent.PointToScreen(new Point(0, anchor.Parent.Height)).Y
                : pt.Y;
            int x = pt.X - PopW / 2;
            int y = barBottom + 6;
            if (x < wa.Left + 8) x = wa.Left + 8;
            if (x + PopW > wa.Right - 8) x = wa.Right - PopW - 8;
            if (y + PopH > wa.Bottom - 8) y = wa.Bottom - PopH - 8;
            if (!IsHandleCreated) CreateHandle();
            ApplyRounded();
            PopoverAnimator.ShowSmooth(this, x, y);
            Invalidate();
        }

        public void UpdateState(bool enabled, bool dark, Color accent)
        {
            _enabled = enabled;
            _dark = dark;
            _accent = accent;
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int hi = -1;
            if (_toggleRect.Contains(e.Location)) hi = 0;
            else if (_scanRect.Contains(e.Location)) hi = 1;
            else if (!_vtRect.IsEmpty && _vtRect.Contains(e.Location)) hi = 2;
            else if (_soundRect.Contains(e.Location)) hi = 3;
            if (hi != _hoverIdx)
            {
                _hoverIdx = hi;
                Cursor = hi >= 0 ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_hoverIdx != -1) { _hoverIdx = -1; Cursor = Cursors.Default; Invalidate(); }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            if (_toggleRect.Contains(e.Location))
            {
                Action h = ToggleRequested;
                if (h != null) h();
            }
            else if (_soundRect.Contains(e.Location))
            {
                Action h = SoundToggleRequested;
                if (h != null) h();
                Invalidate();
            }
            else if (_scanRect.Contains(e.Location))
            {
                if (BrowserAntivirus.Scanning) return;
                OpenFileDialog ofd = new OpenFileDialog();
                ofd.Title = "Выберите файл для проверки антивирусом";
                ofd.Filter = "Все файлы (*.*)|*.*";
                if (ofd.ShowDialog(Owner ?? this) == DialogResult.OK && !string.IsNullOrEmpty(ofd.FileName))
                {
                    BrowserAntivirus.ScanFileAsync(ofd.FileName, null);
                }
                if (Visible) { Activate(); Invalidate(); }
            }
            else if (!_vtRect.IsEmpty && _vtRect.Contains(e.Location))
            {
                AvScanRecord ls = BrowserAntivirus.LastScan;
                if (ls != null && !string.IsNullOrEmpty(ls.Sha256))
                {
                    string url = "https://www.virustotal.com/gui/file/" + ls.Sha256;
                    HideQuiet();
                    Action<string> h = OpenUrlRequested;
                    if (h != null) h(url);
                }
            }
        }

        private static GraphicsPath RoundPath(Rectangle r, int rad)
        {
            GraphicsPath gp = new GraphicsPath();
            int d = rad * 2;
            gp.AddArc(r.Left, r.Top, d, d, 180, 90);
            gp.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            gp.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            gp.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
            gp.CloseFigure();
            return gp;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            Color bg = _dark ? Color.FromArgb(30, 32, 36) : Color.White;
            Color card = _dark ? Color.FromArgb(42, 44, 50) : Color.FromArgb(243, 244, 246);
            Color fg = _dark ? Color.FromArgb(240, 243, 247) : Color.FromArgb(20, 24, 30);
            Color mut = _dark ? Color.FromArgb(156, 163, 175) : Color.FromArgb(107, 114, 128);
            Color border = _dark ? Color.FromArgb(62, 66, 74) : Color.FromArgb(222, 226, 232);
            Color cyan = Color.FromArgb(14, 165, 233);
            Color green = Color.FromArgb(16, 185, 129);
            Color red = Color.FromArgb(239, 68, 68);
            Color amber = Color.FromArgb(245, 158, 11);

            g.Clear(bg);
            using (Pen bp = new Pen(border, 1f))
                g.DrawRectangle(bp, 0, 0, PopW - 1, PopH - 1);

            // Header
            using (Font tf = new Font("Segoe UI", 11.5f, FontStyle.Bold))
            using (SolidBrush fb = new SolidBrush(fg))
                g.DrawString("Антивирус", tf, fb, 16, 14);

            // Компактная кнопка звука тревоги
            bool snd = BrowserAntivirus.SoundEnabled;
            Color sndCol = snd ? green : mut;
            using (GraphicsPath sgp = RoundPath(_soundRect, 11))
            using (SolidBrush spb = new SolidBrush(Color.FromArgb(_hoverIdx == 3 ? 62 : 34, sndCol.R, sndCol.G, sndCol.B)))
                g.FillPath(spb, sgp);
            using (Font sf0 = new Font("Segoe UI", 7.8f, FontStyle.Bold))
            using (SolidBrush sb0 = new SolidBrush(sndCol))
            using (StringFormat csf0 = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString(snd ? "Звук вкл" : "Без звука", sf0, sb0, _soundRect, csf0);

            string stTxt = _enabled ? "Защита вкл" : "Выключен";
            Color stCol = _enabled ? cyan : mut;
            using (Font sf = new Font("Segoe UI", 8.2f, FontStyle.Bold))
            {
                float sw = g.MeasureString(stTxt, sf).Width + 14;
                Rectangle pill = new Rectangle(PopW - 16 - (int)sw, 15, (int)sw, 22);
                using (GraphicsPath gp = RoundPath(pill, 11))
                using (SolidBrush pb = new SolidBrush(Color.FromArgb(_dark ? 40 : 26, stCol.R, stCol.G, stCol.B)))
                    g.FillPath(pb, gp);
                using (SolidBrush sb = new SolidBrush(stCol))
                using (StringFormat csf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    g.DrawString(stTxt, sf, sb, pill, csf);
            }

            // 2 Stat Cards
            int cw = (PopW - 32 - 10) / 2;
            Rectangle c1 = new Rectangle(16, 48, cw, 58);
            Rectangle c2 = new Rectangle(16 + cw + 10, 48, cw, 58);
            using (GraphicsPath p1 = RoundPath(c1, 10))
            using (GraphicsPath p2 = RoundPath(c2, 10))
            using (SolidBrush cb = new SolidBrush(card))
            {
                g.FillPath(cb, p1);
                g.FillPath(cb, p2);
            }
            Color thrCol = BrowserAntivirus.ThreatsBlocked > 0 ? red : fg;
            using (Font nf = new Font("Segoe UI", 16f, FontStyle.Bold))
            using (Font lf = new Font("Segoe UI", 7.8f, FontStyle.Regular))
            using (SolidBrush mb = new SolidBrush(mut))
            using (StringFormat csf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            {
                using (SolidBrush tb = new SolidBrush(thrCol))
                    g.DrawString(BrowserAntivirus.ThreatsBlocked.ToString(), nf, tb, new Rectangle(c1.Left, c1.Top + 6, c1.Width, 28), csf);
                g.DrawString("угроз остановлено", lf, mb, new Rectangle(c1.Left, c1.Top + 34, c1.Width, 18), csf);

                using (SolidBrush fb = new SolidBrush(fg))
                    g.DrawString(BrowserAntivirus.FilesScanned.ToString(), nf, fb, new Rectangle(c2.Left, c2.Top + 6, c2.Width, 28), csf);
                g.DrawString("файлов проверено", lf, mb, new Rectangle(c2.Left, c2.Top + 34, c2.Width, 18), csf);
            }

            // Last Scan / Engine card
            _vtRect = Rectangle.Empty;
            Rectangle lastBox = new Rectangle(16, 118, PopW - 32, 64);
            using (GraphicsPath lp = RoundPath(lastBox, 10))
            using (SolidBrush cb = new SolidBrush(card))
                g.FillPath(cb, lp);

            bool hasDef = BrowserAntivirus.FindDefenderCli() != null;
            AvScanRecord ls = BrowserAntivirus.LastScan;
            if (ls == null)
            {
                using (Font f1 = new Font("Segoe UI", 8.8f, FontStyle.Bold))
                using (Font f2 = new Font("Segoe UI", 7.8f, FontStyle.Regular))
                using (SolidBrush fb = new SolidBrush(fg))
                using (SolidBrush mb = new SolidBrush(mut))
                {
                    g.DrawString(hasDef ? "Веб-щит + Windows Defender" : "Веб-щит + Эвристика", f1, fb, 28, 129);
                    g.DrawString("Загрузки и сайты проверяются автоматически", f2, mb, 28, 151);
                }
            }
            else
            {
                Color vCol = ls.Verdict == "clean" ? green
                    : (ls.Verdict == "threat" || ls.Verdict == "blocked") ? red
                    : (ls.Verdict == "warning" ? amber : cyan);
                string fn = ls.Target ?? "";
                if (fn.Length > 26) fn = fn.Substring(0, 24) + "…";
                using (SolidBrush dot = new SolidBrush(vCol))
                    g.FillEllipse(dot, 28, 134, 8, 8);
                using (Font f1 = new Font("Segoe UI", 8.8f, FontStyle.Bold))
                using (Font f2 = new Font("Segoe UI", 7.8f, FontStyle.Regular))
                using (SolidBrush fb = new SolidBrush(fg))
                using (SolidBrush vb = new SolidBrush(vCol))
                using (SolidBrush mb = new SolidBrush(mut))
                {
                    g.DrawString(fn, f1, fb, 42, 128);
                    string line2 = ls.Detail + (string.IsNullOrEmpty(ls.Engine) ? "" : " · " + ls.Engine);
                    if (line2.Length > 34 && !string.IsNullOrEmpty(ls.Sha256)) line2 = ls.Detail;
                    g.DrawString(line2, f2, vb, 28, 152);
                }
                if (!string.IsNullOrEmpty(ls.Sha256))
                {
                    _vtRect = new Rectangle(lastBox.Right - 72, 128, 62, 22);
                    using (GraphicsPath vp = RoundPath(_vtRect, 6))
                    using (SolidBrush vb = new SolidBrush(Color.FromArgb(_hoverIdx == 2 ? 75 : 42, cyan.R, cyan.G, cyan.B)))
                        g.FillPath(vb, vp);
                    using (Font vf = new Font("Segoe UI", 7.2f, FontStyle.Bold))
                    using (SolidBrush tb = new SolidBrush(cyan))
                    using (StringFormat csf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                        g.DrawString("VirusTotal", vf, tb, _vtRect, csf);
                }
            }

            // Recent log (up to 3 items)
            List<AvScanRecord> hist = BrowserAntivirus.GetHistory();
            int ry = 194;
            using (Font rf = new Font("Segoe UI", 8.0f, FontStyle.Regular))
            using (Font tf = new Font("Segoe UI", 7.5f, FontStyle.Regular))
            {
                if (hist.Count == 0)
                {
                    using (SolidBrush mb = new SolidBrush(mut))
                    using (StringFormat csf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                        g.DrawString("Журнал чист · угроз не обнаружено", rf, mb, new Rectangle(16, 198, PopW - 32, 42), csf);
                }
                else
                {
                    int show = Math.Min(3, hist.Count);
                    for (int i = 0; i < show; i++)
                    {
                        AvScanRecord r = hist[i];
                        Color rc = r.Verdict == "clean" ? green
                            : ((r.Verdict == "threat" || r.Verdict == "blocked") ? red : amber);
                        string nm = r.Target ?? "";
                        if (nm.Length > 28) nm = nm.Substring(0, 26) + "…";
                        using (SolidBrush db = new SolidBrush(rc))
                            g.FillEllipse(db, 18, ry + 5, 6, 6);
                        using (SolidBrush fb = new SolidBrush(fg))
                            g.DrawString(nm, rf, fb, 30, ry);
                        using (SolidBrush mb = new SolidBrush(mut))
                            g.DrawString(r.Time, tf, mb, PopW - 46, ry + 1);
                        ry += 20;
                    }
                }
            }

            // Bottom buttons: [Выключить / Включить] [Проверить файл…]
            Color togBg = _enabled
                ? (_hoverIdx == 0 ? Color.FromArgb(62, 66, 74) : card)
                : (_hoverIdx == 0 ? Color.FromArgb(56, 189, 248) : cyan);
            Color togFg = _enabled ? fg : Color.White;
            using (GraphicsPath gp = RoundPath(_toggleRect, 10))
            using (SolidBrush bb = new SolidBrush(togBg))
                g.FillPath(bb, gp);
            using (Font bf = new Font("Segoe UI", 9.0f, FontStyle.Bold))
            using (SolidBrush fb = new SolidBrush(togFg))
            using (StringFormat csf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString(_enabled ? "Выключить" : "Включить", bf, fb, _toggleRect, csf);

            Color scBg = BrowserAntivirus.Scanning
                ? card
                : (_hoverIdx == 1 ? Color.FromArgb(Math.Min(255, _accent.R + 18), Math.Min(255, _accent.G + 18), Math.Min(255, _accent.B + 18)) : _accent);
            Color scFg = BrowserAntivirus.Scanning ? mut : Color.White;
            using (GraphicsPath gp2 = RoundPath(_scanRect, 10))
            using (SolidBrush sb = new SolidBrush(scBg))
                g.FillPath(sb, gp2);
            using (Font bf2 = new Font("Segoe UI", 8.8f, FontStyle.Bold))
            using (SolidBrush fb2 = new SolidBrush(scFg))
            using (StringFormat csf2 = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString(BrowserAntivirus.Scanning ? "Проверка…" : "Проверить файл…", bf2, fb2, _scanRect, csf2);
        }
    }
}
