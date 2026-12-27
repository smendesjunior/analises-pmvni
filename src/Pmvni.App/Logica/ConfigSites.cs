namespace Pmvni.App;

/// <summary>Regras do preenchimento de login nos sites da Prefeitura (2026-11-17, correção: o WebView2 trazia um login antigo,
/// "izabelat", por cima do login guardado em Ajustes). O app só usa o login de Ajustes; sem ele, o campo fica vazio.</summary>
public static class ConfigSites
{
    /// <summary>O navegador não guarda nem preenche senhas e formulários por conta própria.</summary>
    public const bool PreenchimentoDoNavegador = false;

    /// <summary>Ao abrir, apaga do perfil dos sites as senhas e os formulários que o navegador guardou. Os cookies (login lembrado) ficam.</summary>
    public static bool ApagarPreenchimentoGuardado => true;

    // Uma URL de blob ou uma página interna só existe no próprio WebView.
    internal static Uri? DestinoExterno(string? endereco) =>
        Uri.TryCreate(endereco, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" ? uri : null;
}

/// <summary>A conclusão de uma carga cancelada não deve encerrar a carga que a substituiu.</summary>
internal sealed class NavegacaoSite
{
    ulong? emCurso;
    public bool Carregando => emCurso.HasValue;
    public string? Erro { get; private set; }
    internal ulong? DocumentoPronto { get; private set; }

    public void Iniciar(ulong id)
    {
        DocumentoPronto = null;
        emCurso = id;
        Erro = null;
    }

    public bool Concluir(ulong id, string? erro, bool carregou = true)
    {
        if (emCurso != id) return false;
        emCurso = null;
        Erro = erro;
        // Cancelamento pode não ter mensagem e ainda assim não confirma uma página válida.
        DocumentoPronto = carregou && erro is null ? id : null;
        return true;
    }

    internal void InvalidarDocumento(bool processoEncerrado = false)
    {
        DocumentoPronto = null;
        // Uma conclusão tardia do processo que morreu não pode tornar o documento válido de novo.
        if (processoEncerrado) emCurso = null;
    }

    internal static bool NotificacaoNativa(Exception? erro) =>
        erro is System.Runtime.InteropServices.COMException
            { HResult: unchecked((int)0x8000FFFF), StackTrace: null or "", InnerException: null };

    // Só um booleano volta ao Editor. Não coletar texto, campos ou dados do protocolo.
    internal const string VerificarLeitura = """
        document.readyState === 'complete' && !!document.body?.childElementCount &&
        !Array.from(document.querySelectorAll('[aria-busy="true"], dialog[open], [aria-modal="true"], [role="alert"]'))
            .some(e => e.getClientRects().length > 0) &&
        !document.activeElement?.matches('input, textarea, select, button, iframe, [role="button"]') &&
        !document.activeElement?.isContentEditable
        """;
}
