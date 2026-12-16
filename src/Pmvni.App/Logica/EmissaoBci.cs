using System.Text.Json;

namespace Pmvni.App;

internal static class EmissaoBci
{
    // Aguardar o estado do botão evita o atraso fixo e o clique durante a troca de aba.
    // O segundo clique só é permitido se o primeiro não gerou uma requisição.
    internal static async Task<JsonElement> AguardarAsync(Func<string, CancellationToken, Task<JsonElement>> operar,
        CancellationToken ct, Func<long>? agora = null, Func<CancellationToken, Task>? esperar = null)
    {
        agora ??= () => Environment.TickCount64;
        esperar ??= t => Task.Delay(150, t);
        static bool Sim(JsonElement r, string campo) => r.ValueKind == JsonValueKind.Object &&
            r.TryGetProperty(campo, out var v) && v.ValueKind == JsonValueKind.True;
        static string Motivo(JsonElement r) => r.ValueKind == JsonValueKind.Object && r.TryGetProperty("erro", out var e)
            ? e.GetString() switch
            {
                "inscricao" => "A inscrição da ficha mudou.",
                "consulta" => "O cadastro não está no modo Consulta.",
                "ambiguo" => "Há mais de um botão de emissão na ficha.",
                "desabilitado" => "O botão Boletim Cadastral está desabilitado.",
                "botao" => "O botão Boletim Cadastral não apareceu.",
                "pedido" => "A página mudou antes de entregar o boletim.",
                _ => "A ficha do imóvel não ficou disponível."
            } : "O GPI não confirmou a tela de emissão.";
        async Task<bool> Clicar()
        {
            var fim = agora() + 8000;
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                var estado = await operar("prepararBoletim", ct);
                if (!Sim(estado, "ok")) throw new InvalidOperationException(Motivo(estado));
                if (Sim(estado, "pronto")) break;
                if (agora() >= fim) throw new TimeoutException(Motivo(estado));
                await esperar(ct);
            }
            ct.ThrowIfCancellationRequested();
            var clique = await operar("emitir", ct);
            if (!Sim(clique, "ok")) throw new InvalidOperationException(Motivo(clique));
            return Sim(clique, "enviado");
        }

        var enviado = await Clicar();
        var inicio = agora();
        var repetiu = false;
        while (agora() - inicio < 60000)
        {
            ct.ThrowIfCancellationRequested();
            var pdf = await operar("pdf", ct);
            if (!Sim(pdf, "ok")) throw new InvalidOperationException(Motivo(pdf));
            if (Sim(pdf, "pronto")) return pdf;
            enviado |= Sim(pdf, "enviado");
            if (!enviado && agora() - inicio >= 3000)
            {
                if (repetiu) throw new TimeoutException("O GPI não iniciou a emissão após duas tentativas.");
                enviado = await Clicar();
                repetiu = true;
                inicio = agora();
            }
            await esperar(ct);
        }
        throw new TimeoutException("O GPI recebeu o pedido e não devolveu o PDF a tempo.");
    }
}
