// Informe ao painel nativo uma falha de carregamento, sem aguardar o limite de inicialização.
import('./pdf.js').catch(e => window.chrome.webview.postMessage({type:'bootError',text:'Falha ao iniciar o leitor PDF. '+e.message}));
