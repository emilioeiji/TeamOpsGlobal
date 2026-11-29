const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

function screen() {
    const nodes = new Map();
    const get = id => {
        if (!nodes.has(id)) nodes.set(id, { value: '', checked: false, disabled: false, selectedOptions: [],
            classList: { toggle() {} } });
        return nodes.get(id);
    };
    const context = vm.createContext({ document: { getElementById: get },
        window: { addEventListener() {}, chrome: { webview: { addEventListener() {} } } } });
    vm.runInContext(fs.readFileSync(path.join(__dirname, '../TeamOps.UI/ui/access-control/app.js'), 'utf8'), context);
    vm.runInContext('profiles = [{code:"GL",rank:3,scopeMode:"AssignedSectors"},{code:"OP",rank:1,scopeMode:"AssignedSectors"}]', context);
    return { get, run: code => vm.runInContext(code, context) };
}

test('only a director can edit the administrative checkbox for GL and above', () => {
    const ui = screen(); ui.get('cmbProfile').value = 'GL';
    ui.run('canGrantAdminAccess = true; syncScopeMode()');
    assert.equal(ui.get('chkAdminAccess').disabled, false);
    ui.get('chkAdminAccess').checked = true;
    ui.get('cmbProfile').value = 'OP'; ui.run('syncScopeMode()');
    assert.equal(ui.get('chkAdminAccess').disabled, true);
    assert.equal(ui.get('chkAdminAccess').checked, false);
    ui.get('cmbProfile').value = 'GL'; ui.run('canGrantAdminAccess = false; syncScopeMode()');
    assert.equal(ui.get('chkAdminAccess').disabled, true);
});

test('explicit choices are submitted by a director; other actors preserve the stored choice', () => {
    const ui = screen(); ui.get('cmbProfile').value = 'GL'; ui.get('chkAdminAccess').checked = true;
    ui.run('canGrantAdminAccess = true');
    assert.equal(ui.run('buildUserPayload(false).adminAccessEnabled'), true);
    ui.get('chkAdminAccess').checked = false;
    assert.equal(ui.run('buildUserPayload(false).adminAccessEnabled'), false);
    ui.run('canGrantAdminAccess = false');
    assert.equal(ui.run('buildUserPayload(false).adminAccessEnabled'), null);
});
