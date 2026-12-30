using Microsoft.UI.Xaml;
using MimeKit;
using Pmvni.Correio;
using System.ComponentModel;
using System.Globalization;
using Windows.UI.Text;

namespace Pmvni.App;

internal sealed class LinhaPastaEmail(string contaId, string titulo, string glifo, PastaRemota? pasta = null,
    VistaSalva? vista = null, int nivel = 0, bool cabecalho = false, bool unificada = false, bool recolhida = false,
    Etiqueta? etiqueta = null, bool grupoEtiquetas = false, bool criarEtiqueta = false, string? endereco = null)
    : INotifyPropertyChanged
{
    public string ContaId { get; } = contaId;
    public string Titulo { get; } = titulo;
    public string Glifo { get; } = glifo;
    public PastaRemota? Pasta { get; private set; } = pasta;
    public VistaSalva? Vista { get; } = vista;
    public int Nivel { get; } = nivel;
    public bool Cabecalho { get; } = cabecalho;
    public bool Unificada { get; } = unificada;
    public bool Recolhida { get; } = recolhida;
    public Etiqueta? Etiqueta { get; } = etiqueta;
    public bool GrupoEtiquetas { get; } = grupoEtiquetas;
    public bool CriarEtiqueta { get; } = criarEtiqueta;
    public string? Endereco { get; } = endereco;
    public event PropertyChangedEventHandler? PropertyChanged;

    int? totalLateral;
    int? Quantidade => Pasta?.NaoLidas ?? totalLateral;

    public void AtualizarContagem(int? quantidade)
    {
        if (Quantidade == quantidade) return;
        if (Pasta != null) Pasta = Pasta with { NaoLidas = quantidade };
        else if (Etiqueta != null || Vista != null) totalLateral = quantidade;
        else return;
        PropertyChanged?.Invoke(this, new(nameof(Contagem)));
        PropertyChanged?.Invoke(this, new(nameof(TemContagem)));
        PropertyChanged?.Invoke(this, new(nameof(Peso)));
        PropertyChanged?.Invoke(this, new(nameof(Acessivel)));
    }

    public string Acessivel => Titulo +
        (Etiqueta == null ? "" : Etiqueta.Tipo == TipoEtiqueta.Responsavel ? " · Analista" : " · Categoria") +
        (Endereco == null ? "" : " · " + Endereco) +
        (Cabecalho ? Recolhida ? " · recolhido, expandir" : " · expandido, recolher" : "") +
        (Vista != null ? Quantidade switch { 1 => " · 1 conversa", > 1 => $" · {Contagem} conversas", _ => "" } :
            Quantidade switch { 1 => " · 1 não lida", > 1 => $" · {Contagem} não lidas", _ => "" });
    public string Contagem => Quantidade is > 0 and var n ? n.ToString() : "";
    public TextWrapping QuebraTitulo => Vista != null || Etiqueta != null ? TextWrapping.Wrap : TextWrapping.NoWrap;
    public int LinhasDoTitulo => Etiqueta == null ? 2 : 0;
    public FontWeight Peso => Cabecalho || Etiqueta?.Tipo == TipoEtiqueta.Responsavel || Vista == null && Quantidade > 0
        ? Tipografia.PesoForte : Tipografia.PesoNormal;
    public Visibility TemContagem => Quantidade > 0 ? Visibility.Visible : Visibility.Collapsed;
    public Thickness Recuo => GrupoEtiquetas ? new(18, 4, 7, 4) : Cabecalho ? new(9, 4, 7, 4) : new(9 + 9 * Nivel, 4, 8, 4);
    public double Espaco => Cabecalho ? 4 : 7;
    public Thickness Divisoria => new(0, Cabecalho && ContaId != "#favoritos" ? 1 : 0, 0, 0);
    public Visibility Grupo => Cabecalho ? Visibility.Visible : Visibility.Collapsed;
    public string Seta => Recolhida ? Glifos.ExpandirLinha : Glifos.Proximo;
    public double Tamanho => Cabecalho && ContaId != "#favoritos" ? Tipografia.Detalhe : Tipografia.Corpo;

    // O catálogo atualiza as instâncias das etiquetas mesmo após a montagem da lista.
    public bool MesmaLinha(LinhaPastaEmail outra) => ReferenceEquals(this, outra) ||
        Etiqueta == null && outra.Etiqueta == null &&
        ContaId == outra.ContaId && Titulo == outra.Titulo && Glifo == outra.Glifo && Pasta == outra.Pasta &&
        Vista == outra.Vista && Nivel == outra.Nivel && Cabecalho == outra.Cabecalho && Unificada == outra.Unificada &&
        Recolhida == outra.Recolhida && GrupoEtiquetas == outra.GrupoEtiquetas &&
        CriarEtiqueta == outra.CriarEtiqueta && Endereco == outra.Endereco;
}

internal readonly record struct TempoSemResposta(DateTimeOffset Desde, int Dias, int Uteis)
{
    internal static TempoSemResposta Calcular(DateTimeOffset desde, DateTimeOffset agora) =>
        new(desde, CalendarioDoCorreio.DiasCorridos(desde, agora), CalendarioDoCorreio.DiasUteis(desde, agora));
}

internal sealed class LinhaMensagemEmail(Conversa conversa, Cartao alvo, Conta conta, bool compacta,
    bool unificada, PreferenciaConversa opcoes, AcaoRapida? acao, bool meusProcessos = false,
    IReadOnlyDictionary<Chave, string>? previas = null, bool porMensagem = false,
    FuncaoPasta funcaoPasta = FuncaoPasta.Comum, string? pastaEnviados = null,
    DateTimeOffset? instanteDaLista = null, bool listaDeEspera = false) : INotifyPropertyChanged
{
    readonly (int NaoLidas, bool ComAnexos) indicadores = conversa.Indicadores(alvo, porMensagem);
    internal bool PorMensagem { get; } = porMensagem;
    internal static EdicaoMensagemEmail? ClassificarEdicao(Resumo mensagem, FuncaoPasta pasta) =>
        EdicaoMensagemEmail.Obter(mensagem.Rascunho, pastaRascunhos: pasta == FuncaoPasta.Rascunhos,
            pastaModelos: pasta == FuncaoPasta.Modelos);
    internal EdicaoMensagemEmail? Edicao { get; } = ClassificarEdicao(alvo.Mensagem, funcaoPasta);
    public string RotuloEdicao => Edicao?.Rotulo ?? "";
    public Conversa Conversa { get; } = conversa;
    public Cartao Alvo { get; } = alvo;
    public Conta Conta { get; } = conta;
    internal string? PastaEnviados { get; } = pastaEnviados;
    public bool Compacta { get; } = compacta;
    public bool Unificada { get; } = unificada;
    public PreferenciaConversa Opcoes { get; } = opcoes;
    internal bool PrazoVencido { get; } = opcoes.PrazoEfetivo is { } prazo && prazo <= (instanteDaLista ?? DateTimeOffset.Now);
    internal TempoSemResposta? Espera { get; } = instanteDaLista is { } agora &&
        EsperaDeProcesso.DesdeNaLista(conversa, alvo, conta, opcoes, funcaoPasta, pastaEnviados, agora, listaDeEspera) is { } desde
        ? TempoSemResposta.Calcular(desde, agora) : null;
    public string DiasSemResposta => Espera is { } e ? CalendarioDoCorreio.TextoDiasCorridos(e.Dias) : "";
    public string DiasUteis => Espera is { } e ? CalendarioDoCorreio.TextoDiasUteis(e.Uteis) : "";
    public string DescricaoEspera => Espera is { } e
        ? $"{DiasSemResposta} sem resposta · {DiasUteis} desde {e.Desde.LocalDateTime:dd/MM/yyyy HH:mm}" : "";
    public Visibility MostrarEspera => Visivel(Espera != null);
    public AcaoRapida? Acao { get; } = acao;
    public bool MeusProcessos { get; } = meusProcessos;
    public Resumo Mensagem => Alvo.Mensagem;
    public event PropertyChangedEventHandler? PropertyChanged;
    public string RotuloSelecao => $"Selecionar mensagem de {Autor}, {Assunto}";
    (int Quantidade, bool Estrelas, bool MesmaConta) selecao;
    public bool SelecionadaEmLote => selecao.Quantidade > 0;
    public bool PodeEtiquetar => selecao.Quantidade <= 1 || selecao.MesmaConta;
    public string DescricaoEtiqueta => !PodeEtiquetar ? "Marque mensagens de uma única conta para alterar etiquetas." :
        selecao.Quantidade > 1 ? $"Editar etiquetas das {selecao.Quantidade} mensagens marcadas" : "Adicionar etiqueta a esta mensagem";
    internal void MostrarSelecao(int quantidade, bool estrelas, bool mesmaConta)
    {
        var estado = quantidade == 0 ? default : (quantidade, estrelas, mesmaConta);
        if (selecao == estado) return;
        var marcada = SelecionadaEmLote;
        selecao = estado;
        if (marcada != SelecionadaEmLote) PropertyChanged?.Invoke(this, new(nameof(SelecionadaEmLote)));
        PropertyChanged?.Invoke(this, new(nameof(PodeEtiquetar)));
        PropertyChanged?.Invoke(this, new(nameof(DescricaoEtiqueta)));
        PropertyChanged?.Invoke(this, new(nameof(DescricaoEstrela)));
    }
    public void AtualizarPrevia()
    {
        PropertyChanged?.Invoke(this, new(nameof(Previa)));
        PropertyChanged?.Invoke(this, new(nameof(Acessivel)));
    }
    public string Autor
    {
        get
        {
            bool enviada = funcaoPasta == FuncaoPasta.Enviados || Alvo.Saida(Conta, PastaEnviados);
            var autor = Nome(enviada ? Mensagem.Para : Mensagem.De);
            return !string.IsNullOrWhiteSpace(autor) ? autor : enviada ? "(Sem destinatário)" : "(Sem remetente)";
        }
    }
    public string Acessivel => string.Join(". ", new[]
    {
        Autor, Assunto, Mensagem.Data.LocalDateTime.ToString("g"), DescricaoContagem, DescricaoLeitura,
        Opcoes.Fixada ? "Fixada" : "", RotuloEdicao,
        Mensagem.Estrela ? "Com estrela" : "", Anexos == Visibility.Visible ? "Com anexos" : "",
        string.Join(". ", Alvo.Marcas.Select(CoresEmail.Descrever)), DescricaoEspera, Complemento, Previa
    }.Where(s => s.Length > 0));
    public string Assunto => string.IsNullOrWhiteSpace(Mensagem.Assunto) ? "(Sem assunto)" : Mensagem.Assunto;
    // A prévia visual também pode mostrar um endereço ou nome de arquivo.
    // Só use o assunto e o trecho da própria mensagem para identificar o processo.
    internal (int Numero, int Ano)? ProcessoDaLista => Revisao.AnexosDoCorreio.DaLista(Mensagem.Assunto,
        Mensagem.Previa.Length > 0 ? Mensagem.Previa : previas?.GetValueOrDefault(Mensagem.Chave));
    public string Contagem => Conversa.Cartoes.Count > 1 ? (Conversa.Cartoes.Count - 1).ToString() : "";
    public string DescricaoContagem => Conversa.Cartoes.Count switch
    {
        1 => "Uma mensagem", 2 => "Uma resposta · 2 mensagens na conversa",
        var n => $"{n - 1} respostas · {n} mensagens na conversa"
    };
    public bool TemNaoLidas => indicadores.NaoLidas > 0;
    public string DescricaoLeitura => indicadores.NaoLidas switch { 0 => "Lida", 1 => "Uma mensagem não lida", var n => $"{n} não lidas" };
    public string DescricaoEstrela => selecao.Quantidade > 1
        ? selecao.Estrelas ? $"Remover estrela das {selecao.Quantidade} mensagens" : $"Adicionar estrela às {selecao.Quantidade} mensagens"
        : Mensagem.Estrela ? "Remover estrela" : "Adicionar estrela";
    public string Periodo { get; set; } = "";
    public Visibility MostrarPeriodo => Visivel(Periodo.Length > 0);
    public bool Destaque => Mensagem.Estrela || Opcoes.Fixada || Alvo.Marcas.Count != 0 || Alvo.Processo != null;
    public string Horario => Mensagem.Data.LocalDateTime.ToString(Mensagem.Data.LocalDateTime.Date == DateTime.Today
        ? "HH:mm" : Mensagem.Data.LocalDateTime.Date == DateTime.Today.AddDays(-1) ? "ddd HH:mm" : "dd/MM/yyyy", Formatos.Cultura);
    public string Previa
    {
        get
        {
            if (Mensagem.Previa.Length > 0) return Mensagem.Previa;
            if (previas?.GetValueOrDefault(Mensagem.Chave) is { Length: > 0 } trecho) return trecho;
            if (Mensagem.Anexos.Length != 0) return string.Join(", ", Mensagem.Anexos.Take(3).Select(a => a.Nome));
            // Reserve a mesma linha para o trecho, sem deslocar a seleção quando a rede responder.
            if (Mensagem.OrigemPrevia == null || Compacta) return "";
            return Mensagem.Para.Length > 0 ? "Para " + Mensagem.Para : "De " + Mensagem.De;
        }
    }
    string DescricaoPrazo
    {
        get
        {
            if (Opcoes.PrazoEfetivo is not { } prazo) return "";
            bool automatico = Opcoes.Prazo == null;
            var tipo = automatico ? "Prazo automático" : "Prazo";
            var atraso = PrazoVencido ? " atrasado" : "";
            return $"{tipo}{atraso} · {prazo.LocalDateTime:dd/MM HH:mm}" + (automatico ? " · 5 dias úteis" : "");
        }
    }
    public string Complemento => string.Join(" · ", new[]
    {
        DescricaoPrazo, Opcoes.EmEspera ? "Aguardando resposta" : "",
        Unificada ? Conta.Endereco : "", Opcoes.Silenciada ? "Silenciada" : "",
        Opcoes.Adiada is { } quando ? $"Adiada até {quando.LocalDateTime:g}" : ""
    }.Where(s => s.Length > 0));
    public string Detalhe => !listaDeEspera ? Complemento : Unificada ? "Conta · " + Conta.Endereco : "";
    public string PrazoCurto => listaDeEspera && Opcoes.PrazoEfetivo is { } limite
        ? $"{(PrazoVencido ? "Venceu" : "Prazo")} {limite.LocalDateTime:dd/MM HH:mm}" : "";
    public Visibility MostrarPrazo => Visivel(PrazoCurto.Length > 0);
    public FontWeight Peso => TemNaoLidas ? Tipografia.PesoForte : Tipografia.PesoNormal;
    public Thickness Margem => new(9, Compacta ? 2 : 8, 6, Compacta ? 2 : 8);
    // O fundo fica dois DIPs dentro da linha nas duas densidades, sem deslocar as colunas.
    public Thickness RecuoFundoNaoLido => new(2 - Margem.Left, 2 - Margem.Top, 2 - Margem.Right, 2 - Margem.Bottom);
    // Margem, indicador de leitura e, na lista espaçosa, avatar com sua margem direita.
    internal static double RecuoAutor(bool compacta) => 9 + 28 + 10 + (compacta ? 0 : 30 + 7);
    public Thickness RecuoPeriodo => new(RecuoAutor(Compacta), 4, 14, 4);
    public double AlturaMinima => Compacta ? 0 : 56;
    public Visibility NaoLida => Visivel(TemNaoLidas);
    public Visibility Espacosa => Visivel(!Compacta);
    public Visibility MostrarPrevia => Visivel(!Compacta && Previa.Length > 0);
    public Visibility MostrarComplemento => Visivel(Detalhe.Length > 0);
    public Visibility Anexos => Visivel(indicadores.ComAnexos);
    public Visibility MostrarEdicao => Visivel(Edicao != null);
    public Visibility Fixada => Visivel(Opcoes.Fixada);
    public Visibility Agrupada => Visivel(Conversa.Cartoes.Count > 1);
    public Visibility Marcada => Visivel(Mensagem.Estrela);
    public Visibility Desmarcada => Visivel(!Mensagem.Estrela);
    public Visibility SemEtiqueta => Visivel(Alvo.Marcas.Count == 0);
    public string IconeEtiqueta => Glifos.Etiqueta;
    public Visibility Rodape => Visivel(Alvo.Marcas.Count > 0 || Acao != null);
    public Visibility Atalho => Visivel(Acao != null);
    // Propriedades de apresentação para o DataTemplate virtualizado da lista.
    public string IconeAnexo => Glifos.Anexar;
    public string IconeFavorito => Glifos.Favorito;
    public string IconeFavoritar => Glifos.Favoritar;
    public string IconeFixado => Glifos.Fixar;
    public string IconeRespostas => Glifos.Comentario;
    public string IconeExecutar => Glifos.Executar;
    public string NomeAtalho => Acao?.Nome ?? "Ação rápida";
    static Visibility Visivel(bool ativa) => ativa ? Visibility.Visible : Visibility.Collapsed;
    public static string Nome(string valor) => MailboxAddress.TryParse(valor, out var endereco)
        ? string.IsNullOrWhiteSpace(endereco.Name) ? endereco.Address : endereco.Name : valor;

    public static string Sigla(string nome)
    {
        var partes = nome.Split('@', 2)[0].Split([' ', '.', '_', '-'], StringSplitOptions.RemoveEmptyEntries);
        return partes.Length == 0 ? "?" : (StringInfo.GetNextTextElement(partes[0]) +
            (partes.Length > 1 ? StringInfo.GetNextTextElement(partes[^1]) : "")).ToUpperInvariant();
    }
}

internal sealed class CartaoVisual(Cartao cartao, Conta conta, string dia, bool expandido, string? pastaEnviados)
{
    public Cartao Cartao { get; set; } = cartao;
    public Conta Conta { get; } = conta;
    internal string? PastaEnviados { get; } = pastaEnviados;
    public Resumo Mensagem => Cartao.Mensagem;
    public bool Saida => Cartao.Saida(Conta, PastaEnviados);
    public string Direcao => Saida ? "Enviado" : "Recebido";
    public string Autor => LinhaMensagemEmail.Nome(Mensagem.De);
    public string Dia { get; set; } = dia;
    public bool Expandido { get; set; } = expandido;
    public string DataHora => Formatos.DataHora(Mensagem.Data.LocalDateTime);
    public string Acessivel => $"{Direcao} · {Autor} · {DataHora} · {Conta.Endereco}";
}
