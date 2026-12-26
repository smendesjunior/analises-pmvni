#requires -Version 7.4
# Dependências de verificação apenas. Nada disso é distribuído com o Editor.
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $GreenMailJar,
    [Parameter(Mandatory)] [string] $JavaPortatil,
    [Parameter(Mandatory)] [string] $Destino
)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\..')).Path
$build = [IO.Directory]::CreateTempSubdirectory('PMVNI-greenmail-').FullName
$saida = [IO.Path]::GetFullPath($Destino)
if (-not $saida.StartsWith([IO.Path]::GetTempPath(),[StringComparison]::OrdinalIgnoreCase) -or
    (Test-Path -LiteralPath $saida)) { throw 'Informe uma pasta nova em TEMP.' }
if ((Get-FileHash -LiteralPath $GreenMailJar -Algorithm SHA256).Hash -ne
    '8F019F365616FD530A0CA68460A29BD65DF646301F89AC4B762981813F0D1387') {
    throw 'Use a distribuição autônoma original do GreenMail 2.1.18.'
}
if ((Get-FileHash -LiteralPath $JavaPortatil -Algorithm SHA256).Hash -ne
    'E15EE1E54A5A3B38027A09CEDFA87BC3348D7DD3CE50866DD3D9671D7FFFC6C1') {
    throw 'Use o arquivo ZIP do Eclipse Temurin JRE 21.0.13.1+2 para Windows x64.'
}
$fontes = 'Directory.Build.props','src/Pmvni.Correio','src/Pmvni.Revisao','src/Pmvni.Composicao','src/Pmvni.Arquivos'
$arquivos = git -C $repo -c core.quotePath=false ls-files --cached --others --exclude-standard -- @fontes
if ($LASTEXITCODE -ne 0) { throw 'Falha ao listar os fontes.' }
foreach ($relativo in $arquivos) {
    $origem = Join-Path $repo $relativo
    if (-not (Test-Path -LiteralPath $origem -PathType Leaf)) { continue }
    $alvo = [IO.Path]::GetFullPath((Join-Path $build $relativo))
    if (-not $alvo.StartsWith($build + '\',[StringComparison]::OrdinalIgnoreCase)) { throw 'Destino inesperado.' }
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($alvo)) | Out-Null
    Copy-Item -LiteralPath $origem -Destination $alvo
}
$projeto = New-Item -ItemType Directory -Path "$build\Verificar"
Copy-Item -LiteralPath "$PSScriptRoot\greenmail.cs.txt" -Destination "$projeto\Program.cs"
@'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <TargetPlatformMinVersion></TargetPlatformMinVersion>
    <OutputType>Exe</OutputType>
    <AssemblyName>Pmvni.Correio.Testes</AssemblyName>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="..\src\Pmvni.Correio\Pmvni.Correio.csproj" />
  </ItemGroup>
</Project>
'@ | Set-Content -LiteralPath "$projeto\Verificar.csproj" -Encoding utf8
dotnet publish "$projeto\Verificar.csproj" -c Release -p:Platform=x64 -r win-x64 --self-contained true -o "$build\cliente"
if ($LASTEXITCODE -ne 0) { throw 'Falha ao compilar o cliente de interoperabilidade.' }
New-Item -ItemType Directory -Path $saida | Out-Null
Copy-Item -LiteralPath "$build\cliente" -Destination "$saida\cliente" -Recurse
Copy-Item -LiteralPath $GreenMailJar -Destination "$saida\greenmail.jar"
Copy-Item -LiteralPath $JavaPortatil -Destination "$saida\jre.zip"
