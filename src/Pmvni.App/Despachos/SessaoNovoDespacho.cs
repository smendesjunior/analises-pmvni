using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Pmvni.Revisao;
using Windows.Data.Pdf;
using Windows.Storage;
using Windows.Storage.Streams;

namespace Pmvni.App;

/// <summary>Um Novo despacho em curso (desenho §10.2–§10.9), ou o "Gerar PDF" de um despacho do editor que ficou sem PDF: liga o
/// <see cref="RascunhoDespacho"/> e a <see cref="EmissaoDespacho"/> (preparar na pasta de trabalho <c>&lt;dados&gt;\despachos\&lt;guid&gt;</c>,
/// gravar na pasta do processo só depois da conferência das páginas) e desenha as páginas do PDF pelo <c>Windows.Data.Pdf</c>. O que é
/// lento (leitura do pacote, preparo, gravação) roda em <c>Task.Run</c>; a página é atualizada por quem chama (a janela), na thread da
/// interface. O kit é só lido; o <c>.rpmvni</c> é lido sem trava e nunca alterado.</summary>
internal sealed class SessaoNovoDespacho
{
    CancellationTokenSource? preparo;
    Task<Preparacao>? tarefaDoPreparo; // o trabalho em segundo plano do preparo em curso (o fechamento do app espera por ele)
    DespachoFinal? final;
    FonteDespacho? fontePreparada;
    string? pastaTrabalho;

    SessaoNovoDespacho(TipoDespacho tipo, string raizKit, string raizTrabalho, string? docxGravado)
    {
        Tipo = tipo;
        RaizKit = raizKit;
        RaizTrabalho = raizTrabalho;
        DocxGravado = docxGravado;
    }

    /// <summary>Um Novo despacho do tipo <paramref name="tipo"/>, com os modelos lidos de <paramref name="raizKit"/>.</summary>
    public static SessaoNovoDespacho Novo(TipoDespacho tipo, string raizKit, string raizTrabalho) => new(tipo, raizKit, raizTrabalho, null);

    /// <summary>"Gerar PDF" de um despacho já gravado pelo editor (só o PDF; o DOCX não muda).</summary>
    public static SessaoNovoDespacho ParaPdf(string docx, string raizTrabalho) => new(TipoDespacho.NaoIdentificado, "", raizTrabalho, docx)
    {
        Passo = PassoNovoDespacho.Conferencia,
    };

    public TipoDespacho Tipo { get; private set; }
    public string RaizKit { get; }
    /// <summary><c>&lt;dados&gt;\despachos</c>: cada preparo usa uma subpasta nova (um guid), apagada depois de gravar, voltar ou cancelar.</summary>
    public string RaizTrabalho { get; }
    public string? DocxGravado { get; }
    public bool SoPdf => DocxGravado is not null;

    public ModeloDespacho? Modelo { get; private set; }
    public InfoModelo? Info { get; private set; }
    public TextosFixos? Textos { get; private set; }
    /// <summary>A página do modelo (cabeçalho, tarja, rodapé, margens e fontes), lida do DOCX do kit: a prévia é desenhada nela.</summary>
    public LayoutDespacho? Layout { get; private set; }

    public IReadOnlyList<Processo> Processos { get; set; } = [];
    public Processo? Processo { get; private set; }
    /// <summary>Os <c>.rpmvni</c> da pasta do processo (os relatórios base possíveis).</summary>
    public IReadOnlyList<RelatorioEncontrado> Relatorios { get; private set; } = [];
    /// <summary>Os relatórios escolhidos à mão ("Escolher arquivo…") para este processo: entram na lista depois dos da pasta.</summary>
    public List<string> RelatoriosEscolhidos { get; } = [];
    public string? CaminhoPacote { get; private set; }
    public PacoteAberto? Pacote { get; private set; }
    /// <summary>A etapa nova (primeira) e as existentes, da de maior número para a de menor.</summary>
    public IReadOnlyList<EtapaDespacho> Etapas { get; private set; } = [];
    public EtapaDespacho? Etapa { get; private set; }
    public IReadOnlyList<string> Bloqueios { get; private set; } = [];
    public List<string> AvisosConfirmados { get; } = [];
    public RascunhoDespacho? Rascunho { get; private set; }

    public PassoNovoDespacho Passo { get; set; } = PassoNovoDespacho.Origem;
    public Preparacao? Preparacao { get; private set; }
    public string? UrlQr { get; private set; }
    public SortedSet<int> Conferidas { get; } = new();
    public bool Preparando => preparo is not null;

    /// <summary>Gravando na pasta do processo agora: trocar de módulo, abrir outro despacho ou fechar esperam (nunca "Nada foi gravado").</summary>
    public bool Gravando { get; private set; }

    public bool Descartada { get; private set; }

    /// <summary>O modelo, a estrutura dele e os textos fixos do tipo, lidos no lugar e da mesma fonte do registro (<see cref="ModelosDisponiveis.Fonte"/>;
    /// síncrono, para <c>Task.Run</c>). Tipo indisponível: <see cref="InvalidOperationException"/> com o motivo do registro.</summary>
    public static (ModeloDespacho Modelo, InfoModelo Info, TextosFixos Textos, LayoutDespacho Layout) LerModelo(ModelosDisponiveis m, TipoDespacho t)
    {
        if (FluxoNovoDespacho.MotivoDesabilitado(t, m, false) is { } motivo) throw new InvalidOperationException(motivo);
        var modelo = m.Modelos.Single(x => x.Tipo == t);
        var bytes = File.ReadAllBytes(modelo.Caminho);
        if (FormularioDespacho.UsaFormulario(t))
            // O layout sai do modelo já com o fecho de assinatura: sem ele, os parágrafos acrescentados ficavam sem formato (à esquerda).
            return (modelo, PreenchimentoDocx.LerModelo(bytes, t), new TextosFixos(t, modelo.CaminhoRelativo, modelo.Sha256, []),
                LayoutDespacho.Ler(FormularioDespacho.ComFecho(bytes)));
        var fonte = m.Fonte ?? throw new InvalidOperationException(FontesModelos.AtualizeOKit);
        bytes = PreenchimentoDocx.ComProfissional(bytes, Pmvni.Composicao.Profissional.Atual);
        var info = PreenchimentoDocx.LerModelo(bytes, t);
        return (modelo, info, TextosFixos.Ler(fonte, t), LayoutDespacho.Ler(bytes));
    }

    public void DefinirModelo((ModeloDespacho Modelo, InfoModelo Info, TextosFixos Textos, LayoutDespacho Layout) m)
    {
        if (Rascunho is not null) rascunhoAnterior = Rascunho;
        Tipo = m.Modelo.Tipo;
        Salvamento = null;
        Modelo = m.Modelo;
        Info = m.Info;
        Textos = m.Textos;
        Layout = m.Layout;
        Rascunho = null;
        AvisosConfirmados.Clear();
        Passo = PassoNovoDespacho.Origem;
    }

    /// <summary>Os <c>.rpmvni</c> e as etapas (a nova primeiro) do processo (síncrono, para <c>Task.Run</c>).</summary>
    public static (IReadOnlyList<RelatorioEncontrado> Relatorios, IReadOnlyList<EtapaDespacho> Etapas, EtapaDespacho Sugerida) LerProcesso(Processo p, DateOnly hoje)
    {
        var relatorios = Pmvni.Revisao.Processos.Detalhar(p, CancellationToken.None).Relatorios.Where(r => r.Tipo == TipoRelatorio.Pacote).ToList();
        var etapas = new List<EtapaDespacho> { Pmvni.Revisao.Etapas.Nova(p.Pasta, hoje) };
        etapas.AddRange(Pmvni.Revisao.Etapas.Existentes(p.Pasta));
        var sugerida = Pmvni.Revisao.Etapas.Sugerida(p.Pasta, hoje);
        return (relatorios, etapas, etapas.FirstOrDefault(e => e.Nome == sugerida.Nome) ?? sugerida);
    }

    public void DefinirProcesso(Processo p, IReadOnlyList<RelatorioEncontrado> relatorios, IReadOnlyList<EtapaDespacho> etapas, EtapaDespacho etapa)
    {
        if (Processo != p) RelatoriosEscolhidos.Clear();
        rascunhoAnterior = null; // outro processo: o texto do anterior não serve
        Salvamento = null;
        Processo = p;
        Relatorios = relatorios;
        Etapas = etapas;
        Etapa = etapas.FirstOrDefault(e => e.Nome == etapa.Nome) ?? etapa;
        CaminhoPacote = null;
        Pacote = null;
        Bloqueios = [];
        Rascunho = null;
        AvisosConfirmados.Clear();
        Passo = PassoNovoDespacho.Origem;
    }

    /// <summary>O pacote gravado (lido sem trava) e o que impede o despacho (desenho §10.3).</summary>
    public void DefinirPacote(string caminho, PacoteAberto pacote, IReadOnlyList<string> bloqueios)
    {
        CaminhoPacote = caminho;
        Pacote = pacote;
        Bloqueios = bloqueios;
        if (Rascunho is not null) rascunhoAnterior = Rascunho;
        Rascunho = null;
        AvisosConfirmados.Clear();
        Passo = PassoNovoDespacho.Origem;
    }

    /// <summary>O rascunho que estava na tela antes de trocar o relatório base, o tipo ou "Sem relatório" (mesmo processo): o que foi
    /// escrito passa para o rascunho novo em <see cref="Montar"/>.</summary>
    RascunhoDespacho? rascunhoAnterior;

    /// <summary>Lê o rascunho guardado em disco do processo e do tipo (null = nenhum); a janela liga a <see cref="RascunhosGuardados"/>.</summary>
    public Func<Processo, TipoDespacho, RascunhoGuardado?>? LerGuardado { get; set; }

    /// <summary>O último <see cref="Montar"/> trouxe as edições guardadas em disco (null = não).</summary>
    public RascunhoGuardado? Recuperado { get; private set; }
    internal SalvamentoRascunho? Salvamento { get; private set; }
    internal SalvamentoRascunho SalvamentoAvulso(string pasta) => Salvamento ??= new(pasta, Tipo, null);

    bool ignorarGuardado;

    /// <summary>"Substituir o despacho pelo relatório": o próximo <see cref="Montar"/> começa só do relatório, sem as edições da tela nem as
    /// guardadas em disco.</summary>
    public void EsquecerEdicoes()
    {
        Rascunho = null;
        rascunhoAnterior = null;
        ignorarGuardado = true;
    }

    /// <summary>O último <see cref="Montar"/> trouxe texto que o usuário escreveu: o resumo automático da IA não roda (trocaria esse texto).</summary>
    public bool TrouxeEdicoes { get; private set; }

    /// <summary>Monta o rascunho (passo 2) a partir do pacote gravado e da etapa. Se havia um rascunho do mesmo processo (troca de relatório,
    /// de tipo ou "Sem relatório"), o que já foi editado passa para o novo: cabeçalho, as exigências do mesmo item e as escritas à mão
    /// (sem relatório, todas as exigências do anterior ficam).</summary>
    public void Montar()
    {
        if (Info is null || Etapa is null) throw new InvalidOperationException("Escolha o processo e a pasta da etapa.");
        // Sem relatório (correções 2026-11-15): o despacho começa só com o cabeçalho do processo; com relatório, só os itens que não atendem.
        var novo = Pacote is null
            ? ConteudoDespacho.MontarEmBranco(Tipo, Info, Etapa.Data, ProtocoloDoProcesso(), Processo?.Requerente ?? "")
            : ConteudoDespacho.Montar(Tipo, Pacote.Conteudo.Projeto, Info, Etapa);
        TrouxeEdicoes = false;
        Recuperado = null;
        // 2026-12-07: sem rascunho na tela, as edições guardadas em disco deste processo e tipo voltam (RascunhosGuardados).
        var anterior = Rascunho ?? rascunhoAnterior;
        var deOutroTipo = anterior is not null && anterior.Tipo != Tipo ? anterior : null;
        if (anterior?.Tipo != Tipo && !ignorarGuardado && Processo is { } processo && LerGuardado?.Invoke(processo, Tipo) is { } guardado)
        {
            anterior = ConteudoDespacho.MontarEmBranco(Tipo, Info, Etapa.Data, novo.Protocolo, novo.Requerente);
            anterior.RecuperarEdicoes(guardado.Estado);
            Recuperado = guardado;
        }
        ignorarGuardado = false;
        if (anterior is { } antes)
        {
            TrouxeEdicoes = Recuperado is not null || FluxoNovoDespacho.TemEdicoes(antes);
            if (antes.Tipo == novo.Tipo) TrazerDoAnterior(antes, novo);
        }
        if (Processo is { } p)
        {
            Salvamento ??= new(p.Pasta, Tipo, Recuperado);
            if (Recuperado is not null) Salvamento.Reconhecer(novo, CaminhoPacote);
        }
        if (deOutroTipo is { } origem) FluxoNovoDespacho.TransferirIdentificacao(origem, novo);
        rascunhoAnterior = null;
        Rascunho = novo;
        Passo = PassoNovoDespacho.Conteudo;
    }

    /// <summary>O que o rascunho anterior tinha passa ao novo: as exigências escritas à mão ou pela IA (sem relatório, todas), com a
    /// marcação, e as edições (<see cref="FluxoNovoDespacho.TransferirEdicoes"/>, que também tira os itens já resumidos pela IA).
    /// Auditoria 2026-12-07: a troca de etapa com relatório perdia as exigências escritas à mão e as reescritas pela IA (só sem relatório
    /// elas passavam); agora Montar e DefinirEtapa usam a mesma regra.</summary>
    void TrazerDoAnterior(RascunhoDespacho antes, RascunhoDespacho novo)
    {
        // Ao retomar sem relatório, manter os identificadores das exigências também preserva a formatação de cada campo.
        if (Pacote is not null || antes.Pendencias.All(p => p.ItemId.StartsWith("manual-", StringComparison.Ordinal)))
            novo.CopiarExigenciasManuais(antes);
        else
        {
            // Sem relatório, todas as exigências passam a ser manuais, na ordem do rascunho.
            foreach (var p in antes.Pendencias)
            {
                var id = novo.AdicionarExigencia(p.Texto, p.Fundamento, p.Grupo);
                novo.Marcar(id, p.Incluida);
                novo.DefinirRico("exigencia:" + id + ":texto", antes.Rico("exigencia:" + p.ItemId + ":texto", p.Texto));
            }
        }
        FluxoNovoDespacho.TransferirEdicoes(antes, novo);
    }

    /// <summary>Outra pasta da etapa (outra data): um rascunho novo com o que já foi editado (<see cref="TrazerDoAnterior"/>).</summary>
    public void DefinirEtapa(EtapaDespacho etapa)
    {
        Etapa = etapa;
        if (Rascunho is not { } antes || Info is null) return;
        var novo = Pacote is null
            ? ConteudoDespacho.MontarEmBranco(Tipo, Info, etapa.Data, ProtocoloDoProcesso(), Processo?.Requerente ?? "")
            : ConteudoDespacho.Montar(Tipo, Pacote.Conteudo.Projeto, Info, etapa);
        TrazerDoAnterior(antes, novo);
        Rascunho = novo;
    }

    // ---------- resumo da IA (2026-12-07) ----------

    /// <summary>Por que o último resumo da IA não entrou (null = entrou, ou ainda não foi tentado); a correção automática o acrescenta à
    /// mensagem do fim.</summary>
    public string? MotivoSemResumo { get; set; }

    /// <summary>O rascunho atual pede o resumo da IA: correção a partir do relatório, com exigência incluída, sem edições trazidas de antes
    /// e sem o resumo já aplicado (rascunho recuperado).</summary>
    public bool PedeResumoIa =>
        Tipo == TipoDespacho.Correcao && Pacote is not null && !TrouxeEdicoes
        && Rascunho is { ResumoIaAplicado: false } r && r.Pendencias.Any(p => p.Incluida);

    /// <summary>A prévia: o rascunho ou, antes dele, o próprio modelo do kit com os campos a preencher (nunca a folha em branco).
    /// <paramref name="comOcultos"/>: os grupos fora do despacho também (a folha da tela os mostra em cinza; o DOCX não).</summary>
    public IReadOnlyList<ParagrafoPrevia> Previa(bool comOcultos = false) =>
        Info is { } i && Textos is { } t
            ? ConteudoDespacho.Previa(i, Rascunho ?? ConteudoDespacho.MontarEmBranco(Tipo, i, Etapa?.Data ?? DateOnly.FromDateTime(DateTime.Today), ProtocoloDoProcesso(), Processo?.Requerente ?? ""), t, comOcultos)
            : [];

    string ProtocoloDoProcesso() =>
        Processo?.Protocolo ?? "";

    public void AtualizarEtapas(IReadOnlyList<EtapaDespacho> etapas) => Etapas = etapas;

    /// <summary>Volta a não ter relatório base (o despacho segue com o que já foi escrito à mão).</summary>
    public void SemRelatorio()
    {
        if (Rascunho is not null) rascunhoAnterior = Rascunho;
        CaminhoPacote = null;
        Pacote = null;
        Bloqueios = [];
        AvisosConfirmados.Clear();
    }

    string NovaPastaDeTrabalho() => pastaTrabalho = Path.Combine(RaizTrabalho, Guid.NewGuid().ToString("N"));

    /// <summary>Passo 3: congela o rascunho e prepara DOCX, validação e PDF numa pasta de trabalho nova. Cancelado (<see cref="Interromper"/>):
    /// a pasta de trabalho é apagada e a <see cref="OperationCanceledException"/> segue.</summary>
    /// <param name="assinador">Com ele (certificado configurado em Ajustes), o PDF sai assinado digitalmente; null = como sempre.</param>
    public async Task<Preparacao> PrepararAsync(IConversorPdf conv, IAssinadorPdf? assinador = null)
    {
        if (Rascunho is null || Textos is null || Modelo is null) throw new InvalidOperationException("O rascunho do despacho não está pronto.");
        if (Pacote is not null && Processo is not null && ConteudoDespacho.Bloqueios(Tipo, Pacote, Processo) is { Count: > 0 } problemas)
            throw new InvalidOperationException(string.Join(Environment.NewLine, problemas));
        if (Processo is { } processo)
            ConteudoDespacho.ExigirProtocolo(processo, Rascunho.Protocolo, Pacote is null ? null : Rascunho.ProtocoloOriginal);
        var f = Rascunho.Congelar(Textos);
        var fonte = fontePreparada = FonteAtual();
        var modelo = Modelo;
        var url = UrlQr = RegistroProjeto.NovaUrlDespacho();
        return await PrepararNaPastaAsync((pasta, ct) => EmissaoDespacho.Preparar(f, modelo, pasta, conv, assinador, ct, url, fonte), f);
    }

    FonteDespacho? FonteAtual() => Pacote is { } pacote && CaminhoPacote is { } caminho ? new(caminho, pacote.Disco.Sha256) : null;

    /// <summary>Gerar PDF: converte uma cópia do DOCX gravado (que tem de conferir com o recibo), assinada como no Novo despacho.
    /// Reutiliza a URL do QR já gravada no DOCX quando presente, para que DOCX e PDF apontem para o mesmo código verificável.</summary>
    public async Task<Preparacao> PrepararPdfAsync(IConversorPdf conv, IAssinadorPdf? assinador = null)
    {
        var docx = DocxGravado ?? throw new InvalidOperationException("Não é um Gerar PDF.");
        UrlQr = null;
        var p = await PrepararNaPastaAsync((pasta, ct) => EmissaoDespacho.PrepararPdf(docx, pasta, conv, assinador, ct,
            gerarQrSeAusente: true), null);
        UrlQr = p.UrlQr;
        return p;
    }

    async Task<Preparacao> PrepararNaPastaAsync(Func<string, CancellationToken, Preparacao> preparar, DespachoFinal? f)
    {
        ApagarTrabalho();
        var pasta = NovaPastaDeTrabalho();
        var cts = new CancellationTokenSource();
        preparo = cts;
        try
        {
            var tarefa = Task.Run(() => preparar(pasta, cts.Token), cts.Token);
            tarefaDoPreparo = tarefa;
            var p = await tarefa;
            cts.Token.ThrowIfCancellationRequested();
            Preparacao = p;
            final = f;
            Conferidas.Clear();
            Passo = PassoNovoDespacho.Conferencia;
            return p;
        }
        catch
        {
            ApagarTrabalho();
            throw;
        }
        finally
        {
            preparo = null;
            tarefaDoPreparo = null;
            cts.Dispose();
        }
    }

    /// <summary>Cancelar durante o preparo: interrompe (o LibreOffice é encerrado) e a pasta de trabalho é apagada.</summary>
    public void Interromper()
    {
        try { preparo?.Cancel(); }
        catch (ObjectDisposedException) { }
    }

    /// <summary>"Voltar e editar": o que foi gerado sai (pasta de trabalho apagada) e volta ao passo 2.</summary>
    public void VoltarParaEdicao()
    {
        ApagarTrabalho();
        Preparacao = null;
        final = null;
        Conferidas.Clear();
        Passo = Rascunho is null ? PassoNovoDespacho.Origem : PassoNovoDespacho.Conteudo;
    }

    /// <summary>Grava na pasta do processo — ou na <paramref name="pastaDestino"/> escolhida pelo usuário para despacho sem processo
    /// vinculado (DOCX, PDF se houver e recibo; nunca sobrescreve). Em falha, nada fica pela metade (Tarefa 15).</summary>
    public async Task<Entrega> GravarAsync(string? motor, ContextoUsuario u, string appVersao, string? pastaDestino = null,
        Action<Entrega, JsonObject>? antesDeGravarPdf = null)
    {
        if (Preparacao is not { } p || final is not { } f || Rascunho is not { } r || Modelo is not { } m || Textos is not { } tx || Etapa is not { } etapa
            || Processo is not { } processo)
            throw new InvalidOperationException("O despacho ainda não foi gerado e conferido.");
        if (fontePreparada != FonteAtual()) throw new RelatorioDoDespachoMudouException();
        p = p with { AntesDeGravarPdf = antesDeGravarPdf };
        var etapaGravacao = etapa;
        if (!string.IsNullOrWhiteSpace(pastaDestino))
        {
            var pastaLimpa = Path.TrimEndingDirectorySeparator(Path.GetFullPath(pastaDestino));
            var nomePasta = Path.GetFileName(pastaLimpa);
            if (string.IsNullOrWhiteSpace(nomePasta)) nomePasta = pastaLimpa;
            etapaGravacao = new EtapaDespacho(pastaLimpa, nomePasta, etapa.Numero, etapa.Data, Nova: !Directory.Exists(pastaLimpa));
        }
        // Sem relatório base: o recibo leva a origem vazia (o despacho foi escrito à mão ou pela IA).
        var origem = Pacote is { } pacote && CaminhoPacote is { } caminho
            ? new OrigemDespacho(processo, caminho, pacote.Disco.Sha256,
                Convert.ToHexStringLower(SHA256.HashData(DadosEfetivos.Gerar(pacote.Conteudo.Projeto).Json)), pacote.Conteudo.Historico.Count, appVersao,
                AvisosConfirmados.ToList())
            : new OrigemDespacho(processo, "", "", "", 0, appVersao, AvisosConfirmados.ToList());
        var paginas = p.Pdf is null ? null : Conferidas.ToList();
        Gravando = true;
        try
        {
            var e = await Task.Run(() => EmissaoDespacho.Gravar(p, r, f, m, tx, etapaGravacao, origem, paginas, motor, u));
            Passo = PassoNovoDespacho.Gravado;
            return e;
        }
        finally { Gravando = false; }
    }

    /// <summary>Gerar PDF: grava o PDF ao lado do DOCX e atualiza o recibo.</summary>
    public async Task<Entrega> GravarPdfAsync(string? motor, ContextoUsuario u, Action<Entrega, JsonObject>? antesDeGravarPdf = null)
    {
        if (Preparacao is not { } p || DocxGravado is not { } docx) throw new InvalidOperationException("O PDF ainda não foi gerado e conferido.");
        p = p with { AntesDeGravarPdf = antesDeGravarPdf };
        var paginas = Conferidas.ToList();
        Gravando = true;
        try
        {
            var e = await Task.Run(() => EmissaoDespacho.GravarPdf(p, docx, paginas, motor, u));
            Passo = PassoNovoDespacho.Gravado;
            return e;
        }
        finally { Gravando = false; }
    }

    /// <summary>Fecha sem gravar: interrompe o preparo e apaga a pasta de trabalho. Nada foi gravado na pasta do processo.</summary>
    public void Descartar()
    {
        Descartada = true;
        Interromper();
        if (!Preparando) ApagarTrabalho(); // com o preparo em curso, quem o espera apaga a pasta quando ele parar
    }

    /// <summary>O app fechando com o despacho aberto: interrompe o preparo e espera até <paramref name="espera"/> ele parar (o conversor
    /// encerra o soffice ao ver o cancelamento); se não parar, encerra já a árvore do soffice (síncrono), antes de o processo do app terminar.
    /// Depois apaga a pasta de trabalho (o que não sair agora sai na limpeza das órfãs).</summary>
    public void EncerrarAoFechar(TimeSpan espera)
    {
        Descartada = true;
        EncerramentoDoPreparo.Encerrar(tarefaDoPreparo, Interromper, espera, ApagarTrabalho);
    }

    void ApagarTrabalho()
    {
        var pasta = pastaTrabalho;
        pastaTrabalho = null;
        if (pasta is null) return;
        try { if (Directory.Exists(pasta)) Directory.Delete(pasta, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* sai na limpeza das órfãs (mais de 1 dia) */ }
    }

    /// <summary>As páginas do PDF preparado, desenhadas pelo <c>Windows.Data.Pdf</c> a partir do arquivo da pasta de trabalho, com
    /// <paramref name="larguraPx"/> pixels de largura (600 DIP na escala do monitor). Na thread da interface (as imagens são dela).</summary>
    public async Task<IReadOnlyList<ImageSource>> PaginasAsync(uint larguraPx)
    {
        if (Preparacao is not { Pdf: { } pdf } || pastaTrabalho is null) return [];
        var caminho = Path.Combine(pastaTrabalho, "conferencia.pdf");
        await File.WriteAllBytesAsync(ArquivoGerado.Caminho(caminho), pdf);
        using var entrada = new MemoryStream(pdf, writable: false).AsRandomAccessStream();
        var documento = await PdfDocument.LoadFromStreamAsync(entrada);
        var lista = new List<ImageSource>();
        for (uint i = 0; i < documento.PageCount; i++)
        {
            using var pagina = documento.GetPage(i);
            using var fluxo = new InMemoryRandomAccessStream();
            await pagina.RenderizarNoEditorAsync(fluxo, new PdfPageRenderOptions { DestinationWidth = larguraPx });
            fluxo.Seek(0);
            var imagem = new BitmapImage();
            await imagem.SetSourceAsync(fluxo);
            lista.Add(imagem);
        }
        return lista;
    }
}
