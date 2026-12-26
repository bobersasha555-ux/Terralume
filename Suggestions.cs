using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace TerraLume
{
    internal sealed class SuggestItem
    {
        public string Kind;   // "search" | "url" | "history"
        public string Label;
        public string SubText;
        public string Target;
    }

    internal static class HistoryStore
    {
        private const int MaxItems = 200;
        private static readonly string FilePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "TerraLume", "history.json");
        private static readonly object LockObj = new object();
        private static List<SuggestItem> _items;

        private static void EnsureLoaded()
        {
            if (_items != null) return;
            _items = new List<SuggestItem>();
            try
            {
                if (!File.Exists(FilePath)) return;
                string json = File.ReadAllText(FilePath, Encoding.UTF8).TrimStart('\uFEFF');
                JavaScriptSerializer js = new JavaScriptSerializer();
                object[] arr = js.DeserializeObject(json) as object[];
                if (arr == null) return;
                for (int i = 0; i < arr.Length; i++)
                {
                    Dictionary<string, object> d = arr[i] as Dictionary<string, object>;
                    if (d == null) continue;
                    object k, l, s, t;
                    string label = d.TryGetValue("label", out l) ? Convert.ToString(l) : "";
                    string target = d.TryGetValue("target", out t) ? Convert.ToString(t) : "";
                    if (string.IsNullOrEmpty(target)) continue;
                    _items.Add(new SuggestItem
                    {
                        Kind = d.TryGetValue("kind", out k) ? Convert.ToString(k) : "history",
                        Label = label,
                        SubText = d.TryGetValue("sub", out s) ? Convert.ToString(s) : "",
                        Target = target
                    });
                }
            }
            catch { }
        }

        public static void Add(string label, string target, bool isSearch)
        {
            if (string.IsNullOrEmpty(target)) return;
            if (target.StartsWith("terralume://newtab", StringComparison.OrdinalIgnoreCase) ||
                target.StartsWith("terralume://settings", StringComparison.OrdinalIgnoreCase) ||
                target.StartsWith("terralume://history", StringComparison.OrdinalIgnoreCase) ||
                target.StartsWith("about:", StringComparison.OrdinalIgnoreCase) ||
                target.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                return;

            lock (LockObj)
            {
                EnsureLoaded();
                for (int i = _items.Count - 1; i >= 0; i--)
                {
                    bool sameTarget = string.Equals(_items[i].Target, target, StringComparison.OrdinalIgnoreCase);
                    bool sameSearch = isSearch && _items[i].Kind == "search" && string.Equals(_items[i].Label, label, StringComparison.OrdinalIgnoreCase);
                    if (sameTarget || sameSearch)
                        _items.RemoveAt(i);
                }
                _items.Insert(0, new SuggestItem
                {
                    Kind = isSearch ? "search" : "history",
                    Label = string.IsNullOrEmpty(label) ? target : label,
                    SubText = isSearch ? "Недавний поиск" : target,
                    Target = target
                });
                if (_items.Count > MaxItems)
                    _items.RemoveRange(MaxItems, _items.Count - MaxItems);
                SaveLocked();
            }
        }

        public static void RemoveByTarget(string target)
        {
            if (string.IsNullOrEmpty(target)) return;
            lock (LockObj)
            {
                EnsureLoaded();
                int before = _items.Count;
                for (int i = _items.Count - 1; i >= 0; i--)
                {
                    if (string.Equals(_items[i].Target, target, StringComparison.OrdinalIgnoreCase))
                        _items.RemoveAt(i);
                }
                if (_items.Count != before)
                    SaveLocked();
            }
        }

        public static List<SuggestItem> GetAll()
        {
            lock (LockObj)
            {
                EnsureLoaded();
                return new List<SuggestItem>(_items);
            }
        }

        public static void ClearAll()
        {
            lock (LockObj)
            {
                EnsureLoaded();
                if (_items.Count > 0)
                {
                    _items.Clear();
                    SaveLocked();
                }
            }
        }

        public static List<SuggestItem> Match(string query, int limit)
        {
            List<SuggestItem> res = new List<SuggestItem>();
            string q = (query ?? "").Trim().ToLowerInvariant();
            lock (LockObj)
            {
                EnsureLoaded();
                if (q.Length == 0)
                {
                    // Когда строка пуста — сначала показываем именно историю поисков, затем недавние сайты
                    for (int i = 0; i < _items.Count && res.Count < limit; i++)
                    {
                        if (_items[i].Kind == "search")
                            res.Add(_items[i]);
                    }
                    for (int i = 0; i < _items.Count && res.Count < limit; i++)
                    {
                        if (_items[i].Kind != "search")
                            res.Add(_items[i]);
                    }
                    return res;
                }
                for (int i = 0; i < _items.Count && res.Count < limit; i++)
                {
                    SuggestItem it = _items[i];
                    if ((it.Label != null && it.Label.ToLowerInvariant().Contains(q)) ||
                        (it.Target != null && it.Target.ToLowerInvariant().Contains(q)))
                    {
                        res.Add(it);
                    }
                }
            }
            return res;
        }

        private static void SaveLocked()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                List<Dictionary<string, string>> arr = new List<Dictionary<string, string>>(_items.Count);
                for (int i = 0; i < _items.Count; i++)
                {
                    Dictionary<string, string> d = new Dictionary<string, string>();
                    d["kind"] = _items[i].Kind;
                    d["label"] = _items[i].Label;
                    d["sub"] = _items[i].SubText;
                    d["target"] = _items[i].Target;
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
    }

    internal static class AutocompleteService
    {
        private static readonly object CacheLock = new object();
        private static readonly Dictionary<string, List<string>> Cache = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        private static readonly Regex CyrillicRe = new Regex("[\\u0400-\\u04FF]", RegexOptions.Compiled);

        static AutocompleteService()
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            ServicePointManager.DefaultConnectionLimit = 16;
            ServicePointManager.Expect100Continue = false;
            ServicePointManager.UseNagleAlgorithm = false;
            ServicePointManager.MaxServicePointIdleTime = 300000;
        }

        public static void WarmUp()
        {
            System.Threading.Tasks.Task.Factory.StartNew(delegate
            {
                try { FetchRemoteSuggestions("п"); } catch { }
            });
        }

        public static List<string> GetInstantCached(string query)
        {
            string q = (query ?? "").Trim().ToLowerInvariant();
            if (q.Length == 0) return new List<string>();
            lock (CacheLock)
            {
                List<string> exact;
                if (Cache.TryGetValue(q, out exact))
                    return new List<string>(exact);

                // Мгновенно подбираем подходящие подсказки из уже закэшированных ответов (0 мс!)
                List<string> prefixHits = new List<string>();
                HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (KeyValuePair<string, List<string>> kv in Cache)
                {
                    List<string> vals = kv.Value;
                    for (int i = 0; i < vals.Count && prefixHits.Count < 6; i++)
                    {
                        string s = vals[i];
                        if (s.ToLowerInvariant().StartsWith(q) && seen.Add(s))
                            prefixHits.Add(s);
                    }
                    if (prefixHits.Count >= 6) break;
                }
                return prefixHits;
            }
        }

        public static List<string> FetchRemoteSuggestions(string query)
        {
            string q = (query ?? "").Trim();
            if (q.Length < 1 || q.Length > 64)
                return new List<string>();

            lock (CacheLock)
            {
                List<string> cached;
                if (Cache.TryGetValue(q, out cached))
                    return cached;
            }

            // 1) Сверхбыстрый источник без Google: Yandex Suggest (~60 мс на тёплом соединении)
            bool isRu = CyrillicRe.IsMatch(q);
            string yaUrl = "https://suggest.yandex.ru/suggest-ff.cgi?part=" + Uri.EscapeDataString(q)
                + (isRu ? "&uil=ru" : "&uil=en");
            List<string> list = FetchOpenSearchList(yaUrl, 1200);

            // 2) Резервный источник без Google: DuckDuckGo
            if (list == null || list.Count == 0)
            {
                string ddgUrl = "https://duckduckgo.com/ac/?q=" + Uri.EscapeDataString(q) + "&type=list";
                if (isRu) ddgUrl += "&kl=ru-ru";
                list = FetchOpenSearchList(ddgUrl, 1800);
            }

            if (list != null && list.Count > 0)
            {
                lock (CacheLock)
                {
                    if (Cache.Count > 500) Cache.Clear();
                    Cache[q] = list;
                }
                return list;
            }
            return new List<string>();
        }

        private static List<string> FetchOpenSearchList(string url, int timeoutMs)
        {
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "GET";
                req.Proxy = null;
                req.KeepAlive = true;
                req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
                req.ServicePoint.UseNagleAlgorithm = false;
                req.ServicePoint.Expect100Continue = false;
                req.UserAgent = "TerraLumeBrowser/1.0";
                req.Timeout = timeoutMs;
                req.ReadWriteTimeout = timeoutMs;

                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    string json = sr.ReadToEnd();
                    JavaScriptSerializer js = new JavaScriptSerializer();
                    object[] root = js.DeserializeObject(json) as object[];
                    List<string> list = new List<string>();
                    if (root != null && root.Length >= 2)
                    {
                        object[] suggestions = root[1] as object[];
                        if (suggestions != null)
                        {
                            for (int i = 0; i < suggestions.Length && list.Count < 7; i++)
                            {
                                string s = Convert.ToString(suggestions[i]);
                                if (!string.IsNullOrEmpty(s))
                                    list.Add(s);
                            }
                        }
                    }
                    return list;
                }
            }
            catch
            {
                return new List<string>();
            }
        }
    }

    internal sealed class SuggestionPopup : Form
    {
        public event Action<SuggestItem> ItemChosen;

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        private const int SW_SHOWNOACTIVATE = 4;
        private const int SW_HIDE = 0;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint SWP_SHOWWINDOW = 0x0040;
        private const uint SWP_HIDEWINDOW = 0x0080;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOZORDER = 0x0004;
        private static readonly IntPtr HWND_TOP = new IntPtr(0);

        private readonly List<SuggestItem> _items = new List<SuggestItem>();
        private int _selected = -1;
        private int _hover = -1;
        private bool _dark = false;
        private bool _isShown = false;
        private Color _accent = Color.FromArgb(15, 118, 110);
        private readonly Timer _fadeTimer;
        private int _fadeTick;
        private int _targetX;
        private int _targetY;
        private const int FadeTicks = 8; // ~120 мс плавный ease-out без задержки старта

        public bool IsPopupVisible { get { return _isShown; } }
        private const int RowHeight = 36;
        private const int PadY = 6;

        public SuggestionPopup()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = false;
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            Font = new Font("Segoe UI", 9.75f);
            _fadeTimer = new Timer();
            _fadeTimer.Interval = 15;
            _fadeTimer.Tick += OnFadeTick;
        }

        private void OnFadeTick(object sender, EventArgs e)
        {
            if (!_isShown || IsDisposed || !IsHandleCreated)
            {
                _fadeTimer.Stop();
                return;
            }
            _fadeTick++;
            double t = Math.Min(1.0, (double)_fadeTick / FadeTicks);
            double ease = 1.0 - Math.Pow(1.0 - t, 3.0);
            Opacity = 0.15 + 0.85 * ease;
            int dy = (int)Math.Round((1.0 - ease) * 6.0);
            SetWindowPos(Handle, HWND_TOP, _targetX, _targetY - dy, Width, Height, SWP_NOACTIVATE | SWP_NOSIZE | SWP_NOZORDER);
            if (t >= 1.0)
            {
                Opacity = 1.0;
                _fadeTimer.Stop();
            }
        }

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ClassStyle |= 0x20000; // CS_DROPSHADOW
                cp.ExStyle |= 0x08000000 | 0x00000080; // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW
                return cp;
            }
        }

        protected override void WndProc(ref Message m)
        {
            // Никогда не забираем фокус у строки ввода (WM_MOUSEACTIVATE = 0x21 -> MA_NOACTIVATE = 3)
            if (m.Msg == 0x21)
            {
                m.Result = (IntPtr)3;
                return;
            }
            base.WndProc(ref m);
        }

        public void HideNoFocus()
        {
            _fadeTimer.Stop();
            _isShown = false;
            _items.Clear();
            _selected = -1;
            _hover = -1;
            if (IsHandleCreated)
            {
                ShowWindow(Handle, SW_HIDE);
                SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_HIDEWINDOW);
            }
            Opacity = 1.0;
            Visible = false;
        }

        public void ApplyTheme(bool dark, Color accent)
        {
            _dark = dark;
            _accent = accent;
            BackColor = dark ? Color.FromArgb(41, 42, 45) : Color.White;
            Invalidate();
        }

        public void SetItems(List<SuggestItem> items, Point screenPos, int width, Form owner)
        {
            _items.Clear();
            if (items != null) _items.AddRange(items);
            _selected = -1;
            _hover = -1;

            if (_items.Count == 0)
            {
                HideNoFocus();
                return;
            }

            if (Owner == null && owner != null)
                Owner = owner;

            bool wasHidden = !_isShown;
            int h = _items.Count * RowHeight + PadY * 2;
            int w = Math.Max(220, width);
            _targetX = screenPos.X;
            _targetY = screenPos.Y;
            if (!IsHandleCreated) CreateHandle();
            int startY = wasHidden ? (screenPos.Y - 6) : screenPos.Y;
            Bounds = new Rectangle(screenPos.X, startY, w, h);
            UpdateRoundRegion();
            _isShown = true;
            if (wasHidden)
            {
                _fadeTick = 0;
                Opacity = 0.15;
                SetWindowPos(Handle, HWND_TOP, screenPos.X, startY, w, h, SWP_NOACTIVATE | SWP_SHOWWINDOW);
                ShowWindow(Handle, SW_SHOWNOACTIVATE);
                _fadeTimer.Start();
            }
            else
            {
                int curY = _fadeTimer.Enabled ? Top : screenPos.Y;
                SetWindowPos(Handle, HWND_TOP, screenPos.X, curY, w, h, SWP_NOACTIVATE | SWP_SHOWWINDOW);
                ShowWindow(Handle, SW_SHOWNOACTIVATE);
            }
            Invalidate();
        }

        public void MoveSelection(int delta)
        {
            if (_items.Count == 0) return;
            if (_selected < 0)
                _selected = delta > 0 ? 0 : _items.Count - 1;
            else
                _selected = (_selected + delta + _items.Count) % _items.Count;
            Invalidate();
        }

        public SuggestItem GetSelectedItem()
        {
            if (_selected >= 0 && _selected < _items.Count)
                return _items[_selected];
            return null;
        }

        private void UpdateRoundRegion()
        {
            int rad = 12;
            int d = rad * 2;
            using (GraphicsPath path = new GraphicsPath())
            {
                path.AddArc(0, 0, d, d, 180, 90);
                path.AddArc(Width - d, 0, d, d, 270, 90);
                path.AddArc(Width - d, Height - d, d, d, 0, 90);
                path.AddArc(0, Height - d, d, d, 90, 90);
                path.CloseFigure();
                Region = new Region(path);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            Color bg = _dark ? Color.FromArgb(41, 42, 45) : Color.White;
            Color border = _dark ? Color.FromArgb(68, 70, 74) : Color.FromArgb(218, 220, 224);
            Color rowHov = _dark ? Color.FromArgb(60, 64, 67) : Color.FromArgb(241, 243, 244);
            Color fg = _dark ? Color.FromArgb(232, 234, 237) : Color.FromArgb(32, 33, 36);
            Color muted = _dark ? Color.FromArgb(154, 160, 166) : Color.FromArgb(112, 117, 122);

            g.Clear(bg);

            // Тонкая рамка по периметру
            using (GraphicsPath bp = new GraphicsPath())
            {
                int d = 24;
                bp.AddArc(0, 0, d, d, 180, 90);
                bp.AddArc(Width - d - 1, 0, d, d, 270, 90);
                bp.AddArc(Width - d - 1, Height - d - 1, d, d, 0, 90);
                bp.AddArc(0, Height - d - 1, d, d, 90, 90);
                bp.CloseFigure();
                using (Pen p = new Pen(border, 1))
                    g.DrawPath(p, bp);
            }

            for (int i = 0; i < _items.Count; i++)
            {
                SuggestItem it = _items[i];
                Rectangle r = new Rectangle(6, PadY + i * RowHeight, Width - 12, RowHeight);
                if (i == _selected || i == _hover)
                {
                    using (GraphicsPath rp = new GraphicsPath())
                    {
                        int rd = 16;
                        rp.AddArc(r.Left, r.Top + 1, rd, rd, 180, 90);
                        rp.AddArc(r.Right - rd, r.Top + 1, rd, rd, 270, 90);
                        rp.AddArc(r.Right - rd, r.Bottom - rd - 1, rd, rd, 0, 90);
                        rp.AddArc(r.Left, r.Bottom - rd - 1, rd, rd, 90, 90);
                        rp.CloseFigure();
                        using (SolidBrush br = new SolidBrush(rowHov))
                            g.FillPath(br, rp);
                    }
                }

                // Минимальная иконка слева (лупа / история / глобус)
                int icx = r.Left + 18;
                int icy = r.Top + r.Height / 2;
                Color icColor = (i == _selected) ? _accent : muted;
                using (Pen pen = new Pen(icColor, 1.5f))
                {
                    if (it.Kind == "history")
                    {
                        g.DrawEllipse(pen, icx - 6, icy - 6, 12, 12);
                        g.DrawLine(pen, icx, icy - 3, icx, icy);
                        g.DrawLine(pen, icx, icy, icx + 3, icy + 1);
                    }
                    else if (it.Kind == "url")
                    {
                        g.DrawEllipse(pen, icx - 6, icy - 6, 12, 12);
                        g.DrawLine(pen, icx - 6, icy, icx + 6, icy);
                    }
                    else
                    {
                        g.DrawEllipse(pen, icx - 5, icy - 5, 9, 9);
                        g.DrawLine(pen, icx + 2, icy + 2, icx + 6, icy + 6);
                    }
                }

                int textX = r.Left + 38;
                int availW = r.Right - textX - 10;
                if (!string.IsNullOrEmpty(it.SubText) && availW > 200)
                {
                    string mainText = it.Label ?? "";
                    Size mainSize = TextRenderer.MeasureText(g, mainText, Font, new Size(availW, r.Height), TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
                    int mainW = Math.Min(mainSize.Width + 6, (int)(availW * 0.62));
                    TextRenderer.DrawText(g, mainText, Font,
                        new Rectangle(textX, r.Top, mainW, r.Height),
                        fg, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                    TextRenderer.DrawText(g, "— " + it.SubText, Font,
                        new Rectangle(textX + mainW, r.Top, availW - mainW, r.Height),
                        muted, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                }
                else
                {
                    TextRenderer.DrawText(g, it.Label ?? "", Font,
                        new Rectangle(textX, r.Top, availW, r.Height),
                        fg, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                }
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int idx = (e.Y - PadY) / RowHeight;
            if (idx < 0 || idx >= _items.Count) idx = -1;
            if (idx != _hover)
            {
                _hover = idx;
                Cursor = idx >= 0 ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            int idx = (e.Y - PadY) / RowHeight;
            if (idx >= 0 && idx < _items.Count)
            {
                SuggestItem chosen = _items[idx];
                HideNoFocus();
                if (ItemChosen != null) ItemChosen(chosen);
            }
        }
    }
}
