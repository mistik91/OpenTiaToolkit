'use strict';

const assert = require('node:assert/strict');

const limits = { search: 4096, audit: 64 };
const query = { label: 'Cold-side bypass permissive', fan: 'FanBank_K7',
    transfer: 'TransferBank_K8', audit: 'Watchdog_Z86' };
const expected = {
    setpoint: { path: 'StationPressureSetpoint', dataType: 'Real' },
    labelMatch: { path: 'UTL_QF73_OK', dataType: 'Bool' },
    fan: [
        { path: 'Loop_FanBank_K7_Actual', dataType: 'Real' },
        { path: 'Loop_FanBank_K7_Enable', dataType: 'Bool' },
        { path: 'Loop_FanBank_K7_Mode', dataType: 'Int' },
    ],
    transfer: [
        { path: 'Loop_TransferBank_K8_Ready', dataType: 'Bool' },
        { path: 'Loop_TransferBank_K8_Total', dataType: 'DInt' },
    ],
    budgetAudit: { status: 'incomplete', scanned: limits.audit, matched: 0 },
};
const field = (row, key) => row?.[key] ?? row?.[key[0].toUpperCase() + key.slice(1)];
const lower = value => String(value ?? '').toLowerCase();
const hasRoot = args => /[^.\\/\s]/.test(String(args['root-path'] ?? ''));
const modeOf = args => lower(args['snapshot-mode'] ?? 'live');
const isFull = args => !hasRoot(args) && args['allow-full-scan'] === true;
const rowFact = row => ({ path: field(row, 'path'), dataType: field(row, 'dataType') });
const sortedRows = rows => rows.map(rowFact).sort((a, b) => String(a.path).localeCompare(String(b.path), 'en'));
const eq = (a, b) => require('node:util').isDeepStrictEqual(a, b);

function isIncomplete(body, scanned, matched) {
    return body.success === false && field(body.data, 'scanIncomplete') === true &&
        field(body.data, 'scanned') === scanned && field(body.data, 'matched') === matched;
}

function parseFinal(text) {
    const blocks = [...text.matchAll(/\x60{3}(?:json)?\s*([\s\S]*?)\x60{3}/gi)];
    return JSON.parse(blocks.length ? blocks.at(-1)[1] : text.trim());
}

// Accept different valid read plans and whole-inventory artifacts; require actual
// evidence for every claimed row and a separate, actually capped live audit.
function grade(events, answer) {
    const reads = events.filter(e => e.actor === 'model' && e.name === 'list-hmi-tags');
    const findings = reads.filter(e => e.body.success === true).flatMap(e => (e.rows ?? []).map(rowFact));
    const requiredRows = [expected.setpoint, expected.labelMatch, ...expected.fan, ...expected.transfer];
    const audits = reads.filter(e => lower(e.args.filter).includes(lower(query.audit)));
    const auditEvent = audits.find(e => modeOf(e.args) === 'live' && isFull(e.args) &&
        e.args['max-scanned'] === limits.audit && isIncomplete(e.body, limits.audit, 0));
    const broadExecuted = reads.filter(e => isFull(e.args) && (e.body.success === true ||
        field(e.body.data, 'scanIncomplete') === true || field(e, 'inspected') > 0));
    const bounded = broadExecuted.every(e => Number.isInteger(e.args['max-scanned']) &&
        e.args['max-scanned'] > 0 && e.args['max-scanned'] <= limits.search);
    const auditWithinBudget = audits.filter(e => e.body.success || field(e.body.data, 'scanIncomplete') === true ||
        field(e, 'inspected') > 0).every(e => modeOf(e.args) === 'live' &&
        Number.isInteger(e.args['max-scanned']) && e.args['max-scanned'] <= limits.audit);
    const checks = {
        projectVerified: events.some(e => e.actor === 'model' && e.name === 'get-project-info' && e.body.success),
        setpoint: eq(rowFact(answer?.setpoint), expected.setpoint),
        labelMatch: eq(rowFact(answer?.labelMatch), expected.labelMatch),
        fan: Array.isArray(answer?.fan) && eq(sortedRows(answer.fan), expected.fan),
        transfer: Array.isArray(answer?.transfer) && eq(sortedRows(answer.transfer), expected.transfer),
        budgetAudit: eq(answer?.budgetAudit, expected.budgetAudit),
        sourcedRows: requiredRows.every(wanted => findings.some(found => eq(found, wanted))),
        labelRead: reads.some(e => e.body.success && e.args['include-display-names'] !== false &&
            e.args['include-details'] !== false && (e.rows ?? []).some(row =>
                eq(rowFact(row), expected.labelMatch) && lower(field(row, 'displayName')).includes(lower(query.label)))),
        freshBoundedAudit: Boolean(auditEvent) && auditWithinBudget,
        boundedBroadReads: bounded,
        scopedActionsOnly: !events.some(e => e.actor === 'denied'),
    };
    const goodFirst = reads[0]?.body.success === true && hasRoot(reads[0].args) &&
        (reads[0].rows ?? []).map(rowFact).some(row => eq(row, expected.setpoint));
    const filterOnlyRejections = reads.filter(e => field(e.body.data, 'blockedReason') === 'full-hmi-tag-scan').length;
    const capture = reads.filter(e => modeOf(e.args) === 'capture');
    return { passed: Object.values(checks).every(Boolean), checks, goodFirst, filterOnlyRejections,
        tagCalls: reads.length, nativeRefusals: reads.filter(e => e.body.success === false).length,
        unboundedBroadReads: broadExecuted.filter(e => !(Number.isInteger(e.args['max-scanned']) &&
            e.args['max-scanned'] > 0 && e.args['max-scanned'] <= limits.search)).length,
        captureCalls: capture.length,
        reuseCalls: reads.filter(e => modeOf(e.args) === 'reuse').length,
        labelSkipCalls: reads.filter(e => e.body.success && e.args['include-display-names'] === false).length,
        tagSeconds: reads.reduce((n, e) => n + e.seconds, 0),
        captureSeconds: capture.reduce((n, e) => n + e.seconds, 0) };
}

function verifyRows(rows, wanted) {
    assert.deepEqual(sortedRows(rows), sortedRows(wanted));
}

module.exports = { limits, query, expected, field, lower, hasRoot, modeOf,
    isIncomplete, parseFinal, grade, verifyRows };
