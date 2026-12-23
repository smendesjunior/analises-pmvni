param([string]$Projeto, [string]$Dados, [switch]$Recompilar)

$ErrorActionPreference = 'Stop'
if (-not $Projeto) {
    $pai = Split-Path $PSScriptRoot
    $Projeto = if (Test-Path -LiteralPath (Join-Path $pai 'EditorRelatoriosPMVNI.sln')) { $pai } else { Join-Path $pai 'work\editor' }
}
$Projeto = (Resolve-Path -LiteralPath $Projeto).Path
if (-not $Dados) { $Dados = Join-Path (Split-Path $Projeto) 'dados-editor-deepseek' }
$env:PMVNI_DADOS_DIR = [IO.Path]::GetFullPath($Dados)
$csproj = Join-Path $Projeto 'src\Pmvni.App\Pmvni.App.csproj'
$config = 'DeepSeekDev'
$bin = Join-Path $Projeto "src\Pmvni.App\bin\x64\$config\net10.0-windows10.0.19041.0\win-x64"
$chat = Join-Path $bin 'DeepSeekChat'
if ($Recompilar -or -not (Test-Path -LiteralPath (Join-Path $chat 'chat.mjs') -PathType Leaf)) {
    & dotnet build $csproj -c $config -p:Platform=x64 -p:PmvniDeepSeekDev=true --nologo
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}
if (-not (Test-Path -LiteralPath (Join-Path $chat 'node_modules\playwright\package.json') -PathType Leaf)) {
    & npm.cmd ci --prefix $chat --no-audit --no-fund
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}
& winapp run $csproj -c $config --arch x64 -p Platform=x64 -p PmvniDeepSeekDev=true --no-build --detach --json
exit $LASTEXITCODE
