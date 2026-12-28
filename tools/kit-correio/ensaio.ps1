#requires -Version 7.5
# Ensaio inteiramente local. Entram apenas as duas fontes técnicas revisadas.
# Não se carrega o programa principal do instalador, nem tarefas, configurações ou contas do usuário.
param([Parameter(Mandatory)][string]$Codigo)
$ErrorActionPreference = 'Stop'
$fontes = @{
    'instalador.ps1' = '5FAE3857CF974B6217624AB8CFDC4478C9416058442E7A7D4443FF13F09C1362'
    'atualizar-indice.mjs' = '3AEB7114C27C52326F9D6561C7A960241CA6735473AE3315D5A4082428E7092B'
}
$temp = [IO.Path]::GetFullPath($env:TEMP).TrimEnd('\')
$Codigo = [IO.Path]::GetFullPath($Codigo)
if (!$Codigo.StartsWith("$temp\", [StringComparison]::OrdinalIgnoreCase)) { throw 'Use uma cópia das duas fontes técnicas em TEMP.' }
foreach ($nome in $fontes.Keys) {
    if ((Get-FileHash -LiteralPath "$Codigo\$nome").Hash -ne $fontes[$nome]) { throw "É preciso revisar a nova versão de $nome." }
}
$ferramenta = Join-Path $PSScriptRoot 'preparar.ps1'
$fiscal = Join-Path $PSScriptRoot 'conferir-destino.ps1'
$raiz = Join-Path $temp ('ensaio-kit-' + [guid]::NewGuid().ToString('N'))
$mestre = Join-Path $raiz 'mestre'
$servidorFalso = Join-Path $raiz 'servidor'
$estacao = Join-Path $raiz 'Documentos\PMVNI\KIT'
$reserva = Join-Path $raiz 'reserva'
$controle = Join-Path $raiz 'AppData\Local'
$baseEstado = Join-Path $controle 'PMVNI\espelho'
$pacote = Join-Path $raiz 'assinaturas.zip'
$indice = '00 - INDICE DO KIT'
$relativo = "$indice\indice_do_kit.json"
$antigo = '06 - COMPLEMENTOS\Correio'
$provas = [Collections.Generic.List[string]]::new()

function Testar-CaminhoSintetico([string]$p) {
    $absoluto = [IO.Path]::GetFullPath($p).TrimEnd('\')
    if (!$absoluto.StartsWith("$raiz\",[StringComparison]::OrdinalIgnoreCase)) { throw 'O ensaio sairia do TEMP reservado.' }
    for ($d = $absoluto; $d -and $d -ne $temp; $d = [IO.Path]::GetDirectoryName($d)) {
        if ((Get-Item -LiteralPath $d -Force -ErrorAction SilentlyContinue).LinkType) { throw 'Vínculo inesperado no ensaio.' }
    }
}
function Gravar-Sintetico([string]$p, [string]$texto) {
    Testar-CaminhoSintetico $p
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($p))
    [IO.File]::WriteAllText($p,$texto)
}
function Conferir-Ensaio([bool]$condicao, [string]$detalhe) {
    if (!$condicao) { throw "Falhou. $detalhe" }
    $provas.Add($detalhe)
}
function Exigir-Recusa([scriptblock]$acao,[string]$motivo,[string]$detalhe) {
    $falha = $null
    try { [void](& $acao) } catch { $falha = $_.Exception.Message }
    if (!$falha -or $falha -notmatch $motivo) { throw "Recusa inesperada em $detalhe. $falha" }
    $provas.Add($detalhe)
}
function Criar-PacoteSintetico([string]$p,[bool]$extra) {
    Testar-CaminhoSintetico $p
    $zip = [IO.Compression.ZipFile]::Open($p,[IO.Compression.ZipArchiveMode]::Create)
    try {
        $dados = '{"versao":1,"cartoes":[{"arquivo":"01.png","nome":"Pessoa fictícia","cargo":"Teste"}],"rodape":["Equipe de teste"]}'
        $imagem = 'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII='
        $saida = $zip.CreateEntry('assinaturas.json').Open()
        try { $saida.Write([Text.Encoding]::UTF8.GetBytes($dados)) } finally { $saida.Dispose() }
        $saida = $zip.CreateEntry('assinaturas/01.png').Open()
        try { $saida.Write([Convert]::FromBase64String($imagem)) } finally { $saida.Dispose() }
        if ($extra) { [void]$zip.CreateEntry('nao-permitido.js') }
    } finally { $zip.Dispose() }
}
function Inventario-Sintetico([string]$p) {
    (@(Get-ChildItem -LiteralPath $p -File -Recurse -Force | Sort-Object FullName | ForEach-Object {
        $_.FullName.Substring($p.Length) + ' ' + (Get-FileHash -LiteralPath $_.FullName).Hash
    }) -join [Environment]::NewLine)
}

# Executar somente as funções de cópia, conferência e serialização. Substituir
# a descoberta do servidor, as sondas de rede e o log por limites do ensaio.
$erros = $null
$ast = [Management.Automation.Language.Parser]::ParseFile("$Codigo\instalador.ps1",[ref]$null,[ref]$erros)
if ($erros) { throw 'Código do instalador inválido.' }
$funcoes = @('Gravar-Texto','Hash-Arquivo','Gravar-Json','Ler-Json','Normal','Mesmo-Caminho','Kit-Valido',
    'Fonte-ParaCopia','Hash-Fluxo','Guardar-CaminhosLongos','Reservar-AntesDoReparo',
    'Robocopiar','Texto-IndiceKit','Pasta-ImediataKit','Espelhar','Conferir-ManifestosChatGPT',
    'Indexar-Espelho','Inventario-Igual','Mesmo-ArquivoEspelho','Atualizar-Indice','Sincronizar-Espelho')
foreach ($nome in $funcoes) {
    $definicao = $ast.Find({param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq $nome},$false)
    if (!$definicao) { throw "Função ausente no instalador. $nome" }
    . ([scriptblock]::Create($definicao.Extent.Text))
}
foreach ($nome in 'PastasNumeradasKit','SoNoServidor','PLUGINS_CODEX') {
    $definicao = $ast.Find({param($n) $n -is [Management.Automation.Language.AssignmentStatementAst] -and $n.Left.Extent.Text -eq ('$' + $nome)},$false)
    if (!$definicao) { throw "Declaração ausente no instalador. $nome" }
    . ([scriptblock]::Create($definicao.Extent.Text))
}
$LOCAL = $controle
$UTF8 = [Text.UTF8Encoding]::new($false)
$DATA = 'ensaio'
$LOGS = Join-Path $raiz 'logs'
$TESTE = $false
$OPC = @{}
$node = (Get-Command node.exe -CommandType Application | Select-Object -First 1).Source
function Achar-Node { return $node }
function Preparar-LeituraNuvem { return $false }
function Destino-Engenharia([string]$p) { Testar-CaminhoSintetico $p; return $p }
function Servidor-Alcancavel([string]$p) { Testar-CaminhoSintetico $p; return $p -eq $servidorFalso }
function Pasta-Acessivel([string]$p) { Testar-CaminhoSintetico $p; return [IO.Directory]::Exists($p) }
function Log {}
function LogArq {}
function Etapa {}
function Executar-Com-Limite([string]$exe,[string[]]$argumentos) {
    if ($exe -ne $node -or $argumentos.Count -ne 1 -or $argumentos[0] -ne "$mestre\$indice\atualizar-indice.mjs") { throw 'Chamada externa não prevista.' }
    $saida = & $node @argumentos
    return [pscustomobject]@{codigo=$LASTEXITCODE;saida=$saida}
}
function Nativo([string]$exe, [string[]]$argumentos) {
    if ($exe -ne 'robocopy.exe' -or '/MIR' -notin $argumentos -or '/XJ' -notin $argumentos) { throw 'Cópia não prevista.' }
    Testar-CaminhoSintetico $argumentos[0]
    Testar-CaminhoSintetico $argumentos[1]
    if ($argumentos[0] -notin @($servidorFalso,"$servidorFalso\06 - COMPLEMENTOS") -or
        $argumentos[1] -notin @($estacao,"$estacao\06 - COMPLEMENTOS")) { throw 'Cópia fora da estação fictícia.' }
    & "$env:SystemRoot\System32\robocopy.exe" @argumentos | Out-Null
    return [pscustomobject]@{codigo=$LASTEXITCODE}
}
function Publicar-Sintetico {
    $r = Sincronizar-Espelho $mestre $servidorFalso
    if (!$r.ok -or $r.pulado -or $script:AVISO_INDICE) { throw "Espelho de laboratório incompleto. $($r.erro) $($r.detalhe) $($r.pulado)" }
    return $r
}

$anteriorLocal = $env:LOCALAPPDATA
try {
    $env:LOCALAPPDATA = $controle
    foreach ($d in $mestre,$servidorFalso,$estacao,$baseEstado,$LOGS,"$mestre\$indice") {
        Testar-CaminhoSintetico $d
        [void][IO.Directory]::CreateDirectory($d)
    }
    foreach ($nome in $fontes.Keys) { [IO.File]::Copy("$Codigo\$nome","$mestre\$indice\$nome") }
    Gravar-Sintetico "$mestre\INSTALAR_KIT_PMVNI.exe" 'simulacro sem código'
    Gravar-Sintetico "$mestre\LEIA-ME.md" '| 06 - COMPLEMENTOS | Instaladores complementares, incluindo o Correio |'
    Gravar-Sintetico "$mestre\$relativo" '{"gerado_em":"2026-01-01T00:00:00","total_arquivos":0,"legenda_situacao":{"MANTER":"atual","MANTER (RESTRITO)":"interno","REVISAR":"revisão"},"arquivos":[]}'
    Gravar-Sintetico "$mestre\$indice\INDICE_DO_KIT.md" @'
Inventário de 01/01/2026 com 0 entradas em indice_do_kit.json.
| MANTER | 0 | atual |
| MANTER (RESTRITO) | 0 | interno |
| REVISAR | 0 | revisão |
'@
    foreach ($plugin in $PLUGINS_CODEX) {
        foreach ($manifesto in 'plugin.json','.codex-plugin\plugin.json') {
            Gravar-Sintetico "$mestre\01 - PLUGINS\plugins\$plugin\$manifesto" '{"version":"0.0.1"}'
        }
    }
    foreach ($pasta in '02 - MODELOS DE DOCUMENTOS','03 - LEGISLACAO','04 - BASES DO MUNICIPIO','05 - GEOPROCESSAMENTO (QGIS, LOTEAMENTOS, ZONEAMENTO)') {
        Gravar-Sintetico "$mestre\$pasta\ficticio.txt" 'dado artificial'
    }
    foreach ($nome in 'Aplicativo.zip','Como usar.txt','Correio.ps1','Instalar correio.cmd','Reverter correio.cmd') {
        Gravar-Sintetico "$mestre\$antigo\$nome" "arquivo fictício $nome"
    }
    Gravar-Sintetico "$mestre\$antigo\Aplicativo.sha256" (Get-FileHash -LiteralPath "$mestre\$antigo\Aplicativo.zip").Hash
    Gravar-Sintetico "$controle\PMVNI\Correio\Perfil\prefs.js" 'perfil sintético'
    Gravar-Sintetico "$controle\PMVNI\Correio\Nativo\contas.bin" 'contas sintéticas'
    Gravar-Sintetico "$controle\PMVNI\Correio\Editor-5.7.8-Correio-1\Correio\thunderbird.exe" 'simulacro sem código'
    Gravar-Sintetico "$controle\PMVNI\Correio\Perfil\chrome\userChrome.css" 'tema fictício'
    Gravar-Sintetico "$controle\PMVNI\Correio\Perfil\extensions\cartoes-fluent@local.invalid.xpi" 'marcador fictício'
    $perfilOriginal = Inventario-Sintetico "$controle\PMVNI\Correio"
    Criar-PacoteSintetico $pacote $false
    Criar-PacoteSintetico "$raiz\invalido.zip" $true
    $hash = (Get-FileHash -LiteralPath $pacote).Hash
    $padrao = @{Kit=$mestre;Assinaturas=$pacote;Sha256=$hash}
    $refLicenca = Join-Path $mestre '03 - LEGISLACAO\IMPORTADAS PELO EDITOR\lg_00000000000000000000000000000001\referencia.json'
    $norma = [ordered]@{esquema='pmvni.norma.v1'; arquivo='referencia.pdf'; titulo='Referência fictícia'; sha256=('a'*64)
        total_paginas=1; modo='referencia_licenciada'; paginas=@(); dispositivos=@(); pdf_no_kit=$true}
    foreach ($condicao in 'exigido', 'texto', 'licenciada') {
        $norma.pdf_no_kit = $condicao -eq 'exigido'
        $norma.modo = if ($condicao -eq 'texto') { 'texto_por_pagina' } else { 'referencia_licenciada' }
        Gravar-Sintetico $refLicenca ($norma | ConvertTo-Json -Compress)
        & $node "$mestre\$indice\atualizar-indice.mjs" --completo | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'O gerador não iniciou o ensaio.' }
        if ($condicao -ne 'licenciada') {
            Exigir-Recusa { & $ferramenta @padrao } 'pendências' "Recusa PDF ausente no caso $condicao"
        }
    }
    Conferir-Ensaio ((& $ferramenta @padrao).situacao -eq 'SIMULADO') 'Reconhece referência licenciada sem cópia de PDF'
    [void](Publicar-Sintetico)
    [void](Espelhar $servidorFalso $estacao)
    $KITL = $estacao
    $PM = Split-Path -Parent $estacao
    $BACKUP_DIR = Join-Path $controle 'removidos'
    $script:MODO_KIT = 'copia'
    $cadastro = @{modo_kit='copia';kit_root=$estacao;fonte="$estacao\"}
    Conferir-Ensaio ((Fonte-ParaCopia $cadastro) -eq '\\srv-fileserver.PMVNI.PREF\pmvni\Obras\Engenharia\KIT DE TREINAMENTO DE IA (PMVNI)') 'Cópia cadastrada como fonte volta à Engenharia'
    $cadastro.fonte = $servidorFalso
    Conferir-Ensaio ((Fonte-ParaCopia $cadastro) -eq $servidorFalso) 'Preserva a origem personalizada da estação'
    $script:MODO_KIT = 'local'
    Conferir-Ensaio ((Fonte-ParaCopia @{modo_kit='local';fonte=$estacao}) -eq $estacao) 'Kit local mantém a própria origem'
    $script:MODO_KIT = 'copia'
    $original = Inventario-Sintetico $mestre
    $inspecao = & $fiscal -Kit $estacao -AntesDaTroca
    Conferir-Ensaio ($inspecao.somenteLeitura -and $inspecao.arquivosAnteriores -eq 6 -and $inspecao.hashesConferidos -eq 12 -and
        !$inspecao.temAssinaturas -and (Inventario-Sintetico $estacao) -eq $original) 'Inspeção da estação anterior sem executar nem alterar os arquivos'
    $simulado = & $ferramenta @padrao
    Conferir-Ensaio ($simulado.situacao -eq 'SIMULADO' -and (Inventario-Sintetico $mestre) -eq $original) 'Simulação sem escrita no kit'
    $inspecao = & $fiscal -Kit $servidorFalso -AntesDaTroca -Sha256Anterior $simulado.sha256Indice
    Conferir-Ensaio $inspecao.indiceComparadoAoMestre 'Inspeção anterior compara também a soma de referência do mestre'
    Exigir-Recusa { & $fiscal -Kit $estacao -AntesDaTroca -Sha256Anterior ('F'*64) } 'índice não corresponde' 'Índice anterior estranho ao mestre recusado'
    $personalizado = "$estacao\$antigo\Como usar.txt"
    $marca = [IO.File]::GetLastWriteTimeUtc($personalizado)
    $textoOriginal = [IO.File]::ReadAllText($personalizado)
    Gravar-Sintetico $personalizado 'anotação fictícia da estação'
    Exigir-Recusa { & $fiscal -Kit $estacao -AntesDaTroca } 'Hash de distribuição divergente' 'Anotação pessoal em arquivo do pacote detectada antes de sobrescrever'
    Conferir-Ensaio ([IO.File]::ReadAllText($personalizado) -eq 'anotação fictícia da estação') 'A inspeção mantém íntegra a anotação divergente'
    Gravar-Sintetico $personalizado $textoOriginal
    [IO.File]::SetLastWriteTimeUtc($personalizado,$marca)
    $avulso = "$estacao\06 - COMPLEMENTOS\Notas"
    Gravar-Sintetico "$avulso\anotacao.txt" 'nota fictícia fora da pasta do correio'
    # Em um Windows com MAX_PATH, a árvore do kit cabe e a de segurança não.
    $nomeLongo = ('A' * 64) + '.json'
    $pastaLonga = "06 - COMPLEMENTOS\Notas\ALFRESCO - DIGITALIZADOS - BASE DE PROCESSOS\BANCO DE DADOS JSON"
    $nomes = @("$pastaLonga\PDFS\$nomeLongo","$pastaLonga\Prévia\$nomeLongo")
    foreach ($nome in $nomes) { Gravar-Sintetico "$estacao\$nome" "conteúdo de $nome" }
    Reservar-AntesDoReparo $servidorFalso
    $salvo = @(Get-ChildItem -LiteralPath $BACKUP_DIR -File -Recurse -Filter 'anotacao.txt')
    Conferir-Ensaio ($salvo.Count -eq 1 -and [IO.File]::ReadAllText($salvo[0].FullName) -eq 'nota fictícia fora da pasta do correio') 'O reparo guarda o arquivo avulso fora da cópia'
    $zips = @(Get-ChildItem -LiteralPath $BACKUP_DIR -File -Filter 'KIT-*-longos.zip')
    Conferir-Ensaio ($zips.Count -eq 1 -and $zips[0].FullName.Length -lt 240) 'Caminhos longos usam uma reserva ZIP com nome curto'
    $zip = [IO.Compression.ZipFile]::OpenRead($zips[0].FullName)
    try {
        foreach ($nome in $nomes) {
            $entrada = $zip.GetEntry($nome.Replace('\','/'))
            $leitor = [IO.StreamReader]::new($entrada.Open())
            try { $conteudo = $leitor.ReadToEnd() } finally { $leitor.Dispose() }
            Conferir-Ensaio ($conteudo -ceq "conteúdo de $nome" -and [IO.File]::ReadAllText("$estacao\$nome") -ceq $conteudo) "Reserva recuperável sem colisão em $([IO.Path]::GetDirectoryName($nome))"
        }
    } finally { $zip.Dispose() }
    $divergente = [pscustomobject]@{origem="$estacao\$($nomes[0])"; nome=$nomes[0].Replace('\','/'); hash=('0' * 64)}
    Exigir-Recusa { Guardar-CaminhosLongos "$BACKUP_DIR\invalido.zip" @($divergente) } 'Falha ao conferir' 'Reserva com conteúdo divergente impede o reparo'
    foreach ($perfil in @('TI', 'Engenharia e projetos - estação compartilhada')) {
        & {
            $PM = "$raiz\$perfil\OneDrive - Secretaria Municipal de Obras\Documentos\PMVNI"
            $KITL = "$PM\KIT"
            $BACKUP_DIR = "$raiz\$perfil\AppData\Local\PMVNI\removidos\20260101-000000"
            $nome = $nomes[0]
            Gravar-Sintetico "$KITL\$nome" "arquivo de $perfil"
            Reservar-AntesDoReparo $servidorFalso
            $copia = @(Get-ChildItem -LiteralPath $BACKUP_DIR -File -Filter 'KIT-*-longos.zip')
            Conferir-Ensaio ("$KITL\$nome".Length -ge 260 -and $copia.Count -eq 1 -and $copia[0].FullName.Length -lt 240) "Origem longa em Documentos redirecionado no perfil $perfil"
            $dados = [IO.Compression.ZipFile]::OpenRead($copia[0].FullName)
            try {
                $entrada = $dados.GetEntry($nome.Replace('\','/'))
                Conferir-Ensaio ($dados.Entries.Count -eq 1 -and (Hash-Fluxo $entrada.Open()) -eq (Get-FileHash -LiteralPath "$KITL\$nome").Hash) "Cópia integral no perfil $perfil"
            } finally { $dados.Dispose() }
        }
    }
    Exigir-Recusa { & $fiscal -Kit $estacao -AntesDaTroca } 'avulso não indexado' 'Arquivo avulso em outra pasta de Complementos detectado antes do MIR'
    [IO.Directory]::Move($avulso,"$raiz\anotacao-reservada")
    Exigir-Recusa { & $ferramenta @padrao -Modo Preparar -Reserva $reserva -IndiceEsperado ('F'*64) } 'índice mudou' 'Simulação defasada impede a troca'
    $padrao.IndiceEsperado = $simulado.sha256Indice
    $caminhoAnterior = "$mestre\$antigo\Aplicativo.zip"
    $marcaAnterior = [IO.File]::GetLastWriteTimeUtc($caminhoAnterior)
    $bytesOriginais = [IO.File]::ReadAllBytes($caminhoAnterior)
    $diferente = $bytesOriginais.Clone()
    $diferente[0] = $diferente[0] -bxor 1
    [IO.File]::WriteAllBytes($caminhoAnterior,$diferente)
    [IO.File]::SetLastWriteTimeUtc($caminhoAnterior,$marcaAnterior)
    Exigir-Recusa { & $ferramenta @padrao } 'Hash divergente' 'Alteração sem mudar tamanho ou data detectada'
    [IO.File]::WriteAllBytes($caminhoAnterior,$bytesOriginais)
    [IO.File]::SetLastWriteTimeUtc($caminhoAnterior,$marcaAnterior)
    Exigir-Recusa { & $ferramenta -Kit $mestre -Assinaturas "$raiz\invalido.zip" } 'formato' 'ZIP com arquivo de código recusado'
    Exigir-Recusa { & $ferramenta -Kit $mestre -Assinaturas $pacote -Sha256 ('F'*64) } 'soma' 'Hash do pacote alterado recusado'
    Exigir-Recusa { & $ferramenta @padrao -Modo Preparar -Reserva "$mestre\reserva" } 'fora do kit' 'Reserva interna recusada'
    Gravar-Sintetico "$mestre\$antigo\arquivo-desconhecido.txt" 'não mexer'
    Exigir-Recusa { & $ferramenta @padrao } 'inesperado' 'Arquivo desconhecido preservado com recusa'
    [IO.File]::Move("$mestre\$antigo\arquivo-desconhecido.txt","$raiz\arquivo-desconhecido.txt")
    $bloqueio = [IO.File]::Open("$baseEstado\estado.trava",'OpenOrCreate','ReadWrite','None')
    try {
        Exigir-Recusa { & $ferramenta @padrao -Modo Preparar -Reserva $reserva } 'trava' 'Trava de publicação concorrente respeitada'
        $pulado = Sincronizar-Espelho $mestre $servidorFalso
        Conferir-Ensaio ($pulado.ok -and !!$pulado.pulado) 'O motor pode informar OK e PULADO simultaneamente'
    }
    finally { $bloqueio.Dispose() }
    $bloqueio = [IO.File]::Open("$mestre\$relativo",'Open','Read','ReadWrite')
    try { Exigir-Recusa { & $ferramenta @padrao -Modo Preparar -Reserva "$raiz\falha" } 'restaurado' 'Falha ao trocar o índice provoca reversão' }
    finally { $bloqueio.Dispose() }
    Conferir-Ensaio ((Inventario-Sintetico $mestre) -eq $original) 'Reversão automática comprovada byte a byte'

    $convertido = & $ferramenta @padrao -Modo Preparar -Reserva $reserva
    Conferir-Ensaio ($convertido.situacao -eq 'PREPARADO' -and !(Test-Path -LiteralPath "$mestre\$antigo")) 'Mestre sintético convertido com reserva'
    $inventario = [IO.File]::ReadAllText("$mestre\$relativo")
    $linha = @(($inventario | ConvertFrom-Json).arquivos | Where-Object caminho -eq '06 - COMPLEMENTOS/Assinaturas/assinaturas.zip')
    Conferir-Ensaio ($linha.Count -eq 1 -and $linha[0].situacao -eq 'MANTER (RESTRITO)' -and
        $linha[0].sha256 -eq $hash -and $inventario -notmatch 'Pessoa fictícia') 'Índice contém somente metadados das assinaturas restritas'
    $repetido = & $ferramenta @padrao -Modo Preparar -Reserva $reserva
    Conferir-Ensaio ($repetido.situacao -eq 'CONFERIDO' -and $repetido.sha256Indice -eq $convertido.sha256Indice) 'Nova preparação idempotente'
    $extra = "$servidorFalso\$antigo\avulso.txt"
    Gravar-Sintetico $extra 'extra do destino'
    $conferencia = @{Sha256Indice=$convertido.sha256Indice; Sha256Assinaturas=$hash}
    Exigir-Recusa { & $fiscal -Kit $servidorFalso -AntesDaTroca } 'inesperado' 'Arquivo avulso detectado antes do espelho'
    $incremental = Publicar-Sintetico
    Conferir-Ensaio ($incremental.apagar_servidor -eq 6 -and (Test-Path -LiteralPath $extra)) 'Incremental exclui os seis indexados e mantém o avulso'
    Exigir-Recusa { & $ferramenta -Kit $servidorFalso -Modo Conferir -Sha256 $hash } 'inesperado' 'Verificação detecta resíduo do incremental'
    Exigir-Recusa { & $fiscal -Kit $servidorFalso @conferencia } 'inesperado' 'Conferência independente recusa o arquivo avulso mantido'
    # Somente no servidor fictício. Divergência de índice força a conferência completa.
    [IO.File]::AppendAllText("$servidorFalso\$relativo",' ')
    $completo = Publicar-Sintetico
    Conferir-Ensaio ($completo.apagar_servidor -eq 1 -and !(Test-Path -LiteralPath $extra)) 'Conferência completa remove o avulso'
    $noServidor = & $ferramenta -Kit $servidorFalso -Modo Conferir -Sha256 $hash
    Conferir-Ensaio ($noServidor.sha256Indice -eq $convertido.sha256Indice) 'Índice e assinaturas íntegros no servidor sintético'
    $situacao = & $fiscal -Kit $servidorFalso @conferencia
    Conferir-Ensaio ($situacao.somenteLeitura -and $situacao.hashesConferidos -eq 7 -and $situacao.pastaAnteriorVazia) 'Sete hashes independentes conferidos com pasta anterior vazia'
    Exigir-Recusa { & $fiscal -Kit $servidorFalso -Sha256Indice ('F'*64) -Sha256Assinaturas $hash } 'índice não corresponde' 'Índice diferente do recibo recusado'
    Exigir-Recusa { & $fiscal -Kit $servidorFalso -Sha256Indice $convertido.sha256Indice -Sha256Assinaturas ('F'*64) } 'pacote restrito' 'Assinaturas diferentes do recibo recusadas'
    $scriptServidor = "$servidorFalso\$indice\instalador.ps1"
    $marca = [IO.File]::GetLastWriteTimeUtc($scriptServidor)
    [IO.File]::AppendAllText($scriptServidor,"# Alteração sintética")
    Exigir-Recusa { & $fiscal -Kit $servidorFalso @conferencia } 'Hash de distribuição divergente' 'Motor alterado recusado sem executar o programa'
    [IO.File]::Copy("$Codigo\instalador.ps1",$scriptServidor,$true)
    [IO.File]::SetLastWriteTimeUtc($scriptServidor,$marca)
    $destinoZip = "$servidorFalso\06 - COMPLEMENTOS\Assinaturas\assinaturas.zip"
    $dataZip = [IO.File]::GetLastWriteTimeUtc($destinoZip)
    $zipValido = [IO.File]::ReadAllBytes($destinoZip)
    $zipAlterado = $zipValido.Clone()
    $zipAlterado[0] = $zipAlterado[0] -bxor 1
    [IO.File]::WriteAllBytes($destinoZip,$zipAlterado)
    [IO.File]::SetLastWriteTimeUtc($destinoZip,$dataZip)
    $semMudancas = Publicar-Sintetico
    Conferir-Ensaio ($semMudancas.para_servidor -eq 0 -and $semMudancas.apagar_servidor -eq 0) 'Incremental não relê o ZIP do destino sem mudança do índice'
    Exigir-Recusa { & $fiscal -Kit $servidorFalso @conferencia } 'Hash de distribuição divergente' 'Hash detecta o ZIP adulterado mesmo com tamanho e data inalterados'
    [IO.File]::WriteAllBytes($destinoZip,$zipValido)
    [IO.File]::SetLastWriteTimeUtc($destinoZip,$dataZip)
    $salvos = @(Get-ChildItem -LiteralPath "$baseEstado\anteriores" -Recurse -File -Filter 'Aplicativo.zip')
    Conferir-Ensaio ($salvos.Count -eq 1) 'Versão anterior guardada pelo motor fora do espelho'
    # Interrupção real de uma cópia no diretório sintético. O motor mantém a
    # pendência para exigir a conferência completa na tentativa seguinte.
    $emUso = [IO.File]::Open("$servidorFalso\$relativo",'Open','Read','Read')
    try {
        $relAnterior = "$mestre\$relativo"
        $dataIndice = [IO.File]::GetLastWriteTimeUtc($relAnterior)
        $bytesIndice = [IO.File]::ReadAllBytes($relAnterior)
        # O gerador normaliza espaços. Uma revisão sintética no JSON precisa
        # sobreviver à normalização para exigir a troca do índice bloqueado.
        $jsonIndice = [Text.Encoding]::UTF8.GetString($bytesIndice)
        if (!$jsonIndice.StartsWith('{')) { throw 'Índice de ensaio inesperado.' }
        Gravar-Sintetico $relAnterior ('{"revisao_ensaio":2,' + $jsonIndice.Substring(1))
        $interrompida = Sincronizar-Espelho $mestre $servidorFalso
    } finally {
        $emUso.Dispose()
        [IO.File]::WriteAllBytes($relAnterior,$bytesIndice)
        [IO.File]::SetLastWriteTimeUtc($relAnterior,$dataIndice)
    }
    $pendencia = "$baseEstado\publicacao-incompleta.trava"
    Conferir-Ensaio (!$interrompida.ok -and (Test-Path -LiteralPath $pendencia)) 'Falha de substituição do índice deixa publicação marcada como incompleta'
    [void](Publicar-Sintetico)
    $recuperada = & $fiscal -Kit $servidorFalso @conferencia
    Conferir-Ensaio (!(Test-Path -LiteralPath $pendencia) -and $recuperada.situacao -eq 'CONFERIDO') 'Próxima passagem recupera o espelho e remove a pendência'
    [void][IO.Directory]::CreateDirectory("$estacao\Complementos")
    Exigir-Recusa { & $fiscal -Kit $estacao -AntesDaTroca } 'duas versões' 'Conferência recusa diretórios numerado e antigo simultâneos'
    Exigir-Recusa { Espelhar $servidorFalso $estacao } 'duas versões' 'A cópia da estação também se recusa a mesclar os diretórios'
    [IO.Directory]::Move("$estacao\Complementos","$raiz\duplicada")
    [IO.Directory]::Move("$estacao\06 - COMPLEMENTOS","$estacao\Complementos")
    $naAnterior = & $fiscal -Kit $estacao -AntesDaTroca
    Conferir-Ensaio ($naAnterior.arquivosAnteriores -eq 6) 'Inspeção reconhece o diretório anterior sem numeração'
    Gravar-Sintetico "$estacao\Complementos\Correio\extra.txt" 'resíduo local'
    Exigir-Recusa { & $fiscal -Kit $estacao -AntesDaTroca } 'inesperado' 'Arquivo local fora do pacote detectado antes do MIR'
    # Apenas o arquivo artificial de resíduo. Em produção a operação para até
    # reservar qualquer conteúdo não reconhecido fora da árvore do kit.
    [void](Espelhar $servidorFalso $estacao)
    $naEstacao = & $ferramenta -Kit $estacao -Modo Conferir -Sha256 $hash
    Conferir-Ensaio ($naEstacao.sha256Indice -eq $convertido.sha256Indice -and !(Test-Path -LiteralPath "$estacao\Complementos")) 'MIR numera o diretório antigo e limpa a cópia local'
    $conferida = & $fiscal -Kit $estacao @conferencia
    Conferir-Ensaio ($conferida.situacao -eq 'CONFERIDO' -and $conferida.sha256Indice -eq $situacao.sha256Indice) 'Índice do destino e recibo da preparação coincidem na estação'
    $naAtual = & $fiscal -Kit $estacao -AntesDaTroca -Sha256Anterior $convertido.sha256Indice
    Conferir-Ensaio ($naAtual.temAssinaturas -and !$naAtual.arquivosAnteriores) 'Inspeção repetível na estação já atualizada'
    Conferir-Ensaio ($perfilOriginal -eq (Inventario-Sintetico "$controle\PMVNI\Correio")) 'Perfil, cofre e instalação anterior fora do kit permanecem intactos'
    $guia = "$mestre\LEIA-ME.md"
    $texto = [IO.File]::ReadAllText($guia)
    $marca = [IO.File]::GetLastWriteTimeUtc($guia)
    [IO.File]::AppendAllText($guia,'edição posterior')
    Exigir-Recusa { & $ferramenta -Kit $mestre -Modo Reverter -Reserva $reserva } 'edições posteriores' 'Reversão preserva mudanças posteriores'
    Gravar-Sintetico $guia $texto
    [IO.File]::SetLastWriteTimeUtc($guia,$marca)
    $revertido = & $ferramenta -Kit $mestre -Modo Reverter -Reserva $reserva
    Conferir-Ensaio ($revertido.situacao -eq 'REVERTIDO' -and (Inventario-Sintetico $mestre) -eq $original) 'Reversão manual byte a byte com o índice anterior'
    $volta = Publicar-Sintetico
    [void](Espelhar $servidorFalso $estacao)
    $retornoServidor = & $fiscal -Kit $servidorFalso -AntesDaTroca -Sha256Anterior $simulado.sha256Indice
    $retornoEstacao = & $fiscal -Kit $estacao -AntesDaTroca -Sha256Anterior $simulado.sha256Indice
    Conferir-Ensaio ($volta.apagar_servidor -eq 1 -and (Inventario-Sintetico $servidorFalso) -eq $original -and
        (Inventario-Sintetico $estacao) -eq $original) 'Reversão da distribuição chega integral à estação fictícia'
    Conferir-Ensaio ($perfilOriginal -eq (Inventario-Sintetico "$controle\PMVNI\Correio")) 'A reversão também preserva o perfil, o cofre e a instalação privada'
    [ordered]@{
        utc = [DateTime]::UtcNow.ToString('o')
        origem = 'Apenas fontes de código fixadas por SHA-256 e dados inteiramente sintéticos em TEMP'
        fontes = $fontes
        motor = $funcoes
        rede = $false
        publicados = 0
        incremental = @{removidos=$incremental.apagar_servidor; avulsosPreservados=1; enviados=$incremental.para_servidor}
        completo = @{removidos=$completo.apagar_servidor; enviados=$completo.para_servidor}
        hashes = @{antes=$inspecao.hashesConferidos; servidor=$situacao.hashesConferidos; estacao=$conferida.hashesConferidos}
        retorno = @{servidor=$retornoServidor.sha256Indice; estacao=$retornoEstacao.sha256Indice}
        indices = @{anterior=$simulado.sha256Indice; novo=$convertido.sha256Indice; servidor=$noServidor.sha256Indice; estacao=$naEstacao.sha256Indice; restaurado=$revertido.sha256Indice}
        total = $provas.Count
        provas = $provas
    } | ConvertTo-Json -Depth 5
} finally {
    $env:LOCALAPPDATA = $anteriorLocal
}
