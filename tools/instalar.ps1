<#
  Instala o Editor de Relatórios PMVNI (Análise de Projetos – PMVNI) neste usuário, sem admin. Abra tools\instalar.cmd pelo explorer.exe
  (fora do pacote do Claude).
  A cópia de USO fica separada da cópia de desenvolvimento (2026-11-16):
    - cópia de uso: %LOCALAPPDATA%\Programs\Analise de Projetos PMVNI\Editor de Relatorios PMVNI.exe, baixada da Release mais recente do
      GitHub (smendesjunior/analises-pmvni, SHA-256 conferido) e atualizada sozinha pelo GitHub; usa os dados de sempre
      (%APPDATA% e %LOCALAPPDATA%\EditorRelatoriosPMVNI: ajustes, caminhos, pasta QGIS, leis);
    - cópia de desenvolvimento: Aplicativo\ do projeto (gerada pelo build-release), com dados próprios e vazios
      (%LOCALAPPDATA%\EditorRelatoriosPMVNI-Desenvolvimento) e sem atualização automática.
  Passos:
    1. baixa a Release do GitHub para a pasta da cópia de uso (sem internet: copia Aplicativo\, que depois se atualiza pelo GitHub);
    2. cria os atalhos no Menu Iniciar e na Área de Trabalho apontando para a cópia de uso;
    3. associa .rpmvni (e o formato antigo .pmvrel) à cópia de uso (HKCU\Software\Classes);
    4. instala (primeira vez, em janela visível) ou atualiza o kit PMVNI pelo INSTALAR_KIT_PMVNI.exe e confere os plugins analise-chatgpt
       e analise-claude; código do instalador diferente de 0 e 4, ou plugin ausente, fica como PENDENTE no resultado;
    5. abre o editor anexando as leis do kit (03 - LEGISLACAO) à Legislação (as já anexadas não se repetem).
  -SemAbrir evita fechar e abrir o Editor e deixa o acervo como está. Se já estiver aberto, a instalação para.
  Resultado em tools\instalar-resultado.txt. Código 1 em caso de erro fatal.
#>
param([switch]$SemKit, [switch]$SemLeis, [switch]$SemAbrir)
$ErrorActionPreference = 'Stop'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
$raiz = Split-Path -Parent $PSScriptRoot
$exeDesenvolvimento = Join-Path $raiz 'Aplicativo\Editor de Relatorios PMVNI.exe'
$pastaUso = Join-Path $env:LOCALAPPDATA 'Programs\Analise de Projetos PMVNI'
$exe = Join-Path $pastaUso 'Editor de Relatorios PMVNI.exe'
$manifestoUrl = 'https://github.com/smendesjunior/analises-pmvni/releases/latest/download/EditorRelatoriosPMVNI-update.json'
$oneDrive = if ($env:OneDriveConsumer) { $env:OneDriveConsumer } else { Join-Path $env:USERPROFILE 'OneDrive' }
$base = Join-Path $oneDrive 'PMVNI\SIDNEY JUNIOR'
$kit = Join-Path $base 'KIT DE TREINAMENTO DE IA (PMVNI)'
$configKit = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'PMVNI\instalacao.json'
$saida = Join-Path $PSScriptRoot 'instalar-resultado.txt'
$log = New-Object System.Collections.Generic.List[string]
$pendencias = New-Object System.Collections.Generic.List[string]
function Registrar([string]$t) { $log.Add((Get-Date -Format 'HH:mm:ss') + ' ' + $t) }

try {
    if ((-not $SemKit -or (-not $SemLeis -and -not $SemAbrir)) -and (Test-Path -LiteralPath $configKit)) {
        $config = [IO.File]::ReadAllText($configKit) | ConvertFrom-Json
        if ($config.kit_root) { $kit = $config.kit_root }
    }
    $nome = 'Análise de Projetos – PMVNI'
    New-Item -ItemType Directory -Force -Path $pastaUso | Out-Null

    # 1. Cópia de uso a partir do GitHub (a cópia aberta é fechada antes da troca).
    Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path -ieq $exe } | ForEach-Object {
        if ($SemAbrir) { throw 'O Editor está aberto. A instalação sem abrir preservou a sessão atual.' }
        # Se houver um documento em edição ou um diálogo aberto, preserve a sessão do usuário.
        $_.CloseMainWindow() | Out-Null
        if (-not $_.WaitForExit(30000)) {
            throw 'O Editor continua aberto. Salve o trabalho e feche a janela para concluir a instalação.'
        }
    }
    $temp = "$exe.$([guid]::NewGuid().ToString('N')).baixando"
    $reserva = "$temp.anterior"
    try {
        $m = Invoke-RestMethod -Uri $manifestoUrl -UseBasicParsing -TimeoutSec 60 -Headers @{ 'Cache-Control' = 'no-cache' }
        # Mesmo formato e limites de RegrasAtualizacao. Somente a etiqueta do manifesto e o nome oficial.
        $data = [datetime]::MinValue
        if ($m.Build -isnot [string] -or $m.Build -cnotmatch '^[0-9]{14}$' -or
            ![datetime]::TryParseExact($m.Build, 'yyyyMMddHHmmss', [Globalization.CultureInfo]::InvariantCulture,
                [Globalization.DateTimeStyles]::None, [ref]$data)) { throw 'Data da compilação inválida.' }
        $urlEsperada = "https://github.com/smendesjunior/analises-pmvni/releases/download/build-$($m.Build)/EditorRelatoriosPMVNI.exe"
        if ($m.Url -isnot [string] -or $m.Url -cne $urlEsperada) { throw 'A etiqueta ou o arquivo não corresponde à compilação.' }
        if (($m.Size -isnot [int] -and $m.Size -isnot [long]) -or $m.Size -le 1000000 -or $m.Size -ge 2000000000 -or
            $m.Sha256 -isnot [string] -or $m.Sha256 -notmatch '^[0-9a-f]{64}$') { throw 'Tamanho ou SHA-256 inválido na publicação.' }
        & {
            $ProgressPreference = 'SilentlyContinue'
            Invoke-WebRequest -Uri $urlEsperada -OutFile $temp -UseBasicParsing -TimeoutSec 900
        }
        $entrada = [IO.File]::OpenRead($temp)
        try {
            if ($entrada.Length -ne $m.Size -or $entrada.ReadByte() -ne 77 -or $entrada.ReadByte() -ne 90) {
                throw 'Tamanho ou cabeçalho do executável inválido.'
            }
        }
        finally { $entrada.Dispose() }
        $hash = (Get-FileHash -LiteralPath $temp -Algorithm SHA256).Hash
        if ($hash -ne $m.Sha256) { throw "SHA-256 do download não confere ($hash, esperado $($m.Sha256))." }
        if ([IO.File]::Exists($exe)) {
            [IO.File]::Replace($temp, $exe, $reserva, $true)
            Remove-Item -LiteralPath $reserva -ErrorAction SilentlyContinue
        }
        else { [IO.File]::Move($temp, $exe) }
        Registrar "cópia de uso: Release $($m.Version) / compilação $($m.Build) baixada do GitHub em $exe (SHA-256 conferido)"
    }
    catch {
        Remove-Item -LiteralPath $temp -ErrorAction SilentlyContinue
        Registrar "Release não instalada ($($_.Exception.Message))"
        if (![IO.File]::Exists($exe) -and [IO.File]::Exists($reserva)) {
            [IO.File]::Move($reserva, $exe)
            Registrar 'restaurada a cópia anterior'
        }
        if (Test-Path -LiteralPath $exe) { Registrar 'mantida a cópia de uso que já existia (ela se atualiza sozinha pelo GitHub)' }
        elseif (Test-Path -LiteralPath $exeDesenvolvimento) {
            $validacao = Join-Path (Split-Path -Parent $exeDesenvolvimento) 'build-validada.json'
            try {
                if (![IO.File]::Exists($validacao)) { throw 'Sem o comprovante build-validada.json. Reconecte a rede ou valide a compilação local.' }
                $comprovante = [IO.File]::ReadAllText($validacao) | ConvertFrom-Json
                $esperado = $comprovante.Sha256
                Copy-Item -LiteralPath $exeDesenvolvimento -Destination $temp
                if ($esperado -isnot [string] -or $esperado -notmatch '^[0-9a-f]{64}$' -or
                    (Get-FileHash -LiteralPath $temp -Algorithm SHA256).Hash -ne $esperado) {
                    throw 'SHA-256 da cópia local diferente da compilação validada.'
                }
                if ($comprovante.Autoteste -isnot [bool] -or !$comprovante.Autoteste -or $comprovante.Compilacao -notmatch '^\d{14}$') {
                    throw 'Comprovante local sem a confirmação do autoteste ou da compilação.'
                }
                $entrada = [IO.File]::OpenRead($temp)
                try {
                    if ($entrada.Length -le 1000000 -or $entrada.Length -ge 2000000000 -or
                        $entrada.ReadByte() -ne 77 -or $entrada.ReadByte() -ne 90) { throw 'Executável local inválido.' }
                }
                finally { $entrada.Dispose() }
                [IO.File]::Move($temp, $exe)
            }
            finally { Remove-Item -LiteralPath $temp -ErrorAction SilentlyContinue }
            Registrar "cópia de uso: copiada de $exeDesenvolvimento (vai se atualizar pelo GitHub)"
        }
        else { throw 'Sem a Release do GitHub e sem o Aplicativo\ local: não há executável para instalar.' }
    }

    # 2. Atalhos
    $shell = New-Object -ComObject WScript.Shell
    foreach ($pasta in @([Environment]::GetFolderPath('Programs'), [Environment]::GetFolderPath('Desktop'))) {
        $lnk = $shell.CreateShortcut((Join-Path $pasta ($nome + '.lnk')))
        $lnk.TargetPath = $exe
        $lnk.WorkingDirectory = $pastaUso
        $lnk.IconLocation = "$exe,0"
        $lnk.Description = 'Editor de relatórios e despachos da Secretaria de Obras – PMVNI'
        $lnk.Save()
        Registrar "atalho: $(Join-Path $pasta ($nome + '.lnk')) -> $exe"
    }

    # 3. Associação dos arquivos (só este usuário)
    $classes = 'HKCU:\Software\Classes'
    $progId = 'PMVNI.RelatorioEmRevisao'
    New-Item -Path "$classes\$progId" -Force | Out-Null
    Set-ItemProperty -Path "$classes\$progId" -Name '(default)' -Value 'Relatório em revisão – PMVNI'
    New-Item -Path "$classes\$progId\DefaultIcon" -Force | Out-Null
    Set-ItemProperty -Path "$classes\$progId\DefaultIcon" -Name '(default)' -Value "`"$exe`",0"
    New-Item -Path "$classes\$progId\shell\open\command" -Force | Out-Null
    Set-ItemProperty -Path "$classes\$progId\shell\open\command" -Name '(default)' -Value "`"$exe`" `"%1`""
    foreach ($ext in @('.rpmvni', '.pmvrel')) {
        New-Item -Path "$classes\$ext" -Force | Out-Null
        Set-ItemProperty -Path "$classes\$ext" -Name '(default)' -Value $progId
    }
    Add-Type -Namespace Pmvni -Name Shell -MemberDefinition '[DllImport("shell32.dll")] public static extern void SHChangeNotify(int e, uint f, IntPtr a, IntPtr b);'
    [Pmvni.Shell]::SHChangeNotify(0x08000000, 0, [IntPtr]::Zero, [IntPtr]::Zero)
    Registrar 'associação: .rpmvni e .pmvrel -> cópia de uso'

    # 4. Kit (plugins). Sem o instalacao.json do kit (primeira instalação neste usuário), o modo "instalar" roda em janela visível (ele pode
    #    perguntar); com ele, "atualizar" em segundo plano. Códigos de saída do instalador do kit (tabela comum, 29/11/2026): 0 concluído,
    #    1 falha, 2 uso incorreto, 3 cancelado, 4 adiado (análise em curso), 10 concluído com pendências, 41 sem fonte, 42 pacote inválido.
    #    0, 4 e 41 (kit local usado) contam como resolvidos; 10 e os demais viram pendência no resultado.
    $instalarKit = Join-Path $kit 'INSTALAR_KIT_PMVNI.exe'
    if (-not $SemKit) {
        if (Test-Path -LiteralPath $instalarKit) {
            $primeira = -not (Test-Path -LiteralPath $configKit)
            $modo = if ($primeira) { 'instalar' } else { 'atualizar' }
            $argsKit = if ($primeira) { 'instalar --janela' } else { 'atualizar --nao-interativo' }
            $p = Start-Process -FilePath $instalarKit -ArgumentList $argsKit -Wait -PassThru
            $codigo = $p.ExitCode
            $sentido = switch ($codigo) {
                0 { 'concluído' } 1 { 'falha' } 2 { 'uso incorreto' } 3 { 'cancelado' } 4 { 'adiado: há uma análise em curso' }
                10 { 'concluído com pendências' } 41 { 'servidor fora do alcance: usado o kit local' } 42 { 'pacote do kit inválido' }
                default { 'código não previsto' }
            }
            Registrar "kit: INSTALAR_KIT_PMVNI.exe $modo (código $codigo, $sentido)"
            if ($codigo -notin 0, 4, 41) { $pendencias.Add("kit: o instalador terminou com o código $codigo ($sentido); rode o INSTALAR_KIT_PMVNI.exe de novo e leia o registro dele") }
        }
        else { $pendencias.Add("kit: INSTALAR_KIT_PMVNI.exe não encontrado em $kit") }
    }
    function MaiorVersao([string]$pasta) {
        Get-ChildItem -LiteralPath $pasta -Directory -ErrorAction SilentlyContinue |
            Where-Object { $v = $null; [version]::TryParse($_.Name, [ref]$v) } | Sort-Object { [version]$_.Name } | Select-Object -Last 1
    }
    # O Codex e o Claude Code podem morar fora do perfil (CODEX_HOME / CLAUDE_CONFIG_DIR, por exemplo em D:).
    $pastaCodex = if ($env:CODEX_HOME) { $env:CODEX_HOME } else { Join-Path $env:USERPROFILE '.codex' }
    $pastaClaude = if ($env:CLAUDE_CONFIG_DIR) { $env:CLAUDE_CONFIG_DIR } else { Join-Path $env:USERPROFILE '.claude' }
    foreach ($plugin in @(
            @{ Nome = 'analise-chatgpt'; Pasta = (Join-Path $pastaCodex 'plugins\cache\pmvni-kit\analise-chatgpt'); Onde = 'no cache local do Codex' },
            @{ Nome = 'analise-claude'; Pasta = (Join-Path $pastaClaude 'plugins\cache\pmvni-local\analise-claude'); Onde = 'no cache local do Claude Code' })) {
        $v = MaiorVersao $plugin.Pasta
        if ($v) { Registrar "plugin instalado: $($plugin.Nome) $($v.Name)" }
        else { $pendencias.Add("plugin $($plugin.Nome) não localizado $($plugin.Onde)") }
    }

    # 5. Leis do kit (abre a cópia de uso)
    $leis = Join-Path $kit '03 - LEGISLACAO'
    if ($SemAbrir) { Registrar 'editor mantido fechado e acervo preservado' }
    elseif (-not $SemLeis -and (Test-Path -LiteralPath $leis)) {
        $n = (Get-ChildItem -LiteralPath $leis -Recurse -Filter *.pdf).Count
        Start-Process -FilePath $exe -ArgumentList '--anexar-leis', "`"$leis`""
        Registrar "leis: o editor abriu anexando $n PDFs de $leis"
    }
    else { Start-Process -FilePath $exe; Registrar 'editor aberto' }
    if ($pendencias.Count -eq 0) { Registrar 'ok' }
    else {
        foreach ($p in $pendencias) { Registrar ('PENDENTE: ' + $p) }
        Registrar "concluído com $($pendencias.Count) pendência(s)"
    }
}
catch { Registrar ('ERRO: ' + $_.Exception.Message); exit 1 }
finally { $log | Set-Content -LiteralPath $saida -Encoding utf8 }
