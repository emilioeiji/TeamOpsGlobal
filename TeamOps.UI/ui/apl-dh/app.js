const $ = id => document.getElementById(id);
const today = new Date();
const date = new Date(today - today.getTimezoneOffset() * 60000).toISOString().slice(0,10);
$("from").value = $("to").value = date;
let data;
let limit = 60;
const esc = value => String(value ?? "").replaceAll("&","&amp;").replaceAll("<","&lt;").replaceAll(">","&gt;");
const stamp = value => value ? value.replace("T"," ") : "—";
const sumPads = lots => lots.reduce((n,l) => n + l.pads,0);
const matches = (value,id) => String(value).normalize("NFKC").toUpperCase().includes($(id).value.trim().normalize("NFKC").toUpperCase());
const group = (items,key) => Map.groupBy(items,key);

function load(action) {
    $("controls").inert = true;
    $("status").textContent = "Processando / 処理中…";
    window.chrome.webview.postMessage({action,from:$("from").value,to:$("to").value,shift:$("shift").value});
}
$("controls").onsubmit = event => {
    event.preventDefault();
    load(event.submitter?.value || "refresh");
};
window.chrome.webview.addEventListener("message", event => {
    $("controls").inert = false;
    const message = event.data;
    if (message.error) {
        $("status").textContent = message.error;
        return;
    }
    data = message.data;
    $("user").textContent = message.user;
    $("reference").textContent = new Date().toLocaleString(message.locale);
    $("last").textContent = "Importação / 取込 · " + (data.imported ? new Date(data.imported).toLocaleString(message.locale) : "—");
    for (const button of document.querySelectorAll("button[value$=import]")) button.hidden = !message.canEdit;
    $("status").textContent = data.batuake ? "" : "BATUAKE · evento pendente de confirmação / 工程未設定";
    limit = 60;
    render();
});

function stats(events) {
    const times = events.map(e => Date.parse(e.end));
    const first = Math.min(...events.map(e => Date.parse(e.start || e.end)));
    const last = Math.max(...times);
    const durations = events.filter(e => e.start && e.end >= e.start).map(e => Date.parse(e.end) - Date.parse(e.start));
    const minutes = durations.reduce((a,b) => a+b,0) / durations.length / 60000;
    return {
        rate: last > first ? (events.length * 3600000 / (last-first)).toFixed(2) : "—",
        duration: durations.length ? minutes.toFixed(1) : "—",
        first: events.map(e => e.start || e.end).sort()[0],
        last: events.map(e => e.end).sort().at(-1)
    };
}

function panel(name,events,lots) {
    const completed = events.filter(e => e.stage === name && e.end);
    const hourly = [...group(completed,e => e.end.slice(0,13))].sort(([a],[b]) => a.localeCompare(b));
    const peak = Math.max(1,...hourly.map(([,rows]) => rows.length));
    let accumulated = 0;
    const chart = hourly.map(([hour,rows]) => {
        accumulated += rows.length;
        return `<span>${hour.replace("T"," ")}h</span><meter min="0" max="${peak}" value="${rows.length}"></meter><b>${rows.length} · Σ ${accumulated}</b>`;
    }).join("");
    const people = [...group(completed,e => e.fj || e.operator)].map(([,rows]) => {
        const person = rows[0];
        const records = rows.flatMap(e => lots.get(e.batch));
        const metrics = stats(rows);
        const photo = person.fj && data.photos?.[person.fj];
        const stations = [...new Set(rows.map(e=>e.station).filter(Boolean))].join(", ");
        return `<article>${photo ? `<img alt="" src="${photo}">` : ""}<b>${esc(person.operator)} · ${esc(person.fj || "Pendente / 未照合")}</b>
            <small>${esc(stations)} ${rows.some(e=>e.conflict) ? "Conferir horário / 時刻確認" : ""}</small>
            <div>${rows.length} Bati · ${records.length} lotes / ロット · ${sumPads(records)} Pads</div>
            <small>${metrics.rate} Bati/h · Ø ${metrics.duration} min · ${esc([...new Set(rows.map(e=>e.equipment))].join(", "))}</small>
            <small>${stamp(metrics.first)} → ${stamp(metrics.last)}</small></article>`;
    }).join("");
    return `<section><h2>${name} · ${name === "BATUAKE" && !data.batuake ? "—" : completed.length}</h2>
        <div class="chart">${chart}</div>${people}</section>`;
}

function render() {
    if (!data) return;
    const lots = group(data.lots.filter(l => matches(l.lot,"lot")),l => l.batch);
    const events = data.stages.filter(e => lots.has(e.batch) && matches(e.batch,"batch") && matches(e.equipment,"equipment")
        && matches(e.operator + " " + (e.fj || ""),"person") && (!$("stage").value || e.stage === $("stage").value));
    const completed = events.filter(e => e.end);
    const batches = group(events,e => e.batch);
    const unique = [...new Set(completed.map(e => e.batch))];
    const records = unique.flatMap(key => lots.get(key));
    const totals = [["Lotes / ロット",records.length],["Pads / パット",sumPads(records)],["Bati / バッチ",unique.length],
        ["Etapas / 工程",completed.length],["Bati/h",stats(unique.map(key => batches.get(key).filter(e=>e.end).sort((a,b)=>a.end.localeCompare(b.end))[0])).rate],["Em curso / 処理中",events.length-completed.length]];
    $("totals").innerHTML = totals.map(([label,value]) => `<div>${label}<b>${value}</b></div>`).join("");
    $("panels").innerHTML = ["SHINSEKI","BATUAKE"].map(name => panel(name,events,lots)).join("");
    $("details").replaceChildren();
    for (const [batch,rows] of [...batches].slice(0,limit)) {
        const items = lots.get(batch);
        const detail = document.createElement("details");
        const summary = document.createElement("summary");
        summary.textContent = [batch,items.length + " lotes / ロット",sumPads(items) + " Pads",
            ...rows.map(e => [e.stage,e.equipment,e.operator,stamp(e.start),stamp(e.end),e.end ? stats([e]).duration + " min" : "Em curso / 処理中"].join(" · "))].join("  |  ");
        detail.append(summary);
        detail.ontoggle = () => {
            if (!detail.open || detail.children.length > 1) return;
            for (const item of items) {
                const original = document.createElement("pre");
                const fields = item.fields;
                original.textContent = [["Lote / ロット",0,7],["Batch",7,9],["SHINSEKI",9,14],["RACK",14,19],
                    ["Forno / 炉",19,26],["Pads · Embalagem / 袋詰め",26,29],["Batch · AE",29,fields.length]]
                    .map(([label,a,b]) => label + "  " + fields.slice(a,b).join(";")).join("\n");
                detail.append(original);
            }
        };
        $("details").append(detail);
    }
    $("more").hidden = batches.size <= limit;
}
$("more").onclick = () => { limit += 60; render(); };
$("filters").oninput = () => { limit = 60; render(); };
load("refresh");
