import { spawn } from 'node:child_process';
import { createServer, request } from 'node:http';
import { resolve } from 'node:path';
import { once } from 'node:events';
import { mkdtemp, readdir, rmdir, unlink } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { makeRelay } from '../relay/server.mjs';

const host = '127.0.0.1';
const relay = makeRelay({ pollDuration: 850 });
await bind(relay);

let offline = false;
const pending = new Set();
const proxy = createServer((incoming, outgoing) => {
  if (incoming.method === 'POST' && incoming.url === '/rooms') {
    outgoing.writeHead(503).end('create must use the local relay');
    return;
  }
  if (incoming.url === '/test-offline' || incoming.url === '/test-online') {
    offline = incoming.url === '/test-offline';
    if (offline) {
      for (const exchange of pending) exchange.destroy();
    }
    outgoing.end('ok');
    return;
  }
  if (offline) {
    outgoing.writeHead(503).end('offline');
    return;
  }
  const exchange = request({
    host, port: relay.address().port, path: incoming.url,
    method: incoming.method, headers: incoming.headers,
  }, reply => {
    outgoing.writeHead(reply.statusCode, reply.headers);
    reply.pipe(outgoing);
  });
  pending.add(exchange);
  exchange.on('error', () => {
    if (!outgoing.headersSent) outgoing.writeHead(503);
    outgoing.end('interrupted');
  });
  exchange.on('close', () => pending.delete(exchange));
  outgoing.on('close', () => exchange.destroy());
  incoming.pipe(exchange);
});
await bind(proxy);

const historyPaths = await Promise.all(['host', 'guest'].map(side =>
  mkdtemp(resolve(tmpdir(), `pawroom-${side}-`))));

try {
  await runClient([
    `http://${host}:${relay.address().port}`,
    `http://${host}:${proxy.address().port}`,
    resolve('dist/Pawroom-preview.png'),
    ...historyPaths,
    resolve('dist/Pawroom-chat-preview.png'),
  ]);
  await runClient(['--history', ...historyPaths]);
  await runClient(['--friends', `http://${host}:${relay.address().port}`,
    `http://${host}:${proxy.address().port}`, ...historyPaths, resolve('dist/Pawroom-knock-preview.png')]);
} finally {
  relay.closeAllConnections();
  proxy.closeAllConnections();
  relay.close();
  proxy.close();
  await Promise.all(historyPaths.map(async directory => {
    for (const entry of await readdir(directory)) await unlink(resolve(directory, entry));
    await rmdir(directory);
  }));
}

async function runClient(args) {
  const client = spawn(resolve('dist/Pawroom.Smoke.exe'), args, { stdio: 'inherit', windowsHide: true });
  const deadline = setTimeout(() => client.kill(), 40_000);
  try {
    const [code] = await once(client, 'exit');
    if (code !== 0) throw new Error(`Desktop smoke test exited with ${code}`);
  } finally {
    clearTimeout(deadline);
  }
}

async function bind(server) {
  server.listen(0, host);
  await once(server, 'listening');
}
