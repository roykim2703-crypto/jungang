import {app,BrowserWindow,utilityProcess,shell,session} from 'electron';
import path from 'node:path';
import {childEnv} from './processes.cjs';

let window:BrowserWindow|undefined;
let child:Electron.UtilityProcess|undefined;
let origin='';
let starting:Promise<string>|undefined;

async function ensureServer():Promise<string>{
 if(child&&origin)return origin;
 if(starting)return starting;
 starting=new Promise<string>((resolve,reject)=>{
  const entry=path.join(app.isPackaged?process.resourcesPath:app.getAppPath(),'opgg-coach','server.mjs');
  const processChild=utilityProcess.fork(entry,[],{serviceName:'Irem OP.GG Coach',stdio:'pipe',env:{...childEnv(),COACH_PORT:'0',COACH_EMBEDDED:'1'}});
  child=processChild;let ready=false;
  const timer=setTimeout(()=>{processChild.kill();reject(new Error('게임 코치 시작 시간이 초과됐어요.'));},20000);
  processChild.stdout?.on('data',()=>{});processChild.stderr?.on('data',data=>console.warn('Game coach:',data.toString().slice(0,500)));
  processChild.on('message',(message:unknown)=>{
   const value=message as {type?:string;port?:number};
   if(!ready&&value?.type==='ready'&&typeof value.port==='number'&&Number.isInteger(value.port)&&value.port>=1024&&value.port<=65535){ready=true;clearTimeout(timer);origin=`http://127.0.0.1:${value.port}`;resolve(origin);}
  });
  processChild.once('exit',()=>{clearTimeout(timer);if(child===processChild){child=undefined;origin='';if(window&&!window.isDestroyed())window.destroy();window=undefined;}if(!ready)reject(new Error('게임 코치 실행을 시작하지 못했어요.'));});
 });
 try{return await starting;}finally{starting=undefined;}
}
export async function openGameCoach(model:string){
 if(window&&!window.isDestroyed()){window.restore();window.show();window.focus();return;}
 const base=await ensureServer();
 if(window&&!window.isDestroyed()){window.show();window.focus();return;}
 const isolated=session.fromPartition('irem-game-coach');
 isolated.setPermissionRequestHandler((_webContents,_permission,callback)=>callback(false));
 isolated.setPermissionCheckHandler(()=>false);
 const win=new BrowserWindow({title:'도와줘요! 이렘씨!! · OP.GG 게임 코치',width:1220,height:850,minWidth:700,minHeight:600,show:false,backgroundColor:'#0b0e14',autoHideMenuBar:true,
  webPreferences:{partition:'irem-game-coach',contextIsolation:true,nodeIntegration:false,sandbox:true,webSecurity:true}});
 window=win;
 win.webContents.setWindowOpenHandler(({url})=>{try{const target=new URL(url);if(target.protocol==='https:'&&(target.hostname==='op.gg'||target.hostname.endsWith('.op.gg')))void shell.openExternal(target.href);}catch{}return {action:'deny'};});
 win.webContents.on('will-navigate',(event,url)=>{if(new URL(url).origin!==base)event.preventDefault();});
 win.on('closed',()=>{if(window===win)window=undefined;});
 await win.loadURL(`${base}/?model=${encodeURIComponent(model)}`);
 if(!win.isDestroyed()){win.show();win.focus();}
}
export function closeGameCoach(){if(window&&!window.isDestroyed())window.destroy();window=undefined;child?.kill();child=undefined;origin='';}
