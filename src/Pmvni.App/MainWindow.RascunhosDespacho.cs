using Microsoft.UI.Xaml.Controls;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    static ContentDialog DialogoRascunhos(ListaRascunhos painel)
    {
        var dialogo = new ContentDialog { Title = "Rascunhos", Content = painel, CloseButtonText = "Fechar" };
        dialogo.Resources["ContentDialogMaxWidth"] = 680d;
        return dialogo;
    }

    bool MesmoDespacho(FichaRascunho item) =>
        novo is { SoPdf: false, Processo: { } p } s && s.Tipo == item.Tipo &&
        string.Equals(Path.TrimEndingDirectorySeparator(p.Pasta), Path.TrimEndingDirectorySeparator(item.PastaProcesso),
            StringComparison.OrdinalIgnoreCase);

    // Uma troca de relatório bloqueada mantém o vínculo ao salvamento anterior, mas deixa a folha
    // vazia em Origem. A ação de retomar precisa reabri-la e o descarte continua protegido pelo hash.
    bool RascunhoVinculado(FichaRascunho item) =>
        MesmoDespacho(item) && novo?.Salvamento?.Sha256 == item.Sha256;

    bool RascunhoEmEdicao(FichaRascunho item) =>
        RascunhoVinculado(item) && novo is { Rascunho: not null } s &&
        string.Equals(s.CaminhoPacote, item.Relatorio, StringComparison.OrdinalIgnoreCase);

    async Task MostrarRascunhosAsync()
    {
        if (novo is { Gravando: true } or { Preparando: true }) return;
        if (IaRespondendo || N.GrupoAguardandoIa)
        {
            MostrarMensagem(InfoBarSeverity.Informational, "Ajuste em andamento", "Aguarde a resposta da IA ou cancele o ajuste antes de trocar de rascunho.");
            return;
        }
        if (novo is { } s && !await ResolverJanelaDoDespachoAsync(s)) return;
        var pesquisa = "";
        while (!fechada && moduloAtual == Modulo.Despachos)
        {
            var leitura = await Task.Run(() => RascunhosGuardados.Listar(RaizRascunhos));
            if (fechada) return;
            var painel = new ListaRascunhos();
            var avulsa = PastaSemProcesso;
            painel.Carregar(leitura.Itens.Select(i => new LinhaRascunho(i, RascunhoEmEdicao(i),
                string.Equals(Path.TrimEndingDirectorySeparator(i.PastaProcesso), avulsa, StringComparison.OrdinalIgnoreCase))).ToList(),
                leitura.Avisos.Count > 0, pesquisa);
            var dialogo = DialogoRascunhos(painel);
            LinhaRascunho? escolha = null;
            var descartar = false;
            painel.Escolheu += (linha, apagar) =>
            {
                if (escolha is not null) return;
                escolha = linha;
                descartar = apagar;
                dialogo.Hide();
            };
            await filaDialogos.MostrarAsync(dialogo, Glifos.Recentes);
            if (escolha is null || fechada) return;
            var item = escolha.Ficha;
            pesquisa = painel.Pesquisa;
            if (!descartar)
            {
                if (escolha.Atual && RascunhoEmEdicao(item)) return;
                if (RascunhosGuardados.Ler(RaizRascunhos, item.PastaProcesso, item.Tipo)?.Ficha.Sha256 != item.Sha256)
                {
                    await Perguntas.Atual.InformarAsync("O rascunho mudou", "Confira a lista atualizada antes de retomar.");
                    continue;
                }
                await AbrirNovoDespachoAsync(item.Tipo, item);
                return;
            }

            var vinculado = escolha.Atual || RascunhoVinculado(item);
            var aviso = vinculado ? "O despacho aberto será fechado. " : "";
            if (!await Perguntas.Atual.ConfirmarAsync("Descartar este rascunho?",
                $"{escolha.Titulo}\n{escolha.Nome}\n{escolha.Data}\n\n{aviso}Só esta cópia local será apagada. Os arquivos do processo serão mantidos.",
                "Descartar", "Cancelar", destrutiva: true)) continue;
            if (fechada) return;
            // A edição pode ter recebido uma última mensagem da folha enquanto se abria a lista.
            if (vinculado && (!RascunhoVinculado(item) || novo is null || !GuardarRascunho(novo) || novo.Salvamento?.Sha256 != item.Sha256)
                || !RascunhosGuardados.Descartar(RaizRascunhos, item))
            {
                await Perguntas.Atual.InformarAsync("Não foi possível descartar", "O rascunho mudou ou está inacessível. Confira a lista atualizada.");
                continue;
            }
            // Não passe pela saída normal, que salvaria novamente o que o usuário acabou de descartar.
            if (vinculado) FecharNovoDespacho();
        }
    }
}
