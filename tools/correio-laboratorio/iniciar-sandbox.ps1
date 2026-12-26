#requires -Version 7.4
# Recebe somente arquivos sintéticos previamente preparados para o convidado.
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Entrada,
    [Parameter(Mandatory)] [string] $Saida,
    [ValidateSet('sandbox.ps1','instalacao.ps1')] [string] $Roteiro = 'sandbox.ps1'
)
$ErrorActionPreference = 'Stop'
function Assert-SucessoSandbox([string] $Passo) {
    if ($LASTEXITCODE -ne 0) { throw "$Passo falhou com o código $LASTEXITCODE." }
}
if (-not (Get-Command wsb.exe -ErrorAction SilentlyContinue)) { throw 'A CLI do Windows Sandbox não está instalada.' }
$entrada = [IO.Path]::TrimEndingDirectorySeparator((Resolve-Path -LiteralPath $Entrada).ProviderPath)
$saida = [IO.Path]::TrimEndingDirectorySeparator((Resolve-Path -LiteralPath $Saida).ProviderPath)
$temp = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetTempPath())
$raiz = [IO.Path]::GetDirectoryName($entrada)
if (-not $raiz.StartsWith($temp + '\', [StringComparison]::OrdinalIgnoreCase) -or
    $raiz -ne [IO.Path]::GetDirectoryName($saida) -or $entrada -eq $saida) {
    throw 'Use duas pastas irmãs diferentes dentro de uma nova pasta em TEMP.'
}
foreach ($pasta in $entrada,$saida) {
    $diretorio = Get-Item -LiteralPath $pasta -Force
    if (-not $diretorio.PSIsContainer) { throw 'Informe diretórios de entrada e saída.' }
    while ($diretorio.FullName -ne $temp) {
        if ($diretorio.Attributes.HasFlag([IO.FileAttributes]::ReparsePoint)) { throw 'O caminho contém uma ligação.' }
        $diretorio = $diretorio.Parent
        if ($null -eq $diretorio) { throw 'Caminho fora da pasta temporária.' }
    }
}
if ((Get-ChildItem -LiteralPath $saida -Force | Select-Object -First 1) -or
    (Get-ChildItem -LiteralPath $entrada -Recurse -Force -Attributes ReparsePoint | Select-Object -First 1)) {
    throw 'A saída precisa estar vazia e a entrada deve conter apenas arquivos locais sem ligações.'
}
if (-not (Test-Path -LiteralPath (Join-Path $entrada $Roteiro) -PathType Leaf)) {
    throw "Roteiro $Roteiro não encontrado na pasta de entrada."
}
$instancias = wsb.exe list --raw | ConvertFrom-Json
Assert-SucessoSandbox 'Consulta da Sandbox'
if ($instancias.WindowsSandboxEnvironments | Where-Object Id) {
    throw 'Há outra instância do Windows Sandbox em execução. A sessão existente foi preservada.'
}
$entradaXml = [Security.SecurityElement]::Escape($entrada)
$saidaXml = [Security.SecurityElement]::Escape($saida)
$config = @"
<Configuration>
  <Networking>Disable</Networking>
  <AudioInput>Disable</AudioInput>
  <VideoInput>Disable</VideoInput>
  <ClipboardRedirection>Disable</ClipboardRedirection>
  <PrinterRedirection>Disable</PrinterRedirection>
  <MemoryInMB>8192</MemoryInMB>
  <MappedFolders>
    <MappedFolder><HostFolder>$entradaXml</HostFolder><SandboxFolder>C:\Lab</SandboxFolder><ReadOnly>true</ReadOnly></MappedFolder>
    <MappedFolder><HostFolder>$saidaXml</HostFolder><SandboxFolder>C:\Saida</SandboxFolder><ReadOnly>false</ReadOnly></MappedFolder>
  </MappedFolders>
</Configuration>
"@
$sandbox = (wsb.exe start --config $config --raw | ConvertFrom-Json).Id
Assert-SucessoSandbox 'Criação da Sandbox'
if (-not ($sandbox -as [guid])) { throw 'A CLI não retornou o identificador da sessão.' }
try {
    Start-Process -FilePath 'wsb.exe' -WindowStyle Hidden -ArgumentList @('connect','--id',$sandbox)
    $limite = [DateTime]::UtcNow.AddMinutes(2)
    do {
        Start-Sleep -Seconds 2
        $pronto = $false
        try {
            $sonda = wsb.exe exec --id $sandbox -r ExistingLogin -c 'cmd.exe /d /c exit 0' --raw 2>$null
            $pronto = $LASTEXITCODE -eq 0 -and ($sonda | ConvertFrom-Json).ExitCode -eq 0
        } catch { $pronto = $false }
    } until ($pronto -or [DateTime]::UtcNow -gt $limite)
    if (-not $pronto) { throw 'A sessão não iniciou no Windows Sandbox em dois minutos.' }
    $executado = wsb.exe exec --id $sandbox -r ExistingLogin -c "powershell.exe -NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File C:\Lab\$Roteiro" --raw
    Assert-SucessoSandbox 'Execução no Windows Sandbox'
    if (($executado | ConvertFrom-Json).ExitCode -ne 0 -or (Test-Path -LiteralPath "$saida\falha.txt") -or -not (Test-Path -LiteralPath "$saida\concluido.txt")) {
        throw "Ensaio incompleto. Confira os registros em $saida."
    }
} finally {
    # Encerrar só a sessão identificada pelo comando start acima.
    wsb.exe stop --id $sandbox --raw
    Assert-SucessoSandbox 'Encerramento da Sandbox'
}
