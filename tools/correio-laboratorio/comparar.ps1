#requires -Version 7.4
# Publica somente cópias instrumentadas em TEMP. Não chama o instalador da estação.
[CmdletBinding()]
param(
    [ValidateSet('depois')] [string] $Versao = 'depois',
    [ValidateRange(3,12)] [int] $Repeticoes = 3,
    [switch] $Capturas,
    [switch] $SomenteCapturas,
    [switch] $Matriz,
    [switch] $AltoContraste,
    [switch] $Avisos,
    [switch] $SomenteAvisos,
    [switch] $ExigirAvisosWindows,
    [switch] $AcionarAviso,
    [switch] $ConferirCallback,
    [switch] $SomentePreparar,
    [ValidateSet(60,120,180,240)] [int] $SomenteRetencao,
    [string] $GreenMailJar,
    [string] $JavaPortatil,
    [switch] $SomenteGreenMail
)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\..')).Path
if ($SomenteAvisos) {
    if ($SomenteGreenMail -or $Capturas -or $SomenteCapturas -or $Matriz -or $SomenteRetencao) {
        throw 'O ensaio exclusivo de avisos é uma execução separada do novo Editor.'
    }
    $Avisos = $true
}
if ($SomenteRetencao) {
    if ($SomenteGreenMail -or $Capturas -or $SomenteCapturas -or $Avisos -or $Matriz) {
        throw 'A análise de retenção requer uma execução separada do novo Editor.'
    }
}
if ($AcionarAviso -and (-not $Avisos -or -not $ExigirAvisosWindows)) { throw 'Use -AcionarAviso com -Avisos e -ExigirAvisosWindows.' }
if ($ConferirCallback -and (-not $Avisos -or -not $ExigirAvisosWindows)) { throw 'Use -ConferirCallback com -Avisos e -ExigirAvisosWindows.' }
if ($AltoContraste -and -not $Matriz) { throw 'A rodada de alto contraste exige -Matriz.' }
if (($SomenteGreenMail -or $GreenMailJar -or $JavaPortatil) -and (-not $GreenMailJar -or -not $JavaPortatil)) {
    throw 'Informe -GreenMailJar e -JavaPortatil para a verificação por servidor independente.'
}
if ($SomenteGreenMail -and ($Capturas -or $SomenteCapturas -or $Avisos -or $Matriz -or $ExigirAvisosWindows)) {
    throw 'A execução exclusiva do servidor não abre a interface.'
}
$raiz = [IO.Directory]::CreateTempSubdirectory('PMVNI-medicao-').FullName
$entrada = Join-Path $raiz 'entrada'
$saida = Join-Path $raiz 'saida'
$versoes = @($Versao)
if ($SomenteGreenMail) { $versoes = @() }
New-Item -ItemType Directory -Path $entrada,$saida | Out-Null
Write-Host "Resultados do ensaio em $saida"

function Assert-SucessoEnsaio([string] $Passo) {
    if ($LASTEXITCODE -ne 0) { throw "$Passo falhou com o código $LASTEXITCODE." }
}

function Copiar-PythonEnsaio {
    $python = Split-Path -Parent (Get-Command python.exe -CommandType Application | Select-Object -First 1).Path
    $destino = Join-Path $entrada 'python'
    New-Item -ItemType Directory -Path "$destino\Lib\site-packages" -Force | Out-Null
    Get-ChildItem -LiteralPath $python -File |
        Where-Object { $_.Name -match '^python(314|3)?\.(dll|exe)$|^vcruntime.*\.dll$' } |
        Copy-Item -Destination $destino
    Copy-Item -LiteralPath "$python\DLLs" -Destination $destino -Recurse
    Get-ChildItem -LiteralPath "$python\Lib" |
        Where-Object { $_.Name -notin @('site-packages','test','__pycache__','idlelib','tkinter','turtledemo','venv','ensurepip') } |
        Copy-Item -Destination "$destino\Lib" -Recurse
    foreach ($item in 'cryptography','psutil','cffi','_cffi_backend.cp314-win_amd64.pyd','pycparser') {
        $modulo = Join-Path "$python\Lib\site-packages" $item
        if (Test-Path -LiteralPath $modulo) {
            Copy-Item -LiteralPath $modulo -Destination "$destino\Lib\site-packages" -Recurse
        }
    }
    & "$destino\python.exe" -I -B -c 'import sys, ssl, psutil, cryptography; from cryptography import x509; assert sys.version_info[:2] == (3, 14)'
    Assert-SucessoEnsaio 'Python 3.14 com cryptography e psutil'
}

function Publicar-SondaEnsaio([string] $Build) {
    $copia = Join-Path $raiz $Build
    New-Item -ItemType Directory -Path $copia | Out-Null
    # Inclui fontes novas e modificadas, exclui bin, obj e dados ignorados.
    $arquivos = git -C $repo -c core.quotePath=false ls-files --cached --others --exclude-standard -- src Directory.Build.props
    Assert-SucessoEnsaio 'Listagem da cópia em validação'
    foreach ($relativo in $arquivos) {
        $origem = Join-Path $repo $relativo
        if (-not (Test-Path -LiteralPath $origem -PathType Leaf)) { continue }
        $alvo = [IO.Path]::GetFullPath((Join-Path $copia $relativo))
        if (-not $alvo.StartsWith($copia + '\',[StringComparison]::OrdinalIgnoreCase)) {
            throw 'Caminho de origem inesperado.'
        }
        [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($alvo)) | Out-Null
        Copy-Item -LiteralPath $origem -Destination $alvo
    }
    python.exe -B "$PSScriptRoot\instrumentar.py" $copia $Build
    Assert-SucessoEnsaio 'Sonda em cópia temporária'
    dotnet publish "$copia\src\Pmvni.App\Pmvni.App.csproj" -c Release -p:Platform=x64 -r win-x64 --self-contained true -o "$raiz\publicacao-$Build"
    Assert-SucessoEnsaio "Compilação $Build"
    Copy-Item -LiteralPath "$raiz\publicacao-$Build\Pmvni.App.exe" -Destination "$entrada\$Build.exe"
}

if (-not (Get-Command wsb.exe -ErrorAction SilentlyContinue)) { throw 'A CLI do Windows Sandbox não está instalada.' }
Copiar-PythonEnsaio
foreach ($item in 'medir.py','mensagens.py','protocolo.py','servidor.py','sandbox.ps1','acionar-aviso.ps1') {
    if ($item.EndsWith('.ps1')) {
        # O convidado usa Windows PowerShell 5.1, que espera BOM para textos com acentos.
        Get-Content -LiteralPath (Join-Path $PSScriptRoot $item) -Raw -Encoding utf8 |
            Set-Content -LiteralPath (Join-Path $entrada $item) -Encoding utf8BOM
    } else {
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot $item) -Destination $entrada
    }
}
foreach ($build in $versoes) { Publicar-SondaEnsaio $build }
if ($ExigirAvisosWindows) {
    Copy-Item -LiteralPath "$PSScriptRoot\usuario_comum.py" -Destination $entrada
}
if ($GreenMailJar) {
    & "$PSScriptRoot\preparar-greenmail.ps1" -GreenMailJar $GreenMailJar -JavaPortatil $JavaPortatil -Destino "$entrada\greenmail"
    Copy-Item -LiteralPath "$PSScriptRoot\greenmail.py" -Destination $entrada
}
$plano = @(
    if ($SomenteRetencao) {
        @{versao='depois'; rodada="retencao-$SomenteRetencao"; serie='retencao'; tema='claro'; diagnostico=$SomenteRetencao}
    }
    elseif (-not $SomenteCapturas -and -not $SomenteAvisos) {
        for ($i = 1; $i -le $Repeticoes; $i++) {
            foreach ($build in $versoes) {
                @{versao=$build; rodada="$build-$i"; serie='oficial'; tema='claro'; capturar=$false}
            }
        }
    }
    if ($Capturas -or $SomenteCapturas) {
        foreach ($build in $versoes) {
            foreach ($tema in 'claro','escuro') {
                @{versao=$build; rodada="$build-$tema"; serie='telas'; tema=$tema; capturar=$true}
            }
        }
    }
    if ($Avisos) {
        @{versao='depois'; rodada='avisos'; serie='avisos'; tema='claro'; avisos=$true}
        if ($ExigirAvisosWindows) {
            @{versao='depois'; rodada='previa'; serie='avisos'; tema='claro'; avisos=$true}
        }
        if ($ConferirCallback) {
            @{versao='depois'; rodada='callback'; serie='avisos'; tema='claro'; avisos=$true; callback=$true}
        }
        if ($AcionarAviso) {
            @{versao='depois'; rodada='acao'; serie='avisos'; tema='claro'; avisos=$true; acionar=$true}
        }
    }
    if ($Matriz) {
        foreach ($tema in 'claro','escuro') {
            @{versao='depois'; rodada="matriz-$tema"; serie='matriz'; tema=$tema; capturar=$true; matriz=$true}
        }
        if ($AltoContraste) {
            @{versao='depois'; rodada='matriz-contraste'; serie='matriz'; tema='claro'; capturar=$true; matriz=$true; contraste=$true}
        }
    }
)
ConvertTo-Json -InputObject $plano | Set-Content -LiteralPath "$entrada\rodadas.json" -Encoding UTF8
if ($SomentePreparar) {
    Write-Host "Entrada preparada em $entrada"
    return
}
& "$PSScriptRoot\iniciar-sandbox.ps1" -Entrada $entrada -Saida $saida
if ($SomenteRetencao) {
    python.exe -B "$PSScriptRoot\resumir.py" "$saida\retencao-$SomenteRetencao" --retencao --saida "$saida\retencao.json"
    Assert-SucessoEnsaio 'Conferência da retenção durante as trocas de módulo'
}
elseif (-not $SomenteCapturas -and -not $SomenteGreenMail -and -not $SomenteAvisos) {
    $pastas = $plano | Where-Object { -not $_.capturar -and -not $_.avisos } | ForEach-Object { Join-Path $saida $_.rodada }
    python.exe -B "$PSScriptRoot\resumir.py" @pastas --saida "$saida\resumo.json"
    Assert-SucessoEnsaio 'Conferência dos indicadores'
}
