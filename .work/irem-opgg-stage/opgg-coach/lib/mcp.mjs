export const OPGG_URL = 'https://mcp-api.op.gg/mcp';

export function parseRpcResponse(text, id) {
  const trimmed = text.trim();
  if (!trimmed) throw new Error('OP.GG에서 빈 응답을 받았습니다.');
  if (trimmed.startsWith('{') || trimmed.startsWith('[')) return JSON.parse(trimmed);
  for (const event of trimmed.split(/\r?\n\r?\n/)) {
    const data = event.split(/\r?\n/).filter(line => line.startsWith('data:'))
      .map(line => line.slice(5).trimStart()).join('\n');
    if (!data || data === '[DONE]') continue;
    const message = JSON.parse(data);
    if (message.id === id) return message;
  }
  throw new Error('OP.GG 응답에서 요청 결과를 찾지 못했습니다.');
}

export async function readLimited(response, limit = 2_000_000) {
  const chunks = []; let size = 0;
  for await (const chunk of response.body) {
    size += chunk.length;
    if (size > limit) { await response.body.cancel().catch(() => {}); throw new Error('응답이 너무 큽니다. 조회 범위를 줄여 주세요.'); }
    chunks.push(chunk);
  }
  return Buffer.concat(chunks).toString('utf8');
}

export class OpggClient {
  constructor({ fetchImpl = fetch, endpoint = OPGG_URL } = {}) {
    this.fetch = fetchImpl; this.endpoint = endpoint; this.id = 0;
    this.session = null; this.version = '2025-03-26'; this.tools = null; this.connecting = null;
  }
  async rpc(method, params = {}, signal, notification = false) {
    const id = ++this.id;
    const headers = { 'Content-Type': 'application/json', Accept: 'application/json, text/event-stream' };
    if (this.session) headers['Mcp-Session-Id'] = this.session;
    if (method !== 'initialize') headers['MCP-Protocol-Version'] = this.version;
    let response;
    try {
      response = await this.fetch(this.endpoint, {
        method: 'POST', headers,
        body: JSON.stringify({ jsonrpc: '2.0', ...(notification ? {} : { id }), method, params }),
        signal: signal ? AbortSignal.any([signal, AbortSignal.timeout(25000)]) : AbortSignal.timeout(25000)
      });
    } catch (error) {
      if (signal?.aborted) throw new Error('분석을 취소했습니다.');
      throw new Error(`OP.GG 서버에 연결할 수 없습니다. 인터넷 또는 서버 상태를 확인하고 다시 시도해 주세요. (${error.cause?.code || error.name})`);
    }
    if (!response.ok) {
      if (response.status === 404) { this.tools = null; this.session = null; }
      throw new Error(`OP.GG 요청 실패: HTTP ${response.status}`);
    }
    const session = response.headers.get('mcp-session-id'); if (session) this.session = session;
    if (notification || response.status === 202 || response.status === 204) {
      await response.body?.cancel(); return null;
    }
    const message = parseRpcResponse(await readLimited(response), id);
    if (message.error) throw new Error(`OP.GG: ${message.error.message}`);
    if (message.id !== id) throw new Error('OP.GG 응답 ID가 일치하지 않습니다.');
    return message.result;
  }
  async connect(signal) {
    if (this.tools) return this.tools;
    if (this.connecting) return this.connecting;
    this.connecting = (async () => {
      const init = await this.rpc('initialize', {
        protocolVersion: this.version, capabilities: {},
        clientInfo: { name: 'opgg-ollama-coach', version: '1.0.0' }
      }, signal);
      this.version = init.protocolVersion || this.version;
      await this.rpc('notifications/initialized', {}, signal, true);
      const tools = []; let cursor;
      do {
        const result = await this.rpc('tools/list', cursor ? { cursor } : {}, signal);
        tools.push(...(result.tools || [])); cursor = result.nextCursor;
        if (tools.length > 100 || cursor && tools.length === 0) throw new Error('OP.GG 도구 목록이 올바르지 않습니다.');
      } while (cursor);
      this.tools = tools.filter(tool => /^(lol|tft|valorant)_(get|list)_/.test(tool.name)
        && tool.annotations?.destructiveHint !== true);
      if (!this.tools.length) throw new Error('사용 가능한 OP.GG 조회 도구가 없습니다.');
      return this.tools;
    })();
    try { return await this.connecting; } finally { this.connecting = null; }
  }
  async call(name, args, signal) {
    const tools = await this.connect(signal);
    if (!tools.some(tool => tool.name === name)) throw new Error('허용되지 않은 조회 도구입니다.');
    const result = await this.rpc('tools/call', { name, arguments: args }, signal);
    if (result.isError) throw new Error((result.content || []).filter(c => c.type === 'text').map(c => c.text).join('\n').slice(0, 1200) || 'OP.GG 조회 실패');
    return result;
  }
}
