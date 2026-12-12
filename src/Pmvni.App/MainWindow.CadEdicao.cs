using System.Text.Json;
using Pmvni.App.Cad;

namespace Pmvni.App;

/// <summary>CAD › Editar: desfazer e refazer, excluir, mover, copiar e girar, mais os alternadores Encaixe e Ortogonal.
/// <para>A página (<c>Recursos\cad-edicao.js</c>) cuida do clique, do encaixe e da prévia; a alteração é sempre feita aqui, no
/// <see cref="DocumentoCad"/> (<c>Cad\EdicaoCad.cs</c>), dentro da trava de operação de <c>AoReceberCad</c>: a página manda
/// <c>{tipo:"edicao", op, ids, …}</c>, o app altera o documento, reenvia o modelo e responde <c>{tipo:"edicao", mensagem,
/// selecionar}</c>. Falha: a exceção sobe para <c>AoReceberCad</c>, que responde <c>erro</c> (a página sai de "ocupada").</para></summary>
public sealed partial class MainWindow
{
    /// <summary>O que a página informa em <c>estado.edicao</c>: os alternadores, o comando em andamento e o que a seleção permite.</summary>
    readonly record struct EstadoEdicaoCad(bool Encaixe, bool Ortogonal, string? Ferramenta, bool Mover, bool Girar, bool Excluir);

    EstadoEdicaoCad edicaoCad = new(true, false, null, false, false, false);

    /// <summary>Chamado por <c>AplicarEstadoCad</c> a cada mensagem <c>estado</c> da página.</summary>
    void AplicarEstadoEdicaoCad(JsonElement m)
    {
        if (!m.TryGetProperty("edicao", out var e) || e.ValueKind != JsonValueKind.Object) return;
        static bool Sim(JsonElement o, string nome) => o.TryGetProperty(nome, out var v) && v.ValueKind == JsonValueKind.True;
        var ferramenta = e.TryGetProperty("ferramenta", out var f) && f.ValueKind == JsonValueKind.String ? f.GetString() : null;
        edicaoCad = new(Sim(e, "encaixe"), Sim(e, "ortogonal"), ferramenta, Sim(e, "movel"), Sim(e, "giravel"), Sim(e, "excluivel"));
    }

    static bool EhComandoDeEdicaoCad(string id) => id is ComandosApp.CadMoverEntidade or ComandosApp.CadEditarDesfazer
        or ComandosApp.CadEditarRefazer or ComandosApp.CadEditarExcluir or ComandosApp.CadEditarCopiar or ComandosApp.CadEditarGirar
        or ComandosApp.CadEditarEncaixe or ComandosApp.CadEditarOrtogonal;

    /// <summary>Usado por <c>HabilitarFaixaCad</c> (com desenho aberto e sem operação em andamento): se o comando vale agora e, se
    /// não vale, o motivo que vai para a dica do botão.</summary>
    (bool Sim, string Motivo) EstadoComandoEdicaoCad(string id)
    {
        if (id is ComandosApp.CadEditarEncaixe or ComandosApp.CadEditarOrtogonal) return (true, "");
        if (!estadoCad.Principal) return (false, "Volte ao desenho atual (Página Inicial › Ver revisão).");
        var historico = documentoCad?.Historico() ?? (false, false);
        return id switch
        {
            ComandosApp.CadEditarDesfazer => (historico.Desfazer, "Não há alteração para desfazer."),
            ComandosApp.CadEditarRefazer => (historico.Refazer, "Não há alteração para refazer."),
            ComandosApp.CadEditarExcluir => (edicaoCad.Excluir, "Selecione entidades fora de camada travada. Janelas de layout não são excluídas."),
            ComandosApp.CadEditarGirar => (edicaoCad.Girar, "Selecione entidades fora de camada travada e de plano inclinado. Alguns tipos não giram."),
            _ => (edicaoCad.Mover, "Selecione entidades fora de camada travada e de plano inclinado."),
        };
    }

    /// <summary>Usado por <c>HabilitarFaixaCad</c>: Encaixe e Ortogonal aparecem ligados enquanto valem; Mover, Copiar e Girar,
    /// enquanto o comando espera os cliques no desenho.</summary>
    void LigarFaixaEdicaoCad(bool aberto)
    {
        Faixa.Ligar(ComandosApp.CadEditarEncaixe, aberto && edicaoCad.Encaixe);
        Faixa.Ligar(ComandosApp.CadEditarOrtogonal, aberto && edicaoCad.Ortogonal);
        Faixa.Ligar(ComandosApp.CadMoverEntidade, aberto && edicaoCad.Ferramenta == "mover");
        Faixa.Ligar(ComandosApp.CadEditarCopiar, aberto && edicaoCad.Ferramenta == "copiar");
        Faixa.Ligar(ComandosApp.CadEditarGirar, aberto && edicaoCad.Ferramenta == "girar");
    }

    /// <summary>Mensagem <c>edicao</c> da página, já dentro da trava de operação e com um desenho aberto.</summary>
    async Task ExecutarEdicaoCadAsync(JsonElement msg)
    {
        if (documentoCad is not { } doc) { EnviarCad(new { tipo = "cancelado", mensagem = "Abra um desenho antes." }); return; }
        var op = msg.TryGetProperty("op", out var nome) && nome.ValueKind == JsonValueKind.String ? nome.GetString() : null;
        var ids = msg.TryGetProperty("ids", out var lista) && lista.ValueKind == JsonValueKind.Array
            ? lista.EnumerateArray().Where(v => v.ValueKind == JsonValueKind.String).Select(v => v.GetString()!).ToArray()
            : Array.Empty<string>();
        double Numero(string campo) => msg.TryGetProperty(campo, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : double.NaN;
        double dx = Numero("dx"), dy = Numero("dy"), cx = Numero("cx"), cy = Numero("cy"), graus = Numero("graus");
        ResultadoEdicaoCad resultado;
        try
        {
            resultado = await Task.Run(() => op switch
            {
                "desfazer" => doc.Desfazer(),
                "refazer" => doc.Refazer(),
                "excluir" => doc.Excluir(ids),
                "mover" => doc.Transladar(ids, dx, dy),
                "copiar" => doc.Copiar(ids, dx, dy),
                "girar" => doc.Girar(ids, cx, cy, graus),
                _ => throw new InvalidOperationException("Operação de edição desconhecida."),
            });
        }
        catch (InvalidOperationException ex) when (ex.InnerException != null && ReferenceEquals(documentoCad, doc))
        {
            // Desfazer ou refazer que parou no meio (EdicaoCad.Percorrer): o documento pode ter mudado em parte. A página recebe o
            // modelo como ficou, para mostrar o mesmo que será gravado, e a mensagem de erro segue para AoReceberCad.
            cadModificado = true;
            await MostrarDocumentoCadAsync(doc, false, true);
            throw;
        }
        // Desfazer até o ponto gravado deixa o desenho igual ao arquivo: o aviso "Alterações não gravadas" some.
        cadModificado = !doc.NoPontoGravado;
        await MostrarDocumentoCadAsync(doc, false, true);
        EnviarCad(new { tipo = "edicao", mensagem = resultado.Mensagem, selecionar = resultado.Ids });
    }
}
