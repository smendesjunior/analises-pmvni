namespace Pmvni.App;

public sealed partial class MainWindow
{
    internal void AbrirPorAviso(AssuntoAviso assunto, string? chave) => Soltar(() => TentarAsync(async () =>
    {
        var destino = AvisoDoSistema.Destino(assunto);
        if (fechada || !Faixas.Disponiveis.Contains(destino.Modulo)) return;
        // A troca normal preserva a confirmação antes de sair de um despacho em edição.
        await MudarModuloAsync(destino.Modulo);
        if (fechada || moduloAtual != destino.Modulo) return;
        if (destino.Categoria is { } categoria) PaginaDeAjustes.MostrarCategoria(categoria);
        // Um clique atrasado não deve abrir outra conversa que acabou de chegar.
        if (assunto == AssuntoAviso.WhatsApp && chave == chaveDoAvisoWhatsApp)
            EncerrarAvisoWhatsApp(clicado: chave is not null);
    }));
}
