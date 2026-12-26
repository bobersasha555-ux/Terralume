using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace TerraLume
{
    internal sealed class PinnedItem
    {
        public string Title;
        public string Url;
        public Image Favicon;
    }

    internal static class PinnedStore
    {
        private static readonly string FilePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "TerraLume", "pinned.json");
        private static readonly object LockObj = new object();

        public static List<PinnedItem> Load()
        {
            List<PinnedItem> items = new List<PinnedItem>();
            lock (LockObj)
            {
                try
                {
                    if (!File.Exists(FilePath))
                        return items;
                    string json = File.ReadAllText(FilePath, Encoding.UTF8).TrimStart('\uFEFF');
                    JavaScriptSerializer js = new JavaScriptSerializer();
                    object[] arr = js.DeserializeObject(json) as object[];
                    if (arr == null) return items;
                    for (int i = 0; i < arr.Length; i++)
                    {
                        Dictionary<string, object> d = arr[i] as Dictionary<string, object>;
                        if (d == null) continue;
                        object t, u;
                        string url = d.TryGetValue("url", out u) ? Convert.ToString(u) : "";
                        string title = d.TryGetValue("title", out t) ? Convert.ToString(t) : "";
                        if (string.IsNullOrEmpty(url)) continue;
                        items.Add(new PinnedItem
                        {
                            Title = string.IsNullOrEmpty(title) ? url : title,
                            Url = url
                        });
                    }
                }
                catch { }
            }
            return items;
        }

        public static void Save(List<PinnedItem> items)
        {
            lock (LockObj)
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                    List<Dictionary<string, string>> arr = new List<Dictionary<string, string>>(items.Count);
                    for (int i = 0; i < items.Count; i++)
                    {
                        Dictionary<string, string> d = new Dictionary<string, string>();
                        d["title"] = items[i].Title ?? "";
                        d["url"] = items[i].Url ?? "";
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
    }

    internal sealed class PinnedBar : Control
    {
        public event Action<PinnedItem, bool> ItemClicked; // item, newTab
        public event Action PinCurrentRequested;
        public event Action<PinnedItem> UnpinRequested;

        private readonly List<PinnedItem> _items = new List<PinnedItem>();
        private int _hoverIdx = -1;
        private bool _hoverAdd = false;
        private bool _dark = false;
        private Color _accent = Color.FromArgb(15, 118, 110);
        private readonly ContextMenuStrip _menu;
        private PinnedItem _menuTarget;

        public PinnedBar()
        {
            SetStyle(
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.UserPaint |
                ControlStyles.ResizeRedraw,
                true);
            Height = 34;
            Font = new Font("Segoe UI", 8.75f);

            _menu = new ContextMenuStrip();
            _menu.ShowImageMargin = false;
            _menu.Font = new Font("Segoe UI", 9.25f);
            ToolStripMenuItem openCur = new ToolStripMenuItem("Открыть");
            openCur.Click += delegate { if (_menuTarget != null && ItemClicked != null) ItemClicked(_menuTarget, false); };
            ToolStripMenuItem openNew = new ToolStripMenuItem("Открыть в новой вкладке");
            openNew.Click += delegate { if (_menuTarget != null && ItemClicked != null) ItemClicked(_menuTarget, true); };
            ToolStripMenuItem unpin = new ToolStripMenuItem("Открепить");
            unpin.Click += delegate { if (_menuTarget != null && UnpinRequested != null) UnpinRequested(_menuTarget); };
            _menu.Items.Add(openCur);
            _menu.Items.Add(openNew);
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add(unpin);
        }

        public void ApplyTheme(bool dark, Color accent)
        {
            _dark = dark;
            _accent = accent;
            BackColor = dark ? Color.FromArgb(53, 54, 58) : Color.White;
            _menu.BackColor = dark ? Color.FromArgb(41, 42, 45) : Color.White;
            _menu.ForeColor = dark ? Color.FromArgb(232, 234, 237) : Color.FromArgb(32, 33, 36);
            Invalidate();
        }

        public void SetItems(List<PinnedItem> items)
        {
            _items.Clear();
            if (items != null)
                _items.AddRange(items);
            _hoverIdx = -1;
            Invalidate();
        }

        public void RefreshIcon(string url, Image icon)
        {
            for (int i = 0; i < _items.Count; i++)
            {
                if (string.Equals(_items[i].Url, url, StringComparison.OrdinalIgnoreCase))
                {
                    Image old = _items[i].Favicon;
                    _items[i].Favicon = icon;
                    if (old != null && old != icon) old.Dispose();
                    Invalidate();
                    return;
                }
            }
            if (icon != null) icon.Dispose();
        }

        private List<Rectangle> GetItemRects(out Rectangle addRect)
        {
            List<Rectangle> rects = new List<Rectangle>(_items.Count);
            int x = 10;
            int h = 24;
            int y = (Height - h) / 2;
            int maxX = Width - 108;

            for (int i = 0; i < _items.Count; i++)
            {
                string title = ShortTitle(_items[i].Title);
                int tw = TextRenderer.MeasureText(title, Font, new Size(160, h), TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width;
                int w = Math.Min(170, Math.Max(48, tw + 30));
                if (x + w > maxX)
                    break;
                rects.Add(new Rectangle(x, y, w, h));
                x += w + 4;
            }

            string addText = _items.Count == 0 ? "+ Закрепить вкладку" : "+";
            int aw = _items.Count == 0 ? 132 : 26;
            addRect = new Rectangle(Math.Min(x, Width - aw - 10), y, aw, h);
            return rects;
        }

        private static string ShortTitle(string t)
        {
            if (string.IsNullOrEmpty(t)) return "";
            t = t.Trim();
            if (t.Length > 20) return t.Substring(0, 19) + "…";
            return t;
        }

        private static GraphicsPath PillPath(Rectangle r, int rad)
        {
            GraphicsPath p = new GraphicsPath();
            int d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
            p.AddArc(r.Left, r.Top, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            Color bg = _dark ? Color.FromArgb(53, 54, 58) : Color.White;
            Color border = _dark ? Color.FromArgb(64, 66, 70) : Color.FromArgb(229, 231, 235);
            Color hov = _dark ? Color.FromArgb(68, 70, 74) : Color.FromArgb(241, 243, 244);
            Color fg = _dark ? Color.FromArgb(232, 234, 237) : Color.FromArgb(32, 33, 36);
            Color muted = _dark ? Color.FromArgb(154, 160, 166) : Color.FromArgb(95, 99, 104);

            g.Clear(bg);

            // Тонкий разделитель снизу
            using (Pen lp = new Pen(border, 1))
                g.DrawLine(lp, 0, Height - 1, Width, Height - 1);

            Rectangle addRect;
            List<Rectangle> rects = GetItemRects(out addRect);

            for (int i = 0; i < rects.Count; i++)
            {
                Rectangle r = rects[i];
                if (i == _hoverIdx)
                {
                    using (GraphicsPath pp = PillPath(r, 12))
                    using (SolidBrush br = new SolidBrush(hov))
                        g.FillPath(br, pp);
                }

                int textX = r.X + 8;
                Image fav = _items[i].Favicon;
                if (fav != null)
                {
                    InterpolationMode prev = g.InterpolationMode;
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(fav, new Rectangle(r.X + 7, r.Y + (r.Height - 14) / 2, 14, 14));
                    g.InterpolationMode = prev;
                    textX = r.X + 25;
                }
                else
                {
                    using (SolidBrush db = new SolidBrush(_accent))
                        g.FillEllipse(db, r.X + 9, r.Y + (r.Height - 8) / 2, 8, 8);
                    textX = r.X + 22;
                }

                TextRenderer.DrawText(
                    g,
                    ShortTitle(_items[i].Title),
                    Font,
                    new Rectangle(textX, r.Y, Math.Max(10, r.Right - textX - 6), r.Height),
                    fg,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }

            // Кнопка "+ Закрепить"
            if (_hoverAdd)
            {
                using (GraphicsPath ap = PillPath(addRect, 12))
                using (SolidBrush abr = new SolidBrush(hov))
                    g.FillPath(abr, ap);
            }
            string addLabel = _items.Count == 0 ? "+ Закрепить вкладку" : "+";
            TextRenderer.DrawText(
                g,
                addLabel,
                Font,
                addRect,
                _hoverAdd ? fg : muted,
                TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            Rectangle addRect;
            List<Rectangle> rects = GetItemRects(out addRect);

            int newIdx = -1;
            for (int i = 0; i < rects.Count; i++)
            {
                if (rects[i].Contains(e.Location))
                {
                    newIdx = i;
                    break;
                }
            }
            bool newAdd = (newIdx < 0) && addRect.Contains(e.Location);

            if (newIdx != _hoverIdx || newAdd != _hoverAdd)
            {
                _hoverIdx = newIdx;
                _hoverAdd = newAdd;
                Cursor = (newIdx >= 0 || newAdd) ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hoverIdx = -1;
            _hoverAdd = false;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Rectangle addRect;
            List<Rectangle> rects = GetItemRects(out addRect);

            for (int i = 0; i < rects.Count; i++)
            {
                if (rects[i].Contains(e.Location))
                {
                    if (e.Button == MouseButtons.Left)
                    {
                        if (ItemClicked != null) ItemClicked(_items[i], false);
                    }
                    else if (e.Button == MouseButtons.Middle)
                    {
                        if (ItemClicked != null) ItemClicked(_items[i], true);
                    }
                    else if (e.Button == MouseButtons.Right)
                    {
                        _menuTarget = _items[i];
                        _menu.Show(this, e.Location);
                    }
                    return;
                }
            }

            if (e.Button == MouseButtons.Left && addRect.Contains(e.Location))
            {
                if (PinCurrentRequested != null) PinCurrentRequested();
            }
        }
    }
}
