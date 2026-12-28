# Transição do kit para o correio nativo

O Editor 9 inclui o cliente de e-mail. O kit passa a fornecer somente os cartões institucionais em `06 - COMPLEMENTOS/Assinaturas/assinaturas.zip`. O arquivo tem uso interno. Mantenha o pacote e a reserva em pastas de acesso restrito, fora do repositório, dos anexos públicos de release e dos relatórios de teste.

## Escopo e fonte dos dados

A fonte de publicação é a árvore física do kit mestre. O programa `INSTALAR_KIT_PMVNI.exe` abre `00 - INDICE DO KIT/instalador.ps1`, conforme `src/Pmvni.Kit/App.xaml.cs`. O gerador oficial `00 - INDICE DO KIT/atualizar-indice.mjs` mantém o inventário `indice_do_kit.json` e as contagens de `INDICE_DO_KIT.md`. Os arquivos são identificados por caminho, tamanho, data e SHA-256. O índice não contém a própria soma. O espelho calcula esse hash separadamente.

O motor de 13/12/2026 foi revisto em 28/12/2026 para preservar o modo de cópia e reconhecer os caminhos da Engenharia e a instalação do Codex pela Store. Os hashes das duas fontes estão fixados em `indice.mjs` e `ensaio.ps1`. Se alguma delas mudar, reveja as funções de publicação, cópia, geração e validação antes de atualizar esses valores.

Quando a estação em modo `copia` está sem fonte ou aponta para a própria cópia, o reparo guarda os arquivos diferentes ou ausentes no índice publicado em `%LOCALAPPDATA%\PMVNI\removidos\<data>`. Os caminhos curtos ficam na pasta `KIT-<id>`. Quando o destino atingiria 240 caracteres, o instalador preserva o caminho relativo dentro de `KIT-<id>-longos.zip`. Para recuperar um desses arquivos, abra o ZIP indicado no registro e extraia o item para uma pasta curta fora do kit. O instalador relê a cópia de segurança e compara o SHA-256 de cada arquivo antes de iniciar a sincronização. Se a conferência falhar, os originais permanecem na estação.

| Mudança no mestre | Resultado |
|---|---|
| Retirar o conjunto anterior de `06 - COMPLEMENTOS/Correio` | Guardar, fora do mestre, os seis arquivos indexados. São `Aplicativo.zip`, `Aplicativo.sha256`, `Como usar.txt`, `Correio.ps1`, `Instalar correio.cmd` e `Reverter correio.cmd`. |
| Acrescentar `06 - COMPLEMENTOS/Assinaturas/assinaturas.zip` | Uma entrada `MANTER (RESTRITO)`, sem nomes de pessoas no índice. O arquivo contém `assinaturas.json` e de 1 a 64 PNG numerados dentro de `assinaturas/`. |
| Atualizar `LEIA-ME.md`, `INDICE_DO_KIT.md` e `indice_do_kit.json` | Orientar a importação na escrita de e-mail, corrigir a contagem e registrar os novos hashes. O inventário perde cinco entradas, seis a menos em `REVISAR` e uma a mais em `MANTER (RESTRITO)` na base auditada. |
| Preservar o restante | Permanecem os plugins, modelos, bases, certificados, instalador e gerador. As pastas de perfil, correio local e instalação de aplicativos ficam fora do kit. |

O botão de importação consulta essa pasta em `PainelDeEscrita.Arquivos.cs`. A leitura de dados de um perfil antigo é independente dessa importação. `tools/instalar.ps1` e `src/Pmvni.App/Recursos/atualizar-kit.ps1` chamam o instalador do kit. `tools/publicar-github.ps1` mantém o campo de transição do manifesto 8.x com o SHA-256 do executável único. `tools/impacto-kit.mjs` acompanha plugins e modelos. Guarde o recibo da preparação e os hashes de assinaturas e do índice separadamente. A referência ao pacote anterior em `tools/correio-laboratorio/comparar.ps1` atende à medição isolada da versão 8.

## Ensaio reproduzível e isolado

Se a própria cópia ficou cadastrada como fonte, a atualização completa busca o kit da Engenharia e guarda os arquivos locais diferentes em %LOCALAPPDATA%\PMVNI\removidos antes de sincronizar. O ensaio também verifica essa reserva e a preservação das origens personalizadas.

Use Windows, PowerShell 7.5 ou superior e Node.js com suporte a módulos ES. Copie somente `instalador.ps1` e `atualizar-indice.mjs` das fontes revisadas para uma pasta em `TEMP`. Defina `$codigo` como o caminho absoluto dessa cópia. Todos os demais arquivos do ensaio são fictícios. O laboratório não lê o kit instalado, perfis ou cartões reais.

```powershell
$evidencia = & .\tools\kit-correio\ensaio.ps1 -Codigo $codigo
$evidencia | ConvertFrom-Json | Select-Object total, incremental, completo, indices
```

O teste extrai pela árvore sintática funções específicas de `instalador.ps1`, usa o gerador oficial e executa as rotinas de espelhamento e de cópia com Robocopy em uma pasta temporária exclusiva. As sondas de rede são substituídas por verificações de caminho. O programa principal, a interface do instalador, os agendamentos e as conexões a servidores ficam fora do ensaio. O JSON retornado registra as provas individuais, os hashes das fontes e os resultados da ida e da reversão. Esses hashes de índices sintéticos servem apenas para comparação dentro de cada ensaio.

## Ordem de atualização do Editor 8.7.11 para o 9

1. Conclua as alterações e grave o commit de entrega **antes** de gerar `build-validada.json`. Use a rotina de validação `tools/build-release.ps1 -SemGitHub` e confira a versão, a compilação e o SHA-256 do executável gerado. Registre também a versão e o SHA-256 da cópia de uso já instalada. `tools/instalar.ps1` baixa a Release marcada como mais recente, inclusive com `-SemAbrir`. Antes de publicar a versão 9, essa rotina pode instalar novamente a versão 8 ou manter a cópia anterior.
2. Revise os destinos, reserve as versões anteriores fora das árvores sincronizadas e conclua a preparação do mestre. A tarefa automática de atualização pode propagar as mudanças a cada 15 minutos. A tarefa de espelho também pode publicar a cada 30 minutos, ao iniciar a sessão ou ao conectar à rede. Mantenha curto o intervalo entre a preparação, o espelhamento, a atualização da estação e a publicação da versão 9 já validada.
3. Use **Espelhar** e **Atualizar kit** pelo Explorer e confira cada destino, como descrito abaixo. Publique o mesmo executável pela rotina `tools/publicar-github.ps1`. Confirme a Release, a etiqueta, o manifesto do link fixo, o tamanho e o SHA-256. A publicação pode concluir enquanto o link fixo ainda informa a compilação anterior. Depois que o link apontar para a nova compilação, confirme a atualização da cópia de uso e a versão em execução após reiniciar o Editor.

O atualizador 8.7.11 exige `Components` antes de iniciar o download. Ele confere e troca o executável e só então tenta sincronizar o complemento anterior. Nesse momento pode anunciar uma pendência em **Ajustes › Kit PMVNI** ao mesmo tempo em que informa que a versão 9 está instalada. Reinicie o Editor, confira a versão e investigue qualquer pendência que continuar visível. A versão 9 usa `Plugins` no manifesto e já contém o correio. A cópia de desenvolvimento não se atualiza automaticamente.

No intervalo de transição, a abertura direta do e-mail na versão 8.7.11 ainda admite uma instalação local anterior íntegra se o pacote do kit estiver ausente. Uma instalação incompleta ou nova da versão 8 perde a fonte necessária para preparar o módulo. Preserve o perfil, a instalação existente, o cofre nativo e a reserva do kit até confirmar a migração. Se for necessário retornar à versão 8, restaure e confira o kit compatível antes de voltar o Editor. A reversão do kit preserva os dados de usuário e não desfaz operações de servidor.

## Preparação local com reversão

Faça a preparação **somente com a entrega completa e validada**. A tarefa automática do espelho poderá publicar o novo conteúdo assim que a trava for liberada. O computador do mestre precisa ter a pasta de controle do espelho. Evite edições concorrentes em outras estações ou na nuvem.

Use caminhos absolutos em discos locais. Atribua a `$mestre` a raiz do kit mestre, a `$zip` o pacote de dados aprovado para distribuição e a `$reserva` uma pasta nova privada, fora do kit, na mesma unidade do mestre. O comando padrão não grava arquivos.

```powershell
$revisao = & .\tools\kit-correio\preparar.ps1 -Kit $mestre -Assinaturas $zip
$revisao | Format-List
```

Confira `SIMULADO` e os hashes do índice e do pacote contra os aprovados para distribuição. A ferramenta verifica o formato do ZIP sem extrair seu conteúdo, a lista exata dos seis arquivos, o hash publicado do pacote antigo, a unicidade das entradas e a estabilidade do inventário. A conferência do gerador usa o modo oficial `--simular`. Caso indique mudanças preexistentes, investigue as alterações separadamente. Um código de saída zero do gerador pode acompanhar a situação `COM_PENDENCIAS`. O gerador desta revisão inclui em `json_sem_pdf` as referências licenciadas do Editor. A transição reconhece apenas os índices de norma com hash conferido, `modo` igual a `referencia_licenciada`, `pdf_no_kit` falso, sem páginas e sem dispositivos, na pasta de importação do Editor. O original licenciado continua fora do kit. Qualquer outra pendência ou alteração do inventário bloqueia a operação.

**Antes de efetivar a preparação**, identifique a raiz do espelho em `%LOCALAPPDATA%\PMVNI\espelho\config.json` e a raiz efetiva da estação pelos campos `kit_root`, `fonte` e `modo_kit` de `Documentos\PMVNI\instalacao.json`. Para cada destino existente, use `$destino` como caminho absoluto no comando abaixo. Se estiver na mesma revisão aprovada do mestre, acrescente `-Sha256Anterior $revisao.sha256Indice`. Sem o hash de origem, a inspeção verifica somente a coerência local.

```powershell
& .\tools\kit-correio\conferir-destino.ps1 -Kit $destino -AntesDaTroca
```

A inspeção lê o índice, o instalador, o gerador, os documentos da transição e todos os complementos. Ela não executa arquivos do destino. Arquivos com edições locais, itens avulsos, links e pastas duplicadas exigem revisão. Uma cópia anterior com seis arquivos do correio e nenhum outro complemento envolve 12 hashes. Verifique também se existem arquivos particulares nas demais pastas do kit, fora deste escopo. Preserve-os em local privado externo ao kit antes de sincronizar. A classificação `MANTER (RESTRITO)` é um metadado e não configura permissões de acesso.

```powershell
$opcoes = @{
    Kit = $mestre
    Assinaturas = $zip
    Reserva = $reserva
    Sha256 = $revisao.sha256Assinaturas
    IndiceEsperado = $revisao.sha256Indice
}
$feito = & .\tools\kit-correio\preparar.ps1 @opcoes -Modo Preparar
$ok = & .\tools\kit-correio\preparar.ps1 -Modo Conferir -Kit $mestre -Sha256 $revisao.sha256Assinaturas
if ($ok.sha256Indice -ne $feito.sha256Indice) { throw 'O índice mudou após a preparação.' }
```

A preparação toma a trava exclusiva `%LOCALAPPDATA%\PMVNI\espelho\estado.trava` usada pelo instalador. Cria a reserva dos documentos e o recibo `transicao.json`, prepara o ZIP e os documentos em separado, instala a nova pasta de dados e retira o pacote antigo por renomeação. Cada documento é trocado atomicamente no mesmo volume. O índice é o último. A operação completa é protegida pela trava local e pela reversão em caso de erro. O conjunto de arquivos não equivale a uma única transação do sistema de arquivos ou da nuvem.

Se o processo for interrompido, preserve a reserva e confira a situação antes de qualquer publicação. A reversão verifica os hashes antes de restaurar. Ela recusa sobrescrever edições posteriores. A operação seguinte afeta apenas o mestre local.

```powershell
& .\tools\kit-correio\preparar.ps1 -Modo Reverter -Kit $mestre -Reserva $reserva
```

## Entrega e verificações de destino

1. Abra `INSTALAR_KIT_PMVNI.exe` pelo Explorer na raiz do mestre e use **Espelhar** para o destino oficial configurado. Revise o horário e o resumo de `%LOCALAPPDATA%\PMVNI\espelho\ultimo.json`, os caminhos e o `indiceSha256` de `estado.json`, a ausência de `publicacao-incompleta.trava` e o registro em `logs`. Uma etapa `PULADO`, a indicação de servidor fora do alcance ou uma pendência do gerador requerem conferência mesmo com saída zero e `ok` verdadeiro.
2. Execute a conferência abaixo sobre a raiz do espelho. Compare os resultados com o recibo local. Prossiga somente depois de obter `CONFERIDO`. O diretório antigo pode restar vazio. O executável do instalador, o motor, o gerador, os dois documentos e o ZIP têm seus hashes conferidos contra o índice. O índice e o ZIP também são conferidos com as somas fornecidas diretamente pelo mestre. São sete hashes quando as assinaturas são o único complemento.
3. Abra pelo Explorer o instalador da estação e use **Atualizar kit**. Confira `Documentos\PMVNI\estado.json` e os registros da estação. Execute a mesma conferência na raiz efetiva da estação. Em `copia`, use o instalador da cópia local. Iniciar pelo compartilhamento mapeado ou ter o mestre local pode levar o instalador a usar `local`, sem atualizar a cópia. Em `espelho`, a atualização usa o mestre e também pode sincronizar o servidor novamente. Verifique o destino efetivo após cada execução.

```powershell
$recibo = @{
    Sha256Indice = $feito.sha256Indice
    Sha256Assinaturas = $feito.sha256Assinaturas
}
& .\tools\kit-correio\conferir-destino.ps1 -Kit $destino @recibo
```

No espelho, a passagem incremental exclui somente arquivos ausentes no mestre que constavam tanto do estado local quanto do índice publicado. No ensaio foram removidos os seis arquivos antigos e enviados quatro novos ou alterados. Um avulso ficou no servidor. Uma comparação completa pode remover também avulsos. Tanto a comparação completa quanto a incremental podem reaproveitar tamanho e data. Uma soma divergente exige revisão mesmo se o instalador não apontar mudanças. Antes de alterar um arquivo do servidor, o motor guarda a versão anterior sob `%LOCALAPPDATA%\PMVNI\espelho\anteriores`. A recuperação de uma falha parcial depende de outra passagem oficial e de nova conferência. Não altere o índice ou as travas para provocar uma nova passagem.

Em `copia`, o instalador usa Robocopy `/MIR /XJ`, inclusive para `06 - COMPLEMENTOS`. A pasta anterior `Complementos` é renomeada, desde que ambas as versões não coexistam. Arquivos particulares dentro da árvore sincronizada podem ser removidos, sem a reserva do espelho. A rotina do kit não desinstala a cópia privada anterior do correio nem remove o perfil ou o cofre em `%LOCALAPPDATA%\PMVNI\Correio`. O ensaio confirmou a preservação desses itens fictícios, inclusive na reversão. A migração de dados depende da revisão do usuário no Editor. Em caso de divergência, interrompa a entrega, preserve os itens inesperados e investigue a origem. Em caso de reversão após a distribuição, repita os modos oficiais e valide o retorno com `-AntesDaTroca -Sha256Anterior $revisao.sha256Indice`.
