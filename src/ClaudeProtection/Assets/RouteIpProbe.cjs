'use strict';

const net = require('node:net');
const tls = require('node:tls');
const throughGuard = process.env.CLAUDE_TRACE_MODE === 'guard';
// A numeric IPv4 CONNECT target makes Xray open the trace connection over IPv4.
// The direct path already connects to an IPv4 address on the physical adapter.
const host = throughGuard ? '1.1.1.1' : 'www.cloudflare.com';
const port = Number(process.env.CLAUDE_TRACE_PORT);

function trace() {
    return new Promise((resolve, reject) => {
        if (!Number.isInteger(port) || port < 1 || port > 65535) return reject(new Error('Invalid local port'));
        const socket = net.createConnection(port, '127.0.0.1');
        let secure;
        let done = false;
        let proxyReply = Buffer.alloc(0);
        const timer = setTimeout(() => finish(new Error('Timed out')), 8500);

        function finish(error, result) {
            if (done) return;
            done = true;
            clearTimeout(timer);
            if (secure) secure.destroy();
            socket.destroy();
            if (error) reject(error);
            else resolve(result);
        }

        function openTls() {
            secure = tls.connect({
                socket,
                servername: throughGuard ? undefined : host,
                rejectUnauthorized: true,
                checkServerIdentity: (_, certificate) => tls.checkServerIdentity(host, certificate)
            }, () => {
                secure.write('GET /cdn-cgi/trace HTTP/1.0\r\nHost: ' + host + '\r\nConnection: close\r\n\r\n');
            });
            let body = '';
            secure.on('error', finish);
            secure.on('data', chunk => {
                body += chunk.toString('utf8');
                if (body.length > 10000) finish(new Error('Unexpected response size'));
            });
            secure.on('end', () => {
                const split = body.indexOf('\r\n\r\n');
                if (split < 0 || !/^HTTP\/1\.[01] 200(?: |\r)/.test(body)) {
                    return finish(new Error('Cloudflare did not return HTTP 200'));
                }
                const values = new Map(
                    body.slice(split + 4).split(/\r?\n/)
                        .map(line => [line.slice(0, line.indexOf('=')), line.slice(line.indexOf('=') + 1).trim()])
                );
                const ip = values.get('ip');
                const country = values.get('loc');
                if (!net.isIPv4(ip || '')) return finish(new Error('No valid public IPv4 in trace output'));
                finish(null, { ip, country: /^[A-Z]{2}$/.test(country || '') ? country : '' });
            });
            secure.on('close', () => {
                if (!done) finish(new Error('The secure connection closed early'));
            });
        }

        function receiveProxyReply(chunk) {
            proxyReply = Buffer.concat([proxyReply, chunk]);
            if (proxyReply.length > 8192) return finish(new Error('Invalid guard response'));
            const end = proxyReply.indexOf('\r\n\r\n');
            if (end < 0) return;
            if (!/^HTTP\/1\.[01] 200(?: |\r)/.test(proxyReply.toString('latin1', 0, end))) {
                return finish(new Error('The Claude route refused the test'));
            }
            socket.off('data', receiveProxyReply);
            if (proxyReply.length > end + 4) socket.unshift(proxyReply.subarray(end + 4));
            openTls();
        }

        socket.on('error', finish);
        socket.on('close', () => {
            if (!secure && !done) finish(new Error('The local path closed'));
        });
        socket.once('connect', () => {
            if (throughGuard) {
                socket.on('data', receiveProxyReply);
                socket.write('CONNECT ' + host + ':443 HTTP/1.1\r\nHost: ' + host + ':443\r\n\r\n');
            } else {
                openTls();
            }
        });
    });
}

trace().then(result => process.stdout.write(JSON.stringify(result))).catch(error => {
    process.stderr.write(error.message);
    process.exitCode = 1;
});
