using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace TerraLume
{
    internal sealed class TabInfo
    {
        public string Title = "Новая вкладка";
        public Image Favicon = null;
        public double OpenProgress = 1.0;
        public long OpenStartMs = 0;
        public bool IsPlayingAudio = false;
        public bool IsMuted = false;
    }

    internal sealed class TabStrip : Control
    {
        public event Action<int> TabSelected;
        public event Action<int> TabCloseRequested;
        public event Action<int> TabMuteToggleRequested;
        public event Action<int, Point> TabRightClicked;
        public event Action NewTabRequested;
        public event Action HomeLogoClicked;
        public event Action<int, int> TabMoved;
        public event Action WindowMinimizeRequested;
        public event Action WindowMaximizeRequested;
        public event Action WindowCloseRequested;
        public event Action EmptySpaceDragRequested;
        public event Action EmptySpaceDoubleClickRequested;

        private readonly List<TabInfo> _tabs = new List<TabInfo>();
        private int _selectedIndex = -1;
        private int _hoverTab = -1;
        private int _hoverClose = -1;
        private int _hoverAudio = -1;
        private long _lastEqPaintMs = 0;
        private bool _hoverPlus = false;
        private bool _hoverLogo = false;
        private bool _homeActive = false;
        private bool _showNewTabBtn = false;
        private Color _accent = Color.FromArgb(15, 118, 110);
        private Image _logoImage = null;
        private int _hoverWinBtn = -1; // 0=min, 1=max, 2=close
        private bool _isMaximized = false;
        private int _dragIndex = -1;
        private int _dragStartX = 0;
        private readonly Timer _animTimer;
        private readonly System.Diagnostics.Stopwatch _animSw = System.Diagnostics.Stopwatch.StartNew();
        private const double OpenAnimMs = 220.0;

        private const int TopMargin = 6;
        private const int MaxTabWidth = 220;
        private const int MinTabWidth = 84;
        private const int PlusSize = 28;
        private const int WinBtnWidth = 46;
        private const int LogoAreaWidth = 48;

        public void SetLogoImage(Image logo)
        {
            _logoImage = logo;
            Invalidate();
        }

        public void SetShowNewTabButton(bool show)
        {
            if (_showNewTabBtn != show)
            {
                _showNewTabBtn = show;
                _hoverPlus = false;
                Invalidate();
            }
        }

        public void SetHomeActive(bool active)
        {
            if (_homeActive != active)
            {
                _homeActive = active;
                Invalidate();
            }
        }

        public void SetAccent(Color accent)
        {
            _accent = accent;
            Invalidate();
        }

        public void SetMaximized(bool maximized)
        {
            if (_isMaximized != maximized)
            {
                _isMaximized = maximized;
                Invalidate();
            }
        }

        private Color _bgStrip = Color.FromArgb(241, 243, 244);
        private Color _bgActive = Color.White;
        private Color _bgHover = Color.FromArgb(232, 234, 237);
        private Color _textActive = Color.FromArgb(32, 33, 36);
        private Color _textInactive = Color.FromArgb(95, 99, 104);
        private Color _closeHover = Color.FromArgb(218, 220, 224);
        private bool _showFavicons = true;

        public void ApplyTheme(bool dark, bool showFavicons)
        {
            _showFavicons = showFavicons;
            if (dark)
            {
                _bgStrip = Color.FromArgb(32, 33, 36);
                _bgActive = Color.FromArgb(53, 54, 58);
                _bgHover = Color.FromArgb(45, 46, 50);
                _textActive = Color.FromArgb(232, 234, 237);
                _textInactive = Color.FromArgb(154, 160, 166);
                _closeHover = Color.FromArgb(74, 76, 80);
            }
            else
            {
                _bgStrip = Color.FromArgb(241, 243, 244);
                _bgActive = Color.White;
                _bgHover = Color.FromArgb(232, 234, 237);
                _textActive = Color.FromArgb(32, 33, 36);
                _textInactive = Color.FromArgb(95, 99, 104);
                _closeHover = Color.FromArgb(218, 220, 224);
            }
            BackColor = _bgStrip;
            Invalidate();
        }

        public TabStrip()
        {
            SetStyle(
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.UserPaint |
                ControlStyles.ResizeRedraw,
                true);
            Height = 38;
            BackColor = _bgStrip;
            Font = new Font("Segoe UI", 9.25f, FontStyle.Regular);
            _animTimer = new Timer();
            _animTimer.Interval = 12;
            _animTimer.Tick += OnAnimTick;
        }

        private void OnAnimTick(object sender, EventArgs e)
        {
            long nowMs = _animSw.ElapsedMilliseconds;
            bool hasOpening = false;
            bool hasAudio = false;
            for (int i = 0; i < _tabs.Count; i++)
            {
                TabInfo t = _tabs[i];
                if (t.OpenProgress < 1.0)
                {
                    double p = (nowMs - t.OpenStartMs) / OpenAnimMs;
                    if (p >= 1.0)
                    {
                        t.OpenProgress = 1.0;
                    }
                    else
                    {
                        t.OpenProgress = Math.Max(0.0, p);
                        hasOpening = true;
                    }
                }
                if (t.IsPlayingAudio && !t.IsMuted)
                    hasAudio = true;
            }
            if (hasOpening)
            {
                Invalidate();
            }
            else if (hasAudio)
            {
                if (nowMs - _lastEqPaintMs >= 33)
                {
                    _lastEqPaintMs = nowMs;
                    Invalidate();
                }
            }
            else
            {
                _animTimer.Stop();
            }
        }

        public int SelectedIndex { get { return _selectedIndex; } }
        public int Count { get { return _tabs.Count; } }

        public int AddTab(string title)
        {
            _tabs.Add(new TabInfo
            {
                Title = string.IsNullOrEmpty(title) ? "Новая вкладка" : title,
                OpenProgress = 0.0,
                OpenStartMs = _animSw.ElapsedMilliseconds
            });
            if (!_animTimer.Enabled)
                _animTimer.Start();
            Invalidate();
            return _tabs.Count - 1;
        }

        public void SetSelectedIndex(int index)
        {
            if (index >= -1 && index < _tabs.Count)
            {
                _selectedIndex = index;
                Invalidate();
            }
        }

        public void SetTabTitle(int index, string title)
        {
            if (index >= 0 && index < _tabs.Count)
            {
                _tabs[index].Title = string.IsNullOrEmpty(title) ? "Новая вкладка" : title;
                Invalidate();
            }
        }

        public void SetTabFavicon(int index, Image icon)
        {
            if (index >= 0 && index < _tabs.Count)
            {
                Image old = _tabs[index].Favicon;
                _tabs[index].Favicon = icon;
                if (old != null && old != icon)
                    old.Dispose();
                Invalidate();
            }
        }

        public void SetTabAudio(int index, bool isPlaying, bool isMuted)
        {
            if (index >= 0 && index < _tabs.Count)
            {
                TabInfo t = _tabs[index];
                if (t.IsPlayingAudio == isPlaying && t.IsMuted == isMuted) return;
                t.IsPlayingAudio = isPlaying;
                t.IsMuted = isMuted;
                if (isPlaying && !isMuted && !_animTimer.Enabled)
                    _animTimer.Start();
                Invalidate();
            }
        }

        public void RemoveTab(int index)
        {
            if (index >= 0 && index < _tabs.Count)
            {
                if (_tabs[index].Favicon != null)
                {
                    _tabs[index].Favicon.Dispose();
                    _tabs[index].Favicon = null;
                }
                _tabs.RemoveAt(index);
                if (_selectedIndex >= _tabs.Count)
                    _selectedIndex = _tabs.Count - 1;
                _hoverTab = -1;
                _hoverClose = -1;
                _hoverAudio = -1;
                Invalidate();
            }
        }

        private Rectangle GetLogoRect()
        {
            return new Rectangle(4, 2, LogoAreaWidth - 8, Height - 4);
        }

        private static double EaseOutCubic(double t)
        {
            if (t <= 0.0) return 0.0;
            if (t >= 1.0) return 1.0;
            double inv = 1.0 - t;
            return 1.0 - inv * inv * inv;
        }

        private List<Rectangle> GetTabRects()
        {
            List<Rectangle> rects = new List<Rectangle>(_tabs.Count);
            if (_tabs.Count == 0)
                return rects;
            int winBtnsTotal = WinBtnWidth * 3;
            int plusReserve = _showNewTabBtn ? (PlusSize + 8) : 0;
            int available = Math.Max(100, Width - LogoAreaWidth - winBtnsTotal - plusReserve - 20);
            int fullW = Math.Max(MinTabWidth, Math.Min(MaxTabWidth, available / _tabs.Count));
            int h = Height - TopMargin;
            int x = LogoAreaWidth + 2;
            for (int i = 0; i < _tabs.Count; i++)
            {
                double ease = EaseOutCubic(_tabs[i].OpenProgress);
                int w = Math.Max(18, (int)Math.Round(fullW * (0.20 + 0.80 * ease)));
                int dy = (int)Math.Round((1.0 - ease) * 10.0);
                rects.Add(new Rectangle(x, TopMargin + dy, w, Math.Max(8, h - dy)));
                x += w + 2;
            }
            return rects;
        }

        private Rectangle GetWinBtnRect(int which)
        {
            // which: 0=min, 1=max, 2=close
            int x = Width - WinBtnWidth * (3 - which);
            return new Rectangle(x, 0, WinBtnWidth, Height);
        }

        private Rectangle GetPlusRect(List<Rectangle> rects)
        {
            int x = rects.Count > 0 ? rects[rects.Count - 1].Right + 8 : (LogoAreaWidth + 6);
            int y = TopMargin + (Height - TopMargin - PlusSize) / 2;
            return new Rectangle(x, y, PlusSize, PlusSize);
        }

        private static Rectangle GetCloseRect(Rectangle tabRect)
        {
            int s = 18;
            return new Rectangle(tabRect.Right - s - 7, tabRect.Y + (tabRect.Height - s) / 2, s, s);
        }

        private static Rectangle GetAudioRect(Rectangle tabRect, Rectangle closeRect)
        {
            int s = 18;
            return new Rectangle(closeRect.Left - s - 2, tabRect.Y + (tabRect.Height - s) / 2, s, s);
        }

        private static GraphicsPath TopRoundedRect(Rectangle r, int rad)
        {
            GraphicsPath p = new GraphicsPath();
            int d = rad * 2;
            p.AddArc(r.Left, r.Top, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            p.AddLine(r.Right, r.Top + rad, r.Right, r.Bottom);
            p.AddLine(r.Right, r.Bottom, r.Left, r.Bottom);
            p.CloseFigure();
            return p;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(_bgStrip);

            // Кнопка-логотип TerraLume слева сверху (Главная — не вкладка)
            Rectangle logoRect = GetLogoRect();
            if (_homeActive)
            {
                using (GraphicsPath lp = TopRoundedRect(logoRect, 8))
                using (SolidBrush lbr = new SolidBrush(_bgActive))
                    g.FillPath(lbr, lp);
                using (Pen ap = new Pen(_accent, 2.2f))
                    g.DrawLine(ap, logoRect.X + 8, logoRect.Bottom - 2, logoRect.Right - 8, logoRect.Bottom - 2);
            }
            else if (_hoverLogo)
            {
                using (GraphicsPath lp = TopRoundedRect(logoRect, 8))
                using (SolidBrush lbr = new SolidBrush(_bgHover))
                    g.FillPath(lbr, lp);
            }
            if (_logoImage != null)
            {
                int ls = 27;
                int ly = logoRect.Y + (logoRect.Height - ls) / 2 - (_homeActive ? 2 : 0);
                InterpolationMode prev = g.InterpolationMode;
                PixelOffsetMode prevPom = g.PixelOffsetMode;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(_logoImage, new Rectangle(logoRect.X + (logoRect.Width - ls) / 2, ly, ls, ls));
                g.InterpolationMode = prev;
                g.PixelOffsetMode = prevPom;
            }

            List<Rectangle> rects = GetTabRects();
            for (int i = 0; i < rects.Count; i++)
            {
                Rectangle r = rects[i];
                bool active = (i == _selectedIndex);
                bool hover = (i == _hoverTab);
                double ease = EaseOutCubic(_tabs[i].OpenProgress);
                bool animating = (_tabs[i].OpenProgress < 1.0);
                int alpha = animating ? Math.Max(20, Math.Min(255, (int)Math.Round(ease * 255.0))) : 255;

                GraphicsState clipState = animating ? g.Save() : null;
                if (animating) g.SetClip(r);

                if (active)
                {
                    Color fill = animating ? BlendColor(_bgStrip, _bgActive, ease) : _bgActive;
                    using (GraphicsPath path = TopRoundedRect(r, 8))
                    using (SolidBrush br = new SolidBrush(fill))
                    {
                        g.FillPath(br, path);
                    }
                }
                else if (hover)
                {
                    Color fill = animating ? BlendColor(_bgStrip, _bgHover, ease) : _bgHover;
                    using (GraphicsPath path = TopRoundedRect(r, 8))
                    using (SolidBrush br = new SolidBrush(fill))
                    {
                        g.FillPath(br, path);
                    }
                }

                Rectangle cr = GetCloseRect(r);
                bool showAudio = (_tabs[i].IsPlayingAudio || _tabs[i].IsMuted) && (!animating || r.Width >= 72) && r.Width >= 68;
                Rectangle ar = showAudio ? GetAudioRect(r, cr) : Rectangle.Empty;
                int textLeft = r.X + 12;
                Image fav = _showFavicons ? _tabs[i].Favicon : null;
                if (fav != null && (!animating || r.Width >= 42))
                {
                    int iconSize = 16;
                    Rectangle iconRect = new Rectangle(r.X + 10, r.Y + (r.Height - iconSize) / 2, iconSize, iconSize);
                    InterpolationMode prevMode = g.InterpolationMode;
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(fav, iconRect);
                    g.InterpolationMode = prevMode;
                    textLeft = iconRect.Right + 7;
                }
                int textRight = showAudio ? (ar.Left - 3) : (cr.Left - 4);
                if (!animating || r.Width >= 56)
                {
                    Rectangle textRect = new Rectangle(textLeft, r.Y, Math.Max(10, textRight - textLeft), r.Height);
                    Color baseTxt = active ? _textActive : _textInactive;
                    Color txtCol = animating ? BlendColor(_bgActive, baseTxt, ease) : baseTxt;
                    TextRenderer.DrawText(
                        g,
                        _tabs[i].Title,
                        Font,
                        textRect,
                        txtCol,
                        TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                }

                // Индикатор звука / анимированный эквалайзер на играющей вкладке
                if (showAudio)
                {
                    if (i == _hoverAudio)
                    {
                        using (SolidBrush abr = new SolidBrush(_closeHover))
                            g.FillEllipse(abr, ar);
                    }
                    int acx = ar.X + ar.Width / 2;
                    int acy = ar.Y + ar.Height / 2;
                    if (_tabs[i].IsMuted)
                    {
                        Color mCol = (i == _hoverAudio || active) ? _textActive : _textInactive;
                        using (Pen mp = new Pen(mCol, 1.35f))
                        {
                            mp.StartCap = LineCap.Round;
                            mp.EndCap = LineCap.Round;
                            // Мини-динамик
                            using (SolidBrush mb = new SolidBrush(mCol))
                            {
                                Point[] spk = new Point[]
                                {
                                    new Point(acx - 5, acy - 2),
                                    new Point(acx - 2, acy - 2),
                                    new Point(acx + 1, acy - 5),
                                    new Point(acx + 1, acy + 5),
                                    new Point(acx - 2, acy + 2),
                                    new Point(acx - 5, acy + 2)
                                };
                                g.FillPolygon(mb, spk);
                            }
                            // Перечёркивание
                            g.DrawLine(mp, acx + 3, acy - 2.5f, acx + 6, acy + 2.5f);
                            g.DrawLine(mp, acx + 6, acy - 2.5f, acx + 3, acy + 2.5f);
                        }
                    }
                    else
                    {
                        double sec = _animSw.ElapsedMilliseconds / 1000.0;
                        float phaseOff = i * 1.1f;
                        // 3 плавных столбика эквалайзера в акцентном цвете темы
                        float h1 = 3.2f + 7.2f * (float)(0.5 + 0.5 * Math.Sin(sec * 7.8 + phaseOff));
                        float h2 = 4.0f + 8.0f * (float)(0.5 + 0.5 * Math.Sin(sec * 9.4 + 2.1 + phaseOff));
                        float h3 = 3.0f + 6.8f * (float)(0.5 + 0.5 * Math.Sin(sec * 6.9 + 4.0 + phaseOff));
                        float[] hs = new float[] { h1, h2, h3 };
                        float[] xs = new float[] { acx - 4.0f, acx, acx + 4.0f };
                        Color eqCol = active ? _textActive : BlendColor(_textActive, _textInactive, 0.25);
                        if (i == _hoverAudio) eqCol = _textActive;
                        using (Pen eqPen = new Pen(eqCol, 2.2f))
                        {
                            eqPen.StartCap = LineCap.Round;
                            eqPen.EndCap = LineCap.Round;
                            for (int bi = 0; bi < 3; bi++)
                            {
                                float half = hs[bi] * 0.5f;
                                g.DrawLine(eqPen, xs[bi], acy - half, xs[bi], acy + half);
                            }
                        }
                    }
                }

                if (!animating || r.Width >= 48)
                {
                    if (i == _hoverClose)
                    {
                        using (SolidBrush cbr = new SolidBrush(_closeHover))
                            g.FillEllipse(cbr, cr);
                    }
                    Color xBase = (active || i == _hoverClose) ? _textActive : _textInactive;
                    Color xCol = animating ? Color.FromArgb(alpha, xBase.R, xBase.G, xBase.B) : xBase;
                    using (Pen xpen = new Pen(xCol, 1.4f))
                    {
                        int cx = cr.X + cr.Width / 2;
                        int cy = cr.Y + cr.Height / 2;
                        g.DrawLine(xpen, cx - 3, cy - 3, cx + 3, cy + 3);
                        g.DrawLine(xpen, cx + 3, cy - 3, cx - 3, cy + 3);
                    }
                }

                if (clipState != null) g.Restore(clipState);
            }

            // Кнопка "+" (показывается только если включена в Основные настройки)
            if (_showNewTabBtn)
            {
                Rectangle plus = GetPlusRect(rects);
                if (_hoverPlus)
                {
                    using (SolidBrush pbr = new SolidBrush(_closeHover))
                        g.FillEllipse(pbr, plus);
                }
                using (Pen ppen = new Pen(_textInactive, 1.7f))
                {
                    int px = plus.X + plus.Width / 2;
                    int py = plus.Y + plus.Height / 2;
                    g.DrawLine(ppen, px - 5, py, px + 5, py);
                    g.DrawLine(ppen, px, py - 5, px, py + 5);
                }
            }

            // Кнопки управления окном справа (Свернуть / Развернуть / Закрыть)
            for (int b = 0; b < 3; b++)
            {
                Rectangle br = GetWinBtnRect(b);
                bool hov = (_hoverWinBtn == b);
                if (hov)
                {
                    Color hcol = (b == 2) ? Color.FromArgb(232, 17, 35) : _bgHover;
                    using (SolidBrush hbr = new SolidBrush(hcol))
                        g.FillRectangle(hbr, br);
                }

                Color fg = (hov && b == 2) ? Color.White : _textActive;
                int cx = br.X + br.Width / 2;
                int cy = br.Y + br.Height / 2;
                using (Pen pen = new Pen(fg, 1.2f))
                {
                    g.SmoothingMode = SmoothingMode.None;
                    if (b == 0)
                    {
                        // Minimize
                        g.DrawLine(pen, cx - 5, cy, cx + 5, cy);
                    }
                    else if (b == 1)
                    {
                        // Maximize / Restore
                        if (_isMaximized)
                        {
                            g.DrawRectangle(pen, cx - 4, cy - 2, 7, 7);
                            g.DrawLine(pen, cx - 2, cy - 4, cx + 5, cy - 4);
                            g.DrawLine(pen, cx + 5, cy - 4, cx + 5, cy + 3);
                            g.DrawLine(pen, cx + 5, cy + 3, cx + 3, cy + 3);
                            g.DrawLine(pen, cx - 2, cy - 4, cx - 2, cy - 2);
                        }
                        else
                        {
                            g.DrawRectangle(pen, cx - 4, cy - 4, 9, 9);
                        }
                    }
                    else
                    {
                        // Close
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        g.DrawLine(pen, cx - 5, cy - 5, cx + 5, cy + 5);
                        g.DrawLine(pen, cx + 5, cy - 5, cx - 5, cy + 5);
                    }
                }
                g.SmoothingMode = SmoothingMode.AntiAlias;
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            List<Rectangle> rects = GetTabRects();

            if (_dragIndex >= 0 && e.Button == MouseButtons.Left)
            {
                if (Math.Abs(e.X - _dragStartX) > 10)
                {
                    for (int i = 0; i < rects.Count; i++)
                    {
                        if (i != _dragIndex && rects[i].Contains(e.Location))
                        {
                            TabInfo item = _tabs[_dragIndex];
                            _tabs.RemoveAt(_dragIndex);
                            _tabs.Insert(i, item);
                            int old = _dragIndex;
                            _dragIndex = i;
                            _selectedIndex = i;
                            _dragStartX = e.X;
                            if (TabMoved != null) TabMoved(old, i);
                            Invalidate();
                            break;
                        }
                    }
                }
                return;
            }

            int newTab = -1;
            int newClose = -1;
            int newAudio = -1;
            int newWinBtn = -1;
            for (int b = 0; b < 3; b++)
            {
                if (GetWinBtnRect(b).Contains(e.Location))
                {
                    newWinBtn = b;
                    break;
                }
            }
            if (newWinBtn < 0)
            {
                for (int i = 0; i < rects.Count; i++)
                {
                    if (rects[i].Contains(e.Location))
                    {
                        newTab = i;
                        Rectangle cr = GetCloseRect(rects[i]);
                        if (cr.Contains(e.Location))
                            newClose = i;
                        else if ((_tabs[i].IsPlayingAudio || _tabs[i].IsMuted) && rects[i].Width >= 68 && GetAudioRect(rects[i], cr).Contains(e.Location))
                            newAudio = i;
                        break;
                    }
                }
            }
            bool newLogo = (newWinBtn < 0) && GetLogoRect().Contains(e.Location);
            bool newPlus = _showNewTabBtn && (newWinBtn < 0 && !newLogo) && GetPlusRect(rects).Contains(e.Location);

            if (newTab != _hoverTab || newClose != _hoverClose || newAudio != _hoverAudio || newPlus != _hoverPlus || newWinBtn != _hoverWinBtn || newLogo != _hoverLogo)
            {
                _hoverTab = newTab;
                _hoverClose = newClose;
                _hoverAudio = newAudio;
                _hoverPlus = newPlus;
                _hoverWinBtn = newWinBtn;
                _hoverLogo = newLogo;
                Cursor = (newPlus || newClose >= 0 || newAudio >= 0 || newLogo) ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hoverTab = -1;
            _hoverClose = -1;
            _hoverAudio = -1;
            _hoverPlus = false;
            _hoverLogo = false;
            _hoverWinBtn = -1;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            List<Rectangle> rects = GetTabRects();

            if (e.Button == MouseButtons.Left)
            {
                for (int b = 0; b < 3; b++)
                {
                    if (GetWinBtnRect(b).Contains(e.Location))
                    {
                        if (b == 0 && WindowMinimizeRequested != null) WindowMinimizeRequested();
                        else if (b == 1 && WindowMaximizeRequested != null) WindowMaximizeRequested();
                        else if (b == 2 && WindowCloseRequested != null) WindowCloseRequested();
                        return;
                    }
                }
                if (GetLogoRect().Contains(e.Location))
                {
                    if (HomeLogoClicked != null) HomeLogoClicked();
                    return;
                }
                if (_showNewTabBtn && GetPlusRect(rects).Contains(e.Location))
                {
                    if (NewTabRequested != null) NewTabRequested();
                    return;
                }
                for (int i = 0; i < rects.Count; i++)
                {
                    if (rects[i].Contains(e.Location))
                    {
                        Rectangle cr = GetCloseRect(rects[i]);
                        if (cr.Contains(e.Location))
                        {
                            if (TabCloseRequested != null) TabCloseRequested(i);
                            return;
                        }
                        if ((_tabs[i].IsPlayingAudio || _tabs[i].IsMuted) && rects[i].Width >= 68 && GetAudioRect(rects[i], cr).Contains(e.Location))
                        {
                            if (TabMuteToggleRequested != null) TabMuteToggleRequested(i);
                            return;
                        }
                        _dragIndex = i;
                        _dragStartX = e.X;
                        if (i != _selectedIndex || _homeActive)
                        {
                            _selectedIndex = i;
                            _homeActive = false;
                            Invalidate();
                            if (TabSelected != null) TabSelected(i);
                        }
                        return;
                    }
                }
                // Пустое место в полосе вкладок — перетаскиваем окно
                if (e.Clicks == 2)
                {
                    if (EmptySpaceDoubleClickRequested != null) EmptySpaceDoubleClickRequested();
                }
                else
                {
                    if (EmptySpaceDragRequested != null) EmptySpaceDragRequested();
                }
            }
            else if (e.Button == MouseButtons.Right)
            {
                for (int i = 0; i < rects.Count; i++)
                {
                    if (rects[i].Contains(e.Location))
                    {
                        if (TabRightClicked != null) TabRightClicked(i, e.Location);
                        return;
                    }
                }
            }
            else if (e.Button == MouseButtons.Middle)
            {
                for (int i = 0; i < rects.Count; i++)
                {
                    if (rects[i].Contains(e.Location))
                    {
                        if (TabCloseRequested != null) TabCloseRequested(i);
                        return;
                    }
                }
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            _dragIndex = -1;
            base.OnMouseUp(e);
        }

        private static Color BlendColor(Color a, Color b, double t)
        {
            if (t <= 0.0) return a;
            if (t >= 1.0) return b;
            int r = (int)Math.Round(a.R + (b.R - a.R) * t);
            int gr = (int)Math.Round(a.G + (b.G - a.G) * t);
            int bl = (int)Math.Round(a.B + (b.B - a.B) * t);
            return Color.FromArgb(
                Math.Max(0, Math.Min(255, r)),
                Math.Max(0, Math.Min(255, gr)),
                Math.Max(0, Math.Min(255, bl)));
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _animTimer != null)
            {
                _animTimer.Stop();
                _animTimer.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
