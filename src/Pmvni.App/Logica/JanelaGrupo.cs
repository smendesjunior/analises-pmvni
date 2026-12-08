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

    // ---------- pendências guardadas por grupo (6.1.0) ----------

    /// <summary>As pendências de grupos que saíram da janela sem passar pela pergunta (Desfazer, Refazer, a seleção que sumiu): ficam
    /// guardadas e voltam quando o grupo entra de novo na janela. Nada é descartado em silêncio.</summary>
    readonly Dictionary<string, List<(string Campo, string Texto)>> guardadas = new(StringComparer.Ordinal);

    /// <summary>Guarda as pendências com texto do grupo <paramref name="grupo"/> e limpa a lista; devolve quantas foram guardadas (as
    /// ilegíveis não têm texto a guardar e saem).</summary>
    public int Guardar(string grupo)
    {
        var comTexto = Todas().ToList();
        if (comTexto.Count > 0) guardadas[grupo] = comTexto;
        else guardadas.Remove(grupo);
        Limpar();
        return comTexto.Count;
    }

    /// <summary>Quantas pendências estão guardadas para o grupo.</summary>
    public int Guardadas(string grupo) => guardadas.TryGetValue(grupo, out var g) ? g.Count : 0;

    /// <summary>Devolve às pendências o que estava guardado para o grupo (comparando com o texto gravado de agora: o que já é igual ao
    /// gravado não volta); devolve quantas voltaram.</summary>
    public int Retomar(string grupo, Func<string, string> gravado)
    {
        if (!guardadas.Remove(grupo, out var lista)) return 0;
        var voltaram = 0;
        foreach (var (campo, texto) in lista)
        {
            Digitado(campo, texto, gravado(campo));
            if (Pendente(campo)) voltaram++;
        }
        return voltaram;
    }

    /// <summary>Esquece o que estava guardado (o relatório fechou).</summary>
    public void EsquecerGuardadas() => guardadas.Clear();
}

/// <summary>O que o ✓ faz com a pendência depois de a edição passar pela fila (6.1.0). Antes, "sem erro registrado" valia como
/// sucesso: quando a fila saía cedo (outra operação em andamento, nenhum relatório aberto, exceção engolida) a pendência era limpa e a
/// remontagem devolvia o texto gravado — o usuário via a digitação sumir.</summary>
public enum DesfechoDaValidacao
{
    /// <summary>A edição entrou (ou já era igual ao gravado): a pendência sai.</summary>
    Aplicada,
    /// <summary>A conferência recusou e o aviso já está na tela: a pendência fica, sem outro aviso.</summary>
    RecusadaComAviso,
    /// <summary>Nada entrou e nenhum aviso foi dado: a pendência fica e a janela avisa.</summary>
    NaoAplicadaSemAviso,
}

public static class ValidacaoDaJanela
{
    /// <summary>Decide pelo resultado da rota de edição: <paramref name="aplicou"/> é o que a fila devolveu (true = o comando correu até
    /// o fim sem recusa); <paramref name="houveErro"/>, se algum erro ficou registrado.</summary>
    public static DesfechoDaValidacao Decidir(bool aplicou, bool houveErro) =>
        aplicou && !houveErro ? DesfechoDaValidacao.Aplicada
        : houveErro ? DesfechoDaValidacao.RecusadaComAviso
        : DesfechoDaValidacao.NaoAplicadaSemAviso;

    /// <summary>A pendência sai só quando a edição entrou.</summary>
    public static bool LimparPendencia(DesfechoDaValidacao d) => d == DesfechoDaValidacao.Aplicada;

    public const string TituloDoAviso = "Edição ainda não aplicada";
    public const string AvisoSemAplicar = "O texto continua na caixa, marcado como não validado. Tente o ✓ de novo em seguida.";

    /// <summary>O aviso de uma validação que não entrou: o motivo conhecido (outra operação em andamento, relatório somente leitura) ou o
    /// genérico.</summary>
    public static string Aviso(string? motivo) => string.IsNullOrWhiteSpace(motivo) ? AvisoSemAplicar : motivo.TrimEnd('.') + ". " + AvisoSemAplicar;
}

/// <summary>Para onde a janela rola depois de montar o conteúdo (6.1.0): ao abrir ou ao trocar de grupo, para o topo (antes abria rolada
/// no fim, na posição deixada pelo grupo anterior); ao remontar o mesmo grupo depois de um ✓, fica onde estava.</summary>
public static class RolagemDaJanela
{
    public static bool VoltarAoTopo(string? grupoAntes, string? grupoDepois, bool abrindo) =>
        abrindo || grupoDepois is null || !string.Equals(grupoAntes, grupoDepois, StringComparison.Ordinal);

    /// <summary>O primeiro campo ganha o foco só quando a janela abre ou troca de grupo sem um campo pedido.</summary>
    public static bool FocarPrimeiroCampo(bool voltouAoTopo, string? campoPedido) => voltouAoTopo && campoPedido is null;
}

/// <summary>A ordem lógica dos campos da primeira seção do relatório (6.1.0, pedido do usuário): na capa, a identificação do processo e do
/// requerente (processo, requerente, protocolo, tipo e data); na localização, a ficha "Dados do imóvel" por grupo: identificação do
/// imóvel e inscrição, zona, áreas, e depois os demais grupos na ordem em que vêm do QGIS.</summary>
public static class FichaDoImovel
{
    public const string Titulo = "Dados do imóvel";
    public const string TituloDaIdentificacaoDaCapa = "Identificação do processo e do requerente";
    public const string LinhaTipoEData = "tipo-e-data";

    /// <summary>A ordem das linhas da seção Identificação da janela da capa.</summary>
    public static IReadOnlyList<string> OrdemDaCapa { get; } = ["processo", "requerente", "protocolo", LinhaTipoEData];

    /// <summary>Os grupos da ficha na ordem da janela: identificação, zona, áreas; o resto como veio, sem repetir.</summary>
    public static IReadOnlyList<string> OrdemDosGrupos(IEnumerable<string> grupos)
    {
        var lista = grupos.Select(g => g ?? "").Distinct(StringComparer.Ordinal).ToList();
        static int Prioridade(string g)
        {
            var n = g.ToUpperInvariant();
            if (n.Contains("IDENTIFICA", StringComparison.Ordinal) || n.Contains("INSCRI", StringComparison.Ordinal)) return 0;
            if (n.Contains("ZONA", StringComparison.Ordinal) || n.Contains("ZONEAMENTO", StringComparison.Ordinal)) return 1;
            if (n.Contains("ÁREA", StringComparison.Ordinal) || n.Contains("AREA", StringComparison.Ordinal)) return 2;
            return 3;
        }
        return lista.Select((g, i) => (g, i)).OrderBy(x => Prioridade(x.g)).ThenBy(x => x.i).Select(x => x.g).ToList();
    }

    public const string OrientacaoDoValor = "Valor como sai na ficha da seção. Veio da base municipal (QGIS) ou das peças do processo; corrija só com documento à vista. Desmarque para tirar a linha da tabela.";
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
        if (grupo == TabelasRevisao.ProtocoloCapa) return DaCapa(campo);
        if (grupo == MapaDoRelatorio.Linha && MapaDoRelatorio.IndiceDoValor(campo) is not null) return FichaDoImovel.OrientacaoDoValor;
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
