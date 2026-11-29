using System.Globalization;
using Pmvni.Composicao.Kit;
using Pmvni.Revisao;

namespace Pmvni.App;

/// <summary>Uma versão do desenho de uma vista: a 1 é o original (sem comandos); as outras são os comandos que a IA propôs num
/// "Remodelar" (textos da linha da vista, das chamadas dela e chamadas novas), guardados sem aplicar.</summary>
public sealed record VersaoDoDiagrama(int Numero, string Rotulo, IReadOnlyList<Comando> Comandos)
{
    public bool Original => Numero == 1;

    /// <summary>O texto do botão da versão: "Versão 2 · fundos em destaque".</summary>
    public string Nome => "Versão " + Numero.ToString(CultureInfo.InvariantCulture) + " · " + Rotulo;
}

/// <summary>As versões do desenho de uma vista do diagrama na janela do grupo (28/11/2026, docs/esbocos-janela/8-situacao.png e
/// 9-volumetria.png). Cada resposta válida da IA vira uma versão nova, já escolhida; clicar numa versão mostra a prévia dela; o ✓ aplica a
/// escolhida num só <see cref="Revisao.Lote"/> (um Desfazer). Nada vai para o relatório antes do ✓: uma versão escolhida que não é a
/// original conta como edição não validada (<see cref="Campo"/> em <see cref="EdicoesPendentes"/>).</summary>
public sealed class VersoesDoDiagrama
{
    /// <summary>O "campo" da versão escolhida nas edições pendentes da janela (não é texto da linha: o ✓ aplica o Lote da versão).</summary>
    public const string Campo = "_versao_do_desenho";

    readonly List<VersaoDoDiagrama> versoes = [];

    public VersoesDoDiagrama(string vista)
    {
        Vista = Diagrama.NormalizarVista(vista) ?? throw new ArgumentException("Vista desconhecida: " + vista, nameof(vista));
        Limpar();
    }

    /// <summary>"planta" ou "volumetria".</summary>
    public string Vista { get; }

    public IReadOnlyList<VersaoDoDiagrama> Todas => versoes;

    public VersaoDoDiagrama Original => versoes[0];

    public VersaoDoDiagrama Escolhida { get; private set; } = null!;

    /// <summary>A versão escolhida não é a original: ainda não validada.</summary>
    public bool Pendente => !Escolhida.Original;

    /// <summary>O que o rodapé da janela diz com uma versão não validada; null com o original.</summary>
    public string? Rodape => Pendente ? "Versão " + Escolhida.Numero.ToString(CultureInfo.InvariantCulture) + " ainda não validada" : null;

    /// <summary>Guarda os comandos propostos como a versão seguinte e a escolhe. Sem comandos (a IA manteve tudo) não há versão.</summary>
    public VersaoDoDiagrama Adicionar(string rotulo, IReadOnlyList<Comando> comandos)
    {
        ArgumentNullException.ThrowIfNull(comandos);
        if (comandos.Count == 0) throw new ArgumentException("Uma versão sem comandos seria igual ao original.", nameof(comandos));
        var v = new VersaoDoDiagrama(versoes.Count + 1, string.IsNullOrWhiteSpace(rotulo) ? "remodelada" : rotulo.Trim(), comandos.ToList());
        versoes.Add(v);
        Escolhida = v;
        return v;
    }

    public void Escolher(int numero)
    {
        if (numero < 1 || numero > versoes.Count) throw new ArgumentOutOfRangeException(nameof(numero));
        Escolhida = versoes[numero - 1];
    }

    /// <summary>Volta a só ter o original (depois de validar ou descartar).</summary>
    public void Limpar()
    {
        versoes.Clear();
        versoes.Add(new VersaoDoDiagrama(1, "original", []));
        Escolhida = versoes[0];
    }

    /// <summary>O rótulo curto da versão a partir do pedido: as primeiras cinco palavras, sem o ponto final, com inicial minúscula.</summary>
    public static string RotuloDoPedido(string pedido)
    {
        var palavras = (pedido ?? "").Trim().TrimEnd('.', '!', ';', ',', ':').Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (palavras.Length == 0) return "remodelada";
        var texto = string.Join(' ', palavras.Take(5));
        texto = char.ToLower(texto[0], new CultureInfo("pt-BR")) + texto[1..];
        return palavras.Length > 5 ? texto + "…" : texto;
    }

    /// <summary>Os pedidos prontos de cada vista (botões "Sugestões"): só preenchem a caixa do pedido.</summary>
    public static IReadOnlyList<string> Sugestoes(string vista) => Diagrama.NormalizarVista(vista) == Diagrama.VistaPlanta
        ? ["Destacar afastamentos", "Separar pavimentados", "Simplificar rótulos"]
        : ["Mostrar a altura total", "Vista dos fundos", "Destacar o volume técnico"];

    /// <summary>A vista de uma chamada: a explícita (as acrescentadas na revisão) ou a da âncora, como no kit.</summary>
    static string? VistaDaChamada(Projeto p, string id) =>
        Diagrama.NormalizarVista(TabelasRevisao.Original(p, id)?["vista"]?.ToString())
        ?? Diagrama.VistaDaAncora(TabelasRevisao.Original(p, id)?["ancora"]?.ToString());

    /// <summary>O que a IA recebe e pode mudar: a linha da vista (<c>planta/01</c> ou <c>volumetria/01</c>) e as chamadas dela, cada uma com
    /// os textos efetivos pelo caminho e a situação.</summary>
    public static Dictionary<string, Dictionary<string, string>> LinhasDaVista(Projeto p, string vista)
    {
        ArgumentNullException.ThrowIfNull(p);
        var linhas = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        foreach (var id in TabelasRevisao.Ids(p).Where(i => TabelasRevisao.TentarLer(i, out var b, out _)
                     && (b == vista || b == TabelasRevisao.Chamadas && VistaDaChamada(p, i) == vista)))
        {
            var d = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var c in TabelasRevisao.Caminhos(TabelasRevisao.Original(p, id)!)) d[c] = TabelasRevisao.TextoEfetivo(p, id, c) ?? "";
            d["situacao"] = TabelasRevisao.SituacaoDeItem(TabelasRevisao.SituacaoEfetiva(p, id)) ?? "";
            linhas[id] = d;
        }
        return linhas;
    }

    /// <summary>Os números das chamadas que aparecem nesta vista (as ocultas ficam de fora).</summary>
    public static IReadOnlyList<int> ChamadasDaVista(Projeto p, string vista) =>
        TabelasRevisao.Ids(p)
            .Select(i => (Id: i, Ok: TabelasRevisao.TentarLer(i, out var b, out var n) && b == TabelasRevisao.Chamadas, N: n))
            .Where(x => x.Ok && VistaDaChamada(p, x.Id) == vista && TextosRevisados.CampoVisivel(p, x.Id, ""))
            .Select(x => x.N).Order().ToList();

    /// <summary>A faixa da janela (o desenho não tem situação): onde os índices são julgados.</summary>
    public static string TextoDaFaixa(IReadOnlyList<int> chamadas)
    {
        const string inicio = "O desenho não tem situação; ";
        if (chamadas.Count == 0) return inicio + "esta vista ainda não tem chamadas.";
        static string N(int n) => n.ToString(CultureInfo.InvariantCulture);
        if (chamadas.Count == 1) return inicio + "os índices são julgados na chamada " + N(chamadas[0]) + ".";
        var seguidas = chamadas.Zip(chamadas.Skip(1)).All(par => par.Second == par.First + 1);
        var lista = seguidas ? N(chamadas[0]) + " a " + N(chamadas[^1])
            : string.Join(", ", chamadas.Take(chamadas.Count - 1).Select(N)) + " e " + N(chamadas[^1]);
        return inicio + "os índices são julgados nas chamadas " + lista + ".";
    }

    /// <summary>Os comandos que a resposta da IA propõe para a vista, sem aplicar: textos que mudaram (só caminhos que já existem; texto vazio,
    /// situação e justificativa ficam de fora; o que o usuário editou durante a espera não é sobrescrito) e as chamadas novas desta vista,
    /// numeradas depois das existentes. Resposta inválida ou vazia: null (nenhuma versão). Lista vazia: a IA manteve tudo.</summary>
    /// <param name="p">O projeto agora (depois da espera).</param>
    /// <param name="linhas">O que foi enviado à IA (<see cref="LinhasDaVista"/> antes da espera).</param>
    public static IReadOnlyList<Comando>? ComandosDaResposta(string saida, Projeto p, IReadOnlyDictionary<string, Dictionary<string, string>> linhas, string vista)
    {
        ArgumentNullException.ThrowIfNull(p);
        if (string.IsNullOrWhiteSpace(saida) || IaRecalculoIndices.Ler(saida, linhas.Keys.ToList()) is not { } novas) return null;
        var comandos = new List<Comando>();
        foreach (var (id, campos) in novas)
        {
            if (!linhas.TryGetValue(id, out var antes)) continue;
            foreach (var (caminho, texto) in campos)
            {
                if (caminho is "situacao" or "justificativa" || !antes.ContainsKey(caminho) || texto.Trim().Length == 0) continue;
                if (TextoEditado.Normalizar(texto) == TextoEditado.Normalizar(antes[caminho])) continue;
                if ((TabelasRevisao.TextoEfetivo(p, id, caminho) ?? "") != antes[caminho]) continue; // editado durante a espera
                comandos.Add(new DefinirCampo(id, caminho, texto));
            }
        }
        var chamadas = IaRecalculoIndices.LerNovasChamadas(saida, linhas.Keys.ToList(), vista).Where(c => c.Vista == vista).ToList();
        if (chamadas.Count > 0 && TabelasRevisao.ProximaChamada(p) is { } primeira && TabelasRevisao.TentarLer(primeira, out _, out var n))
            for (var k = 0; k < chamadas.Count; k++)
            {
                var c = chamadas[k];
                comandos.Add(new AcrescentarChamada(TabelasRevisao.Id(TabelasRevisao.Chamadas, n + k), c.Ancora, c.Titulo, c.Texto, c.Situacao, c.Vista));
            }
        return comandos;
    }

    /// <summary>O Lote que o ✓ aplica (um Desfazer), sobre o projeto de agora: as chamadas novas são renumeradas a partir da próxima livre
    /// (outra pode ter entrado depois da proposta).</summary>
    public static Lote Lote(VersaoDoDiagrama versao, Projeto p, string vista)
    {
        ArgumentNullException.ThrowIfNull(versao);
        ArgumentNullException.ThrowIfNull(p);
        if (versao.Original) throw new InvalidOperationException("A versão original não tem o que aplicar.");
        var proxima = TabelasRevisao.ProximaChamada(p) is { } id && TabelasRevisao.TentarLer(id, out _, out var n) ? n : 0;
        var comandos = new List<Comando>();
        foreach (var c in versao.Comandos)
            comandos.Add(c is AcrescentarChamada a && proxima > 0 ? a with { Item = TabelasRevisao.Id(TabelasRevisao.Chamadas, proxima++) } : c);
        return new Lote(TabelasRevisao.Id(vista, 1), comandos, "Desenho remodelado pela IA (" + versao.Nome + ")");
    }
}
