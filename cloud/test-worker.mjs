// Local integration only. Run with Miniflare 4 from the Wrangler installation
// on NODE_PATH. No account, network service or production credentials required.
import assert from "node:assert/strict";
import { createHash, randomBytes } from "node:crypto";
import { createRequire } from "node:module";
import { fileURLToPath } from "node:url";
import { readFileSync } from "node:fs";
import { join } from "node:path";
import { MAX_BLOB, MAX_BODY } from "./protocol.mjs";

const {Miniflare, convertV4MiniflareOptions} = createRequire(import.meta.url)("miniflare");
const dir = fileURLToPath(new URL(".", import.meta.url));
const config = JSON.parse(readFileSync(join(dir, "wrangler.jsonc"), "utf8"));
const hash = token => createHash("sha256").update(token).digest("hex");
const reader = randomBytes(32).toString("base64url");
const writer = randomBytes(32).toString("base64url");
const encrypted = randomBytes(128).toString("base64url");
const options = {
  host:"127.0.0.1", port:0, modulesRoot:dir,
  compatibilityDate:config.compatibility_date,
  modules:[
    {type:"ESModule", path:join(dir, config.main)},
    {type:"ESModule", path:join(dir, "protocol.mjs")},
    {type:"Text", path:join(dir, "viewer.html"), contents:"<!doctype html><title>test</title>"}
  ],
  bindings:{READ_HASH:hash(reader), WRITE_HASH:hash(writer)},
  durableObjects:{QUOTA:{className:"QuotaBoard", useSQLite:true}},
  durableObjectsPersist:false
};
const mf = new Miniflare(convertV4MiniflareOptions ? convertV4MiniflareOptions(options) : options);
const host = "https://dashboard.example";
const request = (route, auth, data, headers = {}, method, url = host) => {
  const init = {
    method:method || (data === undefined ? "GET" : "POST"),
    headers:{"Content-Type":"application/json; charset=utf-8", ...headers}
  };
  if (auth) init.headers.Authorization = "Bearer " + auth;
  if (data !== undefined) init.body = typeof data === "string" ? data : JSON.stringify(data);
  return mf.dispatchFetch(url + route, init);
};
async function call(status, ...args) {
  const response = await request(...args);
  if (response.status !== status) {
    const error = (await response.json().catch(() => ({}))).error;
    throw new Error(args[0] + " returned " + response.status + " [" + error + "], expected " + status);
  }
  assert.match(response.headers.get("cache-control"), /no-store/);
  assert.equal(response.headers.has("access-control-allow-origin"), false);
  if (status === 429) assert.ok(+response.headers.get("Retry-After") > 0);
  if (args[0] === "/") {
    assert.match(response.headers.get("content-security-policy"), /frame-ancestors 'none'/);
    assert.equal(await response.text(), "<!doctype html><title>test</title>");
    return;
  }
  const message = await response.json();
  if (args[0] !== "/v1/state" || status !== 200) assert.ok(!Object.hasOwn(message, "blob"));
  return message;
}

try {
  await mf.ready;
  const state = () => call(200, "/v1/state", reader);
  const sync = payload => call(200, "/v1/sync", writer, payload);
  const refresh = () => call(200, "/v1/refresh", reader, {});
  await call(200, "/");
  await call(404, "/missing");
  await call(405, "/v1/refresh", reader);
  await call(405, "/v1/state", reader, {});
  await call(401, "/v1/state");
  await call(401, "/v1/state", writer);
  await call(401, "/v1/sync", reader, {busy:false});
  await call(401, "/v1/clear", reader, {});
  await call(401, "/v1/refresh", writer, {});
  await call(401, "/v1/state", hash(reader));
  await call(401, "/v1/state", "Z".repeat(43));
  await call(403, "/v1/state", reader, undefined, {Origin:"https://other.example"});
  await call(403, "/v1/state", reader, undefined, {}, undefined, "http://dashboard.example");
  await call(400, "/v1/state?data=1", reader);
  await call(415, "/v1/refresh", reader, {}, {"Content-Type":"text/plain"});
  await call(400, "/v1/sync", writer, "{malformed");
  await call(400, "/v1/sync", writer, {busy:true, raw:"blocked"});
  await call(400, "/v1/sync", writer, {busy:true, blob:"<html>"});
  await call(413, "/v1/sync", writer, " ".repeat(MAX_BODY+1));
  await call(400, "/v1/refresh", reader, {command:"other"});
  console.log("OK  auth roles, fixed routes, HTTPS, origin, no-store and body limits");
  const initial = {online:false, busy:false, updatedAt:0, heartbeatAt:0, requested:0, done:0, result:"", blob:""};
  assert.deepEqual(await state(), initial);
  await call(409, "/v1/refresh", reader, {});
  await sync({busy:false, blob:encrypted});
  const first = await state();
  assert.ok(first.online && first.updatedAt && first.blob === encrypted);
  const jobs = await Promise.all(Array.from({length:6}, refresh));
  const id = jobs[0].requested;
  assert.ok(id > 0 && jobs.every(job => job.requested === id));
  const pulse = await sync({busy:true});
  assert.equal(pulse.requested, id);
  assert.equal(pulse.updatedAt, first.updatedAt);
  assert.ok((await state()).busy);
  const latest = randomBytes(MAX_BLOB*3/4).toString("base64url");
  await sync({busy:false, done:id, result:"ok", blob:latest});
  const finished = await state();
  assert.equal(finished.done, id);
  assert.equal(finished.result, "ok");
  assert.ok(finished.blob === latest);
  await call(429, "/v1/refresh", reader, {});
  await sync({busy:false, offline:true});
  const offline = await state();
  assert.equal(offline.online, false);
  assert.equal(offline.updatedAt, finished.updatedAt);
  assert.ok(offline.blob === latest);
  await call(409, "/v1/refresh", reader, {});
  assert.deepEqual(await call(200, "/v1/clear", writer, {}), {ok:true});
  assert.deepEqual(await state(), initial);
  console.log("OK  SQLite DO, cold start, six simultaneous refreshes, heartbeat, 900 KiB, offline and clear");
} finally {
  await mf.dispose();
}
