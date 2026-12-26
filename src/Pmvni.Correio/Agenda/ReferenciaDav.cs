namespace Pmvni.Correio;

/// <summary>Revisão do recurso remoto que originou o item. A credencial é guardada separadamente.</summary>
public sealed record ReferenciaDav(string ProvedorId, string Recurso, string? ETag, bool SomenteLeitura = false, bool Ausente = false);
