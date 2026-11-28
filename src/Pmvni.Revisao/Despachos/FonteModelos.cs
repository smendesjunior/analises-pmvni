namespace Pmvni.Revisao;

/// <summary>Onde o editor lê os modelos de despacho (Tarefa 22): <see cref="Registro"/> é o <c>TEMPLATES_OFICIAIS.json</c>, cujos caminhos
/// partem de <see cref="Raiz"/>; <see cref="PastaTextos"/> tem os textos de referência (<c>modelo-despacho-*.md</c>); <see cref="Origem"/> diz,
/// em português, de onde vieram (aparece em Ajustes).</summary>
public sealed record FonteModelos(string Registro, string Raiz, string PastaTextos, string Origem)
{
    /// <summary>A fonte existe neste computador: o registro e a pasta dos textos estão lá (o conteúdo é conferido por <see cref="RegistroModelos"/>).</summary>
    public bool Existe => File.Exists(Registro) && Directory.Exists(PastaTextos);
}

/// <summary>A fonte dos modelos de despacho (Tarefa 22): o despacho é emitido pelo editor, e os modelos oficiais (DOCX, registro e textos) são
/// dados do kit, lidos sempre da pasta do kit: o registro <c>02 - MODELOS DE DOCUMENTOS\TEMPLATES_OFICIAIS.json</c> e os textos de
/// <c>02 - MODELOS DE DOCUMENTOS\DESPACHO\REFERENCIAS</c>. Auditoria 2026-11-28: saíram as reservas do kit antigo (o <c>references\despacho</c>
/// do plugin analise, dentro do kit ou instalado no Codex, e as referências do antigo plugin despacho), que o kit atual não tem. Só lê.</summary>
public static class FontesModelos
{
    /// <summary>Só o retrato do kit do roteiro (<c>Roteiro.RetratoDoKit</c>) ainda cita: o editor não lê mais desta pasta (auditoria 2026-11-28).</summary>
    public const string PastaNoAnalise = "skills/analise/references/despacho";

    /// <summary>Só o retrato do kit do roteiro (<c>Roteiro.RetratoDoKit</c>) ainda cita: o editor não lê mais desta pasta (auditoria 2026-11-28).</summary>
    public const string AnaliseNoKit = "01 - PLUGINS/plugins/analise";

    public const string NomeRegistro = "TEMPLATES_OFICIAIS.json";
    public const string ReferenciasDoKit = "02 - MODELOS DE DOCUMENTOS/DESPACHO/REFERENCIAS";

    /// <summary>O que fazer quando nenhuma fonte foi achada (fim da mensagem de <see cref="NaoEncontrados"/>).</summary>
    public const string AtualizeOKit =
        "Atualize o kit PMVNI (rode o INSTALAR_KIT_PMVNI.cmd com a opção atualizar) ou escolha a pasta do kit em Ajustes, e abra o Novo despacho de novo.";

    /// <summary>Nenhuma fonte foi achada: o tipo fica indisponível e nada é pedido à IA no lugar do modelo. Diz onde a pasta do kit foi
    /// procurada (<paramref name="raizKit"/>; null = não informada) e, com a pasta lá, o que falta nela.</summary>
    public static string NaoEncontrados(string? raizKit)
    {
        var kit = string.IsNullOrWhiteSpace(raizKit) ? "a pasta do kit não foi informada"
            : Directory.Exists(raizKit) ? "a pasta do kit (" + raizKit + ") não tem os modelos de despacho (" + Local(RegistroModelos.CaminhoRegistro)
                + " e a pasta " + Local(ReferenciasDoKit) + ")"
            : "a pasta do kit não foi encontrada em " + raizKit;
        return "Os modelos de despacho não foram encontrados: " + kit + ". " + AtualizeOKit;
    }

    static string Local(string relativo) => relativo.Replace('/', Path.DirectorySeparatorChar);

    /// <summary>A fonte da pasta do kit: o registro <c>02 - MODELOS DE DOCUMENTOS</c> (caminhos a partir da raiz do kit) e os textos de
    /// <see cref="ReferenciasDoKit"/>.</summary>
    public static FonteModelos DoKitAtual(string raizKit)
    {
        ArgumentNullException.ThrowIfNull(raizKit);
        return new(Path.Combine(raizKit, Local(RegistroModelos.CaminhoRegistro)), raizKit, Path.Combine(raizKit, Local(ReferenciasDoKit)),
            "pasta do kit, 02 - MODELOS DE DOCUMENTOS (" + raizKit + ")");
    }

    /// <summary>As fontes de uma pasta do kit: só <see cref="DoKitAtual"/>, em lista (a forma que <see cref="RegistroModelos"/> recebe).</summary>
    public static IReadOnlyList<FonteModelos> DaPastaDoKit(string raizKit) => [DoKitAtual(raizKit)];

    /// <summary>A primeira fonte que existe (<see cref="FonteModelos.Existe"/>); null se nenhuma.</summary>
    public static FonteModelos? Escolher(IEnumerable<FonteModelos> candidatas)
    {
        ArgumentNullException.ThrowIfNull(candidatas);
        return candidatas.FirstOrDefault(f => f.Existe);
    }
}
