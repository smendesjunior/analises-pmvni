using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Composicao.Web;

namespace Pmvni.App;

/// <summary>Ajustes › Sistema (2026-11-17), no padrão do WinStatusBar: Suporte (contato e informações para o relato),
/// Diagnóstico (relatório com versões, pastas e memória, com Atualizar e Copiar) e Sobre (ícone, nome, versão · compilação, descrição,
/// desenvolvedor, direitos, sistema, runtime e créditos). Ajuda › Sobre leva a esta página.</summary>
public sealed partial class MainWindow
{
    const string Desenvolvedor = "Sidney Junior";
    const string EmailContato = "s.mendesjunior@outlook.com";

    static string TextoSistema => $"{RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture})";
    static string TextoRuntime => $".NET {Environment.Version} · {RuntimeInformation.ProcessArchitecture}";

    /// <summary>"Versão 1.0 · compilação 20261117120000 · 17/11/2026 09:00" (sem compilação: "compilação local").</summary>
    static string TextoVersaoCompleta()
    {
        var c = Atualizador.Compilacao;
        var quando = c is { Length: 14 } && DateTime.TryParseExact(c, "yyyyMMddHHmmss", CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var d) ? $" · {d.ToLocalTime():dd/MM/yyyy HH:mm}" : "";
        return $"Versão {Atualizador.VersaoExibida} · compilação {c ?? "local"}{quando}";
    }

    void IniciarSobre()
    {
        var p = PaginaDeAjustes;
        p.TextoSobreVersao.Text = TextoVersaoCompleta();
        p.TextoDesenvolvedor.Text = Desenvolvedor;
        p.TextoDireitos.Text = $"© {DateTime.Now.Year} {Desenvolvedor}. Todos os direitos reservados.";
        p.TextoSistema.Text = TextoSistema;
        p.TextoRuntime.Text = TextoRuntime;
        p.LinkContato.Content = EmailContato;
        Dicas.Aplicar(p.LinkContato, "Enviar e-mail ao desenvolvedor", "Abre o aplicativo de e-mail com o endereço do suporte.");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetLiveSetting(p.TextoCopiado, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        p.LinkContato.NavigateUri = new Uri("mailto:" + EmailContato + "?subject=" + Uri.EscapeDataString("Análise de Projetos " + Atualizador.VersaoExibida));
        p.CategoriaMostrada += tag =>
        {
            if (tag == CategoriasAjustes.Sobre && PaginaAjustesVisivel) p.TextoVersoes.Text = RelatorioDiagnostico();
        };
        p.BotaoAtualizarDiagnostico.Click += (_, _) => p.TextoVersoes.Text = RelatorioDiagnostico();
        p.BotaoCopiarInformacoes.Click += (_, _) =>
        {
            AreaTransferencia.Copiar($"Análise de Projetos – PMVNI {TextoVersaoCompleta()}\nWindows: {TextoSistema}\nRuntime: {TextoRuntime}\nExecutável: {Environment.ProcessPath}\nDados: {PastaDados.Raiz}");
            p.TextoCopiado.Text = "Informações copiadas. Cole no e-mail ao relatar um problema.";
            p.TextoCopiado.Visibility = Visibility.Visible;
        };
        p.BotaoLicencaPdfJs.Click += async (_, _) => await TentarAsync(MostrarLicencaPdfJsAsync);
        if (ImagemDoApp() is { } img) p.ImagemApp.Source = img;
    }

    /// <summary>O relatório do Diagnóstico: versões (as de sempre, que o roteiro confere), executável, pastas, memória e as fontes de dados.</summary>
    string RelatorioDiagnostico()
    {
        var sb = new StringBuilder();
        var n = Environment.NewLine;
        sb.Append(TextoDasVersoes()).Append(n);
        sb.Append($"Compilação: {Atualizador.Compilacao ?? "local"} · {DateTime.Now:dd/MM/yyyy HH:mm:ss}").Append(n);
        sb.Append($"Executável: {Environment.ProcessPath}").Append(n);
        sb.Append($"Dados: {PastaDados.Raiz}").Append(n);
        try
        {
            using var proc = Process.GetCurrentProcess();
            sb.Append($"Processo: CPU total {proc.TotalProcessorTime.TotalSeconds:0.0}s · memória privada {proc.PrivateMemorySize64 / 1048576} MB · working set {proc.WorkingSet64 / 1048576} MB").Append(n);
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        sb.Append(n).Append("— Sistema").Append(n);
        sb.Append($"  Windows: {TextoSistema}").Append(n);
        sb.Append($"  Runtime: {TextoRuntime}").Append(n);
        sb.Append(n).Append("— Pastas e fontes de dados").Append(n);
        sb.Append($"  Processos: {ajustes.PastaProcessosEfetiva}").Append(n);
        sb.Append($"  Kit PMVNI: {ajustes.PastaKitEfetiva}").Append(n);
        var qgis = ajustes.PastasQgis;
        var alfresco = ajustes.PastasAlfresco;
        sb.Append($"  Base QGIS · rede: {qgis.Rede} · alternativa: {qgis.Alternativa}").Append(n);
        if (baseImoveis is not null) sb.Append($"    Em uso: {baseImoveis.Inventario.Pasta}").Append(n);
        sb.Append($"  Alfresco · rede: {alfresco.Rede} · alternativa: {alfresco.Alternativa}").Append(n);
        sb.Append($"  Planilha de acompanhamento: {ajustes.PlanilhaAcompanhamento ?? "(não escolhida)"}").Append(n);
        if (planilha is { } pl) sb.Append($"    aba {pl.Aba} · {pl.Linhas.Count} processos · {pl.Colunas.Count} colunas · lida às {pl.LidoEm:HH:mm:ss}").Append(n);
        sb.Append($"  PDF dos despachos: {(Pmvni.Revisao.ConversorWord.Instalado ? "Microsoft Word (principal), " : "")}LibreOffice {ajustes.Soffice ?? "(automático)"}").Append(n);
        return sb.ToString().TrimEnd();
    }

    Task MostrarLicencaPdfJsAsync()
    {
        var licenca = Pmvni.Legislacao.RecursosLegislacao.Ler("pdfjs/LICENSE") is { } b ? Encoding.UTF8.GetString(b) : "Licença não encontrada.";
        using var recurso = typeof(Pmvni.Imoveis.Cotas).Assembly.GetManifestResourceStream("three-LICENSE.txt");
        using var leitor = recurso is null ? null : new StreamReader(recurso);
        var texto = new TextBlock
        {
            Text = """
                Relatórios, legislação e despachos
                PDF.js e PdfPig (Apache-2.0), PDFsharp (MIT). O Editor usa o Microsoft Word (ou, sem ele, o LibreOffice) instalado para converter despachos em PDF.

                Imóveis e mapas
                NetTopologySuite (BSD-3-Clause), Microsoft.Data.Sqlite (MIT), SVG.NET (MS-PL) e Three.js (MIT). As bases cartográficas são lidas da pasta QGIS configurada.

                E-mail · componentes sob a licença MIT
                MailKit 5.2.0, MimeKit.Core 5.2.0 e MimeKit.Cryptography 5.2.0 · Jeffrey Stedfast · © .NET Foundation and Contributors
                BouncyCastle.Cryptography 2.7.0 · © 2000–2026 The Legion of the Bouncy Castle Inc.
                AngleSharp 1.11.4 · © 2013–2027 AngleSharp
                Ical.Net 5.2.4 · © 2007–2026 ical-org
                Microsoft.Data.Sqlite 10.0.14, System.DirectoryServices.Protocols 10.0.14, System.Security.Cryptography.Pkcs e ProtectedData · © Microsoft Corporation. All rights reserved.

                E-mail · componentes sob a licença Apache 2.0
                Noda Time 3.2.2 · Jon Skeet e colaboradores
                SQLitePCLRaw 2.1.13 · © 2014–2024 SourceGear, LLC

                Análise de projetos
                O kit fornece os plugins de análise para ChatGPT, Claude e Antigravity.

                Alvarás e sistemas da Prefeitura
                A consulta lê a planilha do cadastro e integra os acervos GED e Alfresco. As páginas do Essencial, GPI e Alfresco usam o Microsoft Edge WebView2.

                Interface do Editor
                Windows App SDK (WinUI 3), Win2D e .NET. As notificações usam o serviço nativo do Windows.

                Licença MIT · Three.js e componentes de e-mail indicados acima
                """ + Environment.NewLine + leitor?.ReadToEnd() + Environment.NewLine +
                "Licença Apache 2.0 · PDF.js, Noda Time e SQLitePCLRaw" + Environment.NewLine + licenca,
            TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Left,
            IsTextSelectionEnabled = true,
            Style = (Style)Application.Current.Resources["PmvniSecondaryTextStyle"],
        };
        MenuTexto.Aplicar(texto);
        return MostrarDialogoAsync("Componentes e licenças", new ScrollViewer { MaxHeight = 420, Content = texto });
    }

    static Microsoft.UI.Xaml.Media.Imaging.BitmapImage? ImagemDoApp()
    {
        try
        {
            using var recurso = typeof(MainWindow).Assembly.GetManifestResourceStream("Pmvni.App.icone-app.png");
            if (recurso is null) return null;
            using var fluxo = new Windows.Storage.Streams.InMemoryRandomAccessStream();
            using var escrita = System.IO.WindowsRuntimeStreamExtensions.AsStreamForWrite(fluxo);
            recurso.CopyTo(escrita);
            escrita.Flush();
            fluxo.Seek(0);
            var imagem = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage();
            imagem.SetSource(fluxo);
            return imagem;
        }
        catch (Exception e) when (e is IOException or System.Runtime.InteropServices.COMException) { return null; }
    }
}
