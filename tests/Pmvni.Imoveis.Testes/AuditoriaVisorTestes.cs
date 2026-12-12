using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using System.Xml.Linq;
using Xunit;

namespace Pmvni.Imoveis.Testes;

/// <summary>Varredura opcional de toda a base. A saída é agregada, sem inscrição, nome ou endereço.</summary>
public sealed class AuditoriaVisorTestes
{
    [Fact]
    public void ConferirBaseIntegralQuandoSolicitado()
    {
        if (Environment.GetEnvironmentVariable("PMVNI_AUDITORIA_VISOR") is not { Length: > 0 } destino) return;
        var pasta = Environment.GetEnvironmentVariable("PMVNI_QGIS_TESTE");
        Assert.True(Directory.Exists(pasta));
        var b = BaseQgis.Carregar(pasta!);
        var lotes = b[Camada.Lotes]!.Feicoes;
        var blocos = b[Camada.Edificacoes]!.Feicoes;
        var contagem = new ConcurrentDictionary<string, int>();
        void Somar(string chave) => contagem.AddOrUpdate(chave, 1, (_, anterior) => anterior + 1);
        var erros = new ConcurrentQueue<string>();
        var tempo = Stopwatch.StartNew();
        var dados = DadosVisor.Gerar(b);
        var milissegundos = tempo.ElapsedMilliseconds;
        using var json = JsonDocument.Parse(dados);
        var camadas = json.RootElement.GetProperty("camadas").EnumerateArray().ToDictionary(c => c.GetProperty("id").GetString()!);
        foreach (var def in DadosVisor.Camadas)
            if (b[def.Camada] is { } c) Assert.Equal(c.Feicoes.Count, camadas[def.Id].GetProperty("f").GetArrayLength());
        foreach (var r in b.Cadastro.Registros) Somar("vinculo_" + b.VinculoRapido(r));
        foreach (var n in camadas["numeros"].GetProperty("f").EnumerateArray())
            if (n.GetProperty("loteConfirmado").ValueKind == JsonValueKind.Null) Somar("numerosSemLoteUnico");
        var opcoes = new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 6) };
        Parallel.For(0, blocos.Count, opcoes, i =>
        {
            try
            {
                var ficha = FichaVisor.MontarEdificacao(b, i)!;
                Somar(ficha.LoteSelecionado is null ? "blocosSemLoteUnico" : "blocosComLoteUnico");
                if (Inscricoes.Terreno(ficha.LoteSelecionado?.Atributo("InscImob")) is { } chave &&
                    Inscricoes.Terreno(blocos[i].Atributo("InscImob")) is { } outra && chave != outra) Somar("blocosChaveDiferente");
                if (ficha.ConflitoCadastral) Somar("blocosComConflito");
                if (ficha.PodeGerarRelatorio && (ficha.ConflitoCadastral || ficha.LoteSelecionado is null)) erros.Enqueue("vínculo de bloco");
            }
            catch (Exception e) { erros.Enqueue("edificação " + e.GetType().Name); }
        });
        Parallel.For(0, lotes.Count, opcoes, i =>
        {
            try
            {
                var f = lotes[i];
                var ficha = FichaVisor.Montar(b, i)!;
                if (!ReferenceEquals(ficha.LoteSelecionado, f) || b.PosicaoDaFeicaoLote(f.Indice) != i) erros.Enqueue("índice de lote");
                var mapa = MapaLocalizacao.Gerar(b, f.Geometria!, [f], new OpcoesMapa { ComDonos = false });
                var zona = ficha.Linhas.Single(l => l.Rotulo == "Zona");
                if (mapa.Zona.Length > 0 && zona.Valor != mapa.Zona) erros.Enqueue("zona divergente");
                if (mapa.Zona.Length == 0)
                {
                    Somar("zonaAConferir");
                    if (zona.Valor.StartsWith("Mais de uma zona")) Somar("zonaMultipla");
                    if (zona.Valor.Contains("sobreposição entre zonas")) Somar("zonasSobrepostas");
                }
                var rio = mapa.Dados.Single(d => d.Rotulo == "APP / rio");
                var naFicha = ficha.Linhas.Single(l => l.Rotulo == "APP");
                if (rio.Chip is not null && !naFicha.Valor.Contains(rio.Chip)) erros.Enqueue("faixa hídrica divergente");
                if (mapa.AppAtingeLote) Somar("sobreposicaoEstimada");
                if (mapa.AppAConferir) Somar("larguraOuMargemAConferir");
                if (mapa.Br262 is { DentroDaReferencia: true }) Somar("br262MenosDe40m");
                if (mapa.CursosDagua.Any(r => r.Canalizado && (r.AtingeLote || r.ConferirFaixa))) Somar("canalizacao");
                if (mapa.Auc.StartsWith("Cobertura parcial")) Somar("aucParcial");
                if (mapa.PerimetroUrbano.StartsWith("Cobertura parcial")) Somar("perimetroParcial");
                if (mapa.Dados.Any(d => d.Rotulo == "Área verde / APP")) Somar("verdeOuPreservacao");
                if (XDocument.Parse(mapa.Svg).Root?.Name.LocalName != "svg") erros.Enqueue("SVG inválido");
                if (VerificadorSvg.Sobreposicoes(mapa.Svg).Any()) Somar("mapasComColisao");
                Somar("lotesRenderizados");
            }
            catch (Exception e) { erros.Enqueue("lote " + e.GetType().Name); }
        });
        File.WriteAllText(destino, JsonSerializer.Serialize(new
        {
            cadastro = b.Cadastro.Registros.Count, lotes = lotes.Count, blocos = blocos.Count,
            camadas = camadas.Keys, bytes = dados.Length, milissegundos, segundos = tempo.Elapsed.TotalSeconds,
            contagem, falhas = erros.GroupBy(x => x).ToDictionary(g => g.Key, g => g.Count())
        }, new JsonSerializerOptions { WriteIndented = true }));
        Assert.Empty(erros);
        Assert.Equal(lotes.Count, contagem.GetValueOrDefault("lotesRenderizados"));
        Assert.Equal(blocos.Count, contagem.GetValueOrDefault("blocosComLoteUnico") + contagem.GetValueOrDefault("blocosSemLoteUnico"));
        Assert.Equal(0, contagem.GetValueOrDefault("mapasComColisao"));
    }
}
