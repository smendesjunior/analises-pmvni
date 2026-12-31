using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Pmvni.Correio;
using Windows.ApplicationModel.DataTransfer;

namespace Pmvni.App;

public sealed partial class PaginaCorreio
{
    IReadOnlyList<Resumo>? arrastadas;
    const string FormatoArraste = "PMVNI.Email.ReferenciaInterna";

    static string NomePasta(PastaRemota? pasta, string padrao) => (pasta?.Funcao ?? FuncaoPasta.Comum) switch
    {
        FuncaoPasta.Entrada => "Entrada", FuncaoPasta.Enviados => "Enviados", FuncaoPasta.Rascunhos => "Rascunhos",
        FuncaoPasta.Arquivo => "Arquivo", FuncaoPasta.Spam => "Spam", FuncaoPasta.Lixeira => "Lixeira",
        FuncaoPasta.Modelos => "Modelos", FuncaoPasta.Todas => "Todos os e-mails",
        _ when pasta?.OutrosEnvios == true => pasta.Nome.Split(pasta.Delimitador).Last() + " · histórico",
        _ => pasta == null ? padrao == "INBOX" ? "Entrada" : padrao :
            pasta.Nome.Split(pasta.Delimitador, StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? pasta.Nome
    };
    static string IconePasta(FuncaoPasta funcao) => funcao switch
    {
        FuncaoPasta.Entrada => Glifos.Despacho, FuncaoPasta.Enviados => Glifos.Enviar,
        FuncaoPasta.Rascunhos => Glifos.Editar, FuncaoPasta.Arquivo => Glifos.Arquivar,
        FuncaoPasta.Modelos => Glifos.Documento, FuncaoPasta.Spam => Glifos.Alerta,
        FuncaoPasta.Lixeira => Glifos.Excluir, _ => Glifos.Pasta
    };

    FuncaoPasta Funcao(Chave chave) => PastasDe(chave.ContaId).FirstOrDefault(p => p.Nome == chave.Pasta)?.Funcao ??
        (chave.Pasta == "INBOX" ? FuncaoPasta.Entrada : FuncaoPasta.Comum);

    string? PastaEnviados(string conta) => PastasDe(conta)
        .FirstOrDefault(p => p.Funcao == FuncaoPasta.Enviados && p.Selecionavel)?.Nome;

    string PastaEspecial(string conta, FuncaoPasta funcao)
    {
        var atual = Opcoes.Contas.Single(c => c.Id == conta);
        var pastasConta = PastasDe(conta);
        if (atual.Pastas.TryGetValue(funcao, out var nome))
        {
            if (pastasConta.Any(p => p.Nome == nome && p.Selecionavel)) return nome;
            throw new InvalidOperationException($"A pasta {nome} configurada para {atual.Endereco} está indisponível.");
        }
        return pastasConta.FirstOrDefault(p => p.Funcao == funcao && p.Selecionavel)?.Nome ??
            throw new InvalidOperationException($"Escolha a pasta de {funcao} em Contas para {atual.Endereco}.");
    }

    sealed class ConsultaPastas(ICorreioRemoto sessao)
    {
        public ICorreioRemoto Sessao { get; } = sessao;
        public IReadOnlyList<string> Chaves { get; set; } = [];
        public IReadOnlyDictionary<string, int>? NaoLidasPorEtiqueta { get; set; }
        public bool Contando, Recontar;
        public bool FalhaCatalogo, ConsultandoCatalogo, LimiteCatalogo;
        public Task Tarefa { get; set; } = Task.CompletedTask;
    }

    readonly Dictionary<string, ConsultaPastas> consultadas = [];

    async Task CarregarPastasAsync(CancellationToken ct, bool forcar, bool aguardarRede = true, string? somente = null)
    {
        var contas = Opcoes.Contas;
        foreach (var c in contas.Where(c => !pastas.ContainsKey(c.Id)))
        {
            var salvas = await central.PastasConhecidasAsync(c.Id, ct);
            ct.ThrowIfCancellationRequested();
            pastas.TryAdd(c.Id, salvas.Count > 0 ? salvas : [new PastaRemota("INBOX", FuncaoPasta.Entrada),
                .. c.Pastas.Where(p => p.Key != FuncaoPasta.Entrada).Select(p => new PastaRemota(p.Value, p.Key))]);
        }
        MontarPastas();
        var pendentes = new List<Task>();
        foreach (var c in contas.Where(c => (somente == null || c.Id == somente) && central.Ativa(c.Id)))
        {
            var sessao = central.Sessao(c.Id);
            if (forcar || !consultadas.TryGetValue(c.Id, out var consulta) || !ReferenceEquals(consulta.Sessao, sessao))
            {
                var anterior = consultadas.GetValueOrDefault(c.Id);
                consultadas[c.Id] = consulta = new(sessao)
                {
                    Chaves = anterior?.Sessao == sessao ? anterior.Chaves : [],
                    NaoLidasPorEtiqueta = anterior?.Sessao == sessao ? anterior.NaoLidasPorEtiqueta : null
                };
                consulta.Tarefa = RenovarPastasAsync(c, consulta, aguardarRede ? ct : vida.Token);
            }
            if (aguardarRede) pendentes.Add(consulta.Tarefa);
        }
        if (pendentes.Count > 0) await Task.WhenAll(pendentes).WaitAsync(ct);
    }

    async Task RenovarPastasAsync(Conta conta, ConsultaPastas consulta, CancellationToken ct)
    {
        bool Vigente() => Ativa && ReferenceEquals(consultadas.GetValueOrDefault(conta.Id), consulta);
        try
        {
            var novas = await central.PastasAsync(conta.Id, ct);
            ct.ThrowIfCancellationRequested();
            if (!Vigente() || !central.Ativa(conta.Id) || !ReferenceEquals(consulta.Sessao, central.Sessao(conta.Id))) return;
            // A lista conhecida já está visível. Preserve a seleção e os controles
            // de todas as contas se o servidor apenas confirmou os mesmos dados.
            if (!pastas.TryGetValue(conta.Id, out var atuais) || !atuais.SequenceEqual(novas) || CatalogoLateralMudou(Opcoes))
            {
                pastas[conta.Id] = novas;
                MontarPastas();
            }
            // Não prender o carregamento das pastas ou das mensagens à leitura de FLAGS.
            _ = RenovarCatalogoAsync();
            AgendarContagem(conta.Id);

            async Task RenovarCatalogoAsync()
            {
                if (consulta.Sessao is IMigracaoDePastas servidor && !novas.Any(p => p.Gmail))
                    await RenovarEtiquetasDaEntradaAsync(conta, consulta, servidor, vida.Token);
                await ConsultarCatalogoAsync(conta.Id, consulta);
            }
        }
        catch (Exception)
        {
            if (!Vigente()) return;
            consultadas.Remove(conta.Id);
            if (!ct.IsCancellationRequested)
                Informar("Exibindo as últimas pastas conhecidas de " + conta.Endereco + ". Confira a conexão.", InfoBarSeverity.Warning);
        }
    }

    void AtualizarTotaisDeEspera()
    {
        if (Pastas.ItemsSource is not List<LinhaPastaEmail> itens) return;
        int aguardando = 0, acompanhar = 0;
        foreach (var p in Opcoes.Conversas)
        {
            if (p.Referencia is { } r && !central.Ativa(r.ContaId)) continue;
            if (p.EmEspera) aguardando++;
            if (p.PrazoEfetivo != null) acompanhar++;
        }
        foreach (var item in itens)
        {
            if (item.Vista?.Consulta == "estado:aguardando") item.AtualizarContagem(aguardando);
            if (item.Vista?.Consulta == "estado:prazo") item.AtualizarContagem(acompanhar);
        }
    }

    void MontarPastas()
    {
        if (!Ativa) return;
        AtualizarCatalogoLateral(Opcoes);
        AtualizarTitulosDasEtiquetas();
        var itens = new List<LinhaPastaEmail>();
        const string favoritos = "#favoritos";
        itens.Add(new(favoritos, "Favoritos", Glifos.Favoritar, cabecalho: true, recolhida: navegacao.Recolhidas.Contains(favoritos)));
        if (!navegacao.Recolhidas.Contains(favoritos))
        {
            if (Opcoes.Unificada) itens.Add(new(ContaId, "Entrada unificada", Glifos.Agrupar,
                new("INBOX", FuncaoPasta.Entrada, NaoLidas: central.NaoLidas), nivel: 1, unificada: true));
            foreach (var f in Opcoes.Favoritos)
                if (PastasDe(f.ContaId).FirstOrDefault(x => x.Nome == f.Pasta) is { } fixa &&
                    Opcoes.Contas.FirstOrDefault(c => c.Id == f.ContaId) is { } conta)
                    itens.Add(new(f.ContaId, NomePasta(fixa, f.Pasta) +
                        (Opcoes.Contas.Length > 1 ? " · " + conta.Endereco.Split('@')[0] : ""), IconePasta(fixa.Funcao), fixa, nivel: 1));
            foreach (var v in Opcoes.Vistas)
                itens.Add(new(ContaId, v.Nome, v.Consulta switch { "tem:anexo" => Glifos.Anexar, "processo:*" => Glifos.Pasta,
                    "estado:aguardando" => Glifos.Responder, "estado:prazo" => Glifos.Ano, "estado:adiado" => Glifos.Pausado,
                    _ => Glifos.Pesquisar }, vista: v, nivel: 1));
        }
        foreach (var conta in Opcoes.Contas)
        {
            var pausada = !central.Ativa(conta.Id);
            var monitor = central.AvisoAtual(conta.Id);
            if (monitor != null) estados.TryAdd(conta.Id, monitor);
            var offline = monitor?.Online == false;
            itens.Add(new(conta.Id, conta.Endereco + (pausada ? " · pausada" : offline ? " · offline" : ""),
                pausada || offline ? Glifos.Alerta : Glifos.Conta, cabecalho: true, recolhida: navegacao.Recolhidas.Contains(conta.Id)));
            if (navegacao.Recolhidas.Contains(conta.Id)) continue;
            bool grupoAdicionado = false;
            foreach (var p in PastasDe(conta.Id).OrderBy(p => p.Funcao == FuncaoPasta.Comum ? 99 : (int)p.Funcao)
                .ThenBy(p => p.Nome, StringComparer.CurrentCultureIgnoreCase))
            {
                if (!grupoAdicionado && p.Funcao == FuncaoPasta.Comum)
                {
                    AdicionarGrupoEtiquetas(itens, conta);
                    grupoAdicionado = true;
                }
                int nivel = p.Funcao == FuncaoPasta.Comum ? 1 + Math.Min(4, p.Nome.Count(x => x == p.Delimitador)) : 1;
                itens.Add(new(conta.Id, NomePasta(p, p.Nome) + (!p.Assinada && p.Funcao == FuncaoPasta.Comum ? " · não assinada" : ""),
                    IconePasta(p.Funcao), p, nivel: nivel));
            }
            if (!grupoAdicionado) AdicionarGrupoEtiquetas(itens, conta);
        }
        // LIST sem STATUS não traz totais. O monitor pode ter respondido antes
        // da listagem, inclusive quando a página foi recriada ao voltar ao módulo.
        foreach (var linha in itens)
        {
            if (linha.Unificada || linha.Pasta?.Funcao != FuncaoPasta.Entrada) continue;
            if (central.AvisoAtual(linha.ContaId) is { } estado)
                linha.AtualizarContagem(estado.Online ? estado.NaoLidas : null);
            else if (!central.Ativa(linha.ContaId))
                linha.AtualizarContagem(null);
        }
        // Mudar entre duas etiquetas não deve recriar 1.500 linhas nem voltar a rolagem ao topo.
        if (Pastas.ItemsSource is List<LinhaPastaEmail> anteriores && anteriores.Count == itens.Count &&
            anteriores.Zip(itens).All(par => par.First.MesmaLinha(par.Second))) itens = anteriores;
        else Pastas.ItemsSource = itens;
        AtualizarTotaisDeEspera();
        Pastas.SelectedItem = pesquisa?.EtiquetaExata is { } exata ? LinhaDaEtiqueta(itens, exata) :
            pesquisa != null ? itens.FirstOrDefault(i => i.Vista is { } vista &&
            vista.PorAnalista == (pesquisa.Analistas != null) && vista.Consulta == TermoDaPesquisa) :
            itens.LastOrDefault(i => i.ContaId == ContaId && i.Pasta?.Nome == navegacao.Pasta && i.Unificada == navegacao.ListaUnificada);
    }

    void ClicarPasta(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not LinhaPastaEmail linha) return;
        if (linha.Cabecalho)
        {
            var recolhidas = linha.GrupoEtiquetas ? navegacao.EtiquetasRecolhidas : navegacao.Recolhidas;
            if (!recolhidas.Add(linha.ContaId)) recolhidas.Remove(linha.ContaId);
            MontarPastas();
            if (Pastas.ItemsSource is IEnumerable<LinhaPastaEmail> itens &&
                itens.FirstOrDefault(l => l.Cabecalho && l.ContaId == linha.ContaId && l.GrupoEtiquetas == linha.GrupoEtiquetas) is { } cabecalho)
            {
                Pastas.ScrollIntoView(cabecalho);
                ApresentarGrupoDePastas(cabecalho);
            }
        }
        else if (linha.Etiqueta != null) Fazer(() => AbrirEtiquetaAsync(linha));
        else if (linha.CriarEtiqueta) Fazer(() => EditarEtiquetaAsync(linha.ContaId, null));
        else if (linha.Vista is { } v)
        {
            navegacao.Alcance = AlcancePesquisa.Todas;
            Fazer(() => AbrirVistaAsync(v));
        }
        else if (linha.Pasta is { Selecionavel: true } p)
            Fazer(() => AbrirPastaAsync(linha.ContaId, p.Nome, linha.Unificada, reiniciar: true));
        else Informar("Esta pasta apenas agrupa subpastas.");
    }

    void MenuPasta(object sender, RightTappedRoutedEventArgs e)
    {
        if (LinhaDoEvento(Pastas, e.OriginalSource) is { Content: LinhaPastaEmail linha } elemento)
            MostrarMenuPasta(elemento, linha, e);
    }

    void MostrarMenuPasta(FrameworkElement elemento, LinhaPastaEmail l, RightTappedRoutedEventArgs? e = null)
    {
        var menu = PartesDoMotor.CriarMenu();
        string id = l.ContaId;
        if (l.GrupoEtiquetas || l.CriarEtiqueta || l.Etiqueta != null)
        {
            if (l.Etiqueta is { } etiqueta)
            {
                menu.Items.Add(Item("Abrir etiqueta", Glifos.Etiqueta, () => AbrirEtiquetaAsync(l), central.Ativa(id)));
                menu.Items.Add(Item("Editar etiqueta…", Glifos.Editar, () => EditarEtiquetaAsync(id, etiqueta)));
            }
            menu.Items.Add(Item("Nova etiqueta…", Glifos.Adicionar, () => EditarEtiquetaAsync(id, null)));
        }
        else if (l.Vista is { } vista)
        {
            if (vista.PorAnalista) menu.Items.Add(MenuEscolherAnalista());
            menu.Items.Add(Item("Editar pesquisa salva", Glifos.Editar, () => VistaAsync(vista)));
            menu.Items.Add(Item("Remover dos favoritos", Glifos.Excluir, () => RemoverVistaAsync(vista)));
        }
        else if (l.Pasta is { } p && !l.Unificada)
        {
            var favorita = Opcoes.Favoritos.Contains(new(id, p.Nome));
            menu.Items.Add(Item(favorita ? "Desafixar" : "Fixar nos favoritos", Glifos.Favoritar, async () =>
            {
                var f = new PastaFixada(id, p.Nome);
                await central.AlterarAsync(o => o with { Favoritos = favorita ?
                    o.Favoritos.Where(x => x != f).ToArray() : [.. o.Favoritos, f] }, vida.Token);
                MontarPastas();
            }));
            bool comum = p.Funcao == FuncaoPasta.Comum && !p.OutrosEnvios && central.Ativa(id);
            menu.Items.Add(Item("Nova subpasta", Glifos.Adicionar, () => PastaRemotaAsync(id, p, true), central.Ativa(id)));
            menu.Items.Add(Item("Renomear ou mover", Glifos.Editar, () => PastaRemotaAsync(id, p, false), comum));
            menu.Items.Add(Item(p.Assinada ? "Cancelar assinatura" : "Assinar", Glifos.Sincronizar,
                () => AcaoPastaAsync(id, (s, ct) => s.AssinarAsync(p.Nome, !p.Assinada, ct)), comum));
            menu.Items.Add(Item("Esvaziar pasta", Glifos.Limpar, () => EsvaziarAsync(id, p),
                central.Ativa(id) && p.Funcao is FuncaoPasta.Lixeira or FuncaoPasta.Spam));
            menu.Items.Add(Item("Excluir pasta vazia", Glifos.Excluir, async () =>
            {
                if (await ConfirmarAsync("Excluir a pasta vazia?", $"{central.Sessao(id).Conta.Endereco}\n{p.Nome}", "Excluir"))
                    await AcaoPastaAsync(id, (s, ct) => s.RemoverPastaAsync(p.Nome, ct));
            }, comum));
        }
        else if (Opcoes.Contas.FirstOrDefault(c => c.Id == id) is { } conta)
        {
            menu.Items.Add(Item("Configurar conta", Glifos.Conta, () => ContaAsync(conta)));
            if (l.Cabecalho)
                menu.Items.Add(Item("Organizar por etiquetas…", Glifos.Pasta, () => OrganizarPorEtiquetasAsync(id), central.Ativa(id)));
            menu.Items.Add(Item("Nova pasta", Glifos.Pasta, () => PastaRemotaAsync(id, null, true), central.Ativa(id)));
        }
        menu.Items.Add(Item("Atualizar pastas", Glifos.Atualizar, () => TrabalharAsync(ct => CarregarPastasAsync(ct, true))));
        menu.Items.Add(Item("Nova pesquisa salva", Glifos.Pesquisar, () => VistaAsync(null)));
        MostrarMenu(menu, elemento, e);
    }

    Task AcaoPastaAsync(string id, Func<ICorreioRemoto, CancellationToken, Task> acao) => TrabalharAsync(async ct =>
    {
        await acao(central.Sessao(id), ct);
        consultadas.Remove(id);
        await CarregarPastasAsync(ct, false);
        if (id == ContaId && !PastasDe(id).Any(p => p.Nome == navegacao.Pasta)) await EntradaAsync();
    });

    async Task PastaRemotaAsync(string id, PastaRemota? basePasta, bool criar)
    {
        var conta = central.Sessao(id).Conta;
        var nome = new TextBox { Header = "Nome", Text = criar ? "" : basePasta!.Nome.Split(basePasta.Delimitador).Last() };
        var candidatas = PastasDe(id).Where(p => criar || p.Nome != basePasta!.Nome &&
            !p.Nome.StartsWith(basePasta.Nome + basePasta.Delimitador, StringComparison.Ordinal)).Select(p => p.Nome).ToList();
        var nomes = candidatas.Prepend("Raiz da conta").ToArray();
        var pai = Escolha("Dentro de", nomes);
        var origem = criar ? basePasta?.Nome : basePasta!.Nome.Contains(basePasta.Delimitador)
            ? basePasta.Nome[..basePasta.Nome.LastIndexOf(basePasta.Delimitador)] : null;
        pai.SelectedIndex = Math.Max(0, Array.IndexOf(nomes, origem));
        if (!await PerguntarAsync(criar ? "Nova pasta" : "Renomear ou mover pasta",
            Campos(Legenda(conta.Endereco), nome, pai), criar ? "Criar" : "Aplicar", glifo: Glifos.Pasta)) return;
        string? destino = pai.SelectedIndex > 0 ? nomes[pai.SelectedIndex] : null;
        await AcaoPastaAsync(id, async (s, ct) =>
        {
            if (criar) await s.CriarPastaAsync(destino, nome.Text.Trim(), ct);
            else
            {
                var anterior = basePasta!;
                await s.RenomearPastaAsync(anterior.Nome, destino, nome.Text.Trim(), ct);
                var confirmadas = await s.PastasAsync(ct);
                var prefixo = destino == null ? confirmadas.FirstOrDefault()?.PrefixoRaiz ?? anterior.PrefixoRaiz
                    : destino + (confirmadas.FirstOrDefault(p => p.Nome == destino)?.Delimitador ?? anterior.Delimitador);
                var novo = prefixo + nome.Text.Trim();
                if (confirmadas.All(p => p.Nome != novo))
                {
                    Informar("Confira os favoritos e as regras após a mudança de pasta.");
                    return;
                }
                string Trocar(string p) => p == anterior.Nome || p.StartsWith(anterior.Nome + anterior.Delimitador, StringComparison.Ordinal)
                    ? novo + p[anterior.Nome.Length..] : p;
                await central.AlterarAsync(o => o with {
                    Favoritos = o.Favoritos.Select(f => f.ContaId == id ? f with { Pasta = Trocar(f.Pasta) } : f).ToArray(),
                    Regras = o.Regras.Select(r => r.ContaId == id && r.Pasta != null ? r with { Pasta = Trocar(r.Pasta) } : r).ToArray()
                }, ct);
            }
        });
    }

    Task EsvaziarAsync(string id, PastaRemota pasta) => TrabalharAsync(async ct =>
    {
        if (pasta.Funcao is not (FuncaoPasta.Lixeira or FuncaoPasta.Spam)) throw new InvalidOperationException("Pasta protegida.");
        var s = central.Sessao(id);
        var chaves = new HashSet<Chave>();
        uint? antes = null, validade = null;
        do
        {
            var pagina = await s.PaginaAsync(pasta.Nome, antes, Buscador.PorPagina, ct);
            if (validade != null && validade != pagina.UidValidity) throw new InvalidOperationException("A pasta mudou.");
            validade = pagina.UidValidity;
            foreach (var m in pagina.Itens)
                if (!chaves.Add(m.Chave)) throw new InvalidOperationException("A lista mudou durante a conferência.");
            if (!pagina.HaMais || pagina.Itens.Count == 0) break;
            antes = pagina.Itens.Min(m => m.Chave.Uid);
        } while (true);
        if (chaves.Count == 0) { Informar("A pasta já está vazia."); return; }
        if (!await ConfirmarAsync("Excluir definitivamente?", $"{chaves.Count} mensagens de {pasta.Nome}\n{s.Conta.Endereco}\n" +
            "As mensagens que chegarem depois da confirmação serão preservadas.", "Esvaziar")) return;
        int concluidas = 0;
        try
        {
            foreach (var chave in chaves)
            {
                ct.ThrowIfCancellationRequested();
                await s.ExcluirAsync(chave, ct);
                concluidas++;
                Situacao.Text = $"Excluídas {concluidas} de {chaves.Count}";
            }
        }
        catch (Exception) { Informar($"Foram confirmadas {concluidas} de {chaves.Count} exclusões. Atualize e confira a pasta.", InfoBarSeverity.Warning); return; }
        await AtualizarAsync();
        Informar($"{concluidas} exclusões confirmadas.");
    });

    void Arrastar(object sender, DragItemsStartingEventArgs e)
    {
        arrastadas = MensagensDasLinhas(e.Items.OfType<LinhaMensagemEmail>());
        if (arrastadas.Count == 0 || arrastadas.Select(m => m.Chave.ContaId).Distinct().Count() != 1)
        {
            e.Cancel = true;
            return;
        }
        e.Data.RequestedOperation = DataPackageOperation.Move;
        e.Data.SetData(FormatoArraste, "mover");
    }

    void TerminouArrasto(object sender, DragItemsCompletedEventArgs e) => arrastadas = null;
    bool PodeSoltar(DragEventArgs e, out LinhaPastaEmail? linha)
    {
        linha = LinhaDoEvento(Pastas, e.OriginalSource)?.Content as LinhaPastaEmail;
        // O WinUI pode enviar o evento ao ListView que aceita o arraste. Nesse
        // caso, só aceite uma pasta efetivamente sob o ponteiro.
        if (linha == null && arrastadas is { Count: > 0 })
        {
            var ponto = Pastas.TransformToVisual(null).TransformPoint(e.GetPosition(Pastas));
            linha = VisualTreeHelper.FindElementsInHostCoordinates(ponto, Pastas)
                .OfType<ListViewItem>().FirstOrDefault()?.Content as LinhaPastaEmail;
        }
        return linha is { Pasta.Selecionavel: true, Unificada: false } l && arrastadas is { Count: > 0 } &&
            e.DataView.Contains(FormatoArraste) && arrastadas.All(m => m.Chave.ContaId == l.ContaId && m.Chave.Pasta != l.Pasta.Nome);
    }
    void SobrePasta(object sender, DragEventArgs e)
    {
        e.AcceptedOperation = PodeSoltar(e, out _) ? DataPackageOperation.Move : DataPackageOperation.None;
        e.Handled = true;
    }
    void SoltarNaPasta(object sender, DragEventArgs e)
    {
        if (!PodeSoltar(e, out var linha)) return;
        e.Handled = true;
        var itens = arrastadas!;
        Fazer(() => MoverAsync(itens, linha!.Pasta!.Nome, false));
    }
}
