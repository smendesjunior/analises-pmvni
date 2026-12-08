param([switch]$SomentePlugin, [switch]$Claude, [switch]$Automatico, [Parameter(Mandatory)][string]$KitLocal, [string]$Modulo, [string]$Eventos, [string]$PastaPmvni = (Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'PMVNI'))
$ErrorActionPreference = 'Stop'
# -Automatico (30/11/2026): a verificação que o Editor faz sozinho ao abrir, sem janela. Não faz perguntas e nunca publica o espelho
# do kit mestre no servidor (a publicação continua manual ou pela tarefa do espelho).
$extras = if ($Automatico) { @('--nao-interativo', '--sem-espelho') } else { @() }
# Codigos de saida (a mesma tabela do instalador do kit, 29/11/2026): 0 concluido, 1 falha, 2 uso incorreto, 3 cancelado,
# 4 adiado (analise em curso), 10 concluido com pendencias, 41 sem fonte, 42 pacote invalido.
$COD = @{ OK = 0; FALHA = 1; ADIADO = 4; PENDENCIAS = 10; SEM_FONTE = 41; PACOTE_INVALIDO = 42 }

# Um caminho de rede fora do alcance pode prender o Test-Path por muito tempo: a conferencia tem prazo (e, sem resposta, conta como ausente).
function Test-CaminhoComPrazo([string]$caminho, [int]$segundos = 15) {
    $ps = [PowerShell]::Create().AddScript('param($c) [IO.File]::Exists($c)').AddArgument($caminho)
    $espera = $ps.BeginInvoke()
    if (-not $espera.AsyncWaitHandle.WaitOne([TimeSpan]::FromSeconds($segundos))) { return $false }
    try { return [bool]($ps.EndInvoke($espera) | Select-Object -First 1) } finally { $ps.Dispose() }
}

$instalador = Join-Path $KitLocal 'INSTALAR_KIT_PMVNI.cmd'
# Fora do PC do kit mestre, vale o instalador publicado na fonte (ele conhece a versao nova); sem a fonte, nada e feito.
$cfgPath = Join-Path $PastaPmvni 'instalacao.json'
if (!(Test-Path -LiteralPath $cfgPath -PathType Leaf) -and $Automatico) { $extras += @('--kit-local', $KitLocal) }
if (Test-Path -LiteralPath $cfgPath -PathType Leaf) {
    $cfg = [IO.File]::ReadAllText($cfgPath) | ConvertFrom-Json
    if ($cfg.modo_kit -notin @('local', 'espelho') -and $cfg.fonte) {
        $publicado = Join-Path $cfg.fonte 'INSTALAR_KIT_PMVNI.cmd'
        if (-not (Test-CaminhoComPrazo $publicado)) { exit $COD.SEM_FONTE }
        $instalador = $publicado
    }
}
if (-not (Test-CaminhoComPrazo $instalador)) { exit $COD.SEM_FONTE }
# 2026-12-06: -Eventos (o andamento para o cartão do Editor) e -Modulo (modelos, poppler ou pdf) só valem com o instalador que os conhece;
# o instalador antigo ainda publicado na fonte recebe a chamada de antes (sem eventos; o módulo avulso vira a atualização completa).
$novo = [bool](Select-String -LiteralPath $instalador -SimpleMatch "'eventos'" -Quiet -ErrorAction SilentlyContinue)
$evt = if ($Eventos -and $novo) { @('--eventos', $Eventos) } else { @() }
if ($Modulo -and $novo) {
    & $instalador $Modulo --sem-pausa --pasta-local $PastaPmvni @evt
    exit $LASTEXITCODE
}
if ($SomentePlugin) {
    # -Claude: o analise-claude no Claude Code (modo plugins-claude); sem ele, o analise-chatgpt no Codex.
    $modoPlugin = if ($Claude) { 'plugins-claude' } else { 'plugins-chatgpt' }
    & $instalador $modoPlugin --sem-pausa --pasta-local $PastaPmvni @evt
    exit $LASTEXITCODE
}
$arquivoEstado = Join-Path $PastaPmvni 'estado.json'
# O instalador antigo pode copiar seu sucessor enquanto ainda executa a versao anterior.
# Nesse caso a segunda passagem usa o novo instalador dentro do mesmo clique.
for ($passagem = 0; $passagem -lt 2; $passagem++) {
    $assinaturaInicial = (Get-FileHash -LiteralPath $instalador -Algorithm SHA256).Hash
    $inicio = [DateTime]::UtcNow
    [string[]]$janela = if (-not $Automatico -and -not $Modulo -and
        (Select-String -LiteralPath $instalador -SimpleMatch 'function Deve-AbrirJanelaAtualizacao' -Quiet)) { @('--janela') } else { @() }
    & $instalador atualizar --sem-pausa --pasta-local $PastaPmvni @extras @evt @janela
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    if (!(Test-Path -LiteralPath $arquivoEstado -PathType Leaf) -or
        [IO.File]::GetLastWriteTimeUtc($arquivoEstado) -lt $inicio) { exit $COD.FALHA }
    $resultadoKit = [IO.File]::ReadAllText($arquivoEstado) | ConvertFrom-Json
    if ($resultadoKit.modo -ne 'atualizar') { exit $COD.FALHA }
    if ($resultadoKit.situacao -notin @('CONCLUIDO', 'CONCLUIDO_COM_PENDENCIAS') -or
        $assinaturaInicial -eq (Get-FileHash -LiteralPath $instalador -Algorithm SHA256).Hash) { break }
    if ($passagem -eq 1) { exit $COD.FALHA }
}
switch ($resultadoKit.situacao) {
    'ADIADO' { exit $COD.ADIADO }
    'SEM_FONTE' { exit $COD.SEM_FONTE }
    'CONCLUIDO_COM_PENDENCIAS' { exit $COD.PENDENCIAS }
    'CONCLUIDO' { exit $COD.OK }
    default { exit $COD.FALHA }
}
