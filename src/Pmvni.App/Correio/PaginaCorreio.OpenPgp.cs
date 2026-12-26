using System.Security.Cryptography;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Correio;
using Pmvni.Correio.Composicao;

namespace Pmvni.App;

public sealed partial class PaginaCorreio
{
    async Task ChavesOpenPgpAsync(Conta conta)
    {
        var catalogo = new ChavesOpenPgp(central.Cofre, conta.Id);
        var ct = vida.Token;
        while (Ativa && !ct.IsCancellationRequested)
        {
            var chaves = await catalogo.ListarAsync(ct);
            var acoes = new List<string> { "Importar chave pessoal protegida", "Importar chave pública de contato" };
            if (chaves.Length > 0) acoes.AddRange(["Exportar chave pública", "Exportar cópia pessoal protegida", "Remover deste computador"]);
            var acao = Escolha("Ação", acoes);
            var remetentes = Enderecamento.Identidades(conta).Select(i => i.Endereco).ToArray();
            var identidade = Escolha("Identidade da conta", remetentes);
            var email = new TextBox { Header = "Endereço do contato", PlaceholderText = "nome@exemplo.org" };
            var chave = Escolha("Chave confirmada", chaves.Select(c => $"{c.Endereco} · {(c.Privada ? "pessoal" : "pública")} · {c.Impressao[^12..]}"));
            var resumo = Legenda("");
            resumo.IsTextSelectionEnabled = true;

            void Atualizar()
            {
                identidade.Visibility = Ver(acao.SelectedIndex == 0);
                email.Visibility = Ver(acao.SelectedIndex == 1);
                chave.Visibility = Ver(acao.SelectedIndex >= 2);
                resumo.Text = acao.SelectedIndex switch
                {
                    0 => "Selecione um arquivo próprio, protegido por senha. Depois de importar, escolha a chave em Identidades.",
                    1 => "Confirme a impressão digital completa com o contato por outro canal antes de importar.",
                    _ when chave.SelectedIndex >= 0 => chaves[chave.SelectedIndex].Descricao,
                    _ => ""
                };
            }
            acao.SelectionChanged += (_, _) => Atualizar();
            chave.SelectionChanged += (_, _) => Atualizar();
            Atualizar();
            var campos = Campos(Legenda(conta.Endereco, true), acao, identidade, email, chave, resumo,
                Legenda($"{chaves.Length} chave(s) nesta conta. O Editor usa apenas os arquivos que você selecionar."));
            if (!await PerguntarAsync("Chaves OpenPGP", campos, "Continuar", "Fechar", Glifos.Certificado)) return;
            if (acao.SelectedIndex is 0 or 1)
            {
                bool pessoal = acao.SelectedIndex == 0;
                if (pessoal && identidade.SelectedIndex < 0) continue;
                string endereco = pessoal ? remetentes[identidade.SelectedIndex] : email.Text.Trim();
                if (await dialogos.AbrirArquivoAsync(".asc;.pgp;.gpg;.key;.pub") is not { } caminho) continue;
                await using var arquivo = new FileStream(caminho, FileMode.Open, FileAccess.Read, FileShare.Read, 16384, true);
                var dados = await catalogo.ExaminarAsync(arquivo, endereco, pessoal, ct);
                string usos = string.Join(" e ", new[] { dados.Assina ? "assinatura" : "", dados.Cifra ? "criptografia" : "" }
                    .Where(s => s.Length > 0));
                bool atualizar = dados.Substitui != null;
                string aviso = atualizar ? "Esta cópia substituirá a chave de mesma impressão já guardada. Preserve seu arquivo anterior." :
                    "Compare os grupos acima com a impressão recebida por outro canal.";
                if (!await PerguntarAsync("Conferir impressão digital", Campos(
                    Legenda(pessoal ? "Chave pessoal protegida" : "Chave pública de contato", true),
                    new TextBlock { Text = dados.Descricao, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true },
                    Legenda("Uso permitido para " + usos + "."), Legenda(aviso)),
                    atualizar ? "Confirmar e atualizar" : "Confirmar e importar", glifo: Glifos.Certificado)) continue;
                await catalogo.ImportarAsync(arquivo, dados, ct);
                if (pessoal && await ConfirmarAsync("Selecionar para envio?", "Configure a proteção da identidade " + endereco +
                    ". Você também pode fazer isso depois em Identidades.", "Editar identidade"))
                {
                    await IdentidadesAsync(conta, endereco);
                    return;
                }
                Informar("Chave OpenPGP confirmada para " + endereco, InfoBarSeverity.Success);
                return;
            }
            if (chave.SelectedIndex < 0) continue;
            var escolhida = chaves[chave.SelectedIndex];
            if (acao.SelectedIndex == 4)
            {
                if (escolhida.Privada && Opcoes.SegurancaIdentidades.Any(s => s.ContaId == conta.Id && s.ImpressaoOpenPgp == escolhida.Impressao))
                    throw new AvisoComposicao("Esta chave está em uso. Escolha outro método ou chave para a identidade antes de removê-la.");
                if (!await ConfirmarAsync("Remover esta chave OpenPGP?", escolhida.Descricao +
                    (escolhida.Privada ? "\n\nSem a chave pessoal, você pode perder o acesso a mensagens e rascunhos. Confira sua cópia protegida antes de remover." :
                    "\n\nA conferência de assinaturas e a criptografia para este contato precisarão de outra chave confirmada."), "Remover")) continue;
                await catalogo.RemoverAsync(escolhida, ct);
                Informar("Chave removida deste computador.");
                return;
            }
            bool privada = acao.SelectedIndex == 3;
            if (privada && !escolhida.Privada) throw new AvisoComposicao("Escolha uma chave pessoal protegida.");
            if (!await ConfirmarAsync(privada ? "Exportar cópia pessoal protegida?" : "Exportar chave pública?",
                escolhida.Descricao + (privada ? "\n\nA cópia mantém a senha original. Guarde-a em local privado e nunca a envie a um contato." :
                "\n\nO arquivo incluirá os dados públicos da chave, inclusive outros endereços certificados."), "Escolher destino")) continue;
            await SalvarArquivoAsync((privada ? "pessoal-protegida-" : "publica-") + escolhida.Impressao[^12..] + ".asc", async (destino, token) =>
            {
                var dados = await catalogo.ExportarAsync(escolhida, privada, token);
                try { await destino.WriteAsync(dados, token); }
                finally { CryptographicOperations.ZeroMemory(dados); }
            }, ct);
            return;
        }
    }
}
