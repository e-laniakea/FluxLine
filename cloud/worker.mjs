import { DurableObject } from "cloudflare:workers";
import viewer from "./viewer.html";
import { emptyState, transition, validBody, MAX_BODY, REFRESH_DELAY_MS } from "./protocol.mjs";

const routes = new Map([
  ["/v1/state",   ["GET",  "READ_HASH",  "state"]],
  ["/v1/refresh", ["POST", "READ_HASH",  "refresh"]],
  ["/v1/sync",    ["POST", "WRITE_HASH", "sync"]],
  ["/v1/clear",   ["POST", "WRITE_HASH", "clear"]]
]);

const common = {
  "Cache-Control": "private, no-store, max-age=0",
  "Referrer-Policy": "no-referrer",
  "X-Content-Type-Options": "nosniff",
  "X-Frame-Options": "DENY",
  "X-Robots-Tag": "noindex, nofollow, noarchive",
  "Cross-Origin-Resource-Policy": "same-origin",
  "Cross-Origin-Opener-Policy": "same-origin",
  "Permissions-Policy": "camera=(), microphone=(), geolocation=(), payment=()",
  "Strict-Transport-Security": "max-age=31536000"
};
const viewerPolicy = "default-src 'none'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'; " +
  "script-src 'unsafe-inline'; style-src 'unsafe-inline'; img-src data:; connect-src 'self'; frame-src 'self'";
const apiPolicy = "default-src 'none'; frame-ancestors 'none'; base-uri 'none'";
const respond = (status, data, extra={}) => Response.json(data, {
  status, headers:{...common, "Content-Security-Policy":apiPolicy, ...extra}
});
const error = (status, reason) => respond(status, {error:reason});
const loopback = new Set(["127.0.0.1", "[::1]", "localhost"]);
const hashFormat = /^[a-f0-9]{64}$/;

async function authorized(header, expected) {
  if (!header || header.length !== 50 || !/^Bearer [A-Za-z0-9_-]{43}$/.test(header)) return false;
  const bytes = new TextEncoder().encode(header.slice(7));
  const actual = new Uint8Array(await crypto.subtle.digest("SHA-256", bytes));
  let difference = 0;
  for (let i = 0; i < actual.length; ++i) {
    difference |= actual[i] ^ parseInt(expected.slice(i*2, i*2+2), 16);
  }
  return difference === 0;
}

// Bound the actual stream even if no usable Content-Length header is present.
async function payload(request) {
  const size = Number(request.headers.get("Content-Length") || 0);
  if (!Number.isSafeInteger(size) || size < 0 || size > MAX_BODY) throw new RangeError();
  const reader = request.body?.getReader();
  if (!reader) throw new SyntaxError();
  const decoder = new TextDecoder("utf-8", {fatal:true});
  let input = "", seen = 0;
  try {
    for (;;) {
      const {done, value} = await reader.read();
      if (done) break;
      seen += value.byteLength;
      if (seen > MAX_BODY) {
        await reader.cancel();
        throw new RangeError();
      }
      input += decoder.decode(value, {stream:true});
    }
    return JSON.parse(input + decoder.decode());
  } finally {
    reader.releaseLock();
  }
}

async function serve(request, env) {
  const url = new URL(request.url);
  if (url.protocol !== "https:" && !(url.protocol === "http:" && loopback.has(url.hostname))) {
    return error(403, "https_required");
  }
  if (url.search) return error(400, "unexpected_query");
  if (url.pathname === "/" && ["GET", "HEAD"].includes(request.method)) {
    return new Response(request.method === "GET" ? viewer : null, {
      headers:{...common, "Content-Type":"text/html; charset=utf-8", "Content-Security-Policy":viewerPolicy}
    });
  }
  const route = routes.get(url.pathname);
  if (!route) return error(404, "not_found");
  const [method, permission, action] = route;
  if (request.method !== method) return error(405, "method");
  const origin = request.headers.get("Origin");
  if (origin && origin !== url.origin) return error(403, "origin");
  if (!hashFormat.test(env.READ_HASH) || !hashFormat.test(env.WRITE_HASH) || env.READ_HASH === env.WRITE_HASH) {
    return error(503, "unconfigured");
  }
  if (!await authorized(request.headers.get("Authorization"), env[permission])) {
    return error(401, "unauthorized");
  }
  let body = null;
  if (method === "POST") {
    const contentType = request.headers.get("Content-Type") || "";
    if (!/^application\/json(?:\s*;\s*charset\s*=\s*(?:"utf-8"|utf-8))?$/i.test(contentType) ||
        request.headers.has("Content-Encoding")) return error(415, "content_type");
    try {
      body = await payload(request);
    } catch (e) {
      return e instanceof RangeError ? error(413, "too_large") : error(400, "invalid_json");
    }
    if (!validBody(action, body)) return error(400, "invalid_body");
  }
  const board = env.QUOTA.getByName("dashboard");
  const {status, data} = await board.dispatch(action, body);
  const extra = status === 429 ? {"Retry-After":String(Math.max(1,
    Math.ceil((data.requested + REFRESH_DELAY_MS - Date.now()) / 1000)))} : {};
  return respond(status, data, extra);
}

export default {
  async fetch(request, env) {
    try { return await serve(request, env); }
    catch { return error(503, "unavailable"); }
  }
};

export class QuotaBoard extends DurableObject {
  constructor(ctx, env) {
    super(ctx, env);
    this.sql = ctx.storage.sql;
    this.sql.exec("CREATE TABLE IF NOT EXISTS relay (key INTEGER PRIMARY KEY, value TEXT NOT NULL)");
  }

  dispatch(action, body) {
    // One synchronous transaction for the state transition and snapshot.
    // Only two rows exist. No history, tokens, arbitrary commands or labels.
    return this.ctx.storage.transactionSync(() => {
      if (action === "clear") {
        this.sql.exec("DELETE FROM relay");
        return {status:200, data:{ok:true}};
      }
      const read = key => this.sql.exec("SELECT value FROM relay WHERE key=?", key).toArray()[0]?.value;
      const write = (key, value) => this.sql.exec(
        "INSERT INTO relay(key,value) VALUES(?,?) ON CONFLICT(key) DO UPDATE SET value=excluded.value", key, value);
      const before = read(1);
      const current = before ? JSON.parse(before) : emptyState();
      const {meta, status, data, snapshot} = transition(current, action, body, Date.now());
      const after = JSON.stringify(meta);
      if (after !== before && (before || action === "sync" && status === 200)) write(1, after);
      if (snapshot) write(2, snapshot);
      if (action === "state") data.blob = read(2) || "";
      return {status, data};
    });
  }
}
