using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml.Controls;
using Pmvni.App.Cad;
using Pmvni.Revisao;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Streams;

namespace Pmvni.App;

// CAD › IA › assistente (2026-12-11): as quatro funções que o analista pede na aba IA da faixa ou no painel da página.
//   5. Enviar apontamento ao relatório ou ao despacho: a IA redige (Cad\AssistenteDeDesenhoCad.cs); o analista revê na caixa da página;
//      o texto entra como item novo no relatório aberto (com o recorte PNG como figura) ou como exigência no despacho de correção em
//      edição. Sem destino, o texto e a imagem vão para a área de transferência.
//   6. Perguntar ao desenho: resumo estruturado (DocumentoCad.ResumoParaIa) e um laço curto de medições pedidas pela IA ao app
//      (DocumentoCad.MedirParaIa), no máximo AssistenteDeDesenhoCad.MaxMedicoes.
//   7. Resumo das alterações entre revisões: a página compara e agrupa; a IA só redige.
//   8. Comando por frase: a IA devolve um plano JSON de lista fechada, conferido em Cad\PlanoCad.cs; a página o mostra tracejado e só o
//      "Aplicar" do analista o executa (PlanoCad.Aplicar, o ÚNICO ponto em que o assistente altera o desenho, dentro da trava do CAD).
//
// Mensagens da página (Recursos\cad-ia-assistente.js): {tipo:"assistente.<acao>", pedido, …}. As consultas à IA ficam FORA da trava de
// operação do CAD (como "terra"), uma por vez, canceláveis (assistente.cancelar) e sempre respondem: assistente.redacao, .resposta,
// .resumo, .plano ou .falha, com o mesmo "pedido". Aplicar e desfazer o plano pegam a trava aqui (como a exportação de Exibir).
public sealed partial class MainWindow
{
    /// <summary>A consulta à IA do assistente em andamento (uma por vez); null = nenhuma.</summary>
    CancellationTokenSource? consultaIaAssistente;
    int pedidoIaAssistente;

    /// <summary>O último plano conferido do comando por frase: só ele pode ser aplicado (o que a página devolve no "Aplicar" não é
    /// executado como veio).</summary>
    (DocumentoCad Doc, string Layout, List<OperacaoDoPlanoCad> Operacoes, HashSet<string> Selecao)? planoPendenteCad;

    /// <summary>O último plano aplicado, para o "Desfazer plano": quantos passos e o passo do topo do histórico logo depois de aplicar.</summary>
    (DocumentoCad Doc, int Passos, object Marca)? planoAplicadoCad;

    static readonly string[] ComandosAssistenteCad =
    [
        ComandosApp.CadIaPerguntar, ComandosApp.CadIaComando, ComandosApp.CadIaResumoRevisoes,
        ComandosApp.CadIaEnviarRelatorio, ComandosApp.CadIaEnviarDespacho,
    ];

    static bool EhComandoDoAssistenteCad(string id) => ComandosAssistenteCad.Contains(id);

    /// <summary>Usado por <c>HabilitarFaixaCad</c> (com desenho aberto e sem operação em andamento): se o comando vale agora e o motivo.</summary>
    (bool Sim, string Motivo) EstadoComandoAssistenteCad(string id)
    {
        if (!estadoCad.Principal) return (false, "Volte ao desenho atual (Página Inicial › Ver revisão).");
        if (id == ComandosApp.CadIaResumoRevisoes && !estadoCad.Revisao)
            return (false, "Carregue antes a revisão de referência em Conferências › Revisões.");
        if (consultaIaAssistente != null && id is ComandosApp.CadIaResumoRevisoes or ComandosApp.CadIaEnviarRelatorio or ComandosApp.CadIaEnviarDespacho)
            return (false, "Há uma consulta à IA em andamento. Aguarde a resposta ou cancele no painel do assistente.");
        return (true, "");
    }

    /// <summary>As mensagens <c>assistente.*</c> da página do CAD, fora da trava de operação (<see cref="AoReceberCad"/>). Nunca lança.</summary>
    async Task ReceberCadIaAssistenteAsync(string tipo, JsonElement msg)
    {
        var pedido = msg.TryGetProperty("pedido", out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt32(out var n) ? n : 0;
        try
        {
            switch (tipo)
            {
                case "assistente.cancelar":
                    if (pedido == 0 || pedido == pedidoIaAssistente) consultaIaAssistente?.Cancel();
                    return;
                case "assistente.enviar":
                    await EnviarApontamentoCadAsync(msg, pedido);
                    return;
                case "assistente.aplicarPlano":
                    await AplicarPlanoCadAsync(msg);
                    return;
                case "assistente.desfazerPlano":
                    await DesfazerPlanoCadAsync();
                    return;
                case "assistente.redigir" or "assistente.perguntar" or "assistente.resumir" or "assistente.planejar":
                    await ConsultarAssistenteCadAsync(tipo, pedido, msg);
                    return;
            }
        }
        catch (Exception ex)
        {
            if (fechada) return;
            RegistroErros.Gravar("cad.ia", ex);
            EnviarCad(new { tipo = "assistente.falha", pedido, mensagem = ex.Message, cancelada = false });
        }
    }

    // ---------- consultas à IA (5, 6, 7 e 8) ----------

    async Task ConsultarAssistenteCadAsync(string tipo, int pedido, JsonElement msg)
    {
        void Falhar(string mensagem, bool cancelada = false, bool semIa = false) =>
            EnviarCad(new { tipo = "assistente.falha", pedido, mensagem, cancelada, semIa });
        // Registre já o próximo pedido para que ele também possa ser cancelado enquanto o anterior encerra.
        if (consultaIaAssistente is { IsCancellationRequested: false }) { Falhar("Há uma consulta à IA em andamento. Aguarde a resposta ou cancele a consulta."); return; }
        if (documentoCad is not { } doc) { Falhar("Abra um desenho antes."); return; }
        var marca = doc.MarcaDoHistorico();
        var consulta = CancellationTokenSource.CreateLinkedTokenSource(vidaCad.Token);
        consultaIaAssistente = consulta;
        pedidoIaAssistente = pedido;
        HabilitarFaixaCad();
        try
        {
            var modeloDaConsulta = ModeloPrancha.Ler(ajustes.ModeloCad);
            var pecas = await LerPecasAsync();
            var ct = consulta.Token;
            async Task<RespostaIaCad> Perguntar(string instrucoes, string contexto)
            {
                Confere();
                var resposta = await ConsultarCadEscolhidoAsync(modeloDaConsulta, pecas, instrucoes, contexto, ct);
                Confere();
                return resposta;
            }
            void Confere()
            {
                ct.ThrowIfCancellationRequested();
                if (!ReferenceEquals(doc, documentoCad) || !ReferenceEquals(marca, doc.MarcaDoHistorico()))
                    throw new InvalidOperationException("O desenho mudou enquanto a IA respondia. Peça de novo.");
            }

            switch (tipo)
            {
                case "assistente.redigir":
                {
                    var despacho = TextoIaCad(msg, "destino") == "despacho";
                    var apontamento = ApontamentoParaIaCad(msg);
                    var contexto = IaCad.Serializar(new { apontamento, desenho = doc.Nome, layout = TextoIaCad(msg, "layout") });
                    var r = await Perguntar(AssistenteDeDesenhoCad.InstrucoesDaRedacao(despacho), contexto);
                    if (AssistenteDeDesenhoCad.LerRedacao(r.Texto, contexto) is not { } redacao)
                    {
                        Falhar(r.Ia + " respondeu fora do formato pedido e a resposta foi descartada.");
                        return;
                    }
                    EnviarCad(new { tipo = "assistente.redacao", pedido, redacao.Titulo, redacao.Verificacao, redacao.Exigencia, ia = r.Ia, aviso = redacao.Aviso });
                    return;
                }

                case "assistente.perguntar":
                {
                    var pergunta = CortarIaCad(TextoIaCad(msg, "pergunta"), 600);
                    if (pergunta.Length < 3) { Falhar("Escreva a pergunta."); return; }
                    var layout = TextoIaCad(msg, "layout") ?? "Model";
                    if (!doc.TemLayout(layout)) { Falhar("O layout do desenho não existe mais. Escolha outro layout."); return; }
                    var ids = IdsDaMensagemCad(msg, 200);
                    var historico = HistoricoDaConversaCad(msg, modeloDaConsulta.Chave);
                    // O resumo vai enxugando até caber no limite do pedido (as listas cortadas a IA completa com medições).
                    object resumo = null!;
                    foreach (var limite in new[] { 40, 20, 10, 5 })
                    {
                        resumo = await Task.Run(() => doc.ResumoParaIa(layout, ids, limite));
                        if (IaCad.Serializar(resumo).Length < IaCad.LimiteContexto - 12000) break;
                    }
                    var solicitadas = new MedicoesSolicitadasCad();
                    var medicoes = new List<object>();
                    var rotulos = new List<string>();
                    var usadas = new List<string>();
                    // O laço curto de ferramentas: no máximo MaxMedicoes medições e uma consulta a mais para a resposta.
                    while (true)
                    {
                        var restantes = AssistenteDeDesenhoCad.MaxMedicoes - medicoes.Count;
                        var contexto = IaCad.Serializar(new { pergunta, historico, desenho = resumo, medicoes });
                        var r = await Perguntar(AssistenteDeDesenhoCad.InstrucoesDaPergunta(restantes), contexto);
                        if (AssistenteDeDesenhoCad.LerPasso(r.Texto) is not { } lido)
                        {
                            Falhar(r.Ia + " respondeu fora do formato pedido e a resposta foi descartada. Reformule a pergunta.");
                            return;
                        }
                        if (lido.Resposta is { } resposta)
                        {
                            var estranhos = AssistenteDeDesenhoCad.NumerosEstranhos(resposta, IaCad.Serializar(new { desenho = resumo, medicoes }));
                            var aviso = estranhos.Count == 0 ? null
                                : "A resposta cita valores que não estão nos dados calculados pelo app (" + string.Join("; ", estranhos) + "): confira antes de usar.";
                            EnviarCad(new
                            {
                                tipo = "assistente.resposta", pedido, texto = resposta,
                                entidades = lido.Entidades.Concat(usadas).Distinct(StringComparer.Ordinal)
                                    .Where(id => (ids.Count == 0 || ids.Contains(id)) && doc.AlvoDoPlano(id)?.Layout == layout)
                                    .Take(60).ToArray(),
                                ia = r.Ia, modelo = modeloDaConsulta.Chave, medidas = rotulos, aviso,
                            });
                            return;
                        }
                        if (restantes <= 0 || lido.Ferramenta is not { } ferramenta)
                        {
                            Falhar(r.Ia + $" não chegou a uma resposta em {AssistenteDeDesenhoCad.MaxMedicoes} medições. Faça uma pergunta mais direta ou selecione as entidades.");
                            return;
                        }
                        // A medição é do app: a IA só escolhe qual pedir. Argumento inválido volta para ela como erro.
                        var args = lido.Args;
                        if (!solicitadas.Registrar(ferramenta, args))
                        {
                            var local = rotulos.Count > 0 ? " O app já calculou " + string.Join("; ", rotulos) + "." : "";
                            Falhar("A IA repetiu a mesma medição. A consulta foi encerrada para evitar nova chamada." + local);
                            return;
                        }
                        EnviarCad(new { tipo = "assistente.progresso", pedido, texto = "Medindo no app (" + CortarIaCad(ferramenta, 30) + ") e consultando a IA de novo…" });
                        try
                        {
                            var medida = await Task.Run(() => doc.MedirParaIa(ferramenta, args, layout, ids));
                            medicoes.Add(new { ferramenta, args, resultado = medida.Dados });
                            rotulos.Add(medida.Rotulo);
                            usadas.AddRange(medida.Ids.Take(20));
                        }
                        catch (ArgumentException e)
                        {
                            medicoes.Add(new { ferramenta, args, erro = e.Message });
                        }
                    }
                }

                case "assistente.resumir":
                {
                    if (!msg.TryGetProperty("alteracoes", out var alteracoes) || alteracoes.ValueKind != JsonValueKind.Object)
                    {
                        Falhar("A comparação das revisões não chegou ao aplicativo.");
                        return;
                    }
                    var contexto = IaCad.Serializar(new { alteracoes = AlteracoesParaIaCad(alteracoes) });
                    var r = await Perguntar(AssistenteDeDesenhoCad.InstrucoesDoResumo, contexto);
                    if (AssistenteDeDesenhoCad.LerResumo(r.Texto, contexto) is not { } lido)
                    {
                        Falhar(r.Ia + " respondeu fora do formato pedido e a resposta foi descartada.");
                        return;
                    }
                    EnviarCad(new { tipo = "assistente.resumo", pedido, resumo = lido.Resumo, grupos = lido.Grupos, ia = r.Ia, aviso = lido.Aviso });
                    return;
                }

                case "assistente.planejar":
                {
                    var frase = CortarIaCad(TextoIaCad(msg, "frase"), 600);
                    if (frase.Length < 3) { Falhar("Diga o que fazer."); return; }
                    var layout = TextoIaCad(msg, "layout") ?? "Model";
                    if (!doc.TemLayout(layout)) { Falhar("O layout do desenho não existe mais. Escolha outro layout."); return; }
                    var ids = IdsDaMensagemCad(msg, PlanoCad.MaxEntidades);
                    var desenho = await Task.Run(() => doc.ContextoDoPlano(layout, ids));
                    var contexto = IaCad.Serializar(new { frase, desenho, vista = VistaDaMensagemCad(msg), aqui = PontoDaMensagemCad(msg, "ponto") });
                    planoPendenteCad = null;
                    var r = await Perguntar(AssistenteDeDesenhoCad.InstrucoesDoPlano, contexto);
                    if (AssistenteDeDesenhoCad.LerPlano(r.Texto) is not { } plano)
                    {
                        Falhar(r.Ia + " respondeu fora do formato pedido e o plano foi descartado. Reescreva a frase.");
                        return;
                    }
                    var selecao = new HashSet<string>(ids, StringComparer.Ordinal);
                    var (validas, avisos) = await Task.Run(() => PlanoCad.Validar(plano.Operacoes, layout, doc.AlvoDoPlano, selecao));
                    Confere();
                    if (validas.Count > 0) planoPendenteCad = (doc, layout, validas, selecao);
                    EnviarCad(new
                    {
                        tipo = "assistente.plano", pedido, operacoes = validas.Select(o => o.ParaPagina()).ToArray(),
                        explicacao = plano.Explicacao, avisos, ia = r.Ia,
                    });
                    return;
                }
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
            RegistroErros.Gravar("cad.ia", ex);
            Falhar(ex.Message);
        }
        finally
        {
            if (ReferenceEquals(consultaIaAssistente, consulta)) { consultaIaAssistente = null; pedidoIaAssistente = 0; }
            consulta.Dispose();
            if (!fechada) HabilitarFaixaCad();
        }
    }

    // ---------- 8. aplicar e desfazer o plano (dentro da trava de operação do CAD) ----------

    async Task AplicarPlanoCadAsync(JsonElement msg)
    {
        void Responder(bool ok, string mensagem, int passos = 0) => EnviarCad(new { tipo = "assistente.planoAplicado", ok, mensagem, passos });
        if (fechando || !await operacaoCad.WaitAsync(0)) { Responder(false, "Aguarde a operação em andamento terminar e tente de novo."); return; }
        cadEmOperacao = true;
        HabilitarFaixaCad();
        try
        {
            var layout = TextoIaCad(msg, "layout");
            if (documentoCad is not { } doc || planoPendenteCad is not { } plano || !ReferenceEquals(plano.Doc, doc) || plano.Layout != layout)
            {
                Responder(false, "O plano não vale mais para o desenho à vista. Monte o plano de novo.");
                return;
            }
            var quantas = msg.TryGetProperty("operacoes", out var lista) && lista.ValueKind == JsonValueKind.Array ? lista.GetArrayLength() : -1;
            if (quantas != plano.Operacoes.Count) { Responder(false, "O plano na tela não é o último conferido. Monte o plano de novo."); return; }
            // Conferido de novo contra o desenho de agora: aplicado inteiro ou nada.
            var deNovo = new JsonArray(plano.Operacoes.Select(o => (JsonNode?)o.ParaPagina()).ToArray());
            var (validas, avisos) = await Task.Run(() => PlanoCad.Validar(deNovo, plano.Layout, doc.AlvoDoPlano, plano.Selecao));
            if (avisos.Count > 0 || validas.Count != plano.Operacoes.Count)
            {
                planoPendenteCad = null;
                Responder(false, "O desenho mudou desde o plano e nada foi aplicado: " + string.Join(" ", avisos) + " Monte o plano de novo.");
                return;
            }
            planoPendenteCad = null;
            (int Passos, string? Criada, List<string> Notas) feito;
            try
            {
                feito = await Task.Run(() => PlanoCad.Aplicar(doc, validas, plano.Layout));
            }
            catch (PlanoCadPelaMetadeException)
            {
                cadModificado = true;
                await MostrarDocumentoCadAsync(doc, false, true);
                throw;
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                Responder(false, "Nada foi aplicado: " + e.Message);
                return;
            }
            cadModificado = true;
            planoAplicadoCad = doc.MarcaDoHistorico() is { } marca && feito.Passos > 0 ? (doc, feito.Passos, marca) : null;
            await MostrarDocumentoCadAsync(doc, false, true, feito.Criada);
            var texto = (feito.Passos == 1 ? "Plano aplicado: 1 operação." : $"Plano aplicado: {feito.Passos} operações.") +
                " Use Desfazer plano ou Editar › Desfazer." + (feito.Notas.Count > 0 ? " " + string.Join(" ", feito.Notas) : "");
            Responder(true, texto, feito.Passos);
        }
        catch (Exception ex) when (!fechada)
        {
            RegistroErros.Gravar("cad.ia", ex);
            Responder(false, ex.Message);
        }
        catch (Exception) when (fechada) { }
        finally { cadEmOperacao = false; operacaoCad.Release(); AtualizarTelaCad(); }
    }

    async Task DesfazerPlanoCadAsync()
    {
        void Responder(bool ok, string mensagem) => EnviarCad(new { tipo = "assistente.planoDesfeito", ok, mensagem });
        if (fechando || !await operacaoCad.WaitAsync(0)) { Responder(false, "Aguarde a operação em andamento terminar e tente de novo."); return; }
        cadEmOperacao = true;
        HabilitarFaixaCad();
        try
        {
            if (documentoCad is not { } doc || planoAplicadoCad is not { } feito || !ReferenceEquals(feito.Doc, doc)
                || !doc.PlanoNoTopoDoHistorico(feito.Marca, feito.Passos))
            {
                planoAplicadoCad = null;
                Responder(false, "O desenho foi alterado depois do plano: use Editar › Desfazer, uma operação por vez.");
                return;
            }
            planoAplicadoCad = null;
            await Task.Run(() => PlanoCad.Desfazer(doc, feito.Passos));
            cadModificado = !doc.NoPontoGravado;
            await MostrarDocumentoCadAsync(doc, false, true);
            Responder(true, feito.Passos == 1 ? "Plano desfeito: 1 operação." : $"Plano desfeito: {feito.Passos} operações.");
        }
        catch (Exception ex) when (!fechada)
        {
            RegistroErros.Gravar("cad.ia", ex);
            if (documentoCad is { } doc) await MostrarDocumentoCadAsync(doc, false, true);
            Responder(false, ex.Message);
        }
        catch (Exception) when (fechada) { }
        finally { cadEmOperacao = false; operacaoCad.Release(); AtualizarTelaCad(); }
    }

    // ---------- 5. o texto revisto entra no relatório ou no despacho ----------

    /// <summary>"Enviar" da caixa de revisão: relatório aberto e editável → item novo (com a figura do trecho, se marcada), num só
    /// passo do Desfazer do relatório; despacho de correção em edição → exigência nova; sem destino → área de transferência.</summary>
    async Task EnviarApontamentoCadAsync(JsonElement msg, int pedido)
    {
        void Responder(bool ok, string mensagem) => EnviarCad(new { tipo = "assistente.enviado", pedido, ok, mensagem });
        var relatorio = TextoIaCad(msg, "destino") != "despacho";
        var titulo = CortarIaCad(TextoIaCad(msg, "titulo"), 160);
        var verificacao = LimparIaCad(TextoIaCad(msg, "verificacao"), 2000);
        var exigencia = LimparIaCad(TextoIaCad(msg, "exigencia"), 2000);
        if (exigencia.Length == 0 || (relatorio && (titulo.Length == 0 || verificacao.Length == 0)))
        {
            Responder(false, "Preencha os campos antes de enviar.");
            return;
        }
        byte[]? imagem = null;
        if (TextoIaCad(msg, "imagem") is { Length: > 0 } dados)
        {
            try { imagem = ImagemDaVistaCad(dados); }
            catch (InvalidDataException e) { Responder(false, e.Message); return; }
        }
        var desenho = documentoCad?.Nome ?? "desenho";
        var layout = TextoIaCad(msg, "layout") ?? "";

        if (relatorio)
        {
            if (sessao is { Atual: not null } s && Editavel)
            {
                if (!await ResolverPendenciasAsync()) { Responder(false, "Valide ou descarte antes as edições pendentes da janela do item no relatório."); return; }
                if (!ReferenceEquals(sessao, s) || !Editavel) { Responder(false, "O relatório de destino mudou. Confira o relatório aberto antes de enviar novamente."); return; }
                var (ok, mensagem) = await IncluirItemDoCadAsync(s, titulo, verificacao, exigencia, TextoIaCad(msg, "situacao"), imagem, desenho, layout);
                Responder(ok, mensagem);
                return;
            }
            var porque = sessao is { Atual: not null } ? "O relatório aberto não aceita alterações agora (" + MotivoRevisaoIndisponivel().TrimEnd('.') + ")" : "Nenhum relatório aberto";
            CopiarParaForaCad(titulo + Environment.NewLine + Environment.NewLine + verificacao + Environment.NewLine + Environment.NewLine + "Exigência: " + exigencia, imagem);
            Responder(true, porque + ": o texto" + (imagem is null ? " foi copiado" : " e a figura foram copiados") + " para a área de transferência. Cole no relatório com Ctrl+V.");
            return;
        }

        if (PodeAdicionarExigencia)
        {
            string? id = null;
            // No grupo da última exigência (ou no grupo padrão do modelo), como "Adicionar exigência"; o fundamento fica para o analista.
            MudarPeloGrupo(r => id = r.AdicionarExigencia(exigencia, "", r.Pendencias.LastOrDefault()?.Grupo is { Length: > 0 } g ? g : r.GrupoPadrao));
            if (id is null) { Responder(false, "O despacho em edição não aceitou a exigência agora. Tente de novo."); return; }
            if (imagem is not null)
            {
                try { CopiarImagemDaVistaCad(imagem); }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    // A exigência já foi incluída. Não ofereça reenviar o mesmo apontamento.
                    RegistroErros.Gravar("cad.ia.figura", ex);
                    Responder(true, "Exigência acrescentada ao despacho. Não foi possível copiar a figura. Copie a vista pelo menu Exibir.");
                    return;
                }
            }
            Responder(true, "Exigência acrescentada ao despacho de correção em edição (Despachos); confira o grupo e o fundamento lá. Desfazer, no despacho, a retira."
                + (imagem is null ? "" : " A figura do trecho foi copiada para a área de transferência."));
            return;
        }
        CopiarParaForaCad(exigencia, imagem);
        Responder(true, "Nenhum despacho de correção em edição: a exigência" + (imagem is null ? " foi copiada" : " e a figura foram copiadas") + " para a área de transferência.");
    }

    /// <summary>O item novo no relatório: criar, preencher título, verificação, providência e referência e, com imagem, incluir a figura,
    /// tudo num lote (um passo do Desfazer). A base legal fica com o texto de nascença: a exportação do PDF a pede ao analista.</summary>
    async Task<(bool Ok, string Mensagem)> IncluirItemDoCadAsync(SessaoEdicao s, string titulo, string verificacao, string exigencia,
        string? situacaoDoApontamento, byte[]? imagem, string desenho, string layout)
    {
        var p = s.Revisao.Projeto;
        string id;
        using (var rng = RandomNumberGenerator.Create())
            do id = IdItem.Novo(DateTimeOffset.UtcNow, rng); while (p.Item(id) is not null);
        var situacao = situacaoDoApontamento switch { "alert" => "NAO_ATENDE", "ok" => "ATENDE", _ => ItemNovo.SituacaoInicial };
        var onde = "Desenho " + desenho + (layout.Length > 0 ? ", layout " + layout : "") + ".";
        var comandos = new List<Comando>
        {
            new CriarItem(id, null, situacao),
            new DefinirCampo(id, "titulo", titulo),
            new DefinirCampo(id, "verificacao", verificacao),
            new DefinirCampo(id, "providencia", exigencia),
            new DefinirCampo(id, "referencia", onde + (imagem is null ? "" : " Trecho na seção de imagens.")),
        };
        if (imagem is not null)
        {
            var chave = s.AdicionarImagem(imagem);
            var figura = "fig_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(5)).ToLowerInvariant();
            var prancha = Path.GetFileNameWithoutExtension(desenho);
            comandos.Add(new IncluirFigura(figura, chave, prancha, titulo, onde));
        }
        var aplicou = await AplicarAsync(new Lote(id, comandos, "Apontamento do CAD incluído como item novo"));
        if (!aplicou || p.Item(id) is null)
            return (false, "O relatório não aceitou o item: " + (ultimosErros.Count > 0 ? string.Join(" ", ultimosErros.Distinct().Take(3)) : "tente de novo."));
        var numero = p.NumeroAtual(id) is { } n ? $"ITEM {n:00}" : "O item";
        return (true, $"{numero} incluído no relatório aberto{(imagem is null ? "" : ", com a figura do trecho")}. Preencha a base legal na janela do item. Desfazer, no relatório, o retira.");
    }

    /// <summary>Texto e imagem juntos na área de transferência (um campo de texto cola o texto; um editor de imagem ou o Word, a figura).</summary>
    static void CopiarParaForaCad(string texto, byte[]? imagem)
    {
        AreaTransferencia.Copiados.Add(texto);
        if (imagem is not null) AreaTransferencia.Copiados.Add($"[imagem do trecho do CAD: {imagem.Length} bytes]");
        if (AreaTransferencia.Simular) return;
        var pacote = new DataPackage { RequestedOperation = DataPackageOperation.Copy };
        pacote.SetText(texto);
        if (imagem is not null)
        {
            pacote.SetBitmap(RandomAccessStreamReference.CreateFromStream(new MemoryStream(imagem, writable: false).AsRandomAccessStream()));
            pacote.SetData("PNG", new MemoryStream(imagem, writable: false).AsRandomAccessStream());
        }
        try { Clipboard.SetContent(pacote); }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
        {
            RegistroErros.Gravar("area-transferencia", e);
            throw new InvalidOperationException("A área de transferência está em uso por outro programa. Tente de novo.", e);
        }
        try { Clipboard.Flush(); }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or UnauthorizedAccessException) { RegistroErros.Gravar("area-transferencia", e); }
    }

    // ---------- leitura conferida do que a página manda ----------

    static string? TextoIaCad(JsonElement m, string nome) =>
        m.ValueKind == JsonValueKind.Object && m.TryGetProperty(nome, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    static string CortarIaCad(string? texto, int maximo)
    {
        var t = (texto ?? "").Trim();
        return t.Length > maximo ? t[..maximo] : t;
    }

    /// <summary>Texto de várias linhas: espaços nas pontas fora, linhas vazias repetidas reduzidas, cortado no máximo.</summary>
    static string LimparIaCad(string? texto, int maximo)
    {
        var linhas = (texto ?? "").Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').Select(l => l.Trim());
        var saida = new StringBuilder();
        foreach (var l in linhas)
        {
            if (l.Length == 0 && (saida.Length == 0 || saida.ToString().EndsWith("\n\n", StringComparison.Ordinal))) continue;
            saida.Append(l).Append('\n');
        }
        return CortarIaCad(saida.ToString(), maximo);
    }

    static List<string> IdsDaMensagemCad(JsonElement msg, int maximo)
    {
        if (!msg.TryGetProperty("ids", out var lista) || lista.ValueKind != JsonValueKind.Array)
            throw new InvalidOperationException("A seleção não chegou ao aplicativo. Selecione a região de novo.");
        // Só uma lista explicitamente vazia autoriza o layout inteiro. Não descarte IDs inválidos em silêncio.
        var ids = lista.EnumerateArray().Select(v =>
            v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 and <= 80 } id && !string.IsNullOrWhiteSpace(id)
                ? id : throw new InvalidOperationException("A seleção contém uma entidade inválida. Selecione a região de novo."))
            .Distinct(StringComparer.Ordinal).Take(maximo + 1).ToList();
        if (ids.Count > maximo) throw new InvalidOperationException($"Selecione até {maximo} entidades.");
        return ids;
    }

    static double[]? PontoDaMensagemCad(JsonElement m, string nome) =>
        m.TryGetProperty(nome, out var v) && v.ValueKind == JsonValueKind.Array && v.GetArrayLength() == 2
        && v[0].ValueKind == JsonValueKind.Number && v[1].ValueKind == JsonValueKind.Number
        && double.IsFinite(v[0].GetDouble()) && double.IsFinite(v[1].GetDouble())
            ? [GeometriaDaIaCad.Arred(v[0].GetDouble()), GeometriaDaIaCad.Arred(v[1].GetDouble())] : null;

    static object? VistaDaMensagemCad(JsonElement msg)
    {
        if (!msg.TryGetProperty("vista", out var v) || v.ValueKind != JsonValueKind.Object) return null;
        double[]? caixa = null;
        if (v.TryGetProperty("caixa", out var c) && c.ValueKind == JsonValueKind.Array && c.GetArrayLength() == 4
            && c.EnumerateArray().All(x => x.ValueKind == JsonValueKind.Number && double.IsFinite(x.GetDouble())))
            caixa = c.EnumerateArray().Select(x => GeometriaDaIaCad.Arred(x.GetDouble())).ToArray();
        return new { centro = PontoDaMensagemCad(v, "centro"), caixa };
    }

    /// <summary>As perguntas e respostas anteriores da conversa (até 3), cortadas.</summary>
    static object[] HistoricoDaConversaCad(JsonElement msg, string modelo)
    {
        if (!msg.TryGetProperty("historico", out var lista) || lista.ValueKind != JsonValueKind.Array) return [];
        return lista.EnumerateArray().Where(i => i.ValueKind == JsonValueKind.Object && TextoIaCad(i, "modelo") == modelo).TakeLast(3)
            .Select(i => (object)new { pergunta = CortarIaCad(TextoIaCad(i, "pergunta"), 600), resposta = CortarIaCad(TextoIaCad(i, "resposta"), 600) })
            .ToArray();
    }

    /// <summary>O apontamento que vai à IA: só os campos calculados pela conferência, conferidos e cortados.</summary>
    static JsonObject ApontamentoParaIaCad(JsonElement msg)
    {
        var o = new JsonObject();
        if (!msg.TryGetProperty("apontamento", out var a) || a.ValueKind != JsonValueKind.Object)
            throw new InvalidOperationException("O apontamento não chegou ao aplicativo.");
        foreach (var (nome, maximo) in new[] { ("conferencia", 160), ("titulo", 160), ("situacao", 10), ("detalhe", 1200), ("modo", 10), ("unidade", 20) })
            if (TextoIaCad(a, nome) is { Length: > 0 } t) o[nome] = CortarIaCad(t, maximo);
        foreach (var nome in new[] { "medido", "referencia", "diferenca", "tolerancia" })
            if (a.TryGetProperty(nome, out var v) && v.ValueKind == JsonValueKind.Number && double.IsFinite(v.GetDouble())) o[nome] = v.GetDouble();
        if (o["titulo"] is null && o["detalhe"] is null) throw new InvalidOperationException("O apontamento chegou sem título nem detalhe.");
        return o;
    }

    /// <summary>As alterações entre revisões que a página agrupou: até 30 regiões e 40 itens por região, com o número e a descrição.</summary>
    static JsonObject AlteracoesParaIaCad(JsonElement a)
    {
        var grupos = new JsonArray();
        if (a.TryGetProperty("grupos", out var lista) && lista.ValueKind == JsonValueKind.Array)
            foreach (var g in lista.EnumerateArray().Where(g => g.ValueKind == JsonValueKind.Object).Take(30))
            {
                var itens = new JsonArray();
                if (g.TryGetProperty("itens", out var li) && li.ValueKind == JsonValueKind.Array)
                    foreach (var i in li.EnumerateArray().Where(i => i.ValueKind == JsonValueKind.Object).Take(40))
                        if (i.TryGetProperty("n", out var n) && n.ValueKind == JsonValueKind.Number && n.TryGetInt32(out var numero))
                            itens.Add((JsonNode)new JsonObject { ["n"] = numero, ["descricao"] = CortarIaCad(TextoIaCad(i, "descricao"), 240) });
                grupos.Add((JsonNode)new JsonObject { ["regiao"] = CortarIaCad(TextoIaCad(g, "regiao"), 120), ["itens"] = itens });
            }
        var o = new JsonObject
        {
            ["atual"] = CortarIaCad(TextoIaCad(a, "atual"), 200),
            ["referencia"] = CortarIaCad(TextoIaCad(a, "referencia"), 200),
            ["total"] = a.TryGetProperty("total", out var t) && t.ValueKind == JsonValueKind.Number && t.TryGetInt32(out var total) ? total : 0,
            ["grupos"] = grupos,
        };
        if (a.TryGetProperty("outrasRegioes", out var fora) && fora.ValueKind == JsonValueKind.Number && fora.TryGetInt32(out var outras)) o["outrasRegioes"] = outras;
        return o;
    }
}
