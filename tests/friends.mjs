import { strict as assert } from 'node:assert';
import { mkdtemp, unlink, rmdir } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { randomBytes } from 'node:crypto';
import { test } from 'node:test';
import { makeRelay } from '../relay/server.mjs';

test('friends persist, and only an accepted knock creates a private room', async () => {
  const folder = await mkdtemp(join(tmpdir(), 'pawroom-friends-'));
  const store = join(folder, 'friends.json');
  let server;
  let base;
  let time = Date.now();
  async function start() {
    server = makeRelay({ socialStore: store, now: () => time });
    await new Promise(resolve => server.listen(0, '127.0.0.1', resolve));
    base = `http://127.0.0.1:${server.address().port}`;
  }
  async function stop() {
    const stopped = new Promise(resolve => server.close(resolve));
    server.closeAllConnections();
    await stopped;
    server = null;
  }
  async function call(path, key, body, status = 200, error) {
    const response = await fetch(base + path, {
      method: 'POST', headers: {
        ...(key ? { Authorization: `Bearer ${key}` } : {}),
        'Content-Type': 'application/json',
      }, body: JSON.stringify(body),
    });
    const result = await response.json();
    assert.equal(response.status, status, JSON.stringify(result));
    if (error) assert.equal(result.error, error);
    return result;
  }

  const a = randomBytes(32).toString('hex');
  const b = randomBytes(32).toString('hex');
  const c = randomBytes(32).toString('hex');
  const profile = { nickname: '桌宠', color: 'klee', available: true };
  const status = key => call('/social/state', key, profile);
  try {
    await start();
    const alice = (await status(a)).self;
    const bob = (await status(b)).self;
    await status(c);
    await call('/social/knock', a, { target: bob }, 403, 'not_friends');
    const requested = await call('/social/add', a, { target: bob });
    const request = requested.requests[0];
    assert.equal(request.incoming, false);
    assert.equal((await status(b)).requests[0].incoming, true);
    await call('/social/friend-answer', c, { id: request.id, accept: true }, 404, 'request_missing');
    await call('/social/friend-answer', b, { id: request.id, accept: true });
    assert.equal((await status(a)).friends[0].id, bob);

    await stop();
    await start();
    assert.equal((await status(a)).self, alice);
    assert.equal((await status(a)).friends[0].online, false);
    await call('/social/knock', a, { target: bob }, 409, 'friend_unavailable');
    assert.equal((await status(b)).friends[0].id, alice);

    await call('/social/state', a, { ...profile, color: 'melody' });
    const knock = (await call('/social/knock', a, { target: bob })).knocks[0];
    const atDoor = await status(b);
    assert.equal(atDoor.room, null);
    assert.equal(atDoor.knocks[0].incoming, true);
    assert.equal(atDoor.knocks[0].callerColor, 'melody');
    await call('/social/knock-answer', a, { id: knock.id, accept: true }, 404, 'request_missing');
    await call('/social/knock-answer', b, { id: knock.id, accept: false });
    assert.equal((await status(a)).knocks[0].status, 'declined');
    assert.equal((await status(a)).room, null);
    time += 13_000;

    const expiring = (await call('/social/knock', a, { target: bob })).knocks[0];
    time += 60_000;
    await status(a);
    assert.equal((await status(b)).knocks.length, 0);
    await call('/social/knock-answer', b, { id: expiring.id, accept: true }, 404, 'request_missing');
    const second = (await call('/social/knock', a, { target: bob })).knocks[0];
    const accepted = await call('/social/knock-answer', b, { id: second.id, accept: true });
    const guest = accepted.room;
    const host = (await status(a)).room;
    assert.equal(host.code, guest.code);
    assert.equal(host.privateRoom, true);
    assert.notEqual(host.token, guest.token);
    assert.equal(host.members.length, 2);
    assert.equal((await status(c)).room, null);
    await call(`/rooms/${host.code}/join`, null, profile, 404, 'room_missing');
    await call(`/rooms/${host.code}/message`, host.token,
      { id: randomBytes(16).toString('hex'), target: guest.self, text: '你好' });
    await call(`/rooms/${host.code}/leave`, host.token, {});
    assert.equal((await status(a)).room, null);

    const dog = await call('/rooms', null, { ...profile, color: 'niuniu', niuniu: true }, 201);
    assert.equal(dog.members[0].color, 'niuniu');
    const legacy = await call(`/rooms/${dog.code}/join`, null, profile);
    assert.equal(legacy.members.find(member => member.id === dog.self).color, 'melody');
    await call(`/rooms/${dog.code}/leave`, legacy.token, {});
    const updated = await call(`/rooms/${dog.code}/join`, null, { ...profile, niuniu: true });
    assert.equal(updated.members.find(member => member.id === dog.self).color, 'niuniu');
  } finally {
    if (server) await stop();
    await unlink(store).catch(error => { if (error.code !== 'ENOENT') throw error; });
    await rmdir(folder);
  }
});
