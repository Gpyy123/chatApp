import { createHash, randomBytes } from 'node:crypto';
import { mkdirSync, readFileSync, renameSync, unlinkSync, writeFileSync } from 'node:fs';
import { dirname } from 'node:path';

const friendId = /^[A-F0-9]{16}$/;
const accessKey = /^[a-f0-9]{64}$/;
const maxProfiles = 256;
const maxFriends = 32;
const onlineFor = 15_000;
const knockFor = 60_000;

export class SocialError extends Error {
  constructor(status, code) {
    super(code);
    this.status = status;
  }
}

export function makeSocial({ store, now, readProfile, createRoom, hasSeat, limitRegistration }) {
  let data = { profiles: {}, requests: [] };
  if (store) {
    try {
      data = JSON.parse(readFileSync(store, 'utf8'));
      if (!data.profiles || !Array.isArray(data.requests)) throw new Error('Invalid Pawroom friends data.');
    } catch (error) {
      if (error.code !== 'ENOENT') throw error;
    }
  }
  const identities = new Map(Object.entries(data.profiles).map(([id, item]) => [item.key, id]));
  const presence = new Map();
  const knocks = new Map();
  const seats = new Map();

  function commit(change) {
    const updated = structuredClone(data);
    change(updated);
    if (store) {
      mkdirSync(dirname(store), { recursive: true });
      const temp = `${store}.${randomBytes(8).toString('hex')}.tmp`;
      writeFileSync(temp, JSON.stringify(updated), { mode: 0o600, flag: 'wx' });
      try { renameSync(temp, store); }
      catch (error) {
        try { unlinkSync(temp); } catch { /* The write still failed. */ }
        throw error;
      }
    }
    data = updated;
  }

  function seat(id) {
    const entry = seats.get(id);
    if (entry && hasSeat(entry)) return entry;
    seats.delete(id);
    return null;
  }

  function online(id) {
    return (presence.get(id)?.at ?? -Infinity) > now() - onlineFor;
  }

  function ready(id) {
    return online(id) && presence.get(id).available && !seat(id);
  }

  function contact(id) {
    const { nickname } = data.profiles[id];
    return { id, nickname, online: online(id), available: ready(id) };
  }

  function other(item, id) { return item.from === id ? item.to : item.from; }
  function involves(item, id) { return item.from === id || item.to === id; }

  function inbox(id) {
    const describe = item => ({ id: item.id, peer: contact(other(item, id)), incoming: item.to === id, status: item.status });
    return {
      self: id,
      friends: data.profiles[id].friends.map(contact),
      requests: data.requests.filter(item => involves(item, id)).map(describe),
      knocks: [...knocks.values()].filter(item => involves(item, id)).map(item => {
        const color = presence.get(item.from)?.color;
        return { ...describe(item), callerColor: color === 'niuniu' && !presence.get(id)?.niuniu ? 'klee' : color };
      }),
      room: seat(id),
    };
  }

  function target(body, id) {
    if (typeof body?.target !== 'string' || !friendId.test(body.target) ||
        body.target === id || !Object.hasOwn(data.profiles, body.target)) {
      throw new SocialError(404, 'friend_missing');
    }
    return body.target;
  }

  function requireAvailable(first, second) {
    if (!ready(first) || !ready(second)) throw new SocialError(409, 'friend_unavailable');
  }

  return function handle(operation, authorization, address, body) {
    const token = /^Bearer (.+)$/.exec(authorization ?? '')?.[1] ?? '';
    if (!accessKey.test(token)) throw new SocialError(401, 'friend_identity');
    const key = createHash('sha256').update(token).digest('hex');
    let id = identities.get(key);
    if (!id && operation !== 'state') throw new SocialError(401, 'friend_identity');
    const time = now();
    for (const [knockId, knock] of knocks) if (knock.until <= time) knocks.delete(knockId);

    if (operation === 'state') {
      const profile = readProfile(body);
      if (!id) {
        limitRegistration(address);
        if (identities.size >= maxProfiles) throw new SocialError(503, 'at_capacity');
        do { id = randomBytes(8).toString('hex').toUpperCase(); } while (Object.hasOwn(data.profiles, id));
        commit(draft => { draft.profiles[id] = { key, nickname: profile.nickname, friends: [] }; });
        identities.set(key, id);
      } else if (data.profiles[id].nickname !== profile.nickname) {
        commit(draft => { draft.profiles[id].nickname = profile.nickname; });
      }
      presence.set(id, { ...profile, available: body.available === true, at: time });
      return inbox(id);
    }

    if (operation === 'add') {
      const peer = target(body, id);
      if (data.profiles[id].friends.includes(peer)) return inbox(id);
      const existing = data.requests.find(item => involves(item, id) && other(item, id) === peer);
      if (!existing) {
        if ([id, peer].some(user => data.requests.filter(item => involves(item, user)).length >= maxFriends))
          throw new SocialError(409, 'friend_limit');
        commit(draft => { draft.requests.push({ id: randomBytes(12).toString('hex'), from: id, to: peer }); });
      }
      return inbox(id);
    }
    if (operation === 'friend-answer') {
      const item = data.requests.find(request => request.id === body?.id && request.to === id);
      if (!item) throw new SocialError(404, 'request_missing');
      if (body.accept === true && [item.from, id].some(user => data.profiles[user].friends.length >= maxFriends))
        throw new SocialError(409, 'friend_limit');
      commit(draft => {
        draft.requests = draft.requests.filter(request => request.id !== item.id);
        if (body.accept === true) {
          draft.profiles[id].friends.push(item.from);
          draft.profiles[item.from].friends.push(id);
        }
      });
      return inbox(id);
    }
    if (operation === 'knock') {
      const peer = target(body, id);
      if (!data.profiles[id].friends.includes(peer)) throw new SocialError(403, 'not_friends');
      requireAvailable(id, peer);
      if ([...knocks.values()].some(item => involves(item, id) && other(item, id) === peer)) return inbox(id);
      if ([...knocks.values()].filter(item => involves(item, id) && item.status === 'pending').length >= 4)
        throw new SocialError(409, 'friend_limit');
      const knockId = randomBytes(12).toString('hex');
      knocks.set(knockId, { id: knockId, from: id, to: peer, status: 'pending', until: time + knockFor });
      return inbox(id);
    }
    if (operation === 'knock-answer') {
      const item = knocks.get(body?.id);
      if (!item || item.to !== id || item.status !== 'pending') throw new SocialError(404, 'request_missing');
      if (body.accept === true) {
        requireAvailable(item.from, id);
        const [caller, recipient] = createRoom(presence.get(item.from), presence.get(id));
        seats.set(item.from, caller);
        seats.set(id, recipient);
        for (const [knockId, knock] of knocks)
          if (involves(knock, item.from) || involves(knock, id)) knocks.delete(knockId);
      } else {
        item.status = 'declined';
        item.until = time + 12_000;
      }
      return inbox(id);
    }
    throw new SocialError(404, 'unknown_route');
  };
}
