@echo off
rem Desenvolvimento: abre o build Debug com --captura e grava os PNGs em tests\saida\captura (dados do app em pasta separada).
set PMVNI_DADOS_DIR=%~dp0..\tests\saida\dados-captura
set PMVNI_CAPTURA_PROCESSO=%1
set PMVNI_CAPTURA_COMPACTADO=%~dp0..\tests\saida\Envio do requerente.zip
set PMVNI_CAPTURA_DADOS=%~dp0..\tests\corpus\longo.json
set PMVNI_CAPTURA_PLANILHA=%~dp0..\tests\Pmvni.Acompanhamento.Testes\Amostras\acompanhamento-ficticio.xlsx
set EXE=%~dp0..\src\Pmvni.App\bin\x64\Debug\net10.0-windows10.0.19041.0\win-x64\Pmvni.App.exe
if not exist "%EXE%" set EXE=%~dp0..\src\Pmvni.App\bin\Debug\net10.0-windows10.0.19041.0\win-x64\Pmvni.App.exe
start "" /wait "%EXE%" --captura "%~dp0..\tests\saida\captura"
echo fim> "%~dp0..\tests\saida\captura-fim.txt"