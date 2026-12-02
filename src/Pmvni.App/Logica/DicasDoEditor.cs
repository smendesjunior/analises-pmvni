namespace Pmvni.App;

/// <summary>Uma curiosidade da faixa "Você sabia?" do cabeçalho: a lei de onde saiu e o texto mostrado (com o artigo no fim).</summary>
public sealed record DicaDoEditor(string Categoria, string Texto);

/// <summary>Biblioteca da faixa "Você sabia?" (2026-12-02): as 50 curiosidades das normas, 25 do Código de Obras (LC 70/1990,
/// texto compilado de 06/05/2025) e 25 do PDM (Lei 1.382/2020, texto compilado de 16/10/2026), tiradas dos textos do kit e com o
/// artigo para conferir. Sem tipos WinUI: compilado também nos testes.</summary>
public static class DicasDoEditor
{
    public const string CodigoDeObras = "Código de Obras";
    public const string Pdm = "PDM";

    public static IReadOnlyList<DicaDoEditor> Todas { get; } =
    [
        // ---------- Código de Obras (LC 70/1990) ----------
        new(CodigoDeObras, "Casa de madeira de até 80 m², sem estrutura especial, dispensa responsável técnico pelo projeto e pela execução (Código de Obras, art. 1º, p.ú.)."),
        new(CodigoDeObras, "Moradia com menos de 45 m² dispensa projeto e ART: basta a licença com planta de situação, croqui e cortes esquemáticos (Código de Obras, art. 2º)."),
        new(CodigoDeObras, "No projeto de reforma, a lei fixa as cores: amarelo para o que será demolido e vermelho para o que é novo (Código de Obras, art. 10, § 2º)."),
        new(CodigoDeObras, "O alvará vale 1 ano, e a obra só conta como iniciada depois de concluídas as fundações (Código de Obras, art. 14)."),
        new(CodigoDeObras, "A Prefeitura tem 30 dias para analisar o projeto e, aprovado, 5 dias úteis para entregar o alvará (Código de Obras, arts. 15 e 18)."),
        new(CodigoDeObras, "O tapume tem no mínimo 2 m de altura e ocupa no máximo metade do passeio; a outra metade fica livre (Código de Obras, art. 24)."),
        new(CodigoDeObras, "Obra parada há mais de 180 dias obriga a fechar o terreno com muro e portão no alinhamento (Código de Obras, arts. 37 e 38)."),
        new(CodigoDeObras, "Terreno urbano vazio deve ficar limpo, drenado, murado e com calçada; se a Prefeitura fizer, cobra o custo mais 30% (Código de Obras, arts. 32 e 33)."),
        new(CodigoDeObras, "Demolir prédio com mais de 2 pavimentos ou mais de 8 m de altura exige profissional habilitado (Código de Obras, art. 35, § 2º)."),
        new(CodigoDeObras, "O dono tem 30 dias, depois de terminar a obra, para pedir a vistoria do habite-se; se não pedir, leva multa (Código de Obras, arts. 42 e 52, V)."),
        new(CodigoDeObras, "Quem reincide em infração paga a multa em dobro (Código de Obras, art. 55)."),
        new(CodigoDeObras, "Nenhuma janela pode ficar em parede na divisa ou a menos de 1,50 m dela (Código de Obras, art. 88)."),
        new(CodigoDeObras, "Janelas de quartos e salas de unidades diferentes no mesmo terreno ficam a pelo menos 3 m uma da outra (Código de Obras, art. 89)."),
        new(CodigoDeObras, "Nenhum cômodo pode ter profundidade maior que 3 vezes o pé-direito, medida a partir da janela (Código de Obras, art. 93)."),
        new(CodigoDeObras, "As janelas dos dormitórios precisam de venezianas ou outra abertura que renove o ar o tempo todo (Código de Obras, art. 92)."),
        new(CodigoDeObras, "A cada 16 degraus a escada precisa de patamar; o degrau tem no máximo 18 cm de altura e no mínimo 25 cm de piso (Código de Obras, arts. 97 e 98)."),
        new(CodigoDeObras, "A escada interna de uma casa unifamiliar pode ter só 70 cm de largura (Código de Obras, art. 97, § 4º)."),
        new(CodigoDeObras, "Corredor privativo tem 1 m até 5 m de comprimento e ganha 5 cm por metro a mais; acima de 10 m, precisa de luz direta (Código de Obras, art. 95)."),
        new(CodigoDeObras, "A parede em frente à porta do elevador fica a pelo menos 1,50 m dela (Código de Obras, art. 102)."),
        new(CodigoDeObras, "Pela imagem de região turística de montanha, telhado com caimento abaixo de 30% fica atrás de platibanda; cerâmica com 25% pode aparecer (Código de Obras, art. 106)."),
        new(CodigoDeObras, "A marquise fica entre 2,50 m e 4,00 m acima do ponto mais alto do passeio (Código de Obras, art. 110, III)."),
        new(CodigoDeObras, "A fossa séptica fica a pelo menos 5 m das divisas e 15 m de qualquer poço de água, inclusive do vizinho (Código de Obras, art. 117)."),
        new(CodigoDeObras, "Toda moradia precisa de caixa d'água fechada com pelo menos 200 litros por morador (Código de Obras, art. 119)."),
        new(CodigoDeObras, "Casa de um quarto só exige quarto de no mínimo 12 m²; banheiro só com vaso e lavatório pode ter 1,50 m² (Código de Obras, arts. 127 e 128)."),
        new(CodigoDeObras, "Banheiros, cozinhas, áreas de serviço e varandas são obrigados a ter ralo (Código de Obras, art. 118)."),

        // ---------- PDM (Lei 1.382/2020) ----------
        new(Pdm, "Varanda ligada a sala ou quarto não entra no coeficiente de aproveitamento se tiver até 40% da área desse cômodo (PDM, art. 68, I, d)."),
        new(Pdm, "Até 20% da área de cada pavimento em circulação horizontal, com 1,50 m de largura mínima, fica fora do coeficiente (PDM, art. 68, I, e)."),
        new(Pdm, "Os descontos no coeficiente de aproveitamento não valem para casa unifamiliar (PDM, art. 68, I, caput)."),
        new(Pdm, "Varandas e sacadas em balanço avançam até metade do afastamento frontal, com largura máxima de 1,50 m (PDM, art. 68, II, b)."),
        new(Pdm, "No afastamento frontal cabem piscina, espelho d'água, escadaria descoberta e pérgula pelo menos 50% vazada (PDM, art. 68, III)."),
        new(Pdm, "Guarita, lixeira e abrigo de portão podem ficar no afastamento frontal, até 20% dele e no máximo 20 m² (PDM, art. 68, III, e)."),
        new(Pdm, "Beirais e platibandas avançam até 50% do afastamento; brises e jardineiras, só até 10% (PDM, art. 69)."),
        new(Pdm, "Lote de esquina respeita o afastamento frontal inteiro em cada uma das frentes (PDM, art. 68, § 2º)."),
        new(Pdm, "Desde 2025, prédio com comércio no térreo não pode pôr o padrão de energia na faixa do afastamento frontal (PDM, art. 68, § 3º)."),
        new(Pdm, "A edícula tem pé-direito de no máximo 3 m e não pode virar moradia independente (PDM, art. 70, §§ 2º e 3º)."),
        new(Pdm, "Em lote cujo fundo dá para uma APP, o afastamento de fundos só é exigido se houver abertura (PDM, art. 70, § 4º)."),
        new(Pdm, "O terraço pode ter banheiro ou pequeno depósito, desde que não vire área habitável nem unidade independente (PDM, art. 71)."),
        new(Pdm, "Prédio com mais de 4 pavimentos precisa de elevador, e o térreo conta como o 1º pavimento (PDM, art. 72)."),
        new(Pdm, "É subsolo o pavimento com laje de teto até 1,50 m acima da cota média do lote; são até 4, só para garagem e lazer (PDM, art. 73)."),
        new(Pdm, "A vaga mínima é de 2,40 × 4,50 m (10,80 m²), e vaga no afastamento frontal não pode ser coberta (PDM, art. 75)."),
        new(Pdm, "Em rua com declividade acima de 8%, o afastamento frontal não pode ser usado como garagem (PDM, art. 76, § 2º)."),
        new(Pdm, "Moradia de até 100 m² exige 1 vaga e acima disso 2; uma delas pode ser presa, se for da mesma unidade (PDM, Anexo VIII)."),
        new(Pdm, "Hospitais e unidades de saúde reservam, além das vagas comuns, uma vaga para ambulância (PDM, Anexo VIII, nota 5)."),
        new(Pdm, "Mezanino de até 50% do pavimento de baixo não conta como pavimento, mas a altura máxima da zona continua valendo (PDM, Anexo VI, nota 1)."),
        new(Pdm, "Nas zonas de 7 pavimentos, o 7º só pode ser terraço comum ou duplex em até 50% da área, com acesso pelo 6º (PDM, Anexo VI, nota 3)."),
        new(Pdm, "Todas as zonas urbanas exigem pelo menos 10% de área permeável no lote (PDM, Anexo VI)."),
        new(Pdm, "Na Zona Rurbana o lote mínimo é de 1.000 m², com até 2 pavimentos, 8 m de altura e afastamentos laterais de 2 m (PDM, Anexo VI)."),
        new(Pdm, "Posto de combustível fica a pelo menos 200 m de escolas, hospitais e subestações, com 30 m de frente e EIV aprovado (PDM, arts. 61 e 62)."),
        new(Pdm, "Ao longo de rios e córregos há faixa de 15 m de cada lado onde não se constrói, salvo obras feitas até 25/11/2019 (PDM, art. 92-A)."),
        new(Pdm, "Condomínio horizontal exige lote mínimo de 300 m², via interna de 6 m e 15% da área para uso comum (PDM, arts. 109 e 111)."),
    ];
}

/// <summary>A ordem das dicas: embaralha a biblioteca inteira e só repete depois de mostrar todas; nunca a mesma duas vezes seguidas
/// (nem na virada de uma rodada para a outra).</summary>
public sealed class SequenciaDeDicas
{
    readonly IReadOnlyList<DicaDoEditor> dicas;
    readonly Random sorteio;
    readonly Queue<DicaDoEditor> rodada = new();

    public SequenciaDeDicas(IReadOnlyList<DicaDoEditor> dicas, DicaDoEditor? inicial = null, Random? sorteio = null)
    {
        if (dicas.Count == 0) throw new ArgumentException("A biblioteca de dicas está vazia.", nameof(dicas));
        this.dicas = dicas;
        this.sorteio = sorteio ?? Random.Shared;
        Atual = inicial ?? dicas[0];
    }

    public DicaDoEditor Atual { get; private set; }

    public DicaDoEditor Proxima()
    {
        if (dicas.Count == 1) return Atual;
        if (rodada.Count == 0) NovaRodada();
        if (rodada.Peek() == Atual) { rodada.Dequeue(); if (rodada.Count == 0) NovaRodada(); }
        Atual = rodada.Dequeue();
        return Atual;
    }

    void NovaRodada()
    {
        var embaralhadas = dicas.ToArray();
        sorteio.Shuffle(embaralhadas);
        if (embaralhadas[0] == Atual) (embaralhadas[0], embaralhadas[^1]) = (embaralhadas[^1], embaralhadas[0]);
        foreach (var d in embaralhadas) rodada.Enqueue(d);
    }
}
