'use strict';

const { execFile } = require('node:child_process');
const net = require('node:net');
const fs = require('node:fs/promises');
const { watchFile } = require('node:fs');
const tls = require('node:tls');
const { promisify } = require('node:util');

const exec = promisify(execFile);
const claudeNames = ['Claude', 'claude-code', 'Claude Desktop', 'Claude Helper',
    'Claude Helper (Renderer)', 'Claude Helper (GPU)', 'Claude Helper (Plugin)'];
const processNames = ["'v2rayN'", "'vMB'", "'xray'", ...claudeNames.map(name => "'" + name + "'")];
const systemFolder = require('node:path').win32.join(process.env.SystemRoot || 'C:/Windows', 'System32');
const powershell = require('node:path').win32.join(systemFolder, 'WindowsPowerShell', 'v1.0', 'powershell.exe');
const port = Number(process.env.CLAUDE_GUARD_XRAY_PORT || 10808);
const gatePort = 37863;
const tunnels = new Set();
let lastHealthCheck;
let lastHealthyAt = 0;
let lastHealthyListener;
let verifiedRoute;
let lastHealthAt = 0;
let vpn = 'checking';
let probeConclusive = false;
let routingReady = false;
let claudeCount = 0;
const stateFile = process.env.CLAUDE_GUARD_STATE_FILE;
const { win32: windowsPath } = require('node:path');
const verificationFile = stateFile && windowsPath.join(windowsPath.dirname(stateFile), 'verified-xray-route.json');
const guardSession = Number(process.env.CLAUDE_GUARD_SESSION);
const ownerPid = Number(process.env.CLAUDE_GUARD_OWNER);

async function protectionEnabled() {
    if (!stateFile) return true;
    try {
        return (await fs.readFile(stateFile, 'utf8')).trim() === 'on';
    } catch {
        return false;
    }
}

function closeTunnels() {
    for (const tunnel of tunnels) tunnel.destroy();
}
const probeTargets = [
    { host: 'www.google.com', path: '/generate_204', status: 204 },
    { host: 'www.cloudflare.com', path: '/cdn-cgi/trace', status: 200 }
];
const configPath = process.env.CLAUDE_GUARD_XRAY_CONFIG;
const protectedDomains = ['claude.ai', 'claude.com', 'anthropic.com', 'claudeusercontent.com', 'cluade.ir', 'claude.ir'];
const sleep = ms => new Promise(resolve => setTimeout(resolve, ms));
const execute = (file, args) => exec(file, args, { windowsHide: true, timeout: 5000 });

async function processes() {
    const script = '(Get-Process -Name ' + processNames.join(',') +
        ' -ErrorAction SilentlyContinue | Select-Object ProcessName,Id,SessionId,' +
        '@{Name="Started";Expression={if($_.ProcessName -eq "xray" -and $_.StartTime){$_.StartTime.ToUniversalTime().Ticks.ToString()}}} ' +
        '| ConvertTo-Json -Compress)';
    const { stdout } = await execute(powershell, ['-NoProfile', '-NonInteractive', '-Command', script]);
    return [JSON.parse(stdout || '[]')].flat().filter(Boolean);
}

async function findXrayListener(all) {
    if (!all.some(p => ['v2rayn', 'vmb'].includes(p.ProcessName.toLowerCase()))) return null;
    if (!Number.isInteger(port) || port < 1 || port > 65535) return null;
    const xrayProcesses = new Map(all.filter(p => p.ProcessName.toLowerCase() === 'xray').map(p => [p.Id, p]));
    if (!xrayProcesses.size) return null;
    const { stdout } = await execute(require('node:path').win32.join(systemFolder, 'netstat.exe'), ['-ano']);
    for (const line of stdout.split(/\r?\n/)) {
        const match = /^\s*TCP\s+(?:0\.0\.0\.0|127\.0\.0\.1|\[::\]):(\d+)\s+(?:0\.0\.0\.0|\[::\]):0\s+\S+\s+(\d+)\s*$/.exec(line);
        if (match && Number(match[1]) === port && xrayProcesses.has(Number(match[2]))) {
            return xrayProcesses.get(Number(match[2]));
        }
    }
    return null;
}

function listenerIdentity(listener) {
    return listener && /^\d+$/.test(listener.Started || '') ? `${listener.Id}:${listener.Started}` : null;
}

const browserProbeTimeoutMs = 3500;
const monitorProbeTimeoutMs = 10000;

function probe({ host: probeHost, path, status: expectedStatus }, timeoutMs = browserProbeTimeoutMs) {
    return new Promise(resolve => {
        const started = process.hrtime.bigint();
        const socket = net.createConnection(port, '127.0.0.1');
        let secure;
        let response = '';
        let stage = 'tcp';
        let finished = false;
        const deadline = setTimeout(() => finish('timeout'), timeoutMs);

        function finish(outcome, status = null, errorCode = null) {
            if (finished) return;
            finished = true;
            clearTimeout(deadline);
            const durationMs = Math.round(Number(process.hrtime.bigint() - started) / 1e6);
            if (secure) secure.destroy();
            socket.destroy();
            resolve({ host: probeHost, expectedStatus, outcome, durationMs, timeoutMs, stage, status, errorCode });
        }

        socket.on('error', error => finish('error', null, error.code));
        socket.on('close', () => finish('closed'));
        socket.once('connect', () => {
            stage = 'connect';
            socket.write('CONNECT ' + probeHost + ':443 HTTP/1.1\r\nHost: ' + probeHost + ':443\r\n\r\n');
        });
        socket.on('data', function readTunnel(chunk) {
            response += chunk.toString('latin1');
            const split = response.indexOf('\r\n\r\n');
            if (split < 0 && response.length <= 8192) return;
            if (split < 0 || !/^HTTP\/1\.[01] 200(?: |\r)/.test(response)) {
                const match = /^HTTP\/1\.[01] (\d{3})(?: |\r)/.exec(response);
                return finish(match ? 'unexpected_status' : 'invalid_response', match ? Number(match[1]) : null);
            }
            socket.off('data', readTunnel);
            const remaining = response.slice(split + 4);
            if (remaining) socket.unshift(Buffer.from(remaining, 'latin1'));
            stage = 'tls';
            secure = tls.connect({ socket, servername: probeHost, rejectUnauthorized: true }, () => {
                stage = 'http';
                secure.write('GET ' + path + ' HTTP/1.1\r\nHost: ' + probeHost + '\r\nConnection: close\r\n\r\n');
            });
            secure.on('error', error => finish('error', null, error.code));
            secure.on('close', () => finish('closed'));
            let status = '';
            secure.on('data', chunk => {
                status += chunk.toString('latin1');
                if (status.includes('\r\n') || status.length > 512) {
                    const code = status.split(/\s+/, 2)[1] || '';
                    finish(code === String(expectedStatus) ? 'ok' : 'unexpected_status', /^\d{3}$/.test(code) ? Number(code) : null);
                }
            });
        });
    });
}

function claudeInUserSession(process) {
    return process.SessionId !== 0 &&
        (!Number.isInteger(guardSession) || process.SessionId === guardSession) &&
        claudeNames.some(name => name.toLowerCase() === process.ProcessName.toLowerCase());
}

async function routesAreLoaded(listener) {
    const identity = listenerIdentity(listener);
    if (!listener || !configPath) return false;
    const proof = identity && JSON.stringify({ listener: identity, configPath, port });

    let file;
    try {
        file = await fs.open(configPath, 'r');
    } catch (error) {
        if (error.code === 'ENOENT') return proof !== null && (await readRouteProof()) === proof;
        await storeRouteProof(null);
        return false;
    }

    let valid = false;
    let canSaveProof = false;
    try {
        const raw = await file.readFile('utf8');
        const config = JSON.parse(raw.replace(/^\uFEFF/, ''));
        valid = hasProtectedRoute(config.routing.rules);
        const { mtimeNs } = await file.stat({ bigint: true });
        // A file written after this core started cannot prove its startup routing.
        const epochTicks = 621355968000000000n;
        const existedAtStart = identity && mtimeNs / 100n + epochTicks <= BigInt(listener.Started);
        canSaveProof = valid && existedAtStart &&
            !(config.api?.services || []).some(service => ['RoutingService', 'HandlerService'].includes(service));
    } catch {
        valid = false;
    } finally {
        await file.close();
    }
    await storeRouteProof(canSaveProof ? proof : null);
    return valid;
}

function hasProtectedRoute(rules) {
    if (!Array.isArray(rules)) return false;
    const candidate = rules.findIndex(rule => Array.isArray(rule.domain));
    if (candidate < 0) return false;
    const rule = rules[candidate];
    if (rule.outboundTag !== 'proxy' || rule.inboundTag || rule.ip || rule.port ||
        rule.source || rule.protocol || rule.user || rule.attrs ||
        (rule.network && rule.network !== 'tcp,udp')) return false;
    const earlierUnconditionalRule = rules.slice(0, candidate).some(before =>
        !before.inboundTag && !before.ip && !before.port && (!before.network || before.network === 'tcp,udp'));
    return !earlierUnconditionalRule && protectedDomains.every(domain => rule.domain.includes('domain:' + domain));
}

async function readRouteProof() {
    if (verifiedRoute === undefined) {
        verifiedRoute = verificationFile ? await fs.readFile(verificationFile, 'utf8').catch(() => null) : null;
    }
    return verifiedRoute;
}

async function storeRouteProof(proof) {
    if ((await readRouteProof()) === proof) return;
    verifiedRoute = proof;
    if (!verificationFile) return;
    try {
        if (proof === null) {
            await fs.rm(verificationFile, { force: true });
        } else {
            const pending = verificationFile + '.tmp';
            await fs.writeFile(pending, proof, 'utf8');
            await fs.rename(pending, verificationFile);
        }
    } catch {
        // A cache I/O error must not interrupt a route verified from the live file.
    }
}

async function probeUpstream() {
    // When one test endpoint is unavailable, the other can still establish a working proxy.
    return Promise.any(probeTargets.map(target => probe(target).then(ok => {
        if (ok.outcome !== 'ok') throw new Error('Proxy test failed');
        return true;
    }))).catch(() => false);
}

async function health(force = false, details = null) {
    if (!lastHealthCheck) {
        lastHealthCheck = (async () => {
            try {
                probeConclusive = false;
                const listener = await findXrayListener(await processes());
                const identity = listenerIdentity(listener);
                routingReady = await routesAreLoaded(listener);
                let upstream = false;
                if (listener && details) {
                    // Closing a running session needs a more tolerant connectivity check than opening a browser tunnel.
                    details.targets = await Promise.all(probeTargets.map(target => probe(target, monitorProbeTimeoutMs)));
                    upstream = details.targets.some(target => target.outcome === 'ok');
                } else if (listener) {
                    upstream = !force && identity && identity === lastHealthyListener && Date.now() - lastHealthyAt < 2000
                        ? true : await probeUpstream();
                }
                if (details) details.reason = !listener ? 'listener_unavailable' : upstream ? 'proxy_available' : 'all_targets_failed';
                probeConclusive = true;
                vpn = upstream ? 'online' : 'offline';
                routingReady = await routesAreLoaded(listener);
                lastHealthAt = Date.now();
                const ok = upstream && routingReady;
                lastHealthyAt = ok ? lastHealthAt : 0;
                lastHealthyListener = ok ? identity : null;
                return ok;
            } catch {
                if (details) details.reason = 'checker_error';
                lastHealthAt = Date.now();
                lastHealthyAt = 0;
                routingReady = false;
                vpn = 'offline';
                return false;
            }
        })().finally(() => { lastHealthCheck = undefined; });
    }
    return lastHealthCheck;
}

function reject(client) {
    if (!client.destroyed) client.end('HTTP/1.1 503 Service Unavailable\r\nConnection: close\r\nContent-Length: 0\r\n\r\n');
}

function accept(client) {
    client.on('error', () => client.destroy());
    client.setTimeout(8000, () => client.destroy());
    let header = Buffer.alloc(0);
    client.on('data', async function read(chunk) {
        header = Buffer.concat([header, chunk]);
        if (header.length > 65536) return reject(client);
        if (!header.includes('\r\n\r\n')) return;
        client.off('data', read);
        client.pause();

        if (header.toString('latin1', 0, 100).startsWith('GET /status HTTP/1.')) {
            if (Date.now() - lastHealthAt > 4500) void health(true);
            const payload = JSON.stringify({ enabled: await protectionEnabled(), vpn, routingReady, claudeCount, ownerPid });
            return client.end('HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: ' +
                Buffer.byteLength(payload) + '\r\nConnection: close\r\n\r\n' + payload);
        }
        if (!await protectionEnabled() || !await health() ||
            !await protectionEnabled() || client.destroyed) return reject(client);
        const upstream = net.createConnection(port, '127.0.0.1');
        tunnels.add(client);
        client.once('close', () => {
            tunnels.delete(client);
            upstream.destroy();
        });
        upstream.once('error', () => reject(client));
        upstream.once('close', () => client.destroy());
        upstream.once('connect', () => {
            client.setTimeout(0);
            upstream.write(header);
            upstream.pipe(client);
            client.pipe(upstream);
            client.resume();
        });
    });
}

async function main() {
    if (process.argv.includes('--check')) {
        const details = { reason: 'not_run', targets: probeTargets.map(({ host, status }) => ({ host, expectedStatus: status, outcome: 'not_run', durationMs: null })) };
        const ok = await health(true, details);
        console.log(JSON.stringify({ vpn, routingReady, protectedProxyReady: ok, probeConclusive, ...details }));
        process.exitCode = ok ? 0 : 1;
        return;
    }

    const server = net.createServer(accept);
    await new Promise((resolve, rejectStart) => {
        server.once('error', rejectStart);
        server.listen(gatePort, '127.0.0.1', { exclusive: true }, resolve);
    });
    if (stateFile) {
        watchFile(stateFile, { interval: 250 }, async () => {
            if (!await protectionEnabled()) closeTunnels();
        });
    }
    while (true) {
        if (Number.isInteger(ownerPid)) {
            try { process.kill(ownerPid, 0); } catch { process.exit(0); }
        }
        try {
            const all = await processes();
            claudeCount = all.filter(claudeInUserSession).length;
            const enabled = await protectionEnabled();
            if (!enabled) closeTunnels();
            if (enabled && (claudeCount || tunnels.size) && !await health(true)) {
                if (await protectionEnabled()) {
                    closeTunnels();
                }
            }
        } catch {
            lastHealthyAt = 0;
            lastHealthAt = Date.now();
            vpn = 'offline';
            closeTunnels();
        }
        await sleep(1800);
    }
}

main().catch(error => {
    if (error.code !== 'EADDRINUSE') {
        console.error(error.message);
        process.exitCode = 1;
    }
});
