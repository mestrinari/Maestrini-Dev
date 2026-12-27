using System.Text.Json;
namespace MaestriniDev.Services.MusicTutor;
internal static partial class LeadSheetInteractivePreview
{
    private static string DragMarkup(IReadOnlyList<LeadPreviewHit> hits,IReadOnlyDictionary<string,MusicReviewEvent>? sources,ReviewedLeadSheetOptions? options,IReadOnlyCollection<string>? selection)
    {
        var data=hits.Select((h,key)=>
        {
            var source=sources?.GetValueOrDefault(h.EventId);
            var start=h.Kind=="lyric"&&source?.Kind=="note"?source.LyricStart??h.Start:source?.Start??h.Start;
            var end=h.Kind=="lyric"&&source?.Kind=="note"?source.LyricEnd??h.End:source?.End??h.End;
            return new{key,uid=h.Kind+":"+h.EventId,kind=h.Kind,page=h.Page,start,end,lane=h.Lane};
        });
        var config=JsonSerializer.Serialize(new{items=data,bpm=options?.Bpm??120,origin=options?.OriginSeconds??0,subdivision=options?.Subdivision??16,selected=selection??[],beatsPerBar=(options?.Numerator??4)*4d/(options?.Denominator??4)},new JsonSerializerOptions{PropertyNamingPolicy=JsonNamingPolicy.CamelCase});
        return "<style>.hit{touch-action:none;cursor:grab}.hit.selected{fill:#408fff44;stroke:#1867c4;stroke-width:1.5}.beat-guide{stroke:#377aa5;stroke-width:.6;stroke-dasharray:2 3;opacity:.28;pointer-events:none}.beat-guide.downbeat{stroke-width:1;opacity:.5}.timing-handle{fill:#126ab8;opacity:0;cursor:ew-resize;touch-action:none}.timing-handle:hover,.timing-handle:focus{opacity:.9}#drag-time{position:fixed;background:#10243c;color:white;padding:7px;border:1px solid #80bcff;z-index:20;pointer-events:none;font:13px Arial}.timing-ghost{fill:#328eff44;stroke:#126ab8;stroke-width:1;pointer-events:none}</style><script>const scoreDragConfig="+config+";"+Script+"</script>";
    }
    private const string Script="""
(()=>{
const C=scoreDragConfig;let drag=null;window.scoreSuppressClickUntil=0;
const svgs=[...document.querySelectorAll('svg')];
const eligible=i=>i&&['note','lyric'].includes(i.kind);const chosen=new Set(C.selected||[]);let selectionAnchor=null;
function selectedItems(){return C.items.filter(i=>eligible(i)&&chosen.has(i.uid)).filter((i,n,a)=>a.findIndex(x=>x.uid===i.uid)===n);}
function paintSelection(notify=true){for(const i of C.items){const el=document.getElementById('h'+i.key);if(el){el.classList.toggle('selected',chosen.has(i.uid));el.setAttribute('aria-pressed',chosen.has(i.uid));}}if(notify)chrome.webview.postMessage({generation,op:'selection',keys:selectedItems().map(i=>i.key)});}
window.scoreSelectedKeys=()=>selectedItems().map(i=>i.key);paintSelection(false);
const seenLanes=new Set();for(const item of C.items){const lane=item.lane;if(!lane)continue;const id=item.page+':'+lane.left+':'+lane.top;if(seenLanes.has(id))continue;seenLanes.add(id);const svg=svgs[item.page];const group=document.createElementNS('http://www.w3.org/2000/svg','g');group.setAttribute('aria-hidden','true');
 const beat=60/C.bpm;const first=Math.ceil((lane.points[0].time-C.origin)/beat-1e-7);for(let b=first;C.origin+b*beat<=lane.points.at(-1).time+1e-7;b++){const x=xAt(lane,C.origin+b*beat);const line=document.createElementNS('http://www.w3.org/2000/svg','line');for(const[k,v]of Object.entries({x1:x,x2:x,y1:lane.top+18,y2:lane.top+lane.height-12,class:'beat-guide'+(Math.abs(b/C.beatsPerBar-Math.round(b/C.beatsPerBar))<1e-6?' downbeat':'')}))line.setAttribute(k,v);group.append(line);}svg.insertBefore(group,svg.firstChild);}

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
function cleanup(){window.scoreDragging=false;if(!drag)return;drag.ghost?.remove();for(const ghost of drag.ghosts||[])ghost.remove();drag.tip?.remove();drag=null;}
document.addEventListener('pointerdown',e=>{const target=e.target.closest?.('.hit,.timing-handle');if(!target||e.button!==0||document.querySelector('#score-edit'))return;
 const item=C.items[Number(target.dataset.key)];if(!item?.lane)return;
 if(eligible(item)){
  if(e.shiftKey&&selectionAnchor){const a=C.items.find(i=>i.uid===selectionAnchor);if(a){if(!e.ctrlKey&&!e.metaKey)chosen.clear();for(const i of C.items)if(eligible(i)&&i.start>=Math.min(a.start,item.start)-1e-7&&i.start<=Math.max(a.start,item.start)+1e-7)chosen.add(i.uid);}}
  else if(e.ctrlKey||e.metaKey){if(chosen.has(item.uid))chosen.delete(item.uid);else chosen.add(item.uid);selectionAnchor=item.uid;}
  else if(!chosen.has(item.uid)){chosen.clear();chosen.add(item.uid);selectionAnchor=item.uid;}
  paintSelection();if(!chosen.has(item.uid)){window.scoreSuppressClickUntil=Date.now()+500;return;}
 }else{chosen.clear();paintSelection();}
 const svg=svgs[item.page];const p=point(svg,e);
 drag={item,target,svg,edge:target.dataset.edge||'move',downX:e.clientX,downY:e.clientY,downTime:timeAt(item.lane,p.x),active:false,start:item.start,end:item.end,free:e.altKey,members:eligible(item)&&!target.dataset.edge?selectedItems():[item],delta:0,modified:e.ctrlKey||e.metaKey||e.shiftKey};
});
document.addEventListener('pointermove',e=>{if(!drag)return;const d=drag;if(!d.active&&Math.hypot(e.clientX-d.downX,e.clientY-d.downY)<4)return;
 if(!d.active){d.active=true;window.scoreDragging=true;try{d.target.setPointerCapture(e.pointerId)}catch{};d.ghost=document.createElementNS('http://www.w3.org/2000/svg','rect');d.ghost.setAttribute('class','timing-ghost');d.ghosts=[];if(d.members.length>1)for(const member of d.members){const ghost=document.createElementNS('http://www.w3.org/2000/svg','rect');ghost.setAttribute('class','timing-ghost');d.ghosts.push(ghost);}d.tip=document.createElement('div');d.tip.id='drag-time';document.body.append(d.tip);}
 e.preventDefault();d.free=e.altKey;const svg=document.elementsFromPoint(e.clientX,e.clientY).map(el=>el.closest?.('svg')).find(Boolean)||d.svg;const page=svgs.indexOf(svg);const p=point(svg,e);
 const lanes=C.items.filter(h=>h.page===page&&h.lane&&p.y>=h.lane.top&&p.y<=h.lane.top+h.lane.height).map(h=>h.lane);
 const lane=lanes.sort((a,b)=>Math.max(a.left-p.x,0,p.x-a.left-a.width)-Math.max(b.left-p.x,0,p.x-b.left-b.width))[0]||d.item.lane;
 const delta=timeAt(lane,p.x)-d.downTime;const step=d.free ? 0.001 :60/C.bpm*4/C.subdivision;
 d.delta=snap(d.item.start+delta,d.free)-d.item.start;
 d.start=d.edge==='end'?d.item.start:snap(d.item.start+delta,d.free);d.end=d.edge==='start'?d.item.end:snap(d.item.end+delta,d.free);
 if(d.members.length>1){d.start=d.item.start+d.delta;d.end=d.item.end+d.delta;}
 if(d.end<=d.start){if(d.edge==='start')d.start=Math.max(0,d.end-step);else d.end=d.start+step;}
 svg.append(d.ghost);d.ghost.setAttribute('x',xAt(lane,d.start)-5);d.ghost.setAttribute('y',p.y-12);d.ghost.setAttribute('width',Math.max(12,xAt(lane,d.end)-xAt(lane,d.start)));d.ghost.setAttribute('height',24);
 if(d.members.length>1){d.ghost.setAttribute('visibility','hidden');d.members.forEach((member,n)=>{const ghost=d.ghosts[n];const start=member.start+d.delta,end=member.end+d.delta;const destination=C.items.find(i=>i.lane&&start>=i.lane.points[0].time-1e-7&&start<i.lane.points.at(-1).time)||member;const element=document.getElementById('h'+member.key),box=element.getBBox();svgs[destination.page].append(ghost);for(const[k,v]of Object.entries({x:xAt(destination.lane,start)-box.width/2,y:destination.lane.top+box.y-member.lane.top,width:box.width,height:box.height}))ghost.setAttribute(k,v);});}
 d.tip.textContent=`${d.members.length>1?d.members.length+' itens · ':''}${d.start.toFixed(3)} – ${d.end.toFixed(3)} s · ${d.free?'livre':'grade BPM'} · ${d.edge==='move'?'mover':d.edge==='start'?'início':'fim'}`;d.tip.style.left=Math.min(innerWidth-300,e.clientX+12)+'px';d.tip.style.top=Math.max(2,e.clientY-40)+'px';
},{passive:false});
document.addEventListener('pointerup',e=>{if(!drag)return;const d=drag;if(d.active){e.preventDefault();window.scoreSuppressClickUntil=Date.now()+500;if(d.members.length>1)chrome.webview.postMessage({generation,key:d.item.key,op:'time-group',keys:d.members.map(i=>i.key),delta:d.delta,snap:!d.free});else chrome.webview.postMessage({generation,key:d.item.key,op:'time',edge:d.edge,start:d.start,end:d.end,snap:!d.free});}else if(d.modified)window.scoreSuppressClickUntil=Date.now()+500;cleanup();});
document.addEventListener('click',e=>{if(!e.target.closest?.('.hit,.timing-handle')&&!drag){chosen.clear();selectionAnchor=null;paintSelection();}});
document.addEventListener('keydown',e=>{if(e.target.tagName==='INPUT')return;if((e.ctrlKey||e.metaKey)&&e.key.toLowerCase()==='a'){e.preventDefault();for(const i of C.items)if(eligible(i))chosen.add(i.uid);paintSelection();}if(e.key==='Escape'&&!drag){chosen.clear();paintSelection();}});
document.addEventListener('pointercancel',cleanup);document.addEventListener('keydown',e=>{if(e.key==='Escape'&&drag){window.scoreSuppressClickUntil=Date.now()+300;cleanup();}});
})();
""";
}
