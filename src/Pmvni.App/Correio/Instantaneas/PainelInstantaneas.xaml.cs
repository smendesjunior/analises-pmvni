using System.Collections.ObjectModel;
using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Pmvni.Correio;
using Pmvni.Correio.Instantaneas;
using Windows.System;

namespace Pmvni.App.Correio.Instantaneas;

public sealed class LinhaInstantanea(string autor, string horario, string texto)
{
    public string Autor => autor;
    public string Horario => horario;
    public string Texto => texto;
}

public sealed class Interlocutor(string destino, bool sala) : INotifyPropertyChanged
{
    internal string Destino => destino;
    internal bool Sala => sala;
    internal bool Participando { get; set; }
    internal string Rascunho { get; set; } = "";
    internal ObservableCollection<LinhaInstantanea> Itens { get; } = [];
    public string Rotulo => sala ? "Sala · " + destino : destino;
    int pendentes;
    public string Contador => pendentes > 0 ? pendentes.ToString() : "";
    public string Acessivel => pendentes switch
    {
        0 => Rotulo,
        1 => Rotulo + " · 1 mensagem não lida",
        _ => $"{Rotulo} · {pendentes} mensagens não lidas"
    };
    public event PropertyChangedEventHandler? PropertyChanged;
    internal void Marcar(bool lida)
    {
        pendentes = lida ? 0 : pendentes + 1;
        PropertyChanged?.Invoke(this, new(nameof(Contador)));
        PropertyChanged?.Invoke(this, new(nameof(Acessivel)));
    }
    public override string ToString() => Rotulo;
}

public sealed partial class PainelInstantaneas : UserControl
{
    readonly Window janela;
    readonly CentralCorreio central;
    readonly Action<string> avisar;
    readonly ObservableCollection<Interlocutor> destinos = [];
    readonly Queue<(Interlocutor Alvo, LinhaInstantanea Linha)> recentes = [];
    int caracteres;
    CancellationTokenSource painel = null!;
    CancellationTokenSource? conexao;
    SessaoInstantanea? sessao;
    string contaId = "";
    Interlocutor? destino;
    bool enviando, escolhendo;
    PerfilConversa? Perfil => Contas.SelectedItem as PerfilConversa;
    bool Online => sessao != null && conexao is { IsCancellationRequested: false };
    CancellationToken Vida => painel.Token;
    static Visibility Ver(bool mostrar) => mostrar ? Visibility.Visible : Visibility.Collapsed;

    public PainelInstantaneas(Window janela, CentralCorreio central, Action<string> avisar)
    {
        this.janela = janela;
        this.central = central;
        this.avisar = avisar;
        InitializeComponent();
        Contatos.ItemsSource = Atalhos.ItemsSource = destinos;
        Unloaded += (_, _) => painel?.Cancel();
    }

    public Task<FrameworkElement> AbrirAsync(string contaId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        this.contaId = contaId;
        painel = CancellationTokenSource.CreateLinkedTokenSource(ct);
        Consultar.Visibility = Ver(central.Opcoes.ImportacaoCorreio != null);
        Carregar();
        return Task.FromResult<FrameworkElement>(this);
    }

    void Carregar(string? escolhido = null)
    {
        var provedores = central.Opcoes.Provedores.Where(p => p.Tipo == TipoProvedor.Conversa &&
            (p.ContaId.Length == 0 || p.ContaId == contaId)).ToArray();
        var perfis = provedores.Select(PerfilConversa.Ler).OfType<PerfilConversa>().ToArray();
        Contas.ItemsSource = perfis;
        Contas.SelectedItem = perfis.FirstOrDefault(p => p.Id == escolhido) ?? perfis.FirstOrDefault();
        Atualizar();
        if (perfis.Length != provedores.Length)
            Estado.Text = "Há provedores preservados que exigem revisão. Neste painel estão disponíveis IRC e XMPP.";
    }

    void Redimensionar(object sender, SizeChangedEventArgs e)
    {
        var compacto = e.NewSize.Width < 740;
        Quadro.ColumnDefinitions[0].Width = new GridLength(compacto ? 0 : 240);
        Quadro.ColumnSpacing = compacto ? 0 : 12;
        Lateral.Visibility = Titulo.Visibility = Ver(!compacto);
        NovaCompacta.Visibility = Atalhos.Visibility = Ver(compacto);
        Rodape.Visibility = Ver(e.NewSize.Height >= 470);

        // Preserve espaço para escolher a conexão e o destino, inclusive com os rótulos mais longos.
        bool estreito = e.NewSize.Width < 440;
        void Posicionar(Button botao, int coluna)
        {
            Grid.SetRow(botao, estreito ? 1 : 0);
            Grid.SetColumn(botao, estreito ? 0 : coluna);
            Grid.SetColumnSpan(botao, estreito ? coluna + 1 : 1);
            botao.Margin = estreito ? new Thickness(0, 6, 0, 0) : MotorInterface.SemRecuo;
        }
        Posicionar(Alternar, 3);
        Posicionar(Participar, 2);
        AjustarCantos();
    }

    void AjustarCantos()
    {
        bool salaNoTopo = Participar.Visibility == Visibility.Visible && Grid.GetRow(Participar) == 0;
        // Sem o botão de sala na primeira linha, a coluna vazia deixaria 6 DIP
        // à direita da ação compacta, inclusive quando a sala passa à segunda linha.
        Grid.SetColumn(NovaCompacta, salaNoTopo ? 1 : 2);
        var normal = MotorInterface.RaioCartao;
        var raio = GeometriaDoMotor.RaioExterno(Math.Min(MotorInterface.Raio.TopRight, MotorInterface.Altura / 2),
            Conversa.Padding.Right, Conversa.BorderThickness.Right);
        bool acaoNoTopo = salaNoTopo || NovaCompacta.Visibility == Visibility.Visible;
        Conversa.CornerRadius = new(normal.TopLeft, acaoNoTopo ? raio : normal.TopRight, raio, normal.BottomLeft);
    }

    void EscolherPerfil(object sender, SelectionChangedEventArgs e)
    {
        if (painel == null || conexao != null) return;
        destinos.Clear();
        destino = null;
        recentes.Clear();
        caracteres = 0;
        Mensagens.ItemsSource = null;
        Texto.Text = "";
        Atualizar();
    }

    void Atualizar()
    {
        var perfil = Perfil;
        bool conectando = conexao != null && !Online;
        Processando.Visibility = Ver(conectando);
        Processando.IsActive = conectando;
        Contas.IsEnabled = Adicionar.IsEnabled = conexao == null;
        Opcoes.IsEnabled = conexao == null && perfil != null;
        Alternar.IsEnabled = perfil != null;
        Alternar.Content = Online ? "Desconectar" : conectando ? "Cancelar" : "Conectar";
        Nova.IsEnabled = NovaCompacta.IsEnabled = Online;
        Estado.Text = perfil == null ? "Nenhuma conexão configurada." :
            (Online ? "Conectado" : conectando ? "Conectando…" : "Desconectado") +
            $" · {perfil.Servidor.Usuario} · {perfil.Servidor.Host}:{perfil.Servidor.Porta} · " +
            (perfil.Servidor.Tls == Tls.Direto ? "TLS direto" : "STARTTLS obrigatório");
        Orientacao.Text = perfil == null ? "Configure uma conexão de conversa" :
            Online ? "Com quem você quer conversar?" : "Conecte-se para conversar";
        Explicacao.Text = perfil == null
            ? "Use IRC ou XMPP para falar com uma pessoa ou entrar em uma sala. As conversas de e-mail continuam na caixa de entrada."
            : Online ? "Informe um contato ou uma sala para começar." :
              "Confira os dados do servidor e informe a senha ao conectar.";
        Comecar.Content = perfil == null ? "Adicionar conexão" : Online ? "Nova conversa" : "Conectar";
        Comecar.IsEnabled = !conectando;
        Inicio.Visibility = Ver(destino == null);
        Mensagens.Visibility = Ver(destino != null);
        Titulo.Text = destino?.Rotulo ?? "Mensagens";
        Participar.Visibility = Ver(destino?.Sala == true);
        AjustarCantos();
        Participar.Content = destino?.Participando == true ? "Sair da sala" : "Entrar na sala";
        Participar.IsEnabled = Online;
        Texto.IsEnabled = Online && destino != null && (!destino.Sala || destino.Participando);
        Enviar.IsEnabled = Texto.IsEnabled && !enviando && !string.IsNullOrWhiteSpace(Texto.Text);
    }

    async void Executar(Func<Task> acao)
    {
        try { await acao(); }
        catch (Exception) when (Vida.IsCancellationRequested) { }
        catch (Exception ex)
        {
            var mensagem = ex switch
            {
                ArgumentException or InvalidOperationException => ex.Message,
                System.Security.Authentication.AuthenticationException => "Não foi possível verificar o certificado TLS.",
                TimeoutException => "O servidor não respondeu. Tente conectar novamente.",
                _ => "A operação não foi concluída. Confira a conexão e tente novamente."
            };
            Estado.Text = mensagem;
            avisar(mensagem);
        }
    }

    void AcaoInicial(object sender, RoutedEventArgs e)
    {
        if (Perfil == null) AdicionarPerfil(sender, e);
        else if (Online) NovaConversa(sender, e);
        else AlternarConexao(sender, e);
    }

    void AlternarConexao(object sender, RoutedEventArgs e)
    {
        if (conexao != null) { conexao.Cancel(); return; }
        if (Perfil is { } perfil) Executar(() => ConectarAsync(perfil));
    }

    async Task ConectarAsync(PerfilConversa perfil)
    {
        perfil.Validar();
        var senha = await PedirSenhaAsync(perfil);
        if (senha == null || Vida.IsCancellationRequested) return;
        using var trabalho = CancellationTokenSource.CreateLinkedTokenSource(Vida);
        conexao = trabalho;
        Atualizar();
        try
        {
            var abrir = SessaoInstantanea.ConectarAsync(perfil, senha, trabalho.Token);
            senha = null;
            await using var ativa = await abrir;
            sessao = ativa;
            Atualizar();
            await foreach (var mensagem in ativa.ReceberAsync(trabalho.Token))
                if (!trabalho.IsCancellationRequested) Mostrar(mensagem);
        }
        catch (Exception) when (trabalho.IsCancellationRequested) { }
        finally
        {
            conexao = null;
            sessao = null;
            foreach (var pessoa in destinos) pessoa.Participando = false;
            if (!Vida.IsCancellationRequested) Atualizar();
        }
    }

    Interlocutor Obter(string nome, bool sala)
    {
        var contato = destinos.FirstOrDefault(p => p.Sala == sala && p.Destino.Equals(nome, StringComparison.OrdinalIgnoreCase));
        if (contato != null) return contato;
        if (destinos.Count >= 100)
            throw new InvalidOperationException("O painel atingiu 100 destinos. Abra-o novamente para iniciar outra sessão.");
        contato = new Interlocutor(nome, sala);
        destinos.Add(contato);
        return contato;
    }

    void Mostrar(LinhaConversa mensagem)
    {
        if (mensagem.Destino.Length == 0 || mensagem.Destino.Length > 2048 || mensagem.Destino.Any(char.IsControl) ||
            mensagem.Tipo == TipoLinha.Erro)
        {
            Estado.Text = mensagem.Texto[..Math.Min(300, mensagem.Texto.Length)];
            return;
        }
        var contato = Obter(mensagem.Destino, mensagem.Sala);
        var linha = new LinhaInstantanea(mensagem.Autor, mensagem.Quando.ToLocalTime().ToString("g"), mensagem.Texto);
        recentes.Enqueue((contato, linha));
        caracteres += linha.Texto.Length + linha.Autor.Length;
        contato.Itens.Add(linha);
        while (recentes.Count > 500 || caracteres > 1_000_000)
        {
            var anterior = recentes.Dequeue();
            anterior.Alvo.Itens.RemoveAt(0);
            caracteres -= anterior.Linha.Autor.Length + anterior.Linha.Texto.Length;
        }
        if (destino == null && mensagem.Tipo == TipoLinha.Recebida) Selecionar(contato);
        if (destino == contato) Mensagens.ScrollIntoView(linha);
        else if (mensagem.Tipo == TipoLinha.Recebida) contato.Marcar(false);
    }

    void SelecionarContato(object sender, SelectionChangedEventArgs e)
    {
        if (!escolhendo && e.AddedItems.FirstOrDefault() is Interlocutor contato) Selecionar(contato);
    }

    void Selecionar(Interlocutor contato)
    {
        escolhendo = true;
        try
        {
            if (destino != null) destino.Rascunho = Texto.Text;
            destino = contato;
            contato.Marcar(true);
            Contatos.SelectedItem = Atalhos.SelectedItem = contato;
            Mensagens.ItemsSource = contato.Itens;
            Texto.Text = contato.Rascunho;
            Atualizar();
            if (contato.Itens.Count > 0) Mensagens.ScrollIntoView(contato.Itens[^1]);
        }
        finally { escolhendo = false; }
    }

    void AlternarSala(object sender, RoutedEventArgs e)
    {
        if (destino is { Sala: true } alvo) Executar(() => ParticiparAsync(alvo));
    }

    async Task ParticiparAsync(Interlocutor alvo)
    {
        if (sessao == null || conexao == null) return;
        await sessao.SalaAsync(alvo.Destino, !alvo.Participando, conexao.Token);
        alvo.Participando = !alvo.Participando;
        Atualizar();
    }

    void Tecla(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter || !Enviar.IsEnabled) return;
        e.Handled = true;
        Executar(EnviarAsync);
    }

    void Digitou(object sender, TextChangedEventArgs e)
    {
        if (Enviar != null) Enviar.IsEnabled = Texto.IsEnabled && !enviando && !string.IsNullOrWhiteSpace(Texto.Text);
    }

    void EnviarMensagem(object sender, RoutedEventArgs e) => Executar(EnviarAsync);

    async Task EnviarAsync()
    {
        if (!Enviar.IsEnabled || destino is not { } alvo || sessao == null || conexao == null) return;
        string mensagem = Texto.Text;
        enviando = true;
        Atualizar();
        try
        {
            var linha = await sessao.EnviarAsync(alvo.Destino, mensagem, alvo.Sala, conexao.Token);
            Mostrar(linha);
            if (destino == alvo && Texto.Text == mensagem) Texto.Text = "";
            if (alvo.Rascunho == mensagem) alvo.Rascunho = "";
        }
        finally
        {
            enviando = false;
            if (!Vida.IsCancellationRequested) Atualizar();
        }
    }
}
