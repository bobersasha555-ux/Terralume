using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Net;
using System.Threading;
using System.Windows.Forms;

namespace TerraLume
{
    internal sealed class MiniPlayerBar : Control
    {
        public event Action PrevClicked;
        public event Action PlayPauseClicked;
        public event Action NextClicked;
        public event Action TitleClicked;
        public event Action<double> SeekRequested;

        public static readonly string MediaProbeInitScript =
            "(function(){try{" +
            "if(window.__tlMediaHooked)return;window.__tlMediaHooked=true;" +
            "var origPlay=HTMLMediaElement.prototype.play;" +
            "if(origPlay){HTMLMediaElement.prototype.play=function(){try{window.__tlLastMedia=this;}catch(e){}return origPlay.apply(this,arguments);};}" +
            "if(navigator.mediaSession&&navigator.mediaSession.setPositionState){" +
            "var origPos=navigator.mediaSession.setPositionState.bind(navigator.mediaSession);" +
            "navigator.mediaSession.setPositionState=function(st){try{if(st&&isFinite(st.duration)&&st.duration>0){window.__tlMediaPos={dur:st.duration,pos:st.position||0,rate:st.playbackRate||1,ts:Date.now()};}}catch(e){}return origPos(st);};" +
            "}" +
            "}catch(e){}})();";

        public static readonly string MediaProbeScript =
            "(function(){try{" +
            "var ms=navigator.mediaSession&&navigator.mediaSession.metadata;" +
            "var t=ms&&ms.title?ms.title:'';" +
            "var ar=ms&&ms.artist?ms.artist:'';" +
            "var img='';if(ms&&ms.artwork&&ms.artwork.length){img=ms.artwork[ms.artwork.length-1].src||'';}" +
            "var parseSec=function(s){if(!s)return -1;var m=String(s).trim().match(/^(?:(\\d+):)?(\\d{1,2}):(\\d{2})$/);if(!m)return -1;return (parseInt(m[1]||'0',10)*3600)+(parseInt(m[2],10)*60)+parseInt(m[3],10);};" +
            "var els=document.querySelectorAll('audio,video');var best=null;" +
            "for(var i=0;i<els.length;i++){var e=els[i];if(!e.paused&&e.readyState>0){best=e;break;}if(!best||(isFinite(e.duration)&&e.duration>(best.duration||0)))best=e;}" +
            "if(!best&&window.__tlLastMedia){best=window.__tlLastMedia;}" +
            "else if(best&&best.paused&&window.__tlLastMedia&&!window.__tlLastMedia.paused){best=window.__tlLastMedia;}" +
            "window.__tlActiveVid=(best&&best.tagName==='VIDEO')?best:null;" +
            "var cur=best?(best.currentTime||0):0;" +
            "var dur=(best&&isFinite(best.duration)&&best.duration>0.5)?best.duration:0;" +
            "var vol=best?(typeof best.volume==='number'?best.volume:1):1;" +
            "var paused=best?!!best.paused:(navigator.mediaSession&&navigator.mediaSession.playbackState?navigator.mediaSession.playbackState!=='playing':true);" +
            "if(dur<=0.5&&window.__tlMediaPos&&window.__tlMediaPos.dur>0.5){" +
            "var mp=window.__tlMediaPos;dur=mp.dur;var dt=paused?0:Math.max(0,(Date.now()-mp.ts)/1000*(mp.rate||1));cur=Math.min(dur,Math.max(0,(mp.pos||0)+dt));}" +
            "if(dur<=0.5){" +
            "var rng=document.querySelector('input[data-test-id=\"TIMECODE_SLIDER\"],input[class*=\"Timecode_slider\"],input[type=\"range\"][aria-label*=\"позиц\" i],input[type=\"range\"][aria-label*=\"time\" i],input[type=\"range\"][aria-label*=\"seek\" i],input[type=\"range\"][aria-label*=\"перемот\" i]');" +
            "if(rng){var mx=parseFloat(rng.max||'0'),vl=parseFloat(rng.value||'0');if(isFinite(mx)&&mx>5){dur=mx;cur=isFinite(vl)?Math.max(0,Math.min(dur,vl)):0;}}" +
            "if(dur<=0.5){var srs=document.querySelectorAll('[role=\"slider\"][aria-valuemax]');for(var si=0;si<srs.length;si++){var sr=srs[si],smx=parseFloat(sr.getAttribute('aria-valuemax')||'0'),svl=parseFloat(sr.getAttribute('aria-valuenow')||'0');if(isFinite(smx)&&smx>5){dur=smx;cur=isFinite(svl)?Math.max(0,Math.min(dur,svl)):0;break;}}}" +
            "}" +
            "if(dur<=0.5){" +
            "var eStart=document.querySelector('[data-test-id=\"TIMECODE_TIME_START\"],[class*=\"Timecode_time_start\"],.progress__left,.playback-bar__progress-time-elapsed');" +
            "var eEnd=document.querySelector('[data-test-id=\"TIMECODE_TIME_END\"],[class*=\"Timecode_time_end\"],.progress__right,[data-testid=\"playback-duration\"]');" +
            "if(eStart&&eEnd){var s1=parseSec(eStart.textContent),s2=parseSec(eEnd.textContent);if(s2>5){dur=s2;if(s1>=0)cur=Math.min(dur,s1);}}" +
            "}" +
            "if(dur<=0.5){" +
            "var pbs=document.querySelectorAll('[class*=\"PlayerBar\"],[class*=\"player-controls\"],[class*=\"audio_page_player\"],[data-test-id*=\"PLAYER\"],footer');" +
            "for(var pi=0;pi<pbs.length&&dur<=0.5;pi++){" +
            "var tx=(pbs[pi].innerText||'').replace(/\\s+/g,' ');" +
            "var tm=tx.match(/(?:^|\\s)(\\d{1,2}:\\d{2})\\s+(\\d{1,2}:\\d{2})(?:\\s|$)/);" +
            "if(!tm)tm=tx.match(/(\\d{1,2}:\\d{2}).{0,18}(\\d{1,2}:\\d{2})/);" +
            "if(tm){var a=parseSec(tm[1]),b=parseSec(tm[2]);if(b>5&&a>=0&&a<=b){cur=a;dur=b;break;}}}" +
            "}" +
            "if(dur<=0.5){" +
            "var allR=document.querySelectorAll('input[type=\"range\"]');" +
            "for(var ri=0;ri<allR.length;ri++){var rr=allR[ri],rm=parseFloat(rr.max||'0'),rv=parseFloat(rr.value||'0');if(isFinite(rm)&&rm>=30&&rm<=14400){dur=rm;cur=isFinite(rv)?Math.max(0,Math.min(dur,rv)):0;break;}}" +
            "}" +
            "var isVid=!!(best&&best.tagName==='VIDEO'&&best.videoWidth>0&&best.videoHeight>0);" +
            "if(isVid&&!img){try{var pt=best.getAttribute('poster')||'';if(pt)img=new URL(pt,location.href).href;else{var ym=location.href.match(/(?:youtube\\.com\\/(?:watch\\?.*v=|shorts\\/)|youtu\\.be\\/)([A-Za-z0-9_-]{11})/i);if(ym)img='https://i.ytimg.com/vi/'+ym[1]+'/mqdefault.jpg';}}catch(_){}}" +
            "if(!t){t=(document.title||'').replace(/\\s*[—–\\-|]\\s*(Яндекс Музыка|Yandex Music|YouTube|Spotify|VK.*|SoundCloud)$/i,'').trim();}" +
            "return {title:t,artist:ar,artwork:img,isVideo:isVid,cur:cur,dur:dur,vol:vol,paused:paused,hasEl:!!(best||dur>0.5)};" +
            "}catch(_){return null;}})()";

        public static string BuildSeekScript(string fStr)
        {
            return "(function(){try{" +
                "var f=" + fStr + ";" +
                "var els=document.querySelectorAll('audio,video');for(var i=0;i<els.length;i++){var e=els[i];if(isFinite(e.duration)&&e.duration>0.5){e.currentTime=e.duration*f;return;}}" +
                "if(window.__tlLastMedia&&isFinite(window.__tlLastMedia.duration)&&window.__tlLastMedia.duration>0.5){window.__tlLastMedia.currentTime=window.__tlLastMedia.duration*f;return;}" +
                "var rng=document.querySelector('input[data-test-id=\"TIMECODE_SLIDER\"],input[class*=\"Timecode_slider\"],input[type=\"range\"][aria-label*=\"позиц\" i],input[type=\"range\"][aria-label*=\"time\" i],input[type=\"range\"][aria-label*=\"seek\" i],input[type=\"range\"][aria-label*=\"перемот\" i]');" +
                "if(!rng){var allR=document.querySelectorAll('input[type=\"range\"]');for(var r=0;r<allR.length;r++){var rm=parseFloat(allR[r].max||'0');if(isFinite(rm)&&rm>=30&&rm<=14400){rng=allR[r];break;}}}" +
                "if(rng){var mx=parseFloat(rng.max||'0');if(isFinite(mx)&&mx>0){var nv=mx*f;var setter=Object.getOwnPropertyDescriptor(window.HTMLInputElement.prototype,'value').set;if(setter)setter.call(rng,String(nv));else rng.value=String(nv);rng.dispatchEvent(new Event('input',{bubbles:true}));rng.dispatchEvent(new Event('change',{bubbles:true}));return;}}" +
                "var sl=document.querySelector('[role=\"slider\"][aria-valuemax],[class*=\"Timecode_slider\"],[data-testid=\"progress-bar\"]');" +
                "if(sl){var rc=sl.getBoundingClientRect();if(rc.width>20){var x=rc.left+rc.width*f,y=rc.top+rc.height/2;var ev={bubbles:true,cancelable:true,clientX:x,clientY:y,button:0};sl.dispatchEvent(new MouseEvent('mousedown',ev));sl.dispatchEvent(new MouseEvent('mouseup',ev));sl.dispatchEvent(new MouseEvent('click',ev));}}" +
                "}catch(e){}})();";
        }

        private static readonly object ArtLock = new object();
        private static readonly Dictionary<string, Image> _artCache = new Dictionary<string, Image>(StringComparer.OrdinalIgnoreCase);

        private bool _dark = true;
        private Color _accent = Color.FromArgb(15, 118, 110);
        private bool _playing;
        private bool _isBgMusic;
        private string _title = "";
        private string _subtitle = "";
        private string _artworkUrl = "";
        private Image _coverImg;
        private double _curSec;
        private double _durSec;
        private bool _draggingSeek;
        private double _dragFrac;
        private bool _hoverSeek;
        private int _hoverZone; // 0 none, 1 cover/title, 2 prev, 3 play, 4 next, 5 seek
        private readonly ToolTip _tip = new ToolTip();
        private string _lastTip = "";

        private Rectangle _coverRect;
        private Rectangle _titleRect;
        private Rectangle _prevRect;
        private Rectangle _playRect;
        private Rectangle _nextRect;
        private Rectangle _seekHitRect;
        private Rectangle _seekTrackRect;

        public bool HasContent { get { return !string.IsNullOrEmpty(_title); } }

        static MiniPlayerBar()
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
        }

        public MiniPlayerBar()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Height = 44;
            Width = 320;
            Cursor = Cursors.Default;
            Visible = false;
        }

        public void UpdateState(bool dark, Color accent, string title, string subtitle, string artworkUrl, double curSec, double durSec, bool playing, bool isBgMusic)
        {
            bool changed = (_dark != dark) || (_accent != accent) || (_playing != playing) ||
                           (_isBgMusic != isBgMusic) || (_title != (title ?? "")) || (_subtitle != (subtitle ?? "")) ||
                           (Math.Abs(_curSec - curSec) >= 0.4) || (Math.Abs(_durSec - durSec) >= 0.4) ||
                           (_artworkUrl != (artworkUrl ?? ""));

            _dark = dark;
            _accent = accent;
            _title = title ?? "";
            _subtitle = subtitle ?? "";
            if (!_draggingSeek)
            {
                _curSec = Math.Max(0, curSec);
                _durSec = Math.Max(0, durSec);
            }
            _playing = playing;
            _isBgMusic = isBgMusic;
            BackColor = dark ? Color.FromArgb(53, 54, 58) : Color.White;

            string art = (artworkUrl ?? "").Trim();
            if (art != _artworkUrl)
            {
                _artworkUrl = art;
                LoadArtworkAsync(art);
            }

            string tipText = string.IsNullOrEmpty(_title)
                ? ""
                : (_title + (string.IsNullOrEmpty(_subtitle) ? "" : (" — " + _subtitle)) + (_isBgMusic ? " (фон)" : " (клик — открыть вкладку)"));
            if (tipText != _lastTip)
            {
                _lastTip = tipText;
                try { _tip.SetToolTip(this, tipText); } catch { }
            }
            if (changed) Invalidate();
        }

        private void LoadArtworkAsync(string url)
        {
            if (string.IsNullOrEmpty(url) || (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)))
            {
                _coverImg = null;
                Invalidate();
                return;
            }
            lock (ArtLock)
            {
                Image cached;
                if (_artCache.TryGetValue(url, out cached))
                {
                    _coverImg = cached;
                    Invalidate();
                    return;
                }
            }
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                    req.Method = "GET";
                    req.Proxy = null;
                    req.Timeout = 5000;
                    req.ReadWriteTimeout = 5000;
                    req.UserAgent = "Mozilla/5.0";
                    using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                    using (Stream st = resp.GetResponseStream())
                    using (MemoryStream ms = new MemoryStream())
                    {
                        st.CopyTo(ms);
                        ms.Position = 0;
                        using (Image raw = Image.FromStream(ms))
                        {
                            Bitmap thumb = new Bitmap(64, 64);
                            using (Graphics g = Graphics.FromImage(thumb))
                            {
                                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                                g.SmoothingMode = SmoothingMode.AntiAlias;
                                // Center-crop square cover
                                int s = Math.Min(raw.Width, raw.Height);
                                int sx = (raw.Width - s) / 2;
                                int sy = (raw.Height - s) / 2;
                                g.DrawImage(raw, new Rectangle(0, 0, 64, 64), new Rectangle(sx, sy, s, s), GraphicsUnit.Pixel);
                            }
                            lock (ArtLock)
                            {
                                if (_artCache.Count > 40) _artCache.Clear();
                                _artCache[url] = thumb;
                            }
                            if (!IsDisposed && IsHandleCreated)
                            {
                                try
                                {
                                    BeginInvoke((Action)(delegate
                                    {
                                        if (IsDisposed || _artworkUrl != url) return;
                                        _coverImg = thumb;
                                        Invalidate();
                                    }));
                                }
                                catch { }
                            }
                        }
                    }
                }
                catch { }
            });
        }

        private void ComputeRects()
        {
            int w = Width;
            int h = Height;
            int covSz = 30;
            _coverRect = new Rectangle(7, (h - covSz) / 2, covSz, covSz);

            int ctrlRight = w - 8;
            _nextRect = new Rectangle(ctrlRight - 21, 5, 21, 22);
            _playRect = new Rectangle(_nextRect.Left - 27, 3, 25, 25);
            _prevRect = new Rectangle(_playRect.Left - 22, 5, 21, 22);

            int tx = _coverRect.Right + 8;
            int tw = Math.Max(16, _prevRect.Left - tx - 6);
            _titleRect = new Rectangle(tx, 3, tw, 26);

            bool hasTime = (!_isBgMusic && _durSec > 0.5);
            int timePad = hasTime ? 30 : 0;
            int skL = _coverRect.Right + 8 + timePad;
            int skR = w - 10 - timePad;
            _seekTrackRect = new Rectangle(skL, h - 10, Math.Max(20, skR - skL), 3);
            _seekHitRect = new Rectangle(skL - 4, h - 16, Math.Max(28, skR - skL + 8), 15);
        }

        private double GetProgressFrac()
        {
            if (_draggingSeek) return _dragFrac;
            if (_durSec > 0.1)
                return Math.Max(0.0, Math.Min(1.0, _curSec / _durSec));
            return 0.0;
        }

        private double FracFromX(int x)
        {
            if (_seekTrackRect.Width <= 1) return 0.0;
            return Math.Max(0.0, Math.Min(1.0, (double)(x - _seekTrackRect.Left) / _seekTrackRect.Width));
        }

        private static string FormatTime(double sec)
        {
            int s = Math.Max(0, (int)Math.Round(sec));
            int m = s / 60;
            int r = s % 60;
            return m + ":" + (r < 10 ? "0" : "") + r;
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            ComputeRects();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            ComputeRects();
            if (!_isBgMusic && _durSec > 0.5 && _seekHitRect.Contains(e.Location))
            {
                _draggingSeek = true;
                _dragFrac = FracFromX(e.X);
                Capture = true;
                Invalidate();
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            ComputeRects();
            if (_draggingSeek)
            {
                _dragFrac = FracFromX(e.X);
                Invalidate();
                return;
            }
            bool hs = (!_isBgMusic && _durSec > 0.5 && _seekHitRect.Contains(e.Location));
            int z = 0;
            if (hs) z = 5;
            else if (_prevRect.Contains(e.Location)) z = 2;
            else if (_playRect.Contains(e.Location)) z = 3;
            else if (_nextRect.Contains(e.Location)) z = 4;
            else if (_coverRect.Contains(e.Location) || _titleRect.Contains(e.Location)) z = 1;

            if (z != _hoverZone || hs != _hoverSeek)
            {
                _hoverZone = z;
                _hoverSeek = hs;
                Cursor = z != 0 ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_draggingSeek)
            {
                _draggingSeek = false;
                Capture = false;
                double frac = FracFromX(e.X);
                _curSec = _durSec * frac;
                if (SeekRequested != null) SeekRequested(frac);
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (!_draggingSeek && (_hoverZone != 0 || _hoverSeek))
            {
                _hoverZone = 0;
                _hoverSeek = false;
                Cursor = Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (e.Button != MouseButtons.Left || _draggingSeek) return;
            ComputeRects();
            if (!_isBgMusic && _durSec > 0.5 && _seekHitRect.Contains(e.Location)) return;
            if (_prevRect.Contains(e.Location)) { if (PrevClicked != null) PrevClicked(); }
            else if (_playRect.Contains(e.Location)) { if (PlayPauseClicked != null) PlayPauseClicked(); }
            else if (_nextRect.Contains(e.Location)) { if (NextClicked != null) NextClicked(); }
            else if (_coverRect.Contains(e.Location) || _titleRect.Contains(e.Location)) { if (TitleClicked != null) TitleClicked(); }
        }

        private static GraphicsPath RoundRect(Rectangle r, int rad)
        {
            GraphicsPath gp = new GraphicsPath();
            int d = Math.Max(2, Math.Min(rad * 2, Math.Min(r.Width, r.Height)));
            gp.AddArc(r.Left, r.Top, d, d, 180, 90);
            gp.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            gp.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            gp.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
            gp.CloseFigure();
            return gp;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            ComputeRects();
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(BackColor);

            Color fill = _dark ? Color.FromArgb(36, 38, 44) : Color.FromArgb(242, 244, 248);
            Color border = _playing
                ? Color.FromArgb(_dark ? 130 : 110, _accent.R, _accent.G, _accent.B)
                : (_dark ? Color.FromArgb(68, 72, 82) : Color.FromArgb(212, 218, 226));
            Color fg = _dark ? Color.FromArgb(242, 245, 250) : Color.FromArgb(26, 30, 38);
            Color muted = _dark ? Color.FromArgb(158, 166, 180) : Color.FromArgb(100, 108, 122);
            Color hovBg = _dark ? Color.FromArgb(60, 64, 74) : Color.FromArgb(224, 229, 236);

            // Outer capsule with subtle accent sheen when playing
            Rectangle outer = new Rectangle(1, 1, Width - 3, Height - 3);
            using (GraphicsPath gp = RoundRect(outer, 13))
            {
                using (LinearGradientBrush bgBr = new LinearGradientBrush(
                    outer,
                    _playing ? Color.FromArgb(255, Mix(fill, _accent, _dark ? 0.14f : 0.08f)) : fill,
                    fill,
                    LinearGradientMode.Horizontal))
                {
                    g.FillPath(bgBr, gp);
                }
                using (Pen bp = new Pen(border, 1.15f))
                    g.DrawPath(bp, gp);
            }

            // Rounded album cover (or glowing gradient fallback with musical note)
            using (GraphicsPath cp = RoundRect(_coverRect, 7))
            {
                if (_coverImg != null)
                {
                    Region prevClip = g.Clip;
                    g.SetClip(cp);
                    g.DrawImage(_coverImg, _coverRect);
                    g.Clip = prevClip;
                }
                else
                {
                    Color c2 = ControlPaint.Dark(_accent, 0.25f);
                    using (LinearGradientBrush cb = new LinearGradientBrush(_coverRect, _accent, c2, 45f))
                        g.FillPath(cb, cp);
                    using (Font nf = new Font("Segoe UI", 11.5f, FontStyle.Bold))
                    using (SolidBrush wb = new SolidBrush(Color.FromArgb(240, 255, 255, 255)))
                    using (StringFormat csf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                        g.DrawString("♪", nf, wb, _coverRect, csf);
                }
                using (Pen cpen = new Pen(_dark ? Color.FromArgb(75, 255, 255, 255) : Color.FromArgb(40, 0, 0, 0), 1f))
                    g.DrawPath(cpen, cp);
            }

            // Title + Artist/Site (clean 2 lines, time lives beside the seek slider!)
            string topLine = string.IsNullOrEmpty(_title) ? "Медиа" : _title;
            string subLine = !string.IsNullOrEmpty(_subtitle)
                ? _subtitle
                : (_isBgMusic ? "Фоновая музыка" : "Нажмите для перехода");

            using (Font tf = new Font("Segoe UI", 8.5f, FontStyle.Bold))
            using (SolidBrush tb = new SolidBrush(_hoverZone == 1 ? (_dark ? ControlPaint.Light(_accent, 0.35f) : _accent) : fg))
            using (StringFormat sf = new StringFormat { LineAlignment = StringAlignment.Near, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                g.DrawString(topLine, tf, tb, new RectangleF(_titleRect.Left, _titleRect.Top, _titleRect.Width, 15), sf);

            using (Font sf2 = new Font("Segoe UI", 7.1f))
            using (SolidBrush sb2 = new SolidBrush(muted))
            using (StringFormat sf = new StringFormat { LineAlignment = StringAlignment.Near, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                g.DrawString(subLine, sf2, sb2, new RectangleF(_titleRect.Left, _titleRect.Top + 14, _titleRect.Width, 12), sf);

            // Control buttons hover backgrounds
            if (_hoverZone == 2)
                using (SolidBrush hb = new SolidBrush(hovBg)) g.FillEllipse(hb, _prevRect.Left, _prevRect.Top + 2, 20, 20);
            if (_hoverZone == 4)
                using (SolidBrush hb = new SolidBrush(hovBg)) g.FillEllipse(hb, _nextRect.Left, _nextRect.Top + 2, 20, 20);

            float cy = _playRect.Top + _playRect.Height * 0.5f;

            // Prev icon |◄
            using (SolidBrush pb = new SolidBrush(_hoverZone == 2 ? fg : muted))
            {
                float px = _prevRect.Left + 6.5f;
                g.FillRectangle(pb, px, cy - 4.0f, 1.8f, 8.0f);
                g.FillPolygon(pb, new PointF[] {
                    new PointF(px + 7.8f, cy - 4.2f),
                    new PointF(px + 7.8f, cy + 4.2f),
                    new PointF(px + 2.0f, cy)
                });
            }

            // Glowing Play / Pause circle button
            Color playBg = _playing
                ? (_hoverZone == 3 ? ControlPaint.Light(_accent, 0.14f) : _accent)
                : (_hoverZone == 3 ? Color.FromArgb(80, _accent.R, _accent.G, _accent.B) : (_dark ? Color.FromArgb(56, 60, 70) : Color.FromArgb(224, 228, 236)));
            using (SolidBrush pbg = new SolidBrush(playBg))
                g.FillEllipse(pbg, _playRect.Left + 1, _playRect.Top + 1, 24, 24);
            Color iconCol = _playing ? Color.White : fg;
            using (SolidBrush plb = new SolidBrush(iconCol))
            {
                float mx = _playRect.Left + _playRect.Width * 0.5f;
                if (_playing)
                {
                    g.FillRectangle(plb, mx - 3.6f, cy - 4.6f, 2.5f, 9.2f);
                    g.FillRectangle(plb, mx + 1.1f, cy - 4.6f, 2.5f, 9.2f);
                }
                else
                {
                    g.FillPolygon(plb, new PointF[] {
                        new PointF(mx - 2.8f, cy - 4.8f),
                        new PointF(mx - 2.8f, cy + 4.8f),
                        new PointF(mx + 4.8f, cy)
                    });
                }
            }

            // Next icon ►|
            using (SolidBrush nb = new SolidBrush(_hoverZone == 4 ? fg : muted))
            {
                float nx = _nextRect.Left + 5.5f;
                g.FillPolygon(nb, new PointF[] {
                    new PointF(nx, cy - 4.2f),
                    new PointF(nx, cy + 4.2f),
                    new PointF(nx + 5.8f, cy)
                });
                g.FillRectangle(nb, nx + 6.2f, cy - 4.0f, 1.8f, 8.0f);
            }

            // Interactive Seek Slider with elapsed & total timestamps!
            int trH = (_hoverSeek || _draggingSeek) ? 4 : 3;
            int trY = Height - 10 - ((_hoverSeek || _draggingSeek) ? 1 : 0);
            Rectangle trBg = new Rectangle(_seekTrackRect.Left, trY, _seekTrackRect.Width, trH);

            double frac = GetProgressFrac();
            if (!_isBgMusic && _durSec > 0.5)
            {
                string tCur = FormatTime(_durSec * frac);
                string tTot = FormatTime(_durSec);
                Color curCol = (_hoverSeek || _draggingSeek) ? (_dark ? ControlPaint.Light(_accent, 0.35f) : _accent) : fg;
                using (Font tmF = new Font("Segoe UI", 6.9f, FontStyle.Bold))
                using (SolidBrush cb = new SolidBrush(curCol))
                using (SolidBrush mb = new SolidBrush(muted))
                using (StringFormat lsf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center })
                using (StringFormat rsf = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center })
                {
                    g.DrawString(tCur, tmF, cb, new RectangleF(_coverRect.Right + 6, trY - 4, 29, 12), lsf);
                    g.DrawString(tTot, tmF, mb, new RectangleF(Width - 38, trY - 4, 30, 12), rsf);
                }

                using (GraphicsPath tp = RoundRect(trBg, 2))
                using (SolidBrush tbr = new SolidBrush(_dark ? Color.FromArgb(62, 68, 82) : Color.FromArgb(206, 212, 224)))
                    g.FillPath(tbr, tp);

                int fw = Math.Max(0, (int)Math.Round(trBg.Width * frac));
                if (fw > 0)
                {
                    Rectangle trFill = new Rectangle(trBg.Left, trBg.Top, Math.Max(3, fw), trH);
                    using (GraphicsPath fp = RoundRect(trFill, 2))
                    using (LinearGradientBrush fbr = new LinearGradientBrush(trFill, _accent, ControlPaint.Light(_accent, 0.25f), LinearGradientMode.Horizontal))
                        g.FillPath(fbr, fp);
                }
                float kx = trBg.Left + (float)(trBg.Width * frac);
                float ky = trBg.Top + trH * 0.5f;
                float kr = (_hoverSeek || _draggingSeek) ? 4.8f : 3.4f;
                using (SolidBrush glow = new SolidBrush(Color.FromArgb(_draggingSeek ? 115 : 70, _accent.R, _accent.G, _accent.B)))
                    g.FillEllipse(glow, kx - kr - 2f, ky - kr - 2f, (kr + 2f) * 2f, (kr + 2f) * 2f);
                using (SolidBrush kb = new SolidBrush(Color.White))
                using (Pen kp = new Pen(_accent, 1.3f))
                {
                    g.FillEllipse(kb, kx - kr, ky - kr, kr * 2f, kr * 2f);
                    g.DrawEllipse(kp, kx - kr, ky - kr, kr * 2f, kr * 2f);
                }
            }
            else if (_playing && _isBgMusic)
            {
                using (GraphicsPath tp = RoundRect(trBg, 2))
                using (SolidBrush tbr = new SolidBrush(Color.FromArgb(150, _accent.R, _accent.G, _accent.B)))
                    g.FillPath(tbr, tp);
            }
            else if (!_isBgMusic && HasContent)
            {
                using (GraphicsPath tp = RoundRect(trBg, 2))
                using (SolidBrush tbr = new SolidBrush(_dark ? Color.FromArgb(52, 58, 70) : Color.FromArgb(212, 218, 228)))
                    g.FillPath(tbr, tp);
            }
        }

        private static Color Mix(Color a, Color b, float t)
        {
            int r = (int)Math.Round(a.R + (b.R - a.R) * t);
            int g = (int)Math.Round(a.G + (b.G - a.G) * t);
            int bl = (int)Math.Round(a.B + (b.B - a.B) * t);
            return Color.FromArgb(Math.Max(0, Math.Min(255, r)), Math.Max(0, Math.Min(255, g)), Math.Max(0, Math.Min(255, bl)));
        }
    }
}
