# Apenas a funcao que le os bytes locais da copia. Nao inicia o script de publicacao.
param([Parameter(Mandatory)][string]$Exe, [Parameter(Mandatory)][string]$Esperado)
$ErrorActionPreference = 'Stop'
$arquivo = Join-Path $PSScriptRoot '..\..\tools\publicar-github.ps1'
$tokens = $erros = $null
$arvore = [Management.Automation.Language.Parser]::ParseFile($arquivo, [ref]$tokens, [ref]$erros)
if ($erros.Count) { throw $erros[0] }
$funcao = $arvore.Find({
    param($no)
    $no -is [Management.Automation.Language.FunctionDefinitionAst] -and $no.Name -eq 'New-ManifestoEditor'
}, $false)
if (!$funcao) { throw 'Gerador de manifesto ausente.' }
$criar = $funcao.Body.GetScriptBlock()
$plugins = [ordered]@{ ChatGpt = '1.1.30'; Claude = '1.0.27'; Antigravity = '1.0.9' }
$url = 'https://github.com/smendesjunior/analises-pmvni/releases/download/build-20261226120000/EditorRelatoriosPMVNI.exe'
$m = & $criar -Executavel $Exe -Esperado $Esperado -Versao '9.0.0' -Build '20261226120000' -Url $url -Plugins $plugins -Notas 'Ensaio'
$m | ConvertTo-Json
