# Laboratório descartável do E-mail

Os ensaios usam Ana e Bia, endereços reservados no domínio `laboratorio.invalid` e um processo inventado. O servidor aceita conexões apenas em `127.0.0.1`. Não há encaminhamento, acesso ao Thunderbird pessoal ou instalação de certificados. As chaves TLS duram uma sessão. O servidor do ensaio fica fora da árvore de processos medida.

## Preparação

Use PowerShell 7.4 ou posterior, Windows 11 x64 com Windows Sandbox e a CLI `wsb.exe`, .NET 10, Git, tar e Python 3.14 x64 instalado com biblioteca padrão. As dependências externas do ensaio Python são `cryptography` e `psutil`. Na validação foram usadas as versões 51.0.1 e 7.2.2. A imagem do Windows Sandbox precisa conter o runtime WebView2. O script mostra no início a pasta nova de saída em TEMP.

O roteiro de desempenho só inicia a cópia compilada no ambiente descartável sem rede. Esse ambiente recebe uma entrada somente para leitura e uma pasta de saída separada. O script cria uma pasta de dados por rodada, redefine os caminhos do Editor, do kit, do perfil local e do OneDrive e deixa os demais aplicativos do computador fora da coleta. O Editor de teste fica visível apenas na sessão descartável.

## Conferência do executável de distribuição

Depois de gerar uma candidata local com `build-release.ps1 -SuiteCompleta -SemGitHub -SemLimpeza -PastaSaida`, use uma sessão comum do Windows na raiz da solução. Passe a pasta gerada, que deve conter `build-validada.json` e `Editor de Relatorios PMVNI.exe`. Use apenas a compilação de origem conhecida que acabou de validar.

```powershell
python -B -X utf8 .\tools\correio-laboratorio\validar_candidata.py .\artifacts\correio-validacao
```

O comando confere o SHA-256 da candidata antes e depois, trabalha com uma cópia em TEMP e executa `--autoteste` sem elevação. Ele cria servidores locais, com IMAP e SMTP sob TLS e duas contas de teste. Cada grupo tem um diretório de dados e uma sessão de servidor próprios. O cenário de reinício fecha o Editor e abre outro processo com a mesma sessão local. O laboratório usa caminhos isolados de configurações, kit, OneDrive e extração. A lista de cenários, o código de saída e o número da compilação precisam conferir em todas as execuções.

Use `--apenas` seguido do nome de um grupo para repeti-lo. O grupo `fluxo` confere o processo, a resposta, o estado das duas contas, os visores, o PDF do histórico e a reabertura. `interacoes` verifica a etiqueta via menu de contexto e a preferência do analista após reiniciar. `historico` confere o carregamento de ramos incompletos, o foco e as ações sobre a conversa inteira. `unificada` confere as contas, os homônimos e as contagens. `seletor` exerce a lista com 1.505 opções. `documentos` confere a composição, as miniaturas de arquivos, a remoção de homônimos, o foco, a reciclagem da faixa com 25 anexos e os visores. `visual` gera as capturas com variações de tema e tamanho.

Em `retomada`, o aplicativo volta a Relatórios depois de iniciar as duas contas. O roteiro confere o PID, o processo pai e o caminho do binário de ensaio, suspende esse processo, derruba as duas conexões TLS locais e injeta uma chegada em cada conta. Ao retomar a execução, o Editor deve manter o módulo, recompor a contagem, resolver os dois avisos uma só vez e confirmar em sessões independentes que as mensagens continuam não lidas. O roteiro não suspende o Windows e não altera a conectividade da máquina.

O resultado final é `aprovado.json` na pasta indicada pelo programa. Um registro `parcial.json` indica somente os grupos já terminados. A pasta de saída local contém uma cópia do executável e dados fictícios para diagnóstico. Para compartilhar uma evidência, selecione apenas capturas, relatórios dos ensaios e PDFs de teste. Evite incluir configurações de sessão, perfis, chaves e caches.

## Servidor controlado

Na raiz do repositório, confira primeiro o próprio simulador.

```powershell
python.exe -B -m unittest discover -s tools/correio-laboratorio -p "teste_*.py" -v
```

Para testar um cliente separadamente, crie o JSON em um diretório novo. O comando permanece no primeiro terminal até receber a ordem de parada ou atingir o tempo limite.

```powershell
$lab = [IO.Directory]::CreateTempSubdirectory('PMVNI-IMAP-').FullName
Write-Host $lab
python.exe -B tools/correio-laboratorio/servidor.py --arquivo "$lab\sessao.json" --mensagens 10000
```

O JSON contém o host, as portas IMAP e SMTP aleatórias para TLS direto, a impressão SHA-256 do certificado DER, os dois endereços e a senha fictícia. O cliente de laboratório confere o certificado por sessão. A aplicação normal jamais deve usar esse JSON como configuração de conta. O arquivo de estatísticas contém somente contadores. Use um dos seguintes modos por execução.

| Opção | Cobertura |
|---|---|
| Padrão | IMAP com IDLE, UIDPLUS, MOVE e pastas especiais |
| `--minimo` | IMAP4rev1 sem extensões opcionais |
| `--gmail` | Simulação de marcadores e cópia automática em Enviados |
| `--espacos` | NAMESPACE com prefixo pessoal INBOX., espaços delegados e compartilhados, UIDPLUS sem MOVE |
| `--previas` | PREVIEW em UTF-8 e resposta NIL nos UIDs múltiplos de sete para testar a leitura parcial alternativa |
| `--incremental` | QRESYNC, CONDSTORE, ESEARCH, conflito de alterações e mudança de marcas por outra sessão durante IDLE |

É possível combinar `--incremental --gmail` para incluir marcadores nas respostas espontâneas. A contraprova abre duas conexões IMAP, muda uma marca em uma delas, exige o UID e o MODSEQ corretos no IDLE da outra e verifica que uma nova mensagem gera somente EXISTS.

Acrescente `--visual` para testar os anexos no parecer mais recente. Esse modo apresenta dois PNGs de 512 × 320, um PDF, dois CSVs homônimos com conteúdo diferente e um nome de arquivo de texto longo. As medições usam os dados originais, sem essa opção.

Em outro terminal, aponte `$lab` para a pasta impressa acima e grave as ordens uma de cada vez. Aguarde o desaparecimento do arquivo de controle antes da próxima ordem.

```powershell
$config = Get-Content -LiteralPath "$lab\sessao.json" -Raw | ConvertFrom-Json
$ordem = @{ acao = 'receber' }
$ordem | ConvertTo-Json | Set-Content -LiteralPath ($config.controle + '.tmp') -Encoding utf8
Move-Item -LiteralPath ($config.controle + '.tmp') -Destination $config.controle
```

As ações usuais são `receber`, `uidvalidity`, `cair` (com `segundos` de 0 a 120), `falhar-copia`, `falhar-rascunho`, `restringir`, `liberar` e `parar`. As chaves opcionais `conta` e `pasta` selecionam o endereço completo e a pasta. O destinatário `recusado@laboratorio.invalid` recebe erro SMTP 550. Um assunto que inclui `INDEFINIDO` força a queda após DATA. O simulador só implementa o subconjunto exigido pelo ensaio. Não comprova comportamento de provedores públicos.

As regressões do cliente também usam ações específicas. `omitir-envelope` suprime o primeiro ENVELOPE pedido na pasta. `medir-busca` acompanha o maior comando SEARCH em bytes. Na conta selecionada, `sem-prefixo` devolve resultado vazio em buscas por prefixo de identificador. `sem-grupo` recusa a combinação desses prefixos com OR em cabeçalhos, `sem-ou` recusa OR em cabeçalhos e `sem-acesso-busca` recusa a pesquisa com NOPERM. Cada cenário começa com uma sessão nova do servidor.

## Medição e capturas

Na raiz do repositório, execute o comando correspondente à validação desejada.

```powershell
# Somente Editor nativo, três rodadas, com os cenários de captura e aviso separados
./tools/correio-laboratorio/comparar.ps1 -Versao depois -Capturas -Avisos

# Capturas, redimensionamento, teclado e edição das etiquetas em dados separados
./tools/correio-laboratorio/comparar.ps1 -Versao depois -SomenteCapturas -Matriz -AltoContraste

# Ensaio separado da entrega e do callback COM do aviso, em integridade média
./tools/correio-laboratorio/comparar.ps1 -SomenteAvisos -ExigirAvisosWindows -ConferirCallback

# Prova adicional com o botão do shell da sessão, quando executado sem elevação
./tools/correio-laboratorio/comparar.ps1 -SomenteAvisos -ExigirAvisosWindows -AcionarAviso

# Diagnóstico prolongado de retenção, fora da comparação
./tools/correio-laboratorio/comparar.ps1 -SomenteRetencao 180

# Comparação com o Editor 8.7.11, se as duas entradas históricas estiverem disponíveis
./tools/correio-laboratorio/comparar.ps1 -PacoteAnterior $pastaDeReferencia -AdaptadorAnterior $zipDeReferencia -ExigirAvisosWindows
```

Sem `-ExigirAvisosWindows`, o ensaio usa a conta padrão da Sandbox e registra se o Windows aceitou a entrega. A recepção IMAP, a atualização do selo e a resolução privada do destino são conferidas mesmo quando a Central de Notificações não estiver disponível. A opção `-Avisos` executa uma rodada separada que abre a conversa por esse destino.

A opção `-ExigirAvisosWindows` executa ambos os clientes como usuário comum e exige a entrega privada do aviso do nativo no histórico do Windows. A conta descartável do Windows Sandbox normalmente opera em nível de integridade alto. O ensaio usa `runas /trustlevel:0x20000` no convidado e, se necessário, reduz o nível de integridade do próprio coletor para médio antes de iniciar cada cópia do Editor. A sonda registra o nível inicial e o efetivo no arquivo de ambiente. O [Windows App SDK 1.8](https://github.com/microsoft/WindowsAppSDK/blob/release/1.8-stable/dev/AppNotifications/AppNotificationManager.cpp#L96) não aceita processos de integridade alta. Os [avisos locais em aplicativos autocontidos](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/self-contained-deploy/deploy-self-contained-apps#dependencies-on-additional-msix-packages) dispensam o pacote Singleton. A prova não instala o runtime no computador ou na Sandbox.

Em conjunto com `-Avisos` ou `-SomenteAvisos`, `-ExigirAvisosWindows` acrescenta uma rodada com a prévia ativada. A sonda compara as duas linhas e o botão **Abrir conversa** no XML devolvido pelo Windows. Na rodada privada, espera **Novo e-mail** e **Você recebeu uma mensagem. Abra a conversa para ler.** Na rodada `previa`, usa cabeçalhos MIME com acentos, HTML e uma entidade e espera **E-mail · Bia São José &lt;bia@laboratorio.invalid&gt;** e **Revisão & análise**. Os registros guardam os resultados das comparações, sem o texto ou a chave do aviso.

`-AcionarAviso` é uma prova adicional em sessão descartável. O processo de automação aguarda o aviso privado confirmado pelo Editor, procura na árvore de acessibilidade do shell o título de teste e o botão **Abrir conversa**, invoca o botão e exige retorno ao aplicativo pelo evento do Windows. O cliente precisa abrir o cartão da mensagem recém-entregue. Essa prova requer a faixa de notificações visível.

No Windows Sandbox, o shell de WDAGUtilityAccount pode ser elevado mesmo quando o Editor de ensaio já está em integridade média. Nesse caso, o processo criado pelo shell pode não aceitar a ativação. Para isolar a causa, `-ConferirCallback` aplica o argumento do botão recebido na Central de Notificações à interface pública [INotificationActivationCallback::Activate](https://learn.microsoft.com/en-us/windows/win32/api/notificationactivationcallback/nf-notificationactivationcallback-inotificationactivationcallback-activate). Essa rodada verifica a chamada da API em um cliente separado. A interação física com o shell é uma prova distinta.

O cliente só pode iniciar dentro do convidado, com o marcador da rodada, sem privilégios de administrador e sem uma chave de aviso na linha de comando. O primeiro processo encaminha o argumento do próprio aviso pela entrada padrão. O cliente confere a chave correspondente ao caminho do próprio executável, o identificador da classe e o comando do servidor local de acordo com o [registro do Windows App SDK 1.8](https://github.com/microsoft/WindowsAppSDK/blob/release/1.8-stable/dev/AppNotifications/AppNotificationUtility.cpp). O ensaio falha se a classe for diferente, se o evento faltar ou se a mensagem esperada não aparecer na conversa.

Para preparar os arquivos durante outro uso da Sandbox, acrescente `-SomentePreparar`. O comando imprime os caminhos de entrada e saída em uma pasta temporária exclusiva, sem iniciar o convidado. Quando disponível, execute `./tools/correio-laboratorio/iniciar-sandbox.ps1 -Entrada $entrada -Saida $saida`. Para uma comparação, execute também a agregação indicada abaixo e copie o arquivo `pacote.sha256` da entrada para a saída. A saída deve estar vazia antes de iniciar o convidado.

O roteiro de `-Matriz` exercita a página de e-mail em três larguras e amplia a faixa para verificar o comando contextual. Confere a origem das marcas na lista, no cartão e na faixa, aplica uma edição individual e outra em lote, abre o padrão PNG, amplia, fecha, verifica HTML truncado em leitor isolado, provoca a queda da sessão IMAP e reconecta. O teste de teclado usa somente o PID criado no convidado e para se essa janela não puder receber foco. Inclui Enter no campo de palavras da busca avançada, conferência do resultado e fechamento da aba. O alto contraste é temporário, restrito à mesma Sandbox. Um cliente IMAP independente relê as pastas e as marcas depois de encerrar o Editor.

Nos registros do servidor, `corpos` e `bytesCorpo` incluem as seções parciais. A sonda discrimina os pedidos `BODY.PEEK[seção]<0.1536>` nos campos `previas`, `bytesPrevia` e `maiorPrevia`. São bytes literais antes da decodificação MIME. O cabeçalho e as descrições de estrutura MIME ficam fora dessas somas.

A opção `--previas` acompanha a extensão PREVIEW separadamente por `preview`, `previewNulos` e `previewBytes`. O teste de memória usa o servidor padrão e inclui o custo da leitura parcial.

`-SomenteRetencao` aceita 60, 120, 180 ou 240 ciclos. O ensaio registra memória gerenciada, coleções de cada geração, identificadores do processo, objetos USER e GDI e referências fracas. Na cópia instrumentada, `previasPdf` e `previasImagem` contam as miniaturas prontas desde o início da sessão. Compare o avanço dos contadores com os ciclos para distinguir liberação de recursos de uma prévia que deixou de funcionar. O resumo usa blocos de 30 ciclos. A coleta explícita de lixo ocorre após o intervalo final de 60 segundos. Para refazer os cálculos, use `python.exe -B tools/correio-laboratorio/resumir.py $pastaDaRodada --retencao`.

O material histórico é externo aos fontes da versão nova. `$pastaDeReferencia` deve ser uma cópia de teste contendo unicamente o pacote de correio anterior, seu arquivo SHA-256 e o script de preparação. Não aponte para uma pasta de perfil. A revisão de referência é `b8b42cb9a6a2bf134dfc2d2c293590cbe2554e43`. A saída de compilação das sondas permanece em TEMP e não deve ser instalada.

O padrão de `$zipDeReferencia` é `artifacts/correio-evidencias/referencia-8.7.11-confirmacao.zip`. O adaptador de laboratório repete o sinal se, após 1,2 segundo, o convidado ainda não tiver recolhido a ordem. O primeiro adaptador `referencia-8.7.11.zip`, sem a repetição, continua aceito para reprodução da série inicial. O instrumento só aceita as duas somas SHA-256 registradas na [auditoria de memória](../../docs/auditoria/correio-memoria.md).

Durante a medição de RAM as duas janelas do Editor ficam fora da área interativa, na posição usada pelo autoteste oficial, com as dimensões preservadas. A posição não equivale a minimizar o aplicativo. O arquivo `janela.jsonl` contém as condições de visibilidade verificadas aproximadamente a cada dois segundos. O ensaio visual e a abertura por aviso usam rodadas independentes com a janela na tela. Evite interagir com o convidado durante os testes.

Para auditar novamente os dados já coletados, escolha uma pasta nova para o resumo. O agregador recusa rodadas curtas, misturas de binários e ambientes por versão, repetições de uma mesma coleta, lacunas excessivas, processos órfãos ou ausência da entrega controlada.

```powershell
$rodadas = Get-ChildItem -LiteralPath $saida -Directory |
    Where-Object Name -Match '^(antes|depois)-[0-9]+$' |
    Select-Object -ExpandProperty FullName
python.exe -B tools/correio-laboratorio/resumir.py @rodadas --saida "$saida\revisao.json"
```

Para gerar as tabelas e o painel local com as duas versões, use a comparação revisada. A página funciona sem JavaScript, dependências instaladas ou conexão à internet.

```powershell
python.exe -B tools/correio-laboratorio/relatorio.py "$saida\revisao.json" --destino "$saida\comparacao"
```

Quando o diagnóstico de retenção usou o mesmo executável da comparação, inclua `--retencao "$saida\retencao.json"` nesse comando. A ferramenta verifica a soma SHA-256 do executável e evita sobrescrever relatórios anteriores.

As pastas de evidência que reutilizam uma linha de base têm um arquivo `origens.json`. Ele identifica a raiz de cada série em relação à pasta do arquivo. Confira as somas em `hashes.csv` das duas origens e use o mesmo número de rodadas na mesma ordem em cada revisão. Para rever as três repetições do experimento arquivado, execute o trecho abaixo com `$saida` apontando para a pasta do resumo.

```powershell
$raizes = Get-Content -LiteralPath "$saida\origens.json" -Raw | ConvertFrom-Json
$rodadas = foreach ($numero in 1..3) {
    foreach ($versao in 'antes','depois') {
        Join-Path $saida $raizes.$versao "$versao-$numero"
    }
}
$revisao = [IO.Directory]::CreateTempSubdirectory('PMVNI-revisao-').FullName
python.exe -B tools/correio-laboratorio/resumir.py @rodadas --saida "$revisao\resumo.json"
python.exe -B tools/correio-laboratorio/resumir.py "$saida\retencao-180" --retencao --saida "$revisao\retencao.json"
python.exe -B tools/correio-laboratorio/relatorio.py "$revisao\resumo.json" --retencao "$revisao\retencao.json" --destino $revisao
```

O diagnóstico de 180 ciclos separa RAM da árvore, RAM física e compromisso privado do processo do Editor, memória gerenciada e contadores de recursos. Conferir esses indicadores em conjunto permite identificar crescimento nativo mesmo se todas as referências fracas forem liberadas após a coleta.

## Segundo servidor e cliente independente

O [GreenMail](https://greenmail-mail-test.github.io/greenmail/) é um servidor de laboratório Java independente da implementação Python. Para este cenário, forneça o JAR autônomo original [2.1.18](https://repo.maven.apache.org/maven2/com/icegreen/greenmail-standalone/2.1.18/) e o ZIP do [Eclipse Temurin JRE 21.0.13.1+2 para Windows x64](https://github.com/adoptium/temurin21-binaries/releases/tag/jdk-21.0.13.1%2B2). O script confere as somas SHA-256 antes de preparar os arquivos. O Java é extraído exclusivamente na Sandbox e não é instalado.

```powershell
./tools/correio-laboratorio/comparar.ps1 -SomenteGreenMail -GreenMailJar $jar -JavaPortatil $zip
```

O cliente temporário referencia os projetos reais de Correio e Revisão. O servidor usa somente IMAPS em 3993 e SMTPS em 3465, ambos em loopback. Ao sair o cliente .NET, a biblioteca `imaplib` do Python abre uma nova conexão por conta e relê Entrada e Enviados em modo somente leitura. Os resultados são registrados em `greenmail/greenmail.json` e o histórico de teste em `greenmail/historico.pdf`. Essa etapa é independente da medição de RAM.

## Outra validação em estação limpa

O script `iniciar-sandbox.ps1` permite reaproveitar o mesmo isolamento em um roteiro de instalação. Use duas pastas irmãs locais dentro de uma pasta nova em TEMP. Na entrada coloque apenas os binários e dados sintéticos necessários, com o roteiro `instalacao.ps1` em UTF-8 com BOM para o Windows PowerShell da máquina descartável. A saída deve estar vazia.

```powershell
./tools/correio-laboratorio/iniciar-sandbox.ps1 -Entrada $entrada -Saida $saida -Roteiro instalacao.ps1
```

O convidado lê `C:\Lab` sem permissão de gravação. O script de teste deve preparar o perfil descartável em seu diretório temporário e escrever somente evidências em `C:\Saida`. A entrega de `concluido.txt` e a saída com código zero sinalizam sucesso. Em caso de erro, grave `falha.txt` e encerre com código diferente de zero. O inicializador preserva qualquer Sandbox existente e encerra apenas a que ele próprio criou.
