#requires -Version 7.4
# Publica somente cópias instrumentadas em TEMP. Não chama o instalador da estação.
[CmdletBinding()]
param(
    [string] $PacoteAnterior,
    [string] $AdaptadorAnterior,
    [string] $RefAnterior = 'b8b42cb9a6a2bf134dfc2d2c293590cbe2554e43',
    [ValidateSet('ambos','antes','depois')] [string] $Versao = 'ambos',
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
if (-not $AdaptadorAnterior) {
    $AdaptadorAnterior = Join-Path $repo 'artifacts\correio-evidencias\referencia-8.7.11-confirmacao.zip'
}
if ($SomenteAvisos) {
    if ($SomenteGreenMail -or $Capturas -or $SomenteCapturas -or $Matriz -or $SomenteRetencao -or $Versao -eq 'antes') {
        throw 'O ensaio exclusivo de avisos é uma execução separada do novo Editor.'
    }
    $Versao = 'depois'
    $Avisos = $true
}
if ($SomenteRetencao) {
    if ($SomenteGreenMail -or $Capturas -or $SomenteCapturas -or $Avisos -or $Matriz -or $Versao -eq 'antes') {
        throw 'A análise de retenção requer uma execução separada do novo Editor.'
    }
    $Versao = 'depois'
}
if (($Avisos -or $Matriz) -and $Versao -eq 'antes') { throw 'Os avisos e a matriz visual são para o novo Editor.' }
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
$versoes = if ($Versao -eq 'ambos') { @('antes','depois') } else { @($Versao) }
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

function Copiar-PacoteEnsaio {
    if (-not $PacoteAnterior) { throw 'Informe -PacoteAnterior com a pasta contendo Aplicativo.zip, Aplicativo.sha256 e Correio.ps1.' }
    if (-not (Test-Path -LiteralPath $AdaptadorAnterior -PathType Leaf)) {
        throw 'Informe o ZIP de referência com -AdaptadorAnterior ou use -Versao depois.'
    }
    $destino = Join-Path $entrada 'kit\06 - COMPLEMENTOS\Correio'
    New-Item -ItemType Directory -Path $destino -Force | Out-Null
    foreach ($nome in 'Aplicativo.zip','Aplicativo.sha256','Correio.ps1') {
        Copy-Item -LiteralPath (Join-Path $PacoteAnterior $nome) -Destination $destino
    }
    $sha = (Get-FileHash -LiteralPath "$destino\Aplicativo.zip" -Algorithm SHA256).Hash
    if ($sha -ne (Get-Content -LiteralPath "$destino\Aplicativo.sha256" -Raw).Trim()) {
        throw 'O SHA-256 do pacote de referência diverge.'
    }
    $sha | Set-Content -LiteralPath "$entrada\pacote.sha256"
}

function Publicar-SondaEnsaio([string] $Build) {
    $copia = Join-Path $raiz $Build
    New-Item -ItemType Directory -Path $copia | Out-Null
    if ($Build -eq 'antes') {
        if ($RefAnterior -notmatch '^[0-9a-fA-F]{8,40}$') { throw 'Informe o hash da revisão anterior.' }
        git -C $repo archive --format=tar -o "$raiz\antes.tar" $RefAnterior -- src Directory.Build.props
        Assert-SucessoEnsaio 'Exportação da revisão de referência'
        tar.exe -xf "$raiz\antes.tar" -C $copia
        Assert-SucessoEnsaio 'Extração da revisão de referência'
    } else {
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
    }
    python.exe -B "$PSScriptRoot\instrumentar.py" $copia $Build --referencia $AdaptadorAnterior
    Assert-SucessoEnsaio 'Sonda em cópia temporária'
    if ($Build -eq 'antes') {
        Copy-Item -LiteralPath "$copia\adaptador\adaptador.py" -Destination $entrada
    }
    dotnet publish "$copia\src\Pmvni.App\Pmvni.App.csproj" -c Release -p:Platform=x64 -r win-x64 --self-contained true -o "$raiz\publicacao-$Build"
    Assert-SucessoEnsaio "Compilação $Build"
    Copy-Item -LiteralPath "$raiz\publicacao-$Build\Pmvni.App.exe" -Destination "$entrada\$Build.exe"
}

if (-not (Get-Command wsb.exe -ErrorAction SilentlyContinue)) { throw 'A CLI do Windows Sandbox não está instalada.' }
if ('antes' -in $versoes) { Copiar-PacoteEnsaio }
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
if ('antes' -in $versoes) {
    Copy-Item -LiteralPath "$entrada\pacote.sha256" -Destination $saida
}
if ($SomenteRetencao) {
    python.exe -B "$PSScriptRoot\resumir.py" "$saida\retencao-$SomenteRetencao" --retencao --saida "$saida\retencao.json"
    Assert-SucessoEnsaio 'Conferência da retenção durante as trocas de módulo'
}
elseif (-not $SomenteCapturas -and -not $SomenteGreenMail -and -not $SomenteAvisos) {
    $pastas = $plano | Where-Object { -not $_.capturar -and -not $_.avisos } | ForEach-Object { Join-Path $saida $_.rodada }
    python.exe -B "$PSScriptRoot\resumir.py" @pastas --saida "$saida\resumo.json"
    Assert-SucessoEnsaio 'Conferência dos indicadores'
}
