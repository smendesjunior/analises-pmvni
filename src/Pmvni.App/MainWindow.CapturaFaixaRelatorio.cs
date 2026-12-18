using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Revisao;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    // --captura janela-relatorio. Só altera o pacote fictício e os ajustes da captura.
    async Task ConferirFaixaRelatorioAsync(string pasta, string item)
    {
        var pacote = Path.GetFullPath(Path.Combine(pasta, "janela-relatorio.rpmvni"));
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("PMVNI_DADOS_DIR")) ||
            sessao is not { } s || !string.Equals(s.Caminho, pacote, StringComparison.OrdinalIgnoreCase) ||
            pendentes.Quantidade != 0 || figuraSelecionada is not null)
            throw new InvalidOperationException("A faixa exige a sessão de captura isolada, sem edições pendentes ou figura selecionada.");

        var log = Path.Combine(pasta, "faixa.txt");
        File.WriteAllText(log, "");
        void Conferir(bool passou, string acao)
        {
            if (!passou) throw new InvalidOperationException(acao + " — " + InfoMensagemAtual.Message);
            File.AppendAllText(log, acao + Environment.NewLine);
        }
        async Task Alternar(string id, Func<bool> valor)
        {
            var antes = valor();
            await ExecutarComandoAsync(id);
            Conferir(valor() != antes, "Alternar " + id);
            await ExecutarComandoAsync(id);
            Conferir(valor() == antes, "Voltar à configuração anterior de " + id);
        }

        var projeto = s.Revisao.Projeto;
        var original = ProjetoJson.Escrever(projeto);
        var inicio = s.Revisao.HistoricoCompleto.Count;
        var perguntas = Perguntas.Atual;
        var simulado = new PerguntasDaFaixaDeTeste();
        var tema = ajustes.Tema;
        var marcas = ajustes.MarcasRevisao;
        var painel = PainelVisivel;
        var filtro = somenteAlterados;
        var aberto = JanelaGrupoAberta;
        var anterior = selecionado;
        var modelo = textoModeloSelecionado;
        var campo = ultimoCampo;
        var criado = UltimoItemCriado;
        string? temporario = null;
        Perguntas.Atual = simulado;
        try
        {
            await SelecionarAsync(item);
            if (JanelaGrupoAberta) await ExecutarComandoAsync(ComandosApp.ExibirPropriedades);
            Conferir(!JanelaGrupoAberta, "Fechar janela pelo comando de propriedades");
            await ExecutarComandoAsync(ComandosApp.InicioEditarTexto);
            Conferir(JanelaGrupoAberta && grupoNaJanela == item && camposNoPainel.Count > 0, "Editar texto do item");
            // Um título vazio é recusado pelo motor. Nenhum comando pode usar o título antigo em silêncio.
            var titulo = camposNoPainel["titulo"].Caixa.Text;
            var pdfRecusado = Path.Combine(pasta, $"recusado-{Guid.NewGuid():N}.pdf");
            simulado.Fechamento = RespostaFechamento.Validar;
            try
            {
                camposNoPainel["titulo"].Caixa.Text = "";
                Conferir(pendentes.Pendente("titulo") && !await GravarAgoraAsync() && pendentes.Pendente("titulo"),
                    "Salvar mantém o título recusado para correção");
                await ExecutarComandoAsync(ComandosApp.ArquivoSalvarComo);
                Conferir(simulado.Ultimo != ".rpmvni" && pendentes.Pendente("titulo"), "Salvar como para antes do seletor");
                foreach (var imprimir in new[] { false, true })
                {
                    var resultado = await ExportarParaAsync(pdfRecusado, paraImprimir: imprimir);
                    Conferir(!resultado.Ok && !File.Exists(pdfRecusado) && pendentes.Pendente("titulo"),
                        imprimir ? "Impressão aguarda a correção do título" : "PDF aguarda a correção do título");
                }
                Conferir(!await RecarregarAsync() && !await SalvarCopiaDeConflitoAsync(), "Ignorar ações sem conflito");
            }
            finally
            {
                simulado.Fechamento = RespostaFechamento.Voltar;
                camposNoPainel["titulo"].Caixa.Text = titulo;
            }
            Conferir(pendentes.Quantidade == 0 && ProjetoJson.Escrever(projeto).SequenceEqual(original),
                "Repor o título sem alterar o projeto");
            await Alternar(ComandosApp.ExibirPainel, () => PainelVisivel);
            await Alternar(ComandosApp.RevisaoSomenteAlterados, () => somenteAlterados);
            await Alternar(ComandosApp.RevisaoMarcas, () => ajustes.MarcasRevisao);
            foreach (var (id, nome, valor) in new[]
            {
                (ComandosApp.ExibirTemaClaro, "claro", ElementTheme.Light),
                (ComandosApp.ExibirTemaEscuro, "escuro", ElementTheme.Dark),
                (ComandosApp.ExibirTemaSistema, "sistema", ElementTheme.Default)
            })
            {
                await ExecutarComandoAsync(id);
                Conferir(ajustes.Tema == nome && Raiz.RequestedTheme == valor, "Tema " + nome);
            }
            var ajuda = ExecutarComandoAsync(ComandosApp.AjudaAtalhos);
            var dialogo = await EsperarDialogoAsync() ?? throw new InvalidOperationException("Os atalhos não abriram.");
            var abriu = Equals(dialogo.Title, "Atalhos de teclado") && dialogo.Content is ScrollViewer { Content: StackPanel lista } && lista.Children.Count > 0;
            dialogo.Hide();
            await ajuda.WaitAsync(TimeSpan.FromSeconds(5));
            Conferir(abriu, "Abrir e fechar a lista de atalhos");

            foreach (var (id, esperado) in new[]
            {
                (ComandosApp.ArquivoAbrir, ".rpmvni;.pmvrel"),
                (ComandosApp.ArquivoImportar, ".json"),
                (ComandosApp.ArquivoSalvarComo, ".rpmvni")
            })
            {
                await ExecutarComandoAsync(id);
                Conferir(simulado.Ultimo == esperado && ReferenceEquals(sessao, s) && s.Caminho == pacote &&
                    ProjetoJson.Escrever(projeto).SequenceEqual(original), "Cancelar " + id);
            }

            var total = projeto.Incluidos.Count;
            await ExecutarComandoAsync(ComandosApp.InicioNovoItem);
            temporario = UltimoItemCriado ?? throw new InvalidOperationException("O item de teste não foi incluído.");
            Conferir(temporario != criado && selecionado == temporario && projeto.Incluidos.Count == total + 1 &&
                projeto.Item(temporario) is { Criado: true, Incluido: true }, "Criar e selecionar item");
            await ExecutarComandoAsync(ComandosApp.ArquivoDescartar);
            Conferir(simulado.Ultimo == "Descartar o rascunho?" && ReferenceEquals(sessao, s) &&
                projeto.Item(temporario) is not null, "Cancelar descarte do rascunho");
            await ExecutarComandoAsync(ComandosApp.InicioItemAnterior);
            Conferir(selecionado == item, "Item anterior");
            await ExecutarComandoAsync(ComandosApp.InicioItemProximo);
            Conferir(selecionado == temporario, "Item seguinte");
            await SelecionarAsync(item);
            await ExecutarComandoAsync(ComandosApp.InicioProximoPendente);
            Conferir(selecionado == temporario, "Próximo pendente");
            foreach (var codigo in Faixas.OrdemSituacoes)
            {
                await ExecutarComandoAsync(ComandosApp.ComandoDaSituacao(codigo));
                Conferir(projeto.Item(temporario) is { } it && SituacaoEfetiva(it) == codigo, "Situação " + codigo);
            }
            await ExecutarComandoAsync(ComandosApp.RevisaoConferencia);
            Conferir(simulado.Ultimo == "Conferência" && !string.IsNullOrWhiteSpace(simulado.Texto) &&
                simulado.Texto == TextoConferencia(), "Conferência do relatório");
            await ExecutarComandoAsync(ComandosApp.RevisaoComparar);
            Conferir(simulado.Ultimo == "Comparar com o original" && !string.IsNullOrWhiteSpace(simulado.Texto) &&
                simulado.Texto == TextoComparacao(), "Comparar com o original");
            await ExecutarComandoAsync(ComandosApp.InicioExcluirRestaurar);
            Conferir(projeto.Item(temporario) is { Incluido: false } && projeto.Incluidos.Count == total, "Excluir item");
            await SelecionarAsync(temporario);
            await ExecutarComandoAsync(ComandosApp.InicioExcluirRestaurar);
            Conferir(projeto.Item(temporario) is { Incluido: true } && projeto.Incluidos.Count == total + 1, "Restaurar item");
        }
        finally
        {
            Perguntas.Atual = perguntas;
            UltimoItemCriado = criado;
            if (PainelVisivel != painel) AlternarPainel();
            if (somenteAlterados != filtro) await ExecutarComandoAsync(ComandosApp.RevisaoSomenteAlterados);
            if (ajustes.Tema != tema) EscolherTema(tema);
            if (ajustes.MarcasRevisao != marcas) await AlternarMarcasAsync();
            if (ReferenceEquals(sessao, s))
            {
                await SelecionarAsync(item);
                // Cada desfazer acrescenta um registro. Fixar o limite antes de começar.
                var passos = s.Revisao.HistoricoCompleto.Count - inicio;
                while (passos-- > 0 && temporario != null && temporario != criado && projeto.Item(temporario) is not null)
                    await ExecutarComandoAsync(ComandosApp.EditarDesfazer);
                await SelecionarAsync(anterior);
                textoModeloSelecionado = modelo;
                ultimoCampo = campo;
                if (aberto) AbrirJanelaGrupo(campo);
                else if (JanelaGrupoAberta) await FecharJanelaGrupoAsync();
                AtualizarComandos();
            }
        }
        Conferir(ReferenceEquals(sessao, s) && ProjetoJson.Escrever(projeto).SequenceEqual(original) &&
            selecionado == anterior && textoModeloSelecionado == modelo && JanelaGrupoAberta == aberto &&
            pendentes.Quantidade == 0, "Desfazer alterações temporárias e recuperar a seleção");
    }

    sealed class PerguntasDaFaixaDeTeste : IPerguntas
    {
        public bool ConfirmarRecarga { get; init; }
        public string? Ultimo { get; private set; }
        public string? Texto { get; private set; }
        public Task<string?> AbrirArquivoAsync(string extensao)
        {
            Ultimo = extensao;
            return Task.FromResult<string?>(null);
        }
        public Task<string?> SalvarArquivoAsync(string nomeSugerido, string extensao) => AbrirArquivoAsync(extensao);
        public Task<bool> ConfirmarAsync(string titulo, string texto, string sim, string nao, bool destrutiva = true)
        {
            Ultimo = titulo;
            return Task.FromResult(ConfirmarRecarga && titulo == "Recarregar do disco?");
        }
        public Task InformarAsync(string titulo, string texto)
        {
            Ultimo = titulo;
            Texto = texto;
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<string>?> AbrirArquivosAsync() => Task.FromResult<IReadOnlyList<string>?>(null);
        public Task<IReadOnlyList<string>> AbrirArquivosAsync(string extensao) => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<DadosNovoProcesso?> PedirNovoProcessoAsync() => Task.FromResult<DadosNovoProcesso?>(null);
        public Task<string?> EscolherPastaAsync() => Task.FromResult<string?>(null);
        public Task<string?> PedirTextoAsync(string titulo, string rotulo, string sugestao, string botao = "Criar") => Task.FromResult<string?>(null);
        public Task<RespostaRecuperacao> RecuperarAsync(DateTimeOffset ultimo, int comandos) => throw new InvalidOperationException("Recuperação inesperada.");
        public Task<RespostaFechar> FecharSemGravarAsync(string motivo, bool conflito, bool diarioAtivo) => Task.FromResult(RespostaFechar.Cancelar);
        public Task<bool> FecharSemOTextoAsync(string motivo) => Task.FromResult(false);
        public RespostaFechamento Fechamento { get; set; } = RespostaFechamento.Voltar;
        public Task<RespostaFechamento> PerguntarFechamentoAsync(int pendentes) => Task.FromResult(Fechamento);
    }
}
