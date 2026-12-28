using System.Collections.ObjectModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Data;

namespace Pmvni.App;

// O WinUI enumera os itens de cada grupo como objetos. Somente os e-mails
// entram na seleção, no arrasto e na contagem do ListView.
public sealed class GrupoMensagensEmail : ObservableCollection<object>
{
    internal GrupoMensagensEmail(List<LinhaMensagemEmail> itens) : base(itens)
    {
        Titulo = itens[0].Periodo;
        Recuo = itens[0].RecuoPeriodo;
        MostrarTitulo = itens[0].MostrarPeriodo;
    }

    public string Titulo { get; }
    public Thickness Recuo { get; }
    public Visibility MostrarTitulo { get; }
    public override string ToString() => Titulo;

    void Atualizar(List<LinhaMensagemEmail> itens)
    {
        // Não substitua os itens que apenas mudaram de posição, inclusive
        // quando a sincronização acrescenta novas mensagens no início.
        var manter = itens.Select(l => l.Mensagem.Chave).ToHashSet();
        for (int i = Count - 1; i >= 0; i--)
            if (!manter.Contains(((LinhaMensagemEmail)this[i]).Mensagem.Chave)) RemoveAt(i);
        var existentes = this.Cast<LinhaMensagemEmail>().ToDictionary(l => l.Mensagem.Chave);
        for (int i = 0; i < itens.Count; i++)
        {
            var linha = itens[i];
            if (!existentes.TryGetValue(linha.Mensagem.Chave, out var anterior)) Insert(i, linha);
            else
            {
                if (!ReferenceEquals(this[i], anterior)) Move(IndexOf(anterior), i);
                if (!ReferenceEquals(anterior, linha)) this[i] = linha;
            }
        }
    }

    internal static void Sincronizar(ObservableCollection<GrupoMensagensEmail> gruposMensagens,
        List<LinhaMensagemEmail> linhas)
    {
        // OrdenarLista marca o início de cada período. A ordenação por nome
        // ou assunto, sem não lidos, produz apenas um grupo sem título.
        int indice = 0;
        for (int inicio = 0; inicio < linhas.Count; indice++)
        {
            int fim = inicio + 1;
            while (fim < linhas.Count && linhas[fim].Periodo.Length == 0) fim++;
            var itens = linhas.GetRange(inicio, fim - inicio);
            // "Este mês" pode aparecer antes e depois de "Hoje", se uma
            // mensagem estiver datada no futuro. Não reutilize grupos já vistos.
            int anterior = indice;
            while (anterior < gruposMensagens.Count &&
                (gruposMensagens[anterior].Titulo != itens[0].Periodo || !gruposMensagens[anterior].Recuo.Equals(itens[0].RecuoPeriodo)))
                anterior++;
            if (anterior == gruposMensagens.Count) gruposMensagens.Insert(indice, new GrupoMensagensEmail(itens));
            else
            {
                if (anterior != indice) gruposMensagens.Move(anterior, indice);
                gruposMensagens[indice].Atualizar(itens);
            }
            inicio = fim;
        }
        while (gruposMensagens.Count > indice) gruposMensagens.RemoveAt(gruposMensagens.Count - 1);
    }
}

public sealed partial class PaginaCorreio
{
    readonly ObservableCollection<GrupoMensagensEmail> gruposMensagens = [];
    CollectionViewSource? fonteMensagens;

    void AtualizarGruposMensagens()
    {
        GrupoMensagensEmail.Sincronizar(gruposMensagens, linhas);
        if (fonteMensagens == null && gruposMensagens.Count > 0)
        {
            fonteMensagens = new CollectionViewSource { IsSourceGrouped = true, Source = gruposMensagens };
            Lista.ItemsSource = fonteMensagens.View;
        }
    }
}
