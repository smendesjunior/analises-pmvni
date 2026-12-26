<#
  Autoteste do executável único, FORA do pacote do Claude (aberto pelo autoteste.cmd via explorer.exe).
  Usa uma pasta de extração exclusiva para uma abertura a frio com --autoteste.
  Grava autoteste.json e autoteste-log.txt em tests\saida ou na pasta de resultados informada.
  Dados do app em tests\saida\dados (PMVNI_DADOS_DIR), para não deixar nada em %LOCALAPPDATA%.
#>
param([string]$Executavel, [string]$PastaResultados)
$ErrorActionPreference = 'Stop'
$raiz = Split-Path -Parent $PSScriptRoot
$exe = if ($Executavel) { $Executavel } else { Join-Path $raiz 'Aplicativo\Editor de Relatorios PMVNI.exe' }
$saida = if ($PastaResultados) { $PastaResultados } else { Join-Path $raiz 'tests\saida' }
New-Item -ItemType Directory -Force -Path $saida | Out-Null
# O build-release grava em tests\saida\autoteste-alvo.txt o .exe a testar (explorer.exe não repassa argumentos); sem o arquivo, usa Aplicativo\.
$alvo = Join-Path $saida 'autoteste-alvo.txt'
if (!$Executavel -and (Test-Path -LiteralPath $alvo)) { $exe = (Get-Content -LiteralPath $alvo -Raw -Encoding UTF8).Trim() }
$env:PMVNI_DADOS_DIR = Join-Path $saida 'dados'
$kitAutoteste = Join-Path $saida 'autoteste-kit.txt'
if (Test-Path -LiteralPath $kitAutoteste -PathType Leaf) {
    $env:PMVNI_KIT_RAIZ = [IO.File]::ReadAllText($kitAutoteste).Trim()
    $env:PMVNI_KIT_PLUGINS = Join-Path $env:PMVNI_KIT_RAIZ '01 - PLUGINS\plugins'
    $env:PMVNI_KIT_DIR = Join-Path $env:PMVNI_KIT_RAIZ '02 - MODELOS DE DOCUMENTOS\RELATORIO\MODELO HTML (USADO PELOS PLUGINS)'
}
$env:PMVNI_SEM_ATUALIZACAO = '1'
$env:OneDriveConsumer = Join-Path $saida 'OneDrive-autoteste'
$env:OneDrive = $env:OneDriveConsumer
$log = Join-Path $saida 'autoteste-log.txt'
# O build-release lê este log enquanto ele é gravado: cada linha é acrescentada com novas tentativas (arquivo preso por instantes).
function Registrar([Parameter(ValueFromPipeline = $true)][string]$linha) {
  process {
    for ($i = 0; $i -lt 50; $i++) {
      try { [System.IO.File]::AppendAllText($log, $linha + [Environment]::NewLine, (New-Object System.Text.UTF8Encoding($false))); return }
      catch [System.IO.IOException] { Start-Sleep -Milliseconds 100 }
    }
    throw "Não consegui gravar no log: $log"
  }
}
# Extração exclusiva: não remove a extração do editor em uso.
$netTemp = Join-Path ([IO.Path]::GetTempPath()) ('pmvni-at-' + [Guid]::NewGuid().ToString('N').Substring(0,12))
$env:DOTNET_BUNDLE_EXTRACT_BASE_DIR = $netTemp
"TEMP=$env:TEMP" | Set-Content $log -Encoding utf8
$json = Join-Path $saida 'autoteste.json'
if (Test-Path -LiteralPath $json) { Remove-Item -LiteralPath $json -Force }
$cenarios = Join-Path $saida 'autoteste-cenarios.txt'
$env:PMVNI_CENARIOS = if (Test-Path -LiteralPath $cenarios) { [IO.File]::ReadAllText($cenarios).Trim() } else { 'abertura' }
$janelas = Join-Path $saida 'autoteste-janelas.txt'
$env:PMVNI_SEM_ATUALIZACAO = '1'
$codigo = -1
function Iniciar-Cenario([string]$opcao, [string]$destino) {
  $processo = Start-Process -WindowStyle Hidden -FilePath $exe -ArgumentList $opcao, ('"' + $destino + '"') -PassThru
  try {
    if (!$processo.WaitForExit(240000)) {
      # Somente o processo de teste que acabamos de criar, nunca uma sessão de trabalho.
      if (!$processo.HasExited) { $processo.Kill(); [void]$processo.WaitForExit(10000) }
      throw "O executável não terminou o cenário $opcao em 4 min."
    }
    if ($processo.ExitCode -ne 0) { throw "Código $($processo.ExitCode) em $opcao." }
  } finally { $processo.Dispose() }
}
$sw = [Diagnostics.Stopwatch]::StartNew()
# Sem o FIM no log, o build-release esperaria os 5 min inteiros: uma falha ao abrir o .exe vai para o log e segue até o FIM.
try {
  Iniciar-Cenario '--autoteste' $json
  "abertura a frio: $([math]::Round($sw.Elapsed.TotalSeconds,2)) s" | Registrar
  if (Test-Path -LiteralPath $janelas) {
    foreach ($nome in ([IO.File]::ReadAllText($janelas).Trim() -split ',')) {
      if (!$nome) { continue }
      if ($nome -notin 'janela-relatorio', 'aprovacao', 'acompanhamento', 'leis', 'editar-processo', 'progresso', 'anexos', 'aprendizado') { throw "Janela desconhecida: $nome" }
      $pasta = Join-Path $saida ($nome + '-' + [Guid]::NewGuid().ToString('N'))
      [IO.Directory]::CreateDirectory($pasta) | Out-Null
      $env:PMVNI_DADOS_DIR = Join-Path $pasta 'perfil'
      $env:PMVNI_CAPTURA_APENAS = $nome
      $env:PMVNI_CAPTURA_PLANILHA = $null
      if ($nome -eq 'janela-relatorio') {
        $env:PMVNI_CAPTURA_DADOS = Join-Path $raiz 'tests\corpus\longo.json'
        Copy-Item -LiteralPath (Join-Path $raiz 'tests\corpus\comparativo\arquitetura.pdf') -Destination (Join-Path $pasta 'prancha-ficticia.pdf')
        $provas = 'controles.ok','janela-ia.ok','janela-relatorio.ok'
      } elseif ($nome -eq 'aprendizado') {
        $env:PMVNI_CAPTURA_DADOS = $null
        $provas = 'aprendizado.ok','ensinar.png','revisar.png','indicadores.png','monitor-resumo.png','monitor-etapas.png'
      } elseif ($nome -eq 'anexos') {
        $env:PMVNI_CAPTURA_DADOS = $null
        $provas = 'anexos.ok'
      } elseif ($nome -eq 'progresso') {
        $env:PMVNI_CAPTURA_DADOS = $null
        $provas = 'progresso.ok'
      } elseif ($nome -eq 'leis') {
        $env:PMVNI_CAPTURA_DADOS = $null
        [IO.Directory]::CreateDirectory((Join-Path $env:PMVNI_DADOS_DIR 'legislacao')) | Out-Null
        Copy-Item -LiteralPath (Join-Path $raiz 'tests\corpus\legislacao\MUNICIPAL\LEI 9.999-2099 - FICTICIA.pdf') -Destination (Join-Path $pasta 'lei-municipal-ficticia.pdf')
        Copy-Item -LiteralPath (Join-Path $raiz 'tests\corpus\legislacao\FEDERAL\LEI 99.999-2099 - FICTICIA.pdf') -Destination (Join-Path $pasta 'lei-federal-ficticia.pdf')
        $provas = 'leis.ok'
      } elseif ($nome -in 'acompanhamento', 'editar-processo') {
        $env:PMVNI_CAPTURA_DADOS = $null
        $env:PMVNI_CAPTURA_PLANILHA = Join-Path $raiz 'tests\Pmvni.Acompanhamento.Testes\Amostras\acompanhamento-ficticio.xlsx'
        $provas = if ($nome -eq 'editar-processo') { 'editar-processo.ok' } else { 'acompanhamento.ok','fila-planilha.ok' }
      } else {
        $env:PMVNI_CAPTURA_DADOS = $null
        $provas = 'aprovacao.ok'
      }
      "Início $nome em $pasta" | Registrar
      $tempAnterior = $env:TEMP
      $tmpAnterior = $env:TMP
      try {
        if ($nome -eq 'anexos') {
          $env:TEMP = Join-Path $pasta 'temporarios'
          $env:TMP = $env:TEMP
          [IO.Directory]::CreateDirectory($env:TEMP) | Out-Null
        }
        Iniciar-Cenario '--captura' $pasta
      } finally {
        $env:TEMP = $tempAnterior
        $env:TMP = $tmpAnterior
      }
      $falha = Join-Path $pasta 'falha.txt'
      if (Test-Path -LiteralPath $falha) { throw [IO.File]::ReadAllText($falha) }
      foreach ($prova in $provas) {
        if (!(Test-Path -LiteralPath (Join-Path $pasta $prova) -PathType Leaf)) { throw "Ausente: $prova" }
      }
      "OK $nome encerrada" | Registrar
    }
  }
  $codigo = 0
} catch { "Falha no executável: $($_.Exception.Message)" | Registrar }
"--- conteúdo de $netTemp ---" | Registrar
if (Test-Path $netTemp) {
  Get-ChildItem -LiteralPath $netTemp -Directory | ForEach-Object {
    $tam = (Get-ChildItem -LiteralPath $_.FullName -Recurse -File -Force | Measure-Object Length -Sum).Sum
    "$($_.Name)  $([math]::Round($tam/1MB,1)) MB" | Registrar
    Get-ChildItem -LiteralPath $_.FullName -Directory | ForEach-Object { "   $($_.Name)" | Registrar }
  }
}
# A extração exclusiva deste autoteste (até ~240 MB) não fica em %TEMP%: só o caminho criado aqui, com o prefixo conferido.
if ((Split-Path -Leaf $netTemp) -like 'pmvni-at-*' -and (Test-Path -LiteralPath $netTemp)) {
  Remove-Item -LiteralPath $netTemp -Recurse -Force -ErrorAction SilentlyContinue
  if (Test-Path -LiteralPath $netTemp) { "extração não apagada: $netTemp" | Registrar }
}
"FIM codigo=$codigo" | Registrar
exit $codigo
