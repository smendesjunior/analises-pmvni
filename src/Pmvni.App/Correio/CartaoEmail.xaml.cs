using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Input;
using Pmvni.Correio;
using Pmvni.Correio.Composicao;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Pmvni.App;

/// <summary>Um cartão por ocorrência lógica. Só a célula visível e expandida lê o corpo.
/// Quando o contêiner é reciclado, o cancelamento também impede uma resposta tardia.</summary>
public sealed partial class CartaoEmail : UserControl
{
    PaginaCorreio? pagina;
    readonly CancellationTokenSource vida;
    CancellationTokenSource? obtendo;
    // O cartão já tem os trechos exibidos. Não retenha também o HTML e os cabeçalhos.
    bool corpoCarregado;
    internal bool LeituraConcluida => corpoCarregado && obtendo == null;
    Cartao? desenhado;
    internal CartaoVisual Visual { get; }
    Resumo Mensagem => Visual.Mensagem;

    internal CartaoEmail(PaginaCorreio origem, CartaoVisual item, CancellationToken cancelar)
    {
        pagina = origem;
        Visual = item;
        vida = CancellationTokenSource.CreateLinkedTokenSource(cancelar);
        InitializeComponent();
        Expandir.Click += AlternarExpansao;
        EstiloEmailMovimento.Realcar(EditarEtiquetas);
        EstiloEmailMovimento.Realcar(Expandir);
        EstiloEmailMovimento.Realcar(Responder);
        EstiloEmailMovimento.Realcar(Encaminhar);
        EstiloEmailMovimento.Realcar(Opcoes);
        Opcoes.Click += AbrirOpcoes;
        Moldura.RightTapped += MenuDoCartao;
        EditarEtiquetas.Click += EditarMarcas;
        Responder.Click += IniciarResposta;
        Encaminhar.Click += IniciarEncaminhamento;
        ActualThemeChanged += MudarTema;
        Atualizar();
    }

    void MudarTema(FrameworkElement sender, object args)
    {
        desenhado = null;
        Atualizar();
    }

    void AlternarExpansao(object sender, RoutedEventArgs e)
    {
        if (pagina == null) return;
        PrepararRodape();
        pagina.Expandir(Visual, !Visual.Expandido);
        Atualizar();
        Movimento.Revelar(Texto);
        if (Visual.Expandido) Movimento.Revelar(Anexos);
    }

    void AbrirOpcoes(object sender, RoutedEventArgs e) => pagina?.MenuMensagem(Opcoes, Visual.Cartao);
    void MenuDoCartao(object sender, RightTappedRoutedEventArgs e)
    {
        if (!e.Handled) pagina?.MenuMensagem(Moldura, Visual.Cartao, e);
    }

    void IniciarEncaminhamento(object sender, RoutedEventArgs e) => pagina?.Encaminhar(Mensagem);
    void IniciarResposta(object sender, RoutedEventArgs e)
    {
        if (pagina is { } atual) atual.Agir(() => atual.RespostaRapidaAsync(Mensagem));
    }

    void EditarMarcas(object sender, RoutedEventArgs e)
    {
        if (pagina is { } atual) atual.Agir(() => atual.EtiquetarAsync([Mensagem]));
    }

    void AbrirProcesso(object sender, RoutedEventArgs e)
    {
        if (pagina is { } atual) atual.Agir(() => atual.ProcessoAsync(Mensagem, null));
    }

    void RetirarSelos()
    {
        while (Etiquetas.Children.Count > 1)
        {
            int indice = Etiquetas.Children.Count - 1;
            if (Etiquetas.Children[indice] is Button botao)
            {
                botao.Click -= EditarMarcas;
                botao.Click -= AbrirProcesso;
            }
            Etiquetas.Children.RemoveAt(indice);
        }
    }

    internal void Liberar()
    {
        // O token da página pode já ter sido cancelado antes de Unloaded.
        if (pagina == null) return;
        // A coleta de um controle WinUI pode aguardar a liberação de vários
        // delegados COM. O cartão reciclado não deve manter a página inteira.
        pagina = null;
        Expandir.Click -= AlternarExpansao;
        Opcoes.Click -= AbrirOpcoes;
        Moldura.RightTapped -= MenuDoCartao;
        Moldura.SizeChanged -= AjustarCartao;
        EditarEtiquetas.Click -= EditarMarcas;
        Responder.Click -= IniciarResposta;
        Encaminhar.Click -= IniciarEncaminhamento;
        RetirarSelos();
        vida.Cancel();
        vida.Dispose();
        ActualThemeChanged -= MudarTema;
        obtendo?.Cancel();
        obtendo?.Dispose();
        obtendo = null;
        corpoCarregado = false;
        desenhado = null;
        Texto.Text = "";
        FecharArquivos();
        Complementos.Children.Clear();
        Etiquetas.Children.Clear();
    }

    internal void Atualizar()
    {
        if (pagina == null || vida.IsCancellationRequested) return;
        var m = Mensagem;
        Dia.Text = Visual.Dia;
        SeparadorDia.Visibility = Dia.Visibility = Visual.Dia.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (desenhado != Visual.Cartao)
        {
            bool alterouMarcas = desenhado != null && !desenhado.Marcas.SequenceEqual(Visual.Cartao.Marcas);
            desenhado = Visual.Cartao;
            Autor.Text = Visual.Autor.Length > 0 ? Visual.Autor : "(Sem remetente)";
            ToolTipService.SetToolTip(Autor, m.De + "\n" + m.Assunto);
            AutomationProperties.SetHelpText(Autor, m.Assunto);
            Direcao.Text = Visual.Direcao;
            Direcao.Style = (Style)Application.Current.Resources[Visual.Saida ? "PmvniTextoSeloSucesso" : "PmvniSecondaryTextStyle"];
            Para.Text = "Para " + m.Para + (m.Cc.Length > 0 ? "  ·  Cc " + m.Cc : "");
            ToolTipService.SetToolTip(Para, Para.Text);
            Horario.Text = Visual.DataHora;
            ToolTipService.SetToolTip(Horario, m.Data.LocalDateTime.ToString("F", Formatos.Cultura));
            var pasta = pagina.RotuloPasta(m.Chave);
            Conta.Text = $"{Visual.Conta.Endereco}  ·  {pasta}" +
                (Visual.Cartao.Ocorrencias.Count > 1 ? $"  ·  {Visual.Cartao.Ocorrencias.Count} pastas" : "");
            ToolTipService.SetToolTip(Conta, pasta == m.Chave.Pasta ? Conta.Text : Conta.Text + "\n" + m.Chave.Pasta);
            CoresEmail.Cartao(Moldura, Sigla, Autor.Text, Visual.Saida);
            RetirarSelos();
            bool marcada = Visual.Cartao.Marcas.Count > 0;
            RotuloEtiquetas.Text = marcada ? "Etiquetas" : "Adicionar etiqueta";
            AutomationProperties.SetName(EditarEtiquetas, marcada ? "Editar etiquetas desta mensagem" : "Adicionar etiqueta a esta mensagem");
            foreach (var marca in Visual.Cartao.Marcas)
            {
                var botao = CoresEmail.SeloEditavel(marca);
                botao.Click += EditarMarcas;
                Etiquetas.Children.Add(botao);
            }
            if (Visual.Cartao.Processo is { } proc)
            {
                var b = new Button();
                b.Click += AbrirProcesso;
                CoresEmail.Processo(b, proc.Numero, proc.Ano);
                Etiquetas.Children.Add(b);
            }
            if (m.Estrela) Etiquetas.Children.Add(PaginaCorreio.Legenda("★ Sinalizada", true));
            if (pagina.EdicaoDaMensagem(m) is { } edicao)
                Etiquetas.Children.Add(PaginaCorreio.Legenda(edicao.Rotulo, true));
            if (m.Assunto.Length > 0 && !MesmoAssunto(m.Assunto, pagina.AssuntoAtual))
                Etiquetas.Children.Add(PaginaCorreio.Legenda(m.Assunto, true));
            if (alterouMarcas) Movimento.Revelar(Etiquetas);
        }
        Etiquetas.Visibility = Etiquetas.Children.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        string acao = Visual.Expandido ? "Recolher" : "Expandir";
        Movimento.TrocarGlifo(Chevron, Visual.Expandido ? Glifos.Anterior : Glifos.Proximo);
        ToolTipService.SetToolTip(Expandir, acao + " mensagem");
        CabecalhoCartao.Recolhido = !Visual.Expandido;
        CoresEmail.DensidadeCartao(Moldura, Texto, Visual.Expandido);
        AutomationProperties.SetName(Expandir, acao + " mensagem de " + Autor.Text);
        Texto.FontSize = Tipografia.Corpo * pagina.ZoomMensagem / 100;
        Texto.LineHeight = Math.Ceiling(Texto.FontSize * 1.48);
        foreach (var filho in Complementos.Children)
            if (filho is Expander { Content: TextBlock trecho })
                AplicarZoom(trecho);
        ExibirArquivos();
        Complementos.Visibility = Visual.Expandido ? Visibility.Visible : Visibility.Collapsed;
        if (!Visual.Expandido)
        {
            obtendo?.Cancel();
            obtendo = null;
            corpoCarregado = false;
            Complementos.Children.Clear();
            Texto.MaxLines = 1;
            Texto.TextTrimming = TextTrimming.CharacterEllipsis;
            // O assunto já está no topo da conversa ou na faixa do cartão, caso seja diferente.
            ExibirTexto(m.Previa.Length > 0 ? m.Previa : string.Join(", ", m.Anexos.Select(a => a.Nome)));
            return;
        }
        Texto.MaxLines = 0;
        Texto.TextTrimming = TextTrimming.None;
        if (!corpoCarregado && obtendo == null) Carregar();
    }

    void AplicarZoom(TextBlock trecho)
    {
        trecho.FontSize = Texto.FontSize;
        trecho.LineHeight = Texto.LineHeight;
    }

    void ExibirTexto(string texto, bool aviso = false)
    {
        Texto.Text = texto;
        Texto.Visibility = texto.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (aviso) Texto.TextHighlighters.Clear();
        else pagina?.RealcarCorpo(Texto);
    }

    // Só o prefixo de resposta é redundante. O assunto integral continua na
    // dica do autor e nos cabeçalhos, inclusive quando o número do processo muda.
    internal static bool MesmoAssunto(string mensagem, string conversa)
    {
        static ReadOnlySpan<char> SemResposta(string assunto)
        {
            var texto = assunto.AsSpan().Trim();
            while (texto.StartsWith("Re:", StringComparison.OrdinalIgnoreCase))
                texto = texto[3..].TrimStart();
            return texto;
        }
        return SemResposta(mensagem).SequenceEqual(SemResposta(conversa));
    }

    void FecharArquivos()
    {
        if (Anexos.Children.FirstOrDefault() is EstiloEmailAnexos faixa) faixa.Liberar();
        Anexos.Children.Clear();
        Anexos.Visibility = Visibility.Collapsed;
    }

    void ExibirArquivos()
    {
        if (pagina == null || !Visual.Expandido || Mensagem.Anexos.Length == 0) { FecharArquivos(); return; }
        if (Anexos.Children.FirstOrDefault() is EstiloEmailAnexos existente && existente.Mensagem == Mensagem) return;
        FecharArquivos();
        Anexos.Children.Add(new EstiloEmailAnexos(pagina, Mensagem, vida.Token));
        Anexos.Visibility = Visibility.Visible;
    }

    async Task MostrarAssinaturaAsync(string html, PartesDoTexto partes, CancellationToken ct)
    {
        // Não reconstrua um cartão antigo com os dados atuais do atendente.
        // Só substitua a descrição quando o PNG original já estiver disponível.
        if (pagina == null) return;
        try
        {
            var anexos = Mensagem.Anexos;
            var arquivo = await Task.Run(() => partes.ImagemDaAssinatura(html, anexos), ct);
            if (arquivo == null || ct.IsCancellationRequested || pagina == null || !Visual.Expandido) return;
            var origem = await pagina.MiniaturaAsync(Mensagem, arquivo, ct, assinatura: true);
            if (ct.IsCancellationRequested || pagina == null || !Visual.Expandido ||
                origem is not WriteableBitmap { PixelWidth: > 0, PixelHeight: > 0 } bitmap) return;
            var (largura, altura) = CartaoInstitucional.Medida(bitmap.PixelWidth, bitmap.PixelHeight);
            var imagem = new Image
            {
                Source = bitmap, MaxWidth = largura, MaxHeight = altura,
                HorizontalAlignment = HorizontalAlignment.Left, Stretch = Stretch.Uniform
            };
            var linha = partes.Assinatura.IndexOf('\n');
            AutomationProperties.SetAutomationId(imagem, "EmailAssinaturaImagem");
            AutomationProperties.SetName(imagem, partes.Assinatura[(linha + 1)..].Trim());
            Complementos.Children.Insert(0, imagem);
            string saudacao = partes.Assinatura[..linha].TrimEnd();
            ExibirTexto(partes.Principal.Length == 0 ? saudacao : partes.Principal + "\n\n" + saudacao);
        }
        catch (OperationCanceledException) { }
        catch (Exception)
        {
            // Falha da imagem opcional não pode ocultar o corpo ou a assinatura textual.
            RegistroErros.Aviso("correio.assinatura.leitura");
        }
    }

    async void Carregar()
    {
        if (pagina == null || vida.IsCancellationRequested) return;
        using var fonte = CancellationTokenSource.CreateLinkedTokenSource(vida.Token);
        obtendo = fonte;
        var ct = fonte.Token;
        try
        {
            if (Mensagem.Previa.Length > 0) ExibirTexto(Mensagem.Previa);
            else ExibirTexto("Carregando mensagem…", aviso: true);
            var recebido = await pagina.LerAsync(Mensagem, ct);
            // Isole a captura de texto do trabalho em segundo plano dos eventos dos expansores.
            static Task<PartesDoTexto> SepararAsync(string texto, CancellationToken token) =>
                Task.Run(() => PartesDoTexto.Separar(texto), token);
            var partes = await SepararAsync(recebido.Texto, ct);
            ct.ThrowIfCancellationRequested();
            var previa = Texto.Text;
            var principal = partes.Principal;
            Complementos.Children.Clear();
            void Revelar(string titulo, string texto)
            {
                if (string.IsNullOrWhiteSpace(texto)) return;
                var expansor = new Expander { Header = titulo, CornerRadius = (CornerRadius)Application.Current.Resources["PmvniRaioExpansorMensagem"], HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch };
                expansor.Expanding += (_, _) =>
                {
                    if (expansor.Content != null) return;
                    var trecho = new TextBlock { Text = texto, TextAlignment = TextAlignment.Left, TextWrapping = TextWrapping.Wrap,
                        Style = Texto.Style, IsTextSelectionEnabled = true };
                    AplicarZoom(trecho);
                    pagina?.RealcarCorpo(trecho);
                    expansor.Content = trecho;
                };
                expansor.Collapsed += (_, _) => expansor.Content = null;
                Complementos.Children.Add(expansor);
            }
            // A assinatura pertence ao texto atual. Apenas o histórico vai
            // para o expansor. A alternativa textual já pode ser lida offline.
            var assinatura = partes.Assinatura.TrimEnd();
            if (assinatura.Length > 0)
                principal = principal.Length == 0 ? assinatura : principal + "\n\n" + assinatura;
            Revelar("Mensagens citadas", partes.Citacao);
            if (recebido.Html is { Length: > 0 })
                Complementos.Children.Add(pagina.Botao("Ver versão formatada", Glifos.Visualizar, () => pagina.ExibirHtmlAsync(Mensagem), true));
            if (recebido.Truncado)
                Complementos.Children.Add(PaginaCorreio.Legenda("Prévia limitada. Salve o original em EML para consultar todo o conteúdo."));
            if (string.IsNullOrWhiteSpace(recebido.Texto) && Mensagem.Anexos.Length == 0)
                ExibirTexto("Mensagem sem texto. Consulte o original ou a assinatura digital no menu.", aviso: true);
            else ExibirTexto(principal);
            if (previa != Texto.Text)
                Movimento.Revelar(Texto);
            if (Complementos.Children.Count != 0)
                Movimento.Revelar(Complementos);
            corpoCarregado = true;
            if (assinatura.Length > 0 && recebido.Html is { Length: > 0 } html)
                await MostrarAssinaturaAsync(html, partes, ct);
        }
        catch (Exception) when (ct.IsCancellationRequested) { }
        catch (Exception)
        {
            ExibirTexto("Esta mensagem não está disponível. Confira a conexão ou atualize a pasta.", aviso: true);
            Complementos.Children.Clear();
            Complementos.Children.Add(pagina.Botao("Tentar novamente", Glifos.Atualizar, () =>
            {
                if (obtendo == null) Carregar();
                return Task.CompletedTask;
            }, true));
        }
        finally { if (obtendo == fonte) obtendo = null; }
    }
}
