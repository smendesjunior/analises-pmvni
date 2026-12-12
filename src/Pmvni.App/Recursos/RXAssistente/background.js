const DRIVE_SCOPE = "https://www.googleapis.com/auth/drive.appdata";
const GOOGLE_WEB_CLIENT_ID = "640311710321-cjqmlbefkq24hq7eio7o92s7gfapv7pt.apps.googleusercontent.com";
const BACKUP_NAME = "rx-assistente-backup.json";
const TOKEN_KEY = "googleManualAccessToken";
const TOKEN_EXPIRY_KEY = "googleManualTokenExpiresAt";
const BACKUP_SYNC_KEYS = [
  "attendants","companyName","signatureEnabled","signatureTemplate",
  "signatureCooldownMinutes","signatureEveryMessages","conversationResetMinutes",
  "shortcuts","rxSyncInitialized"
];

function oauthConfigured() {
  return !!GOOGLE_WEB_CLIENT_ID && GOOGLE_WEB_CLIENT_ID.endsWith(".apps.googleusercontent.com");
}

function randomState() {
  const bytes = new Uint8Array(24);
  crypto.getRandomValues(bytes);
  return Array.from(bytes, b => b.toString(16).padStart(2, "0")).join("");
}

async function clearManualToken(clearBackupMeta = false) {
  const keys = [TOKEN_KEY, TOKEN_EXPIRY_KEY];
  if (clearBackupMeta) {
    keys.push("googleLastBackupAt","googleLastRestoreAt","googleBackupFileId");
  }
  await chrome.storage.local.remove(keys);
}

async function cachedToken() {
  const data = await chrome.storage.local.get([TOKEN_KEY, TOKEN_EXPIRY_KEY]);
  const token = data[TOKEN_KEY];
  const expiresAt = Number(data[TOKEN_EXPIRY_KEY] || 0);
  if (!token || !expiresAt || expiresAt <= Date.now() + 60000) return null;
  return token;
}

async function launchGoogleOAuth(interactive = true, forceChooser = false) {
  if (!oauthConfigured()) {
    throw new Error("O login Google ainda não está configurado.");
  }

  const redirectUri = chrome.identity.getRedirectURL();
  const state = randomState();
  const params = new URLSearchParams({
    client_id: GOOGLE_WEB_CLIENT_ID,
    redirect_uri: redirectUri,
    response_type: "token",
    scope: DRIVE_SCOPE,
    include_granted_scopes: "true",
    state
  });

  if (forceChooser) params.set("prompt", "select_account");
  else if (!interactive) params.set("prompt", "none");

  const authUrl = `https://accounts.google.com/o/oauth2/v2/auth?${params.toString()}`;

  let responseUrl;
  try {
    responseUrl = await chrome.identity.launchWebAuthFlow({
      url: authUrl,
      interactive,
      abortOnLoadForNonInteractive: false,
      timeoutMsForNonInteractive: 10000
    });
  } catch (e) {
    const raw = String(e?.message || e || "");
    if (!interactive) throw new Error("A sessão Google precisa ser renovada.");
    throw new Error(raw || "Não foi possível abrir o seletor de conta Google.");
  }

  if (!responseUrl) throw new Error("O Google não retornou a autorização.");

  const u = new URL(responseUrl);
  const hash = new URLSearchParams((u.hash || "").replace(/^#/, ""));
  const query = u.searchParams;
  const returnedState = hash.get("state") || query.get("state");
  if (returnedState !== state) throw new Error("Falha de segurança ao validar o login Google.");

  const error = hash.get("error") || query.get("error");
  if (error) {
    const desc = hash.get("error_description") || query.get("error_description") || error;
    throw new Error(`Google OAuth: ${desc}`);
  }

  const token = hash.get("access_token") || query.get("access_token");
  if (!token) throw new Error("O Google não retornou um token de acesso.");

  const expiresIn = Math.max(60, Number(hash.get("expires_in") || query.get("expires_in") || 3600));
  const expiresAt = Date.now() + expiresIn * 1000;
  await chrome.storage.local.set({
    [TOKEN_KEY]: token,
    [TOKEN_EXPIRY_KEY]: expiresAt
  });
  return token;
}

async function getGoogleToken(interactive = false, forceChooser = false) {
  if (!forceChooser) {
    const token = await cachedToken();
    if (token) return token;
  }
  return launchGoogleOAuth(interactive, forceChooser);
}

async function googleFetch(url, init = {}, interactive = false, retry = true) {
  const token = await getGoogleToken(interactive, false);
  const headers = new Headers(init.headers || {});
  headers.set("Authorization", `Bearer ${token}`);
  const response = await fetch(url, {...init, headers});
  if (response.status === 401 && retry) {
    await clearManualToken(false);
    return googleFetch(url, init, interactive, false);
  }
  return response;
}

async function parseJsonSafe(response) {
  const text = await response.text();
  if (!text) return {};
  try { return JSON.parse(text); } catch (_) { return {raw:text}; }
}

async function ensureOk(response, action) {
  if (response.ok) return response;
  const data = await parseJsonSafe(response);
  const msg = data?.error?.message || data?.raw || `${response.status} ${response.statusText}`;
  throw new Error(`${action}: ${msg}`);
}

async function findBackupFile(interactive = false) {
  const q = encodeURIComponent(`name='${BACKUP_NAME}' and trashed=false`);
  const url = `https://www.googleapis.com/drive/v3/files?spaces=appDataFolder&q=${q}&fields=files(id,name,modifiedTime)&pageSize=10`;
  const response = await googleFetch(url, {method:"GET"}, interactive);
  await ensureOk(response, "Não foi possível localizar o backup");
  const data = await response.json();
  const files = Array.isArray(data.files) ? data.files : [];
  files.sort((a,b)=>String(b.modifiedTime||"").localeCompare(String(a.modifiedTime||"")));
  return files[0] || null;
}

async function getFileMeta(fileId, interactive = false) {
  const url = `https://www.googleapis.com/drive/v3/files/${encodeURIComponent(fileId)}?fields=id,name,modifiedTime`;
  const response = await googleFetch(url, {method:"GET"}, interactive);
  await ensureOk(response, "Não foi possível consultar o backup");
  return response.json();
}

async function createBackupFile(interactive = false) {
  const response = await googleFetch(
    "https://www.googleapis.com/drive/v3/files?fields=id,name,modifiedTime",
    {
      method:"POST",
      headers:{"Content-Type":"application/json; charset=UTF-8"},
      body:JSON.stringify({name:BACKUP_NAME,parents:["appDataFolder"],mimeType:"application/json"})
    },
    interactive
  );
  await ensureOk(response, "Não foi possível criar o arquivo de backup");
  return response.json();
}

async function uploadBackupContent(fileId, payload, interactive = false) {
  const response = await googleFetch(
    `https://www.googleapis.com/upload/drive/v3/files/${encodeURIComponent(fileId)}?uploadType=media`,
    {
      method:"PATCH",
      headers:{"Content-Type":"application/json; charset=UTF-8"},
      body:JSON.stringify(payload)
    },
    interactive
  );
  await ensureOk(response, "Não foi possível salvar o backup");
}

async function saveBackup(interactive = false) {
  const sync = await chrome.storage.sync.get(BACKUP_SYNC_KEYS);
  const payload = {
    schema:1,
    extension:"RX Assistente para WhatsApp Web",
    extensionVersion:chrome.runtime.getManifest().version,
    savedAt:new Date().toISOString(),
    sync
  };
  let file = await findBackupFile(interactive);
  if (!file) file = await createBackupFile(interactive);
  await uploadBackupContent(file.id, payload, interactive);
  const meta = await getFileMeta(file.id, interactive);
  const status = {googleLastBackupAt:meta.modifiedTime || payload.savedAt, googleBackupFileId:file.id};
  await chrome.storage.local.set(status);
  return {ok:true, modifiedTime:status.googleLastBackupAt};
}

async function readBackup(interactive = false) {
  const file = await findBackupFile(interactive);
  if (!file) throw new Error("Nenhum backup do RX Assistente foi encontrado nesta conta Google.");
  const response = await googleFetch(
    `https://www.googleapis.com/drive/v3/files/${encodeURIComponent(file.id)}?alt=media`,
    {method:"GET"},
    interactive
  );
  await ensureOk(response, "Não foi possível baixar o backup");
  const data = await response.json();
  return {file, data};
}

async function restoreBackup(interactive = false) {
  const {file,data} = await readBackup(interactive);
  if (!data || typeof data !== "object" || !data.sync || typeof data.sync !== "object") {
    throw new Error("O arquivo de backup encontrado não é válido.");
  }
  const clean = {};
  for (const key of BACKUP_SYNC_KEYS) {
    if (Object.prototype.hasOwnProperty.call(data.sync,key)) clean[key]=data.sync[key];
  }
  clean.rxSyncInitialized = true;
  await chrome.storage.sync.set(clean);
  await chrome.storage.local.set({googleLastRestoreAt:new Date().toISOString(), googleBackupFileId:file.id});
  return {ok:true, savedAt:data.savedAt || file.modifiedTime || null};
}

async function googleStatus() {
  const local = await chrome.storage.local.get([
    "googleLastBackupAt","googleLastRestoreAt","googleAutoBackupEnabled",
    TOKEN_KEY,TOKEN_EXPIRY_KEY
  ]);
  if (!oauthConfigured()) return {configured:false,connected:false,...local};

  try {
    let token = await cachedToken();
    if (!token) {
      try { token = await getGoogleToken(false, false); } catch (_) {}
    }
    if (!token) return {configured:true,connected:false,...local};

    let file=null;
    try { file=await findBackupFile(false); } catch (_) {}
    return {configured:true,connected:true,backup:file,...local};
  } catch (_) {
    return {configured:true,connected:false,...local};
  }
}

chrome.runtime.onMessage.addListener((message, sender, sendResponse) => {
  (async()=>{
    if (message?.type === "RX_OPEN_OPTIONS") {
      await chrome.runtime.openOptionsPage();
      return {ok:true};
    }
    if (message?.type === "RX_GOOGLE_STATUS") return await googleStatus();

    if (message?.type === "RX_GOOGLE_CONNECT" || message?.type === "RX_GOOGLE_CONNECT_SELECT") {
      await clearManualToken(true);
      await getGoogleToken(true, true);
      return await googleStatus();
    }

    if (message?.type === "RX_GOOGLE_BACKUP") return await saveBackup(!!message.interactive);
    if (message?.type === "RX_GOOGLE_RESTORE") return await restoreBackup(true);

    if (message?.type === "RX_GOOGLE_DISCONNECT") {
      await clearManualToken(true);
      return {ok:true};
    }

    return {ok:false,error:"Comando desconhecido."};
  })().then(sendResponse).catch(error=>sendResponse({ok:false,error:String(error?.message||error)}));
  return true;
});
