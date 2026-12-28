import test from 'node:test';
import assert from 'node:assert/strict';
import os from 'node:os';
import fs from 'node:fs';
import path from 'node:path';
import { EventEmitter } from 'node:events';
import { createRequire } from 'node:module';

const require = createRequire(import.meta.url);
const { makeRequestHandler } = require('../server.js');
const { createFirebaseStore } = require('../firebase-store.cjs');

function makeMockFirebaseTransport() {
  const db = { sessions: {}, meta: {} };
  return {
    db,
    async transport(url, init = {}) {
      const u = new URL(url);
      const method = (init.method || 'GET').toUpperCase();
      const body = init.body ? JSON.parse(init.body) : null;
      const parts = u.pathname.replace(/^\/+/, '').replace(/\.json$/, '').split('/');
      // parts: ['industryxr', ...]
      if (method === 'GET' && parts.length === 1) {
        return new Response(JSON.stringify(db), { status: 200 });
      }
      if (method === 'PUT' && parts[1] === 'sessions' && parts[2]) {
        db.sessions[decodeURIComponent(parts[2])] = body;
        return new Response(JSON.stringify(body), { status: 200 });
      }
      if (method === 'PATCH' && parts[1] === 'meta') {
        Object.assign(db.meta, body);
        return new Response(JSON.stringify(db.meta), { status: 200 });
      }
      return new Response(JSON.stringify({ error: 'unsupported' }), { status: 404 });
    },
  };
}

function invokeHandler(handler, method, url, bodyObj) {
  return new Promise((resolve, reject) => {
    const req = new EventEmitter();
    req.method = method;
    req.url = url;
    req.headers = bodyObj ? { 'content-type': 'application/json' } : {};
    req.destroy = () => {};

    let statusCode = 200;
    const chunks = [];
    const res = {
      writeHead(code) { statusCode = code; },
      end(chunk) {
        if (chunk) chunks.push(Buffer.isBuffer(chunk) ? chunk : Buffer.from(String(chunk)));
        resolve({ statusCode, body: Buffer.concat(chunks).toString('utf8') });
      },
    };

    handler(req, res).catch(reject);
    process.nextTick(() => {
      if (bodyObj !== undefined) req.emit('data', Buffer.from(JSON.stringify(bodyObj)));
      req.emit('end');
    });
  });
}

test('createFirebaseStore handles RTDB REST load, saveSession, and saveMeta', async () => {
  const { db, transport } = makeMockFirebaseTransport();
  const store = createFirebaseStore({
    databaseUrl: 'https://demo-project-default-rtdb.firebaseio.com/',
    authToken: 'secret-token',
    transport,
  });
  assert.equal(store.enabled, true);
  await store.saveSession('IXR-2026-0100', { updatedAt: '2026-12-28T00:00:00Z', events: [{ type: 'SESSION_START' }] });
  await store.saveMeta({ adversarialMode: true, activeSessionId: 'IXR-2026-0100' });
  const loaded = await store.loadAll();
  assert.equal(loaded.sessions['IXR-2026-0100'].events.length, 1);
  assert.equal(loaded.meta.adversarialMode, true);
  assert.equal(db.meta.activeSessionId, 'IXR-2026-0100');
});

test('makeRequestHandler hydrates sessions and adversarial mode across cold starts via Firebase', async () => {
  const { transport } = makeMockFirebaseTransport();
  const dir1 = fs.mkdtempSync(path.join(os.tmpdir(), 'ixr-fb-1-'));
  const dir2 = fs.mkdtempSync(path.join(os.tmpdir(), 'ixr-fb-2-'));
  const opts = {
    firebaseDatabaseUrl: 'https://demo-project-default-rtdb.firebaseio.com',
    transport,
  };

  const h1 = makeRequestHandler({ ...opts, dataDir: dir1 });
  const logRes = await invokeHandler(h1, 'POST', '/api/log-event', {
    v: 1,
    sessionId: 'ixr-fb-test-001',
    seq: 1,
    eventId: 'e1',
    elapsedMs: 100,
    iso: '2026-12-28T00:00:00Z',
    type: 'SESSION_START',
    stateRevision: 0,
    payload: { trainee: 'Tester', mode: 'assessment', requireProduction: true },
  });
  assert.equal(logRes.statusCode, 200);
  const toggleRes = await invokeHandler(h1, 'POST', '/api/toggle-adversarial');
  assert.equal(JSON.parse(toggleRes.body).adversarial_mode, true);

  // Fresh handler simulating a new Vercel lambda cold start with an empty temp dir
  const h2 = makeRequestHandler({ ...opts, dataDir: dir2 });
  const healthRes = await invokeHandler(h2, 'GET', '/health');
  assert.equal(healthRes.statusCode, 200);
  const health = JSON.parse(healthRes.body);
  assert.equal(health.firebaseConfigured, true);
  assert.equal(health.storageMode, 'firebase_rtdb');
  assert.equal(health.adversarialMode, true);

  const sessionsRes = await invokeHandler(h2, 'GET', '/api/sessions');
  const sessions = JSON.parse(sessionsRes.body);
  assert.equal(sessions.sessions.length, 1);
  assert.equal(sessions.sessions[0].session_id, 'ixr-fb-test-001');
  assert.equal(sessions.sessions[0].training?.mode, undefined); // summary lists basic fields

  const detailRes = await invokeHandler(h2, 'GET', '/api/sessions/ixr-fb-test-001');
  const detail = JSON.parse(detailRes.body);
  assert.equal(detail.training.mode, 'Assessment');
});
