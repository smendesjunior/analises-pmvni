<#
  Publica o Editor de Relatórios PMVNI como executável único em Aplicativo\ e limpa os builds.
  Uso: powershell -NoProfile -ExecutionPolicy Bypass -File tools\build-release.ps1
  Testes: só os projetos afetados pelo que mudou desde a última build publicada (-TodosOsTestes: o conjunto de entrega
         inteiro; -SuiteCompleta: todos os testes).
  Ordem: testes (dotnet test, com PMVNI_DADOS_DIR em tests\saida\dados) -> publicar -> conferir que a publicação
         tem um único executável (MZ, tamanho) -> abrir o .exe publicado com --autoteste (tools\autoteste.cmd, via
         explorer.exe, fora do pacote do Claude; exige ok=true e sem elevação) -> só então copiar para Aplicativo\
         com nome temporário, conferir o hash e trocar (Aplicativo\ nunca fica sem executável se algo falhar)
         -> apagar bin, obj, artifacts, tests\saida, node_modules\.cache e temporários
         -> abrir tools\limpar-extracoes.cmd (explorer.exe) para apagar as extrações antigas em %TEMP%\.net
         -> informar o espaço liberado.
  Não apaga web\paginador\node_modules (necessário para refazer o bundle), só os caches dele.
#>
param([switch]$SemGitHub, [switch]$SemLimpeza, [switch]$SuiteCompleta, [switch]$TodosOsTestes, [string]$PastaSaida)
$ErrorActionPreference = 'Stop'
$raiz = Split-Path -Parent $PSScriptRoot
$projeto = Join-Path $raiz 'src\Pmvni.App\Pmvni.App.csproj'
$pastaFinal = if ($PastaSaida) { [IO.Path]::GetFullPath($PastaSaida) } else { Join-Path $raiz 'Aplicativo' }
if ($PastaSaida -and -not $SemGitHub) { throw 'Use -SemGitHub para gerar uma compilação em pasta de validação.' }
$publicacao = if ($PastaSaida) { Join-Path $pastaFinal ('.publish-' + [Guid]::NewGuid().ToString('N')) } else { Join-Path $raiz 'artifacts\publicacao' }
$exeFinal = Join-Path $pastaFinal 'Editor de Relatorios PMVNI.exe'

function Tamanho([string]$caminho) {
    if (-not (Test-Path -LiteralPath $caminho)) { return 0 }
    $soma = (Get-ChildItem -LiteralPath $caminho -Recurse -Force -File -ErrorAction SilentlyContinue | Measure-Object Length -Sum).Sum
    if ($null -eq $soma) { return 0 } else { return [int64]$soma }
}

# 0. Testes (a pasta de dados do app vai para tests\saida\dados, ignorada pelo git, e some na limpeza)
$saida = if ($PastaSaida) { Join-Path $pastaFinal 'verificacao' } else { Join-Path $raiz 'tests\saida' }
New-Item -ItemType Directory -Force -Path $saida | Out-Null
$env:PMVNI_DADOS_DIR = Join-Path $saida 'dados'
$commitFonte = & git -C $raiz rev-parse HEAD
if ($LASTEXITCODE -ne 0) { throw 'Não foi possível identificar o commit da build.' }
$alteracoesLocais = [bool](& git -C $raiz status --porcelain --untracked-files=all -- src tests tools web Directory.Build.props)
if (!$SemGitHub -and $alteracoesLocais) { throw 'Grave o código em um commit antes de compilar para publicação no GitHub.' }
# A solução mapeia Release para x64. Executar projetos com a mesma plataforma evita
# procurar bin/Release depois de compilar em bin/x64/Release. Sem retry: toda falha bloqueia.
$testesEntrega = @{
    'Pmvni.Acompanhamento.Testes' = 'FullyQualifiedName~IndiceAlfresco|FullyQualifiedName~ListaAlvaras|FullyQualifiedName~ExibicaoAlvara'
    'Pmvni.Agentes.Testes' = 'FullyQualifiedName~AnaliseChatGpt'
    'Pmvni.Legislacao.Testes' = 'FullyQualifiedName~IndiceDoKit'
    'Pmvni.Revisao.Testes' = (@(
        'ArquivamentoTestes.anexos_arquivados_como_o_kit'
        'CompactadosTestes.zip_com_pastas_e_zip_dentro_vira_arquivos_soltos_sem_lixo'
        'PacoteTestes.ida_e_volta_preserva_tudo'
        'LinhasTabelaTestes.pacote_gravado_e_reaberto_mantem_as_linhas_e_o_diario_reaplica'
        'TextosDoRelatorioTestes.EdicaoEVisibilidadeSobrevivemAoPacoteEAoHistorico'
        'AjustesKitTestes.ajustes_guardam_a_pasta_do_kit'
        'DespachoNoEditorTestes.Modelos_manuais_vem_do_registro_e_das_referencias_do_kit_atual'
        'FluxoNovoRelatorioTestes.aviso_uma_vez_por_versao'
        'RegrasAtualizacaoTestes.Le_o_manifesto_e_recusa_o_que_nao_e_manifesto'
        'PastasDaBaseTestes'
        'InstalacaoCorreioTestes'
        'RegrasAtualizacaoTestes.Confere_tamanho_hash_e_cabecalho'
        'RegrasAtualizacaoTestes.Troca_recusada_deixa_o_executavel_como_estava'
    ) | ForEach-Object { "FullyQualifiedName~$_" }) -join '|'
    'Pmvni.Composicao.Testes' = 'FullyQualifiedName~tabela_de_vaos_distingue_conta_nominal_da_conclusao_tecnica|FullyQualifiedName~com_vista_planta_a_chamada_vai_para_a_planta|FullyQualifiedName~com_vista_volumetria_a_chamada_vai_para_a_volumetria'
    'Pmvni.Imoveis.Testes' = 'FullyQualifiedName~MapaLocalizacaoTestes|FullyQualifiedName~DadosBciTestes|FullyQualifiedName~TrechosLogradouroTestes|FullyQualifiedName~IndicacaoNoMapaTestes'
    'Pmvni.Web.Testes' = 'FullyQualifiedName~TextosDoRelatorioWebTestes'
}
$todosProjetosTeste = @(Get-ChildItem (Join-Path $raiz 'tests') -Filter 'Pmvni.*.Testes.csproj' -Recurse | Sort-Object FullName)

# Só os testes do que mudou (2026-12-02): compara com a última build publicada (etiqueta build-* alcançável do HEAD)
# mais as alterações locais. Um projeto de teste entra quando muda a sua pasta em tests\ ou um projeto de src\ que ele
# usa, direta ou indiretamente (ProjectReference). Mudanças só no Pmvni.App (telas, ícones) não têm projeto de teste:
# ficam com o autoteste do .exe. Version, CHANGELOG, docs e tools não disparam testes. -TodosOsTestes roda o conjunto
# de entrega inteiro; -SuiteCompleta, todos os testes de todos os projetos.
function ProjetosReferenciados([string]$csproj, [hashtable]$vistos) {
    $pasta = Split-Path -Parent $csproj
    foreach ($m in [regex]::Matches((Get-Content -LiteralPath $csproj -Raw), 'ProjectReference Include="([^"]+)"')) {
        $ref = [IO.Path]::GetFullPath((Join-Path $pasta $m.Groups[1].Value))
        if (-not $vistos.ContainsKey($ref)) { $vistos[$ref] = $true; ProjetosReferenciados $ref $vistos }
    }
}
$selecaoTestes = 'todos'
$baseTestes = $null
if (-not ($SuiteCompleta -or $TodosOsTestes)) {
    # No PowerShell 5.1 com 'Stop', a linha no stderr redirecionado ("fatal: No names found") vira exceção.
    try {
        $baseTestes = & git -C $raiz describe --tags --match 'build-*' --abbrev=0 HEAD 2>$null
        if ($LASTEXITCODE -ne 0) { $baseTestes = $null }
    } catch { $baseTestes = $null }
}
if ($baseTestes) {
    $mudados = @(& git -C $raiz diff --name-only "$baseTestes" HEAD) +
               @(& git -C $raiz status --porcelain --untracked-files=all | ForEach-Object { $_.Substring(3).Trim('"') })
    $mudados = @($mudados | Where-Object { $_ } | ForEach-Object { $_ -replace '/', '\' } | Sort-Object -Unique)
    $dadosComuns = @($mudados | Where-Object { $_ -match '^tests\\(corpus|referencias)\\|^tests\\local\.json$' })
    $selecaoTestes = "alterados desde $baseTestes"
    $projetosTeste = @($todosProjetosTeste | Where-Object {
        if (-not ($SuiteCompleta -or $testesEntrega.ContainsKey($_.BaseName))) { return $false }
        if ($dadosComuns.Count) { return $true }
        $refs = @{}; ProjetosReferenciados $_.FullName $refs
        $pastas = @((Split-Path -Parent $_.FullName)) + @($refs.Keys | ForEach-Object { Split-Path -Parent $_ })
        # web\paginador gera o paginador.js do Pmvni.Composicao.Web
        if ($pastas | Where-Object { (Split-Path -Leaf $_) -eq 'Pmvni.Composicao.Web' }) { $pastas += (Join-Path $raiz 'web') }
        $relativas = @($pastas | ForEach-Object { $_.Substring($raiz.Length + 1).TrimEnd('\') + '\' })
        [bool]($mudados | Where-Object { $m = $_; $relativas | Where-Object { $m.StartsWith($_, [StringComparison]::OrdinalIgnoreCase) } })
    })
} else {
    $projetosTeste = @($todosProjetosTeste | Where-Object { $SuiteCompleta -or $testesEntrega.ContainsKey($_.BaseName) })
}
Write-Host "Testes ($selecaoTestes): $(if ($projetosTeste.Count) { ($projetosTeste | ForEach-Object BaseName) -join ', ' } else { 'nenhum projeto afetado; vale o autoteste do .exe' })"
if ($projetosTeste.Count -eq 0 -and -not $baseTestes) { throw 'Nenhum projeto de teste encontrado.' }
$falhasTeste = @()
# Compilação com todos os núcleos e threads (-m sem número = todos os processadores lógicos); depois cada projeto
# de teste roda com --no-build, um por vez, para os testes que medem tempo não disputarem a CPU entre projetos.
$nucleos = [Environment]::ProcessorCount
Write-Host "Compilando os testes em paralelo ($nucleos processadores lógicos)..."
foreach ($p in $projetosTeste) {
    & dotnet build $p.FullName -c Release "-p:Platform=x64" --nologo "-m:$nucleos" -v q
    if ($LASTEXITCODE -ne 0) { throw "Compilação de $($p.BaseName) falhou (código $LASTEXITCODE). Nenhuma versão foi publicada." }
}
foreach ($p in $projetosTeste) {
    Write-Host "Testando $($p.BaseName) (Release/x64)..."
    $trx = Join-Path $saida "resultados\$($p.BaseName).trx"
    if (Test-Path -LiteralPath $trx) { Remove-Item -LiteralPath $trx -Force }
    $filtro = @()
    if (-not $SuiteCompleta) { $filtro = @('--filter', $testesEntrega[$p.BaseName]) }
    & dotnet test $p.FullName @filtro -c Release "-p:Platform=x64" --nologo --no-build --logger "trx;LogFileName=$($p.BaseName).trx" --results-directory (Join-Path $saida 'resultados')
    $codigoTeste = $LASTEXITCODE
    if ($codigoTeste -ne 0) { $falhasTeste += "$($p.BaseName) (código $codigoTeste)"; continue }
    if (-not (Test-Path -LiteralPath $trx)) { $falhasTeste += "$($p.BaseName) (sem TRX)"; continue }
    $resultadoTeste = ([xml](Get-Content -LiteralPath $trx -Raw)).TestRun.ResultSummary
    if ($resultadoTeste.outcome -ne 'Completed' -or [int]$resultadoTeste.Counters.executed -eq 0 -or [int]$resultadoTeste.Counters.failed -ne 0) {
        $falhasTeste += "$($p.BaseName) (resultado TRX inválido)"
    }
}
if ($falhasTeste.Count) { throw "Testes reprovados: $($falhasTeste -join ', '). Nenhuma versão foi publicada." }

# 1. Publicar
if (Test-Path -LiteralPath $publicacao) { Remove-Item -LiteralPath $publicacao -Recurse -Force }
# Carimbo da atualização automática (Atualizador.cs): aaaaMMddHHmmss; os PCs instalam a compilação mais nova publicada no GitHub.
$compilacao = Get-Date -Format 'yyyyMMddHHmmss'
# Todos os núcleos e threads. O build paralelo colidia (CS2012) porque Pmvni.Arquivos herdava o RID win-x64 e era
# compilado duas vezes na mesma pasta obj; corrigido no .csproj dele em 2026-12-02.
& dotnet publish $projeto "-m:$nucleos" -p:BuildInParallel=true -c Release "-p:Platform=x64" -r win-x64 -o $publicacao --nologo "-p:CompilacaoAtualizacao=$compilacao"
if ($LASTEXITCODE -ne 0) { throw "dotnet publish falhou (código $LASTEXITCODE)." }

# 2. A publicação deve ter um único executável (um .pdb é tolerado e descartado)
Get-ChildItem -LiteralPath $publicacao -Filter *.pdb -File | Remove-Item -Force
$arquivos = @(Get-ChildItem -LiteralPath $publicacao -Recurse -Force -File)
if ($arquivos.Count -ne 1 -or $arquivos[0].Extension -ne '.exe') {
    $lista = ($arquivos | ForEach-Object { $_.FullName.Substring($publicacao.Length + 1) }) -join ', '
    throw "A publicação deveria ter só o .exe, mas tem $($arquivos.Count) arquivo(s): $lista"
}
$exePublicado = $arquivos[0].FullName

# 3. Conferir o .exe publicado ANTES de tocar em Aplicativo\: é um PE (MZ) e tem tamanho plausível
$bytes = [System.IO.File]::ReadAllBytes($exePublicado)
if ($bytes.Length -lt 1MB -or $bytes[0] -ne 0x4D -or $bytes[1] -ne 0x5A) { throw "Executável publicado inválido: $exePublicado" }
$hashFinal = (Get-FileHash -LiteralPath $exePublicado -Algorithm SHA256).Hash

# 4. Autoteste do .exe publicado (o mesmo arquivo que vai para Aplicativo\, conferido por hash no passo 5): abre o .exe com
#    --autoteste por script externo aberto com explorer.exe, com extração nova e sem elevação.
$jsonAuto = Join-Path $saida 'autoteste.json'
$logAuto = Join-Path $saida 'autoteste-log.txt'
foreach ($f in $jsonAuto, $logAuto) { if (Test-Path -LiteralPath $f) { Remove-Item -LiteralPath $f -Force } }
$lancador = Join-Path $PSScriptRoot 'autoteste.cmd'
if ($PastaSaida) {
    $lancador = Join-Path $saida 'autoteste-candidata.cmd'
    $scriptAutoteste = Join-Path $PSScriptRoot 'autoteste.ps1'
    $linha = 'powershell.exe -NoProfile -ExecutionPolicy Bypass -File "{0}" -Executavel "{1}" -PastaResultados "{2}"' -f (
        $scriptAutoteste.Replace('%','%%')), ($exePublicado.Replace('%','%%')), ($saida.Replace('%','%%'))
    [IO.File]::WriteAllText($lancador, "@echo off`r`nsetlocal DisableDelayedExpansion`r`n$linha`r`n", [Console]::OutputEncoding)
} else {
    [IO.File]::WriteAllText((Join-Path $saida 'autoteste-alvo.txt'), $exePublicado, [Text.UTF8Encoding]::new($false))
}
Start-Process -FilePath 'explorer.exe' -ArgumentList ('"' + $lancador + '"')
# O autoteste.ps1 ainda pode estar gravando o log: leitura presa conta como "ainda não terminou".
function AutotesteTerminou {
    if (-not (Test-Path -LiteralPath $logAuto)) { return $false }
    try { return [bool](Select-String -LiteralPath $logAuto -Pattern '^FIM' -Quiet -ErrorAction Stop) } catch { return $false }
}
$limite = (Get-Date).AddMinutes(5)
while ((Get-Date) -lt $limite) {
    if (AutotesteTerminou) { break }
    Start-Sleep -Milliseconds 500
}
if (-not (AutotesteTerminou)) { throw 'O autoteste não terminou em 5 min.' }
if (-not (Test-Path -LiteralPath $jsonAuto)) { throw "O autoteste não gravou ${jsonAuto}: o executável não abriu." }
$r = Get-Content -LiteralPath $jsonAuto -Raw -Encoding UTF8 | ConvertFrom-Json
if ($r.ok -ne $true) { throw "Autoteste reprovou em ${jsonAuto}: sem ok=true ($($r.erro))." }
if ($r.elevado -ne $false) { throw "Autoteste reprovou em ${jsonAuto}: o app abriu elevado (elevado=$($r.elevado))." }
Write-Host 'Autoteste do executável: aprovado (abertura a frio, ok=true, sem elevação).'
# 4b. PDF.js embutido (Legislação, desenho §11.4): o bloco "legislacao" do autoteste (versão, arquivos, bytes, sha conferido).
$leg = $r.legislacao
if ($null -eq $leg -or $leg.sha_ok -ne $true) { throw 'Autoteste reprovou: o PDF.js embutido não confere com o VERSAO.json.' }
$ptBr = [System.Globalization.CultureInfo]::GetCultureInfo('pt-BR')
Write-Host ("PDF.js {0} embutido: {1} arquivos, {2} MB (sha conferido)." -f $leg.pdfjs, $leg.arquivos, ([double]$leg.bytes / 1000000).ToString('0.00', $ptBr))

# 5. Só agora Aplicativo\ muda: copia com nome temporário, confere (hash e MZ) e troca; os executáveis antigos saem por último
New-Item -ItemType Directory -Force -Path $pastaFinal | Out-Null
$exeTemp = Join-Path $pastaFinal 'novo.exe.tmp'
Copy-Item -LiteralPath $exePublicado -Destination $exeTemp -Force
$bt = [System.IO.File]::ReadAllBytes($exeTemp)
if ($bt.Length -ne $bytes.Length -or $bt[0] -ne 0x4D -or $bt[1] -ne 0x5A -or (Get-FileHash -LiteralPath $exeTemp -Algorithm SHA256).Hash -ne $hashFinal) {
    Remove-Item -LiteralPath $exeTemp -Force
    throw 'A cópia para Aplicativo\ difere do .exe publicado e autotestado; Aplicativo\ ficou como estava.'
}
# A pasta pode conter o perfil do WebView2 e outros arquivos em uso. Troca apenas o binário.
if (Test-Path -LiteralPath $exeFinal) {
    $exeAntigo = Join-Path $pastaFinal ('antigo-' + [Guid]::NewGuid().ToString('N') + '.exe.old')
    [IO.File]::Replace($exeTemp, $exeFinal, $exeAntigo)
} else {
    [IO.File]::Move($exeTemp, $exeFinal)
}
if ((Get-FileHash -LiteralPath $exeFinal -Algorithm SHA256).Hash -ne $hashFinal) { throw "Arquivo final difere do publicado: $exeFinal" }
if ($exeAntigo) {
    try { Remove-Item -LiteralPath $exeAntigo -ErrorAction Stop }
    catch { Write-Warning "A cópia anterior ainda está em uso: $exeAntigo" }
}

# Evidência vinculada ao arquivo efetivamente testado, exigida também na publicação manual.
$validacao = [ordered]@{ Compilacao = $compilacao; Sha256 = $hashFinal; Commit = $commitFonte; AlteracoesLocais = $alteracoesLocais; Testes = $projetosTeste.Count; SelecaoTestes = $selecaoTestes; Autoteste = $true }
$validacao | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $pastaFinal 'build-validada.json') -Encoding UTF8

# 5a. GitHub (smendesjunior/analises-pmvni): Release com o .exe e o manifesto, para a atualização automática dos outros PCs.
#     Uma falha aqui não desfaz o build: o .exe novo já está em Aplicativo\ e a publicação pode ser refeita com tools\publicar-github.ps1.
#     -SemGitHub pula a publicação (por exemplo, sem internet).
if ($SemGitHub) { Write-Host 'Publicação no GitHub pulada (-SemGitHub).' }
else {
    try { & (Join-Path $PSScriptRoot 'publicar-github.ps1') -Exe $exeFinal -Compilacao $compilacao }
    catch { Write-Warning "O .exe novo está em Aplicativo\, mas a publicação no GitHub ficou pendente: $($_.Exception.Message)" }
}

if ($SemLimpeza) {
    Write-Host "Executável validado: $exeFinal (compilação $compilacao, SHA-256 $hashFinal). Intermediários preservados para auditoria (-SemLimpeza)."
    return
}

# 5b. Limpeza: bin, obj, publicação e temporários dentro do projeto (caminhos conferidos sob $raiz)
& dotnet build-server shutdown | Out-Null
$alvos = @(Join-Path $raiz 'artifacts')
foreach ($pasta in 'src', 'tests') {
    foreach ($dir in Get-ChildItem -LiteralPath (Join-Path $raiz $pasta) -Directory) {
        $alvos += Join-Path $dir.FullName 'bin'
        $alvos += Join-Path $dir.FullName 'obj'
    }
}
$alvos += Join-Path $raiz 'web\paginador\node_modules\.cache'
# tests\saida só é apagada depois de ler tests\saida\limpeza.json (passo 6)
$liberado = 0
foreach ($alvo in $alvos) {
    $completo = [System.IO.Path]::GetFullPath($alvo)
    if (-not $completo.StartsWith($raiz + '\', [StringComparison]::OrdinalIgnoreCase)) { throw "Caminho fora do projeto: $completo" }
    if (-not (Test-Path -LiteralPath $completo)) { continue }
    $tamanho = Tamanho $completo
    Remove-Item -LiteralPath $completo -Recurse -Force
    if (Test-Path -LiteralPath $completo) { throw "Não foi possível apagar: $completo" }
    $liberado += $tamanho
}
Write-Host ("Intermediários de build removidos antes da limpeza das extrações: {0:N0} bytes" -f $liberado)

# 6. Extrações antigas do executável único em %TEMP%\.net (AppData): limpas por script externo,
#    aberto com explorer.exe para rodar fora do pacote do Claude; o resultado volta em tests\saida\limpeza.json.
$resultadoLimpeza = Join-Path $raiz 'tests\saida\limpeza.json'
if (Test-Path -LiteralPath $resultadoLimpeza) { Remove-Item -LiteralPath $resultadoLimpeza -Force }
Start-Process -FilePath 'explorer.exe' -ArgumentList ('"' + (Join-Path $PSScriptRoot 'limpar-extracoes.cmd') + '"')
$limite = (Get-Date).AddMinutes(3)
while (-not (Test-Path -LiteralPath $resultadoLimpeza) -and (Get-Date) -lt $limite) { Start-Sleep -Milliseconds 500 }
if (-not (Test-Path -LiteralPath $resultadoLimpeza)) { throw "A limpeza das extrações não respondeu em 3 min ($resultadoLimpeza)." }
$limpeza = Get-Content -LiteralPath $resultadoLimpeza -Raw -Encoding UTF8 | ConvertFrom-Json
if (@($limpeza.erros).Count -gt 0) { throw "Limpeza das extrações com erros: $(@($limpeza.erros) -join '; ')" }

# 7. tests\saida (dados do app, JSONs, PDFs e capturas dos testes; nada disso é versionado)
$liberadoSaida = Tamanho $saida
$completo = [System.IO.Path]::GetFullPath($saida)
if (-not $completo.StartsWith($raiz + '\', [StringComparison]::OrdinalIgnoreCase)) { throw "Caminho fora do projeto: $completo" }
# Os testes de junção (mklink /J) podem deixar junções em tests\saida: o Remove-Item -Recurse do PowerShell 5.1 não as apaga ("a pasta não está
# vazia"). Primeiro sai só o link de cada uma (Directory.Delete sem recursão nunca entra no alvo), sem descer por elas. Pelo LinkType, não pelo
# atributo ReparsePoint: as pastas do OneDrive também o têm e não são atalhos.
$pilha = New-Object System.Collections.Stack
if (Test-Path -LiteralPath $completo) { $pilha.Push($completo) }
while ($pilha.Count -gt 0) {
    $dir = $pilha.Pop()
    foreach ($sub in [System.IO.Directory]::GetDirectories($dir)) {
        $tipo = (Get-Item -LiteralPath $sub -Force).LinkType
        if ($tipo -eq 'Junction' -or $tipo -eq 'SymbolicLink') { [System.IO.Directory]::Delete($sub) }
        else { $pilha.Push($sub) }
    }
}
Remove-Item -LiteralPath $completo -Recurse -Force
if (Test-Path -LiteralPath $completo) { throw "Não foi possível apagar: $completo" }
$liberado += $liberadoSaida

$mb = [math]::Round($bytes.Length / 1MB, 1)
Write-Host ''
Write-Host "Executável final: $exeFinal ($mb MB, SHA-256 $hashFinal)"
Write-Host ("Espaço liberado no projeto (bin, obj, publicação, tests\saida, caches): {0:N1} MB" -f ($liberado / 1MB))
$idAtual = if ($limpeza.idAtual) { $limpeza.idAtual } else { '(não identificado: extrações preservadas)' }
Write-Host "Extrações em $($limpeza.base): id atual $idAtual; removidas $(@($limpeza.removidas).Count), mantidas $(@($limpeza.mantidas).Count)"
foreach ($r in @($limpeza.removidas)) { Write-Host "  removida: $r" }
Write-Host ("Espaço liberado nas extrações: {0:N1} MB" -f ([int64]$limpeza.bytesLiberados / 1MB))
Write-Host ("Espaço liberado no total: {0:N1} MB" -f (($liberado + [int64]$limpeza.bytesLiberados) / 1MB))
