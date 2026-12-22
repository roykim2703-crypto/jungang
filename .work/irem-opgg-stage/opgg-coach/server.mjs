import http from 'node:http';
import { readFile } from 'node:fs/promises';
import { fileURLToPath, pathToFileURL } from 'node:url';
import path from 'node:path';
import { OpggClient } from './lib/mcp.mjs';
import { analyze, ollamaJson, validateInput } from './lib/coach.mjs';

const root = path.dirname(fileURLToPath(import.meta.url));
const ASSETS = { '/': ['index.html', 'text/html; charset=utf-8'], '/app.js': ['app.js', 'text/javascript; charset=utf-8'], '/style.css': ['style.css', 'text/css; charset=utf-8'] };
function json(res, status, body) { res.writeHead(status, { 'Content-Type': 'application/json; charset=utf-8' }); res.end(JSON.stringify(body)); }
async function bodyJson(req) {
  if (!req.headers['content-type']?.startsWith('application/json')) throw new Error('JSON 요청만 사용할 수 있습니다.');
  const chunks = []; let size = 0;
  for await (const chunk of req) { size += chunk.length; if (size > 60000) throw new Error('입력 자료가 너무 큽니다.'); chunks.push(chunk); }
  return JSON.parse(Buffer.concat(chunks).toString('utf8'));
}

export function createApp({ opgg = new OpggClient(), fetchImpl = fetch, baseUrl = 'http://127.0.0.1:11434' } = {}) {
  let busy = false;
  const server = http.createServer(async (req, res) => {
    res.setHeader('X-Content-Type-Options', 'nosniff');
    res.setHeader('Cache-Control', 'no-store');
    res.setHeader('Referrer-Policy', 'no-referrer');
    res.setHeader('Content-Security-Policy', "default-src 'self'; script-src 'self'; style-src 'self'; connect-src 'self'; img-src 'self' data:; frame-ancestors 'none'; base-uri 'none'; form-action 'self'");
    const host = req.headers.host || '';
    if (!/^(127\.0\.0\.1|localhost)(:\d+)?$/.test(host)) return json(res, 403, { error: '로컬 주소로 접속해 주세요.' });
    if (req.headers.origin && req.headers.origin !== `http://${host}`) return json(res, 403, { error: '다른 사이트의 요청은 허용되지 않습니다.' });
    const url = new URL(req.url, 'http://127.0.0.1');
    try {
      if (req.method === 'GET' && ASSETS[url.pathname]) {
        const [file, type] = ASSETS[url.pathname];
        const data = await readFile(path.join(root, 'public', file));
        res.writeHead(200, { 'Content-Type': type }); return res.end(data);
      }
      if (req.method === 'GET' && url.pathname === '/api/health') {
        let models = [], error = null;
        try { const data = await ollamaJson('/api/tags', { baseUrl, fetchImpl }); models = (data.models || []).filter(m => !m.remote_host && !/cloud/i.test(m.name)).map(m => m.name); }
        catch (e) { error = e.message; }
        return json(res, 200, { app: 'opgg-ollama-coach', version: '1.0.0', ollama: { connected: !error, models, error }, opgg: { connected: !!opgg.tools, tools: opgg.tools?.length || 0 }, busy });
      }
      if (req.method === 'POST' && url.pathname === '/api/connect') {
        await bodyJson(req);
        try { const tools = await opgg.connect(); return json(res, 200, { connected: true, tools: tools.map(t => ({ name: t.name, description: t.description })) }); }
        catch (e) { return json(res, 503, { connected: false, error: e.message }); }
      }
      if (req.method === 'POST' && url.pathname === '/api/analyze') {
        const input = validateInput(await bodyJson(req));
        if (busy) return json(res, 409, { error: '다른 분석이 진행 중입니다. 완료 후 다시 시도해 주세요.' });
        busy = true;
        const controller = new AbortController();
        const abort = () => { if (!res.writableEnded) controller.abort(); };
        res.on('close', abort);
        res.writeHead(200, { 'Content-Type': 'application/x-ndjson; charset=utf-8', 'X-Accel-Buffering': 'no' });
        const emit = event => { if (!res.destroyed) res.write(`${JSON.stringify(event)}\n`); };
        try { await analyze(input, { opgg, emit, signal: controller.signal, baseUrl, fetchImpl }); }
        catch (e) { emit({ type: 'error', message: e.message }); }
        finally { busy = false; res.off('close', abort); res.end(); }
        return;
      }
      return json(res, 404, { error: '페이지를 찾을 수 없습니다.' });
    } catch (e) { if (!res.headersSent) json(res, 400, { error: e.message }); else res.end(); }
  });
  server.requestTimeout = 300000;
  return server;
}

if (process.argv[1] && pathToFileURL(path.resolve(process.argv[1])).href === import.meta.url) {
  const port = Number(process.env.COACH_PORT || 3217);
  if (!Number.isInteger(port) || (port < 1024 && !(port === 0 && process.env.COACH_EMBEDDED === '1')) || port > 65535) throw new Error('COACH_PORT가 올바르지 않습니다.');
  const server = createApp();
  server.on('error', error => { console.error(error.code === 'EADDRINUSE' ? `포트 ${port}를 이미 사용 중입니다. 기존 도우미 탭을 확인해 주세요.` : error.message); process.exitCode = 1; });
  server.listen(port, '127.0.0.1', () => {
    const actualPort = server.address().port;
    console.log(`OP.GG × Ollama Coach: http://127.0.0.1:${actualPort}`);
    process.parentPort?.postMessage({ type: 'ready', port: actualPort });
  });
}
