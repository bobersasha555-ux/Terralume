using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace TerraLume
{
    internal sealed class AppSettings
    {
        public string Theme = "system";             // "system" | "light" | "dark"
        public string Accent = "#0F766E";           // hex accent
        public string Accent2 = "";                 // optional secondary gradient hex
        public string CustomBgHex = "";             // optional custom bg hex
        public int AddressRadius = 18;              // 18 | 10 | 4
        public string UiDensity = "normal";         // "compact" | "normal" | "spacious"
        public bool ShowNewTabLogo = true;
        public bool ShowTabFavicons = true;
        public bool SafeSearch = true;
        public bool AllowNewTabs = true;
        public bool SearchCellMode = false;         // false = вкладки (Все/Картинки/Видео/Покупки), true = 4 ячейки

        // Фон и обои
        public string HomeBgStyle = "glow";         // "glow"|...|"live"|"cursor"|"image"
        public string LiveWallpaper = "stars";
        public string CursorWallpaper = "cur_spotlight";
        public string SeasonWallpaper = "s_win_lv_01";
        public int WallpaperDim = 45;               // 0..85
        public int WallpaperBlur = 0;               // 0..20
        public string WallpaperFit = "cover";       // "cover" | "contain" | "tile"
        public bool HomeBgAnimate = true;
        public bool HomeVignette = false;

        // Стекло и эффекты
        public bool GlassCards = true;
        public int HomeCardOpacity = 100;           // 40..100
        public string ShadowDepth = "soft";         // "none" | "soft" | "deep"
        public bool EnableAnimations = true;

        // Типографика
        public string FontFamily = "Segoe UI";      // "Segoe UI"|"Bahnschrift"|"Georgia"|"Consolas"|"Trebuchet MS"|"Verdana"|"Calibri"
        public int FontScale = 100;                 // 90 | 100 | 110 | 120

        // Часы, приветствие и заголовок
        public string ClockStyle = "large";         // "large"|"compact"|"seconds"|"minimal"|"hidden"
        public string ClockFont = "same";           // "same"|"thin"|"bold"|"mono"|"serif"
        public bool ShowClockDate = true;
        public string HomeClockPos = "center";      // "center" | "top"
        public bool HomeGreeting = false;
        public string HomeGreetingName = "";
        public string HomeCustomTitle = "";
        public bool ShowHomeLogo = true;
        public string HomeSearchPlaceholder = "";

        // Ярлыки и виджеты главной
        public string ShortcutShape = "rounded";    // "rounded"|"circle"|"square"|"pill"
        public string ShortcutSize = "md";          // "sm" | "md" | "lg"
        public bool ShortcutLabels = true;
        public bool ShowHomePlayer = true;
        public string HomePlayerPos = "bottom";     // "bottom" | "bottom-right" | "top-left"
        public string HomeVideoCorner = "center";   // "center" | "tl" | "tr" | "bl" | "br"
        public bool ShowHomeShortcuts = true;
        public bool ShowHomeChats = true;

        // Интерфейс и поиск
        public bool ShowAiOverview = true;
        public bool ShowPinnedBar = true;
        public bool ShowAiRail = true;
        public bool AutoStartBackground = true;
        public bool AdBlockEnabled = true;
        public bool AntivirusEnabled = true;
        public bool AntivirusSound = true;
        public bool BgMusicEnabled = false;
        public string BgMusicTrack = "aurora";
        public int BgMusicVolume = 40;
        public string HomeCustomCss = "";
        public Dictionary<string, string> Keybinds = CreateDefaultKeybinds();

        public static void SetAutoStartBackground(bool enable)
        {
            try
            {
                using (Microsoft.Win32.RegistryKey rk = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Run", true))
                {
                    if (rk == null) return;
                    if (enable)
                    {
                        string exe = System.Windows.Forms.Application.ExecutablePath;
                        if (!string.IsNullOrEmpty(exe))
                            rk.SetValue("TerraLume", "\"" + exe + "\" --background");
                    }
                    else
                    {
                        if (rk.GetValue("TerraLume") != null)
                            rk.DeleteValue("TerraLume", false);
                    }
                }
            }
            catch { }
        }

        public static Dictionary<string, string> CreateDefaultKeybinds()
        {
            Dictionary<string, string> d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            d["open_browser"] = "Win+W";
            d["new_tab"] = "F1";
            d["close_tab"] = "F2";
            d["next_tab"] = "Ctrl+D";
            d["prev_tab"] = "Ctrl+A";
            d["open_home"] = "Ctrl+Esc";
            d["open_settings"] = "Ctrl+I";
            d["reload"] = "F5";
            d["back"] = "Ctrl+Left";
            d["forward"] = "Ctrl+Right";
            d["media_play"] = "Ctrl+Up";
            d["media_mute"] = "Ctrl+Down";
            return d;
        }

        public void ResetKeybinds()
        {
            Keybinds = CreateDefaultKeybinds();
        }

        public string GetBind(string id)
        {
            if (string.IsNullOrEmpty(id)) return "";
            if (Keybinds != null)
            {
                string val;
                if (Keybinds.TryGetValue(id, out val))
                    return val ?? "";
            }
            Dictionary<string, string> defs = CreateDefaultKeybinds();
            string dv;
            return defs.TryGetValue(id, out dv) ? dv : "";
        }

        public void SetBind(string id, string combo)
        {
            if (string.IsNullOrEmpty(id)) return;
            if (Keybinds == null) Keybinds = CreateDefaultKeybinds();
            Keybinds[id] = ClampStr(combo, 40);
        }

        public bool MatchesBind(string id, System.Windows.Forms.Keys keyData)
        {
            bool ctrl = (keyData & System.Windows.Forms.Keys.Control) != 0;
            bool alt = (keyData & System.Windows.Forms.Keys.Alt) != 0;
            bool shift = (keyData & System.Windows.Forms.Keys.Shift) != 0;
            System.Windows.Forms.Keys main = keyData & System.Windows.Forms.Keys.KeyCode;
            return MatchesBindEvent(id, ctrl, alt, shift, false, main);
        }

        public bool MatchesBindEvent(string id, bool ctrl, bool alt, bool shift, bool win, System.Windows.Forms.Keys mainKey)
        {
            string combo = GetBind(id);
            if (string.IsNullOrEmpty(combo)) return false;
            bool bc, ba, bs, bw;
            System.Windows.Forms.Keys bk;
            if (!TryParseBindParts(combo, out bc, out ba, out bs, out bw, out bk)) return false;
            return bc == ctrl && ba == alt && bs == shift && bw == win && bk == mainKey;
        }

        public static bool TryParseBind(string combo, out System.Windows.Forms.Keys keyData)
        {
            keyData = System.Windows.Forms.Keys.None;
            bool bc, ba, bs, bw;
            System.Windows.Forms.Keys main;
            if (!TryParseBindParts(combo, out bc, out ba, out bs, out bw, out main)) return false;
            if (bw) return false;
            keyData = main
                | (bc ? System.Windows.Forms.Keys.Control : System.Windows.Forms.Keys.None)
                | (ba ? System.Windows.Forms.Keys.Alt : System.Windows.Forms.Keys.None)
                | (bs ? System.Windows.Forms.Keys.Shift : System.Windows.Forms.Keys.None);
            return true;
        }

        public static bool TryParseBindParts(string combo, out bool ctrl, out bool alt, out bool shift, out bool win, out System.Windows.Forms.Keys mainKey)
        {
            ctrl = false; alt = false; shift = false; win = false;
            mainKey = System.Windows.Forms.Keys.None;
            if (string.IsNullOrEmpty(combo)) return false;
            string[] parts = combo.Split(new char[] { '+' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return false;
            for (int i = 0; i < parts.Length; i++)
            {
                string p = parts[i].Trim();
                string pl = p.ToLowerInvariant();
                if (pl == "ctrl" || pl == "control") ctrl = true;
                else if (pl == "alt") alt = true;
                else if (pl == "shift") shift = true;
                else if (pl == "win" || pl == "meta" || pl == "super") win = true;
                else if (pl == "esc" || pl == "escape") mainKey = System.Windows.Forms.Keys.Escape;
                else if (p == ",") mainKey = System.Windows.Forms.Keys.Oemcomma;
                else if (p == ".") mainKey = System.Windows.Forms.Keys.OemPeriod;
                else if (p == "-") mainKey = System.Windows.Forms.Keys.OemMinus;
                else if (p == "=") mainKey = System.Windows.Forms.Keys.Oemplus;
                else if (p == ";") mainKey = System.Windows.Forms.Keys.OemSemicolon;
                else if (p == "'") mainKey = System.Windows.Forms.Keys.OemQuotes;
                else if (p == "/") mainKey = System.Windows.Forms.Keys.OemQuestion;
                else if (p == "\\") mainKey = System.Windows.Forms.Keys.OemPipe;
                else if (p == "[") mainKey = System.Windows.Forms.Keys.OemOpenBrackets;
                else if (p == "]") mainKey = System.Windows.Forms.Keys.OemCloseBrackets;
                else if (p == "`") mainKey = System.Windows.Forms.Keys.Oemtilde;
                else if (p.Length == 1 && char.IsDigit(p[0]))
                    mainKey = (System.Windows.Forms.Keys)((int)System.Windows.Forms.Keys.D0 + (p[0] - '0'));
                else
                {
                    try
                    {
                        object k = Enum.Parse(typeof(System.Windows.Forms.Keys), p, true);
                        mainKey = (System.Windows.Forms.Keys)k;
                    }
                    catch { return false; }
                }
            }
            return mainKey != System.Windows.Forms.Keys.None;
        }

        private static readonly string DataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "TerraLume");
        private static readonly string FilePath = Path.Combine(DataDir, "settings.json");
        private static readonly string WallpaperPath = Path.Combine(DataDir, "wallpaper.bin");
        private static readonly string WallpaperMimePath = Path.Combine(DataDir, "wallpaper.mime");

        public static readonly string[] AllowedFonts = new string[]
        {
            "Segoe UI", "Bahnschrift", "Georgia", "Consolas", "Trebuchet MS",
            "Verdana", "Calibri", "Arial", "Tahoma", "Times New Roman",
            "Courier New", "Cambria", "Impact", "Palatino Linotype", "Comic Sans MS",
            "Candara", "Corbel", "Constantia", "Franklin Gothic Medium", "Segoe Print"
        };
        public static readonly string[] AllowedBgStyles = new string[]
        {
            "glow", "aurora", "sunset", "mesh", "dots", "grid", "waves", "solid",
            "spotlight", "horizon", "diagonal", "rings", "blueprint", "stripes",
            "hex", "cosmos", "emerald", "crimson", "ocean", "paper",
            "live", "cursor", "season", "image"
        };
        public static readonly string[] AllowedLiveWallpapers = new string[]
        {
            "stars", "nebula", "rain", "particles", "matrix", "sakura", "aurora_live", "ocean_live",
            "snow", "fireflies", "bubbles", "meteors", "bokeh", "hex_live", "tunnel", "confetti",
            "ember", "radar", "net_grid", "equalizer"
        };
        public static readonly string[] AllowedCursorWallpapers = new string[]
        {
            "cur_spotlight", "cur_repel", "cur_attract", "cur_trail", "cur_ripples",
            "cur_constellation", "cur_parallax", "cur_tiltgrid", "cur_sparks", "cur_bubbles",
            "cur_gravity", "cur_lens", "cur_compass", "cur_wave", "cur_glowgrid",
            "cur_petals", "cur_vortex", "cur_aurora", "cur_crosshair", "cur_prism"
        };
        public static readonly string[] AllowedSeasonWallpapers = new string[]
        {
            "season_winter", "season_spring", "season_summer", "season_autumn"
        };

        public static bool DetectSystemDark()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    if (key != null)
                    {
                        object val = key.GetValue("AppsUseLightTheme");
                        if (val != null)
                            return Convert.ToInt32(val) == 0;
                    }
                }
            }
            catch { }
            return false;
        }

        public bool IsDark
        {
            get
            {
                if (string.Equals(Theme, "dark", StringComparison.OrdinalIgnoreCase)) return true;
                if (string.Equals(Theme, "light", StringComparison.OrdinalIgnoreCase)) return false;
                return DetectSystemDark();
            }
        }

        public Color AccentColor
        {
            get
            {
                try { return ColorTranslator.FromHtml(Accent); }
                catch { return Color.FromArgb(15, 118, 110); }
            }
        }

        public string EffectiveAccent2
        {
            get
            {
                string s = CleanHex(Accent2);
                if (!string.IsNullOrEmpty(s)) return s;
                return Accent;
            }
        }

        public static string CleanHex(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            string s = raw.Trim();
            if (!s.StartsWith("#")) return "";
            if (s.Length != 4 && s.Length != 7) return "";
            for (int i = 1; i < s.Length; i++)
            {
                char c = s[i];
                bool ok = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
                if (!ok) return "";
            }
            return s.ToUpperInvariant();
        }

        public static bool IsAllowed(string val, string[] allowed)
        {
            for (int i = 0; i < allowed.Length; i++)
                if (string.Equals(val, allowed[i], StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static int ClampInt(object v, int min, int max, int fallback)
        {
            try
            {
                int x = Convert.ToInt32(v);
                if (x < min) return min;
                if (x > max) return max;
                return x;
            }
            catch { return fallback; }
        }

        private static string ClampStr(object v, int maxLen)
        {
            string s = v == null ? "" : (Convert.ToString(v) ?? "");
            s = s.Trim();
            if (s.Length > maxLen) s = s.Substring(0, maxLen);
            return s;
        }

        private void ApplyDict(Dictionary<string, object> dict, bool includeBehavior)
        {
            if (dict == null) return;
            object v;
            if (dict.TryGetValue("theme", out v) && v != null)
            {
                string th = Convert.ToString(v).ToLowerInvariant();
                if (th == "system" || th == "light" || th == "dark") Theme = th;
            }
            if (dict.TryGetValue("accent", out v) && v != null)
            {
                string ac = CleanHex(Convert.ToString(v));
                if (!string.IsNullOrEmpty(ac)) Accent = ac;
            }
            if (dict.TryGetValue("accent2", out v))
                Accent2 = CleanHex(v == null ? "" : Convert.ToString(v));
            if (dict.TryGetValue("custom_bg", out v))
                CustomBgHex = CleanHex(v == null ? "" : Convert.ToString(v));
            if (dict.TryGetValue("address_radius", out v) && v != null)
            {
                int rad = ClampInt(v, 0, 24, 18);
                if (rad == 4 || rad == 10 || rad == 18) AddressRadius = rad;
            }
            if (dict.TryGetValue("ui_density", out v) && v != null)
            {
                string d = Convert.ToString(v).ToLowerInvariant();
                if (d == "compact" || d == "normal" || d == "spacious") UiDensity = d;
            }
            if (includeBehavior)
            {
                if (dict.TryGetValue("safe_search", out v) && v != null) SafeSearch = Convert.ToBoolean(v);
                if (dict.TryGetValue("allow_new_tabs", out v) && v != null) AllowNewTabs = Convert.ToBoolean(v);
                if (dict.TryGetValue("search_cell_mode", out v) && v != null) SearchCellMode = Convert.ToBoolean(v);
            }
            if (dict.TryGetValue("show_newtab_logo", out v) && v != null) ShowNewTabLogo = Convert.ToBoolean(v);
            if (dict.TryGetValue("show_tab_favicons", out v) && v != null) ShowTabFavicons = Convert.ToBoolean(v);

            if (dict.TryGetValue("home_bg_style", out v) && v != null)
            {
                string hb = Convert.ToString(v).ToLowerInvariant();
                if (IsAllowed(hb, AllowedBgStyles)) HomeBgStyle = hb;
            }
            if (dict.TryGetValue("live_wallpaper", out v) && v != null)
            {
                string lw = Convert.ToString(v).ToLowerInvariant();
                if (IsAllowed(lw, AllowedLiveWallpapers)) LiveWallpaper = lw;
            }
            if (dict.TryGetValue("cursor_wallpaper", out v) && v != null)
            {
                string cw = Convert.ToString(v).ToLowerInvariant();
                if (IsAllowed(cw, AllowedCursorWallpapers)) CursorWallpaper = cw;
            }
            if (dict.TryGetValue("season_wallpaper", out v) && v != null)
            {
                string sw = Convert.ToString(v).ToLowerInvariant();
                if (SeasonWallpapers.IsValid(sw)) SeasonWallpaper = sw;
            }
            if (dict.TryGetValue("wallpaper_dim", out v) && v != null) WallpaperDim = ClampInt(v, 0, 85, 45);
            if (dict.TryGetValue("wallpaper_blur", out v) && v != null) WallpaperBlur = ClampInt(v, 0, 20, 0);
            if (dict.TryGetValue("wallpaper_fit", out v) && v != null)
            {
                string wf = Convert.ToString(v).ToLowerInvariant();
                if (wf == "cover" || wf == "contain" || wf == "tile") WallpaperFit = wf;
            }
            if (dict.TryGetValue("home_bg_animate", out v) && v != null) HomeBgAnimate = Convert.ToBoolean(v);
            if (dict.TryGetValue("home_vignette", out v) && v != null) HomeVignette = Convert.ToBoolean(v);

            if (dict.TryGetValue("glass_cards", out v) && v != null) GlassCards = Convert.ToBoolean(v);
            if (dict.TryGetValue("home_card_opacity", out v) && v != null) HomeCardOpacity = ClampInt(v, 40, 100, 100);
            if (dict.TryGetValue("shadow_depth", out v) && v != null)
            {
                string sd = Convert.ToString(v).ToLowerInvariant();
                if (sd == "none" || sd == "soft" || sd == "deep") ShadowDepth = sd;
            }
            if (dict.TryGetValue("enable_animations", out v) && v != null) EnableAnimations = Convert.ToBoolean(v);

            if (dict.TryGetValue("font_family", out v) && v != null)
            {
                string ff = Convert.ToString(v).Trim();
                for (int i = 0; i < AllowedFonts.Length; i++)
                    if (string.Equals(ff, AllowedFonts[i], StringComparison.OrdinalIgnoreCase)) FontFamily = AllowedFonts[i];
            }
            if (dict.TryGetValue("font_scale", out v) && v != null)
            {
                int fs = ClampInt(v, 90, 120, 100);
                if (fs == 90 || fs == 100 || fs == 110 || fs == 120) FontScale = fs;
            }

            if (dict.TryGetValue("clock_style", out v) && v != null)
            {
                string cs = Convert.ToString(v).ToLowerInvariant();
                if (cs == "large" || cs == "compact" || cs == "seconds" || cs == "minimal" || cs == "hidden") ClockStyle = cs;
            }
            if (dict.TryGetValue("clock_font", out v) && v != null)
            {
                string cf = Convert.ToString(v).ToLowerInvariant();
                if (cf == "same" || cf == "thin" || cf == "bold" || cf == "mono" || cf == "serif") ClockFont = cf;
            }
            if (dict.TryGetValue("show_clock_date", out v) && v != null) ShowClockDate = Convert.ToBoolean(v);
            if (dict.TryGetValue("home_clock_pos", out v) && v != null)
            {
                string cp = Convert.ToString(v).ToLowerInvariant();
                if (cp == "center" || cp == "top") HomeClockPos = cp;
            }
            if (dict.TryGetValue("home_greeting", out v) && v != null) HomeGreeting = Convert.ToBoolean(v);
            if (dict.TryGetValue("home_greeting_name", out v)) HomeGreetingName = ClampStr(v, 32);
            if (dict.TryGetValue("home_custom_title", out v)) HomeCustomTitle = ClampStr(v, 32);
            if (dict.TryGetValue("show_home_logo", out v) && v != null) ShowHomeLogo = Convert.ToBoolean(v);
            if (dict.TryGetValue("home_search_placeholder", out v)) HomeSearchPlaceholder = ClampStr(v, 48);

            if (dict.TryGetValue("shortcut_shape", out v) && v != null)
            {
                string ss = Convert.ToString(v).ToLowerInvariant();
                if (ss == "rounded" || ss == "circle" || ss == "square" || ss == "pill") ShortcutShape = ss;
            }
            if (dict.TryGetValue("shortcut_size", out v) && v != null)
            {
                string sz = Convert.ToString(v).ToLowerInvariant();
                if (sz == "sm" || sz == "md" || sz == "lg") ShortcutSize = sz;
            }
            if (dict.TryGetValue("shortcut_labels", out v) && v != null) ShortcutLabels = Convert.ToBoolean(v);
            if (dict.TryGetValue("show_home_player", out v) && v != null) ShowHomePlayer = Convert.ToBoolean(v);
            if (dict.TryGetValue("home_player_pos", out v) && v != null)
            {
                string pp = Convert.ToString(v).ToLowerInvariant();
                if (pp == "bottom" || pp == "bottom-right" || pp == "top-left") HomePlayerPos = pp;
            }
            if (dict.TryGetValue("home_video_corner", out v) && v != null)
            {
                string vc = Convert.ToString(v).ToLowerInvariant();
                if (vc == "center" || vc == "tl" || vc == "tr" || vc == "bl" || vc == "br") HomeVideoCorner = vc;
            }
            if (dict.TryGetValue("show_home_shortcuts", out v) && v != null) ShowHomeShortcuts = Convert.ToBoolean(v);
            if (dict.TryGetValue("show_home_chats", out v) && v != null) ShowHomeChats = Convert.ToBoolean(v);

            if (dict.TryGetValue("show_ai_overview", out v) && v != null) ShowAiOverview = Convert.ToBoolean(v);
            if (dict.TryGetValue("show_pinned_bar", out v) && v != null) ShowPinnedBar = Convert.ToBoolean(v);
            if (dict.TryGetValue("show_ai_rail", out v) && v != null) ShowAiRail = Convert.ToBoolean(v);
            if (dict.TryGetValue("autostart_bg", out v) && v != null) AutoStartBackground = Convert.ToBoolean(v);
            if (dict.TryGetValue("adblock_enabled", out v) && v != null) AdBlockEnabled = Convert.ToBoolean(v);
            if (dict.TryGetValue("antivirus_enabled", out v) && v != null) AntivirusEnabled = Convert.ToBoolean(v);
            if (dict.TryGetValue("antivirus_sound", out v) && v != null) AntivirusSound = Convert.ToBoolean(v);
            if (dict.TryGetValue("bg_music_enabled", out v) && v != null) BgMusicEnabled = Convert.ToBoolean(v);
            if (dict.TryGetValue("bg_music_track", out v) && v != null)
            {
                string mt = Convert.ToString(v).ToLowerInvariant();
                if (BgMusicCatalog.IsValid(mt)) BgMusicTrack = mt;
            }
            if (dict.TryGetValue("bg_music_volume", out v) && v != null)
            {
                int mv = Convert.ToInt32(v);
                if (mv < 0) mv = 0; if (mv > 100) mv = 100;
                BgMusicVolume = mv;
            }
            if (dict.TryGetValue("home_custom_css", out v)) HomeCustomCss = ClampStr(v, 2000);
            Dictionary<string, object> kbDict = null;
            if (dict.TryGetValue("keybinds", out v)) kbDict = v as Dictionary<string, object>;
            if (kbDict != null)
            {
                if (Keybinds == null) Keybinds = CreateDefaultKeybinds();
                foreach (KeyValuePair<string, object> kv in kbDict)
                {
                    if (!string.IsNullOrEmpty(kv.Key))
                        Keybinds[kv.Key] = ClampStr(kv.Value, 40);
                }
            }
        }

        public static AppSettings Load()
        {
            AppSettings s = new AppSettings();
            try
            {
                if (!File.Exists(FilePath)) return s;
                string json = File.ReadAllText(FilePath, Encoding.UTF8).TrimStart('\uFEFF');
                JavaScriptSerializer js = new JavaScriptSerializer();
                Dictionary<string, object> dict = js.DeserializeObject(json) as Dictionary<string, object>;
                s.ApplyDict(dict, true);
            }
            catch { }
            return s;
        }

        private Dictionary<string, object> ToDict(bool includeBehavior)
        {
            Dictionary<string, object> dict = new Dictionary<string, object>();
            dict["theme"] = Theme;
            dict["accent"] = Accent;
            dict["accent2"] = Accent2 ?? "";
            dict["custom_bg"] = CustomBgHex ?? "";
            dict["address_radius"] = AddressRadius;
            dict["ui_density"] = UiDensity;
            if (includeBehavior)
            {
                dict["safe_search"] = SafeSearch;
                dict["allow_new_tabs"] = AllowNewTabs;
                dict["search_cell_mode"] = SearchCellMode;
            }
            dict["show_newtab_logo"] = ShowNewTabLogo;
            dict["show_tab_favicons"] = ShowTabFavicons;
            dict["home_bg_style"] = HomeBgStyle;
            dict["live_wallpaper"] = LiveWallpaper;
            dict["cursor_wallpaper"] = CursorWallpaper;
            dict["season_wallpaper"] = SeasonWallpaper;
            dict["wallpaper_dim"] = WallpaperDim;
            dict["wallpaper_blur"] = WallpaperBlur;
            dict["wallpaper_fit"] = WallpaperFit;
            dict["home_bg_animate"] = HomeBgAnimate;
            dict["home_vignette"] = HomeVignette;
            dict["glass_cards"] = GlassCards;
            dict["home_card_opacity"] = HomeCardOpacity;
            dict["shadow_depth"] = ShadowDepth;
            dict["enable_animations"] = EnableAnimations;
            dict["font_family"] = FontFamily;
            dict["font_scale"] = FontScale;
            dict["clock_style"] = ClockStyle;
            dict["clock_font"] = ClockFont;
            dict["show_clock_date"] = ShowClockDate;
            dict["home_clock_pos"] = HomeClockPos;
            dict["home_greeting"] = HomeGreeting;
            dict["home_greeting_name"] = HomeGreetingName ?? "";
            dict["home_custom_title"] = HomeCustomTitle ?? "";
            dict["show_home_logo"] = ShowHomeLogo;
            dict["home_search_placeholder"] = HomeSearchPlaceholder ?? "";
            dict["shortcut_shape"] = ShortcutShape;
            dict["shortcut_size"] = ShortcutSize;
            dict["shortcut_labels"] = ShortcutLabels;
            dict["show_home_player"] = ShowHomePlayer;
            dict["home_player_pos"] = HomePlayerPos;
            dict["home_video_corner"] = HomeVideoCorner ?? "center";
            dict["show_home_shortcuts"] = ShowHomeShortcuts;
            dict["show_home_chats"] = ShowHomeChats;
            dict["show_ai_overview"] = ShowAiOverview;
            dict["show_pinned_bar"] = ShowPinnedBar;
            dict["show_ai_rail"] = ShowAiRail;
            dict["autostart_bg"] = AutoStartBackground;
            dict["adblock_enabled"] = AdBlockEnabled;
            dict["antivirus_enabled"] = AntivirusEnabled;
            dict["antivirus_sound"] = AntivirusSound;
            dict["bg_music_enabled"] = BgMusicEnabled;
            dict["bg_music_track"] = BgMusicTrack;
            dict["bg_music_volume"] = BgMusicVolume;
            dict["home_custom_css"] = HomeCustomCss ?? "";
            if (Keybinds == null) Keybinds = CreateDefaultKeybinds();
            Dictionary<string, object> kbOut = new Dictionary<string, object>();
            foreach (KeyValuePair<string, string> kv in Keybinds)
                kbOut[kv.Key] = kv.Value ?? "";
            dict["keybinds"] = kbOut;
            return dict;
        }

        private static readonly object SaveLock = new object();

        public void Save()
        {
            lock (SaveLock)
            {
                try
                {
                    Directory.CreateDirectory(DataDir);
                    JavaScriptSerializer js = new JavaScriptSerializer();
                    string json = js.Serialize(ToDict(true));
                    string tmp = FilePath + ".tmp";
                    File.WriteAllText(tmp, json, new UTF8Encoding(false));
                    if (File.Exists(FilePath)) File.Delete(FilePath);
                    File.Move(tmp, FilePath);
                }
                catch { }
            }
        }

        public string ExportThemeJson()
        {
            return new JavaScriptSerializer().Serialize(ToDict(false));
        }

        public bool ImportThemeJson(string json)
        {
            try
            {
                if (string.IsNullOrEmpty(json)) return false;
                Dictionary<string, object> dict = new JavaScriptSerializer().DeserializeObject(json.TrimStart('\uFEFF')) as Dictionary<string, object>;
                if (dict == null || dict.Count == 0) return false;
                ApplyDict(dict, false);
                Save();
                return true;
            }
            catch { return false; }
        }

        private void SetPreset(string theme, string a1, string a2, string bgHex, string bgStyle, string font, int rad, string clkFont, string scShape, int cardOp, string shadow, bool vig, bool anim)
        {
            Theme = theme;
            Accent = a1;
            Accent2 = a2;
            CustomBgHex = bgHex;
            HomeBgStyle = bgStyle;
            FontFamily = font;
            AddressRadius = rad;
            ClockFont = clkFont;
            ShortcutShape = scShape;
            GlassCards = (cardOp < 100);
            HomeCardOpacity = cardOp;
            ShadowDepth = shadow;
            HomeVignette = vig;
            HomeBgAnimate = anim;
        }

        public void ApplyPreset(string id)
        {
            string p = (id ?? "").ToLowerInvariant();
            if (p == "default")
            {
                Theme = "system"; Accent = "#0F766E"; Accent2 = ""; CustomBgHex = "";
                AddressRadius = 18; UiDensity = "normal";
                HomeBgStyle = "glow";
            LiveWallpaper = "stars"; CursorWallpaper = "cur_spotlight"; SeasonWallpaper = "s_win_lv_01"; WallpaperDim = 45; WallpaperBlur = 0; WallpaperFit = "cover";
                HomeBgAnimate = true; HomeVignette = false;
                GlassCards = true; HomeCardOpacity = 100; ShadowDepth = "soft"; EnableAnimations = true;
                FontFamily = "Segoe UI"; FontScale = 100;
                ClockStyle = "large"; ClockFont = "same"; ShowClockDate = true; HomeClockPos = "center";
                HomeGreeting = false; HomeGreetingName = ""; HomeCustomTitle = ""; ShowHomeLogo = true; HomeSearchPlaceholder = "";
                ShortcutShape = "rounded"; ShortcutSize = "md"; ShortcutLabels = true;
                ShowHomePlayer = true; HomePlayerPos = "bottom"; ShowHomeShortcuts = true; ShowHomeChats = true;
                ShowAiOverview = true; ShowPinnedBar = true; ShowAiRail = true;
                ShowNewTabLogo = true; ShowTabFavicons = true; HomeCustomCss = "";
            }
            else if (p == "ocean")    SetPreset("dark",  "#0EA5E9", "#2DD4BF", "#071726", "waves",  "Bahnschrift",  18, "thin",  "rounded", 84, "deep", true,  true);
            else if (p == "lavender") SetPreset("dark",  "#A78BFA", "#F472B6", "#161226", "aurora", "Segoe UI",     18, "thin",  "pill",    82, "soft", false, true);
            else if (p == "matcha")   SetPreset("light", "#4D7C0F", "#10B981", "#F4F8EC", "dots",   "Trebuchet MS", 18, "same",  "rounded", 92, "soft", false, false);
            else if (p == "volcano")  SetPreset("dark",  "#EF4444", "#F97316", "#180C0C", "sunset", "Bahnschrift",  4,  "bold",  "square",  84, "deep", true,  true);
            else if (p == "arctic")   SetPreset("light", "#0284C7", "#6366F1", "#EFF6FF", "mesh",   "Segoe UI",     18, "thin",  "circle",  90, "soft", false, true);
            else if (p == "coffee")   SetPreset("dark",  "#D97706", "#92400E", "#1A130F", "glow",   "Georgia",      10, "serif", "rounded", 88, "soft", true,  false);
            else if (p == "synth")    SetPreset("dark",  "#F43F5E", "#8B5CF6", "#12071F", "grid",   "Consolas",     4,  "mono",  "square",  80, "deep", true,  true);
            else if (p == "mint")     SetPreset("light", "#0D9488", "#06B6D4", "#ECFDF5", "waves",  "Calibri",      18, "same",  "pill",    92, "soft", false, true);
            else if (p == "gold")     SetPreset("dark",  "#EAB308", "#F59E0B", "#0F0F12", "glow",   "Georgia",      10, "serif", "square",  86, "deep", true,  false);
            else if (p == "coral")    SetPreset("light", "#F97316", "#EC4899", "#FFF5F2", "sunset", "Trebuchet MS", 18, "bold",  "circle",  92, "soft", false, true);
            else if (p == "matrix")   SetPreset("dark",  "#22C55E", "#15803D", "#050D07", "grid",   "Consolas",     4,  "mono",  "square",  82, "deep", true,  false);
            else if (p == "velvet")   SetPreset("dark",  "#E11D48", "#9333EA", "#170B14", "mesh",   "Georgia",      10, "serif", "rounded", 82, "deep", true,  true);
            else if (p == "sand")     SetPreset("light", "#B45309", "#D97706", "#FBF6EE", "dots",   "Georgia",      18, "serif", "pill",    94, "soft", false, false);
            else if (p == "cobalt")   SetPreset("dark",  "#3B82F6", "#06B6D4", "#0A1224", "aurora", "Bahnschrift",  10, "same",  "rounded", 84, "deep", true,  true);
            else if (p == "plum")     SetPreset("dark",  "#C084FC", "#FB7185", "#1B0F22", "waves",  "Trebuchet MS", 18, "thin",  "circle",  82, "soft", true,  true);
            else if (p == "graphite") SetPreset("dark",  "#94A3B8", "#38BDF8", "#15181C", "solid",  "Verdana",      4,  "same",  "square",  100,"none", false, false);
            else if (p == "peach")    SetPreset("light", "#EA580C", "#FACC15", "#FFF8F0", "glow",   "Segoe UI",     18, "same",  "rounded", 92, "soft", false, true);
            else if (p == "jade")     SetPreset("dark",  "#10B981", "#06B6D4", "#091817", "mesh",   "Bahnschrift",  18, "thin",  "pill",    84, "deep", true,  true);
            else if (p == "frost")    SetPreset("light", "#64748B", "#0EA5E9", "#F1F5F9", "grid",   "Verdana",      10, "same",  "rounded", 94, "soft", false, false);
            else if (p == "cosmic")   SetPreset("dark",  "#818CF8", "#22D3EE", "#09091A", "dots",   "Consolas",     18, "mono",  "circle",  80, "deep", true,  true);
            Save();
        }
        public void Reset()
        {
            Theme = "system";
            Accent = "#0F766E";
            Accent2 = "";
            CustomBgHex = "";
            AddressRadius = 18;
            UiDensity = "normal";
            ShowNewTabLogo = true;
            ShowTabFavicons = true;
            SafeSearch = true;
            AllowNewTabs = true;
            SearchCellMode = false;
            HomeBgStyle = "glow";
            LiveWallpaper = "stars";
            CursorWallpaper = "cur_spotlight";
            SeasonWallpaper = "s_win_lv_01";
            WallpaperDim = 45;
            WallpaperBlur = 0;
            WallpaperFit = "cover";
            HomeBgAnimate = true;
            HomeVignette = false;
            GlassCards = true;
            HomeCardOpacity = 100;
            ShadowDepth = "soft";
            EnableAnimations = true;
            FontFamily = "Segoe UI";
            FontScale = 100;
            ClockStyle = "large";
            ClockFont = "same";
            ShowClockDate = true;
            HomeClockPos = "center";
            HomeGreeting = false;
            HomeGreetingName = "";
            HomeCustomTitle = "";
            ShowHomeLogo = true;
            HomeSearchPlaceholder = "";
            ShortcutShape = "rounded";
            ShortcutSize = "md";
            ShortcutLabels = true;
            ShowHomePlayer = true;
            HomePlayerPos = "bottom";
            ShowHomeShortcuts = true;
            ShowHomeChats = true;
            ShowAiOverview = true;
            ShowPinnedBar = true;
            ShowAiRail = true;
            HomeCustomCss = "";
            Save();
        }

        public static bool HasWallpaper()
        {
            try { return File.Exists(WallpaperPath) && new FileInfo(WallpaperPath).Length > 0; } catch { return false; }
        }

        public static bool SaveWallpaper(string sourceFilePath)
        {
            try
            {
                if (string.IsNullOrEmpty(sourceFilePath) || !File.Exists(sourceFilePath)) return false;
                FileInfo fi = new FileInfo(sourceFilePath);
                if (fi.Length == 0 || fi.Length > 6 * 1024 * 1024) return false;
                string ext = (Path.GetExtension(sourceFilePath) ?? "").ToLowerInvariant();
                string mime = "image/jpeg";
                if (ext == ".png") mime = "image/png";
                else if (ext == ".webp") mime = "image/webp";
                else if (ext == ".gif") mime = "image/gif";
                else if (ext == ".bmp") mime = "image/bmp";
                Directory.CreateDirectory(DataDir);
                File.WriteAllBytes(WallpaperPath, File.ReadAllBytes(sourceFilePath));
                File.WriteAllText(WallpaperMimePath, mime, new UTF8Encoding(false));
                return true;
            }
            catch { return false; }
        }

        public static void ClearWallpaper()
        {
            try { if (File.Exists(WallpaperPath)) File.Delete(WallpaperPath); } catch { }
            try { if (File.Exists(WallpaperMimePath)) File.Delete(WallpaperMimePath); } catch { }
        }

        private static readonly object _wpCacheLock = new object();
        private static string _wpCacheKey = "";
        private static string _wpCacheUri = "";

        public static string LoadWallpaperDataUri()
        {
            try
            {
                if (!File.Exists(WallpaperPath)) return "";
                FileInfo fi = new FileInfo(WallpaperPath);
                if (fi.Length == 0 || fi.Length > 20 * 1024 * 1024) return "";
                string key = fi.Length.ToString() + ":" + fi.LastWriteTimeUtc.Ticks.ToString();
                lock (_wpCacheLock)
                {
                    if (_wpCacheKey == key && !string.IsNullOrEmpty(_wpCacheUri))
                        return _wpCacheUri;
                }

                byte[] bytes = File.ReadAllBytes(WallpaperPath);
                string mime = "image/jpeg";
                if (File.Exists(WallpaperMimePath))
                {
                    string m = File.ReadAllText(WallpaperMimePath, Encoding.UTF8).Trim();
                    if (m.StartsWith("image/")) mime = m;
                }

                // WebView2 NavigateToString имеет жёсткий лимит 2 МБ на весь HTML!
                // Если файл обоев крупнее 900 КБ — аккуратно сжимаем в JPEG до 1920px (высокое качество, ~200-400 КБ).
                if (bytes.Length > 900 * 1024)
                {
                    byte[] optimized = CompressWallpaperToJpeg(bytes, 1920, 82L);
                    if (optimized != null && optimized.Length > 0 && optimized.Length <= 1150 * 1024)
                    {
                        bytes = optimized;
                        mime = "image/jpeg";
                    }
                    else
                    {
                        byte[] optimized2 = CompressWallpaperToJpeg(bytes, 1600, 72L);
                        if (optimized2 != null && optimized2.Length > 0 && optimized2.Length <= 1150 * 1024)
                        {
                            bytes = optimized2;
                            mime = "image/jpeg";
                        }
                        else
                        {
                            return "";
                        }
                    }
                }

                string uri = "data:" + mime + ";base64," + Convert.ToBase64String(bytes);
                lock (_wpCacheLock)
                {
                    _wpCacheKey = key;
                    _wpCacheUri = uri;
                }
                return uri;
            }
            catch { return ""; }
        }

        private static byte[] CompressWallpaperToJpeg(byte[] srcBytes, int maxDim, long quality)
        {
            try
            {
                using (MemoryStream msIn = new MemoryStream(srcBytes))
                using (System.Drawing.Image img = System.Drawing.Image.FromStream(msIn))
                {
                    int nw = img.Width;
                    int nh = img.Height;
                    if (nw <= 0 || nh <= 0) return null;
                    if (nw > maxDim || nh > maxDim)
                    {
                        double ratio = Math.Min((double)maxDim / nw, (double)maxDim / nh);
                        nw = Math.Max(1, (int)Math.Round(nw * ratio));
                        nh = Math.Max(1, (int)Math.Round(nh * ratio));
                    }
                    using (System.Drawing.Bitmap bmp = new System.Drawing.Bitmap(nw, nh))
                    {
                        using (System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(bmp))
                        {
                            g.CompositingQuality = System.Drawing.Drawing2D.CompositingQuality.HighQuality;
                            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.HighQuality;
                            g.DrawImage(img, 0, 0, nw, nh);
                        }
                        System.Drawing.Imaging.ImageCodecInfo jpgEnc = null;
                        System.Drawing.Imaging.ImageCodecInfo[] codecs = System.Drawing.Imaging.ImageCodecInfo.GetImageEncoders();
                        for (int i = 0; i < codecs.Length; i++)
                        {
                            if (codecs[i].MimeType == "image/jpeg") { jpgEnc = codecs[i]; break; }
                        }
                        if (jpgEnc == null) return null;
                        using (System.Drawing.Imaging.EncoderParameters ep = new System.Drawing.Imaging.EncoderParameters(1))
                        {
                            ep.Param[0] = new System.Drawing.Imaging.EncoderParameter(System.Drawing.Imaging.Encoder.Quality, quality);
                            using (MemoryStream msOut = new MemoryStream())
                            {
                                bmp.Save(msOut, jpgEnc, ep);
                                return msOut.ToArray();
                            }
                        }
                    }
                }
            }
            catch { return null; }
        }
    }

    internal sealed class UserTheme
    {
        public string Id = "";
        public string Name = "";
        public string Bg = "#202124";
        public string A1 = "#0F766E";
        public string A2 = "#14B8A6";
        public string DataJson = "";
    }

    internal static class UserThemesStore
    {
        private static readonly string DataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "TerraLume");
        private static readonly string FilePath = Path.Combine(DataDir, "user_themes.json");
        private static readonly object Sync = new object();

        public static List<UserTheme> Load()
        {
            List<UserTheme> list = new List<UserTheme>();
            lock (Sync)
            {
                try
                {
                    if (!File.Exists(FilePath)) return list;
                    string json = File.ReadAllText(FilePath, Encoding.UTF8).TrimStart('\uFEFF');
                    object[] arr = new JavaScriptSerializer().DeserializeObject(json) as object[];
                    if (arr == null) return list;
                    for (int i = 0; i < arr.Length; i++)
                    {
                        Dictionary<string, object> d = arr[i] as Dictionary<string, object>;
                        if (d == null) continue;
                        UserTheme t = new UserTheme();
                        object o;
                        if (d.TryGetValue("id", out o) && o != null) t.Id = Convert.ToString(o) ?? "";
                        if (d.TryGetValue("name", out o) && o != null) t.Name = Convert.ToString(o) ?? "";
                        if (d.TryGetValue("bg", out o) && o != null) t.Bg = Convert.ToString(o) ?? "#202124";
                        if (d.TryGetValue("a1", out o) && o != null) t.A1 = Convert.ToString(o) ?? "#0F766E";
                        if (d.TryGetValue("a2", out o) && o != null) t.A2 = Convert.ToString(o) ?? t.A1;
                        if (d.TryGetValue("data", out o) && o != null) t.DataJson = Convert.ToString(o) ?? "";
                        if (!string.IsNullOrEmpty(t.Id) && !string.IsNullOrEmpty(t.Name) && !string.IsNullOrEmpty(t.DataJson))
                            list.Add(t);
                    }
                }
                catch { }
            }
            return list;
        }

        private static void SaveInternal(List<UserTheme> list)
        {
            Directory.CreateDirectory(DataDir);
            List<Dictionary<string, string>> arr = new List<Dictionary<string, string>>();
            if (list != null)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    Dictionary<string, string> d = new Dictionary<string, string>();
                    d["id"] = list[i].Id;
                    d["name"] = list[i].Name;
                    d["bg"] = list[i].Bg;
                    d["a1"] = list[i].A1;
                    d["a2"] = list[i].A2;
                    d["data"] = list[i].DataJson;
                    arr.Add(d);
                }
            }
            string tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, new JavaScriptSerializer().Serialize(arr), new UTF8Encoding(false));
            if (File.Exists(FilePath)) File.Delete(FilePath);
            File.Move(tmp, FilePath);
        }

        public static UserTheme Add(string name, AppSettings cfg)
        {
            if (cfg == null) return null;
            string cleanName = (name ?? "").Trim();
            if (cleanName.Length == 0) cleanName = "Моя тема";
            if (cleanName.Length > 28) cleanName = cleanName.Substring(0, 28);
            string cbg = AppSettings.CleanHex(cfg.CustomBgHex);
            UserTheme ut = new UserTheme();
            ut.Id = Guid.NewGuid().ToString("N").Substring(0, 10);
            ut.Name = cleanName;
            ut.Bg = !string.IsNullOrEmpty(cbg) ? cbg : (cfg.IsDark ? "#1C1D20" : "#F8FAFC");
            ut.A1 = cfg.Accent;
            ut.A2 = cfg.EffectiveAccent2;
            ut.DataJson = cfg.ExportThemeJson();
            lock (Sync)
            {
                try
                {
                    List<UserTheme> list = Load();
                    // Ограничение: до 24 пользовательских тем
                    if (list.Count >= 24) list.RemoveAt(0);
                    list.Add(ut);
                    SaveInternal(list);
                }
                catch { }
            }
            return ut;
        }

        public static bool Delete(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            lock (Sync)
            {
                try
                {
                    List<UserTheme> list = Load();
                    int removed = list.RemoveAll(delegate (UserTheme t) { return string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase); });
                    if (removed > 0)
                    {
                        SaveInternal(list);
                        return true;
                    }
                }
                catch { }
            }
            return false;
        }

        public static UserTheme Find(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            List<UserTheme> list = Load();
            for (int i = 0; i < list.Count; i++)
                if (string.Equals(list[i].Id, id, StringComparison.OrdinalIgnoreCase))
                    return list[i];
            return null;
        }
    }
}
