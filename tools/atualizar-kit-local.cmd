@echo off
rem 2026-11-29: instala os plugins da analise (analise-claude e analise-chatgpt) a partir do kit local, pelo instalador oficial do kit
rem PMVNI, fora do pacote do Claude (aberto pelo explorer.exe). Grava a saida em tools\atualizar-kit-local.log para conferencia.
rem O modo "atualizar" nao serve fora da rede da prefeitura: ele consulta o espelho no servidor de arquivos.
set "KIT=%USERPROFILE%\OneDrive\PMVNI\SIDNEY JUNIOR\KIT DE TREINAMENTO DE IA (PMVNI)"
set "LOG=%~dp0atualizar-kit-local.log"
echo Instalando os plugins do kit PMVNI... (log em "%LOG%")
echo === plugins-claude> "%LOG%"
call "%KIT%\INSTALAR_KIT_PMVNI.cmd" plugins-claude >> "%LOG%" 2>&1
echo codigo de saida: %errorlevel%>> "%LOG%"
echo === plugins-chatgpt>> "%LOG%"
call "%KIT%\INSTALAR_KIT_PMVNI.cmd" plugins-chatgpt >> "%LOG%" 2>&1
echo codigo de saida: %errorlevel%>> "%LOG%"
echo Concluido. Esta janela fecha em 5 segundos.
timeout /t 5 >nul
