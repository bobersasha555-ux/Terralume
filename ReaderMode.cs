using System;
using System.Drawing;
using System.Text;

namespace TerraLume
{
    internal static class ReaderMode
    {
        private static string JsStr(string s)
        {
            if (s == null) return "''";
            StringBuilder sb = new StringBuilder(s.Length + 2);
            sb.Append('\'');
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '\\') sb.Append("\\\\");
                else if (c == '\'') sb.Append("\\'");
                else if (c == '\r') sb.Append("\\r");
                else if (c == '\n') sb.Append("\\n");
                else if (c == '<') sb.Append("\\u003c");
                else if (c == '>') sb.Append("\\u003e");
                else sb.Append(c);
            }
            sb.Append('\'');
            return sb.ToString();
        }

        private static string ToHex(Color c)
        {
            return "#" + c.R.ToString("x2") + c.G.ToString("x2") + c.B.ToString("x2");
        }

        public static string BuildToggleScript(bool isDark, Color accent, string fontFamily, int fontScale)
        {
            int basePx = Math.Max(15, Math.Min(24, (int)Math.Round(19.0 * Math.Max(90, Math.Min(120, fontScale)) / 100.0)));
            string acc = ToHex(accent);
            string fam = string.IsNullOrEmpty(fontFamily) ? "Segoe UI" : fontFamily;
            string initTheme = isDark ? "dark" : "light";

            return "(function(){try{" +
                "var post=function(on){try{if(window.chrome&&window.chrome.webview)window.chrome.webview.postMessage(JSON.stringify({action:'tl_reader_state',active:!!on}));}catch(e){}};" +
                "var exist=document.getElementById('tl-reader-root');" +
                "if(exist){" +
                "exist.parentNode.removeChild(exist);" +
                "var stOld=document.getElementById('tl-reader-style');if(stOld&&stOld.parentNode)stOld.parentNode.removeChild(stOld);" +
                "document.documentElement.style.overflow=window.__tlRdPrevOv||'';" +
                "if(window.__tlRdKey){document.removeEventListener('keydown',window.__tlRdKey,true);window.__tlRdKey=null;}" +
                "post(false);return 'off';" +
                "}" +
                "var acc=" + JsStr(acc) + ";" +
                "var browserFont=" + JsStr(fam) + ";" +
                "var initTheme=" + JsStr(initTheme) + ";" +
                "var initSize=" + basePx + ";" +
                "var sels=['article','main [itemprop=\"articleBody\"]','[itemprop=\"articleBody\"]','.tm-article-body','.article-body','.article__text','.article__body','.post-content','.entry-content','.story__body','#article-body','.mw-parser-output','main','[role=\"main\"]'];" +
                "var best=null,bestScore=0;" +
                "for(var i=0;i<sels.length;i++){" +
                "var nodes=document.querySelectorAll(sels[i]);" +
                "for(var j=0;j<nodes.length;j++){" +
                "var n=nodes[j];var tx=(n.innerText||'').trim();if(tx.length<200)continue;" +
                "var ps=n.querySelectorAll('p');var sc=tx.length+ps.length*140;" +
                "if(sels[i]==='article'||sels[i]==='.tm-article-body'||sels[i]==='[itemprop=\"articleBody\"]')sc*=1.35;" +
                "if(sc>bestScore){bestScore=sc;best=n;}}}" +
                "if(!best){" +
                "var blocks=document.querySelectorAll('div,section');" +
                "for(var b=0;b<blocks.length;b++){" +
                "var el=blocks[b];var pList=el.querySelectorAll(':scope>p');if(pList.length<2)continue;" +
                "var pLen=0;for(var k=0;k<pList.length;k++)pLen+=((pList[k].innerText||'').trim().length);" +
                "if(pLen>bestScore){bestScore=pLen;best=el;}}}" +
                "if(!best){best=document.body;}" +
                "var clone=best.cloneNode(true);" +
                "var junk=clone.querySelectorAll('script,style,noscript,iframe,object,embed,canvas,form,button,input,select,textarea,nav,aside,footer,.ads,.ad,.adsbygoogle,ins,[data-ad-slot],[data-ad-client],[class*=\"cookie\"],[class*=\"banner\"],[class*=\"sidebar\"],[class*=\"share\"],[class*=\"social\"],[class*=\"comment\"],[class*=\"related\"],[class*=\"recommend\"],[class*=\"popup\"],[class*=\"modal\"],[class*=\"subscribe\"],[class*=\"newsletter\"],[class*=\"promo\"],[id*=\"yandex_rtb\"],[id*=\"adfox\"]');" +
                "for(var q=0;q<junk.length;q++){var jr=junk[q];if(jr&&jr.parentNode)jr.parentNode.removeChild(jr);}" +
                "var imgs=clone.querySelectorAll('img');" +
                "for(var im=0;im<imgs.length;im++){" +
                "var ig=imgs[im];var ds=ig.getAttribute('data-src')||ig.getAttribute('data-original')||ig.getAttribute('data-lazy-src');" +
                "if(ds&&(!ig.getAttribute('src')||ig.getAttribute('src').indexOf('data:')===0))ig.setAttribute('src',ds);" +
                "var iw=parseInt(ig.getAttribute('width')||'0',10),ih=parseInt(ig.getAttribute('height')||'0',10);" +
                "if((iw>0&&iw<40)||(ih>0&&ih<40)){if(ig.parentNode)ig.parentNode.removeChild(ig);continue;}" +
                "ig.removeAttribute('style');ig.removeAttribute('width');ig.removeAttribute('height');ig.setAttribute('loading','lazy');}" +
                "var allEl=clone.querySelectorAll('*');" +
                "for(var ae=0;ae<allEl.length;ae++){" +
                "var e1=allEl[ae];e1.removeAttribute('style');e1.removeAttribute('class');e1.removeAttribute('onclick');}" +
                "var titleEl=document.querySelector('h1');" +
                "var artTitle=(titleEl&&(titleEl.innerText||'').trim())||document.title||location.hostname;" +
                "var h1InClone=clone.querySelector('h1');" +
                "if(h1InClone&&((h1InClone.innerText||'').trim()===artTitle)&&h1InClone.parentNode){h1InClone.parentNode.removeChild(h1InClone);}" +
                "var words=((clone.innerText||'').trim().split(/\\s+/).filter(Boolean).length)||0;" +
                "var mins=Math.max(1,Math.round(words/210));" +
                "var themes={" +
                "dark:{bg:'#14161b',bar:'rgba(24,27,34,0.94)',fg:'#e7ebf0',muted:'#94a0b0',border:'#2a2f3a',quote:'#1b2029',code:'#1c212b'}," +
                "light:{bg:'#f8f9fb',bar:'rgba(255,255,255,0.94)',fg:'#1d232c',muted:'#5f6b7a',border:'#dfe4ec',quote:'#eef2f7',code:'#edf1f6'}," +
                "sepia:{bg:'#f4ecd8',bar:'rgba(240,231,208,0.95)',fg:'#3b2f21',muted:'#7a6750',border:'#dfd1b0',quote:'#ebe0c6',code:'#e8dcbf'}" +
                "};" +
                "var fonts={" +
                "browser:'\"'+browserFont+'\",Segoe UI,system-ui,sans-serif'," +
                "serif:'Georgia,Cambria,\"Times New Roman\",serif'," +
                "mono:'Consolas,\"Cascadia Code\",monospace'" +
                "};" +
                "var state={theme:initTheme,size:initSize,font:'browser',width:800};" +
                "var st=document.createElement('style');st.id='tl-reader-style';" +
                "st.textContent=" +
                "'#tl-reader-root{position:fixed;inset:0;z-index:2147483646;overflow-y:auto;-webkit-font-smoothing:antialiased;transition:background .2s,color .2s;}'+" +
                "'#tl-reader-bar{position:sticky;top:0;z-index:2;display:flex;align-items:center;justify-content:center;gap:8px;flex-wrap:wrap;padding:10px 16px;backdrop-filter:blur(12px);border-bottom:1px solid var(--tl-rd-border);background:var(--tl-rd-bar);font-family:\"Segoe UI\",system-ui,sans-serif;}'+" +
                "'#tl-reader-bar button{height:30px;padding:0 11px;border-radius:8px;border:1px solid var(--tl-rd-border);background:transparent;color:var(--tl-rd-fg);font-size:12.5px;font-weight:600;cursor:pointer;transition:background .15s,border-color .15s;}'+" +
                "'#tl-reader-bar button:hover{border-color:'+acc+';}'+" +
                "'#tl-reader-bar button.active{background:'+acc+';border-color:'+acc+';color:#fff;}'+" +
                "'#tl-reader-bar .sep{width:1px;height:18px;background:var(--tl-rd-border);margin:0 2px;}'+" +
                "'#tl-reader-wrap{margin:0 auto;padding:42px 28px 96px;box-sizing:border-box;transition:max-width .2s;}'+" +
                "'#tl-reader-meta{font-size:13px;color:var(--tl-rd-muted);margin-bottom:10px;display:flex;gap:10px;flex-wrap:wrap;}'+" +
                "'#tl-reader-title{font-size:2em;line-height:1.22;font-weight:800;margin:0 0 26px;letter-spacing:-0.015em;color:var(--tl-rd-fg);}'+" +
                "'#tl-reader-body{line-height:1.72;font-size:1em;color:var(--tl-rd-fg);word-wrap:break-word;}'+" +
                "'#tl-reader-body p{margin:0 0 1.15em;}'+" +
                "'#tl-reader-body h1,#tl-reader-body h2,#tl-reader-body h3,#tl-reader-body h4{line-height:1.3;margin:1.5em 0 0.55em;font-weight:700;color:var(--tl-rd-fg);}'+" +
                "'#tl-reader-body h2{font-size:1.42em;}#tl-reader-body h3{font-size:1.2em;}'+" +
                "'#tl-reader-body a{color:'+acc+';text-decoration:underline;text-underline-offset:2px;}'+" +
                "'#tl-reader-body img{max-width:100%;height:auto;border-radius:12px;margin:1.2em auto;display:block;}'+" +
                "'#tl-reader-body figure{margin:1.3em 0;text-align:center;}#tl-reader-body figcaption{font-size:0.84em;color:var(--tl-rd-muted);margin-top:6px;}'+" +
                "'#tl-reader-body blockquote{margin:1.3em 0;padding:12px 18px;border-left:4px solid '+acc+';background:var(--tl-rd-quote);border-radius:0 10px 10px 0;}'+" +
                "'#tl-reader-body pre{padding:14px 16px;background:var(--tl-rd-code);border:1px solid var(--tl-rd-border);border-radius:10px;overflow-x:auto;font-family:Consolas,monospace;font-size:0.86em;line-height:1.5;}'+" +
                "'#tl-reader-body code{background:var(--tl-rd-code);padding:2px 6px;border-radius:5px;font-family:Consolas,monospace;font-size:0.9em;}'+" +
                "'#tl-reader-body pre code{background:transparent;padding:0;}'+" +
                "'#tl-reader-body ul,#tl-reader-body ol{padding-left:1.5em;margin:0 0 1.15em;}#tl-reader-body li{margin:0.35em 0;}'+" +
                "'#tl-reader-body table{width:100%;border-collapse:collapse;margin:1.2em 0;font-size:0.92em;}'+" +
                "'#tl-reader-body th,#tl-reader-body td{border:1px solid var(--tl-rd-border);padding:8px 10px;text-align:left;}'+" +
                "'#tl-reader-body hr{border:0;border-top:1px solid var(--tl-rd-border);margin:2em 0;}'+" +
                "'@media print{body>*:not(#tl-reader-root){display:none!important;}#tl-reader-bar{display:none!important;}#tl-reader-root{position:static!important;overflow:visible!important;background:#fff!important;color:#000!important;}}';" +
                "(document.head||document.documentElement).appendChild(st);" +
                "var root=document.createElement('div');root.id='tl-reader-root';" +
                "var bar=document.createElement('div');bar.id='tl-reader-bar';" +
                "bar.innerHTML=" +
                "'<button data-a=\"sm\">A−</button><button data-a=\"lg\">A+</button><span class=\"sep\"></span>'+" +
                "'<button data-f=\"browser\">Sans</button><button data-f=\"serif\">Serif</button><button data-f=\"mono\">Mono</button><span class=\"sep\"></span>'+" +
                "'<button data-t=\"dark\">Тёмная</button><button data-t=\"light\">Светлая</button><button data-t=\"sepia\">Сепия</button><span class=\"sep\"></span>'+" +
                "'<button data-w=\"680\">Узко</button><button data-w=\"820\">Средне</button><button data-w=\"1020\">Широко</button><span class=\"sep\"></span>'+" +
                "'<button data-a=\"print\">Печать</button><button data-a=\"close\" class=\"active\">✕ Выйти</button>';" +
                "var wrap=document.createElement('div');wrap.id='tl-reader-wrap';" +
                "var meta=document.createElement('div');meta.id='tl-reader-meta';" +
                "meta.textContent=(location.hostname||'').replace(/^www\\./,'')+'  ·  ~'+mins+' мин чтения';" +
                "var h1=document.createElement('h1');h1.id='tl-reader-title';h1.textContent=artTitle;" +
                "var body=document.createElement('div');body.id='tl-reader-body';" +
                "body.appendChild(clone);" +
                "wrap.appendChild(meta);wrap.appendChild(h1);wrap.appendChild(body);" +
                "root.appendChild(bar);root.appendChild(wrap);" +
                "var apply=function(){" +
                "var th=themes[state.theme]||themes.dark;" +
                "root.style.setProperty('--tl-rd-bg',th.bg);root.style.setProperty('--tl-rd-bar',th.bar);" +
                "root.style.setProperty('--tl-rd-fg',th.fg);root.style.setProperty('--tl-rd-muted',th.muted);" +
                "root.style.setProperty('--tl-rd-border',th.border);root.style.setProperty('--tl-rd-quote',th.quote);root.style.setProperty('--tl-rd-code',th.code);" +
                "root.style.background=th.bg;root.style.color=th.fg;" +
                "wrap.style.maxWidth=state.width+'px';" +
                "wrap.style.fontFamily=fonts[state.font]||fonts.browser;" +
                "body.style.fontSize=state.size+'px';" +
                "var tbs=bar.querySelectorAll('[data-t]');for(var i=0;i<tbs.length;i++)tbs[i].classList.toggle('active',tbs[i].getAttribute('data-t')===state.theme);" +
                "var fbs=bar.querySelectorAll('[data-f]');for(var j=0;j<fbs.length;j++)fbs[j].classList.toggle('active',fbs[j].getAttribute('data-f')===state.font);" +
                "var wbs=bar.querySelectorAll('[data-w]');for(var k=0;k<wbs.length;k++)wbs[k].classList.toggle('active',parseInt(wbs[k].getAttribute('data-w'),10)===state.width);" +
                "};" +
                "var closeReader=function(){" +
                "if(root.parentNode)root.parentNode.removeChild(root);" +
                "if(st.parentNode)st.parentNode.removeChild(st);" +
                "document.documentElement.style.overflow=window.__tlRdPrevOv||'';" +
                "if(window.__tlRdKey){document.removeEventListener('keydown',window.__tlRdKey,true);window.__tlRdKey=null;}" +
                "post(false);};" +
                "bar.addEventListener('click',function(ev){" +
                "var b=ev.target;if(!b||b.tagName!=='BUTTON')return;" +
                "var a=b.getAttribute('data-a'),t=b.getAttribute('data-t'),f=b.getAttribute('data-f'),w=b.getAttribute('data-w');" +
                "if(a==='sm'){state.size=Math.max(14,state.size-2);apply();}" +
                "else if(a==='lg'){state.size=Math.min(30,state.size+2);apply();}" +
                "else if(a==='print'){try{window.print();}catch(e){}}" +
                "else if(a==='close'){closeReader();}" +
                "else if(t){state.theme=t;apply();}" +
                "else if(f){state.font=f;apply();}" +
                "else if(w){state.width=parseInt(w,10);apply();}" +
                "});" +
                "window.__tlRdPrevOv=document.documentElement.style.overflow||'';" +
                "document.documentElement.style.overflow='hidden';" +
                "document.body.appendChild(root);" +
                "apply();" +
                "window.__tlRdKey=function(ev){if(ev.key==='Escape'){ev.stopPropagation();closeReader();}};" +
                "document.addEventListener('keydown',window.__tlRdKey,true);" +
                "post(true);return 'on';" +
                "}catch(e){return 'err';}})();";
        }
    }
}
