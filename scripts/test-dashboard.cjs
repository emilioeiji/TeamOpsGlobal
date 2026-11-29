// Lightweight WebView message/DOM contract checks. No browser or external dependencies required.
const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

function dashboard() {
    class Element {
        constructor() {
            this.classes = new Set(); this.events = {}; this.children = []; this.value = ''; this.textContent = '';
            this.classList = { add: x => this.classes.add(x), remove: x => this.classes.delete(x),
                contains: x => this.classes.has(x), toggle: (x, value) => value ? this.classes.add(x) : this.classes.delete(x) };
        }
        addEventListener(name, handler) { this.events[name] = handler; }
        setAttribute() {}
        appendChild(child) { this.children.push(child); }
        replaceChildren() { this.children = []; this.innerHTML = ''; }
        querySelector() { return this.children[0] || null; }
        closest() { return this.parent || (this.parent = new Element()); }
        get options() { return this.children; }
        set innerHTML(value) { this.markup = value; this.children = []; }
        get innerHTML() { return this.markup || ''; }
    }
    const html = fs.readFileSync(path.join(__dirname, '../TeamOps.UI/ui/dashboard/index.html'), 'utf8');
    const elements = new Map([...html.matchAll(/id="([^"]+)"/g)].map(m => [m[1], new Element()]));
    const buttons = [...html.matchAll(/<button[^>]*id="([^"]+)"[^>]*data-action="([^"]+)"/g)].map(m => {
        const el = elements.get(m[1]); el.dataset = { action: m[2] }; return el;
    });
    const body = new Element(), posted = [];
    const document = { body, documentElement: {}, title: '', addEventListener: (_, fn) => fn(),
        getElementById: id => elements.get(id), createElement: () => new Element(),
        querySelectorAll: selector => selector === '[data-action]' ? buttons : [] };
    const context = vm.createContext({ document, Intl, Date, console,
        window: { chrome: { webview: { postMessage: msg => posted.push(msg), addEventListener() {} } } } });
    vm.runInContext(fs.readFileSync(path.join(__dirname, '../TeamOps.UI/ui/dashboard/app.js'), 'utf8'), context);
    return { elements, posted, run: code => vm.runInContext(code, context),
        hydrate: payload => { context.incoming = payload; vm.runInContext('hydrateDashboard(incoming)', context); } };
}

function payload(sector = 1, enabled = true) {
    return { type: 'init', selectedSectorId: sector, locale: 'pt-BR',
        sectors: [{ id: 1, namePt: 'Primeiro' }, { id: 2, namePt: 'Segundo' }],
        resources: [{ buttonId: 'btnTasks', key: 'tasks', route: 'open:tasks', available: enabled, common: true, sectors: [sector] }],
        taskSummary: enabled ? { count: 3, items: [{ id: 1, description: 'Pendente', sectorNamePt: 'Primeiro' }] } : null,
        masterSummary: null, errors: [] };
}

test('unavailable resources hide their shortcuts, indicators and pending sections', () => {
    const ui = dashboard(); ui.hydrate(payload(1, false));
    assert.ok(ui.elements.get('btnTasks').classList.contains('hidden'));
    assert.ok(ui.elements.get('lblOpenTasks').closest().classList.contains('hidden'));
    assert.ok(ui.elements.get('pendingTasksList').closest().classList.contains('hidden'));
    ui.hydrate(payload(2, true));
    assert.equal(ui.elements.get('btnTasks').classList.contains('hidden'), false);
    assert.equal(ui.elements.get('lblOpenTasks').textContent, 3);
});

test('changing sector clears pending data, disables navigation and rejects stale replies', () => {
    const ui = dashboard(); ui.hydrate(payload());
    ui.elements.get('sectorContext').events.change({ target: { value: '2' } });
    const requestId = ui.posted.at(-1).requestId;
    assert.ok(ui.elements.get('btnTasks').disabled);
    assert.equal(ui.elements.get('pendingTasksList').innerHTML, '');
    ui.hydrate({ ...payload(1), requestId: requestId - 1 });
    assert.ok(ui.elements.get('btnTasks').disabled);
    ui.hydrate({ ...payload(2), requestId });
    assert.equal(ui.elements.get('btnTasks').disabled, false);
    assert.equal(ui.elements.get('sectorContext').value, '2');
    assert.equal(ui.run('state.payload.selectedSectorId'), 2);
});

test('aggregate is an explicit selection and rapid switching keeps the latest view', () => {
    const ui = dashboard();
    ui.hydrate({ ...payload(1), canUseAggregateScope: true });
    const select = ui.elements.get('sectorContext');
    assert.equal(select.options[0].textContent, 'Todos os meus setores');
    select.events.change({ target: { value: '0' } });
    const aggregate = ui.posted.at(-1);
    assert.equal(aggregate.scope, 'all');
    select.events.change({ target: { value: '2' } });
    const specific = ui.posted.at(-1);
    assert.equal(specific.scope, 'sector');
    ui.hydrate({ ...payload(2), requestId: specific.requestId });
    ui.hydrate({ ...payload(null), requestId: aggregate.requestId });
    assert.equal(select.value, '2');
});

test('pending acknowledgment is scoped to the current sector', () => {
    const ui = dashboard(); ui.hydrate(payload());
    ui.run('closePendingModal()');
    ui.hydrate(payload());
    assert.ok(ui.elements.get('pendingModal').classList.contains('hidden'));
    ui.hydrate(payload(2));
    assert.equal(ui.elements.get('pendingModal').classList.contains('hidden'), false);
});

test('query errors are shown as unavailable, never zero or an empty-success message', () => {
    const ui = dashboard(); ui.hydrate({ ...payload(), taskSummary: null, errors: ['tasks'] });
    assert.notEqual(ui.elements.get('lblOpenTasks').textContent, 0);
    assert.equal(ui.elements.get('dashboardError').classList.contains('hidden'), false);
    assert.equal(ui.elements.get('pendingTasksList').textContent, 'Informacoes indisponiveis');
});

test('logoff clears the previous user and sector and ignores late dashboard messages', () => {
    const ui = dashboard(); ui.hydrate(payload());
    ui.elements.get('btnLogoff').events.click();
    assert.equal(ui.posted.at(-1), 'logoff');
    assert.equal(ui.run('state.payload'), null);
    assert.equal(ui.elements.get('lblUser').textContent, '-');
    assert.equal(ui.elements.get('sectorContext').options.length, 0);
    assert.ok(ui.elements.get('btnTasks').disabled);
    ui.hydrate(payload(2));
    assert.equal(ui.run('state.payload'), null);
});
