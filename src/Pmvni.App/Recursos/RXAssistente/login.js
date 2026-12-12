const $=id=>document.getElementById(id);

function show(view){
  for(const id of ["loginView","connectedView","oauthView"]) $(id).hidden=id!==view;
}
function msg(id,text,type=""){
  const el=$(id); el.textContent=text||""; el.className=`login-msg ${type}`.trim();
}
async function status(){
  try{return await chrome.runtime.sendMessage({type:"RX_GOOGLE_STATUS"});}
  catch(e){return {ok:false,error:String(e?.message||e)};}
}
async function refresh(){
  const s=await status();
  if(s?.configured===false){show("oauthView");return;}
  if(s?.connected){show("connectedView");return;}
  show("loginView");
}

$("googleLogin").addEventListener("click",async()=>{
  const btn=$("googleLogin");
  btn.disabled=true;
  msg("loginMsg","Abrindo o Google para você escolher a conta...");
  try{
    const r=await chrome.runtime.sendMessage({type:"RX_GOOGLE_CONNECT_SELECT"});
    if(r?.ok===false) throw new Error(r.error||"Não foi possível conectar.");
    msg("loginMsg","Conta conectada.","ok");
    await refresh();
  }catch(e){msg("loginMsg",String(e?.message||e),"bad");}
  finally{btn.disabled=false;}
});

$("continueLocal").addEventListener("click",()=>location.href="options.html");
$("oauthContinue").addEventListener("click",()=>location.href="options.html");
$("openSettings").addEventListener("click",()=>location.href="options.html");

$("restoreNow").addEventListener("click",async()=>{
  const btn=$("restoreNow"); btn.disabled=true;
  msg("connectedMsg","Restaurando backup...");
  try{
    const r=await chrome.runtime.sendMessage({type:"RX_GOOGLE_RESTORE"});
    if(r?.ok===false) throw new Error(r.error||"Não foi possível restaurar.");
    msg("connectedMsg","Backup restaurado. Abrindo configurações...","ok");
    setTimeout(()=>location.href="options.html",550);
  }catch(e){msg("connectedMsg",String(e?.message||e),"bad");}
  finally{btn.disabled=false;}
});

$("changeAccount").addEventListener("click",async()=>{
  const btn=$("changeAccount"); btn.disabled=true;
  msg("connectedMsg","Abrindo o seletor de contas do Google...");
  try{
    const r=await chrome.runtime.sendMessage({type:"RX_GOOGLE_CONNECT_SELECT"});
    if(r?.ok===false) throw new Error(r.error||"Não foi possível trocar a conta.");
    msg("connectedMsg","Conta Google alterada.","ok");
    await refresh();
  }catch(e){
    msg("connectedMsg",String(e?.message||e),"bad");
  }finally{
    btn.disabled=false;
  }
});

refresh();
