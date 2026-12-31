import { createServer } from 'node:http';
import { randomBytes, randomInt } from 'node:crypto';
import { pathToFileURL } from 'node:url';
import { makeSocial, SocialError } from './social.mjs';
import { serveUpdate } from './updates.mjs';

const alphabet = 'ABCDEFGHJKLMNPQRSTUVWXYZ23456789';
const actions = new Set(['wave', 'pet', 'feed']);
const legacyAvatars = ['klee', 'melody'];
const avatars = new Set([...legacyAvatars, 'niuniu']);
const heartbeatTimeout = 35_000;
const reservationTimeout = 180_000;
const maxRooms = 200;
const maxRoomMessages = 1000;
const messageId = /^[0-9a-f]{32}$/;

class RequestError extends Error {
  constructor(status, code) {
    super(code);
    this.status = status;
  }
}

function send(response, status, body) {
  response.writeHead(status, {
    'Content-Type': 'application/json; charset=utf-8',
    'Cache-Control': 'no-store',
  });
  response.end(JSON.stringify(body));
}

async function readBody(request) {
  const chunks = [];
  let length = 0;
  for await (const chunk of request.iterator({ destroyOnReturn: false })) {
    length += chunk.length;
    if (length > 4096) {
      request.resume();
      return null;
    }
    chunks.push(chunk);
  }
  try {
    const body = JSON.parse(Buffer.concat(chunks).toString('utf8'));
    return body && typeof body === 'object' && !Array.isArray(body) ? body : null;
  } catch {
    return null;
  }
}

export function makeRelay({ pollDuration = 18_000, now = Date.now, socialStore, updateDirectory } = {}) {
  const rooms = new Map();
  const entryLimits = new Map();
  const instance = randomBytes(12).toString('hex');
  const social = makeSocial({
    store: socialStore, now, limitRegistration: limitEntries,
    readProfile(body) {
      if (!avatars.has(body?.color)) throw new RequestError(400, 'invalid_color');
      return { nickname: readNickname(body.nickname), color: body.color, chat: true, niuniu: body.niuniu === true };
    },
    createRoom(first, second) {
      sweep();
      const room = newRoom(true);
      return [addMember(room, first), addMember(room, second)].map(entry =>
        ({ ...entry, ...snapshot(room, room.members.get(entry.token), room.revision) }));
    },
    hasSeat: entry => rooms.get(entry.code)?.members.has(entry.token) ?? false,
  });

  function snapshot(room, member, since) {
    return {
      revision: room.revision,
      members: [...room.members.values()].map(({ id, color, nickname, online, chat }) => ({
        id, color: id !== member.id && color === 'niuniu' && !member.niuniu
          ? legacyAvatars.find(avatar => avatar !== member.color) : color, nickname, online, chat,
      })),
      events: room.events.filter(event => event.revision > since),
      messages: member.chat ? room.messages.filter(message =>
        message.revision > since && (message.from === member.id || message.to === member.id)) : undefined,
    };
  }

  function publish(room, event, message) {
    room.revision += 1;
    if (event) {
      room.events.push({ ...event, revision: room.revision });
      if (room.events.length > 32) room.events.shift();
    }
    if (message) {
      message.revision = room.revision;
      room.messages.push(message);
    }
    for (const reply of [...room.listeners]) reply();
  }

  function sweep() {
    const time = now();
    for (const room of rooms.values()) {
      let changed = false;
      for (const [token, member] of room.members) {
        const age = time - member.seenAt;
        if (age >= reservationTimeout) {
          room.members.delete(token);
          changed = true;
        } else if (age >= heartbeatTimeout && member.online) {
          member.online = false;
          changed = true;
        }
      }
      if (changed) publish(room);
      if (!room.members.size) rooms.delete(room.code);
    }
    for (const [address, limit] of entryLimits) {
      if (time >= limit.resetAt) entryLimits.delete(address);
    }
  }

  function limitEntries(address) {
    const time = now();
    let limit = entryLimits.get(address);
    if (!limit || time >= limit.resetAt) {
      limit = { count: 0, resetAt: time + 60_000 };
      entryLimits.set(address, limit);
    }
    if (++limit.count > 60) throw new RequestError(429, 'rate_limited');
  }

  function readNickname(value) {
    const nickname = typeof value === 'string' ? value.trim() : '';
    if (!nickname.length || nickname.length > 20 || /[\p{Cc}\u202A-\u202E\u2066-\u2069]/u.test(nickname)) {
      throw new RequestError(400, 'invalid_nickname');
    }
    return nickname;
  }

  function addMember(room, { color, chat, nickname, niuniu }) {
    const choices = niuniu === true ? avatars : legacyAvatars;
    const occupied = new Set([...room.members.values()].map(member => member.color));
    if (occupied.has(color) || (color === 'niuniu' && niuniu !== true))
      color = [...choices].find(avatar => !occupied.has(avatar));
    const token = randomBytes(24).toString('hex');
    const member = {
      id: randomBytes(8).toString('hex'),
      color,
      nickname,
      chat: chat === true,
      niuniu: niuniu === true,
      seenAt: now(),
      online: true,
      lastAction: -Infinity,
      lastMessage: -Infinity,
    };
    room.members.set(token, member);
    publish(room);
    return { code: room.code, token, self: member.id, privateRoom: room.privateRoom, ...snapshot(room, member, room.revision) };
  }

  function newRoom(privateRoom = false) {
    if (rooms.size >= maxRooms) throw new RequestError(503, 'at_capacity');
    let code;
    do {
      code = Array.from({ length: 6 }, () => alphabet[randomInt(alphabet.length)]).join('');
    } while (rooms.has(code));
    const room = { code, privateRoom, revision: 0, members: new Map(), events: [], messages: [], listeners: new Set() };
    rooms.set(code, room);
    return room;
  }

  function keepAlive(room, member) {
    member.seenAt = now();
    if (!member.online) {
      member.online = true;
      publish(room);
    }
  }

  function poll(response, room, token, since) {
    const reply = () => {
      const member = room.members.get(token);
      if (!member) send(response, 410, { error: 'session_lost' });
      else send(response, 200, snapshot(room, member, since));
    };
    if (since !== room.revision) {
      reply();
      return;
    }
    const listener = () => {
      clearTimeout(timer);
      room.listeners.delete(listener);
      if (!response.destroyed) reply();
    };
    const timer = setTimeout(listener, pollDuration);
    room.listeners.add(listener);
    response.once('close', () => {
      clearTimeout(timer);
      room.listeners.delete(listener);
    });
  }

  function postMessage(room, member, body) {
    const text = typeof body?.text === 'string' ? body.text.trim() : '';
    if (!text.length || text.length > 500 || /[\u0000-\u0008\u000B\u000C\u000E-\u001F\u007F]/.test(text) ||
        typeof body.id !== 'string' || !messageId.test(body.id)) {
      throw new RequestError(400, 'invalid_message');
    }
    const previous = room.messages.find(message => message.from === member.id && message.id === body.id);
    if (previous) {
      if (previous.to !== body.target || previous.text !== text) throw new RequestError(409, 'invalid_message');
      return previous;
    }
    const target = [...room.members.values()].find(item => item.id === body.target && item !== member);
    if (!target) throw new RequestError(409, 'target_missing');
    if (!target.chat || !member.chat) throw new RequestError(409, 'chat_unsupported');
    if (room.messages.length >= maxRoomMessages) throw new RequestError(409, 'chat_limit');
    const time = now();
    if (time - member.lastMessage < 400) throw new RequestError(429, 'chat_rate');
    keepAlive(room, member);
    member.lastMessage = time;
    const message = { id: body.id, from: member.id, to: target.id, nickname: member.nickname, text,
      sentAt: new Date(time).toISOString() };
    publish(room, null, message);
    return message;
  }

  const server = createServer(async (request, response) => {
    try {
      const url = new URL(request.url, 'http://localhost');
      if (request.method === 'GET' && url.pathname === '/health') {
        return send(response, 200, { app: 'pawroom', ok: true, chat: true, profiles: true, friends: true, instance });
      }
      if (request.method === 'GET' && url.pathname.startsWith('/updates/') &&
          await serveUpdate(updateDirectory, url.pathname, response)) return;
      const socialRoute = /^\/social\/(state|add|friend-answer|knock|knock-answer)$/.exec(url.pathname);
      if (socialRoute && request.method === 'POST') {
        const body = await readBody(request);
        const state = social(socialRoute[1], request.headers.authorization, request.socket.remoteAddress, body);
        return send(response, 200, state);
      }
      const isEntry = url.pathname === '/rooms' && request.method === 'POST';
      const route = /^\/rooms\/([A-Z2-9]{6})\/(join|sync|action|leave|message|profile|appearance)$/.exec(url.pathname);
      if (!isEntry && !route) throw new RequestError(404, 'unknown_route');
      if (isEntry || (route[2] === 'join' && request.method === 'POST')) {
        limitEntries(request.socket.remoteAddress);
        const body = await readBody(request);
        if (!body || !avatars.has(body.color)) throw new RequestError(400, 'invalid_color');
        body.nickname = readNickname(body.nickname);
        sweep();
        if (isEntry) return send(response, 201, addMember(newRoom(), body));
        const room = rooms.get(route[1]);
        if (!room || room.privateRoom) throw new RequestError(404, 'room_missing');
        if (room.members.size >= 2) throw new RequestError(409, 'room_full');
        return send(response, 200, addMember(room, body));
      }
      const [, code, operation] = route;
      const body = ['action', 'message', 'profile', 'appearance'].includes(operation) && request.method === 'POST'
        ? await readBody(request) : null;
      const room = rooms.get(code);
      const token = (request.headers.authorization || '').replace(/^Bearer /, '');
      const member = room?.members.get(token);
      if (!member) throw new RequestError(410, 'session_lost');

      if (operation === 'sync' && request.method === 'GET') {
        const since = Number(url.searchParams.get('since') ?? -1);
        if (!Number.isSafeInteger(since) || since < -1 || since > room.revision) {
          throw new RequestError(400, 'invalid_revision');
        }
        keepAlive(room, member);
        return poll(response, room, token, since);
      }
      if (operation === 'leave' && request.method === 'POST') {
        const since = Number(url.searchParams.get('since') ?? room.revision);
        const { messages } = snapshot(room, member, since);
        room.members.delete(token);
        publish(room);
        if (!room.members.size) rooms.delete(code);
        return send(response, 200, { ok: true, messages });
      }
      if (operation === 'message' && request.method === 'POST') {
        return send(response, 200, postMessage(room, member, body));
      }
      if (operation === 'profile' && request.method === 'POST') {
        const nickname = readNickname(body?.nickname);
        keepAlive(room, member);
        if (member.nickname !== nickname) {
          member.nickname = nickname;
          publish(room);
        }
        return send(response, 200, { ok: true });
      }
      if (operation === 'appearance' && request.method === 'POST') {
        if (!avatars.has(body?.color) || (body.color === 'niuniu' && !member.niuniu)) throw new RequestError(400, 'invalid_color');
        keepAlive(room, member);
        if (member.color !== body.color) {
          member.color = body.color;
          publish(room);
        }
        return send(response, 200, { ok: true });
      }
      if (operation === 'action' && request.method === 'POST') {
        if (!body || !actions.has(body.kind)) throw new RequestError(400, 'invalid_action');
        const target = [...room.members.values()].find(item => item.id === body.target);
        if (!target || !target.online) throw new RequestError(409, 'target_missing');
        if (now() - member.lastAction < 450) throw new RequestError(429, 'too_fast');
        keepAlive(room, member);
        member.lastAction = now();
        publish(room, { kind: body.kind, from: member.id, target: target.id });
        return send(response, 200, { ok: true });
      }
      throw new RequestError(404, 'unknown_route');
    } catch (error) {
      if (response.destroyed || response.headersSent) return;
      const expected = error instanceof RequestError || error instanceof SocialError;
      if (!expected) console.error(error);
      send(response, expected ? error.status : 500, { error: expected ? error.message : 'server_error' });
    }
  });
  const timer = setInterval(sweep, 4_000);
  timer.unref();
  server.once('close', () => clearInterval(timer));
  return server;
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  const host = process.env.PAWROOM_HOST ?? '0.0.0.0';
  const port = Number(process.env.PORT ?? 8765);
  const store = process.env.PAWROOM_SOCIAL_FILE ?? '.pawroom-tools/friends.json';
  const server = makeRelay({
    socialStore: store === ':memory:' ? undefined : store,
    updateDirectory: process.env.PAWROOM_UPDATE_DIR ?? '.pawroom-tools/updates',
  });
  server.on('error', error => {
    console.error(`Pawroom relay could not start: ${error.message}`);
    process.exitCode = 1;
  });
  server.listen(port, host, () => console.log(`Pawroom relay listening on ${host}:${server.address().port}`));
}
