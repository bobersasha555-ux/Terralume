using System;
using System.Collections.Generic;
using System.Text;
using System.Web.Script.Serialization;

namespace TerraLume
{
    internal sealed class SeasonWpItem
    {
        public string Id;
        public string Season;   // winter | spring | summer | autumn
        public string Kind;     // static | live | cursor
        public string Title;
        public string Swatch;
        public string BgTop;
        public string BgBot;
        public string Col1;
        public string Col2;
        public int Mode;        // 0..9 effect variation within kind
    }

    internal static class SeasonWallpapers
    {
        public static readonly List<SeasonWpItem> All = BuildAll();
        private static readonly Dictionary<string, SeasonWpItem> ById = BuildMap();

        public static bool IsValid(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            return ById.ContainsKey(id);
        }

        public static SeasonWpItem Get(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            SeasonWpItem it;
            return ById.TryGetValue(id, out it) ? it : null;
        }

        public static bool IsStatic(string id)
        {
            SeasonWpItem it = Get(id);
            return it != null && it.Kind == "static";
        }

        public static string GetSeasonOf(string id)
        {
            SeasonWpItem it = Get(id);
            return it != null ? it.Season : "winter";
        }

        private static Dictionary<string, SeasonWpItem> BuildMap()
        {
            Dictionary<string, SeasonWpItem> d = new Dictionary<string, SeasonWpItem>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < All.Count; i++) d[All[i].Id] = All[i];
            return d;
        }

        private static List<SeasonWpItem> BuildAll()
        {
            List<SeasonWpItem> list = new List<SeasonWpItem>(120);

            // ── ЗИМА ──
            string[] wSt = { "Метель", "Полярная ночь", "Морозный рассвет", "Ледяной кристалл", "Снежный лес", "Северное стекло", "Сугробы", "Зимний закат", "Иней", "Арктика" };
            string[] wLv = { "Снегопад", "Буран", "Аврора", "Ледопад", "Мерцающий иней", "Снежный туман", "Зимние звёзды", "Кристаллы", "Лунный снег", "Ледяной поток" };
            string[] wCr = { "Морозный фонарь", "Разлёт снежинок", "Полярный шлейф", "Ледяная рябь", "Кристальная сетка", "Зимний ветер", "Снежный магнит", "Морозные искры", "Северный свет", "Ледяная линза" };
            string[,] wPal = {
                { "#061224", "#153257", "#7DD3FC", "#E0F2FE" },
                { "#020816", "#0B1E3D", "#38BDF8", "#818CF8" },
                { "#0E1428", "#352F68", "#F9A8D4", "#93C5FD" },
                { "#041824", "#0C4156", "#67E8F9", "#ECFEFF" },
                { "#06181F", "#123442", "#5EEAD4", "#E2E8F0" },
                { "#091326", "#1E3352", "#60A5FA", "#A5F3FC" },
                { "#0F1A2E", "#283D5C", "#94A3B8", "#F8FAFC" },
                { "#0F1028", "#3B2860", "#F472B6", "#60A5FA" },
                { "#07162B", "#163554", "#BAE6FD", "#38BDF8" },
                { "#02101C", "#0B4366", "#22D3EE", "#CFFAFE" }
            };
            AddSeason(list, "winter", "win", wSt, wLv, wCr, wPal);

            // ── ВЕСНА ──
            string[] pSt = { "Сакура", "Утренняя роса", "Сирень", "Весенний луг", "Нежный рассвет", "Цветущий сад", "Первоцвет", "Тёплый дождь", "Облачный день", "Мята" };
            string[] pLv = { "Лепестки сакуры", "Весенний дождь", "Пыльца", "Зелёные холмы", "Солнечные зайчики", "Одуванчики", "Весеннее небо", "Капли росы", "Бабочки света", "Мягкое боке" };
            string[] pCr = { "Сакура-фонарь", "Разлёт лепестков", "Цветочный шлейф", "Круги на воде", "Весенняя сетка", "Бабочки к мыши", "Одуванчики", "Пыльца-искры", "Роса-параллакс", "Нежная призма" };
            string[,] pPal = {
                { "#1C0C24", "#521C44", "#F472B6", "#FCE7F3" },
                { "#071F1C", "#13473E", "#6EE7B7", "#CCFBF1" },
                { "#170E2E", "#3E2366", "#C084FC", "#F5D0FE" },
                { "#092115", "#194C2B", "#86EFAC", "#D9F99D" },
                { "#241226", "#632945", "#FDBA74", "#FBCFE8" },
                { "#14211B", "#2F4E3A", "#F472B6", "#BBF7D0" },
                { "#0D1E26", "#1D4740", "#A3E635", "#67E8F9" },
                { "#0D1C2B", "#1F3B52", "#7DD3FC", "#6EE7B7" },
                { "#141D30", "#2C4266", "#E2E8F0", "#93C5FD" },
                { "#041F1C", "#0B4B42", "#2DD4BF", "#CCFBF1" }
            };
            AddSeason(list, "spring", "spr", pSt, pLv, pCr, pPal);

            // ── ЛЕТО ──
            string[] sSt = { "Пляж", "Тропики", "Золотой час", "Лазурный берег", "Летний закат", "Манго", "Мятный бриз", "Ночной костёр", "Арбуз", "Небесная синь" };
            string[] sLv = { "Морские волны", "Светлячки", "Солнечные лучи", "Искры костра", "Летние облака", "Звездопад", "Мыльные пузыри", "Тропический бриз", "Закат у моря", "Радужные блики" };
            string[] sCr = { "Солнечный фонарь", "Пляжные пузыри", "Лучевой шлейф", "Водная рябь", "Жаркая сетка", "Рой светлячков", "Тропический вихрь", "Огненные искры", "Звёздный след", "Морские круги" };
            string[,] sPal = {
                { "#082542", "#14638E", "#FCD34D", "#38BDF8" },
                { "#032624", "#0B554E", "#2DD4BF", "#FBBF24" },
                { "#241106", "#78310C", "#FBBF24", "#FB923C" },
                { "#042342", "#027AB8", "#7DD3FC", "#FEF08A" },
                { "#220A24", "#9E2E14", "#FB7185", "#FCD34D" },
                { "#261104", "#923C0A", "#F59E0B", "#FEF08A" },
                { "#042833", "#0C6E8A", "#5EEAD4", "#BBF7D0" },
                { "#140806", "#5E1E10", "#FB923C", "#FEF08A" },
                { "#0F2416", "#50112A", "#FB7185", "#4ADE80" },
                { "#071E38", "#1E40AF", "#60A5FA", "#FDE68A" }
            };
            AddSeason(list, "summer", "sum", sSt, sLv, sCr, sPal);

            // ── ОСЕНЬ ──
            string[] aSt = { "Кленовый лес", "Тыква", "Янтарь", "Осенний закат", "Бордо", "Туманный парк", "Золотой лист", "Кофе с корицей", "Багровый вечер", "Поздний октябрь" };
            string[] aLv = { "Листопад", "Осенний дождь", "Туманные берёзы", "Летающие угли", "Ветреные листья", "Янтарные лучи", "Золотые фонарики", "Ночной ветер", "Кленовые тени", "Костровая дымка" };
            string[] aCr = { "Осенний фонарь", "Разлёт листьев", "Янтарный след", "Дождевые круги", "Сетка заката", "Вихрь листвы", "Листопад-магнит", "Искры угля", "Тёплая линза", "Золотой компас" };
            string[,] aPal = {
                { "#180A06", "#592010", "#EA580C", "#FCD34D" },
                { "#1E0D04", "#6B2906", "#F97316", "#FED7AA" },
                { "#170F05", "#4F3008", "#F59E0B", "#FEF08A" },
                { "#1B0910", "#6E1A18", "#F43F5E", "#FB923C" },
                { "#19060C", "#541022", "#E11D48", "#F59E0B" },
                { "#14110E", "#3B3026", "#D97706", "#E7E5E4" },
                { "#181105", "#5C3A08", "#EAB308", "#F97316" },
                { "#160D09", "#4A2918", "#D97706", "#FDE68A" },
                { "#14060A", "#63121C", "#DC2626", "#FB923C" },
                { "#100D14", "#36221C", "#B45309", "#A8A29E" }
            };
            AddSeason(list, "autumn", "aut", aSt, aLv, aCr, aPal);

            return list;
        }

        private static void AddSeason(List<SeasonWpItem> list, string season, string abbr, string[] st, string[] lv, string[] cr, string[,] pal)
        {
            for (int i = 0; i < 10; i++)
            {
                string n = (i + 1).ToString("00");
                string t = pal[i, 0], b = pal[i, 1], c1 = pal[i, 2], c2 = pal[i, 3];
                list.Add(new SeasonWpItem
                {
                    Id = "s_" + abbr + "_st_" + n, Season = season, Kind = "static", Title = st[i],
                    BgTop = t, BgBot = b, Col1 = c1, Col2 = c2, Mode = i,
                    Swatch = "linear-gradient(135deg," + b + "," + c1 + ")"
                });
            }
            for (int i = 0; i < 10; i++)
            {
                string n = (i + 1).ToString("00");
                string t = pal[i, 0], b = pal[i, 1], c1 = pal[i, 2], c2 = pal[i, 3];
                list.Add(new SeasonWpItem
                {
                    Id = "s_" + abbr + "_lv_" + n, Season = season, Kind = "live", Title = lv[i],
                    BgTop = t, BgBot = b, Col1 = c1, Col2 = c2, Mode = i,
                    Swatch = "radial-gradient(circle," + c1 + "," + b + ")"
                });
            }
            for (int i = 0; i < 10; i++)
            {
                string n = (i + 1).ToString("00");
                string t = pal[i, 0], b = pal[i, 1], c1 = pal[i, 2], c2 = pal[i, 3];
                list.Add(new SeasonWpItem
                {
                    Id = "s_" + abbr + "_cr_" + n, Season = season, Kind = "cursor", Title = cr[i],
                    BgTop = t, BgBot = b, Col1 = c1, Col2 = c2, Mode = i,
                    Swatch = "conic-gradient(" + c1 + "," + c2 + "," + b + "," + c1 + ")"
                });
            }
        }

        private static string SvgData(string defs, string inner, int w, int h)
        {
            string svg = "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 " + w + " " + h + "\" preserveAspectRatio=\"xMidYMid slice\">"
                + (string.IsNullOrEmpty(defs) ? "" : ("<defs>" + defs + "</defs>"))
                + inner + "</svg>";
            string enc = Uri.EscapeDataString(svg).Replace("(", "%28").Replace(")", "%29").Replace("'", "%27");
            return "url(data:image/svg+xml;charset=utf-8," + enc + ")";
        }

        public static string GetStaticCss(string id, bool dark)
        {
            SeasonWpItem it = Get(id);
            if (it == null) return "background-image:none";
            string c1 = it.Col1, c2 = it.Col2, bt = it.BgTop, bb = it.BgBot;
            int m = it.Mode;
            string s = it.Season;

            string skyTop = dark ? bt : "#f8fafc";
            string skyMid = dark ? bb : "#e2e8f0";
            string defs = "<linearGradient id=\"sky\" x1=\"0\" y1=\"0\" x2=\"0\" y2=\"1\">"
                + "<stop offset=\"0%\" stop-color=\"" + skyTop + "\"/>"
                + "<stop offset=\"62%\" stop-color=\"" + (dark ? bb : c2) + "\" stop-opacity=\"" + (dark ? "1" : "0.28") + "\"/>"
                + "<stop offset=\"100%\" stop-color=\"" + (dark ? bt : c1) + "\" stop-opacity=\"" + (dark ? "1" : "0.34") + "\"/>"
                + "</linearGradient>"
                + "<radialGradient id=\"glow1\" cx=\"50%\" cy=\"50%\" r=\"50%\"><stop offset=\"0%\" stop-color=\"" + c2 + "\" stop-opacity=\"" + (dark ? "0.75" : "0.45") + "\"/><stop offset=\"45%\" stop-color=\"" + c1 + "\" stop-opacity=\"" + (dark ? "0.28" : "0.18") + "\"/><stop offset=\"100%\" stop-color=\"" + c1 + "\" stop-opacity=\"0\"/></radialGradient>"
                + "<radialGradient id=\"glow2\" cx=\"50%\" cy=\"50%\" r=\"50%\"><stop offset=\"0%\" stop-color=\"" + c1 + "\" stop-opacity=\"" + (dark ? "0.52" : "0.28") + "\"/><stop offset=\"100%\" stop-color=\"" + c1 + "\" stop-opacity=\"0\"/></radialGradient>"
                + "<filter id=\"blurS\" x=\"-20%\" y=\"-20%\" width=\"140%\" height=\"140%\"><feGaussianBlur stdDeviation=\"18\"/></filter>"
                + "<filter id=\"blurM\" x=\"-20%\" y=\"-20%\" width=\"140%\" height=\"140%\"><feGaussianBlur stdDeviation=\"34\"/></filter>"
                + "<filter id=\"blurL\" x=\"-30%\" y=\"-30%\" width=\"160%\" height=\"160%\"><feGaussianBlur stdDeviation=\"6\"/></filter>";

            string bg = "<rect width=\"1600\" height=\"900\" fill=\"url(#sky)\"/>";
            string mtFar = dark ? "#0b1220" : "#94a3b8";
            string mtMid = dark ? "#070c17" : "#64748b";
            string mtNear = dark ? "#03060c" : "#334155";
            string inner = bg;

            if (s == "winter")
            {
                if (m == 0) // Метель
                    inner += "<circle cx=\"380\" cy=\"220\" r=\"340\" fill=\"url(#glow2)\"/><circle cx=\"1240\" cy=\"680\" r=\"420\" fill=\"url(#glow1)\"/>"
                        + "<g filter=\"url(#blurL)\" fill=\"" + c2 + "\" opacity=\"0.38\"><circle cx=\"260\" cy=\"200\" r=\"16\"/><circle cx=\"740\" cy=\"140\" r=\"24\"/><circle cx=\"1180\" cy=\"260\" r=\"18\"/><circle cx=\"520\" cy=\"520\" r=\"28\"/><circle cx=\"1360\" cy=\"500\" r=\"20\"/></g>"
                        + "<g stroke=\"" + c2 + "\" stroke-linecap=\"round\" opacity=\"0.42\"><path d=\"M160 40L90 150M420 120L340 245M690 60L620 180M960 150L880 280M1240 80L1170 190M1480 210L1400 340M280 390L210 510M780 410L700 540M1120 440L1040 570M500 560L420 690\" stroke-width=\"2.5\"/></g>"
                        + "<path d=\"M0 710Q360 610 760 695T1600 640V900H0Z\" fill=\"" + c1 + "\" opacity=\"0.24\"/><path d=\"M0 785Q440 705 900 780T1600 740V900H0Z\" fill=\"" + c2 + "\" opacity=\"0.22\"/>";
                else if (m == 1) // Полярная ночь
                    inner += "<circle cx=\"1180\" cy=\"190\" r=\"310\" fill=\"url(#glow1)\"/><circle cx=\"1180\" cy=\"190\" r=\"68\" fill=\"" + c2 + "\" opacity=\"0.92\"/><circle cx=\"1208\" cy=\"174\" r=\"60\" fill=\"" + bt + "\"/>"
                        + "<g fill=\"#ffffff\"><circle cx=\"190\" cy=\"120\" r=\"2\" opacity=\"0.8\"/><circle cx=\"310\" cy=\"210\" r=\"2.6\" opacity=\"0.9\"/><circle cx=\"460\" cy=\"90\" r=\"1.8\" opacity=\"0.7\"/><circle cx=\"620\" cy=\"185\" r=\"2.8\" opacity=\"0.95\"/><circle cx=\"780\" cy=\"115\" r=\"2\" opacity=\"0.7\"/><circle cx=\"920\" cy=\"260\" r=\"2.2\" opacity=\"0.8\"/><circle cx=\"1420\" cy=\"140\" r=\"2.4\" opacity=\"0.85\"/><circle cx=\"1380\" cy=\"320\" r=\"1.8\" opacity=\"0.65\"/></g>"
                        + "<g stroke=\"" + c2 + "\" stroke-opacity=\"0.3\" stroke-width=\"1.2\" fill=\"none\"><path d=\"M190 120L310 210L460 90L620 185L780 115\"/></g>"
                        + "<path d=\"M0 690L240 530L460 660L760 470L1040 640L1320 510L1600 660V900H0Z\" fill=\"" + mtFar + "\" opacity=\"0.75\"/>"
                        + "<path d=\"M0 760L320 620L610 730L940 590L1280 720L1600 640V900H0Z\" fill=\"" + mtNear + "\" opacity=\"0.9\"/>";
                else if (m == 2) // Морозный рассвет (шикарное сияние с размытием!)
                    inner += "<g filter=\"url(#blurM)\"><path d=\"M-80 280Q340 80 760 250T1680 140V420Q1140 280 720 410T-80 390Z\" fill=\"" + c1 + "\" opacity=\"0.58\"/><path d=\"M-80 360Q440 200 940 340T1680 260V480Q1120 390 620 480T-80 460Z\" fill=\"" + c2 + "\" opacity=\"0.42\"/></g>"
                        + "<path d=\"M0 680L260 510L510 640L810 460L1100 630L1370 490L1600 640V900H0Z\" fill=\"" + mtFar + "\" opacity=\"0.8\"/>"
                        + "<path d=\"M260 510L340 560L290 545L260 510ZM810 460L905 520L845 505L810 460ZM1370 490L1450 545L1400 530L1370 490Z\" fill=\"" + c2 + "\" opacity=\"0.48\"/>"
                        + "<path d=\"M0 755L380 620L710 740L1060 610L1380 725L1600 650V900H0Z\" fill=\"" + mtNear + "\" opacity=\"0.92\"/>";
                else if (m == 3) // Ледяной кристалл
                    inner += "<circle cx=\"800\" cy=\"450\" r=\"520\" fill=\"url(#glow1)\" opacity=\"0.55\"/>"
                        + "<g transform=\"translate(800,450)\" stroke=\"" + c2 + "\" stroke-linecap=\"round\" fill=\"none\" opacity=\"0.45\">"
                        + "<path d=\"M0-250V250M-216-125L216 125M216-125L-216 125\" stroke-width=\"6\"/>"
                        + "<path d=\"M-48-190L0-140L48-190M-48 190L0 140L48 190M140-130L121-70L184-55M-140 130L-121 70L-184 55M-140-130L-121-70L-184-55M140 130L121 70L184 55\" stroke-width=\"4\"/>"
                        + "<polygon points=\"0,-95 82,-48 82,48 0,95 -82,48 -82,-48\" stroke=\"" + c1 + "\" stroke-width=\"4\"/></g>"
                        + "<g filter=\"url(#blurL)\" fill=\"" + c2 + "\" opacity=\"0.4\"><circle cx=\"310\" cy=\"240\" r=\"18\"/><circle cx=\"1290\" cy=\"680\" r=\"24\"/><circle cx=\"1220\" cy=\"220\" r=\"12\"/></g>";
                else if (m == 4) // Снежный лес
                    inner += "<circle cx=\"800\" cy=\"320\" r=\"460\" fill=\"url(#glow1)\" opacity=\"0.6\"/><circle cx=\"800\" cy=\"320\" r=\"95\" fill=\"" + c2 + "\" opacity=\"0.82\"/>"
                        + "<path d=\"M0 740Q400 660 800 725T1600 695V900H0Z\" fill=\"" + mtFar + "\" opacity=\"0.65\"/>"
                        + "<g fill=\"" + mtNear + "\" opacity=\"0.96\"><path d=\"M0 900V720Q400 680 800 730T1600 705V900Z\"/>"
                        + "<path d=\"M110 725h-95l58-100h-44l52-92h-32l50-86 50 86h-32l52 92h-44l58 100z\"/><path d=\"M280 715h-115l70-125h-52l62-112h-38l60-106 60 106h-38l62 112h-52l70 125z\"/><path d=\"M1260 715h-110l66-120h-48l58-106h-36l58-102 58 102h-36l58 106h-48l66 120z\"/><path d=\"M1440 725h-92l56-98h-40l48-88h-30l48-84 48 84h-30l48 88h-40l56 98z\"/></g>"
                        + "<g fill=\"" + c2 + "\" opacity=\"0.6\"><circle cx=\"480\" cy=\"180\" r=\"4\"/><circle cx=\"630\" cy=\"390\" r=\"5\"/><circle cx=\"1040\" cy=\"240\" r=\"4.5\"/><circle cx=\"960\" cy=\"510\" r=\"3.5\"/><circle cx=\"380\" cy=\"490\" r=\"3\"/></g>";
                else if (m == 5) // Северное стекло (боке и преломления)
                    inner += "<g filter=\"url(#blurM)\"><circle cx=\"260\" cy=\"240\" r=\"260\" fill=\"" + c1 + "\" opacity=\"0.42\"/><circle cx=\"1340\" cy=\"680\" r=\"320\" fill=\"" + c2 + "\" opacity=\"0.35\"/><circle cx=\"860\" cy=\"360\" r=\"220\" fill=\"" + c1 + "\" opacity=\"0.28\"/></g>"
                        + "<g stroke=\"" + c2 + "\" stroke-opacity=\"0.22\" stroke-width=\"1.5\" fill=\"none\"><polygon points=\"800,120 1120,305 1120,675 800,860 480,675 480,305\"/><polygon points=\"800,220 1030,355 1030,625 800,760 570,625 570,355\"/></g>";
                else if (m == 6) // Сугробы
                    inner += "<circle cx=\"1160\" cy=\"220\" r=\"360\" fill=\"url(#glow1)\" opacity=\"0.65\"/>"
                        + "<path d=\"M0 540Q360 440 760 535T1600 495V900H0Z\" fill=\"" + c1 + "\" opacity=\"0.20\"/>"
                        + "<path d=\"M0 640Q420 535 880 635T1600 585V900H0Z\" fill=\"" + c2 + "\" opacity=\"0.26\"/>"
                        + "<path d=\"M0 740Q340 655 780 735T1600 690V900H0Z\" fill=\"" + c2 + "\" opacity=\"0.38\"/>"
                        + "<path d=\"M0 830Q440 770 960 825T1600 795V900H0Z\" fill=\"" + c2 + "\" opacity=\"0.55\"/>";
                else if (m == 7) // Зимний закат (то, что на скрине — будет БОМБА!)
                    inner += "<g filter=\"url(#blurM)\"><ellipse cx=\"800\" cy=\"540\" rx=\"560\" ry=\"280\" fill=\"" + c1 + "\" opacity=\"0.58\"/><ellipse cx=\"800\" cy=\"580\" rx=\"320\" ry=\"170\" fill=\"" + c2 + "\" opacity=\"0.52\"/></g>"
                        + "<circle cx=\"800\" cy=\"565\" r=\"118\" fill=\"" + c2 + "\" opacity=\"0.88\"/>"
                        + "<path d=\"M0 675L240 500L470 645L740 445L1010 640L1280 480L1600 650V900H0Z\" fill=\"" + mtFar + "\" opacity=\"0.84\"/>"
                        + "<path d=\"M740 445L830 510L775 495ZM240 500L315 555L265 540ZM1280 480L1360 540L1305 525Z\" fill=\"" + c1 + "\" opacity=\"0.55\"/>"
                        + "<path d=\"M0 745L360 605L680 730L1060 595L1410 720L1600 640V900H0Z\" fill=\"" + mtNear + "\" opacity=\"0.96\"/>";
                else if (m == 8) // Иней
                    inner += "<g filter=\"url(#blurM)\"><circle cx=\"140\" cy=\"120\" r=\"360\" fill=\"" + c2 + "\" opacity=\"0.3\"/><circle cx=\"1480\" cy=\"780\" r=\"380\" fill=\"" + c1 + "\" opacity=\"0.34\"/></g>"
                        + "<g stroke=\"" + c2 + "\" stroke-opacity=\"0.46\" stroke-width=\"3\" stroke-linecap=\"round\" fill=\"none\">"
                        + "<path d=\"M0 0L290 210M110 80L215 62M145 105L125 225M220 160L340 135M220 160L205 280\"/>"
                        + "<path d=\"M1600 0L1310 210M1490 80L1385 62M1455 105L1475 225M1380 160L1260 135\"/>"
                        + "<path d=\"M0 900L300 700M120 820L240 845M175 785L160 670\"/></g>";
                else // Арктика
                    inner += "<circle cx=\"1160\" cy=\"220\" r=\"360\" fill=\"url(#glow1)\" opacity=\"0.65\"/><circle cx=\"1160\" cy=\"220\" r=\"82\" fill=\"" + c2 + "\" opacity=\"0.88\"/>"
                        + "<path d=\"M360 650L520 390L620 465L740 315L890 500L990 435L1140 650Z\" fill=\"" + c2 + "\" opacity=\"0.55\"/>"
                        + "<path d=\"M740 315L890 500L790 520L710 470Z\" fill=\"" + c1 + "\" opacity=\"0.45\"/>"
                        + "<rect x=\"0\" y=\"650\" width=\"1600\" height=\"250\" fill=\"" + mtFar + "\" opacity=\"0.7\"/>"
                        + "<path d=\"M360 650L520 795L740 845L990 780L1140 650Z\" fill=\"" + c1 + "\" opacity=\"0.24\"/>";
            }
            else if (s == "spring")
            {
                if (m == 0) // Сакура
                    inner += "<g filter=\"url(#blurM)\"><circle cx=\"380\" cy=\"220\" r=\"380\" fill=\"" + c1 + "\" opacity=\"0.45\"/><circle cx=\"1240\" cy=\"680\" r=\"400\" fill=\"" + c2 + "\" opacity=\"0.3\"/></g>"
                        + "<path d=\"M-20 110Q340 240 680 185T1220 270\" stroke=\"" + (dark ? "#2b1224" : "#6b3d54") + "\" stroke-width=\"16\" fill=\"none\" stroke-linecap=\"round\"/>"
                        + "<g fill=\"" + c2 + "\" opacity=\"0.86\"><circle cx=\"240\" cy=\"175\" r=\"36\"/><circle cx=\"285\" cy=\"150\" r=\"26\"/><circle cx=\"450\" cy=\"210\" r=\"42\"/><circle cx=\"500\" cy=\"180\" r=\"28\"/><circle cx=\"740\" cy=\"192\" r=\"38\"/><circle cx=\"950\" cy=\"245\" r=\"34\"/><circle cx=\"1160\" cy=\"262\" r=\"26\"/></g>"
                        + "<g fill=\"" + c1 + "\" opacity=\"0.72\"><circle cx=\"260\" cy=\"170\" r=\"16\"/><circle cx=\"472\" cy=\"202\" r=\"18\"/><circle cx=\"756\" cy=\"190\" r=\"16\"/><ellipse cx=\"610\" cy=\"460\" rx=\"16\" ry=\"8\" transform=\"rotate(26 610 460)\"/><ellipse cx=\"1040\" cy=\"540\" rx=\"18\" ry=\"9\" transform=\"rotate(-20 1040 540)\"/><ellipse cx=\"380\" cy=\"620\" rx=\"14\" ry=\"7\" transform=\"rotate(-38 380 620)\"/></g>";
                else if (m == 1) // Утренняя роса
                    inner += "<g filter=\"url(#blurM)\"><circle cx=\"280\" cy=\"240\" r=\"320\" fill=\"" + c1 + "\" opacity=\"0.42\"/><circle cx=\"1280\" cy=\"640\" r=\"360\" fill=\"" + c2 + "\" opacity=\"0.32\"/></g>"
                        + "<g opacity=\"0.55\"><circle cx=\"380\" cy=\"320\" r=\"46\" fill=\"url(#glow1)\"/><circle cx=\"1120\" cy=\"260\" r=\"62\" fill=\"url(#glow1)\"/><circle cx=\"740\" cy=\"560\" r=\"84\" fill=\"url(#glow1)\"/><circle cx=\"520\" cy=\"680\" r=\"38\" fill=\"url(#glow1)\"/><circle cx=\"1280\" cy=\"520\" r=\"48\" fill=\"url(#glow1)\"/></g>";
                else if (m == 2) // Сирень
                    inner += "<g filter=\"url(#blurM)\"><circle cx=\"220\" cy=\"740\" r=\"360\" fill=\"" + c1 + "\" opacity=\"0.5\"/><circle cx=\"1380\" cy=\"240\" r=\"360\" fill=\"" + c2 + "\" opacity=\"0.42\"/></g>"
                        + "<g fill=\"" + c2 + "\" opacity=\"0.42\"><circle cx=\"210\" cy=\"680\" r=\"90\"/><circle cx=\"300\" cy=\"600\" r=\"68\"/><circle cx=\"120\" cy=\"580\" r=\"60\"/><circle cx=\"1380\" cy=\"720\" r=\"95\"/><circle cx=\"1270\" cy=\"640\" r=\"70\"/></g>";
                else if (m == 3) // Весенний луг
                    inner += "<circle cx=\"1180\" cy=\"240\" r=\"380\" fill=\"url(#glow1)\" opacity=\"0.68\"/>"
                        + "<path d=\"M0 600Q380 480 820 580T1600 530V900H0Z\" fill=\"" + c1 + "\" opacity=\"0.32\"/>"
                        + "<path d=\"M0 695Q460 595 960 685T1600 640V900H0Z\" fill=\"" + bb + "\" opacity=\"0.78\"/>"
                        + "<path d=\"M0 780Q380 715 860 775T1600 740V900H0Z\" fill=\"" + mtNear + "\" opacity=\"0.88\"/>"
                        + "<g fill=\"" + c2 + "\" opacity=\"0.8\"><circle cx=\"260\" cy=\"745\" r=\"6\"/><circle cx=\"420\" cy=\"725\" r=\"5\"/><circle cx=\"740\" cy=\"755\" r=\"7\"/><circle cx=\"1120\" cy=\"735\" r=\"6\"/><circle cx=\"1340\" cy=\"750\" r=\"5\"/></g>";
                else if (m == 4) // Нежный рассвет
                    inner += "<g filter=\"url(#blurM)\"><ellipse cx=\"800\" cy=\"560\" rx=\"560\" ry=\"280\" fill=\"" + c1 + "\" opacity=\"0.58\"/><ellipse cx=\"800\" cy=\"590\" rx=\"320\" ry=\"160\" fill=\"" + c2 + "\" opacity=\"0.5\"/></g>"
                        + "<circle cx=\"800\" cy=\"560\" r=\"125\" fill=\"" + c2 + "\" opacity=\"0.82\"/>"
                        + "<path d=\"M520 340q18-18 36 0q18-18 36 0M690 280q14-14 28 0q14-14 28 0M1020 350q16-16 32 0q16-16 32 0\" stroke=\"" + c2 + "\" stroke-opacity=\"0.65\" stroke-width=\"3.5\" fill=\"none\" stroke-linecap=\"round\"/>"
                        + "<path d=\"M0 700Q480 610 980 695T1600 650V900H0Z\" fill=\"" + mtMid + "\" opacity=\"0.88\"/>";
                else if (m == 5) // Цветущий сад
                    inner += "<g filter=\"url(#blurM)\"><circle cx=\"340\" cy=\"320\" r=\"360\" fill=\"" + c1 + "\" opacity=\"0.38\"/><circle cx=\"1240\" cy=\"580\" r=\"380\" fill=\"" + c2 + "\" opacity=\"0.36\"/></g>"
                        + "<g transform=\"translate(340,680)\" fill=\"" + c1 + "\" opacity=\"0.7\"><ellipse cy=\"-48\" rx=\"26\" ry=\"42\"/><ellipse cy=\"-48\" rx=\"26\" ry=\"42\" transform=\"rotate(72)\"/><ellipse cy=\"-48\" rx=\"26\" ry=\"42\" transform=\"rotate(144)\"/><ellipse cy=\"-48\" rx=\"26\" ry=\"42\" transform=\"rotate(216)\"/><ellipse cy=\"-48\" rx=\"26\" ry=\"42\" transform=\"rotate(288)\"/><circle r=\"16\" fill=\"#FEF08A\"/></g>"
                        + "<g transform=\"translate(1280,240)\" fill=\"" + c2 + "\" opacity=\"0.62\"><ellipse cy=\"-38\" rx=\"20\" ry=\"34\"/><ellipse cy=\"-38\" rx=\"20\" ry=\"34\" transform=\"rotate(72)\"/><ellipse cy=\"-38\" rx=\"20\" ry=\"34\" transform=\"rotate(144)\"/><ellipse cy=\"-38\" rx=\"20\" ry=\"34\" transform=\"rotate(216)\"/><ellipse cy=\"-38\" rx=\"20\" ry=\"34\" transform=\"rotate(288)\"/><circle r=\"13\" fill=\"#FEF08A\"/></g>";
                else if (m == 6) // Первоцвет
                    inner += "<circle cx=\"800\" cy=\"380\" r=\"480\" fill=\"url(#glow2)\" opacity=\"0.6\"/>"
                        + "<g stroke=\"" + c1 + "\" stroke-opacity=\"0.55\" stroke-width=\"6\" fill=\"none\" stroke-linecap=\"round\"><path d=\"M240 900Q210 680 280 510\"/><path d=\"M380 900Q420 710 370 570\"/><path d=\"M1220 900Q1180 680 1260 520\"/><path d=\"M1380 900Q1420 720 1360 590\"/></g>"
                        + "<g fill=\"" + c2 + "\" opacity=\"0.82\"><circle cx=\"280\" cy=\"505\" r=\"26\"/><circle cx=\"370\" cy=\"565\" r=\"20\"/><circle cx=\"1260\" cy=\"515\" r=\"28\"/><circle cx=\"1360\" cy=\"585\" r=\"22\"/></g>";
                else if (m == 7) // Тёплый дождь
                    inner += "<g filter=\"url(#blurM)\"><circle cx=\"800\" cy=\"220\" r=\"440\" fill=\"" + c1 + "\" opacity=\"0.38\"/></g>"
                        + "<g stroke=\"" + c2 + "\" stroke-opacity=\"0.34\" stroke-width=\"2.2\" stroke-linecap=\"round\"><path d=\"M220 40L180 170M520 120L480 260M820 60L780 190M1140 160L1100 300M1420 80L1380 220\"/></g>"
                        + "<g fill=\"none\" stroke=\"" + c2 + "\" stroke-opacity=\"0.38\" stroke-width=\"2.5\"><ellipse cx=\"420\" cy=\"720\" rx=\"130\" ry=\"28\"/><ellipse cx=\"420\" cy=\"720\" rx=\"210\" ry=\"45\" stroke-opacity=\"0.18\"/><ellipse cx=\"1160\" cy=\"750\" rx=\"150\" ry=\"32\"/><ellipse cx=\"1160\" cy=\"750\" rx=\"240\" ry=\"52\" stroke-opacity=\"0.18\"/></g>";
                else if (m == 8) // Облачный день
                    inner += "<circle cx=\"1220\" cy=\"210\" r=\"360\" fill=\"url(#glow1)\" opacity=\"0.55\"/>"
                        + "<g filter=\"url(#blurS)\" fill=\"" + c2 + "\" opacity=\"0.36\"><ellipse cx=\"340\" cy=\"320\" rx=\"240\" ry=\"80\"/><ellipse cx=\"1120\" cy=\"420\" rx=\"280\" ry=\"90\"/><ellipse cx=\"720\" cy=\"610\" rx=\"260\" ry=\"72\"/></g>"
                        + "<g fill=\"" + c2 + "\" opacity=\"0.22\"><circle cx=\"260\" cy=\"290\" r=\"78\"/><circle cx=\"350\" cy=\"260\" r=\"96\"/><circle cx=\"450\" cy=\"295\" r=\"72\"/><circle cx=\"1040\" cy=\"390\" r=\"90\"/><circle cx=\"1140\" cy=\"355\" r=\"115\"/><circle cx=\"1250\" cy=\"395\" r=\"78\"/></g>";
                else // Мята
                    inner += "<g filter=\"url(#blurM)\"><circle cx=\"280\" cy=\"260\" r=\"360\" fill=\"" + c1 + "\" opacity=\"0.44\"/><circle cx=\"1320\" cy=\"680\" r=\"380\" fill=\"" + c2 + "\" opacity=\"0.34\"/></g>"
                        + "<path d=\"M160 880Q140 520 420 260Q440 620 160 880Z\" fill=\"" + c1 + "\" opacity=\"0.28\"/><path d=\"M1440 880Q1460 540 1160 300Q1140 640 1440 880Z\" fill=\"" + c2 + "\" opacity=\"0.24\"/>";
            }
            else if (s == "summer")
            {
                if (m == 0) // Пляж
                    inner += "<g filter=\"url(#blurM)\"><circle cx=\"1140\" cy=\"250\" r=\"340\" fill=\"" + c1 + "\" opacity=\"0.65\"/></g>"
                        + "<circle cx=\"1140\" cy=\"250\" r=\"98\" fill=\"" + c1 + "\" opacity=\"0.94\"/>"
                        + "<path d=\"M0 575Q240 535 480 575T960 575T1600 560V900H0Z\" fill=\"" + c2 + "\" opacity=\"0.42\"/>"
                        + "<path d=\"M0 660Q280 615 560 660T1120 660T1600 640V900H0Z\" fill=\"" + bb + "\" opacity=\"0.85\"/>"
                        + "<path d=\"M0 755Q260 715 560 755T1160 755T1600 735V900H0Z\" fill=\"" + c1 + "\" opacity=\"0.30\"/>"
                        + "<g fill=\"" + c1 + "\" opacity=\"0.42\"><rect x=\"1020\" y=\"600\" width=\"240\" height=\"6\" rx=\"3\"/><rect x=\"1050\" y=\"626\" width=\"180\" height=\"6\" rx=\"3\"/><rect x=\"1080\" y=\"654\" width=\"120\" height=\"5\" rx=\"2\"/></g>";
                else if (m == 1) // Тропики
                    inner += "<g filter=\"url(#blurM)\"><circle cx=\"800\" cy=\"480\" r=\"420\" fill=\"" + c2 + "\" opacity=\"0.42\"/></g>"
                        + "<circle cx=\"800\" cy=\"480\" r=\"115\" fill=\"" + c2 + "\" opacity=\"0.78\"/>"
                        + "<g fill=\"" + mtNear + "\" opacity=\"0.95\"><path d=\"M120 900Q160 620 250 400\" stroke=\"" + mtNear + "\" stroke-width=\"34\" fill=\"none\"/><path d=\"M250 400Q100 320 0 440Q140 385 250 400M250 400Q150 220 20 265Q165 300 250 400M250 400Q350 220 510 285Q360 315 250 400M250 400Q420 355 520 480Q370 405 250 400\"/>"
                        + "<path d=\"M1480 900Q1430 640 1340 430\" stroke=\"" + mtNear + "\" stroke-width=\"32\" fill=\"none\"/><path d=\"M1340 430Q1170 350 1070 470Q1210 415 1340 430M1340 430Q1220 250 1090 295Q1245 330 1340 430M1340 430Q1460 250 1600 315Q1465 345 1340 430\"/></g>";
                else if (m == 2) // Золотой час
                    inner += "<g filter=\"url(#blurM)\"><circle cx=\"1460\" cy=\"100\" r=\"420\" fill=\"" + c2 + "\" opacity=\"0.55\"/></g>"
                        + "<g fill=\"" + c1 + "\" opacity=\"0.16\"><polygon points=\"1520,40 -100,260 -100,450\"/><polygon points=\"1520,40 80,900 360,900\"/><polygon points=\"1520,40 680,900 920,900\"/><polygon points=\"1520,40 1160,900 1360,900\"/></g>"
                        + "<path d=\"M0 720Q480 650 980 715T1600 675V900H0Z\" fill=\"" + mtMid + "\" opacity=\"0.86\"/>";
                else if (m == 3) // Лазурный берег
                    inner += "<g filter=\"url(#blurM)\"><circle cx=\"380\" cy=\"220\" r=\"380\" fill=\"" + c1 + "\" opacity=\"0.42\"/><circle cx=\"1240\" cy=\"680\" r=\"380\" fill=\"" + c2 + "\" opacity=\"0.34\"/></g>"
                        + "<path d=\"M0 640Q320 580 640 640T1280 640T1600 620V900H0Z\" fill=\"" + c1 + "\" opacity=\"0.28\"/>"
                        + "<path d=\"M0 740Q320 680 640 740T1280 740T1600 720V900H0Z\" fill=\"" + c1 + "\" opacity=\"0.42\"/>";
                else if (m == 4) // Летний закат (ретро-солнце)
                    inner += "<defs><linearGradient id=\"rs\" x1=\"0\" y1=\"0\" x2=\"0\" y2=\"1\"><stop offset=\"0%\" stop-color=\"" + c2 + "\"/><stop offset=\"100%\" stop-color=\"" + c1 + "\"/></linearGradient></defs>"
                        + "<g filter=\"url(#blurM)\"><circle cx=\"800\" cy=\"480\" r=\"340\" fill=\"" + c1 + "\" opacity=\"0.45\"/></g>"
                        + "<circle cx=\"800\" cy=\"480\" r=\"195\" fill=\"url(#rs)\" opacity=\"0.92\"/>"
                        + "<g fill=\"" + bt + "\"><rect x=\"580\" y=\"505\" width=\"440\" height=\"12\"/><rect x=\"580\" y=\"540\" width=\"440\" height=\"17\"/><rect x=\"580\" y=\"580\" width=\"440\" height=\"24\"/><rect x=\"0\" y=\"620\" width=\"1600\" height=\"280\"/></g>"
                        + "<g stroke=\"" + c1 + "\" stroke-opacity=\"0.38\" stroke-width=\"2\"><path d=\"M0 660H1600M0 715H1600M0 790H1600M800 620L120 900M800 620L460 900M800 620L800 900M800 620L1140 900M800 620L1480 900\"/></g>";
                else if (m == 5) // Манго
                    inner += "<g filter=\"url(#blurM)\"><circle cx=\"300\" cy=\"240\" r=\"380\" fill=\"" + c1 + "\" opacity=\"0.52\"/><circle cx=\"1300\" cy=\"700\" r=\"420\" fill=\"" + c2 + "\" opacity=\"0.45\"/></g>"
                        + "<circle cx=\"800\" cy=\"450\" r=\"190\" fill=\"none\" stroke=\"" + c2 + "\" stroke-opacity=\"0.32\" stroke-width=\"3\"/>";
                else if (m == 6) // Мятный бриз
                    inner += "<g filter=\"url(#blurS)\" fill=\"none\" stroke-linecap=\"round\"><path d=\"M-40 520Q420 340 860 520T1640 440\" stroke=\"" + c1 + "\" stroke-width=\"24\" opacity=\"0.32\"/><path d=\"M-40 620Q420 440 860 620T1640 540\" stroke=\"" + c2 + "\" stroke-width=\"16\" opacity=\"0.26\"/></g>";
                else if (m == 7) // Ночной костёр
                    inner += "<g filter=\"url(#blurM)\"><circle cx=\"800\" cy=\"880\" r=\"460\" fill=\"" + c1 + "\" opacity=\"0.65\"/><circle cx=\"800\" cy=\"880\" r=\"240\" fill=\"" + c2 + "\" opacity=\"0.55\"/></g>"
                        + "<g fill=\"" + c2 + "\" opacity=\"0.8\"><circle cx=\"720\" cy=\"620\" r=\"5\"/><circle cx=\"860\" cy=\"540\" r=\"4\"/><circle cx=\"790\" cy=\"450\" r=\"6\"/><circle cx=\"910\" cy=\"650\" r=\"4.5\"/><circle cx=\"660\" cy=\"510\" r=\"3.5\"/></g>";
                else if (m == 8) // Арбуз
                    inner += "<g filter=\"url(#blurM)\"><circle cx=\"260\" cy=\"260\" r=\"360\" fill=\"" + c2 + "\" opacity=\"0.38\"/><circle cx=\"1340\" cy=\"660\" r=\"380\" fill=\"" + c1 + "\" opacity=\"0.42\"/></g>"
                        + "<path d=\"M520 900a280 280 0 0 1 560 0Z\" fill=\"" + c1 + "\" opacity=\"0.24\"/><path d=\"M480 900a320 320 0 0 1 640 0\" fill=\"none\" stroke=\"" + c2 + "\" stroke-opacity=\"0.38\" stroke-width=\"18\"/>";
                else // Небесная синь (радуга)
                    inner += "<g filter=\"url(#blurS)\" fill=\"none\" stroke-opacity=\"0.34\" stroke-width=\"34\"><path d=\"M160 900a640 640 0 0 1 1280 0\" stroke=\"#f43f5e\"/><path d=\"M205 900a595 595 0 0 1 1190 0\" stroke=\"#facc15\"/><path d=\"M250 900a550 550 0 0 1 1100 0\" stroke=\"#38bdf8\"/></g>";
            }
            else // autumn
            {
                if (m == 0) // Кленовый лес
                    inner += "<g filter=\"url(#blurM)\"><circle cx=\"380\" cy=\"220\" r=\"380\" fill=\"" + c1 + "\" opacity=\"0.44\"/><circle cx=\"1240\" cy=\"680\" r=\"400\" fill=\"" + c2 + "\" opacity=\"0.34\"/></g>"
                        + "<g fill=\"" + c1 + "\" opacity=\"0.65\"><path transform=\"translate(340,300) rotate(-18) scale(2.8)\" d=\"M0-36L7-14L26-22L18-4L34 6L14 14L18 28L0 18L-18 28L-14 14L-34 6L-18-4L-26-22L-7-14Z\"/><path transform=\"translate(1280,620) rotate(24) scale(3.2)\" d=\"M0-36L7-14L26-22L18-4L34 6L14 14L18 28L0 18L-18 28L-14 14L-34 6L-18-4L-26-22L-7-14Z\" opacity=\"0.55\"/></g>"
                        + "<g filter=\"url(#blurL)\" fill=\"" + c2 + "\" opacity=\"0.42\"><circle cx=\"660\" cy=\"240\" r=\"18\"/><circle cx=\"1040\" cy=\"390\" r=\"26\"/><circle cx=\"480\" cy=\"680\" r=\"22\"/></g>";
                else if (m == 1) // Тыква
                    inner += "<g filter=\"url(#blurM)\"><circle cx=\"1180\" cy=\"220\" r=\"320\" fill=\"" + c2 + "\" opacity=\"0.48\"/></g><circle cx=\"1180\" cy=\"220\" r=\"88\" fill=\"" + c2 + "\" opacity=\"0.86\"/>"
                        + "<path d=\"M0 680Q380 570 760 675T1600 630V900H0Z\" fill=\"" + mtMid + "\" opacity=\"0.88\"/>"
                        + "<g fill=\"" + c1 + "\" opacity=\"0.7\"><ellipse cx=\"320\" cy=\"770\" rx=\"86\" ry=\"58\"/><ellipse cx=\"270\" cy=\"770\" rx=\"44\" ry=\"52\"/><ellipse cx=\"370\" cy=\"770\" rx=\"44\" ry=\"52\"/><rect x=\"311\" y=\"694\" width=\"18\" height=\"26\" rx=\"5\" fill=\"" + mtNear + "\"/></g>";
                else if (m == 2) // Янтарь
                    inner += "<g filter=\"url(#blurM)\"><circle cx=\"460\" cy=\"340\" r=\"380\" fill=\"" + c1 + "\" opacity=\"0.5\"/><circle cx=\"1160\" cy=\"600\" r=\"400\" fill=\"" + c2 + "\" opacity=\"0.4\"/></g>"
                        + "<g fill=\"none\" stroke=\"" + c2 + "\" stroke-opacity=\"0.24\" stroke-width=\"2\"><polygon points=\"800,150 1060,300 1060,600 800,750 540,600 540,300\"/></g>";
                else if (m == 3) // Осенний закат (голые ветви на фоне солнца)
                    inner += "<g filter=\"url(#blurM)\"><circle cx=\"800\" cy=\"540\" r=\"380\" fill=\"" + c1 + "\" opacity=\"0.55\"/></g><circle cx=\"800\" cy=\"540\" r=\"140\" fill=\"" + c2 + "\" opacity=\"0.85\"/>"
                        + "<g stroke=\"" + mtNear + "\" stroke-linecap=\"round\" fill=\"none\" opacity=\"0.96\"><path d=\"M160 900V350M160 540L40 400M160 460L330 310M160 620L360 500M160 390L90 240\" stroke-width=\"16\"/><path d=\"M1440 900V380M1440 570L1280 430M1440 490L1560 340M1440 420L1350 260\" stroke-width=\"14\"/></g>";
                else if (m == 4) // Бордо
                    inner += "<g filter=\"url(#blurM)\"><circle cx=\"260\" cy=\"240\" r=\"380\" fill=\"" + c1 + "\" opacity=\"0.54\"/><circle cx=\"1340\" cy=\"680\" r=\"400\" fill=\"" + c2 + "\" opacity=\"0.4\"/></g>"
                        + "<path d=\"M0 720Q420 620 880 715T1600 660V900H0Z\" fill=\"" + mtNear + "\" opacity=\"0.78\"/>";
                else if (m == 5) // Туманный парк (берёзы в янтарном тумане!)
                    inner += "<g filter=\"url(#blurM)\"><ellipse cx=\"800\" cy=\"420\" rx=\"620\" ry=\"280\" fill=\"" + c1 + "\" opacity=\"0.38\"/></g>"
                        + "<g fill=\"" + (dark ? "#e7e5e4" : "#f5f5f4") + "\" opacity=\"0.24\"><rect x=\"150\" y=\"0\" width=\"52\" height=\"900\"/><rect x=\"380\" y=\"0\" width=\"34\" height=\"900\"/><rect x=\"1140\" y=\"0\" width=\"58\" height=\"900\"/><rect x=\"1360\" y=\"0\" width=\"36\" height=\"900\"/></g>"
                        + "<g fill=\"" + mtNear + "\" opacity=\"0.55\"><rect x=\"158\" y=\"150\" width=\"24\" height=\"9\"/><rect x=\"170\" y=\"340\" width=\"28\" height=\"10\"/><rect x=\"1148\" y=\"210\" width=\"30\" height=\"11\"/><rect x=\"1160\" y=\"500\" width=\"26\" height=\"9\"/></g>"
                        + "<g filter=\"url(#blurS)\"><rect x=\"-40\" y=\"590\" width=\"1680\" height=\"320\" fill=\"" + c1 + "\" opacity=\"0.22\"/></g>";
                else if (m == 6) // Золотой лист
                    inner += "<g filter=\"url(#blurM)\"><circle cx=\"800\" cy=\"320\" r=\"480\" fill=\"" + c1 + "\" opacity=\"0.44\"/></g>"
                        + "<g fill=\"" + c2 + "\" opacity=\"0.42\"><ellipse cx=\"280\" cy=\"540\" rx=\"78\" ry=\"185\" transform=\"rotate(-34 280 540)\"/><ellipse cx=\"1320\" cy=\"490\" rx=\"80\" ry=\"190\" transform=\"rotate(28 1320 490)\"/></g>";
                else if (m == 7) // Кофе с корицей
                    inner += "<g filter=\"url(#blurM)\"><circle cx=\"800\" cy=\"720\" r=\"460\" fill=\"" + c1 + "\" opacity=\"0.48\"/></g>"
                        + "<g filter=\"url(#blurS)\" fill=\"none\" stroke=\"" + c2 + "\" stroke-width=\"18\" stroke-linecap=\"round\" opacity=\"0.28\"><path d=\"M560 790Q480 620 580 450T520 180\"/><path d=\"M800 820Q720 630 820 460T760 150\"/><path d=\"M1040 790Q960 620 1060 450T1000 180\"/></g>";
                else if (m == 8) // Багровый вечер
                    inner += "<g filter=\"url(#blurM)\"><ellipse cx=\"800\" cy=\"580\" rx=\"560\" ry=\"280\" fill=\"" + c1 + "\" opacity=\"0.55\"/></g>"
                        + "<path d=\"M460 280q16-16 32 0q16-16 32 0M540 330q14-14 28 0q14-14 28 0M620 370q12-12 24 0q12-12 24 0M550 235q13-13 26 0q13-13 26 0\" stroke=\"" + c2 + "\" stroke-opacity=\"0.7\" stroke-width=\"3.5\" fill=\"none\" stroke-linecap=\"round\"/>"
                        + "<path d=\"M0 710Q400 610 860 700T1600 650V900H0Z\" fill=\"" + mtNear + "\" opacity=\"0.86\"/>";
                else // Поздний октябрь
                    inner += "<g filter=\"url(#blurM)\"><circle cx=\"1160\" cy=\"540\" r=\"360\" fill=\"" + c1 + "\" opacity=\"0.46\"/></g>"
                        + "<g stroke=\"" + c2 + "\" stroke-opacity=\"0.3\" stroke-width=\"2.5\" stroke-linecap=\"round\"><path d=\"M200 70v120M420 220v150M680 120v90M960 290v140M1260 160v110M1420 360v100\"/></g>";
            }

            return "background-image:" + SvgData(defs, inner, 1600, 900) + ";background-size:cover;background-repeat:no-repeat;background-position:center";
        }

        public static string GetCanvasScript(string id, string canvasId, bool dark)
        {
            SeasonWpItem it = Get(id);
            if (it == null || it.Kind == "static") return "";
            JavaScriptSerializer js = new JavaScriptSerializer();
            return "(function(){"
                + "var cv=document.getElementById(" + js.Serialize(canvasId) + ");if(!cv)return;"
                + "var ctx=cv.getContext('2d');if(!ctx)return;"
                + "var KIND=" + js.Serialize(it.Kind) + ",SEA=" + js.Serialize(it.Season) + ",M=" + it.Mode + ",DARK=" + (dark ? "true" : "false") + ";"
                + "var BT=" + js.Serialize(it.BgTop) + ",BB=" + js.Serialize(it.BgBot) + ",C1S=" + js.Serialize(it.Col1) + ",C2S=" + js.Serialize(it.Col2) + ";"
                + "function h2r(h){h=(h||'#38bdf8').replace('#','');var n=parseInt(h,16);return [(n>>16)&255,(n>>8)&255,n&255];}"
                + "var c1=h2r(C1S),c2=h2r(C2S);"
                + "var W=0,H=0,DPR=Math.min(window.devicePixelRatio||1,2),t=0,ready=false,active=false,mx=0,my=0,sx=0,sy=0,pmx=0,pmy=0;"
                + "function getSz(){if(cv.id==='liveWpCanvas'){var dw=document.documentElement?document.documentElement.clientWidth:0,dh=document.documentElement?document.documentElement.clientHeight:0;return {w:Math.max(100,dw||window.innerWidth||100),h:Math.max(100,dh||window.innerHeight||100)};}var r=cv.parentNode?cv.parentNode.getBoundingClientRect():{width:window.innerWidth,height:window.innerHeight};return {w:Math.max(100,r.width||window.innerWidth||100),h:Math.max(100,r.height||window.innerHeight||100)};}"
                + "var items=[],stars=[],meteors=[],clouds=[],ripples=[],sparks=[],trail=[],dots=[],orbs=[],bokeh=[];"
                + "function init(){"
                + "items=[];var cnt=(SEA==='winter'?120:(SEA==='autumn'?48:(SEA==='spring'?62:56)));"
                + "for(var i=0;i<cnt;i++){var z=0.35+Math.random()*0.9;items.push({x:Math.random()*W,y:Math.random()*H,z:z,r:((SEA==='autumn'?10:SEA==='spring'?6.5:2.2)+Math.random()*(SEA==='autumn'?12:SEA==='spring'?7.5:4.4))*z,vx:((Math.random()-0.5)*0.8+(SEA==='autumn'?0.65:0))*z,vy:(0.55+Math.random()*1.5)*z,a:Math.random()*6.283,va:(Math.random()-0.5)*0.04,sw:Math.random()*6.283,fl:Math.random()*6.283,al:0.25+0.68*z,c:i%2?c2:c1});}"
                + "bokeh=[];for(var b=0;b<14;b++)bokeh.push({x:Math.random()*W,y:Math.random()*H,r:55+Math.random()*110,vx:(Math.random()-0.5)*0.22,vy:(Math.random()-0.5)*0.18,a:0.06+Math.random()*0.09,c:b%2?c2:c1});"
                + "stars=[];for(var s=0;s<105;s++)stars.push({x:Math.random()*W,y:Math.random()*H*0.86,r:0.6+Math.random()*2.0,p:Math.random()*6.283,sp:0.018+Math.random()*0.04,vx:(Math.random()-0.5)*0.45,vy:(Math.random()-0.5)*0.45});"
                + "meteors=[];for(var me=0;me<6;me++)meteors.push({x:Math.random()*W*1.3,y:-Math.random()*H*0.5,l:90+Math.random()*130,s:7.5+Math.random()*6});"
                + "clouds=[];for(var cl=0;cl<7;cl++)clouds.push({x:Math.random()*W,y:H*(0.12+Math.random()*0.38),sc:0.65+Math.random()*0.95,sp:0.16+Math.random()*0.32});"
                + "orbs=[];for(var o=0;o<22;o++)orbs.push({a:Math.random()*6.283,rad:48+Math.random()*175,sp:0.014+Math.random()*0.024,sz:3+Math.random()*4.6,z:0.3+Math.random()*0.8,x:Math.random()*W,y:Math.random()*H,vx:(Math.random()-0.5)*0.5,vy:(Math.random()-0.5)*0.4,c:o%2?c2:c1});"
                + "dots=[];var st=48;for(var x=24;x<W;x+=st)for(var y=24;y<H;y+=st)dots.push({ox:x,oy:y,x:x,y:y,vx:0,vy:0});"
                + "}"
                + "function rsz(f){var s=getSz(),nd=Math.min(window.devicePixelRatio||1,2);if(!f&&Math.abs(s.w-W)<2&&Math.abs(s.h-H)<2&&nd===DPR)return;var ri=ready&&(Math.abs(s.w-W)>16||Math.abs(s.h-H)>16);W=s.w;H=s.h;DPR=nd;cv.width=Math.round(W*DPR);cv.height=Math.round(H*DPR);ctx.setTransform(DPR,0,0,DPR,0,0);if(!active){mx=sx=pmx=W*0.5;my=sy=pmy=H*0.5;}if(ri)init();}"
                + "window.addEventListener('resize',function(){rsz(false);});window.addEventListener('load',function(){rsz(false);});"
                + "if(window.ResizeObserver){try{new ResizeObserver(function(){rsz(false);}).observe(cv.parentNode||document.documentElement);}catch(e){}}"
                + "rsz(true);init();ready=true;"
                + "if(KIND==='cursor'){"
                + "document.addEventListener('mousemove',function(e){var r=cv.getBoundingClientRect();var nx=e.clientX-r.left,ny=e.clientY-r.top;if(nx<-80||ny<-80||nx>W+80||ny>H+80)return;active=true;pmx=mx;pmy=my;mx=nx;my=ny;var dx=mx-pmx,dy=my-pmy;"
                + "if(M===2){trail.push({x:mx,y:my,life:1,a:Math.atan2(dy,dx)});if(trail.length>34)trail.shift();}"
                + "if((M===3||M===9)&&Math.hypot(dx,dy)>4&&ripples.length<24)ripples.push({x:mx,y:my,r:8,a:0.8});"
                + "if(M===7&&sparks.length<120){for(var k=0;k<3;k++)sparks.push({x:mx,y:my,vx:(Math.random()-0.5)*4.5+dx*0.15,vy:(Math.random()-0.5)*4.5+dy*0.15,life:1,r:2.4+Math.random()*3.2,c:k%2?c2:c1});}"
                + "});"
                + "document.addEventListener('mousedown',function(e){var r=cv.getBoundingClientRect();var x=e.clientX-r.left,y=e.clientY-r.top;ripples.push({x:x,y:y,r:10,a:0.9});for(var k=0;k<12&&sparks.length<130;k++){var an=Math.random()*6.283,sp=1.8+Math.random()*4.2;sparks.push({x:x,y:y,vx:Math.cos(an)*sp,vy:Math.sin(an)*sp,life:1,r:2.8+Math.random()*2.5,c:k%2?c2:c1});}});"
                + "}"
                + "function bgGrad(){var g=ctx.createLinearGradient(0,0,0,H);if(DARK){g.addColorStop(0,BT);g.addColorStop(1,BB);}else{ctx.fillStyle='#F6F9FC';ctx.fillRect(0,0,W,H);g.addColorStop(0,'rgba('+c2[0]+','+c2[1]+','+c2[2]+',0.22)');g.addColorStop(1,'rgba('+c1[0]+','+c1[1]+','+c1[2]+',0.18)');}ctx.fillStyle=g;ctx.fillRect(0,0,W,H);}"
                + "function glow(px,py,rad,rgb,al){var g=ctx.createRadialGradient(px,py,0,px,py,rad);g.addColorStop(0,'rgba('+rgb[0]+','+rgb[1]+','+rgb[2]+','+al+')');g.addColorStop(1,'transparent');ctx.fillStyle=g;ctx.fillRect(0,0,W,H);}"
                + "function drawAmbientBokeh(){for(var i=0;i<bokeh.length;i++){var b=bokeh[i];b.x+=b.vx;b.y+=b.vy;if(b.x<-b.r)b.x=W+b.r;if(b.x>W+b.r)b.x=-b.r;if(b.y<-b.r)b.y=H+b.r;if(b.y>H+b.r)b.y=-b.r;glow(b.x,b.y,b.r,b.c,DARK?b.a:b.a*0.65);}}"
                + "function drawSnowflake(x,y,r,ang,col,al){ctx.save();ctx.translate(x,y);ctx.rotate(ang);ctx.strokeStyle='rgba('+col[0]+','+col[1]+','+col[2]+','+al+')';ctx.lineWidth=Math.max(1.2,r*0.09);ctx.lineCap='round';for(var k=0;k<6;k++){ctx.beginPath();ctx.moveTo(0,0);ctx.lineTo(0,-r);ctx.moveTo(0,-r*0.58);ctx.lineTo(r*0.28,-r*0.80);ctx.moveTo(0,-r*0.58);ctx.lineTo(-r*0.28,-r*0.80);ctx.stroke();ctx.rotate(Math.PI/3);}ctx.fillStyle='rgba(255,255,255,'+(al*0.65)+')';ctx.beginPath();ctx.arc(0,0,Math.max(1.2,r*0.16),0,6.283);ctx.fill();ctx.restore();}"
                + "function drawMaple(x,y,r,ang,flip,col,al){ctx.save();ctx.translate(x,y);ctx.rotate(ang);ctx.scale(Math.max(0.24,Math.abs(flip)),1);var lg=ctx.createLinearGradient(0,-r,0,r);lg.addColorStop(0,'rgba('+col[0]+','+col[1]+','+col[2]+','+al+')');lg.addColorStop(1,'rgba('+c1[0]+','+c1[1]+','+c1[2]+','+(al*0.82)+')');ctx.fillStyle=lg;ctx.beginPath();ctx.moveTo(0,-r);ctx.lineTo(r*0.22,-r*0.35);ctx.lineTo(r*0.72,-r*0.58);ctx.lineTo(r*0.48,-r*0.05);ctx.lineTo(r*0.92,r*0.20);ctx.lineTo(r*0.36,r*0.36);ctx.lineTo(r*0.48,r*0.72);ctx.lineTo(0,r*0.46);ctx.lineTo(-r*0.48,r*0.72);ctx.lineTo(-r*0.36,r*0.36);ctx.lineTo(-r*0.92,r*0.20);ctx.lineTo(-r*0.48,-r*0.05);ctx.lineTo(-r*0.72,-r*0.58);ctx.lineTo(-r*0.22,-r*0.35);ctx.closePath();ctx.fill();ctx.strokeStyle='rgba(255,255,255,'+(al*0.30)+')';ctx.lineWidth=1;ctx.beginPath();ctx.moveTo(0,r*0.46);ctx.lineTo(0,r*1.05);ctx.stroke();ctx.restore();}"
                + "function drawPetal(x,y,r,ang,flip,col,al){ctx.save();ctx.translate(x,y);ctx.rotate(ang);ctx.scale(1,Math.max(0.32,Math.abs(flip)));var lg=ctx.createLinearGradient(0,-r,0,r);lg.addColorStop(0,'rgba(255,245,250,'+al+')');lg.addColorStop(1,'rgba('+col[0]+','+col[1]+','+col[2]+','+(al*0.92)+')');ctx.fillStyle=lg;ctx.beginPath();ctx.moveTo(0,-r);ctx.bezierCurveTo(r*0.95,-r*0.48,r*0.8,r*0.72,0,r);ctx.bezierCurveTo(-r*0.8,r*0.72,-r*0.95,-r*0.48,0,-r);ctx.fill();ctx.restore();}"
                + "function drawButterfly(x,y,r,flap,col,al){ctx.save();ctx.translate(x,y);ctx.fillStyle='rgba('+col[0]+','+col[1]+','+col[2]+','+al+')';var w=r*(0.45+0.55*Math.abs(flap));ctx.beginPath();ctx.ellipse(-w*0.65,-r*0.22,w*0.7,r*0.45,-0.3,0,6.283);ctx.ellipse(w*0.65,-r*0.22,w*0.7,r*0.45,0.3,0,6.283);ctx.ellipse(-w*0.48,r*0.32,w*0.48,r*0.32,0.25,0,6.283);ctx.ellipse(w*0.48,r*0.32,w*0.48,r*0.32,-0.25,0,6.283);ctx.fill();ctx.restore();}"
                + "function drawCloud(x,y,sc,al){ctx.fillStyle='rgba(255,255,255,'+al+')';ctx.beginPath();ctx.arc(x,y,34*sc,0,6.283);ctx.arc(x+38*sc,y-14*sc,44*sc,0,6.283);ctx.arc(x+84*sc,y-2*sc,36*sc,0,6.283);ctx.arc(x+112*sc,y+12*sc,24*sc,0,6.283);ctx.fill();}"
                + "function drawPineLine(yBase,col){ctx.fillStyle=col;ctx.beginPath();ctx.moveTo(0,H);ctx.lineTo(0,yBase);for(var x=0;x<=W+60;x+=54){var hh=28+(Math.sin(x*0.07)*16+16);ctx.lineTo(x,yBase-hh);ctx.lineTo(x+27,yBase+4);}ctx.lineTo(W,H);ctx.closePath();ctx.fill();}"
                + "function drawHills(yBase,amp,sp,col){ctx.fillStyle=col;ctx.beginPath();ctx.moveTo(0,H);for(var x=0;x<=W;x+=26){ctx.lineTo(x,yBase+Math.sin(x*0.0045+t*sp)*amp+Math.cos(x*0.011)*amp*0.45);}ctx.lineTo(W,H);ctx.closePath();ctx.fill();}"
                + "function drawShape(p,big){if(SEA==='winter'){if(big||p.r>4.2)drawSnowflake(p.x,p.y,big?p.r*2.8:p.r*1.9,p.a,p.c,p.al);else{ctx.fillStyle='rgba('+p.c[0]+','+p.c[1]+','+p.c[2]+','+p.al+')';ctx.beginPath();ctx.arc(p.x,p.y,p.r,0,6.283);ctx.fill();}}"
                + "else if(SEA==='spring'){drawPetal(p.x,p.y,big?p.r*2.0:p.r*1.15,p.a,Math.sin(p.fl),p.c,p.al);}"
                + "else if(SEA==='autumn'){drawMaple(p.x,p.y,big?p.r*1.85:p.r*1.05,p.a,Math.sin(p.fl),p.c,p.al);}"
                + "else{ctx.save();ctx.globalAlpha=p.al;ctx.strokeStyle='rgba('+p.c[0]+','+p.c[1]+','+p.c[2]+',0.78)';ctx.lineWidth=1.6;ctx.beginPath();ctx.arc(p.x,p.y,big?p.r*2.2:p.r*1.3,0,6.283);ctx.stroke();ctx.fillStyle='rgba(255,255,255,0.45)';ctx.beginPath();ctx.arc(p.x-(big?p.r*0.7:p.r*0.4),p.y-(big?p.r*0.7:p.r*0.4),Math.max(1.2,p.r*0.28),0,6.283);ctx.fill();ctx.restore();}}"
                + "function liveWinter(){"
                + "if(M===0){glow(W*0.5,H*0.18,Math.max(W,H)*0.48,c2,0.18);drawPineLine(H*0.87,DARK?'rgba(5,14,28,0.92)':'rgba(148,163,184,0.35)');for(var i=0;i<items.length;i++){var p=items[i];p.sw+=0.022;p.y+=p.vy*0.85;p.x+=Math.sin(p.sw)*0.55;p.a+=p.va*0.4;if(p.y>H+20){p.y=-20;p.x=Math.random()*W;}drawShape(p,false);}}"
                + "else if(M===1){ctx.lineCap='round';for(var i=0;i<items.length;i++){var p=items[i];p.x-=7.2*(0.6+p.al*0.6);p.y+=4.4*(0.6+p.al*0.6);if(p.y>H+25||p.x<-40){p.x=Math.random()*(W+260);p.y=-20;}ctx.strokeStyle='rgba('+p.c[0]+','+p.c[1]+','+p.c[2]+','+(p.al*0.72)+')';ctx.lineWidth=1.8;ctx.beginPath();ctx.moveTo(p.x,p.y);ctx.lineTo(p.x+26,p.y-16);ctx.stroke();}}"
                + "else if(M===2){if(DARK)ctx.globalCompositeOperation='lighter';for(var b=0;b<4;b++){var by=H*(0.16+b*0.11);var g=ctx.createLinearGradient(0,by-100,0,by+120);var cc=b%2?c2:c1;g.addColorStop(0,'transparent');g.addColorStop(0.5,'rgba('+cc[0]+','+cc[1]+','+cc[2]+','+(DARK?'0.24':'0.16')+')');g.addColorStop(1,'transparent');ctx.fillStyle=g;ctx.beginPath();ctx.moveTo(0,by+165);for(var x=0;x<=W;x+=24)ctx.lineTo(x,by+Math.sin(x*0.005+t*0.02+b*1.5)*46+Math.cos(x*0.002+t*0.014)*24);ctx.lineTo(W,by+165);ctx.closePath();ctx.fill();}ctx.globalCompositeOperation='source-over';drawHills(H*0.80,32,0,DARK?'rgba(5,12,24,0.92)':'rgba(148,163,184,0.38)');drawPineLine(H*0.86,DARK?'rgba(3,8,16,0.95)':'rgba(100,116,139,0.4)');}"
                + "else if(M===3){for(var i=0;i<Math.min(48,items.length);i++){var p=items[i];p.y+=p.vy*2.2;p.a+=p.va;if(p.y>H+25){p.y=-25;p.x=Math.random()*W;}ctx.save();ctx.translate(p.x,p.y);ctx.rotate(p.a);ctx.fillStyle='rgba('+p.c[0]+','+p.c[1]+','+p.c[2]+','+(p.al*0.75)+')';ctx.beginPath();ctx.moveTo(0,-p.r*2.4);ctx.lineTo(p.r*0.75,0);ctx.lineTo(0,p.r*2.4);ctx.lineTo(-p.r*0.75,0);ctx.closePath();ctx.fill();ctx.restore();}}"
                + "else if(M===4){ctx.strokeStyle='rgba('+c2[0]+','+c2[1]+','+c2[2]+',0.26)';ctx.lineWidth=1.8;var gr=0.65+0.35*Math.sin(t*0.012);for(var c=0;c<4;c++){var ox=c%2?W:0,oy=c>1?H:0,dx=c%2?-1:1,dy=c>1?-1:1;for(var k=0;k<5;k++){var an=(k*0.18+0.12),len=(95+k*36)*gr;ctx.beginPath();ctx.moveTo(ox,oy);ctx.lineTo(ox+dx*Math.cos(an)*len,oy+dy*Math.sin(an)*len);ctx.stroke();}}for(var i=0;i<36;i++){var s=stars[i];var al=0.25+0.75*(0.5+0.5*Math.sin(t*s.sp*1.8+s.p));drawSnowflake(s.x,s.y,4+s.r*3,t*0.005+s.p,c2,al*0.6);}}"
                + "else if(M===5){glow(W*0.5,H*0.55,Math.max(W,H)*0.45,c1,0.24);drawPineLine(H*0.80,DARK?'rgba(8,22,34,0.88)':'rgba(148,163,184,0.34)');for(var l=0;l<3;l++){var fog=ctx.createLinearGradient(0,H*(0.55+l*0.1),0,H*(0.8+l*0.1));fog.addColorStop(0,'transparent');fog.addColorStop(0.5,'rgba('+c2[0]+','+c2[1]+','+c2[2]+',0.15)');fog.addColorStop(1,'transparent');ctx.fillStyle=fog;ctx.fillRect(Math.sin(t*0.008+l)*60-60,H*(0.55+l*0.1),W+120,H*0.26);}for(var i=0;i<38;i++){var p=items[i];p.y+=p.vy*0.45;p.x+=Math.sin(t*0.015+i)*0.4;if(p.y>H+10)p.y=-10;ctx.fillStyle='rgba('+c2[0]+','+c2[1]+','+c2[2]+',0.52)';ctx.beginPath();ctx.arc(p.x,p.y,p.r*0.7,0,6.283);ctx.fill();}}"
                + "else if(M===6){glow(W*0.8,H*0.2,Math.min(W,H)*0.22,c2,0.55);ctx.fillStyle='#f8fafc';ctx.beginPath();ctx.arc(W*0.8,H*0.2,Math.min(W,H)*0.06,0,6.283);ctx.fill();for(var i=0;i<stars.length;i++){var s=stars[i];var al=0.25+0.75*(0.5+0.5*Math.sin(t*s.sp+s.p));ctx.fillStyle='rgba(255,255,255,'+al+')';ctx.beginPath();ctx.arc(s.x,s.y,s.r,0,6.283);ctx.fill();}for(var m=0;m<meteors.length;m++){var mt=meteors[m];mt.x-=mt.s;mt.y+=mt.s*0.58;if(mt.y>H+40||mt.x<-mt.l){mt.x=Math.random()*W*1.3+W*0.2;mt.y=-Math.random()*H*0.4;}var mg=ctx.createLinearGradient(mt.x,mt.y,mt.x+mt.l,mt.y-mt.l*0.58);mg.addColorStop(0,'rgba('+c2[0]+','+c2[1]+','+c2[2]+',0.95)');mg.addColorStop(1,'transparent');ctx.strokeStyle=mg;ctx.lineWidth=2.2;ctx.beginPath();ctx.moveTo(mt.x,mt.y);ctx.lineTo(mt.x+mt.l,mt.y-mt.l*0.58);ctx.stroke();}}"
                + "else if(M===7){for(var i=0;i<22;i++){var p=items[i];p.sw+=0.016;p.y+=p.vy*0.45;p.x+=Math.sin(p.sw)*0.55;p.a+=p.va*0.45;if(p.y>H+48){p.y=-48;p.x=Math.random()*W;}drawSnowflake(p.x,p.y,14+p.r*3.4,p.a,p.c,p.al*0.82);}}"
                + "else if(M===8){var mx0=W*0.5,my0=H*0.22;glow(mx0,my0,Math.min(W,H)*0.36,c2,0.48);ctx.fillStyle='rgba('+c2[0]+','+c2[1]+','+c2[2]+',0.09)';ctx.beginPath();ctx.moveTo(mx0-55,my0);ctx.lineTo(mx0-W*0.32,H);ctx.lineTo(mx0+W*0.32,H);ctx.lineTo(mx0+55,my0);ctx.closePath();ctx.fill();drawHills(H*0.84,26,0,DARK?'rgba(15,28,48,0.88)':'rgba(226,232,240,0.65)');for(var i=0;i<72;i++){var p=items[i];p.y+=p.vy*0.75;p.x+=Math.sin(t*0.02+i)*0.45;if(p.y>H+12)p.y=-12;drawShape(p,false);}}"
                + "else{for(var l=0;l<6;l++){ctx.strokeStyle='rgba('+(l%2?c2[0]:c1[0])+','+(l%2?c2[1]:c1[1])+','+(l%2?c2[2]:c1[2])+',0.36)';ctx.lineWidth=2.4;ctx.beginPath();for(var x=0;x<=W;x+=20){var y=H*0.5+Math.sin(x*0.005+t*0.022+l*1.0)*H*0.20+Math.cos(x*0.012-t*0.01+l)*28;if(x===0)ctx.moveTo(x,y);else ctx.lineTo(x,y);}ctx.stroke();}for(var i=0;i<18;i++){var p=items[i];p.x+=1.1;if(p.x>W+30)p.x=-30;drawSnowflake(p.x,p.y,10+p.r*1.5,t*0.02+i,c2,0.55);}}"
                + "}"
                + "function liveSpring(){"
                + "if(M===0){ctx.strokeStyle=DARK?'rgba(70,32,58,0.82)':'rgba(120,65,90,0.45)';ctx.lineWidth=11;ctx.lineCap='round';ctx.beginPath();ctx.moveTo(0,H*0.18);ctx.quadraticCurveTo(W*0.22,H*0.26,W*0.42,H*0.16);ctx.stroke();for(var i=0;i<items.length;i++){var p=items[i];p.sw+=0.03;p.fl+=0.04;p.y+=p.vy*0.8;p.x+=Math.sin(p.sw)*1.1+0.4;p.a+=p.va;if(p.y>H+20){p.y=-20;p.x=Math.random()*W;}if(p.x>W+20)p.x=-20;drawPetal(p.x,p.y,p.r*1.2,p.a,Math.sin(p.fl),p.c,p.al);}}"
                + "else if(M===1){ctx.lineCap='round';for(var i=0;i<items.length;i++){var p=items[i];p.y+=8.5;p.x-=2.2;if(p.y>H+25){if(ripples.length<16)ripples.push({x:p.x,y:H*0.86+Math.random()*H*0.1,r:4,a:0.6});p.y=-20;p.x=Math.random()*(W+180);}ctx.strokeStyle='rgba('+p.c[0]+','+p.c[1]+','+p.c[2]+',0.45)';ctx.lineWidth=1.5;ctx.beginPath();ctx.moveTo(p.x,p.y);ctx.lineTo(p.x-6,p.y+24);ctx.stroke();}for(var r=ripples.length-1;r>=0;r--){var rp=ripples[r];rp.r+=1.4;rp.a-=0.015;if(rp.a<=0){ripples.splice(r,1);continue;}ctx.strokeStyle='rgba('+c2[0]+','+c2[1]+','+c2[2]+','+rp.a+')';ctx.lineWidth=1.4;ctx.beginPath();ctx.ellipse(rp.x,rp.y,rp.r*2.4,rp.r*0.55,0,0,6.283);ctx.stroke();}}"
                + "else if(M===2){glow(W*0.2,H*0.1,Math.max(W,H)*0.6,c2,0.22);for(var i=0;i<items.length;i++){var p=items[i];p.y-=p.vy*0.42;p.x+=Math.sin(t*0.02+p.sw)*0.7;if(p.y<-15){p.y=H+15;p.x=Math.random()*W;}var al=p.al*(0.5+0.5*Math.sin(t*0.05+p.sw));ctx.fillStyle='rgba('+p.c[0]+','+p.c[1]+','+p.c[2]+','+al+')';ctx.beginPath();ctx.arc(p.x,p.y,p.r*0.55,0,6.283);ctx.fill();}}"
                + "else if(M===3){drawHills(H*0.66,34,0.010,'rgba('+c1[0]+','+c1[1]+','+c1[2]+',0.24)');drawHills(H*0.75,28,-0.013,'rgba('+c1[0]+','+c1[1]+','+c1[2]+',0.38)');drawHills(H*0.84,22,0.016,DARK?'rgba(10,36,24,0.88)':'rgba(134,239,172,0.55)');for(var i=0;i<clouds.length;i++){var cl=clouds[i];cl.x+=cl.sp;if(cl.x>W+160)cl.x=-180;drawCloud(cl.x,cl.y,cl.sc,DARK?0.12:0.45);}}"
                + "else if(M===4){for(var i=0;i<orbs.length;i++){var o=orbs[i];o.x+=o.vx*0.8;o.y+=o.vy*0.6;if(o.x<0||o.x>W)o.vx*=-1;if(o.y<0||o.y>H)o.vy*=-1;var pulse=0.6+0.4*Math.sin(t*0.03+o.a);glow(o.x,o.y,o.sz*22*pulse,o.c,DARK?0.18:0.24);}}"
                + "else if(M===5){for(var i=0;i<26;i++){var p=items[i];p.x+=0.9+Math.sin(t*0.02+p.sw)*0.5;p.y-=0.18+Math.cos(t*0.025+i)*0.55;if(p.x>W+30){p.x=-30;p.y=Math.random()*H;}if(p.y<-30)p.y=H+20;ctx.save();ctx.translate(p.x,p.y);ctx.strokeStyle='rgba(255,255,255,0.6)';ctx.lineWidth=1;for(var k=0;k<8;k++){var an=-Math.PI+k*0.44;ctx.beginPath();ctx.moveTo(0,0);ctx.lineTo(Math.cos(an)*12,Math.sin(an)*12);ctx.stroke();}ctx.beginPath();ctx.moveTo(0,0);ctx.lineTo(0,18);ctx.stroke();ctx.fillStyle='rgba(255,255,255,0.85)';ctx.beginPath();ctx.arc(0,18,2,0,6.283);ctx.fill();ctx.restore();}}"
                + "else if(M===6){for(var i=0;i<clouds.length;i++){var cl=clouds[i];cl.x+=cl.sp*1.2;if(cl.x>W+180)cl.x=-200;drawCloud(cl.x,cl.y+Math.sin(t*0.008+i)*10,cl.sc*1.1,DARK?0.16:0.55);}glow(W*0.8,H*0.24,Math.min(W,H)*0.24,c2,0.28);}"
                + "else if(M===7){for(var i=0;i<28;i++){var p=items[i];p.y+=p.vy*0.75;if(p.y>H+40){p.y=-40;p.x=Math.random()*W;}var g=ctx.createLinearGradient(p.x,p.y-50,p.x,p.y);g.addColorStop(0,'transparent');g.addColorStop(1,'rgba('+c2[0]+','+c2[1]+','+c2[2]+',0.45)');ctx.strokeStyle=g;ctx.lineWidth=2.5;ctx.beginPath();ctx.moveTo(p.x,p.y-50);ctx.lineTo(p.x,p.y);ctx.stroke();ctx.fillStyle='rgba('+c2[0]+','+c2[1]+','+c2[2]+',0.75)';ctx.beginPath();ctx.arc(p.x,p.y,p.r*0.75,0,6.283);ctx.fill();}}"
                + "else if(M===8){for(var i=0;i<14;i++){var o=orbs[i];o.x+=Math.cos(o.a+t*0.015)*1.4;o.y+=Math.sin(o.a*2+t*0.02)*1.0;if(o.x<-30)o.x=W+30;if(o.x>W+30)o.x=-30;if(o.y<-30)o.y=H+30;if(o.y>H+30)o.y=-30;drawButterfly(o.x,o.y,11+o.sz*2.2,Math.sin(t*0.18+i),o.c,0.78);}}"
                + "else{for(var i=0;i<18;i++){var o=orbs[i];o.x+=o.vx*0.5;o.y+=o.vy*0.5;if(o.x<-80||o.x>W+80)o.vx*=-1;if(o.y<-80||o.y>H+80)o.vy*=-1;var r=28+o.sz*11;var g=ctx.createRadialGradient(o.x,o.y,0,o.x,o.y,r);g.addColorStop(0,'rgba('+o.c[0]+','+o.c[1]+','+o.c[2]+',0.24)');g.addColorStop(1,'transparent');ctx.fillStyle=g;ctx.beginPath();ctx.arc(o.x,o.y,r,0,6.283);ctx.fill();}}"
                + "}"
                + "function liveSummer(){"
                + "if(M===0){glow(W*0.5,H*0.32,Math.min(W,H)*0.24,c1,0.55);ctx.fillStyle='rgba('+c1[0]+','+c1[1]+','+c1[2]+',0.88)';ctx.beginPath();ctx.arc(W*0.5,H*0.32,Math.min(W,H)*0.095,0,6.283);ctx.fill();for(var w=0;w<4;w++){var wy=H*(0.58+w*0.09);ctx.fillStyle='rgba('+c2[0]+','+c2[1]+','+c2[2]+','+(0.22+w*0.12)+')';ctx.beginPath();ctx.moveTo(0,H);for(var x=0;x<=W;x+=20)ctx.lineTo(x,wy+Math.sin(x*0.008+t*(0.025+w*0.008)+w)*16);ctx.lineTo(W,H);ctx.closePath();ctx.fill();}}"
                + "else if(M===1){drawHills(H*0.86,20,0,DARK?'rgba(4,14,10,0.92)':'rgba(22,101,52,0.28)');if(DARK)ctx.globalCompositeOperation='lighter';for(var i=0;i<26;i++){var o=orbs[i%orbs.length];var fx=(o.x+Math.sin(t*0.012+i*1.7)*90+W)%W,fy=(o.y+Math.cos(t*0.016+i)*60+H)%H;var p=0.25+0.75*(0.5+0.5*Math.sin(t*0.07+i*2.1));glow(fx,fy,28+p*18,[250,224,71],0.28*p);ctx.fillStyle='rgba(254,249,195,'+p+')';ctx.beginPath();ctx.arc(fx,fy,2.8,0,6.283);ctx.fill();}ctx.globalCompositeOperation='source-over';}"
                + "else if(M===2){ctx.save();ctx.translate(W*0.86,H*0.06);ctx.rotate(t*0.003);for(var k=0;k<12;k++){ctx.fillStyle='rgba('+c1[0]+','+c1[1]+','+c1[2]+',0.08)';ctx.beginPath();ctx.moveTo(0,0);ctx.lineTo(-90,Math.max(W,H)*1.3);ctx.lineTo(90,Math.max(W,H)*1.3);ctx.closePath();ctx.fill();ctx.rotate(Math.PI/6);}ctx.restore();glow(W*0.86,H*0.06,220,c2,0.52);}"
                + "else if(M===3){glow(W*0.5,H*1.02,Math.min(W,H)*0.55,c1,0.45);if(DARK)ctx.globalCompositeOperation='lighter';for(var i=0;i<items.length;i++){var p=items[i];p.y-=p.vy*1.5;p.x+=Math.sin(t*0.04+p.sw)*1.2;if(p.y<-15){p.y=H+10;p.x=W*0.25+Math.random()*W*0.5;}var al=Math.max(0,(p.y/H))*p.al;ctx.fillStyle='rgba('+(i%2?253:251)+','+(i%2?224:146)+','+(i%2?71:60)+','+al+')';ctx.beginPath();ctx.arc(p.x,p.y,p.r*0.7,0,6.283);ctx.fill();}ctx.globalCompositeOperation='source-over';}"
                + "else if(M===4){for(var i=0;i<clouds.length;i++){var cl=clouds[i];cl.x+=cl.sp*1.1;if(cl.x>W+180)cl.x=-200;drawCloud(cl.x,cl.y,cl.sc*1.15,DARK?0.18:0.60);}ctx.strokeStyle='rgba(255,255,255,0.65)';ctx.lineWidth=2.2;for(var g=0;g<4;g++){var bx=(t*1.2+g*220)%(W+200)-100,by=H*0.26+g*32+Math.sin(t*0.05+g)*12;ctx.beginPath();ctx.moveTo(bx-14,by);ctx.quadraticCurveTo(bx-7,by-9,bx,by);ctx.quadraticCurveTo(bx+7,by-9,bx+14,by);ctx.stroke();}}"
                + "else if(M===5){for(var i=0;i<stars.length;i++){var s=stars[i];var al=0.3+0.7*(0.5+0.5*Math.sin(t*s.sp+s.p));ctx.fillStyle='rgba(255,255,255,'+al+')';ctx.beginPath();ctx.arc(s.x,s.y,s.r,0,6.283);ctx.fill();}for(var m=0;m<meteors.length;m++){var mt=meteors[m];mt.x-=mt.s*1.2;mt.y+=mt.s*0.65;if(mt.y>H+50||mt.x<-mt.l){mt.x=Math.random()*W*1.3+W*0.2;mt.y=-Math.random()*H*0.5;}var mg=ctx.createLinearGradient(mt.x,mt.y,mt.x+mt.l,mt.y-mt.l*0.54);mg.addColorStop(0,'rgba('+c2[0]+','+c2[1]+','+c2[2]+',0.95)');mg.addColorStop(1,'transparent');ctx.strokeStyle=mg;ctx.lineWidth=2.6;ctx.beginPath();ctx.moveTo(mt.x,mt.y);ctx.lineTo(mt.x+mt.l,mt.y-mt.l*0.54);ctx.stroke();}}"
                + "else if(M===6){for(var i=0;i<24;i++){var p=items[i];p.y-=p.vy*0.65;p.x+=Math.sin(t*0.025+p.sw)*0.6;if(p.y<-40){p.y=H+40;p.x=Math.random()*W;}var rr=12+p.r*4.2;ctx.strokeStyle='rgba('+p.c[0]+','+p.c[1]+','+p.c[2]+',0.58)';ctx.lineWidth=2;ctx.beginPath();ctx.arc(p.x,p.y,rr,0,6.283);ctx.stroke();ctx.fillStyle='rgba(255,255,255,0.48)';ctx.beginPath();ctx.arc(p.x-rr*0.32,p.y-rr*0.32,rr*0.18,0,6.283);ctx.fill();}}"
                + "else if(M===7){glow(W*0.5,H*0.55,Math.min(W,H)*0.32,c2,0.44);var sway=Math.sin(t*0.025)*14;ctx.fillStyle=DARK?'rgba(4,16,18,0.88)':'rgba(15,118,110,0.28)';ctx.beginPath();ctx.moveTo(0,H);ctx.quadraticCurveTo(W*0.08+sway*0.5,H*0.62,W*0.16+sway,H*0.44);ctx.lineTo(W*0.12+sway,H*0.44);ctx.quadraticCurveTo(W*0.05,H*0.64,-18,H);ctx.fill();for(var k=-2;k<=2;k++){ctx.beginPath();ctx.moveTo(W*0.14+sway,H*0.44);ctx.quadraticCurveTo(W*0.14+sway+k*65,H*0.34,W*0.14+sway+k*110,H*0.46+Math.abs(k)*18);ctx.strokeStyle=DARK?'rgba(4,16,18,0.88)':'rgba(15,118,110,0.32)';ctx.lineWidth=14;ctx.lineCap='round';ctx.stroke();}}"
                + "else if(M===8){var hy=H*0.58;glow(W*0.5,hy,Math.min(W,H)*0.36,c2,0.72);ctx.fillStyle='rgba('+c1[0]+','+c1[1]+','+c1[2]+',0.88)';ctx.beginPath();ctx.arc(W*0.5,hy,Math.min(W,H)*0.11,Math.PI,0);ctx.fill();ctx.fillStyle=DARK?'rgba(10,16,32,0.86)':'rgba(14,116,144,0.25)';ctx.fillRect(0,hy,W,H-hy);for(var r=0;r<16;r++){var ry=hy+14+r*r*1.8;var rw=180-r*8+Math.sin(t*0.06+r)*26;ctx.fillStyle='rgba('+c2[0]+','+c2[1]+','+c2[2]+','+(0.68-r*0.035)+')';ctx.fillRect(W*0.5-rw*0.5,ry,rw,4);}}"
                + "else{var cols=[[244,63,94],[251,146,60],[250,204,21],[74,222,128],[56,189,248],[167,139,250]];for(var k=0;k<cols.length;k++){var cc=cols[k];ctx.strokeStyle='rgba('+cc[0]+','+cc[1]+','+cc[2]+',0.20)';ctx.lineWidth=18;ctx.beginPath();ctx.arc(W*0.5,H*0.98,Math.min(W,H)*0.72-k*22+Math.sin(t*0.015+k)*5,Math.PI,0);ctx.stroke();}for(var i=0;i<clouds.length;i++){var cl=clouds[i];cl.x+=cl.sp*0.7;if(cl.x>W+180)cl.x=-200;drawCloud(cl.x,H*0.72+Math.sin(i)*40,cl.sc*1.1,DARK?0.16:0.5);}}"
                + "}"
                + "function liveAutumn(){"
                + "if(M===0){glow(W*0.5,H*0.24,Math.max(W,H)*0.52,c1,0.22);for(var i=0;i<items.length;i++){var p=items[i];p.sw+=0.025;p.fl+=0.038;p.y+=p.vy*0.85;p.x+=Math.sin(p.sw)*1.25+0.45;p.a+=p.va;if(p.y>H+30){p.y=-30;p.x=Math.random()*W;}if(p.x>W+30)p.x=-30;drawMaple(p.x,p.y,p.r,p.a,Math.sin(p.fl),p.c,p.al);}}"
                + "else if(M===1){glow(W*0.78,H*0.28,Math.min(W,H)*0.34,c1,0.36);ctx.lineCap='round';for(var i=0;i<68;i++){var p=items[i%items.length];p.y+=8.2;p.x-=1.8;if(p.y>H+25){if(ripples.length<16)ripples.push({x:p.x,y:H*0.88+Math.random()*H*0.08,r:4,a:0.6});p.y=-20;p.x=Math.random()*(W+180);}ctx.strokeStyle='rgba('+c2[0]+','+c2[1]+','+c2[2]+',0.38)';ctx.lineWidth=1.6;ctx.beginPath();ctx.moveTo(p.x,p.y);ctx.lineTo(p.x-5,p.y+26);ctx.stroke();}for(var r=ripples.length-1;r>=0;r--){var rp=ripples[r];rp.r+=1.5;rp.a-=0.015;if(rp.a<=0){ripples.splice(r,1);continue;}ctx.strokeStyle='rgba('+c1[0]+','+c1[1]+','+c1[2]+','+rp.a+')';ctx.lineWidth=1.5;ctx.beginPath();ctx.ellipse(rp.x,rp.y,rp.r*2.6,rp.r*0.5,0,0,6.283);ctx.stroke();}}"
                + "else if(M===2){for(var tr=0;tr<6;tr++){var bx=W*(0.08+tr*0.175);ctx.fillStyle=DARK?'rgba(214,211,209,0.14)':'rgba(120,113,108,0.16)';ctx.fillRect(bx,0,22+(tr%3)*12,H);}for(var l=0;l<3;l++){var fog=ctx.createLinearGradient(0,H*(0.45+l*0.14),0,H*(0.76+l*0.14));fog.addColorStop(0,'transparent');fog.addColorStop(0.5,'rgba('+c1[0]+','+c1[1]+','+c1[2]+',0.16)');fog.addColorStop(1,'transparent');ctx.fillStyle=fog;ctx.fillRect(Math.sin(t*0.008+l)*70-70,H*(0.45+l*0.14),W+140,H*0.30);}}"
                + "else if(M===3){glow(W*0.5,H*0.98,Math.min(W,H)*0.5,c1,0.4);if(DARK)ctx.globalCompositeOperation='lighter';for(var i=0;i<items.length;i++){var p=items[i];p.y-=p.vy*1.2;p.x+=Math.sin(t*0.03+p.sw)*1.1+0.3;if(p.y<-15){p.y=H+10;p.x=Math.random()*W;}ctx.fillStyle='rgba('+p.c[0]+','+p.c[1]+','+p.c[2]+','+(p.al*0.75)+')';ctx.beginPath();ctx.arc(p.x,p.y,p.r*0.32,0,6.283);ctx.fill();}ctx.globalCompositeOperation='source-over';}"
                + "else if(M===4){for(var i=0;i<items.length;i++){var p=items[i];p.x+=3.2*(0.6+p.al*0.7);p.y+=Math.sin(t*0.035+p.sw)*1.8+0.7;p.a+=p.va*1.6;p.fl+=0.06;if(p.x>W+35){p.x=-35;p.y=Math.random()*H*0.85;}if(p.y>H+30)p.y=-20;drawMaple(p.x,p.y,p.r*1.05,p.a,Math.sin(p.fl),p.c,p.al);}}"
                + "else if(M===5){ctx.save();ctx.translate(W*0.18,0);for(var k=0;k<6;k++){ctx.fillStyle='rgba('+c2[0]+','+c2[1]+','+c2[2]+',0.09)';ctx.beginPath();ctx.moveTo(k*120,0);ctx.lineTo(k*120+240,H);ctx.lineTo(k*120+340,H);ctx.lineTo(k*120+60,0);ctx.closePath();ctx.fill();}ctx.restore();for(var i=0;i<18;i++){var p=items[i];p.y+=p.vy*0.45;p.x+=Math.sin(t*0.02+i)*0.7;if(p.y>H+25){p.y=-25;p.x=Math.random()*W;}drawMaple(p.x,p.y,p.r*0.9,p.a,1,c2,p.al*0.65);}}"
                + "else if(M===6){for(var i=0;i<16;i++){var o=orbs[i];o.y-=0.5+o.z*0.7;o.x+=Math.sin(t*0.015+i)*0.45;if(o.y<-45){o.y=H+45;o.x=Math.random()*W;}glow(o.x,o.y,36+o.sz*5,c1,0.34);ctx.fillStyle='rgba('+c2[0]+','+c2[1]+','+c2[2]+',0.82)';ctx.beginPath();ctx.roundRect(o.x-8,o.y-12,16,24,6);ctx.fill();}}"
                + "else if(M===7){glow(W*0.76,H*0.24,Math.min(W,H)*0.22,c2,0.44);ctx.fillStyle='#fef3c7';ctx.beginPath();ctx.arc(W*0.76,H*0.24,Math.min(W,H)*0.06,0,6.283);ctx.fill();for(var i=0;i<clouds.length;i++){var cl=clouds[i];cl.x+=cl.sp*2.1;if(cl.x>W+180)cl.x=-200;drawCloud(cl.x,cl.y,cl.sc*1.1,DARK?0.12:0.28);}for(var i=0;i<16;i++){var p=items[i];p.x+=2.2;p.y+=Math.sin(t*0.03+i)*0.9;if(p.x>W+25)p.x=-25;drawMaple(p.x,p.y,p.r*0.8,t*0.03+i,1,c1,0.55);}}"
                + "else if(M===8){glow(W*0.5,H*0.46,Math.max(W,H)*0.45,c1,0.28);for(var i=0;i<10;i++){var p=items[i];p.sw+=0.01;p.y+=0.45+i*0.06;p.x+=Math.sin(p.sw)*0.9;p.a+=0.006;if(p.y>H+90){p.y=-90;p.x=Math.random()*W;}drawMaple(p.x,p.y,38+(i%3)*20,p.a,Math.sin(p.sw),DARK?[20,10,8]:c1,DARK?0.45:0.18);}}"
                + "else{glow(W*0.5,H*0.86,Math.min(W,H)*0.45,c1,0.36);drawHills(H*0.78,34,0,DARK?'rgba(32,16,12,0.88)':'rgba(180,83,9,0.24)');for(var i=0;i<12;i++){var o=orbs[i];var sy0=(o.y-t*0.5)%H;if(sy0<0)sy0+=H;var r=46+o.sz*16;var g=ctx.createRadialGradient(o.x,sy0,0,o.x,sy0,r);g.addColorStop(0,'rgba(214,211,209,0.12)');g.addColorStop(1,'transparent');ctx.fillStyle=g;ctx.beginPath();ctx.arc(o.x,sy0,r,0,6.283);ctx.fill();}}"
                + "}"
                + "function curDraw(){"
                + "if(M===0){glow(sx,sy,260,c2,DARK?0.30:0.18);for(var i=0;i<items.length;i++){var p=items[i];var d=Math.hypot(p.x-sx,p.y-sy);if(d<260){var f=1-d/260;var old=p.al;p.al=Math.min(1,0.25+f*0.85);drawShape(p,f>0.65);p.al=old;}else if(DARK){ctx.fillStyle='rgba(255,255,255,0.06)';ctx.fillRect(p.x,p.y,2,2);}}}"
                + "else if(M===1){for(var i=0;i<items.length;i++){var p=items[i];p.y+=p.vy*0.65;p.x+=Math.sin(t*0.02+p.sw)*0.5;p.fl+=0.035;p.a+=p.va;var dx=p.x-sx,dy=p.y-sy,d=Math.hypot(dx,dy)||1;if(d<210){var f=(210-d)/210;p.x+=dx/d*f*7;p.y+=dy/d*f*7;}if(p.y>H+25){p.y=-25;p.x=Math.random()*W;}if(p.x>W+25)p.x=-25;if(p.x<-25)p.x=W+25;drawShape(p,false);}glow(sx,sy,150,c2,0.22);}"
                + "else if(M===2){for(var i=0;i<trail.length;i++){var b=trail[i];b.life-=0.022;if(b.life<=0)continue;if(SEA==='winter')drawSnowflake(b.x,b.y,6+b.life*14,b.a,c2,b.life*0.85);else if(SEA==='autumn')drawMaple(b.x,b.y,6+b.life*15,b.a,Math.sin(b.life*5),i%2?c2:c1,b.life*0.9);else if(SEA==='spring')drawPetal(b.x,b.y,6+b.life*14,b.a,Math.sin(b.life*5),i%2?c2:c1,b.life*0.9);else{ctx.fillStyle='rgba('+c2[0]+','+c2[1]+','+c2[2]+','+(b.life*0.8)+')';ctx.beginPath();ctx.arc(b.x,b.y,3+b.life*10,0,6.283);ctx.fill();}}trail=trail.filter(function(z){return z.life>0;});glow(sx,sy,85,c2,0.45);}"
                + "else if(M===3){if(!active&&t%34===0)ripples.push({x:sx,y:sy,r:8,a:0.75});for(var r=ripples.length-1;r>=0;r--){var rp=ripples[r];rp.r+=2.7;rp.a-=0.013;if(rp.a<=0){ripples.splice(r,1);continue;}ctx.strokeStyle='rgba('+(r%2?c2[0]:c1[0])+','+(r%2?c2[1]:c1[1])+','+(r%2?c2[2]:c1[2])+','+rp.a+')';ctx.lineWidth=2.2;if(SEA==='summer'||SEA==='spring'){ctx.beginPath();ctx.ellipse(rp.x,rp.y,rp.r*1.5,rp.r*0.75,0,0,6.283);ctx.stroke();}else{ctx.beginPath();ctx.arc(rp.x,rp.y,rp.r,0,6.283);ctx.stroke();}}}"
                + "else if(M===4){for(var i=0;i<dots.length;i++){var o=dots[i];var dx=o.x-sx,dy=o.y-sy,d=Math.hypot(dx,dy);if(d<175&&d>1){var f=(175-d)/175;o.vx+=dx/d*f*2;o.vy+=dy/d*f*2;}o.vx+=(o.ox-o.x)*0.08;o.vy+=(o.oy-o.y)*0.08;o.vx*=0.82;o.vy*=0.82;o.x+=o.vx;o.y+=o.vy;var dp=Math.min(1,Math.hypot(o.x-o.ox,o.y-o.oy)/40);if(SEA==='winter')drawSnowflake(o.x,o.y,3+dp*7,t*0.01,dp>0.3?c2:c1,0.35+dp*0.65);else if(SEA==='autumn')drawMaple(o.x,o.y,4+dp*8,dp*2,1,dp>0.3?c2:c1,0.4+dp*0.6);else if(SEA==='spring')drawPetal(o.x,o.y,4+dp*7,dp*2,1,dp>0.3?c2:c1,0.4+dp*0.6);else{ctx.fillStyle='rgba('+c1[0]+','+c1[1]+','+c1[2]+','+(0.3+dp*0.7)+')';ctx.beginPath();ctx.arc(o.x,o.y,2.5+dp*4,0,6.283);ctx.fill();}}}"
                + "else if(M===5){for(var i=0;i<16;i++){var o=orbs[i];o.x+=(sx+Math.cos(t*0.02+i*1.2)*120-o.x)*0.025;o.y+=(sy+Math.sin(t*0.025+i*1.5)*90-o.y)*0.025;if(SEA==='spring')drawButterfly(o.x,o.y,10+o.sz*1.6,Math.sin(t*0.2+i),o.c,0.85);else if(SEA==='summer'){glow(o.x,o.y,22,[254,240,138],0.4);ctx.fillStyle='#fef9c3';ctx.beginPath();ctx.arc(o.x,o.y,3.2,0,6.283);ctx.fill();}else if(SEA==='autumn')drawMaple(o.x,o.y,11+o.sz*1.4,t*0.04+i,Math.sin(t*0.05+i),o.c,0.82);else drawSnowflake(o.x,o.y,10+o.sz*1.4,t*0.03+i,o.c,0.80);}}"
                + "else if(M===6){glow(sx,sy,110,c1,0.38);for(var i=0;i<orbs.length;i++){var o=orbs[i];o.a+=o.sp;var ox=sx+Math.cos(o.a)*o.rad,oy=sy+Math.sin(o.a)*o.rad*0.75;if(SEA==='winter')drawSnowflake(ox,oy,o.sz*2.2,o.a,o.c,0.82);else if(SEA==='autumn')drawMaple(ox,oy,o.sz*2.2,o.a,Math.sin(o.a*2),o.c,0.85);else if(SEA==='spring')drawPetal(ox,oy,o.sz*2.1,o.a,1,o.c,0.85);else{ctx.strokeStyle='rgba('+o.c[0]+','+o.c[1]+','+o.c[2]+',0.75)';ctx.lineWidth=1.8;ctx.beginPath();ctx.arc(ox,oy,o.sz*2.2,0,6.283);ctx.stroke();}}}"
                + "else if(M===7){if(!active&&t%4===0)sparks.push({x:sx,y:sy,vx:(Math.random()-0.5)*3.4,vy:(Math.random()-0.5)*3.4,life:1,r:3.2,c:c2});for(var sp=sparks.length-1;sp>=0;sp--){var q=sparks[sp];q.x+=q.vx;q.y+=q.vy;q.vy+=0.05;q.life-=0.022;if(q.life<=0){sparks.splice(sp,1);continue;}if(SEA==='winter')drawSnowflake(q.x,q.y,q.r*2.4*q.life,t*0.05,q.c,q.life);else if(SEA==='autumn')drawMaple(q.x,q.y,q.r*2.6*q.life,t*0.06,1,q.c,q.life);else if(SEA==='spring')drawPetal(q.x,q.y,q.r*2.5*q.life,t*0.05,1,q.c,q.life);else{ctx.fillStyle='rgba('+q.c[0]+','+q.c[1]+','+q.c[2]+','+q.life+')';ctx.beginPath();ctx.arc(q.x,q.y,q.r*q.life,0,6.283);ctx.fill();}}}"
                + "else if(M===8){var ox=(sx-W*0.5)*0.11,oy=(sy-H*0.5)*0.11;for(var i=0;i<orbs.length;i++){var o=orbs[i];var px=(o.x-ox*o.z+W*2)%W,py=(o.y-oy*o.z+H*2)%H;if(SEA==='autumn')drawMaple(px,py,o.sz*5*o.z,t*0.01+i,Math.sin(t*0.02+i),o.c,0.55);else if(SEA==='winter')drawSnowflake(px,py,o.sz*5*o.z,t*0.01+i,o.c,0.55);else if(SEA==='spring')drawPetal(px,py,o.sz*4.5*o.z,t*0.015+i,1,o.c,0.55);else glow(px,py,o.sz*13*o.z,o.c,0.35);}glow(sx,sy,240,c2,0.22);}"
                + "else{var st=56;for(var x=28;x<W;x+=st)for(var y=28;y<H;y+=st){var d=Math.hypot(x-sx,y-sy);var f=Math.max(0,1-d/240);ctx.strokeStyle='rgba('+(f>0.4?c2[0]:c1[0])+','+(f>0.4?c2[1]:c1[1])+','+(f>0.4?c2[2]:c1[2])+','+(0.16+f*0.72)+')';ctx.lineWidth=1.6;ctx.beginPath();ctx.arc(x,y,3+f*14,0,6.283);ctx.stroke();}}"
                + "}"
                + "function tick(){if(t%15===0)rsz(false);t++;"
                + "if(KIND==='cursor'&&!active){mx=W*0.5+Math.sin(t*0.015)*W*0.24;my=H*0.5+Math.cos(t*0.02)*H*0.18;}"
                + "sx+=(mx-sx)*0.16;sy+=(my-sy)*0.16;"
                + "bgGrad();"
                + "drawAmbientBokeh();"
                + "if(KIND==='cursor')curDraw();else if(SEA==='winter')liveWinter();else if(SEA==='spring')liveSpring();else if(SEA==='summer')liveSummer();else liveAutumn();"
                + "requestAnimationFrame(tick);}"
                + "tick();"
                + "})();";
        }

        public static string RenderSeasonTabsHtml(string bgStyle, string currentSeasonId)
        {
            string activeSeason = (bgStyle == "season" && IsValid(currentSeasonId)) ? GetSeasonOf(currentSeasonId) : "winter";
            string[] keys = { "winter", "spring", "summer", "autumn" };
            string[] names = { "Зима", "Весна", "Лето", "Осень" };
            StringBuilder sb = new StringBuilder();
            sb.Append("<div class=\"sea-tabs\">");
            for (int i = 0; i < 4; i++)
            {
                sb.Append("<button type=\"button\" class=\"sea-tab").Append(activeSeason == keys[i] ? " active" : "")
                  .Append("\" data-sea=\"").Append(keys[i]).Append("\" onclick=\"showSeaTab('").Append(keys[i]).Append("')\">")
                  .Append(names[i]).Append("</button>");
            }
            sb.Append("</div>");
            for (int i = 0; i < 4; i++)
            {
                string sk = keys[i];
                sb.Append("<div class=\"sea-pane").Append(activeSeason == sk ? " active" : "").Append("\" id=\"sea-").Append(sk).Append("\">");
                AppendGroup(sb, sk, "static", "Обычные (10)", bgStyle, currentSeasonId);
                AppendGroup(sb, sk, "live", "Живые (10)", bgStyle, currentSeasonId);
                AppendGroup(sb, sk, "cursor", "Интерактивные (10)", bgStyle, currentSeasonId);
                sb.Append("</div>");
            }
            return sb.ToString();
        }

        private static void AppendGroup(StringBuilder sb, string season, string kind, string label, string bgStyle, string curId)
        {
            sb.Append("<div class=\"sea-sub\">").Append(label).Append("</div><div class=\"wp-grid\">");
            for (int i = 0; i < All.Count; i++)
            {
                SeasonWpItem it = All[i];
                if (it.Season != season || it.Kind != kind) continue;
                bool active = (bgStyle == "season" && string.Equals(curId, it.Id, StringComparison.OrdinalIgnoreCase));
                sb.Append("<button type=\"button\" class=\"wp-btn").Append(active ? " active" : "")
                  .Append("\" onclick=\"setOpt('season_wallpaper','").Append(it.Id).Append("')\">")
                  .Append("<span class=\"wp-dot\" style=\"background:").Append(it.Swatch).Append("\"></span>")
                  .Append("<span>").Append(it.Title).Append("</span></button>");
            }
            sb.Append("</div>");
        }
    }
}
