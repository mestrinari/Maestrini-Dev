using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
namespace MaestriniDev.Services.MusicTutor;
internal sealed record LeadTimingChange(LeadPreviewHit Hit,MusicReviewEvent Original,double Start,double End);
internal sealed record LeadTimePoint(double X,double Time);
internal sealed record LeadPreviewLane(double Left,double Top,double Width,double Height,IReadOnlyList<LeadTimePoint> Points);
internal sealed record LeadPreviewHit(string EventId, string Kind, int Page, double X, double Y, double Width, double Height, double Start, double End,LeadPreviewLane? Lane=null);
internal static partial class LeadSheetInteractivePreview
{
    // Converts only Panda's own vector drawing commands; it never parses arbitrary PDF files.
    internal static string Svg(string commands)
    {
        var result = new StringBuilder("<g transform='translate(0 842) scale(1 -1)'>");
        var saved = new Stack<(string Fill,string Stroke,string Width,int Groups)>(); var groups=0; var args = new List<string>(); var path = new StringBuilder();
        string fill = "black", stroke = "black", font = "F1", size = "9", tx = "0", ty = "0", width = "1";
        string N(int i) => args[i];
        string Color() => FormattableString.Invariant($"rgb({double.Parse(N(0),CultureInfo.InvariantCulture)*100}% {double.Parse(N(1),CultureInfo.InvariantCulture)*100}% {double.Parse(N(2),CultureInfo.InvariantCulture)*100}%)");
        foreach (Match match in Regex.Matches(commands, @"\((?:\\[\s\S]|[^\\)])*\)|/\w+|[-+]?(?:\d*\.\d+|\d+)|[A-Za-z]+"))
        {
            var t = match.Value;
            if (t[0] is '(' or '/' || double.TryParse(t, NumberStyles.Float,CultureInfo.InvariantCulture,out _)) { args.Add(t); continue; }
            switch(t)
            {
                case "q": saved.Push((fill,stroke,width,groups)); groups=0; break;
                case "Q": for(var i=0;i<groups;i++)result.Append("</g>"); var state=saved.Pop();fill=state.Fill;stroke=state.Stroke;width=state.Width;groups=state.Groups; break;
                case "cm": groups++; result.Append($"<g transform='matrix({string.Join(" ",args)})'>"); break;
                case "rg": fill=Color(); break;
                case "RG": stroke=Color(); break;
                case "w": width=N(0); break;
                case "m": path.Append($"M{N(0)} {N(1)} "); break;
                case "l": path.Append($"L{N(0)} {N(1)} "); break;
                case "c": path.Append($"C{string.Join(" ",args)} "); break;
                case "re": path.Append(FormattableString.Invariant($"M{N(0)} {N(1)} h{N(2)} v{N(3)} h{-double.Parse(N(2),CultureInfo.InvariantCulture)} Z ")); break;
                case "h": path.Append("Z "); break;
                case "f": case "S": result.Append($"<path d='{path}' fill='{(t=="f"?fill:"none")}' stroke='{(t=="S"?stroke:"none")}' stroke-width='{width}'/>"); path.Clear(); break;
                case "Tf": font=N(0); size=N(1); break;
                case "Td": tx=N(0);ty=N(1);break;
                case "Tj":
                    var text=Regex.Replace(N(0)[1..^1],@"\\([0-7]{1,3}|.)",m=>m.Groups[1].Value.All(c=>c is >= '0' and <= '7') ? ((char)Convert.ToInt32(m.Groups[1].Value,8)).ToString():m.Groups[1].Value);
                    result.Append($"<text transform='translate({tx} {ty}) scale(1 -1)' font-family='Arial,Helvetica,sans-serif' font-size='{size}' font-weight='{(font=="/F2"?"bold":"normal")}' fill='{fill}'>{WebUtility.HtmlEncode(text)}</text>");break;
            }
            args.Clear();
        }
        return result.Append("</g>").ToString();
    }
    internal static string Html(IReadOnlyList<string> pages,IReadOnlyList<LeadPreviewHit> hits,int generation, IReadOnlyDictionary<string,MusicReviewEvent>? sources = null,ReviewedLeadSheetOptions? options=null,IReadOnlyCollection<string>? selection=null)
    {
        var html=new StringBuilder("<!doctype html><meta charset='utf-8'><style>body{margin:12px;background:#333}svg{display:block;background:white;width:100%;max-width:1100px;margin:12px auto}.hit{fill:transparent;cursor:pointer;stroke:transparent}.hit.active{fill:#ffc24788;stroke:#db8b00}.lyric.active{fill:#60aaff77;stroke:#1975bc}.chord.active{fill:#55dd8888;stroke:#168844}.hit:focus{stroke:#467ed0;stroke-width:2}</style>");
        for(var p=0;p<pages.Count;p++)
        {
            html.Append("<svg viewBox='0 0 595 842' xmlns='http://www.w3.org/2000/svg'>").Append(Svg(pages[p]));
            for(var i=0;i<hits.Count;i++) if(hits[i].Page==p)
            {
                var h=hits[i]; var value=sources?.GetValueOrDefault(h.EventId); var editText=h.Kind=="lyric" && value?.Kind=="note" ? value.LyricText : value?.Label; html.Append(FormattableString.Invariant($"<rect id='h{i}' data-key='{i}' data-value='{WebUtility.HtmlEncode(editText ?? "")}' class='hit {h.Kind}' tabindex='0' role='button' aria-label='{WebUtility.HtmlEncode(h.Kind)}' x='{h.X}' y='{842-h.Y-h.Height}' width='{h.Width}' height='{h.Height}'/>"));
            }
            html.Append("</svg>");
        }
        html.Append(DragMarkup(hits,sources,options,selection));
        html.Append("<script>const generation=").Append(generation).Append(";function select(e){if(window.scoreSuppressClickUntil>Date.now())return;const k=e.target.dataset.key;if(k!==undefined)chrome.webview.postMessage({generation,key:Number(k)});}document.addEventListener('click',select);document.addEventListener('keydown',e=>{if(e.target.tagName==='INPUT')return;if((e.ctrlKey||e.metaKey)&&(e.key.toLowerCase()==='z'||e.key.toLowerCase()==='y')){e.preventDefault();chrome.webview.postMessage({generation,op:e.key.toLowerCase()==='y'||e.shiftKey?'redo':'undo'});return;}if(e.key==='Enter'||e.key===' '){e.preventDefault();select(e)}});document.addEventListener('dblclick',edit);document.addEventListener('contextmenu',e=>{if(e.target.dataset.key!==undefined){e.preventDefault();edit(e);}});document.addEventListener('keydown',e=>{if(e.key==='F2'){e.preventDefault();edit(e);}});function edit(e){if(window.scoreSuppressClickUntil>Date.now())return;const el=e.target;if(el.dataset.key===undefined||document.querySelector('#score-edit'))return;const input=document.createElement('input');input.id='score-edit';input.value=el.dataset.value;input.setAttribute('aria-label','Editar nota, sílaba ou acorde');const r=el.getBoundingClientRect();Object.assign(input.style,{position:'fixed',left:Math.max(4,Math.min(r.left,innerWidth-210))+'px',top:Math.max(4,r.top-6)+'px',width:'190px',padding:'8px',zIndex:10,fontSize:'16px'});document.body.append(input);input.focus();input.select();input.addEventListener('keydown',k=>{if(k.key==='Escape'){input.remove();el.focus();}if(k.key==='Enter'){k.preventDefault();chrome.webview.postMessage({generation,key:Number(el.dataset.key),op:'edit',value:input.value});input.remove();}});input.addEventListener('blur',()=>input.remove());}chrome.webview.addEventListener('message',e=>{document.querySelectorAll('.active').forEach(x=>x.classList.remove('active'));for(const k of e.data.keys)document.getElementById('h'+k)?.classList.add('active');const el=document.getElementById('h'+e.data.follow);if(el&&e.data.scroll&&!window.scoreDragging){const r=el.getBoundingClientRect();if(r.top<30||r.bottom>innerHeight-30)el.scrollIntoView({block:'center'});}});</script>");
        return html.ToString();
    }
}
