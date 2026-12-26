using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace TerraLume
{
    internal sealed class AiProviderInfo
    {
        public string Id;
        public string Name;
        public string Url;
        public string ShortLabel;
        public Color BrandColor;
    }

    internal static class AiProviders
    {
        public static readonly AiProviderInfo[] All = new AiProviderInfo[]
        {
            new AiProviderInfo
            {
                Id = "gemini",
                Name = "Gemini",
                Url = "https://gemini.google.com/app",
                ShortLabel = "✦",
                BrandColor = Color.FromArgb(66, 133, 244)
            },
            new AiProviderInfo
            {
                Id = "deepseek",
                Name = "DeepSeek",
                Url = "https://chat.deepseek.com/",
                ShortLabel = "D",
                BrandColor = Color.FromArgb(77, 107, 254)
            },
            new AiProviderInfo
            {
                Id = "chatgpt",
                Name = "ChatGPT",
                Url = "https://chatgpt.com/",
                ShortLabel = "G",
                BrandColor = Color.FromArgb(16, 163, 127)
            },
            new AiProviderInfo
            {
                Id = "perplexity",
                Name = "Perplexity",
                Url = "https://www.perplexity.ai/",
                ShortLabel = "P",
                BrandColor = Color.FromArgb(32, 128, 141)
            }
        };
    }

    internal sealed class AiRail : Control
    {
        public event Action<AiProviderInfo> ProviderClicked;
        public event Action<AiProviderInfo> ProviderOpenInNewTabRequested;

        private readonly ToolTip _tip = new ToolTip();
        private bool _dark;
        private Color _accent = Color.FromArgb(15, 118, 110);
        private string _activeId = "";
        private int _hoverIdx = -1;
        private const int BtnSize = 34;
        private const int Gap = 10;
        private const int TopPad = 20;

        public AiRail()
        {
            Width = 48;
            Dock = DockStyle.Left;
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            Cursor = Cursors.Hand;
        }

        public void ApplyTheme(bool dark, Color accent)
        {
            _dark = dark;
            _accent = accent;
            Invalidate();
        }

        public void SetActiveProvider(string id)
        {
            _activeId = id ?? "";
            Invalidate();
        }

        private Rectangle GetBtnRect(int idx)
        {
            int x = (Width - BtnSize) / 2;
            int y = TopPad + idx * (BtnSize + Gap);
            return new Rectangle(x, y, BtnSize, BtnSize);
        }

        private int HitTest(Point pt)
        {
            for (int i = 0; i < AiProviders.All.Length; i++)
            {
                if (GetBtnRect(i).Contains(pt))
                    return i;
            }
            return -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int idx = HitTest(e.Location);
            if (idx != _hoverIdx)
            {
                _hoverIdx = idx;
                Cursor = idx >= 0 ? Cursors.Hand : Cursors.Default;
                if (idx >= 0)
                    _tip.SetToolTip(this, AiProviders.All[idx].Name + " — сбоку (ПКМ / колёсико — в новой вкладке)");
                else
                    _tip.SetToolTip(this, "");
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_hoverIdx != -1)
            {
                _hoverIdx = -1;
                Cursor = Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            int idx = HitTest(e.Location);
            if (idx < 0) return;
            AiProviderInfo info = AiProviders.All[idx];
            if (e.Button == MouseButtons.Left && ProviderClicked != null)
            {
                ProviderClicked(info);
            }
            else if (e.Button == MouseButtons.Middle && ProviderOpenInNewTabRequested != null)
            {
                ProviderOpenInNewTabRequested(info);
            }
            else if (e.Button == MouseButtons.Right)
            {
                ContextMenuStrip menu = new ContextMenuStrip();
                ToolStripMenuItem miNew = new ToolStripMenuItem("Открыть в новой вкладке");
                miNew.Click += delegate
                {
                    if (ProviderOpenInNewTabRequested != null)
                        ProviderOpenInNewTabRequested(info);
                };
                ToolStripMenuItem miSide = new ToolStripMenuItem("Открыть в боковой панели");
                miSide.Click += delegate
                {
                    if (ProviderClicked != null)
                        ProviderClicked(info);
                };
                menu.Items.Add(miNew);
                menu.Items.Add(miSide);
                menu.Closed += delegate { BeginInvoke((Action)(delegate { menu.Dispose(); })); };
                menu.Show(this, e.Location);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            Color bg = _dark ? Color.FromArgb(35, 36, 40) : Color.FromArgb(248, 249, 250);
            Color line = _dark ? Color.FromArgb(60, 64, 67) : Color.FromArgb(229, 231, 235);
            Color hoverBg = _dark ? Color.FromArgb(56, 58, 63) : Color.FromArgb(232, 234, 237);
            Color idleBg = _dark ? Color.FromArgb(46, 48, 52) : Color.White;
            Color idleBorder = _dark ? Color.FromArgb(72, 75, 80) : Color.FromArgb(220, 223, 228);

            g.Clear(bg);
            using (Pen lp = new Pen(line, 1))
                g.DrawLine(lp, Width - 1, 0, Width - 1, Height);

            // Небольшая подпись "ИИ" сверху над кнопками
            using (Font lf = new Font("Segoe UI", 7.2f, FontStyle.Bold))
            using (SolidBrush lbr = new SolidBrush(_dark ? Color.FromArgb(145, 150, 158) : Color.FromArgb(112, 117, 122)))
            using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center })
            {
                g.DrawString("ИИ", lf, lbr, new RectangleF(0, 2, Width, 12), sf);
            }

            for (int i = 0; i < AiProviders.All.Length; i++)
            {
                AiProviderInfo info = AiProviders.All[i];
                Rectangle r = GetBtnRect(i);
                bool active = string.Equals(info.Id, _activeId, StringComparison.OrdinalIgnoreCase);
                bool hover = (i == _hoverIdx);

                if (active)
                {
                    using (GraphicsPath bar = RoundedRect(new Rectangle(2, r.Y + 7, 3, r.Height - 14), 2))
                    using (SolidBrush abr = new SolidBrush(_accent))
                        g.FillPath(abr, bar);
                }

                using (GraphicsPath bp = RoundedRect(r, 10))
                {
                    Color fill = active ? info.BrandColor : (hover ? hoverBg : idleBg);
                    using (SolidBrush br = new SolidBrush(fill))
                        g.FillPath(br, bp);
                    if (!active)
                    {
                        using (Pen p = new Pen(hover ? info.BrandColor : idleBorder, 1.2f))
                            g.DrawPath(p, bp);
                    }
                }

                float fontSize = info.ShortLabel == "✦" ? 13.5f : 12.5f;
                Color fgCol = active ? Color.White : info.BrandColor;
                using (Font f = new Font("Segoe UI Symbol", fontSize, FontStyle.Bold))
                using (SolidBrush tbr = new SolidBrush(fgCol))
                using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                {
                    g.DrawString(info.ShortLabel, f, tbr, new RectangleF(r.X, r.Y + 0.5f, r.Width, r.Height), sf);
                }
            }
        }

        private static GraphicsPath RoundedRect(Rectangle r, int rad)
        {
            GraphicsPath p = new GraphicsPath();
            int d = rad * 2;
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            p.AddArc(r.Left, r.Top, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }

    internal sealed class AiSidePanel : Panel
    {
        public event Action CloseRequested;
        public event Action<string> OpenInNewTabRequested;

        private readonly Panel _header;
        private readonly Panel _dot;
        private readonly Label _title;
        private readonly Button _reloadBtn;
        private readonly Button _popOutBtn;
        private readonly Button _closeBtn;
        private readonly Panel _host;
        private readonly Dictionary<string, WebView2> _views = new Dictionary<string, WebView2>(StringComparer.OrdinalIgnoreCase);
        private CoreWebView2Environment _env;
        private AiProviderInfo _current;
        private bool _dark;
        private Color _accent = Color.FromArgb(15, 118, 110);

        public string ActiveProviderId
        {
            get { return _current != null ? _current.Id : ""; }
        }

        public AiSidePanel()
        {
            Width = 420;
            Dock = DockStyle.Left;
            Visible = false;

            _header = new Panel();
            _header.Dock = DockStyle.Top;
            _header.Height = 40;
            _header.Paint += delegate (object s, PaintEventArgs e)
            {
                Color line = _dark ? Color.FromArgb(60, 64, 67) : Color.FromArgb(229, 231, 235);
                using (Pen p = new Pen(line, 1))
                    e.Graphics.DrawLine(p, 0, _header.Height - 1, _header.Width, _header.Height - 1);
            };

            _dot = new Panel();
            _dot.Size = new Size(10, 10);
            _dot.Location = new Point(14, 15);
            _dot.Paint += delegate (object s, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                Color c = _current != null ? _current.BrandColor : _accent;
                using (SolidBrush br = new SolidBrush(c))
                    e.Graphics.FillEllipse(br, 0, 0, 9, 9);
            };

            _title = new Label();
            _title.Location = new Point(30, 0);
            _title.Height = 40;
            _title.Width = 180;
            _title.TextAlign = ContentAlignment.MiddleLeft;
            _title.Font = new Font("Segoe UI", 9.8f, FontStyle.Bold);
            _title.Text = "ИИ";

            _closeBtn = MakeHdrBtn("×", "Скрыть панель");
            _closeBtn.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _closeBtn.Click += delegate { if (CloseRequested != null) CloseRequested(); };

            _popOutBtn = MakeHdrBtn("↗", "Открыть в новой вкладке");
            _popOutBtn.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _popOutBtn.Click += delegate
            {
                if (_current == null) return;
                string url = _current.Url;
                WebView2 wv;
                if (_views.TryGetValue(_current.Id, out wv) && wv.CoreWebView2 != null && !string.IsNullOrEmpty(wv.CoreWebView2.Source))
                    url = wv.CoreWebView2.Source;
                if (OpenInNewTabRequested != null) OpenInNewTabRequested(url);
            };

            _reloadBtn = MakeHdrBtn("↻", "Обновить");
            _reloadBtn.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _reloadBtn.Click += delegate
            {
                WebView2 wv;
                if (_current != null && _views.TryGetValue(_current.Id, out wv) && wv.CoreWebView2 != null)
                    wv.CoreWebView2.Reload();
            };

            _header.Resize += delegate { PositionHeaderButtons(); };
            _header.Controls.Add(_dot);
            _header.Controls.Add(_title);
            _header.Controls.Add(_reloadBtn);
            _header.Controls.Add(_popOutBtn);
            _header.Controls.Add(_closeBtn);

            _host = new Panel();
            _host.Dock = DockStyle.Fill;

            Controls.Add(_host);
            Controls.Add(_header);
            PositionHeaderButtons();
        }

        private void PositionHeaderButtons()
        {
            int y = 6;
            _closeBtn.Location = new Point(_header.Width - 36, y);
            _popOutBtn.Location = new Point(_header.Width - 68, y);
            _reloadBtn.Location = new Point(_header.Width - 100, y);
            _title.Width = Math.Max(60, _header.Width - 138);
        }

        private static Button MakeHdrBtn(string text, string tipText)
        {
            Button b = new Button();
            b.Text = text;
            b.Size = new Size(28, 28);
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 0;
            b.Font = new Font("Segoe UI", text == "×" ? 12.5f : 10.5f);
            b.Cursor = Cursors.Hand;
            ToolTip tt = new ToolTip();
            tt.SetToolTip(b, tipText);
            return b;
        }

        public void SetEnvironment(CoreWebView2Environment env)
        {
            _env = env;
        }

        public void ApplyTheme(bool dark, Color accent)
        {
            _dark = dark;
            _accent = accent;
            Color bg = dark ? Color.FromArgb(32, 33, 36) : Color.White;
            Color hdrBg = dark ? Color.FromArgb(41, 42, 45) : Color.FromArgb(248, 249, 250);
            Color fg = dark ? Color.FromArgb(232, 234, 237) : Color.FromArgb(32, 33, 36);
            Color hover = dark ? Color.FromArgb(62, 65, 70) : Color.FromArgb(232, 234, 237);

            BackColor = bg;
            _host.BackColor = bg;
            _header.BackColor = hdrBg;
            _title.ForeColor = fg;
            _dot.BackColor = hdrBg;
            _header.Invalidate();
            _dot.Invalidate();

            Button[] btns = new Button[] { _reloadBtn, _popOutBtn, _closeBtn };
            for (int i = 0; i < btns.Length; i++)
            {
                btns[i].BackColor = hdrBg;
                btns[i].ForeColor = fg;
                btns[i].FlatAppearance.MouseOverBackColor = hover;
            }

            foreach (KeyValuePair<string, WebView2> kv in _views)
            {
                try
                {
                    if (!kv.Value.IsDisposed && kv.Value.CoreWebView2 != null)
                    {
                        kv.Value.CoreWebView2.Profile.PreferredColorScheme = dark
                            ? CoreWebView2PreferredColorScheme.Dark
                            : CoreWebView2PreferredColorScheme.Light;
                    }
                }
                catch { }
            }
        }

        public async Task ShowProviderAsync(AiProviderInfo info)
        {
            if (info == null || _env == null) return;
            _current = info;
            _title.Text = info.Name;
            _dot.Invalidate();
            Visible = true;

            foreach (KeyValuePair<string, WebView2> kv in _views)
                kv.Value.Visible = false;

            WebView2 wv;
            if (!_views.TryGetValue(info.Id, out wv) || wv.IsDisposed)
            {
                wv = new WebView2();
                wv.Dock = DockStyle.Fill;
                wv.DefaultBackgroundColor = _dark ? Color.FromArgb(32, 33, 36) : Color.White;
                _views[info.Id] = wv;
                _host.Controls.Add(wv);
                try
                {
                    await wv.EnsureCoreWebView2Async(_env);
                    if (IsDisposed || wv.IsDisposed) return;
                    CoreWebView2 core = wv.CoreWebView2;
                    core.Profile.PreferredColorScheme = _dark
                        ? CoreWebView2PreferredColorScheme.Dark
                        : CoreWebView2PreferredColorScheme.Light;
                    core.Settings.AreDefaultContextMenusEnabled = true;
                    core.Settings.AreDevToolsEnabled = false;
                    core.Settings.IsStatusBarEnabled = false;
                    core.NewWindowRequested += delegate (object s, CoreWebView2NewWindowRequestedEventArgs args)
                    {
                        if (!string.IsNullOrEmpty(args.Uri))
                        {
                            args.Handled = true;
                            if (OpenInNewTabRequested != null)
                                OpenInNewTabRequested(args.Uri);
                        }
                    };
                    core.Navigate(info.Url);
                }
                catch { }
            }

            if (_current == info && !wv.IsDisposed)
            {
                wv.Visible = true;
                wv.BringToFront();
            }
        }

        public void HidePanel()
        {
            Visible = false;
        }

        public void DisposeViews()
        {
            foreach (KeyValuePair<string, WebView2> kv in _views)
            {
                try { if (!kv.Value.IsDisposed) kv.Value.Dispose(); } catch { }
            }
            _views.Clear();
        }
    }
}
