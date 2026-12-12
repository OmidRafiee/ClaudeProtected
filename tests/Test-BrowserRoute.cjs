'use strict';

const assert = require('node:assert/strict');
const { readFileSync } = require('node:fs');
const path = require('node:path');
const { test } = require('node:test');
const vm = require('node:vm');

const workerPath = path.join(__dirname, '../src/ClaudeProtection/Assets/ClaudeProtectionPortable-worker.cjs');
const worker = readFileSync(workerPath, 'utf8');

test('temporary file loss is allowed only for the same verified Xray listener', async () => {
    const listener = { Id: 42, Started: '12345' };
    const replacement = { ...listener, Started: '67890' };
    const rules = require('../setup/v2rayN-Claude-Proxy-Rule.json').map(({ domain, outboundTag }) => ({ domain, outboundTag }));
    const config = { routing: { rules }, api: { services: ['StatsService'] } };
    let file;
    const read = async () => {
        if (file == null) throw Object.assign(new Error('file missing'), { code: 'ENOENT' });
        return file;
    };
    const entry = worker.lastIndexOf('\nmain().catch(');
    assert.ok(entry > 0);
    const check = vm.runInNewContext(worker.slice(0, entry) + '\nroutesAreLoaded;', {
        require: name => name === 'node:fs/promises' ? { readFile: read } : require(name),
        process: { env: { CLAUDE_GUARD_XRAY_CONFIG: 'config.json' } }
    });

    assert.equal(await check(listener), false);
    file = JSON.stringify(config);
    assert.equal(await check(listener), true);
    file = null;
    assert.equal(await check(listener), true);
    assert.equal(await check(replacement), false);
    assert.equal(await check(listener), false);

    file = JSON.stringify(config);
    assert.equal(await check(listener), true);
    file = '{';
    assert.equal(await check(listener), false);
    file = null;
    assert.equal(await check(listener), false);

    for (const service of ['RoutingService', 'HandlerService']) {
        file = JSON.stringify({ ...config, api: { services: [service] } });
        assert.equal(await check(listener), true);
        file = null;
        assert.equal(await check(listener), false);
    }

    file = JSON.stringify(config);
    assert.equal(await check(listener), true);
    file = null;
    assert.equal(await check(null), false);
    assert.equal(await check(listener), false);
});
