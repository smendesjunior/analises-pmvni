using Microsoft.UI.Xaml.Controls;
using Pmvni.Composicao.Web;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    internal async Task ExportarPreferenciasAsync()
    {
        var destino = await Perguntas.Atual.SalvarArquivoAsync(Ajustes.NomePreferencias, ".json");
        if (string.IsNullOrWhiteSpace(destino) || fechada) return;
        try
        {
            var arquivo = ajustes.ExportarPreferencias();
            await Task.Run(() => Ajustes.GravarPreferencias(destino, arquivo));
            var opcoes = arquivo["preferencias"]!.AsObject();
            var aviso = opcoes.ContainsKey("modelo_cad") && opcoes.ContainsKey("modelo_pdf")
                ? "" : " Modelos fora do catálogo interno ficaram neste computador.";
            MostrarMensagem(InfoBarSeverity.Success, "Preferências exportadas",
                $"{opcoes.Count} opções salvas em {Path.GetFileName(destino)}." + aviso);
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            MostrarMensagem(InfoBarSeverity.Error, "Preferências não exportadas", Erro(e));
        }
    }

    internal async Task ImportarPreferenciasAsync()
    {
        var caminho = await Perguntas.Atual.AbrirArquivoAsync(".json");
        if (string.IsNullOrWhiteSpace(caminho) || fechada) return;
        Ajustes.ImportacaoPreferencias plano;
        try
        {
            var arquivo = await Task.Run(() => Ajustes.LerPreferencias(caminho));
            if (fechada) return;
            plano = ajustes.PrepararImportacao(arquivo);
            if (plano.Quantidade == 0)
            {
                MostrarMensagem(InfoBarSeverity.Informational, "Preferências conferidas", plano.Resumo);
                return;
            }
            var titulo = plano.Quantidade == 1 ? "Importar uma preferência?" : $"Importar {plano.Quantidade} preferências?";
            if (!await plano.AplicarAsync(PastaDados.Itinerante, async resumo =>
                await Perguntas.Atual.ConfirmarAsync(titulo, "Só as opções abaixo vão mudar.\n\n" + resumo,
                    "Importar", "Cancelar") && !fechada)) return;
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            MostrarMensagem(InfoBarSeverity.Error, "Preferências não importadas", Erro(e));
            return;
        }

        InformarGravacaoDosAjustes(null);
        try
        {
            if (plano.Muda("tema")) AplicarTemaDosAjustes();
            AparenciaDoMotor.Definir(ajustes);
            if (plano.Muda("visual_whatsapp")) ConfigurarVisualWhatsApp();
            if (plano.Muda("intervalo_autosave_s")) ReiniciarAutosave();
            SincronizarAjustes();
            if (plano.Muda("faixa_rotulos") || plano.Muda("trilho_expandido")) AplicarLargura(Raiz.ActualWidth);
            if (plano.Muda("mostrar_certificado_despacho") || plano.Muda("mostrar_certificado_carimbo")) MostrarAssinaturaNosAjustes();
            if (plano.Muda("modelo_pdf")) AtualizarModeloPdf();
            if (plano.Muda("acompanhamento_resumo")) AjustarResumo();
            if (plano.Muda("plugin_da_analise")) AtualizarBotoesNR();
            if (plano.Muda("lista_secoes")) MontarSecoes();
            if (plano.Muda("recentes_max")) AtualizarRecentes();
            AplicarListasDosAjustes();
            SincronizarPastas();
            AtualizarComandos();
            if (sessao is { Atual: { } relatorio } s)
            {
                if (plano.Muda("avisos_layout")) MostrarRecomposicao(relatorio);
                if (plano.Muda("marcas_revisao")) await s.EnviarEstadoAsync();
            }
        }
        catch (Exception e)
        {
            RegistroErros.Gravar("ajustes.preferencias", e);
            MostrarMensagem(InfoBarSeverity.Warning, "Preferências salvas", "Reabra o Editor para concluir a atualização da tela.");
            return;
        }
        MostrarMensagem(InfoBarSeverity.Success, "Preferências importadas", plano.AoReabrir
            ? "Algumas opções valem ao reabrir o Editor. Você pode reiniciar agora ou continuar trabalhando."
            : "As opções confirmadas foram salvas.");
        if (plano.AoReabrir && !fechada && !Autoteste.Ativo && moduloAtual == Modulo.Ajustes)
        {
            var reiniciar = new Button { Content = "Reiniciar agora" };
            IconeDeAcao.SetGlifo(reiniciar, Glifos.Atualizar);
            Dicas.Aplicar(reiniciar, "Reiniciar agora", "Fecha e reabre o Editor para aplicar as preferências.");
            reiniciar.Click += (_, _) => ReiniciarEditor();
            AvisoDoModulo.ActionButton = reiniciar;
        }
    }
}
