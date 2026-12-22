import { contextBridge, ipcRenderer } from 'electron';
import type { DesktopAPI, DesktopEvent } from '../src/desktop.js';
const api: DesktopAPI = {
 tasks:{snapshot:()=>ipcRenderer.invoke('irem:queue-snapshot'),add:(prompt,preset,when,enable)=>ipcRenderer.invoke('irem:queue-add',prompt,preset,when,enable),enable:value=>ipcRenderer.invoke('irem:queue-enable',value),cancel:id=>ipcRenderer.invoke('irem:queue-cancel',id),reschedule:(id,when)=>ipcRenderer.invoke('irem:queue-reschedule',id,when),retry:id=>ipcRenderer.invoke('irem:queue-retry',id),check:()=>ipcRenderer.invoke('irem:queue-check'),open:prompt=>ipcRenderer.invoke('irem:queue-open',prompt)},
 updates:{status:()=>ipcRenderer.invoke('irem:update-status'),configure:(url,automatic)=>ipcRenderer.invoke('irem:update-configure',url,automatic),check:()=>ipcRenderer.invoke('irem:update-check'),importFile:()=>ipcRenderer.invoke('irem:update-import'),download:()=>ipcRenderer.invoke('irem:update-download'),cancel:()=>ipcRenderer.invoke('irem:update-cancel'),install:()=>ipcRenderer.invoke('irem:update-install'),showFolder:()=>ipcRenderer.invoke('irem:update-folder')},
 platform:process.platform,
 showGameCoach:()=>ipcRenderer.invoke('irem:game-coach'),
 workspace:{
 snapshot:()=>ipcRenderer.invoke('irem:ws-snapshot'),features:value=>ipcRenderer.invoke('irem:ws-features',value),saveMessages:(id,generation,messages)=>ipcRenderer.invoke('irem:ws-save',id,generation,messages),
 createRoom:name=>ipcRenderer.invoke('irem:ws-create',name),selectRoom:id=>ipcRenderer.invoke('irem:ws-select',id),renameRoom:(id,name)=>ipcRenderer.invoke('irem:ws-rename',id,name),deleteRoom:id=>ipcRenderer.invoke('irem:ws-delete',id),clearHistory:()=>ipcRenderer.invoke('irem:ws-clear'),search:q=>ipcRenderer.invoke('irem:ws-search',q),
 favoriteProject:(p,pinned,name)=>ipcRenderer.invoke('irem:ws-favorite',p,pinned,name),openProject:p=>ipcRenderer.invoke('irem:ws-open-project',p),chooseProject:()=>ipcRenderer.invoke('irem:ws-choose'),
 importDocuments:()=>ipcRenderer.invoke('irem:ws-documents'),addNote:(title,text)=>ipcRenderer.invoke('irem:ws-note',title,text),document:id=>ipcRenderer.invoke('irem:ws-document',id),toggleDocument:(id,on)=>ipcRenderer.invoke('irem:ws-document-toggle',id,on),deleteDocument:id=>ipcRenderer.invoke('irem:ws-document-delete',id),clearDocuments:()=>ipcRenderer.invoke('irem:ws-documents-clear'),
 exportData:()=>ipcRenderer.invoke('irem:ws-export'),importData:()=>ipcRenderer.invoke('irem:ws-import'),checkpoints:()=>ipcRenderer.invoke('irem:ws-checkpoints'),changes:id=>ipcRenderer.invoke('irem:ws-changes',id),previewChange:(id,file)=>ipcRenderer.invoke('irem:ws-preview',id,file),restore:(id,files)=>ipcRenderer.invoke('irem:ws-restore',id,files)
 },
 role: process.argv.includes('--irem-pet') ? 'pet' : process.argv.includes('--irem-github')?'github':process.argv.includes('--irem-settings') ? 'settings' : 'chat',
 showGitHub:()=>ipcRenderer.invoke('irem:github-show'),
 github:{
   health:()=>ipcRenderer.invoke('irem:gh-health'),login:()=>ipcRenderer.invoke('irem:gh-login'),cancel:()=>ipcRenderer.invoke('irem:gh-cancel'),repos:page=>ipcRenderer.invoke('irem:gh-repos',page),
   status:()=>ipcRenderer.invoke('irem:gh-status'),connect:()=>ipcRenderer.invoke('irem:gh-connect'),use:repo=>ipcRenderer.invoke('irem:gh-use',repo),clone:repo=>ipcRenderer.invoke('irem:gh-clone',repo),init:()=>ipcRenderer.invoke('irem:gh-init'),
   commit:(message,files)=>ipcRenderer.invoke('irem:gh-commit',message,files),diff:file=>ipcRenderer.invoke('irem:gh-diff',file),push:()=>ipcRenderer.invoke('irem:gh-push'),pull:()=>ipcRenderer.invoke('irem:gh-pull'),fetch:()=>ipcRenderer.invoke('irem:gh-fetch'),
   switchBranch:(branch,create)=>ipcRenderer.invoke('irem:gh-branch',branch,create),identity:(name,email)=>ipcRenderer.invoke('irem:gh-identity',name,email),create:(name,description,visibility)=>ipcRenderer.invoke('irem:gh-create',name,description,visibility),
   edit:input=>ipcRenderer.invoke('irem:gh-edit',input),link:repo=>ipcRenderer.invoke('irem:gh-link',repo),open:repo=>ipcRenderer.invoke('irem:gh-open',repo),
   onEvent:callback=>{const listener=(_:Electron.IpcRendererEvent,event:any)=>callback(event);ipcRenderer.on('irem:github-event',listener);return()=>ipcRenderer.removeListener('irem:github-event',listener);}
 },
 snapshot: () => ipcRenderer.invoke('irem:snapshot'),
 setChatExpanded:expanded=>ipcRenderer.invoke('irem:chat-expanded',expanded),
 setCodexApproval:mode=>ipcRenderer.invoke('irem:codex-approval',mode),
 codexModels:()=>ipcRenderer.invoke('irem:codex-models'),saveCodexPresets:presets=>ipcRenderer.invoke('irem:codex-presets',presets),selectCodexPreset:id=>ipcRenderer.invoke('irem:codex-preset',id),
 saveLocalPresets:presets=>ipcRenderer.invoke('irem:local-presets',presets),selectLocalPreset:id=>ipcRenderer.invoke('irem:local-preset',id),localResources:()=>ipcRenderer.invoke('irem:local-resources'),unloadLocalModel:model=>ipcRenderer.invoke('irem:local-unload',model),pullLocalModel:model=>ipcRenderer.invoke('irem:local-pull',model),
 webSearchStatus:()=>ipcRenderer.invoke('irem:web-status'),configureWebSearch:(enabled,key)=>ipcRenderer.invoke('irem:web-configure',enabled,key),clearWebSearchKey:()=>ipcRenderer.invoke('irem:web-clear'),openLink:url=>ipcRenderer.invoke('irem:open-link',url),
 ollamaStatus:()=>ipcRenderer.invoke('irem:ollama-status'),installOllama:()=>ipcRenderer.invoke('irem:ollama-install'),connectOllama:()=>ipcRenderer.invoke('irem:ollama-connect'),
 act:key=>ipcRenderer.invoke('irem:act',key),
 setSkin:skin=>ipcRenderer.invoke('irem:skin',skin),
 localModels:()=>ipcRenderer.invoke('irem:local-models'),selectLocalModel:model=>ipcRenderer.invoke('irem:local-model',model),localChat:(prompt,preset,search)=>ipcRenderer.invoke('irem:local-chat',prompt,preset,search),resetLocalChat:()=>ipcRenderer.invoke('irem:local-reset'),
 choose: kind => ipcRenderer.invoke('irem:choose', kind),
 checkCodex: () => ipcRenderer.invoke('irem:check'), login: () => ipcRenderer.invoke('irem:login'),
 logout: () => ipcRenderer.invoke('irem:logout'), usage: () => ipcRenderer.invoke('irem:usage'),
 send: (prompt,preset) => ipcRenderer.invoke('irem:send', prompt,preset), cancel: () => ipcRenderer.invoke('irem:cancel'),
 approve: (id, accept) => ipcRenderer.invoke('irem:approve', id, accept), diff: () => ipcRenderer.invoke('irem:diff'),
 unity: mode => ipcRenderer.invoke('irem:unity', mode), showChat: () => ipcRenderer.invoke('irem:show'),
 hideChat: () => ipcRenderer.invoke('irem:hide'), quit: () => ipcRenderer.invoke('irem:quit'),
 showSettings: () => ipcRenderer.invoke('irem:settings'),
 drag: phase => ipcRenderer.send('irem:drag', phase),
 setPetInteractive: interactive => ipcRenderer.send('irem:pet-interactive',interactive),
 onEvent: callback => {
   const listener = (_: Electron.IpcRendererEvent, event: DesktopEvent) => callback(event);
   ipcRenderer.on('irem:event', listener);
   return () => { ipcRenderer.removeListener('irem:event', listener); };
 }
};
contextBridge.exposeInMainWorld('desktop', api);
ipcRenderer.send('irem:preload-ready', {isolated:process.contextIsolated,sandboxed:process.sandboxed});
