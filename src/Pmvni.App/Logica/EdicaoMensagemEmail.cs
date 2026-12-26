namespace Pmvni.App;

/// <summary>A operação e seus rótulos dependem da pasta da ocorrência. A marca de
/// rascunho, sozinha, não permite substituir um modelo existente.</summary>
internal sealed record EdicaoMensagemEmail(string Rotulo, string Menu, string Rodape)
{
    internal static readonly EdicaoMensagemEmail Modelo = new("Modelo", "Usar modelo", "Usar modelo");
    internal static readonly EdicaoMensagemEmail Rascunho = new("Rascunho", "Editar rascunho", "Continuar rascunho");

    internal static EdicaoMensagemEmail? Obter(bool marcaRascunho, bool pastaRascunhos, bool pastaModelos) =>
        pastaModelos ? Modelo : pastaRascunhos || marcaRascunho ? Rascunho : null;
}
