namespace Pmvni.App;

/// <summary>Prazo do navegador oculto entre composições, em milissegundos de Environment.TickCount64.</summary>
internal sealed class OciosidadeHostComposicao
{
    long? ociosoDesde;

    internal void IniciarUso() => ociosoDesde = null;
    internal void ConcluirUso(long agora) => ociosoDesde = agora;

    internal bool DeveDescartar(long agora)
    {
        if (ociosoDesde is not { } inicio || agora - inicio < 60_000) return false;
        ociosoDesde = null;
        return true;
    }
}
