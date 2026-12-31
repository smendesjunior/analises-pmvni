# Executa somente o plano de impacto. Um erro interrompe a entrega sem repetir testes.
param(
    [Parameter(Mandatory)] [string]$Raiz,
    [Parameter(Mandatory)] [string]$Saida,
    [Parameter(Mandatory)] [psobject]$Plano
)
$ErrorActionPreference = 'Stop'
$Raiz = [IO.Path]::GetFullPath($Raiz)
$pastaTestes = [IO.Path]::GetFullPath((Join-Path $Raiz 'tests')) + '\'
# Cada tentativa precisa gerar seus próprios relatórios, mesmo com -SemLimpeza.
$resultados = Join-Path ([IO.Path]::GetFullPath($Saida)) ('resultados\' + [guid]::NewGuid().ToString('N'))
$contagem = [pscustomobject]@{ DotNet = 0; Node = 0; Ignorados = 0 }

function Obter-ArquivoTeste([string]$relativo, [string]$padrao) {
    $arquivo = [IO.Path]::GetFullPath((Join-Path $Raiz $relativo))
    if (!$arquivo.StartsWith($pastaTestes, [StringComparison]::OrdinalIgnoreCase) -or
        $arquivo -notmatch $padrao -or !(Test-Path -LiteralPath $arquivo -PathType Leaf)) {
        throw "Arquivo de teste ausente ou inválido: $relativo"
    }
    return $arquivo
}

function Testar-ProjetoDotNet($item) {
    $projeto = Obter-ArquivoTeste $item.projeto '\.csproj$'
    $nome = [IO.Path]::GetFileNameWithoutExtension($projeto)
    $trx = Join-Path $resultados "$nome.trx"
    $filtro = @()
    if ($item.classes.Count) {
        $termos = foreach ($classe in $item.classes) {
            if ($classe -notmatch '^[\p{L}_]\w*$') { throw "Nome de classe inválido em $nome ($classe)." }
            "FullyQualifiedName~.$classe."
        }
        $filtro = @('--filter', ($termos -join '|'))
    }
    if (!$item.classes.Count -and $nome -eq 'Pmvni.Imoveis.Testes') {
        # A base real é descoberta automaticamente se existir no OneDrive.
        $filtro = @('--filter', 'FullyQualifiedName!~BaseRealTestes&FullyQualifiedName!~AuditoriaVisorTestes')
    }
    Write-Host "Testando $nome (Release/x64)..."
    & dotnet test $projeto -c Release '-p:Platform=x64' --nologo @filtro --logger "trx;LogFileName=$nome.trx" --results-directory $resultados |
        ForEach-Object { Write-Host $_ }
    if ($LASTEXITCODE -ne 0) { throw "$nome falhou (código $LASTEXITCODE). Consulte $resultados." }
    [xml]$registro = [IO.File]::ReadAllText($trx)
    $resumo = $registro.TestRun.ResultSummary
    $c = $resumo.Counters
    $aprovados = [int]$c.passed
    # Alguns adaptadores TRX deixam notExecuted em zero mesmo com casos NotExecuted.
    $ignorados = [int]$c.total - $aprovados
    $casos = @($registro.TestRun.Results.UnitTestResult)
    if ($resumo.outcome -ne 'Completed' -or $aprovados -le 0 -or [int]$c.executed -ne $aprovados -or
        $c.failed -ne '0' -or $casos.Count -ne [int]$c.total -or
        @($casos | Where-Object { $_.outcome -eq 'Passed' }).Count -ne $aprovados -or
        @($casos | Where-Object { $_.outcome -notin 'Passed','NotExecuted' }).Count) {
        throw "TRX incompleto, sem testes executados ou com falhas: $trx"
    }
    # O VSTest pode retornar 0 mesmo quando parte do filtro não encontra nenhum teste.
    Confirmar-ClassesExecutadas $registro $item.classes $nome
    $contagem.DotNet += $aprovados
    $contagem.Ignorados += $ignorados
}

function Confirmar-ClassesExecutadas([xml]$registro, $obrigatorias, [string]$nome) {
    $porId = @{}
    foreach ($teste in $registro.TestRun.TestDefinitions.UnitTest) {
        $porId[[string]$teste.id] = ($teste.TestMethod.className -split '\.')[-1]
    }
    $aprovadas = @{}
    foreach ($caso in $registro.TestRun.Results.UnitTestResult) {
        if ($caso.outcome -eq 'Passed' -and $porId.ContainsKey([string]$caso.testId)) {
            $aprovadas[$porId[[string]$caso.testId]] = $true
        }
    }
    foreach ($classe in $obrigatorias) {
        if (!$aprovadas.ContainsKey($classe)) { throw "$nome sem teste aprovado na classe selecionada $classe." }
    }
}

function Testar-ArquivosNode {
    $arquivos = @($Plano.node | Sort-Object -Unique)
    foreach ($arquivo in $arquivos) {
        $null = Obter-ArquivoTeste $arquivo '(?:\.test\.[cm]?js|\\Pmvni\.Imoveis\.Testes\\visor-geometria\.cjs)$'
    }
    $log = Join-Path $resultados 'node.log'
    $xml = Join-Path $resultados 'node.xml'
    Write-Host "Testando $($arquivos.Count) arquivo(s) Node. Log em $log"
    & node --test --test-concurrency=1 --test-reporter=spec "--test-reporter-destination=$log" --test-reporter=junit "--test-reporter-destination=$xml" @arquivos |
        ForEach-Object { Write-Host $_ }
    if ($LASTEXITCODE -ne 0) { throw "Testes Node falharam (código $LASTEXITCODE). Consulte $log." }
    [xml]$registro = [IO.File]::ReadAllText($xml)
    if ($registro.SelectSingleNode('//failure|//error')) { throw "O relatório Node registrou falhas: $log" }
    foreach ($caso in $registro.SelectNodes('//testcase')) {
        # O Node trata um arquivo sem testes como um único sucesso com o caminho como nome.
        $origem = $caso.GetAttribute('file')
        $nome = $caso.GetAttribute('name').Replace('/', '\')
        # Em testes legítimos, a origem pode ser o módulo auxiliar que registrou o caso.
        if ($nome -match '\.[cm]?js$' -and ($origem -eq $nome -or $origem.EndsWith(('\' + $nome), [StringComparison]::OrdinalIgnoreCase))) {
            throw "Nenhum teste Node registrado para $origem. Consulte $log."
        }
        if ($caso.SelectSingleNode('skipped')) { $contagem.Ignorados++ }
        else { $contagem.Node++ }
    }
    if (!$contagem.Node) { throw "Nenhum teste Node executado. Consulte $log." }
}

# A validação nunca regenera o resultado esperado nem usa chaves de IA da sessão.
$ambiente = @{}
Push-Location -LiteralPath $Raiz
try {
    $limpar = @(
        'PMVNI_ATUALIZAR_GOLDEN', 'PMVNI_REGERAR_FIXTURES',
        'PMVNI_TESTE_SQLINK', 'PMVNI_TESTE_ALVARAS', 'PMVNI_PLANILHA_REAL',
        'PMVNI_MAPA_SAIDA', 'PMVNI_VISOR_SAIDA', 'PMVNI_AUDITORIA_VISOR', 'PMVNI_RELATORIO_SAIDA', 'PMVNI_TESTES_GUARDAR_PDF',
        'OPENAI_API_KEY', 'ANTHROPIC_API_KEY', 'GEMINI_API_KEY', 'GOOGLE_API_KEY'
    )
    $desativar = @('DOTNET_CLI_TELEMETRY_OPTOUT', 'DOTNET_NOLOGO', 'DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE')
    foreach ($variavel in $limpar + $desativar) {
        $ambiente[$variavel] = [Environment]::GetEnvironmentVariable($variavel)
        # No PowerShell 7.5+, $null pode virar texto vazio. Os testes opcionais distinguem
        # um caminho definido de uma variável ausente.
        [Environment]::SetEnvironmentVariable($variavel, [NullString]::Value)
        if ($variavel -in $desativar) { [Environment]::SetEnvironmentVariable($variavel, '1') }
    }
    if ($Plano.bundles.Count) {
        Push-Location -LiteralPath (Join-Path $Raiz 'web\paginador')
        try {
            & node build.mjs --conferir $Plano.bundles | ForEach-Object { Write-Host $_ }
            if ($LASTEXITCODE -ne 0) { throw 'JavaScript embutido diferente da fonte. Refaça o bundle.' }
        } finally { Pop-Location }
    }
    if ($Plano.typecheck) {
        Write-Host 'Conferindo tipos do paginador...'
        Push-Location -LiteralPath (Join-Path $Raiz 'web\paginador')
        try {
            & node .\node_modules\typescript\bin\tsc --noEmit | ForEach-Object { Write-Host $_ }
            if ($LASTEXITCODE -ne 0) { throw "O paginador não passou no typecheck (código $LASTEXITCODE)." }
        } finally { Pop-Location }
    }
    if ($Plano.node.Count -or $Plano.dotnet.Count) {
        [IO.Directory]::CreateDirectory($resultados) | Out-Null
        Write-Host "Resultados dos testes em $resultados"
    }
    if ($Plano.node.Count) { Testar-ArquivosNode }
    foreach ($item in $Plano.dotnet) { Testar-ProjetoDotNet $item }
} finally {
    foreach ($variavel in $ambiente.Keys) {
        if ($null -eq $ambiente[$variavel]) { [Environment]::SetEnvironmentVariable($variavel, [NullString]::Value) }
        else { [Environment]::SetEnvironmentVariable($variavel, $ambiente[$variavel]) }
    }
    Pop-Location
}
return $contagem
