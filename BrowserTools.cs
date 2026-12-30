using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace TerraLume
{
    // ── Downloads Store & Popover ───────────────────────────────────────────
    internal sealed class DownloadEntry
    {
        public string Id = "";
        public string FileName = "";
        public string FullPath = "";
        public string Url = "";
        public string State = "downloading"; // "downloading" | "completed" | "failed" | "cancelled"
        public long BytesReceived;
        public long TotalBytes;
        public long TimestampMs;
    }

    internal static class DownloadsStore
    {
        private static readonly string DataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "TerraLume");
        private static readonly string FilePath = Path.Combine(DataDir, "downloads.json");
        private static readonly object _lock = new object();
        private static List<DownloadEntry> _items;

        public static string DownloadsFolder
        {
            get
            {
                string user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                string dl = Path.Combine(user, "Downloads");
                return Directory.Exists(dl) ? dl : user;
            }
        }

        private static long NowMs()
        {
            return (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
        }

        public static List<DownloadEntry> GetAll()
        {
            lock (_lock)
            {
                EnsureLoaded();
                return new List<DownloadEntry>(_items);
            }
        }

        private static void EnsureLoaded()
        {
            if (_items != null) return;
            _items = new List<DownloadEntry>();
            try
            {
                if (!File.Exists(FilePath)) return;
                string json = File.ReadAllText(FilePath, Encoding.UTF8);
                JavaScriptSerializer js = new JavaScriptSerializer();
                object[] arr = js.DeserializeObject(json) as object[];
                if (arr == null) return;
                for (int i = 0; i < arr.Length && i < 60; i++)
                {
                    Dictionary<string, object> d = arr[i] as Dictionary<string, object>;
                    if (d == null) continue;
                    DownloadEntry e = new DownloadEntry();
                    object v;
                    if (d.TryGetValue("id", out v)) e.Id = Convert.ToString(v) ?? "";
                    if (d.TryGetValue("name", out v)) e.FileName = Convert.ToString(v) ?? "";
                    if (d.TryGetValue("path", out v)) e.FullPath = Convert.ToString(v) ?? "";
                    if (d.TryGetValue("url", out v)) e.Url = Convert.ToString(v) ?? "";
                    if (d.TryGetValue("state", out v)) e.State = Convert.ToString(v) ?? "completed";
                    if (d.TryGetValue("recv", out v) && v != null) try { e.BytesReceived = Convert.ToInt64(v); } catch { }
                    if (d.TryGetValue("total", out v) && v != null) try { e.TotalBytes = Convert.ToInt64(v); } catch { }
                    if (d.TryGetValue("ts", out v) && v != null) try { e.TimestampMs = Convert.ToInt64(v); } catch { }
                    if (e.State == "downloading") e.State = "cancelled";
                    if (!string.IsNullOrEmpty(e.FileName)) _items.Add(e);
                }
            }
            catch { }
        }

        private static void SaveLocked()
        {
            try
            {
                Directory.CreateDirectory(DataDir);
                List<Dictionary<string, object>> arr = new List<Dictionary<string, object>>();
                for (int i = 0; i < _items.Count && i < 50; i++)
                {
                    DownloadEntry e = _items[i];
                    Dictionary<string, object> d = new Dictionary<string, object>();
                    d["id"] = e.Id ?? "";
                    d["name"] = e.FileName ?? "";
                    d["path"] = e.FullPath ?? "";
                    d["url"] = e.Url ?? "";
                    d["state"] = e.State ?? "completed";
                    d["recv"] = e.BytesReceived;
                    d["total"] = e.TotalBytes;
                    d["ts"] = e.TimestampMs;
                    arr.Add(d);
                }
                JavaScriptSerializer js = new JavaScriptSerializer();
                string tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, js.Serialize(arr), new UTF8Encoding(false));
                if (File.Exists(FilePath)) File.Delete(FilePath);
                File.Move(tmp, FilePath);
            }
            catch { }
        }

        public static DownloadEntry Add(string fullPath, string url, long totalBytes)
        {
            lock (_lock)
            {
                EnsureLoaded();
                string fname = "";
                if (!string.IsNullOrEmpty(fullPath))
                    fname = Path.GetFileName(fullPath);
                if (string.IsNullOrEmpty(fname) && !string.IsNullOrEmpty(url))
                {
                    try
                    {
                        Uri u;
                        if (Uri.TryCreate(url, UriKind.Absolute, out u))
                            fname = Path.GetFileName(u.LocalPath);
                    }
                    catch { }
                }
                if (string.IsNullOrEmpty(fname)) fname = "Файл";
                DownloadEntry e = new DownloadEntry
                {
                    Id = Guid.NewGuid().ToString("N").Substring(0, 12),
                    FullPath = fullPath ?? "",
                    FileName = fname,
                    Url = url ?? "",
                    State = "downloading",
                    BytesReceived = 0,
                    TotalBytes = totalBytes,
                    TimestampMs = NowMs()
                };
                _items.Insert(0, e);
                if (_items.Count > 50) _items.RemoveRange(50, _items.Count - 50);
                SaveLocked();
                return e;
            }
        }

        public static void RecordCompleted(string fullPath, string url)
        {
            if (string.IsNullOrEmpty(fullPath)) return;
            long sz = 0;
            try { if (File.Exists(fullPath)) sz = new FileInfo(fullPath).Length; } catch { }
            lock (_lock)
            {
                EnsureLoaded();
                DownloadEntry e = new DownloadEntry
                {
                    Id = Guid.NewGuid().ToString("N").Substring(0, 12),
                    FullPath = fullPath,
                    FileName = Path.GetFileName(fullPath),
                    Url = url ?? "",
                    State = "completed",
                    BytesReceived = sz,
                    TotalBytes = sz,
                    TimestampMs = NowMs()
                };
                _items.Insert(0, e);
                if (_items.Count > 50) _items.RemoveRange(50, _items.Count - 50);
                SaveLocked();
            }
        }

        public static void Update(DownloadEntry entry, long recv, long total, string state, string fullPath)
        {
            if (entry == null) return;
            lock (_lock)
            {
                EnsureLoaded();
                entry.BytesReceived = recv;
                if (total > 0) entry.TotalBytes = total;
                if (!string.IsNullOrEmpty(fullPath))
                {
                    entry.FullPath = fullPath;
                    entry.FileName = Path.GetFileName(fullPath);
                }
                bool changedState = (entry.State != state);
                entry.State = state;
                if (changedState || state != "downloading") SaveLocked();
            }
        }

        public static void ClearCompleted()
        {
            lock (_lock)
            {
                EnsureLoaded();
                _items.RemoveAll(delegate (DownloadEntry e) { return e.State != "downloading"; });
                SaveLocked();
            }
        }

        public static double GetActiveProgress(out bool hasActive)
        {
            hasActive = false;
            long recv = 0, total = 0;
            lock (_lock)
            {
                EnsureLoaded();
                for (int i = 0; i < _items.Count; i++)
                {
                    if (_items[i].State == "downloading")
                    {
                        hasActive = true;
                        recv += Math.Max(0, _items[i].BytesReceived);
                        if (_items[i].TotalBytes > 0) total += _items[i].TotalBytes;
                    }
                }
            }
            if (!hasActive || total <= 0) return -1;
            return Math.Max(0.0, Math.Min(1.0, (double)recv / total));
        }

        public static string FormatBytes(long b)
        {
            if (b <= 0) return "0 Б";
            if (b < 1024) return b + " Б";
            if (b < 1024 * 1024) return (b / 1024.0).ToString("0.0") + " КБ";
            if (b < 1024L * 1024 * 1024) return (b / (1024.0 * 1024.0)).ToString("0.0") + " МБ";
            return (b / (1024.0 * 1024.0 * 1024.0)).ToString("0.00") + " ГБ";
        }
    }

    internal sealed class DownloadsPopover : Form
    {
        [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        private bool _dark = true;
        private Color _accent = Color.FromArgb(15, 118, 110);
        private const int PopW = 340;
        private List<DownloadEntry> _list = new List<DownloadEntry>();
        private List<Rectangle> _rowRects = new List<Rectangle>();
        private List<Rectangle> _folderRects = new List<Rectangle>();
        private Rectangle _openDirRect;
        private Rectangle _clearRect;
        private int _hovRow = -1;
        private int _hovFolder = -1;
        private bool _hovDir;
        private bool _hovClear;
        private DateTime _lastHideUtc = DateTime.MinValue;

        public DownloadsPopover()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            DoubleBuffered = true;
            Size = new Size(PopW, 200);
            KeyPreview = true;
            Deactivate += delegate { if (Visible) { _lastHideUtc = DateTime.UtcNow; PopoverAnimator.HideSmooth(this); } };
            KeyDown += delegate (object s, KeyEventArgs ke) { if (ke.KeyCode == Keys.Escape) { _lastHideUtc = DateTime.UtcNow; Hide(); } };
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

        public void ToggleFromAnchor(Control anchor, Form owner, bool dark, Color accent)
        {
            if (Visible)
            {
                _lastHideUtc = DateTime.UtcNow;
                PopoverAnimator.HideSmooth(this);
                return;
            }
            if ((DateTime.UtcNow - _lastHideUtc).TotalMilliseconds < 220) return;
            _dark = dark;
            _accent = accent;
            RefreshData();
            if (owner != null && Owner != owner) Owner = owner;
            Point pt = anchor.PointToScreen(new Point(anchor.Width / 2, anchor.Height));
            Rectangle wa = Screen.FromControl(anchor).WorkingArea;
            int barBottom = anchor.Parent != null
                ? anchor.Parent.PointToScreen(new Point(0, anchor.Parent.Height)).Y
                : pt.Y;
            int x = Math.Max(wa.Left + 8, Math.Min(wa.Right - PopW - 8, pt.X - PopW + 24));
            int y = Math.Min(wa.Bottom - Height - 8, barBottom + 6);
            if (!IsHandleCreated) CreateHandle();
            try { int p = 2; DwmSetWindowAttribute(Handle, 33, ref p, sizeof(int)); } catch { }
            PopoverAnimator.ShowSmooth(this, x, y);
        }

        public void RefreshData()
        {
            _list = DownloadsStore.GetAll();
            int shown = Math.Min(6, _list.Count);
            int h = shown == 0 ? 132 : (56 + shown * 52 + 12);
            Size = new Size(PopW, h);
            _rowRects.Clear();
            _folderRects.Clear();
            for (int i = 0; i < shown; i++)
            {
                int ry = 54 + i * 52;
                _rowRects.Add(new Rectangle(12, ry, PopW - 24, 46));
                _folderRects.Add(new Rectangle(PopW - 44, ry + 10, 26, 26));
            }
            _openDirRect = new Rectangle(_list.Count > 0 ? (PopW - 134) : (PopW - 82), 16, 68, 24);
            _clearRect = new Rectangle(PopW - 62, 16, 50, 24);
            BackColor = _dark ? Color.FromArgb(32, 33, 38) : Color.White;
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
            int hr = -1, hf = -1;
            for (int i = 0; i < _rowRects.Count; i++)
            {
                if (_folderRects[i].Contains(e.Location)) { hf = i; break; }
                if (_rowRects[i].Contains(e.Location)) { hr = i; break; }
            }
            bool hd = _openDirRect.Contains(e.Location);
            bool hc = _list.Count > 0 && _clearRect.Contains(e.Location);
            if (hr != _hovRow || hf != _hovFolder || hd != _hovDir || hc != _hovClear)
            {
                _hovRow = hr; _hovFolder = hf; _hovDir = hd; _hovClear = hc;
                Cursor = (hr >= 0 || hf >= 0 || hd || hc) ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (_openDirRect.Contains(e.Location))
            {
                try { Process.Start("explorer.exe", DownloadsStore.DownloadsFolder); } catch { }
                Hide();
                return;
            }
            if (_list.Count > 0 && _clearRect.Contains(e.Location))
            {
                DownloadsStore.ClearCompleted();
                RefreshData();
                return;
            }
            for (int i = 0; i < _folderRects.Count; i++)
            {
                if (_folderRects[i].Contains(e.Location))
                {
                    string fp = _list[i].FullPath;
                    try
                    {
                        if (!string.IsNullOrEmpty(fp) && File.Exists(fp))
                            Process.Start("explorer.exe", "/select,\"" + fp + "\"");
                        else
                            Process.Start("explorer.exe", DownloadsStore.DownloadsFolder);
                    }
                    catch { }
                    Hide();
                    return;
                }
                if (_rowRects[i].Contains(e.Location))
                {
                    DownloadEntry en = _list[i];
                    if (en.State == "completed" && !string.IsNullOrEmpty(en.FullPath) && File.Exists(en.FullPath))
                    {
                        try { Process.Start(en.FullPath); } catch { }
                        Hide();
                    }
                    return;
                }
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            Color bg = _dark ? Color.FromArgb(32, 33, 38) : Color.White;
            Color card = _dark ? Color.FromArgb(43, 45, 52) : Color.FromArgb(243, 245, 248);
            Color hov = _dark ? Color.FromArgb(52, 55, 64) : Color.FromArgb(234, 238, 244);
            Color border = _dark ? Color.FromArgb(62, 65, 74) : Color.FromArgb(222, 227, 234);
            Color fg = _dark ? Color.FromArgb(240, 242, 246) : Color.FromArgb(24, 28, 36);
            Color muted = _dark ? Color.FromArgb(154, 160, 170) : Color.FromArgb(100, 110, 124);

            g.Clear(bg);
            using (Pen bp = new Pen(border, 1f))
                g.DrawRectangle(bp, 0, 0, Width - 1, Height - 1);

            using (Font ft = new Font("Segoe UI", 10.5f, FontStyle.Bold))
            using (SolidBrush tb = new SolidBrush(fg))
                g.DrawString("Загрузки", ft, tb, new PointF(14, 17));

            using (Font fl = new Font("Segoe UI", 8.2f, FontStyle.Bold))
            using (StringFormat csf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            {
                if (_hovDir)
                    using (GraphicsPath dp = RoundRect(_openDirRect, 7))
                    using (SolidBrush db = new SolidBrush(hov))
                        g.FillPath(db, dp);
                using (SolidBrush ab = new SolidBrush(_accent))
                    g.DrawString("Папка", fl, ab, _openDirRect, csf);

                if (_list.Count > 0)
                {
                    if (_hovClear)
                        using (GraphicsPath cp = RoundRect(_clearRect, 7))
                        using (SolidBrush cb = new SolidBrush(hov))
                            g.FillPath(cb, cp);
                    using (SolidBrush mb = new SolidBrush(muted))
                        g.DrawString("Очист.", fl, mb, _clearRect, csf);
                }
            }

            if (_list.Count == 0)
            {
                using (Font fe = new Font("Segoe UI", 9.2f))
                using (SolidBrush mb = new SolidBrush(muted))
                using (StringFormat csf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    g.DrawString("Пока нет загрузок", fe, mb, new RectangleF(0, 52, Width, Height - 60), csf);
                return;
            }

            using (StringFormat esf = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
            using (Font fn = new Font("Segoe UI", 8.9f, FontStyle.Bold))
            using (Font fs = new Font("Segoe UI", 7.8f))
            {
                for (int i = 0; i < _rowRects.Count; i++)
                {
                    DownloadEntry en = _list[i];
                    Rectangle r = _rowRects[i];
                    using (GraphicsPath rp = RoundRect(r, 10))
                    using (SolidBrush rbr = new SolidBrush((i == _hovRow || i == _hovFolder) ? hov : card))
                        g.FillPath(rbr, rp);

                    // Иконка файла
                    Rectangle ic = new Rectangle(r.Left + 10, r.Top + 10, 26, 26);
                    using (GraphicsPath ip = RoundRect(ic, 7))
                    using (SolidBrush ib = new SolidBrush(Color.FromArgb(40, _accent.R, _accent.G, _accent.B)))
                        g.FillPath(ib, ip);
                    using (Pen p = new Pen(_accent, 1.6f))
                    {
                        p.StartCap = LineCap.Round;
                        p.EndCap = LineCap.Round;
                        g.DrawLine(p, ic.Left + 13, ic.Top + 7, ic.Left + 13, ic.Top + 16);
                        g.DrawLines(p, new PointF[] {
                            new PointF(ic.Left + 9, ic.Top + 13),
                            new PointF(ic.Left + 13, ic.Top + 17),
                            new PointF(ic.Left + 17, ic.Top + 13)
                        });
                    }

                    int tx = r.Left + 44;
                    int tw = r.Width - 82;
                    using (SolidBrush nb = new SolidBrush(fg))
                        g.DrawString(en.FileName, fn, nb, new RectangleF(tx, r.Top + 7, tw, 17), esf);

                    string sub;
                    Color subCol = muted;
                    if (en.State == "downloading")
                    {
                        if (en.TotalBytes > 0)
                        {
                            int pct = (int)Math.Min(100, Math.Round(100.0 * en.BytesReceived / en.TotalBytes));
                            sub = pct + "% · " + DownloadsStore.FormatBytes(en.BytesReceived) + " / " + DownloadsStore.FormatBytes(en.TotalBytes);
                            Rectangle barBg = new Rectangle(tx, r.Top + 37, tw, 3);
                            int bw = Math.Max(2, (int)Math.Round(tw * Math.Min(1.0, (double)en.BytesReceived / en.TotalBytes)));
                            using (SolidBrush bbg = new SolidBrush(border)) g.FillRectangle(bbg, barBg);
                            using (SolidBrush bfg = new SolidBrush(_accent)) g.FillRectangle(bfg, tx, r.Top + 37, bw, 3);
                        }
                        else sub = "Загрузка… " + DownloadsStore.FormatBytes(en.BytesReceived);
                        subCol = _accent;
                    }
                    else if (en.State == "completed")
                    {
                        sub = "Готово · " + DownloadsStore.FormatBytes(en.TotalBytes > 0 ? en.TotalBytes : en.BytesReceived);
                    }
                    else if (en.State == "cancelled") sub = "Отменено";
                    else { sub = "Ошибка загрузки"; subCol = Color.FromArgb(248, 113, 113); }

                    using (SolidBrush sb = new SolidBrush(subCol))
                        g.DrawString(sub, fs, sb, new RectangleF(tx, r.Top + 23, tw, 14), esf);

                    // Кнопка «показать в папке»
                    Rectangle fr = _folderRects[i];
                    if (i == _hovFolder)
                        using (GraphicsPath fp = RoundRect(fr, 7))
                        using (SolidBrush fbr = new SolidBrush(Color.FromArgb(40, _accent.R, _accent.G, _accent.B)))
                            g.FillPath(fbr, fp);
                    using (Pen fp = new Pen(i == _hovFolder ? _accent : muted, 1.4f))
                    {
                        g.DrawRectangle(fp, fr.Left + 6, fr.Top + 9, 14, 10);
                        g.DrawLine(fp, fr.Left + 6, fr.Top + 9, fr.Left + 10, fr.Top + 6);
                        g.DrawLine(fp, fr.Left + 10, fr.Top + 6, fr.Left + 13, fr.Top + 9);
                    }
                }
            }
        }
    }

    // ── DPAPI Password Store & Popover ──────────────────────────────────────
    internal sealed class SavedPassword
    {
        public string Id = "";
        public string Site = "";
        public string Login = "";
        public string PasswordEnc = "";
        public long UpdatedMs;
    }

    internal static class PasswordStore
    {
        public const string CaptureScript =
            "(function(){try{" +
            "if(window.__tlPwCap)return;window.__tlPwCap=true;" +
            "var lastSent='';" +
            "var rememberLg=function(el){try{if(!el||!el.value)return;var t=(el.type||'text').toLowerCase();if(t==='password'||t==='hidden'||t==='checkbox'||t==='radio'||t==='submit'||t==='button')return;var v=el.value.trim();if(v.length>=2&&v.length<=120){var n=((el.name||'')+' '+(el.id||'')+' '+(el.placeholder||'')+' '+(el.autocomplete||'')).toLowerCase();if(t==='email'||n.indexOf('user')>=0||n.indexOf('login')>=0||n.indexOf('mail')>=0||n.indexOf('phone')>=0||n.indexOf('account')>=0){try{sessionStorage.setItem('__tl_last_lg',v);}catch(e){}}}}catch(e){}};" +
            "document.addEventListener('change',function(e){rememberLg(e.target);},true);" +
            "document.addEventListener('input',function(e){rememberLg(e.target);},true);" +
            "var send=function(root){try{" +
            "var pws=(root||document).querySelectorAll('input[type=\"password\"]');" +
            "if(!pws.length)pws=document.querySelectorAll('input[type=\"password\"]');" +
            "var pw=null;for(var i=0;i<pws.length;i++){if(pws[i].value&&pws[i].value.length>0){pw=pws[i];break;}}" +
            "if(!pw)return;" +
            "var form=pw.form||root||document;var lg='';" +
            "var ins=form.querySelectorAll('input[type=\"email\"],input[type=\"text\"],input[type=\"tel\"],input:not([type])');" +
            "for(var j=0;j<ins.length;j++){var el=ins[j];if(el===pw||!el.value)continue;var n=((el.name||'')+' '+(el.id||'')+' '+(el.placeholder||'')+' '+(el.autocomplete||'')).toLowerCase();" +
            "if(el.type==='email'||n.indexOf('user')>=0||n.indexOf('login')>=0||n.indexOf('mail')>=0||n.indexOf('phone')>=0||!lg){lg=el.value.trim();if(el.type==='email'||n.indexOf('user')>=0||n.indexOf('login')>=0||n.indexOf('mail')>=0)break;}}" +
            "if(!lg){try{lg=sessionStorage.getItem('__tl_last_lg')||'';}catch(e){}}" +
            "var key=location.hostname+'|'+lg+'|'+pw.value;" +
            "if(key===lastSent)return;lastSent=key;" +
            "if(window.chrome&&window.chrome.webview)window.chrome.webview.postMessage(JSON.stringify({action:'tl_save_password',site:location.hostname,login:lg,pass:pw.value}));" +
            "}catch(e){}};" +
            "document.addEventListener('submit',function(e){if(e&&e.target)send(e.target);},true);" +
            "document.addEventListener('keydown',function(e){if(e&&e.key==='Enter'&&e.target&&e.target.type==='password')send(e.target.form||document);},true);" +
            "document.addEventListener('click',function(e){try{var b=e.target&&e.target.closest?e.target.closest('button,[type=\"submit\"],[role=\"button\"]'):null;if(b)send(b.form||document);}catch(er){}},true);" +
            "}catch(e){}})();";

        private static readonly string DataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "TerraLume");
        private static readonly string FilePath = Path.Combine(DataDir, "passwords.json");
        private static readonly object _lock = new object();

        public static string NormalizeSite(string raw)
        {
            string s = (raw ?? "").Trim().ToLowerInvariant();
            if (s.StartsWith("http://") || s.StartsWith("https://"))
            {
                Uri u;
                if (Uri.TryCreate(s, UriKind.Absolute, out u))
                    s = (u.Host ?? "").ToLowerInvariant();
            }
            if (s.StartsWith("www.")) s = s.Substring(4);
            int sl = s.IndexOf('/');
            if (sl > 0) s = s.Substring(0, sl);
            return s.Trim();
        }

        public static string Encrypt(string plain)
        {
            if (string.IsNullOrEmpty(plain)) return "";
            byte[] data = Encoding.UTF8.GetBytes(plain);
            byte[] enc = ProtectedData.Protect(data, null, DataProtectionScope.CurrentUser);
            return Convert.ToBase64String(enc);
        }

        public static string Decrypt(string b64)
        {
            if (string.IsNullOrEmpty(b64)) return "";
            try
            {
                byte[] enc = Convert.FromBase64String(b64);
                byte[] data = ProtectedData.Unprotect(enc, null, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(data);
            }
            catch { return ""; }
        }

        public static string GenerateStrongPassword(int len)
        {
            const string chars = "abcdefghijkmnpqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789!@#$%&*_-";
            byte[] buf = new byte[len];
            using (RNGCryptoServiceProvider rng = new RNGCryptoServiceProvider())
                rng.GetBytes(buf);
            StringBuilder sb = new StringBuilder(len);
            for (int i = 0; i < len; i++)
                sb.Append(chars[buf[i] % chars.Length]);
            return sb.ToString();
        }

        public static List<SavedPassword> Load()
        {
            lock (_lock)
            {
                List<SavedPassword> list = new List<SavedPassword>();
                try
                {
                    if (!File.Exists(FilePath)) return list;
                    string json = File.ReadAllText(FilePath, Encoding.UTF8);
                    JavaScriptSerializer js = new JavaScriptSerializer();
                    object[] arr = js.DeserializeObject(json) as object[];
                    if (arr == null) return list;
                    for (int i = 0; i < arr.Length; i++)
                    {
                        Dictionary<string, object> d = arr[i] as Dictionary<string, object>;
                        if (d == null) continue;
                        SavedPassword sp = new SavedPassword();
                        object v;
                        if (d.TryGetValue("id", out v)) sp.Id = Convert.ToString(v) ?? "";
                        if (d.TryGetValue("site", out v)) sp.Site = Convert.ToString(v) ?? "";
                        if (d.TryGetValue("login", out v)) sp.Login = Convert.ToString(v) ?? "";
                        if (d.TryGetValue("pw", out v)) sp.PasswordEnc = Convert.ToString(v) ?? "";
                        if (d.TryGetValue("ts", out v) && v != null) try { sp.UpdatedMs = Convert.ToInt64(v); } catch { }
                        if (!string.IsNullOrEmpty(sp.Site)) list.Add(sp);
                    }
                }
                catch { }
                return list;
            }
        }

        private static void SaveLocked(List<SavedPassword> list)
        {
            try
            {
                Directory.CreateDirectory(DataDir);
                List<Dictionary<string, object>> arr = new List<Dictionary<string, object>>();
                for (int i = 0; i < list.Count; i++)
                {
                    Dictionary<string, object> d = new Dictionary<string, object>();
                    d["id"] = list[i].Id ?? "";
                    d["site"] = list[i].Site ?? "";
                    d["login"] = list[i].Login ?? "";
                    d["pw"] = list[i].PasswordEnc ?? "";
                    d["ts"] = list[i].UpdatedMs;
                    arr.Add(d);
                }
                JavaScriptSerializer js = new JavaScriptSerializer();
                string tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, js.Serialize(arr), new UTF8Encoding(false));
                if (File.Exists(FilePath)) File.Delete(FilePath);
                File.Move(tmp, FilePath);
            }
            catch { }
        }

        public static void AddOrUpdate(string site, string login, string plainPassword)
        {
            string s = NormalizeSite(site);
            string lg = (login ?? "").Trim();
            if (string.IsNullOrEmpty(s) || string.IsNullOrEmpty(plainPassword)) return;
            lock (_lock)
            {
                List<SavedPassword> list = Load();
                SavedPassword existing = null;
                for (int i = 0; i < list.Count; i++)
                {
                    if (string.Equals(list[i].Site, s, StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(list[i].Login, lg, StringComparison.OrdinalIgnoreCase))
                    { existing = list[i]; break; }
                }
                long now = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
                if (existing != null)
                {
                    existing.PasswordEnc = Encrypt(plainPassword);
                    existing.UpdatedMs = now;
                }
                else
                {
                    list.Insert(0, new SavedPassword
                    {
                        Id = Guid.NewGuid().ToString("N").Substring(0, 12),
                        Site = s,
                        Login = lg,
                        PasswordEnc = Encrypt(plainPassword),
                        UpdatedMs = now
                    });
                }
                SaveLocked(list);
            }
        }

        public static void Delete(string id)
        {
            if (string.IsNullOrEmpty(id)) return;
            lock (_lock)
            {
                List<SavedPassword> list = Load();
                list.RemoveAll(delegate (SavedPassword p) { return p.Id == id; });
                SaveLocked(list);
            }
        }

        public static bool HasForHost(string url)
        {
            string h = NormalizeSite(url);
            if (string.IsNullOrEmpty(h)) return false;
            List<SavedPassword> list = Load();
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i].Site, h, StringComparison.OrdinalIgnoreCase) ||
                    h.EndsWith("." + list[i].Site, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }
    }

    internal sealed class PasswordsPopover : Form
    {
        public event Action<string, string> AutofillRequested;
        public event Action SavedChanged;

        [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        private const int PopW = 340;
        private const int PopH = 380;

        private bool _dark = true;
        private Color _accent = Color.FromArgb(15, 118, 110);
        private string _currentHost = "";
        private string _revealedId = "";
        private DateTime _lastHideUtc = DateTime.MinValue;

        private readonly TextBox _searchBox;
        private readonly Panel _listPanel;
        private readonly Label _countLbl;
        private readonly Label _titleLbl;
        private readonly Label _toastLbl;
        private readonly Timer _toastTimer;

        public PasswordsPopover()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            Size = new Size(PopW, PopH);
            KeyPreview = true;
            Deactivate += delegate { if (Visible) { _lastHideUtc = DateTime.UtcNow; PopoverAnimator.HideSmooth(this); } };
            KeyDown += delegate (object s, KeyEventArgs ke) { if (ke.KeyCode == Keys.Escape) { _lastHideUtc = DateTime.UtcNow; Hide(); } };

            _titleLbl = new Label
            {
                Text = "Менеджер паролей",
                Font = new Font("Segoe UI", 10.5f, FontStyle.Bold),
                Location = new Point(14, 14),
                Size = new Size(230, 24)
            };
            Controls.Add(_titleLbl);

            _countLbl = new Label
            {
                Text = "",
                Font = new Font("Segoe UI", 8f, FontStyle.Bold),
                TextAlign = ContentAlignment.MiddleRight,
                Location = new Point(PopW - 94, 15),
                Size = new Size(80, 22)
            };
            Controls.Add(_countLbl);

            _searchBox = new TextBox
            {
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Segoe UI", 9f),
                Location = new Point(14, 48),
                Size = new Size(PopW - 28, 24)
            };
            _searchBox.TextChanged += delegate { RebuildList(); };
            Controls.Add(_searchBox);

            _listPanel = new Panel
            {
                Location = new Point(10, 80),
                Size = new Size(PopW - 20, PopH - 110),
                AutoScroll = true
            };
            Controls.Add(_listPanel);

            _toastLbl = new Label
            {
                Text = "",
                Font = new Font("Segoe UI", 8f, FontStyle.Bold),
                Location = new Point(14, PopH - 26),
                Size = new Size(PopW - 28, 18),
                TextAlign = ContentAlignment.MiddleCenter
            };
            Controls.Add(_toastLbl);

            _toastTimer = new Timer { Interval = 1600 };
            _toastTimer.Tick += delegate { _toastTimer.Stop(); _toastLbl.Text = ""; };

            Paint += delegate (object s, PaintEventArgs pe)
            {
                Color bcol = _dark ? Color.FromArgb(62, 65, 74) : Color.FromArgb(222, 227, 234);
                using (Pen p = new Pen(bcol, 1f))
                    pe.Graphics.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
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

        private void ShowToast(string msg)
        {
            _toastLbl.Text = msg;
            _toastTimer.Stop();
            _toastTimer.Start();
        }

        public void ToggleFromAnchor(Control anchor, Form owner, bool dark, Color accent, string currentUrl)
        {
            if (Visible) { _lastHideUtc = DateTime.UtcNow; Hide(); return; }
            if ((DateTime.UtcNow - _lastHideUtc).TotalMilliseconds < 220) return;
            _dark = dark;
            _accent = accent;
            _currentHost = PasswordStore.NormalizeSite(currentUrl);
            _revealedId = "";
            ApplyTheme();
            RebuildList();
            if (owner != null && Owner != owner) Owner = owner;
            Point pt = anchor.PointToScreen(new Point(anchor.Width / 2, anchor.Height));
            Rectangle wa = Screen.FromControl(anchor).WorkingArea;
            int barBottom = anchor.Parent != null
                ? anchor.Parent.PointToScreen(new Point(0, anchor.Parent.Height)).Y
                : pt.Y;
            int x = Math.Max(wa.Left + 8, Math.Min(wa.Right - PopW - 8, pt.X - PopW + 24));
            int y = Math.Min(wa.Bottom - PopH - 8, barBottom + 6);
            if (!IsHandleCreated) CreateHandle();
            try { int p = 2; DwmSetWindowAttribute(Handle, 33, ref p, sizeof(int)); } catch { }
            PopoverAnimator.ShowSmooth(this, x, y);
        }

        private void ApplyTheme()
        {
            Color bg = _dark ? Color.FromArgb(32, 33, 38) : Color.White;
            Color card = _dark ? Color.FromArgb(43, 45, 52) : Color.FromArgb(243, 245, 248);
            Color fg = _dark ? Color.FromArgb(240, 242, 246) : Color.FromArgb(24, 28, 36);
            Color muted = _dark ? Color.FromArgb(154, 160, 170) : Color.FromArgb(100, 110, 124);
            BackColor = bg;
            _titleLbl.ForeColor = fg;
            _titleLbl.BackColor = bg;
            _countLbl.ForeColor = muted;
            _countLbl.BackColor = bg;
            _searchBox.BackColor = card;
            _searchBox.ForeColor = fg;
            _listPanel.BackColor = bg;
            _toastLbl.BackColor = bg;
            _toastLbl.ForeColor = _accent;
            Invalidate();
        }

        private void RebuildList()
        {
            _listPanel.Controls.Clear();
            List<SavedPassword> all = PasswordStore.Load();
            _countLbl.Text = all.Count > 0 ? (all.Count + " сохр.") : "Авто";
            string q = (_searchBox.Text ?? "").Trim().ToLowerInvariant();
            List<SavedPassword> filtered = new List<SavedPassword>();
            for (int i = 0; i < all.Count; i++)
            {
                if (q.Length == 0 ||
                    all[i].Site.ToLowerInvariant().Contains(q) ||
                    all[i].Login.ToLowerInvariant().Contains(q))
                    filtered.Add(all[i]);
            }

            Color card = _dark ? Color.FromArgb(43, 45, 52) : Color.FromArgb(243, 245, 248);
            Color fg = _dark ? Color.FromArgb(240, 242, 246) : Color.FromArgb(24, 28, 36);
            Color muted = _dark ? Color.FromArgb(154, 160, 170) : Color.FromArgb(100, 110, 124);

            if (filtered.Count == 0)
            {
                Label emp = new Label
                {
                    Text = q.Length > 0
                        ? "Ничего не найдено"
                        : "Пароли появятся здесь автоматически\r\nпри входе на сайты",
                    Font = new Font("Segoe UI", 8.8f),
                    ForeColor = muted,
                    TextAlign = ContentAlignment.MiddleCenter,
                    Dock = DockStyle.Fill
                };
                _listPanel.Controls.Add(emp);
                return;
            }

            int y = 2;
            int rowW = _listPanel.Width - (filtered.Count > 4 ? 20 : 6);
            for (int i = 0; i < filtered.Count; i++)
            {
                SavedPassword sp = filtered[i];
                bool isMatch = !string.IsNullOrEmpty(_currentHost) &&
                    (string.Equals(sp.Site, _currentHost, StringComparison.OrdinalIgnoreCase) ||
                     _currentHost.EndsWith("." + sp.Site, StringComparison.OrdinalIgnoreCase));
                bool revealed = (_revealedId == sp.Id);

                Panel row = new Panel
                {
                    Location = new Point(2, y),
                    Size = new Size(rowW, 60),
                    BackColor = isMatch ? Color.FromArgb(_dark ? 48 : 26, _accent.R, _accent.G, _accent.B) : card
                };
                Label ls = new Label
                {
                    Text = sp.Site,
                    Font = new Font("Segoe UI", 8.8f, FontStyle.Bold),
                    ForeColor = fg,
                    Location = new Point(10, 6),
                    Size = new Size(rowW - 120, 16),
                    AutoEllipsis = true
                };
                Label ll = new Label
                {
                    Text = string.IsNullOrEmpty(sp.Login) ? "(без логина)" : sp.Login,
                    Font = new Font("Segoe UI", 7.9f),
                    ForeColor = muted,
                    Location = new Point(10, 22),
                    Size = new Size(rowW - 120, 15),
                    AutoEllipsis = true
                };
                Label lp = new Label
                {
                    Text = revealed ? PasswordStore.Decrypt(sp.PasswordEnc) : "••••••••••",
                    Font = new Font("Consolas", 8f),
                    ForeColor = revealed ? _accent : muted,
                    Location = new Point(10, 39),
                    Size = new Size(rowW - 120, 15),
                    AutoEllipsis = true
                };

                Button bFill = MakeMiniBtn("Вст.", rowW - 108, 7, 36, 22, _accent, Color.White);
                bFill.Click += delegate
                {
                    string pw = PasswordStore.Decrypt(sp.PasswordEnc);
                    if (AutofillRequested != null) AutofillRequested(sp.Login, pw);
                    Hide();
                };
                Button bCopy = MakeMiniBtn("Коп.", rowW - 68, 7, 38, 22, card, fg);
                bCopy.Click += delegate
                {
                    string pw = PasswordStore.Decrypt(sp.PasswordEnc);
                    try { Clipboard.SetText(pw); ShowToast("Пароль скопирован"); } catch { }
                };
                Button bDel = MakeMiniBtn("×", rowW - 26, 7, 20, 22, card, Color.FromArgb(248, 113, 113));
                bDel.Click += delegate
                {
                    PasswordStore.Delete(sp.Id);
                    RebuildList();
                    if (SavedChanged != null) SavedChanged();
                    ShowToast("Удалено");
                };
                Button bEye = MakeMiniBtn(revealed ? "Скрыть" : "Показ.", rowW - 68, 33, 62, 20, card, muted);
                bEye.Click += delegate
                {
                    _revealedId = (_revealedId == sp.Id) ? "" : sp.Id;
                    RebuildList();
                };

                row.Controls.AddRange(new Control[] { ls, ll, lp, bFill, bCopy, bDel, bEye });
                _listPanel.Controls.Add(row);
                y += 66;
            }
        }

        private static Button MakeMiniBtn(string text, int x, int y, int w, int h, Color bg, Color fg)
        {
            Button b = new Button
            {
                Text = text,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 7.2f, FontStyle.Bold),
                Location = new Point(x, y),
                Size = new Size(w, h),
                BackColor = bg,
                ForeColor = fg,
                Cursor = Cursors.Hand
            };
            b.FlatAppearance.BorderSize = 0;
            return b;
        }
    }

    // ── Анимация полёта файла в иконку «Загрузки» ───────────────────────────
    internal sealed class DownloadFlyForm : Form
    {
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        private readonly Timer _timer;
        private readonly PointF _p0;
        private readonly PointF _p1;
        private readonly PointF _p2;
        private readonly Color _accent;
        private readonly bool _dark;
        private readonly string _ext;
        private readonly Action _onLanded;
        private int _tick;
        private const int TotalTicks = 30; // ~450ms @ ~66fps
        private const int BaseSize = 52;

        private DownloadFlyForm(Point startScreen, Point endScreen, Color accent, bool dark, string fileName, Action onLanded)
        {
            _p0 = new PointF(startScreen.X, startScreen.Y);
            _p2 = new PointF(endScreen.X, endScreen.Y);
            float ctrlX = (_p0.X + _p2.X) * 0.5f + 40f;
            float ctrlY = Math.Min(_p0.Y, _p2.Y) - 90f;
            _p1 = new PointF(ctrlX, ctrlY);
            _accent = accent;
            _dark = dark;
            _onLanded = onLanded;
            string e = "";
            try { e = (Path.GetExtension(fileName ?? "") ?? "").TrimStart('.').ToUpperInvariant(); } catch { }
            if (e.Length > 4) e = e.Substring(0, 4);
            _ext = e;

            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            DoubleBuffered = true;
            Size = new Size(BaseSize, BaseSize);
            BackColor = Color.Magenta;
            TransparencyKey = Color.Magenta;

            _timer = new Timer { Interval = 15 };
            _timer.Tick += OnTick;
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                // WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT
                cp.ExStyle |= 0x00000080 | 0x08000000 | 0x00000020;
                return cp;
            }
        }

        public static void Play(Form owner, Control targetBtn, Color accent, bool dark, string fileName, Action onLanded)
        {
            try
            {
                if (owner == null || owner.IsDisposed || targetBtn == null || targetBtn.IsDisposed) return;
                Point start = Cursor.Position;
                Rectangle ownerRect = owner.Bounds;
                if (!ownerRect.Contains(start))
                    start = new Point(ownerRect.Left + ownerRect.Width / 2, ownerRect.Top + ownerRect.Height / 2);
                Point end = targetBtn.PointToScreen(new Point(targetBtn.Width / 2, targetBtn.Height / 2));

                DownloadFlyForm f = new DownloadFlyForm(start, end, accent, dark, fileName, onLanded);
                f.Location = new Point(start.X - BaseSize / 2, start.Y - BaseSize / 2);
                if (!f.IsHandleCreated) f.CreateHandle();
                SetWindowPos(f.Handle, new IntPtr(-1), f.Left, f.Top, BaseSize, BaseSize, 0x0010 | 0x0040);
                f._timer.Start();
            }
            catch { }
        }

        private void OnTick(object sender, EventArgs e)
        {
            _tick++;
            double t = Math.Min(1.0, (double)_tick / TotalTicks);
            // Smooth cubic ease-in-out
            double ease = t < 0.5 ? 2.0 * t * t : 1.0 - Math.Pow(-2.0 * t + 2.0, 2.0) / 2.0;
            double inv = 1.0 - ease;
            float cx = (float)(inv * inv * _p0.X + 2.0 * inv * ease * _p1.X + ease * ease * _p2.X);
            float cy = (float)(inv * inv * _p0.Y + 2.0 * inv * ease * _p1.Y + ease * ease * _p2.Y);

            int sz = Math.Max(16, (int)Math.Round(BaseSize * (1.0 - 0.62 * ease)));
            if (!IsDisposed && IsHandleCreated)
            {
                SetWindowPos(Handle, new IntPtr(-1), (int)Math.Round(cx - sz * 0.5f), (int)Math.Round(cy - sz * 0.5f), sz, sz, 0x0010 | 0x0040);
                Invalidate();
            }
            if (t >= 1.0)
            {
                _timer.Stop();
                if (_onLanded != null)
                    try { _onLanded(); } catch { }
                Close();
                Dispose();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Color.Magenta);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            float w = Width - 4f, h = Height - 4f;
            float x = 2f, y = 2f;
            float rad = Math.Max(4f, Math.Min(w, h) * 0.26f);

            using (GraphicsPath gp = new GraphicsPath())
            {
                float d = rad * 2f;
                gp.AddArc(x, y, d, d, 180, 90);
                gp.AddArc(x + w - d, y, d, d, 270, 90);
                gp.AddArc(x + w - d, y + h - d, d, d, 0, 90);
                gp.AddArc(x, y + h - d, d, d, 90, 90);
                gp.CloseFigure();

                using (SolidBrush br = new SolidBrush(_accent))
                    g.FillPath(br, gp);
                using (Pen bp = new Pen(Color.FromArgb(215, 255, 255, 255), 1.6f))
                    g.DrawPath(bp, gp);
            }

            if (Width >= 28 && !string.IsNullOrEmpty(_ext))
            {
                float fsz = Math.Max(6.5f, Width * 0.19f);
                using (Font f = new Font("Segoe UI", fsz, FontStyle.Bold))
                using (SolidBrush wb = new SolidBrush(Color.White))
                using (StringFormat csf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    g.DrawString(_ext, f, wb, new RectangleF(x, y, w, h), csf);
            }
            else
            {
                using (Pen p = new Pen(Color.White, Math.Max(1.4f, Width * 0.06f)))
                {
                    p.StartCap = LineCap.Round;
                    p.EndCap = LineCap.Round;
                    float mid = Width * 0.5f;
                    g.DrawLine(p, mid, Height * 0.28f, mid, Height * 0.64f);
                    g.DrawLines(p, new PointF[] {
                        new PointF(mid - Width * 0.16f, Height * 0.50f),
                        new PointF(mid, Height * 0.66f),
                        new PointF(mid + Width * 0.16f, Height * 0.50f)
                    });
                }
            }
        }
    }
}
