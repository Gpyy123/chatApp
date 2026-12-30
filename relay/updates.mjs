import { open, readFile } from 'node:fs/promises';
import { join } from 'node:path';
import { pipeline } from 'node:stream/promises';

const installer = /^\/updates\/(Pawroom-Setup-(?:0|[1-9]\d{0,4})\.(?:0|[1-9]\d{0,4})\.(?:0|[1-9]\d{0,4})\.exe)$/;
const maxInstaller = 20 * 1024 * 1024;

export async function serveUpdate(directory, path, response) {
  if (!directory) return false;
  if (path === '/updates/latest') {
    let manifest;
    try { manifest = await readFile(join(directory, 'latest.json')); }
    catch (error) {
      if (error.code === 'ENOENT') return false;
      throw error;
    }
    if (manifest.length > 8192) return false;
    response.writeHead(200, {
      'Content-Type': 'application/json; charset=utf-8', 'Cache-Control': 'no-store',
      'Content-Length': manifest.length,
    });
    response.end(manifest);
    return true;
  }
  const match = installer.exec(path);
  if (!match) return false;
  let file;
  try { file = await open(join(directory, match[1]), 'r'); }
  catch (error) {
    if (error.code === 'ENOENT') return false;
    throw error;
  }
  try {
    const { size } = await file.stat();
    if (size < 1024 || size > maxInstaller) return false;
    response.writeHead(200, {
      'Content-Type': 'application/octet-stream', 'Content-Length': size,
      'Content-Disposition': `attachment; filename="${match[1]}"`,
      'Cache-Control': 'public, max-age=31536000, immutable',
      'X-Content-Type-Options': 'nosniff',
    });
    await pipeline(file.createReadStream({ autoClose: false }), response);
    return true;
  } finally { await file.close(); }
}
