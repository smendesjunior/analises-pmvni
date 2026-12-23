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
    bool emailEnviado;
    bool senhaEnviada;
    bool loginIniciado;

    internal sealed record Estado(
        string? OrigemAtual,
        bool NoGemini,
        bool Campo,
        bool Login,
        bool EtapaEmail,
        bool EtapaSenha,
        bool Verificacao,
        string? ModeloAtual,
        bool ModeloNeonHigh,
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
          const botoes = consultarTodos('button,[role=button],[role=menuitem],[role=menuitemradio],[role=option],a').filter(visivel);
          const avisos = (document.body?.innerText ?? '').split(/\r?\n/).map(l => l.trim()).filter(Boolean);

          function preencher(el, valor) {
            el.focus();
            if (el instanceof HTMLInputElement || el instanceof HTMLTextAreaElement) {
              const desc = Object.getOwnPropertyDescriptor(Object.getPrototypeOf(el), 'value');
              if (desc?.set) desc.set.call(el, valor);
              else el.value = valor;
              el.dispatchEvent(new InputEvent('input', { bubbles: true, data: valor, inputType: 'insertText' }));
              el.dispatchEvent(new Event('change', { bubbles: true }));
            } else {
              // ContentEditable / Quill rich-textarea do Gemini
              try {
                document.execCommand('selectAll', false, null);
                document.execCommand('delete', false, null);
              } catch {}
              el.innerHTML = '';
              const linhas = String(valor).split(/\r?\n/);
              for (const linha of linhas) {
                const p = document.createElement('p');
                if (linha.length === 0) p.appendChild(document.createElement('br'));
                else p.textContent = linha;
                el.appendChild(p);
              }
              el.dispatchEvent(new InputEvent('input', { bubbles: true, data: valor, inputType: 'insertFromPaste' }));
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
                accept: i.accept, multiple: i.multiple, id: i.id, name: i.name,
              })),
            };
          }

          // ---------- 2. Login automático na conta Google ----------
          const campoEmail = noGoogleAuth ? buscar('input[type=email],input#identifierId,input[name=identifier]') : null;
          const campoSenha = noGoogleAuth ? buscar('input[type=password],input[name=Passwd],input[name=password]') : null;
          const botaoEntrarLanding = noGemini ? botoes.find(b => /^(fazer login|entrar|sign in)$/i.test(texto(b))) : null;
          const verificacao =
            !!buscar('iframe[title*="recaptcha" i],iframe[title*="captcha" i],iframe[title*="challenge" i]') ||
            avisos.some(l => /(verificação em duas etapas|2-step verification|confirme que é você|verify it's you|use sua chave de acesso|use your passkey|toque em sim no smartphone|tap yes on your phone|digite o código|enter the code|não foi possível fazer login|couldn't sign you in|este navegador ou app pode não ser seguro)/i.test(l));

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

          // Detecção do seletor de modelo e de Neon High
          const candidatosModelo = noGemini ? botoes.filter(b => {
            const r = rotulo(b);
            return /\b(neon|high|pro|flash|racioc[ií]nio|thinking|r[aá]pido|fast|gemini\s*\d|2\.5|3\.|4\.)\b/i.test(r) ||
              !!b.closest('bard-mode-switcher,[data-test-id*="model"],[data-test-id*="bard-mode"]');
          }) : [];
          const botaoModelo = candidatosModelo.find(b => !!b.closest('bard-mode-switcher,[data-test-id*="bard-mode"],[data-test-id*="model"]'))
            ?? candidatosModelo.find(b => /\bneon\b/i.test(rotulo(b)))
            ?? candidatosModelo[0] ?? null;
          const textoModelo = botaoModelo ? texto(botaoModelo) || botaoModelo.getAttribute('aria-label') || '' : '';
          const modeloNeonHigh = noGemini && (
            /neon\s*high/i.test(textoModelo) ||
            botoes.some(b => /neon\s*high/i.test(rotulo(b)) && (
              b.getAttribute('aria-selected') === 'true' ||
              b.getAttribute('aria-pressed') === 'true' ||
              b.getAttribute('aria-checked') === 'true' ||
              !!b.closest('bard-mode-switcher,[data-test-id*="bard-mode"],[data-test-id*="model"]')
            ))
          );

          // Detecção do modo Tarefas (chip ativo no compositor ou botão pressionado)
          const areaCompositor = editor?.closest('input-container,form,.input-area-container,.text-input-field,.input-area') ?? document;
          const chipsCompositor = noGemini ? [...areaCompositor.querySelectorAll('button,[role=button],mat-chip,[class*="chip"],[class*="pill"],[class*="toolbox"]')].filter(visivel) : [];
          const chipTarefasAtivo = chipsCompositor.find(e =>
            /\b(tarefas|tasks)\b/i.test(rotulo(e)) && (
              e.getAttribute('aria-pressed') === 'true' ||
              e.getAttribute('aria-selected') === 'true' ||
              e.getAttribute('aria-checked') === 'true' ||
              /desmarcar|remover|remove|desativar|fechar|clear/i.test(rotulo(e)) ||
              !!e.querySelector('mat-icon,[aria-label*="remover" i],[aria-label*="desmarcar" i],[aria-label*="close" i],[aria-label*="remove" i]') ||
              /\bselected\b|\bactive\b|\bis-selected\b/i.test(e.className || '')
            )
          );
          const botaoTarefasGlobalAtivo = noGemini ? botoes.find(b =>
            /\b(tarefas|tasks)\b/i.test(rotulo(b)) && (
              b.getAttribute('aria-pressed') === 'true' ||
              b.getAttribute('aria-selected') === 'true' ||
              b.getAttribute('aria-checked') === 'true' ||
              /\bselected\b|\bactive\b/i.test(b.className || '')
            )
          ) : null;
          const modoTarefas = !!(chipTarefasAtivo || botaoTarefasGlobalAtivo);
          const modoAtual = modoTarefas ? 'Tarefas' : null;

          // ---------- 4. Ações de seleção de Modelo Neon High e Modo Tarefas ----------
          if (acao === 'abrir_menu_modelo' && noGemini) {
            if (modeloNeonHigh) return true;
            if (!botaoModelo) return false;
            botaoModelo.click();
            return true;
          }
          if (acao === 'escolher_neon_high' && noGemini) {
            if (modeloNeonHigh) return true;
            const opcoes = consultarTodos('[role=menuitem],[role=menuitemradio],[role=option],button,.mat-mdc-menu-item,[class*="menu-item"],[class*="option"]').filter(visivel);
            const exata = opcoes.find(o => /neon\s*high/i.test(rotulo(o)));
            if (exata) { exata.click(); return 'selecionado'; }
            const neon = opcoes.find(o => /\bneon\b/i.test(rotulo(o)) && !/low|medium|flash/i.test(rotulo(o)));
            if (neon) { neon.click(); return 'submenu_neon'; }
            const high = opcoes.find(o => /\bhigh\b/i.test(rotulo(o)));
            if (high) { high.click(); return 'selecionado'; }
            return false;
          }
          if (acao === 'ativar_tarefas' && noGemini) {
            if (modoTarefas) return true;
            // Primeiro tenta opção já visível (botão direto ou menu aberto)
            const opcoes = consultarTodos('[role=menuitem],[role=menuitemcheckbox],[role=menuitemradio],[role=option],button,[role=button]').filter(visivel);
            const direto = opcoes.find(o => /^(?:tarefas|modo tarefas|tasks)$/i.test(texto(o)) || /\b(?:modo\s+tarefas|tarefas)\b/i.test(rotulo(o)));
            if (direto && !/ferramentas|tools/i.test(texto(direto))) {
              direto.click();
              return 'clicado';
            }
            // Senão abre o menu Ferramentas / Tools no compositor
            const ferramentas = botoes.find(b =>
              /^(?:ferramentas|tools)$/i.test(texto(b)) ||
              /\b(?:ferramentas|tools|toolbox)\b/i.test(rotulo(b)) ||
              !!b.closest('[data-test-id*="toolbox"],toolbox-drawer'));
            if (ferramentas) {
              ferramentas.click();
              return 'menu_aberto';
            }
            return false;
          }

          // ---------- 5. Envio de anexos em blocos (DataTransfer sem abrir janela nativa) ----------
          if (acao === 'anexos_limpar') {
            window.__pmvniArquivos = [];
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
            alvo.partes.push(args.dados);
            return true;
          }
          if (acao === 'anexos_preparar_input' && noGemini) {
            if (window.__pmvniFileInput && !window.__pmvniFileInput.disabled) return 'pronto';
            const existente = consultarTodos('input[type=file]').find(i => !i.disabled);
            if (existente) { window.__pmvniFileInput = existente; return 'pronto'; }
            if (!window.__pmvniClickOrig) {
              window.__pmvniClickOrig = HTMLInputElement.prototype.click;
              HTMLInputElement.prototype.click = function() {
                if (this.type === 'file') { window.__pmvniFileInput = this; return; }
                return window.__pmvniClickOrig.apply(this, arguments);
              };
            }
            // Se já houver item de menu "Enviar arquivos" / "Upload files", clica nele.
            const itemUpload = consultarTodos('[role=menuitem],button,[role=button]').filter(visivel).find(b =>
              /(enviar arquivos?|fazer upload|carregar arquivos?|upload files?|do computador|from computer)/i.test(rotulo(b)));
            if (itemUpload) { itemUpload.click(); return window.__pmvniFileInput ? 'pronto' : 'menu_upload'; }
            // Senão clica no botão '+' / Adicionar arquivos do compositor.
            const botaoMais = botoes.find(b =>
              /(adicionar arquivos?|upload|anexar|add files?|open upload)/i.test(rotulo(b)) ||
              !!b.closest('uploader,[data-test-id*="upload"],[class*="upload-card"]'));
            if (botaoMais) { botaoMais.click(); return 'botao_mais'; }
            return false;
          }
          if (acao === 'anexos_aplicar' && noGemini) {
            if (window.__pmvniClickOrig) {
              HTMLInputElement.prototype.click = window.__pmvniClickOrig;
              window.__pmvniClickOrig = null;
            }
            const seletor = window.__pmvniFileInput ?? consultarTodos('input[type=file]').find(i => !i.disabled);
            if (!seletor) return false;
            const lista = window.__pmvniArquivos || [];
            if (lista.length === 0) return false;
            const dt = new DataTransfer();
            for (const item of lista) {
              const b64 = item.partes.join('');
              const bin = atob(b64);
              const bytes = new Uint8Array(bin.length);
              for (let i = 0; i < bin.length; i++) bytes[i] = bin.charCodeAt(i);
              dt.items.add(new File([bytes], item.nome, { type: item.tipo }));
            }
            seletor.files = dt.files;
            seletor.dispatchEvent(new Event('input', { bubbles: true }));
            seletor.dispatchEvent(new Event('change', { bubbles: true }));
            window.__pmvniArquivos = [];
            window.__pmvniFileInput = null;
            return dt.files.length;
          }
          if (acao === 'anexos_restaurar_hook') {
            if (window.__pmvniClickOrig) {
              HTMLInputElement.prototype.click = window.__pmvniClickOrig;
              window.__pmvniClickOrig = null;
            }
            return true;
          }

          // ---------- 6. Preencher e enviar prompt ----------
          const botaoEnviar = noGemini ? botoes.find(b => {
            if (b.disabled || b.getAttribute('aria-disabled') === 'true') return false;
            const r = rotulo(b);
            return /\b(enviar mensagem|enviar|send message|send|submit)\b/i.test(r) && !/enviar arquivos|upload|feedback/i.test(r);
          }) : null;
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
            ? consultarTodos('model-response,.model-response-text,message-content,.markdown,.response-container-content').filter(visivel).reverse()
            : [];
          if (args?.esperarOkAnexos) {
            for (const bloco of respostas.slice(0, 3)) {
              if (/\bOK_ANEXOS\b/i.test(texto(bloco))) { confirmouAnexos = true; break; }
            }
          }
          if (args?.inicio) {
            for (const bloco of respostas) {
              const inteiro = bloco.innerText ?? '';
              const linhas = inteiro.split(/\r?\n/);
              const normalizar = l => l.trim().replace(/^[`*_\s]+|[`*_\s]+$/g, '');
              const fim = linhas.findLastIndex(l => normalizar(l) === args.fim);
              const inicio = fim >= 0 ? linhas.slice(0, fim).findLastIndex(l => normalizar(l) === args.inicio) : -1;
              let bruto = null;
              if (fim >= 0 && inicio >= 0) {
                bruto = linhas.slice(inicio + 1, fim).join('\n').trim();
              } else {
                const posFim = inteiro.lastIndexOf(args.fim);
                const posInicio = posFim >= 0 ? inteiro.lastIndexOf(args.inicio, posFim) : -1;
                if (posInicio >= 0 && posFim > posInicio)
                  bruto = inteiro.slice(posInicio + args.inicio.length, posFim).trim();
              }
              if (bruto === null) continue;
              marcado = true;
              bruto = bruto.replace(/^```(?:json)?\s*/i, '').replace(/\s*```$/, '').trim();
              try {
                const dados = JSON.parse(bruto);
                if (dados && typeof dados === 'object' && !Array.isArray(dados) && Array.isArray(dados.secoes)) {
                  resultado = JSON.stringify(dados);
                  break;
                }
              } catch { /* O Gemini ainda pode estar concluindo a escrita do JSON. */ }
            }
          }

          const previewsAtuais = noGemini ? consultarTodos('uploader-file-preview,[data-test-id*="file-preview"],[class*="file-preview"]').filter(visivel).length : 0;
          const statusTarefa = noGemini ? avisos.findLast(l => /^(?:pensando|analisando|executando|lendo|planejando|thinking|running|analyzing|working)/i.test(l))?.slice(0, 120) : null;
          const erro = avisos.findLast(l => /(ocorreu um erro|algo deu errado|something went wrong|limite de arquivos|file limit|não foi possível gerar|unable to process|too many requests)/i.test(l))?.slice(0, 160);

          return {
            origemAtual: origin,
            noGemini,
            campo: !!editor,
            login: noGoogleAuth || !!botaoEntrarLanding,
            etapaEmail: noGoogleAuth && !campoSenha && (!!campoEmail || consultarTodos('[data-identifier],[data-email]').some(visivel)),
            etapaSenha: noGoogleAuth && !!campoSenha,
            verificacao,
            modeloAtual: textoModelo || null,
            modeloNeonHigh,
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
            e.DownloadOperation.StateChanged += (op, _) =>
            {
                if (op.State == CoreWebView2DownloadState.Completed)
                {
                    lock (travaDownload) ultimoDownloadJson = destino;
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
        lock (travaDownload) ultimoDownloadJson = null;

        if (novaConversa)
            await AbrirAsync(ct);

        await AguardarAsync(s => s.NoGemini && s.Campo, etapa, TimeSpan.FromMinutes(3), null, progresso, ct, permitirLogin: true);
        ConfirmarSessao();

        // 1. Garantir modelo Neon High (e modo Tarefas quando for o turno principal de análise).
        var estadoPronto = await GarantirModeloEModoAsync(etapa, exigirTarefas: exigirJson, progresso, ct);

        // 2. Anexar todos os arquivos deste turno (se houver).
        if (anexos.Length > 0)
        {
            progresso?.Report($"{etapa} · enviando {anexos.Length} arquivo(s) para o Gemini Web…");
            await EnviarAnexosAsync(etapa, anexos, ct);
            var nomes = anexos.Select(a => a.Nome).ToArray();
            using var esperaAnexos = CancellationTokenSource.CreateLinkedTokenSource(ct);
            esperaAnexos.CancelAfter(TimeSpan.FromMinutes(2));
            try
            {
                while (await ExecutarAsync<bool?>("anexados", nomes, esperaAnexos.Token) != true)
                    await Task.Delay(500, esperaAnexos.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                await SalvarDiagnosticoAsync($"{etapa}: anexos não confirmados", ct);
                throw new InvalidDataException($"{etapa}: o Gemini Web não confirmou o carregamento de todos os {anexos.Length} arquivos anexados.");
            }
        }

        // 3. Reconfirmar Neon High + modo Tarefas após o upload (alguns layouts resetam o modo ao anexar).
        estadoPronto = await GarantirModeloEModoAsync(etapa, exigirTarefas: exigirJson, progresso, ct);

        // 4. Montar prompt com marcadores exclusivos (quando exigir JSON) e enviar.
        var id = Guid.NewGuid().ToString("N");
        var inicioMarca = $"PMVNI_INICIO_{id}";
        var fimMarca = $"PMVNI_FIM_{id}";
        object marcas = exigirJson
            ? new { inicio = (string?)inicioMarca, fim = (string?)fimMarca, esperarOkAnexos = false }
            : new { inicio = (string?)null, fim = (string?)null, esperarOkAnexos = true };

        var textoEnvio = exigirJson
            ? $"{pedido}\n\nEntregue o objeto JSON completo entre duas linhas isoladas com {inicioMarca} e {fimMarca}."
            : pedido;

        if (await ExecutarAsync<bool?>("pergunta", new { texto = textoEnvio }, ct) != true)
            throw new InvalidDataException($"{etapa}: o campo de mensagem do Gemini Web ficou indisponível.");

        await Task.Delay(500, ct);
        if (await ExecutarAsync<bool?>("enviar", null, ct) != true)
            throw new InvalidDataException($"{etapa}: não foi possível acionar o botão Enviar no Gemini Web.");

        if (!exigirJson)
        {
            progresso?.Report($"{etapa} · aguardando confirmação de recebimento dos anexos…");
            await AguardarAsync(s => s.ConfirmouAnexos && !s.Gerando, etapa, TimeSpan.FromMinutes(3), marcas, progresso, ct);
            return new(estadoPronto.ModeloAtual ?? GeminiWebAnalise.ModeloObrigatorio, estadoPronto.ModoAtual ?? GeminiWebAnalise.ModoObrigatorio, new JsonObject());
        }

        progresso?.Report($"{etapa} · Gemini Web ({GeminiWebAnalise.ModeloObrigatorio} · modo {GeminiWebAnalise.ModoObrigatorio}) executando a análise…");
        var recebido = await AguardarAsync(s => s.Resultado is { Length: > 0 } || LerDownloadJsonSePronto() is not null,
            etapa, TimeSpan.FromMinutes(25), marcas, progresso, ct);

        var jsonBruto = recebido.Resultado ?? LerDownloadJsonSePronto();
        if (jsonBruto is not { Length: > 0 } || JsonNode.Parse(jsonBruto) is not JsonObject dados)
            throw new GeminiWebAnalise.FormatoRespostaGeminiException($"{etapa}: o Gemini Web não devolveu um objeto JSON válido.");

        var modeloConfirmado = recebido.ModeloNeonHigh ? (recebido.ModeloAtual ?? GeminiWebAnalise.ModeloObrigatorio) : (estadoPronto.ModeloAtual ?? GeminiWebAnalise.ModeloObrigatorio);
        var modoConfirmado = recebido.ModoTarefas ? (recebido.ModoAtual ?? GeminiWebAnalise.ModoObrigatorio) : (estadoPronto.ModoAtual ?? GeminiWebAnalise.ModoObrigatorio);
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

    async Task<Estado> GarantirModeloEModoAsync(string etapa, bool exigirTarefas, IProgress<string>? progresso, CancellationToken ct)
    {
        bool Atende(Estado? s) => s is { NoGemini: true, Campo: true, ModeloNeonHigh: true } && (!exigirTarefas || s.ModoTarefas);

        for (int tentativa = 0; tentativa < 4; tentativa++)
        {
            var atual = await EstadoAsync(ct);
            if (Atende(atual)) return atual!;

            if (atual is not { ModeloNeonHigh: true })
            {
                await ExecutarAsync<bool?>("abrir_menu_modelo", null, ct);
                await Task.Delay(500, ct);
                var passo = await ExecutarAsync<string?>("escolher_neon_high", null, ct);
                if (passo == "submenu_neon")
                {
                    await Task.Delay(450, ct);
                    await ExecutarAsync<string?>("escolher_neon_high", null, ct);
                }
                await Task.Delay(500, ct);
            }

            if (exigirTarefas)
            {
                atual = await EstadoAsync(ct);
                if (atual is not { ModoTarefas: true })
                {
                    var passoModo = await ExecutarAsync<string?>("ativar_tarefas", null, ct);
                    if (passoModo == "menu_aberto")
                    {
                        await Task.Delay(500, ct);
                        await ExecutarAsync<string?>("ativar_tarefas", null, ct);
                    }
                    await Task.Delay(500, ct);
                }
            }
        }

        // Se a interface do Gemini mudou e a seleção automática não confirmou, grava diagnóstico
        // e aguarda o usuário selecionar diretamente na janela aberta do WebView2.
        await SalvarDiagnosticoAsync($"{etapa}: aguardando confirmação de Neon High{(exigirTarefas ? " e Tarefas" : "")}", ct);
        progresso?.Report(exigirTarefas
            ? "Selecione o modelo Neon High e o modo Tarefas na janela do Gemini Web para continuar…"
            : "Selecione o modelo Neon High na janela do Gemini Web para continuar…");
        return await AguardarAsync(s => Atende(s), etapa, TimeSpan.FromMinutes(3), null, progresso, ct);
    }

    async Task EnviarAnexosAsync(string etapa, GeminiWebAnalise.AnexoGemini[] anexos, CancellationToken ct)
    {
        await ExecutarAsync<bool?>("anexos_limpar", null, ct);
        try
        {
            // Envia cada arquivo em fatias de 256 KB em base64 para não estourar limite de script no WebView2.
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

            // Localiza ou dispara o input[type=file] do Gemini sem abrir a janela nativa do Windows.
            bool pronto = false;
            for (int tentativa = 0; tentativa < 6 && !pronto; tentativa++)
            {
                var res = await ExecutarAsync<string?>("anexos_preparar_input", null, ct);
                if (res == "pronto") { pronto = true; break; }
                await Task.Delay(500, ct);
            }

            var totalAplicado = await ExecutarAsync<int?>("anexos_aplicar", null, ct);
            if (totalAplicado is null or <= 0)
            {
                await SalvarDiagnosticoAsync($"{etapa}: input[type=file] não encontrado", ct);
                throw new InvalidDataException($"{etapa}: o Gemini Web não exibiu o seletor de envio de arquivos.");
            }
        }
        finally
        {
            await ExecutarAsync<bool?>("anexos_restaurar_hook", null, CancellationToken.None);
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
                        if (estado.Marcado && !estado.Gerando)
                        {
                            marcadorVisto ??= Environment.TickCount64;
                            if (Environment.TickCount64 - marcadorVisto > 15_000)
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
