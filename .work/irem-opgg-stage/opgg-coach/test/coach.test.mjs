import test from 'node:test';
import assert from 'node:assert/strict';
import { OpggClient, parseRpcResponse } from '../lib/mcp.mjs';
import { analyze, selectTools, validateInput } from '../lib/coach.mjs';
import { createApp } from '../server.mjs';

const input = overrides => validateInput({ game: 'lol', workflow: 'feedback', model: 'qwen3.5:4b', player: '테스트#KR1', region: 'kr', ...overrides });
const response = data => new Response(JSON.stringify(data), { headers: { 'Content-Type': 'application/json' } });

test('MCP parses both JSON and multi-event SSE and selects the matching id', () => {
  assert.deepEqual(parseRpcResponse('{"id":1,"result":{"ok":true}}', 1).result, { ok: true });
  const text = 'event: message\r\ndata: {"method":"notification"}\r\n\r\nevent: message\r\ndata: {"id":7,"result":{"tools":[]}}\r\n\r\n';
  assert.deepEqual(parseRpcResponse(text, 7).result, { tools: [] });
  assert.throws(() => parseRpcResponse('data: {"id":8}\n\n', 7), /요청 결과/);
});

test('MCP handshakes, propagates the negotiated session, filters mutations and calls allowed tools', async () => {
  const calls = [];
  const client = new OpggClient({ fetchImpl: async (url, options) => {
    const request = JSON.parse(options.body); calls.push({ request, headers: options.headers });
    if (request.method === 'initialize') return new Response(JSON.stringify({ id: request.id, result: { protocolVersion: '2025-06-18' } }), { headers: { 'mcp-session-id': 'test-session' } });
    assert.equal(options.headers['Mcp-Session-Id'], 'test-session');
    if (request.method === 'notifications/initialized') return new Response(null, { status: 202 });
    if (request.method === 'tools/list') return response({ id: request.id, result: { tools: [
      { name: 'lol_get_summoner_profile', inputSchema: { type: 'object' } },
      { name: 'lol_get_bad', annotations: { destructiveHint: true } }, { name: 'delete_everything' }
    ] } });
    return response({ id: request.id, result: { content: [{ type: 'text', text: '{"rank":"GOLD"}' }] } });
  } });
  const tools = await client.connect(); assert.equal(tools.length, 1);
  const result = await client.call(tools[0].name, { region: 'kr' }); assert.match(result.content[0].text, /GOLD/);
  await assert.rejects(client.call('delete_everything', {}), /허용되지/);
  assert.equal(calls.filter(c => c.request.method === 'initialize').length, 1);
});

test('input validation rejects unsupported TFT records and allows explicitly supplied notes', () => {
  assert.throws(() => input({ game: 'tft' }), /개인·팀 전적/);
  assert.doesNotThrow(() => input({ game: 'tft', manual: true, manualData: '4위. 덱 전환 때 체력이 부족했다.' }));
  assert.throws(() => input({ manual: true }), /붙여 넣어/);
  assert.throws(() => input({ model: '' }), /모델을 선택/);
  assert.throws(() => input({ player: 123 }), /텍스트/);
  assert.equal(selectTools([{ name: 'lol_get_summoner_profile' }, { name: 'valorant_list_maps' }], input()).length, 1);
});

test('successful tool data reaches Ollama and is returned as a timestamped source', async () => {
  const messagesSeen = [];
  const tools = [{ name: 'lol_get_summoner_profile', inputSchema: { type: 'object', properties: { game_name: { type: 'string' } } } }];
  let chats = 0;
  const opgg = { connect: async () => tools, call: async () => ({ content: [{ type: 'text', text: '{"games":5,"wins":3}' }] }) };
  const fetchImpl = async (url, options) => {
    if (url.endsWith('/api/tags')) return response({ models: [{ name: 'qwen3.5:4b' }] });
    const body = JSON.parse(options.body); messagesSeen.push(body.messages);
    return response({ message: ++chats === 1 ? { role: 'assistant', content: '', tool_calls: [{ function: { name: tools[0].name, arguments: { game_name: '테스트' } } }] } : { role: 'assistant', content: '최근 5경기 3승입니다. [OP.GG 1]' } });
  };
  const result = await analyze(input(), { opgg, fetchImpl });
  assert.equal(result.sources.length, 1); assert.equal(result.manual, false);
  assert.ok(messagesSeen[1].some(m => m.role === 'tool' && m.content.includes('"wins":3')));
  assert.match(result.sources[0].fetchedAt, /^\d{4}-/);
});

test('a model cannot present an unqueried answer as OP.GG feedback', async () => {
  const fetchImpl = async url => response(url.endsWith('/api/tags') ? { models: [{ name: 'qwen3.5:4b' }] } : { message: { role: 'assistant', content: '조회하지 않은 전적입니다.' } });
  const opgg = { connect: async () => [{ name: 'lol_get_summoner_profile' }] };
  await assert.rejects(analyze(input(), { opgg, fetchImpl }), /데이터를 조회하지 못/);
});

test('manual analysis never contacts OP.GG and labels provenance', async () => {
  const opgg = { connect: () => { throw new Error('must not call'); } };
  const fetchImpl = async url => response(url.endsWith('/api/tags') ? { models: [{ name: 'qwen3.5:4b' }] } : { message: { role: 'assistant', content: '제공한 메모 기준으로 분석합니다.' } });
  const result = await analyze(input({ manual: true, manualData: '2승 3패' }), { opgg, fetchImpl });
  assert.equal(result.manual, true); assert.deepEqual(result.sources, []);
});

test('HTTP app serves UI, blocks other origins and reports disconnected services', async t => {
  const app = createApp({ fetchImpl: async () => response({ models: [{ name: 'qwen3.5:4b' }] }), opgg: { tools: null, connect: async () => { throw new Error('OP.GG unreachable'); } } });
  await new Promise(resolve => app.listen(0, '127.0.0.1', resolve));
  t.after(() => new Promise(resolve => app.close(resolve)));
  const base = `http://127.0.0.1:${app.address().port}`;
  const page = await fetch(base); assert.equal(page.status, 200); assert.match(await page.text(), /GG COACH/);
  const health = await (await fetch(`${base}/api/health`)).json(); assert.equal(health.ollama.connected, true); assert.equal(health.opgg.connected, false);
  const denied = await fetch(`${base}/api/analyze`, { method: 'POST', headers: { Origin: 'https://untrusted.example', 'Content-Type': 'application/json' }, body: '{}' }); assert.equal(denied.status, 403);
  const disconnected = await fetch(`${base}/api/connect`, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: '{}' }); assert.equal(disconnected.status, 503);
  assert.match((await disconnected.json()).error, /unreachable/);
  const traversal = await fetch(`${base}/package.json`); assert.equal(traversal.status, 404);
});
