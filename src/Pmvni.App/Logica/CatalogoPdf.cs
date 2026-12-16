namespace Pmvni.App;

public static partial class ComandosApp
{
    public const string PdfAbrir = "pdf.abrir";
}

internal sealed record AcaoPdf(string Aba, string Grupo, string Nome);
internal static class CatalogoPdf
{
    internal static readonly Dictionary<string, AcaoPdf> Acoes = new();
    internal static readonly DefinicaoFaixa Faixa = Montar();

    static DefinicaoFaixa Montar()
    {
        var abas = new List<AbaFaixa>();
        List<ComandoFaixa> comandos = [];
        string aba = "";
        static string Id(string texto) => string.Concat(texto.Normalize(System.Text.NormalizationForm.FormD)
            .Where(char.IsAsciiLetterOrDigit)).ToLowerInvariant();
        foreach (var linha in Dados.Split('\n',StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var campos = linha.Split('|');
            if (campos.Length == 1)
            {
                aba = linha;
                comandos = [];
                abas.Add(new(aba,comandos));
                continue;
            }
            var grupo = campos[0];
            var menu = $"pdf.{Id(aba)}.{Id(grupo)}";
            var glifo = GlifoDoGrupo(grupo);
            var nomes = campos[1].Split(';');
            var lista = new List<ComandoFaixa>();
            foreach (var nome in nomes)
            {
                var id = menu+"."+Id(nome);
                Acoes.Add(id,new(aba,grupo,nome));
                // Só o comando direto vai à faixa. Os itens de um menu já estão identificados pelo grupo.
                lista.Add(new(id, nome, nomes.Length == 1 ? glifo : "", Descricao: grupo+" · "+nome));
            }
            comandos.Add(lista.Count==1 ? lista[0] : new(menu,grupo,glifo,TipoComando.Menu,lista));
        }
        return new(Modulo.Pdf, abas, Primario:new(ComandosApp.PdfAbrir,"Abrir PDF",Glifos.Abrir));
    }

    // Em modo compacto, o desenho distingue os comandos de uma mesma aba.
    static string GlifoDoGrupo(string grupo) => grupo switch
    {
        "Seleção" => Glifos.Selecionar,
        "Está correto?" => Glifos.Validar,
        "Erros" => Glifos.Avisos,
        "Conferir" => Glifos.Conferir,
        "Localizar" => Glifos.Pesquisar,
        "Favoritos" => Glifos.Favoritar,

        "Rampas" => Glifos.Cotas,
        "Escadas" => Glifos.Ordenar,
        "Circulação" => Glifos.Mover,
        "Sanitários" => Glifos.Pessoas,

        "Ambientes" => Glifos.Gerenciar,
        "Aberturas" => Glifos.PainelLeitura,
        "Cobertura" => Glifos.Inicio,
        "Instalações" => Glifos.Ferramenta,
        "Representação" => Glifos.Figuras,

        "PDM e lote" => Glifos.Mapa,
        "Afastamentos" => Glifos.Cotas,
        "Calçada" => Glifos.Pessoas,
        "Estacionamento" => Glifos.Gerenciar,

        "Instrumentos" => Glifos.Projetos,
        "Cotas e níveis" => Glifos.Cotas,
        "Áreas" => Glifos.Recortar,
        "Índices" => Glifos.Grafico,
        "Gabaritos" => Glifos.Ortogonal,
        "Calculadora" => Glifos.Calculadora,

        "Pranchas" => Glifos.Comparar,
        "Documentos" => Glifos.Documento,
        "Reformas" => Glifos.Ferramenta,
        "Revisões" => Glifos.MarcasRevisao,

        "Varredura" => Glifos.Inspecionar,
        "Contexto" => Glifos.CamadasMapa,
        "Fontes" => Glifos.Livro,
        "Modo" => Glifos.Engrenagem,
        "Modelo" => Glifos.Ia,

        "Arquivo" => Glifos.Documento,
        "Visualização" => Glifos.Visualizar,
        "Apontamentos" => Glifos.Comentario,
        "Guia" => Glifos.Sobre,
        _ => Glifos.Lista,
    };

    const string Dados = """
Página Inicial
Seleção|Retângulo;Contorno livre;Apontar elemento;Adicionar seleção;Limpar seleção
Está correto?|Está correto?
Erros|Encontrar erros;O que está faltando?;Identificar elemento;Sugerir correção;Redigir exigência
Conferir|Conferir medidas;Refazer cálculo;Consultar legislação;Mostrar fundamento;Comparar seleções
Localizar|Rampas;Sanitários acessíveis;Janelas por código;Corte correspondente;Áreas permeáveis;Ambientes sem área;Vagas;Níveis;Área construída;Esgotamento;Medida específica;Texto ou elemento livre
Favoritos|Fixar pergunta;Reordenar;Ocultar categorias;Criar pergunta;Editar perguntas;Compartilhar comandos;Atalhos
Acessibilidade
Rampas|Conferir rampa completa;Calcular inclinação;Desnível;Projeção horizontal;Comprimento necessário;Largura;Patamares;Corrimãos;Guarda-corpos;Níveis;Localizar corte;Simular solução
Escadas|Conferir escada;Pisos e espelhos;Quantidade de degraus;Regularidade;Largura útil;Patamares;Corrimãos e guarda-corpos
Circulação|Rota acessível;Corredores;Obstáculos;Desníveis;Portas e aproximação;Manobras;Piso tátil;Elevador;Plataforma;Vaga acessível;Varredura de acessibilidade
Sanitários|Conferir sanitário acessível;Giro;Transferência;Barras;Equipamentos;Abertura da porta
Edificação
Ambientes|Analisar ambiente;Área mínima;Dimensão mínima;Pé-direito;Banheiro;Cozinha;Dormitório;Área de serviço;Garagem;Varanda;Mezanino;Subsolo;Área comum;Classificação de uso
Aberturas|Iluminação;Ventilação efetiva;Poço de ventilação;Portas;Janelas;Distância à divisa;Quadro de esquadrias;Ambiente atendido;Confrontar fachada
Cobertura|Projeção;Beirais;Inclinações;Escoamento
Instalações|Abastecimento;Esgotamento;Fossa, filtro e sumidouro;Equipamentos sanitários;Drenagem pluvial;Destino da água de cobertura;Calhas e condutores;Reservatórios;Áreas técnicas;Interferências com circulação;Contenções;Cortes e aterros;Dados ausentes;Documentação complementar
Representação|Carimbo;Proprietário e responsável técnico;Identificação do imóvel;Título e sequência;Escalas;Norte;Cortes indicados e apresentados;Legendas e símbolos;Sobreposições;Legibilidade;Contradições;Identificação de ambientes;Existente e proposto;Detalhes ausentes;Extrair tabelas na lateral
Urbanismo
PDM e lote|Zoneamento;Uso permitido;Área do terreno;Testada;Alinhamento;Lote de esquina;Restrições territoriais;Gabarito e pavimentos;Implantação completa
Afastamentos|Frontal;Lateral esquerdo;Lateral direito;Fundos;Divisas e aberturas;Beirais;Marquises
Calçada|Conferir calçada;Largura total;Faixa livre;Faixa de serviço;Inclinação transversal;Inclinação longitudinal;Rebaixamento;Acesso de veículos;Pedestres;Degraus e obstáculos;Postes e árvores;Continuidade entre lotes;Garagem e passeio;Avanço em área pública;Perfil;Planta e corte
Estacionamento|Conferir estacionamento;Quantidade exigida;Contar vagas;Dimensões;Vagas reservadas;Entrada e saída;Portões;Corredores;Manobra;Trajetória de veículo;Rampa de garagem;Transições;Altura livre;Vagas bloqueadas;Pilares e paredes;Acesso independente
Medir
Instrumentos|Calibrar escala por desenho;Unidades;Distância;Ângulo;Área poligonal;Perímetro;Inclinação;Círculo;Retângulo;Encaixe em vértices;Marcador;Desenho livre;Sobreposição
Cotas e níveis|Ler cotas;Somar parciais;Conferir total;Contradições;Ausentes;Ilegíveis;Conferir níveis;Diferença de nível;Inclinação em graus e percentual;Projeção horizontal;Altura;Fechamento de polígonos;Escala gráfica e numérica;Deformações;Cota e desenho;Alinhamento;Dimensões entre pavimentos;Terreno natural e modificado
Áreas|Somar ambientes;Total por pavimento;Construída;Projeção;Coberta e descoberta;Privativa e comum;Computável e não computável;Permeável e impermeável;Existente, ampliada, proposta e demolida;Omissões;Duplicidades;Soma do quadro;Quadro e plantas;Quadro e documentos;Memória de cálculo
Índices|Taxa de ocupação;Coeficiente de aproveitamento;Permeabilidade;Simular alterações;Potencial construtivo restante
Gabaritos|Giro;Transferência;Portas;Faixa livre;Vaga comum;Vaga acessível;Manobra de veículo;Afastamentos;Ambiente mínimo;Patamar;Projeção de abertura
Calculadora|Rampa;Escada;Ocupação;Aproveitamento;Permeabilidade;Iluminação;Ventilação;Escala;Unidades;Áreas;Desnível;Vagas
Comparar
Pranchas|Seleções A e B;Planta e corte;Planta e fachada;Planta e cobertura;Planta e implantação;Planta e quadro de áreas;Planta e detalhes;Pavimentos
Documentos|Memorial;ART ou RRT;Matrícula;QGIS;GPI;Alfresco;Relatório anterior;Despacho anterior;Alvarás
Reformas|Existente;A construir;Demolição;Regularização;Legenda de intervenção;Projeto aprovado e atual;Cadastro e projeto;Acréscimo de área;Mudança de uso;Fachada;Afastamentos;Acessos;Impacto nos índices
Revisões|Alinhar versões;Sobrepor;Adições;Remoções;Cotas alteradas;Áreas alteradas;Níveis alterados;Correções realizadas;Alterações não solicitadas;Novas inconsistências;Atendimento por exigência
IA
Varredura|Escolher verificações;Cotas;Cálculos;Dados ausentes;Acessibilidade;Iluminação e ventilação;Afastamentos;Índices;Cortes;Documentos;Representação;Ocorrência anterior;Próxima ocorrência
Contexto|Somente seleção;Seleção e entorno;Prancha atual;PDF completo;Projeto completo;Processo completo;Automático
Fontes|Legislação do kit;Normas disponíveis;Cadastro;QGIS;Documentos;Relatório anterior;Despachos anteriores;Outras pranchas
Modo|Rápido;Técnico;Fundamentado;Aprofundado;Segunda opinião;Comparar IAs
Modelo|ChatGPT;Claude;Esforço;Tempo e consumo disponível;Arquivos consultados;Repetir;Cancelar
Exibir
Arquivo|Abrir PDF avulso;Abrir referência;Abrir do processo;Recentes;Trocar documento
Visualização|Miniaturas;Ajustar página;Ajustar largura;Zoom;Girar;Tela cheia;Mostrar lateral;Recolher faixa
Apontamentos|Marcar seleção;Salvar resposta;Revisar;Confirmar;Descartar;Aguardar correção;Correção parcial;Corrigido;Filtrar;Histórico por versão
Ajuda
Guia|Selecionar e perguntar;Medição e escala;Evidências;Atalhos do módulo;Privacidade
""";
}
