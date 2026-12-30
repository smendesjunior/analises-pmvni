using Pmvni.Correio;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    int operacaoProjetosImap;

    void ConectarPaginaProjetosImap(PaginaProjetosImap pagina)
    {
        pagina.Atualizar += async () => await CarregarProjetosImapAsync(pagina);
        pagina.Abrir += async item => await UsarProjetoAsync(pagina, item, AcaoDoProjeto.Abrir);
        pagina.Salvar += async item => await UsarProjetoAsync(pagina, item, AcaoDoProjeto.Salvar);
        pagina.Copiar += async item => await UsarProjetoAsync(pagina, item, AcaoDoProjeto.Copiar);
        pagina.CopiarNome += async item => await UsarProjetoAsync(pagina, item, AcaoDoProjeto.CopiarNome);
        pagina.Excluir += async item => await UsarProjetoAsync(pagina, item, AcaoDoProjeto.Lixeira);
        pagina.EnviarEmail += async item => await UsarProjetoAsync(pagina, item, AcaoDoProjeto.EnviarEmail);
    }

    async Task CarregarProjetosImapAsync(PaginaProjetosImap pagina)
    {
        var operacao = ++operacaoProjetosImap;
        pagina.Ocupado("Consultando a pasta Projetos aprovados…");
        try
        {
            var conta = await AbrirContaProjetosAsync();
            var vias = await conta.ListarProjetosAsync(vidaCorreio.Token);
            if (operacao == operacaoProjetosImap && projetosImapAbertos && !fechada) pagina.Mostrar(vias);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            if (operacao == operacaoProjetosImap && projetosImapAbertos && !fechada)
                pagina.Avisar($"Não foi possível abrir Projetos aprovados. {Erro(e)}");
        }
    }

    enum AcaoDoProjeto { Abrir, Salvar, EnviarEmail, Copiar, CopiarNome, Lixeira }

    async Task UsarProjetoAsync(PaginaProjetosImap pagina, ProjetoImap item, AcaoDoProjeto acao)
    {
        var atual = ++operacaoProjetosImap;
        bool Ativo() => atual == operacaoProjetosImap && !fechada && pagina.IsLoaded && projetosImapAbertos && moduloAtual == Modulo.Relatorios;
        var exibirErro = false;
        try
        {
            var nome = Path.GetFileName(item.Nome);
            if (nome != item.Nome || nome.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                !string.Equals(Path.GetExtension(nome), ".pdf", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("O nome deste PDF é inválido. Atualize a pasta.");
            if (acao == AcaoDoProjeto.Lixeira)
            {
                var via = item.Assinaturas == 2 ? "Via coassinada" : "Primeira via";
                if (!await Perguntas.Atual.ConfirmarAsync("Mover esta via para a lixeira?",
                    $"{nome}\n{via}\n\nApenas esta mensagem com o PDF será movida para a lixeira da conta institucional. O QR continuará registrado e as outras vias serão mantidas.",
                    "Mover para a lixeira", "Cancelar") || !Ativo()) return;
                pagina.Ocupado("Movendo a via selecionada…");
                var conta = await AbrirContaProjetosAsync();
                if (!Ativo()) return;
                await conta.MoverProjetoParaLixeiraAsync(item, vidaCorreio.Token);
                if (Ativo()) await CarregarProjetosImapAsync(pagina);
                return;
            }

            if (acao == AcaoDoProjeto.CopiarNome)
            {
                var pacote = new DataPackage { RequestedOperation = DataPackageOperation.Copy };
                pacote.SetText(nome);
                CopiarDadosProjeto(pacote);
                return;
            }
            string? destino = null;
            if (acao == AcaoDoProjeto.Salvar)
            {
                destino = await Perguntas.Atual.SalvarArquivoAsync(nome, ".pdf");
                if (destino == null || !Ativo()) return;
            }
            pagina.Ocupado("Conferindo a via arquivada…");
            var sessaoImap = await AbrirContaProjetosAsync();
            var pdf = await sessaoImap.BaixarProjetoAsync(item, vidaCorreio.Token);
            if (!Ativo()) return;
            if (destino != null)
            {
                if (!string.Equals(Path.GetExtension(destino), ".pdf", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Escolha um destino com extensão .pdf.");
                var temporario = Path.Combine(Path.GetDirectoryName(destino)!, $".pmvni-{Guid.NewGuid():N}.tmp");
                try
                {
                    await File.WriteAllBytesAsync(temporario, pdf, vidaCorreio.Token);
                    File.Move(temporario, destino, overwrite: true);
                }
                finally { if (File.Exists(temporario)) File.Delete(temporario); }
            }
            else if (acao == AcaoDoProjeto.EnviarEmail)
            {
                await PrepararEmailProjetoAsync(nome, pdf);
            }
            else if (acao == AcaoDoProjeto.Copiar)
            {
                await CopiarArquivoProjetoAsync(nome, pdf);
            }
            else
            {
                await MudarModuloAsync(Modulo.Pdf);
                if (moduloAtual == Modulo.Pdf) await AbrirDocumentoPdfAsync(nome, pdf);
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            if (Ativo())
            {
                pagina.Avisar($"Não foi possível concluir a ação. {Erro(e)}");
                exibirErro = true;
            }
        }
        finally
        {
            if (!exibirErro && !fechada && atual == operacaoProjetosImap) pagina.Ocupado("");
        }
    }

    static void CopiarDadosProjeto(DataPackage pacote)
    {
        if (!Clipboard.SetContentWithOptions(pacote, new ClipboardContentOptions { IsAllowedInHistory = false, IsRoamable = false }))
            throw new IOException("A área de transferência está ocupada. Tente novamente.");
    }

    static async Task CopiarArquivoProjetoAsync(string nome, byte[] pdf)
    {
        // O Explorer precisa de um arquivo real até o usuário substituir o conteúdo da área de transferência.
        var pasta = Directory.CreateTempSubdirectory("PMVNI-copia-");
        var caminho = Path.Combine(pasta.FullName, nome);
        void Limpar()
        {
            try { File.Delete(caminho); pasta.Delete(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        try
        {
            await File.WriteAllBytesAsync(caminho, pdf);
            var arquivo = await StorageFile.GetFileFromPathAsync(caminho);
            var pacote = new DataPackage { RequestedOperation = DataPackageOperation.Copy };
            pacote.SetStorageItems(new IStorageItem[] { arquivo }, true);
            pacote.Destroyed += (_, _) => Limpar();
            CopiarDadosProjeto(pacote);
        }
        catch { Limpar(); throw; }
    }
}
