<#
  Publica uma compilação do editor no GitHub (smendesjunior/analises-pmvni), para a atualização automática dos outros PCs
  (Ajustes › Sobre e suporte › Atualizações; Atualizador.cs). No padrão do tools\publicar-github.ps1 do WinStatusBar.
  Chamado pelo build-release.ps1 depois de o .exe estar conferido em Aplicativo\. Pode ser rodado à mão:
    powershell -NoProfile -ExecutionPolicy Bypass -File tools\publicar-github.ps1 -Exe "Aplicativo\Editor de Relatorios PMVNI.exe" -Compilacao 20261116021306
  Passos: busca de segredos nas linhas que ainda não estão no GitHub -> etiqueta build-<compilação> no commit atual -> envio da etiqueta
  -> Release como rascunho -> envio do .exe e do manifesto -> publicada como a mais recente -> conferência pelo link fixo.
  Os PCs nunca veem uma Release pela metade. Não envia ramos (só a etiqueta e o código até ela).
#>
param(
    [Parameter(Mandatory)][string]$Exe,
    [Parameter(Mandatory)][string]$Compilacao
)
$ErrorActionPreference = 'Stop'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
# A saída do git (assuntos dos commits, com acentos) vem em UTF-8: sem isto, o PowerShell 5.1 a lê no código de página do console
# e as notas da Release saem estragadas.
[Console]::OutputEncoding = New-Object Text.UTF8Encoding $false
$OutputEncoding = [Console]::OutputEncoding
$raiz = Split-Path -Parent $PSScriptRoot
$repo = 'smendesjunior/analises-pmvni'
$nomeExe = 'EditorRelatoriosPMVNI.exe'
$nomeManifesto = 'EditorRelatoriosPMVNI-update.json'
$tag = "build-$Compilacao"
$linkFixo = "https://github.com/$repo/releases/latest/download/$nomeManifesto"

if ($Compilacao -notmatch '^\d{14}$') { throw "Compilação inválida: $Compilacao" }
if (-not (Test-Path -LiteralPath $Exe)) { throw "Executável não encontrado: $Exe" }
# Não publica executável avulso, antigo ou alterado depois dos testes/autotestes.
$comprovante = Join-Path (Split-Path -Parent ([IO.Path]::GetFullPath($Exe))) 'build-validada.json'
if (-not (Test-Path -LiteralPath $comprovante)) { throw 'Sem build-validada.json: execute tools\build-release.ps1 -SemGitHub antes de publicar.' }
$v = Get-Content -LiteralPath $comprovante -Raw -Encoding UTF8 | ConvertFrom-Json
$commitAtual = & git -C $raiz rev-parse HEAD
if ($v.AlteracoesLocais -eq $true) { throw 'A build de validação inclui alterações locais. Grave o código em um commit e refaça a build de publicação.' }
if ($LASTEXITCODE -ne 0 -or -not $v.Commit -or $v.Commit -ne $commitAtual) { throw 'O commit atual difere da build validada. Refaça a build antes de publicar.' }
$alteracoes = & git -C $raiz status --porcelain --untracked-files=no
if ($LASTEXITCODE -ne 0 -or $alteracoes) { throw 'Há alterações sem commit. Grave o commit e refaça a build antes de publicar.' }
if ($v.Compilacao -ne $Compilacao -or $v.Autoteste -ne $true -or $null -eq $v.Testes -or
    # Zero testes só quando a build escolheu os testes pelo que mudou e nada testável mudou (o autoteste vale).
    ([int]$v.Testes -le 0 -and "$($v.SelecaoTestes)" -notlike 'alterados desde build-*') -or
    $v.Sha256 -ne (Get-FileHash -LiteralPath $Exe -Algorithm SHA256).Hash) {
    throw 'O executável/compilação não corresponde à build validada. Nada foi publicado.'
}
$gh = (Get-Command gh -ErrorAction SilentlyContinue).Source
if (-not $gh) { $gh = @("$env:ProgramFiles\GitHub CLI\gh.exe", "$env:LOCALAPPDATA\Programs\GitHub CLI\gh.exe") | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1 }
if (-not $gh) { throw 'GitHub CLI (gh) não encontrado.' }

function Nativo([string]$programa, [string[]]$argumentos, [string]$o_que) {
    $antes = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    $saida = & $programa @argumentos 2>&1
    $codigo = $LASTEXITCODE; $ErrorActionPreference = $antes
    if ($codigo -ne 0) { throw "$o_que falhou (código $codigo): $($saida -join ' ')" }
    return $saida
}

function Confirmar-EtiquetaEditor([string[]]$Linhas, [string]$Nome, [string]$Commit) {
    if (!$Linhas.Count) { return $false }
    $alvos = @{}
    foreach ($linha in $Linhas) {
        $o, $ref = $linha -split '\s+', 2
        $alvos[$ref] = $o
    }
    $destino = $alvos["refs/tags/$Nome^{}"]
    if (!$destino) { $destino = $alvos["refs/tags/$Nome"] }
    if ($destino -ne $Commit) { throw "A etiqueta $Nome aponta para outra revisão. Nada foi alterado." }
    return $true
}

function New-ManifestoEditor {
    param([string]$Executavel, [string]$Esperado, [string]$Versao, [string]$Build, [string]$Url,
          [Collections.IDictionary]$Plugins, [string]$Notas)

    # Esta é a cópia destinada ao upload. Se o arquivo mudou desde a validação, pare antes da etiqueta.
    $item = Get-Item -LiteralPath $Executavel
    $sha = (Get-FileHash -LiteralPath $item.FullName -Algorithm SHA256).Hash
    if ($sha -ne $Esperado) { throw 'SHA-256 da cópia para publicação difere da build validada.' }
    foreach ($nome in 'ChatGpt', 'Claude', 'Antigravity') {
        $numero = $null
        if ($Plugins[$nome] -isnot [string] -or ![Version]::TryParse($Plugins[$nome], [ref]$numero)) {
            throw "Versão de plugin inválida no manifesto: $nome."
        }
    }
    # Transição 8.x: o atualizador exige Components e 64 hex em CorreioSha256 antes do download.
    # O único binário com o e-mail agora é o Editor. A versão 9 lê Plugins, sem pacote de correio.
    return [ordered]@{
        Version = $Versao
        Build = $Build
        Sha256 = $sha
        Size = $item.Length
        Url = $Url
        Plugins = $Plugins
        Components = [ordered]@{
            ChatGpt = $Plugins.ChatGpt
            Claude = $Plugins.Claude
            Antigravity = $Plugins.Antigravity
            CorreioSha256 = $sha
        }
        Notes = $Notas
    }
}

Nativo $gh @('auth', 'status') 'Login do GitHub CLI (gh auth status)' | Out-Null
$versao = ([xml](Get-Content -LiteralPath (Join-Path $raiz 'Directory.Build.props') -Raw)).SelectSingleNode('/Project/PropertyGroup/Version').InnerText.Trim()
$temp = Join-Path ([IO.Path]::GetTempPath()) ('pmvni-publicar-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $temp | Out-Null
Push-Location $raiz
try {
    $refs = @(Nativo git @('ls-remote', '--tags', 'origin', "refs/tags/$tag", "refs/tags/$tag^{}") 'Consulta das etiquetas publicadas')
    $retomar = Confirmar-EtiquetaEditor $refs $tag $commitAtual
    $rascunho = $null
    if ($retomar) {
        $releases = (Nativo $gh @('release','list','--repo',$repo,'--limit','100','--json','tagName,isDraft,isLatest') 'Consulta de Releases') -join [Environment]::NewLine | ConvertFrom-Json
        $rascunho = $releases | Where-Object { $_.tagName -ceq $tag }
        if ($rascunho -and !$rascunho.isDraft) { throw "A compilação $Compilacao já foi publicada. A Release foi preservada." }
        if ($releases | Where-Object { $_.isLatest -and $_.tagName -gt $tag }) { throw "Já há uma publicação mais recente que $tag." }
    }

    # Busca de segredos nas linhas adicionadas pelos commits que ainda não estão no GitHub (o histórico todo na primeira vez).
    $publicados = @(Nativo git @('ls-remote', '--refs', 'origin') 'Consulta do GitHub' | ForEach-Object { ("$_" -split '\s+')[0] } | Where-Object { $_ })
    $alcance = @('HEAD') + @($publicados | ForEach-Object { "^$_" })
    $padrao = '(?<![A-Za-z0-9])sk-(proj-|svcacct-|admin-|ant-)?[A-Za-z0-9_\-]{20,}|gh[pousr]_[A-Za-z0-9]{30,}|github_pat_[A-Za-z0-9_]{40,}|AIza[0-9A-Za-z_\-]{35}|AKIA[0-9A-Z]{16}|xox[abpr]-[A-Za-z0-9-]{10,}|-----BEGIN [A-Z ]*PRIVATE KEY-----|\b\d{3}\.\d{3}\.\d{3}-\d{2}\b'
    $achados = @(Nativo git (@('-c', 'core.quotePath=false', 'log', '-p', '--no-color', '--format=commit %h') + $alcance) 'Leitura do histórico' |
        ForEach-Object { "$_" } | Where-Object { $_.StartsWith('+') -and -not $_.StartsWith('+++') -and $_ -cmatch $padrao })
    if ($achados.Count) { throw "Possível segredo ou CPF em $($achados.Count) linha(s) adicionada(s). Revise a alteração antes de publicar." }

    # O que mudou: assuntos dos commits desde a etiqueta anterior (as 40 mais recentes), sem os de merge.
    $anterior = @(Nativo git @('tag', '--list', 'build-*', '--sort=-creatordate') 'Etiquetas locais' | Where-Object { $_ -and $_ -ne $tag }) | Select-Object -First 1
    $faixa = if ($anterior) { "$anterior..HEAD" } else { 'HEAD' }
    $notas = @(Nativo git @('log', '--no-merges', '--format=- %s', '-n', '40', $faixa) 'Notas da versão' | ForEach-Object { "$_" }) -join "`n"
    if (-not $notas) { $notas = '- Ajustes internos.' }
    # 2026-11-16: as notas vêm do CHANGELOG.md (a seção "## <versão>" da versão do Directory.Build.props), escritas para o usuário;
    # sem a seção, valem os assuntos dos commits, com aviso (cada entrega sobe a versão e ganha a sua seção).
    $arqMudancas = Join-Path $raiz 'CHANGELOG.md'
    $doChangelog = $null
    if (Test-Path -LiteralPath $arqMudancas) {
        $texto = [IO.File]::ReadAllText($arqMudancas, [Text.Encoding]::UTF8)
        $m = [regex]::Match($texto, '(?ms)^##\s+' + [regex]::Escape($versao) + '\b[^\r\n]*\r?\n(.*?)(?=^##\s|\z)')
        if ($m.Success -and $m.Groups[1].Value.Trim()) { $doChangelog = $m.Groups[1].Value.Trim() }
    }
    if ($doChangelog) { $notas = $doChangelog }
    else { Write-Warning "O CHANGELOG.md não tem a seção '## $versao': as notas saem dos assuntos dos commits. Suba a versão e escreva a seção a cada entrega." }

    # O registro do kit fica na pasta do Codex (CODEX_HOME, se ele mora fora do perfil); a do perfil vale como reserva.
    $registroKit = @($env:CODEX_HOME, (Join-Path $env:USERPROFILE '.codex')) | Where-Object { $_ } |
        ForEach-Object { Join-Path $_ 'pmvni-kit.json' } | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
    if (-not $registroKit) { throw 'Registro do kit (pmvni-kit.json) não encontrado na pasta do Codex.' }
    $configKit = Get-Content -Raw -Encoding UTF8 -LiteralPath $registroKit | ConvertFrom-Json
    $env:PMVNI_KIT_RAIZ = $configKit.kit_root
    & node (Join-Path $PSScriptRoot 'impacto.mjs') $raiz --conferir-kit $comprovante
    if ($LASTEXITCODE -ne 0) { throw 'Os componentes do kit já não correspondem à build validada.' }
    $plugins = Join-Path $configKit.kit_root '01 - PLUGINS\plugins'
    $componentes = [ordered]@{
        ChatGpt = (Get-Content -Raw -LiteralPath (Join-Path $plugins 'analise-chatgpt\.codex-plugin\plugin.json') | ConvertFrom-Json).version
        Claude = (Get-Content -Raw -LiteralPath (Join-Path $plugins 'analise-claude\.claude-plugin\plugin.json') | ConvertFrom-Json).version
        Antigravity = (Get-Content -Raw -LiteralPath (Join-Path $plugins 'analise-antigravity\plugin.json') | ConvertFrom-Json).version
    }
    $arqExe = Join-Path $temp $nomeExe
    Copy-Item -LiteralPath $Exe -Destination $arqExe
    $url = "https://github.com/$repo/releases/download/$tag/$nomeExe"
    $manifesto = New-ManifestoEditor -Executavel $arqExe -Esperado $v.Sha256 -Versao $versao -Build $Compilacao -Url $url -Plugins $componentes -Notas $notas
    $utf8 = New-Object Text.UTF8Encoding $false
    $arqManifesto = Join-Path $temp $nomeManifesto
    [IO.File]::WriteAllText($arqManifesto, ($manifesto | ConvertTo-Json), $utf8)
    $arqNotas = Join-Path $temp 'notas.md'
    [IO.File]::WriteAllText($arqNotas, "Editor de Relatórios PMVNI $versao (compilação $Compilacao)`n`n$notas`n`nBaixe ``$nomeExe`` e abra (não precisa instalar). As cópias já em uso se atualizam sozinhas.", $utf8)

    if (!$retomar) {
        if (Nativo git @('tag','--list',$tag) 'Consulta da etiqueta local') {
            $local = Nativo git @('rev-parse',"refs/tags/$tag^{}") 'Conferência da etiqueta local'
            if ($local -ne $commitAtual) { throw "A etiqueta local $tag aponta para outra revisão." }
        } else {
            Nativo git @('tag', '-a', $tag, '-m', "Editor de Relatórios PMVNI $versao (compilação $Compilacao)") 'Etiqueta' | Out-Null
        }
        Nativo git @('push', 'origin', $tag) "Envio da etiqueta $tag" | Out-Null
    }
    if (!$rascunho) {
        Nativo $gh @('release', 'create', $tag, '--repo', $repo, '--draft', '--verify-tag', '--title', "Editor de Relatórios PMVNI $versao ($Compilacao)", '--notes-file', $arqNotas) 'Criação da Release' | Out-Null
    }
    $ficha = (Nativo $gh @('release','view',$tag,'--repo',$repo,'--json','isDraft,assets') 'Conferência do rascunho') -join [Environment]::NewLine | ConvertFrom-Json
    if (!$ficha.isDraft) { throw "A Release $tag já está pública." }
    foreach ($arquivo in $arqExe,$arqManifesto) {
        $nome = Split-Path -Leaf $arquivo
        if ($ficha.assets | Where-Object { $_.name -eq $nome }) {
            $pasta = Join-Path $temp 'conferencia'
            Nativo $gh @('release','download',$tag,'--repo',$repo,'--pattern',$nome,'--dir',$pasta) "Releitura de $nome" | Out-Null
            if ((Get-FileHash -LiteralPath (Join-Path $pasta $nome)).Hash -ne (Get-FileHash -LiteralPath $arquivo).Hash) {
                throw "O rascunho contém uma cópia divergente de $nome. Confira a Release."
            }
        } else {
            Nativo $gh @('release','upload',$tag,$arquivo,'--repo',$repo) "Envio de $nome" | Out-Null
        }
    }
    Nativo $gh @('release', 'edit', $tag, '--repo', $repo, '--draft=false', '--latest') 'Publicação da Release' | Out-Null

    $visto = $null
    for ($i = 0; $i -lt 6; $i++) {
        try { $visto = (Invoke-RestMethod -Uri $linkFixo -Headers @{ 'Cache-Control' = 'no-cache' } -UseBasicParsing).Build } catch { }
        if ($visto -eq $Compilacao) { break }
        Start-Sleep -Seconds 10
    }
    if ($visto -ne $Compilacao) { Write-Warning "A Release foi publicada, mas o link fixo ainda mostra a compilação '$visto'. Confira depois: $linkFixo" }
    # Uma candidata local nunca substitui a referência do kit da última publicação.
    if ($visto -eq $Compilacao) {
        Copy-Item -LiteralPath $comprovante -Destination (Join-Path $raiz 'Aplicativo\ultima-publicacao.json') -Force
    }
    Write-Host "Publicado no GitHub: $tag — https://github.com/$repo/releases/tag/$tag"
} finally {
    Pop-Location
    Remove-Item -LiteralPath $temp -Recurse -Force -ErrorAction SilentlyContinue
}
