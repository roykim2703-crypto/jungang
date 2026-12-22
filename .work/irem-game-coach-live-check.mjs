import { analyze, validateInput } from '../Apps/opgg-coach/lib/coach.mjs';
const controller = new AbortController();
const timer = setTimeout(() => controller.abort(), 120000);
try {
  const input = validateInput({ game: 'lol', workflow: 'feedback', model: 'qwen3.5:4b', region: 'kr', manual: true,
    manualData: '기능 검증용 가상 메모입니다. 실제 사용자 전적이 아닙니다. 서포터로 최근 3경기 1승 2패. 1경기 1/4/9, 2경기 0/7/8, 3경기 2/5/12. 오브젝트 전 귀환 타이밍을 놓쳤다는 메모가 있습니다.',
    context: '주어진 가상 메모만 참고해 개선점 2가지를 짧게 한국어로 제시하세요. OP.GG 조회를 했다고 말하지 마세요.' });
  const result = await analyze(input, { signal: controller.signal, emit: e => { if (e.type === 'progress') console.log(e.message); } });
  console.log(JSON.stringify({ manual: result.manual, sources: result.sources.length, model: result.model, text: result.text }, null, 2));
  if (!result.manual || result.sources.length || !result.text.trim()) throw new Error('Unexpected manual provenance');
} finally { clearTimeout(timer); }
