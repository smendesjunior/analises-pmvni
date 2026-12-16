namespace Pmvni.App;

/// <summary>Regras do preenchimento de login nos sites da Prefeitura (2026-11-17, correção: o WebView2 trazia um login antigo,
/// "izabelat", por cima do login guardado em Ajustes). O app só usa o login de Ajustes; sem ele, o campo fica vazio.</summary>
public static class ConfigSites
{
    /// <summary>O navegador não guarda nem preenche senhas e formulários por conta própria.</summary>
    public const bool PreenchimentoDoNavegador = false;

    /// <summary>Ao abrir, apaga do perfil dos sites as senhas e os formulários que o navegador guardou. Os cookies (login lembrado) ficam.</summary>
    public static bool ApagarPreenchimentoGuardado => true;
}

/// <summary>A conclusão de uma carga cancelada não deve encerrar a carga que a substituiu.</summary>
internal sealed class NavegacaoSite
{
    ulong? emCurso;
    public bool Carregando => emCurso.HasValue;
    public string? Erro { get; private set; }

    public void Iniciar(ulong id)
    {
        emCurso = id;
        Erro = null;
    }

    public bool Concluir(ulong id, string? erro)
    {
        if (emCurso != id) return false;
        emCurso = null;
        Erro = erro;
        return true;
    }
}
