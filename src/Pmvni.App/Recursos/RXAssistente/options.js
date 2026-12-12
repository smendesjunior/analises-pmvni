const SYNC_DEFAULTS={
  attendants:[],
  companyName:"",
  signatureEnabled:true,
  signatureTemplate:"Atendimento: {atendente} | {empresa}",
  signatureCooldownMinutes:0,
  signatureEveryMessages:1,
  conversationResetMinutes:30,
  shortcuts:[{label:"📍 Endereço",text:""},{label:"📞 Telefone",text:""},{label:"🌐 Site",text:""},{label:"📄 Catálogo",text:""}]
};
const LOCAL_DEFAULTS={enabled:true,activeAttendantId:"",attendantName:""};
const SYNC_KEYS=Object.keys(SYNC_DEFAULTS);
let shortcuts=[];
let attendants=[];
let activeAttendantId="";

function esc(s){return String(s??"").replace(/[&<>\"]/g,c=>({"&":"&amp;","<":"&lt;",">":"&gt;",'"':"&quot;"}[c]));}
function uid(){return `att_${Date.now().toString(36)}_${Math.random().toString(36).slice(2,8)}`;}
function normalizeAttendants(list){
  if(!Array.isArray(list)) return [];
  return list.map(x=>({id:String(x?.id||uid()),name:String(x?.name||"").trim()})).filter(x=>x.name);
}

async function ensureSyncInitialized(){
  const sync=await chrome.storage.sync.get([...SYNC_KEYS,"rxSyncInitialized"]);
  if(sync.rxSyncInitialized) return sync;
  const hasSyncData=SYNC_KEYS.some(k=>Object.prototype.hasOwnProperty.call(sync,k));
  if(hasSyncData){
    await chrome.storage.sync.set({rxSyncInitialized:true});
    return {...sync,rxSyncInitialized:true};
  }
  const legacy=await chrome.storage.local.get([...SYNC_KEYS,"attendantName","attendants"]);
  const seed={};
  for(const k of SYNC_KEYS){
    if(Object.prototype.hasOwnProperty.call(legacy,k)) seed[k]=legacy[k];
    else seed[k]=SYNC_DEFAULTS[k];
  }
  if((!Array.isArray(seed.attendants)||!seed.attendants.length) && String(legacy.attendantName||"").trim()){
    seed.attendants=[{id:uid(),name:String(legacy.attendantName).trim()}];
  }
  seed.rxSyncInitialized=true;
  await chrome.storage.sync.set(seed);
  return seed;
}

function renderAttendants(){
  const box=document.getElementById("attendantList");
  box.innerHTML="";
  if(!attendants.length){
    const empty=document.createElement("div");
    empty.className="notice";
    empty.textContent="Nenhum atendente cadastrado. Clique em + Adicionar atendente.";
    box.appendChild(empty);
    return;
  }
  attendants.forEach((x,i)=>{
    const row=document.createElement("div");
    row.className="shortcut";
    row.innerHTML=`<input class="an" value="${esc(x.name)}" placeholder="Nome do atendente"><button class="btn danger" type="button">Excluir</button>`;
    row.querySelector(".an").addEventListener("input",e=>{attendants[i].name=e.target.value;});
    row.querySelector("button").addEventListener("click",()=>{
      const removed=attendants[i];
      attendants.splice(i,1);
      if(removed?.id===activeAttendantId) activeAttendantId=attendants[0]?.id||"";
      renderAttendants();
    });
    box.appendChild(row);
  });
}

let draggedShortcutIndex=null;

function moveShortcut(from,to){
  if(from===to || from<0 || to<0 || from>=shortcuts.length || to>=shortcuts.length) return;
  const [item]=shortcuts.splice(from,1);
  shortcuts.splice(to,0,item);
}

function renderShortcuts(){
  const box=document.getElementById("shortcutList");box.innerHTML="";
  shortcuts.forEach((x,i)=>{
    const row=document.createElement("div");
    row.className="shortcut shortcut-sortable";
    row.dataset.index=String(i);
    row.innerHTML=`<span class="shortcut-drag" draggable="true" title="Arraste para reorganizar" aria-label="Arraste para reorganizar">⋮⋮</span><div class="shortcut-fields"><input class="sl" value="${esc(x.label)}" placeholder="Nome do atalho"><textarea class="st" placeholder="Texto ou link">${esc(x.text)}</textarea></div><button class="btn danger" type="button">Excluir</button>`;

    row.querySelector(".sl").addEventListener("input",e=>shortcuts[i].label=e.target.value);
    row.querySelector(".st").addEventListener("input",e=>shortcuts[i].text=e.target.value);
    row.querySelector("button").addEventListener("click",()=>{shortcuts.splice(i,1);renderShortcuts();});

    const handle=row.querySelector(".shortcut-drag");
    handle.addEventListener("dragstart",e=>{
      draggedShortcutIndex=i;
      row.classList.add("dragging");
      e.dataTransfer.effectAllowed="move";
      e.dataTransfer.setData("text/plain",String(i));
    });
    handle.addEventListener("dragend",()=>{
      draggedShortcutIndex=null;
      document.querySelectorAll("#shortcutList .shortcut-sortable").forEach(el=>el.classList.remove("dragging","drag-over-before","drag-over-after"));
    });
    row.addEventListener("dragover",e=>{
      if(draggedShortcutIndex===null || draggedShortcutIndex===i) return;
      e.preventDefault();
      e.dataTransfer.dropEffect="move";
      const r=row.getBoundingClientRect();
      const after=e.clientY>r.top+r.height/2;
      row.classList.toggle("drag-over-before",!after);
      row.classList.toggle("drag-over-after",after);
    });
    row.addEventListener("dragleave",()=>row.classList.remove("drag-over-before","drag-over-after"));
    row.addEventListener("drop",e=>{
      if(draggedShortcutIndex===null) return;
      e.preventDefault();
      const from=draggedShortcutIndex;
      const r=row.getBoundingClientRect();
      const after=e.clientY>r.top+r.height/2;
      let to=i+(after?1:0);
      // Ajusta o índice porque o item de origem é removido antes da inserção.
      if(from<to) to--;
      to=Math.max(0,Math.min(to,shortcuts.length-1));
      moveShortcut(from,to);
      draggedShortcutIndex=null;
      renderShortcuts();
    });

    box.appendChild(row);
  });
}

async function render(){
  const syncRaw=await ensureSyncInitialized();
  const localRaw=await chrome.storage.local.get(Object.keys(LOCAL_DEFAULTS));
  const d={...SYNC_DEFAULTS,...syncRaw,...LOCAL_DEFAULTS,...localRaw};
  attendants=normalizeAttendants(d.attendants);
  activeAttendantId=String(d.activeAttendantId||"");
  if(!attendants.some(x=>x.id===activeAttendantId)) activeAttendantId=attendants[0]?.id||"";
  document.getElementById("companyName").value=d.companyName||"";
  document.getElementById("signatureTemplate").value=d.signatureTemplate||"";
  for(const k of ["signatureCooldownMinutes","signatureEveryMessages","conversationResetMinutes"]) document.getElementById(k).value=Number.isFinite(Number(d[k]))?d[k]:SYNC_DEFAULTS[k];
  document.getElementById("enabled").checked=d.enabled!==false;
  document.getElementById("signatureEnabled").checked=!!d.signatureEnabled;
  shortcuts=Array.isArray(d.shortcuts)?d.shortcuts:SYNC_DEFAULTS.shortcuts;
  renderAttendants();
  renderShortcuts();
}

document.getElementById("addAttendant").addEventListener("click",()=>{
  const id=uid();
  attendants.push({id,name:""});
  if(!activeAttendantId) activeAttendantId=id;
  renderAttendants();
  setTimeout(()=>document.querySelectorAll("#attendantList .an")[attendants.length-1]?.focus(),0);
});

document.getElementById("addShortcut").addEventListener("click",()=>{shortcuts.push({label:"Novo atalho",text:""});renderShortcuts();});

document.getElementById("save").addEventListener("click",async()=>{
  attendants=attendants.map(x=>({id:x.id||uid(),name:String(x.name||"").trim()})).filter(x=>x.name);
  if(!attendants.some(x=>x.id===activeAttendantId)) activeAttendantId=attendants[0]?.id||"";
  const active=attendants.find(x=>x.id===activeAttendantId);
  const syncData={
    attendants,
    companyName:document.getElementById("companyName").value,
    signatureTemplate:document.getElementById("signatureTemplate").value,
    shortcuts,
    signatureEnabled:document.getElementById("signatureEnabled").checked,
    rxSyncInitialized:true
  };
  for(const k of ["signatureCooldownMinutes","signatureEveryMessages","conversationResetMinutes"]) syncData[k]=Math.max(0,parseInt(document.getElementById(k).value||"0",10)||0);
  const previousLocal=await chrome.storage.local.get(["activeAttendantId"]);
  const attendantChanged=String(previousLocal.activeAttendantId||"")!==String(activeAttendantId||"");
  const localData={
    enabled:document.getElementById("enabled").checked,
    activeAttendantId,
    attendantName:active?.name||""
  };
  // Se a troca de atendente ocorreu por aqui (por exemplo, exclusão do atendente ativo),
  // zera os estados de atendimento para a nova pessoa começar do início.
  if(attendantChanged){
    localData.signatureConversationStates={};
    localData.signatureConversationAliases={};
    localData.signatureStateSchema="contact-label-v1";
  }
  await Promise.all([chrome.storage.sync.set(syncData),chrome.storage.local.set(localData)]);
  const m=document.getElementById("saveMsg");m.textContent="Salvo e sincronizado.";setTimeout(()=>m.textContent="",1800);
  const backupPrefs=await chrome.storage.local.get(["googleAutoBackupEnabled"]);
  if(backupPrefs.googleAutoBackupEnabled!==false){
    try{
      const r=await chrome.runtime.sendMessage({type:"RX_GOOGLE_BACKUP",interactive:false});
      if(r?.ok!==false){ setGoogleMsg("Configurações salvas e backup atualizado no Google Drive.","ok"); await refreshGoogleStatus(); }
    }catch(_){ /* Sem autorização Google: o save normal continua funcionando. */ }
  }
  renderAttendants();
});



function formatDateTime(value){
  if(!value) return "";
  try{return new Intl.DateTimeFormat("pt-BR",{dateStyle:"short",timeStyle:"medium"}).format(new Date(value));}catch(_){return String(value);}
}

function setGoogleMsg(text,type=""){
  const el=document.getElementById("googleBackupMsg");
  if(!el) return;
  el.textContent=text||"";
  el.className=`muted ${type}`.trim();
}

async function refreshGoogleStatus(){
  const pill=document.getElementById("googleStatusPill");
  const notice=document.getElementById("googleOauthNotice");
  const info=document.getElementById("googleBackupInfo");
  const connect=document.getElementById("googleConnect");
  const backup=document.getElementById("googleBackupNow");
  const restore=document.getElementById("googleRestore");
  const disconnect=document.getElementById("googleDisconnect");
  if(!pill) return;
  let status;
  try{status=await chrome.runtime.sendMessage({type:"RX_GOOGLE_STATUS"});}catch(e){status={ok:false,error:String(e)};}
  if(status?.configured===false){
    pill.textContent="Falta ativar OAuth"; pill.className="pill disconnected";
    notice.style.display="block";
    notice.innerHTML="O recurso já está pronto, mas falta vincular o <b>ID OAuth do Google</b> à extensão antes do primeiro uso. Depois disso, o botão Conectar com Google passa a funcionar.";
    connect.disabled=true;backup.disabled=true;restore.disabled=true;disconnect.disabled=true;
  }else{
    notice.style.display="none";
    const connected=!!status?.connected;
    pill.textContent=connected?"Google conectado":"Google não conectado";
    pill.className=`pill ${connected?"connected":"disconnected"}`;
    connect.disabled=false;
    backup.disabled=!connected;
    restore.disabled=!connected;
    disconnect.disabled=!connected;
  }
  const lines=[];
  const backupTime=status?.backup?.modifiedTime||status?.googleLastBackupAt;
  if(backupTime) lines.push(`Último backup: ${formatDateTime(backupTime)}`);
  if(status?.googleLastRestoreAt) lines.push(`Última restauração neste computador: ${formatDateTime(status.googleLastRestoreAt)}`);
  info.textContent=lines.join(" • ")||"Nenhum backup registrado ainda.";
  const local=await chrome.storage.local.get(["googleAutoBackupEnabled"]);
  document.getElementById("googleAutoBackup").checked=local.googleAutoBackupEnabled!==false;
}

async function googleAction(message,busyText){
  setGoogleMsg(busyText||"Aguarde...");
  const response=await chrome.runtime.sendMessage(message);
  if(response?.ok===false) throw new Error(response.error||"Não foi possível concluir a operação.");
  return response;
}

document.getElementById("googleAutoBackup").addEventListener("change",async e=>{
  await chrome.storage.local.set({googleAutoBackupEnabled:e.target.checked});
  setGoogleMsg(e.target.checked?"Backup automático ativado.":"Backup automático desativado.","ok");
});

document.getElementById("googleConnect").addEventListener("click",async()=>{
  try{
    setGoogleMsg("Abrindo a seleção de conta do Google...");
    const r=await chrome.runtime.sendMessage({type:"RX_GOOGLE_CONNECT_SELECT"});
    if(r?.ok===false) throw new Error(r.error||"Falha ao conectar.");
    setGoogleMsg("Conta Google conectada. Agora você pode salvar ou restaurar o backup.","ok");
    await refreshGoogleStatus();
  }catch(e){setGoogleMsg(String(e?.message||e),"bad");}
});

document.getElementById("googleBackupNow").addEventListener("click",async()=>{
  try{
    await googleAction({type:"RX_GOOGLE_BACKUP",interactive:true},"Salvando backup no Google Drive...");
    setGoogleMsg("Backup salvo no Google Drive.","ok");
    await refreshGoogleStatus();
  }catch(e){setGoogleMsg(String(e?.message||e),"bad");}
});

document.getElementById("googleRestore").addEventListener("click",async()=>{
  if(!confirm("Restaurar o backup do Google Drive? Isso substituirá atendentes, assinatura, regras e atalhos sincronizados e a alteração poderá chegar aos outros computadores deste perfil Chrome.")) return;
  try{
    const r=await googleAction({type:"RX_GOOGLE_RESTORE"},"Restaurando backup...");
    setGoogleMsg(`Backup restaurado${r?.savedAt?` (salvo em ${formatDateTime(r.savedAt)})`:""}.`,"ok");
    await render();
    await refreshGoogleStatus();
  }catch(e){setGoogleMsg(String(e?.message||e),"bad");}
});

document.getElementById("googleDisconnect").addEventListener("click",async()=>{
  try{
    await googleAction({type:"RX_GOOGLE_DISCONNECT"},"Desconectando...");
    setGoogleMsg("Conta Google desconectada deste perfil do Chrome.","ok");
    await refreshGoogleStatus();
  }catch(e){setGoogleMsg(String(e?.message||e),"bad");}
});


chrome.storage.onChanged.addListener((changes,area)=>{
  if(area==="sync") render();
refreshGoogleStatus();
});
render();
refreshGoogleStatus();
