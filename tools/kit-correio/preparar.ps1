#requires -Version 7.5
<#
Preparação LOCAL do kit para a transição 8 → 9. Sem rede, instalador ou publicação.
Simular não grava arquivos. Preparar e Reverter exigem uma reserva fora do kit.
Os comandos de entrega continuam sendo os do instalador aberto pelo Explorer.
#>
param(
    [Parameter(Mandatory)][string]$Kit,
    [ValidateSet('Simular','Preparar','Conferir','Reverter')][string]$Modo = 'Simular',
    [string]$Assinaturas,
    [ValidatePattern('^[a-fA-F0-9]{64}$')][string]$Sha256,
    [ValidatePattern('^[a-fA-F0-9]{64}$')][string]$IndiceEsperado,
    [string]$Reserva
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$complementos = '06 - COMPLEMENTOS'
$anterior = "$complementos\Correio"
$atuais = "$complementos\Assinaturas"
$arquivo = "$atuais\assinaturas.zip"
$antigos = @('Aplicativo.sha256','Aplicativo.zip','Como usar.txt','Correio.ps1','Instalar correio.cmd','Reverter correio.cmd')
$documentos = @('LEIA-ME.md','00 - INDICE DO KIT\INDICE_DO_KIT.md','00 - INDICE DO KIT\indice_do_kit.json')
$essenciais = @('INSTALAR_KIT_PMVNI.exe','00 - INDICE DO KIT\instalador.ps1','00 - INDICE DO KIT\atualizar-indice.mjs')

function Caminho-Local([string]$Caminho) {
    if ($Caminho -notmatch '^[A-Z]:[\\/]' -or $Caminho.Substring(2).Contains(':')) {
        throw 'Use um caminho absoluto em disco local.'
    }
    $p = [IO.Path]::GetFullPath($Caminho).TrimEnd('\')
    $unidade = [IO.Path]::GetPathRoot($p)
    if ($p.Length -le 3 -or [IO.DriveInfo]::new($unidade).DriveType -ne [IO.DriveType]::Fixed) {
        throw 'O destino deve estar em disco local e fora da raiz da unidade.'
    }
    for ($d = $p; $d -and $d -ne $unidade; $d = [IO.Path]::GetDirectoryName($d)) {
        if ($d.EndsWith(' ') -or $d.EndsWith('.')) { throw 'Caminho ambíguo.' }
        $item = Get-Item -LiteralPath $d -Force -ErrorAction SilentlyContinue
        if ($item -and $item.LinkType -in @('Junction','SymbolicLink','HardLink')) {
            throw 'Um vínculo redirecionaria a operação. O kit foi preservado.'
        }
    }
    return $p
}

function Testar-Externo([string]$Caminho) {
    if ($Caminho -eq $Kit -or $Caminho.StartsWith("$Kit\", [StringComparison]::OrdinalIgnoreCase)) {
        throw 'O pacote de entrada e a reserva devem ficar fora do kit.'
    }
}

function Obter-Resumo([string]$Caminho) {
    (Get-FileHash -Algorithm SHA256 -LiteralPath (Caminho-Local $Caminho)).Hash
}

function Conferir-Pasta([string]$Pasta, [string[]]$Nomes) {
    [void](Caminho-Local $Pasta)
    $itens = @(Get-ChildItem -LiteralPath $Pasta -Force)
    if ($itens.Count -ne $Nomes.Count) { throw 'Conteúdo inesperado na pasta do pacote. Nenhuma mesclagem automática é permitida.' }
    foreach ($item in $itens) {
        if ($item.PSIsContainer -or $item.Name -cnotin $Nomes) { throw 'Há uma entrada inesperada no pacote.' }
        [void](Caminho-Local $item.FullName)
    }
}

function Conferir-Pacote([string]$Caminho) {
    # Somente dados. Nunca extrair, executar ou registrar o conteúdo pessoal.
    $erro = 'O ZIP de assinaturas não está íntegro no formato de dados do Editor.'
    if ((Get-Item -LiteralPath $Caminho).Length -gt 32MB) { throw $erro }
    $zip = [IO.Compression.ZipFile]::OpenRead($Caminho)
    try {
        if ($zip.Entries.Count -lt 2 -or $zip.Entries.Count -gt 65) { throw $erro }
        $manifesto = $zip.GetEntry('assinaturas.json')
        if (!$manifesto -or $manifesto.Length -le 0 -or $manifesto.Length -gt 64KB) { throw $erro }
        $entrada = $manifesto.Open()
        try {
            $bytes = [byte[]]::new($manifesto.Length)
            $entrada.ReadExactly($bytes,0,$bytes.Length)
            if ($entrada.ReadByte() -ne -1) { throw $erro }
            $dados = [Text.UTF8Encoding]::new($false,$true).GetString($bytes) | ConvertFrom-Json -AsHashtable -Depth 5 -DateKind String
        } finally { $entrada.Dispose() }
        if ($dados.Count -ne 3 -or $dados.versao -isnot [long] -or $dados.versao -ne 1 -or $dados.cartoes -isnot [array] -or
            $dados.rodape -isnot [array] -or $dados.rodape.Count -gt 12 -or $dados.cartoes.Count -ne $zip.Entries.Count - 1) { throw $erro }
        $nomes = @{}
        $imagens = @{}
        $total = 0
        foreach ($item in $dados.cartoes) {
            foreach ($linha in @($item.nome,$item.cargo) + $dados.rodape) {
                if ($linha -isnot [string] -or !$linha.Trim() -or $linha.Length -gt 256 -or $linha -match '\p{Cc}') { throw $erro }
            }
            $nome = $item.arquivo
            if ($item.Count -ne 3 -or $nome -cnotmatch '^[0-9]{2}\.png$' -or $nomes.ContainsKey($nome)) { throw $erro }
            $nomes[$nome] = $true
            $png = $zip.GetEntry("assinaturas/$nome")
            if (!$png -or $png.Length -lt 33 -or $png.Length -gt 2MB) { throw $erro }
            $total += $png.Length
            if ($total -gt 32MB) { throw $erro }
            $entrada = $png.Open()
            try {
                $bytes = [byte[]]::new($png.Length)
                $entrada.ReadExactly($bytes,0,$bytes.Length)
                if ($entrada.ReadByte() -ne -1 -or [Convert]::ToHexString($bytes,0,16) -ne '89504E470D0A1A0A0000000D49484452') { throw $erro }
                foreach ($posicao in 16,20) {
                    $valor = [Net.IPAddress]::NetworkToHostOrder([BitConverter]::ToInt32($bytes,$posicao))
                    if ($valor -lt 1 -or $valor -gt 4096) { throw $erro }
                }
                $resumo = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes))
                if ($imagens.ContainsKey($resumo)) { throw $erro }
                $imagens[$resumo] = $true
            } finally { $entrada.Dispose() }
        }
    } catch { throw $erro } finally { $zip.Dispose() }
}

function Conferir-Indice([string]$Tipo, [string]$Preparo) {
    $argumentos = @((Join-Path $PSScriptRoot 'indice.mjs'),$Kit,$Tipo)
    if ($Preparo) { $argumentos += $Preparo }
    # Impedir substituição entre a conferência de SHA e a importação do gerador.
    $fonte = [IO.File]::Open("$Kit\00 - INDICE DO KIT\atualizar-indice.mjs",'Open','Read','Read')
    try {
        $resultado = & $node @argumentos 2>&1
        if ($LASTEXITCODE -ne 0) { throw "O inventário não passou na conferência. $resultado" }
    } finally { $fonte.Dispose() }
}

function Conferir-Nativo {
    if (Test-Path -LiteralPath "$Kit\$anterior") { Conferir-Pasta "$Kit\$anterior" @() }
    Conferir-Pasta "$Kit\$atuais" @('assinaturas.zip')
    if ((Obter-Resumo "$Kit\$arquivo") -ne $Sha256) { throw 'A soma de assinaturas.zip diverge da distribuição.' }
    Conferir-Pacote "$Kit\$arquivo"
    Conferir-Indice 'nativo'
}

function Restaurar-Transicao {
    # Verifique TUDO antes da primeira alteração. Uma edição feita depois da
    # atualização não pode ser perdida por uma reversão automática.
    $registro = Get-Content -Raw -Encoding utf8 -LiteralPath (Caminho-Local $recibo) | ConvertFrom-Json -AsHashtable
    if ($registro.versao -ne 1 -or $registro.kit -ne $Kit) { throw 'O recibo pertence a outro kit.' }
    $mudaram = @()
    foreach ($rel in $documentos) {
        if ((Obter-Resumo "$antes\$rel") -ne $registro.antes[$rel]) { throw 'A reserva dos documentos mudou.' }
        $hoje = Obter-Resumo "$Kit\$rel"
        if ($hoje -eq $registro.antes[$rel]) { continue }
        if ($hoje -ne $registro.depois[$rel]) { throw 'Há edições posteriores nos documentos. Recuperação manual necessária.' }
        $mudaram += $rel
    }
    $guardado = Test-Path -LiteralPath "$antes\$anterior"
    $origem = if ($guardado) { $antes } else { $Kit }
    if ($guardado -and (Test-Path -LiteralPath "$Kit\$anterior")) { throw 'Já existe outra pasta do pacote anterior.' }
    Conferir-Pasta "$origem\$anterior" $antigos
    foreach ($nome in $antigos) {
        if ((Obter-Resumo "$origem\$anterior\$nome") -ne $registro.antes[$nome]) { throw 'O pacote anterior mudou.' }
    }
    $instalado = Test-Path -LiteralPath "$Kit\$atuais"
    if ($instalado) {
        Conferir-Pasta "$Kit\$atuais" @('assinaturas.zip')
        if ((Obter-Resumo "$Kit\$arquivo") -ne $registro.depois[$arquivo]) { throw 'O pacote de assinaturas mudou.' }
        if (Test-Path -LiteralPath "$Reserva\retirado") { throw 'Já existe uma pasta de assinaturas retirada.' }
    }
    if ($guardado) { [IO.Directory]::Move("$antes\$anterior","$Kit\$anterior") }
    if ($instalado) { [IO.Directory]::Move("$Kit\$atuais","$Reserva\retirado") }
    foreach ($rel in $mudaram) {
        $tmp = Join-Path $Reserva ([guid]::NewGuid().ToString('N') + '.tmp')
        [IO.File]::Copy("$antes\$rel",$tmp)
        [IO.File]::Replace($tmp,"$Kit\$rel",[NullString]::Value)
    }
    Conferir-Indice 'anterior'
}

function Preparar-Transicao {
    if (Test-Path -LiteralPath $Reserva) { throw 'Escolha uma reserva nova. A anterior deve permanecer intacta.' }
    [void][IO.Directory]::CreateDirectory("$antes\00 - INDICE DO KIT")
    [void][IO.Directory]::CreateDirectory("$antes\$complementos")
    [void][IO.Directory]::CreateDirectory("$novo\00 - INDICE DO KIT")
    [void][IO.Directory]::CreateDirectory("$novo\$atuais")
    [IO.File]::Copy($Assinaturas,"$novo\$arquivo")
    if ((Obter-Resumo "$novo\$arquivo") -ne $Sha256) { throw 'A cópia do pacote mudou.' }
    $registro = [ordered]@{versao=1; kit=$Kit; antes=@{}; depois=@{}}
    $registro.depois[$arquivo] = $Sha256
    foreach ($rel in $documentos) {
        [IO.File]::Copy("$Kit\$rel","$antes\$rel")
        $registro.antes[$rel] = Obter-Resumo "$antes\$rel"
    }
    if ($IndiceEsperado -and $IndiceEsperado -ne $registro.antes[$documentos[-1]]) {
        throw 'O índice mudou desde a simulação. Revise a nova versão antes da preparação.'
    }
    foreach ($nome in $antigos) { $registro.antes[$nome] = Obter-Resumo "$Kit\$anterior\$nome" }
    Conferir-Indice 'anterior' $novo
    foreach ($rel in $documentos) {
        if ((Obter-Resumo "$Kit\$rel") -ne $registro.antes[$rel]) { throw 'O inventário mudou durante a preparação.' }
        $registro.depois[$rel] = Obter-Resumo "$novo\$rel"
    }
    [IO.File]::WriteAllText($recibo,($registro | ConvertTo-Json -Depth 4))
    try {
        # Instale primeiro o pacote novo. A publicação automática está bloqueada
        # por estado.trava. O índice é sempre o último documento trocado.
        [IO.Directory]::Move("$novo\$atuais","$Kit\$atuais")
        [IO.Directory]::Move("$Kit\$anterior","$antes\$anterior")
        Conferir-Pasta "$antes\$anterior" $antigos
        foreach ($nome in $antigos) {
            if ((Obter-Resumo "$antes\$anterior\$nome") -ne $registro.antes[$nome]) { throw 'O pacote anterior mudou durante a troca.' }
        }
        foreach ($rel in $documentos) {
            if ((Obter-Resumo "$Kit\$rel") -ne $registro.antes[$rel]) { throw 'O kit foi editado durante a troca.' }
            [IO.File]::Replace("$novo\$rel","$Kit\$rel",[NullString]::Value)
        }
        Conferir-Nativo
    } catch {
        $falha = $_.Exception.Message
        try { Restaurar-Transicao }
        catch { throw "Troca interrompida. Preserve a reserva para recuperação. $falha $($_.Exception.Message)" }
        throw "A verificação falhou e o conjunto anterior foi restaurado. $falha"
    }
}

$Kit = Caminho-Local $Kit
$node = (Get-Command node.exe -CommandType Application | Select-Object -First 1).Source
if ($env:NODE_OPTIONS) { throw 'Use uma sessão sem NODE_OPTIONS.' }
if (Test-Path -LiteralPath "$Kit\Complementos") { throw 'Há uma pasta não numerada de complementos. Revise-a antes de continuar.' }
foreach ($rel in $documentos + $essenciais) {
    if (![IO.File]::Exists((Caminho-Local "$Kit\$rel"))) { throw "Falta $rel no kit." }
}
$trava = $null
try {
    if ($Modo -in 'Preparar','Reverter') {
        $Reserva = Caminho-Local $Reserva
        Testar-Externo $Reserva
        if ([IO.Path]::GetPathRoot($Reserva) -ne [IO.Path]::GetPathRoot($Kit)) { throw 'A reserva deve ficar no mesmo volume.' }
        $antes = Join-Path $Reserva 'antes'
        $novo = Join-Path $Reserva 'novo'
        $recibo = Join-Path $Reserva 'transicao.json'
        $caminhoTrava = Caminho-Local "$env:LOCALAPPDATA\PMVNI\espelho\estado.trava"
        if (!(Test-Path -LiteralPath (Split-Path -Parent $caminhoTrava) -PathType Container)) {
            throw 'Falta a pasta de controle do espelho local. Confirme a estação do kit mestre.'
        }
        $trava = [IO.File]::Open($caminhoTrava,'OpenOrCreate','ReadWrite','None')
    }
    if ($Modo -eq 'Reverter') {
        Restaurar-Transicao
        $situacao = 'REVERTIDO'
    } else {
        if ($Modo -ne 'Conferir') {
            $Assinaturas = Caminho-Local $Assinaturas
            Testar-Externo $Assinaturas
            $hash = Obter-Resumo $Assinaturas
            if ($Modo -eq 'Simular' -and !$Sha256) { $Sha256 = $hash }
            if ($hash -ne $Sha256) { throw 'Informe a soma SHA-256 aprovada do pacote de dados.' }
            Conferir-Pacote $Assinaturas
        }
        if ($Modo -eq 'Conferir' -or (Test-Path -LiteralPath "$Kit\$atuais")) {
            Conferir-Nativo
            $situacao = 'CONFERIDO'
        } else {
            Conferir-Pasta "$Kit\$anterior" $antigos
            if ($IndiceEsperado -and $IndiceEsperado -ne (Obter-Resumo "$Kit\$($documentos[-1])")) {
                throw 'O índice mudou desde a simulação. Revise a nova versão antes da preparação.'
            }
            if ($Modo -eq 'Simular') {
                Conferir-Indice 'anterior'
                $situacao = 'SIMULADO'
            } else {
                Preparar-Transicao
                $situacao = 'PREPARADO'
            }
        }
    }
    [pscustomobject]@{
        situacao = $situacao
        arquivosAnteriores = $antigos.Count
        arquivosNovos = 1
        sha256Assinaturas = $Sha256
        sha256Indice = Obter-Resumo "$Kit\$($documentos[-1])"
        publicado = $false
    }
} finally {
    if ($trava) { $trava.Dispose() }
}
