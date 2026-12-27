using System.Text.Json;
namespace MaestriniDev.Services.MusicTutor;
internal static partial class LeadSheetInteractivePreview
{
    private static string DragMarkup(IReadOnlyList<LeadPreviewHit> hits,IReadOnlyDictionary<string,MusicReviewEvent>? sources,ReviewedLeadSheetOptions? options)
    {
        var data=hits.Select((h,key)=>
        {
            var source=sources?.GetValueOrDefault(h.EventId);
            var start=h.Kind=="lyric"&&source?.Kind=="note"?source.LyricStart??h.Start:source?.Start??h.Start;
            var end=h.Kind=="lyric"&&source?.Kind=="note"?source.LyricEnd??h.End:source?.End??h.End;
            return new{key,kind=h.Kind,page=h.Page,start,end,lane=h.Lane};
        });
        var config=JsonSerializer.Serialize(new{items=data,bpm=options?.Bpm??120,origin=options?.OriginSeconds??0,subdivision=options?.Subdivision??16},new JsonSerializerOptions{PropertyNamingPolicy=JsonNamingPolicy.CamelCase});
        return "<style>.hit{touch-action:none;cursor:grab}.timing-handle{fill:#126ab8;opacity:0;cursor:ew-resize;touch-action:none}.timing-handle:hover,.timing-handle:focus{opacity:.9}#drag-time{position:fixed;background:#10243c;color:white;padding:7px;border:1px solid #80bcff;z-index:20;pointer-events:none;font:13px Arial}.timing-ghost{fill:#328eff44;stroke:#126ab8;stroke-width:1;pointer-events:none}</style><script>const scoreDragConfig="+config+";"+Script+"</script>";
    }
    private const string Script="""
(()=>{
const C=scoreDragConfig;let drag=null;window.scoreSuppressClickUntil=0;
const svgs=[...document.querySelectorAll('svg')];
for(const item of C.items){if(!item.lane||!['note','lyric','chord'].includes(item.kind))continue;
 const hit=document.getElementById('h'+item.key);if(!hit)continue;
 for(const edge of ['start','end']){const handle=document.createElementNS('http://www.w3.org/2000/svg','rect');
  for(const [k,v] of Object.entries({x:Number(hit.getAttribute('x'))+(edge==='end'?Number(hit.getAttribute('width'))-2:-3),y:hit.getAttribute('y'),width:5,height:hit.getAttribute('height'),class:'timing-handle',tabindex:0,'data-key':item.key,'data-edge':edge,'data-value':hit.dataset.value,'aria-label':edge==='start'?'Arrastar início':'Arrastar fim'}))handle.setAttribute(k,v);
  hit.parentNode.append(handle);
 }
}
function point(svg,e){const p=svg.createSVGPoint();p.x=e.clientX;p.y=e.clientY;return p.matrixTransform(svg.getScreenCTM().inverse());}
function timeAt(lane,x){const p=lane.points;for(let i=1;i<p.length;i++)if(x<=p[i].x)return p[i-1].time+(p[i].time-p[i-1].time)*(x-p[i-1].x)/Math.max(.01,p[i].x-p[i-1].x);return p.at(-1).time;}
function xAt(lane,t){const p=lane.points;for(let i=1;i<p.length;i++)if(p[i].time>p[i-1].time&&t<=p[i].time)return p[i-1].x+(p[i].x-p[i-1].x)*(t-p[i-1].time)/Math.max(.000001,p[i].time-p[i-1].time);return p.at(-1).x;}
function snap(t,free){const step=60/C.bpm*4/C.subdivision;return Math.max(0,free?t:C.origin+Math.round((t-C.origin)/step)*step);}
function cleanup(){window.scoreDragging=false;if(!drag)return;drag.ghost?.remove();drag.tip?.remove();drag=null;}
document.addEventListener('pointerdown',e=>{const target=e.target.closest?.('.hit,.timing-handle');if(!target||e.button!==0||document.querySelector('#score-edit'))return;
 const item=C.items[Number(target.dataset.key)];if(!item?.lane)return;const svg=svgs[item.page];const p=point(svg,e);
 drag={item,target,svg,edge:target.dataset.edge||'move',downX:e.clientX,downY:e.clientY,downTime:timeAt(item.lane,p.x),active:false,start:item.start,end:item.end,free:e.altKey};
});
document.addEventListener('pointermove',e=>{if(!drag)return;const d=drag;if(!d.active&&Math.hypot(e.clientX-d.downX,e.clientY-d.downY)<4)return;
 if(!d.active){d.active=true;window.scoreDragging=true;try{d.target.setPointerCapture(e.pointerId)}catch{};d.ghost=document.createElementNS('http://www.w3.org/2000/svg','rect');d.ghost.setAttribute('class','timing-ghost');d.tip=document.createElement('div');d.tip.id='drag-time';document.body.append(d.tip);}
 e.preventDefault();d.free=e.altKey;const svg=document.elementsFromPoint(e.clientX,e.clientY).map(el=>el.closest?.('svg')).find(Boolean)||d.svg;const page=svgs.indexOf(svg);const p=point(svg,e);
 const lanes=C.items.filter(h=>h.page===page&&h.lane&&p.y>=h.lane.top&&p.y<=h.lane.top+h.lane.height).map(h=>h.lane);
 const lane=lanes.sort((a,b)=>Math.max(a.left-p.x,0,p.x-a.left-a.width)-Math.max(b.left-p.x,0,p.x-b.left-b.width))[0]||d.item.lane;
 const delta=timeAt(lane,p.x)-d.downTime;const step=d.free ? 0.001 :60/C.bpm*4/C.subdivision;
 d.start=d.edge==='end'?d.item.start:snap(d.item.start+delta,d.free);d.end=d.edge==='start'?d.item.end:snap(d.item.end+delta,d.free);
 if(d.end<=d.start){if(d.edge==='start')d.start=Math.max(0,d.end-step);else d.end=d.start+step;}
 svg.append(d.ghost);d.ghost.setAttribute('x',xAt(lane,d.start)-5);d.ghost.setAttribute('y',p.y-12);d.ghost.setAttribute('width',Math.max(12,xAt(lane,d.end)-xAt(lane,d.start)));d.ghost.setAttribute('height',24);
 d.tip.textContent=`${d.start.toFixed(3)} – ${d.end.toFixed(3)} s · ${d.free?'livre':'grade BPM'} · ${d.edge==='move'?'mover':d.edge==='start'?'início':'fim'}`;d.tip.style.left=Math.min(innerWidth-300,e.clientX+12)+'px';d.tip.style.top=Math.max(2,e.clientY-40)+'px';
},{passive:false});
document.addEventListener('pointerup',e=>{if(!drag)return;const d=drag;if(d.active){e.preventDefault();window.scoreSuppressClickUntil=Date.now()+500;chrome.webview.postMessage({generation,key:d.item.key,op:'time',edge:d.edge,start:d.start,end:d.end,snap:!d.free});}cleanup();});
document.addEventListener('pointercancel',cleanup);document.addEventListener('keydown',e=>{if(e.key==='Escape'&&drag){window.scoreSuppressClickUntil=Date.now()+300;cleanup();}});
})();
""";
}
