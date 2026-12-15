import assert from "node:assert/strict";
import { test } from "node:test";
import { validBody, transition, emptyState, OFFLINE_MS, EXPIRY_MS, REFRESH_DELAY_MS, MAX_BLOB } from "./protocol.mjs";

const clock = 1728984200000;
const ciphertext = "H".repeat(96);
function simulation() {
  let memory = emptyState();
  let blob = "";
  return (action, time, body = {}) => {
    if (action !== "state") assert.ok(validBody(action, body), "invalid test input");
    const change = transition(memory, action, body, clock + time);
    memory = change.meta;
    if (change.snapshot) blob = change.snapshot;
    if (action === "state") change.data.blob = blob;
    return {status:change.status, ...change.data};
  };
}

test("only the defined payload fields and valid combinations are accepted", () => {
  for (const v of [null, false, 0, [], "", {x:"ignored"}, {password:"never"}]) {
    assert.equal(validBody("refresh", v), false);
    assert.equal(validBody("clear", v), false);
  }
  for (const v of [
    null, [], false, {}, {busy:1}, {busy:"false"}, {busy:true, name:"example"},
    {busy:false, blob:"<html>"}, {busy:false, blob:"a".repeat(MAX_BLOB + 4)},
    {busy:true, blob:"p".repeat(65)}, {busy:false, blob:null}, {busy:false, blob:ciphertext+"=="},
    {busy:true, offline:true}, {busy:false, offline:1}, {busy:false, offline:true, blob:ciphertext},
    {busy:false, done:0, result:"ok"}, {busy:false, done:123}, {busy:false, result:"failed"},
    {busy:false, done:1.1, result:"ok"}, {busy:false, done:123, result:"expired"},
    {busy:false, done:123, result:"unknown"}, {busy:false, done:123, result:"ok", text:"debug"}
  ]) assert.equal(validBody("sync", v), false);
  assert.ok(validBody("sync", {busy:false, blob:"d".repeat(MAX_BLOB)}));
  assert.ok(validBody("sync", {busy:false, done:42, result:"failed"}));
  assert.ok(validBody("sync", {busy:false, offline:true}));
});

test("only one outstanding refresh and one per minute", () => {
  const run = simulation();
  assert.equal(run("refresh", 0).status, 409);
  assert.equal(run("state", 0).requested, 0);
  assert.equal(run("sync", 1, {busy:true}).online, true);
  assert.equal(run("refresh", 2).requested, 0);
  run("sync", 3, {busy:false});
  const id = run("refresh", 4).requested;
  assert.equal(id, clock+4);
  assert.equal(run("refresh", 5).requested, id);
  assert.equal(run("sync", 6, {busy:true}).requested, id);
  assert.equal(run("refresh", 7).requested, id);
  assert.equal(run("sync", 8, {busy:false, done:id, result:"ok", blob:ciphertext}).done, id);
  assert.equal(run("refresh", 9).status, 429);
  run("sync", 30000, {busy:false});
  assert.equal(run("refresh", REFRESH_DELAY_MS+3).status, 429);
  const next = run("refresh", REFRESH_DELAY_MS+4);
  assert.equal(next.requested, clock+REFRESH_DELAY_MS+4);
  assert.equal(next.done, id);
  assert.equal(next.result, "");
});

test("snapshot survives offline, expired requests do not fire after wakeup", () => {
  const run = simulation();
  run("sync", 0, {busy:false, blob:ciphertext});
  const id = run("refresh", 1).requested;
  run("sync", 2, {busy:true});
  assert.equal(run("state", OFFLINE_MS+1).online, true);
  const offline = run("state", OFFLINE_MS+2);
  assert.equal(offline.online, false);
  assert.equal(offline.result, "expired");
  assert.equal(offline.busy, false);
  assert.equal(offline.updatedAt, clock);
  assert.equal(offline.blob, ciphertext);
  assert.equal(run("sync", OFFLINE_MS+3, {busy:false, done:id, result:"ok", blob:"B".repeat(96)}).status, 409);
  assert.equal(run("sync", OFFLINE_MS+4, {busy:false}).done, id);
  assert.equal(run("state", OFFLINE_MS+5).blob, ciphertext);
  run("sync", OFFLINE_MS+30000, {busy:false});
  const next = run("refresh", OFFLINE_MS+REFRESH_DELAY_MS).requested;
  assert.ok(next > id);
  const stopped = run("sync", OFFLINE_MS+REFRESH_DELAY_MS+1, {busy:false, offline:true});
  assert.equal(stopped.result, "expired");
  assert.equal(stopped.online, false);
  assert.equal(stopped.heartbeatAt, 0);
  assert.equal(stopped.updatedAt, clock);
});

test("suspended PC expires a request even when no phone checked state", () => {
  const run = simulation();
  run("sync", 0, {busy:false});
  const id = run("refresh", 5).requested;
  const awaken = run("sync", OFFLINE_MS+2000, {busy:false});
  assert.equal(awaken.requested, id);
  assert.equal(awaken.done, id);
  assert.equal(awaken.result, "expired");
  assert.ok(awaken.online);
});

test("busy heartbeat cannot keep a command alive beyond ten minutes", () => {
  const run = simulation();
  run("sync", 0, {busy:false});
  const id = run("refresh", 5).requested;
  for (let ms=15000; ms<=EXPIRY_MS; ms+=15000) {
    assert.equal(run("sync", ms, {busy:true}).done, 0);
  }
  const timedOut = run("state", EXPIRY_MS+5);
  assert.ok(timedOut.online);
  assert.equal(timedOut.done, id);
  assert.equal(timedOut.result, "expired");
});

test("old completions and replays cannot overwrite a newer snapshot", () => {
  const run = simulation();
  run("sync", 0, {busy:false});
  const id = run("refresh", 1).requested;
  const reply = {busy:false, done:id, result:"partial", blob:ciphertext};
  assert.equal(run("sync", 2, {...reply, done:id+1}).status, 409);
  assert.equal(run("sync", 3, reply).result, "partial");
  const fresh = "J".repeat(96);
  run("sync", 4, {busy:false, blob:fresh});
  assert.equal(run("sync", 5, reply).status, 200);
  assert.equal(run("sync", 6, {...reply, result:"failed"}).status, 409);
  assert.equal(run("state", 7).blob, fresh);
  assert.equal(run("state", 8).updatedAt, clock + 4);
});
