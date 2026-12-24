using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Web.WebView2.Core;
using Pmvni.Agentes;

namespace Pmvni.App;

/// <summary>
/// Controlador do WebView2 para o Gemini Web (https://gemini.google.com/app) em modo Tarefas + Neon High,
/// com suporte a login automático na conta Google, envio de múltiplos anexos e captura do JSON/arquivo entregue.
/// </summary>
internal sealed class GeminiWebView
{
    internal const string Origem = "https://gemini.google.com";
    internal const string Endereco = Origem + "/app";
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    readonly CoreWebView2 web;
    readonly CredencialSite? credencial;
    readonly string pastaDiagnostico;
    readonly object travaDownload = new();
    string? ultimoDownloadJson;
    int turnoDownload;
    bool emailEnviado;
    bool senhaEnviada;
    bool loginIniciado;
    bool tarefasConfirmadoNaConversa;
    bool neonConfirmadoNaConversa;

    internal sealed record Estado(
        string? OrigemAtual,
        bool NoGemini,
        bool Campo,
        bool Login,
        bool EtapaEmail,
        bool EtapaSenha,
        bool Verificacao,
        string? ModeloAtual,
        bool ModeloNeon,
        bool TemBotaoModelo,
        string? ModoAtual,
        bool ModoTarefas,
        bool Enviar,
        bool Gerando,
        string? StatusTarefa,
        string? Erro,
        string? Resultado,
        bool Marcado,
        bool ConfirmouAnexos,
        int QuantidadeAnexos);

    const string Script = """
        (acao, args) => {
          const origin = location.origin;
          const noGemini = origin === 'https://gemini.google.com';
          const noGoogleAuth = origin === 'https://accounts.google.com';
          const visivel = e => {
            if (!e) return false;
            const r = e.getBoundingClientRect();
            if (r.width <= 0 || r.height <= 0) return false;
            const cs = getComputedStyle(e);
            return cs.visibility !== 'hidden' && cs.display !== 'none' && cs.opacity !== '0';
          };
          function consultarTodos(sel, raiz = document) {
            const saida = [];
            try { saida.push(...raiz.querySelectorAll(sel)); } catch {}
            const elems = raiz.querySelectorAll ? raiz.querySelectorAll('*') : [];
            for (const el of elems) {
              if (el.shadowRoot) saida.push(...consultarTodos(sel, el.shadowRoot));
            }
            return saida;
          }
          const buscar = sel => consultarTodos(sel).find(visivel);
          const texto = e => (e?.innerText ?? e?.textContent ?? '').replace(/\s+/g, ' ').trim();
          const rotulo = e => [texto(e), e?.getAttribute?.('aria-label') ?? '', e?.getAttribute?.('title') ?? '', e?.getAttribute?.('data-tooltip') ?? '']
            .filter(Boolean).join(' · ').trim();
          const botoes = consultarTodos('button,[role=button],[role=tab],[role=menuitem],[role=menuitemradio],[role=option],a').filter(visivel);
          const avisos = (document.body?.innerText ?? '').split(/\r?\n/).map(l => l.trim()).filter(Boolean);
          const avisosSistema = consultarTodos('[role=alert],[role=status],snack-bar-container,mat-snack-bar-container,.error-message,[data-test-id*="error"],[class*="snackbar"],[class*="toast"]')
            .filter(visivel)
            .map(e => texto(e))
            .filter(Boolean);

          function preencher(el, valor) {
            el.focus();
            if (el instanceof HTMLInputElement || el instanceof HTMLTextAreaElement) {
              const desc = Object.getOwnPropertyDescriptor(Object.getPrototypeOf(el), 'value');
              if (desc?.set) desc.set.call(el, valor);
              else el.value = valor;
              el.dispatchEvent(new InputEvent('input', { bubbles: true, data: valor, inputType: 'insertText' }));
              el.dispatchEvent(new Event('change', { bubbles: true }));
            } else {
              // ContentEditable / Quill rich-textarea do Gemini (sem innerHTML por Trusted Types CSP)
              try {
                document.execCommand('selectAll', false, null);
                document.execCommand('delete', false, null);
              } catch {}
              el.replaceChildren();
              const linhas = String(valor).split(/\r?\n/);
              const frag = document.createDocumentFragment();
              for (const linha of linhas) {
                const p = document.createElement('p');
                if (linha.length === 0) p.appendChild(document.createElement('br'));
                else p.textContent = linha;
                frag.appendChild(p);
              }
              el.appendChild(frag);
              el.dispatchEvent(new InputEvent('input', { bubbles: true, data: valor, inputType: 'insertFromPaste' }));
              el.dispatchEvent(new Event('input', { bubbles: true }));
            }
          }

          // ---------- 1. Diagnóstico DOM (sem segredos) ----------
          if (acao === 'diagnostico') {
            return {
              url: location.href,
              titulo: document.title,
              botoes: botoes.slice(0, 80).map(b => ({
                tag: b.tagName,
                role: b.getAttribute('role'),
                ariaLabel: b.getAttribute('aria-label'),
                ariaPressed: b.getAttribute('aria-pressed'),
                ariaSelected: b.getAttribute('aria-selected'),
                ariaExpanded: b.getAttribute('aria-expanded'),
                testId: b.getAttribute('data-test-id'),
                texto: texto(b).slice(0, 80),
              })),
              inputsArquivo: consultarTodos('input[type=file]').map(i => ({
                accept: i.accept,
                multiple: i.multiple,
                disabled: i.disabled,
                id: i.id,
                name: i.name,
                conectado: i.isConnected,
                paiTag: i.parentElement?.tagName ?? null,
                paiClasse: String(i.parentElement?.className ?? '').slice(0, 80),
              })),
            };
          }

          // ---------- 2. Login automático na conta Google ----------
          const campoEmail = noGoogleAuth ? buscar('input[type=email],input#identifierId,input[name=identifier]') : null;
          const campoSenha = noGoogleAuth ? buscar('input[type=password],input[name=Passwd],input[name=password]') : null;
          const botaoEntrarLanding = noGemini ? botoes.find(b => /^(fazer login|entrar|sign in)$/i.test(texto(b))) : null;
          const verificacao =
            !!buscar('iframe[title*="recaptcha" i],iframe[title*="captcha" i],iframe[title*="challenge" i]') ||
            (!noGemini && avisos.some(l => /(verificação em duas etapas|2-step verification|confirme que é você|verify it's you|use sua chave de acesso|use your passkey|toque em sim no smartphone|tap yes on your phone|digite o código|enter the code|não foi possível fazer login|couldn't sign you in|este navegador ou app pode não ser seguro)/i.test(l)));

          if (acao === 'login_abrir' && noGemini && botaoEntrarLanding) {
            botaoEntrarLanding.click();
            return true;
          }
          if (acao === 'login_email' && noGoogleAuth && !verificacao) {
            // Tela "Escolha uma conta"
            const conta = consultarTodos('[data-identifier],[data-email]').find(e =>
              visivel(e) && ((e.getAttribute('data-identifier') ?? e.getAttribute('data-email') ?? '').toLowerCase() === String(args.usuario).toLowerCase()));
            if (conta) { conta.click(); return true; }
            if (!campoEmail) return false;
            if (campoEmail.value.trim().toLowerCase() !== String(args.usuario).toLowerCase())
              preencher(campoEmail, args.usuario);
            const avancar = buscar('#identifierNext button,button#identifierNext') ??
              botoes.find(b => /^(avançar|próxima|next)$/i.test(texto(b)));
            if (!avancar) return false;
            avancar.click();
            return true;
          }
          if (acao === 'login_senha' && noGoogleAuth && !verificacao && campoSenha) {
            if (campoSenha.value !== args.senha) preencher(campoSenha, args.senha);
            const avancar = buscar('#passwordNext button,button#passwordNext') ??
              botoes.find(b => /^(avançar|próxima|next|entrar|fazer login|sign in)$/i.test(texto(b)));
            if (!avancar) return false;
            avancar.click();
            return true;
          }

          // ---------- 3. Elementos do Gemini Web ----------
          const editor = noGemini
            ? buscar('rich-textarea [contenteditable=true],.ql-editor[contenteditable=true],[role=textbox][contenteditable=true],textarea')
            : null;

          // Detecção exata do seletor de modelo (data-test-id="bard-mode-menu-button", ex.: "Modelo selecionado: Neon")
          const botaoModelo = noGemini
            ? (buscar('button[data-test-id="bard-mode-menu-button"],[data-test-id="bard-mode-menu-button"]')
              ?? botoes.find(b => !!b.closest('bard-mode-switcher,[data-test-id*="bard-mode"],[data-test-id*="model"]'))
              ?? botoes.find(b => /modelo selecionado:/i.test(b.getAttribute('aria-label') ?? '')))
            : null;
          const rotuloModelo = botaoModelo ? rotulo(botaoModelo) : '';
          const textoModelo = botaoModelo
            ? ((botaoModelo.getAttribute('aria-label') ?? '').replace(/^modelo selecionado:\s*/i, '').trim() || texto(botaoModelo).replace(/keyboard_arrow_\w+/gi, '').trim())
            : '';
          const modeloNeon = noGemini && /\bneon\b/i.test(rotuloModelo);

          // Detecção exata do modo Tarefas: aba button[role="tab"] com texto "Tarefas" e aria-selected="true"
          const abaTarefas = noGemini ? botoes.find(b =>
            (b.getAttribute('role') === 'tab' || b.tagName === 'BUTTON') &&
            /^(?:tarefas|tasks)$/i.test(texto(b))) : null;
          const textoPlaceholder = editor ? (editor.getAttribute('aria-label') ?? editor.getAttribute('data-placeholder') ?? editor.getAttribute('placeholder') ?? '') : '';
          const modoTarefas = noGemini && (
            abaTarefas?.getAttribute('aria-selected') === 'true' ||
            abaTarefas?.getAttribute('aria-pressed') === 'true' ||
            /descreva uma tarefa|describe a task/i.test(textoPlaceholder) ||
            avisos.some(l => /^vamos ao trabalho$/i.test(l))
          );
          const modoAtual = modoTarefas ? 'Tarefas' : null;

          // ---------- 4. Ações de seleção de Modelo Neon e Modo Tarefas ----------
          if (acao === 'abrir_menu_modelo' && noGemini) {
            if (modeloNeon) return true;
            if (!botaoModelo) return false;
            botaoModelo.click();
            return true;
          }
          if (acao === 'escolher_neon' && noGemini) {
            if (modeloNeon) return 'selecionado';
            const opcoes = consultarTodos('[role=menuitem],[role=menuitemradio],[role=option],button,.mat-mdc-menu-item,[class*="menu-item"],[class*="option"]').filter(visivel);
            const exata = opcoes.find(o => /análise mais profunda|\bneon\b/i.test(rotulo(o)) && o !== botaoModelo);
            if (exata) { exata.click(); return 'selecionado'; }
            return false;
          }
          if (acao === 'ativar_tarefas' && noGemini) {
            if (modoTarefas) return 'selecionado';
            if (abaTarefas) {
              abaTarefas.click();
              return 'clicado';
            }
            const opcoes = consultarTodos('[role=tab],[role=menuitem],[role=menuitemcheckbox],[role=menuitemradio],[role=option],button,[role=button]').filter(visivel);
            const direto = opcoes.find(o => /^(?:tarefas|modo tarefas|tasks)$/i.test(texto(o)));
            if (direto) { direto.click(); return 'clicado'; }
            return false;
          }

          // ---------- 5. Envio de anexos em blocos (Uint8Array por fatia + DataTransfer + fallback drop) ----------
          if (acao === 'anexos_limpar') {
            window.__pmvniArquivos = [];
            window.__pmvniFileInput = null;
            return true;
          }
          if (acao === 'anexos_iniciar_arquivo') {
            window.__pmvniArquivos = window.__pmvniArquivos || [];
            window.__pmvniArquivos.push({ nome: args.nome, tipo: args.tipo, partes: [] });
            return window.__pmvniArquivos.length;
          }
          if (acao === 'anexos_parte') {
            const lista = window.__pmvniArquivos || [];
            const alvo = lista[args.indice];
            if (!alvo) return false;
            const bin = atob(args.dados);
            const bytes = new Uint8Array(bin.length);
            for (let i = 0; i < bin.length; i++) bytes[i] = bin.charCodeAt(i);
            alvo.partes.push(bytes);
            return true;
          }
          if (acao === 'anexos_preparar_input' && noGemini) {
            if (!args?.forcarMenu) {
              if (window.__pmvniFileInput && !window.__pmvniFileInput.disabled && window.__pmvniFileInput.isConnected) return 'pronto';
              const inputs = consultarTodos('input[type=file]').filter(i => !i.disabled && i.isConnected);
              const existente = inputs.find(i => i.multiple && !i.accept) ?? inputs.find(i => i.multiple) ?? inputs.find(i => !i.accept) ?? inputs[0];
              if (existente) { window.__pmvniFileInput = existente; return 'pronto'; }
            }
            if (!window.__pmvniClickOrig) {
              window.__pmvniClickOrig = HTMLInputElement.prototype.click;
              HTMLInputElement.prototype.click = function() {
                if (this.type === 'file') { window.__pmvniFileInput = this; return; }
                return window.__pmvniClickOrig.apply(this, arguments);
              };
            }
            const itemUpload = consultarTodos('[role=menuitem],button,[role=button]').filter(visivel).find(b =>
              /(enviar arquivos?|fazer upload|carregar arquivos?|upload files?|do computador|from computer)/i.test(rotulo(b)));
            if (itemUpload) { itemUpload.click(); return window.__pmvniFileInput ? 'pronto' : 'menu_upload'; }
            const botaoMais = botoes.find(b =>
              /(abrir o menu de entrada|adicionar arquivos?|upload|anexar|add files?|open upload)/i.test(rotulo(b)) ||
              texto(b) === 'plus' ||
              !!b.closest('uploader,[data-test-id*="upload"],[class*="upload-card"]'));
            if (botaoMais) { botaoMais.click(); return 'botao_mais'; }
            return false;
          }
          if (acao === 'anexos_aplicar' && noGemini) {
            try {
              if (window.__pmvniClickOrig) {
                HTMLInputElement.prototype.click = window.__pmvniClickOrig;
                window.__pmvniClickOrig = null;
              }
              const lista = window.__pmvniArquivos || [];
              if (lista.length === 0) return { ok: false, total: 0, erro: 'lista de arquivos vazia na memória' };
              const dt = new DataTransfer();
              for (const item of lista) {
                dt.items.add(new File(item.partes, item.nome, { type: item.tipo }));
              }
              if (args?.viaDrop) {
                const alvo = editor?.closest('input-container,.input-area-container,.text-input-field,form') ?? editor ?? document.body;
                alvo.dispatchEvent(new DragEvent('dragenter', { bubbles: true, cancelable: true, dataTransfer: dt }));
                alvo.dispatchEvent(new DragEvent('dragover', { bubbles: true, cancelable: true, dataTransfer: dt }));
                alvo.dispatchEvent(new DragEvent('drop', { bubbles: true, cancelable: true, dataTransfer: dt }));
                return { ok: true, total: dt.files.length, metodo: 'drop', erro: null };
              }
              const inputs = consultarTodos('input[type=file]').filter(i => !i.disabled && i.isConnected);
              const seletor = window.__pmvniFileInput ?? inputs.find(i => i.multiple && !i.accept) ?? inputs.find(i => i.multiple) ?? inputs[0];
              if (!seletor) return { ok: false, total: 0, erro: 'nenhum input[type=file] conectado encontrado' };
              seletor.files = dt.files;
              seletor.dispatchEvent(new Event('input', { bubbles: true }));
              seletor.dispatchEvent(new Event('change', { bubbles: true }));
              return { ok: true, total: dt.files.length, metodo: 'input', erro: null };
            } catch (err) {
              return { ok: false, total: 0, metodo: args?.viaDrop ? 'drop' : 'input', erro: String(err?.message || err) };
            }
          }
          if (acao === 'anexos_restaurar_hook') {
            if (window.__pmvniClickOrig) {
              HTMLInputElement.prototype.click = window.__pmvniClickOrig;
              window.__pmvniClickOrig = null;
            }
            if (args?.limpar) {
              window.__pmvniArquivos = [];
              window.__pmvniFileInput = null;
            }
            return true;
          }

          // ---------- 6. Preencher e enviar prompt ----------
          const botaoEnviar = noGemini
            ? (buscar('button.send-button:not([disabled]):not([aria-disabled="true"]),button[data-test-id*="send"]:not([disabled]):not([aria-disabled="true"])')
              ?? botoes.find(b => {
                if (b.disabled || b.getAttribute('aria-disabled') === 'true') return false;
                const r = rotulo(b);
                return /\b(enviar mensagem|enviar|send message|send|submit)\b/i.test(r) && !/enviar arquivos|upload|feedback/i.test(r);
              }))
            : null;
          const botaoParar = noGemini ? botoes.find(b =>
            /\b(parar resposta|interromper|cancelar tarefa|stop response|stop generating|stop)\b/i.test(rotulo(b))) : null;

          if (acao === 'pergunta' && noGemini && editor) {
            preencher(editor, args.texto);
            return true;
          }
          if (acao === 'enviar' && noGemini && editor) {
            if (botaoEnviar) { botaoEnviar.click(); return true; }
            editor.focus();
            editor.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', code: 'Enter', keyCode: 13, which: 13, bubbles: true }));
            return true;
          }
          if (acao === 'anexo_rejeitado' && noGemini) {
            return avisosSistema.findLast(l => /(não é compatível|tipo de arquivo não suportado|formato não suportado|unsupported file|not supported|invalid file type|não foi possível fazer upload|couldn't upload|cannot upload|arquivo inválido)/i.test(l))?.slice(0, 180) ?? null;
          }
          if (acao === 'anexados' && noGemini) {
            const corpo = (document.body?.innerText ?? '').toLowerCase();
            const previews = consultarTodos('uploader-file-preview,[data-test-id*="file-preview"],[class*="file-preview"],[class*="attachment"],[aria-label*="remover" i]').filter(visivel);
            const achados = args.filter(nome => {
              const alvo = String(nome).toLowerCase();
              const base = alvo.replace(/\.[^.]+$/, '');
              return corpo.includes(alvo) || corpo.includes(base) || previews.some(p => rotulo(p).toLowerCase().includes(base));
            });
            return achados.length === args.length || (previews.length >= args.length && !consultarTodos('[role=progressbar],[class*="uploading"],[class*="spinner"]').some(visivel));
          }

          if (acao !== 'estado') return false;

          // ---------- 7. Captura de resposta (JSON entre marcadores ou OK_ANEXOS) ----------
          let resultado = null, marcado = false, confirmouAnexos = false;
          const respostas = noGemini
            ? consultarTodos('model-response,.model-response-text,message-content,.markdown,.response-container-content,[class*="response"],[class*="markdown"],pre,code').filter(visivel).reverse()
            : [];
          if (args?.esperarOkAnexos) {
            for (const bloco of respostas.slice(0, 5)) {
              if (texto(bloco).trim() === args.confirmacao) { confirmouAnexos = true; break; }
            }
          }
          function tentarExtrairJson(textoBruto, inicioM, fimM) {
            if (!textoBruto || !inicioM || !fimM) return { marcado: false, resultado: null };
            let achouMarcador = false;
            let buscaFim = textoBruto.length;
            while (buscaFim > 0) {
              const posFim = textoBruto.lastIndexOf(fimM, buscaFim - 1);
              if (posFim < 0) break;
              buscaFim = posFim;
              const posIni = textoBruto.lastIndexOf(inicioM, posFim);
              if (posIni < 0) continue;
              let bruto = textoBruto.slice(posIni + inicioM.length, posFim).trim();
              if (bruto.length < 20 || /^(?:e|and)\b/i.test(bruto)) continue;
              if (bruto.includes('{') && bruto.includes('}')) achouMarcador = true;
              bruto = bruto.replace(/^```(?:json)?\s*/i, '').replace(/\s*```$/, '').trim();
              const primeiro = bruto.indexOf('{');
              const ultimo = bruto.lastIndexOf('}');
              if (primeiro >= 0 && ultimo > primeiro) bruto = bruto.slice(primeiro, ultimo + 1);
              try {
                const dados = JSON.parse(bruto);
                if (dados && typeof dados === 'object' && !Array.isArray(dados) && Array.isArray(dados.secoes)) {
                  return { marcado: true, resultado: JSON.stringify(dados) };
                }
              } catch { /* O Gemini ainda pode estar concluindo a escrita do JSON. */ }
            }
            return { marcado: achouMarcador, resultado: null };
          }
          if (args?.inicio) {
            const fontesTexto = [...respostas.map(b => b.innerText ?? ''), document.querySelector('main')?.innerText ?? '', document.body?.innerText ?? ''];
            for (const inteiro of fontesTexto) {
              const ext = tentarExtrairJson(inteiro, args.inicio, args.fim);
              if (ext.marcado) marcado = true;
              if (ext.resultado) { resultado = ext.resultado; break; }
            }
          }

          const previewsAtuais = noGemini ? consultarTodos('uploader-file-preview,[data-test-id*="file-preview"],[class*="file-preview"]').filter(visivel).length : 0;
          const statusTarefa = noGemini ? avisos.findLast(l => /^(?:pensando|analisando|executando|lendo|planejando|thinking|running|analyzing|working)/i.test(l))?.slice(0, 120) : null;
          const erroPadrao = /(ocorreu um erro|algo deu errado|something went wrong|limite de arquivos|file limit|não foi possível gerar|unable to process|too many requests)/i;
          const erroSistema = avisosSistema.findLast(l => erroPadrao.test(l));
          const erroBolhaCurta = !erroSistema
            ? respostas.slice(0, 2).map(b => texto(b)).find(t => t.length > 0 && t.length <= 240 && !t.includes('PMVNI_INICIO_') && erroPadrao.test(t))
            : null;
          const erro = (erroSistema ?? erroBolhaCurta)?.slice(0, 160);

          return {
            origemAtual: origin,
            noGemini,
            campo: !!editor,
            login: noGoogleAuth || !!botaoEntrarLanding,
            etapaEmail: noGoogleAuth && !campoSenha && (!!campoEmail || consultarTodos('[data-identifier],[data-email]').some(visivel)),
            etapaSenha: noGoogleAuth && !!campoSenha,
            verificacao,
            modeloAtual: textoModelo || null,
            modeloNeon,
            temBotaoModelo: !!botaoModelo,
            modoAtual,
            modoTarefas,
            enviar: !!botaoEnviar,
            gerando: !!botaoParar,
            statusTarefa,
            erro: erro || null,
            resultado,
            marcado,
            confirmouAnexos,
            quantidadeAnexos: previewsAtuais,
          };
        }
        """;

    internal GeminiWebView(CoreWebView2 web, CredencialSite? credencial, string pastaDiagnostico)
    {
        this.web = web;
        this.credencial = credencial;
        this.pastaDiagnostico = pastaDiagnostico;
        this.web.DownloadStarting += AoIniciarDownload;
    }

    void AoIniciarDownload(CoreWebView2 sender, CoreWebView2DownloadStartingEventArgs e)
    {
        try
        {
            var nome = Path.GetFileName(e.ResultFilePath ?? "");
            if (!nome.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) return;
            Directory.CreateDirectory(pastaDiagnostico);
            var destino = Path.Combine(pastaDiagnostico, $"download-{Guid.NewGuid():N}-{nome}");
            e.ResultFilePath = destino;
            e.Handled = true;
            int turno;
            lock (travaDownload) turno = turnoDownload;
            e.DownloadOperation.StateChanged += (op, _) =>
            {
                if (op.State == CoreWebView2DownloadState.Completed)
                {
                    lock (travaDownload)
                        if (turno == turnoDownload) ultimoDownloadJson = destino;
                }
            };
        }
        catch { /* Mantém comportamento padrão do WebView2 se houver erro. */ }
    }

    async Task<T?> ExecutarAsync<T>(string acao, object? args, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!Uri.TryCreate(web.Source, UriKind.Absolute, out var uri) || uri.Scheme != "https")
            return default;
        var chamada = $"({Script})({JsonSerializer.Serialize(acao)},{JsonSerializer.Serialize(args, Json)})";
        var bruto = await web.ExecuteScriptAsync(chamada).AsTask().WaitAsync(ct);
        return JsonSerializer.Deserialize<T>(bruto, Json);
    }

    internal async Task<Estado?> EstadoAsync(CancellationToken ct) => await ExecutarAsync<Estado>("estado", null, ct);

    internal async Task SalvarDiagnosticoAsync(string motivo, CancellationToken ct)
    {
        try
        {
            var bruto = await ExecutarAsync<JsonNode>("diagnostico", null, ct);
            if (bruto is null) return;
            Directory.CreateDirectory(pastaDiagnostico);
            var payload = new { momento = DateTimeOffset.Now, motivo, dom = bruto };
            await File.WriteAllTextAsync(
                Path.Combine(pastaDiagnostico, "diagnostico-dom.json"),
                JsonSerializer.Serialize(payload, new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true }),
                ct);
        }
        catch { /* Diagnóstico é apenas auxiliar. */ }
    }

    internal async Task<string?> TentarLoginAutomaticoAsync(Estado estado, CancellationToken ct)
    {
        if (credencial is null || estado.Verificacao) return null;
        if (estado.NoGemini && estado.Login && !estado.Campo && !loginIniciado)
        {
            if (await ExecutarAsync<bool?>("login_abrir", null, ct) == true)
            {
                loginIniciado = true;
                return "Abrindo o login da conta Google…";
            }
        }
        if (estado.EtapaEmail && !emailEnviado)
        {
            if (await ExecutarAsync<bool?>("login_email", credencial, ct) == true)
            {
                emailEnviado = true;
                return "E-mail Google preenchido automaticamente. Avançando…";
            }
        }
        if (estado.EtapaSenha && !senhaEnviada)
        {
            if (await ExecutarAsync<bool?>("login_senha", credencial, ct) == true)
            {
                senhaEnviada = true;
                return "Senha Google preenchida automaticamente. Entrando…";
            }
        }
        return null;
    }

    internal void ConfirmarSessao()
    {
        loginIniciado = false;
        emailEnviado = false;
        senhaEnviada = false;
    }

    internal async Task<GeminiWebAnalise.RespostaGemini> SolicitarAsync(
        string etapa,
        string pedido,
        GeminiWebAnalise.AnexoGemini[] anexos,
        bool novaConversa,
        bool exigirJson,
        IProgress<string>? progresso,
        CancellationToken ct)
    {
        lock (travaDownload) { turnoDownload++; ultimoDownloadJson = null; }

        if (novaConversa)
        {
            tarefasConfirmadoNaConversa = false;
            neonConfirmadoNaConversa = false;
            await AbrirAsync(ct);
        }

        await AguardarAsync(s => s.NoGemini && s.Campo, etapa, TimeSpan.FromMinutes(3), null, progresso, ct, permitirLogin: true);
        ConfirmarSessao();

        // 1. Garantir modelo Neon e aba Tarefas logo na abertura da conversa (a aba Chat|Tarefas só aparece antes da 1ª mensagem!).
        var estadoPronto = await GarantirModeloEModoAsync(etapa, exigirTarefas: novaConversa || exigirJson, novaConversa, progresso, ct);
        if (estadoPronto.ModoTarefas) tarefasConfirmadoNaConversa = true;
        if (estadoPronto.ModeloNeon) neonConfirmadoNaConversa = true;

        // 2. Anexar todos os arquivos deste turno (se houver).
        if (anexos.Length > 0)
        {
            var temZip = anexos.Any(a => a.Nome.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
            progresso?.Report($"{etapa} · enviando {anexos.Length} arquivo(s) para o Gemini Web…");
            await EnviarAnexosAsync(etapa, anexos, ct);
            var nomes = anexos.Select(a => a.Nome).ToArray();
            using var esperaAnexos = CancellationTokenSource.CreateLinkedTokenSource(ct);
            esperaAnexos.CancelAfter(temZip ? TimeSpan.FromSeconds(45) : TimeSpan.FromMinutes(2));
            try
            {
                while (await ExecutarAsync<bool?>("anexados", nomes, esperaAnexos.Token) != true)
                {
                    if (temZip && await ExecutarAsync<string?>("anexo_rejeitado", null, esperaAnexos.Token) is { Length: > 0 } recusa)
                        throw new GeminiWebAnalise.AnexoZipRejeitadoException($"Gemini Web recusou o anexo .zip: {recusa}");
                    await Task.Delay(500, esperaAnexos.Token);
                }
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                await SalvarDiagnosticoAsync($"{etapa}: anexos não confirmados", ct);
                if (temZip)
                    throw new GeminiWebAnalise.AnexoZipRejeitadoException($"{etapa}: o Gemini Web não confirmou o carregamento do arquivo .zip.");
                throw new InvalidDataException($"{etapa}: o Gemini Web não confirmou o carregamento de todos os {anexos.Length} arquivos anexados.");
            }
        }

        // 3. Reconfirmar Neon + Tarefas após o upload.
        estadoPronto = await GarantirModeloEModoAsync(etapa, exigirTarefas: novaConversa || exigirJson, novaConversa, progresso, ct);
        if (estadoPronto.ModoTarefas) tarefasConfirmadoNaConversa = true;
        if (estadoPronto.ModeloNeon) neonConfirmadoNaConversa = true;

        // Limpa eventual download .json de turno anterior antes de enviar o novo pedido.
        lock (travaDownload) { turnoDownload++; ultimoDownloadJson = null; }

        // 4. Montar prompt com marcadores exclusivos (quando exigir JSON) e enviar.
        var id = Guid.NewGuid().ToString("N");
        var inicioMarca = $"PMVNI_INICIO_{id}";
        var fimMarca = $"PMVNI_FIM_{id}";
        var confirmacao = $"OK_ANEXOS_{id}";
        object marcas = exigirJson
            ? new { inicio = (string?)inicioMarca, fim = (string?)fimMarca, esperarOkAnexos = false }
            : new { inicio = (string?)null, fim = (string?)null, esperarOkAnexos = true, confirmacao };

        var textoEnvio = exigirJson
            ? $"{pedido}\n\nEntregue o objeto JSON completo entre duas linhas isoladas com {inicioMarca} e {fimMarca}."
            : pedido.Replace("OK_ANEXOS", confirmacao, StringComparison.Ordinal);

        if (await ExecutarAsync<bool?>("pergunta", new { texto = textoEnvio }, ct) != true)
        {
            await SalvarDiagnosticoAsync($"{etapa}: campo de mensagem indisponível", ct);
            throw new InvalidDataException($"{etapa}: o campo de mensagem do Gemini Web ficou indisponível.");
        }

        // Aguarda o botão Enviar ficar habilitado (upload de .zip/PDF grande pode levar alguns segundos para concluir no servidor).
        await AguardarAsync(s => s.NoGemini && s.Enviar, etapa, TimeSpan.FromMinutes(2), null, progresso, ct);
        if (await ExecutarAsync<bool?>("enviar", null, ct) != true)
            throw new InvalidDataException($"{etapa}: não foi possível acionar o botão Enviar no Gemini Web.");

        if (!exigirJson)
        {
            progresso?.Report($"{etapa} · aguardando confirmação de recebimento dos anexos…");
            await AguardarAsync(s => s.ConfirmouAnexos && !s.Gerando, etapa, TimeSpan.FromMinutes(3), marcas, progresso, ct);
            return new(estadoPronto.ModeloAtual ?? GeminiWebAnalise.ModeloObrigatorio, estadoPronto.ModoAtual ?? GeminiWebAnalise.ModoObrigatorio, new JsonObject());
        }

        progresso?.Report($"{etapa} · Gemini Web ({GeminiWebAnalise.ModeloObrigatorio} · modo {GeminiWebAnalise.ModoObrigatorio}) executando a análise…");
        string? baixado = null;
        var recebido = await AguardarAsync(s => !s.Gerando && (s.Resultado is { Length: > 0 } || (baixado = LerDownloadJsonSePronto()) is not null),
            etapa, TimeSpan.FromMinutes(35), marcas, progresso, ct);

        var jsonBruto = recebido.Resultado ?? baixado;
        JsonObject dados;
        try
        {
            if (jsonBruto is not { Length: > 0 } || JsonNode.Parse(jsonBruto) is not JsonObject obj)
                throw new GeminiWebAnalise.FormatoRespostaGeminiException($"{etapa}: o Gemini Web não devolveu um objeto JSON válido.");
            dados = obj;
        }
        catch (JsonException ex)
        {
            throw new GeminiWebAnalise.FormatoRespostaGeminiException($"{etapa}: o JSON devolvido pelo Gemini Web está malformado ({ex.Message}).");
        }

        var modeloConfirmado = recebido.ModeloNeon ? (recebido.ModeloAtual ?? GeminiWebAnalise.ModeloObrigatorio) : (estadoPronto.ModeloAtual ?? GeminiWebAnalise.ModeloObrigatorio);
        var modoConfirmado = (recebido.ModoTarefas || tarefasConfirmadoNaConversa) ? GeminiWebAnalise.ModoObrigatorio : (estadoPronto.ModoAtual ?? "");
        return new(modeloConfirmado, modoConfirmado, dados);
    }

    string? LerDownloadJsonSePronto()
    {
        string? caminho;
        lock (travaDownload) caminho = ultimoDownloadJson;
        if (caminho is null || !File.Exists(caminho)) return null;
        try
        {
            var texto = File.ReadAllText(caminho);
            if (JsonNode.Parse(texto) is JsonObject obj && obj["secoes"] is JsonArray)
                return texto;
        }
        catch { /* Ainda gravando ou JSON não é o relatório final. */ }
        return null;
    }

    async Task<Estado> GarantirModeloEModoAsync(string etapa, bool exigirTarefas, bool novaConversa, IProgress<string>? progresso, CancellationToken ct)
    {
        bool TarefasOk(Estado? s) => !exigirTarefas || tarefasConfirmadoNaConversa || (s is { ModoTarefas: true });
        bool NeonOk(Estado? s) => (s is { ModeloNeon: true }) || (!novaConversa && neonConfirmadoNaConversa && s is { TemBotaoModelo: false });
        bool Atende(Estado? s) => s is { NoGemini: true, Campo: true } && NeonOk(s) && TarefasOk(s);

        for (int tentativa = 0; tentativa < 5; tentativa++)
        {
            var atual = await EstadoAsync(ct);
            if (Atende(atual)) return atual!;

            if (!TarefasOk(atual))
            {
                await ExecutarAsync<string?>("ativar_tarefas", null, ct);
                await Task.Delay(500, ct);
            }

            atual = await EstadoAsync(ct);
            if (!NeonOk(atual))
            {
                await ExecutarAsync<bool?>("abrir_menu_modelo", null, ct);
                await Task.Delay(500, ct);
                await ExecutarAsync<string?>("escolher_neon", null, ct);
                await Task.Delay(500, ct);
            }
        }

        await SalvarDiagnosticoAsync($"{etapa}: aguardando confirmação de Neon{(exigirTarefas ? " e Tarefas" : "")}", ct);
        progresso?.Report(exigirTarefas
            ? "Selecione a aba Tarefas e o modelo Neon na janela do Gemini Web para continuar…"
            : "Selecione o modelo Neon na janela do Gemini Web para continuar…");
        return await AguardarAsync(s => Atende(s), etapa, TimeSpan.FromMinutes(3), null, progresso, ct);
    }

    sealed record ResultadoAplicacaoAnexo(bool Ok, int Total, string? Metodo, string? Erro);

    async Task EnviarAnexosAsync(string etapa, GeminiWebAnalise.AnexoGemini[] anexos, CancellationToken ct)
    {
        await ExecutarAsync<bool?>("anexos_limpar", null, ct);
        try
        {
            // Decodifica cada fatia de 192 KB em Uint8Array diretamente no browser (sem concatenar strings gigantes).
            const int fatiaBytes = 192 * 1024;
            for (int i = 0; i < anexos.Length; i++)
            {
                var arq = anexos[i];
                await ExecutarAsync<int?>("anexos_iniciar_arquivo", new { nome = arq.Nome, tipo = arq.Tipo }, ct);
                for (int offset = 0; offset < arq.Bytes.Length; offset += fatiaBytes)
                {
                    var tam = Math.Min(fatiaBytes, arq.Bytes.Length - offset);
                    var b64 = Convert.ToBase64String(arq.Bytes, offset, tam);
                    if (await ExecutarAsync<bool?>("anexos_parte", new { indice = i, dados = b64 }, ct) != true)
                        throw new InvalidDataException($"{etapa}: falha ao preparar o arquivo {arq.Nome} para envio.");
                }
            }

            // Tentativa 1: input[type=file][multiple] conectado na página.
            await ExecutarAsync<string?>("anexos_preparar_input", new { forcarMenu = false }, ct);
            var aplicado = await ExecutarAsync<ResultadoAplicacaoAnexo>("anexos_aplicar", new { viaDrop = false }, ct);
            if (aplicado is { Ok: true, Total: > 0 })
            {
                // Confirma rapidamente se o Gemini reagiu (preview apareceu ou houve recusa); se não reagiu em 2,5 s, tenta menu '+' e drop!
                var nomes = anexos.Select(a => a.Nome).ToArray();
                for (int w = 0; w < 5; w++)
                {
                    await Task.Delay(500, ct);
                    if (await ExecutarAsync<bool?>("anexados", nomes, ct) == true) return;
                    if (await ExecutarAsync<string?>("anexo_rejeitado", null, ct) is { Length: > 0 }) return;
                    if ((await EstadoAsync(ct))?.QuantidadeAnexos > 0) return;
                }
            }

            // Tentativa 2: abre menu '+' -> Enviar arquivos capturando o input real criado pelo Angular (sem diálogo nativo).
            await ExecutarAsync<bool?>("anexos_restaurar_hook", new { limpar = false }, ct);
            for (int tentativa = 0; tentativa < 5; tentativa++)
            {
                var res = await ExecutarAsync<string?>("anexos_preparar_input", new { forcarMenu = true }, ct);
                if (res == "pronto") break;
                await Task.Delay(500, ct);
            }
            var aplicadoMenu = await ExecutarAsync<ResultadoAplicacaoAnexo>("anexos_aplicar", new { viaDrop = false }, ct);
            if (aplicadoMenu is { Ok: true, Total: > 0 })
            {
                var nomes = anexos.Select(a => a.Nome).ToArray();
                for (int w = 0; w < 4; w++)
                {
                    await Task.Delay(500, ct);
                    if (await ExecutarAsync<bool?>("anexados", nomes, ct) == true) return;
                    if (await ExecutarAsync<string?>("anexo_rejeitado", null, ct) is { Length: > 0 }) return;
                    if ((await EstadoAsync(ct))?.QuantidadeAnexos > 0) return;
                }
            }

            // Tentativa 3: DragEvent('drop') direto no compositor do Gemini.
            var aplicadoDrop = await ExecutarAsync<ResultadoAplicacaoAnexo>("anexos_aplicar", new { viaDrop = true }, ct);
            if (aplicadoDrop is not { Ok: true, Total: > 0 } && aplicadoMenu is not { Ok: true, Total: > 0 } && aplicado is not { Ok: true, Total: > 0 })
            {
                var detalhe = aplicadoDrop?.Erro ?? aplicadoMenu?.Erro ?? aplicado?.Erro ?? "sem resposta do seletor";
                await SalvarDiagnosticoAsync($"{etapa}: falha ao aplicar anexos ({detalhe})", ct);
                throw new InvalidDataException($"{etapa}: o Gemini Web não aceitou o envio dos arquivos ({detalhe}).");
            }
        }
        finally
        {
            await ExecutarAsync<bool?>("anexos_restaurar_hook", new { limpar = true }, CancellationToken.None);
        }
    }

    async Task AbrirAsync(CancellationToken ct)
    {
        var fim = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        ulong? id = null;
        void Iniciou(CoreWebView2 _, CoreWebView2NavigationStartingEventArgs e) => id ??= e.NavigationId;
        void Terminou(CoreWebView2 _, CoreWebView2NavigationCompletedEventArgs e)
        {
            if (id == e.NavigationId)
                fim.TrySetResult(e.IsSuccess || e.WebErrorStatus == CoreWebView2WebErrorStatus.OperationCanceled);
        }
        web.NavigationStarting += Iniciou;
        web.NavigationCompleted += Terminou;
        try
        {
            web.Navigate(Endereco);
            if (!await fim.Task.WaitAsync(TimeSpan.FromSeconds(45), ct))
                throw new InvalidDataException("O WebView não conseguiu abrir o Gemini Web.");
        }
        finally
        {
            web.NavigationStarting -= Iniciou;
            web.NavigationCompleted -= Terminou;
        }
    }

    async Task<Estado> AguardarAsync(
        Func<Estado, bool> pronto,
        string etapa,
        TimeSpan prazo,
        object? marcas,
        IProgress<string>? progresso,
        CancellationToken ct,
        bool permitirLogin = false)
    {
        using var espera = CancellationTokenSource.CreateLinkedTokenSource(ct);
        espera.CancelAfter(prazo);
        long? marcadorVisto = null;
        string? ultimoStatus = null;
        try
        {
            while (true)
            {
                if (await ExecutarAsync<Estado>("estado", marcas, espera.Token) is { } estado)
                {
                    if (estado.Verificacao)
                    {
                        progresso?.Report("Conclua a verificação de segurança da conta Google na janela abaixo.");
                    }
                    else
                    {
                        if (pronto(estado)) return estado;
                        if (estado.StatusTarefa is { Length: > 0 } st && st != ultimoStatus)
                        {
                            ultimoStatus = st;
                            progresso?.Report($"{etapa} · Gemini Web: {st}");
                        }
                        if (estado.Gerando)
                        {
                            marcadorVisto = null;
                        }
                        else if (estado.Marcado)
                        {
                            marcadorVisto ??= Environment.TickCount64;
                            if (Environment.TickCount64 - marcadorVisto > 30_000)
                                throw new GeminiWebAnalise.FormatoRespostaGeminiException($"{etapa}: o JSON recebido não contém a lista 'secoes' exigida pelo roteiro.");
                        }
                        if (estado.Login && !estado.Campo)
                        {
                            if (!permitirLogin)
                                throw new InvalidDataException($"{etapa}: o Gemini Web pediu novo login na conta Google.");
                            var msgLogin = await TentarLoginAutomaticoAsync(estado, espera.Token);
                            if (msgLogin is not null) progresso?.Report(msgLogin);
                        }
                        if (estado.Erro is { Length: > 0 } && !estado.Gerando && !estado.Login)
                            throw new InvalidDataException($"{etapa}: {estado.Erro}");
                    }
                }
                await Task.Delay(750, espera.Token);
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            await SalvarDiagnosticoAsync($"{etapa}: tempo esgotado", CancellationToken.None);
            throw new InvalidDataException($"{etapa}: o Gemini Web não concluiu no prazo esperado.");
        }
    }
}
