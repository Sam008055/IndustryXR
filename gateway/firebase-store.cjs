"use strict";

/**
 * Lightweight, zero-dependency Firebase Realtime Database REST persistence
 * for Vercel serverless deployments (sessions + meta state).
 *
 * Activated when FIREBASE_DATABASE_URL is configured (e.g.
 * https://your-project-default-rtdb.firebaseio.com). Optional FIREBASE_AUTH_TOKEN
 * (or FIREBASE_DATABASE_SECRET) appends ?auth=<token>.
 */
function createFirebaseStore(options = {}) {
  const rawUrl = options.databaseUrl !== undefined
    ? options.databaseUrl
    : (process.env.FIREBASE_DATABASE_URL || "");
  const baseUrl = String(rawUrl || "").trim().replace(/\/+$/, "");
  const authToken = String(
    options.authToken !== undefined
      ? options.authToken
      : (process.env.FIREBASE_AUTH_TOKEN || process.env.FIREBASE_DATABASE_SECRET || "")
  ).trim();
  const rootPrefix = String(options.prefix || process.env.FIREBASE_ROOT_PREFIX || "industryxr").replace(/^\/+|\/+$/g, "");
  const transport = options.transport || fetch;
  const enabled = Boolean(baseUrl && /^https?:\/\//i.test(baseUrl));

  function buildUrl(subPath) {
    const cleanPath = String(subPath || "").replace(/^\/+/, "");
    const fullPath = cleanPath ? `${rootPrefix}/${cleanPath}` : rootPrefix;
    const u = `${baseUrl}/${fullPath}.json`;
    return authToken ? `${u}?auth=${encodeURIComponent(authToken)}` : u;
  }

  async function requestJson(method, subPath, payload) {
    if (!enabled) return null;
    const init = {
      method,
      headers: { "Content-Type": "application/json" },
      signal: AbortSignal.timeout(8000),
    };
    if (payload !== undefined) init.body = JSON.stringify(payload);
    const res = await transport(buildUrl(subPath), init);
    if (!res.ok) {
      throw new Error(`Firebase RTDB ${method} ${subPath} returned HTTP ${res.status}`);
    }
    const text = await res.text();
    return text ? JSON.parse(text) : null;
  }

  return {
    enabled,
    async loadAll() {
      if (!enabled) return null;
      const data = await requestJson("GET", "");
      return data && typeof data === "object" ? data : {};
    },
    async saveSession(sessionId, record) {
      if (!enabled) return;
      await requestJson("PUT", `sessions/${encodeURIComponent(sessionId)}`, {
        updatedAt: record.updatedAt,
        events: record.events,
      });
    },
    async saveMeta(meta) {
      if (!enabled) return;
      await requestJson("PATCH", "meta", meta);
    },
  };
}

module.exports = { createFirebaseStore };
