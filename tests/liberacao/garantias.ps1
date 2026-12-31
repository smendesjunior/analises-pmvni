# Extrai apenas as funcoes puras. Nenhum destes ensaios acessa o GitHub.
$ErrorActionPreference = 'Stop'
function Obter-FuncaoTestada([string]$Arquivo, [string]$Nome) {
    $tokens = $erros = $null
    $caminho = Join-Path $PSScriptRoot "..\..\tools\$Arquivo"
    $ast = [Management.Automation.Language.Parser]::ParseFile($caminho, [ref]$tokens, [ref]$erros)
    if ($erros.Count) { throw $erros[0] }
    $no = $ast.Find({
        param($item)
        $item -is [Management.Automation.Language.FunctionDefinitionAst] -and $item.Name -eq $Nome
    }, $false)
    if (!$no) { throw "Falta $Nome" }
    . ([scriptblock]::Create($no.Extent.Text))
    return (Get-Command -CommandType Function -Name $Nome).ScriptBlock
}
$etiqueta = Obter-FuncaoTestada publicar-github.ps1 Confirmar-EtiquetaEditor
$tag = 'build-20990101123456'
$ref = "refs/tags/$tag"
if (& $etiqueta @() $tag 'abc') { throw 'Etiqueta inexistente' }
if (!(& $etiqueta @("abc $ref") $tag 'abc')) { throw 'Etiqueta simples' }
if (!(& $etiqueta @("xyz $ref","abc $ref^{}") $tag 'abc')) { throw 'Etiqueta anotada' }
$recusou = $false
try { & $etiqueta @("abc $ref","xyz $ref^{}") $tag 'abc' }
catch { if ($_.Exception.Message -notlike '*outra revis*') { throw }; $recusou = $true }
if (!$recusou) { throw 'Aceitou etiqueta anotada de outra origem' }

$classes = Obter-FuncaoTestada executar-testes.ps1 Confirmar-ClassesExecutadas
[xml]$registro = @'
<TestRun><TestDefinitions>
<UnitTest id="a"><TestMethod className="X.Primeira"/></UnitTest>
<UnitTest id="b"><TestMethod className="X.Segunda"/></UnitTest>
</TestDefinitions><Results>
<UnitTestResult testId="a" outcome="Passed"/>
<UnitTestResult testId="b" outcome="NotExecuted"/>
</Results></TestRun>
'@
& $classes $registro @('Primeira') 'projeto'
foreach ($outra in 'Segunda','Ausente') {
    $recusou = $false
    try { & $classes $registro @('Primeira',$outra) 'projeto' }
    catch { if ($_.Exception.Message -notlike "*$outra*") { throw }; $recusou = $true }
    if (!$recusou) { throw "Aceitou classe sem aprovacao $outra" }
}
