# Autoteste isolado com dois executáveis oficiais, sem acesso à rede e a perfis do anfitrião.
$ErrorActionPreference = 'Stop'
if ($env:USERNAME -ne 'WDAGUtilityAccount' -or $PSScriptRoot -ne 'C:\Lab' -or
    (Get-NetAdapter | Where-Object Status -EQ 'Up')) {
    throw 'Exige o Windows Sandbox com a rede desabilitada.'
}
$lab = 'C:\EnsaioPMVNI'
$saida = 'C:\Saida'
$nome = 'Editor de Relatorios PMVNI.exe'
$pacote = 'C:\Lab'
$utf8 = [Text.UTF8Encoding]::new($false)
$env:PMVNI_LAB_CORREIO = $null
$env:PMVNI_SEM_ATUALIZACAO = '1'
$env:WEBVIEW2_BROWSER_EXECUTABLE_FOLDER = Join-Path $lab 'WebView2'
$env:DOTNET_BUNDLE_EXTRACT_BASE_DIR = Join-Path $lab 'dotnet'
$env:CODEX_HOME = Join-Path $lab 'codex'
$env:OneDrive = Join-Path $lab 'nuvem'
$env:OneDriveConsumer = $env:OneDrive

function Testar-ExecutavelEstacao([string]$versao, [string]$etapa, [string]$cenarios) {
    $id = "$caso-$etapa"
    $registro = Join-Path $saida "$id.json"
    $origem = Join-Path $pacote "$versao\$nome"
    $exe = Join-Path $pasta "Aplicativo\$nome"
    $hash = (Get-FileHash -LiteralPath $origem).Hash
    if (Test-Path -LiteralPath $registro) { throw "O ensaio $id não usou uma saída nova." }
    Copy-Item -LiteralPath $origem -Destination $exe -Force
    if ((Get-FileHash -LiteralPath $exe).Hash -ne $hash) { throw 'A troca de executável falhou.' }
    $env:PMVNI_CENARIOS = $cenarios
    $id | Out-File -FilePath "$saida\andamento.txt" -Append -Encoding UTF8
    $processo = Start-Process -FilePath $exe -WindowStyle Hidden -ArgumentList '--autoteste', $registro -WorkingDirectory "$pasta\Aplicativo" -PassThru
    try {
        if (!$processo.WaitForExit(240000)) {
            if (!$processo.HasExited) { $processo.Kill() }
            throw "Tempo limite de quatro minutos em $id."
        }
        if ($processo.ExitCode -ne 0) { throw "Resultado $($processo.ExitCode) em $id." }
        $resultado = [IO.File]::ReadAllText($registro) | ConvertFrom-Json
        if (!$resultado.ok -or $resultado.versao -ne $versao -or ($resultado.cenarios -join ',') -ne $cenarios) {
            throw "Resultado incompleto em $id."
        }
        if ($cenarios -match 'correio-instalacao') {
            Copy-Item -LiteralPath (Join-Path $env:PMVNI_DADOS_DIR 'validacao-kit.txt') -Destination "$saida\$id-kit.txt"
        }
        # A Sandbox não executa outros aplicativos do usuário. Espere o encerramento dos filhos do WebView.
        $limite = [DateTime]::UtcNow.AddSeconds(20)
        do {
            Start-Sleep -Milliseconds 250
            $vivos = @(Get-CimInstance Win32_Process | Where-Object {
                $_.ExecutablePath -like "$lab\*" -or $_.ExecutablePath -like "$pacote\*" -or
                $_.ParentProcessId -eq $processo.Id -or $_.Name -eq $nome
            })
        } while ($vivos.Count -gt 0 -and [DateTime]::UtcNow -lt $limite)
        if ($vivos.Count -gt 0) { throw "Processos restantes em $id ($($vivos.Name -join ', '))." }
        if ((Get-FileHash -LiteralPath $exe).Hash -ne $hash) { throw "Mudança no executável em $id." }
        "$id $hash" | Out-File -FilePath "$saida\hashes.txt" -Append -Encoding UTF8
    } finally { $processo.Dispose() }
}

function New-PerfilDeEnsaio {
    $perfil = Join-Path $env:PMVNI_DADOS_DIR 'PMVNI\Correio\Perfil'
    New-Item -ItemType Directory -Path $perfil -Force | Out-Null
    $texto = @'
user_pref("mail.accountmanager.accounts", "account1");
user_pref("mail.account.account1.server", "server1");
user_pref("mail.account.account1.identities", "id1");
user_pref("mail.server.server1.type", "imap");
user_pref("mail.server.server1.hostname", "imap.exemplo.invalid");
user_pref("mail.server.server1.userName", "ana@exemplo.invalid");
user_pref("mail.server.server1.port", 993);
user_pref("mail.server.server1.socketType", 3);
user_pref("mail.identity.id1.useremail", "ana@exemplo.invalid");
user_pref("mail.identity.id1.fullName", "Ana");
user_pref("mail.identity.id1.htmlSigText", "Equipe de ensaio");
user_pref("mail.identity.id1.htmlSigFormat", false);
user_pref("mail.identity.id1.smtpServer", "smtp1");
user_pref("mail.smtp.defaultserver", "smtp1");
user_pref("mail.smtpserver.smtp1.hostname", "smtp.exemplo.invalid");
user_pref("mail.smtpserver.smtp1.username", "ana@exemplo.invalid");
user_pref("mail.smtpserver.smtp1.try_ssl", 3);
user_pref("mail.smtpserver.smtp1.port", 465);
user_pref("mailnews.tags.dono.tag", "PROCESSOS EQUIPE A");
user_pref("mailnews.tags.dono.color", "#123456");
'@
    $arquivo = Join-Path $perfil 'prefs.js'
    if (Test-Path -LiteralPath $arquivo) { throw 'Já existe um perfil na estação de teste.' }
    [IO.File]::WriteAllText($arquivo, $texto, $utf8)
    return (Get-FileHash -LiteralPath $arquivo).Hash
}

try {
    if (Test-Path -LiteralPath $lab) { throw 'A estação precisa ser nova.' }
    $docs = [Environment]::GetFolderPath('MyDocuments')
    if (!$docs -or !$docs.StartsWith('C:\Users\WDAGUtilityAccount\', [StringComparison]::OrdinalIgnoreCase)) {
        throw 'Documentos precisa pertencer ao convidado.'
    }
    $cfg = Join-Path $docs 'PMVNI'
    foreach ($dir in $lab, $cfg, $env:CODEX_HOME, $env:OneDrive) {
        New-Item -ItemType Directory -Path $dir -Force | Out-Null
    }
    $runtime = Get-ChildItem -LiteralPath 'C:\Program Files (x86)\Microsoft\EdgeWebView\Application' -Directory |
        Where-Object { $_.Name -match '^\d+\.\d+\.\d+\.\d+$' -and (Test-Path -LiteralPath (Join-Path $_.FullName 'msedgewebview2.exe')) } |
        Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
    if (!$runtime) { throw 'WebView2 não localizado na Sandbox.' }
    Copy-Item -LiteralPath $runtime.FullName -Destination $env:WEBVIEW2_BROWSER_EXECUTABLE_FOLDER -Recurse
    $cenarios = 'abertura,correio-instalacao,comandos,imoveis,cad,pdf,pdfjs,despacho,atendimento-whatsapp,sites,correio,correio-integracao'
    foreach ($estado in 'presente','ausente') {
        foreach ($tipo in 'limpa','atualizada') {
            $caso = "$tipo-$estado"
            $pasta = Join-Path $lab $caso
            $env:LOCALAPPDATA = Join-Path $pasta 'local'
            $env:APPDATA = Join-Path $pasta 'roaming'
            $env:PMVNI_DADOS_DIR = $env:LOCALAPPDATA
            $env:PMVNI_KIT_RAIZ = Join-Path $pasta 'kit'
            $env:PMVNI_KIT_PLUGINS = Join-Path $env:PMVNI_KIT_RAIZ '01 - PLUGINS\plugins'
            $env:PMVNI_KIT_DIR = Join-Path $env:PMVNI_KIT_RAIZ '02 - MODELOS DE DOCUMENTOS\RELATORIO\MODELO HTML (USADO PELOS PLUGINS)'
            $processos = Join-Path $pasta 'casos-ficticios'
            foreach ($dir in "$pasta\Aplicativo", $env:LOCALAPPDATA, $env:APPDATA, $processos) {
                New-Item -ItemType Directory -Path $dir -Force | Out-Null
            }
            if ($estado -eq 'presente') {
                Copy-Item -LiteralPath C:\Lab\kit -Destination $env:PMVNI_KIT_RAIZ -Recurse
                # Sentinelas inertes. O autoteste coleta a chamada antes de qualquer abertura do instalador.
                New-Item -ItemType Directory -Path "$env:PMVNI_KIT_RAIZ\00 - INDICE DO KIT" | Out-Null
                New-Item -ItemType File -Path "$env:PMVNI_KIT_RAIZ\INSTALAR_KIT_PMVNI.exe","$env:PMVNI_KIT_RAIZ\00 - INDICE DO KIT\instalador.ps1" | Out-Null
            }
            $registro = @{kit_root=$env:PMVNI_KIT_RAIZ; processos_root=$processos; modo_kit='local'} | ConvertTo-Json
            [IO.File]::WriteAllText((Join-Path $cfg 'instalacao.json'), $registro, $utf8)
            [IO.File]::WriteAllText((Join-Path $env:PMVNI_DADOS_DIR 'estacao-sintetica'), $estado, $utf8)
            if ($tipo -eq 'limpa') {
                Testar-ExecutavelEstacao '9.0.0' 'primeira' $cenarios
                if (Test-Path -LiteralPath "$env:PMVNI_DADOS_DIR\PMVNI\Correio\Perfil") { throw 'Criação indevida de perfil anterior.' }
            } else {
                Testar-ExecutavelEstacao '8.7.11' 'anterior' 'abertura'
                $hashOriginal = New-PerfilDeEnsaio
                $raiz = Join-Path $env:PMVNI_DADOS_DIR 'PMVNI\Correio'
                Testar-ExecutavelEstacao '9.0.0' 'nova' "$cenarios,correio-transferencia"
                $backup = [IO.File]::ReadAllText("$env:PMVNI_DADOS_DIR\migracao.txt")
                if ($backup -notmatch '^Migracao-[0-9a-f]{32}$') { throw 'Nome de backup inesperado.' }
                Testar-ExecutavelEstacao '8.7.11' 'retorno' 'abertura'
                Testar-ExecutavelEstacao '9.0.0' 'reabertura' 'abertura,correio-instalacao,correio-reversao'
                if ([IO.File]::ReadAllText("$env:PMVNI_DADOS_DIR\reversao.txt") -ne $backup -or
                    (Get-FileHash -LiteralPath "$raiz\$backup\Perfil\prefs.js").Hash -ne $hashOriginal -or
                    (Get-FileHash -LiteralPath "$raiz\Perfil\prefs.js").Hash -ne $hashOriginal) {
                    throw 'O perfil ou a cópia de segurança mudou após a reversão.'
                }
                "$caso $hashOriginal" | Out-File -FilePath "$saida\perfis.txt" -Append -Encoding UTF8
            }
        }
    }
    'OK' | Set-Content -LiteralPath "$saida\concluido.txt" -Encoding UTF8
} catch {
    $_.Exception.Message | Out-File -FilePath "$saida\falha.txt" -Encoding UTF8
    $_.ScriptStackTrace | Out-File -FilePath "$saida\falha.txt" -Append -Encoding UTF8
    exit 1
}
