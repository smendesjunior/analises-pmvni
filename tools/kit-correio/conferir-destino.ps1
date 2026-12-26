#requires -Version 7.5
<#
Conferência somente de leitura de uma raiz explicitamente informada. Não executa
o instalador, o gerador do índice ou qualquer arquivo encontrado no destino.
Antes da troca, procura dados inesperados nas pastas afetadas e compara os
arquivos com o inventário local para preservar alterações feitas pelo usuário.
Depois, exige os dois hashes independentes do recibo de preparação do mestre.
#>
[CmdletBinding(DefaultParameterSetName='Depois')]
param(
    [Parameter(Mandatory)][string]$Kit,
    [Parameter(Mandatory,ParameterSetName='Antes')][switch]$AntesDaTroca,
    [Parameter(ParameterSetName='Antes')][ValidatePattern('^[a-fA-F0-9]{64}$')][string]$Sha256Anterior,
    [Parameter(Mandatory,ParameterSetName='Depois')][ValidatePattern('^[a-fA-F0-9]{64}$')][string]$Sha256Indice,
    [Parameter(Mandatory,ParameterSetName='Depois')][ValidatePattern('^[a-fA-F0-9]{64}$')][string]$Sha256Assinaturas
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if (![IO.Path]::IsPathFullyQualified($Kit) -or $Kit -match '^\\\\[.?]\\' -or $Kit.Substring(2).Contains(':')) {
    throw 'Informe um caminho absoluto da pasta do kit.'
}
$raiz = [IO.Path]::GetFullPath($Kit).TrimEnd('\')
$unidade = [IO.Path]::GetPathRoot($raiz).TrimEnd('\')
if (!$unidade -or $raiz -eq $unidade) { throw 'Informe a pasta do kit abaixo da raiz do volume.' }

function Conferir-Entrada($Item) {
    if ($Item.LinkType -or ($Item.Attributes -band [IO.FileAttributes]::Offline)) {
        throw 'Há um vínculo ou um arquivo não disponível no destino. A conferência ficou incompleta.'
    }
}
function Conferir-PastaEntrega([string]$Caminho) {
    $item = Get-Item -LiteralPath $Caminho -Force
    Conferir-Entrada $item
    if (!$item.PSIsContainer) { throw 'Uma pasta esperada foi substituída.' }
}
function Hash-Entrega([string]$Relativo) {
    $item = Get-Item -LiteralPath (Join-Path $raiz $Relativo) -Force
    Conferir-Entrada $item
    if ($item.PSIsContainer) { throw 'O caminho não contém um arquivo de distribuição.' }
    return (Get-FileHash -Algorithm SHA256 -LiteralPath $item.FullName).Hash
}

for ($d = $raiz; $d -and $d -ne $unidade; $d = [IO.Path]::GetDirectoryName($d)) {
    Conferir-PastaEntrega $d
}
$indice = '00 - INDICE DO KIT/indice_do_kit.json'
$pacote = '06 - COMPLEMENTOS/Assinaturas/assinaturas.zip'
$antigos = @('Aplicativo.zip','Aplicativo.sha256','Como usar.txt','Correio.ps1','Instalar correio.cmd','Reverter correio.cmd')
Conferir-PastaEntrega (Join-Path $raiz '00 - INDICE DO KIT')
$raizes = @(Get-ChildItem -LiteralPath $raiz -Force | Where-Object Name -in @('06 - COMPLEMENTOS','Complementos'))
if ($raizes.Count -ne 1) { throw 'Falta a pasta de complementos ou existem as duas versões. Não mescle os diretórios.' }
$complementos = $raizes[0]
Conferir-PastaEntrega $complementos.FullName
if (!$AntesDaTroca -and $complementos.Name -cne '06 - COMPLEMENTOS') {
    throw 'A distribuição ainda usa o nome anterior da pasta de complementos.'
}
$quantidade = 0
$temPacote = $false
$pastaAntiga = $false
$outros = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
$pendentes = [Collections.Generic.Stack[object]]::new()
foreach ($grupo in Get-ChildItem -LiteralPath $complementos.FullName -Force) {
    if ($grupo.Name -notin @('Correio','Assinaturas')) {
        $pendentes.Push($grupo)
        continue
    }
    Conferir-PastaEntrega $grupo.FullName
    $legado = $grupo.Name -eq 'Correio'
    if ($legado) { $pastaAntiga = $true }
    foreach ($arquivo in Get-ChildItem -LiteralPath $grupo.FullName -Force) {
        Conferir-Entrada $arquivo
        if ($arquivo.PSIsContainer -or ($legado -and $arquivo.Name -cnotin $antigos) -or
            (!$legado -and $arquivo.Name -cne 'assinaturas.zip')) {
            throw 'Conteúdo inesperado em Correio ou Assinaturas. Preserve os itens para revisão antes da sincronização.'
        }
        if ($legado) { $quantidade++ } else { $temPacote = $true }
    }
}
# O MIR inclui os irmãos destas pastas. Inspecione os nomes físicos sem seguir
# vínculos. Não derive caminhos de leitura de um inventário do destino.
$grupo = $null
while ($pendentes.TryPop([ref]$grupo)) {
    Conferir-Entrada $grupo
    if ($grupo.Name -match 'correio|thunderbird|cart[oõ]es[ -]fluent|^Aplicativo\.(zip|sha256)$') {
        throw 'Há uma cópia avulsa do complemento de e-mail. Preserve-a para revisão.'
    }
    if ($grupo.PSIsContainer) {
        foreach ($item in Get-ChildItem -LiteralPath $grupo.FullName -Force) { $pendentes.Push($item) }
    } else {
        $rel = [IO.Path]::GetRelativePath($complementos.FullName,$grupo.FullName).Replace('\','/')
        if (!$outros.Add('06 - COMPLEMENTOS/' + $rel)) { throw 'Há dois arquivos com nomes equivalentes nos complementos.' }
    }
}
if ($AntesDaTroca -and ($quantidade -notin @(0,$antigos.Count) -or ($quantidade -and $temPacote))) {
    throw 'Há arquivos das duas versões ou falta parte do pacote anterior. Preserve o conjunto para revisão.'
}
if (!$AntesDaTroca -and ($quantidade -or !$temPacote)) { throw 'A transição está incompleta. Há pacote antigo ou faltam as assinaturas.' }

# Usar somente o recibo do mestre como confirmação da entrega. A inspeção
# anterior sem recibo verifica a coerência local e não confirma a origem.
$json = Get-Item -LiteralPath (Join-Path $raiz $indice) -Force
Conferir-Entrada $json
if ($json.PSIsContainer -or $json.Length -gt 64MB) { throw 'Índice ausente ou maior que o limite de conferência.' }
$fluxo = [IO.File]::Open($json.FullName,'Open','Read','Read')
try {
    $hashIndice = (Get-FileHash -Algorithm SHA256 -InputStream $fluxo).Hash
    $esperado = if ($AntesDaTroca) { $Sha256Anterior } else { $Sha256Indice }
    if ($esperado -and $hashIndice -ne $esperado) { throw 'O índice não corresponde ao recibo do mestre.' }
    $fluxo.Position = 0
    $leitor = [IO.StreamReader]::new($fluxo, [Text.UTF8Encoding]::new($false,$true),$false,4096,$true)
    try { $dados = $leitor.ReadToEnd() | ConvertFrom-Json -AsHashtable -DateKind String }
    finally { $leitor.Dispose() }
    if ($dados.arquivos -isnot [array] -or $dados.arquivos.Count -ne $dados.total_arquivos) {
        throw 'Contagem inválida no índice.'
    }
    $mapa = [Collections.Generic.Dictionary[string,object]]::new([StringComparer]::OrdinalIgnoreCase)
    $grupoEsperado = if ($AntesDaTroca -and $quantidade) {
        foreach ($nome in $antigos) { "06 - COMPLEMENTOS/Correio/$nome" }
    } elseif ($temPacote) { $pacote }
    foreach ($item in $dados.arquivos) {
        $nome = $item.caminho.Normalize()
        if ($AntesDaTroca) { $nome = $nome -replace '^Complementos/','06 - COMPLEMENTOS/' }
        if ($nome -match '[:\\]|(^|/)\.{0,2}(/|$)' -or !$mapa.TryAdd($nome,$item) -or
            ($nome -cne $indice -and $item.sha256 -notmatch '^[a-fA-F0-9]{64}$')) {
            throw 'Há caminho inválido, entrada duplicada ou hash ausente no inventário.'
        }
        if ($nome -cnotin $grupoEsperado -and ($nome -match '^(?:06 - )?complementos/(?:correio|assinaturas)/' -or
            $nome -match '(^|/)(?:thunderbird\.exe|cart[oõ]es[ -]fluent[^/]*\.xpi|correio\.ps1|(?:instalar|reverter) correio\.cmd)$')) {
            throw 'O inventário contém outra distribuição do correio.'
        }
        if ($nome -match '^(?:06 - )?complementos/' -and $nome -cnotin $grupoEsperado -and !$outros.Contains($nome)) {
            throw 'Falta um arquivo de complementos listado no inventário.'
        }
    }
    if (!$mapa.ContainsKey($indice)) { throw 'O inventário não registra o próprio índice.' }
    if ($temPacote -and (!$mapa.ContainsKey($pacote) -or
        $mapa[$pacote].situacao -cne 'MANTER (RESTRITO)' -or (!$AntesDaTroca -and $mapa[$pacote].sha256 -ne $Sha256Assinaturas))) {
        throw 'O inventário não corresponde ao pacote restrito registrado no mestre.'
    }
    $alvos = @('INSTALAR_KIT_PMVNI.exe','00 - INDICE DO KIT/instalador.ps1',
        '00 - INDICE DO KIT/atualizar-indice.mjs','LEIA-ME.md','00 - INDICE DO KIT/INDICE_DO_KIT.md')
    if ($grupoEsperado) { $alvos += $grupoEsperado }
    foreach ($outro in $outros) {
        if (!$mapa.ContainsKey($outro)) { throw 'Há um arquivo avulso não indexado em Complementos. Revise antes de sincronizar.' }
    }
    $alvos += @($outros)
    foreach ($alvo in $alvos) {
        $fisico = $alvo -replace '^06 - COMPLEMENTOS/',($complementos.Name + '/')
        if (!$mapa.ContainsKey($alvo) -or (Hash-Entrega $fisico) -ne $mapa[$alvo].sha256) {
            throw "Hash de distribuição divergente em $alvo."
        }
    }
    if ($AntesDaTroca) {
        return [pscustomobject]@{
            situacao = 'INSPECIONADO'
            arquivosAnteriores = $quantidade
            temAssinaturas = $temPacote
            sha256Indice = $hashIndice
            indiceComparadoAoMestre = [bool]$Sha256Anterior
            hashesConferidos = 1 + $alvos.Count
            somenteLeitura = $true
        }
    }
    [pscustomobject]@{
        situacao = 'CONFERIDO'
        sha256Indice = $hashIndice
        sha256Assinaturas = $Sha256Assinaturas
        totalArquivos = $mapa.Count
        hashesConferidos = 1 + $alvos.Count
        pastaAnteriorVazia = $pastaAntiga
        somenteLeitura = $true
    }
} finally { $fluxo.Dispose() }
