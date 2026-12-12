async function render(){
 const [sync,local]=await Promise.all([
  chrome.storage.sync.get(["attendants","companyName"]),
  chrome.storage.local.get(["attendantName","activeAttendantId","enabled"])
 ]);
 const people=Array.isArray(sync.attendants)?sync.attendants:[];
 const active=people.find(x=>x.id===local.activeAttendantId);
 const name=active?.name||local.attendantName||"";
 const en=document.getElementById("enabled");
 document.getElementById("who").textContent=[name,sync.companyName].filter(Boolean).join(" • ")||"Atendente não configurado";
 en.checked=local.enabled!==false;
}
document.getElementById("enabled").addEventListener("change",e=>chrome.storage.local.set({enabled:e.target.checked}));
document.getElementById("options").addEventListener("click",()=>chrome.runtime.openOptionsPage());
chrome.storage.onChanged.addListener(()=>render());
render();
