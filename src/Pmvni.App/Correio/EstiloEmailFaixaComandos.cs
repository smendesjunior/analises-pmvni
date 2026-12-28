using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Correio;
using System.Globalization;

namespace Pmvni.App;

public sealed partial class FaixaDeOpcoes
{
    const string IdEtiquetasEmail = "correio.etiquetas";
    Marca? destaqueEmail;
    string rotuloEmail = "Etiquetas", detalheEmail = "";

    internal void EtiquetasDoCorreio(IReadOnlyList<Marca> marcas)
    {
        var destaque = marcas.FirstOrDefault(m => m.Etiqueta.Tipo == TipoEtiqueta.Responsavel) ?? marcas.FirstOrDefault();
        var detalhe = string.Join("\n", marcas.Select(CoresEmail.Descrever));
        if (destaque == destaqueEmail && detalhe == detalheEmail) return;
        destaqueEmail = destaque;
        detalheEmail = detalhe;
        rotuloEmail = "Etiquetas";
        if (destaque != null)
        {
            var nome = new StringInfo(destaque.Etiqueta.Rotulo());
            rotuloEmail += " · " + (nome.LengthInTextElements > 14 ? nome.SubstringByTextElements(0, 13) + "…" : nome.String);
            if (marcas.Count > 1) rotuloEmail += $" +{marcas.Count - 1}";
        }
        if (visiveis.TryGetValue(IdEtiquetasEmail, out var botao))
        {
            PrepararEtiquetasEmail(botao);
            Movimento.Faixa(botao);
        }
    }

    partial void PrepararEtiquetasEmail(AppBarButton botao)
    {
        botao.Label = rotuloEmail;
        if (botao.Icon is FontIcon icone)
            icone.Glyph = destaqueEmail?.Etiqueta.Tipo == TipoEtiqueta.Responsavel ? Glifos.Conta : Glifos.Etiqueta;
        EstiloEmailComandos.Marcar(botao, destaqueEmail);
        AutomationProperties.SetName(botao, detalheEmail.Length > 0 ? "Etiquetas. " + detalheEmail : "Etiquetas");
        var dica = TextoDaDica(IdEtiquetasEmail);
        Dicas.Aplicar(botao, detalheEmail.Length > 0 ? dica with { Descricao = detalheEmail + "\n" + dica.Descricao } : dica);
    }
}
