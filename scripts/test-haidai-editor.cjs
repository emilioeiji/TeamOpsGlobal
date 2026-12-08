// Optional UI regression suite. Run from the repository root with Edge and playwright-core available.
// Uses only synthetic records and an in-memory WebView bridge, never the installation database.
const {chromium} = require(process.env.PLAYWRIGHT_CORE || 'playwright-core');
const {pathToFileURL}=require('node:url');
const assert=require('node:assert/strict');
const path=require('node:path');
const fs=require('node:fs');
const root=process.env.HAIDAI_SCREENSHOTS;
if(root)fs.mkdirSync(root,{recursive:true});
async function scenario(browser,name,test,scale=1){
 const page=await browser.newPage({viewport:{width:1920/scale,height:1080/scale},deviceScaleFactor:scale});
 try{

 page.setDefaultTimeout(4000);
 const errors=[];
 page.on('pageerror',e=>{console.log(e.message);errors.push(e.message)});
 await page.addInitScript(()=>{window.chrome??={};window.outbound=[];window.chrome.webview=new EventTarget();window.chrome.webview.postMessage=m=>outbound.push(m);});
 const go=async name=>page.goto(pathToFileURL('TeamOps.UI/ui/'+name+'/index.html').href);
 const send=async(type,data)=>page.evaluate(payload=>chrome.webview.dispatchEvent(new MessageEvent('message',{data:payload})),{type,data});

 await go('haidai');

const ops=Array.from({length:30},(_,i)=>({codigoFJ:'FJ'+(100+i),name:['Ana Ito','Bruno Lima','Carlos Aoki','Diego Alves','Eduardo Mori','Fábio Sato','Gabriel Ono','Hugo Kato','Irene Tanaka','José Saito'][i%10]+' '+(1+Math.floor(i/10)),nameJp:'田中',sectorId:1,linkedSectorIds:i===29?[2]:[],groupId:1,isLeader:!i,shiftId:1}));
const init={locale:'pt-BR',currentUser:'Planejamento',currentOperatorName:'Equipe A',defaults:{sectorId:1,shiftId:1,monthIso:'2026-12',dateIso:'2026-12-01'},sectors:[{id:1,name:'DAD',canEdit:true},{id:2,name:'APL',canEdit:true}],operators:ops,shifts:[{id:1,name:'Hirukin'},{id:2,name:'Yakin'}],locals:['A1','A2','B1','B2','INS','EMB'].map((shortCode,i)=>({id:i+1,name:['Montagem 1','Montagem 2','Linha 1','Linha 2','Inspeção','Embalagem'][i],shortCode,sectorId:1}))};
const days=Array.from({length:31},(_,i)=>i+1),plan={year:2026,month:12,monthIso:'2026-12',sectorId:1,shiftId:1,days,groups:[{groupId:1,groupName:'Equipe A',operators:ops.map((op,i)=>({...op,cells:days.map(day=>({day,assignmentCode:day>18?'':day%7===6?'休':init.locals[(Math.floor((day-1)/2)+i)%6].shortCode,isRelief:i===29,revision:'empty'}))}))}]};
const board={dateIso:'2026-12-01',sectorId:1,shiftId:1,summary:{operatorCount:30,assignedCount:30},groups:[{groupName:'Equipe A',rows:ops.map(o=>({...o,movements:[]}))}]};
await send('init',init);await send('month_plan',plan);await send('board',board);
const snap=async name=>root&&page.screenshot({path:path.join(root,name+'.png')});const cell=(r,d)=>page.locator('.plan-cell[data-op="FJ'+(100+r)+'"][data-day="'+d+'"]');const size=()=>page.evaluate(()=>{let w=document.querySelector('.planner-wrap');return [w.clientWidth,w.scrollWidth,w.getBoundingClientRect().top,document.documentElement.scrollWidth]});
 await test({page,send,init,plan,board,snap,cell,size});
 assert.deepEqual(errors,[]);console.log(name,'OK')
 }finally{await page.close()}
}
(async()=>{
 const browser=await chromium.launch({channel:'msedge',headless:true});
 try{
 for(const scale of [1,1.25,1.5]){
 await scenario(browser,'Full HD '+scale,async({size,snap})=>{
 const [width,scroll]=await size();assert.equal(width,scroll);
 await snap(scale===1?'depois':'escala-'+scale*100);
 },scale)
 }
await scenario(browser,'larguras',async({page,send,init,plan,board,snap,cell,size})=>{
for(const [width,height,scale] of [[1920,1080,1],[1536,864,1.25],[1280,720,1.5],[1366,768,1],[1600,900,1],[2560,1440,1],[3840,2160,1]]){
await page.setViewportSize({width,height}); const [w,s,,body]=await size();assert.equal(w,s);assert.equal(body,width);await snap(width===1920?'depois':'tela-'+width);}
});
await scenario(browser,'edicao',async({page,send,init,plan,board,snap,cell,size})=>{
console.log(await size());let get=async(r,d)=>cell(r,d).inputValue();const key=k=>page.keyboard.press(k),cmd=id=>page.click('[data-cmd="'+id+'"]');const drag=async(a,b)=>{const x=await a.boundingBox(),y=await b.boundingBox();await page.mouse.move(x.x+x.width/2,x.y+x.height/2);await page.mouse.down();await page.mouse.move(y.x+y.width/2,y.y+y.height/2,{steps:5});await page.mouse.up()};
await drag(cell(0,19),cell(1,21));console.log(await page.innerText('#selection'));await cmd('palette');await cmd('local-1');assert.equal(await get(1,21),'A1');await snap('paleta');await cmd('undo');assert.equal(await get(1,21),'');await cmd('redo');await key('Escape');await cell(0,19).click();await key('Shift+ArrowRight');await drag(page.locator('.grip'),cell(0,26));assert.equal(await get(0,26),'A1');await snap('arraste');await key('Control+z');assert.equal(await get(0,26),'');await key('Control+y');assert.equal(await get(0,26),'A1');
});
await scenario(browser,'ciclo',async({page,send,init,plan,board,snap,cell,size})=>{
const cmd=id=>page.click('[data-cmd="'+id+'"]');await cell(0,1).click();await cell(0,4).click({modifiers:['Shift']});await cmd('cycle');await page.click('[data-cmd=add]');await page.selectOption('.step:last-child select','3');await page.fill('#duration2','2');await page.selectOption('#stagger','steps');await page.selectOption('#scope','all');await page.click('[data-cmd=end]');await page.uncheck('#emptyOnly');await page.fill('#modelName','Rotação A');await page.click('[data-cmd=store]');await snap('ciclo');await page.click('#wizardForm .primary');await snap('previa');console.log(await page.innerText('.edit-dialog:last-of-type p'));await page.click('#commitPreview');console.log(await cell(10,1).inputValue(),await cell(0,31).inputValue());await cmd('undo');assert.equal(await cell(0,31).inputValue(),'');await cmd('redo');await cmd('totals');await snap('resumo');await page.click('#btnSaveMonth');console.log(await page.evaluate(()=>outbound.at(-1).cells?.length))
});
await scenario(browser,'dez',async({page,send,init,plan,board,snap,cell,size})=>{
const cmd=id=>page.click('[data-cmd="'+id+'"]');await cell(0,1).click();await cell(3,4).click({modifiers:['Shift']});console.log(await page.innerText('#selection'));await cmd('cycle');await cmd('add');await page.selectOption('.step:last-child select','3');await page.fill('#duration2','2');await page.selectOption('#stagger','steps');await cmd('end');await page.uncheck('#emptyOnly');await snap('dez');await page.click('#wizardForm .primary');assert.equal(await page.locator('.preview tbody tr').count(),10);await snap('dez-previa');await page.click('#commitPreview');assert.equal(await cell(10,1).inputValue(),'A2');assert.equal(await cell(20,1).inputValue(),'B1');assert.equal(await cell(0,6).inputValue(),'休');assert.equal(await cell(0,31).inputValue(),'A1');assert.equal(await cell(13,31).inputValue(),'');await cmd("undo");assert.equal(await cell(0,31).inputValue(),'');console.log('ten ok')
});
await scenario(browser,'excel',async({page,send,init,plan,board,snap,cell,size})=>{

const read=(i,d)=>cell(i,d).inputValue(),press=k=>page.keyboard.press(k),btn=id=>page.click('[data-cmd="'+id+'"]');
const paste=async (c,text)=>c.evaluate((el,text)=>{const d=new DataTransfer();d.setData("text/plain",text);const before=performance.now();el.dispatchEvent(new ClipboardEvent('paste',{clipboardData:d,bubbles:true,cancelable:true}));return performance.now()-before},text);
const all=Array.from({length:30},(_,i)=>Array(31).fill(i%2?'B1':'A2').join('\t')).join('\r\n');
await cell(0,1).click();console.log("paste ms",await paste(cell(0,1),all));
assert.equal(await read(10,31),'B1');assert.equal(await read(0,31),'A2');
await press('Control+z');assert.equal(await read(10,31),'');await press('Control+Shift+z');assert.equal(await read(10,31),'B1');
await page.selectOption('#shiftPicker','2');await page.click('#sectorDialog [value=cancel]');assert.equal(await page.inputValue('#shiftPicker'),'1');
await page.fill('#monthPicker','2027-01');await page.click('#sectorDialog [value=cancel]');assert.equal(await page.inputValue('#monthPicker'),'2026-12');
await page.selectOption('#sectorPicker','2');await page.click('#sectorDialog [value=cancel]');
await send('request_close',{});await page.click('#sectorDialog [value=cancel]');
await cell(0,1).click();await press('Control+s');await page.waitForFunction(()=>outbound.some(x=>x.action==='save_month_plan'));
let msg=await page.evaluate(()=>outbound.findLast(x=>x.action==='save_month_plan'));console.log('saved',msg.cells.length);assert(msg.cells.length>700);
for(const c of msg.cells)plan.groups[0].operators.find(o=>o.codigoFJ===c.operatorCodigoFJ).cells[c.day-1].assignmentCode=c.assignmentCode;
await send('month_plan',plan);await send('board',board);await send('month_saved',{});assert.equal(await read(10,31),'B1');assert(await page.isDisabled('[data-cmd=undo]'));
const op=plan.groups[0].operators[0];Object.assign(op.cells[1],{assignmentCode:'有',status:'Yukyu'});Object.assign(op.cells[2],{assignmentCode:'欠',status:'Falta'});Object.assign(op.cells[3],{assignmentCode:'A1#',isTrainee:true});Object.assign(op.cells[4],{assignmentCode:'B2',isHolidayWork:true});Object.assign(plan.groups[0].operators[29].cells[1],{assignmentCode:'B2',sourceSectorId:2,isRelief:true});
await send('month_plan',plan);await cell(0,1).click();await paste(cell(0,1),'INS\tB2\tA2\tA1#\tB2\t休\t\tZZ');await page.click('#commitPreview');assert.equal(await read(0,2),'有');assert.equal(await read(0,3),'欠');assert.equal(await read(0,6),'休');assert.equal(await read(0,7),'');await btn('undo');
await cell(29,2).click();await press('F2');await page.click('#reliefDialog [value=cancel]');
await page.fill('#findOp','FJ100');await page.selectOption('#quick','0');assert.equal(await page.locator('.operator-cell:visible').count(),1);
await page.fill('#findOp','');await page.selectOption('#quick','6');assert.equal(await page.locator('.operator-cell:visible').count(),1);
await page.selectOption('#quick','0');await cell(0,1).click();await press('Tab');await press('Shift+Tab');await press('ArrowDown');await press('Enter');await press('ArrowRight');assert.equal(await page.evaluate(()=>document.activeElement.dataset.op),'FJ120');
await cell(0,10).click();await press('F2');await page.keyboard.type("B1");await press('Escape');assert.equal(await read(0,10),'A2');
await cell(0,15).click();await cell(10,15).click({modifiers:['Control']});await cell(0,15).click({button:'right'});await page.click('[data-cmd=swap]');await page.click('#cancelPreview');
await btn('reuse');await page.selectOption('#kind','week');await page.fill('#srcDay','1');await page.fill('#toDay','21');await page.uncheck('#emptyOnly');await page.click('#wizardForm .primary');await page.click('#cancelPreview');
await page.selectOption('#kind','previous');const last=structuredClone(plan);last.month=11;last.monthIso='2026-11';for(const o of last.groups[0].operators)for(const c of o.cells){c.localId=3;c.isLineupActive=true}
await send('previous_plan',last);await page.click('#wizardForm .primary');await page.click('#commitPreview');assert.equal(await read(0,15),'B1');
await btn('undo');await press('F11');assert(await page.locator('body.planning').count());await press('F11');
await send('request_close',{});await page.waitForFunction(()=>outbound.some(x=>x.action==='allow_close'));console.log('OK')

});
await scenario(browser,'permissoes',async({page,send,init,plan,board,snap,cell,size})=>{
const cmd=id=>page.click('[data-cmd="'+id+'"]');
await cell(0,19).click();await page.keyboard.type("a2");await page.keyboard.press("Enter");assert.equal(await cell(0,19).inputValue(),"A2");
await cell(0,19).click();await page.keyboard.press('Delete');assert.equal(await cell(0,19).inputValue(),"");
await page.keyboard.press("Control+z");assert.equal(await cell(0,19).inputValue(),"A2");
await page.selectOption('#sectorPicker','2');await page.click('#sectorDialog [value=save]');await page.waitForFunction(()=>outbound.at(-1).action==='save_month_plan');await send("error",{});assert.equal(await page.inputValue('#sectorPicker'),'1');assert.equal(await cell(0,19).inputValue(),"A2");
await page.selectOption('#sectorPicker','2');await page.click('#sectorDialog [value=save]');await page.waitForFunction(()=>document.querySelector("main").inert);await send("month_plan",plan);await send("board",board);await send("month_saved",{});assert.equal(await page.inputValue('#sectorPicker'),'2');assert.equal(await page.locator(".plan-cell").count(),0);
init.locale='ja-JP';init.sectors[0].canEdit=false;await send('init',init);await send('month_plan',plan);await send('board',board);assert(await page.isDisabled('[data-cmd="cycle"]'));assert(await page.evaluate(()=>document.querySelector("#selectedDetailHost").inert));assert(await cell(0,1).evaluate(c=>c.readOnly));console.log('guards ok')
});
await scenario(browser, "liderança e ajuda", async ({page,init,plan,board,send,cell,snap}) => {
    const help = page.locator("#shortcutHelp button");
    const panel = page.locator("#shortcutList");
    assert.equal(await page.locator("#rotationSeconds").count(), 0);
    await help.hover();
    await panel.hover();
    assert(await panel.isVisible());
    await help.click();
    for (const width of [1920, 1536, 1280]) {
        await page.setViewportSize({width, height:width*9/16});
        for (const fraction of [0, .5, 1]) {
            await page.locator(".planner-wrap").evaluate((w,f) => w.scrollTop=w.scrollHeight*f, fraction);
            assert(await panel.evaluate(el => {
                const b=el.getBoundingClientRect();
                return b.top>=0 && b.bottom<=innerHeight && b.left>=0 && b.right<=innerWidth &&
                    [12,b.height-12].every(y => el.contains(document.elementFromPoint(b.left+30,b.top+y)));
            }));
        }
    }
    await page.keyboard.press("Escape");
    assert(!await panel.isVisible());
    await page.setViewportSize({width:1920,height:1080});
    await page.click('[data-cmd="palette"]');
    await page.click('[data-cmd="local-GL"]');
    await cell(0,1).click();
    await page.keyboard.press("Escape");
    assert.equal(await cell(0,1).inputValue(),"GL");
    await cell(0,2).click();
    await cell(0,2).evaluate(el=>{
        const data=new DataTransfer();
        data.setData("text/plain","kl\tgl");
        el.dispatchEvent(new ClipboardEvent("paste",{clipboardData:data,bubbles:true,cancelable:true}));
    });
    assert.equal(await cell(0,2).inputValue(),"KL");
    assert.equal(await cell(0,3).inputValue(),"GL");
    await page.click('[data-cmd="cycle"]');
    assert.equal(await page.inputValue(".step select"),"KL");
    await page.uncheck("#emptyOnly");
    await page.click("#wizardForm .primary");
    await page.click("#commitPreview");
    assert.equal(await cell(0,31).inputValue(),"KL");
    await page.click('[data-cmd="undo"]');
    assert.equal(await cell(0,31).inputValue(),"");
    await send("month_plan",plan);
    board.dateIso="2026-12-02";
    board.groups[0].rows[0].isLineupActive=false;
    await send("board",board);
    const detail=page.locator("#selectedDetailHost");
    assert.equal(await detail.locator(".action-row button").count(),6);
    await detail.locator('[data-field="localId"]').selectOption("1");
    await detail.locator('[data-field="assignmentCode"]').fill("kl");
    assert.equal(await detail.locator('[data-field="localId"]').inputValue(),"");
    await detail.locator('[data-row-action="save"]').click();
    const request=await page.evaluate(()=>outbound.findLast(x=>x.action==="save_assignment"));
    assert.equal(request.assignmentCode,"KL");
    assert.equal(request.localId,null);
});
 }finally{await browser.close()}
})().catch(e=>{console.error(e);process.exitCode=1});
