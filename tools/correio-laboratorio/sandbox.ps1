# Só é executado em C:\Lab, dentro da máquina descartável sem rede.
param([switch] $UsuarioComum)
$ErrorActionPreference = 'Stop'
if ($env:USERNAME -ne 'WDAGUtilityAccount' -or $PSScriptRoot -ne 'C:\Lab') {
    throw 'Exige a pasta mapeada para o ensaio no Windows Sandbox.'
}
if (Get-NetAdapter | Where-Object Status -EQ 'Up') {
    throw 'A sessão deve estar sem rede.'
}

if (Test-Path -LiteralPath C:\Lab\usuario_comum.py) {
    try {
        if (-not $UsuarioComum) {
            $comando = '"powershell.exe -NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File C:\Lab\sandbox.ps1 -UsuarioComum"'
            $p = Start-Process -WindowStyle Hidden -FilePath 'runas.exe' -Wait -PassThru -ArgumentList @('/trustlevel:0x20000',$comando)
            if ($p.ExitCode -ne 0) { throw 'A sessão sem elevação não iniciou.' }
            $limite = [DateTime]::UtcNow.AddHours(14)
            do {
                Start-Sleep -Seconds 1
                if (Test-Path -LiteralPath C:\Saida\falha.txt) { exit 1 }
                if (Test-Path -LiteralPath C:\Saida\concluido.txt) { exit 0 }
            } while ([DateTime]::UtcNow -lt $limite)
            throw 'Tempo limite do ensaio sem elevação.'
        }
        $identidade = [Security.Principal.WindowsIdentity]::GetCurrent()
        if ([Security.Principal.WindowsPrincipal]::new($identidade).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
            throw 'O teste de notificações do Windows exige execução sem elevação.'
        }
        $env:PMVNI_LAB_EXIGIR_AVISOS = '1'
    } catch {
        $_.Exception.Message | Out-File -FilePath C:\Saida\falha.txt -Encoding UTF8
        exit 1
    }
}

$lab = Join-Path $env:TEMP 'PMVNI-Lab'
$env:LOCALAPPDATA = Join-Path $lab 'dados'
$env:APPDATA = Join-Path $lab 'roaming'
$env:OneDrive = Join-Path $lab 'OneDrive'
$env:OneDriveConsumer = $env:OneDrive
$env:PMVNI_DADOS_DIR = $env:LOCALAPPDATA
$env:PMVNI_KIT_RAIZ = Join-Path $lab 'kit'
$env:PYTHONDONTWRITEBYTECODE = '1'
$env:WEBVIEW2_BROWSER_EXECUTABLE_FOLDER = Join-Path $lab 'WebView2'
try {
    foreach ($sub in $lab, $env:LOCALAPPDATA, $env:APPDATA, $env:OneDrive) {
        New-Item -Type Directory -Path $sub -Force | Out-Null
    }
    Set-Location -LiteralPath $lab
    $plano = Get-Content -LiteralPath C:\Lab\rodadas.json -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($plano) {
        $runtime = Get-ChildItem -LiteralPath 'C:\Program Files (x86)\Microsoft\EdgeWebView\Application' -Directory |
            Where-Object { $_.Name -match '^\d+\.\d+\.\d+\.\d+$' -and
                (Test-Path -LiteralPath (Join-Path $_.FullName 'msedgewebview2.exe')) } |
            Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
        if (-not $runtime) { throw 'A imagem do Windows Sandbox não contém o WebView2.' }
        Copy-Item -LiteralPath $runtime.FullName -Destination $env:WEBVIEW2_BROWSER_EXECUTABLE_FOLDER -Recurse
    }
    if (Test-Path -LiteralPath C:\Lab\kit) {
        Copy-Item -LiteralPath C:\Lab\kit -Destination $env:PMVNI_KIT_RAIZ -Recurse
    }
    foreach ($r in $plano) {
        $argumentos = @('-B', 'C:\Lab\medir.py', $r.versao, $r.rodada, '--serie', $r.serie, '--tema', $r.tema)
        if ($r.capturar) { $argumentos += @('--rapido', '--capturar') }
        if ($r.matriz) { $argumentos += '--matriz' }
        if ($r.contraste) { $argumentos += '--alto-contraste' }
        if ($r.avisos) { $argumentos += @('--rapido', '--avisos') }
        if ($r.acionar) { $argumentos += '--acionar-aviso' }
        if ($r.callback) { $argumentos += '--callback' }
        if ($r.diagnostico) { $argumentos += @('--rapido', '--diagnostico', $r.diagnostico) }
        $r.rodada | Out-File -FilePath C:\Saida\andamento.txt -Append -Encoding utf8
        $ErrorActionPreference = 'Continue'
        & C:\Lab\python\python.exe @argumentos *> "C:\Saida\$($r.rodada).log"
        $ErrorActionPreference = 'Stop'
        if ($LASTEXITCODE -ne 0) { throw "Falha na rodada $($r.rodada)." }
    }
    if (Test-Path -LiteralPath C:\Lab\greenmail.py) {
        'greenmail' | Out-File -FilePath C:\Saida\andamento.txt -Append -Encoding utf8
        $ErrorActionPreference = 'Continue'
        & C:\Lab\python\python.exe -B C:\Lab\greenmail.py *> C:\Saida\greenmail.log
        $ErrorActionPreference = 'Stop'
        if ($LASTEXITCODE -ne 0) { throw 'Falha no ensaio com servidor independente.' }
    }
    'OK' | Set-Content -LiteralPath C:\Saida\concluido.txt
} catch {
    $_.Exception.Message | Out-File -FilePath C:\Saida\falha.txt -Encoding UTF8
    $_.ScriptStackTrace | Out-File -FilePath C:\Saida\falha.txt -Append -Encoding UTF8
    exit 1
}
