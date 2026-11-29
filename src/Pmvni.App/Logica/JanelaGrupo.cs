using Pmvni.Revisao;

namespace Pmvni.App;

/// <summary>O que a janela do grupo faz ao fechar com edições não validadas (decisão de 28/11/2026).</summary>
public enum RespostaFechamento { Validar, Descartar, Voltar }

/// <summary>As edições digitadas na janela do grupo e ainda não validadas no ✓. Digitar não aplica nada ao relatório: o texto fica aqui
/// até o ✓ (ou Enter), o Esc ou o fechamento da janela. Um texto igual ao gravado (depois de normalizado) não conta como pendente.</summary>
public sealed class EdicoesPendentes
{
    readonly List<(string Campo, string Texto)> pendentes = [];
    /// <summary>Campos cujo número não se lê agora (caixa vazia ou com letras): contam como não validados, mas não têm texto a aplicar.</summary>
    readonly HashSet<string> ilegiveis = new(StringComparer.Ordinal);

    public int Quantidade => pendentes.Count;

    public void Digitado(string campo, string texto, string gravado)
    {
        ilegiveis.Remove(campo);
        var i = pendentes.FindIndex(p => p.Campo == campo);
        if (TextoEditado.Normalizar(texto) == TextoEditado.Normalizar(gravado))
        {
            if (i >= 0) pendentes.RemoveAt(i);
            return;
        }
        if (i >= 0) pendentes[i] = (campo, texto);
        else pendentes.Add((campo, texto));
    }

    /// <summary>Um número da linha de <paramref name="campo"/> deixou de se ler: a linha continua não validada, e o texto pendente de
    /// antes (que não é o que a caixa mostra) deixa de existir — nada velho é aplicado.</summary>
    public void Ilegivel(string campo)
    {
        ilegiveis.Add(campo);
        var i = pendentes.FindIndex(p => p.Campo == campo);
        if (i >= 0) pendentes[i] = (campo, "");
        else pendentes.Add((campo, ""));
    }

    public bool EhIlegivel(string campo) => ilegiveis.Contains(campo);

    public IReadOnlyList<string> Ilegiveis() => pendentes.Where(p => ilegiveis.Contains(p.Campo)).Select(p => p.Campo).ToList();

    public bool Pendente(string campo) => pendentes.Exists(p => p.Campo == campo);

    /// <summary>O texto a aplicar; null sem pendência ou com número ilegível.</summary>
    public string? Texto(string campo) => ilegiveis.Contains(campo) ? null : pendentes.Find(p => p.Campo == campo).Texto;

    /// <summary>As pendências que têm texto a aplicar, na ordem em que começaram a ser digitadas (as ilegíveis ficam de fora).</summary>
    public IReadOnlyList<(string Campo, string Texto)> Todas() => pendentes.Where(p => !ilegiveis.Contains(p.Campo)).ToList();

    public void Validado(string campo)
    {
        ilegiveis.Remove(campo);
        pendentes.RemoveAll(p => p.Campo == campo);
    }

    public void Limpar()
    {
        ilegiveis.Clear();
        pendentes.Clear();
    }
}

/// <summary>Os textos "como preencher" que ficam embaixo de cada caixa da janela do grupo (docs/esbocos-janela).</summary>
public static class OrientacaoDosCampos
{
    static readonly Dictionary<string, string> Textos = new(StringComparer.Ordinal)
    {
        ["titulo"] = "Assunto do item em poucas palavras, sem ponto final. Ex.: “Escada: largura e degraus”.",
        ["verificacao"] = "O que foi conferido no projeto: medidas encontradas, mínimo exigido e a conta. Cite os números como estão nas pranchas.",
        ["providencia"] = "O que o requerente deve corrigir ou apresentar. Se não houver nada, comece com “Nenhuma correção”.",
        ["base_legal"] = "Lei, artigo e parágrafo que fundamentam a exigência. Ex.: “Código de Obras (LC nº 70/1990), art. 95”.",
        ["referencia"] = "Prancha e vista onde está a informação, e a figura do relatório. Ex.: “ARQ 02/03, corte BB. Figura 4”.",
        [Pmvni.Revisao.ObsAConferir.Campo] = "O que a montagem automática não confirmou. Sai ao fim da verificação como “Obs.: resultado a conferir pelo analista”; desmarque, ou use “Marcar como conferido”, depois de conferir.",
        ["prancha"] = "Escolha no menu a prancha de onde a figura foi recortada.",
        ["fonte"] = "De onde veio a imagem.",
        ["texto"] = "O que o leitor deve olhar na figura.",
    };

    /// <summary>Os textos de uma linha da tabela de índices (docs/esbocos-janela/2-indice.png): "texto" ali é o texto da situação, não a
    /// nota de uma figura. As caixas de texto (sem menus) do cálculo, do valor e do limite valem quando a conta não se lê.</summary>
    static readonly Dictionary<string, string> DoIndice = new(StringComparer.Ordinal)
    {
        ["nome"] = "Nome do índice como sai na tabela.",
        ["descricao"] = "O que o índice mede, em uma linha curta.",
        ["texto"] = "O que falta ou deve ser corrigido, com o número do item da análise entre parênteses.",
        ["calculo"] = "A conta como está no quadro de áreas. Ex.: “126,40 ÷ 360,00 × 100 = 35,1%”.",
        ["projeto"] = "Valor declarado pelo projeto, com a unidade. Ex.: “35,1%”.",
        ["limite"] = "Limite da zona (PDM, Anexo VI). Ex.: “≥ 10%” ou “≤ 60%”.",
    };

    /// <summary>Os textos de uma chamada do diagrama (docs/esbocos-janela/4-chamada.png).</summary>
    static readonly Dictionary<string, string> DaChamada = new(StringComparer.Ordinal)
    {
        ["titulo"] = "Nome do índice como na tabela de índices.",
        ["texto"] = "Resumo do índice em uma linha: o valor encontrado e o que falta, com o item entre parênteses.",
    };

    /// <summary>As orientações das linhas com caixas de número e menus (<c>LinhaDeConta</c>) da janela do índice.</summary>
    static readonly Dictionary<string, string> DasContas = new(StringComparer.Ordinal)
    {
        ["calculo"] = "Digite os números como estão no quadro de áreas e escolha o operador no menu. O resultado e a linha do relatório se refazem sozinhos.",
        ["projeto"] = "Valor declarado pelo projeto. Se difere do cálculo, o menu do resultado permite aceitar mesmo assim, com o motivo na caixa.",
        ["limite"] = "Escolha a comparação no menu e digite o limite da zona (PDM, Anexo VI). O menu do resultado permite mudar o veredito.",
    };

    /// <summary>As orientações da janela do ambiente (docs/esbocos-janela/3-ambiente.png): nome, ambientes iguais e piso, cada vão, o
    /// mínimo (piso ÷ fração), o resultado e a base do mínimo.</summary>
    static readonly Dictionary<string, string> DasPartesDoAmbiente = new(StringComparer.Ordinal)
    {
        ["nome"] = "Nome dos ambientes como no projeto. Ambientes iguais ficam numa linha só.",
        ["iguais"] = "Quantos ambientes iguais há e a área do piso de um deles, em m².",
        ["vao"] = "Largura × altura do quadro de esquadrias, em metros. Escolha janela ou porta no menu e descreva a abertura.",
        ["minimo"] = "Área do piso dividida pela fração da tabela (5 para quartos e salas, 8 para banheiros).",
        ["resultado"] = "Soma automática das esquadrias marcadas. O menu do resultado permite aceitar mesmo que não atenda.",
        ["base"] = "Lei e artigo da fração usada no mínimo.",
        ["sem_area"] = "Por que o vão está sem área. Ex.: “VÃO LIVRE NÃO COTADO”. Sai em destaque no relatório.",
    };

    /// <summary>As orientações da janela da capa (docs/esbocos-janela/7-capa.png): os campos e as partes de cada quadro.</summary>
    static readonly Dictionary<string, string> DaCapaTextos = new(StringComparer.Ordinal)
    {
        ["tipo-e-data"] = "Escolha no menu se é análise ou reanálise, e a data do relatório no calendário.",
        ["processo"] = "Número e ano do processo, no formato 00000/0000.",
        ["requerente"] = "Nome completo como no requerimento, em maiúsculas.",
        ["protocolo"] = "Data do protocolo do processo. Se não estiver nos autos, deixe o aviso.",
        ["quadro"] = "Escolha a cor no menu: verde quando confere, amarelo quando há algo a conferir. O título fica em maiúsculas.",
        ["destaque"] = "A informação principal do quadro, em uma linha.",
        ["apoio"] = "Complemento curto: de onde veio a informação e o que falta conferir.",
        ["pontos_confirmar"] = "Assuntos que dependem de documento ou visita, separados por •. Desmarque se não houver.",
    };

    /// <summary>Os textos do desenho da situação do lote e da volumetria (docs/esbocos-janela/8-situacao.png e 9-volumetria.png), pelo
    /// começo do caminho.</summary>
    static readonly (string Prefixo, string Texto)[] DoDesenho =
    [
        ("via", "Nome da via, como na matrícula ou no BCI."),
        ("testada", "Medida do lote com a unidade, como na matrícula. Ex.: “Testada (12,00 m)”."),
        ("profundidade", "Medida do lote com a unidade, como na matrícula. Ex.: “Profundidade (40,00 m)”."),
        ("permeavel/", "Rótulo da área permeável: o título e os percentuais do projeto e do cálculo."),
        ("edificacao/", "O que escrever sobre a edificação no desenho, em uma ou duas linhas."),
        ("frente", "Afastamento mostrado no desenho, com a unidade. Os valores vêm dos índices."),
        ("fundos", "Afastamento mostrado no desenho, com a unidade. Os valores vêm dos índices."),
        ("lateral/", "Afastamento mostrado no desenho, com a unidade. Os valores vêm dos índices."),
        ("beiral", "Beiral mostrado no desenho, com a unidade."),
        ("altura_esquerda/", "Corte e referência de nível mostrados à esquerda."),
        ("altura_direita/", "Corte e altura mostrados à direita."),
        ("pavimentos", "Número de pavimentos do desenho, de 1 a 6."),
        ("telhado", "Escreva “duas águas” ou “sem”."),
        ("destaque", "Frase curta que sai em vermelho embaixo do desenho, ou “nenhum”."),
        ("nota", "De onde partem as cotas e o que o desenho não mostra."),
    ];

    public const string Padrao = "Escreva como deve sair no relatório.";

    /// <summary>A orientação de um campo ou parte da janela da capa: tipo-e-data, processo, requerente, protocolo, quadro, destaque, apoio
    /// ou pontos_confirmar.</summary>
    public static string DaCapa(string parte) => DaCapaTextos.GetValueOrDefault(parte, Padrao);

    /// <summary>A orientação de uma parte da janela do ambiente: nome, iguais, vao, minimo, resultado ou base.</summary>
    public static string DoAmbiente(string parte) => DasPartesDoAmbiente.GetValueOrDefault(parte, Padrao);

    /// <summary>A orientação de uma linha de conta (cálculo, no projeto, limite) da janela do índice.</summary>
    public static string DaConta(string campo) => DasContas.GetValueOrDefault(campo, Padrao);

    /// <summary>A orientação de <paramref name="campo"/>; <paramref name="grupo"/> é o id do grupo na janela (uma linha de índice tem
    /// textos próprios).</summary>
    public static string Para(string campo, string? grupo = null)
    {
        if (grupo is not null && grupo.StartsWith("indices/", StringComparison.Ordinal) && DoIndice.TryGetValue(campo, out var doIndice)) return doIndice;
        if (grupo is not null && grupo.StartsWith("chamadas/", StringComparison.Ordinal) && DaChamada.TryGetValue(campo, out var daChamada)) return daChamada;
        if (grupo == TabelasRevisao.ProtocoloCapa) return DaCapa(campo);
        if (grupo is not null && (grupo.StartsWith(TabelasRevisao.Planta + "/", StringComparison.Ordinal) || grupo.StartsWith(TabelasRevisao.Volumetria + "/", StringComparison.Ordinal)))
            foreach (var (prefixo, texto) in DoDesenho)
                if (campo.StartsWith(prefixo, StringComparison.Ordinal)) return texto;
        if (grupo is not null && grupo.StartsWith("ambientes/", StringComparison.Ordinal))
        {
            if (campo == "nome") return DoAmbiente("nome");
            if (campo == "detalhes/0") return DoAmbiente("iguais");
            if (campo.StartsWith("minimo/", StringComparison.Ordinal)) return DoAmbiente("base");
            if (campo.StartsWith("vaos/", StringComparison.Ordinal) && campo.EndsWith("/sem_area", StringComparison.Ordinal)) return DoAmbiente("sem_area");
        }
        if (campo.StartsWith("marcacao/", StringComparison.Ordinal))
            return campo.EndsWith("/elemento", StringComparison.Ordinal)
                ? "Título da nota: o elemento e o problema, em uma linha."
                : "Texto da nota: o que corrigir ou apresentar, com o item da análise entre parênteses.";
        return Textos.GetValueOrDefault(campo, Padrao);
    }

    /// <summary>O estado das edições no rodapé da janela.</summary>
    public static string RotuloDoRodape(int pendentes) => pendentes switch
    {
        <= 0 => "Sem edições pendentes",
        1 => "1 edição não validada",
        _ => pendentes + " edições não validadas",
    };
}
