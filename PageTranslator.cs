using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace TerraLume
{
    internal static class PageTranslator
    {
        public sealed class LangOption
        {
            public readonly string Code;
            public readonly string Label;
            public LangOption(string code, string label) { Code = code; Label = label; }
        }

        public static readonly LangOption[] Languages = new LangOption[]
        {
            new LangOption("ru", "Русский"),
            new LangOption("en", "English"),
            new LangOption("de", "Deutsch"),
            new LangOption("fr", "Français"),
            new LangOption("es", "Español"),
            new LangOption("uk", "Українська"),
            new LangOption("zh-CN", "中文"),
            new LangOption("ja", "日本語")
        };

        private static readonly object CacheLock = new object();
        private static readonly Dictionary<string, string> _cache = new Dictionary<string, string>(StringComparer.Ordinal);
        private static readonly SemaphoreSlim _gate = new SemaphoreSlim(4, 4);

        static PageTranslator()
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
        }

        public static string GetSystemLangCode()
        {
            try
            {
                CultureInfo ci = CultureInfo.CurrentCulture;
                if (ci == null || ci.IsNeutralCulture || string.IsNullOrEmpty(ci.TwoLetterISOLanguageName) || ci.TwoLetterISOLanguageName == "iv")
                    ci = CultureInfo.InstalledUICulture;
                string iso = (ci != null ? ci.TwoLetterISOLanguageName : "ru").ToLowerInvariant();
                if (iso == "zh") return "zh-CN";
                for (int i = 0; i < Languages.Length; i++)
                {
                    if (string.Equals(Languages[i].Code, iso, StringComparison.OrdinalIgnoreCase))
                        return Languages[i].Code;
                }
                return string.IsNullOrEmpty(iso) ? "ru" : iso;
            }
            catch { return "ru"; }
        }

        public static string GetLangLabel(string code)
        {
            for (int i = 0; i < Languages.Length; i++)
                if (string.Equals(Languages[i].Code, code, StringComparison.OrdinalIgnoreCase))
                    return Languages[i].Label;
            return (code ?? "ru").ToUpperInvariant();
        }

        public static string BuildStartScript(string targetLang)
        {
            string l = (targetLang ?? "ru").Replace("'", "").Replace("\\", "");
            return "(function(){try{" +
                "var post=function(o){try{if(window.chrome&&window.chrome.webview)window.chrome.webview.postMessage(JSON.stringify(o));}catch(e){}};" +
                "if(!window.__tlTrOrig)window.__tlTrOrig=new WeakMap();" +
                "if(!window.__tlTrNodes)window.__tlTrNodes=[];" +
                "var nodes=[];var skip={SCRIPT:1,STYLE:1,NOSCRIPT:1,CODE:1,PRE:1,TEXTAREA:1,INPUT:1,SELECT:1,OPTION:1,SVG:1,PATH:1,MATH:1};" +
                "var w=document.createTreeWalker(document.body||document.documentElement,NodeFilter.SHOW_TEXT,{" +
                "acceptNode:function(n){" +
                "var p=n.parentElement;if(!p)return 2;" +
                "if(skip[p.tagName])return 2;" +
                "if(p.isContentEditable)return 2;" +
                "var cs=null;try{cs=window.getComputedStyle(p);}catch(e){}" +
                "if(cs&&(cs.display==='none'||cs.visibility==='hidden'))return 2;" +
                "var v=(n.nodeValue||'').trim();" +
                "if(v.length<2||v.length>2500)return 2;" +
                "if(/^[0-9\\s.,:;!?%+\\-*\\/=()\\[\\]{}#@&|_~<>^$€₽£¥\"'`]+$/.test(v))return 2;" +
                "return 1;}});" +
                "var cur;while((cur=w.nextNode())&&nodes.length<900){" +
                "if(!window.__tlTrOrig.has(cur))window.__tlTrOrig.set(cur,cur.nodeValue);" +
                "nodes.push(cur);}" +
                "window.__tlTrNodes=nodes;" +
                "var batches=[];var curTexts=[];var curIdxs=[];var curLen=0;" +
                "for(var i=0;i<nodes.length;i++){" +
                "var orig=window.__tlTrOrig.get(nodes[i]);" +
                "var trimmed=orig.trim();" +
                "if(curTexts.length>0&&(curLen+trimmed.length>1250||curTexts.length>=28)){" +
                "batches.push({idxs:curIdxs,texts:curTexts});curTexts=[];curIdxs=[];curLen=0;}" +
                "curIdxs.push(i);curTexts.push(trimmed);curLen+=trimmed.length+10;}" +
                "if(curTexts.length>0)batches.push({idxs:curIdxs,texts:curTexts});" +
                "if(batches.length===0){post({action:'tl_tr_done',lang:'" + l + "',total:0});return;}" +
                "window.__tlTrTotal=batches.length;window.__tlTrDone=0;window.__tlTrLang='" + l + "';" +
                "window.__tlTrRun=(window.__tlTrRun||0)+1;var myRun=window.__tlTrRun;" +
                "window.tlTrApply=function(runId,idxs,outs){" +
                "if(runId!==window.__tlTrRun)return;" +
                "var list=window.__tlTrNodes||[];" +
                "for(var k=0;k<idxs.length;k++){" +
                "var nd=list[idxs[k]];if(!nd||!outs[k])continue;" +
                "var o=window.__tlTrOrig.get(nd)||nd.nodeValue||'';" +
                "var lws=o.match(/^\\s*/);var rws=o.match(/\\s*$/);" +
                "nd.nodeValue=(lws?lws[0]:'')+outs[k]+(rws?rws[0]:'');}" +
                "window.__tlTrDone++;" +
                "post({action:'tl_tr_prog',lang:window.__tlTrLang,done:window.__tlTrDone,total:window.__tlTrTotal});};" +
                "post({action:'tl_tr_start',lang:'" + l + "',total:batches.length});" +
                "for(var b=0;b<batches.length;b++){" +
                "post({action:'tl_tr_batch',run:myRun,lang:'" + l + "',idxs:batches[b].idxs,texts:batches[b].texts});}" +
                "}catch(e){}})();";
        }

        public const string RestoreScript =
            "(function(){try{" +
            "window.__tlTrRun=(window.__tlTrRun||0)+1;" +
            "if(window.__tlTrNodes&&window.__tlTrOrig){" +
            "for(var i=0;i<window.__tlTrNodes.length;i++){" +
            "var nd=window.__tlTrNodes[i];if(!nd)continue;" +
            "if(window.__tlTrOrig.has(nd))nd.nodeValue=window.__tlTrOrig.get(nd);}}" +
            "try{if(window.chrome&&window.chrome.webview)window.chrome.webview.postMessage(JSON.stringify({action:'tl_tr_restored'}));}catch(e){}" +
            "}catch(e){}})();";

        public static List<string> TranslateBatch(List<string> texts, string targetLang)
        {
            List<string> result = new List<string>(texts != null ? texts.Count : 0);
            if (texts == null || texts.Count == 0) return result;
            string tl = string.IsNullOrEmpty(targetLang) ? "ru" : targetLang;

            List<int> missIdxs = new List<int>();
            List<string> missTexts = new List<string>();
            for (int i = 0; i < texts.Count; i++)
            {
                string t = texts[i] ?? "";
                string cached = null;
                lock (CacheLock) { _cache.TryGetValue(tl + "|" + t, out cached); }
                if (cached != null)
                {
                    result.Add(cached);
                }
                else
                {
                    result.Add(t);
                    missIdxs.Add(i);
                    missTexts.Add(t);
                }
            }
            if (missTexts.Count == 0) return result;

            const string Sep = "\n<<<TLB>>>\n";
            string joined = string.Join(Sep, missTexts.ToArray());

            _gate.Wait();
            string translated = "";
            try
            {
                translated = CallGtx(joined, tl);
            }
            finally
            {
                _gate.Release();
            }

            if (string.IsNullOrEmpty(translated)) return result;

            string[] parts = translated.Split(new string[] { "<<<TLB>>>" }, StringSplitOptions.None);
            if (parts.Length == missTexts.Count)
            {
                lock (CacheLock)
                {
                    if (_cache.Count > 4000) _cache.Clear();
                    for (int i = 0; i < missTexts.Count; i++)
                    {
                        string val = parts[i].Trim();
                        if (string.IsNullOrEmpty(val)) val = missTexts[i];
                        result[missIdxs[i]] = val;
                        _cache[tl + "|" + missTexts[i]] = val;
                    }
                }
            }
            else if (missTexts.Count == 1)
            {
                string val = translated.Trim();
                if (!string.IsNullOrEmpty(val))
                {
                    result[missIdxs[0]] = val;
                    lock (CacheLock) { _cache[tl + "|" + missTexts[0]] = val; }
                }
            }
            else
            {
                // Fallback: translate lines individually if separator count drifted
                for (int i = 0; i < missTexts.Count; i++)
                {
                    string single = CallGtx(missTexts[i], tl);
                    if (!string.IsNullOrEmpty(single))
                    {
                        string val = single.Trim();
                        result[missIdxs[i]] = val;
                        lock (CacheLock) { _cache[tl + "|" + missTexts[i]] = val; }
                    }
                }
            }
            return result;
        }

        private static string CallGtx(string text, string targetLang)
        {
            if (string.IsNullOrEmpty(text)) return "";
            try
            {
                byte[] body = Encoding.UTF8.GetBytes("q=" + Uri.EscapeDataString(text));
                string url = "https://translate.googleapis.com/translate_a/single?client=gtx&sl=auto&tl=" + Uri.EscapeDataString(targetLang) + "&dt=t";
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "POST";
                req.Proxy = null;
                req.KeepAlive = true;
                req.Timeout = 5000;
                req.ReadWriteTimeout = 5000;
                req.ContentType = "application/x-www-form-urlencoded; charset=utf-8";
                req.ContentLength = body.Length;
                req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
                req.ServicePoint.Expect100Continue = false;
                req.ServicePoint.UseNagleAlgorithm = false;
                req.UserAgent = "Mozilla/5.0";
                using (Stream st = req.GetRequestStream())
                    st.Write(body, 0, body.Length);

                string json;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    json = sr.ReadToEnd();

                JavaScriptSerializer js = new JavaScriptSerializer();
                object root = js.DeserializeObject(json);
                object[] rootArr = root as object[];
                if (rootArr == null || rootArr.Length == 0) return "";
                object[] segs = rootArr[0] as object[];
                if (segs == null) return "";
                StringBuilder sb = new StringBuilder(text.Length + 64);
                for (int i = 0; i < segs.Length; i++)
                {
                    object[] seg = segs[i] as object[];
                    if (seg != null && seg.Length > 0 && seg[0] != null)
                        sb.Append(Convert.ToString(seg[0]));
                }
                return sb.ToString();
            }
            catch { return ""; }
        }
    }

    internal sealed class TranslatePopover : Form
    {
        public event Action<string> TranslateRequested;
        public event Action RestoreRequested;

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        private const int DWMWCP_ROUND = 2;

        private const int PopW = 286;
        private const int PopH = 266;

        private bool _dark = true;
        private Color _accent = Color.FromArgb(15, 118, 110);
        private bool _translated;
        private string _activeLang = "";
        private string _selectedLang = "ru";
        private string _statusText = "";
        private int _hoverLangIdx = -1;
        private bool _hoverAction;
        private bool _hoverRestore;
        private readonly Rectangle[] _langRects;
        private Rectangle _actionRect;
        private Rectangle _restoreRect;

        public TranslatePopover()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            DoubleBuffered = true;
            Size = new Size(PopW, PopH);
            _selectedLang = PageTranslator.GetSystemLangCode();
            _langRects = new Rectangle[PageTranslator.Languages.Length];
            BuildLayout();
            Deactivate += delegate { if (Visible) PopoverAnimator.HideSmooth(this); };
        }

        private void BuildLayout()
        {
            int pad = 16;
            int gap = 7;
            int btnW = (PopW - pad * 2 - gap) / 2;
            int btnH = 28;
            int startY = 66;
            for (int i = 0; i < _langRects.Length; i++)
            {
                int col = i % 2;
                int row = i / 2;
                _langRects[i] = new Rectangle(pad + col * (btnW + gap), startY + row * (btnH + gap), btnW, btnH);
            }
            _actionRect = new Rectangle(pad, 208, PopW - pad * 2, 40);
            _restoreRect = new Rectangle(PopW - pad - 76, 15, 76, 24);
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

        public void ToggleFromAnchor(Control anchor, Form owner, bool dark, Color accent, bool translated, string activeLang, string statusText)
        {
            if (Visible)
            {
                PopoverAnimator.HideSmooth(this);
                return;
            }
            UpdateState(dark, accent, translated, activeLang, statusText);
            if (owner != null && Owner != owner) Owner = owner;
            Point pt = anchor.PointToScreen(new Point(anchor.Width / 2, anchor.Height));
            Rectangle wa = Screen.FromControl(anchor).WorkingArea;
            int barBottom = anchor.Parent != null
                ? anchor.Parent.PointToScreen(new Point(0, anchor.Parent.Height)).Y
                : pt.Y;
            int x = Math.Max(wa.Left + 8, Math.Min(wa.Right - PopW - 8, pt.X - PopW + 30));
            int y = Math.Min(wa.Bottom - PopH - 8, barBottom + 6);
            if (!IsHandleCreated) CreateHandle();
            ApplyRounded();
            PopoverAnimator.ShowSmooth(this, x, y);
        }

        public void UpdateState(bool dark, Color accent, bool translated, string activeLang, string statusText)
        {
            _dark = dark;
            _accent = accent;
            _translated = translated;
            _activeLang = activeLang ?? "";
            if (!string.IsNullOrEmpty(_activeLang))
                _selectedLang = _activeLang;
            _statusText = statusText ?? "";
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
            int hl = -1;
            for (int i = 0; i < _langRects.Length; i++)
                if (_langRects[i].Contains(e.Location)) { hl = i; break; }
            bool ha = _actionRect.Contains(e.Location);
            bool hr = _translated && _restoreRect.Contains(e.Location);
            if (hl != _hoverLangIdx || ha != _hoverAction || hr != _hoverRestore)
            {
                _hoverLangIdx = hl;
                _hoverAction = ha;
                _hoverRestore = hr;
                Cursor = (hl >= 0 || ha || hr) ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_hoverLangIdx >= 0 || _hoverAction || _hoverRestore)
            {
                _hoverLangIdx = -1;
                _hoverAction = false;
                _hoverRestore = false;
                Invalidate();
            }
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (_translated && _restoreRect.Contains(e.Location))
            {
                if (RestoreRequested != null) RestoreRequested();
                Hide();
                return;
            }
            for (int i = 0; i < _langRects.Length; i++)
            {
                if (_langRects[i].Contains(e.Location))
                {
                    _selectedLang = PageTranslator.Languages[i].Code;
                    if (TranslateRequested != null) TranslateRequested(_selectedLang);
                    Invalidate();
                    return;
                }
            }
            if (_actionRect.Contains(e.Location))
            {
                if (_translated && string.Equals(_activeLang, _selectedLang, StringComparison.OrdinalIgnoreCase))
                {
                    if (RestoreRequested != null) RestoreRequested();
                    Hide();
                }
                else
                {
                    if (TranslateRequested != null) TranslateRequested(_selectedLang);
                }
            }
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
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            Color bg = _dark ? Color.FromArgb(32, 33, 38) : Color.White;
            Color cardBg = _dark ? Color.FromArgb(44, 46, 54) : Color.FromArgb(241, 244, 248);
            Color borderCol = _dark ? Color.FromArgb(62, 65, 74) : Color.FromArgb(220, 226, 234);
            Color fg = _dark ? Color.FromArgb(240, 242, 246) : Color.FromArgb(24, 28, 36);
            Color muted = _dark ? Color.FromArgb(154, 160, 170) : Color.FromArgb(100, 110, 124);

            g.Clear(bg);
            using (Pen bp = new Pen(borderCol, 1f))
                g.DrawRectangle(bp, 0, 0, Width - 1, Height - 1);

            using (Font ft = new Font("Segoe UI", 10.5f, FontStyle.Bold))
            using (SolidBrush tb = new SolidBrush(fg))
                g.DrawString("Перевод страницы", ft, tb, new PointF(16, 15));

            string sub = !string.IsNullOrEmpty(_statusText)
                ? _statusText
                : (_translated ? ("Переведено: " + PageTranslator.GetLangLabel(_activeLang)) : "Выберите язык перевода");
            using (Font fs = new Font("Segoe UI", 8.2f))
            using (SolidBrush sb = new SolidBrush(_translated ? _accent : muted))
                g.DrawString(sub, fs, sb, new PointF(16, 39));

            if (_translated)
            {
                Color rBg = _hoverRestore ? ControlPaint.Light(cardBg, 0.1f) : cardBg;
                using (GraphicsPath rp = RoundRect(_restoreRect, 7))
                using (SolidBrush rbr = new SolidBrush(rBg))
                using (Pen rpen = new Pen(borderCol, 1f))
                {
                    g.FillPath(rbr, rp);
                    g.DrawPath(rpen, rp);
                }
                using (Font rf = new Font("Segoe UI", 7.8f, FontStyle.Bold))
                using (SolidBrush rtb = new SolidBrush(fg))
                using (StringFormat csf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    g.DrawString("Оригинал", rf, rtb, _restoreRect, csf);
            }

            using (Font lf = new Font("Segoe UI", 8.6f, FontStyle.Bold))
            using (StringFormat csf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            {
                for (int i = 0; i < _langRects.Length; i++)
                {
                    bool sel = string.Equals(PageTranslator.Languages[i].Code, _selectedLang, StringComparison.OrdinalIgnoreCase);
                    bool hov = (i == _hoverLangIdx);
                    Color lBg = sel ? Color.FromArgb(_dark ? 58 : 34, _accent.R, _accent.G, _accent.B) : (hov ? ControlPaint.Light(cardBg, 0.08f) : cardBg);
                    Color lBr = (sel || hov) ? _accent : borderCol;
                    Color lFg = sel ? (_dark ? ControlPaint.Light(_accent, 0.35f) : _accent) : fg;
                    using (GraphicsPath lp = RoundRect(_langRects[i], 8))
                    using (SolidBrush lbr = new SolidBrush(lBg))
                    using (Pen lpen = new Pen(lBr, sel ? 1.4f : 1f))
                    {
                        g.FillPath(lbr, lp);
                        g.DrawPath(lpen, lp);
                    }
                    using (SolidBrush ltb = new SolidBrush(lFg))
                        g.DrawString(PageTranslator.Languages[i].Label, lf, ltb, _langRects[i], csf);
                }
            }

            bool isSameActive = _translated && string.Equals(_activeLang, _selectedLang, StringComparison.OrdinalIgnoreCase);
            Color btnCol = isSameActive ? (_dark ? Color.FromArgb(62, 66, 76) : Color.FromArgb(90, 98, 112)) : _accent;
            if (_hoverAction) btnCol = ControlPaint.Light(btnCol, 0.12f);
            using (GraphicsPath ap = RoundRect(_actionRect, 10))
            using (SolidBrush abr = new SolidBrush(btnCol))
                g.FillPath(abr, ap);
            string aTxt = isSameActive ? "Показать оригинал" : ("Перевести: " + PageTranslator.GetLangLabel(_selectedLang));
            using (Font af = new Font("Segoe UI", 9.3f, FontStyle.Bold))
            using (SolidBrush wb = new SolidBrush(Color.White))
            using (StringFormat csf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString(aTxt, af, wb, _actionRect, csf);
        }
    }
}
