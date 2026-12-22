using Microsoft.UI.Xaml;
using Pmvni.Composicao.Web;
using Pmvni.Revisao;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    // --captura com PMVNI_CAPTURA_APENAS=aprendizado (desenvolvimento): só o bloco «Aprendizado do analista» dos Ajustes, com vereditos
    // fictícios gravados na pasta de dados isolada da captura. Não abre processo, não chama IA e não usa os seletores do Windows.
    async Task ConferirAprendizadoAsync(string pasta)
    {
        var raiz = PastaDados.Raiz;
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(PastaDados.VariavelAmbiente)) ||
            !raiz.StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(pasta)) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("O teste do aprendizado requer uma pasta de dados isolada dentro da pasta de captura.");

        var p = PaginaDeAjustes;
        var log = Path.Combine(pasta, "aprendizado.txt");
        File.Delete(log);
        void Conferir(bool ok, string etapa)
        {
            if (!ok || ultimoErroInesperado != default) throw new InvalidOperationException(etapa);
            File.AppendAllText(log, etapa + Environment.NewLine);
        }
        async Task Aguardar(Func<bool> pronto, string etapa)
        {
            var limite = Environment.TickCount64 + 15000;
            do
            {
                await Task.Delay(50);
                if (pronto()) { Conferir(true, etapa); return; }
            } while (Environment.TickCount64 < limite);
            Conferir(false, etapa);
        }
        async Task Fotografar(string nome)
        {
            p.BotaoApagarAprendizado.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 1.0, AnimationDesired = false });
            await Task.Delay(700);
            await CapturaXaml.CapturarXamlAsync(Raiz, Path.Combine(pasta, nome));
        }

        ArmazemDeVereditos.Apagar(raiz);
        ArmazemDeVereditos.DefinirUsarLicoes(raiz, true);
        await MudarModuloAsync(Modulo.Ajustes);
        p.MostrarCategoria(CategoriasAjustes.Ia);
        await Aguardar(() => p.TextoResumoAprendizado.Text == TextosDoAprendizado.SemRegistro, "Sem registro: o bloco avisa que ainda não há nada");
        Conferir(p.AlternarUsarLicoes.IsOn && !p.BotaoExportarAprendizado.IsEnabled && !p.BotaoApagarAprendizado.IsEnabled
            && p.TextoRetiradosAprendizado.Visibility == Visibility.Collapsed && p.TextoAcrescentadosAprendizado.Visibility == Visibility.Collapsed
            && p.TextoGabaritoAprendizado.Visibility == Visibility.Collapsed, "Sem registro: lições ligadas, botões desligados e listas ocultas");
        await Fotografar("aprendizado-vazio.png");

        foreach (var v in VereditosFicticios()) ArmazemDeVereditos.Gravar(raiz, v);
        await MostrarAprendizadoAsync();
        var resumo = LicoesDoAnalista.Resumir(ArmazemDeVereditos.Ler(raiz));
        Conferir(resumo.Relatorios == 3 && p.TextoResumoAprendizado.Text == TextosDoAprendizado.Resumo(resumo), "Com registro: os números aparecem em frases");
        Conferir(p.TextoRetiradosAprendizado.Visibility == Visibility.Visible && p.TextoRetiradosAprendizado.Text == TextosDoAprendizado.Retirados(resumo)
            && p.TextoAcrescentadosAprendizado.Visibility == Visibility.Visible && p.TextoAcrescentadosAprendizado.Text == TextosDoAprendizado.Acrescentados(resumo),
            "Com registro: os itens mais retirados e os acrescentados aparecem em listas curtas");
        Conferir(p.BotaoExportarAprendizado.IsEnabled && p.BotaoApagarAprendizado.IsEnabled, "Com registro: exportar e apagar ficam disponíveis");
        await Fotografar("aprendizado.png");

        p.AlternarUsarLicoes.IsOn = false;
        await Aguardar(() => !ArmazemDeVereditos.UsarLicoes(raiz), "Desligar «Usar as lições» guarda a escolha");
        var references = Path.Combine(pasta, "copia-ficticia", "references");
        Conferir(!LicoesDoAnalista.Entregar(raiz, references, DateTimeOffset.UtcNow) && !File.Exists(Path.Combine(references, LicoesDoAnalista.NomeDoArquivo)),
            "Desligado: a cópia do plugin não recebe o arquivo de lições");
        await MostrarAprendizadoAsync();
        Conferir(!p.AlternarUsarLicoes.IsOn, "Desligado: a chave continua desligada ao reler");
        p.AlternarUsarLicoes.IsOn = true;
        await Aguardar(() => ArmazemDeVereditos.UsarLicoes(raiz), "Ligar de novo guarda a escolha");
        Conferir(LicoesDoAnalista.Entregar(raiz, references, DateTimeOffset.UtcNow) && File.Exists(Path.Combine(references, LicoesDoAnalista.NomeDoArquivo)),
            "Ligado: a cópia do plugin recebe o arquivo de lições");

        await Task.Run(() => ArmazemDeVereditos.Apagar(raiz));
        await MostrarAprendizadoAsync();
        Conferir(p.TextoResumoAprendizado.Text == TextosDoAprendizado.SemRegistro && !p.BotaoApagarAprendizado.IsEnabled && p.AlternarUsarLicoes.IsOn,
            "Apagado: o bloco volta ao começo e a preferência fica");
    }

    /// <summary>Três relatórios fictícios revistos (nenhum dado de processo real).</summary>
    static IEnumerable<VereditoDoRelatorio> VereditosFicticios()
    {
        static ItemDoVeredito Item(string id, string titulo, string destino, int grupo, int secao, string? redacao = null, bool noDespacho = false) => new()
        {
            Item = "it_" + Guid.NewGuid().ToString("N"), Id = id, IdOriginal = id, Titulo = titulo, Grupo = grupo, Secao = secao, Destino = destino,
            SituacaoOriginal = "NAO_ATENDE", SituacaoFinal = "NAO_ATENDE", NoDespacho = noDespacho,
            Providencia = redacao is null ? ItemDoVeredito.Original : ItemDoVeredito.AMao, TextoDaProvidencia = redacao,
            CamposAlterados = redacao is null ? [] : ["providencia"],
        };
        var acrescentado = new ItemAcrescentado("Falta o projeto de drenagem (fictício)", "Apresentar o projeto de drenagem pluvial.", "NAO_ATENDE", 7, 10,
            ItemAcrescentado.DoAnalista);
        for (var n = 1; n <= 3; n++)
            yield return new VereditoDoRelatorio
            {
                Relatorio = new string((char)('a' + n), 64), Em = new DateTimeOffset(2099, 3, n, 12, 0, 0, TimeSpan.Zero),
                Origem = VereditoDoRelatorio.DoDespacho, Despacho = new DespachoDoVeredito("Correcao", new DateTimeOffset(2099, 3, n, 12, 0, 0, TimeSpan.Zero)),
                Itens =
                [
                    Item("OF-EXEMPLO-A", "Afastamento lateral (exemplo fictício)", n == 1 ? ItemDoVeredito.Editado : ItemDoVeredito.Removido, 7, 10,
                        n == 1 ? "Cotar o afastamento lateral na implantação." : null, noDespacho: n == 1),
                    Item("OF-EXEMPLO-B", "Titularidade do imóvel (exemplo fictício)", ItemDoVeredito.Mantido, 1, 1, noDespacho: true),
                    Item("GT-EXEMPLO-C", "Faixa não edificável (exemplo fictício)", n == 3 ? ItemDoVeredito.Removido : ItemDoVeredito.Mantido, 3, 5),
                ],
                Acrescentados = n == 2 ? [] : [acrescentado],
            };
    }
}
