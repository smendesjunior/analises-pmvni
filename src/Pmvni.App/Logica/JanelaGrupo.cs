using Pmvni.Revisao;

namespace Pmvni.App;

/// <summary>O que a janela do grupo faz ao fechar com edições não validadas (decisão de 28/11/2026).</summary>
public enum RespostaFechamento { Validar, Descartar, Voltar }

/// <summary>Conteúdo literal de uma linha numérica incompleta. Não é um valor aplicável ao relatório.</summary>
public sealed record DigitacaoNumerica(string Primeira, string? Segunda = null,
    OperadorConta? Operador = null, SentidoDoLimite? Sentido = null);

/// <summary>As edições digitadas na janela do grupo e ainda não validadas no ✓. Digitar não aplica nada ao relatório: o texto fica aqui
/// até o ✓ (ou Enter), o Esc ou o fechamento da janela. Um texto igual ao gravado (depois de normalizado) não conta como pendente.</summary>
public sealed class EdicoesPendentes
{
    readonly List<(string Campo, string Texto)> pendentes = [];
    /// <summary>Campos cujo número não se lê agora (caixa vazia ou com letras): contam como não validados, mas não têm texto a aplicar.</summary>
    readonly Dictionary<string, DigitacaoNumerica> ilegiveis = new(StringComparer.Ordinal);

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
    public void Ilegivel(string campo, DigitacaoNumerica? digitacao = null)
    {
        ilegiveis[campo] = digitacao ?? new("");
        var i = pendentes.FindIndex(p => p.Campo == campo);
        if (i >= 0) pendentes[i] = (campo, "");
        else pendentes.Add((campo, ""));
    }

    public bool EhIlegivel(string campo) => ilegiveis.ContainsKey(campo);

    public DigitacaoNumerica? Digitacao(string campo) => ilegiveis.GetValueOrDefault(campo);

    public IReadOnlyList<string> Ilegiveis() => pendentes.Where(p => EhIlegivel(p.Campo)).Select(p => p.Campo).ToList();

    public bool Pendente(string campo) => pendentes.Exists(p => p.Campo == campo);

    /// <summary>O texto a aplicar; null sem pendência ou com número ilegível.</summary>
    public string? Texto(string campo) => EhIlegivel(campo) ? null : pendentes.Find(p => p.Campo == campo).Texto;

    /// <summary>As pendências que têm texto a aplicar, na ordem em que começaram a ser digitadas (as ilegíveis ficam de fora).</summary>
    public IReadOnlyList<(string Campo, string Texto)> Todas() => pendentes.Where(p => !EhIlegivel(p.Campo)).ToList();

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
    sealed record Grupo(List<(string Campo, string Texto)> Campos, Dictionary<string, DigitacaoNumerica> Invalidos);
    readonly Dictionary<(string Id, int? Criacao), Grupo> guardadas = [];

    /// <summary>Guarda também a digitação incompleta. A criação distingue dois ambientes na mesma posição após Desfazer.</summary>
    public int Guardar(string grupo, int? criacao = null)
    {
        var total = Quantidade;
        if (total > 0) guardadas[(grupo, criacao)] = new([.. pendentes], new(ilegiveis, StringComparer.Ordinal));
        Limpar();
        return total;
    }

    /// <summary>Quantas pendências estão guardadas para o grupo.</summary>
    public int Guardadas(string grupo, int? criacao = null) => guardadas.TryGetValue((grupo, criacao), out var g) ? g.Campos.Count : 0;

    /// <summary>Um mapa novo pode trocar as posições da ficha ou as inscrições da tabela, inclusive com o rascunho em outro grupo.</summary>
    public void ConferirPendenciasDoMapa(Projeto atual, Projeto candidato, string? grupoAtivo)
    {
        List<(string Campo, string Texto)>? DoGrupo(string id) => grupoAtivo == id ? pendentes : guardadas.GetValueOrDefault((id, null))?.Campos;
        if (DoGrupo(MapaDoRelatorio.Linha) is { Count: > 0 } ficha)
            MapaDoRelatorio.ConferirPendencias(atual, candidato, ficha.Where(t => MapaDoRelatorio.IndiceDoValor(t.Campo) is not null).Select(t => t.Campo).ToArray());
        if (DoGrupo(EdificacoesDoRelatorio.Linha) is { Count: > 0 } edificacoes)
            EdificacoesDoRelatorio.ConferirPendencias(atual, candidato, edificacoes.Select(t => t.Campo).ToArray());
    }

    public RegistroHistorico? AplicarHistorico(SessaoRevisao revisao, string? grupoAtivo, bool refazer)
    {
        if ((Quantidade > 0 || guardadas.Count > 0) && revisao.TestarHistorico(refazer) is { } candidato)
            ConferirPendenciasDoMapa(revisao.Projeto, candidato, grupoAtivo);
        return refazer ? revisao.Refazer() : revisao.Desfazer();
    }

    /// <summary>Grupos fora da janela com edições que só existem na memória desta sessão.</summary>
    public IReadOnlyList<string> GruposGuardados => guardadas.Keys.Select(g => g.Id).ToArray();

    public string? AvisoDeGravacao(Func<string, string> nome)
    {
        if (guardadas.Count == 0) return null;
        var grupos = string.Join(", ", GruposGuardados.Select(nome));
        return $"Há edições sem validar em {grupos}. Elas continuam nesta sessão e ficam fora do arquivo e do PDF. " +
            "Para conferi-las, volte e selecione o grupo. Se a criação foi desfeita, use Refazer enquanto a ação estiver disponível.";
    }

    /// <summary>Devolve às pendências o que estava guardado para o grupo (comparando com o texto gravado de agora: o que já é igual ao
    /// gravado não volta); devolve quantas voltaram.</summary>
    public int Retomar(string grupo, Func<string, string> gravado, int? criacao = null)
    {
        if (!guardadas.Remove((grupo, criacao), out var lista)) return 0;
        var voltaram = 0;
        foreach (var (campo, texto) in lista.Campos)
        {
            if (lista.Invalidos.TryGetValue(campo, out var literal)) Ilegivel(campo, literal);
            else Digitado(campo, texto, gravado(campo));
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
        ["titulo"] = "Indicar o assunto em poucas palavras, sem ponto final. Exemplo: “Largura da escada”.",
        ["verificacao"] = "Descrever o que foi conferido. Indicar as medidas das pranchas, o mínimo exigido e a conta.",
        ["providencia"] = "Indicar o que corrigir ou apresentar. Começar cada ação com um verbo no infinitivo. Exemplo: “Cotar a largura da escada”. Se estiver tudo certo, usar “Nenhuma correção”.",
        ["base_legal"] = "Indicar a lei, o artigo e o parágrafo que justificam a exigência.",
        ["referencia"] = "Indicar a prancha, a vista e a figura onde conferir a informação.",
        ["prancha"] = "Escolher a prancha de origem da figura.",
        ["fonte"] = "Indicar a origem da imagem.",
        ["texto"] = "Indicar o que observar na figura.",
    };

    /// <summary>Os textos de uma linha da tabela de índices (docs/esbocos-janela/2-indice.png): "texto" ali é o texto da situação, não a
    /// nota de uma figura. As caixas de texto (sem menus) do cálculo, do valor e do limite valem quando a conta não se lê.</summary>
    static readonly Dictionary<string, string> DoIndice = new(StringComparer.Ordinal)
    {
        ["nome"] = "Indicar o nome do índice como deve aparecer na tabela.",
        ["descricao"] = "Explicar em uma frase o que o índice mede.",
        ["texto"] = "Indicar o que corrigir e citar o número do item entre parênteses.",
        ["calculo"] = "Mostrar a conta do quadro de áreas. Exemplo: “126,40 ÷ 360,00 × 100 = 35,1%”.",
        ["projeto"] = "Informar o valor do projeto com a unidade. Exemplo: “35,1%”.",
        ["limite"] = "Indicar o limite da zona segundo o Anexo VI do PDM. Exemplo: “≥ 10%”.",
    };

    /// <summary>As orientações das linhas com caixas de número e menus (<c>LinhaDeConta</c>) da janela do índice.</summary>
    static readonly Dictionary<string, string> DasContas = new(StringComparer.Ordinal)
    {
        ["calculo"] = "Digitar os números do quadro de áreas e escolher a operação. O Editor atualiza o resultado.",
        ["projeto"] = "Informar o valor do projeto. Para aceitar uma diferença em relação à conta, escolher a opção no menu do resultado e indicar o motivo.",
        ["limite"] = "Escolher a comparação e informar o limite da zona segundo o Anexo VI do PDM.",
    };

    /// <summary>As orientações da janela do ambiente (docs/esbocos-janela/3-ambiente.png): nome, ambientes iguais e piso, cada vão, o
    /// mínimo (piso ÷ fração), o resultado e a base do mínimo.</summary>
    static readonly Dictionary<string, string> DasPartesDoAmbiente = new(StringComparer.Ordinal)
    {
        ["nome"] = "Indicar o nome usado no projeto. Agrupar os ambientes iguais na mesma linha.",
        ["iguais"] = "Informar quantos ambientes são iguais e a área de piso de um deles, em m².",
        ["vao"] = "Informar a largura e a altura em metros, escolher janela ou porta e descrever a abertura.",
        ["minimo"] = "Dividir a área do piso pelo valor indicado na tabela (5 para quartos e salas, 8 para banheiros).",
        ["resultado"] = "Conferir a soma das áreas das esquadrias marcadas. Para aceitar uma diferença, usar o menu do resultado.",
        ["base"] = "Indicar a lei e o artigo que definem a fração usada no cálculo.",
        ["sem_area"] = "Explicar por que o vão está sem área. Exemplo: “Vão sem cotas”.",
    };

    /// <summary>As orientações da janela da capa (docs/esbocos-janela/7-capa.png): os campos e as partes de cada quadro.</summary>
    static readonly Dictionary<string, string> DaCapaTextos = new(StringComparer.Ordinal)
    {
        ["tipo-e-data"] = "Escolher análise ou reanálise e selecionar a data do relatório no calendário.",
        ["processo"] = "Informar o número e o ano do processo no formato 00000/0000.",
        ["requerente"] = "Informar o nome completo do requerente em maiúsculas, como no requerimento.",
        ["protocolo"] = "Informar a data do protocolo. Manter o aviso se a data faltar nos autos.",
        ["quadro"] = "Escrever o título em maiúsculas.",
        ["destaque"] = "Indicar em uma linha a informação principal do quadro.",
        ["apoio"] = "Indicar a fonte ou o que falta conferir. Pode ficar em branco.",
        ["pontos_confirmar"] = "Listar os assuntos que dependem de documento ou visita, separados por •. Desmarcar se não houver pendências.",
    };

    public const string Padrao = "Escrever o texto como deve aparecer no relatório.";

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
                ? "Indicar o elemento e o problema em uma linha."
                : "Indicar o que corrigir ou apresentar e citar o item entre parênteses.";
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
