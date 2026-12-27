param([Parameter(Mandatory)] [string] $Dados)
$ErrorActionPreference = 'Stop'
$local = [IO.Path]::GetFullPath($Dados)
$raiz = [IO.Path]::GetFullPath((Join-Path $env:TEMP 'PMVNI-Lab')) + '\'
if ($env:USERNAME -ne 'WDAGUtilityAccount' -or $PSScriptRoot -ne 'C:\Lab' -or
    -not $local.StartsWith($raiz, [StringComparison]::OrdinalIgnoreCase) -or
    -not (Test-Path -LiteralPath "$local\marcador-laboratorio") -or
    (Get-NetAdapter | Where-Object Status -EQ 'Up')) {
    throw 'A prova do aviso exige a Sandbox do ensaio sem rede.'
}
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;

public static class CentralDaSandbox
{
    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(IntPtr hwnd, out int pid);

    [StructLayout(LayoutKind.Explicit, Size=40)]
    struct Tecla
    {
        [FieldOffset(0)] public uint Tipo;
        [FieldOffset(8)] public ushort Codigo;
        [FieldOffset(12)] public uint Flags;
    }
    [DllImport("user32.dll", SetLastError=true)]
    static extern uint SendInput(uint quantidade, Tecla[] teclas, int tamanho);

    public static void Abrir()
    {
        // Atalho fixo Win+N, exclusivamente na máquina descartável.
        var teclas = new Tecla[] {
            new Tecla { Tipo=1, Codigo=0x5B }, new Tecla { Tipo=1, Codigo=0x4E },
            new Tecla { Tipo=1, Codigo=0x4E, Flags=2 }, new Tecla { Tipo=1, Codigo=0x5B, Flags=2 }
        };
        if (IntPtr.Size != 8 || SendInput(4, teclas, 40) != 4)
            throw new InvalidOperationException("Não foi possível abrir a Central.");
    }
}
'@
$desktop = [System.Windows.Automation.AutomationElement]::RootElement
$condicao = [System.Windows.Automation.Condition]::TrueCondition
$partes = [System.Windows.Automation.TreeScope]::Descendants
$padrao = [System.Windows.Automation.InvokePattern]::Pattern
$prazo = [DateTime]::UtcNow.AddSeconds(175)
do {
    Start-Sleep -Milliseconds 150
    if ([DateTime]::UtcNow -ge $prazo) { throw 'O Editor nao confirmou a entrega do aviso.' }
} until (Test-Path -LiteralPath "$local\acionar.txt")
$prazo = [DateTime]::UtcNow.AddSeconds(25)
$abrir = [DateTime]::UtcNow.AddSeconds(3)
$estado = [ordered]@{titulo=$false; texto=$false; botao=$false; acionado=$false; atalho=$false; expandiu=$false}
$vistos = @{}
$controles = @{}
do {
    if (-not $estado.atalho -and -not $estado.titulo -and [DateTime]::UtcNow -gt $abrir) {
        [CentralDaSandbox]::Abrir()
        $estado.atalho = $true
        Start-Sleep -Milliseconds 800
    }
    # O CoreWindow da Central pode não aparecer entre os filhos da Área de
    # Trabalho. Assim que o painel abre, o HWND de primeiro plano o identifica.
    $janelas = @($desktop.FindAll([System.Windows.Automation.TreeScope]::Children, $condicao))
    $hwnd = [CentralDaSandbox]::GetForegroundWindow()
    $frente = $null
    $idFrente = 0
    if ($hwnd -ne [IntPtr]::Zero) {
        [CentralDaSandbox]::GetWindowThreadProcessId($hwnd, [ref]$idFrente) | Out-Null
        $frente = [System.Windows.Automation.AutomationElement]::FromHandle($hwnd)
        $janelas += $frente
    }
    foreach ($janela in $janelas) {
        try {
            $idJanela = if ([Object]::ReferenceEquals($janela, $frente)) { $idFrente } else { $janela.Current.ProcessId }
            $processo = Get-Process -Id $idJanela -ErrorAction SilentlyContinue
            if ($null -eq $processo -or $processo.ProcessName -notin 'ShellExperienceHost','ShellHost','explorer') { continue }
            # O aplicativo de ensaio precisa confirmar o identificador da mensagem
            # antes de permitir a ação. Não interagir com outro aviso da sessão.
            $objetos = $janela.FindAll($partes, $condicao)
            $vistos[$processo.ProcessName] = [Math]::Max([int]$vistos[$processo.ProcessName],$objetos.Count)
            $titulo = $false
            $botoes = @()
            $expandir = @()
            foreach ($item in $objetos) {
                $nome = $item.Current.Name
                if ($nome -like '*Novo e-mail*') { $titulo = $true }
                if ($nome -like '*Você recebeu uma mensagem. Abra a conversa para ler.*') { $estado.texto = $true }
                if ($item.Current.AutomationId -match 'Notif|xpand|Chevron|ction') {
                    $controles[$item.Current.AutomationId] = $item.Current.ControlType.ProgrammaticName
                }
                if ($item.Current.AutomationId -ceq 'ExpandButton' -and
                    $nome -match 'Expandir esta notificação|Expand this notification' -and
                    $item.Current.IsEnabled -and -not $item.Current.IsOffscreen) {
                    $expandir += $item
                }
                if ($nome -ceq 'Abrir conversa' -and $item.Current.ControlType -eq [System.Windows.Automation.ControlType]::Button -and
                    $item.Current.IsEnabled -and -not $item.Current.IsOffscreen) {
                    $botoes += $item
                }
            }
            if ($titulo) { $estado.titulo = $true }
            if ($botoes.Count -eq 1) { $estado.botao = $true }
            if ($titulo -and $botoes.Count -eq 0 -and $expandir.Count -eq 1 -and -not $estado.expandiu) {
                $invocar = $null
                if ($expandir[0].TryGetCurrentPattern($padrao,[ref]$invocar)) {
                    $invocar.Invoke()
                    $estado.expandiu = $true
                    Start-Sleep -Milliseconds 350
                    continue
                }
            }
            if ($titulo -and $botoes.Count -eq 1) {
                $invocar = $null
                if ($botoes[0].TryGetCurrentPattern($padrao,[ref]$invocar)) {
                    $invocar.Invoke()
                    $estado.acionado = $true
                    break
                }
            }
        } catch [System.Windows.Automation.ElementNotAvailableException] { continue }
    }
    if ($estado.acionado) { break }
    Start-Sleep -Milliseconds 150
} while ([DateTime]::UtcNow -lt $prazo)
$estado['elementos'] = $vistos
$estado['controles'] = $controles
$estado | ConvertTo-Json | Set-Content -LiteralPath "$local\acao-windows.json" -Encoding UTF8
if (-not $estado.acionado) { exit 1 }
