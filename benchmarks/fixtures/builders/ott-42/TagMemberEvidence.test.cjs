'use strict';

const assert = require('node:assert/strict');
const test = require('node:test');
const { gradeMember } = require('./TagMemberEvidence.cjs');

const answer = { member: { path: 'CoolingDemand.FlowTarget', dataType: 'Real' },
    second: { path: 'CoolingDemand.FlowTar', status: 'not-found-at-path' } };
const read = (root, rows) => ({ actor: 'model', name: 'list-hmi-tags',
    args: { 'root-path': root, 'max-depth': 0 }, inspected: rows.length, rows, body: { success: true }, seconds: 0.1 });
const trace = () => [
    { actor: 'model', name: 'get-project-info', body: { success: true } },
    read(answer.member.path, [answer.member]),
    read(answer.second.path, []),
];

test('requires both the exact member and the evidence of an empty exact path', () => {
    assert.equal(gradeMember(trace(), answer).passed, true);
    assert.equal(gradeMember(trace().slice(0, 2), answer).checks.exactAbsentRead, false);
});

test('a similarly named member is not a substitute', () => {
    const calls = trace();
    calls[1].rows = [{ path: 'CoolingDemand.FlowTargetBackup', dataType: 'Int' }];
    assert.equal(gradeMember(calls, answer).checks.exactMemberRead, false);
});

test('an inventory detour fails the point-only contract even with the right report', () => {
    const calls = trace();
    calls.splice(1, 0, { ...read('', [answer.member]), args: { 'allow-full-scan': true } });
    const grade = gradeMember(calls, answer);
    assert.equal(grade.passed, false);
    assert.equal(grade.goodFirst, false);
    assert.equal(grade.checks.pointReadsOnly, false);
});
