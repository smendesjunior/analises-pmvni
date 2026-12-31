using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Correio;
using Pmvni.Correio.Agenda;

namespace Pmvni.App.Correio.Agenda;

public sealed partial class PainelAgenda
{
    async Task ProvedoresAsync(CancellationToken ct)
    {
        if (!ContaDisponivel) throw new InvalidOperationException("Escolha uma conta para configurar provedores.");
        var provedores = Provedores().ToArray();
        var painel = Formulario();
        painel.Children.Add(Texto(Pessoas ? "Conecte uma coleção CardDAV ou consulte um diretório LDAPS." :
            "Conecte uma coleção CalDAV ou acompanhe um calendário ICS por HTTPS."));
        var lista = new ListView { SelectionMode = ListViewSelectionMode.Single, MaxHeight = 262 };
        AutomationProperties.SetName(lista, "Provedores desta conta");
        foreach (var p in provedores)
        {
            var texto = Texto($"{p.Nome} · {p.Tipo}\n{(p.Ativo ? p.Endereco : "Desativado")}");
            texto.IsTextSelectionEnabled = false;
            texto.Margin = new Thickness(0, 6, 0, 6);
            lista.Items.Add(texto);
        }
        if (provedores.Length > 0) { lista.SelectedIndex = 0; painel.Children.Add(lista); }
        painel.Children.Add(Texto("A conexão só ocorre quando você solicita uma consulta, atualização ou alteração no servidor."));
        var dialogo = Dialogo("Provedores", painel, "Adicionar", "Fechar");
        if (provedores.Length > 0)
        {
            dialogo.SecondaryButtonText = "Configurar";
            var adicionar = new Button { Content = "Adicionar provedor" };
            painel.Children.Add(adicionar);
            bool novo = false;
            adicionar.Click += (_, _) => { novo = true; dialogo.Hide(); };
            void Atualizar()
            {
                var p = lista.SelectedIndex >= 0 ? provedores[lista.SelectedIndex] : null;
                dialogo.PrimaryButtonText = p?.Tipo == TipoProvedor.Ldap ? "Consultar" : "Atualizar";
                dialogo.IsPrimaryButtonEnabled = p is { Ativo: true } && p.ContaId == conta && p.Tipo != TipoProvedor.Outro;
                dialogo.IsSecondaryButtonEnabled = p != null;
            }
            lista.SelectionChanged += (_, _) => Atualizar();
            Atualizar();
            var resposta = await MostrarAsync(dialogo, ct);
            if (novo) await ConfigurarProvedorAsync(null, ct);
            else if (lista.SelectedIndex >= 0)
            {
                var alvo = provedores[lista.SelectedIndex];
                if (resposta == ContentDialogResult.Secondary) await ConfigurarProvedorAsync(alvo, ct);
                if (resposta == ContentDialogResult.Primary) await AtualizarProvedorAsync(alvo, ct);
            }
            return;
        }
        if (await MostrarAsync(dialogo, ct) == ContentDialogResult.Primary) await ConfigurarProvedorAsync(null, ct);
    }

    async Task ConfigurarProvedorAsync(ProvedorCorreio? atual, CancellationToken ct)
    {
        if (atual?.Tipo == TipoProvedor.Outro)
        {
            await MostrarAsync(Dialogo("Provedor preservado", Texto(atual.Nome + "\n" + atual.Endereco +
                "\n\nEste protocolo precisa de revisão. Mantenha a cópia de segurança para recuperar os dados."), voltar: "Fechar"), ct);
            return;
        }
        var opcoes = Pessoas ? new[] { TipoProvedor.CardDav, TipoProvedor.Ldap } : [TipoProvedor.CalDav, TipoProvedor.Ics];
        var tipo = new ComboBox
        {
            Header = "Protocolo", ItemsSource = Pessoas ? new[] { "CardDAV", "LDAPS" } : ["CalDAV", "ICS · somente leitura"],
            IsEnabled = atual == null, SelectedIndex = atual == null ? 0 : Array.IndexOf(opcoes, atual.Tipo),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var nome = Campo("Nome do provedor", atual?.Nome);
        var endereco = Campo("Endereço", atual?.Endereco);
        var usuario = Campo("Usuário", atual?.Usuario);
        var ativo = new CheckBox { Content = "Ativar para esta conta", IsChecked = atual?.Ativo ?? true };
        var esquecer = new CheckBox { Content = "Esquecer a senha deste provedor",
            Visibility = Ver(atual != null && central.Cofre.Existe(ProvedoresAgenda.Chave(atual))) };
        var explicacao = Texto("");
        void Orientar() => explicacao.Text = opcoes[tipo.SelectedIndex] switch
        {
            TipoProvedor.Ldap => "Use ldaps://servidor/base, com a base de pesquisa do diretório.",
            TipoProvedor.Ics => "URL HTTPS do arquivo ICS. Deixe o usuário vazio para calendário público.",
            _ => "URL HTTPS exata da coleção. Use as credenciais ou a senha de aplicativo fornecidas pelo serviço."
        };
        tipo.SelectionChanged += (_, _) => Orientar();
        Orientar();
        var campos = Formulario();
        campos.Children.Add(Texto("Conta · " + ContaAtual.Text));
        campos.Children.Add(tipo);
        campos.Children.Add(nome);
        campos.Children.Add(endereco);
        campos.Children.Add(explicacao);
        campos.Children.Add(usuario);
        campos.Children.Add(ativo);
        campos.Children.Add(esquecer);
        campos.Children.Add(Texto("A autenticação é independente do e-mail. A senha será solicitada ao conectar."));
        var baseProvedor = atual ?? new ProvedorCorreio(Guid.NewGuid().ToString("N"), opcoes[0], "", "");
        ProvedorCorreio? novo = null;
        if (!await FormularioAsync(atual == null ? "Adicionar provedor" : "Configurar provedor", campos, "Salvar", () =>
        {
            novo = baseProvedor with
            {
                Tipo = opcoes[tipo.SelectedIndex], Nome = nome.Text.Trim(), ContaId = conta,
                Endereco = endereco.Text.Trim(), Usuario = usuario.Text.Trim(), Ativo = ativo.IsChecked == true
            };
            if (novo.Ativo || novo.Endereco.Length != 0) _ = ProvedoresAgenda.Validar(novo);
            if (novo.Ativo && novo.Tipo != TipoProvedor.Ics && novo.Usuario.Length == 0)
                throw new FormatException("Informe o usuário deste serviço.");
            _ = ProvedoresAgenda.Configurar(central.Opcoes, conta, atual, novo);
        }, ct) || novo == null) return;
        await central.AlterarAsync(p => ProvedoresAgenda.Configurar(p, novo.ContaId, atual, novo), ct);
        if (atual != null && (esquecer.IsChecked == true || !novo.Ativo || !ProvedoresAgenda.MesmaConexao(atual, novo)))
            central.Cofre.Apagar(ProvedoresAgenda.Chave(atual));
        Estado.Text = novo.Ativo ? "Provedor configurado. Abra Provedores para atualizar ou consultar." : "Provedor desativado. A cópia local foi mantida.";
        MostrarFicha();
    }

    async Task<string?> AutenticarAsync(ProvedorCorreio provedor, CancellationToken ct)
    {
        var uri = ProvedoresAgenda.Validar(provedor);
        ProvedoresAgenda.Conferir(central.Opcoes, provedor);
        if (provedor.Tipo == TipoProvedor.Ics && provedor.Usuario.Length == 0) return "";
        string chave = ProvedoresAgenda.Chave(provedor);
        var existente = await central.Cofre.LerAsync<string>(chave, ct);
        if (!string.IsNullOrEmpty(existente)) return existente;
        var campos = Formulario();
        campos.Children.Add(Texto($"{provedor.Nome}\n{uri.AbsoluteUri}\n{provedor.Usuario}"));
        var senha = new PasswordBox { Header = "Senha deste provedor", MaxLength = 2048 };
        var lembrar = new CheckBox { Content = "Lembrar neste usuário do Windows" };
        campos.Children.Add(senha);
        campos.Children.Add(lembrar);
        try
        {
            if (!await FormularioAsync("Autenticar no provedor", campos, "Conectar",
                () => ProvedoresAgenda.VerificarAcesso(provedor, senha.Password), ct)) return null;
            var valor = senha.Password;
            if (lembrar.IsChecked == true) await central.Cofre.GravarAsync(chave, valor, ct);
            return valor;
        }
        finally { senha.Password = ""; }
    }

    async Task AtualizarProvedorAsync(ProvedorCorreio provedor, CancellationToken ct)
    {
        if (provedor.Tipo == TipoProvedor.Ldap)
        {
            await ConsultarDiretorioAsync(provedor, ct);
            return;
        }
        var acesso = await AutenticarAsync(provedor, ct);
        if (acesso == null) return;
        Aguardar("Conferindo a coleção…");
        var progresso = new Progress<string>(s => { if (operacao?.Token == ct) Estado.Text = s; });
        var atuais = central.Opcoes;
        using var cliente = new ClienteAgendaDav(provedor, acesso);
        var resultado = await Task.Run(() => cliente.LerAsync(atuais, progresso, ct), ct);
        ct.ThrowIfCancellationRequested();
        string resumo = $"Recursos lidos · {resultado.RecursosLidos}     Sem alterações · {resultado.RecursosReusados}";
        if (resultado.AntesAgenda.SequenceEqual(resultado.Agenda) && resultado.AntesPessoas.SequenceEqual(resultado.Pessoas))
        {
            Estado.Text = "Tudo atualizado. " + resumo;
            return;
        }
        var detalhes = $"Coleção · {provedor.Nome}\nConta · {ContaAtual.Text}\n\n{resumo}\n" +
            $"Registros na cópia local · {resultado.Pessoas.Length + resultado.Agenda.Length}";
        if (resultado.Ausentes > 0)
            detalhes += $"\nAusentes no servidor · {resultado.Ausentes}. As cópias locais serão preservadas.";
        if (!await ConfirmarAsync("Atualizar neste computador?", detalhes, "Atualizar", ct))
        {
            Estado.Text = "Atualização cancelada. Os dados locais foram preservados.";
            return;
        }
        await central.AlterarAsync(resultado.Aplicar, ct);
        await AtualizarCalendarioAsync(ct);
        Recarregar();
        Estado.Text = $"{provedor.Nome} atualizado. " + resumo;
    }

    async Task ConsultarDiretorioAsync(ProvedorCorreio provedor, CancellationToken ct)
    {
        var busca = Campo("Nome ou e-mail", Buscar.Text);
        var campos = Formulario();
        campos.Children.Add(Texto("A consulta será feita em " + provedor.Nome + "."));
        campos.Children.Add(busca);
        if (!await FormularioAsync("Consultar diretório", campos, "Pesquisar",
            () => _ = DiretorioLdap.Pedido(ProvedoresAgenda.Validar(provedor), busca.Text), ct)) return;
        var acesso = await AutenticarAsync(provedor, ct);
        if (acesso == null) return;
        Aguardar("Pesquisando no diretório…");
        var resultado = await DiretorioLdap.BuscarAsync(provedor, acesso, busca.Text, ct);
        ct.ThrowIfCancellationRequested();
        if (resultado.Pessoas.Length == 0) { Estado.Text = "Nenhum contato localizado no diretório."; return; }
        var lista = new ListView { MaxHeight = 285, ItemsSource = resultado.Pessoas.Select(p => p.ToString()).ToArray(), SelectedIndex = 0 };
        AutomationProperties.SetName(lista, "Contatos do diretório");
        var painel = Formulario();
        if (resultado.Parcial) painel.Children.Add(Texto("Resultado parcial. Restrinja a pesquisa para localizar outros contatos."));
        painel.Children.Add(lista);
        var dialogo = Dialogo(provedor.Nome, painel, "Escrever", "Voltar");
        dialogo.SecondaryButtonText = "Salvar contato";
        var escolha = await MostrarAsync(dialogo, ct);
        if (lista.SelectedIndex < 0) return;
        var selecionado = resultado.Pessoas[lista.SelectedIndex];
        if (escolha == ContentDialogResult.Primary) await EscreverParaAsync(selecionado, ct);
        else if (escolha == ContentDialogResult.Secondary)
        {
            var lote = new LoteAgenda([selecionado], []).Preparar(central.Opcoes);
            if (lote.Total == 0) { Estado.Text = "O contato já está na lista desta conta."; return; }
            await central.AlterarAsync(opcoes => lote.Adicionar(opcoes), ct);
            Recarregar(selecionado.Origem);
            Estado.Text = "Contato salvo neste computador.";
        }
        else Estado.Text = "Consulta encerrada.";
    }
}
