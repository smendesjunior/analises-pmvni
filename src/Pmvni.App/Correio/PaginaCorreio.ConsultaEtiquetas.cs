using Microsoft.UI.Xaml.Controls;
using Pmvni.Correio;

namespace Pmvni.App;

public sealed partial class PaginaCorreio
{
    // null indica uma consulta completa. Manter o motivo até a próxima
    // consulta evita voltar a "Consultando" ao filtrar uma lista incompleta.
    string? situacaoEtiqueta;
    const string EtiquetaIncompleta = "Consulta incompleta. Use Atualizar para tentar novamente.";
    Dictionary<Chave, Resumo>? chegadasNaConsulta;

    void ReceberNaEtiqueta(Resumo mensagem)
    {
        if (chegadasNaConsulta is { } pendentes)
        {
            if (pendentes.TryGetValue(mensagem.Chave, out var anterior) && anterior.ModSeq > mensagem.ModSeq) return;
            pendentes[mensagem.Chave] = mensagem;
            return;
        }
        var indice = resumos.FindIndex(m => m.Chave == mensagem.Chave);
        if (indice < 0) resumos.Add(mensagem);
        else
        {
            var atual = resumos[indice];
            if (atual == mensagem || atual.ModSeq > mensagem.ModSeq) return;
            resumos[indice] = mensagem;
        }
        Reagrupar();
    }

    async Task CarregarEtiquetaAsync(EtiquetaAnalista marca, CancellationToken ct)
    {
        ListaVazia.Text = situacaoEtiqueta = "Consultando a etiqueta no servidor…";
        var chegadas = chegadasNaConsulta = new Dictionary<Chave, Resumo>();
        // Uma mensagem entregue por IDLE pode também vir em qualquer página.
        // Mescle apenas ao concluir a consulta, sem varrer os lotes anteriores a cada página.
        void IncorporarChegadas()
        {
            if (!ReferenceEquals(chegadasNaConsulta, chegadas)) return;
            chegadasNaConsulta = null;
            if (chegadas.Count == 0) return;
            for (int i = 0; i < resumos.Count; i++)
                if (chegadas.Remove(resumos[i].Chave, out var nova) && nova.ModSeq > resumos[i].ModSeq)
                    resumos[i] = nova;
            resumos.AddRange(chegadas.Values);
        }
        var avisos = new List<string>();
        // Os lotes são incrementais e não repetem chaves. Entregar cedo a primeira
        // página e limitar o custo de reordenar a lista à medida que ela cresce.
        int apresentadas = 0;
        try
        {
            var sessao = central.Sessao(marca.ContaId);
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
            IncorporarChegadas();
            situacaoEtiqueta = avisos.Count == 0 ? null : EtiquetaIncompleta;
            Reagrupar();
            if (situacaoEtiqueta != null)
            {
                Informar("Resultado parcial. " + string.Join(" ", avisos.Take(2)) + " Use Atualizar para tentar novamente.",
                    InfoBarSeverity.Warning);
            }
            else if (consultadas.GetValueOrDefault(marca.ContaId) is { Contando: false })
                AgendarContagem(marca.ContaId);
        }
        catch
        {
            if (Ativa && transicao?.Token == ct)
            {
                situacaoEtiqueta = ct.IsCancellationRequested
                    ? "Consulta interrompida. Use Atualizar para tentar novamente." : EtiquetaIncompleta;
                IncorporarChegadas();
                Reagrupar();
            }
            throw;
        }
        finally
        {
            if (ReferenceEquals(chegadasNaConsulta, chegadas)) chegadasNaConsulta = null;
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
