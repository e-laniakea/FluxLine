// Protocol v1. Only the desktop can publish an encrypted snapshot or confirm
// a refresh. A viewer can request exactly one preconfigured operation.
export const OFFLINE_MS = 50_000;
export const REFRESH_DELAY_MS = 60_000;
export const EXPIRY_MS = 600_000;
export const MAX_BLOB = 900 * 1024;
export const MAX_BODY = 1024 * 1024;

const syncFields = new Set(["busy", "offline", "blob", "done", "result"]);
const outcomes = new Set(["ok", "partial", "failed"]);

export function validBody(action, body) {
  if (!body || typeof body !== "object" || Array.isArray(body)) return false;
  const fields = Object.keys(body);
  if (action === "refresh" || action === "clear") return fields.length === 0;
  if (action !== "sync" || typeof body.busy !== "boolean") return false;
  if (!fields.every(k => syncFields.has(k))) return false;
  if (Object.hasOwn(body, "offline")) {
    return body.offline === true && !body.busy && fields.length === 2;
  }
  if (Object.hasOwn(body, "blob")) {
    const b = body.blob;
    if (typeof b !== "string" || b.length < 64 || b.length > MAX_BLOB ||
        b.length % 4 === 1 || /[^A-Za-z0-9_-]/.test(b)) return false;
  }
  if (Object.hasOwn(body, "done") || Object.hasOwn(body, "result")) {
    if (!Number.isSafeInteger(body.done) || body.done <= 0 || !outcomes.has(body.result)) return false;
  }
  return true;
}

export function emptyState() {
  return {busy:false, updatedAt:0, heartbeatAt:0, requested:0, done:0, result:""};
}

function online(meta, now) {
  return meta.heartbeatAt > 0 && now >= meta.heartbeatAt && now - meta.heartbeatAt < OFFLINE_MS;
}

function expire(meta, now) {
  if (!online(meta, now)) meta.busy = false;
  if (meta.requested > meta.done &&
      (!online(meta, now) || now - meta.requested >= EXPIRY_MS)) {
    meta.done = meta.requested;
    meta.result = "expired";
  }
}

// All time values come from the server. Callers persist returned meta and
// optional snapshot together. Never carry the blob through heartbeat traffic.
export function transition(before, action, body, now) {
  const meta = {...before};
  const reply = (status, error, snapshot) => {
    const data = {online:online(meta, now), ...meta};
    if (error) data.error = error;
    return {meta, status, data, snapshot};
  };
  // Test the old lease first, so waking up after suspension cannot revive a job.
  expire(meta, now);
  if (action === "state") return reply(200);
  if (action === "refresh") {
    if (!online(meta, now)) return reply(409, "offline");
    if (meta.busy || meta.requested > meta.done) return reply(200);
    if (meta.requested && now - meta.requested < REFRESH_DELAY_MS) {
      return reply(429, "rate_limited");
    }
    meta.requested = now;
    meta.result = "";
    return reply(200);
  }
  if (action !== "sync") throw new Error("unsupported action");
  if (body.done !== undefined) {
    if (body.done !== meta.requested || meta.result === "expired") {
      return reply(409, "stale_request");
    }
    if (body.done === meta.done) {
      // A lost HTTP response may cause a replay. Avoid replacing a newer snapshot.
      return body.result === meta.result ? reply(200) : reply(409, "stale_request");
    }
    meta.done = body.done;
    meta.result = body.result;
  }
  meta.busy = body.busy;
  meta.heartbeatAt = body.offline ? 0 : now;
  expire(meta, now);
  if (body.blob) meta.updatedAt = now;
  return reply(200, null, body.blob);
}
