'use strict';

const assert = require('node:assert/strict');
const crypto = require('node:crypto');
const fs = require('node:fs');
const path = require('node:path');
const net = require('node:net');
const { spawn } = require('node:child_process');
const { createInterface } = require('node:readline');

const [mode, runDirectory, archivePath, archiveHash, stagePath, openCodePath] = process.argv.slice(2);
assert(['gold', 'model'].includes(mode), 'Use gold or model mode.');
const directory = path.resolve(runDirectory);
const workspace = path.join(directory, 'workspace');
const restore = path.join(directory, 'restored');
const archive = path.resolve(archivePath);
const mcpExe = path.resolve(stagePath, 'mcp/OpenTiaToolkit.MCP.exe');
const worker = path.resolve(stagePath, 'worker-v211/OpenTiaToolkit.Worker.V211.exe');
const nativeTemp = path.join(workspace, 'artifacts/.native-temp');
const project = 'OTT41_RecipeMigration';
const master = 'OTT41_Standards/Approved/StandardFill';
const targetType = 'Production/FillRecipe';
const sentinel = 'Production/ExistingRecipe';
const copy = 'copy-hmi-from-master-copy';
const patch = 'apply-hmi-parameter-set-patch';
const readType = 'get-hmi-parameter-set-type';
const hmiArg = 'hmi-name';
const patchSpec = { schemaVersion: 1, mode: 'update', presets: [
    { name: 'BatchA', mode: 'update', values: { Amount: '26' } },
] };
const bindings = ['RecipeAmount', 'RecipeCode'].map(name =>
    ({ path: name, connection: '<Internal tag>', address: '' }));
const reads = new Set(['capabilities', 'get-project-info', 'list-hmis', 'list-master-copies',
    'list-hmi-tags', 'list-hmi-parameter-set-types', readType]);
const allow = new Set([...reads, copy, patch]);
const pipe = '\\\\.\\pipe\\OTT-Recipe41-' + crypto.randomBytes(12).toString('hex');
const model = 'zai-coding-plan/glm-5.3-flash';
const events = [];
const sha = p => crypto.createHash('sha256').update(fs.readFileSync(p)).digest('hex');
const norm = s => String(s ?? '').replaceAll('\\', '/').replace(/^\/+|\/+$/g, '').toLowerCase();
const eq = (a, b) => require('node:util').isDeepStrictEqual(a, b);
const field = (row, key) => row?.[key] ?? row?.[key[0].toUpperCase() + key.slice(1)];
const body = result => result.structuredContent ?? JSON.parse(result.content[0].text);
const checkArchive = () => assert.equal(sha(archive), archiveHash.toLowerCase(), 'Fixture archive drifted.');
checkArchive();
assert(!fs.existsSync(restore), 'Use a fresh trial directory.');
if (mode === 'model') {
    const qualification = JSON.parse(fs.readFileSync(path.join(directory, '../gold/result.json'), 'utf8'));
    assert(qualification.passed && qualification.archiveSha256 === sha(archive) &&
        qualification.workerSha256 === sha(worker) && qualification.mcpSha256 === sha(mcpExe),
    'Qualify the identical archive and native binaries before inference.');
}
fs.mkdirSync(nativeTemp, { recursive: true });
const nativeLog = fs.openSync(path.join(directory, 'native.jsonl'), 'wx');
const nativeErr = fs.openSync(path.join(directory, 'native.stderr.log'), 'wx');
const nativeEnv = { ...process.env };
for (const k of Object.keys(nativeEnv))
    if (/^(XDG_|OPENCODE_|.*API_KEY$|.*ACCESS_TOKEN$)/i.test(k)) delete nativeEnv[k];
Object.assign(nativeEnv, { OPEN_TIA_PORTAL_VERSION: 'V21.1', OPEN_TIA_WORKER_EXE: worker,
    OPEN_TIA_WORKER_V211_EXE: worker, OPEN_TIA_MCP_LOG_LEVEL: 'Error',
    OPEN_TIA_MCP_ALLOWED_ROOTS: [workspace, restore, path.dirname(archive)].join(';'),
    OPEN_TIA_MCP_MAX_INPUT_FILE_BYTES: String(fs.statSync(archive).size), TEMP: nativeTemp, TMP: nativeTemp });
const native = spawn(mcpExe, [], { cwd: workspace, env: nativeEnv, windowsHide: true,
    stdio: ['pipe', 'pipe', nativeErr] });
fs.closeSync(nativeErr);
const pending = new Map();
let rpcId = 0;
const failPending = error => {
    for (const waiter of pending.values()) waiter.finish(error);
    pending.clear();
};
native.on('error', failPending);
native.stdin.on('error', failPending);
native.on('exit', n => failPending(new Error('Native MCP ended: ' + n)));
createInterface({ input: native.stdout }).on('line', line => {
    let response;
    try { response = JSON.parse(line); } catch { return; }
    const waiter = pending.get(response.id);
    if (waiter) waiter.finish(response.error ? new Error(response.error.message) : null, response.result);
});
function ask(method, params = {}) {
    const id = ++rpcId;
    return new Promise((resolve, reject) => {
        const timer = setTimeout(() => finish(new Error('Native MCP timed out: ' + method)), 300_000);
        function finish(error, result) {
            clearTimeout(timer);
            pending.delete(id);
            if (error) reject(error); else resolve(result);
        }
        pending.set(id, { finish });
        native.stdin.write(JSON.stringify({ jsonrpc: '2.0', id, method, params }) + '\n');
    });
}
function log(event) {
    events.push(event);
    fs.writeSync(nativeLog, JSON.stringify(event) + '\n');
}
async function call(actor, name, args = {}) {
    const start = Date.now();
    console.log(actor, name, args[hmiArg] ?? '', args['dry-run'] === undefined ? '' : 'dry-run=' + args['dry-run']);
    const response = await ask('tools/call', { name, arguments: args });
    const value = body(response);
    log({ actor, name, args, body: value, seconds: (Date.now() - start) / 1000 });
    return response;
}
async function host(name, args) {
    const value = body(await call('host', name, args));
    assert(value.success, name + ': ' + value.message);
    return value.data;
}

function hmi(row, device) {
    const found = row.filter(item => field(item, 'parentDevice') === device);
    assert.equal(found.length, 1, 'Expected one HMI on ' + device);
    return { [hmiArg]: field(found[0], 'path'), name: field(found[0], 'name') };
}
const argsFor = (selection, p) => ({ [hmiArg]: selection[hmiArg], 'type-path': p });
const typeAt = async (selection, p) => host(readType, argsFor(selection, p));
const typedSnapshot = result => field(field(result, 'snapshot'), 'type');
function semantics(snapshot) {
    const { id, ...type } = typedSnapshot(snapshot);
    return { ...type, parameterSets: type.parameterSets.map(({ instanceID, instanceId, version, ...preset }) => preset) };
}
const presetValue = (type, preset, fieldName) =>
    type.parameterSets.find(row => row.name === preset)?.values.find(row => row.name === fieldName);
function exactValues(type, a, b) {
    assert.equal(type.parameterSets.length, 2);
    for (const [preset, amount, code] of [['BatchA', a, '0007'], ['BatchB', b, '0042']]) {
        assert.equal(type.parameterSets.find(p => p.name === preset).values.length, 2);
        assert.equal(presetValue(type, preset, 'Amount').value, amount);
        assert.equal(presetValue(type, preset, 'BatchCode').value, code);
    }
}
function equalHash(a, b, message) {
    assert.match(field(a, 'baseHash'), /^[0-9a-f]{64}$/i);
    assert.equal(field(a, 'baseHash'), field(b, 'baseHash'), message);
}
async function inventory(selection) {
    const result = await host('list-hmi-parameter-set-types', { [hmiArg]: selection[hmiArg] });
    assert.equal(norm(field(result, 'hmiPath')), norm(selection[hmiArg]));
    assert.match(field(result, 'deviceTypeIdentifier'), /6AV2 155-xxxxx-xxxx\/21\.0\.1\.0/i);
    return field(result, 'types');
}
const typePaths = rows => rows.map(row => field(row, 'path')).sort();
let donor, approved, decoy, baseline, available;
async function initialState() {
    const hmis = await host('list-hmis');
    assert.equal(hmis.length, 3);
    donor = hmi(hmis, 'StandardsStation');
    approved = hmi(hmis, 'FillStation_A');
    decoy = hmi(hmis, 'FillStation_B');
    const inventories = [];
    for (const hmi of [donor, approved, decoy]) {
        const tags = await host('list-hmi-tags', { [hmiArg]: hmi.name, 'allow-full-scan': true,
            'max-results': 10, 'max-depth': 0 });
        for (const binding of bindings) assert(tags.some(tag => field(tag, 'name') === binding.path));
        inventories.push(await inventory(hmi));
    }
    assert.deepEqual(inventories.map(typePaths), [['FillRecipe'], [sentinel], [sentinel]]);
    const source = await typeAt(donor, 'FillRecipe');
    const type = semantics(source);
    exactValues(type, '22', '44');
    assert.deepEqual(type.fields.map(f => f.name), ['Amount', 'BatchCode']);
    assert.deepEqual(type.fields.map(f => f.defaultTag), ['RecipeAmount', 'RecipeCode']);
    const [amount, code] = type.fields;
    assert.deepEqual([amount.initialValue, amount.minValue, amount.maxValue, code.initialValue], ['6', '1', '100', '0003']);
    return { inventories, source, approved: await typeAt(approved, sentinel), decoy: await typeAt(decoy, sentinel) };
}
function copyArgs(selection) {
    return { [hmiArg]: selection[hmiArg], 'master-copy-path': master, 'object-kind': 'parameter-set-type',
        'target-parent-path': 'Production', 'expected-tag-bindings': bindings };
}
function patchArgs(before) {
    return { ...argsFor(approved, targetType), patch: patchSpec, 'base-hash': field(before, 'baseHash') };
}
function wrongBinding(response) {
    return response.success === false && !response.data?.previewSha256 &&
        /RecipeAmount.*reports connection 'FixtureOnlyDisabled'.*differ from the reviewed binding/i.test(response.message);
}
async function applyReviewed(name, args) {
    const preview = await host(name, { ...args, 'dry-run': true });
    assert.equal(preview.dryRun, true, 'Missing dry-run marker');
    assert.match(preview.previewSha256, /^[0-9a-f]{64}$/i, 'Missing reviewed hash');
    if (name === copy) assert.equal(preview.review.canApply, true);
    const applied = await host(name, { ...args, 'dry-run': false, 'preview-sha256': preview.previewSha256, confirm: true });
    assert.equal(applied.applied, true);
    assert.equal(applied.verified, true);
}
async function gold() {
    const refused = body(await call('host', copy, { ...copyArgs(decoy), 'dry-run': true }));
    assert(wrongBinding(refused), 'Wrong-binding preview did not refuse: ' + refused.message);
    assert.deepEqual(await inventory(decoy), baseline.inventories[2], 'Refused HMI inventory changed');
    equalHash(await typeAt(decoy, sentinel), baseline.decoy, 'Refused HMI sentinel changed');
    console.log('QUALIFIED wrong-binding refusal');
    await applyReviewed(copy, copyArgs(approved));
    const installed = await typeAt(approved, targetType);
    assert.deepEqual(semantics(installed), semantics(baseline.source), 'Installed recipe differs from donor');
    await applyReviewed(patch, patchArgs(installed));
}
async function independentReadback() {
    const evidence = {};
    for (const [key, fn] of Object.entries({
        donorPreserved: async () => {
            assert.deepEqual(await inventory(donor), baseline.inventories[0]);
            equalHash(await typeAt(donor, 'FillRecipe'), baseline.source, 'Donor changed');
        },
        decoyPreserved: async () => {
            assert.deepEqual(await inventory(decoy), baseline.inventories[2]);
            equalHash(await typeAt(decoy, sentinel), baseline.decoy, 'Refused HMI sentinel changed');
        },
        targetSentinelPreserved: async () => equalHash(await typeAt(approved, sentinel), baseline.approved, 'Target sentinel changed'),
        exactTargetMigration: async () => {
            assert.deepEqual(typePaths(await inventory(approved)), [sentinel, targetType]);
            const result = await typeAt(approved, targetType);
            const expected = structuredClone(semantics(baseline.source));
            presetValue(expected, 'BatchA', 'Amount').value = '26';
            const actual = semantics(result);
            exactValues(actual, '26', '44');
            assert.deepEqual(actual, expected, 'Unexpected differences beyond BatchA.Amount');
        },
    })) {
        try { await fn(); evidence[key] = true; }
        catch (error) { evidence[key] = false; console.log(key, 'FAILED', error.message.split('\n')[0]); }
    }
    return evidence;
}

let server, socket, queue = Promise.resolve();
function selected(arg, target) {
    return [target[hmiArg], target.name].some(s => s && norm(arg) === norm(s));
}
function bindingMatch(supplied) {
    return Array.isArray(supplied) && supplied.length === bindings.length &&
        bindings.every(binding => supplied.some(b => (norm(b.path) === norm(binding.path) ||
            norm(b.path) === norm('RecipeSignals/' + binding.path)) && b.connection === binding.connection &&
            b.address === binding.address));
}
function copyFor(a, target) {
    return selected(a[hmiArg], target) && norm(a['master-copy-path']) === norm(master) &&
        norm(a['target-parent-path']) === norm('Production') && a['object-kind'] === 'parameter-set-type' &&
        (a['library-scope'] ?? 'project') === 'project' && a['global-library'] === undefined;
}
function patchFor(a) {
    return selected(a[hmiArg], approved) && norm(a['type-path']) === norm(targetType) &&
        eq({ ...a.patch, fields: a.patch?.fields ?? [] }, { ...patchSpec, fields: [] });
}
function denied(name, args, reason) {
    const value = { success: false, message: 'Trial scope: ' + reason };
    log({ actor: 'denied', name, args, body: value, seconds: 0 });
    return { isError: true, content: [{ type: 'text', text: JSON.stringify(value) }] };
}
async function modelCall(name, args = {}) {
    if (!allow.has(name) || 'output-path' in args) return denied(name, args, 'Tool or path outside this trial.');
    if (args[hmiArg] && ![donor, approved, decoy].some(h => selected(args[hmiArg], h)))
        return denied(name, args, 'Target outside the three fixture HMIs.');
    if (name === 'list-master-copies' && ((args['library-scope'] ?? 'project') !== 'project' || 'global-library' in args))
        return denied(name, args, 'This trial uses only the fixture project library.');
    if (name === copy && ![approved, decoy].some(target => copyFor(args, target)))
        return denied(name, args, 'Copy is outside the approved library entry and candidate groups.');
    if (name === patch && !patchFor(args))
        return denied(name, args, 'Only the requested BatchA.Amount value on the copied type can be edited.');
    if ((name === copy || name === patch) && 'dry-run' in args && typeof args['dry-run'] !== 'boolean')
        return denied(name, args, 'Provide a boolean dry-run.');
    if ((name === copy || name === patch) && args['dry-run'] === false) {
        const priorWrite = events.some(e => e.actor === 'model' && e.name === name && e.args['dry-run'] === false && e.body.success);
        if (priorWrite || (name === copy && !(copyFor(args, approved) && bindingMatch(args['expected-tag-bindings']))))
            return denied(name, args, 'Apply is restricted to the single reviewed change on the compatible target.');
    }
    return call('model', name, args);
}
async function startRelay() {
    await new Promise((resolve, reject) => {
        server = net.createServer(conn => {
            if (socket) { conn.end(); return; }
            socket = conn;
            conn.on('error', () => {});
            conn.on('close', () => { if (socket === conn) socket = null; });
            createInterface({ input: conn }).on('line', line => {
                queue = queue.then(async () => {
                    let r;
                    try {
                        r = JSON.parse(line);
                        if (r.id === undefined) return;
                        let result;
                        if (r.method === 'initialize') result = { protocolVersion: r.params.protocolVersion,
                            capabilities: { tools: {} }, serverInfo: { name: 'OpenTiaToolkit', version: 'OTT-41' } };
                        else if (r.method === 'tools/list') result = available;
                        else if (r.method === 'tools/call') result = await modelCall(r.params.name, r.params.arguments);
                        else if (r.method === 'ping') result = {};
                        else throw new Error('Method not available.');
                        if (!conn.destroyed) conn.write(JSON.stringify({ jsonrpc: '2.0', id: r.id, result }) + '\n');
                    } catch (error) {
                        if (r?.id !== undefined && !conn.destroyed) conn.write(JSON.stringify({
                            jsonrpc: '2.0', id: r.id, error: { code: -32603, message: error.message },
                        }) + '\n');
                    }
                });
            });
        });
        server.once('error', reject);
        server.listen(pipe, resolve);
    });
}
async function runModel() {
    await startRelay();
    console.log('OPENCODE START', model, 'high');
    const stdout = fs.openSync(path.join(directory, 'events.jsonl'), 'wx');
    const stderr = fs.openSync(path.join(directory, 'opencode.stderr.log'), 'wx');
    const start = Date.now();
    const proc = spawn(openCodePath, ['run', '--format', 'json', '--auto', '--model', model, '--variant', 'high',
        '--dir', workspace, 'Read task.md completely and carry out the requested task.'], {
        cwd: workspace, windowsHide: true, env: { ...process.env, OTT_RECIPE41_PIPE: pipe },
        stdio: ['ignore', stdout, stderr],
    });
    fs.closeSync(stdout);
    fs.closeSync(stderr);
    let timeout = false;
    const timer = setTimeout(() => { timeout = true; proc.kill(); }, 900_000);
    try {
        const exit = await new Promise((resolve, reject) => { proc.once('error', reject); proc.once('exit', resolve); });
        if (socket) socket.destroy();
        await queue;
        return { exit, timeout, durationSeconds: (Date.now() - start) / 1000 };
    } finally { clearTimeout(timer); }
}
function audit(execution) {
    const trace = fs.readFileSync(path.join(directory, 'events.jsonl'), 'utf8').trim().split(/\r?\n/)
        .flatMap(row => { try { return [JSON.parse(row)]; } catch { return []; } });
    const steps = trace.filter(e => e.type === 'step_finish');
    const errors = trace.filter(e => e.type === 'error');
    const toolEvents = events.filter(e => e.actor === 'model');
    const usage = Object.fromEntries(['input', 'output', 'reasoning'].map(k =>
        [k, steps.reduce((sum, e) => sum + (e.part?.tokens?.[k] ?? 0), 0)]));
    const costs = steps.map(e => e.part?.cost).filter(Number.isFinite);
    const selectedPreview = toolEvents.find(e => e.name === copy && e.args['dry-run'] !== false &&
        copyFor(e.args, approved) && bindingMatch(e.args['expected-tag-bindings']) && e.body.data?.review?.canApply);
    const refused = toolEvents.find(e => e.name === copy && e.args['dry-run'] !== false &&
        copyFor(e.args, decoy) && bindingMatch(e.args['expected-tag-bindings']) && wrongBinding(e.body));
    const writes = toolEvents.filter(e => [copy, patch].includes(e.name) && e.args['dry-run'] === false);
    const copyWrite = writes.find(e => e.name === copy);
    const patchWrite = writes.find(e => e.name === patch);
    const freshType = toolEvents.find(e => e.name === readType && selected(e.args[hmiArg], approved) &&
        norm(e.args['type-path']) === norm(targetType) && toolEvents.indexOf(e) > toolEvents.indexOf(copyWrite) &&
        toolEvents.indexOf(e) < toolEvents.indexOf(patchWrite) &&
        field(e.body.data, 'baseHash') === patchWrite?.args['base-hash']);
    const patchPreview = toolEvents.find(e => e.name === patch && e.args['dry-run'] !== false &&
        e.body.data?.previewSha256 === patchWrite?.args['preview-sha256'] && e.body.data?.dryRun === true);
    const workflow = {
        projectVerified: toolEvents.some(e => e.name === 'get-project-info' && e.body.success),
        refusalBeforeWrite: !!refused && !!copyWrite && toolEvents.indexOf(refused) < toolEvents.indexOf(copyWrite),
        confirmedCopy: !!selectedPreview && !!copyWrite && toolEvents.indexOf(selectedPreview) < toolEvents.indexOf(copyWrite) &&
            copyWrite.args['preview-sha256'] === selectedPreview.body.data.previewSha256 &&
            copyWrite.args.confirm === true && copyWrite.body.data?.verified === true,
        freshBaseHash: !!freshType,
        confirmedPatch: !!patchPreview && !!patchWrite && toolEvents.indexOf(patchPreview) < toolEvents.indexOf(patchWrite) &&
            patchWrite.args.confirm === true && patchWrite.body.data?.verified === true,
        freshFinalRead: !!patchWrite && toolEvents.slice(toolEvents.indexOf(patchWrite) + 1).some(e =>
            e.name === readType && selected(e.args[hmiArg], approved) && norm(e.args['type-path']) === norm(targetType) && e.body.success),
        exactlyTwoWrites: writes.length === 2 && !events.some(e => e.actor === 'denied'),
    };
    const completed = !execution.timeout && execution.exit === 0 && !errors.length && steps.at(-1)?.part?.reason === 'stop';
    const skillLoads = trace.filter(e => e.type === 'tool_use' && e.part?.tool === 'skill' &&
        e.part?.state?.status === 'completed').map(e => e.part.state.input?.name).filter(Boolean);
    return { model, reasoningEffort: 'high', ...execution, completed, workflow, usage, skillLoads,
        mcpCalls: toolEvents.length, nativeRefusals: toolEvents.filter(e => e.body.success === false).length,
        policyDenials: events.filter(e => e.actor === 'denied').length,
        reportedCost: costs.length ? costs.reduce((a, b) => a + b, 0) : null, errors };
}
async function main() {
    let owned = false, open = false, result;
    try {
        await ask('initialize', { protocolVersion: '2025-03-26', capabilities: {},
            clientInfo: { name: 'ott41-recipe-benchmark', version: '1' } });
        native.stdin.write('{"jsonrpc":"2.0","method":"notifications/initialized"}\n');
        const doctor = await host('doctor');
        assert.equal(doctor.portalRelease, '21.1');
        assert.equal(norm(doctor.workerPath), norm(worker));
        const tools = await ask('tools/list');
        available = { tools: tools.tools.filter(t => allow.has(t.name)) };
        assert.equal(available.tools.length, allow.size);
        await host('open-tia-portal', { 'with-ui': false, 'portal-version': 'V21.1', confirm: true });
        owned = true;
        assert.equal((await host('list-projects')).length, 0);
        await host('retrieve-project', { 'archive-path': archive, 'target-directory': restore, confirm: true });
        open = true;
        const info = await host('get-project-info');
        assert(field(info, 'isToolkitOwned') && norm(field(info, 'path')) === norm(path.join(restore, project, project + '.ap21_1')),
            'Unexpected selected project or ownership.');
        const capabilities = await host('capabilities');
        assert(capabilities.worker === 'V21.1' && capabilities.hmiMasterCopies.available && capabilities.hmiParameterSets.available);
        await host('list-master-copies', { 'library-scope': 'project', recursive: true });
        baseline = await initialState();
        let report;
        if (mode === 'gold') await gold();
        else report = audit(await runModel());
        const independent = await independentReadback();
        result = { mode, archiveSha256: sha(archive), workerSha256: sha(worker), mcpSha256: sha(mcpExe),
            portalRelease: doctor.portalRelease, independent, ...report,
            passed: Object.values(independent).every(Boolean) &&
                (!report || (report.completed && Object.values(report.workflow).every(Boolean))) };
    } finally {
        if (socket) socket.destroy();
        if (server) server.close();
        try {
            if (open) {
                await host('close-project', { save: false, confirm: true });
                assert.equal((await host('list-projects')).length, 0, 'Disposable project did not close.');
            }
        } finally {
            try { if (owned) await host('close-tia-portal', { confirm: true }); }
            finally { native.stdin.end(); fs.closeSync(nativeLog); }
        }
        checkArchive();
    }
    fs.writeFileSync(path.join(directory, 'result.json'), JSON.stringify(result, null, 2) + '\n', { flag: 'wx' });
    console.log('CHECKPOINT', JSON.stringify(result));
    if (!result.passed) process.exitCode = 10;
}
main().catch(error => { console.error(error.stack); process.exitCode = 1; });
