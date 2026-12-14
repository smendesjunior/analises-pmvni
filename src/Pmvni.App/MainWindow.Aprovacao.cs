using Microsoft.UI.Xaml.Controls;
using Pmvni.Revisao;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    async Task EmitirProcessoAprovadoAsync()
    {
        var arquivos = await Perguntas.Atual.AbrirArquivosAsync(".pdf");
        if (arquivos.Count == 0) return;
        var pessoal = ajustes.AssinaturaConfigurada;
        var (certificado, desistir) = await PrepararAssinaturaAsync();
        using var signatario = certificado;
        if (desistir) return;
        if (signatario is null)
        {
            MostrarMensagem(InfoBarSeverity.Warning, "Assinatura digital", CertificadoDoSetor.Indisponivel);
            return;
        }
        if (pessoal && signatario.Certificado.SubjectName.RawData.AsSpan().SequenceEqual(signatario.Certificado.IssuerName.RawData))
        {
            MostrarMensagem(InfoBarSeverity.Warning, "Certificado ICP-Brasil",
                "O certificado configurado é autoemitido. Selecione um certificado pessoal ICP-Brasil nos Ajustes.");
            return;
        }
        var agora = AgoraDaAssinatura();
        var revisadas = new List<(string Caminho, byte[] Desenhada, int Pagina, int Quantidade, string Peticao)>();
        foreach (var caminho in arquivos)
        {
            var nome = Path.GetFileName(caminho);
            var peticao = PeticaoDaPrancha.Identificar(caminho);
            var original = await File.ReadAllBytesAsync(caminho);
            var desenhada = await Task.Run(() => CertificacaoPrancha.AplicarRodapeInstitucional(original, agora));
            int quantidade = 0, pagina;
            do
            {
                var marca = await JanelaAprovacao.SelecionarAsync(desenhada, nome, TemaAtual);
                if (marca is null) return;
                if (peticao is null)
                {
                    peticao = await Perguntas.Atual.PedirTextoAsync("Petição da prancha", $"Número da petição de {nome}", "");
                    if (string.IsNullOrWhiteSpace(peticao)) return;
                    peticao = peticao.Trim();
                }
                pagina = marca.Pagina;
                desenhada = await Task.Run(() => CarimboAprovado.Desenhar(desenhada, pagina, marca.X, marca.Y, peticao,
                    signatario, agora, marca.Observacoes, marca.Bloco, marca.TemCarimbo, ajustes.MostrarCertificadoCarimbo,
                    pessoal ? ajustes.ProfissionalMatricula : null, marca.LarguraCarimbo));
                quantidade++;
                var escolha = await JanelaAprovacao.RevisarAsync(desenhada, nome, pagina, TemaAtual);
                if (escolha is null) return;
                if (escolha == false) break;
            } while (true);
            revisadas.Add((caminho, desenhada, pagina, quantidade, peticao));
        }
        var pasta = await Perguntas.Atual.EscolherPastaAsync();
        if (pasta is null) return;
        var marcacoes = new List<(string Nome, string Destino, byte[] Desenhada, int Pagina, int Quantidade, string Peticao, bool Substituir)>();
        var origens = arquivos.Select(Path.GetFullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var destinos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        const string sufixo = " - APROVADO - PARA COASSINATURA.PDF";
        foreach (var revisada in revisadas)
        {
            var nome = Path.GetFileNameWithoutExtension(revisada.Caminho);
            var destino = Path.GetFullPath(Path.Combine(pasta, nome.ToUpperInvariant() + sufixo));
            if (origens.Contains(destino) || !destinos.Add(destino))
                throw new IOException("Dois arquivos da seleção têm o mesmo destino. Escolha arquivos com nomes distintos.");
            var substituir = File.Exists(destino);
            if (substituir && !await Perguntas.Atual.ConfirmarAsync("Substituir a cópia aprovada?", destino, "Substituir", "Cancelar")) return;
            marcacoes.Add((nome, destino, revisada.Desenhada, revisada.Pagina, revisada.Quantidade, revisada.Peticao, substituir));
        }
        var resumo = string.Join(Environment.NewLine, marcacoes.Select(i => $"{i.Nome} · petição {i.Peticao} · {i.Quantidade} marcação(ões)"));
        if (!await Perguntas.Atual.ConfirmarAsync("Emitir as pranchas aprovadas?",
            $"{pasta}\n\n{resumo}\n\nPrimeira assinatura: {signatario.Info.Titular}. O PDF ficará disponível para coassinatura.",
            "Emitir", "Cancelar", false)) return;
        int emitidas = 0;
        var preparadas = new List<(string Temporario, string Destino, bool Substituir)>();
        try
        {
            foreach (var item in marcacoes)
            {
                // A revisão pode levar tempo. Confira a validade e date cada assinatura no momento de assinar.
                var quando = AgoraDaAssinatura();
                var bytes = await Task.Run(() =>
                    CarimboAprovado.Assinar(item.Desenhada, item.Pagina, signatario, quando).Pdf);
                var temporario = Path.Combine(pasta, $".PMVNI-{Guid.NewGuid():N}.TMP");
                preparadas.Add((temporario, item.Destino, item.Substituir));
                await File.WriteAllBytesAsync(temporario, bytes);
            }
            foreach (var item in preparadas)
            {
                File.Move(item.Temporario, ArquivoGerado.Caminho(item.Destino), item.Substituir);
                emitidas++;
            }
        }
        catch
        {
            NotificacoesWindows.Mostrar(AssuntoAviso.Pranchas, "Emissão de pranchas interrompida",
                $"{emitidas} de {marcacoes.Count} PDF(s) gravados. Confira a pasta de destino antes de repetir a emissão.");
            throw;
        }
        finally
        {
            // A limpeza não pode trocar o resultado: em pasta de rede o Delete falha depois de tudo emitido.
            foreach (var item in preparadas)
                try { File.Delete(item.Temporario); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { RegistroErros.Gravar("aprovacao.temporario", e); }
        }
        MostrarMensagem(InfoBarSeverity.Success, "Processo aprovado", $"{preparadas.Count} PDF(s) para coassinatura em {pasta}.");
        NotificacoesWindows.Mostrar(AssuntoAviso.Pranchas, "Pranchas prontas para coassinatura", preparadas.Count == 1
            ? "A prancha aprovada foi gravada em PDF."
            : $"{preparadas.Count} pranchas aprovadas foram gravadas em PDF.");
    }
}
