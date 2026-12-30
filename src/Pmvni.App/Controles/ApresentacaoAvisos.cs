using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Runtime.CompilerServices;

namespace Pmvni.App;

internal static class ApresentacaoAvisos
{
    // IsOpen é também o estado de validação/conflito. Ocultar a faixa não pode liberar uma
    // gravação bloqueada, descartar uma escolha nem transformar uma falha em sucesso.
    internal static void AbrirAviso(this InfoBar aviso, [CallerMemberName] string operacao = "",
        [CallerLineNumber] int linha = 0, bool exibirErro = false)
    {
        var erro = aviso.Severity == InfoBarSeverity.Error;
        if (erro) RegistroErros.Aviso("interface", operacao, linha);
        if (aviso.Parent is AreaDeAvisos area)
            area.DefinirErroVisivel(aviso, erro && exibirErro);
        else
            aviso.Visibility = erro && !exibirErro ? Visibility.Collapsed : Visibility.Visible;
        aviso.IsOpen = true;
    }
}
