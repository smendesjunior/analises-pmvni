namespace Pmvni.Correio;

public sealed record PastaFixada(string ContaId, string Pasta);
public sealed record VistaSalva(string Nome, string Consulta)
{
    public static VistaSalva MeusProcessos => new("Meus processos", "processo:*") { UsaAnalista = true };
    public bool UsaAnalista { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public bool PorAnalista => UsaAnalista || (Nome == "Meus processos" && Consulta == "processo:*");
    public override string ToString() => Nome;
}
public sealed record PreferenciaConversa(string Id, bool Fixada = false, bool Silenciada = false,
    DateTimeOffset? Prazo = null, DateTimeOffset? Adiada = null, bool Aguardando = false,
    Chave? Referencia = null, string[]? Vinculos = null)
{
    public DateTimeOffset? PrazoAvisado { get; init; }
    public DateTimeOffset? PrazoAutomatico { get; init; }
    public DateTimeOffset? EnvioAutomatico { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public DateTimeOffset? PrazoEfetivo => Prazo ?? PrazoAutomatico;
    [System.Text.Json.Serialization.JsonIgnore]
    public bool EmEspera => Aguardando || PrazoAutomatico != null;
    internal bool Manter => Fixada || Silenciada || PrazoEfetivo != null || Adiada != null || Aguardando;
    public ulong? GmailThreadId { get; init; }
    // O Message-ID pode reaparecer sozinho em outra página. Conserve a identidade
    // das mensagens conhecidas, sem guardar o envelope inteiro nas preferências.
    [System.Text.Json.Serialization.JsonInclude]
    internal Dictionary<string, string>? Identidades { get; init; }
    [System.Text.Json.Serialization.JsonInclude]
    internal string[]? IdsAmbiguos { get; init; }
    [System.Text.Json.Serialization.JsonInclude]
    internal string? IdentidadeEnvio { get; init; }
    [System.Text.Json.Serialization.JsonInclude]
    internal bool EnvioNaoLocalizado { get; init; }

    public bool Localizar(Conversa c)
    {
        if (Referencia is not { } r) return Id == c.Id;
        if (r.ContaId != c.Ultima.Mensagem.Chave.ContaId) return false;
        if (GmailThreadId is { } thread && IdGmail(c) is { } outra) return thread == outra;
        if (c.Contem(r)) return true;
        if (Identidades != null)
        {
            foreach (var a in c.Cartoes)
                if (Identidades.TryGetValue(Conversas.Id(a.Mensagem.MessageId), out var conhecida))
                    return conhecida == Conversas.Impressao(a.Mensagem);
        }
        return Id == c.Id && Identidades is not { Count: > 0 } || Vinculos is { Length: > 0 } &&
            c.Cartoes.Any(a => c.Vinculos(a.Mensagem).Any(Vinculos.Contains));
    }

    static ulong? IdGmail(Conversa c) => c.Ultima.Mensagem.GmailThreadId ??
        c.Cartoes.Select(a => a.Mensagem.GmailThreadId).FirstOrDefault(id => id != null);

    public static PreferenciaConversa Criar(Conversa c)
    {
        // Uma resposta pode citar somente a mensagem anterior. Preserve a raiz e os
        // últimos elos inclusive quando um único cabeçalho contiver mais de 64 IDs.
        var raiz = c.Vinculos(c.Cartoes[0].Mensagem).Take(1);
        var recentes = c.Cartoes.Reverse().SelectMany(a => c.Vinculos(a.Mensagem).Reverse());
        var identidades = c.Cartoes.Take(1).Concat(c.Cartoes.Reverse())
            .Select(a => a.Mensagem).Where(m => Conversas.Id(m.MessageId).Length is > 0 and <= 998)
            .DistinctBy(m => Conversas.Id(m.MessageId)).Take(64)
            .ToDictionary(m => Conversas.Id(m.MessageId), Conversas.Impressao);
        return new(c.Id, Referencia: c.Ultima.Mensagem.Chave,
            Vinculos: raiz.Concat(recentes).Distinct().Take(64).ToArray())
            { GmailThreadId = IdGmail(c), Identidades = identidades };
    }
}

public sealed record RegraLocal(string ContaId, string Nome, string De, string Para, string Assunto,
    string? Pasta, string? Etiqueta, bool MarcarLida = false, bool Ativa = true)
{
    public bool Aplicavel(Resumo m) => Ativa && m.Chave.ContaId == ContaId &&
        (!string.IsNullOrWhiteSpace(De) || !string.IsNullOrWhiteSpace(Para) || !string.IsNullOrWhiteSpace(Assunto)) &&
        Pesquisa.Contem(m.De, De) && Pesquisa.Contem(m.Para + " " + m.Cc, Para) && Pesquisa.Contem(m.Assunto, Assunto);
    public override string ToString() => Ativa ? Nome : Nome + " (pausada)";
}
public sealed record AcaoRapida(string ContaId, string Nome, string[] Etiquetas)
{
    internal Alteracao? Preparar(Preferencias opcoes, Resumo mensagem, IEnumerable<Resumo> itens,
        IEnumerable<string> anunciadas)
    {
        if (mensagem.Chave.ContaId != ContaId || Etiquetas.Length == 0) return null;
        // O seletor também oferece as marcas da lista e as anunciadas pela Entrada.
        // Uma categoria sem personalização pode não ter registro salvo no perfil.
        var catalogo = opcoes.Catalogo(ContaId, itens.Prepend(mensagem), anunciadas).ToArray();
        var comparador = mensagem.ComparadorEtiquetas;
        var escolhidas = Etiquetas.ToHashSet(comparador);
        var incluir = catalogo.Where(t => escolhidas.Contains(t.Chave)).ToArray();
        if (incluir.Length != Etiquetas.Length) return null;
        var retirar = incluir.Any(t => t.Tipo == TipoEtiqueta.Responsavel)
            ? catalogo.Where(t => t.Tipo == TipoEtiqueta.Responsavel && !escolhidas.Contains(t.Chave) &&
                mensagem.Etiquetas.Contains(t.Chave, comparador)).Select(t => t.Chave).ToArray()
            : [];
        return new(Adicionar: Etiquetas, Remover: retirar);
    }
}
public sealed record PessoaCorreio(string ContaId, string Nome, string Enderecos, string? Telefone = null,
    string? Empresa = null, string? VCard = null, string? Origem = null)
{
    public bool Grupo { get; init; }
    public ReferenciaDav? Remoto { get; init; }
    public override string ToString() => $"{Nome} · {Enderecos}";
}
public sealed record Compromisso(string ContaId, string Id, string Titulo, DateTimeOffset Inicio,
    DateTimeOffset? Fim, string Descricao, string Local, bool Tarefa, bool Concluido = false, string? Ics = null,
    string? Origem = null)
{
    public bool DiaInteiro { get; init; }
    public bool SemData { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool FusoPendente { get; init; }
    public ReferenciaDav? Remoto { get; init; }
}
public enum TipoProvedor { CardDav, CalDav, Ics, Ldap, Conversa, Outro }
public sealed record ProvedorCorreio(string Id, TipoProvedor Tipo, string Nome, string Endereco,
    string Usuario = "", string ContaId = "", bool Ativo = false)
{
    public string? Protocolo { get; init; }
    public int? Porta { get; init; }
    public Tls? Seguranca { get; init; }
    public override string ToString() => Nome + (Ativo ? "" : " (desativado)");
}
public sealed record SegurancaIdentidade(string ContaId, string Endereco, bool Assinar, bool Criptografar,
    string CertificadoAssinatura, string CertificadoCifra, string ChavePgp, bool ReciboLeitura, bool ReciboEntrega)
{
    // Nulo preserva a referência migrada sem autorizar uma chave. Vazio seleciona S/MIME.
    // Apenas uma impressão completa confirmada localmente habilita OpenPGP nesta identidade.
    public string? ImpressaoOpenPgp { get; init; }
}
public sealed record VinculoIdentidade(string ContaId, string Endereco, Servidor? Smtp,
    Dictionary<FuncaoPasta, string> Pastas, bool FormatoHtml, bool Citar, bool AssinaturaNaResposta,
    bool AssinaturaNoEncaminhamento)
{
    public bool RevisarSmtp { get; init; }
    public FuncaoPasta[] RevisarPastas { get; init; } = [];
}

public sealed record Preferencias
{
    public int Versao { get; init; } = 1;
    public Conta[] Contas { get; init; } = [];
    public Etiqueta[] Etiquetas { get; init; } = [];
    [System.Text.Json.Serialization.JsonInclude]
    internal EdicaoEtiqueta[] EdicoesEtiquetas { get; init; } = [];
    public RegraLocal[] Regras { get; init; } = [];
    public PreferenciaConversa[] Conversas { get; init; } = [];
    public PastaFixada[] Favoritos { get; init; } = [];
    public AcaoRapida[] Acoes { get; init; } = [];
    public PessoaCorreio[] Pessoas { get; init; } = [];
    public Compromisso[] Agenda { get; init; } = [];
    public ProvedorCorreio[] Provedores { get; init; } = [];
    public SegurancaIdentidade[] SegurancaIdentidades { get; init; } = [];
    public VinculoIdentidade[] VinculosIdentidades { get; init; } = [];
    public ReferenciaEtiqueta[] ReferenciasEtiquetas { get; init; } = [];
    public string[] ContasGmail { get; init; } = [];
    public string? ImportacaoCorreio { get; init; }
    public bool ImportacaoRevertida { get; init; }
    public EtiquetaAnalista[] AnalistasDosProcessos { get; init; } = [];
    public bool AcompanhamentoAutomatico { get; init; } = true;
    [System.Text.Json.Serialization.JsonInclude]
    internal Dictionary<string, PosicaoEnvios> EnviosConferidos { get; init; } = [];
    public VistaSalva[] Vistas { get; init; } = [
        new("Aguardando resposta", "estado:aguardando"), new("Com anexos", "tem:anexo"),
        VistaSalva.MeusProcessos, new("Acompanhar", "estado:prazo"), new("Adiados", "estado:adiado")];
    public string[] RemetentesComImagens { get; init; } = [];
    public bool Unificada { get; init; }
    public bool Compacta { get; init; }
    public bool PastasRecolhidas { get; init; }
    public bool LeituraAmpla { get; init; }
    public bool RecentesPrimeiro { get; init; }
    public bool Notificar { get; init; } = true;
    public bool MostrarPrevia { get; init; }
    public bool Silenciosa { get; init; }
    public const int LarguraPadraoPastas = 216;
    public double LarguraPastas { get; init; } = LarguraPadraoPastas;
    public double LarguraLista { get; init; } = 308;

    internal Preferencias AlterarVista(VistaSalva? anterior, VistaSalva? nova)
    {
        // Perfis antigos podem conter duas pesquisas iguais. Edite somente a
        // instância escolhida, inclusive se a lista mudar com o diálogo aberto.
        var vistas = Vistas.ToList();
        var posicao = anterior == null ? vistas.Count : vistas.FindIndex(v => ReferenceEquals(v, anterior));
        if (posicao < 0)
            throw new InvalidOperationException("A pesquisa foi alterada. Abra a lista novamente.");
        if (anterior != null) vistas.RemoveAt(posicao);
        if (nova != null)
        {
            if (nova.PorAnalista && vistas.Any(v => v.PorAnalista))
                throw new ArgumentException("Já existe uma pasta Meus processos. Edite a pesquisa existente.");
            if (vistas.Contains(nova))
                throw new ArgumentException("Já existe uma pesquisa com esse nome e esses critérios.");
            vistas.Insert(posicao, nova);
        }
        return this with { Vistas = [.. vistas] };
    }

    internal PreferenciaConversa? Configurada(Conversa c)
    {
        PreferenciaConversa? candidata = null;
        bool ambigua = false;
        foreach (var p in Conversas)
        {
            if (!p.Localizar(c)) continue;
            if (p.Referencia is { } r && c.Contem(r)) return p;
            ambigua |= candidata != null;
            candidata = p;
        }
        return ambigua ? null : candidata;
    }
    public PreferenciaConversa DaConversa(Conversa c) => Configurada(c) ?? new(c.Id, Referencia: c.Ultima.Mensagem.Chave);

    internal Preferencias ConferirIdentificador(Resumo mensagem)
    {
        if (mensagem.GmailThreadId != null || string.IsNullOrEmpty(mensagem.MessageId)) return this;
        var id = global::Pmvni.Correio.Conversas.Id(mensagem.MessageId);
        bool Colisao(PreferenciaConversa p) => p.Referencia?.ContaId == mensagem.Chave.ContaId &&
            p.GmailThreadId == null && p.Vinculos?.Contains(id) == true &&
            p.Identidades != null && p.Identidades.TryGetValue(id, out var conhecida) &&
            conhecida != global::Pmvni.Correio.Conversas.Impressao(mensagem);
        if (!Conversas.Any(Colisao)) return this;
        // Se o segundo envelope chegar sozinho pelo IDLE, as respostas que apenas
        // citam o ID em colisão também devem permanecer sem associação automática.
        return this with { Conversas = Conversas.Select(p => Colisao(p)
            ? p with { Vinculos = p.Vinculos!.Where(v => v != id).ToArray(),
                IdsAmbiguos = (p.IdsAmbiguos ?? []).Append(id).Distinct().TakeLast(64).ToArray() } : p).ToArray() };
    }
    public Preferencias Alterar(Conversa c, Func<PreferenciaConversa, PreferenciaConversa> alterar,
        bool encerramentoManual = false)
    {
        var existente = DaConversa(c);
        var nova = alterar(existente);
        if (nova.PrazoEfetivo != existente.PrazoEfetivo) nova = nova with { PrazoAvisado = null };
        if (nova.PrazoAutomatico == null) nova = nova with
            { EnvioAutomatico = null, IdentidadeEnvio = null, EnvioNaoLocalizado = false };
        var vinculos = PreferenciaConversa.Criar(c);
        var anteriores = nova.Vinculos ?? [];
        var identidades = vinculos.Identidades!;
        if (anteriores.Length > 0 && identidades.Count < 64 &&
            existente.Identidades?.TryGetValue(anteriores[0], out var raiz) == true)
            identidades.TryAdd(anteriores[0], raiz);
        foreach (var par in existente.Identidades ?? [])
            if (identidades.Count < 64) identidades.TryAdd(par.Key, par.Value);
        var envio = nova.PrazoAutomatico == null ? null : c.Cartoes.SelectMany(a => a.Ocorrencias)
            .FirstOrDefault(m => m.Chave == nova.Referencia);
        var ambiguos = (existente.IdsAmbiguos ?? []).Concat(identidades.Keys.Where(id =>
            c.IdsAmbiguos?.Contains(id) == true)).Distinct().TakeLast(64).ToArray();
        nova = nova with { Referencia = nova.PrazoAutomatico != null ? nova.Referencia ?? vinculos.Referencia : vinculos.Referencia,
            GmailThreadId = vinculos.GmailThreadId ?? existente.GmailThreadId,
            Identidades = identidades, IdsAmbiguos = ambiguos.Length == 0 ? null : ambiguos,
            IdentidadeEnvio = envio == null ? nova.IdentidadeEnvio : global::Pmvni.Correio.Conversas.Impressao(envio),
            EnvioNaoLocalizado = envio == null && nova.EnvioNaoLocalizado,
            Vinculos = anteriores.Take(1).Concat(vinculos.Vinculos ?? []).Concat(anteriores)
                .Where(id => c.IdsAmbiguos?.Contains(id) != true && !ambiguos.Contains(id)).Distinct().Take(64).ToArray() };
        var atuais = Conversas.Where(p => !ReferenceEquals(p, existente));
        if (nova.Manter) atuais = atuais.Append(nova);
        var resultado = this with { Conversas = atuais.ToArray() };
        // Ao consultar uma mensagem antiga da mesma conversa, o servidor pode
        // devolver novamente o envio que o usuário acabou de dispensar.
        if (encerramentoManual && existente.PrazoAutomatico != null && nova.PrazoAutomatico == null &&
            existente.Referencia is { } chave && EnviosConferidos.TryGetValue(chave.ContaId, out var posicao) &&
            posicao.Pasta == chave.Pasta && posicao.Validade == chave.UidValidity && !posicao.Encerrados.Contains(chave.Uid))
            resultado = resultado with { EnviosConferidos = new(EnviosConferidos)
                { [chave.ContaId] = posicao with { Encerrados = [.. posicao.Encerrados, chave.Uid] } } };
        return resultado;
    }

    internal static bool? CorrespondeAoEstado(PreferenciaConversa? p, string? estado, DateTimeOffset agora) =>
        estado switch
        {
            "aguardando" => p?.EmEspera == true,
            "prazo" => p?.PrazoEfetivo != null,
            "adiado" => p?.Adiada > agora,
            "fixada" => p?.Fixada == true,
            "silenciada" => p?.Silenciada == true,
            _ => null
        };

    public bool Exibir(Conversa c, string? estado, DateTimeOffset agora)
    {
        var p = Configurada(c);
        return CorrespondeAoEstado(p, estado, agora) ?? !(p?.Adiada > agora);
    }

    public bool UsaMarcadoresGmail(string contaId) => ContasGmail.Contains(contaId);
    internal StringComparer ComparadorEtiquetas(string contaId) => Etiqueta.Comparador(UsaMarcadoresGmail(contaId));

    internal bool ChaveAnteriorSemMarcador(string contaId, string? chave, bool gmailConfirmado = false) =>
        chave != null && (gmailConfirmado || UsaMarcadoresGmail(contaId)) &&
        Etiquetas.Any(e => e.ContaId == contaId && e.Chave == chave && e.ImportadaImap && !e.MarcadorGmail);

    internal Preferencias ComMarcadores(string contaId, IReadOnlyList<PastaRemota> pastas)
    {
        // LIST não autoriza escrever um rótulo em uma mensagem. Estes itens alimentam
        // somente o catálogo do seletor, inclusive antes de a primeira página exibir a etiqueta.
        bool gmail = pastas.Any(p => p.Gmail);
        bool jaEra = UsaMarcadoresGmail(contaId);
        if (!gmail && !jaEra && !Etiquetas.Any(e => e.ContaId == contaId && e.MarcadorGmail)) return this;
        bool Automatica(Etiqueta e) => e.ContaId == contaId && e.MarcadorGmail && !e.ImportadaImap &&
            e.OrigemCor != OrigemCorEtiqueta.Local;
        var originais = Etiquetas.Where(e => e.ContaId == contaId && !Automatica(e)).ToArray();
        var nomes = pastas.Where(p => p.Gmail && !p.Compartilhada && p.Selecionavel && p.Funcao == FuncaoPasta.Comum &&
                Transporte.CorreioMailKit.ChaveValida(p.Nome, true))
            .Select(p => p.Nome).ToHashSet(StringComparer.Ordinal);
        // Uma chave importada e uma etiqueta compartilhada podem ter o mesmo
        // texto. Só a etiqueta atual deve receber o marcador listado no Gmail.
        var coincidencias = new Dictionary<Etiqueta, bool>();
        foreach (var e in originais.OrderBy(e => e.ImportadaImap))
        {
            bool existe = nomes.Remove(e.Chave);
            if ((e.ImportadaImap || e.OrigemCor == OrigemCorEtiqueta.Local) && e.MarcadorGmail != existe)
                coincidencias[e] = existe;
        }
        var marcadores = nomes.Select(nome =>
            {
                var sugerida = Etiqueta.Desconhecida(contaId, nome, originais, ReferenciasEtiquetas, gmail: true);
                return sugerida with { MarcadorGmail = true, OrigemCor = sugerida.OrigemCor == OrigemCorEtiqueta.Local
                    ? OrigemCorEtiqueta.Importada : sugerida.OrigemCor };
            })
            .OrderBy(e => e.Chave, StringComparer.Ordinal).ToArray();
        if (gmail == jaEra && coincidencias.Count == 0 && Etiquetas.Where(Automatica).SequenceEqual(marcadores)) return this;
        return this with
        {
            ContasGmail = gmail == jaEra ? ContasGmail : gmail ? [.. ContasGmail, contaId] :
                ContasGmail.Where(id => id != contaId).ToArray(),
            Etiquetas = [.. Etiquetas.Where(e => !Automatica(e)).Select(e => e.ContaId == contaId &&
                coincidencias.TryGetValue(e, out bool existe) ? e with { MarcadorGmail = existe } : e), .. marcadores]
        };
    }

    // Ao recolorir, parta da entrada persistida, não da projeção que já pode
    // ter decodificado o nome ou inferido o responsável de uma chave antiga.
    internal Preferencias SalvarEtiqueta(Etiqueta exibida, bool somenteCor = false)
    {
        if (!PaletaEtiquetasEmail.Valida(exibida.Cor)) throw new ArgumentException("Confira a cor da etiqueta.");
        bool gmail = UsaMarcadoresGmail(exibida.ContaId);
        var comparar = Etiqueta.Comparador(gmail);
        // O catálogo compartilhado pode chegar antes da criação do marcador no
        // Gmail. Nesse intervalo existe também a chave oculta do perfil antigo.
        int indice = Array.FindIndex(Etiquetas, e => e.ContaId == exibida.ContaId &&
            (!gmail || !e.ImportadaImap || e.MarcadorGmail) && comparar.Equals(e.Chave, exibida.Chave));
        var atual = indice < 0 ? exibida : Etiquetas[indice];
        var nova = atual with { Cor = exibida.Cor, OrigemCor = OrigemCorEtiqueta.Local };
        if (!somenteCor) nova = nova with { Nome = exibida.Nome, Tipo = exibida.Tipo, Ordem = exibida.Ordem };
        if (indice < 0) return this with { Etiquetas = [.. Etiquetas, nova] };
        var etiquetas = (Etiqueta[])Etiquetas.Clone();
        etiquetas[indice] = nova;
        return this with { Etiquetas = etiquetas };
    }

    // As cinco categorias padrão do IMAP continuam intactas nos FLAGS do servidor.
    static bool CategoriaPadrao(Etiqueta e) =>
        (e.Chave.ToLowerInvariant(), e.Nome.Trim().ToUpperInvariant()) is
            ("$label1", "IMPORTANTE") or ("$label2", "TRABALHO") or ("$label3", "PESSOAL")
            or ("$label4", "PENDENTE") or ("$label5", "MAIS TARDE");

    public IEnumerable<Etiqueta> Catalogo(string contaId, IEnumerable<Resumo> itens, IEnumerable<string>? anunciadas = null)
    {
        bool gmail = UsaMarcadoresGmail(contaId);
        var comparador = Etiqueta.Comparador(gmail);
        var daConta = Etiquetas.Where(e => e.ContaId == contaId && Etiqueta.ChaveExibivel(e.Chave, gmail));
        var visiveis = gmail ? daConta.Where(e => !e.ImportadaImap || e.MarcadorGmail) : daConta;
        return visiveis.Select(e => e.ParaExibicao(daConta, ReferenciasEtiquetas, gmail))
            .Concat(itens.Where(m => m.Chave.ContaId == contaId)
                .SelectMany(m => m.Etiquetas, (m, chave) => (Chave: chave, Gmail: gmail || m.UsaMarcadoresGmail))
                .Concat(gmail || anunciadas == null ? [] : anunciadas.Where(Transporte.CorreioMailKit.ChaveDeUsuario)
                    .Select(chave => (Chave: chave, Gmail: false)))
                .Where(k => Etiqueta.ChaveExibivel(k.Chave, k.Gmail)).DistinctBy(k => k.Chave, comparador)
                .Select(k => Etiqueta.Desconhecida(contaId, k.Chave, daConta, ReferenciasEtiquetas, k.Gmail)))
            // A chave anunciada pelo servidor pode reaparecer sem o nome após o filtro.
            // Primeiro decida a representação, respeitando as renomeações do usuário.
            .DistinctBy(e => e.Chave, comparador)
            .Where(e => gmail || e.Tipo != TipoEtiqueta.Categoria || !CategoriaPadrao(e))
            .OrderByDescending(e => e.Tipo).ThenBy(e => e.Ordem).ThenBy(e => e.Nome);
    }
}

public sealed record Autorizacao(string Imap, string Smtp)
{
    public Transporte.Renovacao? Renovar { get; init; }
    public override string ToString() => "[Credencial protegida]";
}
public sealed record Chegada(Resumo Mensagem, string Token, bool MostrarPrevia, bool Silenciosa)
{
    internal (string Titulo, string Texto) TextoDoAviso()
    {
        if (!MostrarPrevia) return ("Novo e-mail", "Você recebeu uma mensagem. Abra a conversa para ler.");

        // O envelope IMAP já passou pela decodificação MIME. Trate a marcação que
        // alguns remetentes deixam nos cabeçalhos sem consultar o corpo da mensagem.
        static string Cabecalho(string? valor)
        {
            if (string.IsNullOrWhiteSpace(valor)) return "";
            var trecho = valor[..Math.Min(valor.Length, Transporte.CorreioMailKit.LimitePrevia)];
            var texto = Transporte.CorreioMailKit.NormalizarPrevia(System.Net.WebUtility.HtmlDecode(trecho));
            return texto.Contains("=?", StringComparison.Ordinal) && texto.Contains("?=", StringComparison.Ordinal)
                ? "" : texto;
        }

        string autor;
        if (MimeKit.MailboxAddress.TryParse(Mensagem.De, out var de))
        {
            var nome = Cabecalho(de.Name);
            autor = nome.Length > 0 ? $"{nome} <{de.Address}>" : de.Address;
        }
        else autor = Cabecalho(Mensagem.De);
        var assunto = Cabecalho(Mensagem.Assunto);
        return (autor.Length > 0 ? "E-mail · " + autor : "Novo e-mail",
            assunto.Length > 0 ? assunto : "(Sem assunto)");
    }
}
public sealed record EstadoCaixa(string ContaId, AvisoCaixa Aviso, int? TotalNaoLidas);
public sealed record DestinoAviso(string Token, Chave Chave, DateTimeOffset Quando);

/// <summary>O primeiro IDLE e as mudanças de UIDVALIDITY estabelecem nova linha de base.
/// Alterações de flags ou devolução do mesmo UIDNEXT não representam nova mensagem.</summary>
internal sealed class ControleChegadas
{
    AvisoCaixa? ultimo;
    public uint PrimeiroUid { get; private set; }
    public uint? Registrar(AvisoCaixa atual)
    {
        var anterior = ultimo;
        if (!atual.Online || atual.UidValidity == 0 || atual.ProximoUid == null) return null;
        if (anterior?.UidValidity != atual.UidValidity) PrimeiroUid = atual.ProximoUid.Value;
        if (ultimo == null || atual.UidValidity != ultimo.UidValidity || atual.ProximoUid > ultimo.ProximoUid)
            ultimo = atual;
        return anterior?.UidValidity == atual.UidValidity && anterior.ProximoUid < atual.ProximoUid ? anterior.ProximoUid : null;
    }
}
