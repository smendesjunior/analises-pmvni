namespace Pmvni.Revisao;

public sealed record TemaDaAnalise(string Id, int Grupo, string Nome)
{
    public override string ToString() => $"{Grupo:00} · {Nome}";
}

/// <summary>Somente temas do catálogo institucional. O plugin volta a conferir o dono no plano da execução.</summary>
public static class TemasDaAnalise
{
    public static IReadOnlyList<TemaDaAnalise> Todos { get; } = Array.AsReadOnly<TemaDaAnalise>(
    [
        new("OF-ART", 1, "ART e RRT"),
        new("OF-CARIMBO", 1, "Identificação das pranchas"),
        new("OF-TITULARIDADE", 2, "Titularidade e matrícula"),
        new("GT-PERIMETRO", 2, "Perímetro urbano"),
        new("GT-PARCELAMENTO", 2, "Parcelamento do solo"),
        new("OF-NIVEIS", 3, "Níveis"),
        new("OF-TOPOGRAFIA-CONTENCAO", 3, "Topografia e contenção"),
        new("OF-CALCADA", 3, "Calçada, passeios e portões"),
        new("GT-APP", 3, "Área de preservação permanente"),
        new("GT-FAIXA-DOMINIO", 3, "Faixa de domínio"),
        new("GT-ALTA-TENSAO", 3, "Linhas de alta tensão"),
        new("OF-ZONA-QUADRO", 4, "Zona declarada e mapa"),
        new("GT-COMPLEMENTARES", 4, "Projetos complementares"),
        new("GT-EIV", 4, "Estudo de impacto de vizinhança"),
        new("GT-CONSELHO-PDM", 4, "Conselho do PDM"),
        new("OF-COTAS", 5, "Cotas encadeadas, cortes e fachadas"),
        new("OF-SITUACAO", 5, "Situação e divisas"),
        new("OF-COMPATIBILIZACAO", 5, "Compatibilização entre vistas"),
        new("OF-QUADRO-AREAS", 6, "Quadro de áreas"),
        new("OF-PERMEABILIDADE", 6, "Permeabilidade"),
        new("OF-TO-CA", 6, "Ocupação e aproveitamento"),
        new("OF-AFAST", 7, "Afastamentos"),
        new("OF-AFAST-FRONTAL-OCUPADO", 7, "Elementos no afastamento frontal"),
        new("OF-ABERTURA-DIVISA", 7, "Aberturas junto às divisas"),
        new("OF-ALTURA-PAVIMENTOS", 7, "Altura e pavimentos"),
        new("GT-SUBSOLO", 7, "Subsolo"),
        new("GT-MEZANINO", 7, "Mezanino"),
        new("GT-GABARITO-ZRC1", 7, "Gabarito na ZRC-1"),
        new("OF-PE-DIREITO-AMBIENTES", 8, "Pé-direito e áreas dos ambientes"),
        new("OF-ILUMINACAO-VENTILACAO", 8, "Iluminação e ventilação"),
        new("OF-CIRCULACOES", 9, "Circulações"),
        new("OF-ESCADAS", 9, "Escadas"),
        new("OF-GUARDA-CORPO", 9, "Guarda-corpo e corrimão"),
        new("OF-ROTA-ACESSIVEL", 10, "Rota acessível e sanitários"),
        new("OF-VAGAS", 11, "Vagas e manobra"),
        new("OF-ACESSO-RAMPA-VEICULOS", 11, "Acessos e rampas"),
        new("OF-COBERTURA", 12, "Cobertura e caimentos"),
        new("OF-INSTALACOES", 12, "Reservatório, esgoto e águas pluviais"),
        new("GT-CBMES", 13, "Segurança contra incêndio"),
        new("OF-EXISTENTE", 14, "Existente, demolição e regularização"),
        new("GT-AMPLIACAO-SEM-LICENCA", 14, "Ampliação sem licença"),
        new("OF-LACUNAS", 15, "Consolidação e lacunas de evidência")
    ]);

    public static int? GrupoDoId(string? id) => Todos.FirstOrDefault(t => t.Id == id)?.Grupo;
}
