using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using NetTopologySuite.Geometries;
using Pmvni.Acompanhamento;
using Pmvni.Agentes;
using Pmvni.App.Cad;
using Pmvni.Imoveis;

namespace Pmvni.App;

// CAD › IA › conferência automática (2026-12-11): Conferir prancha inteira, Reconhecer lote, divisas e construção, Ler carimbo e quadro
// de áreas e Conferir com a zona do imóvel. A página (Recursos\cad-ia-conferencia.js) extrai o resumo do desenho, roda as conferências
// por cálculo (cad-checks.js) e mostra os apontamentos; o app só faz o que a página não alcança: perguntar à IA (Cad\IaCad.cs), ler o
// carimbo por regras, achar a zona do lote na base QGIS, ler e guardar os parâmetros da zona e preencher o processo do Acompanhamento.
//
// Mensagens da página: {tipo:"iaConf", acao, pedido, …}. Respostas: iaConfParcial (a parte por regras, antes da IA), iaConfResposta e
// iaConfFalha, sempre com o mesmo "pedido" e a mesma "acao". Tudo fora da trava de operação do CAD (AoReceberCad): a espera pela IA
// não prende o desenho, pode ser cancelada (acao "cancelar") e todo pedido recebe resposta.
public sealed partial class MainWindow
{
    /// <summary>A consulta à IA em andamento nas funções de conferência automática (uma por vez); null = nenhuma.</summary>
    CancellationTokenSource? consultaIaConferencia;
    readonly SemaphoreSlim envioIaConferencia = new(1, 1);

    static string? TextoDaMensagemCad(JsonElement m, string nome) =>
        m.ValueKind == JsonValueKind.Object && m.TryGetProperty(nome, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    static double NumeroDaMensagemCad(JsonElement m, string nome) =>
        m.TryGetProperty(nome, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) && double.IsFinite(d) ? d : 0;

    /// <summary>As mensagens <c>iaConf</c> da página do CAD. Nunca lança: toda falha volta à página como <c>iaConfFalha</c>.</summary>
    async Task ReceberIaConferenciaAsync(JsonElement msg)
    {
        var acao = TextoDaMensagemCad(msg, "acao") ?? "";
        var pedido = msg.TryGetProperty("pedido", out var numeroDoPedido) && numeroDoPedido.ValueKind == JsonValueKind.Number
            && numeroDoPedido.TryGetInt32(out var lido) ? lido : 0;
        void Responder(object? dados, string? ia = null, string? aviso = null) =>
            EnviarCad(new { tipo = "iaConfResposta", pedido, acao, ia, dados, aviso });
        void Falhar(string mensagem, bool cancelada = false, bool semIa = false) =>
            EnviarCad(new { tipo = "iaConfFalha", pedido, acao, mensagem, cancelada, semIa });

        if (acao == "cancelar") { consultaIaConferencia?.Cancel(); return; }
        if (documentoCad is null) { Falhar("Abra um desenho antes."); return; }
        // O cancelamento já vale enquanto o carimbo e as leis estão sendo lidos, antes de enviar à IA.
        using var consulta = acao is "prancha" or "reconhecer" or "carimbo" or "zonaExtrair"
            ? CancellationTokenSource.CreateLinkedTokenSource(vidaCad.Token) : null;
        if (consulta != null)
        {
            if (consultaIaConferencia is { IsCancellationRequested: false })
            {
                Falhar("Há uma consulta à IA em andamento. Aguarde a resposta ou cancele a consulta.");
                return;
            }
            consultaIaConferencia = consulta;
        }
        var ct = consulta?.Token ?? CancellationToken.None;
        try
        {
            switch (acao)
            {
                // 1 e 2: a página já calculou tudo; a IA só associa o que ficou ambíguo, desempata e resume.
                case "prancha":
                case "reconhecer":
                {
                    if (!msg.TryGetProperty("contexto", out var contexto) || contexto.ValueKind != JsonValueKind.Object)
                    {
                        Falhar("O resumo do desenho não chegou ao aplicativo.");
                        return;
                    }
                    var (json, enviado) = ConferenciaAutomaticaCad.Enxugar(contexto);
                    var prancha = acao == "prancha";
                    var resposta = await PerguntarIaDaConferenciaAsync(
                        prancha ? ConferenciaAutomaticaCad.InstrucoesPrancha : ConferenciaAutomaticaCad.InstrucoesReconhecer, json, ct);
                    var aproveitado = prancha
                        ? ConferenciaAutomaticaCad.LerRespostaPrancha(resposta.Texto, enviado)
                        : ConferenciaAutomaticaCad.LerRespostaReconhecer(resposta.Texto, enviado);
                    if (aproveitado is null)
                        Falhar(resposta.Ia + " respondeu fora do formato pedido e a resposta foi descartada. O resultado por cálculo continua valendo.");
                    else Responder(aproveitado, resposta.Ia);
                    return;
                }

                // 3: leitura por regras primeiro (vai à página na hora); a IA só completa o que as regras não acharam.
                case "carimbo":
                {
                    var textos = TextosDaPranchaCad(msg);
                    if (textos.Count == 0) { Falhar("O desenho não tem textos para a leitura do carimbo."); return; }
                    var leitura = await Task.Run(() => ConferenciaAutomaticaCad.LerCarimbo(textos), ct);
                    ct.ThrowIfCancellationRequested();
                    var processo = ProcessoParaOCarimboCad();
                    var comIa = msg.TryGetProperty("ia", out var pedirIa) && pedirIa.ValueKind == JsonValueKind.True;
                    var contexto = comIa ? ConferenciaAutomaticaCad.ContextoCarimbo(leitura) : null;
                    if (contexto is null) { Responder(DadosDoCarimboCad(leitura, processo)); return; }
                    EnviarCad(new { tipo = "iaConfParcial", pedido, acao, dados = DadosDoCarimboCad(leitura, processo) });
                    var resposta = await PerguntarIaDaConferenciaAsync(ConferenciaAutomaticaCad.InstrucoesCarimbo, contexto.ToJsonString(IaCad.OpcoesJson), ct);
                    var completa = ConferenciaAutomaticaCad.CompletarCarimbo(leitura, resposta.Texto, contexto);
                    var acrescentou = completa.Campos.Count > leitura.Campos.Count || completa.Areas.Count > leitura.Areas.Count;
                    Responder(DadosDoCarimboCad(completa, processo), resposta.Ia,
                        acrescentou ? null : resposta.Ia + " não acrescentou nada que conferisse com a prancha; vale a leitura por regras.");
                    return;
                }

                // 3: preenche só as células vazias do processo escolhido no Acompanhamento (como Detectar local e autor).
                case "preencherProcesso":
                    await PreencherProcessoComOCarimboAsync(msg, Responder, Falhar);
                    return;

                // 4: zona do lote (Imóveis ou inscrição do carimbo) e os parâmetros dela, sem IA.
                case "zona":
                {
                    var pecas = await LerPecasAsync();
                    var zonaInformada = TextoDaMensagemCad(msg, "zona");
                    var inscricao = TextoDaMensagemCad(msg, "inscricao");
                    var ficha = fichaVisorAtual;
                    var baseVisor = baseDoVisor;
                    var baseCadastro = baseImoveis ?? baseDoVisor;
                    Responder(await Task.Run(() => DadosDaZonaCad(pecas, zonaInformada, inscricao, ficha, baseVisor, baseCadastro)));
                    return;
                }

                // 4: sem tabela para a zona, a IA extrai os valores do texto das leis anexadas em Legislação (o analista confere na caixa).
                case "zonaExtrair":
                {
                    string zona = TextoDaMensagemCad(msg, "zona")?.Trim() ?? "";
                    if (zona.Length == 0) { Falhar("Informe a zona antes de pedir a extração."); return; }
                    if (legislacao is null) { Falhar("A legislação anexada não está disponível agora."); return; }
                    var acervo = legislacao.Acervo;
                    var contexto = await Task.Run(() => ConferenciaAutomaticaCad.ContextoZona(zona, acervo.Listar()
                        .Where(a => a.TemTexto)
                        .Select(a =>
                        {
                            ct.ThrowIfCancellationRequested();
                            return (Lei: a.Titulo, Paginas: acervo.TextoPorPagina(a.Id));
                        })
                        .Where(x => x.Paginas is not null)
                        .Select(x => (x.Lei, Paginas: x.Paginas!)), ct), ct);
                    ct.ThrowIfCancellationRequested();
                    if (contexto is null)
                    {
                        Falhar("Nenhuma lei anexada em Legislação cita a zona " + zona + " junto com os parâmetros urbanísticos. Anexe a lei ou preencha os valores na caixa.");
                        return;
                    }
                    var resposta = await PerguntarIaDaConferenciaAsync(ConferenciaAutomaticaCad.InstrucoesZona, contexto.ToJsonString(IaCad.OpcoesJson), ct);
                    var extraidos = ParametrosZonaCad.DaIa(zona, resposta.Texto, resposta.Ia, contexto);
                    if (extraidos is null)
                        Falhar(resposta.Ia + " não achou, nos trechos das leis anexadas, valores que conferissem com o texto. Preencha os valores na caixa.");
                    else Responder(new { zona = extraidos.Zona, parametros = extraidos }, resposta.Ia);
                    return;
                }

                // 4: os valores que o analista conferiu na caixa ficam guardados para a zona.
                case "zonaConfirmar":
                {
                    var confirmados = ParametrosZonaCad.DaConfirmacao(TextoDaMensagemCad(msg, "zona") ?? "", TextoDaMensagemCad(msg, "nome"),
                        TextoDaMensagemCad(msg, "fonte"), msg.TryGetProperty("itens", out var itens) ? itens : default);
                    var revisao = TextoDaMensagemCad(msg, "revisao") ?? "";
                    await Task.Run(() => ParametrosZonaCad.Guardar(confirmados, revisao));
                    Responder(new { zona = confirmados.Zona, parametros = confirmados });
                    return;
                }

                default:
                    Falhar("Pedido desconhecido.");
                    return;
            }
        }
        catch (OperationCanceledException)
        {
            if (!fechada) Falhar("Consulta à IA cancelada.", cancelada: true);
        }
        catch (IaCadIndisponivelException ex)
        {
            if (!fechada) Falhar(ex.Message, semIa: true);
        }
        catch (Exception ex)
        {
            if (fechada) return;
            RegistroErros.Gravar("cad", ex);
            Falhar(ex.Message);
        }
        finally
        {
            if (ReferenceEquals(consultaIaConferencia, consulta)) consultaIaConferencia = null;
        }
    }

    /// <summary>Pergunta à IA configurada (<see cref="IaCad"/>), uma consulta por vez, cancelável pela página e encerrada com a janela
    /// (<see cref="vidaCad"/>).</summary>
    async Task<RespostaIaCad> PerguntarIaDaConferenciaAsync(string instrucoes, string contextoJson, CancellationToken ct)
    {
        // A consulta anterior pode ainda estar encerrando. A espera também é cancelável.
        if (!await envioIaConferencia.WaitAsync(TimeSpan.FromSeconds(10), ct))
            throw new InvalidOperationException("Há uma consulta à IA em andamento. Aguarde a resposta ou cancele a consulta.");
        try
        {
            var modelo = ModeloPrancha.Ler(ajustes.ModeloCad);
            var pecas = await LerPecasAsync();
            ct.ThrowIfCancellationRequested();
            var resposta = await ConsultarCadEscolhidoAsync(modelo, pecas, instrucoes, contextoJson, ct);
            ct.ThrowIfCancellationRequested();
            return resposta;
        }
        finally
        {
            envioIaConferencia.Release();
        }
    }

    /// <summary>Os textos que a página mandou para a leitura do carimbo: <c>[{id, layout, texto, x, y, altura}]</c>.</summary>
    static List<TextoDaPrancha> TextosDaPranchaCad(JsonElement msg)
    {
        var textos = new List<TextoDaPrancha>();
        if (!msg.TryGetProperty("textos", out var lista) || lista.ValueKind != JsonValueKind.Array) return textos;
        foreach (var item in lista.EnumerateArray().Take(8000))
        {
            if (TextoDaMensagemCad(item, "id") is not { Length: > 0 } id || TextoDaMensagemCad(item, "texto") is not { Length: > 0 } texto) continue;
            textos.Add(new TextoDaPrancha(id, TextoDaMensagemCad(item, "layout") ?? "Model", texto.Length > 2000 ? texto[..2000] : texto,
                NumeroDaMensagemCad(item, "x"), NumeroDaMensagemCad(item, "y"), NumeroDaMensagemCad(item, "altura")));
        }
        return textos;
    }

    static object DadosDoCarimboCad(LeituraDoCarimbo leitura, object? processo) =>
        new { campos = leitura.Campos, areas = leitura.Areas, linhas = leitura.Linhas.Count, processo };

    /// <summary>A linha do processo escolhido no Acompanhamento, como está na planilha lida agora; null = nenhum processo escolhido.</summary>
    (PlanilhaLida Planilha, Pmvni.Acompanhamento.LinhaProcesso Linha)? ProcessoEscolhidoNoAcompanhamento()
    {
        if (planilha is not { } p || !PodeEditarPlanilha(p) || LinhaEscolhida is not { } escolhida) return null;
        var atual = p.Linhas.FirstOrDefault(l => l.Linha == escolhida.Linha && l.ProcessoNormalizado == escolhida.ProcessoNormalizado)
            ?? p.Linhas.FirstOrDefault(l => string.Equals(l.ProcessoNormalizado, escolhida.ProcessoNormalizado, StringComparison.OrdinalIgnoreCase));
        return atual is null || string.IsNullOrWhiteSpace(atual.Processo) ? null : (p, atual);
    }

    // Vincula a confirmação à linha oferecida pelo botão sem enviar à página o caminho da planilha.
    static string DestinoDoCarimboCad(PlanilhaLida p, Pmvni.Acompanhamento.LinhaProcesso linha) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            new { p.Caminho, p.Aba, linha.Linha, linha.ProcessoNormalizado })));

    /// <summary>O processo escolhido no Acompanhamento e quais dos campos do carimbo estão vazios nele (só esses podem ser preenchidos).</summary>
    object? ProcessoParaOCarimboCad()
    {
        if (ProcessoEscolhidoNoAcompanhamento() is not { } escolhido) return null;
        var (p, linha) = escolhido;
        bool Vazio(ChaveColuna chave) => p.Coluna(chave) is { } coluna && p.TextoDe(linha, coluna).Trim().Length == 0;
        return new
        {
            numero = linha.Processo,
            destino = DestinoDoCarimboCad(p, linha),
            vazios = new
            {
                endereco = Vazio(ChaveColuna.Local),
                autor = Vazio(ChaveColuna.Profissional),
                inscricao = Vazio(ChaveColuna.Inscricao),
                proprietario = Vazio(ChaveColuna.Requerente),
            },
        };
    }

    /// <summary>Grava no processo escolhido os dados do carimbo que a página mandou (<c>dados: {endereco, autor, inscricao,
    /// proprietario}</c>), só nas células vazias: o que já está preenchido na planilha nunca é trocado.</summary>
    async Task PreencherProcessoComOCarimboAsync(JsonElement msg, Action<object?, string?, string?> responder, Action<string, bool, bool> falhar)
    {
        if (ProcessoEscolhidoNoAcompanhamento() is not { } escolhido)
        {
            falhar("Escolha um processo em uma planilha editável no Acompanhamento antes de preencher.", false, false);
            return;
        }
        var (p, linha) = escolhido;
        if (TextoDaMensagemCad(msg, "destino") != DestinoDoCarimboCad(p, linha))
        {
            falhar("O processo selecionado ou a planilha mudou. Confira a seleção no Acompanhamento e leia o carimbo novamente.", false, false);
            return;
        }
        if (!msg.TryGetProperty("dados", out var dados) || dados.ValueKind != JsonValueKind.Object)
        {
            falhar("Não há dados do carimbo para preencher.", false, false);
            return;
        }
        var valores = new Dictionary<int, ValorNovo>();
        var preenchidos = new List<string>();
        void Por(ChaveColuna chave, string campo, string nome, Func<string, string> paraPlanilha)
        {
            if (p.Coluna(chave) is not { } coluna || p.TextoDe(linha, coluna).Trim().Length > 0) return;
            if (TextoDaMensagemCad(dados, campo) is not { } valor || string.IsNullOrWhiteSpace(valor) || valor.Length > 300) return;
            valores[coluna.Indice] = new ValorNovo(Texto: paraPlanilha(valor));
            preenchidos.Add(nome);
        }
        Por(ChaveColuna.Local, "endereco", "local", DadosDoProcesso.ParaPlanilha);
        Por(ChaveColuna.Profissional, "autor", "profissional", DadosDoProcesso.ParaPlanilha);
        Por(ChaveColuna.Inscricao, "inscricao", "inscrição", DadosDoProcesso.InscricaoParaPlanilha);
        Por(ChaveColuna.Requerente, "proprietario", "requerente", DadosDoProcesso.ParaPlanilha);
        if (valores.Count == 0)
        {
            responder(new { processo = linha.Processo, preenchidos }, null,
                "O processo " + linha.Processo + " já tem esses campos preenchidos (ou a planilha não tem as colunas); nada foi alterado.");
            return;
        }
        var gravadas = await GravarNaPlanilhaAsync([new Alteracao(linha.Linha, linha.Processo, valores, SomenteSeVazias: true)],
            "Dados do carimbo preenchidos no processo " + linha.Processo, origem: p);
        responder(new { processo = linha.Processo, preenchidos }, null,
            gravadas is null ? "A gravação não foi confirmada. Confira o aviso no Acompanhamento antes de tentar novamente." : null);
    }

    /// <summary>A zona do lote e os parâmetros dela para a página conferir. O lote é o escolhido em Imóveis (Visualizador QGIS) ou, sem
    /// ele, o da inscrição lida no carimbo; <paramref name="zonaInformada"/> vale mais que os dois (o analista escolheu a zona na caixa).
    /// Os parâmetros vêm de <see cref="ParametrosZonaCad"/>: confirmados pelo analista, tabela do Anexo VI do kit ou em branco. Só lê;
    /// roda fora da thread da janela.</summary>
    static object DadosDaZonaCad(Pecas pecas, string? zonaInformada, string? inscricao, FichaLote? ficha, BaseQgis? baseVisor, BaseQgis? baseCadastro)
    {
        var anexo = ParametrosZonaCad.LerAnexoVi(pecas);
        var avisos = new List<string>();
        var partes = new List<(string Zona, double Parte)>();
        object? lote = null;

        if (!string.IsNullOrWhiteSpace(zonaInformada)) partes.Add((zonaInformada.Trim(), 1));
        else
        {
            Geometry? geometria = null;
            string identificacao = "", origem = "";
            BaseQgis? baseDoLote = null;
            if (ficha?.LoteSelecionado?.Geometria is { } doVisor && baseVisor is not null)
            {
                geometria = doVisor;
                identificacao = ficha.InscricaoFormatada;
                origem = "lote escolhido em Imóveis";
                baseDoLote = baseVisor;
            }
            else if (!string.IsNullOrWhiteSpace(inscricao) && baseCadastro is not null)
            {
                var (vinculo, lotes) = baseCadastro.Vincular(inscricao);
                if (vinculo is VinculoMapa.Confirmado or VinculoMapa.MesmoTerreno && lotes.Count == 1 && lotes[0].Geometria is { } doCarimbo)
                {
                    geometria = doCarimbo;
                    identificacao = Inscricoes.Formatar(inscricao);
                    origem = "inscrição lida no carimbo";
                    baseDoLote = baseCadastro;
                }
                else avisos.Add("A inscrição " + inscricao + ", lida no carimbo, não corresponde a um único lote do mapa.");
            }

            if (geometria is not null && baseDoLote?[Camada.Zoneamento] is { } zoneamento)
            {
                var areas = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                foreach (var feicao in zoneamento.Perto(geometria.EnvelopeInternal))
                {
                    if (feicao.Atributo("ZONA")?.Trim() is not { Length: > 0 } nome || feicao.Geometria is not { } contorno) continue;
                    double area;
                    try { area = contorno.Intersection(geometria).Area; }
                    catch (Exception e) when (e is TopologyException or ArgumentException or InvalidOperationException) { continue; }
                    if (area > 0) areas[nome] = areas.GetValueOrDefault(nome) + area;
                }
                var total = geometria.Area;
                foreach (var (nome, area) in areas.OrderByDescending(a => a.Value).Take(4))
                    partes.Add((nome, total > 0 ? Math.Min(1, area / total) : 0));
                if (partes.Count == 0) avisos.Add("O lote está fora das zonas do mapa. Escolha a zona na lista.");
                else if (partes.Count > 1) avisos.Add("O lote está em mais de uma zona do mapa. Confira qual delas se aplica.");
            }
            else if (geometria is not null) avisos.Add("A base QGIS não tem a camada de zoneamento. Escolha a zona na lista.");
            if (geometria is not null) lote = new { identificacao, origem };
        }

        var zonas = partes.Select(parte =>
        {
            ParametrosDaZona? salvos = null;
            try { salvos = ParametrosZonaCad.Confirmados(parte.Zona); }
            catch (IOException e) { if (!avisos.Contains(e.Message)) avisos.Add(e.Message); }
            var parametros = salvos ?? (anexo is null ? null : ParametrosZonaCad.DoAnexoVi(anexo, parte.Zona))
                ?? ParametrosZonaCad.EmBranco(parte.Zona);
            return new { zona = parametros.Zona, parte = Math.Round(parte.Parte, 4), parametros };
        }).ToList();
        return new
        {
            lote,
            zonas,
            zonasConhecidas = ParametrosZonaCad.ZonasDoAnexoVi(anexo),
            regras = ParametrosZonaCad.RegrasGerais(anexo),
            temTabela = anexo is not null,
            avisos,
        };
    }
}
