// Monthly operations work on the visible grid. Only the original save path persists changes.
const planner = (() => {
    const $ = id => document.getElementById(id), table = $("plannerTable"), wrap = table.parentElement;
    const t = (pt,ja) => state.locale === "ja-JP" ? ja : pt;
    const esc = escapeAttr, unique = a => [...new Set(a)];
    const code = v => String(v ?? "").trim().toUpperCase();
    const leadership = v => /^(GL|KL)$/.test(code(v));
    const canUse = (r,l) => l.role ? (r.meta.canLead ?? r.meta.isLeader) : r.allowed.includes(l.sectorId);
    const off = v => /^(休|FOLGA|OFF|-)$/i.test(v);
    const absent = c => /^(有|欠)$/.test(c.defaultValue) || /^(falta|yukyu)$/i.test(c.dataset.status);
    const protectedCell = c => c.readOnly || absent(c);
    const special = c => protectedCell(c) || !!c.plan.pairKey || c.dataset.isHolidayWork==="true" || off(c.value) || c.value.endsWith("#");
    const label = c => c.dataset.op+" · "+c.dataset.day;
    const btn = (id,text,title=text) => `<button type="button" data-cmd="${id}" title="${esc(title)}" aria-label="${esc(title)}">${text}</button>`;
    let rows=[], visible=[], active, anchor, selected=new Set(), brush=null, drag, editing, locals=[], issues=[];
    let undo=[], redo=[], pending, saving=false, oldPlan, current, timer, auto, initial, filters, byDay=[];
    const snap = c => ({value:c.value, target:c.dataset.target||"", locked:c.readOnly, title:c.title});
    const changed = c => !!c.dataset.target || c.defaultValue!==c.value || c.dataset.isHolidayWork!==c.dataset.originalHolidayWork;
    const warnDay = () => showNotice(t("Salve ou descarte a edição diária primeiro.","日別編集を保存または破棄してください。"),"warning");
    function resetPending(){pending=null;saving=false;document.querySelector("main").inert=false}
    function saved(){const next=pending;resetPending();next?.()}
    function allow(action){
        if(!["save_month_plan","save_assignment","mark_exception","clear_exception","register_movement","delete_movement","restore_lineup"].includes(action))return true;
        if(saving||!state.monthPlan||$("btnSaveMonth").disabled)return false;
        if(action==="save_month_plan" && state.detailDirty){warnDay();return false}
        if(action!=="save_month_plan" && changedCells().length){
            showNotice(t("Salve o mês antes do ajuste diário.","先に月間計画を保存してください。"),"warning");return false
        }
        saving=action;document.querySelector("main").inert=true;return true;
    }
    function guard(next,dayOnly=false){
        if(saving || document.querySelector("dialog[open]"))return;
        if(!state.detailDirty && (dayOnly || !changedCells().length))return next();
        const dialog=$("sectorDialog");dialog.returnValue="cancel";
        dialog.onclose=()=>{
            if(dialog.returnValue==="discard"){state.detailDirty=false;next()}
            if(dialog.returnValue==="save"){
                pending=next;
                if(state.detailDirty)saveDetail($("selectedDetailHost"));else saveMonthPlan();
            }
        };
        dialog.showModal()
    }
    function bind(){
        $("selectedDetailHost").insertAdjacentHTML("beforebegin",'<p id="dailyHint" hidden>Salve ou desfaça a edição mensal antes de alterar o dia. / 日別編集の前に月間計画を保存または元に戻してください。</p>');
        $("btnSaveMonth").onclick=saveMonthPlan;
        const picker=$("monthPicker");
        for(const n of [-1,1]){
            const arrow=document.createElement("button");
            arrow.type="button";arrow.textContent=n<0?"‹":"›";arrow.className="month-step";
            arrow.title=n<0?"Mês anterior / 前月":"Próximo mês / 翌月";
            arrow.onclick=()=>{
                if(!state.monthPlan)return;
                const d=new Date(current.year,current.month-1+n,1);
                picker.value=d.getFullYear()+"-"+String(d.getMonth()+1).padStart(2,"0");
                picker.dispatchEvent(new Event("change"));
            };
            picker.parentElement.insertAdjacentElement(n<0?"beforebegin":"afterend",arrow)
        }
        $("btnRefresh").onclick=()=>guard(()=>switchSector(+$("sectorPicker").value));
        for(const id of ["monthPicker","sectorPicker","shiftPicker","dayPicker"]){
            const picker=$(id);
            picker.onchange=()=>{
                const value=picker.value, plan=state.monthPlan;
                if(!plan)return;
                picker.value=({monthPicker:plan.monthIso,sectorPicker:plan.sectorId,shiftPicker:plan.shiftId,dayPicker:state.selectedDay})[id];
                if(!value)return;
                guard(()=>{
                    picker.value=value;
                    if(id==="dayPicker"){onDayChanged();if(filters)filter();jump(state.selectedOperatorCodigoFJ,+value);summary()}
                    else switchSector(+$("sectorPicker").value);
                },id==="dayPicker")
            };
        }
        $("selectedDetailHost").addEventListener("beforeinput",e=>{if(changedCells().length)e.preventDefault()});
        table.addEventListener("mousedown",start);
        table.addEventListener("focusin",e=>{
            const c=e.target;
            if(!drag&&c.matches(".plan-cell")&&active!==c&&!selected.has(c)&&!state.detailDirty){
                anchor=c;select([c],c);activate(c)
            }
        });
        table.addEventListener("beforeinput",e=>{if(state.detailDirty||saving)e.preventDefault()});
        document.addEventListener("mousemove",move);
        document.addEventListener("mouseup",finish);
        window.addEventListener("blur",cancelDrag);
        table.addEventListener("input",e=>{
            const c=e.target;if(!c.matches(".plan-cell")||e.isComposing)return;
            const from=c._last;
            if(c.readOnly||state.detailDirty||saving){restore(c,from);return}
            normalizeCellValue(c);styleCell(c);
            if(c.value===from.value)return;
            record([[c,from,snap(c)]],true);
        });
        table.addEventListener("compositionend",e=>e.target.dispatchEvent(new Event("input",{bubbles:true})));
        table.addEventListener("dblclick",e=>{if(e.target.matches(".plan-cell"))edit(e.target)});
        table.addEventListener("focusout",()=>editing=null);
        table.addEventListener("paste",e=>{if(e.target.matches(".plan-cell")){e.preventDefault();paste(e.clipboardData.getData("text/plain"),e.target)}});
        table.addEventListener("copy",e=>{if(!editing&&selected.size){e.preventDefault();e.clipboardData.setData("text/plain",copyText())}});
        document.addEventListener("keydown",keys);
        document.addEventListener("pointerdown",e=>{
            if(!e.target.closest("#shortcutHelp,#shortcutList"))$("shortcutHelp")?.dismiss();
        });
        table.addEventListener("contextmenu",menu);
        document.addEventListener("mousedown",e=>{if(!e.target.closest("#cellMenu"))$("cellMenu")?.remove()});
        $("editTools").onclick=e=>{const b=e.target.closest("[data-cmd]");if(b)command(b.dataset.cmd)};
    }
    function mount(plan){
        const same=current&&["sectorId","shiftId","monthIso"].every(k=>current[k]===plan[k])&&$("quick");
        const keep=same?{search:$("findOp").value,filter:$("quick").value,top:wrap.scrollTop,left:wrap.scrollLeft,
            ids:[...selected].map(c=>[c.dataset.op,c.col])}:null;
        clearTimeout(timer);cancelDrag();brush=null;editing=null;undo=[];redo=[];active=anchor=null;selected.clear();oldPlan=null;current=plan;
        const meta=new Map(state.operators.map(o=>[o.codigoFJ,o]));
        const operators=new Map(flattenMonthOperators(plan).map(o=>[o.codigoFJ,o]));
        rows=[...table.tBodies[0].rows].filter(r=>!r.classList.contains("group-row")).map(tr=>{
            const cells=[...tr.querySelectorAll(".plan-cell")],id=cells[0].dataset.op;
            const row={cells,tr,id,op:operators.get(id),meta:meta.get(id)||{},allowed:getAllowedLocalSectorIdsForOperator(id,plan.sectorId)};
            cells.forEach((c,i)=>{
                c.row=row;c.col=i;c.plan=row.op.cells[i];c._last=snap(c);c.origStatus=c.dataset.status;
                c.setAttribute("aria-label",row.op.name+" · "+(i+1));
                if(absent(c))c.readOnly=true;
                c._last=snap(c);c.parentElement.classList.toggle("week-start",new Date(plan.year,plan.month-1,i+1).getDay()===1);
            });
            const tags=[row.meta.isLeader?"GL":"",cells.some(c=>c.hasAttribute("data-relief"))?"Relief":""].filter(Boolean);
            if(tags.length)tr.querySelector(".operator-name").append(" · "+tags.join(" "));
            return row
        });
        visible=rows.slice();locals=state.locals.filter(l=>l.shortCode&&rows.some(r=>r.allowed.includes(l.sectorId)));
        locals=locals.filter(l=>!leadership(l.shortCode));
        locals.unshift(...["GL","KL"].map(id=>({id,role:true,shortCode:id,name:id==="GL"?"Group Leader":"Koutei Leader",area:t("Liderança","リーダー")})));
        rows.forEach(r=>{r.valid=new Set(locals.filter(l=>canUse(r,l)).map(l=>code(l.shortCode)));r.cells.forEach(styleCell)});
        tools();
        if(keep){$("findOp").value=keep.search;$("quick").value=keep.filter}
        filter();jump(state.selectedOperatorCodigoFJ,state.selectedDay);
        if(keep){
            const map=new Map(visible.map(r=>[r.id,r]));
            const cells=keep.ids.map(([id,col])=>map.get(id)?.cells[col]).filter(Boolean);
            if(cells.length&&active&&cells.includes(active)){anchor=cells[0];select(cells,active)}
            wrap.scrollTo(keep.left,keep.top)
        }
        summary();
    }
    function styleCell(c){
        c.dataset.status=c.origStatus;
        c.classList.remove("cell-off","cell-trainee","cell-absence","cell-yukyu","cell-shukkin");
        const cls=buildPlanCellClasses(c.value,c.origStatus,c.dataset.isHolidayWork==="true");
        if(cls)c.classList.add(cls);
        c.classList.toggle("modified",changed(c));
        c.classList.toggle("invalid",unknown(c,c.value));
        c.classList.toggle("duty-gl",code(c.value)==="GL");
        c.classList.toggle("duty-kl",code(c.value)==="KL");
        c.classList.toggle("long-code",c.value.length>=4);
        c.classList.toggle("review-cell",c.value.endsWith("#")&&!c.plan.hasTrainer);
        c.style.setProperty("--tint",tint(c.value));
        if(!c.dataset.target)c.title=label(c)+" · "+c.value+(c.hasAttribute("data-relief")?" · F2 / Relief":"");
        c._last=snap(c)
    }
    function tint(v){return v?`hsl(${195+([...v].reduce((n,x)=>n*31+x.charCodeAt(0),0)*37>>>0)%88} 75% 94%)`:"white"}
    function unknown(c,v){return !c.readOnly && !!v&&!off(v)&&!c.row.valid.has(code(v).replace(/#$/,""))}
    function restore(c,s){
        c.value=s.value;c.readOnly=s.locked;c.title=s.title;
        if(s.target)c.dataset.target=s.target;else delete c.dataset.target;
        styleCell(c)
    }
    function record(changes,typing=false){
        if(!changes.length)return;
        const prev=undo.at(-1);
        if(typing&&prev?.typing===changes[0][0] && Date.now()-prev.at<900){prev[0][2]=changes[0][2];prev.at=Date.now()}
        else {if(typing){changes.typing=changes[0][0];changes.at=Date.now()}undo.push(changes)}
        if(undo.length>100)undo.shift();redo=[];summary()
    }
    function history(back){
        const batch=(back?undo:redo).pop();if(!batch)return;
        batch.typing=null;batch.forEach(([c,a,b])=>restore(c,back?a:b));(back?redo:undo).push(batch);summary()
    }
    function transfer(c,id,value){
        if(!c.isConnected||state.detailDirty||saving)return;
        const before=snap(c);restore(c,{target:id,value,title:value,locked:true});record([[c,before,snap(c)]])
    }
    function apply(pairs){
        if(state.detailDirty)return warnDay();
        const batch=[];
        for(const [c,value] of pairs){
            if(!c||protectedCell(c)||c.value===value||!c.isConnected)continue;
            const before=snap(c);c.value=value;styleCell(c);batch.push([c,before,snap(c)])
        }
        record(batch);return batch.length
    }
    function rect(a,b){
        const first=visible.indexOf(a.row),last=visible.indexOf(b.row);
        return visible.slice(Math.min(first,last),Math.max(first,last)+1).flatMap(r=>r.cells.slice(Math.min(a.col,b.col),Math.max(a.col,b.col)+1))
    }
    function bounds(cells=selected){
        const list=[...cells],rs=unique(list.map(c=>visible.indexOf(c.row))),cols=list.map(c=>c.col);
        return {top:Math.min(...rs),bottom:Math.max(...rs),left:Math.min(...cols),right:Math.max(...cols)}
    }
    function select(list,c,focus=false){
        table.querySelector(".grip")?.remove();
        for(const old of selected)old.classList.remove("range");
        selected=new Set(list);active=c;
        for(const item of selected)item.classList.add("range");
        table.querySelectorAll(".axis").forEach(e=>e.classList.remove("axis"));
        if(c){
            c.row.tr.classList.add("axis");table.tHead.rows[0].cells[c.col+2].classList.add("axis");
            if(focus){c.focus({preventScroll:true});c.select()}
            const b=bounds();
            if(selected.size===(b.right-b.left+1)*(b.bottom-b.top+1)&&!$("btnSaveMonth").disabled)
                visible[b.bottom].cells[b.right].parentElement.insertAdjacentHTML("beforeend",'<i class="grip"></i>');
        }
        status()
    }
    function jump(id,day){
        const c=visible.find(r=>r.id===id)?.cells[day-1];
        anchor=c;select(c?[c]:[],c)
    }
    function activate(c){
        if(!c)return;
        const refresh=state.selectedDay!==c.col+1;
        selectPlannerCell(c.dataset.op,c.col+1,false);
        if(refresh||state.board?.dateIso!==getSelectedDateIso()){
            $("selectedDetailHost").inert=true;clearTimeout(timer);timer=setTimeout(()=>{if(state.monthPlan===current)refreshBoard()},120)
        }else renderDetail();
        summary()
    }
    function edit(c){
        if(absent(c)||$("btnSaveMonth").disabled)return;
        if(c.hasAttribute("data-relief"))return chooseRelief(c);
        if(c.readOnly)return;
        editing=c;initial=c.value;c.focus();c.select()
    }
    function start(e){
        const c=e.target.closest("td.day-cell")?.querySelector("input");if(c&&e.button===2){e.preventDefault();return}
        if(!c||e.button!==0||editing===c&&!e.target.closest(".grip"))return;
        e.preventDefault();if(state.detailDirty){
            const id=c.dataset.op,day=c.col+1;
            return guard(()=>{renderDetail();jump(id,day);activate(active)},true);
        }
        editing=null;
        if(e.target.closest(".grip")){drag={base:bounds(),start:c,source:new Set(selected)};return}
        if(!e.shiftKey||!anchor)anchor=c;
        const extra=e.ctrlKey?new Set(selected):new Set();
        if(e.ctrlKey&&extra.has(c)){extra.delete(c);anchor=[...extra].at(-1);select(extra,anchor,true);activate(anchor);return}
        drag={start:anchor,extra,last:c};select([...extra,...rect(anchor,c)],c,true)
    }
    function extend(c){
        if(!drag||!c||drag.last===c)return;
        drag.last=c;
        if(!drag.base){select([...drag.extra,...rect(drag.start,c)],c);return}
        const b=drag.base,h=b.bottom-b.top+1,w=b.right-b.left+1;
        const end=visible.indexOf(c.row);
        const list=rect(visible[Math.min(b.top,end)].cells[Math.min(b.left,c.col)],
            visible[Math.max(b.bottom,end)].cells[Math.max(b.right,c.col)]).filter(x=>!drag.source.has(x));
        drag.pairs=list.map(x=>[x,visible[b.top+((visible.indexOf(x.row)-b.top)%h+h)%h].cells[b.left+((x.col-b.left)%w+w)%w]]);
        table.querySelectorAll(".ghost").forEach(x=>x.remove());
        for(const [x,y] of drag.pairs)x.parentElement.insertAdjacentHTML("beforeend",`<i class="ghost">${special(x)||protectedCell(y)?"—":escapeHtml(y.value)}</i>`)
    }
    function move(e){
        if(!drag)return;
        const box=wrap.getBoundingClientRect(),x=e.clientX,y=e.clientY;
        const dx=x>box.right-16?24:x<box.left+table.rows[0].cells[1].offsetWidth+80?-24:0;
        const dy=y>box.bottom-20?22:y<box.top+42?-22:0;
        clearInterval(auto);
        if(dx||dy)auto=setInterval(()=>{
            wrap.scrollBy(dx,dy);
            extend(document.elementFromPoint(Math.max(box.left+250,Math.min(box.right-22,x)),Math.max(box.top+55,Math.min(box.bottom-24,y)))?.closest(".day-cell")?.querySelector("input"))
        },55);
        extend(e.target.closest(".day-cell")?.querySelector("input"))
    }
    function cancelDrag(){clearInterval(auto);drag=null;table.querySelectorAll(".ghost").forEach(x=>x.remove())}
    function finish(){
        if(!drag)return;
        const d=drag;cancelDrag();
        if(!d.base&&active){active.focus({preventScroll:true});active.select()}
        if(d.base){
            if(d.pairs)batchPlan(d.pairs.filter(([,src])=>!protectedCell(src)&&!src.dataset.target).map(([c,src])=>[c,src.value]),false);
            return
        }
        if(brush!==null)paint();
        activate(active)
    }
    function paint(){batchPlan([...selected].map(c=>[c,brush]),false)}
    function copyText(){
        if(!selected.size)return "";
        const b=bounds();return visible.slice(b.top,b.bottom+1).map(r=>r.cells.slice(b.left,b.right+1).map(c=>selected.has(c)?c.value:"").join("\t")).join("\r\n")
    }
    function paste(text,c=active){
        if(!c||!text||state.detailDirty||saving||!c.isConnected||$("btnSaveMonth").disabled)return;
        const lines=text.replace(/\r\n?/g,"\n").replace(/\n$/,"").split("\n");
        const index=visible.indexOf(c.row);if(index<0)return;
        const pairs=lines.flatMap((line,i)=>line.split("\t").map((v,j)=>[visible[index+i]?.cells[c.col+j],code(v)]));
        batchPlan(pairs,false,true)
    }


    function keys(e){
        if(!current||current!==state.monthPlan||e.isComposing||document.querySelector("dialog[open]")||state.movementDraft||saving)return;
        const k=e.key.toLowerCase(),ctrl=e.ctrlKey||e.metaKey;
        if(k==="escape" && $("shortcutList") && !$("shortcutList").hidden){
            e.preventDefault();
            if($("shortcutList").contains(document.activeElement))$("shortcutHelp").firstElementChild.focus();
            $("shortcutHelp").dismiss();
            return;
        }
        if(k==="escape"){
            if(editing){apply([[editing,initial]]);editing=null}
            cancelDrag();brush=null;$("cellMenu")?.remove();status();return
        }
        if(k==="f11"){e.preventDefault();command("focus");return}
        const c=e.target.closest(".plan-cell");
        if(ctrl&&["z","y"].includes(k)&&!c&&e.target.closest("#editTools button")){
            e.preventDefault();history(k==="z"&&!e.shiftKey);return
        }
        if(!c && e.target.closest("input,textarea,select,[contenteditable]"))return;
        if(ctrl&&k==="s"){e.preventDefault();command("save");return}
        if(!c)return;
        if(state.detailDirty){e.preventDefault();warnDay();return}
        if(ctrl&&["z","y"].includes(k)){e.preventDefault();history(k==="z"&&!e.shiftKey);return}
        if(k==="f2"){e.preventDefault();edit(c);return}
        if(editing&&k!=="enter"&&k!=="tab")return;
        if(k==="delete"||k==="backspace"){e.preventDefault();command("clear");return}
        if(ctrl && ["r","d"].includes(k)){e.preventDefault();command(k==="r"?"right":"down");return}
        if(!["arrowup","arrowdown","arrowleft","arrowright","enter","tab"].includes(k))return;
        e.preventDefault();editing=null;
        const direction=e.shiftKey?-1:1;
        let i=visible.indexOf(c.row)+(k==="arrowup"?-1:k==="arrowdown"?1:k==="enter"?direction:0);
        let j=c.col+(k==="arrowleft"?-1:k==="arrowright"?1:k==="tab"?direction:0);
        if(k==="tab"&&(j<0||j>=current.days.length)){i+=direction;j=j<0?current.days.length-1:0}
        const next=visible[i]?.cells[j];if(!next)return;
        if(!e.shiftKey||!k.startsWith("arrow")||!anchor)anchor=next;
        select(rect(anchor,next),next,true);activate(next);
        const box=next.getBoundingClientRect(),w=wrap.getBoundingClientRect();
        if(box.top<w.top+48||box.bottom>w.bottom-60||box.left<table.rows[0].cells[1].getBoundingClientRect().right||box.right>w.right-18)
            next.scrollIntoView({block:"center",inline:"center"})
    }
    function shortcutHelp(){
        const host=document.createElement("div");
        host.id="shortcutHelp";
        const title=t("Atalhos da grade","配置表のショートカット");
        const items=[
            ["← ↑ ↓ →","Navegar","移動"],
            ["Shift + "+t("setas / clique","矢印・クリック"),"Ampliar seleção","範囲選択"],
            ["Ctrl + "+t("clique","クリック"),"Selecionar células avulsas","複数選択"],
            ["Enter","Avançar uma linha","次の行"],
            ["Tab / Shift + Tab","Avançar / voltar um dia","翌日・前日"],
            ["F2","Editar ou escolher local Relief","編集・応援先選択"],
            ["Ctrl + C / V","Copiar / colar","コピー・貼り付け"],
            ["Ctrl + R / D","Preencher à direita / abaixo","右・下に入力"],
            ["Delete / Backspace","Limpar seleção","選択範囲をクリア"],
            ["Ctrl + Z","Desfazer","元に戻す"],
            ["Ctrl + Y / Ctrl + Shift + Z","Refazer","やり直し"],
            ["Ctrl + S","Salvar mês","月間保存"],
            ["F11","Alternar modo de foco","集中表示の切替"],
            ["Esc","Cancelar ou sair da paleta","キャンセル・入力終了"]
        ];
        const groups=[
            [t("Navegação","移動"),[0,3,4]], [t("Seleção","選択"),[1,2]],
            [t("Edição","編集"),[5,8,6,7]], [t("Histórico","履歴"),[9,10]], [t("Geral","一般"),[11,12,13]]
        ];
        host.innerHTML=`<button type="button" aria-label="${title}" aria-expanded="false" aria-controls="shortcutList">?</button>
            <div id="shortcutList" hidden role="region" aria-label="${title}" tabindex="0">
            <strong>${title}</strong>${groups.map(([name,indices])=>`<h4>${name}</h4>`+indices.map(i=>{
                const [key,pt,ja]=items[i];
                return `<div><kbd>${key}</kbd><span>${t(pt,ja)}</span></div>`;
            }).join("")).join("")}</div>`;
        $("editTools").querySelector(".edit-info").append(host);
        const button=host.firstElementChild, panel=host.lastElementChild;
        const native=typeof panel.showPopover==="function";
        if(native)panel.popover="manual";
        else document.body.append(panel);
        let pinned=false, leaveTimer;
        function position(){
            if(panel.hidden)return;
            const r=button.getBoundingClientRect();
            if(!button.isConnected||r.bottom<0||r.top>innerHeight)return show(false);
            panel.style.maxHeight=Math.max(60,innerHeight-24)+"px";
            const w=panel.offsetWidth,h=panel.offsetHeight;
            const left=r.left>w+16?r.left-w-5:Math.max(8,Math.min(r.right-w,innerWidth-w-8));
            const top=r.left>w+16?r.top-h/2:(r.bottom+h+12<innerHeight?r.bottom+4:r.top-h-4);
            panel.style.left=left+"px";
            panel.style.top=Math.max(8,Math.min(top,innerHeight-h-10))+"px";
        }
        function show(open){
            clearTimeout(leaveTimer);
            button.setAttribute("aria-expanded",String(open));
            if(!open){
                pinned=false;
                if(native&&panel.matches(":popover-open"))panel.hidePopover();
                panel.hidden=true;
                return;
            }
            panel.hidden=false;
            if(native&&!panel.matches(":popover-open"))panel.showPopover();
            position();
        }
        for(const node of [button,panel]){
            node.onmouseenter=()=>show(true);
            node.onmouseleave=()=>{leaveTimer=setTimeout(()=>{
                if(!pinned&&!panel.contains(document.activeElement))show(false)
            },160)};
            node.onfocusout=e=>{if(e.relatedTarget!==button&&!panel.contains(e.relatedTarget))show(false)};
        }
        button.onfocus=()=>show(true);
        button.onclick=()=>{pinned=!pinned;show(pinned)};
        host.dismiss=()=>show(false);
        window.addEventListener("resize",position);
        document.addEventListener("scroll",position,true);
        host.dispose=()=>{
            show(false);panel.remove();
            window.removeEventListener("resize",position);
            document.removeEventListener("scroll",position,true);
        };
    }
    function tools(){
        const b=btn;
        if(state.locale==="ja-JP"){
            const labels=["月","選択日","シフト","セクター","画面解像度"];
            document.querySelectorAll(".toolbar-grid .field span").forEach((el,i)=>el.textContent=labels[i]);
            const sums=["作業者","配置済","有休","欠勤","遅刻","早退","研修","ペア"];
            document.querySelectorAll(".summary-card span").forEach((el,i)=>el.textContent=sums[i]);
            setText("txtTitle","月間配置計画");setText("btnRefresh","更新");setText("btnSaveMonth","月間保存");setText("btnPreview","TVプレビュー");
            document.querySelector(".planner-head h2").textContent="月間配置表";
            table.tHead.rows[0].cells[0].textContent="グループ";table.tHead.rows[0].cells[1].textContent="氏名";
            document.querySelector(".legend-off").textContent="休：休み";document.querySelector(".legend-trainee").textContent="#：研修";
        }
        $("shortcutHelp")?.dispose();
        $("editTools").innerHTML=`<div class="edit-bar">
        ${b("undo","↶",t("Desfazer","元に戻す")+" · Ctrl+Z")}${b("redo","↷",t("Refazer","やり直し")+" · Ctrl+Y")}
        ${b("copy",t("Copiar","コピー"))}${b("paste",t("Colar","貼り付け"))}${b("clear",t("Limpar","クリア"))}
        ${b("palette",t("Locais","配置先"))}${b("cycle",t("Criar ciclo","サイクル作成"))}${b("reuse",t("Repetir / copiar","繰り返し"))}
        ${b("totals",t("Distribuição","配置数"))}
        <input id="findOp" type="search" placeholder="${t("Nome, FJ, local…","氏名・FJ・場所…")}" aria-label="${t("Buscar","検索")}">
        <select id="quick" aria-label="${t("Filtrar","絞り込み")}">${[t("Todos","全員"),t("Sem local","未配置"),"Relief",t("Treino","研修"),t("Alterados","変更あり"),t("Revisar","要確認"),t("Liderança","リーダー")].map((v,i)=>`<option value="${i}">${v}</option>`).join("")}</select>
        <select id="density" aria-label="${t("Densidade","表示密度")}">${[t("Compacto","狭い"),t("Normal","標準"),t("Confortável","広い")].map((v,i)=>`<option value="${i}">${v}</option>`).join("")}</select>
        ${b("colors",t("Cores","色"))}${b("focus",t("Foco","集中")+" F11")}${b("save",t("Salvar","保存"))}</div>
        <div id="palette" class="edit-bar" hidden><input id="findLocal" type="search" placeholder="${t("Buscar local","場所検索")}">${b("stop",t("Selecionar","選択"))}${b("erase",t("Borracha","消しゴム"))}<div id="swatches"></div></div>
        <div class="edit-info"><strong id="selection"></strong><span id="mode"></span><span id="feedback" role="status"></span><span id="review"></span>${b("prev","‹",t("Anterior","前"))}${b("next","›",t("Próxima","次"))}</div>`;
        shortcutHelp();
        $("findOp").oninput=$("quick").onchange=filter;
        $("findLocal").oninput=swatches;
        $("density").value=pref("density")||"1";
        $("density").onchange=()=>{table.dataset.density=$("density").value;pref("density",$("density").value)};
        $("density").onchange();table.classList.toggle("color",pref("color")!=="0");swatches();
        $("plannerMeta").textContent=t("Arraste para selecionar · F2 para editar · Esc para sair do preenchimento","ドラッグで選択 · F2 編集 · Esc で塗りつぶし終了");
        $("editTools").insertAdjacentHTML("beforeend",'<div id="localTotals" hidden></div>');
        const panel=$("localTotals");
        const areas=unique(locals.map(l=>l.area).filter(Boolean));
        const picker=document.createElement("select");picker.id="summaryArea";
        picker.add(new Option(t("Todas as áreas","全エリア"),""));
        for(const area of areas)picker.add(new Option(area,area));
        picker.onchange=distribution;panel.append(picker,document.createElement("div"));
    }
    function pref(k,v){
        try{const key="haidai."+state.userId+"."+k;if(v!==undefined)localStorage.setItem(key,v);return localStorage.getItem(key)}catch{return null}
    }
    function swatches(){
        let prev="";
        $("swatches").innerHTML=locals.filter(l=>code(l.shortCode+" "+l.name+" "+(l.area||"")).includes(code($("findLocal").value))).map(l=>{
            const area=l.area||state.sectors.find(s=>s.id===l.sectorId)?.name||"";
            const group=area===prev?"":`<small>${escapeHtml(area)}</small>`;prev=area;
            return group+`<button data-cmd="local-${l.id}" title="${esc(l.name)}" style="background:${tint(l.shortCode)}">${escapeHtml(l.shortCode)}</button>`
        }).join("");status()
    }
    function status(){
        if(!$("selection"))return;
        const all=[...selected],n=unique(all.map(c=>c.row)).length,d=unique(all.map(c=>c.col)).length;
        $("selection").textContent=t(`${all.length} célula${all.length===1?"":"s"} · ${n} operador${n===1?"":"es"} · ${d} dia${d===1?"":"s"}`,`${all.length} セル · ${n} 名 · ${d} 日`);
        const chosen=locals.find(l=>code(l.shortCode)===brush);
        $("mode").textContent=brush===null?"":t("Preenchendo ","入力中 ")+(brush?brush+" · "+(chosen?.name||""):t("Limpar","クリア"))+" · Esc";
        $("editTools").querySelectorAll("[data-cmd]").forEach(b=>{
            const id=b.dataset.cmd;
            b.disabled=(id==="undo"&&!undo.length)||(id==="redo"&&!redo.length)||($("btnSaveMonth").disabled&&!["focus","totals","copy","colors","prev","next","palette","stop"].includes(id));
            b.classList.toggle("on",id==="colors"&&table.classList.contains("color")||id==="erase"&&brush===""||id.startsWith("local-")&&code(b.textContent)===brush)
        })
    }
    function menu(e){
        const c=e.target.closest(".plan-cell");if(!c||state.detailDirty)return;
        e.preventDefault();$("cellMenu")?.remove();
        if(!selected.has(c)){anchor=c;select([c],c,true);activate(c)}
        const menu=document.createElement("div");menu.id="cellMenu";
        const labels={edit:t("Editar","編集"),palette:t("Locais","配置先"),copy:t("Copiar","コピー"),paste:t("Colar","貼り付け"),clear:t("Limpar","クリア"),right:t("Preencher à direita","右に入力"),down:t("Preencher abaixo","下に入力"),cycle:t("Criar ciclo","サイクル作成"),reuse:t("Repetir intervalo","繰り返し"),yesterday:t("Dia anterior","前日"),detail:t("Detalhes e histórico","詳細・履歴"),undo:t("Desfazer","元に戻す")};
        if(selected.size===2&&[...selected].every(x=>x.col===c.col&&!special(x)&&x.value))
            labels.swap=t("Trocar locais no planejamento","計画の配置を交換");
        menu.innerHTML=Object.entries(labels).filter(([id])=>["copy","detail"].includes(id)||!$("btnSaveMonth").disabled&&(!protectedCell(c)||id==="edit"&&c.hasAttribute("data-relief"))&&(id!=="undo"||undo.length)&&(id!=="yesterday"||c.col>0)).map(([id,v])=>btn(id,v)).join("");
        document.body.append(menu);menu.style.left=Math.min(e.clientX,innerWidth-menu.offsetWidth-8)+"px";menu.style.top=Math.max(0,Math.min(e.clientY,innerHeight-menu.offsetHeight-8))+"px";
        menu.onclick=event=>{menu.remove();command(event.target.dataset.cmd)}
    }
    async function command(id){
        if(!current||current!==state.monthPlan||saving)return;
        if(id==="focus"){document.body.classList.toggle("planning");return}
        if(id==="save"){if(!$("btnSaveMonth").disabled)saveMonthPlan();return}
        if(id==="colors"){pref("color",table.classList.toggle("color")?"1":"0");status();return}
        if(id==="palette"){$("palette").hidden=!$("palette").hidden;brush=null;status();return}
        if(id==="stop"){brush=null;status();return}
        if(id==="totals"){table.classList.toggle("totals");summary();return}
        if(id==="next"||id==="prev"){
            if(!issues.length||state.detailDirty)return;
            const i=issues.indexOf(active),x=issues[(i+(id==="next"?1:i<0?0:-1)+issues.length)%issues.length];
            select([x],x,true);anchor=x;activate(x);x.scrollIntoView({block:"center",inline:"center"});return
        }
        if(id==="copy"||id==="paste"){
            if(!active)return;
            const plan=current,target=active;
            try{if(id==="copy")await navigator.clipboard.writeText(copyText());
                else {const text=await navigator.clipboard.readText();if(plan===current&&target.isConnected)paste(text,target)}}
            catch{$("feedback").textContent=t("Use Ctrl+C ou Ctrl+V na grade.","Ctrl+C / Ctrl+V を使用してください。")}
            return
        }
        if(id==="swap"){
            const [left,right]=[...selected];
            if(left&&right&&left.col===right.col&&!special(left)&&!special(right)&&left.value&&right.value&&
                !unknown(left,right.value)&&!unknown(right,left.value))
                batchPlan([[left,right.value],[right,left.value]],true);
            return
        }
        if(id==="detail"){document.body.classList.remove("planning");$("selectedDetailHost").scrollIntoView();return}
        if(state.detailDirty)return warnDay();
        if($("btnSaveMonth").disabled)return;
        if(id==="undo"||id==="redo"){history(id==="undo");return}
        if(id==="erase"||id.startsWith("local-")){
            const next=id==="erase"?"":code(locals.find(l=>String(l.id)===id.slice(6)).shortCode);
            const fill=brush===null&&selected.size>1;brush=next;if(fill)paint();status();return
        }
        if(!active){$("feedback").textContent=t("Selecione uma célula.","セルを選択してください。");return}
        if(id==="edit")edit(active);
        if(id==="clear")batchPlan([...selected].map(c=>[c,""]),false,true);
        if(id==="cycle"||id==="reuse")openWizard(id);
        if(["right","down","yesterday"].includes(id)){
            const b=bounds(), pairs=[];
            for(const c of selected){
                const src=id==="right"?c.row.cells[b.left]:id==="down"?visible[b.top].cells[c.col]:c.row.cells[c.col-1];
                if(src&&!special(src)&&src.value)pairs.push([c,src.value])
            }
            batchPlan(pairs,id==="yesterday")
        }
    }
    function batchPlan(pairs,preview=false,excel=false,prefix=""){
        const valid=[];let locked=0,out=0,invalid=0,replace=0;
        for(const [c,v] of pairs){
            if(!c){out++;continue}
            if(protectedCell(c)||(!excel&&special(c))){locked++;continue}
            if(c.value===v)continue;
            if(unknown(c,v)){invalid++;if(!excel||leadership(v)||c.hasAttribute("data-relief"))continue}
            if(c.value)replace++;
            valid.push([c,v])
        }
        const info=prefix+t(`${valid.length-replace} novas · ${replace} substituições · ${locked} protegidas · ${invalid} desconhecidas · ${out} fora`,`新規 ${valid.length-replace} · 変更 ${replace} · 保護 ${locked} · 不明 ${invalid} · 範囲外 ${out}`);
        $("feedback").textContent=info;
        if(preview||invalid||out||locked&&valid.length||filters&&valid.length>1)return previewBatch(valid,info);
        apply(valid)
    }
    function dialog(title,content){
        $("shortcutHelp")?.dismiss();
        const d=document.createElement("dialog");d.className="edit-dialog";
        d.innerHTML=`<div class="edit-bar"><h2>${title}</h2><button class="dismiss" aria-label="${t("Fechar","閉じる")}">×</button></div>${content}`;
        d.querySelector(".dismiss").onclick=()=>d.close();d.onclose=()=>d.remove();document.body.append(d);d.showModal();return d
    }
    function previewBatch(valid,info){
        const plan=current,persons=unique(valid.map(([c])=>c.row)),days=unique(valid.map(([c])=>c.col+1)).sort((a,b)=>a-b);
        const map=new Map(valid);
        const d=dialog(t("Conferir alterações","変更の確認"),`<p>${current.monthIso} · ${persons.length} ${t("operadores","名")} · ${info}</p>
        <div class="preview"><table><thead><tr><th>${t("Operador","作業者")}</th>${days.map(i=>`<th>${i}</th>`).join("")}</tr></thead><tbody>${persons.map(r=>`<tr><th>${escapeHtml(r.op.name)} · ${esc(r.id)}</th>${days.map(i=>{const c=r.cells[i-1];return map.has(c)?`<td style="background:${tint(map.get(c))}">${c.value?escapeHtml(c.value)+" → ":""}${escapeHtml(map.get(c)||"∅")}</td>`:"<td>—</td>"}).join("")}</tr>`).join("")}</tbody></table></div>
        <div class="edit-bar"><button id="commitPreview" ${valid.length?"":"disabled"}>${t("Confirmar alterações","変更を適用")}</button><button id="cancelPreview">${t("Cancelar","キャンセル")}</button></div>`);
        $("cancelPreview").onclick=()=>d.close();
        $("commitPreview").onclick=()=>{if(plan===state.monthPlan&&!saving){apply(valid);document.querySelector("#cycleWizard")?.close()}d.close()}
    }
    function board(data){
        if(saving)state.detailDirty=false;
        for(const row of flattenBoardRows(data)){
            const r=rows.find(x=>x.id===row.codigoFJ);
            if(r){r.daily=row;r.tr.querySelector(".operator-meta").textContent=[r.id,r.op.nameJp,row.pairKey].filter(Boolean).join(" · ")}
        }
        if(current===state.monthPlan)summary()
    }
    function filter(){
        const term=code($("findOp").value),quick=+$("quick").value;
        filters=!!term||!!quick;
        visible=rows.filter(r=>{
            const c=r.cells[state.selectedDay-1],v=c?.value||"";
            const local=locals.find(l=>code(l.shortCode)===v.replace(/#$/,""));
            const text=[r.id,r.op.name,r.op.nameJp,r.op.groupName,r.meta.groupName,r.daily?.profileCode,r.meta.isLeader?"GL":"",v,local?.name,local?.area].join(" ");
            const ok=code(text).includes(term)&&[true,c&&!v&&!protectedCell(c),c?.hasAttribute("data-relief"),v.endsWith("#"),r.cells.some(changed),r.cells.some(x=>x.classList.contains("invalid")||x.classList.contains("review-cell")||!x.value&&!protectedCell(x)),r.meta.canLead||r.meta.isLeader][quick];
            r.tr.hidden=!ok;return ok
        });
        for(const g of table.querySelectorAll(".group-row")){
            let tr=g.nextElementSibling;while(tr?.hidden&&!tr.classList.contains("group-row"))tr=tr.nextElementSibling;
            g.hidden=!tr||tr.classList.contains("group-row")
        }
        brush=null;anchor=null;select([],null);summary()
    }
    function distribution(){
        const area=$("summaryArea").value,n=byDay[state.selectedDay-1];
        if(!n)return;
        $("localTotals").lastChild.innerHTML="<b>"+t("Dia ","日 ")+state.selectedDay+"</b> "+
            locals.filter(l=>!area||l.area===area).map(l=>`<span title="${esc(l.name)}">${escapeHtml(l.shortCode)} × ${n.locals.get(code(l.shortCode))||0}</span>`).join(" ")
    }
    function lockDetail(cell,dirty=changedCells().length){
        const host=$("selectedDetailHost");
        host.inert=!!dirty||!state.monthPlan||$("btnSaveMonth").disabled||
            state.board?.dateIso!==getSelectedDateIso()||!!cell?.classList.contains("external");
        $("movementLog").inert=host.inert;
        $("dailyHint").hidden=!dirty;
    }
    function summary(){
        if(!current||current!==state.monthPlan)return;
        const counts=current.days.map(()=>({assigned:0,empty:0,yukyu:0,relief:0,training:0,kousu:0,locals:new Map()}));
        issues=[];let dirty=0;
        for(const r of rows){
            for(const c of r.cells){
                if(changed(c))dirty++;
                if(c.dataset.target ? findLocalMeta(+c.dataset.target)?.sectorId!==current.sectorId : c.classList.contains("external"))continue;
                const n=counts[c.col],v=c.dataset.target?findLocalMeta(+c.dataset.target)?.shortCode:c.value;
                if(absent(c)){if(v==="有"||/^yukyu$/i.test(c.origStatus))n.yukyu++;continue}
                if(off(v))continue;
                if(!v)n.empty++;
                if(!v||unknown(c,v)){if(!r.tr.hidden&&!c.readOnly)issues.push(c);continue}
                if(!changed(c)&&c.plan.localId&&c.plan.isLineupActive===false)continue;
                n.assigned++;
                if(c.plan.countsTowardKousu!==false&&!v.endsWith("#"))n.kousu++;
                if(v.endsWith("#")&&!c.plan.hasTrainer&&!r.tr.hidden)issues.push(c);
                if(c.hasAttribute("data-relief"))n.relief++;if(v.endsWith("#"))n.training++;
                const k=v.replace(/#$/,"");n.locals.set(k,(n.locals.get(k)||0)+1)
            }
        }
        $("review").textContent=t(`${dirty} alterações · ${issues.length} a revisar`,`変更 ${dirty} · 確認 ${issues.length}`);
        $("btnSaveMonth").classList.toggle("has-changes",dirty>0);
        lockDetail(rows.find(r=>r.id===state.selectedOperatorCodigoFJ)?.cells[state.selectedDay-1],dirty);
        $("editTools").querySelector('[data-cmd=save]').classList.toggle("has-changes",dirty>0);
        $("selectedDetailHost").title=dirty?t("Salve o mês para editar o dia.","先に月間計画を保存してください。"):"";
        if(table.classList.contains("totals")){
            const metrics=[[t("Escalados","配置済"),"assigned"],[t("Sem local","未配置"),"empty"],["Yukyu","yukyu"],["Relief","relief"],[t("Treino","研修"),"training"],["Kousu","kousu"]];
            byDay=counts;
            table.createTFoot().innerHTML=metrics.map(([name,key])=>`<tr><th colspan="2">${name}</th>${counts.map(x=>`<td>${x[key]}</td>`).join("")}</tr>`).join("");
            $("plannerMeta").textContent=t("Totais de todos os operadores do mês","月間全員の合計");
            $("localTotals").hidden=false;distribution()
        }else{$("localTotals").hidden=true;table.deleteTFoot();$("plannerMeta").textContent=t("Arraste para selecionar · F2 editar · Esc sair da paleta","ドラッグで選択 · F2 編集 · Esc 終了")}
        status()
    }


    // Templates store local IDs and durations only. Never copy attendance or movement records.
    function previous(data){
        const d=new Date(current.year,current.month-2,1);
        if(!$("cycleWizard")||current!==state.monthPlan||data.sectorId!==current.sectorId||data.shiftId!==current.shiftId||
           data.year!==d.getFullYear()||data.month!==d.getMonth()+1)return;
        oldPlan=data;$("wizardNote").textContent=t("Mês anterior carregado","前月読込済")+" · "+data.monthIso
    }
    function openWizard(mode){
        const b=bounds(),days=current.days.length;
        const chosen=visible.filter(r=>r.cells.some(c=>selected.has(c)));
        const key="cycles."+current.sectorId+"."+current.shiftId;
        let models=[],steps=[],dragIndex;
        try {
            const saved=JSON.parse(pref(key)||"[]");
            if(Array.isArray(saved))models=saved.filter(m=>typeof m?.name==="string"&&Array.isArray(m.steps));
        } catch { /* Continue with the current selection if browser storage is unavailable. */ }
        for(const c of chosen[0].cells.slice(b.left,b.right+1)){
            if(!selected.has(c)||special(c))continue;
            const local=locals.find(l=>code(l.shortCode)===c.value&&canUse(c.row,l));
            if(!local)continue;
            if(steps.at(-1)?.id===local.id)steps.at(-1).days++;else steps.push({id:local.id,days:1})
        }
        const opts=items=>items.map(([id,name])=>`<option value="${esc(String(id))}">${escapeHtml(name)}</option>`).join("");
        const pick=(id,label,items)=>`<label>${label}<select id="${id}">${opts(items)}</select></label>`;
        const num=(id,label,value,max=days,min=1)=>`<label>${label}<input type="number" id="${id}" min="${min}" max="${max}" value="${value}" required></label>`;
        const check=(id,label,on=false)=>`<label><input type="checkbox" id="${id}" ${on?"checked":""}> ${label}</label>`;
        const d=dialog(t("Planejar distribuição","配置計画"),`<form id="wizardForm">
        <div class="edit-bar">
        ${pick("kind",t("Origem","元"),[["cycle",t("Ciclo","サイクル")],["reuse",t("Intervalo / operador","範囲・作業者")],["week",t("Semana","週間")],["previous",t("Mês anterior · mesmo dia","前月同日")],["weekday",t("Mês anterior · dia da semana","前月同曜日")]])}
        ${pick("scope",t("Destino","対象"),[["selected",t("Selecionados","選択者")],["one",t("Operador ativo","現在の作業者")],["group",t("Grupo visível","表示グループ")],["all",t("Todos visíveis","表示全員")]])}
        ${num("fromDay",t("De","開始"),b.left+1)}${num("toDay",t("Até","終了"),b.right>b.left?b.right+1:days)}
        ${btn("end",t("Fim do mês","月末"))}</div>
        <div id="cycleControls"><div class="edit-bar"><select id="models" aria-label="${t("Modelos","テンプレート")}"></select>
        <input id="modelName" maxlength="48" placeholder="${t("Nome do modelo","テンプレート名")}">
        ${btn("store",t("Salvar modelo","保存"))}${btn("duplicate",t("Duplicar","複製"))}${btn("remove",t("Excluir","削除"))}</div>
        <div id="steps"></div><div class="edit-bar">${btn("add",t("+ Etapa","＋工程"))}<strong id="cycleLength"></strong></div>
        <div class="edit-bar">${num("firstStage",t("Etapa inicial","開始工程"),1,100)}
        ${num("startOffset",t("Avanço inicial","開始ずれ"),0,366,0)}
        ${pick("stagger",t("Defasagem","ずらし"),[["same",t("Sem defasagem","なし")],["days",t("Por dias","日数")],["steps",t("Por etapas","工程数")],["custom",t("Individual em dias","個別日数")]])}
        ${num("offset",t("Passo","間隔"),1,366,0)}
        ${pick("advance",t("Contagem","カウント"),[["calendar",t("Dias corridos","暦日")],["eligible",t("Só dias elegíveis","対象日のみ")]])}</div></div>
        <div class="edit-bar" id="copyControls">${num("srcDay",t("Origem de","コピー元開始"),b.left+1)}${num("srcEnd",t("Até","終了"),b.right+1)}
        ${pick("sourceOp",t("Copiar de","コピー元"),[["",t("Cada operador","各自")],...visible.map(r=>[r.id,r.op.name+" · "+r.id])])}</div>
        <div class="edit-bar">${check("emptyOnly",t("Somente vazias","空欄のみ"),true)}${check("skipSunday",t("Pular domingos","日曜除外"))}
        ${check("skipBlank",t("Pular dias sem escala","未配置を除外"))}</div>
        <small>${t("Folga, ausência, Shukkin, treino e bloqueios são preservados. A grade não distingue feriados sem marcação.","休み・欠勤・休日出勤・研修・保護セルは保持。未登録の祝日は識別できません。")}</small>
        <div id="targets"></div><p id="wizardNote" role="status"></p>
        <button class="primary" type="submit">${t("Pré-visualizar","プレビュー")}</button></form>`);
        d.id="cycleWizard";$("kind").value=mode;
        const note=msg=>$("wizardNote").textContent=msg;
        const targets=()=>({selected:chosen,one:[active.row],group:visible.filter(r=>r.op.groupId===active.row.op.groupId),all:visible})[$("scope").value];
        function renderTargets(){
            $("targets").innerHTML=targets().map((r,i)=>`<label>${escapeHtml(r.op.name)} · ${esc(r.id)} <input type="number" min="0" max="366" value="0" id="delta${i}" ${$("stagger").value==="custom"?"":"hidden"}></label>`).join("")
        }
        function modelList(i=-1){
            $("models").innerHTML=opts([[-1,t("Novo modelo","新規")],...models.map((m,k)=>[k,m.name])]);$("models").value=i
        }
        function draw(){
            $("steps").innerHTML=steps.map((s,i)=>`<div class="edit-bar step" draggable="true" data-index="${i}"><strong>⠿ ${i+1}</strong>
            <select aria-label="${t("Local","場所")}" required>${opts([["",t("Escolher local","場所選択")],...locals.map(l=>[l.id,l.shortCode+" · "+l.name])])}</select>
            ${num("duration"+i,t("Dias","日数"),s.days,366)}${btn("up","↑")}${btn("down","↓")}${btn("clone",t("Duplicar","複製"))}${btn("drop","×",t("Excluir","削除"))}</div>`).join("");
            $("steps").querySelectorAll("select").forEach((el,i)=>el.value=steps[i].id||"");
            $("firstStage").max=Math.max(1,steps.length);length()
        }
        function length(){$("cycleLength").textContent=steps.reduce((a,s)=>a+s.days,0)+t(" dias"," 日")}
        function reorder(i,j){if(i>=0&&j>=0&&j<steps.length){steps.splice(j,0,steps.splice(i,1)[0]);draw()}}
        $("steps").oninput=e=>{
            const step=steps[+e.target.closest(".step").dataset.index];
            if(e.target.matches("select"))step.id=leadership(e.target.value)?e.target.value:+e.target.value;else step.days=+e.target.value;length()
        };
        $("steps").ondragstart=e=>{dragIndex=+e.target.closest(".step").dataset.index;e.dataTransfer.setData("text/plain",dragIndex)};
        $("steps").ondragover=e=>e.preventDefault();
        $("steps").ondrop=e=>{e.preventDefault();const dest=e.target.closest(".step");if(dest)reorder(dragIndex,+dest.dataset.index)};
        $("models").onchange=()=>{const m=models[+$("models").value];$("modelName").value=m?.name||"";steps=structuredClone(m?.steps||[]);draw()};
        function validSteps(){return steps.length&&steps.every(s=>locals.some(l=>l.id===s.id)&&Number.isInteger(s.days)&&s.days>0&&s.days<=366)}
        d.addEventListener("click",e=>{
            const id=e.target.dataset.cmd,i=+e.target.closest(".step")?.dataset.index;
            if(!id)return;
            if(id==="end")$("toDay").value=days;
            if(id==="add"){steps.push({id:0,days:1});draw()}
            if(id==="drop"){steps.splice(i,1);draw()}
            if(id==="clone"){steps.splice(i,0,{...steps[i]});draw()}
            if(id==="up"||id==="down")reorder(i,i+(id==="up"?-1:1));
            if(["store","duplicate","remove"].includes(id)){
                let idx=+$("models").value,name=$("modelName").value.trim();
                if(id==="remove"){
                    if(idx<0||!confirm(t("Excluir modelo?","削除しますか？")))return;
                    models.splice(idx,1);idx=-1;$("modelName").value=""
                }else{
                    if(!name||!validSteps())return note(t("Informe o nome e etapas válidas.","名前と有効な工程が必要です。"));
                    if(id==="duplicate"){idx=-1;name+=" (2)"}
                    if(idx<0)idx=models.length;models[idx]={name,steps:structuredClone(steps)};$("modelName").value=name
                }
                const data=JSON.stringify(models);note(pref(key,data)===data?t("Modelos atualizados neste computador.","この端末に保存しました。"):t("Falha ao salvar.","保存できません。"));modelList(idx)
            }
        });
        function update(){
            const kind=$("kind").value,cycle=kind==="cycle",prev=["previous","weekday"].includes(kind);
            $("cycleControls").hidden=!cycle;$("copyControls").hidden=cycle||prev;
            for(const box of [$("cycleControls"),$("copyControls")])box.querySelectorAll("input,select").forEach(el=>el.disabled=box.hidden);
            $("srcEnd").disabled=kind!=="reuse";
            if(kind==="week")$("srcEnd").value=Math.min(days,+$("srcDay").value+6);
            $("offset").disabled=!cycle||["custom","same"].includes($("stagger").value);
            note("");if(prev&&!oldPlan)post({action:"previous_plan",year:current.year,month:current.month,sectorId:current.sectorId,shiftId:current.shiftId});
            renderTargets()
        }
        $("kind").onchange=$("scope").onchange=$("stagger").onchange=$("srcDay").onchange=update;
        $("wizardForm").onsubmit=e=>{
            e.preventDefault();
            const kind=$("kind").value,from=+$("fromDay").value,to=+$("toDay").value;
            const cycle=kind==="cycle",prev=["previous","weekday"].includes(kind);
            if(from>to||(!cycle&&!prev&&+$("srcDay").value>+$("srcEnd").value))return note(t("Confira o período.","期間を確認してください。"));
            if(prev&&!oldPlan)return note(t("Aguarde o mês anterior.","前月を読込中です。"));
            if(cycle&&!validSteps())return note(t("Adicione etapas válidas.","有効な工程を追加してください。"));
            const sequence=cycle?steps.flatMap(s=>Array(s.days).fill(locals.find(l=>l.id===s.id))):[];
            const pairs=[],prior=new Map(flattenMonthOperators(oldPlan).map(r=>[r.codigoFJ,r]));
            let skipped=0;
            targets().forEach((r,i)=>{
                const step=+$("offset").value, stagger=$("stagger").value;
                const stage=cycle?(+$("firstStage").value-1+(stagger==="steps"?i*step:0))%steps.length:0;
                let cursor=steps.slice(0,stage).reduce((sum,s)=>sum+s.days,0)+ +$("startOffset").value+(stagger==="days"?i*step:stagger==="custom"?+$("delta"+i).value:0);
                for(let day=from;day<=to;day++){
                    const c=r.cells[day-1],sunday=new Date(current.year,current.month-1,day).getDay()===0;
                    const excluded=special(c)||($("skipSunday").checked&&sunday)||($("skipBlank").checked&&!c.value);
                    if(excluded){skipped++;if($("advance").value==="calendar")cursor++;continue}
                    let v;
                    if(cycle){
                        const local=sequence[cursor++%sequence.length];
                        if(!canUse(r,local)){skipped++;continue}
                        v=code(local.shortCode)
                    }else if(prev){
                        let index=day-1;
                        if(kind==="weekday")index+=(new Date(current.year,current.month-1,1).getDay()-new Date(oldPlan.year,oldPlan.month-1,1).getDay()+7)%7;
                        const src=prior.get(r.id)?.cells[index];
                        if(!src||src.isHolidayWork||src.isTrainee||src.pairKey||/^(有|欠|休)$/.test(src.assignmentCode)||!src.isLineupActive||(!src.localId&&!leadership(src.assignmentCode))||src.sourceSectorId&&src.sourceSectorId!==current.sectorId){skipped++;continue}
                        const local=locals.find(l=>l.id===(leadership(src.assignmentCode)?code(src.assignmentCode):src.localId)&&canUse(r,l));
                        if(!local){skipped++;continue}v=code(local.shortCode)
                    }else{
                        const start=+$("srcDay").value,end=+$("srcEnd").value;
                        const source=visible.find(x=>x.id===$("sourceOp").value)||r;
                        const src=source.cells[start-1+(day-from)%(end-start+1)];
                        if(!src||special(src)||!src.value||unknown(src,src.value)){skipped++;continue}
                        v=src.value
                    }
                    if(!($("emptyOnly").checked&&c.value))pairs.push([c,v]);else skipped++
                }
            });
            batchPlan(pairs,true,false,t(`${from}–${to} · ${skipped} preservadas · `,`${from}–${to} · 保持 ${skipped} · `))
        };
        modelList();draw();update()
    }
    return {bind,mount,lockDetail,syncActive:()=>{if(!active&&!filters&&current===state.monthPlan)jump(state.selectedOperatorCodigoFJ,state.selectedDay)},allow,saved,notified:()=>{if(saving&&!["save_month_plan","save_assignment"].includes(saving))saved()},resetPending,acceptBoard:()=>!!saving,board,transfer,jump,warnDay,previous,close:()=>guard(()=>post({action:"allow_close"}))};
})();
