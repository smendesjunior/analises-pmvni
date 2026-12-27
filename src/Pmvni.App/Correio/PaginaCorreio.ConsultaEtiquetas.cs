using Microsoft.UI.Xaml.Controls;
using Pmvni.Correio;

namespace Pmvni.App;

public sealed partial class PaginaCorreio
{
    bool etiquetaPendente;

    async Task CarregarEtiquetaAsync(EtiquetaAnalista marca, CancellationToken ct)
    {
        var sessao = central.Sessao(marca.ContaId);
        etiquetaPendente = true;
        ListaVazia.Text = "Consultando a etiqueta no servidor…";
        var avisos = new List<string>();
        // Os lotes são incrementais e não repetem chaves. Entregar cedo a primeira
        // página e limitar o custo de reordenar a lista à medida que ela cresce.
        int apresentadas = 0;
        try
        {
            await foreach (var lote in ConsultaDeEtiquetas.BuscarAsync(sessao, marca, ct))
            {
                ct.ThrowIfCancellationRequested();
                if (!central.Ativa(marca.ContaId) || !ReferenceEquals(sessao, central.Sessao(marca.ContaId)))
                    throw new InvalidOperationException("A conta mudou. Reabra a etiqueta.");
                avisos.AddRange(lote.Avisos);
                resumos.AddRange(lote.Itens);
                if (resumos.Count > 0 && (apresentadas == 0 ||
                    resumos.Count - apresentadas >= Math.Max(Buscador.PorPagina, apresentadas / 2)))
                {
                    Reagrupar();
                    apresentadas = resumos.Count;
                    Situacao.Text = $"Consultando a etiqueta no servidor…  ·  {linhas.Count:N0} resultados";
                }
            }
            ct.ThrowIfCancellationRequested();
            etiquetaPendente = avisos.Count != 0;
            Reagrupar();
            if (etiquetaPendente)
            {
                if (linhas.Count == 0) ListaVazia.Text = "Consulta incompleta. Use Atualizar para tentar novamente.";
                Informar("Resultado parcial. " + string.Join(" ", avisos.Take(2)) + " Use Atualizar para tentar novamente.",
                    InfoBarSeverity.Warning);
            }
            else if (consultadas.GetValueOrDefault(marca.ContaId) is { Contando: false })
                AgendarContagem(marca.ContaId);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            if (Ativa && transicao?.Token == ct)
            {
                if (linhas.Count == 0) ListaVazia.Text = "Consulta interrompida. Use Atualizar para tentar novamente.";
                AtualizarTotais();
            }
            throw;
        }
    }

    void ExibirContagem(string id, IEnumerable<LinhaPastaEmail> linhasDaConta)
    {
        var contagens = central.Ativa(id) && estados.GetValueOrDefault(id)?.Online != false &&
            consultadas.TryGetValue(id, out var consulta) && ReferenceEquals(consulta.Sessao, central.Sessao(id))
            ? consulta.NaoLidasPorEtiqueta : null;
        foreach (var linha in linhasDaConta)
            if (linha.Etiqueta is { } etiqueta && linha.ContaId == id)
                linha.AtualizarContagem(contagens?.GetValueOrDefault(etiqueta.Chave));
    }

    void AgendarContagem(string id)
    {
        if (!Ativa || !consultadas.TryGetValue(id, out var consulta) || !central.Ativa(id) ||
            !ReferenceEquals(consulta.Sessao, central.Sessao(id))) return;
        if (estados.GetValueOrDefault(id)?.Online == false)
        {
            consulta.NaoLidasPorEtiqueta = null;
            return;
        }
        if (consulta.Contando) { consulta.Recontar = true; return; }
        _ = ContarEtiquetasAsync(id, consulta, vida.Token);
    }

    async Task ContarEtiquetasAsync(string id, ConsultaPastas consulta, CancellationToken ct)
    {
        bool Vigente() => Ativa && ReferenceEquals(consultadas.GetValueOrDefault(id), consulta) &&
            central.Ativa(id) && ReferenceEquals(consulta.Sessao, central.Sessao(id)) &&
            estados.GetValueOrDefault(id)?.Online != false;
        consulta.Contando = true;
        try
        {
            do
            {
                // Uma atualização por conta para todas as etiquetas. Aguardar uma
                // rajada de IDLE/leituras sem cancelar um comando IMAP em trânsito.
                await Task.Delay(400, ct);
                if (!Vigente()) return;
                consulta.Recontar = false;
                var pastasAtuais = PastasDe(id);
                var opcoes = Opcoes;
                if (pastasAtuais.Count == 0 || !etiquetasLaterais.TryGetValue(id, out var catalogo) ||
                    catalogo.Linhas().Length == 0) return;
                try
                {
                    var valores = await Task.Run(() =>
                        ConsultaDeEtiquetas.ContarAsync(consulta.Sessao, pastasAtuais, opcoes, ct), ct);
                    if (!Vigente()) return;
                    if (consulta.Recontar) continue;
                    consulta.NaoLidasPorEtiqueta = valores;
                }
                catch (Exception) when (!ct.IsCancellationRequested)
                {
                    if (!Vigente()) return;
                    if (consulta.Recontar) continue;
                    // Uma pasta sem resposta não equivale a zero não lidas.
                    consulta.NaoLidasPorEtiqueta = null;
                    Informar("Não foi possível conferir as não lidas por etiqueta. Use Atualizar para tentar novamente.",
                        InfoBarSeverity.Warning);
                }
                if (Pastas.ItemsSource is IEnumerable<LinhaPastaEmail> itens) ExibirContagem(id, itens);
            } while (consulta.Recontar);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        finally { consulta.Contando = false; }
    }
}
