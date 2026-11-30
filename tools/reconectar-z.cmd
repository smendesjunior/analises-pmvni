@echo off
rem Reconecta a unidade Z: ao servidor de arquivos da PMVNI (fora do pacote do Claude) e grava o resultado.
set LOG=%~dp0reconectar-z-resultado.txt
net use Z: /delete /y >"%LOG%" 2>&1
net use Z: "\\srv-fileserver.PMVNI.PREF\pmvni\Obras\Engenharia" /persistent:yes >>"%LOG%" 2>&1
echo ---- >>"%LOG%"
net use >>"%LOG%" 2>&1
if exist "Z:\KIT DE TREINAMENTO DE IA (PMVNI)" (echo KIT_OK>>"%LOG%") else (echo KIT_AUSENTE>>"%LOG%")
