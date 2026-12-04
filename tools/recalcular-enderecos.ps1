# Requer PowerShell 7 e SDK .NET 10. As fontes do extrator são as do Editor.
[CmdletBinding()]
param(
    [string] $Alfresco,
    [string] $Pendencias = (Join-Path $env:LOCALAPPDATA 'PMVNI\Alfresco\pendencias-enderecos.csv')
)
$ErrorActionPreference = 'Stop'
if (!$Alfresco) {
    $kit = Join-Path $env:USERPROFILE 'OneDrive\PMVNI\SIDNEY JUNIOR\KIT DE TREINAMENTO DE IA (PMVNI)'
    $pastas = @(Get-ChildItem "$kit\04*\ALFRESCO*" -Directory)
    if ($pastas.Count -ne 1) { throw 'Informe a pasta do acervo com -Alfresco.' }
    $Alfresco = $pastas[0].FullName
}
$Alfresco = (Resolve-Path -LiteralPath $Alfresco).Path
$banco = Join-Path $Alfresco 'BANCO DE DADOS JSON'
$indice = Join-Path $banco 'indice.json'
$trabalho = Join-Path ([IO.Path]::GetTempPath()) ('enderecos-pmvni-' + [guid]::NewGuid())
[void][IO.Directory]::CreateDirectory($trabalho)
$lock = [IO.File]::Open((Join-Path $trabalho '..\pmvni-recalcular-enderecos.lock'),'OpenOrCreate','ReadWrite','None')
try {
    $fonte = Join-Path $PSScriptRoot '..\src\Pmvni.Imoveis'
    Copy-Item -LiteralPath "$fonte\ComplementoImovelAlfresco.cs","$fonte\DadosImovelAlfresco.cs","$PSScriptRoot\recalculo-enderecos\Program.cs" -Destination $trabalho
    Copy-Item -LiteralPath "$PSScriptRoot\recalculo-enderecos\Recalculo.csproj" -Destination $trabalho
    & dotnet run --project "$trabalho\Recalculo.csproj" -- $Alfresco $indice ([IO.Path]::GetFullPath($Pendencias))
    if ($LASTEXITCODE) { throw "Recálculo interrompido (código $LASTEXITCODE)." }
} finally {
    $lock.Dispose()
    Get-ChildItem -LiteralPath $trabalho -File | Remove-Item
    $tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')
    if ((Split-Path $trabalho -Parent).TrimEnd('\') -eq $tempRoot -and (Split-Path $trabalho -Leaf) -match '^enderecos-pmvni-[0-9a-f-]{36}$') { Remove-Item -LiteralPath $trabalho -Recurse -Force }
}
