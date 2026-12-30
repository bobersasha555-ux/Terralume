using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Text;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

namespace TerraLume
{
    internal static class AdBlocker
    {
        private static readonly HashSet<string> BlockedDomains = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            // Google Ads / DoubleClick
            "doubleclick.net",
            "googlesyndication.com",
            "googleadservices.com",
            "adservice.google.com",
            "adservice.google.ru",
            "pagead2.googlesyndication.com",
            "tpc.googlesyndication.com",
            "imasdk.googleapis.com",
            "ads.youtube.com",
            "imasdk.googleapis.com",

            // Yandex Ads / RTB / AdFox
            "an.yandex.ru",
            "yabs.yandex.ru",
            "yandexadexchange.net",
            "ads.yandex.ru",
            "bs.yandex.ru",
            "awaps.yandex.net",
            "adfox.ru",
            "ads.adfox.ru",
            "banners.adfox.ru",

            // RuNet ad networks
            "ads.vk.com",
            "target.my.com",
            "ad.mail.ru",
            "r.mradx.net",
            "top-fwz1.mail.ru",
            "adriver.ru",
            "begun.ru",
            "directadvert.ru",
            "redtram.com",
            "lentainform.com",
            "marketgid.com",
            "mgid.com",
            "smi2.ru",
            "mixadvert.com",
            "teasernet.com",
            "bodyclick.net",
            "kadam.net",
            "advmaker.net",
            "traforet.com",
            "soloway.ru",
            "betweendigital.com",
            "buzzoola.com",
            "nativeroll.tv",
            "videonow.ru",
            "moe.video",
            "digitaltarget.ru",
            "mytarget.com",

            // Global ad networks & popunders
            "adnxs.com",
            "criteo.com",
            "criteo.net",
            "taboola.com",
            "outbrain.com",
            "pubmatic.com",
            "rubiconproject.com",
            "openx.net",
            "casalemedia.com",
            "adform.net",
            "bidswitch.net",
            "smartadserver.com",
            "moatads.com",
            "adsrvr.org",
            "popads.net",
            "popcash.net",
            "exoclick.com",
            "exosrv.com",
            "realsrv.com",
            "juicyads.com",
            "trafficjunky.net",
            "trafficjunky.com",
            "hilltopads.net",
            "propellerads.com",
            "clickadu.com",
            "adsterra.com",
            "profitablegatecpm.com",
            "highperformanceformat.com",
            "adcolony.com",
            "unityads.unity3d.com",
            "applovin.com",
            "ironsrc.com",
            "vungle.com",
            "amazon-adsystem.com",
            "aax.amazon-adsystem.com",
            "scorecardresearch.com",
            "quantserve.com",
            "ads.twitter.com",
            "ads-api.twitter.com",
            "an.facebook.com",
            "pixel.facebook.com",
            "ads.tiktok.com",
            "analytics.tiktok.com",
            "ads.linkedin.com",
            "px.ads.linkedin.com",
            "media.net",
            "yieldmo.com",
            "sharethrough.com",
            "33across.com",
            "indexww.com",
            "advertising.com",
            "adroll.com",
            "zedo.com",
            "bidvertiser.com",
            "revcontent.com",
            "adblade.com",
            "infolinks.com"
        };

        private static readonly byte[] EmptyJsonBytes = Encoding.UTF8.GetBytes("{}");
        private static readonly byte[] EmptyJsBytes = Encoding.UTF8.GetBytes("/*tl*/");
        private static readonly byte[] EmptyCssBytes = new byte[0];
        // 1x1 прозрачный GIF (43 байта), чтобы не ломать верстку и не вызывать ретраи картинок
        private static readonly byte[] PixelGifBytes = new byte[]
        {
            0x47,0x49,0x46,0x38,0x39,0x61,0x01,0x00,0x01,0x00,0x80,0x00,0x00,
            0x00,0x00,0x00,0xFF,0xFF,0xFF,0x21,0xF9,0x04,0x01,0x00,0x00,0x00,
            0x00,0x2C,0x00,0x00,0x00,0x00,0x01,0x00,0x01,0x00,0x00,0x02,0x02,
            0x44,0x01,0x00,0x3B
        };

        // Ранний скрипт (document-start): вырезает рекламные блоки из ответа плеера YouTube ДО начала загрузки видео.
        // Видео стартует сразу, без буферизации рекламы и чёрного экрана ожидания.
        public const string YouTubeEarlyScript =
            "(function(){try{" +
            "var h=(location.hostname||'').toLowerCase();" +
            "if(h!=='youtube.com'&&h.slice(-12)!=='.youtube.com')return;" +
            "if(window.__tlYtEarlyOn)return;window.__tlYtEarlyOn=true;" +
            "var report=function(n){try{if(n>0&&window.chrome&&window.chrome.webview)window.chrome.webview.postMessage(JSON.stringify({action:'tl_ad_hidden',count:n}));}catch(e){}};" +
            "var adKeys=['adPlacements','playerAds','adSlots','adBreakHeartbeatParams','adBreakParams','adSafetyReason'];" +
            "var cleanObj=function(o){" +
            "if(!o||typeof o!=='object')return 0;" +
            "var removed=0;" +
            "for(var i=0;i<adKeys.length;i++){var k=adKeys[i];if(o[k]!==undefined){if(Array.isArray(o[k]))removed+=Math.max(1,o[k].length);else removed++;try{delete o[k];}catch(e){o[k]=undefined;}}}" +
            "if(o.playerResponse&&typeof o.playerResponse==='object')removed+=cleanObj(o.playerResponse);" +
            "return removed;};" +
            "var _ytpr=undefined;" +
            "try{if(window.ytInitialPlayerResponse){var r0=cleanObj(window.ytInitialPlayerResponse);if(r0>0)report(r0);_ytpr=window.ytInitialPlayerResponse;}" +
            "Object.defineProperty(window,'ytInitialPlayerResponse',{configurable:true,enumerable:true," +
            "get:function(){return _ytpr;}," +
            "set:function(v){if(!window.__tlAbOff&&v&&typeof v==='object'){var r=cleanObj(v);if(r>0)report(r);}_ytpr=v;}});}catch(e){}" +
            "var origParse=JSON.parse;" +
            "JSON.parse=function(text,reviver){" +
            "var val=origParse.call(this,text,reviver);" +
            "if(!window.__tlAbOff&&typeof text==='string'&&text.length>40&&(text.indexOf('\"adPlacements\"')>=0||text.indexOf('\"playerAds\"')>=0||text.indexOf('\"adSlots\"')>=0||text.indexOf('\"adBreakHeartbeatParams\"')>=0)){" +
            "try{var rn=cleanObj(val);if(rn>0)report(rn);}catch(e){}}" +
            "return val;};" +
            "if(window.fetch){var origFetch=window.fetch;" +
            "window.fetch=function(input,init){" +
            "if(window.__tlAbOff)return origFetch.apply(this,arguments);" +
            "var u='';try{u=typeof input==='string'?input:(input&&input.url?input.url:'');}catch(e){}" +
            "if(u&&(u.indexOf('/youtubei/v1/player/ad_break')>=0||u.indexOf('/get_midroll_info')>=0)){" +
            "report(1);try{return Promise.resolve(new Response('{}',{status:200,headers:{'Content-Type':'application/json; charset=UTF-8'}}));}catch(e){}}" +
            "if(u&&u.indexOf('/youtubei/v1/player')>=0&&u.indexOf('/ad_break')<0){" +
            "return origFetch.apply(this,arguments).then(function(res){" +
            "try{if(!res||!res.ok)return res;var ct=(res.headers&&res.headers.get('content-type'))||'';if(ct.indexOf('json')<0)return res;" +
            "return res.clone().json().then(function(data){var r=cleanObj(data);if(r>0){report(r);return new Response(JSON.stringify(data),{status:res.status,statusText:res.statusText,headers:{'Content-Type':'application/json; charset=UTF-8'}});}return res;}).catch(function(){return res;});}catch(e){return res;}});}" +
            "return origFetch.apply(this,arguments);};}" +
            "}catch(e){}})();";

        public const string CosmeticScript =
            "(function(){try{" +
            "var css='ins.adsbygoogle,.adsbygoogle,[id^=\"yandex_rtb_\"],[class*=\"ya-rtb\"],[id^=\"adfox_\"],[id^=\"google_ads_\"],[data-ad-slot],[data-ad-client],iframe[src*=\"doubleclick.net\"],iframe[src*=\"googlesyndication.com\"],iframe[src*=\"an.yandex.ru\"],iframe[src*=\"yabs.yandex.ru\"],iframe[src*=\"adfox.ru\"]{display:none!important;visibility:hidden!important;height:0!important;min-height:0!important;pointer-events:none!important}';" +
            "var h=(location.hostname||'').toLowerCase();" +
            "var isYt=(h==='youtube.com'||h.slice(-12)==='.youtube.com');" +
            "if(isYt){" +
            "css+='ytd-ad-slot-renderer,ytd-in-feed-ad-layout-renderer,ytd-banner-promo-renderer,ytd-statement-banner-renderer,ytd-promoted-sparkles-web-renderer,ytd-promoted-video-renderer,ytd-display-ad-renderer,ytd-compact-promoted-video-renderer,ytd-action-companion-ad-renderer,ytd-video-masthead-ad-v3-renderer,ytd-primetime-promo-renderer,ytd-brand-video-shelf-renderer,ytd-mealbar-promo-renderer,ad-slot-renderer,feed-ad-metadata-view-model,ad-badge-view-model,ytd-ad-inline-playback-meta-block-renderer,#masthead-ad,#player-ads,.ytp-ad-module,.ytp-ad-overlay-container,.ytp-ad-text-overlay,.ytp-ad-player-overlay,.ytp-ad-player-overlay-layout,.video-ads,ytd-engagement-panel-section-list-renderer[target-id=\"engagement-panel-ads\"],ytd-rich-item-renderer:has(ytd-ad-slot-renderer),ytd-rich-item-renderer:has(ytd-in-feed-ad-layout-renderer),ytd-rich-item-renderer:has(ad-badge-view-model),ytd-rich-item-renderer:has(feed-ad-metadata-view-model),ytd-rich-item-renderer:has(.badge-style-type-ad),ytd-rich-item-renderer:has(ytd-ad-inline-playback-meta-block-renderer),ytd-rich-item-renderer:has([aria-label=\"Реклама\"]),ytd-rich-item-renderer:has([aria-label=\"Sponsored\"]),ytd-rich-section-renderer:has(ytd-statement-banner-renderer),ytd-rich-section-renderer:has(ytd-brand-video-shelf-renderer),ytd-rich-section-renderer:has(ytd-ad-slot-renderer),ytd-reel-video-renderer:has(ytd-ad-slot-renderer),ytd-reel-video-renderer:has(ad-slot-renderer){display:none!important;visibility:hidden!important;height:0!important;min-height:0!important;margin:0!important;padding:0!important}';" +
            "}" +
            "var st=document.getElementById('tl-adblock-css');" +
            "if(!st){st=document.createElement('style');st.id='tl-adblock-css';(document.head||document.documentElement).appendChild(st);}" +
            "st.textContent=css;" +
            "if(isYt&&!window.__tlAbYtRunning){" +
            "window.__tlAbYtRunning=true;" +
            "var report=function(n){try{if(n>0&&window.chrome&&window.chrome.webview)window.chrome.webview.postMessage(JSON.stringify({action:'tl_ad_hidden',count:n}));}catch(e){}};" +
            "var isAdText=function(el){var bs=el.querySelectorAll('span,div.badge,yt-formatted-string');for(var i=0;i<bs.length;i++){if(bs[i].children.length>0)continue;var t=(bs[i].textContent||'').trim();if(t==='Реклама'||t==='Sponsored'||t==='Реклама ·'||t.indexOf('Реклама · ')===0||t.indexOf('Sponsored · ')===0)return true;}return false;};" +
            "var adOnNow=false;" +
            "var checkPlayer=function(){" +
            "if(window.__tlAbOff)return;" +
            "var pl=document.getElementById('movie_player')||document.querySelector('.html5-video-player');" +
            "if(!pl)return;" +
            "var adOn=pl.classList.contains('ad-showing')||pl.classList.contains('ad-interrupting');" +
            "adOnNow=adOn;" +
            "var v=pl.querySelector('video');" +
            "if(adOn){" +
            "var sk=pl.querySelector('.ytp-skip-ad-button,.ytp-ad-skip-button,.ytp-ad-skip-button-modern,.ytp-ad-skip-button-text,.ytp-skip-ad-button__text');" +
            "if(sk){try{sk.click();}catch(e){}}" +
            "if(v){if(!window.__tlAdMuted){window.__tlAdWasMuted=v.muted;window.__tlAdMuted=true;}v.muted=true;" +
            "if(isFinite(v.duration)&&v.duration>0.3){if(v.currentTime<v.duration-0.15){v.currentTime=v.duration;report(1);}}" +
            "else{try{v.playbackRate=16;}catch(e){}if(!v.__tlAdMeta){v.__tlAdMeta=true;v.addEventListener('loadedmetadata',function(){v.__tlAdMeta=false;if(adOnNow&&isFinite(v.duration)&&v.duration>0.3){try{v.currentTime=v.duration;report(1);}catch(e){}}},{once:true});}}}" +
            "}else if(window.__tlAdMuted&&v){v.muted=!!window.__tlAdWasMuted;window.__tlAdMuted=false;try{if(v.playbackRate>2)v.playbackRate=1;}catch(e){}}" +
            "};" +
            "var sweepFeed=function(){" +
            "if(window.__tlAbOff||adOnNow)return;" +
            "var hidden=0;" +
            "var cards=document.querySelectorAll('ytd-rich-item-renderer:not([data-tl-ab]),ytd-video-renderer:not([data-tl-ab]),ytd-compact-video-renderer:not([data-tl-ab]),ytd-grid-video-renderer:not([data-tl-ab])');" +
            "for(var i=0;i<cards.length;i++){var c=cards[i];" +
            "var bad=!!(c.querySelector('ytd-ad-slot-renderer,ytd-in-feed-ad-layout-renderer,ad-badge-view-model,feed-ad-metadata-view-model,.badge-style-type-ad,ytd-ad-inline-playback-meta-block-renderer,[aria-label=\"Реклама\"],[aria-label=\"Sponsored\"]'));" +
            "if(!bad)bad=isAdText(c);" +
            "if(bad){c.setAttribute('data-tl-ab','1');c.style.setProperty('display','none','important');hidden++;}" +
            "else{c.setAttribute('data-tl-ab','0');}}" +
            "var slots=document.querySelectorAll('ytd-ad-slot-renderer:not([data-tl-ab]),ytd-in-feed-ad-layout-renderer:not([data-tl-ab]),ytd-promoted-sparkles-web-renderer:not([data-tl-ab]),ytd-display-ad-renderer:not([data-tl-ab]),ytd-banner-promo-renderer:not([data-tl-ab]),ytd-statement-banner-renderer:not([data-tl-ab]),#masthead-ad:not([data-tl-ab])');" +
            "for(var j=0;j<slots.length;j++){var s=slots[j];s.setAttribute('data-tl-ab','1');s.style.setProperty('display','none','important');hidden++;}" +
            "if(hidden>0)report(hidden);" +
            "};" +
            "var obsPl=null,obsEl=null;" +
            "var attachPlayer=function(){" +
            "var pl=document.getElementById('movie_player')||document.querySelector('.html5-video-player');" +
            "if(pl&&pl!==obsEl){if(obsPl){try{obsPl.disconnect();}catch(e){}}obsEl=pl;" +
            "try{obsPl=new MutationObserver(checkPlayer);obsPl.observe(pl,{attributes:true,attributeFilter:['class']});}catch(e){}" +
            "checkPlayer();}" +
            "};" +
            "attachPlayer();sweepFeed();" +
            "var pend=false;try{new MutationObserver(function(muts){" +
            "if(pend)return;var hasAdd=false;for(var i=0;i<muts.length;i++){if(muts[i].addedNodes&&muts[i].addedNodes.length>0){hasAdd=true;break;}}" +
            "if(!hasAdd)return;pend=true;setTimeout(function(){pend=false;attachPlayer();sweepFeed();},600);" +
            "}).observe(document.body||document.documentElement,{childList:true,subtree:true});}catch(e){}" +
            "setInterval(function(){attachPlayer();if(adOnNow)checkPlayer();},2000);" +
            "}" +
            "}catch(e){}})();";

        // Быстрый обход (без Uri-аллокаций и блокировок) для потокового видео, картинок YouTube и шрифтов
        public static bool IsFastBypassUrl(string url)
        {
            if (string.IsNullOrEmpty(url)) return true;
            if (url.IndexOf(".googlevideo.com/", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (url.IndexOf(".ytimg.com/", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (url.IndexOf(".ggpht.com/", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (url.IndexOf(".googleusercontent.com/", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (url.IndexOf("fonts.gstatic.com/", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (url.IndexOf("fonts.googleapis.com/", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (url.IndexOf("/api/stats/playback", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (url.IndexOf("/api/stats/watchtime", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (url.IndexOf("/api/stats/qoe", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (url.IndexOf("/api/stats/atr", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        // Возвращает корректный по MIME пустой/минимальный ответ, чтобы плеер YouTube не зависал в ожидании таймаута
        public static CoreWebView2WebResourceResponse BuildBlockedResponse(
            CoreWebView2Environment env,
            CoreWebView2WebResourceContext ctx,
            string uri)
        {
            string low = (uri ?? "").ToLowerInvariant();
            if (ctx == CoreWebView2WebResourceContext.Ping ||
                low.Contains("/api/stats/ads") ||
                low.Contains("/ptracking"))
            {
                return env.CreateWebResourceResponse(null, 204, "No Content", "");
            }
            if (low.Contains("/youtubei/v1/player/ad_break") ||
                low.Contains("/get_midroll_info") ||
                low.Contains("/youtubei/") ||
                low.Contains(".json"))
            {
                return env.CreateWebResourceResponse(
                    new MemoryStream(EmptyJsonBytes, false), 200, "OK",
                    "Content-Type: application/json; charset=utf-8");
            }
            if (ctx == CoreWebView2WebResourceContext.Script)
            {
                return env.CreateWebResourceResponse(
                    new MemoryStream(EmptyJsBytes, false), 200, "OK",
                    "Content-Type: application/javascript; charset=utf-8");
            }
            if (ctx == CoreWebView2WebResourceContext.Image)
            {
                return env.CreateWebResourceResponse(
                    new MemoryStream(PixelGifBytes, false), 200, "OK",
                    "Content-Type: image/gif");
            }
            if (ctx == CoreWebView2WebResourceContext.Stylesheet)
            {
                return env.CreateWebResourceResponse(
                    new MemoryStream(EmptyCssBytes, false), 200, "OK",
                    "Content-Type: text/css; charset=utf-8");
            }
            return env.CreateWebResourceResponse(null, 204, "No Content", "");
        }

        public static bool ShouldBlock(string url)
        {
            if (string.IsNullOrEmpty(url)) return false;
            if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                return false;

            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri)) return false;
            string host = (uri.Host ?? "").TrimEnd('.').ToLowerInvariant();
            if (string.IsNullOrEmpty(host)) return false;

            // Быстрая проверка точного домена и всех родительских доменов (O(кол-во меток))
            int idx = 0;
            while (true)
            {
                string cand = idx == 0 ? host : host.Substring(idx);
                if (BlockedDomains.Contains(cand)) return true;
                int dot = host.IndexOf('.', idx);
                if (dot < 0 || dot + 1 >= host.Length) break;
                idx = dot + 1;
            }

            // Точечная проверка рекламных путей (в т.ч. YouTube first-party ad stats)
            string path = (uri.AbsolutePath ?? "").ToLowerInvariant();
            if (path.Contains("/pagead/") || path.Contains("/adsense/"))
                return true;
            if ((host == "youtube.com" || host.EndsWith(".youtube.com")) &&
                (path.StartsWith("/api/stats/ads") ||
                 path == "/ptracking" ||
                 path.StartsWith("/get_midroll_info") ||
                 path.StartsWith("/youtubei/v1/player/ad_break")))
                return true;

            return false;
        }
    }

    internal sealed class AdBlockPopover : Form
    {
        public event Action ToggleRequested;

        [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        private const int DWMWCP_ROUND = 2;

        private const int PopW = 264;
        private const int PopH = 192;

        private bool _enabled = true;
        private bool _dark = true;
        private Color _accent = Color.FromArgb(15, 118, 110);
        private int _tabBlocked;
        private int _totalBlocked;
        private bool _btnHover;
        private Rectangle _toggleRect = new Rectangle(16, 134, PopW - 32, 42);

        public AdBlockPopover()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            DoubleBuffered = true;
            Size = new Size(PopW, PopH);
            Deactivate += delegate { if (Visible) PopoverAnimator.HideSmooth(this); };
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

        public void ToggleFromAnchor(Control anchor, Form owner, bool enabled, bool dark, Color accent, int tabBlocked, int totalBlocked)
        {
            if (Visible)
            {
                PopoverAnimator.HideSmooth(this);
                return;
            }
            UpdateState(enabled, dark, accent, tabBlocked, totalBlocked);
            if (owner != null && Owner != owner) Owner = owner;
            Point pt = anchor.PointToScreen(new Point(anchor.Width / 2, anchor.Height));
            Rectangle wa = Screen.FromControl(anchor).WorkingArea;
            int barBottom = anchor.Parent != null
                ? anchor.Parent.PointToScreen(new Point(0, anchor.Parent.Height)).Y
                : pt.Y;
            int x = Math.Max(wa.Left + 8, Math.Min(wa.Right - PopW - 8, pt.X - PopW / 2));
            int y = Math.Min(wa.Bottom - PopH - 8, barBottom + 6);
            if (!IsHandleCreated) CreateHandle();
            ApplyRounded();
            PopoverAnimator.ShowSmooth(this, x, y);
        }

        public void UpdateState(bool enabled, bool dark, Color accent, int tabBlocked, int totalBlocked)
        {
            _enabled = enabled;
            _dark = dark;
            _accent = accent;
            _tabBlocked = tabBlocked;
            _totalBlocked = totalBlocked;
            BackColor = dark ? Color.FromArgb(32, 33, 38) : Color.White;
            Invalidate();
        }

        private static GraphicsPath RoundRect(Rectangle r, int rad)
        {
            GraphicsPath gp = new GraphicsPath();
            int d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
            gp.AddArc(r.Left, r.Top, d, d, 180, 90);
            gp.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            gp.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            gp.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
            gp.CloseFigure();
            return gp;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            bool hov = _toggleRect.Contains(e.Location);
            if (hov != _btnHover)
            {
                _btnHover = hov;
                Cursor = hov ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_btnHover) { _btnHover = false; Invalidate(); }
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (_toggleRect.Contains(e.Location) && ToggleRequested != null)
                ToggleRequested();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape) Hide();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            Color bg = _dark ? Color.FromArgb(32, 33, 38) : Color.White;
            Color cardBg = _dark ? Color.FromArgb(43, 45, 52) : Color.FromArgb(243, 245, 248);
            Color borderCol = _dark ? Color.FromArgb(62, 65, 74) : Color.FromArgb(222, 227, 234);
            Color fg = _dark ? Color.FromArgb(240, 242, 246) : Color.FromArgb(24, 28, 36);
            Color muted = _dark ? Color.FromArgb(154, 160, 170) : Color.FromArgb(100, 110, 124);
            Color onCol = Color.FromArgb(16, 185, 129);
            Color statusCol = _enabled ? onCol : muted;

            g.Clear(bg);
            using (Pen bp = new Pen(borderCol, 1f))
                g.DrawRectangle(bp, 0, 0, Width - 1, Height - 1);

            // Заголовок и статус
            using (Font ft = new Font("Segoe UI", 10.5f, FontStyle.Bold))
            using (SolidBrush tb = new SolidBrush(fg))
                g.DrawString("Блокировщик рекламы", ft, tb, new PointF(16, 16));

            string stTxt = _enabled ? "Включён" : "Выключен";
            using (SolidBrush db = new SolidBrush(statusCol))
                g.FillEllipse(db, 17, 42, 8, 8);
            using (Font fs = new Font("Segoe UI", 8.5f, FontStyle.Bold))
            using (SolidBrush sb = new SolidBrush(statusCol))
                g.DrawString(stTxt, fs, sb, new PointF(30, 38));

            // Карточка счётчиков
            Rectangle statsRect = new Rectangle(16, 66, PopW - 32, 54);
            using (GraphicsPath sp = RoundRect(statsRect, 12))
            using (SolidBrush sbr = new SolidBrush(cardBg))
            using (Pen sbp = new Pen(borderCol, 1f))
            {
                g.FillPath(sbr, sp);
                g.DrawPath(sbp, sp);
            }
            using (Pen dp = new Pen(borderCol, 1f))
                g.DrawLine(dp, statsRect.Left + statsRect.Width / 2, statsRect.Top + 10, statsRect.Left + statsRect.Width / 2, statsRect.Bottom - 10);

            using (StringFormat csf = new StringFormat { Alignment = StringAlignment.Center })
            using (Font fv = new Font("Segoe UI", 12.5f, FontStyle.Bold))
            using (Font fl = new Font("Segoe UI", 7.8f))
            using (SolidBrush vb = new SolidBrush(_enabled ? onCol : fg))
            using (SolidBrush vtb = new SolidBrush(fg))
            using (SolidBrush lb = new SolidBrush(muted))
            {
                int hw = statsRect.Width / 2;
                g.DrawString(_tabBlocked.ToString(), fv, vb, new RectangleF(statsRect.Left, statsRect.Top + 8, hw, 24), csf);
                g.DrawString("на вкладке", fl, lb, new RectangleF(statsRect.Left, statsRect.Top + 31, hw, 16), csf);
                g.DrawString(_totalBlocked.ToString(), fv, vtb, new RectangleF(statsRect.Left + hw, statsRect.Top + 8, hw, 24), csf);
                g.DrawString("за сеанс", fl, lb, new RectangleF(statsRect.Left + hw, statsRect.Top + 31, hw, 16), csf);
            }

            // Кнопка Вкл/Выкл
            Color btnCol = _enabled ? onCol : _accent;
            if (_btnHover)
                btnCol = ControlPaint.Light(btnCol, 0.12f);
            using (GraphicsPath bp = RoundRect(_toggleRect, 12))
            using (SolidBrush bbr = new SolidBrush(btnCol))
                g.FillPath(bbr, bp);
            string bTxt = _enabled ? "Выключить" : "Включить";
            using (Font bf = new Font("Segoe UI", 9.8f, FontStyle.Bold))
            using (SolidBrush wb = new SolidBrush(Color.White))
            using (StringFormat csf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString(bTxt, bf, wb, _toggleRect, csf);
        }
    }
}
