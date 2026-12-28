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

            // ── ЗИМА (10 обычных / 10 живых / 10 интерактивных) ──
            string[] wSt = { "Метель", "Полярная ночь", "Морозный рассвет", "Ледяной кристалл", "Снежный лес", "Северное стекло", "Сугробы", "Зимний закат", "Иней", "Арктика" };
            string[] wLv = { "Снегопад", "Буран", "Аврора", "Ледопад", "Мерцающий иней", "Снежный туман", "Зимние звёзды", "Кристаллы", "Лунный снег", "Ледяной поток" };
            string[] wCr = { "Морозный фонарь", "Разлёт снежинок", "Снежный след", "Ледяная рябь", "Кристальная сетка", "Зимний ветер", "Снежный магнит", "Морозные искры", "Полярный шлейф", "Ледяная линза" };
            string[,] wPal = {
                { "#091529", "#1E3A5F", "#7DD3FC", "#E0F2FE" },
                { "#040A18", "#0F2442", "#38BDF8", "#818CF8" },
                { "#111827", "#3B3B6D", "#F9A8D4", "#93C5FD" },
                { "#061E2B", "#0E4A5E", "#67E8F9", "#CFFAFE" },
                { "#081C24", "#173D4A", "#99F6E4", "#E2E8F0" },
                { "#0D172A", "#243B55", "#60A5FA", "#A5F3FC" },
                { "#162033", "#2E4057", "#CBD5E1", "#F8FAFC" },
                { "#12132A", "#2E2759", "#C4B5FD", "#60A5FA" },
                { "#0A192F", "#1B3B5A", "#BAE6FD", "#7DD3FC" },
                { "#031320", "#0C4A6E", "#22D3EE", "#BAE6FD" }
            };
            AddSeason(list, "winter", "win", wSt, wLv, wCr, wPal);

            // ── ВЕСНА (10 обычных / 10 живых / 10 интерактивных) ──
            string[] pSt = { "Сакура", "Утренняя роса", "Сирень", "Весенний луг", "Нежный рассвет", "Цветущий сад", "Первоцвет", "Тёплый дождь", "Облачный день", "Мята" };
            string[] pLv = { "Лепестки сакуры", "Весенний дождь", "Пыльца", "Свежие волны", "Солнечные зайчики", "Семена ветра", "Весеннее небо", "Капли росы", "Бабочки света", "Мягкое боке" };
            string[] pCr = { "Сакура от мыши", "Капли от курсора", "Цветочный шлейф", "Луговой магнит", "Весенняя линза", "Лепестки-вихрь", "Тёплый фонарь", "Круги на воде", "Светлячки луга", "Нежная призма" };
            string[,] pPal = {
                { "#241128", "#4A1F3D", "#F472B6", "#FBCFE8" },
                { "#0B2420", "#1A4D43", "#6EE7B7", "#A7F3D0" },
                { "#1C1430", "#3B2660", "#C084FC", "#F0ABFC" },
                { "#0D2618", "#1F4E2E", "#86EFAC", "#BEF264" },
                { "#291829", "#5C2D42", "#FDBA74", "#F9A8D4" },
                { "#1B2620", "#354F3C", "#F9A8D4", "#86EFAC" },
                { "#13222A", "#234942", "#A3E635", "#67E8F9" },
                { "#12212E", "#223E52", "#93C5FD", "#6EE7B7" },
                { "#1A2234", "#334766", "#E2E8F0", "#93C5FD" },
                { "#072622", "#0E4F46", "#2DD4BF", "#99F6E4" }
            };
            AddSeason(list, "spring", "spr", pSt, pLv, pCr, pPal);

            // ── ЛЕТО (10 обычных / 10 живых / 10 интерактивных) ──
            string[] sSt = { "Пляж", "Тропики", "Золотой час", "Лазурный берег", "Летний закат", "Манго", "Мятный бриз", "Ночной костёр", "Арбуз", "Небесная синь" };
            string[] sLv = { "Морские волны", "Светлячки", "Солнечные лучи", "Искры костра", "Летние облака", "Звездопад", "Мыльные пузыри", "Тропический бриз", "Пыльца лета", "Радужные блики" };
            string[] sCr = { "Солнечный фонарь", "Волны от мыши", "Огненные искры", "Пляжные пузыри", "Магнит светлячков", "Водная рябь", "Звёздный след", "Тропический вихрь", "Радужный шлейф", "Жаркая сетка" };
            string[,] sPal = {
                { "#0C2D48", "#1B6B93", "#FCD34D", "#38BDF8" },
                { "#052E2B", "#0D5C54", "#2DD4BF", "#FBBF24" },
                { "#2C1608", "#78350F", "#FBBF24", "#FB923C" },
                { "#062A4A", "#0284C7", "#7DD3FC", "#FEF08A" },
                { "#2A0F28", "#9A3412", "#FB7185", "#FBBF24" },
                { "#2E1506", "#92400E", "#F59E0B", "#FDE047" },
                { "#07303B", "#0E7490", "#5EEAD4", "#A7F3D0" },
                { "#1C0D0A", "#5C1F14", "#FB923C", "#FDE047" },
                { "#14291A", "#4C1327", "#FB7185", "#4ADE80" },
                { "#0A2540", "#1D4ED8", "#60A5FA", "#FDE68A" }
            };
            AddSeason(list, "summer", "sum", sSt, sLv, sCr, sPal);

            // ── ОСЕНЬ (10 обычных / 10 живых / 10 интерактивных) ──
            string[] aSt = { "Кленовый лес", "Тыква", "Янтарь", "Осенний закат", "Бордо", "Туманный парк", "Золотой лист", "Кофе с корицей", "Багровый вечер", "Поздний октябрь" };
            string[] aLv = { "Листопад", "Осенний дождь", "Тёплый туман", "Летающие угли", "Ветреные листья", "Янтарные блики", "Золотые искры", "Ночной ветер", "Кленовые тени", "Костровая дымка" };
            string[] aCr = { "Разлёт листьев", "Осенний фонарь", "Листопад-магнит", "Янтарный след", "Дождевые круги", "Искры угля", "Вихрь листвы", "Тёплая линза", "Сетка заката", "Золотой компас" };
            string[,] aPal = {
                { "#1F100C", "#542214", "#EA580C", "#FBBF24" },
                { "#241206", "#662C08", "#F97316", "#FDBA74" },
                { "#1C1408", "#4D330C", "#F59E0B", "#FDE68A" },
                { "#230E14", "#6B1D1D", "#F43F5E", "#FB923C" },
                { "#1F0A10", "#4F1222", "#E11D48", "#F59E0B" },
                { "#181512", "#3B3129", "#D97706", "#D6D3D1" },
                { "#1E1608", "#573B0B", "#EAB308", "#F97316" },
                { "#1C120D", "#45291B", "#D97706", "#FDE68A" },
                { "#1A0A0D", "#5E161E", "#DC2626", "#F97316" },
                { "#141117", "#382520", "#B45309", "#A8A29E" }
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

        public static string GetStaticCss(string id, bool dark)
        {
            SeasonWpItem it = Get(id);
            if (it == null) return "background-image:none";
            string c1 = it.Col1, c2 = it.Col2, bt = it.BgTop, bb = it.BgBot;
            int m = it.Mode;
            string baseGrad = dark
                ? ("linear-gradient(180deg," + bt + " 0%," + bb + " 100%)")
                : ("linear-gradient(180deg,color-mix(in srgb," + c2 + " 26%,#ffffff) 0%,color-mix(in srgb," + c1 + " 24%,#f8fafc) 100%)");
            string a1 = dark ? "42%" : "24%";
            string a2 = dark ? "32%" : "19%";
            if (m == 0) return "background-image:radial-gradient(circle at 20% 24%,color-mix(in srgb," + c1 + " " + a1 + ",transparent),transparent 46%),radial-gradient(circle at 82% 76%,color-mix(in srgb," + c2 + " " + a2 + ",transparent),transparent 50%)," + baseGrad;
            if (m == 1) return "background-image:radial-gradient(ellipse 78% 42% at 50% -4%,color-mix(in srgb," + c1 + " " + a1 + ",transparent),transparent 68%),radial-gradient(ellipse 60% 35% at 85% 92%,color-mix(in srgb," + c2 + " " + a2 + ",transparent),transparent 58%)," + baseGrad;
            if (m == 2) return "background-image:linear-gradient(135deg,color-mix(in srgb," + c1 + " " + a1 + ",transparent) 0%,transparent 44%,color-mix(in srgb," + c2 + " " + a2 + ",transparent) 100%)," + baseGrad;
            if (m == 3) return "background-image:radial-gradient(circle at 78% 22%,rgba(255,255,255," + (dark ? "0.24" : "0.55") + ") 0px,color-mix(in srgb," + c2 + " " + a2 + ",transparent) 90px,transparent 240px),radial-gradient(rgba(255,255,255," + (dark ? "0.18" : "0.42") + ") 1.3px,transparent 1.3px)," + baseGrad + ";background-size:100% 100%,28px 28px,100% 100%";
            if (m == 4) return "background-image:repeating-radial-gradient(circle at 50% 108%,transparent 0,transparent 30px,color-mix(in srgb," + c1 + " 18%,transparent) 31px,transparent 33px)," + baseGrad;
            if (m == 5) return "background-image:radial-gradient(at 0% 0%,color-mix(in srgb," + c1 + " " + a1 + ",transparent) 0px,transparent 48%),radial-gradient(at 100% 0%,color-mix(in srgb," + c2 + " " + a2 + ",transparent) 0px,transparent 45%),radial-gradient(at 100% 100%,color-mix(in srgb," + c1 + " " + a2 + ",transparent) 0px,transparent 48%),radial-gradient(at 0% 100%,color-mix(in srgb," + c2 + " " + a1 + ",transparent) 0px,transparent 48%)," + baseGrad;
            if (m == 6) return "background-image:linear-gradient(rgba(255,255,255," + (dark ? "0.065" : "0.24") + ") 1px,transparent 1px),linear-gradient(90deg,rgba(255,255,255," + (dark ? "0.065" : "0.24") + ") 1px,transparent 1px),radial-gradient(circle at 50% 30%,color-mix(in srgb," + c1 + " " + a2 + ",transparent),transparent 58%)," + baseGrad + ";background-size:34px 34px,34px 34px,100% 100%,100% 100%";
            if (m == 7) return "background-image:radial-gradient(circle at 50% 76%,color-mix(in srgb," + c2 + " 56%,transparent) 0%,color-mix(in srgb," + c1 + " 38%,transparent) 20%,transparent 52%),linear-gradient(180deg,transparent 0%,color-mix(in srgb," + bb + " 45%,transparent) 100%)," + baseGrad;
            if (m == 8) return "background-image:repeating-linear-gradient(-45deg,transparent 0,transparent 20px,color-mix(in srgb," + c1 + " 12%,transparent) 20px,color-mix(in srgb," + c1 + " 12%,transparent) 34px),radial-gradient(circle at 75% 25%,color-mix(in srgb," + c2 + " " + a2 + ",transparent),transparent 52%)," + baseGrad;
            return "background-image:linear-gradient(30deg,color-mix(in srgb," + c1 + " 10%,transparent) 12%,transparent 12.5%,transparent 87%,color-mix(in srgb," + c1 + " 10%,transparent) 87.5%),linear-gradient(150deg,color-mix(in srgb," + c1 + " 10%,transparent) 12%,transparent 12.5%,transparent 87%,color-mix(in srgb," + c1 + " 10%,transparent) 87.5%)," + baseGrad + ";background-size:44px 76px,44px 76px,100% 100%";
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
                + "var items=[],stars=[],meteors=[],bokeh=[],orbs=[],dots=[],trail=[],ripples=[],sparks=[];"
                + "function init(){"
                + "items=[];var cnt=(SEA==='winter'?110:(SEA==='autumn'?48:(SEA==='spring'?54:62)));"
                + "for(var i=0;i<cnt;i++)items.push({x:Math.random()*W,y:Math.random()*H,ox:0,oy:0,r:(SEA==='autumn'?7:SEA==='spring'?5:2.2)+Math.random()*(SEA==='autumn'?8:SEA==='spring'?6:3.5),vx:(Math.random()-0.5)*0.7+(SEA==='autumn'?0.4:0),vy:0.45+Math.random()*1.4,a:Math.random()*6.283,va:(Math.random()-0.5)*0.05,sw:Math.random()*6.283,al:0.35+Math.random()*0.6,c:i%2?c2:c1});"
                + "stars=[];for(var s=0;s<95;s++)stars.push({x:Math.random()*W,y:Math.random()*H*0.85,r:0.7+Math.random()*1.9,p:Math.random()*6.283,sp:0.015+Math.random()*0.035,vx:(Math.random()-0.5)*0.45,vy:(Math.random()-0.5)*0.45});"
                + "meteors=[];for(var me=0;me<6;me++)meteors.push({x:Math.random()*W*1.3,y:-Math.random()*H*0.6,l:75+Math.random()*110,s:6.5+Math.random()*5.5});"
                + "bokeh=[];for(var b=0;b<22;b++)bokeh.push({x:Math.random()*W,y:Math.random()*H,r:28+Math.random()*68,vx:(Math.random()-0.5)*0.35,vy:(Math.random()-0.5)*0.28,a:0.08+Math.random()*0.14,c:b%2?c2:c1});"
                + "orbs=[];for(var o=0;o<18;o++)orbs.push({a:Math.random()*6.283,rad:50+Math.random()*170,sp:0.012+Math.random()*0.024,sz:2.6+Math.random()*4.2,z:0.25+Math.random()*0.85,x:Math.random()*W,y:Math.random()*H,c:o%2?c2:c1});"
                + "dots=[];var st=44;for(var x=22;x<W;x+=st)for(var y=22;y<H;y+=st)dots.push({ox:x,oy:y,x:x,y:y,vx:0,vy:0});"
                + "}"
                + "function rsz(f){var s=getSz(),nd=Math.min(window.devicePixelRatio||1,2);if(!f&&Math.abs(s.w-W)<2&&Math.abs(s.h-H)<2&&nd===DPR)return;var ri=ready&&(Math.abs(s.w-W)>16||Math.abs(s.h-H)>16);W=s.w;H=s.h;DPR=nd;cv.width=Math.round(W*DPR);cv.height=Math.round(H*DPR);ctx.setTransform(DPR,0,0,DPR,0,0);if(!active){mx=sx=pmx=W*0.5;my=sy=pmy=H*0.5;}if(ri)init();}"
                + "window.addEventListener('resize',function(){rsz(false);});window.addEventListener('load',function(){rsz(false);});"
                + "if(window.ResizeObserver){try{new ResizeObserver(function(){rsz(false);}).observe(cv.parentNode||document.documentElement);}catch(e){}}"
                + "rsz(true);init();ready=true;"
                + "if(KIND==='cursor'){"
                + "document.addEventListener('mousemove',function(e){var r=cv.getBoundingClientRect();var nx=e.clientX-r.left,ny=e.clientY-r.top;if(nx<-80||ny<-80||nx>W+80||ny>H+80)return;active=true;pmx=mx;pmy=my;mx=nx;my=ny;var dx=mx-pmx,dy=my-pmy;"
                + "if(M===2){trail.push({x:mx,y:my,life:1});if(trail.length>38)trail.shift();}"
                + "if(M===3&&Math.hypot(dx,dy)>3&&ripples.length<26)ripples.push({x:mx,y:my,r:8,a:0.78});"
                + "if(M===7&&sparks.length<120){var sc=Math.min(5,1+Math.floor(Math.hypot(dx,dy)/7));for(var k=0;k<sc;k++)sparks.push({x:mx,y:my,vx:(Math.random()-0.5)*4.6+dx*0.16,vy:(Math.random()-0.5)*4.6+dy*0.16,life:1,r:2+Math.random()*3,c:k%2?c2:c1});}"
                + "});"
                + "document.addEventListener('mousedown',function(e){var r=cv.getBoundingClientRect();var x=e.clientX-r.left,y=e.clientY-r.top;ripples.push({x:x,y:y,r:10,a:0.9});for(var k=0;k<12&&sparks.length<130;k++){var an=Math.random()*6.283,sp=1.8+Math.random()*4.2;sparks.push({x:x,y:y,vx:Math.cos(an)*sp,vy:Math.sin(an)*sp,life:1,r:2.2+Math.random()*2.5,c:k%2?c2:c1});}});"
                + "}"
                + "function bgGrad(){var g=ctx.createLinearGradient(0,0,0,H);if(DARK){g.addColorStop(0,BT);g.addColorStop(1,BB);}else{ctx.fillStyle='#F6F9FC';ctx.fillRect(0,0,W,H);g.addColorStop(0,'rgba('+c2[0]+','+c2[1]+','+c2[2]+',0.24)');g.addColorStop(1,'rgba('+c1[0]+','+c1[1]+','+c1[2]+',0.19)');}ctx.fillStyle=g;ctx.fillRect(0,0,W,H);}"
                + "function glow(px,py,rad,rgb,al){var g=ctx.createRadialGradient(px,py,0,px,py,rad);g.addColorStop(0,'rgba('+rgb[0]+','+rgb[1]+','+rgb[2]+','+al+')');g.addColorStop(1,'transparent');ctx.fillStyle=g;ctx.fillRect(0,0,W,H);}"
                + "function drawSeasonShape(p,big){ctx.save();ctx.translate(p.x,p.y);ctx.rotate(p.a);ctx.globalAlpha=p.al;var r=big?p.r*2.1:p.r;ctx.fillStyle='rgb('+p.c[0]+','+p.c[1]+','+p.c[2]+')';ctx.strokeStyle='rgb('+p.c[0]+','+p.c[1]+','+p.c[2]+')';"
                + "if(SEA==='winter'){if(big){ctx.lineWidth=1.5;for(var k=0;k<6;k++){ctx.beginPath();ctx.moveTo(0,0);ctx.lineTo(0,-r);ctx.stroke();ctx.beginPath();ctx.moveTo(0,-r*0.6);ctx.lineTo(r*0.28,-r*0.82);ctx.moveTo(0,-r*0.6);ctx.lineTo(-r*0.28,-r*0.82);ctx.stroke();ctx.rotate(Math.PI/3);}}else{ctx.beginPath();ctx.arc(0,0,r,0,6.283);ctx.fill();}}"
                + "else if(SEA==='spring'){if(big){for(var k=0;k<5;k++){ctx.beginPath();ctx.ellipse(0,-r*0.52,r*0.32,r*0.56,0,0,6.283);ctx.fill();ctx.rotate(1.2566);}ctx.fillStyle='#FEF08A';ctx.beginPath();ctx.arc(0,0,r*0.22,0,6.283);ctx.fill();}else{ctx.beginPath();ctx.ellipse(0,0,r,r*0.56,0,0,6.283);ctx.fill();}}"
                + "else if(SEA==='autumn'){ctx.beginPath();ctx.moveTo(0,-r);ctx.quadraticCurveTo(r*0.95,-r*0.2,r*0.35,r*0.4);ctx.lineTo(0,r);ctx.lineTo(-r*0.35,r*0.4);ctx.quadraticCurveTo(-r*0.95,-r*0.2,0,-r);ctx.fill();if(big){ctx.strokeStyle='rgba(255,255,255,0.28)';ctx.lineWidth=1;ctx.beginPath();ctx.moveTo(0,-r*0.85);ctx.lineTo(0,r*1.15);ctx.stroke();}}"
                + "else{if(big){ctx.lineWidth=1.8;ctx.beginPath();ctx.arc(0,0,r*0.55,0,6.283);ctx.fill();for(var k=0;k<8;k++){ctx.beginPath();ctx.moveTo(0,-r*0.75);ctx.lineTo(0,-r*1.08);ctx.stroke();ctx.rotate(Math.PI/4);}}else{ctx.beginPath();ctx.arc(0,0,r*(0.6+0.4*Math.sin(t*0.06+p.sw)),0,6.283);ctx.fill();}}"
                + "ctx.restore();}"
                + "function liveDraw(){"
                + "if(M===0){glow(W*0.5,H*0.28,Math.max(W,H)*0.55,c1,0.24);for(var i=0;i<items.length;i++){var p=items[i];p.sw+=0.025;if(SEA==='summer')p.y-=p.vy*0.5;else p.y+=p.vy*0.9;p.x+=Math.sin(p.sw)*0.65;p.a+=p.va;if(p.y>H+18){p.y=-18;p.x=Math.random()*W;}if(p.y<-18){p.y=H+18;p.x=Math.random()*W;}drawSeasonShape(p,false);}}"
                + "else if(M===1){glow(W*0.75,H*0.2,Math.max(W,H)*0.5,c2,0.20);ctx.lineCap='round';for(var i=0;i<items.length;i++){var p=items[i];var sp=SEA==='spring'||SEA==='winter'?7.5:5.5;p.y+=sp*(0.7+p.al*0.6);p.x-=sp*0.32;if(p.y>H+30||p.x<-30){p.y=-24;p.x=Math.random()*(W+260);}ctx.strokeStyle='rgba('+p.c[0]+','+p.c[1]+','+p.c[2]+','+(p.al*0.65)+')';ctx.lineWidth=SEA==='autumn'?2.4:1.6;ctx.beginPath();ctx.moveTo(p.x,p.y);ctx.lineTo(p.x-9,p.y+26);ctx.stroke();}}"
                + "else if(M===2){for(var b=0;b<4;b++){var by=H*(0.24+b*0.14);var g=ctx.createLinearGradient(0,by-70,0,by+70);var cc=b%2?c2:c1;g.addColorStop(0,'transparent');g.addColorStop(0.5,'rgba('+cc[0]+','+cc[1]+','+cc[2]+','+(DARK?'0.32':'0.20')+')');g.addColorStop(1,'transparent');ctx.fillStyle=g;ctx.beginPath();ctx.moveTo(0,H);for(var x=0;x<=W;x+=28){ctx.lineTo(x,by+Math.sin(x*0.0045+t*0.018+b*1.4)*48+Math.cos(x*0.002+t*0.012)*24);}ctx.lineTo(W,H);ctx.closePath();ctx.fill();}}"
                + "else if(M===3){glow(W*0.78,H*0.22,Math.min(W,H)*0.22,c2,0.52);ctx.fillStyle='rgba(255,255,255,'+(DARK?'0.88':'0.68')+')';ctx.beginPath();ctx.arc(W*0.78,H*0.22,Math.min(W,H)*0.068,0,6.283);ctx.fill();for(var i=0;i<stars.length;i++){var st=stars[i];var al=0.25+0.75*(0.5+0.5*Math.sin(t*st.sp+st.p));ctx.fillStyle='rgba(255,255,255,'+(al*(DARK?0.9:0.5))+')';ctx.beginPath();ctx.arc(st.x,st.y,st.r,0,6.283);ctx.fill();}for(var m=0;m<meteors.length;m++){var mt=meteors[m];mt.x-=mt.s;mt.y+=mt.s*0.62;if(mt.y>H+40||mt.x<-mt.l){mt.x=Math.random()*W*1.3+W*0.2;mt.y=-Math.random()*H*0.5;}var mg=ctx.createLinearGradient(mt.x,mt.y,mt.x+mt.l,mt.y-mt.l*0.62);mg.addColorStop(0,'rgba('+c2[0]+','+c2[1]+','+c2[2]+',0.9)');mg.addColorStop(1,'transparent');ctx.strokeStyle=mg;ctx.lineWidth=2.2;ctx.beginPath();ctx.moveTo(mt.x,mt.y);ctx.lineTo(mt.x+mt.l,mt.y-mt.l*0.62);ctx.stroke();}}"
                + "else if(M===4){glow(W*0.5,H*0.5,Math.max(W,H)*0.55,c1,0.18);for(var i=0;i<Math.min(26,items.length);i++){var p=items[i];p.sw+=0.018;p.y+=p.vy*0.48;p.x+=Math.sin(p.sw)*0.5;p.a+=p.va*0.6;if(p.y>H+40){p.y=-40;p.x=Math.random()*W;}drawSeasonShape(p,true);}}"
                + "else if(M===5){var mx0=W*0.5,my0=H*0.52;glow(mx0,my0,Math.min(W,H)*0.38,c2,0.45);for(var l=0;l<3;l++){var baseY=H*(0.62+l*0.11);ctx.fillStyle='rgba('+Math.round(c1[0]*(0.35-l*0.09))+','+Math.round(c1[1]*(0.35-l*0.09))+','+Math.round(c1[2]*(0.35-l*0.09))+','+(DARK?0.85:0.45)+')';ctx.beginPath();ctx.moveTo(0,H);for(var x=0;x<=W;x+=24){ctx.lineTo(x,baseY+Math.sin(x*0.005+t*0.006*(l+1)+l*2.1)*(28+l*10)+Math.cos(x*0.011+l)*14);}ctx.lineTo(W,H);ctx.closePath();ctx.fill();}}"
                + "else if(M===6){for(var i=0;i<bokeh.length;i++){var b=bokeh[i];b.x+=b.vx;b.y+=b.vy;if(b.x<-b.r||b.x>W+b.r)b.vx*=-1;if(b.y<-b.r||b.y>H+b.r)b.vy*=-1;var g=ctx.createRadialGradient(b.x,b.y,0,b.x,b.y,b.r);g.addColorStop(0,'rgba('+b.c[0]+','+b.c[1]+','+b.c[2]+','+(b.a*(DARK?1.6:1.0))+')');g.addColorStop(0.75,'rgba('+b.c[0]+','+b.c[1]+','+b.c[2]+','+(b.a*0.35)+')');g.addColorStop(1,'transparent');ctx.fillStyle=g;ctx.beginPath();ctx.arc(b.x,b.y,b.r,0,6.283);ctx.fill();}}"
                + "else if(M===7){if(t%26===0&&ripples.length<18)ripples.push({x:Math.random()*W,y:Math.random()*H,r:6,a:0.65});for(var r=ripples.length-1;r>=0;r--){var rp=ripples[r];rp.r+=1.7;rp.a-=0.007;if(rp.a<=0){ripples.splice(r,1);continue;}ctx.strokeStyle='rgba('+(r%2?c2[0]:c1[0])+','+(r%2?c2[1]:c1[1])+','+(r%2?c2[2]:c1[2])+','+rp.a+')';ctx.lineWidth=2;ctx.beginPath();ctx.arc(rp.x,rp.y,rp.r,0,6.283);ctx.stroke();}}"
                + "else if(M===8){var hy=H*0.58;var sg=ctx.createRadialGradient(W*0.5,hy,10,W*0.5,hy,Math.min(W,H)*0.32);sg.addColorStop(0,'rgba('+c2[0]+','+c2[1]+','+c2[2]+',0.72)');sg.addColorStop(1,'transparent');ctx.fillStyle=sg;ctx.beginPath();ctx.arc(W*0.5,hy,Math.min(W,H)*0.32,Math.PI,0);ctx.fill();ctx.strokeStyle='rgba('+c1[0]+','+c1[1]+','+c1[2]+',0.32)';ctx.lineWidth=1.2;for(var k=-10;k<=10;k++){ctx.beginPath();ctx.moveTo(W*0.5+k*26,hy);ctx.lineTo(W*0.5+k*180,H);ctx.stroke();}var off=(t*0.014)%1;for(var rw=0;rw<11;rw++){var f=(rw+off)/11;var yy=hy+f*f*(H-hy);ctx.beginPath();ctx.moveTo(0,yy);ctx.lineTo(W,yy);ctx.stroke();}}"
                + "else{for(var rv=0;rv<5;rv++){ctx.strokeStyle='rgba('+(rv%2?c2[0]:c1[0])+','+(rv%2?c2[1]:c1[1])+','+(rv%2?c2[2]:c1[2])+',0.36)';ctx.lineWidth=2.6;ctx.beginPath();for(var x=0;x<=W;x+=18){var y=H*0.5+Math.sin(x*0.005+t*0.022+rv*1.1)*H*0.22+Math.cos(x*0.009-t*0.016+rv)*36;if(x===0)ctx.moveTo(x,y);else ctx.lineTo(x,y);}ctx.stroke();}for(var i=0;i<22;i++){var p=items[i];p.x+=p.vx*1.4;p.y+=Math.sin(t*0.03+i)*0.9;if(p.x>W+12)p.x=-12;if(p.x<-12)p.x=W+12;drawSeasonShape(p,false);}}"
                + "}"
                + "function curDraw(){"
                + "if(M===0){var st=38;for(var x=19;x<W;x+=st)for(var y=19;y<H;y+=st){var d=Math.hypot(x-sx,y-sy);if(d<250){var f=1-d/250;ctx.fillStyle='rgba('+c1[0]+','+c1[1]+','+c1[2]+','+(0.12+f*0.76)+')';ctx.beginPath();ctx.arc(x,y,1.6+f*3.0,0,6.283);ctx.fill();}else{ctx.fillStyle=DARK?'rgba(255,255,255,0.05)':'rgba(15,23,42,0.06)';ctx.fillRect(x-1,y-1,2,2);}}glow(sx,sy,260,c2,DARK?0.26:0.16);}"
                + "else if(M===1){for(var i=0;i<items.length;i++){var p=items[i];p.y+=p.vy*0.6;p.x+=Math.sin(t*0.02+p.sw)*0.4;var dx=p.x-sx,dy=p.y-sy,d=Math.hypot(dx,dy)||1;if(d<195){var f=(195-d)/195;p.x+=dx/d*f*5.5;p.y+=dy/d*f*5.5;}if(p.y>H+20){p.y=-20;p.x=Math.random()*W;}if(p.x>W+20)p.x=-20;if(p.x<-20)p.x=W+20;drawSeasonShape(p,false);}glow(sx,sy,150,c2,0.22);}"
                + "else if(M===2){for(var i=1;i<trail.length;i++){var a=trail[i-1],b=trail[i];b.life-=0.026;var al=Math.max(0,b.life);ctx.strokeStyle='rgba('+c1[0]+','+c1[1]+','+c1[2]+','+al+')';ctx.lineWidth=1+al*12;ctx.lineCap='round';ctx.beginPath();ctx.moveTo(a.x,a.y);ctx.lineTo(b.x,b.y);ctx.stroke();}trail=trail.filter(function(z){return z.life>0;});glow(sx,sy,60,c2,0.58);}"
                + "else if(M===3){if(!active&&t%36===0)ripples.push({x:sx,y:sy,r:8,a:0.7});for(var r=ripples.length-1;r>=0;r--){var rp=ripples[r];rp.r+=2.8;rp.a-=0.013;if(rp.a<=0){ripples.splice(r,1);continue;}ctx.strokeStyle='rgba('+(r%2?c2[0]:c1[0])+','+(r%2?c2[1]:c1[1])+','+(r%2?c2[2]:c1[2])+','+rp.a+')';ctx.lineWidth=2.2;ctx.beginPath();ctx.arc(rp.x,rp.y,rp.r,0,6.283);ctx.stroke();}}"
                + "else if(M===4){for(var i=0;i<dots.length;i++){var o=dots[i];var dx=o.x-sx,dy=o.y-sy,d=Math.hypot(dx,dy);if(d<165&&d>1){var f=(165-d)/165;o.vx+=dx/d*f*1.9;o.vy+=dy/d*f*1.9;}o.vx+=(o.ox-o.x)*0.08;o.vy+=(o.oy-o.y)*0.08;o.vx*=0.82;o.vy*=0.82;o.x+=o.vx;o.y+=o.vy;var dp=Math.min(1,Math.hypot(o.x-o.ox,o.y-o.oy)/40);ctx.fillStyle='rgba('+Math.round(c1[0]+(c2[0]-c1[0])*dp)+','+Math.round(c1[1]+(c2[1]-c1[1])*dp)+','+Math.round(c1[2]+(c2[2]-c1[2])*dp)+','+(0.28+dp*0.7)+')';ctx.beginPath();ctx.arc(o.x,o.y,2.2+dp*3.0,0,6.283);ctx.fill();}}"
                + "else if(M===5){for(var i=0;i<stars.length;i++){var p=stars[i];p.x+=p.vx;p.y+=p.vy;if(p.x<0||p.x>W)p.vx*=-1;if(p.y<0||p.y>H)p.vy*=-1;var d=Math.hypot(p.x-sx,p.y-sy);if(d<200){ctx.strokeStyle='rgba('+c1[0]+','+c1[1]+','+c1[2]+','+(1-d/200)*0.7+')';ctx.lineWidth=1.2;ctx.beginPath();ctx.moveTo(p.x,p.y);ctx.lineTo(sx,sy);ctx.stroke();}ctx.fillStyle='rgba('+c2[0]+','+c2[1]+','+c2[2]+',0.82)';ctx.beginPath();ctx.arc(p.x,p.y,p.r+0.8,0,6.283);ctx.fill();}}"
                + "else if(M===6){glow(sx,sy,110,c1,0.44);for(var i=0;i<orbs.length;i++){var o=orbs[i];o.a+=o.sp;var ox=sx+Math.cos(o.a)*o.rad,oy=sy+Math.sin(o.a)*o.rad*0.72;ctx.fillStyle='rgba('+o.c[0]+','+o.c[1]+','+o.c[2]+',0.85)';ctx.beginPath();ctx.arc(ox,oy,o.sz,0,6.283);ctx.fill();}}"
                + "else if(M===7){if(!active&&t%4===0)sparks.push({x:sx,y:sy,vx:(Math.random()-0.5)*3.4,vy:(Math.random()-0.5)*3.4,life:1,r:2.6,c:c2});for(var sp=sparks.length-1;sp>=0;sp--){var q=sparks[sp];q.x+=q.vx;q.y+=q.vy;q.vy+=0.05;q.life-=0.022;if(q.life<=0){sparks.splice(sp,1);continue;}ctx.fillStyle='rgba('+q.c[0]+','+q.c[1]+','+q.c[2]+','+q.life+')';ctx.beginPath();ctx.arc(q.x,q.y,q.r*q.life,0,6.283);ctx.fill();}}"
                + "else if(M===8){var ox=(sx-W*0.5)*0.09,oy=(sy-H*0.5)*0.09;for(var i=0;i<orbs.length;i++){var o=orbs[i];var px=(o.x-ox*o.z+W*2)%W,py=(o.y-oy*o.z+H*2)%H;var g=ctx.createRadialGradient(px,py,0,px,py,o.sz*14);g.addColorStop(0,'rgba('+o.c[0]+','+o.c[1]+','+o.c[2]+','+(0.22+o.z*0.2)+')');g.addColorStop(1,'transparent');ctx.fillStyle=g;ctx.beginPath();ctx.arc(px,py,o.sz*14,0,6.283);ctx.fill();}glow(sx,sy,240,c2,0.22);}"
                + "else{var st=50;for(var x=25;x<W;x+=st)for(var y=25;y<H;y+=st){var d=Math.hypot(x-sx,y-sy);var f=Math.max(0,1-d/230);ctx.strokeStyle='rgba('+(f>0.4?c2[0]:c1[0])+','+(f>0.4?c2[1]:c1[1])+','+(f>0.4?c2[2]:c1[2])+','+(0.16+f*0.72)+')';ctx.lineWidth=1.5;ctx.beginPath();ctx.arc(x,y,2.6+f*13,0,6.283);ctx.stroke();}}"
                + "}"
                + "function tick(){if(t%15===0)rsz(false);t++;"
                + "if(KIND==='cursor'&&!active){mx=W*0.5+Math.sin(t*0.015)*W*0.24;my=H*0.5+Math.cos(t*0.02)*H*0.18;}"
                + "sx+=(mx-sx)*0.16;sy+=(my-sy)*0.16;"
                + "bgGrad();"
                + "if(KIND==='cursor')curDraw();else liveDraw();"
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
