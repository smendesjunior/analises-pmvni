#if PMVNI_DEEPSEEK_DEV
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Web.WebView2.Core;
using Pmvni.Agentes;

namespace Pmvni.App;

internal sealed class DeepSeekWebView(CoreWebView2 web, CredencialSite? credencial)
{
    internal const string Origem = "https://chat.deepseek.com";
    internal const string Endereco = Origem + "/";
    internal sealed record Estado(string? Modo, bool Ativo, bool Campo, bool Login, bool Verificacao, bool Enviar, string? Erro, string? Resultado, bool Marcado, string? Truncado);
    bool loginEnviado;

    const string Script = """
        (acao, args) => {
          if (location.origin !== 'https://chat.deepseek.com') return null;
          const visivel = e => !!e && e.getClientRects().length > 0 && getComputedStyle(e).visibility !== 'hidden';
          const buscar = sel => [...document.querySelectorAll(sel)].find(visivel);
          const texto = e => e?.innerText?.trim() ?? '';
          const botoes = [...document.querySelectorAll('button,[role=button],a')].filter(visivel);
          const editor = buscar('textarea,[contenteditable=true]');
          const modo = [...document.querySelectorAll('span,div,button,[role=button]')].findLast(e =>
            /^(Pensamento Profundo|DeepThink(?: \(R1\))?)$/i.test(e.textContent.trim()) && visivel(e));
          const ativo = !!modo?.closest('[aria-pressed=true],[aria-selected=true],[data-state=on]');
          const senha = buscar('input[type=password]');
          const enviar = buscar('[role=button].ds-button--primary.ds-button--filled.ds-button--circle:not(.ds-button--disabled)');
          const avisos = document.body?.innerText?.split('\n') ?? [];
          const verificacao = !!buscar('iframe[title*="captcha" i],iframe[title*="challenge" i]') ||
            avisos.some(l => /^(?:vamos confirmar que você é humano|confirme que você é humano|verifique sua conta|verify your account|verify (?:that )?you are human|verificação de segurança|security verification|complete a verificação)/i.test(l.trim()));
          const login = !!senha || botoes.some(e => /^(Log in|Sign in|Entrar|Fazer login)$/i.test(texto(e)));
          function preencher(el, valor) {
            el.focus();
            if (el instanceof HTMLInputElement || el instanceof HTMLTextAreaElement)
              Object.getOwnPropertyDescriptor(Object.getPrototypeOf(el), 'value').set.call(el, valor);
            else el.textContent = valor;
            el.dispatchEvent(new InputEvent('input', { bubbles: true, data: valor, inputType: 'insertText' }));
            if (el instanceof HTMLInputElement) el.dispatchEvent(new Event('change', { bubbles: true }));
          }
          if (acao === 'modo' && !verificacao && modo) { if (!ativo) modo.click(); return true; }
          if (acao === 'pergunta' && !verificacao && editor && ativo) { preencher(editor, args.texto); return true; }
          if (acao === 'enviar' && !verificacao && editor && ativo && enviar) { enviar.click(); return true; }
          if (acao === 'anexos' && !verificacao && editor && ativo) {
            const seletor = document.querySelector('input[type=file]');
            if (!seletor) return false;
            const itens = new DataTransfer();
            for (const item of args) {
              const bytes = Uint8Array.from(atob(item.bytes), c => c.charCodeAt(0));
              itens.items.add(new File([bytes], item.nome, { type: item.tipo }));
            }
            seletor.files = itens.files;
            seletor.dispatchEvent(new Event('input', { bubbles: true }));
            seletor.dispatchEvent(new Event('change', { bubbles: true }));
            return true;
          }
          if (acao === 'anexados') return args.every(nome => avisos.some(l => l.trim().includes(nome)));
          if (acao === 'login' && !verificacao && senha && !editor) {
            const form = senha.form ?? senha.closest('form,[role=form],main') ?? document;
            const usuario = [...form.querySelectorAll('input[type=email],input[name=email],input[autocomplete=username],input[type=text]')].find(visivel);
            const botao = botoes.find(e => form.contains(e) && /^(Log in|Sign in|Entrar|Fazer login)$/i.test(texto(e)));
            if (!usuario || !botao) return false;
            if (!usuario.value && !senha.value) preencher(usuario, args.usuario);
            if (usuario.value === args.usuario && !senha.value) preencher(senha, args.senha);
            if (usuario.value === args.usuario && senha.value === args.senha && !botao.disabled &&
                botao.getAttribute('aria-disabled') !== 'true' && !botao.classList.contains('ds-button--disabled')) {
              botao.click();
              return true;
            }
            return false;
          }
          if (acao !== 'estado') return false;
          let resultado = null, marcado = false;
          if (args?.inicio) {
            const blocos = [...document.querySelectorAll('.ds-markdown')].filter(visivel).reverse();
            for (const bloco of blocos) {
              const inteiro = texto(bloco);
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
              if (bruto.length > 64000) continue;
              try {
                const dados = JSON.parse(bruto);
                if (dados && typeof dados === 'object' && !Array.isArray(dados) && Array.isArray(dados[args.lista])) {
                  resultado = JSON.stringify(dados);
                  break;
                }
              } catch { /* O Chat ainda pode estar concluindo a mensagem. */ }
            }
          }
          const erro = avisos.findLast(l => /falha no envio|server.*busy|servidor.*ocupado|tente novamente mais tarde|too many requests/i.test(l));
          const truncado = avisos.findLast(l => /limite de tamanho atingido|size limit reached|only read the first \d+%/i.test(l));
          return { modo: texto(modo), ativo, campo: !!editor, login, verificacao, enviar: !!enviar, erro: erro?.slice(0, 140), resultado, marcado, truncado: truncado?.slice(0, 140) };
        }
        """;

    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    async Task<T?> ExecutarAsync<T>(string acao, object? args, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!Uri.TryCreate(web.Source, UriKind.Absolute, out var uri) || uri.GetLeftPart(UriPartial.Authority) != Origem)
            return default;
        var chamada = $"({Script})({JsonSerializer.Serialize(acao)},{JsonSerializer.Serialize(args, Json)})";
        var bruto = await web.ExecuteScriptAsync(chamada).AsTask().WaitAsync(ct);
        return JsonSerializer.Deserialize<T>(bruto, Json);
    }

    internal async Task<Estado?> EstadoAsync(CancellationToken ct) => await ExecutarAsync<Estado>("estado", null, ct);

    internal async Task<bool> TentarLoginAsync(CancellationToken ct)
    {
        if (loginEnviado || credencial is null) return false;
        loginEnviado = await ExecutarAsync<bool?>("login", credencial, ct) == true;
        return loginEnviado;
    }

    internal void ConfirmarSessao() => loginEnviado = false;

    internal async Task<DeepSeekChatDev.RespostaChat> SolicitarAsync(string etapa, string pedido, DeepSeekChatDev.AnexoChat[] anexos, CancellationToken ct)
    {
        await AbrirAsync(ct);
        await AguardarAsync(s => s.Campo && !string.IsNullOrEmpty(s.Modo), etapa, TimeSpan.FromSeconds(40), null, ct, permitirLogin: true);
        ConfirmarSessao();
        if (await ExecutarAsync<bool?>("modo", null, ct) != true)
            throw new InvalidDataException("O DeepSeek não exibiu Pensamento Profundo.");
        var pronto = await AguardarAsync(s => s.Ativo, etapa, TimeSpan.FromSeconds(8), null, ct);
        if (await ExecutarAsync<bool?>("anexos", anexos, ct) != true)
            throw new InvalidDataException($"{etapa}: o DeepSeek não exibiu o seletor de anexos.");
        var nomes = anexos.Select(a => Path.GetFileNameWithoutExtension(a.Nome)).ToArray();
        using (var carregar = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            carregar.CancelAfter(TimeSpan.FromSeconds(45));
            try
            {
                while (await ExecutarAsync<bool?>("anexados", nomes, carregar.Token) != true)
                    await Task.Delay(300, carregar.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            { throw new InvalidDataException($"{etapa}: o DeepSeek não confirmou todos os anexos do lote."); }
        }

        var id = Guid.NewGuid().ToString("N");
        var marcas = new { inicio = $"PMVNI_INICIO_{id}", fim = $"PMVNI_FIM_{id}", lista = etapa.StartsWith("Auditoria", StringComparison.Ordinal) ? "controles" : "secoes" };
        var pergunta = $"{pedido}\nEntregue somente um objeto JSON completo entre duas linhas isoladas com {marcas.inicio} e {marcas.fim}.";
        if (await ExecutarAsync<bool?>("pergunta", new { texto = pergunta }, ct) != true)
            throw new InvalidDataException($"{etapa}: o campo do Chat ficou indisponível antes do envio.");
        await AguardarAsync(s => s.Enviar && s.Ativo, etapa, TimeSpan.FromSeconds(60), null, ct);
        if (await ExecutarAsync<bool?>("enviar", null, ct) != true)
            throw new InvalidDataException($"{etapa}: o Chat não confirmou o botão Enviar.");
        var recebido = await AguardarAsync(s => s.Resultado is { Length: > 0 }, etapa, TimeSpan.FromMinutes(4), marcas, ct);
        if (recebido.Resultado is not { Length: > 0 } json || JsonNode.Parse(json) is not JsonObject dados)
            throw new DeepSeekChatDev.FormatoRespostaChatException($"{etapa}: o Chat não devolveu um objeto JSON válido.");
        return new(pronto.Modo!, dados);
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
            if (!await fim.Task.WaitAsync(TimeSpan.FromSeconds(45), ct)) throw new InvalidDataException("O WebView não conseguiu abrir o DeepSeek Chat.");
        }
        finally
        {
            web.NavigationStarting -= Iniciou;
            web.NavigationCompleted -= Terminou;
        }
    }

    async Task<Estado> AguardarAsync(Func<Estado, bool> pronto, string etapa, TimeSpan prazo, object? marcas, CancellationToken ct, bool permitirLogin = false)
    {
        using var espera = CancellationTokenSource.CreateLinkedTokenSource(ct);
        espera.CancelAfter(prazo);
        long? marcadorVisto = null;
        try
        {
            while (true)
            {
                if (await ExecutarAsync<Estado>("estado", marcas, espera.Token) is { } estado)
                {
                    if (estado.Verificacao) throw new InvalidDataException($"{etapa}: o Chat pediu verificação humana. Conclua no WebView e retome.");
                    if (marcas is not null && estado.Truncado is { Length: > 0 })
                        throw new InvalidDataException($"{etapa}: o DeepSeek truncou os anexos ({estado.Truncado}).");
                    if (pronto(estado)) return estado;
                    if (estado.Marcado)
                    {
                        marcadorVisto ??= Environment.TickCount64;
                        if (Environment.TickCount64 - marcadorVisto > 12000)
                            throw new DeepSeekChatDev.FormatoRespostaChatException($"{etapa}: o JSON recebido não contém a lista exigida pelo roteiro.");
                    }
                    if (estado.Login && !estado.Campo)
                    {
                        if (!permitirLogin || credencial is null) throw new InvalidDataException($"{etapa}: o DeepSeek pediu novo login.");
                        await TentarLoginAsync(espera.Token);
                    }
                    if (estado.Erro is { Length: > 0 }) throw new InvalidDataException($"{etapa}: {estado.Erro}");
                }
                await Task.Delay(600, espera.Token);
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        { throw new InvalidDataException($"{etapa}: o DeepSeek não respondeu no prazo."); }
    }
}
#endif
