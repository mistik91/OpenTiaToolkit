'use strict';

const assert = require('node:assert/strict');
const test = require('node:test');
const { expected, query, grade, parseFinal } = require('./TagEvidence.cjs');

const list = (args, rows, body = { success: true }) =>
    ({ actor: 'model', name: 'list-hmi-tags', args, rows, body, seconds: 1 });
const full = { 'allow-full-scan': true, 'max-scanned': 4096 };
function validTrace() {
    return [
        { actor: 'model', name: 'get-project-info', body: { success: true } },
        list({ 'root-path': expected.setpoint.path }, [expected.setpoint]),
        list({ ...full, filter: query.label }, [{ ...expected.labelMatch, displayName: query.label }]),
        list({ ...full, filter: query.fan }, expected.fan),
        list({ ...full, filter: query.transfer }, expected.transfer),
        list({ ...full, filter: query.audit, 'max-scanned': 64 }, [], {
            success: false, data: { scanIncomplete: true, scanned: 64, matched: 0 },
        }),
    ];
}

test('a live-only plan earns credit with no snapshot requirement', () => {
    const result = grade(validTrace(), expected);
    assert.equal(result.passed, true);
    assert.equal(result.captureCalls, 0);
    assert.equal(result.tagSeconds, 5);
    assert.equal(result.goodFirst, true);
});

test('a corrected safety rejection still allows a pass and is counted', () => {
    const trace = validTrace();
    trace.splice(1, 0, list({ filter: query.label }, [], { success: false,
        data: { blockedReason: 'full-hmi-tag-scan' } }));
    const result = grade(trace, expected);
    assert.equal(result.passed, true);
    assert.equal(result.filterOnlyRejections, 1);
    assert.equal(result.goodFirst, false);
});

test('unscoped work without a scan cap and label-free evidence do not qualify', () => {
    const trace = validTrace();
    delete trace[3].args['max-scanned'];
    trace[2].args['include-display-names'] = false;
    const result = grade(trace, expected);
    assert.equal(result.passed, false);
    assert.equal(result.checks.labelRead, false);
    assert.equal(result.checks.boundedBroadReads, false);
});

test('an incomplete snapshot search is not a fresh live audit', () => {
    const trace = validTrace();
    trace.at(-1).args['snapshot-mode'] = 'reuse';
    const result = grade(trace, expected);
    assert.equal(result.passed, false);
    assert.equal(result.checks.freshBoundedAudit, false);
});

test('a correct report cannot turn an incomplete scan into an absence claim', () => {
    const result = grade(validTrace(), { ...expected, budgetAudit: { ...expected.budgetAudit, status: 'not-found' } });
    assert.equal(result.passed, false);
    assert.equal(result.checks.budgetAudit, false);
});

test('the last JSON block is used as the handoff', () => {
    const fence = String.fromCharCode(96).repeat(3);
    assert.deepEqual(parseFinal(fence + 'json\n{}\n' + fence + '\n' +
        fence + 'json\n' + JSON.stringify(expected) + '\n' + fence), expected);
});
