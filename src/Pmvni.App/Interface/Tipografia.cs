using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI.Text;

namespace Pmvni.App;

/// <summary>Referências tipadas à escala declarada em Tipografia.xaml. Uso no thread da janela.</summary>
internal static class Tipografia
{
    static T Ler<T>(string chave) => (T)Application.Current.Resources[chave];
    internal static FontFamily Interface => Ler<FontFamily>("PmvniFonteInterface");
    internal static double Botao => Ler<double>("PmvniTipoBotao");
    internal static FontFamily RegistroMono => Ler<FontFamily>("PmvniFonteRegistro");
    internal static FontFamily CodigoMono => Ler<FontFamily>("PmvniFonteCodigo");
    internal static FontWeight PesoNormal => Ler<FontWeight>("PmvniPesoNormal");
    internal static FontWeight PesoForte => Ler<FontWeight>("PmvniPesoForte");
    internal static FontWeight PesoMedio => Ler<FontWeight>("PmvniPesoMedio");
    internal static FontWeight PesoNegrito => Ler<FontWeight>("PmvniPesoNegrito");
    internal static double SeloFechado => Ler<double>("PmvniTipoSeloFechado");
    internal static double SeloAberto => Ler<double>("PmvniTipoSeloAberto");
    internal static double Miniatura => Ler<double>("PmvniTipoMiniatura");
    internal static double IndicadorCompacto => Ler<double>("PmvniTipoIndicadorCompacto");
    internal static double Indicador => Ler<double>("PmvniTipoIndicador");
    internal static double Legenda => Ler<double>("PmvniTipoLegenda");
    internal static double Registro => Ler<double>("PmvniTipoRegistro");
    internal static double Detalhe => Ler<double>("PmvniTipoDetalhe");
    internal static double Corpo => Ler<double>("PmvniTipoCorpo");
    internal static double Leitura => Ler<double>("PmvniTipoLeitura");
    internal static double Subtitulo => Ler<double>("PmvniTipoSubtitulo");
    internal static double Grupo => Ler<double>("PmvniTipoGrupo");
    internal static double Bloco => Ler<double>("PmvniTipoBloco");
    internal static double Secao => Ler<double>("PmvniTipoSecao");
    internal static double Resumo => Ler<double>("PmvniTipoResumo");
    internal static double Marca => Ler<double>("PmvniTipoMarca");
    internal static double TituloFaixa => Ler<double>("PmvniTipoTituloFaixa");
    internal static double Pagina => Ler<double>("PmvniTipoPagina");
    internal static double Metrica => Ler<double>("PmvniTipoMetrica");
    internal static double MetricaMedia => Ler<double>("PmvniTipoMetricaMedia");
    internal static double MetricaGrande => Ler<double>("PmvniTipoMetricaGrande");
    internal static double Destaque => Ler<double>("PmvniTipoDestaque");
    internal static double Mostrador => Ler<double>("PmvniTipoMostrador");
    internal static double Glifo8 => Ler<double>("PmvniGlifo8");
    internal static double Glifo10 => Ler<double>("PmvniGlifo10");
    internal static double Glifo11 => Ler<double>("PmvniGlifo11");
    internal static double Glifo12 => Ler<double>("PmvniGlifo12");
    internal static double Glifo13 => Ler<double>("PmvniGlifo13");
    internal static double Glifo14 => Ler<double>("PmvniGlifo14");
    internal static double Glifo15 => Ler<double>("PmvniGlifo15");
    internal static double Glifo16 => Ler<double>("PmvniGlifo16");
    internal static double Glifo17 => Ler<double>("PmvniGlifo17");
    internal static double Glifo18 => Ler<double>("PmvniGlifo18");
    internal static double Glifo20 => Ler<double>("PmvniGlifo20");
    internal static double Glifo22 => Ler<double>("PmvniGlifo22");
    internal static double Glifo24 => Ler<double>("PmvniGlifo24");
    internal static double Glifo30 => Ler<double>("PmvniGlifo30");
    internal static double Glifo34 => Ler<double>("PmvniGlifo34");
    internal static double Glifo48 => Ler<double>("PmvniGlifo48");
}
