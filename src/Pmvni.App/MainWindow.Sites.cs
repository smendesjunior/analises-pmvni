using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using Pmvni.Composicao.Web;
using Pmvni.Imoveis;

namespace Pmvni.App;

/// <summary>Sistemas da Prefeitura (2026-11-17): o grupo "Sites da Prefeitura" em Ajustes › Pastas e fontes de dados (situação, login guardado, Sair) e o
/// "Gerar boletim cadastral" do módulo Imóveis, que roda no navegador do GPI, à vista do usuário: pesquisa a inscrição municipal da linha em
/// Contribuintes Manutenção (Inscrição Municipal + Igual), abre a única linha exata em Consulta, confere a ficha e clica em "Boletim Cadastral".
/// O PDF oficial abre numa janela própria (mesmo perfil do GPI), com salvar e imprimir do próprio visualizador.</summary>
public sealed partial class MainWindow
{
    CoordenadorBci? coordenadorBci;
    CancellationTokenSource? cancelarBci;

    static readonly Modulo[] SitesDaPrefeitura = [Modulo.Essencial, Modulo.Gpi, Modulo.Alfresco];

    CoreWebView2? SiteAtual => moduloAtual == Modulo.Gemini ? webGemini?.CoreWebView2 : sitesCriados?.Atual;

    // Ao abrir no Windows, nunca leve os parâmetros de uma verificação da conta Google.
    string? EnderecoSiteExterno => moduloAtual == Modulo.Gemini
        ? ConfigSites.DestinoExterno(SiteAtual?.Source) is { Scheme: "https", Host: "gemini.google.com" } conversa
            ? conversa.AbsoluteUri : GeminiWebView.Endereco
        : sitesCriados?.Atual?.Source;

    async Task AbrirPaginaNoNavegadorAsync(string? endereco, Modulo origem)
    {
        if (Pmvni.Revisao.TravaDeProgramas.Permitidos is not null || ConfigSites.DestinoExterno(endereco) is not { } destino) return;
        try
        {
            if (await Windows.System.Launcher.LaunchUriAsync(destino)) return;
        }
        catch (Exception e) { RegistroErros.Gravar("sites.navegador", e); }
        if (!fechada && moduloAtual == origem)
            MostrarMensagem(InfoBarSeverity.Warning, "A página não abriu no navegador", "Confira o navegador padrão do Windows e tente novamente.");
    }

    async Task PrepararSitesAoAbrirAsync()
    {
        if (Autoteste.Ativo || Argumentos.Atual is not { Captura: null, AnexarLeis: null }
            || Pmvni.Revisao.TravaDeProgramas.Permitidos is not null) return;
        await Task.WhenAll(SitesDaPrefeitura.Select(PrepararAsync));

        async Task PrepararAsync(Modulo site)
        {
            if (fechada) return;
            try
            {
                if (!CofreSites.Saiu(PastaDados.Raiz, site))
                {
                    await PaginaDeSites.ObterAsync(site);
                    if (!fechada && site == Modulo.Essencial && !CofreSites.Saiu(PastaDados.Raiz, site))
                        PrepararGedEmSegundoPlano();
                }
            }
            catch (Exception erro) { RegistroErros.Gravar("sites.inicializacao", erro); }
        }
    }

    // ---------- Ajustes › Pastas e fontes de dados › Sites da Prefeitura ----------

    void MontarSitesNosAjustes()
    {
        var painel = PaginaDeAjustes.PainelSites;
        painel.Children.Clear();
        foreach (var m in SitesDaPrefeitura)
        {
            var linha = new StackPanel { Padding = new Thickness(16, 12, 16, 12), Spacing = 6 };
            var descricao = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
            descricao.Children.Add(new TextBlock { TextAlignment = TextAlignment.Left, Text = Modulos.Rotulo(m), Style = (Style)Application.Current.Resources["PmvniAjusteTitulo"] });
            var situacao = new TextBlock { TextAlignment = TextAlignment.Left, Style = (Style)Application.Current.Resources["PmvniAjusteAjuda"] };
            descricao.Children.Add(situacao);
            var usuario = new TextBox { PlaceholderText = "Usuário (opcional)", HorizontalAlignment = HorizontalAlignment.Stretch };
            var senha = new PasswordBox { PlaceholderText = "Senha", HorizontalAlignment = HorizontalAlignment.Stretch };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(usuario, "Usuário do " + Modulos.Rotulo(m));
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(senha, "Senha do " + Modulos.Rotulo(m));
            var guardar = new Button { Content = "Guardar login" };
            IconeDeAcao.SetGlifo(guardar, Glifos.Salvar);
            ToolTipService.SetToolTip(guardar, "Guarda usuário e senha protegidos pelo Windows, só para este usuário. Se o site pedir login de novo, o app entra sozinho.");
            var abrir = new Button { Content = "Abrir para entrar" };
            IconeDeAcao.SetGlifo(abrir, Glifos.Abrir);
            var lembrar = new Button { Content = "Lembrar sessão" };
            IconeDeAcao.SetGlifo(lembrar, Glifos.Salvar);
            ToolTipService.SetToolTip(lembrar, "Depois de entrar no portal, guarde a sessão neste computador sem salvar a senha.");
            var sair = new Button { Content = "Sair localmente" };
            IconeDeAcao.SetGlifo(sair, Glifos.Fechar);
            ToolTipService.SetToolTip(sair, "Apaga o login e os cookies exclusivos deste portal no Editor. A sessão externa pode continuar ativa.");
            void Atualizar()
            {
                situacao.Text = PaginaSites.Situacao(m);
                lembrar.Visibility = CofreSites.Saiu(PastaDados.Raiz, m) ? Visibility.Visible : Visibility.Collapsed;
                var lembrado = CofreSites.LerLogin(PastaDados.Raiz, m);
                usuario.Text = lembrado?.Usuario ?? "";
                senha.PlaceholderText = lembrado is not null ? "••••••••" : "Senha";
            }
            Atualizar();
            guardar.Click += async (_, _) =>
            {
                try
                {
                    CofreSites.AtualizarLogin(PastaDados.Raiz, m, usuario.Text, senha.Password);
                    if (m == Modulo.Essencial) LimparConsultaGed();
                    if (m == Modulo.Gpi) LimparConsultaGpi();
                    CofreSites.Voltou(PastaDados.Raiz, m);
                    senha.Password = "";
                }
                catch (Exception e) { situacao.Text = e.Message; return; }
                Atualizar();
                situacao.Text += " · login guardado";
                // Site já aberto na tela de login: entra agora. (Clique é async void: o navegador fechado no meio não derruba o app.)
                try { await PaginaDeSites.EntrarAgoraAsync(m); }
                catch (Exception e) { RegistroErros.Gravar("sites.entrar", e); }
            };
            abrir.Click += async (_, _) =>
            {
                try
                {
                    await MudarModuloAsync(m);
                }
                catch (Exception e) { RegistroErros.Gravar("sites.abrir", e); situacao.Text = e.Message; }
            };
            lembrar.Click += async (_, _) =>
            {
                var confirmado = await Perguntas.Atual.ConfirmarAsync("Lembrar a sessão do " + Modulos.Rotulo(m) + "?",
                    "Confirme que concluiu a entrada no portal e quer manter a sessão neste computador. A senha não será salva.",
                    "Lembrar sessão", "Cancelar");
                if (!confirmado || fechada) return;
                guardar.IsEnabled = abrir.IsEnabled = sair.IsEnabled = lembrar.IsEnabled = false;
                try
                {
                    if (await PaginaDeSites.LembrarSessaoAsync(m, confirmado)) Atualizar();
                    else situacao.Text = "A sessão não foi guardada. Abra o portal, entre e tente novamente. Só é possível guardar cookies exclusivos do portal.";
                }
                catch (Exception e) { RegistroErros.Gravar("sites.lembrar", e); situacao.Text = "Não foi possível guardar a sessão. Tente novamente."; }
                finally { guardar.IsEnabled = abrir.IsEnabled = sair.IsEnabled = lembrar.IsEnabled = true; }
            };
            sair.Click += async (_, _) =>
            {
                if (!await Perguntas.Atual.ConfirmarAsync("Sair localmente do " + Modulos.Rotulo(m) + "?",
                    "O Editor apagará o login e os cookies exclusivos de " + new Uri(Modulos.Endereco(m)).Host +
                    ". A sessão externa ou compartilhada pode continuar ativa. Para encerrá-la, saia também pelo portal.", "Sair localmente", "Cancelar"))
                    return;
                senha.Password = "";
                guardar.IsEnabled = abrir.IsEnabled = sair.IsEnabled = lembrar.IsEnabled = false;
                try
                {
                    if (m == Modulo.Essencial) LimparConsultaGed();
                    if (m == Modulo.Gpi) LimparConsultaGpi();
                    await PaginaDeSites.SairAsync(m);
                }
                catch (Exception e) { RegistroErros.Gravar("sites.sair", e); Atualizar(); situacao.Text = e.Message; return; }
                finally { guardar.IsEnabled = abrir.IsEnabled = sair.IsEnabled = lembrar.IsEnabled = true; }
                Atualizar();
            };
            var acoes = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { abrir, lembrar, sair } };
            linha.Children.Add(new LinhaComAcoes { Children = { descricao, acoes } });

            var credenciais = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { usuario, senha, guardar } };
            usuario.MaxWidth = senha.MaxWidth = 280;
            usuario.HorizontalAlignment = senha.HorizontalAlignment = HorizontalAlignment.Left;
            credenciais.SizeChanged += (_, e) =>
            {
                var larguraCampo = (e.NewSize.Width - guardar.ActualWidth - 16) / 2;
                var empilhar = larguraCampo < 150;
                credenciais.Orientation = empilhar ? Orientation.Vertical : Orientation.Horizontal;
                usuario.Width = senha.Width = Math.Clamp(empilhar ? e.NewSize.Width : larguraCampo, 0, 280);
            };
            linha.Children.Add(credenciais);
            if (m == Modulo.Gpi)
            {
                // Conferir o boletim antes de precisar (se o GPI mudar, diz em que passo parou). Nada é gravado.
                var insc = new TextBox { PlaceholderText = "Inscrição municipal", Width = 220 };
                ToolTipService.SetToolTip(insc, "Informe os 14 algarismos da inscrição municipal.");
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(insc, "Inscrição para testar o boletim");
                var testar = new Button { Content = "Testar" };
                IconeDeAcao.SetGlifo(testar, Glifos.Conferir);
                ToolTipService.SetToolTip(testar, "Gera o boletim desta inscrição no GPI, sem gravar, e mostra se cada passo funcionou.");
                var saida = new TextBlock { TextAlignment = TextAlignment.Left, Style = (Style)Application.Current.Resources["PmvniAjusteAjuda"], TextWrapping = TextWrapping.Wrap };
                testar.Click += async (_, _) =>
                {
                    testar.IsEnabled = false;
                    try { await TestarBoletimAsync(insc.Text, saida); }
                    catch (Exception e) { RegistroErros.Gravar("sites.bci.teste", e); saida.Text = e.Message; }
                    finally { testar.IsEnabled = true; Atualizar(); }
                };
                var descricaoTeste = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
                descricaoTeste.Children.Add(new TextBlock { Text = "Testar o boletim do GPI", Style = (Style)Application.Current.Resources["PmvniAjusteTitulo"] });
                descricaoTeste.Children.Add(new TextBlock { Text = "Confere se o app consegue abrir o boletim de um imóvel.", Style = (Style)Application.Current.Resources["PmvniAjusteAjuda"] });
                var acoesTeste = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { insc, testar } };
                linha.Children.Add(new LinhaComAcoes { Children = { descricaoTeste, acoesTeste } });
                linha.Children.Add(saida);
            }
            if (painel.Children.Count > 0) painel.Children.Add(new Border { Style = (Style)Application.Current.Resources["PmvniAjusteDivisoria"] });
            painel.Children.Add(linha);
        }
    }
}
