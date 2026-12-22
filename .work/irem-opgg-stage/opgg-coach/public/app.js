const $ = id => document.getElementById(id);
const state = { game: 'lol', workflow: 'feedback', result: null, controller: null, timer: null };
const games = { lol: 'LEAGUE OF LEGENDS', tft: 'TEAMFIGHT TACTICS', valorant: 'VALORANT' };
const statuses = (name, ok, label) => { $(`${name}-dot`).className = `dot ${ok ? 'good' : 'bad'}`; $(`${name}-state`).textContent = label; };

function updateForm() {
  document.querySelectorAll('[data-game]').forEach(button => { const active = button.dataset.game === state.game; button.classList.toggle('active', active); button.setAttribute('aria-pressed', active); });
  document.querySelectorAll('[data-workflow]').forEach(button => { const active = button.dataset.workflow === state.workflow; button.classList.toggle('active', active); button.setAttribute('aria-selected', active); });
  $('game-heading').textContent = games[state.game];
  $('player-field').hidden = state.workflow !== 'feedback';
  $('team-field').hidden = state.workflow !== 'team';
  $('draft-fields').hidden = state.workflow !== 'draft';
  const tft = state.game === 'tft';
  $('game-notice').hidden = !tft;
  $('game-notice').textContent = 'TFT는 메타 덱·증강·아이템 추천을 지원합니다. 공식 공개 도구에는 개인·팀 전적 조회가 없어, 해당 분석은 경기 자료 붙여넣기를 사용해 주세요.';
  $('allies').placeholder = tft ? '예: 보유 챔피언, 현재 덱, 핵심 아이템' : state.game === 'valorant' ? '예: 제트, 소바, 오멘' : '예: 오른, 비에고, 오리아나';
  $('context').placeholder = tft ? '예: 현재 4-1, 체력 52, 구인수와 거인 학살자 보유. 전환할 덱을 추천해줘.' : state.game === 'valorant' ? '예: 어센트에서 센티널 추천해줘. 우리 팀에 연막과 이니시에이터는 있어.' : '예: 서포터 추천해줘. 이니시가 부족하고 라인전을 안정적으로 하고 싶어.';
}
document.querySelectorAll('[data-game]').forEach(button => button.addEventListener('click', () => { state.game = button.dataset.game; if (state.game === 'tft') state.workflow = 'draft'; updateForm(); }));
document.querySelectorAll('[data-workflow]').forEach(button => button.addEventListener('click', () => { state.workflow = button.dataset.workflow; updateForm(); }));

async function health() {
  const response = await fetch('/api/health'); const data = await response.json();
  if (!response.ok || data.app !== 'opgg-ollama-coach') throw new Error('도우미 서버에 연결하지 못했습니다.');
  statuses('ollama', data.ollama.connected, data.ollama.connected ? '연결됨' : '확인 필요');
  const previous = $('model').value || new URLSearchParams(location.search).get('model');
  $('model').replaceChildren();
  for (const name of data.ollama.models) { const option = document.createElement('option'); option.value = name; option.textContent = name; $('model').append(option); }
  if (data.ollama.models.includes(previous)) $('model').value = previous;
  else if (data.ollama.models.includes('qwen3.5:4b')) $('model').value = 'qwen3.5:4b';
  if (!data.ollama.models.length) { const option = document.createElement('option'); option.value = ''; option.textContent = '설치된 Ollama 모델 없음'; $('model').append(option); }
  if (data.ollama.error) $('connection-detail').textContent = data.ollama.error;
  return data;
}
async function connect() {
  $('connect').disabled = true; $('connection-detail').textContent = '연결을 확인하고 있습니다…';
  try {
    await health();
    const response = await fetch('/api/connect', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: '{}' });
    const data = await response.json();
    statuses('opgg', !!data.connected, data.connected ? `${data.tools.length}개 도구` : '연결 안 됨');
    $('connection-detail').textContent = data.connected ? '준비됐습니다. 원하는 분석을 시작해 보세요.' : `${data.error} 경기 자료 붙여넣기 분석은 사용할 수 있습니다.`;
  } catch (error) { $('connection-detail').textContent = error.message; }
  finally { $('connect').disabled = false; }
}
$('connect').addEventListener('click', connect);

function renderAnswer(text) {
  const target = $('answer-body'); target.replaceChildren();
  // Build DOM from text. Model output is never inserted as HTML.
  for (const block of text.split(/\n\s*\n/)) {
    const heading = /^(#{1,4})\s+([^\n]+)$/.exec(block.trim());
    const element = document.createElement(heading ? 'h3' : 'p');
    element.textContent = (heading ? heading[2] : block).replace(/\*\*([^*]+)\*\*/g, '$1');
    target.append(element);
  }
}
function addSource(source) {
  $('sources').hidden = false;
  const details = document.createElement('details');
  const summary = document.createElement('summary'); summary.textContent = `[OP.GG ${source.number}] ${source.tool}`;
  const time = document.createElement('time'); time.dateTime = source.fetchedAt; time.textContent = `조회: ${new Date(source.fetchedAt).toLocaleString('ko-KR')}`;
  const pre = document.createElement('pre'); pre.textContent = JSON.stringify(source.args, null, 2) + '\n\n' + source.excerpt;
  details.append(summary, time, pre); $('source-list').append(details);
}
function eventLine(message, warning = false) {
  const item = document.createElement('li'); item.textContent = `${warning ? '주의: ' : ''}${message}`;
  $('events').append(item); $('events').scrollTop = $('events').scrollHeight;
}
function showError(message) { $('error').textContent = message; $('error').hidden = false; }
function receive(event) {
  if (event.type === 'progress') { $('progress-label').textContent = event.message; eventLine(event.message); }
  else if (event.type === 'warning') eventLine(event.message, true);
  else if (event.type === 'source') { addSource(event.source); statuses('opgg', true, '연결됨'); }
  else if (event.type === 'error') showError(event.message);
  else if (event.type === 'result') {
    state.result = event; renderAnswer(event.text); $('answer').hidden = false;
    $('answer-badge').textContent = event.manual ? '사용자 제공 자료 분석 · OP.GG 미검증' : `OP.GG 조회 기반 · ${event.model}`;
    if (event.manual) $('sources').hidden = true;
  }
}
$('analysis-form').addEventListener('submit', async event => {
  event.preventDefault(); if (state.controller) return;
  $('error').hidden = true;
  if (!$('model').value) { showError('Ollama를 실행하고 연결 확인을 눌러 모델을 선택해 주세요.'); return; }
  if (state.workflow === 'team' && $('team').value.split(/\r?\n/).filter(line => line.trim()).length > 5) { showError('팀원은 최대 5명까지 입력할 수 있습니다.'); return; }
  const input = { game: state.game, workflow: state.workflow, manual: $('manual').checked };
  for (const key of ['model', 'region', 'player', 'team', 'allies', 'enemies', 'context']) input[key] = $(key).value.trim();
  input.manualData = $('manual-data').value.trim();
  state.result = null; state.controller = new AbortController();
  $('result-empty').hidden = true; $('answer').hidden = true; $('sources').hidden = true; $('source-list').replaceChildren();
  $('events').replaceChildren(); $('progress').hidden = false; $('cancel').hidden = false; $('analyze').disabled = true;
  const start = Date.now(); $('elapsed').textContent = '0초';
  state.timer = setInterval(() => { $('elapsed').textContent = `${Math.floor((Date.now() - start) / 1000)}초`; }, 1000);
  let receivedFinal = false;
  try {
    const response = await fetch('/api/analyze', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(input), signal: state.controller.signal });
    if (!response.ok) { const data = await response.json(); throw new Error(data.error || `HTTP ${response.status}`); }
    const reader = response.body.getReader(); const decoder = new TextDecoder(); let buffer = '';
    while (true) {
      const { value, done } = await reader.read(); buffer += decoder.decode(value, { stream: !done });
      let index;
      while ((index = buffer.indexOf('\n')) >= 0) { const line = buffer.slice(0, index); buffer = buffer.slice(index + 1); if (line.trim()) { const data = JSON.parse(line); receive(data); if (data.type === 'result' || data.type === 'error') receivedFinal = true; } }
      if (done) break;
    }
    if (buffer.trim()) { const data = JSON.parse(buffer); receive(data); if (data.type === 'result' || data.type === 'error') receivedFinal = true; }
    if (!receivedFinal) throw new Error('응답이 중단됐습니다. 다시 시도해 주세요.');
  } catch (error) { showError(error.name === 'AbortError' ? '분석을 취소했습니다.' : error.message); }
  finally { clearInterval(state.timer); state.controller = null; $('progress').hidden = true; $('cancel').hidden = true; $('analyze').disabled = false; }
});
$('cancel').addEventListener('click', () => state.controller?.abort());
$('copy').addEventListener('click', async () => { if (!state.result) return; try { await navigator.clipboard.writeText(state.result.text); $('copy').textContent = '복사됨'; setTimeout(() => { $('copy').textContent = '답변 복사'; }, 1800); } catch { showError('클립보드를 사용할 수 없습니다. 답변을 직접 선택해서 복사해 주세요.'); } });
$('download').addEventListener('click', () => {
  if (!state.result) return;
  const r = state.result; const text = `# GG Coach 분석\n\n${r.text}\n\n---\n모델: ${r.model}\n분석 시각: ${r.createdAt}\n자료: ${r.manual ? '사용자 제공 자료 (OP.GG 미검증)' : 'OP.GG'}\n\n` + r.sources.map(s => `[OP.GG ${s.number}] ${s.tool}\n조회 시각: ${s.fetchedAt}\n출처: ${s.url}\n인수: ${JSON.stringify(s.args)}\n\n${s.excerpt}\n`).join('\n');
  const url = URL.createObjectURL(new Blob([text], { type: 'text/markdown;charset=utf-8' }));
  const link = document.createElement('a'); link.href = url; link.download = `gg-coach-${new Date().toISOString().slice(0, 10)}.md`; link.click(); setTimeout(() => URL.revokeObjectURL(url), 1000);
});
updateForm(); connect();
