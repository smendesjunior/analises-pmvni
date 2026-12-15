using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Pmvni.App;

// O WinUI pode entregar uma COMException sem pilha. Não ler textos, nomes de elementos, valores ou caminhos.
internal readonly record struct ContextoNativo(Modulo? Modulo, int? Aba, Type? Foco, Type? Popup, ContextoEdicao? Edicao = null);
internal readonly record struct ContextoEdicao(EstadoGravacao Gravacao, bool Aplicando, bool EdicaoPendente,
    bool PreviaDesatualizada, bool AmostrandoCores);

internal static class DiagnosticoNativo
{
    internal static string? Capturar(Exception? erro, Func<ContextoNativo> ler)
    {
        if (erro is not COMException { StackTrace: null or "" }) return null;
        var texto = new StringBuilder();
        try
        {
            var contexto = ler();
            texto.Append("modulo: ").AppendLine(contexto.Modulo?.ToString() ?? "-")
                .Append("aba: ").AppendLine(contexto.Aba?.ToString() ?? "-")
                .Append("foco: ").AppendLine(contexto.Foco?.Name ?? "-")
                .Append("popup: ").AppendLine(contexto.Popup?.Name ?? "-");
            if (contexto.Edicao is { } edicao)
                texto.Append("gravacao: ").AppendLine(edicao.Gravacao.ToString())
                    .Append("aplicando: ").AppendLine(edicao.Aplicando.ToString())
                    .Append("edicao pendente: ").AppendLine(edicao.EdicaoPendente.ToString())
                    .Append("previa desatualizada: ").AppendLine(edicao.PreviaDesatualizada.ToString())
                    .Append("amostrando cores: ").AppendLine(edicao.AmostrandoCores.ToString());
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // A árvore XAML pode estar em desmontagem. A falha do diagnóstico não substitui a original.
            texto.AppendLine("interface indisponível");
        }
        // Esta é a pilha de entrega do evento, não necessariamente o ponto da falha nativa.
        texto.AppendLine("notificacao:");
        foreach (var quadro in new StackTrace(1, false).GetFrames().Take(24))
            if (quadro.GetMethod() is { DeclaringType: { } tipo } metodo)
                texto.Append(tipo.FullName).Append('.').AppendLine(metodo.Name);
        return texto.ToString();
    }
}
