'use strict';

const assert = require('node:assert/strict');
const { readFileSync } = require('node:fs');
const path = require('node:path');
const { test } = require('node:test');
const vm = require('node:vm');

const workerPath = path.join(__dirname, '../src/ClaudeProtection/Assets/ClaudeProtectionPortable-worker.cjs');
const worker = readFileSync(workerPath, 'utf8');

const configPath = 'C:\\v2rayN\\binConfigs\\config.json';
const statePath = 'C:\\Protector\\Data\\protection-state.txt';
const proofPath = path.win32.join(path.win32.dirname(statePath), 'verified-xray-route.json');
const listener = { Id: 42, Started: '621355968000000010' };
const rules = require('../setup/v2rayN-Claude-Proxy-Rule.json').map(({ domain, outboundTag }) => ({ domain, outboundTag }));
const config = { routing: { rules }, api: { services: ['StatsService'] } };
const entry = worker.lastIndexOf('\nmain().catch(');
assert.ok(entry > 0);

function fixture() {
    const files = new Map();
    const state = { config: null, mtimeNs: 0n };
    const fs = {
        open: async () => {
            if (state.config == null) throw Object.assign(new Error('file missing'), { code: 'ENOENT' });
            return { readFile: async () => state.config, stat: async () => ({ mtimeNs: state.mtimeNs }), close: async () => {} };
        },
        readFile: async name => files.get(name) ?? null,
        writeFile: async (name, content) => files.set(name, content),
        rename: async (source, target) => {
            files.set(target, files.get(source));
            files.delete(source);
        },
        rm: async name => files.delete(name)
    };
    return {
        state,
        files,
        worker: (overrides = {}) => vm.runInNewContext(worker.slice(0, entry) + '\nroutesAreLoaded;', {
            require: name => name === 'node:fs/promises' ? fs : require(name),
            process: { env: { CLAUDE_GUARD_XRAY_CONFIG: configPath, CLAUDE_GUARD_STATE_FILE: statePath, ...overrides } }
        })
    };
}

test('restores route verification after worker restart only for the same Xray process, path and port', async () => {
    const { state, files, worker: startWorker } = fixture();
    const check = startWorker();
    assert.equal(await check(listener), false);
    state.config = JSON.stringify({ ...config, outbounds: [{ settings: { password: 'do not persist' } }] });
    assert.equal(await check(listener), true);
    assert.deepEqual(JSON.parse(files.get(proofPath)), { listener: `42:${listener.Started}`, configPath, port: 10808 });
    state.config = null;

    const restarted = startWorker();
    assert.equal(await restarted(null), false);
    assert.equal(await restarted(listener), true);
    assert.equal(await restarted({ ...listener, Started: '621355968000000020' }), false);
    assert.equal(await restarted({ ...listener, Id: 43 }), false);
    assert.equal(await startWorker({ CLAUDE_GUARD_XRAY_PORT: '443' })(listener), false);
    assert.equal(await startWorker({ CLAUDE_GUARD_XRAY_CONFIG: 'other.json' })(listener), false);
});

test('invalid replacement config revokes saved proof across worker restarts', async () => {
    const { state, files, worker: startWorker } = fixture();
    const check = startWorker();
    state.config = JSON.stringify(config);
    assert.equal(await check(listener), true);
    state.config = '{';
    assert.equal(await check(listener), false);
    assert.equal(files.has(proofPath), false);
    state.config = null;
    assert.equal(await startWorker()(listener), false);
});

test('runtime-modifiable routes and files written after core startup cannot seed the cache', async () => {
    const { state, worker: startWorker } = fixture();
    const check = startWorker();
    for (const service of ['RoutingService', 'HandlerService']) {
        state.config = JSON.stringify({ ...config, api: { services: [service] } });
        assert.equal(await check(listener), true);
        state.config = null;
        assert.equal(await startWorker()(listener), false);
    }
    state.mtimeNs = 1100n;
    state.config = JSON.stringify(config);
    assert.equal(await check(listener), true);
    state.config = null;
    assert.equal(await startWorker()(listener), false);
});
