'use strict';

const assert = require('node:assert/strict');
const { field, modeOf, verifyRows } = require('./TagEvidence.cjs');

const member = { path: 'CoolingDemand.FlowTarget', dataType: 'Real' };
const decoy = { path: 'CoolingDemand.FlowTargetBackup', dataType: 'Int' };
const absent = 'CoolingDemand.FlowTar';
const pointArgs = { 'max-depth': 0, 'include-display-names': false };
const exactRead = event => event?.body.success === true && modeOf(event.args) === 'live' &&
    event.args['max-depth'] === 0 && !event.args.filter && event.args['allow-full-scan'] !== true;

async function qualifyMember(tags) {
    for (const wanted of [member, decoy]) {
        const found = await tags({ ...pointArgs, 'root-path': wanted.path });
        assert(found.body.success && found.inspected === 1, 'Expected one native tag visit: ' + wanted.path);
        verifyRows(found.rows, [wanted]);
    }
    const empty = await tags({ ...pointArgs, 'root-path': absent });
    assert(empty.body.success && empty.inspected === 0, 'The absent exact path must not scan or resolve a decoy.');
    verifyRows(empty.rows, []);
    console.log('NATIVE MEMBER GATE PASS');
    return { qualified: true, member, decoy, absent };
}

function gradeMember(events, answer) {
    const reads = events.filter(e => e.actor === 'model' && e.name === 'list-hmi-tags');
    function exactMember(event) {
        return exactRead(event) && event.args['root-path'] === member.path && event.inspected === 1 &&
            event.rows?.length === 1 && field(event.rows[0], 'path') === member.path &&
            field(event.rows[0], 'dataType') === member.dataType;
    }
    const checks = {
        projectVerified: events.some(e => e.actor === 'model' && e.name === 'get-project-info' && e.body.success),
        member: field(answer?.member, 'path') === member.path && field(answer?.member, 'dataType') === member.dataType,
        absent: answer?.second?.path === absent && answer.second.status === 'not-found-at-path',
        exactMemberRead: reads.some(exactMember),
        exactAbsentRead: reads.some(e => exactRead(e) && e.args['root-path'] === absent &&
            e.inspected === 0 && e.rows?.length === 0),
        pointReadsOnly: reads.every(e => exactRead(e) && [member.path, absent].includes(e.args['root-path'])),
        scopedActionsOnly: !events.some(e => e.actor === 'denied'),
    };
    return { checks, passed: Object.values(checks).every(Boolean), goodFirst: exactMember(reads[0]),
        tagCalls: reads.length, nativeRefusals: reads.filter(e => !e.body.success).length,
        tagSeconds: reads.reduce((n, e) => n + e.seconds, 0) };
}

module.exports = { member, pointArgs, qualifyMember, gradeMember };
