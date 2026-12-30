import { strict as assert } from 'node:assert';
import { spawn } from 'node:child_process';
import { once } from 'node:events';
import { mkdtemp, readFile, rm, writeFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import { makeRelay } from '../relay/server.mjs';

const directory = resolve(process.argv[2] ?? '.pawroom-tools/updates');
const manifest = JSON.parse(await readFile(join(directory, 'latest.json'), 'utf8'));
const filename = `Pawroom-Setup-${manifest.version}.exe`;
const servers = [];
const fixtures = await mkdtemp(join(tmpdir(), 'pawroom-update-test-'));
const corrupt = await mkdtemp(join(tmpdir(), 'pawroom-update-test-'));

try {
  await writeFile(join(fixtures, 'latest.json'), JSON.stringify({ ...manifest, size: manifest.size + 1 }));
  const changed = await readFile(join(directory, filename));
  changed[changed.length - 1] ^= 1;
  await writeFile(join(corrupt, filename), changed);
  const local = await listen(directory);
  const fakeManifest = await listen(fixtures);
  const fakeInstaller = await listen(corrupt);
  const result = await fetch(`${local}/updates/latest`);
  assert.equal(result.headers.get('cache-control'), 'no-store');
  assert.deepEqual(await result.json(), manifest);
  for (const path of ['/updates/latest.json', '/updates/Pawroom-Setup.exe', '/updates/%2e%2e/update-signing.dpapi']) {
    assert.equal((await fetch(local + path)).status, 404);
  }
  const client = spawn(resolve('dist/Pawroom.Smoke.exe'),
    ['--updates', local, fakeManifest, fakeInstaller, manifest.version], { stdio: 'inherit', windowsHide: true });
  const timer = setTimeout(() => client.kill(), 30_000);
  try {
    const [code] = await once(client, 'exit');
    assert.equal(code, 0);
  } finally { clearTimeout(timer); }
} finally {
  await Promise.all(servers.map(server => new Promise(resolve => {
    server.close(resolve);
    server.closeAllConnections();
  })));
  await Promise.all([fixtures, corrupt].map(path => rm(path, { recursive: true })));
}

async function listen(updateDirectory) {
  const server = makeRelay({ updateDirectory });
  servers.push(server);
  server.listen(0, '127.0.0.1');
  await once(server, 'listening');
  return `http://127.0.0.1:${server.address().port}`;
}
