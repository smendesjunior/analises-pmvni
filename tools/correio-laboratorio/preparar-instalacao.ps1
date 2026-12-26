#requires -Version 7.4
# Somente builds de teste locais e as duas pastas de modelos e plugins separadas para o ensaio.
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $KitDeEnsaio,
    [string] $Anterior,
    [string] $Candidata,
    [switch] $Executar
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$nome = 'Editor de Relatorios PMVNI.exe'
if (!$Anterior) { $Anterior = Join-Path $repo "Aplicativo\$nome" }
if (!$Candidata) { $Candidata = Join-Path $repo "artifacts\correio-validacao\$nome" }
$temp = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetTempPath())
$kit = [IO.Path]::GetFullPath((Resolve-Path -LiteralPath $KitDeEnsaio).ProviderPath)
if (!$kit.StartsWith($temp + '\',[StringComparison]::OrdinalIgnoreCase)) {
    throw 'Prepare apenas modelos de ensaio e plugins dentro de TEMP.'
}
$dir = Get-Item -LiteralPath $kit
while ($dir.FullName -ne $temp) {
    if ($dir.Attributes.HasFlag([IO.FileAttributes]::ReparsePoint)) { throw 'O kit de ensaio não pode vir de uma ligação.' }
    $dir = $dir.Parent
    if ($null -eq $dir) { throw 'Kit de ensaio fora de TEMP.' }
}
$validacao = Get-Content -LiteralPath (Join-Path (Split-Path -Parent $Candidata) 'build-validada.json') -Raw | ConvertFrom-Json
if ($validacao.Autoteste -ne $true -or $validacao.Sha256 -ne (Get-FileHash -LiteralPath $Candidata).Hash) {
    throw 'O arquivo da candidata não corresponde à validação do Editor.'
}
$raiz = Join-Path $temp ('pmvni-instala-' + [guid]::NewGuid().ToString('N'))
$entrada = Join-Path $raiz 'entrada'
$saida = Join-Path $raiz 'saida'
New-Item -ItemType Directory -Path $raiz, $entrada, $saida, "$entrada\kit" | Out-Null
foreach ($versao in '8.7.11','9.0.0') {
    $arquivo = if ($versao -eq '8.7.11') { $Anterior } else { $Candidata }
    $info = Get-Item -LiteralPath $arquivo
    if ($info.VersionInfo.ProductVersion.Split('+')[0] -ne $versao -or $info.Length -lt 1MB) {
        throw "Esperado o executável da versão $versao."
    }
    New-Item -ItemType Directory -Path "$entrada\$versao" | Out-Null
    $destino = Join-Path $entrada "$versao\$nome"
    Copy-Item -LiteralPath $arquivo -Destination $destino
    if ((Get-FileHash -LiteralPath $arquivo).Hash -ne (Get-FileHash -LiteralPath $destino).Hash) {
        throw "Cópia incompleta da versão $versao."
    }
}
foreach ($sub in '01 - PLUGINS','02 - MODELOS DE DOCUMENTOS') {
    $origem = Get-Item -LiteralPath (Join-Path $kit $sub)
    if (!$origem.PSIsContainer -or $origem.Attributes.HasFlag([IO.FileAttributes]::ReparsePoint) -or
        (Get-ChildItem -LiteralPath $origem.FullName -Recurse -Force | Where-Object {
            $_.Attributes.HasFlag([IO.FileAttributes]::ReparsePoint) -or
            (!$_.PSIsContainer -and $_.Extension -notin '.html','.json','.md','.mjs','.png','.yaml','.css','.docx')
        } | Select-Object -First 1)) { throw "Confira os arquivos sintéticos de $sub." }
    Copy-Item -LiteralPath $origem.FullName -Destination "$entrada\kit" -Recurse
}
Copy-Item -LiteralPath "$PSScriptRoot\instalacao.ps1" -Destination $entrada
[pscustomobject]@{Entrada=$entrada; Saida=$saida}
if ($Executar) {
    & "$PSScriptRoot\iniciar-sandbox.ps1" -Entrada $entrada -Saida $saida -Roteiro instalacao.ps1
    if ((Get-Content -LiteralPath "$saida\hashes.txt").Count -ne 10 -or
        (Get-Content -LiteralPath "$saida\perfis.txt").Count -ne 2 -or
        @(Get-ChildItem -LiteralPath $saida -File -Filter '*-kit.txt').Count -ne 6) {
        throw 'Quantidade de provas de atualização insuficiente.'
    }
}
