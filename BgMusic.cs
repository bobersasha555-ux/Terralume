using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace TerraLume
{
    internal sealed class CustomMusicTrack
    {
        public string Id = "";
        public string Title = "";
        public bool IsUrl;
        public string Source = ""; // имя файла в MusicDir или http(s)-ссылка
    }

    internal static class CustomMusicStore
    {
        private static readonly object LockObj = new object();
        public static readonly string MusicDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "TerraLume", "music");
        private static readonly string StorePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "TerraLume", "custom_music.json");
        private static List<CustomMusicTrack> _items;

        private static readonly HashSet<string> AllowedExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".mp3", ".wav", ".m4a", ".aac", ".ogg", ".flac", ".opus", ".webm", ".wma"
        };

        private static void EnsureLoaded()
        {
            if (_items != null) return;
            _items = new List<CustomMusicTrack>();
            try
            {
                if (!File.Exists(StorePath)) return;
                string json = File.ReadAllText(StorePath, Encoding.UTF8).TrimStart('\uFEFF');
                JavaScriptSerializer js = new JavaScriptSerializer();
                List<Dictionary<string, object>> arr = js.Deserialize<List<Dictionary<string, object>>>(json);
                if (arr == null) return;
                for (int i = 0; i < arr.Count; i++)
                {
                    Dictionary<string, object> d = arr[i];
                    if (d == null) continue;
                    object oid, ot, ois, os;
                    string id = d.TryGetValue("id", out oid) ? (Convert.ToString(oid) ?? "") : "";
                    string title = d.TryGetValue("title", out ot) ? (Convert.ToString(ot) ?? "") : "";
                    bool isUrl = d.TryGetValue("is_url", out ois) && ois != null && Convert.ToBoolean(ois);
                    string src = d.TryGetValue("source", out os) ? (Convert.ToString(os) ?? "") : "";
                    if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(src)) continue;
                    if (!isUrl && !File.Exists(Path.Combine(MusicDir, src))) continue;
                    _items.Add(new CustomMusicTrack { Id = id, Title = string.IsNullOrEmpty(title) ? src : title, IsUrl = isUrl, Source = src });
                }
            }
            catch { }
        }

        private static void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(StorePath));
                List<Dictionary<string, object>> arr = new List<Dictionary<string, object>>(_items.Count);
                for (int i = 0; i < _items.Count; i++)
                {
                    CustomMusicTrack t = _items[i];
                    Dictionary<string, object> d = new Dictionary<string, object>();
                    d["id"] = t.Id;
                    d["title"] = t.Title;
                    d["is_url"] = t.IsUrl;
                    d["source"] = t.Source;
                    arr.Add(d);
                }
                JavaScriptSerializer js = new JavaScriptSerializer();
                File.WriteAllText(StorePath, js.Serialize(arr), new UTF8Encoding(false));
            }
            catch { }
        }

        public static List<CustomMusicTrack> GetAll()
        {
            lock (LockObj)
            {
                EnsureLoaded();
                return new List<CustomMusicTrack>(_items);
            }
        }

        public static CustomMusicTrack Get(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            lock (LockObj)
            {
                EnsureLoaded();
                for (int i = 0; i < _items.Count; i++)
                    if (string.Equals(_items[i].Id, id, StringComparison.OrdinalIgnoreCase))
                        return _items[i];
                return null;
            }
        }

        public static bool IsCustomId(string id)
        {
            return !string.IsNullOrEmpty(id) && id.StartsWith("c_", StringComparison.OrdinalIgnoreCase);
        }

        public static CustomMusicTrack AddFile(string srcPath)
        {
            if (string.IsNullOrEmpty(srcPath) || !File.Exists(srcPath)) return null;
            string ext = (Path.GetExtension(srcPath) ?? "").ToLowerInvariant();
            if (!AllowedExts.Contains(ext)) return null;
            lock (LockObj)
            {
                EnsureLoaded();
                try
                {
                    Directory.CreateDirectory(MusicDir);
                    string shortId = Guid.NewGuid().ToString("N").Substring(0, 10);
                    string id = "c_" + shortId;
                    string dstName = id + ext;
                    string dstPath = Path.Combine(MusicDir, dstName);
                    File.Copy(srcPath, dstPath, true);
                    string title = Path.GetFileNameWithoutExtension(srcPath);
                    if (string.IsNullOrEmpty(title)) title = dstName;
                    if (title.Length > 60) title = title.Substring(0, 60);
                    CustomMusicTrack tr = new CustomMusicTrack { Id = id, Title = title, IsUrl = false, Source = dstName };
                    _items.Insert(0, tr);
                    Save();
                    return tr;
                }
                catch { return null; }
            }
        }

        public static CustomMusicTrack AddUrl(string rawUrl, string customTitle)
        {
            string u = (rawUrl ?? "").Trim();
            if (!u.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !u.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                return null;
            Uri parsed;
            if (!Uri.TryCreate(u, UriKind.Absolute, out parsed)) return null;

            string title = (customTitle ?? "").Trim();
            if (string.IsNullOrEmpty(title))
            {
                try
                {
                    string seg = Path.GetFileNameWithoutExtension(Uri.UnescapeDataString(parsed.AbsolutePath ?? "")).Trim();
                    title = !string.IsNullOrEmpty(seg) ? seg : parsed.Host;
                }
                catch { title = parsed.Host; }
            }
            if (string.IsNullOrEmpty(title)) title = "Аудио по ссылке";
            if (title.Length > 60) title = title.Substring(0, 60);

            lock (LockObj)
            {
                EnsureLoaded();
                string id = "c_" + Guid.NewGuid().ToString("N").Substring(0, 10);
                CustomMusicTrack tr = new CustomMusicTrack { Id = id, Title = title, IsUrl = true, Source = u };
                _items.Insert(0, tr);
                Save();
                return tr;
            }
        }

        public static bool Remove(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            lock (LockObj)
            {
                EnsureLoaded();
                for (int i = 0; i < _items.Count; i++)
                {
                    if (string.Equals(_items[i].Id, id, StringComparison.OrdinalIgnoreCase))
                    {
                        CustomMusicTrack rem = _items[i];
                        _items.RemoveAt(i);
                        Save();
                        if (!rem.IsUrl)
                        {
                            try
                            {
                                string fp = Path.Combine(MusicDir, rem.Source);
                                if (File.Exists(fp)) File.Delete(fp);
                            }
                            catch { }
                        }
                        return true;
                    }
                }
                return false;
            }
        }

        public static string GetPlayableUrl(CustomMusicTrack tr)
        {
            if (tr == null) return "";
            if (tr.IsUrl) return tr.Source;
            return "https://tl-bgm.local/" + Uri.EscapeDataString(tr.Source);
        }

        private sealed class YouTubeAudioCacheEntry
        {
            public string StreamUrl = "";
            public string Title = "";
            public DateTime ExpiresUtc;
        }

        private static readonly object YtCacheLock = new object();
        private static readonly Dictionary<string, YouTubeAudioCacheEntry> YtCache =
            new Dictionary<string, YouTubeAudioCacheEntry>(StringComparer.Ordinal);
        private static readonly Regex YtIdRegex = new Regex(@"^[A-Za-z0-9_-]{11}$", RegexOptions.Compiled);
        private static readonly Regex YtUrlRegex = new Regex(
            @"(?:youtu\.be/|youtube\.com/(?:watch\?.*?v=|embed/|shorts/|live/|v/)|music\.youtube\.com/watch\?.*?v=|m\.youtube\.com/watch\?.*?v=)([A-Za-z0-9_-]{11})",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        public static string ExtractYouTubeId(string rawUrl)
        {
            if (string.IsNullOrEmpty(rawUrl)) return null;
            Match m = YtUrlRegex.Match(rawUrl);
            if (!m.Success) return null;
            string id = m.Groups[1].Value;
            return YtIdRegex.IsMatch(id) ? id : null;
        }

        public static bool IsYouTubeUrl(string rawUrl)
        {
            return ExtractYouTubeId(rawUrl) != null;
        }

        public static bool UpdateTitle(string id, string newTitle)
        {
            if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(newTitle)) return false;
            string t = newTitle.Trim();
            if (t.Length == 0) return false;
            if (t.Length > 80) t = t.Substring(0, 80);
            lock (LockObj)
            {
                EnsureLoaded();
                for (int i = 0; i < _items.Count; i++)
                {
                    if (string.Equals(_items[i].Id, id, StringComparison.OrdinalIgnoreCase))
                    {
                        if (string.Equals(_items[i].Title, t, StringComparison.Ordinal)) return false;
                        _items[i].Title = t;
                        Save();
                        return true;
                    }
                }
            }
            return false;
        }

        private static string FetchYouTubeOEmbedTitle(string videoId)
        {
            try
            {
                string url = "https://www.youtube.com/oembed?url=" + Uri.EscapeDataString("https://www.youtube.com/watch?v=" + videoId) + "&format=json";
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "GET";
                req.Timeout = 5000;
                req.ReadWriteTimeout = 5000;
                req.UserAgent = "Mozilla/5.0";
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    JavaScriptSerializer jss = new JavaScriptSerializer();
                    Dictionary<string, object> d = jss.DeserializeObject(sr.ReadToEnd()) as Dictionary<string, object>;
                    object ot;
                    if (d != null && d.TryGetValue("title", out ot) && ot != null)
                        return Convert.ToString(ot).Trim();
                }
            }
            catch { }
            return "";
        }

        private static bool TryResolveViaInnertube(string videoId, string clientName, string clientVersion, string userAgent, string extraJson, out string streamUrl, out string title)
        {
            streamUrl = "";
            title = "";
            try
            {
                string body = "{\"videoId\":\"" + videoId + "\",\"context\":{\"client\":{\"clientName\":\"" + clientName
                    + "\",\"clientVersion\":\"" + clientVersion + "\",\"hl\":\"ru\",\"gl\":\"RU\""
                    + (string.IsNullOrEmpty(extraJson) ? "" : ("," + extraJson)) + "}}}";
                byte[] bytes = Encoding.UTF8.GetBytes(body);
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create("https://www.youtube.com/youtubei/v1/player?prettyPrint=false");
                req.Method = "POST";
                req.ContentType = "application/json";
                req.UserAgent = userAgent;
                req.Timeout = 8000;
                req.ReadWriteTimeout = 8000;
                req.ContentLength = bytes.Length;
                using (Stream rs = req.GetRequestStream())
                    rs.Write(bytes, 0, bytes.Length);

                string json;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    json = sr.ReadToEnd();

                if (string.IsNullOrEmpty(json)) return false;
                JavaScriptSerializer jss = new JavaScriptSerializer();
                jss.MaxJsonLength = int.MaxValue;
                Dictionary<string, object> root = jss.DeserializeObject(json) as Dictionary<string, object>;
                if (root == null) return false;

                object ovd;
                if (root.TryGetValue("videoDetails", out ovd))
                {
                    Dictionary<string, object> vd = ovd as Dictionary<string, object>;
                    object ot;
                    if (vd != null && vd.TryGetValue("title", out ot) && ot != null)
                        title = Convert.ToString(ot).Trim();
                }

                object osd;
                if (!root.TryGetValue("streamingData", out osd)) return false;
                Dictionary<string, object> sd = osd as Dictionary<string, object>;
                if (sd == null) return false;
                object oaf;
                if (!sd.TryGetValue("adaptiveFormats", out oaf)) return false;
                IList formats = oaf as IList;
                if (formats == null || formats.Count == 0) return false;

                string bestUrl = "";
                int bestRank = -1;
                long bestBr = -1;
                for (int i = 0; i < formats.Count; i++)
                {
                    Dictionary<string, object> f = formats[i] as Dictionary<string, object>;
                    if (f == null) continue;
                    object om, ou, oit, ob;
                    string mime = f.TryGetValue("mimeType", out om) && om != null ? Convert.ToString(om) : "";
                    if (mime.IndexOf("audio/", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    string u = f.TryGetValue("url", out ou) && ou != null ? Convert.ToString(ou) : "";
                    if (string.IsNullOrEmpty(u)) continue;

                    int itag = 0;
                    if (f.TryGetValue("itag", out oit) && oit != null)
                        try { itag = Convert.ToInt32(oit); } catch { }
                    long br = 0;
                    if (f.TryGetValue("bitrate", out ob) && ob != null)
                        try { br = Convert.ToInt64(ob); } catch { }

                    int rank = 1;
                    if (itag == 140) rank = 4; // AAC 128 kbps MP4 — идеально для WebView2 <audio>
                    else if (mime.IndexOf("audio/mp4", StringComparison.OrdinalIgnoreCase) >= 0) rank = 3;
                    else if (mime.IndexOf("audio/webm", StringComparison.OrdinalIgnoreCase) >= 0) rank = 2;

                    if (rank > bestRank || (rank == bestRank && br > bestBr))
                    {
                        bestRank = rank;
                        bestBr = br;
                        bestUrl = u;
                    }
                }
                if (!string.IsNullOrEmpty(bestUrl))
                {
                    streamUrl = bestUrl;
                    return true;
                }
            }
            catch { }
            return false;
        }

        public static bool TryFetchYouTubeTitle(string videoId, out string title)
        {
            title = "";
            if (string.IsNullOrEmpty(videoId) || !YtIdRegex.IsMatch(videoId)) return false;
            lock (YtCacheLock)
            {
                YouTubeAudioCacheEntry ce;
                if (YtCache.TryGetValue(videoId, out ce) && ce != null && ce.ExpiresUtc > DateTime.UtcNow && !string.IsNullOrEmpty(ce.Title))
                {
                    title = ce.Title;
                    return true;
                }
            }
            try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }
            title = FetchYouTubeOEmbedTitle(videoId);
            if (!string.IsNullOrEmpty(title))
            {
                lock (YtCacheLock)
                {
                    YtCache[videoId] = new YouTubeAudioCacheEntry
                    {
                        StreamUrl = "",
                        Title = title,
                        ExpiresUtc = DateTime.UtcNow.AddHours(6)
                    };
                }
                return true;
            }
            return false;
        }

        public static string EnsureHostHtml()
        {
            Directory.CreateDirectory(MusicDir);
            string path = Path.Combine(MusicDir, "host.html");
            string html = "<!DOCTYPE html><html><head><meta charset=\"utf-8\">"
                + "<meta name=\"referrer\" content=\"strict-origin-when-cross-origin\">"
                + "<link rel=\"preconnect\" href=\"https://www.youtube.com\" crossorigin>"
                + "<link rel=\"preconnect\" href=\"https://s.ytimg.com\" crossorigin>"
                + "<link rel=\"preconnect\" href=\"https://i.ytimg.com\" crossorigin>"
                + "<link rel=\"preconnect\" href=\"https://www.googlevideo.com\" crossorigin>"
                + "<style>html,body{margin:0;padding:0;overflow:hidden;background:#000;width:240px;height:240px}iframe{width:240px;height:240px;border:0}</style>"
                + "</head><body><audio id=\"a\" loop preload=\"auto\"></audio><div id=\"yt\"></div><script>\n"
                + "(function(){\n"
                + "var mode='',a=document.getElementById('a'),ytPlayer=null,ytApiLoading=false,ytReady=false,ytPending=null,ytCurId='',ytHost='https://www.youtube.com',ytTriedAlt=false,curVol=0.2,paused=false,pollT=0,bootedIfr=false;\n"
                + "function send(o){try{window.chrome.webview.postMessage(JSON.stringify(o));}catch(e){}}\n"
                + "if(a){a.addEventListener('error',function(){var c=(a.error?a.error.code:-1);send({ev:'file_err',code:c});});}\n"
                + "function mountYtIframe(id){var old=document.getElementById('yt');if(old&&old.parentNode)old.parentNode.removeChild(old);var ifr=document.createElement('iframe');ifr.id='yt';ifr.width='240';ifr.height='240';ifr.setAttribute('allow','autoplay; encrypted-media; fullscreen');ifr.setAttribute('referrerpolicy','strict-origin-when-cross-origin');ifr.setAttribute('frameborder','0');ifr.src=ytHost+'/embed/'+encodeURIComponent(id)+'?enablejsapi=1&autoplay=1&controls=0&disablekb=1&fs=0&iv_load_policy=3&loop=1&playsinline=1&rel=0&playlist='+encodeURIComponent(id)+'&origin='+encodeURIComponent('https://tl-bgm.local');document.body.appendChild(ifr);return ifr;}\n"
                + "function ensureYtApi(){if(window.YT&&window.YT.Player){createOrApplyYt();return;}if(ytApiLoading)return;ytApiLoading=true;window.onYouTubeIframeAPIReady=function(){createOrApplyYt();};var sc=document.createElement('script');sc.src='https://www.youtube.com/iframe_api';sc.async=true;sc.onerror=function(){ytApiLoading=false;send({ev:'yt_err',code:-999});};document.head.appendChild(sc);}\n"
                + "function destroyYt(){if(pollT){clearInterval(pollT);pollT=0;}bootedIfr=false;try{if(ytPlayer&&ytPlayer.destroy)ytPlayer.destroy();}catch(e){}ytPlayer=null;ytReady=false;var old=document.getElementById('yt');if(old&&old.parentNode)old.parentNode.removeChild(old);var d=document.createElement('div');d.id='yt';document.body.appendChild(d);}\n"
                + "function startPoll(){if(pollT)clearInterval(pollT);var n=0;pollT=setInterval(function(){n++;if(!ytPlayer||!ytReady||paused||mode!=='yt'){if(n>10){clearInterval(pollT);pollT=0;}return;}var st=-99,cur=0;try{st=ytPlayer.getPlayerState();cur=ytPlayer.getCurrentTime()||0;}catch(e){}if(st===-1||st===5||st===2){try{ytPlayer.unMute();ytPlayer.setVolume(Math.round(curVol*100));ytPlayer.playVideo();}catch(e){}}if(n>=6&&(st===-1||st===5)&&!ytTriedAlt){ytTriedAlt=true;var retry={id:ytCurId,vol:curVol,reuse:false};ytHost=(ytHost.indexOf('nocookie')!==-1)?'https://www.youtube.com':'https://www.youtube-nocookie.com';destroyYt();ytPending=retry;createOrApplyYt();return;}if(n>=10||(st===1&&cur>0.3)){clearInterval(pollT);pollT=0;}},600);}\n"
                + "function applyYtCmd(){if(!ytPending||!ytReady||!ytPlayer)return;var p=ytPending;ytPending=null;curVol=p.vol;if(paused||mode!=='yt')return;try{if(p.reuse&&ytCurId===p.id){ytPlayer.unMute();ytPlayer.setVolume(Math.round(p.vol*100));ytPlayer.playVideo();}else{ytCurId=p.id;ytTriedAlt=false;ytPlayer.loadVideoById({videoId:p.id,startSeconds:0});ytPlayer.unMute();ytPlayer.setVolume(Math.round(p.vol*100));ytPlayer.playVideo();}startPoll();}catch(e){send({ev:'yt_err',code:-2});}}\n"
                + "function createOrApplyYt(){if(!ytPending)return;if(ytPlayer){applyYtCmd();return;}if(!window.YT||!window.YT.Player){ensureYtApi();return;}var init=ytPending;ytCurId=init.id;curVol=init.vol;ytPending=null;try{var ifr=(bootedIfr&&document.getElementById('yt')&&document.getElementById('yt').tagName==='IFRAME')?document.getElementById('yt'):mountYtIframe(init.id);bootedIfr=false;ytPlayer=new YT.Player(ifr,{events:{onReady:function(ev){ytReady=true;if(paused||mode!=='yt'){try{ev.target.pauseVideo();}catch(e){}return;}try{ev.target.unMute();ev.target.setVolume(Math.round(curVol*100));ev.target.playVideo();}catch(e){}if(ytPending)applyYtCmd();else{startPoll();}},onStateChange:function(ev){if(ev.data===0&&!paused&&mode==='yt'){try{ev.target.seekTo(0);ev.target.playVideo();}catch(e){}}},onError:function(ev){var c=ev?ev.data:-1;if(!ytTriedAlt&&(c===101||c===150||c===152||c===153)){ytTriedAlt=true;var retry={id:ytCurId,vol:curVol,reuse:false};ytHost=(ytHost.indexOf('nocookie')!==-1)?'https://www.youtube.com':'https://www.youtube-nocookie.com';destroyYt();ytPending=retry;createOrApplyYt();}}}});}catch(e){send({ev:'yt_err',code:-3});}}\n"
                + "window.tlBgm={\n"
                + "playFile:function(url,vol,reuse){mode='file';paused=false;curVol=vol;ytPending=null;if(pollT){clearInterval(pollT);pollT=0;}try{if(ytReady&&ytPlayer&&ytPlayer.pauseVideo)ytPlayer.pauseVideo();}catch(e){}if(!a)return;a.volume=Math.max(0,Math.min(1,vol));if(reuse&&a.src){a.play().catch(function(){});}else{a.src=url;a.currentTime=0;a.play().catch(function(){});}},\n"
                + "playYt:function(videoId,vol,reuse){mode='yt';paused=false;curVol=vol;try{if(a)a.pause();}catch(e){}ytPending={id:videoId,vol:vol,reuse:!!reuse};if(ytReady&&ytPlayer)applyYtCmd();else ensureYtApi();},\n"
                + "pause:function(){paused=true;ytPending=null;if(pollT){clearInterval(pollT);pollT=0;}try{if(a)a.pause();}catch(e){}try{if(ytReady&&ytPlayer&&ytPlayer.pauseVideo)ytPlayer.pauseVideo();}catch(e){}},\n"
                + "setVolume:function(vol){curVol=vol;try{if(a)a.volume=Math.max(0,Math.min(1,vol));}catch(e){}try{if(ytReady&&ytPlayer&&ytPlayer.setVolume)ytPlayer.setVolume(Math.round(vol*100));}catch(e){}},\n"
                + "seekFrac:function(f){f=Math.max(0,Math.min(1,f));if(mode==='yt'&&ytReady&&ytPlayer&&ytPlayer.getDuration){var d=ytPlayer.getDuration()||0;if(d>0)ytPlayer.seekTo(d*f,true);}else if(a&&isFinite(a.duration)&&a.duration>0){a.currentTime=a.duration*f;}},\n"
                + "state:function(){if(mode==='yt'&&ytReady&&ytPlayer&&ytPlayer.getCurrentTime){return{mode:'yt',cur:ytPlayer.getCurrentTime()||0,dur:ytPlayer.getDuration()||0,st:ytPlayer.getPlayerState?ytPlayer.getPlayerState():-1};}return{mode:mode,cur:a?(a.currentTime||0):0,dur:(a&&isFinite(a.duration))?a.duration:0,st:a?(a.paused?2:1):-1};}\n"
                + "};\n"
                + "try{var sp=new URLSearchParams(location.search||'');var bVol=parseFloat(sp.get('vol'));if(!isNaN(bVol))curVol=Math.max(0,Math.min(1,bVol));var bYt=sp.get('yt');var bFile=sp.get('file');if(bYt&&/^[A-Za-z0-9_-]{11}$/.test(bYt)){mode='yt';paused=false;ytCurId=bYt;ytPending={id:bYt,vol:curVol,reuse:false};mountYtIframe(bYt);bootedIfr=true;ensureYtApi();}else if(bFile){window.tlBgm.playFile(bFile,curVol,false);}}catch(e){}\n"
                + "})();</script></body></html>";
            File.WriteAllText(path, html, new UTF8Encoding(false));
            return path;
        }

        public static bool TryResolveYouTubeAudio(string videoId, bool forceRefresh, out string streamUrl, out string title)
        {
            streamUrl = "";
            title = "";
            if (string.IsNullOrEmpty(videoId) || !YtIdRegex.IsMatch(videoId)) return false;

            if (!forceRefresh)
            {
                lock (YtCacheLock)
                {
                    YouTubeAudioCacheEntry ce;
                    if (YtCache.TryGetValue(videoId, out ce) && ce != null && ce.ExpiresUtc > DateTime.UtcNow && !string.IsNullOrEmpty(ce.StreamUrl))
                    {
                        streamUrl = ce.StreamUrl;
                        title = ce.Title;
                        return true;
                    }
                }
            }

            try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }

            bool ok = TryResolveViaInnertube(
                videoId,
                "IOS",
                "20.10.4",
                "com.google.ios.youtube/20.10.4 (iPhone16,2; U; CPU iOS 18_3_2 like Mac OS X;)",
                "\"deviceMake\":\"Apple\",\"deviceModel\":\"iPhone16,2\",\"osName\":\"iPhone\",\"osVersion\":\"18.3.2.22D82\"",
                out streamUrl,
                out title);

            if (!ok)
            {
                ok = TryResolveViaInnertube(
                    videoId,
                    "ANDROID",
                    "20.10.38",
                    "com.google.android.youtube/20.10.38 (Linux; U; Android 14) gzip",
                    "\"androidSdkVersion\":34",
                    out streamUrl,
                    out title);
            }

            if (ok)
            {
                if (string.IsNullOrEmpty(title))
                    title = FetchYouTubeOEmbedTitle(videoId);
                lock (YtCacheLock)
                {
                    YtCache[videoId] = new YouTubeAudioCacheEntry
                    {
                        StreamUrl = streamUrl,
                        Title = title ?? "",
                        ExpiresUtc = DateTime.UtcNow.AddMinutes(20)
                    };
                }
            }
            return ok;
        }

        public static string RenderCustomListHtml(string currentId, bool enabled)
        {
            List<CustomMusicTrack> list = GetAll();
            StringBuilder sb = new StringBuilder();
            if (list.Count == 0)
            {
                sb.Append("<div class=\"row-desc\" style=\"margin-top:8px;opacity:.75\">Пока нет своих треков — добавьте аудиофайл, прямую ссылку или ссылку на YouTube.</div>");
                return sb.ToString();
            }
            sb.Append("<div style=\"display:flex;flex-direction:column;gap:6px;margin-top:10px\">");
            for (int i = 0; i < list.Count; i++)
            {
                CustomMusicTrack t = list[i];
                bool act = enabled && string.Equals(currentId, t.Id, StringComparison.OrdinalIgnoreCase);
                bool isYt = t.IsUrl && IsYouTubeUrl(t.Source);
                string escTitle = System.Net.WebUtility.HtmlEncode(t.Title);
                string escSrc = System.Net.WebUtility.HtmlEncode(isYt ? ("Фоновое аудио YouTube: " + t.Source) : (t.IsUrl ? t.Source : "Локальный файл"));
                string badge = isYt ? "YT · ФОН" : (t.IsUrl ? "URL" : "ФАЙЛ");
                string dotBg = isYt
                    ? "linear-gradient(135deg,#ef4444,#f97316)"
                    : (t.IsUrl ? "linear-gradient(135deg,#0ea5e9,#6366f1)" : "linear-gradient(135deg,#10b981,#f59e0b)");
                sb.Append("<div style=\"display:flex;align-items:center;gap:8px\">")
                  .Append("<button type=\"button\" class=\"wp-btn").Append(act ? " active" : "")
                  .Append("\" style=\"flex:1;justify-content:space-between;min-width:0\" onclick=\"setOpt('bg_music_track','").Append(t.Id).Append("')\" title=\"").Append(escSrc).Append("\">")
                  .Append("<span style=\"display:flex;align-items:center;gap:7px;min-width:0\"><span class=\"wp-dot\" style=\"background:")
                  .Append(dotBg)
                  .Append("\"></span><span style=\"overflow:hidden;text-overflow:ellipsis;white-space:nowrap\">").Append(escTitle).Append("</span></span>")
                  .Append("<span style=\"font-size:10px;opacity:.7;margin-left:8px;flex-shrink:0\">").Append(badge).Append("</span></button>")
                  .Append("<button type=\"button\" class=\"btn-reset\" style=\"padding:6px 10px;font-size:12px\" title=\"Удалить\" onclick=\"sendMsg({action:'bgm_remove',id:'").Append(t.Id).Append("'})\">&#10005;</button>")
                  .Append("</div>");
            }
            sb.Append("</div>");
            return sb.ToString();
        }
    }

    internal sealed class BgMusicTrack
    {
        public string Id;
        public string Title;
        public string Swatch;
        public int Mode;
    }

    internal static class BgMusicCatalog
    {
        public static readonly List<BgMusicTrack> All = BuildAll();

        private static List<BgMusicTrack> BuildAll()
        {
            return new List<BgMusicTrack>
            {
                new BgMusicTrack { Id = "aurora",        Title = "Аврора",          Swatch = "linear-gradient(135deg,#0ea5e9,#8b5cf6)", Mode = 0 },
                new BgMusicTrack { Id = "rain",          Title = "Ночной дождь",    Swatch = "linear-gradient(135deg,#1e3a5f,#60a5fa)", Mode = 1 },
                new BgMusicTrack { Id = "fireplace",     Title = "Камин",           Swatch = "linear-gradient(135deg,#7c2d12,#fb923c)", Mode = 2 },
                new BgMusicTrack { Id = "ocean",         Title = "Океан",           Swatch = "linear-gradient(135deg,#0c4a6e,#22d3ee)", Mode = 3 },
                new BgMusicTrack { Id = "lofi_piano",    Title = "Lo-Fi пианино",   Swatch = "linear-gradient(135deg,#3b0764,#c084fc)", Mode = 4 },
                new BgMusicTrack { Id = "forest",        Title = "Ночной лес",      Swatch = "linear-gradient(135deg,#052e16,#34d399)", Mode = 5 },
                new BgMusicTrack { Id = "snow_wind",     Title = "Зимний ветер",    Swatch = "linear-gradient(135deg,#1e293b,#bae6fd)", Mode = 6 },
                new BgMusicTrack { Id = "space",         Title = "Глубокий космос", Swatch = "linear-gradient(135deg,#09090b,#6366f1)", Mode = 7 },
                new BgMusicTrack { Id = "kalimba",       Title = "Калимба",         Swatch = "linear-gradient(135deg,#78350f,#fcd34d)", Mode = 8 },
                new BgMusicTrack { Id = "thunder",       Title = "Гроза вдали",     Swatch = "linear-gradient(135deg,#0f172a,#475569)", Mode = 9 },
                new BgMusicTrack { Id = "synthwave",     Title = "Синтвейв",        Swatch = "linear-gradient(135deg,#831843,#ec4899)", Mode = 10 },
                new BgMusicTrack { Id = "chimes",        Title = "Перезвон",        Swatch = "linear-gradient(135deg,#115e59,#5eead4)", Mode = 11 },
                new BgMusicTrack { Id = "cafe",          Title = "Уютное кафе",     Swatch = "linear-gradient(135deg,#451a03,#d97706)", Mode = 12 },
                new BgMusicTrack { Id = "zen_bowl",      Title = "Поющая чаша",     Swatch = "linear-gradient(135deg,#4c1d95,#a78bfa)", Mode = 13 },
                new BgMusicTrack { Id = "harp",          Title = "Арфа",            Swatch = "linear-gradient(135deg,#86198f,#f0abfc)", Mode = 14 },
                new BgMusicTrack { Id = "underwater",    Title = "Под водой",       Swatch = "linear-gradient(135deg,#083344,#06b6d4)", Mode = 15 },
                new BgMusicTrack { Id = "vinyl",         Title = "Тёплый винил",    Swatch = "linear-gradient(135deg,#27272a,#a1a1aa)", Mode = 16 },
                new BgMusicTrack { Id = "cyber_pulse",   Title = "Кибер-пульс",     Swatch = "linear-gradient(135deg,#064e3b,#10b981)", Mode = 17 },
                new BgMusicTrack { Id = "sakura",        Title = "Сакура",          Swatch = "linear-gradient(135deg,#831843,#fbcfe8)", Mode = 18 },
                new BgMusicTrack { Id = "autumn_breeze", Title = "Осенний вечер",   Swatch = "linear-gradient(135deg,#7f1d1d,#f59e0b)", Mode = 19 }
            };
        }

        public static bool IsValid(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            for (int i = 0; i < All.Count; i++)
                if (string.Equals(All[i].Id, id, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        public static BgMusicTrack Get(string id)
        {
            if (!string.IsNullOrEmpty(id))
            {
                for (int i = 0; i < All.Count; i++)
                    if (string.Equals(All[i].Id, id, StringComparison.OrdinalIgnoreCase)) return All[i];
            }
            return All[0];
        }

        public static string RenderGridHtml(string currentId, bool enabled)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("<div class=\"wp-grid\">");
            for (int i = 0; i < All.Count; i++)
            {
                BgMusicTrack tr = All[i];
                bool act = enabled && string.Equals(currentId, tr.Id, StringComparison.OrdinalIgnoreCase);
                sb.Append("<button type=\"button\" class=\"wp-btn").Append(act ? " active" : "")
                  .Append("\" onclick=\"setOpt('bg_music_track','").Append(tr.Id).Append("')\">")
                  .Append("<span class=\"wp-dot\" style=\"background:").Append(tr.Swatch).Append("\"></span>")
                  .Append("<span>").Append(tr.Title).Append("</span></button>");
            }
            sb.Append("</div>");
            return sb.ToString();
        }
    }

    // Реально-временный стерео синтезатор фоновой музыки через Windows winmm.dll (без внешних файлов и сети!)
    internal static class BgMusicEngine
    {
        private const int SampleRate = 44100;
        private const int Channels = 2;
        private const int BufferFrames = 2048;
        private const int BufferCount = 4;
        private const int WAVE_MAPPER = -1;
        private const int WAVE_FORMAT_PCM = 1;
        private const int WHDR_DONE = 0x00000001;

        [StructLayout(LayoutKind.Sequential)]
        private struct WAVEFORMATEX
        {
            public ushort wFormatTag;
            public ushort nChannels;
            public uint nSamplesPerSec;
            public uint nAvgBytesPerSec;
            public ushort nBlockAlign;
            public ushort wBitsPerSample;
            public ushort cbSize;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WAVEHDR
        {
            public IntPtr lpData;
            public uint dwBufferLength;
            public uint dwBytesRecorded;
            public IntPtr dwUser;
            public uint dwFlags;
            public uint dwLoops;
            public IntPtr lpNext;
            public IntPtr reserved;
        }

        [DllImport("winmm.dll")]
        private static extern int waveOutOpen(out IntPtr phwo, int uDeviceID, ref WAVEFORMATEX pwfx, IntPtr dwCallback, IntPtr dwInstance, uint fdwOpen);
        [DllImport("winmm.dll")]
        private static extern int waveOutPrepareHeader(IntPtr hwo, IntPtr pwh, uint cbwh);
        [DllImport("winmm.dll")]
        private static extern int waveOutUnprepareHeader(IntPtr hwo, IntPtr pwh, uint cbwh);
        [DllImport("winmm.dll")]
        private static extern int waveOutWrite(IntPtr hwo, IntPtr pwh, uint cbwh);
        [DllImport("winmm.dll")]
        private static extern int waveOutReset(IntPtr hwo);
        [DllImport("winmm.dll")]
        private static extern int waveOutClose(IntPtr hwo);

        private static readonly object StateLock = new object();
        private static Thread _thread;
        private static volatile bool _running;
        private static volatile bool _playing;
        private static volatile int _mode;
        private static volatile float _targetVol = 0.40f;

        public static void Apply(bool enabled, string trackId, int volumePercent)
        {
            if (volumePercent < 0) volumePercent = 0;
            if (volumePercent > 100) volumePercent = 100;
            _targetVol = volumePercent / 100.0f;
            BgMusicTrack tr = BgMusicCatalog.Get(trackId);
            _mode = tr.Mode;
            _playing = enabled;
            if (enabled) EnsureThread();
        }

        public static void SetVolume(int volumePercent)
        {
            if (volumePercent < 0) volumePercent = 0;
            if (volumePercent > 100) volumePercent = 100;
            _targetVol = volumePercent / 100.0f;
        }

        public static void Stop()
        {
            _playing = false;
            _running = false;
            Thread t;
            lock (StateLock)
            {
                t = _thread;
                _thread = null;
            }
            if (t != null && t.IsAlive)
            {
                try { t.Join(500); } catch { }
            }
        }

        private static void EnsureThread()
        {
            lock (StateLock)
            {
                if (_running && _thread != null && _thread.IsAlive) return;
                _running = true;
                _thread = new Thread(AudioLoop);
                _thread.IsBackground = true;
                _thread.Priority = ThreadPriority.AboveNormal;
                _thread.Start();
            }
        }

        private static void AudioLoop()
        {
            WAVEFORMATEX fmt = new WAVEFORMATEX();
            fmt.wFormatTag = WAVE_FORMAT_PCM;
            fmt.nChannels = Channels;
            fmt.nSamplesPerSec = SampleRate;
            fmt.wBitsPerSample = 16;
            fmt.nBlockAlign = (ushort)(Channels * 2);
            fmt.nAvgBytesPerSec = (uint)(SampleRate * fmt.nBlockAlign);
            fmt.cbSize = 0;

            IntPtr hWave = IntPtr.Zero;
            int res = waveOutOpen(out hWave, WAVE_MAPPER, ref fmt, IntPtr.Zero, IntPtr.Zero, 0);
            if (res != 0 || hWave == IntPtr.Zero)
            {
                lock (StateLock) { _running = false; _thread = null; }
                return;
            }

            int byteLen = BufferFrames * Channels * 2;
            int hdrSize = Marshal.SizeOf(typeof(WAVEHDR));
            IntPtr[] hdrPtrs = new IntPtr[BufferCount];
            IntPtr[] dataPtrs = new IntPtr[BufferCount];
            short[] pcm = new short[BufferFrames * Channels];

            for (int i = 0; i < BufferCount; i++)
            {
                dataPtrs[i] = Marshal.AllocHGlobal(byteLen);
                hdrPtrs[i] = Marshal.AllocHGlobal(hdrSize);
                WAVEHDR h = new WAVEHDR();
                h.lpData = dataPtrs[i];
                h.dwBufferLength = (uint)byteLen;
                h.dwFlags = 0;
                Marshal.StructureToPtr(h, hdrPtrs[i], false);
                waveOutPrepareHeader(hWave, hdrPtrs[i], (uint)hdrSize);
            }

            SynthState st = new SynthState();
            int nextBuf = 0;
            bool[] inFlight = new bool[BufferCount];

            try
            {
                while (_running)
                {
                    if (!_playing && st.CurGain < 0.0008f)
                    {
                        Thread.Sleep(40);
                        continue;
                    }

                    // Если следующий буфер ещё играет — подождём немного
                    if (inFlight[nextBuf])
                    {
                        WAVEHDR wh = (WAVEHDR)Marshal.PtrToStructure(hdrPtrs[nextBuf], typeof(WAVEHDR));
                        if ((wh.dwFlags & WHDR_DONE) == 0)
                        {
                            Thread.Sleep(8);
                            continue;
                        }
                        inFlight[nextBuf] = false;
                    }

                    FillBuffer(pcm, st);
                    Marshal.Copy(pcm, 0, dataPtrs[nextBuf], pcm.Length);
                    WAVEHDR hdr = (WAVEHDR)Marshal.PtrToStructure(hdrPtrs[nextBuf], typeof(WAVEHDR));
                    hdr.dwFlags &= ~(uint)WHDR_DONE;
                    Marshal.StructureToPtr(hdr, hdrPtrs[nextBuf], false);
                    waveOutWrite(hWave, hdrPtrs[nextBuf], (uint)hdrSize);
                    inFlight[nextBuf] = true;
                    nextBuf = (nextBuf + 1) % BufferCount;
                }
            }
            catch { }
            finally
            {
                try { waveOutReset(hWave); } catch { }
                for (int i = 0; i < BufferCount; i++)
                {
                    try { waveOutUnprepareHeader(hWave, hdrPtrs[i], (uint)hdrSize); } catch { }
                    if (hdrPtrs[i] != IntPtr.Zero) Marshal.FreeHGlobal(hdrPtrs[i]);
                    if (dataPtrs[i] != IntPtr.Zero) Marshal.FreeHGlobal(dataPtrs[i]);
                }
                try { waveOutClose(hWave); } catch { }
                lock (StateLock) { _running = false; _thread = null; }
            }
        }

        private sealed class SynthState
        {
            public long Sample;
            public float CurGain;
            public float ModeGain = 1.0f;
            public int LastMode = -1;
            public int ActiveMode = -1;
            public uint Rng = 2463534242u;
            // Noise generators (Voss-McCartney inspired smooth pink + brown)
            public float P0L, P1L, P2L, P0R, P1R, P2R;
            public float PinkL, PinkR, BrownL, BrownR;
            public float AirL, AirR;
            // 2-pole cascaded warm lowpass + DC blocker
            public float Lp1L, Lp2L, Lp1R, Lp2R;
            public float DcInL, DcOutL, DcInR, DcOutR;
            // Lush Freeverb-style stereo reverb: 4 damped combs + 2 allpasses per channel
            public readonly float[] CombL0 = new float[1116];
            public readonly float[] CombL1 = new float[1188];
            public readonly float[] CombL2 = new float[1277];
            public readonly float[] CombL3 = new float[1356];
            public readonly float[] CombR0 = new float[1139];
            public readonly float[] CombR1 = new float[1211];
            public readonly float[] CombR2 = new float[1300];
            public readonly float[] CombR3 = new float[1379];
            public int CL0, CL1, CL2, CL3, CR0, CR1, CR2, CR3;
            public float CF0, CF1, CF2, CF3, DF0, DF1, DF2, DF3;
            public readonly float[] ApL0 = new float[225];
            public readonly float[] ApL1 = new float[556];
            public readonly float[] ApR0 = new float[248];
            public readonly float[] ApR1 = new float[579];
            public int AL0, AL1, AR0, AR1;
            // Stereo ping-pong musical delay
            public readonly float[] DelayL = new float[16537]; // ~375ms
            public readonly float[] DelayR = new float[22051]; // ~500ms
            public int DIdxL, DIdxR;
            public float DLpL, DLpR;
            // 8-voice polyphonic engine with smooth attack/decay, panning, and timbre
            public const int MaxVoices = 8;
            public readonly float[] VFreq = new float[MaxVoices];
            public readonly float[] VTargetFreq = new float[MaxVoices];
            public readonly double[] VPh = new double[MaxVoices];
            public readonly double[] VPh2 = new double[MaxVoices];
            public readonly float[] VEnv = new float[MaxVoices];
            public readonly float[] VAmp = new float[MaxVoices];
            public readonly float[] VAtt = new float[MaxVoices];
            public readonly float[] VDec = new float[MaxVoices];
            public readonly float[] VAge = new float[MaxVoices];
            public readonly float[] VPanL = new float[MaxVoices];
            public readonly float[] VPanR = new float[MaxVoices];
            public readonly int[] VTimbre = new int[MaxVoices];
            public readonly int[] VStage = new int[MaxVoices]; // 0=off, 1=attack, 2=decay
            public int VNext;
            // Smooth morphing pad oscillators (5 chord tones, stereo unison)
            public readonly float[] PadFreq = { 130.81f, 196.00f, 246.94f, 293.66f, 329.63f };
            public readonly double[] PadPhL = new double[5];
            public readonly double[] PadPhR = new double[5];
            public readonly double[] PadPhC = new double[5];
            public double PadChordTime;
            public int PadChordIdx;
            // Sequencer / phrasing
            public double PluckTimer;
            public int PluckStep;
            // Environmental SFX states
            public float CrackEnv, CrackPan;
            public float Crack2Env, Crack2Pan;
            public float PopEnv;
            public float ThunderEnv, ThunderPan;
            public double ThunderTimer = 6.5;
            public double DropTimer = 0.25;
            public float DropFreq = 780f, DropEnv, DropPan;
            public double DropPhase;
            public double Drop2Timer = 0.55;
            public float Drop2Freq = 1120f, Drop2Env, Drop2Pan;
            public double Drop2Phase;
            public double BubbleTimer = 0.8;
            public float BubbleFreq = 260f, BubbleEnv, BubblePan;
            public double BubblePhase;
            public float WindBand, WindLp, WindFreqCur = 260f;
            public double BowlTimer = 0.4;
            public double OwlTimer = 11.0;
            public float OwlEnv, OwlFreq = 370f;
            public double OwlPhase;

            public float NextNoise()
            {
                uint x = Rng;
                x ^= x << 13;
                x ^= x >> 17;
                x ^= x << 5;
                Rng = x;
                return (float)(x & 0xFFFF) / 32768.0f - 1.0f;
            }

            public float NextRand01()
            {
                uint x = Rng;
                x ^= x << 13;
                x ^= x >> 17;
                x ^= x << 5;
                Rng = x;
                return (float)(x & 0xFFFF) / 65536.0f;
            }
        }

        // Богатые джазовые и эмбиентные прогрессии (maj9, add9, m9, sus2, lydian, hirajoshi)
        private static readonly float[][] ChordsAurora = {
            // Fmaj9 -> G6 -> Em9 -> Am9 (мечтательное лидийское сияние)
            new float[] { 174.61f, 220.00f, 261.63f, 329.63f, 392.00f },
            new float[] { 196.00f, 246.94f, 293.66f, 329.63f, 392.00f },
            new float[] { 164.81f, 246.94f, 293.66f, 369.99f, 392.00f },
            new float[] { 130.81f, 196.00f, 246.94f, 293.66f, 329.63f }
        };
        private static readonly float[][] ChordsLofi = {
            // Dm9 -> G13 -> Cmaj9 -> Am9 (тёплый бархатный lo-fi)
            new float[] { 146.83f, 174.61f, 220.00f, 261.63f, 329.63f },
            new float[] { 123.47f, 174.61f, 220.00f, 246.94f, 329.63f },
            new float[] { 130.81f, 196.00f, 246.94f, 293.66f, 329.63f },
            new float[] { 110.00f, 164.81f, 196.00f, 246.94f, 261.63f }
        };
        private static readonly float[][] ChordsSpace = {
            // Глубокий минорный космос (Cm9 -> Abmaj9 -> Fm9 -> Gsus4)
            new float[] { 65.41f, 130.81f, 196.00f, 233.08f, 293.66f },
            new float[] { 51.91f, 103.83f, 155.56f, 207.65f, 261.63f },
            new float[] { 87.31f, 130.81f, 174.61f, 207.65f, 261.63f },
            new float[] { 98.00f, 146.83f, 196.00f, 261.63f, 293.66f }
        };
        private static readonly float[][] ChordsSakura = {
            // Нежная японская гармония (Em add9 -> Cmaj7 -> Dsus2 -> Bm7)
            new float[] { 164.81f, 196.00f, 246.94f, 293.66f, 369.99f },
            new float[] { 130.81f, 196.00f, 246.94f, 329.63f, 392.00f },
            new float[] { 146.83f, 220.00f, 246.94f, 329.63f, 369.99f },
            new float[] { 123.47f, 185.00f, 220.00f, 293.66f, 369.99f }
        };
        private static readonly float[][] ChordsAutumn = {
            // Тёплый золотой вечер (Dm9 -> Bbmaj9 -> Fmaj9 -> C6/9)
            new float[] { 146.83f, 174.61f, 220.00f, 261.63f, 329.63f },
            new float[] { 116.54f, 174.61f, 220.00f, 261.63f, 293.66f },
            new float[] { 174.61f, 220.00f, 261.63f, 329.63f, 392.00f },
            new float[] { 130.81f, 196.00f, 220.00f, 293.66f, 329.63f }
        };
        private static readonly float[][] ChordsSynth = {
            // Мечтательный ретро-синтвейв (Am9 -> Fmaj9 -> Cmaj9 -> G6)
            new float[] { 110.00f, 164.81f, 196.00f, 246.94f, 261.63f },
            new float[] { 87.31f, 130.81f, 174.61f, 220.00f, 261.63f },
            new float[] { 130.81f, 196.00f, 246.94f, 293.66f, 329.63f },
            new float[] { 98.00f, 146.83f, 196.00f, 246.94f, 293.66f }
        };
        private static readonly float[] SynthBass = { 55.00f, 43.65f, 65.41f, 49.00f };
        private static readonly float[] CyberBass = { 55.00f, 55.00f, 49.00f, 43.65f };
        private static readonly float[] PentaChimes = { 523.25f, 587.33f, 659.25f, 739.99f, 783.99f, 987.77f, 1046.50f };
        private static readonly float[] ScaleSakura = { 293.66f, 329.63f, 369.99f, 440.00f, 493.88f, 587.33f, 659.25f, 739.99f, 880.00f };
        private static readonly float[] ScaleKalimba = { 261.63f, 293.66f, 329.63f, 392.00f, 440.00f, 523.25f, 587.33f, 659.25f };
        private static readonly float[] ScaleCyber = { 220.00f, 261.63f, 293.66f, 329.63f, 392.00f, 440.00f, 523.25f };
        private static readonly int[] HarpPattern = { 0, 1, 2, 3, 4, 3, 2, 1, 0, 2, 4, 3, 2, 4, 3, 1 };
        private static readonly int[] SakuraMelody = { 2, 4, 5, 4, 2, 1, 2, 5, 6, 5, 4, 2, 0, 2, 4, 3 };
        private static readonly int[] KalimbaMelody = { 0, 2, 4, 5, 4, 2, 3, 1, 0, 2, 5, 6, 5, 4, 2, 3 };
        private static readonly int[] SynthArp = { 0, 2, 4, 2, 1, 3, 4, 3 };
        private static readonly int[] AutumnNotes = { 4, 2, 3, 1, 4, 0, 2, 3 };
        // Мастеринг-баланс громкости (чтобы все 20 треков звучали одинаково чисто и мягко)
        private static readonly float[] TrackGain = {
            0.70f, 0.42f, 0.95f, 0.50f, 1.12f,
            0.85f, 0.44f, 0.40f, 1.55f, 0.46f,
            0.85f, 2.15f, 1.12f, 0.48f, 1.30f,
            0.72f, 1.22f, 0.82f, 0.92f, 0.72f
        };

        // Timbre: 0=FeltPiano, 1=Kalimba, 2=Harp, 3=Chime/Celeste, 4=SakuraKoto, 5=SynthPluck, 6=SingingBowl
        private static void TriggerVoice(SynthState st, float freq, float amp, float pan, int timbre, float decayPerSec)
        {
            int vi = st.VNext;
            st.VNext = (st.VNext + 1) & (SynthState.MaxVoices - 1);
            if (pan < -0.95f) pan = -0.95f;
            if (pan > 0.95f) pan = 0.95f;
            double ang = (pan + 1.0) * 0.25 * Math.PI;
            st.VPanL[vi] = (float)Math.Cos(ang);
            st.VPanR[vi] = (float)Math.Sin(ang);
            // Для кото/сакуры делаем едва заметный мягкий «слайд» в ноту
            st.VTargetFreq[vi] = freq;
            st.VFreq[vi] = (timbre == 4) ? (freq * 0.988f) : freq;
            st.VPh[vi] = 0.0;
            st.VPh2[vi] = 0.0;
            st.VAmp[vi] = amp;
            st.VEnv[vi] = 0.0f;
            st.VAge[vi] = 0.0f;
            st.VTimbre[vi] = timbre;
            st.VStage[vi] = 1;
            float attMs = (timbre == 6) ? 38f : (timbre == 3 ? 6f : (timbre == 0 ? 10f : (timbre == 5 ? 5f : 7f)));
            st.VAtt[vi] = 1.0f / (SampleRate * attMs * 0.001f);
            st.VDec[vi] = (float)Math.Exp(-decayPerSec / SampleRate);
        }

        private static float ProcessComb(float[] buf, ref int idx, ref float filterStore, float input, float fb, float damp)
        {
            float output = buf[idx];
            filterStore = output * (1.0f - damp) + filterStore * damp;
            buf[idx] = input + filterStore * fb;
            idx++;
            if (idx >= buf.Length) idx = 0;
            return output;
        }

        private static float ProcessAllpass(float[] buf, ref int idx, float input)
        {
            float bufOut = buf[idx];
            float output = -input + bufOut;
            buf[idx] = input + bufOut * 0.5f;
            idx++;
            if (idx >= buf.Length) idx = 0;
            return output;
        }

        private static void UpdatePadChords(SynthState st, float[][] chords, double segSec, double invSr, float morphRate)
        {
            st.PadChordTime += invSr;
            if (st.PadChordTime >= segSec)
            {
                st.PadChordTime -= segSec;
                st.PadChordIdx = (st.PadChordIdx + 1) % chords.Length;
            }
            float[] target = chords[st.PadChordIdx];
            for (int j = 0; j < 5; j++)
            {
                st.PadFreq[j] += (target[j] - st.PadFreq[j]) * morphRate;
            }
        }

        private static void FillBuffer(short[] pcm, SynthState st)
        {
            const double twoPi = Math.PI * 2.0;
            const double invSr = 1.0 / SampleRate;
            int reqMode = _mode;
            if (st.ActiveMode < 0)
            {
                st.ActiveMode = reqMode;
                st.LastMode = reqMode;
                st.ModeGain = 1.0f;
                st.PluckTimer = 0.08;
                st.PluckStep = 0;
                st.PadChordIdx = 0;
                st.PadChordTime = 0;
            }
            float targetVol = _playing ? _targetVol : 0.0f;

            for (int i = 0; i < BufferFrames; i++)
            {
                // Плавный кроссфейд при переключении трека (без щелчков!)
                if (reqMode != st.ActiveMode)
                {
                    st.ModeGain -= 0.00055f;
                    if (st.ModeGain <= 0.0f)
                    {
                        st.ModeGain = 0.0f;
                        st.ActiveMode = reqMode;
                        st.LastMode = reqMode;
                        st.PluckTimer = 0.06;
                        st.PluckStep = 0;
                        st.PadChordIdx = 0;
                        st.PadChordTime = 0;
                        st.BowlTimer = 0.25;
                        st.ThunderTimer = 5.5;
                        st.OwlTimer = 7.0;
                        for (int vv = 0; vv < SynthState.MaxVoices; vv++) st.VStage[vv] = 0;
                    }
                }
                else if (st.ModeGain < 1.0f)
                {
                    st.ModeGain += 0.00045f;
                    if (st.ModeGain > 1.0f) st.ModeGain = 1.0f;
                }

                int mode = st.ActiveMode;
                double t = st.Sample * invSr;
                st.Sample++;
                st.CurGain += (targetVol - st.CurGain) * 0.00038f;

                // Мягкий 3-полюсный розовый и глубокий бархатный коричневый шум (независимое стерео)
                float nL = st.NextNoise();
                float nR = st.NextNoise();
                st.P0L = 0.99765f * st.P0L + nL * 0.0990460f;
                st.P1L = 0.96300f * st.P1L + nL * 0.2965164f;
                st.P2L = 0.57000f * st.P2L + nL * 1.0526913f;
                st.PinkL = (st.P0L + st.P1L + st.P2L + nL * 0.1848f) * 0.18f;
                st.P0R = 0.99765f * st.P0R + nR * 0.0990460f;
                st.P1R = 0.96300f * st.P1R + nR * 0.2965164f;
                st.P2R = 0.57000f * st.P2R + nR * 1.0526913f;
                st.PinkR = (st.P0R + st.P1R + st.P2R + nR * 0.1848f) * 0.18f;
                st.BrownL = (st.BrownL + 0.02f * nL) / 1.02f;
                st.BrownR = (st.BrownR + 0.02f * nR) / 1.02f;
                st.AirL += (st.PinkL - st.AirL) * 0.28f;
                st.AirR += (st.PinkR - st.AirR) * 0.28f;

                float outL = 0f, outR = 0f;
                float cutoff = 0.22f;
                float revMix = 0.38f;
                float revFb = 0.84f;
                float revDamp = 0.42f;
                float dlyMix = 0.14f;
                float dlyFb = 0.32f;

                if (mode == 0)
                {
                    // 0. Аврора — лидийское сияние + воздушные колокольчики-пятерки
                    UpdatePadChords(st, ChordsAurora, 7.5, invSr, 0.00018f);
                    float sl = 0f, sr = 0f;
                    for (int j = 0; j < 5; j++)
                    {
                        float f = st.PadFreq[j];
                        double det = 0.0022 + 0.0006 * j;
                        st.PadPhL[j] += twoPi * f * (1.0 - det) * invSr;
                        st.PadPhR[j] += twoPi * f * (1.0 + det) * invSr;
                        st.PadPhC[j] += twoPi * f * invSr;
                        float w = 0.16f / (1f + 0.18f * j);
                        float lfo = 0.82f + 0.18f * (float)Math.Sin(t * (0.19 + j * 0.05) + j * 1.3);
                        float sL = (float)(Math.Sin(st.PadPhL[j]) + 0.16 * Math.Sin(st.PadPhL[j] * 2.0));
                        float sR = (float)(Math.Sin(st.PadPhR[j]) + 0.16 * Math.Sin(st.PadPhR[j] * 2.0));
                        float sC = (float)Math.Sin(st.PadPhC[j]);
                        sl += (sL * 0.72f + sC * 0.28f) * w * lfo;
                        sr += (sR * 0.72f + sC * 0.28f) * w * lfo;
                    }
                    st.PluckTimer -= invSr;
                    if (st.PluckTimer <= 0)
                    {
                        st.PluckTimer = 1.8 + st.NextRand01() * 2.2;
                        int idx = (st.PluckStep++) % 5;
                        float bf = ChordsAurora[st.PadChordIdx][idx] * (st.NextRand01() > 0.45f ? 4.0f : 2.0f);
                        TriggerVoice(st, bf, 0.075f, st.NextNoise() * 0.75f, 3, 0.75f);
                    }
                    outL = sl; outR = sr;
                    cutoff = 0.20f + 0.06f * (float)Math.Sin(t * 0.14);
                    revMix = 0.52f; revFb = 0.89f; revDamp = 0.36f; dlyMix = 0.18f; dlyFb = 0.38f;
                }
                else if (mode == 1)
                {
                    // 1. Ночной дождь — мягкий бархатный ливень + стеклянные капли за окном
                    float gust = 0.84f + 0.16f * (float)Math.Sin(t * 0.17) * (float)Math.Cos(t * 0.07);
                    float hissL = st.PinkL * 1.15f + st.AirL * 0.45f + st.BrownL * 0.85f;
                    float hissR = st.PinkR * 1.15f + st.AirR * 0.45f + st.BrownR * 0.85f;
                    outL = hissL * gust;
                    outR = hissR * gust;
                    st.DropTimer -= invSr;
                    if (st.DropTimer <= 0)
                    {
                        st.DropTimer = 0.08 + st.NextRand01() * 0.28;
                        st.DropFreq = 520f + st.NextRand01() * 1100f;
                        st.DropEnv = 0.028f + st.NextRand01() * 0.035f;
                        st.DropPan = st.NextNoise() * 0.85f;
                        st.DropPhase = 0;
                    }
                    if (st.DropEnv > 0.0004f)
                    {
                        float df = st.DropFreq * (1.0f + st.DropEnv * 2.5f);
                        st.DropPhase += twoPi * df * invSr;
                        float d = (float)Math.Sin(st.DropPhase) * st.DropEnv;
                        outL += d * (0.5f - 0.4f * st.DropPan);
                        outR += d * (0.5f + 0.4f * st.DropPan);
                        st.DropEnv *= 0.9945f;
                    }
                    st.Drop2Timer -= invSr;
                    if (st.Drop2Timer <= 0)
                    {
                        st.Drop2Timer = 0.14 + st.NextRand01() * 0.36;
                        st.Drop2Freq = 780f + st.NextRand01() * 1250f;
                        st.Drop2Env = 0.022f + st.NextRand01() * 0.028f;
                        st.Drop2Pan = st.NextNoise() * 0.85f;
                        st.Drop2Phase = 0;
                    }
                    if (st.Drop2Env > 0.0004f)
                    {
                        st.Drop2Phase += twoPi * st.Drop2Freq * invSr;
                        float d2 = (float)Math.Sin(st.Drop2Phase) * st.Drop2Env;
                        outL += d2 * (0.5f - 0.4f * st.Drop2Pan);
                        outR += d2 * (0.5f + 0.4f * st.Drop2Pan);
                        st.Drop2Env *= 0.9935f;
                    }
                    cutoff = 0.28f; revMix = 0.24f; revFb = 0.78f; revDamp = 0.48f; dlyMix = 0.0f;
                }
                else if (mode == 2)
                {
                    // 2. Камин — глубокий уютный огонь + объёмные потрескивания поленьев
                    float roar = 0.80f + 0.20f * (float)Math.Sin(t * 0.47 + 0.4 * Math.Sin(t * 0.19));
                    outL = st.BrownL * 2.25f * roar + st.PinkL * 0.16f * roar;
                    outR = st.BrownR * 2.25f * roar + st.PinkR * 0.16f * roar;
                    if (st.NextRand01() < 0.00055f)
                    {
                        st.CrackEnv = 0.22f + st.NextRand01() * 0.38f;
                        st.CrackPan = st.NextNoise() * 0.7f;
                    }
                    if (st.CrackEnv > 0.0006f)
                    {
                        float cr = nL * st.CrackEnv;
                        outL += cr * (0.55f - 0.38f * st.CrackPan);
                        outR += cr * (0.55f + 0.38f * st.CrackPan);
                        st.CrackEnv *= 0.986f;
                    }
                    if (st.NextRand01() < 0.00028f)
                    {
                        st.Crack2Env = 0.16f + st.NextRand01() * 0.28f;
                        st.Crack2Pan = st.NextNoise() * 0.75f;
                    }
                    if (st.Crack2Env > 0.0006f)
                    {
                        float cr2 = (nR * 0.7f + st.PinkR * 1.4f) * st.Crack2Env;
                        outL += cr2 * (0.55f - 0.38f * st.Crack2Pan);
                        outR += cr2 * (0.55f + 0.38f * st.Crack2Pan);
                        st.Crack2Env *= 0.992f;
                    }
                    cutoff = 0.22f; revMix = 0.20f; revFb = 0.72f; revDamp = 0.55f; dlyMix = 0.0f;
                }
                else if (mode == 3)
                {
                    // 3. Океан — широкие живые прибои (асимметричный накат и мягкий откат пены)
                    double phL = (t * 0.105) % 1.0;
                    double phR = (t * 0.105 + 0.11) % 1.0;
                    float wL = (float)Math.Pow(Math.Sin(phL * Math.PI), 2.4);
                    float wR = (float)Math.Pow(Math.Sin(phR * Math.PI), 2.4);
                    float foamL = (float)Math.Pow(Math.Sin(Math.Min(1.0, phL * 1.15) * Math.PI), 5.0);
                    float foamR = (float)Math.Pow(Math.Sin(Math.Min(1.0, phR * 1.15) * Math.PI), 5.0);
                    outL = st.BrownL * (1.2f + 1.6f * wL) + st.PinkL * (0.28f + 1.35f * foamL);
                    outR = st.BrownR * (1.2f + 1.6f * wR) + st.PinkR * (0.28f + 1.35f * foamR);
                    cutoff = 0.09f + 0.22f * ((wL + wR) * 0.5f);
                    revMix = 0.34f; revFb = 0.84f; revDamp = 0.46f; dlyMix = 0.0f;
                }
                else if (mode == 4)
                {
                    // 4. Lo-Fi пианино — мягкое войлочное пианино + тёплая кассета + деликатный винил
                    UpdatePadChords(st, ChordsLofi, 5.2, invSr, 0.00035f);
                    float wow = 1.0f + 0.0018f * (float)Math.Sin(t * 0.92);
                    float sl = 0f, sr = 0f;
                    for (int j = 0; j < 4; j++)
                    {
                        float f = st.PadFreq[j] * wow;
                        st.PadPhL[j] += twoPi * f * 0.9985 * invSr;
                        st.PadPhR[j] += twoPi * f * 1.0015 * invSr;
                        sl += (float)Math.Sin(st.PadPhL[j]) * 0.055f;
                        sr += (float)Math.Sin(st.PadPhR[j]) * 0.055f;
                    }
                    st.PluckTimer -= invSr;
                    if (st.PluckTimer <= 0)
                    {
                        int step = st.PluckStep++;
                        float[] ch = ChordsLofi[st.PadChordIdx];
                        if (step % 4 == 0)
                        {
                            TriggerVoice(st, ch[0] * 0.5f, 0.14f, -0.35f, 0, 0.65f);
                            TriggerVoice(st, ch[2], 0.11f, -0.10f, 0, 0.72f);
                            TriggerVoice(st, ch[3], 0.10f, 0.18f, 0, 0.78f);
                            TriggerVoice(st, ch[4], 0.095f, 0.36f, 0, 0.85f);
                            st.PluckTimer = 1.3;
                        }
                        else
                        {
                            int ni = (step + st.PadChordIdx) % 5;
                            float nf = ch[ni] * (step % 3 == 0 ? 2.0f : 1.0f);
                            TriggerVoice(st, nf * wow, 0.105f, (ni - 2) * 0.25f, 0, 1.05f);
                            st.PluckTimer = (step % 2 == 0) ? 1.15 : 0.95;
                        }
                    }
                    if (st.NextRand01() < 0.00035f) st.PopEnv = 0.045f + st.NextRand01() * 0.045f;
                    float pop = 0f;
                    if (st.PopEnv > 0.0005f) { pop = nL * st.PopEnv; st.PopEnv *= 0.93f; }
                    outL = sl + st.PinkL * 0.10f + pop;
                    outR = sr + st.PinkR * 0.10f + pop * 0.6f;
                    cutoff = 0.17f; revMix = 0.44f; revFb = 0.85f; revDamp = 0.50f; dlyMix = 0.14f; dlyFb = 0.28f;
                }
                else if (mode == 5)
                {
                    // 5. Ночной лес — шелест листвы + мягкие далёкие сверчки + редкая сова вдали
                    float breeze = 0.48f + 0.52f * (float)Math.Sin(t * 0.22 + 0.4 * Math.Sin(t * 0.09));
                    outL = st.PinkL * 0.68f * breeze + st.BrownL * 0.45f;
                    outR = st.PinkR * 0.68f * breeze + st.BrownR * 0.45f;
                    double c1 = (t * 0.82) % 1.0;
                    float g1 = (c1 < 0.24) ? (float)Math.Sin(c1 / 0.24 * Math.PI) : 0f;
                    float p1 = 0.5f + 0.5f * (float)Math.Sin(t * 34.0);
                    float cr1 = (float)Math.Sin(twoPi * 2650.0 * t) * g1 * p1 * 0.011f;
                    double c2 = (t * 0.67 + 0.45) % 1.0;
                    float g2 = (c2 < 0.20) ? (float)Math.Sin(c2 / 0.20 * Math.PI) : 0f;
                    float p2 = 0.5f + 0.5f * (float)Math.Sin(t * 29.0);
                    float cr2 = (float)Math.Sin(twoPi * 2980.0 * t) * g2 * p2 * 0.008f;
                    outL += cr1 * 0.85f + cr2 * 0.25f;
                    outR += cr1 * 0.25f + cr2 * 0.85f;
                    st.OwlTimer -= invSr;
                    if (st.OwlTimer <= 0)
                    {
                        st.OwlTimer = 11.0 + st.NextRand01() * 10.0;
                        st.OwlEnv = 0.048f;
                        st.OwlFreq = 355f + st.NextRand01() * 45f;
                        st.OwlPhase = 0;
                    }
                    if (st.OwlEnv > 0.0004f)
                    {
                        st.OwlPhase += twoPi * (st.OwlFreq * (1.0f - 0.04f * (float)Math.Sin(t * 2.5))) * invSr;
                        float ow = (float)Math.Sin(st.OwlPhase) * st.OwlEnv;
                        outL += ow * 0.65f; outR += ow * 0.35f;
                        st.OwlEnv *= 0.99990f;
                    }
                    cutoff = 0.24f; revMix = 0.42f; revFb = 0.86f; revDamp = 0.46f; dlyMix = 0.08f; dlyFb = 0.25f;
                }
                else if (mode == 6)
                {
                    // 6. Зимний ветер — мягкая метель + плавный кристальный свист + редкий иней
                    float gL = 0.32f + 0.68f * (float)Math.Pow(0.5 + 0.5 * Math.Sin(t * 0.27), 1.8);
                    float gR = 0.32f + 0.68f * (float)Math.Pow(0.5 + 0.5 * Math.Sin(t * 0.27 + 0.7), 1.8);
                    float tgtF = 240f + 160f * (float)Math.Sin(t * 0.23) + 70f * (float)Math.Cos(t * 0.41);
                    st.WindFreqCur += (tgtF - st.WindFreqCur) * 0.0003f;
                    st.WindLp += (st.PinkL - st.WindLp) * 0.08f;
                    st.WindBand = st.WindBand * 0.996f + st.PinkR * 0.04f;
                    float howl = (float)Math.Sin(twoPi * st.WindFreqCur * t) * 0.014f * gL;
                    outL = (st.PinkL * 1.15f + st.BrownL * 0.8f) * gL + howl;
                    outR = (st.PinkR * 1.15f + st.BrownR * 0.8f) * gR + howl * 0.7f;
                    st.PluckTimer -= invSr;
                    if (st.PluckTimer <= 0)
                    {
                        st.PluckTimer = 2.6 + st.NextRand01() * 3.0;
                        float cf = PentaChimes[(st.PluckStep++) % PentaChimes.Length];
                        TriggerVoice(st, cf, 0.036f, st.NextNoise() * 0.8f, 3, 0.85f);
                    }
                    cutoff = 0.11f + 0.14f * ((gL + gR) * 0.5f);
                    revMix = 0.48f; revFb = 0.89f; revDamp = 0.38f; dlyMix = 0.12f; dlyFb = 0.32f;
                }
                else if (mode == 7)
                {
                    // 7. Глубокий космос — бескрайний бархатный дрон + мерцающие созвездия
                    UpdatePadChords(st, ChordsSpace, 11.0, invSr, 0.00011f);
                    float sl = 0f, sr = 0f;
                    for (int j = 0; j < 5; j++)
                    {
                        float f = st.PadFreq[j];
                        double det = 0.0038 + 0.0008 * j;
                        st.PadPhL[j] += twoPi * f * (1.0 - det) * invSr;
                        st.PadPhR[j] += twoPi * f * (1.0 + det) * invSr;
                        float breath = 0.72f + 0.28f * (float)Math.Sin(t * (0.11 + j * 0.03) + j * 2.1);
                        float w = 0.18f / (1f + 0.15f * j);
                        sl += (float)(Math.Sin(st.PadPhL[j]) + 0.22 * Math.Sin(st.PadPhL[j] * 2.0)) * w * breath;
                        sr += (float)(Math.Sin(st.PadPhR[j]) + 0.22 * Math.Sin(st.PadPhR[j] * 2.0)) * w * breath;
                    }
                    st.PluckTimer -= invSr;
                    if (st.PluckTimer <= 0)
                    {
                        st.PluckTimer = 3.2 + st.NextRand01() * 3.5;
                        float sf = ChordsSpace[st.PadChordIdx][2 + (st.PluckStep++ % 3)] * 4.0f;
                        TriggerVoice(st, sf, 0.048f, st.NextNoise() * 0.85f, 3, 0.42f);
                    }
                    outL = sl + st.BrownL * 0.35f;
                    outR = sr + st.BrownR * 0.35f;
                    cutoff = 0.12f + 0.05f * (float)Math.Sin(t * 0.09);
                    revMix = 0.62f; revFb = 0.92f; revDamp = 0.32f; dlyMix = 0.20f; dlyFb = 0.44f;
                }
                else if (mode == 8)
                {
                    // 8. Калимба — тёплое деревянное пианино с живой мелодией
                    UpdatePadChords(st, ChordsAurora, 6.0, invSr, 0.00028f);
                    st.PadPhL[0] += twoPi * (st.PadFreq[0] * 0.5f) * invSr;
                    st.PadPhR[0] += twoPi * (st.PadFreq[2] * 0.5f) * invSr;
                    outL = (float)Math.Sin(st.PadPhL[0]) * 0.055f;
                    outR = (float)Math.Sin(st.PadPhR[0]) * 0.050f;
                    st.PluckTimer -= invSr;
                    if (st.PluckTimer <= 0)
                    {
                        int mIdx = KalimbaMelody[(st.PluckStep++) % KalimbaMelody.Length];
                        float f = ScaleKalimba[mIdx];
                        float pan = (mIdx - 3.5f) * 0.20f;
                        TriggerVoice(st, f, 0.175f, pan, 1, 1.45f);
                        if (st.PluckStep % 8 == 0) TriggerVoice(st, f * 0.5f, 0.11f, -pan * 0.5f, 1, 1.15f);
                        st.PluckTimer = (st.PluckStep % 4 == 0) ? 0.85 : 0.46;
                    }
                    cutoff = 0.30f; revMix = 0.42f; revFb = 0.84f; revDamp = 0.42f; dlyMix = 0.20f; dlyFb = 0.34f;
                }
                else if (mode == 9)
                {
                    // 9. Гроза вдали — густой дождь + объёмные раскаты грома
                    float rainMod = 0.86f + 0.14f * (float)Math.Sin(t * 0.19);
                    outL = st.PinkL * 1.15f * rainMod + st.BrownL * 0.9f;
                    outR = st.PinkR * 1.15f * rainMod + st.BrownR * 0.9f;
                    st.DropTimer -= invSr;
                    if (st.DropTimer <= 0)
                    {
                        st.DropTimer = 0.07 + st.NextRand01() * 0.22;
                        st.DropFreq = 540f + st.NextRand01() * 980f;
                        st.DropEnv = 0.025f + st.NextRand01() * 0.03f;
                        st.DropPan = st.NextNoise() * 0.85f;
                        st.DropPhase = 0;
                    }
                    if (st.DropEnv > 0.0004f)
                    {
                        st.DropPhase += twoPi * st.DropFreq * invSr;
                        float d = (float)Math.Sin(st.DropPhase) * st.DropEnv;
                        outL += d * (0.5f - 0.4f * st.DropPan);
                        outR += d * (0.5f + 0.4f * st.DropPan);
                        st.DropEnv *= 0.994f;
                    }
                    st.ThunderTimer -= invSr;
                    if (st.ThunderTimer <= 0)
                    {
                        st.ThunderTimer = 7.5 + st.NextRand01() * 10.0;
                        st.ThunderEnv = 0.95f;
                        st.ThunderPan = st.NextNoise() * 0.7f;
                    }
                    if (st.ThunderEnv > 0.001f)
                    {
                        float swell = 0.75f + 0.25f * (float)Math.Sin(t * 5.2 + Math.Sin(t * 2.1));
                        float rumL = (st.BrownL * 2.6f + st.PinkL * 0.25f) * st.ThunderEnv * swell;
                        float rumR = (st.BrownR * 2.6f + st.PinkR * 0.25f) * st.ThunderEnv * swell;
                        outL += rumL * (0.65f - 0.30f * st.ThunderPan);
                        outR += rumR * (0.65f + 0.30f * st.ThunderPan);
                        st.ThunderEnv *= 0.999935f;
                    }
                    cutoff = 0.20f; revMix = 0.36f; revFb = 0.87f; revDamp = 0.50f; dlyMix = 0.0f;
                }
                else if (mode == 10)
                {
                    // 10. Синтвейв — бархатный чиллвейв: тёплый пэд + пульсирующий бас + ретро-арпеджио
                    UpdatePadChords(st, ChordsSynth, 4.8, invSr, 0.00045f);
                    float beat = (float)((t * 1.65) % 1.0);
                    float sidechain = 0.55f + 0.45f * (1.0f - (float)Math.Exp(-beat * 5.5));
                    float bf = SynthBass[st.PadChordIdx];
                    st.PadPhC[0] += twoPi * bf * invSr;
                    st.PadPhC[1] += twoPi * bf * 2.0 * invSr;
                    float bassEnv = 0.45f + 0.55f * (float)Math.Exp(-beat * 3.8);
                    float bass = (float)(Math.Sin(st.PadPhC[0]) * 0.28 + Math.Sin(st.PadPhC[1]) * 0.11) * bassEnv;
                    float sl = 0f, sr = 0f;
                    for (int j = 0; j < 4; j++)
                    {
                        float f = st.PadFreq[j];
                        st.PadPhL[j] += twoPi * f * 0.9965 * invSr;
                        st.PadPhR[j] += twoPi * f * 1.0035 * invSr;
                        sl += (float)(Math.Sin(st.PadPhL[j]) + 0.18 * Math.Sin(st.PadPhL[j] * 2.0)) * 0.085f;
                        sr += (float)(Math.Sin(st.PadPhR[j]) + 0.18 * Math.Sin(st.PadPhR[j] * 2.0)) * 0.085f;
                    }
                    st.PluckTimer -= invSr;
                    if (st.PluckTimer <= 0)
                    {
                        st.PluckTimer = 0.302;
                        int ai = SynthArp[(st.PluckStep++) % SynthArp.Length];
                        float af = ChordsSynth[st.PadChordIdx][ai] * 2.0f;
                        TriggerVoice(st, af, 0.092f, (ai - 2) * 0.30f, 5, 3.2f);
                    }
                    outL = bass + sl * sidechain;
                    outR = bass + sr * sidechain;
                    cutoff = 0.22f + 0.08f * (float)Math.Sin(t * 0.25);
                    revMix = 0.48f; revFb = 0.87f; revDamp = 0.38f; dlyMix = 0.24f; dlyFb = 0.42f;
                }
                else if (mode == 11)
                {
                    // 11. Перезвон — нежные стеклянные и бамбуковые колокольчики на ветерке
                    float breeze = 0.45f + 0.55f * (float)Math.Sin(t * 0.23);
                    outL = st.PinkL * 0.14f * breeze;
                    outR = st.PinkR * 0.14f * breeze;
                    st.PluckTimer -= invSr;
                    if (st.PluckTimer <= 0)
                    {
                        int ni = (int)(st.NextRand01() * PentaChimes.Length);
                        if (ni >= PentaChimes.Length) ni = PentaChimes.Length - 1;
                        TriggerVoice(st, PentaChimes[ni], 0.082f + st.NextRand01() * 0.045f, st.NextNoise() * 0.85f, 3, 0.65f);
                        st.PluckTimer = 0.65 + st.NextRand01() * 1.5;
                    }
                    cutoff = 0.38f; revMix = 0.56f; revFb = 0.90f; revDamp = 0.32f; dlyMix = 0.22f; dlyFb = 0.40f;
                }
                else if (mode == 12)
                {
                    // 12. Уютное кафе — тёплый джазовый родес + мягкий шум зала
                    UpdatePadChords(st, ChordsLofi, 4.6, invSr, 0.00038f);
                    float sl = 0f, sr = 0f;
                    for (int j = 0; j < 5; j++)
                    {
                        float f = st.PadFreq[j];
                        st.PadPhL[j] += twoPi * f * 0.9988 * invSr;
                        st.PadPhR[j] += twoPi * f * 1.0012 * invSr;
                        float trem = 0.86f + 0.14f * (float)Math.Sin(t * 2.4 + j * 0.4);
                        sl += (float)Math.Sin(st.PadPhL[j]) * 0.052f * trem;
                        sr += (float)Math.Sin(st.PadPhR[j]) * 0.052f * trem;
                    }
                    st.PluckTimer -= invSr;
                    if (st.PluckTimer <= 0)
                    {
                        float[] ch = ChordsLofi[st.PadChordIdx];
                        int ni = (st.PluckStep++) % ch.Length;
                        TriggerVoice(st, ch[ni] * (ni % 2 == 0 ? 2.0f : 1.0f), 0.095f, (ni - 2) * 0.25f, 0, 1.15f);
                        st.PluckTimer = 0.95 + st.NextRand01() * 0.65;
                    }
                    float murmur = 0.85f + 0.15f * (float)Math.Sin(t * 0.6);
                    outL = sl + st.PinkL * 0.34f * murmur + st.BrownL * 0.32f;
                    outR = sr + st.PinkR * 0.34f * murmur + st.BrownR * 0.32f;
                    cutoff = 0.16f; revMix = 0.34f; revFb = 0.80f; revDamp = 0.54f; dlyMix = 0.10f; dlyFb = 0.24f;
                }
                else if (mode == 13)
                {
                    // 13. Поющая чаша — глубокий 432 Гц резонанс с мягким биением и ударами
                    float f0 = 144.0f;
                    float swL = 0.72f + 0.28f * (float)Math.Sin(t * 0.33);
                    float swR = 0.72f + 0.28f * (float)Math.Sin(t * 0.33 + 0.55);
                    st.PadPhL[0] += twoPi * f0 * invSr;
                    st.PadPhR[0] += twoPi * (f0 + 0.45f) * invSr;
                    st.PadPhL[1] += twoPi * (f0 * 2.756f) * invSr;
                    st.PadPhR[1] += twoPi * (f0 * 2.756f + 0.8f) * invSr;
                    st.PadPhL[2] += twoPi * (f0 * 5.404f) * invSr;
                    st.PadPhR[2] += twoPi * (f0 * 5.404f + 1.1f) * invSr;
                    outL = (float)(Math.Sin(st.PadPhL[0]) * 0.26 + Math.Sin(st.PadPhL[1]) * 0.08 + Math.Sin(st.PadPhL[2]) * 0.025) * swL;
                    outR = (float)(Math.Sin(st.PadPhR[0]) * 0.26 + Math.Sin(st.PadPhR[1]) * 0.08 + Math.Sin(st.PadPhR[2]) * 0.025) * swR;
                    st.BowlTimer -= invSr;
                    if (st.BowlTimer <= 0)
                    {
                        st.BowlTimer = 7.5 + st.NextRand01() * 3.5;
                        TriggerVoice(st, f0 * (st.NextRand01() > 0.5f ? 1.0f : 1.5f), 0.16f, st.NextNoise() * 0.3f, 6, 0.28f);
                    }
                    cutoff = 0.24f; revMix = 0.58f; revFb = 0.92f; revDamp = 0.34f; dlyMix = 0.12f; dlyFb = 0.30f;
                }
                else if (mode == 14)
                {
                    // 14. Арфа — плавные романтичные арпеджио на концертной арфе
                    UpdatePadChords(st, ChordsAurora, 6.4, invSr, 0.00025f);
                    st.PadPhL[0] += twoPi * (st.PadFreq[0] * 0.5f) * invSr;
                    st.PadPhR[0] += twoPi * (st.PadFreq[1] * 0.5f) * invSr;
                    outL = (float)Math.Sin(st.PadPhL[0]) * 0.050f;
                    outR = (float)Math.Sin(st.PadPhR[0]) * 0.048f;
                    st.PluckTimer -= invSr;
                    if (st.PluckTimer <= 0)
                    {
                        int pi = HarpPattern[(st.PluckStep++) % HarpPattern.Length];
                        float[] ch = ChordsAurora[st.PadChordIdx];
                        float hf = ch[pi] * (pi >= 3 ? 2.0f : 1.0f);
                        TriggerVoice(st, hf, 0.135f, (pi - 2) * 0.32f, 2, 1.05f);
                        st.PluckTimer = (st.PluckStep % 8 == 0) ? 0.62 : 0.34;
                    }
                    cutoff = 0.32f; revMix = 0.52f; revFb = 0.88f; revDamp = 0.38f; dlyMix = 0.18f; dlyFb = 0.36f;
                }
                else if (mode == 15)
                {
                    // 15. Под водой — тёплая обволакивающая глубина + мягкие пузырьки
                    UpdatePadChords(st, ChordsSpace, 9.0, invSr, 0.00014f);
                    float sl = 0f, sr = 0f;
                    for (int j = 0; j < 4; j++)
                    {
                        float f = st.PadFreq[j];
                        st.PadPhL[j] += twoPi * f * 0.997 * invSr;
                        st.PadPhR[j] += twoPi * f * 1.003 * invSr;
                        sl += (float)Math.Sin(st.PadPhL[j]) * 0.09f;
                        sr += (float)Math.Sin(st.PadPhR[j]) * 0.09f;
                    }
                    st.BubbleTimer -= invSr;
                    if (st.BubbleTimer <= 0)
                    {
                        st.BubbleTimer = 0.35 + st.NextRand01() * 1.1;
                        st.BubbleFreq = 180f + st.NextRand01() * 340f;
                        st.BubbleEnv = 0.06f + st.NextRand01() * 0.045f;
                        st.BubblePan = st.NextNoise() * 0.8f;
                        st.BubblePhase = 0;
                    }
                    if (st.BubbleEnv > 0.0005f)
                    {
                        st.BubbleFreq *= 1.00045f;
                        st.BubblePhase += twoPi * st.BubbleFreq * invSr;
                        float bb = (float)Math.Sin(st.BubblePhase) * st.BubbleEnv;
                        outL += bb * (0.5f - 0.38f * st.BubblePan);
                        outR += bb * (0.5f + 0.38f * st.BubblePan);
                        st.BubbleEnv *= 0.9988f;
                    }
                    outL += sl + st.BrownL * 1.35f;
                    outR += sr + st.BrownR * 1.35f;
                    cutoff = 0.068f; revMix = 0.50f; revFb = 0.88f; revDamp = 0.58f; dlyMix = 0.14f; dlyFb = 0.34f;
                }
                else if (mode == 16)
                {
                    // 16. Тёплый винил — мягкая пластинка + ночные лаунж-аккорды
                    UpdatePadChords(st, ChordsLofi, 6.8, invSr, 0.00024f);
                    float wow = 1.0f + 0.0022f * (float)Math.Sin(t * 0.78);
                    float sl = 0f, sr = 0f;
                    for (int j = 0; j < 4; j++)
                    {
                        float f = st.PadFreq[j] * wow;
                        st.PadPhL[j] += twoPi * f * 0.9986 * invSr;
                        st.PadPhR[j] += twoPi * f * 1.0014 * invSr;
                        sl += (float)Math.Sin(st.PadPhL[j]) * 0.062f;
                        sr += (float)Math.Sin(st.PadPhR[j]) * 0.062f;
                    }
                    if (st.NextRand01() < 0.0009f)
                    {
                        st.CrackEnv = 0.055f + st.NextRand01() * 0.075f;
                        st.CrackPan = st.NextNoise() * 0.7f;
                    }
                    float cr = 0f;
                    if (st.CrackEnv > 0.0005f) { cr = nL * st.CrackEnv; st.CrackEnv *= 0.92f; }
                    outL = sl + st.PinkL * 0.14f + st.BrownL * 0.32f + cr * (0.55f - 0.35f * st.CrackPan);
                    outR = sr + st.PinkR * 0.14f + st.BrownR * 0.32f + cr * (0.55f + 0.35f * st.CrackPan);
                    cutoff = 0.15f; revMix = 0.38f; revFb = 0.82f; revDamp = 0.52f; dlyMix = 0.08f; dlyFb = 0.24f;
                }
                else if (mode == 17)
                {
                    // 17. Кибер-пульс — спокойный футуристичный эмбиент в стиле Blade Runner
                    UpdatePadChords(st, ChordsSpace, 6.4, invSr, 0.00032f);
                    float beat = (float)((t * 1.85) % 1.0);
                    float pulse = (float)Math.Exp(-beat * 5.0);
                    float bf = CyberBass[st.PadChordIdx];
                    st.PadPhC[0] += twoPi * bf * invSr;
                    st.PadPhC[1] += twoPi * bf * 2.0 * invSr;
                    float bass = (float)(Math.Sin(st.PadPhC[0]) * 0.26 + Math.Sin(st.PadPhC[1]) * 0.10) * (0.35f + 0.65f * pulse);
                    float sl = 0f, sr = 0f;
                    for (int j = 0; j < 4; j++)
                    {
                        float f = st.PadFreq[j] * 2.0f;
                        st.PadPhL[j] += twoPi * f * 0.996 * invSr;
                        st.PadPhR[j] += twoPi * f * 1.004 * invSr;
                        sl += (float)Math.Sin(st.PadPhL[j]) * 0.048f;
                        sr += (float)Math.Sin(st.PadPhR[j]) * 0.048f;
                    }
                    st.PluckTimer -= invSr;
                    if (st.PluckTimer <= 0)
                    {
                        int si = (st.PluckStep++) % ScaleCyber.Length;
                        TriggerVoice(st, ScaleCyber[si], 0.095f, (si - 3) * 0.26f, 5, 2.8f);
                        st.PluckTimer = (st.PluckStep % 3 == 0) ? 0.54 : 0.27;
                    }
                    outL = bass + sl; outR = bass + sr;
                    cutoff = 0.18f + 0.08f * pulse;
                    revMix = 0.50f; revFb = 0.88f; revDamp = 0.36f; dlyMix = 0.26f; dlyFb = 0.45f;
                }
                else if (mode == 18)
                {
                    // 18. Сакура — нежнейшее японское кото + колокольчики + тёплый ветерок
                    UpdatePadChords(st, ChordsSakura, 6.8, invSr, 0.00024f);
                    float sl = 0f, sr = 0f;
                    for (int j = 0; j < 5; j++)
                    {
                        float f = st.PadFreq[j];
                        st.PadPhL[j] += twoPi * f * 0.9982 * invSr;
                        st.PadPhR[j] += twoPi * f * 1.0018 * invSr;
                        float breath = 0.78f + 0.22f * (float)Math.Sin(t * 0.21 + j * 0.9);
                        float w = 0.10f / (1f + 0.18f * j);
                        sl += (float)Math.Sin(st.PadPhL[j]) * w * breath;
                        sr += (float)Math.Sin(st.PadPhR[j]) * w * breath;
                    }
                    st.PluckTimer -= invSr;
                    if (st.PluckTimer <= 0)
                    {
                        int stp = st.PluckStep++;
                        int mi = SakuraMelody[stp % SakuraMelody.Length];
                        float f = ScaleSakura[mi];
                        float pan = (mi - 4.0f) * 0.18f;
                        TriggerVoice(st, f, 0.145f, pan, 4, 0.95f);
                        if (stp % 4 == 0)
                            TriggerVoice(st, f * 2.0f, 0.055f, -pan, 3, 0.65f);
                        st.PluckTimer = (stp % 4 == 3) ? 1.45 : ((stp % 2 == 0) ? 0.68 : 0.88);
                    }
                    outL = sl + st.PinkL * 0.08f;
                    outR = sr + st.PinkR * 0.08f;
                    cutoff = 0.26f; revMix = 0.56f; revFb = 0.90f; revDamp = 0.36f; dlyMix = 0.22f; dlyFb = 0.38f;
                }
                else
                {
                    // 19. Осенний вечер — золотистые ностальгические пэды + редкие ноты фортепиано + шелест
                    UpdatePadChords(st, ChordsAutumn, 7.2, invSr, 0.00022f);
                    float sl = 0f, sr = 0f;
                    for (int j = 0; j < 5; j++)
                    {
                        float f = st.PadFreq[j];
                        st.PadPhL[j] += twoPi * f * 0.9978 * invSr;
                        st.PadPhR[j] += twoPi * f * 1.0022 * invSr;
                        float breath = 0.80f + 0.20f * (float)Math.Sin(t * 0.18 + j * 1.1);
                        float w = 0.135f / (1f + 0.16f * j);
                        sl += (float)(Math.Sin(st.PadPhL[j]) + 0.12 * Math.Sin(st.PadPhL[j] * 2.0)) * w * breath;
                        sr += (float)(Math.Sin(st.PadPhR[j]) + 0.12 * Math.Sin(st.PadPhR[j] * 2.0)) * w * breath;
                    }
                    st.PluckTimer -= invSr;
                    if (st.PluckTimer <= 0)
                    {
                        int ni = AutumnNotes[(st.PluckStep++) % AutumnNotes.Length];
                        float f = ChordsAutumn[st.PadChordIdx][ni] * (st.PluckStep % 2 == 0 ? 2.0f : 1.0f);
                        TriggerVoice(st, f, 0.115f, (ni - 2) * 0.28f, 0, 0.68f);
                        st.PluckTimer = 2.0 + st.NextRand01() * 1.5;
                    }
                    float rustle = 0.65f + 0.35f * (float)Math.Sin(t * 0.26);
                    outL = sl + st.PinkL * 0.16f * rustle;
                    outR = sr + st.PinkR * 0.16f * rustle;
                    cutoff = 0.19f; revMix = 0.50f; revFb = 0.88f; revDamp = 0.44f; dlyMix = 0.18f; dlyFb = 0.36f;
                }

                // Полифонический микс 8 голосов с разными тембрами, плавной атакой и стерео-панорамой
                float vL = 0f, vR = 0f;
                for (int v = 0; v < SynthState.MaxVoices; v++)
                {
                    int stage = st.VStage[v];
                    if (stage == 0) continue;
                    st.VAge[v] += (float)invSr;
                    if (stage == 1)
                    {
                        st.VEnv[v] += st.VAtt[v];
                        if (st.VEnv[v] >= 1.0f) { st.VEnv[v] = 1.0f; st.VStage[v] = 2; }
                    }
                    else
                    {
                        st.VEnv[v] *= st.VDec[v];
                        if (st.VEnv[v] < 0.0005f) { st.VStage[v] = 0; continue; }
                    }

                    // Плавное дотяжение частоты (для кото/сакуры)
                    float freq = st.VFreq[v];
                    float tf = st.VTargetFreq[v];
                    if (freq != tf) { freq += (tf - freq) * 0.0018f; st.VFreq[v] = freq; }
                    st.VPh[v] += twoPi * freq * invSr;
                    double ph = st.VPh[v];
                    float env = st.VEnv[v] * st.VAmp[v];
                    float sig = 0f;
                    int tm = st.VTimbre[v];
                    if (tm == 0)
                    {
                        // Felt Piano: мягкое тепло + деликатные 2-й и 3-й обертоны
                        float bright = (float)Math.Exp(-st.VAge[v] * 2.2);
                        sig = (float)(Math.Sin(ph) * 0.80 + Math.Sin(ph * 2.0) * 0.16 * bright + Math.Sin(ph * 3.0) * 0.05 * bright);
                    }
                    else if (tm == 1)
                    {
                        // Kalimba: тёплая деревянная пластинка + лёгкий высокий отзвук
                        float h = (float)Math.Exp(-st.VAge[v] * 14.0);
                        sig = (float)(Math.Sin(ph) * 0.86 + Math.Sin(ph * 5.42) * 0.09 * h);
                    }
                    else if (tm == 2)
                    {
                        // Concert Harp: богатый перелив струны с естественным затуханием верхних гармоник
                        float h2 = (float)Math.Exp(-st.VAge[v] * 1.8);
                        float h3 = (float)Math.Exp(-st.VAge[v] * 3.6);
                        sig = (float)(Math.Sin(ph) * 0.68 + Math.Sin(ph * 2.0) * 0.22 * h2 + Math.Sin(ph * 3.0) * 0.09 * h3 + Math.Sin(ph * 4.0) * 0.04 * h3);
                    }
                    else if (tm == 3)
                    {
                        // Crystal Chime / Celeste: прозрачный FM-колокольчик
                        st.VPh2[v] += twoPi * freq * 2.001 * invSr;
                        float mod = (float)Math.Sin(st.VPh2[v]) * 0.35f * (float)Math.Exp(-st.VAge[v] * 2.5);
                        sig = (float)(Math.Sin(ph + mod) * 0.78 + Math.Sin(ph * 3.004) * 0.10 * (float)Math.Exp(-st.VAge[v] * 1.4));
                    }
                    else if (tm == 4)
                    {
                        // Sakura Koto: выразительная шёлковая струна с деликатным переливом
                        float h2 = (float)Math.Exp(-st.VAge[v] * 2.6);
                        float h3 = (float)Math.Exp(-st.VAge[v] * 5.0);
                        sig = (float)(Math.Sin(ph) * 0.72 + Math.Sin(ph * 2.0) * 0.22 * h2 + Math.Sin(ph * 3.0) * 0.10 * h3);
                    }
                    else if (tm == 5)
                    {
                        // Soft Analog Synth Pluck (детюн + мягкие гармоники)
                        st.VPh2[v] += twoPi * freq * 1.005 * invSr;
                        float h = (float)Math.Exp(-st.VAge[v] * 5.0);
                        sig = (float)((Math.Sin(ph) + Math.Sin(st.VPh2[v])) * 0.42 + Math.Sin(ph * 2.0) * 0.18 * h);
                    }
                    else
                    {
                        // Tibetan Singing Bowl strike
                        sig = (float)(Math.Sin(ph) * 0.65 + Math.Sin(ph * 2.756) * 0.22 + Math.Sin(ph * 5.404) * 0.08 * (float)Math.Exp(-st.VAge[v] * 0.8));
                    }
                    float sVal = sig * env;
                    vL += sVal * st.VPanL[v];
                    vR += sVal * st.VPanR[v];
                }

                float mg = st.ModeGain * TrackGain[(mode >= 0 && mode < TrackGain.Length) ? mode : 0];
                outL = (outL + vL) * mg;
                outR = (outR + vR) * mg;

                // Стерео ping-pong дилей с тёплой фильтрацией
                float dL = st.DelayL[st.DIdxL];
                float dR = st.DelayR[st.DIdxR];
                st.DLpL += (dL - st.DLpL) * 0.26f;
                st.DLpR += (dR - st.DLpR) * 0.26f;
                st.DelayL[st.DIdxL] = outL + st.DLpR * dlyFb;
                st.DelayR[st.DIdxR] = outR + st.DLpL * dlyFb;
                st.DIdxL++; if (st.DIdxL >= st.DelayL.Length) st.DIdxL = 0;
                st.DIdxR++; if (st.DIdxR >= st.DelayR.Length) st.DIdxR = 0;
                float wetInL = outL + st.DLpL * dlyMix;
                float wetInR = outR + st.DLpR * dlyMix;

                // Бархатный стерео-ревербератор (4 параллельных comb + 2 allpass на канал)
                float cL = ProcessComb(st.CombL0, ref st.CL0, ref st.CF0, wetInL, revFb, revDamp)
                         + ProcessComb(st.CombL1, ref st.CL1, ref st.CF1, wetInL, revFb, revDamp)
                         + ProcessComb(st.CombL2, ref st.CL2, ref st.CF2, wetInL, revFb, revDamp)
                         + ProcessComb(st.CombL3, ref st.CL3, ref st.CF3, wetInL, revFb, revDamp);
                float cR = ProcessComb(st.CombR0, ref st.CR0, ref st.DF0, wetInR, revFb, revDamp)
                         + ProcessComb(st.CombR1, ref st.CR1, ref st.DF1, wetInR, revFb, revDamp)
                         + ProcessComb(st.CombR2, ref st.CR2, ref st.DF2, wetInR, revFb, revDamp)
                         + ProcessComb(st.CombR3, ref st.CR3, ref st.DF3, wetInR, revFb, revDamp);
                float rL = ProcessAllpass(st.ApL1, ref st.AL1, ProcessAllpass(st.ApL0, ref st.AL0, cL * 0.25f));
                float rR = ProcessAllpass(st.ApR1, ref st.AR1, ProcessAllpass(st.ApR0, ref st.AR0, cR * 0.25f));

                float mixL = wetInL * (1.0f - revMix * 0.42f) + rL * revMix;
                float mixR = wetInR * (1.0f - revMix * 0.42f) + rR * revMix;

                // 2-полюсный тёплый аналоговый lowpass (кремовый бархатный верх)
                st.Lp1L += (mixL - st.Lp1L) * cutoff;
                st.Lp2L += (st.Lp1L - st.Lp2L) * (cutoff * 1.15f > 0.95f ? 0.95f : cutoff * 1.15f);
                st.Lp1R += (mixR - st.Lp1R) * cutoff;
                st.Lp2R += (st.Lp1R - st.Lp2R) * (cutoff * 1.15f > 0.95f ? 0.95f : cutoff * 1.15f);

                // DC-блокер (убирает инфранизкий гул < 20 Гц)
                float dcL = st.Lp2L - st.DcInL + 0.997f * st.DcOutL;
                st.DcInL = st.Lp2L; st.DcOutL = dcL;
                float dcR = st.Lp2R - st.DcInR + 0.997f * st.DcOutR;
                st.DcInR = st.Lp2R; st.DcOutR = dcR;

                // Мягкий мастеринг-лимитер (приятный ровный уровень на любой громкости)
                float finL = (float)Math.Tanh(dcL * st.CurGain * 2.1f) * 0.90f;
                float finR = (float)Math.Tanh(dcR * st.CurGain * 2.1f) * 0.90f;
                pcm[i * 2] = (short)(finL * 32767.0f);
                pcm[i * 2 + 1] = (short)(finR * 32767.0f);
            }
        }
    }
}