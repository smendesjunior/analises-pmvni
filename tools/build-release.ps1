<#
  Planeja pelo delta da última publicação (Git e kit) e testa uma vez cada relação.
  -SomentePlano não escreve arquivos. -SomenteTestes não gera nem instala o pacote.
  -SuiteCompleta amplia o plano. -SemGitHub gera só a cópia local.
#>
param([switch]$SemGitHub, [switch]$SemLimpeza, [Alias('TodosOsTestes')][switch]$SuiteCompleta,
      [string]$PastaSaida, [switch]$SomentePlano, [switch]$SomenteTestes)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = New-Object Text.UTF8Encoding $false
$OutputEncoding = [Console]::OutputEncoding
$raiz = Split-Path -Parent $PSScriptRoot
$projeto = Join-Path $raiz 'src\Pmvni.App\Pmvni.App.csproj'
$pastaFinal = if ($PastaSaida) { [IO.Path]::GetFullPath($PastaSaida) } else { Join-Path $raiz 'Aplicativo' }
if ($PastaSaida -and -not ($SemGitHub -or $SomentePlano -or $SomenteTestes)) { throw 'Use -SemGitHub para uma pasta de validação.' }
$publicacao = if ($PastaSaida) { Join-Path $pastaFinal ('.publish-' + [Guid]::NewGuid().ToString('N')) } else { Join-Path $raiz 'artifacts\publicacao' }
$exeFinal = Join-Path $pastaFinal 'Editor de Relatorios PMVNI.exe'
$saida = if ($PastaSaida) { Join-Path $pastaFinal 'verificacao' } else { Join-Path $raiz 'tests\saida' }
$env:PMVNI_DADOS_DIR = Join-Path $saida 'dados'
if (!$env:PMVNI_KIT_RAIZ) {
    $registro = @($env:CODEX_HOME, (Join-Path $env:USERPROFILE '.codex')) | Where-Object { $_ } |
        ForEach-Object { Join-Path $_ 'pmvni-kit.json' } | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
    if (!$registro) { throw 'Configure PMVNI_KIT_RAIZ ou instale o kit.' }
    $env:PMVNI_KIT_RAIZ = (Get-Content -Raw -Encoding UTF8 -LiteralPath $registro | ConvertFrom-Json).kit_root
}
$env:PMVNI_KIT_PLUGINS = Join-Path $env:PMVNI_KIT_RAIZ '01 - PLUGINS\plugins'
$env:PMVNI_KIT_DIR = Join-Path $env:PMVNI_KIT_RAIZ '02 - MODELOS DE DOCUMENTOS\RELATORIO\MODELO HTML (USADO PELOS PLUGINS)'

function Obter-Commit {
    $c = & git -C $raiz rev-parse HEAD
    if ($LASTEXITCODE -ne 0 -or !$c) { throw 'Não foi possível identificar o commit da build.' }
    return $c
}
function Testar-AlteracoesLocais {
    $s = & git -C $raiz status --porcelain --untracked-files=all -- src tests tools web Directory.Build.props Directory.Build.targets Directory.Packages.props global.json NuGet.config EditorRelatoriosPMVNI.sln CHANGELOG.md
    if ($LASTEXITCODE -ne 0) { throw 'Não foi possível conferir as mudanças locais.' }
    return [bool]$s
}
$commitFonte = Obter-Commit
$alteracoesLocais = Testar-AlteracoesLocais
if (!$SemGitHub -and !$SomentePlano -and !$SomenteTestes -and $alteracoesLocais) { throw 'Grave o código em um commit antes de publicar.' }
$opcoes = @()
if ($SuiteCompleta) { $opcoes += '--completa' }
$json = & node (Join-Path $PSScriptRoot 'impacto.mjs') $raiz @opcoes
if ($LASTEXITCODE -ne 0 -or !$json) { throw 'Falha ao calcular o impacto das alterações.' }
$plano = ConvertFrom-Json -InputObject $json
if ($plano.cenarios[0] -ne 'abertura') { throw 'Plano de liberação incompleto.' }
if ($SomentePlano) {
    $plano | Select-Object -Property * -ExcludeProperty hashesKit | ConvertTo-Json -Depth 8
    return
}
New-Item -ItemType Directory -Force -Path $saida | Out-Null
[IO.File]::WriteAllText((Join-Path $saida 'plano.json'), $json)
Write-Host "Base $($plano.base). $($plano.arquivos.Count) caminhos no Git, $($plano.alteradosKit.Count) no kit. Plano em $saida\plano.json"
Write-Host "Pacote: $($plano.cenarios -join ', ')"
if (!$env:PLAYWRIGHT_PATH -and ($plano.node -match '^tests/cad/')) {
    $env:PLAYWRIGHT_PATH = & node -e "try { console.log(require.resolve('playwright',{paths:[process.argv[1]]})) } catch { process.exit(1) }" (Join-Path $raiz 'tests\cad')
    if ($LASTEXITCODE -ne 0) {
        $env:PLAYWRIGHT_PATH = & python -X utf8 -c "import playwright,pathlib; print(pathlib.Path(playwright.__file__).parent/'driver'/'package')"
        if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath $env:PLAYWRIGHT_PATH)) { throw 'Playwright é necessário para testar CAD no navegador.' }
    }
}
$totais = & (Join-Path $PSScriptRoot 'executar-testes.ps1') -Raiz $raiz -Saida $saida -Plano $plano
foreach ($ensaio in $plano.python) {
    Write-Host "Executando $ensaio"
    & python -X utf8 (Join-Path $raiz $ensaio)
    if ($LASTEXITCODE -ne 0) { throw "Ensaio reprovado: $ensaio" }
}
Write-Host "Aprovados: $($totais.DotNet) .NET, $($totais.Node) Node, $($plano.python.Count) roteiros Python. Ignorados: $($totais.Ignorados)."
if ($SomenteTestes) { return }
$nucleos = [Environment]::ProcessorCount

function Tamanho([string]$caminho) {
    if (-not (Test-Path -LiteralPath $caminho)) { return 0 }
    $soma = (Get-ChildItem -LiteralPath $caminho -Recurse -Force -File -ErrorAction SilentlyContinue | Measure-Object Length -Sum).Sum
    if ($null -eq $soma) { return 0 } else { return [int64]$soma }
}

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
function Testar-Executavel([string]$caminho) {
    $fluxo = [IO.File]::OpenRead($caminho)
    try { return ($fluxo.Length -ge 1MB -and $fluxo.ReadByte() -eq 0x4D -and $fluxo.ReadByte() -eq 0x5A) }
    finally { $fluxo.Dispose() }
}
$tamanhoExe = (Get-Item -LiteralPath $exePublicado).Length
if (!(Testar-Executavel $exePublicado)) { throw "Executável publicado inválido: $exePublicado" }
$hashFinal = (Get-FileHash -LiteralPath $exePublicado -Algorithm SHA256).Hash

# 4. Autoteste do .exe publicado (o mesmo arquivo que vai para Aplicativo\, conferido por hash no passo 5): abre o .exe com
#    --autoteste por script externo aberto com explorer.exe, com extração nova e sem elevação.
$jsonAuto = Join-Path $saida 'autoteste.json'
$logAuto = Join-Path $saida 'autoteste-log.txt'
foreach ($f in $jsonAuto, $logAuto) { if (Test-Path -LiteralPath $f) { Remove-Item -LiteralPath $f -Force } }
# O processo aberto pelo Explorer não herda o ambiente de testes desta sessão.
[IO.File]::WriteAllText((Join-Path $saida 'autoteste-kit.txt'), [IO.Path]::GetFullPath($env:PMVNI_KIT_RAIZ))
[IO.File]::WriteAllText((Join-Path $saida 'autoteste-cenarios.txt'), ($plano.cenarios -join ','))
[IO.File]::WriteAllText((Join-Path $saida 'autoteste-janelas.txt'), ($plano.janelas -join ','))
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
Start-Process -WindowStyle Hidden -FilePath 'explorer.exe' -ArgumentList ('"' + $lancador + '"')
# O autoteste.ps1 ainda pode estar gravando o log: leitura presa conta como "ainda não terminou".
function AutotesteTerminou {
    if (-not (Test-Path -LiteralPath $logAuto)) { return $false }
    try { return [bool](Select-String -LiteralPath $logAuto -Pattern '^FIM' -Quiet -ErrorAction Stop) } catch { return $false }
}
$limite = (Get-Date).AddMinutes(5 + 4 * $plano.janelas.Count)
while ((Get-Date) -lt $limite) {
    if (AutotesteTerminou) { break }
    Start-Sleep -Milliseconds 500
}
if (-not (AutotesteTerminou)) { throw "O autoteste excedeu o tempo previsto. Consulte $logAuto." }
if (-not (Test-Path -LiteralPath $jsonAuto)) { throw "O autoteste não gravou ${jsonAuto}: o executável não abriu." }
$r = Get-Content -LiteralPath $jsonAuto -Raw -Encoding UTF8 | ConvertFrom-Json
$versao = ([xml][IO.File]::ReadAllText((Join-Path $raiz 'Directory.Build.props'))).Project.PropertyGroup.Version
if ($r.ok -isnot [bool] -or !$r.ok -or $r.elevado -isnot [bool] -or $r.elevado -or !$r.webview2 -or
    $r.versao -ne $versao -or $r.compilacao -ne $compilacao -or
    ($r.cenarios -join ',') -cne ($plano.cenarios -join ',') -or
    !(Select-String -LiteralPath $logAuto -Pattern '^FIM codigo=0$' -Quiet)) {
    throw "O pacote falhou ou não executou o plano integral. $($r.erro) Consulte $logAuto e $jsonAuto."
}
foreach ($janela in $plano.janelas) {
    if (!(Select-String -LiteralPath $logAuto -SimpleMatch "OK $janela encerrada" -Quiet)) { throw "Janela sem comprovação de encerramento: $janela" }
}
Write-Host "Abertura a frio e cenários aprovados em $($r.versao) ($compilacao)."
if ((Obter-Commit) -ne $commitFonte -or (!$alteracoesLocais -and (Testar-AlteracoesLocais))) {
    throw 'O código mudou durante a validação. O executável anterior foi preservado.'
}
& node (Join-Path $PSScriptRoot 'impacto.mjs') $raiz --conferir-kit (Join-Path $saida 'plano.json')
if ($LASTEXITCODE -ne 0) {
    throw 'O kit mudou durante a validação. O executável anterior foi preservado.'
}

# 5. Só agora Aplicativo\ muda: copia com nome temporário, confere (hash e MZ) e troca; os executáveis antigos saem por último
New-Item -ItemType Directory -Force -Path $pastaFinal | Out-Null
$exeTemp = Join-Path $pastaFinal 'novo.exe.tmp'
Copy-Item -LiteralPath $exePublicado -Destination $exeTemp -Force
if ((Get-Item -LiteralPath $exeTemp).Length -ne $tamanhoExe -or !(Testar-Executavel $exeTemp) -or (Get-FileHash -LiteralPath $exeTemp -Algorithm SHA256).Hash -ne $hashFinal) {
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
$validacao = [ordered]@{
    Compilacao = $compilacao; Sha256 = $hashFinal; Commit = $commitFonte; AlteracoesLocais = $alteracoesLocais
    Testes = $totais.DotNet + $totais.Node + $plano.python.Count; Contagem = $totais; Python = $plano.python
    SelecaoTestes = if ($plano.completa) { 'completa' } else { "alterados desde $($plano.base)" }
    Autoteste = $true; Cenarios = $r.cenarios; Janelas = $plano.janelas; HashesKit = $plano.hashesKit
    DotNet = $plano.dotnet; Node = $plano.node; Typecheck = $plano.typecheck; Bundles = $plano.bundles
}
$validacao | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $pastaFinal 'build-validada.json') -Encoding UTF8

# 5a. GitHub (smendesjunior/analises-pmvni): Release com o .exe e o manifesto, para a atualização automática dos outros PCs.
#     Uma falha aqui não desfaz o build: o .exe novo já está em Aplicativo\ e a publicação pode ser refeita com tools\publicar-github.ps1.
#     -SemGitHub pula a publicação (por exemplo, sem internet).
if ($SemGitHub) { Write-Host 'Publicação no GitHub pulada (-SemGitHub).' }
else {
    try { & (Join-Path $PSScriptRoot 'publicar-github.ps1') -Exe $exeFinal -Compilacao $compilacao }
    catch { throw "O .exe novo está em Aplicativo\, mas a publicação no GitHub ficou pendente: $($_.Exception.Message)" }
}

if ($SemLimpeza -or $PastaSaida) {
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
$alvos += Join-Path $raiz 'tests\cad\nativo\bin'
$alvos += Join-Path $raiz 'tests\cad\nativo\obj'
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
Start-Process -WindowStyle Hidden -FilePath 'explorer.exe' -ArgumentList ('"' + (Join-Path $PSScriptRoot 'limpar-extracoes.cmd') + '"')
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

$mb = [math]::Round($tamanhoExe / 1MB, 1)
Write-Host ''
Write-Host "Executável final: $exeFinal ($mb MB, SHA-256 $hashFinal)"
Write-Host ("Espaço liberado no projeto (bin, obj, publicação, tests\saida, caches): {0:N1} MB" -f ($liberado / 1MB))
$idAtual = if ($limpeza.idAtual) { $limpeza.idAtual } else { '(não identificado: extrações preservadas)' }
Write-Host "Extrações em $($limpeza.base): id atual $idAtual; removidas $(@($limpeza.removidas).Count), mantidas $(@($limpeza.mantidas).Count)"
foreach ($r in @($limpeza.removidas)) { Write-Host "  removida: $r" }
Write-Host ("Espaço liberado nas extrações: {0:N1} MB" -f ([int64]$limpeza.bytesLiberados / 1MB))
Write-Host ("Espaço liberado no total: {0:N1} MB" -f (($liberado + [int64]$limpeza.bytesLiberados) / 1MB))
