const assert = require("node:assert/strict");
const fs = require("node:fs");
const vm = require("node:vm");
const source = fs.readFileSync(process.argv[2], "utf8");
function section(from, to) {
  const start = source.indexOf(from), end = source.indexOf(to, start);
  assert(start >= 0 && end > start, from);
  return source.slice(start, end);
}
const tags = [
  {key:"antiga", tag:"PROCESSOS JÚNIOR", color:"#0080ff"},
  {key:"atual", tag:"PROCESSOS RAFAELA", color:"#400080"},
  {key:"urgente", tag:"URGENTE", color:"#ff0000"}
];
const pending = [];
const scope = {
  MailServices:{tags:{getAllTags:()=>tags, isValidKey:k=>tags.some(t=>t.key===k),
    getTagForKey:k=>tags.find(t=>t.key===k).tag, getColorForKey:k=>tags.find(t=>t.key===k).color},
    mfn:{addListener(){}}},
  Ci:{nsMsgFolderFlags:{Virtual:1,Junk:2,Trash:4,SpecialUse:30,AllMail:32}},
  Services:{tm:{idleDispatchToMainThread:fn=>pending.push(fn)},obs:{notifyObservers(){}}}
};
vm.runInNewContext(section("function inboxLabelList(", "const pmGmailFilter") +
  "const gmailLabelStores = new Map(); let gmailLabelsStopped=false;" +
  section("function gmailServerFor(", "function gmailSearchFolder("), scope);
function account(key) {
  const server={type:"imap",key,rootFolder:{descendants:[]}};
  const folder={URI:key+"/INBOX",prettyName:"INBOX",server,flags:16,messages:[],
    getTotalMessages(){return this.messages.length;}};
  server.rootFolder.descendants.push(folder);
  return folder;
}
function message(folder,id,refs,keywords) {
  const m={folder,messageId:id,numReferences:refs.length,getStringReference:i=>refs[i],
    getStringProperty:n=>n==="keywords"?keywords:"",messageKey:folder.messages.length+1};
  folder.messages.push(m);
  return m;
}
function read(m) {
  scope.inboxMessageLabels(m);
  while(pending.length)pending.shift()();
  return Array.from(scope.inboxMessageLabels(m),t=>[t.key,t.inherited]).sort();
}
const a=account("a"), other=account("b");
const original=message(a,"origem",[],"antiga urgente");
const reassigned=message(a,"resposta",["origem"],"atual");
const independent=message(other,"resposta",["origem"],"");
assert.deepEqual(read(reassigned),[["atual",false],["urgente",true]],"a mensagem reatribuída exibe o responsável explícito e a categoria herdada");
assert.deepEqual(read(original),[["antiga",false],["urgente",false]],"o histórico mantém seu responsável explícito");
assert.deepEqual(read(independent),[],"isolamento entre contas");
const both=message(a,"dupla",["resposta"],"atual antiga");
assert.deepEqual(read(both),[["antiga",false],["atual",false],["urgente",true]],"dois responsáveis marcados explicitamente");
const inherited=message(a,"nova",["origem"],"");
assert.deepEqual(read(inherited),[["antiga",true],["atual",true],["urgente",true]],"a mensagem sem responsável conserva as etiquetas da conversa");
console.log("5 casos de etiquetas IMAP passaram");


// Tanto o botão Todas como o primeiro item do menu enviam a chave vazia.
const filtros = {tags:{tags:{antiga:true}}, unread:true, starred:true, attachment:true};
let aplicacoes = 0;
const filtro = {
  available:()=>true, accountLabels:()=>[{key:"atual", nativeKeys:["atual"], gmailKeys:[]}],
  pmGmailFilter:"responsavel", applyFilters:()=>aplicacoes++,
  win:{gFolder:{server:{key:"conta"}}, quickFilterBar:{setFilterValue:(nome,valor)=>{filtros[nome]=valor;}}}
};
vm.runInNewContext(section("function setOwner(", "function syncOwners("), filtro);
filtro.setOwner("atual");
assert.equal(filtros.responsavel.key, "atual");
assert.equal(filtros.tags, null);
filtro.setOwner("inexistente");
assert.equal(filtros.responsavel.key, "atual");
filtro.setOwner("");
assert.equal(filtros.responsavel, null, "Todas deve limpar a seleção por responsável");
assert.equal(filtros.unread, true, "limpar o responsável preserva Não lidos");
assert.equal(filtros.starred, true, "limpar o responsável preserva Sinalizados");
assert.equal(filtros.attachment, true, "limpar o responsável preserva Com anexos");
assert.equal(aplicacoes, 2, "o filtro só muda ao escolher um responsável válido ou Todas");
console.log("Filtro por responsável aplicado e removido");
