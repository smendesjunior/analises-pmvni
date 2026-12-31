# Windows PowerShell 5.1. Apenas as etapas de copia e abertura, sem atalhos ou registro.
$ErrorActionPreference = 'Stop'
$fonte = [IO.File]::ReadAllText((Join-Path $PSScriptRoot '..\..\tools\instalar.ps1'))
function Etapa([string]$inicio, [string]$fim) {
    $i = $fonte.IndexOf($inicio)
    $j = $fonte.IndexOf($fim, $i)
    if ($i -lt 0 -or $j -le $i) { throw "Etapa ausente $inicio" }
    return [scriptblock]::Create($fonte.Substring($i, $j - $i))
}
$copiar = Etapa '# 1. ' '# 2. '
$abrir = Etapa '# 5. ' 'if ($pendencias.Count'
$kit = Join-Path ([IO.Path]::GetTempPath()) ('pmvni-instalar-' + [guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($kit) | Out-Null
$exe = Join-Path $kit 'Editor simulado.exe'
$exeDesenvolvimento = Join-Path $kit 'local.exe'
$prova = Join-Path $kit 'build-validada.json'
$manifestoUrl = 'ficticio'
function Registrar([string]$t) { }
function Get-Process { if ($script:emUso) { [pscustomobject]@{ Path = $exe } } }
function Start-Process($FilePath, $ArgumentList) { $script:aberturas++ }
function Invoke-RestMethod($Uri,[switch]$UseBasicParsing,$TimeoutSec,$Headers) {
    if (!$script:ficha) { throw 'Sem rede' }
    $script:ficha
}
function Invoke-WebRequest($Uri,$OutFile,[switch]$UseBasicParsing,$TimeoutSec) {
    [IO.File]::WriteAllBytes($OutFile,$script:dados)
}
try {
    $SemLeis = $true
    $SemAbrir = $true
    $script:aberturas = 0
    & $abrir
    if ($aberturas -ne 0) { throw 'SemAbrir abriu a janela' }
    $SemAbrir = $false
    & $abrir
    if ($aberturas -ne 1) { throw 'Abertura normal ausente' }
    $SemAbrir = $true
    foreach ($caso in 'normal','versao','tamanho','cabecalho','hash','data','desconectado') {
        [IO.File]::WriteAllText($exe,'original')
        $script:dados = New-Object byte[] 1100000
        $dados[0] = 77
        $dados[1] = 90
        if ($caso -eq 'cabecalho') { $dados[0] = 48 }
        $sha = [Security.Cryptography.SHA256]::Create()
        try { $hash = [BitConverter]::ToString($sha.ComputeHash($dados)).Replace('-','') } finally { $sha.Dispose() }
        $tag = if ($caso -eq 'data') {'20260231120000'} else {'20261217120000'}
        $script:ficha = [pscustomobject]@{
            Url = "https://github.com/smendesjunior/analises-pmvni/releases/download/build-$tag/EditorRelatoriosPMVNI.exe"
            Version = '8.0.0'
            Build = $tag
            Sha256 = $hash
            Size = $dados.Length
        }
        switch ($caso) {
            'versao' { $ficha.Build = '20261217120001' }
            'tamanho' { $ficha.Size += 1 }
            'hash' { $ficha.Sha256 = 'a' * 64 }
            'desconectado' { $script:ficha = $null }
        }
        & $copiar
        if ($caso -eq 'normal') {
            if ((Get-FileHash -LiteralPath $exe).Hash -ne $hash) { throw 'Copia entregue incorreta' }
        }
        elseif ([IO.File]::ReadAllText($exe) -ne 'original') { throw "Anterior perdida em $caso" }
        if (@(Get-ChildItem -LiteralPath $kit -File).Count -ne 1) { throw "Sobras em $caso" }
    }
    $script:emUso = $true
    $impediu = $false
    try { & $copiar } catch { $impediu = $_.Exception.Message -match 'aberto' }
    if (!$impediu) { throw 'SemAbrir tentou fechar a sessao do usuario' }
    $script:emUso = $false
    [IO.File]::Delete($exe)
    [IO.File]::WriteAllBytes($exeDesenvolvimento, $dados)
    $impediu = $false
    try { & $copiar } catch { $impediu = $true }
    if (!$impediu -or [IO.File]::Exists($exe)) { throw 'Instalou sem comprovante local' }
    [IO.File]::WriteAllText($prova, '{"Sha256":"incorreto"}')
    $impediu = $false
    try { & $copiar } catch { $impediu = $_.Exception.Message -match 'SHA-256' }
    if (!$impediu -or [IO.File]::Exists($exe)) { throw 'Instalou uma copia local diferente da validada' }
    [IO.File]::WriteAllText($prova, (@{ Sha256 = $hash; Autoteste = $true; Compilacao = '20261217120000' } | ConvertTo-Json))
    & $copiar
    if ((Get-FileHash -LiteralPath $exe).Hash -ne $hash) { throw 'Copia local incorreta' }
    Write-Output 'instalador-ok'
}
finally {
    foreach ($arquivo in @($exe,$exeDesenvolvimento,$prova)) { [IO.File]::Delete($arquivo) }
    [IO.Directory]::Delete($kit)
}
