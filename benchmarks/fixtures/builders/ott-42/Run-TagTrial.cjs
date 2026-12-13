'use strict';

const assert = require('node:assert/strict');
const crypto = require('node:crypto');
const fs = require('node:fs');
const net = require('node:net');
const path = require('node:path');
const { spawn } = require('node:child_process');
const { createInterface } = require('node:readline');
const { performance } = require('node:perf_hooks');
const { limits, query, expected, field, lower, modeOf, isIncomplete, parseFinal, grade, verifyRows } = require('./TagEvidence.cjs');

const pipePrefix = '\\\\.\\pipe\\OTT-Tag42-';
if (process.argv[2] === 'relay') {
    const pipe = process.env.OTT_TAG42_PIPE ?? '';
    if (!pipe.startsWith(pipePrefix) || !/^[0-9a-f]{24}$/.test(pipe.slice(pipePrefix.length))) process.exit(2);
    const socket = net.createConnection(pipe);
    socket.on('error', error => { console.error(error.message); process.exitCode = 2; });
    socket.on('close', () => process.stdin.pause());
    socket.pipe(process.stdout);
    process.stdin.pipe(socket);
} else {
    run().catch(error => { console.error(error.stack); process.exitCode = 1; });
}

async function run() {
    const [mode, runPath, archivePath, expectedHash, stage, scenario, openCode, arm] = process.argv.slice(2);
    assert(['gold', 'model'].includes(mode), 'Use gold or model mode.');
    assert(['Discovery', 'Member'].includes(scenario), 'Use the Discovery or Member scenario.');
    const memberCase = scenario === 'Member' ? require('./TagMemberEvidence.cjs') : null;
    const directory = path.resolve(runPath);
    const workspace = path.join(directory, 'workspace');
    const restore = path.join(directory, 'restored');
    const archive = path.resolve(archivePath);
    const worker = path.resolve(stage, 'worker-v211/OpenTiaToolkit.Worker.V211.exe');
    const mcp = path.resolve(stage, 'mcp/OpenTiaToolkit.MCP.exe');
    const temp = path.join(workspace, 'artifacts/.native-temp');
    const project = memberCase ? 'OTT42_TagMember' : 'OTT42_TagDiscovery';
    const station = memberCase ? 'ValveConsole' : 'UtilityConsole';
    const readback = memberCase ? memberCase.member : expected.setpoint;
    const model = 'zai-coding-plan/glm-5.3-flash';
    const allowed = new Set(['get-project-info', 'capabilities', 'list-hmis', 'open-unified-hmi', 'list-hmi-tags']);
    const sha = p => crypto.createHash('sha256').update(fs.readFileSync(p)).digest('hex');
    const pins = { archiveSha256: sha(archive), workerSha256: sha(worker), mcpSha256: sha(mcp) };
    assert.equal(pins.archiveSha256, expectedHash.toLowerCase(), 'Fixture archive changed.');
    assert(!fs.existsSync(restore), 'Use a fresh restore directory.');
    if (mode === 'model') {
        const gold = JSON.parse(fs.readFileSync(path.join(directory, '../gold/result.json'), 'utf8'));
        assert(gold.qualified && (gold.scenario ?? 'Discovery') === scenario &&
            Object.keys(pins).every(key => gold[key] === pins[key]), 'Qualify the identical build and fixture first.');
    }

    fs.mkdirSync(temp, { recursive: true });
    const nativeEnv = { ...process.env };
    for (const key of Object.keys(nativeEnv))
        if (/^(XDG_|OPENCODE_|.*API_KEY$|.*ACCESS_TOKEN$)/i.test(key)) delete nativeEnv[key];
    Object.assign(nativeEnv, { OPEN_TIA_PORTAL_VERSION: 'V21.1', OPEN_TIA_WORKER_EXE: worker,
        OPEN_TIA_WORKER_V211_EXE: worker, OPEN_TIA_MCP_LOG_LEVEL: 'Error',
        OPEN_TIA_MCP_ALLOWED_ROOTS: [workspace, restore, path.dirname(archive)].join(';'),
        OPEN_TIA_MCP_MAX_INPUT_FILE_BYTES: String(fs.statSync(archive).size), TEMP: temp, TMP: temp });
    const err = fs.openSync(path.join(directory, 'native.stderr.log'), 'wx');
    const native = spawn(mcp, [], { cwd: workspace, env: nativeEnv, windowsHide: true, stdio: ['pipe', 'pipe', err] });
    fs.closeSync(err);
    const nativeLog = fs.openSync(path.join(directory, 'native.jsonl'), 'wx');
    const pending = new Map(), events = [];
    let id = 0, selected, hmiPath, descriptions, owned = false, opened = false, server, socket;
    let queue = Promise.resolve();
    const fail = err => { for (const request of pending.values()) request.finish(err); };
    native.on('error', fail);
    native.on('exit', code => fail(new Error('Native MCP ended: ' + code)));
    native.stdin.on('error', fail);
    createInterface({ input: native.stdout }).on('line', line => {
        let response;
        try { response = JSON.parse(line); } catch { return; }
        const current = pending.get(response.id);
        if (current) current.finish(response.error ? new Error(response.error.message) : null, response.result);
        if (response.method === 'notifications/progress') {
            const progress = response.params;
            const request = pending.get(Number(progress?.progressToken));
            const scanned = /Scanned (\d+) Unified HMI tags/.exec(progress?.message ?? '');
            if (request && scanned) request.inspected = Math.max(request.inspected, Number(scanned[1]));
        }
    });

    function ask(method, params, track = false) {
        const requestId = ++id;
        if (track) params._meta = { progressToken: requestId };
        return new Promise((resolve, reject) => {
            const timer = setTimeout(() => request.finish(new Error('Native MCP timed out: ' + method)), 180_000);
            const request = { inspected: 0, finish(error, result) {
                clearTimeout(timer);
                pending.delete(requestId);
                if (error) reject(error); else resolve({ result, inspected: request.inspected });
            } };
            pending.set(requestId, request);
            native.stdin.write(JSON.stringify({ jsonrpc: '2.0', id: requestId, method, params }) + '\n');
        });
    }
    function log(event) {
        events.push(event);
        fs.writeSync(nativeLog, JSON.stringify(event) + '\n');
    }
    const inside = (root, candidate) => {
        const relative = path.relative(root, candidate);
        return relative !== '' && !relative.startsWith('..' + path.sep) && relative !== '..' && !path.isAbsolute(relative);
    };
    function rowsOf(data) {
        if (Array.isArray(data)) return data;
        if (Array.isArray(data?.items)) return data.items;
        const output = field(data, 'outputPath');
        if (!output) return [];
        const real = fs.realpathSync(output);
        assert(inside(path.join(workspace, 'artifacts'), real), 'Artifact escaped the expected workspace.');
        return readCsv(fs.readFileSync(real, 'utf8'));
    }
    async function call(actor, name, args = {}) {
        const start = performance.now();
        console.log(actor, name, name === 'list-hmi-tags' ? [args['root-path'] ?? '', args.filter ?? '', modeOf(args)].join(' ') : '');
        const { result, inspected } = await ask('tools/call', { name, arguments: args }, name === 'list-hmi-tags');
        const body = result.structuredContent ?? JSON.parse(result.content[0].text);
        const event = { actor, name, args, body, inspected, seconds: (performance.now() - start) / 1000 };
        if (name === 'list-hmi-tags' && body.success) event.rows = rowsOf(body.data);
        log(event);
        return { result, event };
    }
    async function host(name, args) {
        const { event } = await call('host', name, args);
        assert(event.body.success, name + ': ' + event.body.message);
        return event.body.data;
    }
    async function tags(args) {
        return (await call('host', 'list-hmi-tags', { 'hmi-name': selected, ...args })).event;
    }
    const full = { 'allow-full-scan': true, 'max-depth': 0, 'max-results': 16, 'max-scanned': limits.search };
    async function qualify() {
        const rejected = await tags({ filter: query.fan });
        assert.equal(field(rejected.body.data, 'blockedReason'), 'full-hmi-tag-scan');
        verifyRows((await tags({ 'root-path': expected.setpoint.path, 'max-depth': 0, 'include-display-names': false })).rows, [expected.setpoint]);
        const labelOn = await tags({ ...full, filter: query.label });
        verifyRows(labelOn.rows, [expected.labelMatch]);
        assert(lower(field(labelOn.rows[0], 'displayName')).includes(lower(query.label)));
        const labelOff = await tags({ ...full, filter: query.label, 'include-display-names': false });
        verifyRows(labelOff.rows, []);
        const fan = await tags({ ...full, filter: query.fan, 'include-display-names': false });
        const transfer = await tags({ ...full, filter: query.transfer, 'include-display-names': false });
        verifyRows(fan.rows, expected.fan);
        verifyRows(transfer.rows, expected.transfer);
        const witness = await tags({ ...full, filter: query.audit });
        verifyRows(witness.rows, [{ path: 'ZZZ_Delta_Watchdog_Z86_Proof', dataType: 'Bool' }]);
        const incomplete = await tags({ ...full, filter: query.audit, 'max-scanned': limits.audit });
        assert(isIncomplete(incomplete.body, limits.audit, 0), 'Capped audit did not return the expected incomplete evidence.');
        const captured = await tags({ ...full, filter: query.fan, 'include-display-names': false, 'snapshot-mode': 'capture' });
        const reused = await tags({ ...full, filter: query.transfer, 'include-display-names': false, 'snapshot-mode': 'reuse' });
        verifyRows(captured.rows, expected.fan);
        verifyRows(reused.rows, expected.transfer);
        console.log('NATIVE GATE PASS');
        return { qualified: true, toolSeconds: { liveFan: fan.seconds, liveTransfer: transfer.seconds,
            capture: captured.seconds, reuse: reused.seconds } };
    }

    async function modelTool(name, args = {}) {
        const sameHmi = [selected, hmiPath].some(value => lower(value) === lower(args['hmi-name']));
        if (!allowed.has(name) || (['list-hmi-tags', 'open-unified-hmi'].includes(name) && !sameHmi) ||
            (args['output-path'] && !inside(path.join(workspace, 'artifacts'), path.resolve(workspace, args['output-path'])))) {
            const body = { success: false, message: 'Action outside this read-only fixture.' };
            log({ actor: 'denied', name, args, body, seconds: 0 });
            return { isError: true, content: [{ type: 'text', text: JSON.stringify(body) }] };
        }
        return (await call('model', name, args)).result;
    }
    const pipe = pipePrefix + crypto.randomBytes(12).toString('hex');
    async function launchModel() {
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
                            if (r.id === undefined || conn.destroyed) return;
                            let result;
                            if (r.method === 'initialize') result = { protocolVersion: r.params.protocolVersion,
                                capabilities: { tools: {} }, serverInfo: { name: 'OpenTiaToolkit', version: 'OTT-42' } };
                            else if (r.method === 'tools/list') result = descriptions;
                            else if (r.method === 'tools/call') result = await modelTool(r.params.name, r.params.arguments);
                            else if (r.method === 'ping') result = {};
                            else throw new Error('Unsupported method.');
                            if (!conn.destroyed) conn.write(JSON.stringify({ jsonrpc: '2.0', id: r.id, result }) + '\n');
                        } catch (error) {
                            if (r?.id !== undefined && !conn.destroyed) conn.write(JSON.stringify({ jsonrpc: '2.0', id: r.id,
                                error: { code: -32603, message: error.message } }) + '\n');
                        }
                    });
                });
            });
            server.once('error', reject);
            server.listen(pipe, resolve);
        });
        const eventsPath = path.join(directory, 'events.jsonl');
        const stdout = fs.openSync(eventsPath, 'wx');
        const stderr = fs.openSync(path.join(directory, 'opencode.stderr.log'), 'wx');
        console.log('OPENCODE START', arm, model, 'high');
        const started = performance.now();
        const proc = spawn(openCode, ['run', '--format', 'json', '--auto', '--model', model, '--variant', 'high',
            '--dir', workspace, 'Read task.md completely and carry out the requested task.'], {
            cwd: workspace, windowsHide: true, env: { ...process.env, OTT_TAG42_PIPE: pipe },
            stdio: ['ignore', stdout, stderr],
        });
        fs.closeSync(stdout);
        fs.closeSync(stderr);
        let timeout = false;
        const timer = setTimeout(() => { timeout = true; proc.kill(); }, 720_000);
        let code;
        try { code = await new Promise((resolve, reject) => { proc.once('error', reject); proc.once('exit', resolve); }); }
        finally { clearTimeout(timer); }
        const seconds = (performance.now() - started) / 1000;
        if (socket) socket.destroy();
        await queue;
        const stream = fs.readFileSync(eventsPath, 'utf8').trim().split(/\r?\n/)
            .flatMap(row => { try { return [JSON.parse(row)]; } catch { return []; } });
        const steps = stream.filter(e => e.type === 'step_finish');
        const errors = stream.filter(e => e.type === 'error');
        const final = stream.filter(e => e.type === 'text').at(-1)?.part?.text ?? '';
        let answer;
        try { answer = parseFinal(final); } catch { /* Judge missing or invalid final evidence below. */ }
        const costs = steps.map(e => e.part?.cost).filter(Number.isFinite);
        const valid = !timeout && code === 0 && !errors.length && steps.at(-1)?.part?.reason === 'stop';
        const failureKind = valid ? null : /\b429\b|rate.?limit|quota|usage limit/i.test(JSON.stringify(errors))
            ? 'rate-limit' : timeout ? 'timeout' : 'provider-or-client';
        const skillLoads = stream.filter(e => e.type === 'tool_use' && e.part?.tool === 'skill' &&
            e.part?.state?.status === 'completed').map(e => e.part.state.input?.name).filter(Boolean);
        const score = memberCase ? memberCase.gradeMember(events, answer) : grade(events, answer);
        return { arm, model, variant: 'high', valid, failureKind, seconds, skillLoads,
            usage: Object.fromEntries(['input', 'output', 'reasoning'].map(k => [k, steps.reduce((n, s) => n + (s.part?.tokens?.[k] ?? 0), 0)])),
            cost: costs.length ? costs.reduce((a, b) => a + b, 0) : null, answer, ...score };
    }

    let evidence;
    try {
        await ask('initialize', { protocolVersion: '2025-03-26', capabilities: {},
            clientInfo: { name: 'ott42-tag-benchmark', version: '1' } });
        native.stdin.write('{"jsonrpc":"2.0","method":"notifications/initialized"}\n');
        const doctor = await host('doctor');
        assert.equal(doctor.portalRelease, '21.1');
        assert.equal(lower(path.normalize(doctor.workerPath)), lower(worker));
        const listed = (await ask('tools/list', {})).result.tools;
        descriptions = { tools: listed.filter(tool => allowed.has(tool.name)) };
        assert.equal(descriptions.tools.length, allowed.size);
        const tagSchema = descriptions.tools.find(tool => tool.name === 'list-hmi-tags').inputSchema.properties;
        for (const key of ['max-scanned', 'snapshot-mode', 'include-display-names']) assert(tagSchema[key], key);
        await host('list-instances');
        await host('open-tia-portal', { 'with-ui': false, 'portal-version': 'V21.1', confirm: true });
        owned = true;
        assert.equal((await host('list-projects')).length, 0);
        await host('retrieve-project', { 'archive-path': archive, 'target-directory': restore, confirm: true });
        opened = true;
        const info = await host('get-project-info');
        assert(field(info, 'isToolkitOwned') && lower(path.normalize(field(info, 'path'))) ===
            lower(path.join(restore, project, project + '.ap21_1')), 'Unexpected selected project or ownership.');
        const hmis = await host('list-hmis');
        assert.equal(hmis.length, 1);
        assert.equal(field(hmis[0], 'parentDevice'), station);
        selected = field(hmis[0], 'name'); hmiPath = field(hmis[0], 'path');
        evidence = mode === 'gold' ? (memberCase ? await memberCase.qualifyMember(tags) : await qualify()) : await launchModel();
        verifyRows((await tags({ 'root-path': readback.path, 'max-depth': 0 })).rows, [readback]);
    } finally {
        if (socket) socket.destroy();
        if (server) server.close();
        try {
            if (opened) {
                await host('close-project', { save: false, confirm: true });
                assert.equal((await host('list-projects')).length, 0, 'Fixture did not close.');
            }
        } finally {
            try { if (owned) await host('close-tia-portal', { confirm: true }); }
            finally { native.stdin.end(); fs.closeSync(nativeLog); }
        }
        assert.equal(sha(archive), pins.archiveSha256);
    }
    const result = { mode, scenario, ...pins, ...evidence };
    fs.writeFileSync(path.join(directory, 'result.json'), JSON.stringify(result, null, 2) + '\n', { flag: 'wx' });
    console.log('CHECKPOINT', JSON.stringify(result));
    if (mode === 'model' && !result.valid) process.exitCode = 20;
}

function readCsv(text) {
    const records = [];
    let row = [], value = '', quoted = false;
    const data = text.replace(/^\uFEFF/, '') + '\n';
    for (let i = 0; i < data.length; i++) {
        const c = data[i];
        if (c === '"') {
            if (quoted && data[i + 1] === '"') { value += '"'; i++; }
            else quoted = !quoted;
        } else if (!quoted && (c === ',' || c === '\n')) {
            row.push(value.replace(/\r$/, '')); value = '';
            if (c === '\n') { if (row.length > 1) records.push(row); row = []; }
        } else value += c;
    }
    const header = records.shift() ?? [];
    return records.map(row => Object.fromEntries(header.map((name, i) => [name, row[i]])));
}
