using System.Diagnostics;
using System.Text;
using Pmvni.Revisao;

namespace Pmvni.Agentes;

/// <summary>Um processo filho do agente (desenho §12.12): <c>ArgumentList</c> (nunca linha de comando montada à mão), sem janela, sem shell, entrada e
/// saídas em UTF-8 sem BOM. A entrada é escrita e fechada logo depois de iniciar; as saídas são lidas por linhas em tarefas próprias, para um agente
/// que escreve muito nunca ficar parado esperando o editor.</summary>
public sealed class ExecucaoProcesso : IDisposable
{
    static readonly UTF8Encoding Utf8 = new(false);

    /// <summary>Limite de caracteres de uma linha comum. Eventos JSON de uma sessão podem trazer blocos maiores.</summary>
    public const int LimiteLinha = 1024 * 1024;
    internal const int LimiteLinhaSessao = 8 * LimiteLinha;

    public const string MarcaLinhaTruncada = " …[linha truncada]";

    /// <summary>Quanto o <see cref="Fim"/> espera as saídas fecharem depois que o processo sai (3 s); só testes mexem.</summary>
    internal static TimeSpan EsperaDasSaidas { get; set; } = TimeSpan.FromSeconds(3);

    /// <summary>Trava de teste: programa fora desta pasta ⇒ <see cref="InvalidOperationException"/> antes de iniciar qualquer coisa. Atalho para
    /// <see cref="TravaDeProgramas.Permitidos"/> com uma pasta só (o roteiro usa a lista inteira: agente falso + LibreOffice).</summary>
    public static string? SomenteExecutaveisEm
    {
        get => TravaDeProgramas.Permitidos is { Count: > 0 } l ? l[0] : null;
        set => TravaDeProgramas.Permitidos = value is null ? null : [value];
    }

    /// <summary>Chamado com o caminho completo de cada programa que partiu de fato (<see cref="TravaDeProgramas.AoIniciar"/>, comum ao LibreOffice do
    /// despacho); o que a trava recusa e um início que falhou nunca chegam aqui.</summary>
    public static Action<string>? AoIniciar
    {
        get => TravaDeProgramas.AoIniciar;
        set => TravaDeProgramas.AoIniciar = value;
    }

    readonly ProcessoInterno programa;
    Process processo => programa.Processo;
    readonly Task<int> fim;
    int cancelado;
    int descartado;

    ExecucaoProcesso(ProcessoInterno programa, Task<int> fim)
    {
        this.programa = programa;
        this.fim = fim;
        Pid = processo.Id;
    }

    public int Pid { get; }

    /// <summary>Termina com o código de saída, depois que o processo saiu e as saídas foram lidas até o fim (ou depois de 3 s sem fechar, se um neto
    /// ficou segurando o canal).</summary>
    public Task<int> Fim => fim;


    /// <param name="tarefa">O job em que o processo entra logo depois de partir (o Codex: encerrado junto com o editor); null = nenhum.</param>
    public static ExecucaoProcesso Iniciar(string exe, IReadOnlyList<string> args, string pastaTrabalho, string? entrada,
        Action<IDictionary<string, string?>> ambiente, Action<string> aoLerSaida, Action<string> aoLerErro, TarefaDoEditor? tarefa = null, GrupoDeProcessos? operacao = null, int limiteLinha = LimiteLinha, Action? aoInterromperLeitura = null)
    {
        var psi = new ProcessStartInfo(exe)
        {
            WorkingDirectory = pastaTrabalho,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = Utf8,
            StandardOutputEncoding = Utf8,
            StandardErrorEncoding = Utf8,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        ambiente(psi.Environment);

        var programa = ProcessoInterno.Iniciar(psi, tarefa, operacao);
        var p = programa.Processo;
        var naTarefa = tarefa?.Contem(p) ?? false;

        // As saídas já estão sendo lidas antes de escrever a entrada: um agente que escreve muito antes de ler tudo não trava o editor.
        var sinal = new Sinal();
        var lerSaida = Task.Run(() => Bombear(programa.StandardOutput, aoLerSaida, sinal, limiteLinha));
        var lerErro = Task.Run(() => Bombear(programa.StandardError, aoLerErro, sinal, limiteLinha));
        void Enviar()
        {
            try
            {
                using var canal = programa.StandardInput;
                if (entrada is not null) canal.Write(entrada);
            }
            catch (IOException) { /* o programa saiu ou fechou a entrada */ }
            catch (ObjectDisposedException) { /* encerrado pelo Editor */ }
        }
        // A entrada pode exceder a capacidade do canal antes de o filho começar a ler.
        // Entregue a execução ao chamador a tempo de registrar Cancelar.
        var enviar = entrada is null ? Task.CompletedTask : Task.Run(Enviar);
        if (entrada is null) Enviar();

        var fim = Task.Run(async () =>
        {
            await p.WaitForExitAsync().ConfigureAwait(false);
            // Espera limitada pelo fim das saídas: um neto que herdou os canais e continua vivo não pode prender o Fim. Passado o prazo, as tarefas de leitura
            // ficam para trás (terminam sozinhas quando o neto sair; o SafeHandle cuida do fechamento) e o que ainda chegar é descartado.
            var canais = Task.WhenAll(lerSaida, lerErro, enviar);
            var espera = aoInterromperLeitura is null ? EsperaDasSaidas : TimeSpan.FromSeconds(15);
            try { await canais.WaitAsync(espera).ConfigureAwait(false); }
            catch (TimeoutException) { Interlocked.Exchange(ref sinal.FalhaAvisada, 1); }
            sinal.Encerrado = true;
            if (!canais.IsCompleted || sinal.FalhaAvisada != 0) aoInterromperLeitura?.Invoke();
            try { return p.ExitCode; }
            catch (Exception e) when (e is InvalidOperationException or ObjectDisposedException) { return -1; }
        });
        return new ExecucaoProcesso(programa, fim) { NaTarefa = naTarefa };
    }

    /// <summary>true se o processo entrou no job pedido em <see cref="Iniciar"/>.</summary>
    public bool NaTarefa { get; private init; }

    sealed class Sinal { public volatile bool Encerrado; public int FalhaAvisada; }

    /// <summary>Lê por linhas (terminadas em "\n"; o "\r" do fim sai). Cada linha tem no máximo <see cref="LimiteLinha"/> caracteres: o excedente é descartado
    /// e a linha termina com <see cref="MarcaLinhaTruncada"/>. Assim um agente que escreve sem nunca quebrar a linha não consome a memória do editor.</summary>
    static void Bombear(StreamReader leitor, Action<string> aoLer, Sinal sinal, int limiteLinha)
    {
        try
        {
            var buffer = new char[8192];
            var linha = new StringBuilder();
            var truncada = false;
            int n;
            while ((n = leitor.Read(buffer, 0, buffer.Length)) > 0)
            {
                if (sinal.Encerrado) return;
                var resto = buffer.AsSpan(0, n);
                while (resto.Length > 0)
                {
                    var i = resto.IndexOf('\n');
                    var parte = i < 0 ? resto : resto[..i];
                    var cabe = limiteLinha - linha.Length;
                    if (parte.Length <= cabe) linha.Append(parte);
                    else { linha.Append(parte[..cabe]); truncada = true; }
                    if (i < 0) break;
                    Emitir();
                    resto = resto[(i + 1)..];
                }
            }
            if (linha.Length > 0 || truncada) Emitir();

            void Emitir()
            {
                if (sinal.Encerrado) { linha.Clear(); truncada = false; return; }
                var texto = linha.ToString().TrimEnd('\r');
                if (truncada)
                {
                    texto += MarcaLinhaTruncada;
                    Interlocked.Exchange(ref sinal.FalhaAvisada, 1);
                }
                linha.Clear();
                if (linha.Capacity > LimiteLinha) linha.Capacity = 8192;
                truncada = false;
                // Uma falha de quem recebe a linha (o registro, a tela) nunca para a leitura: o agente que escreve num canal que ninguém lê trava para sempre.
                try { aoLer(texto); }
                catch (Exception e) when (e is not OutOfMemoryException)
                {
                    if (Interlocked.Exchange(ref sinal.FalhaAvisada, 1) == 0)
                    {
                        try { Pmvni.Revisao.MensagensDeErro.Registrar?.Invoke(e); }
                        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
                    }
                }
            }
        }
        catch (IOException) { /* canal fechado à força (processo morto) */ }
        catch (ObjectDisposedException) { }
    }

    /// <summary>Encerra o processo e todos os filhos dele (<c>Kill(entireProcessTree: true)</c>).</summary>
    public void Cancelar()
    {
        if (Interlocked.Exchange(ref cancelado, 1) == 1) return;
        try { if (!processo.HasExited) processo.Kill(entireProcessTree: true); }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { /* já saiu */ }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref descartado, 1) == 1) return;
        try { if (!processo.HasExited) Cancelar(); }
        catch (InvalidOperationException) { }
        programa.Dispose();
    }

    /// <summary>Roda um comando curto (diagnóstico) e devolve o código e a saída (padrão e de erro juntas). Passou do limite ⇒ mata a árvore e devolve
    /// <c>(-1, "não respondeu em N s")</c>. Cancelar mata a árvore e lança <see cref="OperationCanceledException"/>.</summary>
    public static async Task<(int Codigo, string Saida)> RodarAsync(string exe, IReadOnlyList<string> args, string pastaTrabalho,
        Action<IDictionary<string, string?>> ambiente, TimeSpan limite, CancellationToken ct, GrupoDeProcessos? operacao = null)
    {
        var resultado = await RodarComCanaisAsync(exe, args, pastaTrabalho, ambiente, limite, ct, operacao, separarErro: false).ConfigureAwait(false);
        return (resultado.Codigo, resultado.Saida);
    }

    /// <summary>Para respostas estruturadas, mantém os avisos e diagnósticos fora do JSON mesmo quando o programa termina com sucesso.</summary>
    public static Task<(int Codigo, string Saida, string Erro)> RodarSeparadoAsync(string exe, IReadOnlyList<string> args, string pastaTrabalho,
        Action<IDictionary<string, string?>> ambiente, TimeSpan limite, CancellationToken ct) =>
        RodarComCanaisAsync(exe, args, pastaTrabalho, ambiente, limite, ct, null, separarErro: true);

    static async Task<(int Codigo, string Saida, string Erro)> RodarComCanaisAsync(string exe, IReadOnlyList<string> args, string pastaTrabalho,
        Action<IDictionary<string, string?>> ambiente, TimeSpan limite, CancellationToken ct, GrupoDeProcessos? operacao, bool separarErro)
    {
        ct.ThrowIfCancellationRequested();
        var saida = new StringBuilder();
        var erro = separarErro ? new StringBuilder() : saida;
        // Um aviso grande nunca esgota a reserva da resposta estruturada. Os canais continuam sendo drenados após o limite.
        void Acrescentar(StringBuilder destino, string linha)
        {
            lock (saida)
            {
                var maximo = separarErro && destino == saida ? LimiteLinha : 256 * 1024;
                if (destino.Length >= maximo) return;
                destino.Append(linha, 0, Math.Min(linha.Length, maximo - destino.Length));
                if (destino.Length + Environment.NewLine.Length <= maximo) destino.AppendLine();
            }
        }
        using var execucao = Iniciar(exe, args, pastaTrabalho, null, ambiente,
            linha => Acrescentar(saida, linha), linha => Acrescentar(erro, linha), operacao: operacao);
        using var cancelamento = ct.Register(execucao.Cancelar);
        var primeira = await Task.WhenAny(execucao.Fim, Task.Delay(limite, CancellationToken.None)).ConfigureAwait(false);
        if (ct.IsCancellationRequested)
        {
            execucao.Cancelar();
            throw new OperationCanceledException(ct);
        }
        if (primeira != execucao.Fim)
        {
            execucao.Cancelar();
            await Task.WhenAny(execucao.Fim, Task.Delay(TimeSpan.FromSeconds(3))).ConfigureAwait(false);
            return (-1, string.Create(System.Globalization.CultureInfo.InvariantCulture, $"não respondeu em {(int)Math.Round(limite.TotalSeconds)} s"), "");
        }
        var codigo = await execucao.Fim.ConfigureAwait(false);
        lock (saida) return (codigo, saida.ToString().TrimEnd('\r', '\n'), separarErro ? erro.ToString().TrimEnd('\r', '\n') : "");
    }
}
