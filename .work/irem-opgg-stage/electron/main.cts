import { app, BrowserWindow, dialog, ipcMain, screen, session, shell, Menu, Tray, nativeImage } from 'electron';
import fs from 'node:fs/promises';
import {mkdirSync} from 'node:fs';
import {createHash} from 'node:crypto';
import {createRequire} from 'node:module';
import path from 'node:path';
import { pathToFileURL } from 'node:url';
import { XMLParser } from 'fast-xml-parser';
import type { ChildProcessWithoutNullStreams } from 'node:child_process';
import {spawn,type ChildProcess} from 'node:child_process';
import type { DesktopEvent, PetStatus, Settings } from '../src/desktop.js';
import { validProject, validUnityProject, projectKind, inside, validExecutable, contained } from './security.cjs';
import { capture, findCodex, launch, stopTree,childEnv } from './processes.cjs';
import { CodexClient } from './codex.cjs';
import { normalizeUsage } from './usage.cjs';
import {initialCompanion,performSkill,iremPersona,changeSkin,skinForCommand} from './companion.cjs';
import {LocalChat} from './local-chat.cjs';
import {GitHubService,repoName,githubRemote} from './github.cjs';
import type {RepoEdit} from '../src/github.js';
import {chatLayout,dragPosition,overlaps} from './window-layout.cjs';
import {SpeechTracker} from './speech.cjs';
import {codexProjectPolicy} from './codex-policy.cjs';
import {safeStorage} from 'electron';
import {normalizeAISettings,validateCodexPresets,validateLocalPresets,selectedCodex,selectedLocal,assertCodexChoice,codexErrorMessage,presetIds,defaultCodexPresets,codexModelSuggestions} from './ai-settings.cjs';
import {WebSearch,webReference,publicWebURL} from './web-search.cjs';
import {findOllamaBinary,inspectOllama} from './ollama-setup.cjs';
import type {CodexModel,WebSearchStatus} from '../src/desktop.js';
import {createWorkspace,workspaceIPC} from './workspace-ipc.cjs';
import {normalizeFeatures,memoryPolicy} from './features.cjs';
import {ollamaDownload,parseProcesses,unityOutput} from './platform.cjs';
import {appDisplayName,legacyAppName} from './branding.cjs';
import {UpdateManager} from './updates.cjs';
import {TaskQueue} from './task-queue.cjs';
import type {QueuedTask} from '../src/task-queue.js';
import type {CodexPreset} from '../src/desktop.js';
import {openGameCoach,closeGameCoach} from './opgg-window.cjs';
let tasks:TaskQueue;let queuedRunId='';let preparingQueue=false;let preparingUpdate=false;
let workspace:Awaited<ReturnType<typeof createWorkspace>>;
let currentThreadRoom='';let checkpointId='';let finishing:Promise<void>|undefined;let jobEpoch=0;
function reloadWorkspace(){chat?.webContents.send('irem:event',{kind:'workspace-reload'});control?.webContents.send('irem:event',{kind:'workspace-reload'});}
async function rememberProject(){if(!workspace)return;await workspace.store.rememberProject(settings.project);await workspace.store.projectRoom(settings.project,normalizeFeatures(settings.features).rooms);currentThreadRoom='';threadId='';local.clear();reloadWorkspace();}

const smoke = process.argv.includes('--smoke');
if(smoke)console.log('irem startup: modules loaded');
const liveCodexSmoke=smoke&&process.argv.includes('--smoke-live-codex');
const quickLiveCodexSmoke=liveCodexSmoke&&process.argv.includes('--smoke-live-codex-quick');
const workspaceSmoke=process.argv.includes('--smoke-workspace-only');
const smokeRoot=path.resolve(process.env.IREM_SMOKE_DIR || process.cwd());
app.setName(legacyAppName);
const stableUserData=smoke?path.join(smokeRoot,'.smoke-data'):path.join(app.getPath('appData'),legacyAppName);
mkdirSync(stableUserData,{recursive:true});app.setPath('userData',stableUserData);
if(smoke)console.log('irem startup: user data selected');
let pet: BrowserWindow; let chat: BrowserWindow; let control: BrowserWindow; let github:BrowserWindow;let tray: Tray;
let githubBusy=false;
const githubService=new GitHubService(text=>{if(github&&!github.isDestroyed())github.webContents.send('irem:github-event',{kind:'log',text});});
const isRepoCommand=(value:string)=>/^(?:레포지토리|리포지토리|저장소|깃허브|레포|커밋|푸시|푸쉬|풀|클론|브랜치|github|repos|repositories|commit|push|pull|clone|branch)(?:\s*(?:목록|보여줘|열어줘|관리))?$/i.test(value.trim());
let quitting = false; let busy = false; let status: PetStatus = 'idle';
let chatExpanded=false;const speech=new SpeechTracker();
let companion={...initialCompanion};
function act(key:unknown){companion=performSkill(companion,key);emit({kind:'companion',companion});return companion;}
function setSkin(id:unknown){companion=changeSkin(companion,id);emit({kind:'companion',companion});return companion;}
function trySkinCommand(text:unknown){const id=typeof text==='string'?skinForCommand(text):null;if(!id)return false;setSkin(id);return true;}
let activeJob: 'codex' | 'unity' | 'local' | undefined;
const local=new LocalChat();
const search=new WebSearch();
let searchKey:string|undefined;
async function readSearchKey(){if(searchKey!==undefined)return searchKey;try{if(!safeStorage.isEncryptionAvailable())return '';searchKey=safeStorage.decryptString(await fs.readFile(path.join(app.getPath('userData'),'secrets','ollama-search.bin')));}catch{searchKey='';}return searchKey;}
async function searchStatus():Promise<WebSearchStatus>{return {enabled:settings.localWebEnabled===true,hasKey:!!await readSearchKey()};}
let localServer:ChildProcess|undefined;let localStartup:Promise<void>|undefined;
async function ensureLocal(){
 try{await local.models();return;}catch{}
 if(localStartup)return localStartup;
 localStartup=(async()=>{
   const binary=await findOllamaBinary();
   if(!binary)throw new Error('Ollama를 설치해 주세요. 더보기의 Ollama 설치·모델 받기에서 공식 설치 페이지를 열 수 있어요.');
   if(!localServer||localServer.exitCode!==null){
     localServer=spawn(binary,['serve'],{cwd:app.getPath('userData'),env:{...childEnv(),OLLAMA_HOST:'127.0.0.1:11434',OLLAMA_NO_CLOUD:'1'},windowsHide:true,stdio:'ignore'});
     localServer.on('error',()=>{localServer=undefined;});
   }
   for(let i=0;i<30;i++){await new Promise(resolve=>setTimeout(resolve,250));try{await local.models();return;}catch{}}
   throw new Error('Ollama가 아직 준비되지 않았어요. 잠시 뒤 다시 확인해 주세요.');
 })();
 try{await localStartup;}finally{localStartup=undefined;}
}
let settings: Settings = {project:'',editor:'',codex:'',codexApproval:'auto',...normalizeAISettings({})};
let catalog:{models:CodexModel[];at:number}|undefined;
async function codexModels(force=false){if(smoke&&!liveCodexSmoke)return [{id:'smoke-codex-default',name:'Smoke Codex',efforts:['low','medium','high','xhigh','max'],defaultEffort:'medium',isDefault:true}];if(!force&&catalog&&Date.now()-catalog.at<300000)return catalog.models;const client=await getCodex();const models=await client.models();catalog={models,at:Date.now()};return models;}
let codex: CodexClient | undefined; let codexWorkingDirectory=''; let threadId = ''; let turnId = '';
let unityChild: ChildProcessWithoutNullStreams | undefined;
let drag: {cursor: Electron.Point; origin: Electron.Point;active:boolean} | undefined;
let dragTimer:NodeJS.Timeout|undefined;
let petInteractive=false;
function setPetInteractive(value:boolean){petInteractive=value;if(pet&&!pet.isDestroyed())pet.setIgnoreMouseEvents(!value,{forward:true});}
const rendererSecurity=new Map<number,{isolated:boolean;sandboxed:boolean}>();
const devURL = 'http://127.0.0.1:1420/';
const htmlPath = path.join(__dirname, '../../dist/index.html');
const authHome = () => liveCodexSmoke&&process.env.IREM_LIVE_AUTH_HOME?path.resolve(process.env.IREM_LIVE_AUTH_HOME):path.join(app.getPath('userData'), 'codex');
const settingsPath = () => path.join(app.getPath('userData'), 'settings.json');
const updates=new UpdateManager(app.getPath('userData'),app.getVersion(),appDisplayName,process.platform,process.platform==='darwin'&&app.runningUnderARM64Translation?'arm64':process.arch,()=>emit({kind:'update-status'}));
const liveCodexEvents:DesktopEvent[]=[];
function emit(event: DesktopEvent) {
 if(liveCodexSmoke&&['error','done','assistant','delta','state','log','progress'].includes(event.kind))liveCodexEvents.push(event);
 if(!event.channel&&activeJob==='local')event={...event,channel:'local'};
 const spoken=speech.update(event);if(spoken!==undefined)event={...event,speech:spoken,speechChannel:speech.channel};
 for (const win of [pet,chat,control,github]) if (win && !win.isDestroyed()) win.webContents.send('irem:event',event);
}
function state(next: PetStatus, active: boolean) { status=next; busy=active; emit({kind:'state',status,busy}); }
function finish(error?: unknown):Promise<void> {
 if(finishing)return finishing;
 const channel=activeJob==='local'?'local':'task';
 const text = error ? codexErrorMessage(error) : '짠~ 부탁하신 작업을 마쳤어요. 같이 확인해 볼까요?';
 const id=checkpointId;checkpointId='';
 finishing=(async()=>{if(id)try{await workspace.checkpoints.complete(id);emit({kind:'checkpoint-ready',channel:'task'});}catch(e){emit({kind:'log',text:'변경 기록 완료 실패: '+String(e),channel:'task'});}if(queuedRunId&&activeJob==='codex'){queuedRunId='';try{await tasks.complete(error);}catch(e){emit({kind:'log',text:'예약 상태 저장 실패: '+String(e)});}}turnId='';state(error?'error':channel==='local'?'idle':'success',false);activeJob=undefined;emit({kind:error?'error':'done',text,channel});})();
 void finishing.finally(()=>{finishing=undefined;});return finishing;
}
function requireIdle(fromQueue=false) { if (busy||githubBusy||preparingUpdate||preparingQueue&&!fromQueue) throw new Error('다른 작업이 진행 중입니다.'); }
async function githubJob<T>(fn:()=>Promise<T>):Promise<T>{requireIdle();githubBusy=true;github?.webContents.send('irem:github-event',{kind:'busy',busy:true});emit({kind:'github-busy',busy:true});try{return await fn();}finally{githubBusy=false;github?.webContents.send('irem:github-event',{kind:'busy',busy:false});emit({kind:'github-busy',busy:false});}}
async function connectGitProject(folder:string,repo?:string){if(codex instanceof CodexClient){codex.stop();codex=undefined;}catalog=undefined;const root=await githubService.root(folder);if(!repo){try{repo=githubRemote((await githubService.status(root)).remote);}catch{}}const next={...settings,project:root,projectKind:await projectKind(root)};if(repo){next.githubProjects=[...(next.githubProjects||[]).filter(p=>p.repo!==repo),{repo,path:root}];}await save(next);settings=next;threadId='';await rememberProject();emit({kind:'settings',settings});}
function validSender(event: Electron.IpcMainInvokeEvent | Electron.IpcMainEvent, petAllowed = false) {
 const win = BrowserWindow.fromWebContents(event.sender);
 const url = event.senderFrame?.url;
 const expected = app.isPackaged || !process.env.IREM_DEV ? pathToFileURL(htmlPath).href : devURL;
 if ((win !== chat && win !== control && win!==github && !(petAllowed && win === pet)) || event.senderFrame !== event.sender.mainFrame || !url || url.split('?')[0] !== expected)
   throw new Error('허용되지 않은 IPC 요청입니다.');
}
function handle(channel: string, fn: (...args:any[]) => unknown, petAllowed = false) {
 ipcMain.handle(`irem:${channel}`, (event,...args) => { validSender(event,petAllowed); return fn(...args); });
}
async function consent(title: string, detail: string): Promise<boolean> {
 const result = await dialog.showMessageBox(chat,{type:'question',title,message:title,detail,buttons:['취소','승인'],defaultId:0,cancelId:0,noLink:true});
 return result.response === 1;
}
async function save(next:Settings) {
 await fs.mkdir(app.getPath('userData'),{recursive:true});
 await fs.writeFile(settingsPath()+'.tmp',JSON.stringify(next,null,2),'utf8');
 await fs.rename(settingsPath()+'.tmp', settingsPath());
}
async function project() {
 if (!settings.project) throw new Error('프로젝트 폴더를 먼저 연결하세요.');
 return validProject(settings.project);
}
async function getCodex() {
 const cwd=settings.project||authHome();
 if(codex instanceof CodexClient&&codexWorkingDirectory&&codexWorkingDirectory!==cwd){codex.stop();codex=undefined;threadId='';catalog=undefined;}
 if (codex) { await codex.start(); return codex; }
 await fs.mkdir(authHome(),{recursive:true});
 const binary = await validExecutable(settings.codex || findCodex(),'codex');
 const client = new CodexClient(binary,authHome(),cwd); codex=client;codexWorkingDirectory=cwd;
 client.on('failure', text => { threadId=''; if (activeJob==='codex') finish(text); });
 client.on('log', text => emit({kind:'log',text}));
 client.on('approval', approval => {
   const params=JSON.parse(approval.detail);
   const outside=[params.cwd,params.grantRoot].some(value=>typeof value==='string' && !contained(settings.project,path.resolve(value)));
   if(settings.codexApproval!=='ask'||outside || params.additionalPermissions || params.networkApprovalContext) {
     client.approve(approval.id,false); emit({kind:'log',text:settings.codexApproval==='ask'?'프로젝트 밖 접근 또는 추가 권한이 필요한 작업을 거절했습니다.':'승인 없는 프로젝트 실행 범위에서는 추가 승인 요청을 허용하지 않아요. 제한된 작업은 로그를 확인해 주세요.'}); return;
   }
   emit({kind:'approval',approval}); openChat(true);
 });
 client.on('notification',(method:string,p:any) => {
   if(liveCodexSmoke&&method==='item/completed'&&['commandExecution','fileChange'].includes(p.item?.type))emit({kind:'log',text:JSON.stringify(p.item)});
   if (method==='item/agentMessage/delta') emit({kind:'delta',text:p.delta,itemId:p.itemId});
   else if (method==='item/completed' && p.item?.type==='agentMessage') emit({kind:'assistant',text:p.item.text,itemId:p.item.id});
   else if (method==='turn/started') { turnId=p.turn?.id || ''; state('working',true); }
   else if (method==='turn/completed') {
     finish(p.turn?.status==='completed' ? undefined : p.turn?.error?.message || `Codex 작업 ${p.turn?.status}`);
   } else if (method==='turn/diff/updated') emit({kind:'turn-diff',text:p.diff});
   else if (method==='serverRequest/resolved') emit({kind:'approval-resolved',text:String(p.requestId)});
   else if (method==='thread/tokenUsage/updated') {
     const total=p.tokenUsage?.total;
     if (total) emit({kind:'tokens',text:`대화 누적 토큰: ${total.totalTokens ?? '정보 없음'} (입력 ${total.inputTokens ?? '?'}, 출력 ${total.outputTokens ?? '?'})`});
   } else if (method==='account/rateLimits/updated') emit({kind:'usage',usage:normalizeUsage(p)});
   else if (method==='turn/plan/updated') emit({kind:'progress',text:p.explanation,plan:p.plan});
   else if (method==='account/login/completed') { catalog=undefined;threadId=''; emit({kind:'log',text:p.success?'Codex 로그인 완료':'Codex 로그인 실패'}); void usage().then(value=>emit({kind:'usage',usage:value})); }
   else if (method==='error') emit({kind:'log',text:p.error?.message || 'Codex 오류 알림'});
   else if (method==='item/started' && ['commandExecution','fileChange'].includes(p.item?.type)) {
     emit({kind:'progress',text:p.item.type==='fileChange'?'여기는 이렇게~ 프로젝트 파일을 다듬고 있어요.':'잠깐만요, 필요한 명령을 실행하고 결과를 살펴볼게요.'});
     emit({kind:'log',text:JSON.stringify(p.item,null,2)});
   }
 });
 try { await client.start(); return client; } catch(e) { client.stop(); codex=undefined; throw e; }
}
async function choose(kind: unknown) {
 requireIdle();
 if (!['project','editor','codex'].includes(String(kind))) throw new Error('잘못된 선택 종류');
 const result = await dialog.showOpenDialog(control, kind==='project'
   ? {title:'프로젝트 최상위 폴더 선택 (Electron · React · Unity 등)',properties:['openDirectory'],defaultPath:settings.project||app.getPath('documents'),buttonLabel:'이 폴더 연결'}
   : {title:kind==='editor'?'Unity Editor 선택 (Unity.exe / Unity.app)':'Codex CLI 선택',properties:['openFile'],...(process.platform==='win32'?{filters:[{name:'실행 파일',extensions:kind==='editor'?['exe']:['exe','js']}]}:{})});
 if (result.canceled || !result.filePaths[0]) return settings;
 const next={...settings};
 if (kind==='project') { next.project=await validProject(result.filePaths[0]); next.projectKind=await projectKind(next.project); }
 else if (kind==='editor') next.editor=await validExecutable(result.filePaths[0],'editor');
 else next.codex=await validExecutable(result.filePaths[0],'codex');
 await save(next); settings=next;
 if(kind==='project'){if(codex instanceof CodexClient){codex.stop();codex=undefined;}catalog=undefined;await rememberProject();}
 if(kind==='codex'){codex?.stop();codex=undefined;threadId='';catalog=undefined;}
 emit({kind:'settings',settings}); return settings;
}
async function send(prompt: unknown,presetId?:unknown,reservedPreset?:CodexPreset) {
 if(!reservedPreset){if(trySkinCommand(prompt))return;
 if(typeof prompt==='string'&&isRepoCommand(prompt)){openGitHub();return;}
 if(typeof prompt==='string'&&/^[qwer]$/i.test(prompt.trim())){act(prompt.trim().toLowerCase());return;}}
 requireIdle(!!reservedPreset);
 if (typeof prompt!=='string' || !prompt.trim() || prompt.length>50000) throw new Error('요청은 1~50,000자여야 합니다.');
 const cwd=await project();
 const preset=reservedPreset||selectedCodex(settings,presetId||settings.codexPreset);
 const choice=assertCodexChoice(preset,await codexModels());
 const policy=codexProjectPolicy(settings.codexApproval,cwd);
 requireIdle(!!reservedPreset);
 activeJob='codex'; state('thinking',true);
 const epoch=++jobEpoch;
 try {
   if (policy.confirmStart&&!(await consent('Codex 작업 시작',`프로젝트: ${cwd}\n\n요청: ${prompt}\n\n선택한 프로젝트 쓰기 및 셸 작업을 허용합니다. Codex가 요청하는 추가 승인은 채팅에 표시됩니다.`))) { activeJob=undefined; state('idle',false); return; }
   if((!smoke||workspaceSmoke)&&normalizeFeatures(settings.features).checkpoints){const id=await workspace.checkpoints.create(cwd,prompt);if(epoch!==jobEpoch)return;checkpointId=id;}
   const room=workspace.store.room();if(currentThreadRoom!==room.id){threadId='';currentThreadRoom=room.id;}
   const client=await getCodex();if(epoch!==jobEpoch)return;
   if(!threadId&&room.threadId&&(!smoke||workspaceSmoke||liveCodexSmoke)){try{const resumed=await client.request('thread/resume',{threadId:room.threadId,cwd,model:choice.model,...policy.thread});threadId=resumed.thread.id;}catch(e){throw new Error('이전 Codex 대화를 다시 연결하지 못했어요. 잠시 뒤 다시 요청하거나 새 대화방을 만들어 주세요. 원인: '+codexErrorMessage(e));}}
   if (!threadId) {
     const result=await client.request('thread/start',{cwd,model:choice.model,...policy.thread,developerInstructions:'Work only in the selected project. Detect its framework from existing project files; do not assume it is a Unity project. Never read credentials or unrelated personal files. Do not install tools or expand filesystem/network permissions. '+policy.instructions+' '+iremPersona});
     if(result.sandbox&&result.sandbox.type!=='workspaceWrite')throw new Error('Codex가 프로젝트 쓰기 샌드박스로 시작하지 못했어요. Codex CLI 버전과 Windows 샌드박스 설정을 확인해 주세요. 작업은 시작하지 않았어요.');
     if(choice.model&&result.model&&result.model!==choice.model)throw new Error(`요청한 모델 ${choice.model} 대신 ${result.model}이 반환되어 시작하지 않았어요.`);
     threadId=result.thread.id;
   }
   if(!smoke||workspaceSmoke||liveCodexSmoke)await workspace.store.setThread(room.id,threadId);if(epoch!==jobEpoch)return;
   const f=normalizeFeatures(settings.features);const reference=f.knowledge&&f.knowledgeForCodex?workspace.store.reference(prompt):'';
   const result=await client.request('turn/start',{threadId,cwd,input:[{type:'text',text:prompt+reference,text_elements:[]}],...policy.turn,...choice});
   if (busy) turnId=result.turn.id;
 } catch(e) { if(epoch!==jobEpoch)return;codex?.stop(); codex=undefined; threadId=''; await finish(e); throw new Error(codexErrorMessage(e)); }
}
async function executeScheduled(task:QueuedTask){
 requireIdle();preparingQueue=true;
 try{
  const projectPath=await validProject(task.project);await chat.webContents.executeJavaScript('window.iremFlush?.()');
  if(normalizeFeatures(settings.features).rooms)await workspace.store.createRoom(('예약 · '+task.title).slice(0,60));
  await workspace.store.projectRoom(projectPath,normalizeFeatures(settings.features).rooms);
  const next={...settings,project:projectPath,projectKind:await projectKind(projectPath)};await save(next);settings=next;if(codex instanceof CodexClient){codex.stop();codex=undefined;}catalog=undefined;threadId='';currentThreadRoom='';local.clear();
  const snapshot=workspace.store.snapshot(),room=workspace.store.room();await workspace.store.saveMessages(room.id,room.generation,[...snapshot.messages,{id:'queued-'+task.id,role:'user',text:task.prompt,mode:'task',createdAt:Date.now()}]);
  emit({kind:'settings',settings});reloadWorkspace();await chat.webContents.executeJavaScript('window.iremLoad?.()');
  queuedRunId=task.id;emit({kind:'queue-started',text:task.preset.id});emit({kind:'progress',channel:'task',text:'기다렸죠? 예약한 일을 시작할게요! '+task.title});
  await send(task.prompt,task.preset.id,task.preset);
  if(!busy&&queuedRunId){queuedRunId='';await tasks.complete('작업 시작이 취소됐어요.');}
 }finally{preparingQueue=false;if(!busy)queuedRunId='';}
}
async function gitDiff() {
 const cwd=await project();
 const args=['-c','core.fsmonitor=false','-C',cwd];
 const root=await capture('git',[...args,'rev-parse','--show-toplevel'],cwd);
 if ((await fs.realpath(root)).toLowerCase()!==cwd.toLowerCase()) throw new Error('선택한 프로젝트 자체가 Git 저장소 루트여야 합니다.');
 const parts=await Promise.all([
   capture('git',[...args,'status','--short','--untracked-files=normal'],cwd),
   capture('git',[...args,'diff','--no-ext-diff','--no-textconv','--','.'],cwd),
   capture('git',[...args,'diff','--cached','--no-ext-diff','--no-textconv','--','.'],cwd)
 ]);
 return `STATUS\n${parts[0]}\nUNSTAGED\n${parts[1]}\nSTAGED\n${parts[2]}\n새 파일은 STATUS에만 표시됩니다. 새 파일 내용은 Git diff에 포함되지 않습니다.`;
}
async function usage() {
 try {
   const result=await (await getCodex()).request('account/rateLimits/read');
   return normalizeUsage(result);
 } catch(e) { return {windows:[],checkedAt:Date.now(),error:/auth|login|로그인/i.test(String(e))?'Codex 로그인이 필요해요. 이렘을 우클릭해서 로그인해 주세요.':'Codex에 연결하지 못했어요. 이렘을 우클릭해서 CLI 연결을 확인해 주세요.'}; }
}
async function unity(mode: unknown) {
 requireIdle(); if (mode!=='test' && mode!=='build') throw new Error('허용되지 않은 Unity 작업');
 const cwd=await validUnityProject(await project()); const editor=await validExecutable(settings.editor,'editor');
 requireIdle();
 activeJob='unity'; state('working',true);
 try {
   if (!(await consent(`Unity ${mode} 실행`,`프로젝트: ${cwd}\nEditor: ${editor}\n${mode==='build'?`필요하면 Assets/Editor/IremBuild.cs를 설치하고 ${unityOutput()}를 생성합니다.`:'EditMode 테스트를 실행하고 irem-test-results.xml에 결과를 저장합니다.'}\nUnity 프로젝트 코드는 사용자 권한으로 실행됩니다.`))) { activeJob=undefined; state('idle',false); return; }
   const args=['-batchmode','-nographics','-projectPath',cwd,'-logFile','-'];
   const resultPath=await inside(cwd,'irem-test-results.xml');
   if (mode==='test') {
     await fs.rm(resultPath,{force:true});
     // Test Framework exits when finished; -quit can terminate tests prematurely.
     args.push('-runTests','-testPlatform','EditMode','-testResults',resultPath);
   } else {
     const helper=await inside(cwd,'Assets/Editor/IremBuild.cs');
     const bundled=await fs.readFile(app.isPackaged?path.join(process.resourcesPath,'IremBuild.cs'):path.join(app.getAppPath(),'unity/Assets/Editor/IremBuild.cs'),'utf8');
     try { const current=await fs.readFile(helper,'utf8'); if (current!==bundled) throw new Error('기존 IremBuild.cs가 다릅니다. 덮어쓰지 않았습니다. README의 빌드 스크립트를 확인하세요.'); }
     catch(e) { if ((e as NodeJS.ErrnoException).code!=='ENOENT') throw e; await fs.mkdir(path.dirname(helper),{recursive:true}); await fs.writeFile(helper,bundled,{flag:'wx'}); }
     await inside(cwd,unityOutput());
     args.push('-quit','-executeMethod','IremBuild.PerformBuild');
   }
   const child=launch(editor,args,cwd); unityChild=child;
   const timer=setTimeout(() => { stopTree(child); emit({kind:'log',text:'Unity 30분 제한 시간 초과'}); },30*60*1000);
   child.stdout.on('data', chunk => emit({kind:'log',text:chunk.toString().slice(0,32000)}));
   child.stderr.on('data', chunk => emit({kind:'log',text:chunk.toString().slice(0,32000)}));
   child.on('error', e => { clearTimeout(timer); if (unityChild===child) { unityChild=undefined; finish(e); } });
   child.on('close', async code => {
     clearTimeout(timer); if (unityChild!==child) return; unityChild=undefined;
     try {
       if (code!==0) throw new Error(`Unity ${mode} 실패 (종료 코드 ${code})`);
       if (mode==='test') {
         const xml=await fs.readFile(await inside(cwd,'irem-test-results.xml'),'utf8');
         const result=new XMLParser({ignoreAttributes:false}).parse(xml)['test-run'];
         if (!result || result['@_result']!=='Passed' || !(Number(result['@_total'])>=1)) throw new Error('테스트 통과를 확인하지 못했습니다. 결과 XML 및 테스트 어셈블리를 확인하세요.');
         emit({kind:'log',text:`테스트 ${result['@_total']}개 통과. ${resultPath}`});
       }
       finish();
     } catch(e) { finish(e); }
   });
 } catch(e) { finish(e); throw e; }
}
function registerIPC() {
 handle('game-coach',async()=>{await ensureLocal();await openGameCoach(settings.localModel||'qwen3.5:4b');});
 handle('queue-snapshot',()=>tasks.snapshot());
 handle('queue-add',async(prompt,preset,when,enable)=>{if(typeof enable!=='boolean')throw new Error('자동 실행 여부를 확인해 주세요.');return tasks.add(prompt,await project(),selectedCodex(settings,preset),when,enable);});
 handle('queue-enable',value=>{if(typeof value!=='boolean')throw new Error('실행 설정을 확인해 주세요.');return tasks.enable(value);});
 handle('queue-cancel',id=>tasks.cancel(id));handle('queue-reschedule',(id,when)=>tasks.reschedule(id,when));handle('queue-retry',id=>tasks.retry(id));handle('queue-check',()=>tasks.check(true));
 handle('queue-open',prompt=>{openSettings();emit({kind:'queue-opened',text:typeof prompt==='string'?prompt.slice(0,50000):''});});
 handle('update-status',()=>({...updates.state}));
 handle('update-configure',(url,automatic)=>{if(typeof url!=='string'||typeof automatic!=='boolean')throw new Error('업데이트 설정을 확인해 주세요.');return updates.configure(url,automatic);});
 handle('update-check',()=>updates.check());
 handle('update-import',async()=>{const result=await dialog.showOpenDialog(control,{title:'공유받은 업데이트 정보 파일 선택',properties:['openFile'],filters:[{name:'Irem 업데이트 manifest',extensions:['json']}]});return result.canceled?{...updates.state}:updates.importFile(result.filePaths[0]);});
 handle('update-download',()=>updates.download());
 handle('update-cancel',()=>updates.cancel());
 handle('update-folder',async()=>{const file=await updates.readyFile();shell.showItemInFolder(file);});
 handle('update-install',async()=>{
  requireIdle();if(smoke)throw new Error('검증 실행에서는 설치 파일을 실행하지 않습니다.');const file=await updates.readyFile();
  const response=await dialog.showMessageBox(control,{type:'question',message:`${updates.state.version} 버전으로 업데이트할까요?`,detail:process.platform==='win32'?'설정과 대화를 백업하고 앱을 종료한 뒤 설치 마법사를 엽니다. 설치가 끝나면 이렘을 다시 실행해 주세요.':'설정과 대화를 백업하고 DMG를 엽니다. 이렘을 종료한 뒤 새 앱을 응용 프로그램 폴더에 드래그해 주세요.',buttons:['취소','업데이트 설치'],defaultId:0,cancelId:0});if(response.response!==1)return;
  requireIdle();preparingUpdate=true;try{await chat.webContents.executeJavaScript('window.iremFlush?.()');await workspace.store.flush();await tasks.flush();
  const backup=path.join(app.getPath('userData'),'update-backups',`${app.getVersion()}-${Date.now()}`);await fs.mkdir(backup,{recursive:true});
  for(const relative of ['settings.json','task-queue-v1.bin',path.join('data','workspace-v1.bin')]){const source=path.join(app.getPath('userData'),relative);try{await fs.copyFile(source,path.join(backup,path.basename(relative)));}catch(e){if((e as NodeJS.ErrnoException).code!=='ENOENT')throw e;}}
  const verified=await updates.readyFile();const error=await shell.openPath(verified);if(error)throw new Error('설치 파일을 열지 못했어요: '+error);if(process.platform==='win32')app.quit();}finally{preparingUpdate=false;}
 });
 handle('github-show',()=>openGitHub(),true);
 handle('gh-health',()=>githubService.health(app.getPath('userData')));
 handle('gh-login',()=>githubJob(()=>githubService.login(app.getPath('userData'))));
 handle('gh-cancel',()=>{if(githubBusy)githubService.cancel();});
 handle('gh-repos',page=>githubService.repos(page,app.getPath('userData')));
 handle('gh-status',async()=>githubService.status(await project()));
 handle('gh-connect',()=>githubJob(async()=>{const result=await dialog.showOpenDialog(github,{title:'로컬 Git 저장소의 최상위 폴더 선택',properties:['openDirectory'],defaultPath:settings.project||app.getPath('documents')});if(!result.canceled&&result.filePaths[0])await connectGitProject(result.filePaths[0]);}));
 handle('gh-use',repo=>githubJob(async()=>{const full=repoName(repo),known=settings.githubProjects?.find(p=>p.repo===full);if(!known)throw new Error('이 저장소는 아직 로컬에 연결되지 않았어요. 클론하거나 로컬 폴더 연결을 눌러 주세요.');await connectGitProject(known.path,full);}));
 handle('gh-clone',repo=>githubJob(async()=>{const full=repoName(repo);const result=await dialog.showOpenDialog(github,{title:`${full}을 클론할 상위 폴더 선택`,properties:['openDirectory','createDirectory']});if(!result.canceled&&result.filePaths[0])await connectGitProject(await githubService.clone(full,result.filePaths[0]),full);}));
 handle('gh-init',()=>githubJob(async()=>githubService.init(await project())));
 handle('gh-commit',(message,files)=>githubJob(async()=>githubService.commit(await project(),message,files)));
 handle('gh-diff',async file=>githubService.diff(await project(),file));
 for(const action of ['push','pull','fetch'] as const)handle('gh-'+action,()=>githubJob(async()=>githubService.sync(await project(),action)));
 handle('gh-branch',(branch,create)=>githubJob(async()=>{if(typeof create!=='boolean')throw new Error('브랜치 작업을 확인해 주세요.');await githubService.switchBranch(await project(),branch,create);}));
 handle('gh-identity',(name,email)=>githubJob(async()=>githubService.identity(await project(),name,email)));
 handle('gh-create',(name,description,visibility)=>githubJob(()=>githubService.create(name,description,visibility,app.getPath('userData'))));
 handle('gh-edit',(input:RepoEdit)=>githubJob(async()=>{if(!input||typeof input!=='object')throw new Error('저장소 설정을 확인해 주세요.');const full=repoName(input.repo);if(input.archived!==undefined){const confirm=await dialog.showMessageBox(github,{type:'question',message:input.archived?'이 저장소를 보관할까요?':'이 저장소의 보관을 해제할까요?',detail:full,buttons:['취소','계속'],defaultId:0,cancelId:0});if(confirm.response!==1)return false;}if(input.name!==undefined){await githubService.rename(full,input.name,app.getPath('userData'));const renamed=full.split('/')[0]+'/'+input.name;const next={...settings,githubProjects:(settings.githubProjects||[]).map(p=>p.repo===full?{...p,repo:renamed}:p)};await save(next);settings=next;emit({kind:'settings',settings});}else await githubService.edit(input,app.getPath('userData'));return true;}));
 handle('gh-link',repo=>githubJob(async()=>{const full=repoName(repo);await githubService.link(await project(),full);await connectGitProject(settings.project,full);}));
 handle('gh-open',async repo=>{await shell.openExternal('https://github.com/'+repoName(repo));});
 ipcMain.on('irem:preload-ready',(event,flags)=>{try{validSender(event,true);rendererSecurity.set(event.sender.id,flags);}catch{/* unknown frame */}});
 handle('snapshot',()=>({settings,status,busy,companion,speech:speech.text,speechChannel:speech.channel,chatExpanded}),true);
 handle('chat-expanded',(expanded)=>{if(typeof expanded!=='boolean')throw new Error('잘못된 채팅 표시 방식');chatExpanded=expanded;positionChat();emit({kind:'chat-expanded',expanded});});
 handle('codex-approval',async(mode)=>{requireIdle();codexProjectPolicy(mode,settings.project);if(mode!=='auto'&&mode!=='ask')throw new Error('잘못된 Codex 승인 방식입니다.');const next={...settings,codexApproval:mode as 'auto'|'ask'};await save(next);settings=next;threadId='';emit({kind:'settings',settings});return settings;});
 handle('codex-models',()=>codexModels(true));
 handle('codex-presets',async value=>{requireIdle();const presets=validateCodexPresets(value);const next={...settings,codexPresets:presets};await save(next);settings=next;emit({kind:'settings',settings});return settings;});
 handle('codex-preset',async id=>{requireIdle();selectedCodex(settings,id);const next={...settings,codexPreset:id};await save(next);settings=next;emit({kind:'settings',settings});return settings;});
 handle('local-presets',async value=>{requireIdle();const presets=validateLocalPresets(value);const next={...settings,localPresets:presets,localModel:presets.find(p=>p.id===(settings.localPreset||'normal'))!.model};await save(next);settings=next;emit({kind:'settings',settings});return settings;});
 handle('local-preset',async id=>{requireIdle();const preset=selectedLocal(settings,id);const next={...settings,localPreset:id,localModel:preset.model};await save(next);settings=next;emit({kind:'settings',settings});return settings;});
 handle('local-resources',async()=>{await ensureLocal();return local.resources();});
 handle('ollama-status',()=>inspectOllama(()=>local.models()));
 handle('ollama-install',async()=>{await shell.openExternal(ollamaDownload());});
 handle('ollama-connect',async()=>{requireIdle();await ensureLocal();return inspectOllama(()=>local.models());});
 handle('local-unload',async model=>{requireIdle();const name=model||selectedLocal(settings).model;if(typeof name!=='string'||!(await local.models()).includes(name))throw new Error('설치된 모델을 선택해 주세요.');await local.unload(name);});
 handle('local-pull',async model=>{requireIdle();if(typeof model!=='string'||!/^[a-zA-Z0-9][\w./:-]{0,119}$/.test(model)||/cloud/i.test(model))throw new Error('올바른 로컬 모델 이름을 입력해 주세요.');await ensureLocal();requireIdle();activeJob='local';state('working',true);try{await local.pull(model,text=>emit({kind:'progress',text,channel:'local'}));finish();}catch(e){finish((e as Error).name==='AbortError'?'다운로드를 중단했어요.':String(e));throw e;}});
 handle('web-status',searchStatus);
 handle('web-configure',async(enabled,key)=>{requireIdle();if(typeof enabled!=='boolean'||(key!==undefined&&(typeof key!=='string'||key.length>512||/[\r\n]/.test(key))))throw new Error('인터넷 검색 설정을 확인해 주세요.');
   if(typeof key==='string'&&key.trim()){if(!safeStorage.isEncryptionAvailable())throw new Error('OS 암호화 저장소를 사용할 수 없어요. 검색 키는 저장하지 않았어요.');const directory=path.join(app.getPath('userData'),'secrets');await fs.mkdir(directory,{recursive:true});await fs.writeFile(path.join(directory,'ollama-search.bin'),safeStorage.encryptString(key.trim()));searchKey=key.trim();}
   const next={...settings,localWebEnabled:enabled};await save(next);settings=next;emit({kind:'settings',settings});return searchStatus();});
 handle('web-clear',async()=>{requireIdle();await fs.rm(path.join(app.getPath('userData'),'secrets','ollama-search.bin'),{force:true});searchKey='';const next={...settings,localWebEnabled:false};await save(next);settings=next;emit({kind:'settings',settings});return searchStatus();});
 handle('open-link',async value=>{const url=publicWebURL(value);if(!url)throw new Error('공개 웹 페이지 주소만 열 수 있어요.');await shell.openExternal(url);});
 handle('act',act,true);
 handle('skin',setSkin,true);
 handle('local-models',async()=>{try{await ensureLocal();return await local.models();}catch{throw new Error('Ollama에 연결하지 못했어요. Ollama를 실행한 뒤 다시 확인해 주실래요?');}});
 handle('local-model',async(model)=>{
   requireIdle();if(typeof model!=='string'||!(await local.models()).includes(model))throw new Error('설치된 로컬 모델을 선택해 주세요.');
   const presets=(settings.localPresets||normalizeAISettings({}).localPresets!).map(p=>p.id===(settings.localPreset||'normal')?{...p,model}:p);const next={...settings,localModel:model,localPresets:presets};await save(next);settings=next;emit({kind:'settings',settings});return settings;
 });
 handle('local-reset',async()=>{requireIdle();local.clear();await workspace.store.clearLocal();threadId='';reloadWorkspace();});
 handle('local-chat',async(prompt,presetId,withSearch=false)=>{
   if(trySkinCommand(prompt))return;
   if(typeof prompt==='string'&&isRepoCommand(prompt)){openGitHub();return;}
   if(typeof prompt!=='string'||!prompt.trim()||prompt.length>8000)throw new Error('이야기는 1~8,000자로 보내 주세요.');
   if(/^[qwer]$/i.test(prompt.trim())){act(prompt.trim().toLowerCase());return;}
   let preset=selectedLocal(settings,presetId||settings.localPreset);if(typeof withSearch!=='boolean')throw new Error('검색 설정을 확인해 주세요.');
   const explicitSearch=/^\/검색\s+/.test(prompt.trim());const query=prompt.trim().replace(/^\/검색\s+/,'');
   if((withSearch||explicitSearch)&&!settings.localWebEnabled)throw new Error('고급 설정에서 인터넷 검색을 먼저 허용해 주세요.');
   requireIdle();activeJob='local';state('thinking',true);const epoch=++jobEpoch;
   const itemId=`local-${Date.now()}`;
   try{await ensureLocal();if(epoch!==jobEpoch)return;const installed=await local.models();const f=normalizeFeatures(settings.features);if(f.memorySaver){const resources=await local.resources();let processes:string[]=[];try{if(resources.freeBytes>=f.memoryThresholdGiB*1024**3&&f.saverProcesses.trim()){const list=await capture(process.platform==='win32'?'tasklist':'/bin/ps',process.platform==='win32'?['/FO','CSV','/NH']:['-A','-o','comm='],app.getPath('userData'));processes=parseProcesses(list);}}catch{}const policy=memoryPolicy(settings,preset,resources.freeBytes,processes,installed);preset=policy.preset;if(policy.reason)emit({kind:'runtime',text:policy.reason,channel:'local'});}if(!installed.includes(preset.model))throw new Error(`${preset.model}은 아직 설치되지 않았어요. 더보기의 Ollama 프리셋에서 모델 받기를 눌러 주세요.`);let reference=normalizeFeatures(settings.features).knowledge?workspace.store.reference(query):'';let sources:{title:string;url:string}[]|undefined;
     if(withSearch||explicitSearch){emit({kind:'progress',text:'인터넷에서 관련 자료를 찾고 있어요.',channel:'local'});const results=await search.search(query,(await readSearchKey())||'');reference=webReference(results,preset.contextTokens>=8192?1000:350)+reference;sources=results.map(({title,url})=>({title,url}));}
     if(epoch!==jobEpoch)return;const text=await local.send(query,preset.model,delta=>emit({kind:'delta',text:delta,itemId,channel:'local'}),{skin:companion.skin,form:companion.form},{preset,reference,history:workspace.store.history(),onStatus:text=>emit({kind:'progress',text,channel:'local'})});if(epoch!==jobEpoch)return;emit({kind:'assistant',text,itemId,channel:'local',sources});await finish();}
   catch(e){if(epoch!==jobEpoch)return;const text=(e as Error).name==='AbortError'?'잠깐 쉬어 갈게요. 다시 이야기해 주세요.':String(e).includes('fetch failed')?'Ollama를 먼저 켜 주실래요? 설정에서 로컬 모델 연결을 확인할 수 있어요.':String(e);await finish(text);throw new Error(text);}
 });
 handle('choose',choose);
 handle('check',async()=>capture(await validExecutable(settings.codex || findCodex(),'codex'),['--version'],app.getPath('userData'),authHome()));
 handle('login',async()=>{
   requireIdle(); const result=await (await getCodex()).request('account/login/start',{type:'chatgpt'});
   const url=new URL(result.authUrl);
   if (url.protocol!=='https:' || url.hostname!=='auth.openai.com') throw new Error('허용되지 않은 로그인 URL');
   await shell.openExternal(url.href); return '브라우저에서 로그인을 완료하세요.';
 });
 handle('logout',async()=>{ requireIdle(); await (await getCodex()).request('account/logout'); codex?.stop(); codex=undefined; threadId='';catalog=undefined; });
 handle('usage',usage); handle('send',(prompt,preset)=>send(prompt,preset)); handle('diff',gitDiff); handle('unity',unity);
 handle('approve',(id,accept)=>{ if(typeof id!=='string'||typeof accept!=='boolean') throw new Error('잘못된 승인'); codex?.approve(id,accept); });
 handle('cancel',()=>{
   if(githubBusy){githubService.cancel();return;}
   if(activeJob==='local'){++jobEpoch;search.cancel();local.cancel();void finish('사용자가 대화를 중단했습니다.');return;}
   ++jobEpoch;
   if (unityChild) { stopTree(unityChild); unityChild=undefined; }
   codex?.stop(); codex=undefined; threadId=''; finish('사용자가 작업을 중단했습니다.');
 });
 handle('show',()=>openChat(),true); handle('hide',()=>chat.hide());
 handle('settings',()=>openSettings(),true);
 handle('quit',()=>app.quit(),true);
 ipcMain.on('irem:pet-interactive',(event,value)=>{
   try{validSender(event,true);if(event.sender!==pet.webContents||typeof value!=='boolean')return;}catch{return;}
   if(!drag)setPetInteractive(value);
 });
 ipcMain.on('irem:drag',(event,phase)=>{
   try { validSender(event,true); if(event.sender!==pet.webContents) return; }
   catch { return; }
   if(phase==='start'){stopDrag();setPetInteractive(true);const bounds=pet.getBounds();drag={cursor:screen.getCursorScreenPoint(),origin:{x:bounds.x,y:bounds.y},active:false};}
   else if(phase==='end')stopDrag();
   else if(phase==='move'&&drag&&!drag.active){drag.active=true;updateDrag();dragTimer=setInterval(()=>updateDrag(),16);}
 });
}
function stopDrag(){if(dragTimer)clearInterval(dragTimer);dragTimer=undefined;drag=undefined;}
function updateDrag(cursor=screen.getCursorScreenPoint()){
 if(!drag?.active)return;
 const bounds=pet.getBounds();
 const point=dragPosition(drag.origin,drag.cursor,cursor);
 if(point.x!==bounds.x||point.y!==bounds.y){pet.setPosition(point.x,point.y);positionChat();}
}
function positionChat() {
 if(!pet||!chat)return;
 const p=pet.getBounds();const area=screen.getDisplayMatching(p).workArea;const {side,...bounds}=chatLayout(p,area,chatExpanded);
 const old=chat.getBounds();if(Object.keys(bounds).some(key=>bounds[key as keyof typeof bounds]!==old[key as keyof typeof old]))chat.setBounds(bounds);
}
function openChat(expanded=false) { chatExpanded=expanded;chat.restore();positionChat();chat.show();chat.focus();emit({kind:'chat-opened',expanded}); }
function openSettings() { control.restore();control.show();control.focus(); }
function openGitHub(){github.restore();github.show();github.focus();}
async function makeWindow(role:'pet'|'chat'|'settings'|'github') {
 const isPet=role==='pet';const isControl=role==='settings'||role==='github'; const area=screen.getPrimaryDisplay().workArea;
 const win=new BrowserWindow({width:isPet?280:isControl?850:420,height:isPet?340:isControl?850:64,minWidth:isControl?640:undefined,minHeight:isControl?600:undefined,
   ...(isPet?{x:area.x+area.width-300,y:area.y+area.height-360}:{}),
   title:appDisplayName+(role==='github'?' · GitHub 관리':isControl?' · 설정':''),frame:isControl,transparent:!isControl,backgroundColor:isControl?'#fff9ed':'#00000000',alwaysOnTop:!isControl,
   resizable:isControl,skipTaskbar:!isControl,show:false,icon:path.join(app.getAppPath(),'dist/assets/app-icon.png'),
   webPreferences:{preload:path.join(__dirname,'preload.cjs'),contextIsolation:true,nodeIntegration:false,sandbox:true,webSecurity:true,backgroundThrottling:!isPet,additionalArguments:[`--irem-${role}`]}});
 if (isPet) pet=win; else if(role==='github')github=win;else if(isControl) control=win; else chat=win;
 if(isPet){setPetInteractive(false);win.on('move',()=>positionChat());}
 if(role==='chat')win.on('blur',()=>{if(!quitting&&!win.isDestroyed())win.hide();});
 win.webContents.setWindowOpenHandler(()=>({action:'deny'}));
 win.on('page-title-updated',event=>event.preventDefault());
 win.webContents.on('will-navigate',event=>event.preventDefault());
 win.webContents.on('will-attach-webview',event=>event.preventDefault());
 win.webContents.on('render-process-gone',(_,details)=>{ if(!quitting) { console.error(`${role} renderer exited: ${details.reason}`); if(!smoke) dialog.showErrorBox('Irem 렌더러 오류',`${role}: ${details.reason}. 앱을 다시 실행하세요.`); } });
 win.on('close',event=>{if(!quitting){event.preventDefault();win.hide();}});
 const ready=new Promise<void>(resolve=>win.once('ready-to-show',()=>{if(isPet)win.show();resolve();}));
 if(app.isPackaged || !process.env.IREM_DEV) await win.loadFile(htmlPath);
 else await win.loadURL(devURL);
 await ready;
 return win;
}
async function runLiveCodexSmoke(){
 const results:any[]=[];
 const pause=()=>new Promise(resolve=>setTimeout(resolve,100));
 const js=(code:string)=>chat.webContents.executeJavaScript(code);
 const cwd=await fs.realpath(await fs.mkdtemp(path.join(smokeRoot,'live-project-')));
 const savedBinary=process.env.IREM_LIVE_CODEX_BINARY||findCodex();
 settings={...settings,project:cwd,codex:await validExecutable(savedBinary,'codex'),codexApproval:'auto',...normalizeAISettings({})};
 await save(settings);emit({kind:'settings',settings});openChat(true);await pause();await pause();
 const client=await getCodex();const account=await client.request('account/read',{refreshToken:false});
 if(!account.account)throw new Error('Live verification requires the existing Irem login');
 const models=await codexModels(true);results.push({authenticated:true,models:models.map(m=>m.id)});
 await js(`[...document.querySelectorAll('.mode-tabs button')].find(b=>b.textContent.includes('프로젝트 작업')).click()`);await pause();
 async function submit(id:string,prompt:string){
  const before=liveCodexEvents.length;
  await js(`(()=>{const s=document.querySelector('[aria-label="현재 AI 프리셋"]');Object.getOwnPropertyDescriptor(HTMLSelectElement.prototype,'value').set.call(s,${JSON.stringify(id==='normal'?'task':'task:'+id)});s.dispatchEvent(new Event('change',{bubbles:true}));})()`);await pause();await pause();
  await js(`(()=>{const t=document.querySelector('[aria-label="이렘에게 보낼 메시지"]');Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype,'value').set.call(t,${JSON.stringify(prompt)});t.dispatchEvent(new Event('input',{bubbles:true}));})()`);await pause();
  await js(`document.querySelector('[aria-label="메시지 전송"]').click()`);
  const deadline=Date.now()+150000;
  while(Date.now()<deadline&&!liveCodexEvents.slice(before).some(e=>e.kind==='error'||e.kind==='done'))await pause();
  const events=liveCodexEvents.slice(before),error=events.find(e=>e.kind==='error');
  if(error)throw new Error('Live '+id+' failed: '+error.text);
  if(!events.some(e=>e.kind==='done'))throw new Error('Live '+id+' timed out');
  await pause();await js('window.iremFlush?.()');
  const messages=await js(`document.querySelector('.messages').textContent`);
  if(!messages.includes(prompt.slice(0,25)))throw new Error('Submitted message missing from real chat');
  await fs.writeFile(path.join(smokeRoot,'.smoke-live-events.json'),JSON.stringify(liveCodexEvents,null,2));
  const answer=events.filter(e=>e.kind==='assistant').map(e=>e.text).join('\n');console.log(JSON.stringify({preset:id,answer}));return answer;
 }
 await submit('normal','Release verification in this empty fixture project only. Create calculator.cjs exporting add(a,b) as a+b. Use your file editing tool. Read it back and reply IREM_CREATE_OK. Do not access any parent files or install packages.');
 if(createRequire(path.join(cwd,'check.cjs'))('./calculator.cjs').add(2,3)!==5)throw new Error('Created calculator failed execution');
 const originalThread=threadId;results.push({preset:'normal',createdAndExecuted:true,answerInUI:true});
 if(quickLiveCodexSmoke){
  results.push({quickMode:true,inferenceTurns:1,skipped:'additional model, resume and cancel calls'});
  await fs.writeFile(path.join(smokeRoot,'.smoke-live-chat.png'),(await chat.webContents.capturePage()).toPNG());
  await fs.writeFile(path.join(smokeRoot,'.smoke-result.json'),JSON.stringify({ok:true,live:true,quick:true,version:app.getVersion(),results},null,2));
  app.quit();return;
 }
 await submit('hard','Continue the previous task in this same fixture. Extend calculator.cjs to also export multiply(a,b). Create verify.cjs using node:assert/strict to test add(2,3)===5 and multiply(4,6)===24. Run node verify.cjs using your shell tool, then reply IREM_TEST_OK. Do not install anything.');
 const fixtureRequire=createRequire(path.join(cwd,'check.cjs'));
 delete fixtureRequire.cache[fixtureRequire.resolve('./calculator.cjs')];fixtureRequire('./verify.cjs');
 const executed=liveCodexEvents.filter(e=>e.kind==='log').some(e=>{try{const item=JSON.parse(e.text||'');return item.type==='commandExecution'&&item.status==='completed'&&item.exitCode===0&&item.command.includes('verify.cjs');}catch{return false;}});
 if(!executed)throw new Error('The model did not actually execute the generated test successfully');
 if(threadId!==originalThread)throw new Error('Changing preset unexpectedly lost the conversation');
 results.push({preset:'hard',modifiedAndTested:true,sameConversation:true});
 const answer=await submit('easy','Without tools, name the JavaScript module and both exported functions that we just created. Include IREM_FOLLOWUP_OK.');
 if(!/calculator/.test(answer)||!answer.includes('add')||!answer.includes('multiply'))throw new Error('Follow-up context was lost');
 results.push({preset:'easy',followupContext:true});
 codex?.stop();codex=undefined;threadId='';
 const resumed=await submit('normal','Without tools, recall the two exported functions from our previous work. Include IREM_RESUME_OK.');
 if(threadId!==originalThread||!resumed.includes('add')||!resumed.includes('multiply'))throw new Error('Persistent Codex resume failed');
 results.push({reconnect:true,persistedThreadResumed:true});
 await js(`(()=>{const t=document.querySelector('[aria-label="이렘에게 보낼 메시지"]');Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype,'value').set.call(t,'Use the shell tool to wait 20 seconds, then reply IREM_WAIT_DONE. Do not write files.');t.dispatchEvent(new Event('input',{bubbles:true}));})()`);await pause();
 await js(`document.querySelector('[aria-label="메시지 전송"]').click()`);
 for(let i=0;i<100&&!busy;i++)await pause();if(!busy)throw new Error('Cancellation fixture did not start');await pause();
 await js(`document.querySelector('[aria-label="작업 중단"]').click()`);
 for(let i=0;i<100&&busy;i++)await pause();if(busy)throw new Error('Cancel button left the app busy');
 const afterCancel=await submit('easy','Reply with IREM_AFTER_CANCEL_OK. Do not call tools.');
 if(!afterCancel.includes('IREM_AFTER_CANCEL_OK'))throw new Error('Request after cancellation failed');
 results.push({cancelButton:true,nextRequestAfterCancel:true});
 await fs.writeFile(path.join(smokeRoot,'.smoke-live-chat.png'),(await chat.webContents.capturePage()).toPNG());
 await fs.writeFile(path.join(smokeRoot,'.smoke-result.json'),JSON.stringify({ok:true,live:true,version:app.getVersion(),results},null,2));
 app.quit();
}
async function runWorkspaceSmoke(){
 const results:any[]=[];const wait=()=>new Promise(resolve=>setTimeout(resolve,120));const js=(code:string)=>chat.webContents.executeJavaScript(code);
 const oldDialog=dialog.showMessageBox,oldOpen=dialog.showOpenDialog;
 try{
  if(app.getName()!==legacyAppName||app.getPath('userData')!==stableUserData)throw new Error('Storage or Keychain identity changed');
  if([pet,chat,control,github].some(win=>!win.getTitle().startsWith(appDisplayName)))throw new Error('Display name missing from native windows');
  results.push({branding:'requested display name is used for native windows; original storage and encryption identity retained'});
  openSettings();await wait();
  await control.webContents.executeJavaScript(`[...document.querySelectorAll('nav button')].find(b=>b.textContent==='업데이트').click()`);await wait();
  const updateFixture=path.join(app.getPath('userData'),'update-fixture');await fs.mkdir(updateFixture,{recursive:true});const installer=Buffer.from('non-executable smoke fixture');const fixtureFile=process.platform==='darwin'?`Irem-Desktop-9.0.0-mac-${updates.state.arch}.dmg`:'Irem-Desktop-9.0.0-setup.exe';
  const fixtureManifest=path.join(updateFixture,'manifest.json');await fs.writeFile(path.join(updateFixture,fixtureFile),installer);await fs.writeFile(fixtureManifest,JSON.stringify({product:appDisplayName,version:'9.0.0',platform:process.platform,arch:updates.state.arch,notes:'업데이트 화면 검증 자료',artifacts:[{file:fixtureFile,bytes:installer.length,sha256:createHash('sha256').update(installer).digest('hex')}]}));
  dialog.showOpenDialog=(async()=>({canceled:false,filePaths:[fixtureManifest]})) as typeof dialog.showOpenDialog;
  await control.webContents.executeJavaScript(`[...document.querySelectorAll('.update-settings button')].find(b=>b.textContent==='공유받은 업데이트 파일 선택').click()`);await wait();await wait();
  await control.webContents.executeJavaScript(`[...document.querySelectorAll('.update-settings button')].find(b=>b.textContent==='설치 파일 받기·검증').click()`);for(let i=0;i<30&&updates.state.phase!=='ready';i++)await wait();await wait();
  if(updates.state.phase!=='ready'||!await control.webContents.executeJavaScript(`!![...document.querySelectorAll('.update-settings button')].find(b=>b.textContent==='업데이트 설치')`))throw new Error('Update center file verification or install button failed');
  await updates.readyFile();await fs.writeFile(path.join(smokeRoot,'.smoke-updates.png'),(await control.webContents.capturePage()).toPNG());
  let installBlocked=false;try{await control.webContents.executeJavaScript(`window.desktop.updates.install()`);}catch{installBlocked=true;}if(!installBlocked)throw new Error('Smoke fixture attempted installation');
  await updates.configure('',false);dialog.showOpenDialog=oldOpen;await control.webContents.executeJavaScript(`[...document.querySelectorAll('nav button')].find(b=>b.textContent==='편의 기능').click()`);control.hide();
  results.push({updates:'settings navigation, native manifest picker, matching installer copy and SHA-256, state progress and installation UI verified without launching an installer'});
  const now=Date.now();await workspace.store.import({schemaVersion:1,activeRoom:'default',rooms:[{id:'default',name:'기본 대화',project:'',createdAt:now,updatedAt:now,generation:1}],messages:{default:[]},projects:[],documents:[]});
  const root=path.join(app.getPath('userData'),'project-'+now);await fs.mkdir(root,{recursive:true});await fs.writeFile(path.join(root,'example.txt'),'before the job');
  let queueQuota=0;const calls:{method:string;params:any}[]=[];codex={start:async()=>{},stop:()=>{},request:async(method:string,params:any)=>{calls.push({method,params});if(method==='account/rateLimits/read')return {rateLimits:{primary:{usedPercent:100-queueQuota,windowDurationMins:300,resetsAt:Math.floor(Date.now()/1000)+3600}}};if(method==='thread/start'||method==='thread/resume')return {thread:{id:'workspace-fixture-thread'}};if(method==='turn/start'){await fs.writeFile(path.join(root,'example.txt'),'after the job');return {turn:{id:'workspace-fixture-turn'}};}return {};}} as unknown as CodexClient;
  const localCalls:{prompt:string;model:string;options:any}[]=[];
  local.models=async()=>['qwen3.5:4b','qwen3.5:2b'];local.resources=async()=>({totalBytes:32*1024**3,freeBytes:1*1024**3,models:[]});
  local.send=async(prompt,model,delta,_context,options)=>{localCalls.push({prompt,model,options});delta('테스트 답변이에요.');return '테스트 답변이에요.';};
  settings={...settings,features:normalizeFeatures({memorySaver:true}),project:'',codexApproval:'auto'};await save(settings);emit({kind:'settings',settings});reloadWorkspace();await wait();
  openSettings();await wait();
  const switches=await control.webContents.executeJavaScript(`document.querySelectorAll('[role="switch"]').length`);if(switches!==8)throw new Error('Expected eight feature toggles');
  await fs.writeFile(path.join(smokeRoot,'.smoke-settings-features.png'),(await control.webContents.capturePage()).toPNG());control.hide();openChat(true);await wait();
  await js(`window.desktop.workspace.createRoom('게임 질문')`);await wait();
  await js(`(async()=>{const s=await window.desktop.workspace.snapshot();const r=s.rooms.find(r=>r.id===s.activeRoom);await window.desktop.workspace.saveMessages(r.id,r.generation,[{id:'fixture-user',role:'user',text:'기억할 질문',mode:'local',createdAt:Date.now()},{id:'fixture-answer',role:'assistant',text:'기억할 답변',mode:'local',createdAt:Date.now()}]);})()`);
  reloadWorkspace();await wait();
  if(!await js(`document.querySelector('.messages').textContent.includes('기억할 답변')`))throw new Error('Restored history is absent from chat');
  await js(`window.desktop.workspace.addNote('개발 자료','배경색은 연두색으로 정했습니다.')`);
  // Send through the real compact/expanded input and real IPC, with a model fixture.
  await js(`(()=>{const t=document.querySelector('[aria-label="이렘에게 보낼 메시지"]');Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype,'value').set.call(t,'배경색을 알려줘');t.dispatchEvent(new Event('input',{bubbles:true}));})()`);await wait();
  await js(`document.querySelector('[aria-label="메시지 전송"]').click()`);for(let i=0;i<250&&(!localCalls.length||busy);i++)await new Promise(resolve=>setTimeout(resolve,40));
  if(localCalls[0]?.model!=='qwen3.5:2b'||!localCalls[0]?.options.reference.includes('연두색')||localCalls[0]?.options.history[0]?.content!=='기억할 질문')throw new Error('Local integration fixture mismatch: '+JSON.stringify({call:localCalls[0],history:workspace.store.history(),messages:await js("document.querySelector('.messages').textContent")}));
  if(settings.localPreset==='easy')throw new Error('Automatic memory policy changed the saved selection');
  await js(`window.iremFlush()`);await wait();
  const encrypted=await fs.readFile(path.join(app.getPath('userData'),'data','workspace-v1.bin'));if(encrypted.includes(Buffer.from('기억할 질문')))throw new Error('History was saved in plaintext');
  const hits=await js(`window.desktop.workspace.search('기억할')`);if(hits.length!==2)throw new Error('History search missed restored rows');
  const retry=await js(`document.querySelectorAll('.retry-message button').length`);if(!retry)throw new Error('No model retry action');
  await js(`(()=>{const row=[...document.querySelectorAll('.retry-message')].at(-1);const s=row.querySelector('select');Object.getOwnPropertyDescriptor(HTMLSelectElement.prototype,'value').set.call(s,'local:normal');s.dispatchEvent(new Event('change',{bubbles:true}));})()`);await wait();
  await js(`[...document.querySelectorAll('.retry-message button')].at(-1).click()`);for(let i=0;i<250&&(localCalls.length<2||busy);i++)await new Promise(resolve=>setTimeout(resolve,40));if(localCalls.length!==2||localCalls[1].prompt!=='배경색을 알려줘')throw new Error('Retry did not resend the original question');
  await js(`window.iremFlush()`);
  await js(`window.desktop.workspace.createRoom('독립된 방')`);await wait();if(workspace.store.history().length)throw new Error('Room history leaked');
  const originalRoom=workspace.store.snapshot().rooms.find(r=>r.name==='게임 질문')!;await js(`window.desktop.workspace.selectRoom(${JSON.stringify(originalRoom.id)})`);await wait();if(!await js(`document.querySelector('.messages').textContent.includes('기억할 답변')`))throw new Error('Room switch did not restore messages');
  results.push({history:'encrypted recording, room restoration and isolated context, actual input send, search, selected preset retry, next-turn memory saver and note retrieval passed with model fixtures'});
  dialog.showOpenDialog=(async()=>({canceled:false,filePaths:[root]})) as typeof dialog.showOpenDialog;
  await js(`window.desktop.workspace.chooseProject()`);await wait();await js(`window.desktop.workspace.favoriteProject(${JSON.stringify(root)},true)`);
  if(!workspace.store.snapshot().projects[0]?.pinned)throw new Error('Favorite project was not saved');
  await send('작업 파일을 바꿔줘');await finish();const records=await workspace.checkpoints.list(root);if(records[0]?.files!==1)throw new Error('Actual Codex send failed to capture changes');
  const preview=await js(`window.desktop.workspace.previewChange(${JSON.stringify(records[0].id)},'example.txt')`);if(preview.before!=='before the job'||preview.after!=='after the job')throw new Error('Before/after preview mismatch');
  dialog.showMessageBox=(async()=>({response:1,checkboxChecked:false})) as typeof dialog.showMessageBox;
  await js(`window.desktop.workspace.restore(${JSON.stringify(records[0].id)},['example.txt'])`);if(await fs.readFile(path.join(root,'example.txt'),'utf8')!=='before the job')throw new Error('Selected restore failed');
  await send('같은 프로젝트에서 다음 작업');await finish();if(!calls.some(c=>c.method==='thread/resume'))throw new Error('Persisted Codex thread was not resumed');
  results.push({changes:'actual Codex job capture, preview, selected restore without Git reset, per-room thread resume and favorite project passed against a local project fixture'});
  const chosen=await workspace.store.snapshot();await workspace.store.flush();const recreated=await createWorkspace();if(recreated.store.snapshot().activeRoom!==chosen.activeRoom||!recreated.store.snapshot().documents.length)throw new Error('Fresh store failed to recover persisted state');
  const off=normalizeFeatures({...settings.features,knowledge:false});await js(`window.desktop.workspace.features(${JSON.stringify(off)})`);let blocked=false;try{await js(`window.desktop.workspace.document('missing')`);}catch{blocked=true;}if(!blocked)throw new Error('Disabled knowledge did not block access');
  const noteFile=path.join(root,'notes.md');await fs.writeFile(noteFile,'추가 자료의 안내입니다.');await js(`window.desktop.workspace.features(${JSON.stringify({...off,knowledge:true})})`);dialog.showOpenDialog=(async()=>({canceled:false,filePaths:[noteFile]})) as typeof dialog.showOpenDialog;await js(`window.desktop.workspace.importDocuments()`);if(!workspace.store.snapshot().documents.some(d=>d.fileName==='notes.md'))throw new Error('Text document import failed');
  await js(`window.desktop.workspace.clearHistory()`);await wait();await wait();if(workspace.store.snapshot().messages.length)throw new Error('Cleared history resurrected via autosave');
  openChat(true);await wait();await js(`document.querySelector('.workspace-panel').open=true;document.querySelector('.chat-content').scrollTop=0`);await wait();await fs.writeFile(path.join(smokeRoot,'.smoke-workspace.png'),(await chat.webContents.capturePage()).toPNG());
  results.push({persistence:'fresh encrypted store reopens saved rooms, notes and projects; disabled feature gates IPC; native text import works; clear rejects stale autosaves; no user data or model service modified'});
  const queuePrompt='예약 기능 확인 '+Date.now();await control.webContents.executeJavaScript(`window.desktop.tasks.open(${JSON.stringify(queuePrompt)})`);await wait();
  if(!await control.webContents.executeJavaScript(`document.querySelector('.task-queue-settings textarea').value===${JSON.stringify(queuePrompt)}&&[...document.querySelectorAll('nav button')].find(b=>b.textContent==='작업 예약').getAttribute('aria-current')==='page'`))throw new Error('Queue draft or settings navigation failed');
  await control.webContents.executeJavaScript(`document.querySelector('.task-queue-settings form').requestSubmit()`);await wait();await wait();
  const queued=tasks.snapshot().tasks.find(t=>t.prompt===queuePrompt);if(!queued||queued.status!=='queued'||queued.project!==root)throw new Error('Queue form did not save selected project and prompt');
  const turnsBefore=calls.filter(c=>c.method==='turn/start').length;await control.webContents.executeJavaScript(`window.desktop.tasks.check()`);if(calls.filter(c=>c.method==='turn/start').length!==turnsBefore||tasks.snapshot().tasks.find(t=>t.id===queued.id)?.status!=='queued')throw new Error('Exhausted quota started a model job');
  queueQuota=30;await control.webContents.executeJavaScript(`window.desktop.tasks.check()`);if(!busy||calls.filter(c=>c.method==='turn/start').length!==turnsBefore+1||calls.filter(c=>c.method==='turn/start').at(-1)?.params.model!==assertCodexChoice(queued.preset,await codexModels()).model)throw new Error('Recovered quota did not run saved model exactly once');await finish();await wait();
  if(tasks.snapshot().tasks.find(t=>t.id===queued.id)?.status!=='completed'||!await js(`document.querySelector('.messages').textContent.includes(${JSON.stringify(queuePrompt)})`))throw new Error('Scheduled task completion or room history missing: '+JSON.stringify({queued:tasks.snapshot().tasks.find(t=>t.id===queued.id),room:workspace.store.room(),messages:workspace.store.snapshot().messages,rendered:await js(`document.querySelector('.messages').textContent`)}));
  if((await fs.readFile(path.join(app.getPath('userData'),'task-queue-v1.bin'))).includes(Buffer.from(queuePrompt)))throw new Error('Scheduled prompt saved in plaintext');
  await control.webContents.executeJavaScript(`window.desktop.tasks.enable(false)`);await wait();await fs.writeFile(path.join(smokeRoot,'.smoke-task-queue.png'),(await control.webContents.capturePage()).toPNG());
  results.push({taskQueue:'actual queue form and IPC preserve project/model, zero quota blocks model turn, recovered quota starts exactly one mocked turn, completion and scheduled-room history persist encrypted; no paid request'});
  await fs.writeFile(path.join(smokeRoot,'.smoke-result.json'),JSON.stringify({ok:true,results},null,2));
 }catch(e){await fs.writeFile(path.join(smokeRoot,'.smoke-result.json'),JSON.stringify({ok:false,error:String(e),results},null,2));process.exitCode=1;}
 finally{dialog.showMessageBox=oldDialog;dialog.showOpenDialog=oldOpen;app.quit();}
}
async function runSmoke() {
 if(workspaceSmoke){await runWorkspaceSmoke();return;}
 const results:any[]=[];
 if(chat.isVisible()||control.isVisible()||github.isVisible())throw new Error('시작 시 캐릭터만 표시되어야 합니다.');
 await pet.webContents.executeJavaScript(`new Promise((resolve,reject)=>{let attempts=0;const timer=setInterval(()=>{const c=document.querySelector('canvas');if(c&&c.getContext('2d').getImageData(0,0,c.width,c.height).data.some((v,i)=>i%4===3&&v>0)){clearInterval(timer);resolve(true)}else if(++attempts>80){clearInterval(timer);reject(new Error('스프라이트 로드 실패'))}},50)})`);
 const hitPoint=await pet.webContents.executeJavaScript(`(()=>{const c=document.querySelector('canvas'),r=c.getBoundingClientRect(),ctx=c.getContext('2d');for(let y=160;y<c.height-30;y+=8)for(let x=110;x<290;x+=8)if(ctx.getImageData(x-10,y-10,20,20).data.every((v,i)=>i%4!==3||v>220))return {x:r.left+x*r.width/c.width,y:r.top+y*r.height/c.height};throw new Error('No stable opaque character point');})()`);
 await pet.webContents.executeJavaScript(`(()=>{const root=document.querySelector('.pet-root');for(const type of ['pointerdown','pointerup'])root.dispatchEvent(new PointerEvent(type,{bubbles:true,button:0,clientX:1,clientY:330}));root.dispatchEvent(new MouseEvent('contextmenu',{bubbles:true,cancelable:true,button:2,clientX:1,clientY:330}));window.dispatchEvent(new MouseEvent('mousemove',{clientX:1,clientY:330}));})()`);
 await new Promise(resolve=>setTimeout(resolve,80));if(chat.isVisible()||control.isVisible()||petInteractive)throw new Error('Transparent pet space captured clicks');
 pet.webContents.sendInputEvent({type:'mouseMove',x:Math.round(hitPoint.x),y:Math.round(hitPoint.y)});await new Promise(resolve=>setTimeout(resolve,80));if(!petInteractive)throw new Error('Opaque pet pixels are not interactive');
 pet.webContents.sendInputEvent({type:'mouseMove',x:45,y:200});await new Promise(resolve=>setTimeout(resolve,80));if(petInteractive)throw new Error('Transparent canvas pixels captured clicks');
 results.push({hitTest:'transparent root, label and canvas pass through; opaque sprite pixels remain interactive; effects do not expand hit mask'});
 const contextHandled=await pet.webContents.executeJavaScript(`(async()=>{const canceled=!document.querySelector('.pet-root').dispatchEvent(new MouseEvent('contextmenu',{bubbles:true,cancelable:true,button:2,clientX:${hitPoint.x},clientY:${hitPoint.y}}));await window.desktop.snapshot();return canceled})()`);
 for(let attempt=0;attempt<30&&!control.isVisible();attempt++)await new Promise(resolve=>setTimeout(resolve,100));
 if(!contextHandled||!control.isVisible()||chat.isVisible())throw new Error(`우클릭 실패. 이벤트=${contextHandled}, 설정=${control.isVisible()}, 채팅=${chat.isVisible()}`);
 control.hide();
 await pet.webContents.executeJavaScript(`(async()=>{document.querySelector('canvas').dispatchEvent(new KeyboardEvent('keydown',{key:'Enter',bubbles:true,cancelable:true}));await window.desktop.snapshot()})()`);
 if(!chat.isVisible()||control.isVisible())throw new Error('왼쪽 클릭 채팅 분리 실패');
 const editable=await chat.webContents.executeJavaScript(`(()=>{window.smokeInput=value=>{const t=document.querySelector('[aria-label="이렘에게 보낼 메시지"]');const prototype=t.tagName==='INPUT'?HTMLInputElement.prototype:HTMLTextAreaElement.prototype;Object.getOwnPropertyDescriptor(prototype,'value').set.call(t,value);t.dispatchEvent(new Event('input',{bubbles:true}));return t;};const t=window.smokeInput('이렘, 테스트 메시지');t.focus();return t.value==='이렘, 테스트 메시지'&&document.activeElement===t&&!!document.querySelector('.quick-chat')&&!document.querySelector('.thought-window')})()`);
 if(!editable)throw new Error('채팅 입력 실패');
 for(const expanded of [false,true]){
   openChat(expanded);await new Promise(resolve=>setTimeout(resolve,100));
   openSettings();
   for(let attempt=0;attempt<20&&chat.isVisible();attempt++)await new Promise(resolve=>setTimeout(resolve,25));
   if(chat.isVisible())throw new Error('채팅창 밖으로 포커스 이동 시 자동 숨기기 실패');
   control.hide();openChat(expanded);await new Promise(resolve=>setTimeout(resolve,70));
   const draft=await chat.webContents.executeJavaScript(`document.querySelector('[aria-label="이렘에게 보낼 메시지"]').value`);
   if(!chat.isVisible()||draft!=='이렘, 테스트 메시지')throw new Error('자동 숨김 후 다시 열기 또는 작성 중 입력 보존 실패');
 }
 openChat(false);await new Promise(resolve=>setTimeout(resolve,70));
 results.push({dismiss:'compact and expanded chat hide on native focus loss; reopening preserves the unsent draft'});
 const policySettings={...settings},policyClient=codex,policyThread=threadId,policyDialog=dialog.showMessageBox;
 const policyCalls:{method:string;params:any}[]=[];let policyDialogs=0;
 try{
   settings={...settings,project:smokeRoot};
   codex={start:async()=>{},stop:()=>{},request:async(method:string,params:any)=>{policyCalls.push({method,params});return method==='thread/start'?{thread:{id:'policy-thread'}}:method==='turn/start'?{turn:{id:'policy-turn'}}:{};}} as unknown as CodexClient;
   dialog.showMessageBox=(async()=>{policyDialogs++;return {response:1,checkboxChecked:false};}) as typeof dialog.showMessageBox;
   await control.webContents.executeJavaScript(`window.desktop.setCodexApproval('auto')`);
   await send('자동 실행 정책 테스트');
   const automatic=policyCalls.filter(p=>p.method==='thread/start'||p.method==='turn/start');
   if(policyDialogs!==0||automatic.length!==2||automatic.some(p=>p.params.approvalPolicy!=='never')||automatic[0].params.sandbox!=='workspace-write'||automatic[1].params.sandboxPolicy.networkAccess!==false||automatic[1].params.sandboxPolicy.writableRoots[0]!==await fs.realpath(smokeRoot))throw new Error('승인 없는 실행 경로 또는 프로젝트 경계 검증 실패');
   const normalChoice=assertCodexChoice(selectedCodex(settings,'normal'),await codexModels());
   if(automatic[0].params.model!==normalChoice.model||automatic[1].params.model!==normalChoice.model||automatic[1].params.effort!==normalChoice.effort)throw new Error('Selected default preset model/effort was not passed to the actual turn');
   await finish();
   for(const id of ['hard','easy'] as const){await send('프리셋 모델 전달 테스트',id);const last=policyCalls.filter(p=>p.method==='turn/start').at(-1)!;const expected=selectedCodex(settings,id);if(last.params.model!==assertCodexChoice(expected,await codexModels()).model||last.params.effort!==expected.effort)throw new Error('Selected Codex preset was not applied');await finish();}
   openChat(true);await new Promise(resolve=>setTimeout(resolve,100));
   await chat.webContents.executeJavaScript(`(()=>{document.querySelector('.ai-settings').open=true;window.smokeField=(label,value)=>{const field=document.querySelector('[aria-label="'+label+'"]');const prototype=field.tagName==='SELECT'?HTMLSelectElement.prototype:HTMLInputElement.prototype;Object.getOwnPropertyDescriptor(prototype,'value').set.call(field,value);field.dispatchEvent(new Event(field.tagName==='SELECT'?'change':'input',{bubbles:true}));};})()`);await new Promise(resolve=>setTimeout(resolve,100));
   const nativeModels=await chat.webContents.executeJavaScript(`(()=>{const fields=[...document.querySelectorAll('.codex-model-select')],buttons=[...document.querySelectorAll('.custom-model-button')],expected=${JSON.stringify(codexModelSuggestions.map(model=>model.id))};return fields.length===3&&buttons.length===3&&fields.every(s=>s.tagName==='SELECT'&&[...s.options].some(o=>o.value==='auto')&&[...s.options].some(o=>o.value==='smoke-codex-default')&&expected.every(id=>[...s.options].some(o=>o.value===id)));})()`);if(!nativeModels)throw new Error('Account/supported model dropdowns or custom selection buttons are missing');
   await chat.webContents.executeJavaScript(`document.querySelector('[aria-label="Codex hard 모델 ID 직접 입력 열기"]').click()`);await new Promise(resolve=>setTimeout(resolve,60));
   const customEditor=await chat.webContents.executeJavaScript(`!!document.querySelector('[aria-label="Codex hard 모델 ID 직접 입력"]')`);if(!customEditor)throw new Error('Custom model ID editor did not open');
   await chat.webContents.executeJavaScript(`window.smokeField('Codex hard 모델 ID 직접 입력','custom/codex:explicit')`);await new Promise(resolve=>setTimeout(resolve,40));
   if(!await chat.webContents.executeJavaScript(`document.querySelector('[aria-label="Codex hard 모델 ID 직접 입력"]').value==='custom/codex:explicit'`))throw new Error('Custom model ID was not retained');
   await chat.webContents.executeJavaScript(`window.smokeField('Codex hard 이름','내 어려운 작업')`);await new Promise(resolve=>setTimeout(resolve,40));
   await chat.webContents.executeJavaScript(`document.querySelector('[aria-label="Codex hard 목록에서 모델 선택"]').click()`);await new Promise(resolve=>setTimeout(resolve,40));
   await chat.webContents.executeJavaScript(`window.smokeField('Codex hard 모델','smoke-codex-default')`);await new Promise(resolve=>setTimeout(resolve,40));
   await chat.webContents.executeJavaScript(`document.querySelector('[aria-label="Codex hard 프리셋 선택"]').click()`);
   for(let i=0;i<40&&(selectedCodex(settings,'hard').name!=='내 어려운 작업'||settings.codexPreset!=='hard');i++)await new Promise(resolve=>setTimeout(resolve,25));
   if(selectedCodex(settings,'hard').name!=='내 어려운 작업'||selectedCodex(settings,'hard').model!=='smoke-codex-default'||settings.codexPreset!=='hard')throw new Error('Codex preset editor did not save and select the requested model');
   await chat.webContents.executeJavaScript(`window.smokeField('Ollama normal 이름','내 이렘')`);await new Promise(resolve=>setTimeout(resolve,40));
   await chat.webContents.executeJavaScript(`window.smokeField('Ollama normal context','8192')`);await new Promise(resolve=>setTimeout(resolve,40));
   await chat.webContents.executeJavaScript(`document.querySelector('.save-local-presets').click()`);
   for(let i=0;i<40&&selectedLocal(settings,'normal').name!=='내 이렘';i++)await new Promise(resolve=>setTimeout(resolve,25));
   if(selectedLocal(settings,'normal').name!=='내 이렘'||selectedLocal(settings,'normal').contextTokens!==8192)throw new Error('Ollama preset editor did not save name/runtime settings');
   await chat.webContents.executeJavaScript(`document.querySelector('[aria-label="Codex hard 모델"]').scrollIntoView({block:'center',behavior:'instant'});true`);await new Promise(resolve=>setTimeout(resolve,80));
   await fs.writeFile(path.join(smokeRoot,'.smoke-ai-settings.png'),(await chat.webContents.capturePage()).toPNG());
   const composerVisible=await chat.webContents.executeJavaScript(`(()=>{const box=document.querySelector('.composer').getBoundingClientRect();return box.top>=0&&box.bottom<=innerHeight;})()`);if(!composerVisible)throw new Error('AI settings pushed the chat input outside the window');
   openChat(false);await new Promise(resolve=>setTimeout(resolve,100));
   const labels=await chat.webContents.executeJavaScript(`Array.from(document.querySelector('.quick-mode').options).map(option=>option.textContent)`);
   if(labels.length!==6||!labels.includes('내 어려운 작업')||!labels.includes('내 이렘'))throw new Error('Mini chat did not reflect all six renamed presets');
   await chat.webContents.executeJavaScript(`(()=>{const field=document.querySelector('.quick-mode');field.value='task:hard';field.dispatchEvent(new Event('change',{bubbles:true}));})()`);
   for(let i=0;i<40&&settings.codexPreset!=='hard';i++)await new Promise(resolve=>setTimeout(resolve,25));
   await send('저장한 프리셋 전달 테스트');const edited=policyCalls.filter(p=>p.method==='turn/start').at(-1)!;if(edited.params.model!=='smoke-codex-default'||edited.params.effort!=='high')throw new Error('Renamed/edited selected preset was not applied');await finish();
   const disk=normalizeAISettings(JSON.parse(await fs.readFile(settingsPath(),'utf8')));if(selectedCodex(disk as Settings).name!=='내 어려운 작업'||selectedLocal(disk as Settings).contextTokens!==8192)throw new Error('AI preset persistence failed');
   await control.webContents.executeJavaScript(`window.desktop.configureWebSearch(false)`);
   const webDenied=await chat.webContents.executeJavaScript(`window.desktop.localChat('새로운 정보를 검색해 줘','normal',true).then(()=>false,()=>true)`);if(!webDenied)throw new Error('Disabled internet search was not blocked');
   if(safeStorage.isEncryptionAvailable()){await control.webContents.executeJavaScript(`window.desktop.configureWebSearch(false,'smoke-only-search-key')`);const encrypted=await fs.readFile(path.join(app.getPath('userData'),'secrets','ollama-search.bin'));if(encrypted.includes(Buffer.from('smoke-only-search-key'))||JSON.stringify(settings).includes('smoke-only-search-key'))throw new Error('Search key was exposed in plaintext settings');await control.webContents.executeJavaScript(`window.desktop.clearWebSearchKey()`);}
   results.push({aiPresets:'account models plus all eight supported model candidates, explicit custom editor, and per-preset select button work; the exact model is saved and activated; mini labels update; persisted selection reaches subsequent turns; web disabled blocks requests; encrypted key never enters settings'});
   await finish();policyCalls.length=0;
   await control.webContents.executeJavaScript(`(()=>{const select=document.querySelector('[aria-label="Codex 승인 방식"]');select.value='ask';select.dispatchEvent(new Event('change',{bubbles:true}));})()`);
   for(let i=0;i<20&&settings.codexApproval!=='ask';i++)await new Promise(resolve=>setTimeout(resolve,25));
   if(settings.codexApproval!=='ask'||threadId||(JSON.parse(await fs.readFile(settingsPath(),'utf8'))).codexApproval!=='ask')throw new Error('승인 방식 UI 변경·저장 또는 대화 정책 초기화 실패');
   await send('승인 확인 정책 테스트');
   const interactive=policyCalls.filter(p=>p.method==='thread/start'||p.method==='turn/start');
   if(Number(policyDialogs)!==1||interactive.length!==2||interactive.some(p=>p.params.approvalPolicy!=='on-request'))throw new Error('승인 모드 복원 실패');
   await finish();await control.webContents.executeJavaScript(`window.desktop.setCodexApproval('auto')`);
   if((JSON.parse(await fs.readFile(settingsPath(),'utf8'))).codexApproval!=='auto')throw new Error('자동 실행 설정 저장 실패');
   results.push({codexApprovals:'actual send path skips start dialog and uses never in auto mode; UI restores start confirmation and on-request; both preserve workspace/network limits; mocked server, no model call'});
 }finally{dialog.showMessageBox=policyDialog;codex=policyClient;settings=policySettings;threadId=policyThread;turnId='';activeJob=undefined;state('idle',false);await save(settings);emit({kind:'settings',settings});}
 if(overlaps(pet.getBounds(),chat.getBounds()))throw new Error('간단 입력창이 이렘을 가립니다.');
 const setupSettings={...settings};let setupOpened=0;const setupDownloads:string[]=[];let setupFixture={installed:false,running:false,models:[] as string[],message:'Ollama 설치 필요'};
 for(const name of ['ollama-status','ollama-install','ollama-connect','local-pull'])ipcMain.removeHandler('irem:'+name);
 handle('ollama-status',()=>setupFixture);handle('ollama-install',()=>{setupOpened++;setupFixture={...setupFixture,installed:true,message:'설치됨 · 연결 필요'};});handle('ollama-connect',()=>{setupFixture={...setupFixture,installed:true,running:true,message:'연결됨 · 모델 준비 필요'};return setupFixture;});
 handle('local-pull',model=>{if(!setupFixture.running)throw new Error('fixture service not connected');setupDownloads.push(model);emit({kind:'progress',text:model+' · 다운로드 50%',channel:'local'});setupFixture={...setupFixture,models:[...setupFixture.models,model]};});
 openChat(false);await new Promise(resolve=>setTimeout(resolve,70));await chat.webContents.executeJavaScript(`(()=>{const select=document.querySelector('.quick-mode');select.value='local';select.dispatchEvent(new Event('change',{bubbles:true}));})()`);await new Promise(resolve=>setTimeout(resolve,70));openChat(true);
 for(let i=0;i<40&&!await chat.webContents.executeJavaScript(`!!document.querySelector('.ollama-install')`);i++)await new Promise(resolve=>setTimeout(resolve,25));
 if(!await chat.webContents.executeJavaScript(`document.querySelector('.setup-use-normal')?.disabled===true`))throw new Error('Model download must wait until Ollama is connected');
 await chat.webContents.executeJavaScript(`document.querySelector('.ollama-install').click()`);await new Promise(resolve=>setTimeout(resolve,60));if(setupOpened!==1)throw new Error('Official installer entry did not open');
 await chat.webContents.executeJavaScript(`document.querySelector('.ollama-connect').click()`);
 for(let i=0;i<40&&await chat.webContents.executeJavaScript(`document.querySelector('.setup-use-normal').disabled`);i++)await new Promise(resolve=>setTimeout(resolve,25));
 await chat.webContents.executeJavaScript(`document.querySelector('.setup-use-normal').click()`);for(let i=0;i<40&&setupDownloads.length<1;i++)await new Promise(resolve=>setTimeout(resolve,25));
 await new Promise(resolve=>setTimeout(resolve,100));if(setupDownloads[0]!==selectedLocal(settings,'normal').model||!await chat.webContents.executeJavaScript(`document.querySelector('.setup-use-normal').textContent==='사용하기'`))throw new Error('Setup did not download and activate the selected normal preset');
 await chat.webContents.executeJavaScript(`document.querySelector('.setup-use-easy').click()`);for(let i=0;i<40&&settings.localPreset!=='easy';i++)await new Promise(resolve=>setTimeout(resolve,25));
 if(settings.localPreset!=='easy'||setupDownloads[1]!==selectedLocal(settings,'easy').model)throw new Error('Setup did not activate the downloaded small preset');
 await chat.webContents.executeJavaScript(`document.querySelector('.ollama-setup').scrollIntoView({block:'start',behavior:'instant'});true`);await new Promise(resolve=>setTimeout(resolve,60));
 await fs.writeFile(path.join(smokeRoot,'.smoke-ollama-setup.png'),(await chat.webContents.capturePage()).toPNG());
 openChat(false);await new Promise(resolve=>setTimeout(resolve,70));if(!await chat.webContents.executeJavaScript(`document.querySelector('.quick-mode').value==='local:easy'`))throw new Error('Downloaded preset did not appear in mini chat');
 settings=setupSettings;await save(settings);emit({kind:'settings',settings});await new Promise(resolve=>setTimeout(resolve,70));
 results.push({ollamaSetup:'missing → official install button → connect → download and activate normal/small models; mini selection follows; UI fixtures only, no software/model installed'});
 const routes:{channel:string;prompt:string}[]=[];
 const routeOptions:{channel:string;preset:unknown;search:unknown}[]=[];
 for(const [channel,name] of [['task','send'],['local','local-chat']]){
   ipcMain.removeHandler('irem:'+name);ipcMain.handle('irem:'+name,(event,prompt,preset,search)=>{validSender(event);routes.push({channel,prompt});routeOptions.push({channel,preset,search});state('idle',false);});
 }
 const selectionSettings={...settings};settings={...settings,project:smokeRoot};emit({kind:'settings',settings});await new Promise(resolve=>setTimeout(resolve,70));
 for(const mode of ['task','local','task']){
   await chat.webContents.executeJavaScript(`(()=>{const select=document.querySelector('.quick-mode');select.value=${JSON.stringify(mode)};select.dispatchEvent(new Event('change',{bubbles:true}));})()`);await new Promise(resolve=>setTimeout(resolve,40));
   await chat.webContents.executeJavaScript(`window.smokeInput('mode-${mode}')`);await new Promise(resolve=>setTimeout(resolve,40));
   await chat.webContents.executeJavaScript(`document.querySelector('input').dispatchEvent(new KeyboardEvent('keydown',{key:'Enter',bubbles:true,cancelable:true}))`);await new Promise(resolve=>setTimeout(resolve,80));
 }
 if(JSON.stringify(routes)!==JSON.stringify([{channel:'task',prompt:'mode-task'},{channel:'local',prompt:'mode-local'},{channel:'task',prompt:'mode-task'}]))throw new Error('잡담/Codex 전송 경로 전환 실패: '+JSON.stringify(routes));
 await chat.webContents.executeJavaScript(`window.desktop.setChatExpanded(true)`);await new Promise(resolve=>setTimeout(resolve,50));await chat.webContents.executeJavaScript(`window.desktop.setChatExpanded(false)`);await new Promise(resolve=>setTimeout(resolve,50));
 if(!await chat.webContents.executeJavaScript(`document.querySelector('.quick-mode').value==='task'`))throw new Error('전체/간단 채팅 전환에서 Codex 선택이 사라졌습니다.');
 await control.webContents.executeJavaScript(`window.desktop.configureWebSearch(true)`);
 await chat.webContents.executeJavaScript(`(()=>{const select=document.querySelector('.quick-mode');select.value='local';select.dispatchEvent(new Event('change',{bubbles:true}));})()`);
 await new Promise(resolve=>setTimeout(resolve,80));await chat.webContents.executeJavaScript(`document.querySelector('.quick-search').click();window.smokeInput('검색 선택 전달 테스트')`);await new Promise(resolve=>setTimeout(resolve,40));
 await chat.webContents.executeJavaScript(`document.querySelector('input').dispatchEvent(new KeyboardEvent('keydown',{key:'Enter',bubbles:true,cancelable:true}))`);await new Promise(resolve=>setTimeout(resolve,80));
 if(routeOptions.at(-1)?.search!==true||await chat.webContents.executeJavaScript(`document.querySelector('.quick-search').getAttribute('aria-pressed')`)!=='false')throw new Error('Search was not sent once and reset after the turn');
 await chat.webContents.executeJavaScript(`window.smokeInput('검색 없는 다음 대화')`);await new Promise(resolve=>setTimeout(resolve,40));await chat.webContents.executeJavaScript(`document.querySelector('input').dispatchEvent(new KeyboardEvent('keydown',{key:'Enter',bubbles:true,cancelable:true}))`);await new Promise(resolve=>setTimeout(resolve,80));if(routeOptions.at(-1)?.search!==false)throw new Error('A later chat inherited a search request');
 emit({kind:'assistant',itemId:'source-fixture',text:'자료를 찾았어요. [1]',channel:'local',sources:[{title:'검증용 출처',url:'https://example.com/info'}]});await chat.webContents.executeJavaScript(`window.desktop.setChatExpanded(true)`);await new Promise(resolve=>setTimeout(resolve,80));
 if(!await chat.webContents.executeJavaScript(`document.querySelector('.source-links button')?.title==='https://example.com/info'`))throw new Error('Web source links were not rendered');await chat.webContents.executeJavaScript(`window.desktop.setChatExpanded(false)`);
 await control.webContents.executeJavaScript(`window.desktop.configureWebSearch(false)`);
 results.push({webUI:'explicit per-turn search reaches IPC, resets before the next message, and final answers render clickable source links; no provider call in UI fixture'});
 settings=selectionSettings;emit({kind:'settings',settings});await new Promise(resolve=>setTimeout(resolve,60));
 results.push({chatModes:'compact local/Codex selector routes each Enter submission to the matching IPC; expansion preserves selected mode; no model call'});
 await fs.writeFile(path.join(smokeRoot,'.smoke-compact.png'),(await chat.webContents.capturePage()).toPNG());
 const originalPetBounds=pet.getBounds();const dragArea=screen.getDisplayMatching(originalPetBounds).workArea;
 pet.setPosition(Math.round(dragArea.x+(dragArea.width-originalPetBounds.width)/2),Math.round(dragArea.y+50));
 const origin=pet.getBounds();const startCursor={x:origin.x+40,y:origin.y+40};drag={cursor:startCursor,origin:{x:origin.x,y:origin.y},active:true};
 updateDrag({x:startCursor.x+80,y:startCursor.y});if(pet.getBounds().x<=origin.x)throw new Error('오른쪽 드래그 방향 검증 실패');
 updateDrag({x:startCursor.x-80,y:startCursor.y});if(pet.getBounds().x>=origin.x)throw new Error('왼쪽 드래그 방향 검증 실패');
 for(const delta of [-20,20,100]){
   const target={x:dragArea.x+dragArea.width-origin.width+delta,y:dragArea.y+dragArea.height-origin.height+delta};
   updateDrag({x:startCursor.x+target.x-origin.x,y:startCursor.y+target.y-origin.y});const actual=pet.getBounds();
   if(Math.abs(actual.x-target.x)>1||Math.abs(actual.y-target.y)>1)throw new Error(`화면 가장자리 이동 제한: ${JSON.stringify({target,actual})}`);
 }
 stopDrag();pet.setBounds(originalPetBounds);positionChat();
 results.push({compact:'compact input opens without overlapping pet; native drag crosses right/bottom work-area limits without reversal'});
 await pet.webContents.executeJavaScript(`new Promise((resolve,reject)=>{let count=0;const timer=setInterval(()=>{if(Number(document.querySelector('.pet-root').dataset.sprites)===96){clearInterval(timer);resolve(true)}else if(++count>100){clearInterval(timer);reject(new Error('스프라이트/애니메이션 96프레임 로드 실패'))}},50)})`);
 const skillChecks=[['q','human','human'],['e','human','human'],['w','human','love'],['r','cat','cat'],['w','cat','catLove'],['q','cat','catQ'],['e','cat','cat'],['r','human','human']];
 for(const [key,form,pose] of skillChecks){
   await chat.webContents.executeJavaScript(`window.smokeInput(${JSON.stringify(key)})`);
   await new Promise(resolve=>setTimeout(resolve,60));
   await chat.webContents.executeJavaScript(`document.querySelector('[aria-label="이렘에게 보낼 메시지"]').dispatchEvent(new KeyboardEvent('keydown',{key:'Enter',bubbles:true,cancelable:true}))`);
   await new Promise(resolve=>setTimeout(resolve,100));
   const displayed=await pet.webContents.executeJavaScript(`({...document.querySelector('.pet-root').dataset,text:document.body.innerText})`);
   if(companion.key!==key||companion.form!==form||displayed.form!==form||displayed.pose!==pose||busy)throw new Error(`로컬 QWER 동작 실패: ${key}, ${JSON.stringify(displayed)}`);
   if(key==='w'||form==='cat')await fs.writeFile(path.join(smokeRoot,`.smoke-${form}-${key}.png`),(await pet.webContents.capturePage()).toPNG());
   if(key==='q'||key==='e'){
     if(displayed.effect!==(key==='q'?'ball':'fish'))throw new Error('Q/E 효과 누락');
   }
   if(key==='q'&&form==='human'){
     await fs.writeFile(path.join(smokeRoot,'.smoke-human-q.png'),(await pet.webContents.capturePage()).toPNG());
     results.push({humanQ:'Q keeps default outfit and animates the dark red star-panel ball; E spawns fish above the head'});
   }
   if(key==='e'&&form==='human'){
     await fs.writeFile(path.join(smokeRoot,'.smoke-human-e.png'),(await pet.webContents.capturePage()).toPNG());
     await new Promise(resolve=>setTimeout(resolve,Math.max(0,companion.until-Date.now()+200)));
     const restored=await pet.webContents.executeJavaScript(`document.querySelector('.pet-root').dataset.pose`);
     if(restored!=='human'||companion.form!=='human')throw new Error('인간형 E 스킨 종료 후 기본 자세 복귀 실패');
   }
 }
 results.push({skills:'chat QWER, human E skin and timed return, human/cat W poses and reversible transformation verified; no model job started'});
 const questionSettings={...settings};settings={...settings,project:smokeRoot};emit({kind:'settings',settings});setSkin('default');state('idle',false);
 for(const expanded of [false,true])for(const mode of ['local','task']){
   await chat.webContents.executeJavaScript(`window.desktop.setChatExpanded(false)`);await new Promise(resolve=>setTimeout(resolve,40));
   await chat.webContents.executeJavaScript(`(()=>{const select=document.querySelector('.quick-mode');select.value=${JSON.stringify(mode)};select.dispatchEvent(new Event('change',{bubbles:true}));})()`);await new Promise(resolve=>setTimeout(resolve,40));
   if(expanded){await chat.webContents.executeJavaScript(`window.desktop.setChatExpanded(true)`);await new Promise(resolve=>setTimeout(resolve,40));}
   for(const prompt of ['알렘은 누구야?','기본 설정 알려줘','오늘 눈싸움 하자','네코마츠리는 뭐야?']){
     const before=routes.length,id=companion.id;
     await chat.webContents.executeJavaScript(`window.smokeInput(${JSON.stringify(prompt)})`);await new Promise(resolve=>setTimeout(resolve,40));
     await chat.webContents.executeJavaScript(`document.querySelector('[aria-label="이렘에게 보낼 메시지"]').dispatchEvent(new KeyboardEvent('keydown',{key:'Enter',bubbles:true,cancelable:true}))`);for(let n=0;n<40&&routes.length===before;n++)await new Promise(resolve=>setTimeout(resolve,25));
     if(routes.length!==before+1||routes.at(-1)?.channel!==mode||routes.at(-1)?.prompt!==prompt||companion.id!==id)throw new Error('A normal skin question was intercepted as a summon command: '+JSON.stringify({expanded,mode,prompt,routes,companion}));
   }
 }
 await chat.webContents.executeJavaScript(`window.desktop.setChatExpanded(false)`);await new Promise(resolve=>setTimeout(resolve,40));settings=questionSettings;emit({kind:'settings',settings});
 results.push({skinQuestions:'compact and expanded chat both route skin questions to local/Codex, preserve companion state, and never emit a summon greeting; 16 actual input submissions'});
 const commandRouteCount=routes.length;
 const keywordChecks=[['알렘!','alrem'],['속는 쪽이 바보입니다.?','alrem'],['네코마츠리!','nekomatsuri'],['축제시간이야.','nekomatsuri'],['불꽃놀이 보러 가자?!','nekomatsuri'],['눈싸움가자!','snow'],['눈싸움?','snow'],['눈 온다.','snow'],['기본 스킨.','default']];
 for(let i=0;i<keywordChecks.length;i++){
   const [text,skin]=keywordChecks[i];
   await chat.webContents.executeJavaScript(`(()=>{const select=document.querySelector('.quick-mode');select.value=${JSON.stringify(i%2?'task':'local')};select.dispatchEvent(new Event('change',{bubbles:true}));})()`);await new Promise(resolve=>setTimeout(resolve,30));
   if(i===1)state('working',true);
   await chat.webContents.executeJavaScript(`window.smokeInput(${JSON.stringify(text)})`);await new Promise(resolve=>setTimeout(resolve,40));
   await chat.webContents.executeJavaScript(`document.querySelector('input').dispatchEvent(new KeyboardEvent('keydown',{key:'Enter',bubbles:true,cancelable:true}))`);await new Promise(resolve=>setTimeout(resolve,65));
   const shown=await pet.webContents.executeJavaScript(`({...document.querySelector('.pet-root').dataset})`);
   if(shown.skin!==skin||routes.length!==commandRouteCount)throw new Error('Standalone skin command routing failed: '+JSON.stringify({text,shown,routes}));
   if(i===1)state('idle',false);
 }
 if(process.argv.includes('--smoke-routing-only')){await fs.writeFile(path.join(smokeRoot,'.smoke-result.json'),JSON.stringify({ok:true,results},null,2));app.quit();return;}
 pet.webContents.debugger.attach('1.3');
 await pet.webContents.debugger.sendCommand('Emulation.setEmulatedMedia',{features:[{name:'prefers-reduced-motion',value:'reduce'}]});
 await pet.webContents.executeJavaScript(`window.watchIdle=()=>new Promise(resolve=>{const seen=new Set(),pictures=new Set();const reduced=matchMedia('(prefers-reduced-motion: reduce)').matches;let ticks=0;const timer=setInterval(()=>{seen.add(document.querySelector('.pet-root').dataset.frame);pictures.add(document.querySelector('canvas').toDataURL());if(++ticks>=82){clearInterval(timer);resolve({frames:seen.size,images:pictures.size,reduced});}},40);});true`);
 const previewSkin=async(name:string)=>{
   await pet.webContents.executeJavaScript(`document.documentElement.style.setProperty('background','#263238','important');document.body.style.setProperty('background','#263238','important');true`);await new Promise(resolve=>setTimeout(resolve,50));
   await fs.writeFile(path.join(smokeRoot,`.smoke-preview-${name}.png`),(await pet.webContents.capturePage()).toPNG());
   await pet.webContents.executeJavaScript(`document.documentElement.style.removeProperty('background');document.body.style.removeProperty('background');true`);
 };
 for(const skin of ['default','alrem','nekomatsuri','snow'] as const){
   setSkin(skin);await new Promise(resolve=>setTimeout(resolve,70));
   for(const key of ['q','e','w'] as const){
     act(key);await new Promise(resolve=>setTimeout(resolve,70));const shown=await pet.webContents.executeJavaScript(`({...document.querySelector('.pet-root').dataset})`);const expected=skin==='default'?(key==='w'?'love':'human'):skin+'Human';const clip=skin==='snow'&&key==='w'?'snowDance':(skin==='default'?'human':skin+'Human')+'_'+key;
     if(shown.pose!==expected||shown.skin!==skin||shown.animation!==clip)throw new Error('Q/W/E 전용 동작 또는 선택 스킨 유지 실패');
     if(skin==='default'){const action=await pet.webContents.executeJavaScript(`new Promise(resolve=>{const frames=new Set();let ticks=0;const timer=setInterval(()=>{frames.add(document.querySelector('.pet-root').dataset.frame);if(++ticks>=18){clearInterval(timer);resolve(frames.size)}},40)})`);if(action!==4)throw new Error('Q/W/E 전용 4프레임 재생 실패');}
     await fs.writeFile(path.join(smokeRoot,`.smoke-action-${skin}-${key}.png`),(await pet.webContents.capturePage()).toPNG());
     await previewSkin(`action-${skin}-${key}`);
     companion={...companion,until:Date.now()-1};emit({kind:'companion',companion});let resting:any={};for(let attempt=0;attempt<20;attempt++){await new Promise(resolve=>setTimeout(resolve,40));resting=await pet.webContents.executeJavaScript(`({...document.querySelector('.pet-root').dataset})`);if(resting.action==='idle')break;}if(resting.action!=='idle'||resting.animation!==(skin==='default'?'human':skin+'Human'))throw new Error('동작 종료 후 선택 스킨의 기본 모션 복귀 실패: '+JSON.stringify({skin,key,resting}));
   }
   setSkin(skin);await new Promise(resolve=>setTimeout(resolve,60));const idle=await pet.webContents.executeJavaScript(`window.watchIdle()`);
   if(!idle.reduced||idle.frames!==4||idle.images<4)throw new Error('기본 모션 프레임 재생 실패: '+JSON.stringify({skin,idle}));
   await fs.writeFile(path.join(smokeRoot,`.smoke-skin-${skin}.png`),(await pet.webContents.capturePage()).toPNG());
   await previewSkin(skin);
   act('r');companion={...companion,key:null,until:0};emit({kind:'companion',companion});await new Promise(resolve=>setTimeout(resolve,70));
   const cat=await pet.webContents.executeJavaScript(`({...document.querySelector('.pet-root').dataset})`);if(cat.form!=='cat'||cat.pose!=='cat'||cat.visualSkin!=='default'||cat.skin!==skin)throw new Error('고양이 기본 스킨 통일 실패');
   act('w');await new Promise(resolve=>setTimeout(resolve,50));if(await pet.webContents.executeJavaScript(`document.querySelector('.pet-root').dataset.pose`)!=='catLove')throw new Error('공통 고양이 W 자세 실패');
   act('r');await new Promise(resolve=>setTimeout(resolve,70));const restored=await pet.webContents.executeJavaScript(`({...document.querySelector('.pet-root').dataset})`);if(restored.form!=='human'||restored.skin!==skin)throw new Error('R 이후 인간 스킨 기억 실패');
 }
 act('r');companion={...companion,key:null,until:0};emit({kind:'companion',companion});await new Promise(resolve=>setTimeout(resolve,60));
 const catIdle=await pet.webContents.executeJavaScript(`window.watchIdle()`);if(!catIdle.reduced||catIdle.frames!==4||catIdle.images<4)throw new Error('공통 고양이 모션 누락');await fs.writeFile(path.join(smokeRoot,'.smoke-skin-common-cat.png'),(await pet.webContents.capturePage()).toPNG());await previewSkin('common-cat');
 for(const status of ['idle','thinking','working','error'] as const){state(status,false);await new Promise(resolve=>setTimeout(resolve,70));const current=await pet.webContents.executeJavaScript(`document.querySelector('.pet-root').dataset.animation`);if(current!=='cat')throw new Error('Paper-hat cat changed to a legacy expression during '+status);await previewSkin('paperhat-'+status);}
 state('idle',false);
 act('r');setSkin('default');companion={...companion,key:null,until:0};emit({kind:'companion',companion});
 await chat.webContents.executeJavaScript(`(()=>{const select=document.querySelector('.quick-mode');select.value='local';select.dispatchEvent(new Event('change',{bubbles:true}));})()`);
 results.push({skins:'standalone skin phrases with punctuation switch without AI even while busy; R always uses common cat and restores human skin; all five idle sheets render four distinct frames; Q/E/W preserve selected skin'});
 if(pet.webContents.getBackgroundThrottling()!==false)throw new Error('캐릭터 백그라운드 애니메이션 설정 누락');
 openSettings();
 const sustained=await pet.webContents.executeJavaScript(`new Promise(resolve=>{const first=new Set(),later=new Set();let ticks=0;const timer=setInterval(()=>{(ticks<75?first:later).add(document.querySelector('.pet-root').dataset.frame);if(++ticks>=150){clearInterval(timer);resolve({first:first.size,later:later.size,reduced:matchMedia('(prefers-reduced-motion: reduce)').matches})}},40)})`);
 if(!sustained.reduced||sustained.first!==4||sustained.later!==4)throw new Error('포커스를 잃은 뒤 기본 모션 반복이 멈췄습니다.');
 control.hide();openChat(false);await new Promise(resolve=>setTimeout(resolve,100));
 await pet.webContents.debugger.sendCommand('Emulation.setEmulatedMedia',{features:[{name:'prefers-reduced-motion',value:'no-preference'}]});
 const normalIdle=await pet.webContents.executeJavaScript(`window.watchIdle()`);if(normalIdle.reduced||normalIdle.frames!==4||normalIdle.images<4)throw new Error('Animation stopped after changing the OS motion preference');
 pet.webContents.debugger.detach();
 results.push({continuousMotion:'four sprite frames and changing canvas pixels verified under forced reduced-motion and no-preference; repeats while unfocused; QWE returns to idle',motionEvidence:{reducedMotionSustained:sustained,normalIdle,catIdle}});
 if(process.argv.includes('--smoke-art-only')){await fs.writeFile(path.join(smokeRoot,'.smoke-result.json'),JSON.stringify({ok:true,results},null,2));app.quit();return;}
 await new Promise(resolve=>setTimeout(resolve,Math.max(0,companion.until-Date.now()+150)));
 emit({kind:'state',status:'thinking',busy:true,channel:'local'});
 emit({kind:'delta',itemId:'speech-smoke',text:'헤헤, 반가워요! ',channel:'local'});emit({kind:'delta',itemId:'speech-smoke',text:'답변은 이렘 위 말풍선에서 읽을 수 있어요.',channel:'local'});
 emit({kind:'assistant',itemId:'speech-smoke',text:'헤헤, 반가워요! 답변은 이렘 위 말풍선에서 읽을 수 있어요.',channel:'local'});emit({kind:'state',status:'idle',busy:false});emit({kind:'done',text:'작업 완료',channel:'local'});
 await new Promise(resolve=>setTimeout(resolve,150));
 const spoken=await pet.webContents.executeJavaScript(`document.querySelector('.pet-speech').textContent`);if(!spoken.includes('답변은 이렘 위 말풍선'))throw new Error('캐릭터 말풍선 답변 표시 실패');
 await fs.writeFile(path.join(smokeRoot,'.smoke-reply-pet.png'),(await pet.webContents.capturePage()).toPNG());
 await chat.webContents.executeJavaScript(`document.querySelector('[aria-label="더보기"]').click()`);await new Promise(resolve=>setTimeout(resolve,150));
 if(!chatExpanded||overlaps(pet.getBounds(),chat.getBounds()))throw new Error('전체 채팅 전환 또는 캐릭터 겹침 검사 실패');
 const full=await chat.webContents.executeJavaScript(`!!document.querySelector('.thought-window')&&!!document.querySelector('.messages')`);if(!full)throw new Error('더보기 전체 채팅 표시 실패');
 emit({kind:'state',status:'working',busy:true});await new Promise(resolve=>setTimeout(resolve,60));
 const stopIcon=await chat.webContents.executeJavaScript(`!!document.querySelector('[aria-label="작업 중단"] svg')&&!document.querySelector('[aria-label="작업 중단"]').textContent.includes('■')`);if(!stopIcon)throw new Error('중단 버튼 아이콘 검증 실패');emit({kind:'state',status:'idle',busy:false});
 results.push({speech:'streamed reply remains in pet bubble after completion; more button expands full chat without overlap; SVG control verified'});
 const originalDialog=dialog.showOpenDialog;const originalSettings={...settings};
 try {
   dialog.showOpenDialog=(async(_owner:any,options:any)=>{
     if(!options.properties.includes('openDirectory'))throw new Error('프로젝트 선택은 폴더 선택 창이어야 합니다.');
     return {canceled:false,filePaths:[smokeRoot]};
   }) as typeof dialog.showOpenDialog;
   const connected=await control.webContents.executeJavaScript(`window.desktop.choose('project')`);
   if(connected.project!==await fs.realpath(smokeRoot)||connected.projectKind!=='folder')throw new Error('일반 Electron 프로젝트 연결 실패');
   const saved=JSON.parse(await fs.readFile(settingsPath(),'utf8'));
   if(saved.project!==connected.project)throw new Error('프로젝트 선택 저장 실패');
   dialog.showOpenDialog=(async()=>({canceled:false,filePaths:[path.join(smokeRoot,'package.json')]})) as typeof dialog.showOpenDialog;
   await control.webContents.executeJavaScript(`document.querySelector('.config button').click()`);
   let notice='';
   for(let attempt=0;attempt<30&&!notice;attempt++){await new Promise(resolve=>setTimeout(resolve,50));notice=await control.webContents.executeJavaScript(`document.querySelector('[role="alert"]')?.textContent||''`);}
   if(!notice.includes('파일 대신')||settings.project!==connected.project)throw new Error('잘못된 파일 선택 안내 또는 기존 연결 유지 실패');
   dialog.showOpenDialog=(async()=>({canceled:true,filePaths:[]})) as typeof dialog.showOpenDialog;
   const canceled=await control.webContents.executeJavaScript(`window.desktop.choose('project')`);
   if(canceled.project!==connected.project)throw new Error('선택 취소 시 기존 연결 유지 실패');
   results.push({projectSelection:'folder accepted and saved; file rejected visibly; cancel preserved existing connection'});
 } finally {
   dialog.showOpenDialog=originalDialog;settings=originalSettings;await save(settings);emit({kind:'settings',settings});
 }
 const realHealth=githubService.health.bind(githubService),realRepos=githubService.repos.bind(githubService);
 try{
   githubService.health=async()=>({git:true,gh:true,login:'irem-demo'});
   githubService.repos=async()=>[
     {name:'desktop',fullName:'irem-demo/desktop',description:'Smoke test fixture',private:true,archived:false,url:'https://github.com/irem-demo/desktop',defaultBranch:'main'},
     {name:'game',fullName:'irem-demo/game',description:'Unity test fixture',private:false,archived:false,url:'https://github.com/irem-demo/game',defaultBranch:'main'}
   ];
   await chat.webContents.executeJavaScript(`window.smokeInput('레포지토리')`);
   await new Promise(resolve=>setTimeout(resolve,80));
   await chat.webContents.executeJavaScript(`document.querySelector('[aria-label="메시지 전송"]').click()`);
   await new Promise(resolve=>setTimeout(resolve,150));
   if(!github.isVisible()||busy||activeJob)throw new Error('레포지토리 명령은 AI 호출 없이 GitHub 창만 열어야 합니다.');
   await github.webContents.executeJavaScript(`document.querySelector('.github-header button').click()`);
   let cards=0;for(let i=0;i<30&&cards!==2;i++){await new Promise(resolve=>setTimeout(resolve,80));cards=await github.webContents.executeJavaScript(`document.querySelectorAll('.repo-card').length`);}
   if(cards!==2)throw new Error('GitHub 저장소 목록 렌더링 실패');
   await github.webContents.executeJavaScript(`document.querySelector('.repo-card').click()`);
   const chosen=await github.webContents.executeJavaScript(`document.querySelector('.selected-repo')?.innerText||''`);
   if(!chosen.includes('irem-demo/desktop')||!chosen.includes('클론하고 연결'))throw new Error('GitHub 저장소 선택 실패');
   results.push({github:'Korean repository command opens manager without AI; fixture repositories render and select correctly'});
 }finally{githubService.health=realHealth;githubService.repos=realRepos;}
 openSettings();
 await new Promise(resolve=>setTimeout(resolve,250));
 for(const win of [pet,chat,control,github]) {
   const result=await win.webContents.executeJavaScript(`({role:window.desktop?.role,bridge:typeof window.desktop?.send,node:typeof window.require,canvas:!!document.querySelector('canvas'),text:document.body.innerText,transparent:getComputedStyle(document.body).backgroundColor})`);
   const prefs=rendererSecurity.get(win.webContents.id);
   if(result.bridge!=='function' || result.node!=='undefined' || !prefs?.isolated || !prefs?.sandboxed) throw new Error('보안/브리지 검증 실패');
   if(result.role==='pet'&&!result.canvas) throw new Error('캐릭터 캔버스 없음');
   results.push(result);
   const wasVisible=win.isVisible();if(!wasVisible)win.showInactive();
   await fs.writeFile(path.join(smokeRoot,`.smoke-${result.role}.png`),(await win.webContents.capturePage()).toPNG());
   if(!wasVisible)win.hide();
 }
 if(!pet.isAlwaysOnTop())results.push({platformWarning:'Always-on-top was requested, but the current Windows/Electron runtime reports false; reproduced in scripts/check-topmost.cjs without app code. This check is not marked as passed.'});
 await pet.webContents.executeJavaScript('window.desktop.showChat()');
 if(!chat.isVisible()) throw new Error('캐릭터 채팅 열기 실패');
 await chat.webContents.executeJavaScript('window.desktop.hideChat()');
 if(chat.isVisible()) throw new Error('채팅 숨기기 실패');
 const denied=await pet.webContents.executeJavaScript('window.desktop.diff().then(()=>false,()=>true)');
 if(!denied) throw new Error('캐릭터 창의 프로젝트 IPC 권한 차단 실패');
 if(chat.isVisible())throw new Error('채팅 표시 상태 오류');
 const usageFixture={windows:[{name:'Codex',windowMinutes:300,remainingPercent:62,resetsAt:1793797200}],checkedAt:Date.now()};
 await chat.webContents.executeJavaScript('window.desktop.setChatExpanded(true)');await new Promise(resolve=>setTimeout(resolve,100));
 await chat.webContents.executeJavaScript(`document.querySelectorAll('.mode-tabs button')[1].click()`);
 chat.webContents.send('irem:event',{kind:'usage',usage:usageFixture});
 chat.webContents.send('irem:event',{kind:'state',status:'working',busy:true});
 chat.webContents.send('irem:event',{kind:'progress',text:'지금 프로젝트 파일을 수정하고 있어요.',plan:[{step:'프로젝트 확인',status:'completed'},{step:'기능 구현',status:'inProgress'}]});
 await new Promise(resolve=>setTimeout(resolve,150));
 const live=await chat.webContents.executeJavaScript(`({remaining:document.querySelector('progress')?.value,text:document.body.innerText})`);
 if(live.remaining!==62||!live.text.includes('기능 구현')||!live.text.includes('프로젝트 파일을 수정'))throw new Error('사용량/진행도 이벤트 표시 실패');
 await pet.webContents.executeJavaScript(`document.querySelector('.pet-speech').dispatchEvent(new PointerEvent('pointerout',{bubbles:true,relatedTarget:document.body}));true`);
 emit({kind:'assistant',itemId:'bubble-local',text:'말풍선 시간 확인용 잡담이에요.',channel:'local'});await new Promise(resolve=>setTimeout(resolve,2000));
 await pet.webContents.executeJavaScript(`document.querySelector('.pet-speech').dispatchEvent(new PointerEvent('pointerover',{bubbles:true,relatedTarget:document.body}));true`);await new Promise(resolve=>setTimeout(resolve,1600));
 const phase=()=>pet.webContents.executeJavaScript(`document.querySelector('.pet-speech').dataset.bubblePhase`);
 if(await phase()!=='visible')throw new Error('말풍선 마우스 올림 시 시간 초기화/유지 실패');
 await pet.webContents.executeJavaScript(`document.querySelector('.pet-speech').dispatchEvent(new PointerEvent('pointerout',{bubbles:true,relatedTarget:document.body}));true`);await new Promise(resolve=>setTimeout(resolve,2900));
 if(await phase()!=='visible')throw new Error('잡담 3초 이전에 말풍선이 사라졌습니다.');await new Promise(resolve=>setTimeout(resolve,350));if(await phase()!=='fading')throw new Error('잡담 3초 뒤 천천히 사라지기 실패');await new Promise(resolve=>setTimeout(resolve,1000));if(await phase()!=='hidden')throw new Error('잡담 말풍선 숨기기 실패');
 await pet.webContents.executeJavaScript(`window.desktop.showChat()`);await new Promise(resolve=>setTimeout(resolve,100));if(await phase()!=='visible')throw new Error('캐릭터 재클릭 시 말풍선 시간 초기화 실패');
 emit({kind:'assistant',itemId:'bubble-task',text:'Codex 말풍선은 10초 동안 표시해요.',channel:'task'});await new Promise(resolve=>setTimeout(resolve,3200));if(await phase()!=='visible')throw new Error('Codex 말풍선에 잡담 타이머가 적용됐습니다.');
 openChat();await new Promise(resolve=>setTimeout(resolve,6900));if(await phase()!=='visible')throw new Error('캐릭터 클릭 이후 Codex 10초 초기화 실패');await new Promise(resolve=>setTimeout(resolve,3400));if(await phase()!=='fading')throw new Error('Codex 10초 뒤 페이드 실패');await new Promise(resolve=>setTimeout(resolve,1000));if(await phase()!=='hidden')throw new Error('Codex 말풍선 숨기기 실패');
 results.push({bubbleTimers:'local 3s / Codex 10s then 900ms fade; hover pauses and resets; clicking character restores and resets speech; verified with real timers'});
 await fs.writeFile(path.join(smokeRoot,'.smoke-result.json'),JSON.stringify({ok:true,results},null,2));
 app.quit();
}
// Smoke instances use isolated data and must not collide with the user's running app.
if(!smoke&&!app.requestSingleInstanceLock()) app.quit();
else {
 app.on('second-instance',()=>{if(chat)openChat();});
 app.on('activate',()=>{if(chat&&!chat.isDestroyed())openChat();});
 app.on('before-quit',event=>{closeGameCoach();stopDrag();githubService.cancel();search.cancel();local.cancel();codex?.stop();if(unityChild)stopTree(unityChild);if(quitting)return;event.preventDefault();quitting=true;void (async()=>{try{if(chat&&!chat.isDestroyed())await Promise.race([chat.webContents.executeJavaScript('window.iremFlush?.()'),new Promise(resolve=>setTimeout(resolve,2000))]);await tasks?.flush();await workspace?.store.flush();}catch(e){console.warn('Final conversation save failed',e);}app.quit();})();});
 app.whenReady().then(async()=>{
   if(smoke)console.log('irem startup: ready');
   if(smoke&&process.argv.includes('--startup-probe')){console.log('irem startup probe passed');app.quit();return;}
   app.setAboutPanelOptions({applicationName:appDisplayName,applicationVersion:app.getVersion()});
   await fs.mkdir(app.getPath('userData'),{recursive:true});
   await fs.mkdir(authHome(),{recursive:true});
   try { const saved=JSON.parse(await fs.readFile(settingsPath(),'utf8')); for(const key of ['project','editor','codex','localModel'] as const) if(typeof saved[key]==='string')settings[key]=saved[key];if(saved.codexApproval==='auto'||saved.codexApproval==='ask')settings.codexApproval=saved.codexApproval; } catch { /* first run */ }
   try{const saved=JSON.parse(await fs.readFile(settingsPath(),'utf8'));if(Array.isArray(saved.githubProjects))settings.githubProjects=saved.githubProjects.filter((p:any)=>typeof p?.repo==='string'&&typeof p?.path==='string').slice(-200);}catch{}
   try{Object.assign(settings,normalizeAISettings(JSON.parse(await fs.readFile(settingsPath(),'utf8'))));}catch{}
   try{settings.features=normalizeFeatures(JSON.parse(await fs.readFile(settingsPath(),'utf8')).features);}catch{settings.features=normalizeFeatures({});}settings.schemaVersion=2;
   workspace=await createWorkspace();
   if(smoke)console.log('irem startup: encrypted store ready');
   tasks=new TaskQueue(app.getPath('userData'),{encode:s=>safeStorage.encryptString(s),decode:b=>safeStorage.decryptString(b)},{idle:()=>!busy&&!githubBusy&&!preparingQueue&&!preparingUpdate&&!finishing&&!quitting,usage,execute:executeScheduled,publish:()=>emit({kind:'queue-status'})});await tasks.init();
   if(settings.project){settings.projectKind=await projectKind(settings.project);await workspace.store.rememberProject(settings.project);await workspace.store.projectRoom(settings.project,normalizeFeatures(settings.features).rooms);}
   session.defaultSession.setPermissionRequestHandler((_,__,callback)=>callback(false));
   session.defaultSession.setPermissionCheckHandler(()=>false);
   const scriptSrc=!app.isPackaged && process.env.IREM_DEV ? "'self' 'unsafe-inline'" : "'self'";
   session.defaultSession.webRequest.onHeadersReceived((details,callback)=>callback({responseHeaders:{...details.responseHeaders,'Content-Security-Policy':[`default-src 'self'; script-src ${scriptSrc}; style-src 'self' 'unsafe-inline'; img-src 'self' data:; connect-src 'self' ws://127.0.0.1:1420; object-src 'none'; base-uri 'none'; frame-src 'none'`]}}));
   workspaceIPC(workspace.store,workspace.checkpoints,{handle,getSettings:()=>settings,saveSettings:async next=>{await save(next);settings=next;emit({kind:'settings',settings});},idle:requireIdle,reset:()=>{local.clear();threadId='';currentThreadRoom='';},reload:reloadWorkspace,toggleChat:()=>{if(chat.isVisible())chat.hide();else openChat();},choose:()=>choose('project'),smoke});
   await updates.load();registerIPC(); pet=await makeWindow('pet'); chat=await makeWindow('chat'); control=await makeWindow('settings');github=await makeWindow('github');positionChat();
   if(!smoke&&updates.state.checkOnStart)void updates.check().catch(()=>{});
   if(!smoke){const timer=setInterval(()=>{void tasks.check().catch(e=>emit({kind:'log',text:'예약 확인 실패: '+String(e)}));},15000);app.once('before-quit',()=>clearInterval(timer));}
   Menu.setApplicationMenu(process.platform==='darwin'?Menu.buildFromTemplate([{label:appDisplayName,submenu:[{label:appDisplayName+' 정보',role:'about'},{type:'separator'},{role:'services'},{type:'separator'},{label:appDisplayName+' 숨기기',role:'hide'},{role:'hideOthers'},{role:'unhide'},{type:'separator'},{label:appDisplayName+' 종료',role:'quit'}]},{role:'editMenu'},{role:'windowMenu'}]):null);
   const icon=nativeImage.createFromPath(path.join(app.getAppPath(),'dist/assets/app-icon.png')).resize({width:24,height:24});
   // In packaged builds the icon is the executable's icon; use a tiny embedded tray glyph as fallback.
   tray=new Tray(icon.isEmpty()?nativeImage.createFromDataURL('data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVQIHWP4z8DwHwAFgAI/ScLbtAAAAABJRU5ErkJggg=='):icon);
   tray.setToolTip(appDisplayName); tray.setContextMenu(Menu.buildFromTemplate([
     {label:'이렘과 대화',click:()=>openChat()}, {label:'OP.GG 게임 코치',click:()=>{void ensureLocal().then(()=>openGameCoach(settings.localModel||'qwen3.5:4b')).catch(e=>dialog.showErrorBox('게임 코치 연결 실패',String(e)));}}, {label:'GitHub 관리',click:openGitHub},{label:'프로젝트와 설정',click:openSettings}, {label:'캐릭터 표시',click:()=>{pet.restore();pet.show();}}, {label:'캐릭터 위치 초기화',click:()=>{stopDrag();const area=screen.getPrimaryDisplay().workArea;pet.setPosition(area.x+area.width-300,area.y+area.height-360);pet.restore();pet.show();positionChat();}}, {type:'separator'}, {label:'종료',click:()=>app.quit()}
   ])); if(process.platform==='darwin')tray.on('click',()=>openChat());else tray.on('double-click',()=>openChat());
   if(smoke&&process.argv.includes('--smoke-game-coach')){
    await openGameCoach('qwen3.5:4b');
    const coach=BrowserWindow.getAllWindows().find(win=>win.webContents.getURL().startsWith('http://127.0.0.1:')&&win.webContents.getURL().includes('?model='));
    if(!coach)throw new Error('Game coach window missing');
    await new Promise(resolve=>setTimeout(resolve,1000));
    const check=await coach.webContents.executeJavaScript(`({title:document.title,form:!!document.getElementById('analysis-form'),source:location.origin,models:[...document.querySelectorAll('#model option')].map(o=>o.value)})`);
    if(!check.form||!check.source.startsWith('http://127.0.0.1:'))throw new Error('Game coach page failed');
    await fs.writeFile(path.join(smokeRoot,'.smoke-game-coach.png'),(await coach.webContents.capturePage()).toPNG());
    await fs.writeFile(path.join(smokeRoot,'.smoke-game-coach.json'),JSON.stringify({ok:true,version:app.getVersion(),...check},null,2));
    app.quit();
   }else if(liveCodexSmoke)await runLiveCodexSmoke();else if(smoke) await runSmoke();
 }).catch(async error=>{console.error(error);if(smoke)await fs.writeFile(path.join(smokeRoot,'.smoke-result.json'),JSON.stringify({ok:false,error:String(error)}));else dialog.showErrorBox('Irem 시작 실패',String(error));app.exit(1);});
}



