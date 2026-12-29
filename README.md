# Editor de Relatórios PMVNI

Em **Imóveis**, use **Lugares** para buscar um estabelecimento ou filtrar uma categoria. Selecione o resultado para ver a posição, as fontes e a situação do modelo. Use **Ver no 3D** para mudar de vista. Ao selecionar uma edificação ou lote no mapa 2D, o botão **Street View** junto a Camadas e Satélite abre a vista de rua disponível no Google Maps. Veja o [levantamento urbano e suas limitações](docs/auditoria/reconstrucao-urbana.md).

Aplicativo do Windows para a análise de projetos da Secretaria Municipal de Obras de Venda Nova do Imigrante/ES. Nele o analista:

- abre e revisa os relatórios técnicos de análise;
- pede análises com os anexos do processo pelo ChatGPT, Claude ou Antigravity, usando os plugins do kit PMVNI.
- emite despachos de correção e de aprovação (o próprio Editor emite; não há plugin de despacho);
- consulta a legislação e os imóveis da base QGIS;
- acompanha a tramitação dos processos na planilha padrão.

Para ajustar o **mapa do relatório**, abra a seção de localização. Em **Mostrar no quadro do terreno**, marque os dados que devem aparecer no mapa. Desmarque todos para remover o quadro. As opções da tabela do imóvel são independentes. Confira a prévia, escolha **Aplicar mapa ao relatório** e salve. Se a base QGIS estiver indisponível, o relatório mantém o último mapa aplicado.

O Editor é distribuído em um único executável. A cópia instalada por `tools\instalar.cmd` recebe as atualizações pelas Releases do GitHub. A rotina de build atualiza a cópia de desenvolvimento em `Aplicativo\Editor de Relatorios PMVNI.exe`. As novidades de cada versão estão no [CHANGELOG.md](CHANGELOG.md).

Para instalar sem abrir o Editor nem alterar o acervo, use `tools\instalar.cmd -SemAbrir`. Se o Editor estiver aberto, o instalador interrompe a operação e preserva a sessão.

## Rascunhos de despacho

Em **Despachos**, clique em **Rascunhos** ao lado de **Novo despacho**. Durante a edição, o botão fica na aba **Despacho** da folha. Use **Retomar** para continuar ou **Descartar** para remover apenas a cópia local selecionada. O Editor pede confirmação antes de apagar.

As edições são salvas neste computador, com um rascunho por processo e tipo. Em **Sem processo**, há um rascunho por tipo. A lista mantém a escolha do relatório base, inclusive quando a edição começou sem relatório. A emissão concluída retira o rascunho correspondente. Se o Editor avisar que não conseguiu salvar, mantenha a edição aberta e confira o acesso à pasta de dados.

## Editar e revisar um despacho

Clique no texto da folha para editar. Os avisos em vermelho marcam o que ainda falta preencher. Enter confirma campos curtos, Tab muda de campo e Esc cancela a edição atual. As alterações aceitas chegam ao rascunho durante a edição. Para retomar, use **Rascunhos** na barra de Despachos.

No despacho de Aprovação, clique com o botão direito na frase do tipo de obra ou da área total e escolha **Editar parágrafo inteiro**. A marca entre aspas angulares representa o campo obrigatório. Se apagar a marca, posicione o cursor e use o botão de inserção antes de **Aplicar**. Edite o valor na própria folha.

## Editar relatórios de projetos

Clique em um item, linha de tabela, bloco de texto ou figura para abrir a janela do grupo. Para reabrir os campos da seleção, pressione F2 ou use o botão direito na folha. Valide a edição com o botão ✓. Ao fechar o grupo com alterações pendentes, escolha **Validar tudo** para incorporá-las ao relatório. Use **Salvar** para gravar o arquivo `.rpmvni`.

Na aba **Página Inicial**, o botão **Revisar com IA** abre dois comandos para o despacho inteiro. **Revisar com IA** recebe correções pontuais de gramática e ortografia. **Reescrever com IA** permite reformular a redação. Confira o resultado antes de emitir o documento. As observações sobre inconsistências ficam fora do texto. Use **Desfazer** para recuperar a versão anterior.

Para corrigir uma palavra sublinhada durante a digitação, abra o menu com o botão direito. Se a folha identificar a palavra mas omitir o texto das sugestões, o Editor consulta o corretor de português do Windows quando disponível. A troca depende da sua escolha e vale apenas para a palavra e a versão em que o menu foi aberto. Esse recurso dispensa chamadas de IA.

## Padrões da interface

Consulte o [manual dos elementos e das animações](docs/interface/manual-elementos.md) e o [prompt para ajustes pontuais](docs/interface/prompt-interface.md). As medidas e as bases de controle ficam em `src/Pmvni.App/Interface/Motor.xaml`. Uma variação visual deve herdar do padrão da família.

## Visualização

O zoom inicial dos documentos é 100%. Na transição para a versão 8.0.2, o antigo padrão **Ajustar largura** de Relatórios passa para 100%. A opção pode ser escolhida novamente em Ajustes. O zoom do visor não muda o tamanho da impressão.

Arraste o traço vertical interno para redimensionar os painéis laterais. Nos painéis nativos, o duplo clique restaura a largura original. Em PDF e CAD, recolher o painel libera a área para o documento.

Use **Miniaturas** para mostrar ou recolher a lista de páginas em **Emitir projeto aprovado** e no recorte de pranchas. No editor de figuras, a lista permite trocar de figura no mesmo relatório. O painel fica ao lado da área de pré-visualização. Ao mudar de página durante um recorte, faça uma nova seleção.

## Módulos (trilho à esquerda)

| Módulo | Para quê |
|---|---|
| Relatórios | Abrir, revisar e exportar em PDF o relatório técnico (`.rpmvni`); clicar num grupo da folha abre a janela de edição dele; Novo relatório pela IA |
| Despachos | Emitir despachos de correção e de aprovação no modelo do kit (Word e PDF, com assinatura digital conforme os Ajustes). A emissão de pranchas aprovadas gera uma via para coassinatura com o certificado pessoal do analista ou, na ausência dele, com o certificado institucional do setor |
| Processos | As pastas dos processos: relatórios, despachos, projeto e documentos |
| Legislação | Leis anexadas, leitura padronizada e citação |
| Acompanhamento de processos | A planilha de tramitação: resumo por status, tabela, edição e gravação na própria planilha |
| Imóveis | Consulta à base QGIS do município |
| Essencial, GPI e Alfresco | Sites do dia a dia, dentro do app |
| PDF | Selecionar uma região, medir, comparar pranchas e perguntar à IA pela faixa ou pelo campo de texto. A resposta fica na lateral, sem emissão de relatório |
| CAD | Inspecionar, editar e conferir desenhos |
| Alvarás | Consultar alvarás |
| E-mail | Ler, responder, pesquisar, classificar por responsável e salvar anexos em processos com o correio nativo |
| WhatsApp | Acessar o WhatsApp Web em um perfil separado |
| Gemini | Conversar com o Google Gemini sem sair do Editor |
| Ajustes | Preferências do editor, assinatura, pastas, módulos, legislação, e-mail, IA, kit e sistema |

Abra **Gemini** pelo primeiro botão da barra lateral, identificado pela estrela colorida em fundo azul, ou procure por ele com **Ctrl+K**. A página usa a mesma sessão do Google que **Gemini Web** em Ajustes. Se o Google solicitar, entre na sua conta. Você pode visitar outro módulo e voltar à conversa sem recarregar a página. A abertura do Gemini não envia dados do processo nem inicia uma análise. Para gerar um relatório, use **Novo relatório → Analisar com Gemini Web**.

Em **Ajustes › Geral**, escolha o módulo de abertura ou mantenha **Último usado**. Em **Ajustes › Módulos**, você pode inverter a ordem dos arquivos do processo e desativar o preenchimento automático do Acompanhamento. A busca manual continua disponível.

Em **Ajustes › Geral › Na próxima abertura**, você pode reduzir o uso de memória. Por padrão, os sites municipais abrem sob demanda. O contador do Essencial faz uma consulta temporária a cada cinco minutos quando o site está fechado. Ative **Pré-carregar sites municipais** para antecipar o login e a preparação do GED. O E-mail e o WhatsApp continuam iniciando em segundo plano por padrão. Se desativar uma dessas opções, as contagens e os avisos correspondentes começam quando você abre o módulo. O módulo escolhido como inicial sempre abre.

Os leitores de relatório e de lei só são iniciados ao abrir um documento. Em segundo plano, o Editor pede ao WebView2 que reduza a memória das páginas, mantendo as edições e os avisos do WhatsApp. No PDF, as miniaturas e o detalhe ampliado são refeitos ao voltar. Ao fechar um relatório ou sair do CAD sem desenho aberto, o Editor libera a página. Os navegadores auxiliares de composição, GPI e GED fecham após cerca de um minuto sem uso.

Os avisos vermelhos de erro ficam no registro técnico em `%LOCALAPPDATA%\EditorRelatoriosPMVNI\logs`. O arquivo `AVISOS.LOG` identifica a operação e a linha do código, sem copiar o conteúdo da tela. Ao atingir 1 MiB, o Editor guarda uma cópia anterior. Os detalhes das exceções continuam em `ERRO-*.TXT`. Confira o estado da gravação antes de fechar um documento. Os bloqueios de validação, as confirmações e os comandos de recuperação continuam ativos.

Depois de um minuto fora da tela, o Editor pede ao WebView2 que suspenda a página do portal municipal. O pedido espera o carregamento e o login terminarem e as janelas auxiliares fecharem. Ao voltar, o Editor retoma a página sem recarregá-la. O servidor do portal ainda pode exigir novo login. O WhatsApp e o E-mail ficam fora dessa suspensão.

O WebView2 ainda pode manter vários processos para renderizar sites e documentos. Em novas instalações, há um grupo de processos para documentos, Gemini e Leis.org e outro para sites municipais e WhatsApp, que aceitam extensões. Cada serviço mantém seu perfil e os documentos locais continuam em modo InPrivate. Após uma atualização, o Editor preserva as pastas de sessões anteriores do WhatsApp e do Leis.org, que podem manter grupos adicionais.

Em **E-mail**, use **Ctrl+K** para pesquisar. Por exemplo, `de:ana tem:anexo etiqueta:Urgente` combina remetente, anexo e etiqueta. Os cartões indicam a equipe e as categorias de cada mensagem. O símbolo de elo ou o texto **herdada** identifica o que vem do histórico. Trocar o responsável de uma resposta preserva o original. Use o selo do processo para localizar a pasta e **Salvar no processo** para escolher os arquivos.

Na primeira abertura da cópia instalada, o Editor 9.1 importa o perfil anterior do E-mail após verificar a cópia de segurança. Em **Ajustes › E-mail**, confira o relatório, as identidades, as assinaturas e as pastas. Use **Conectar conta** nas caixas ainda pausadas. Avisos e envios agendados dependem do Editor aberto. Consulte o [guia do correio](docs/correio.md) para configuração, recuperação e retorno à versão anterior.

Em **Ajustes › Legislação**, escolha o alcance da pesquisa e gerencie as leis anexadas. A pesquisa geral também encontra seções e opções dos Ajustes.

Em **Ajustes › Modelos da análise**, selecione o plugin do relatório. A pré-definição aplica o modelo e os níveis aos grupos e à auditoria de uma vez. Alterar só um grupo pode deixar a seleção como **Personalizada**. Cada plugin guarda as próprias escolhas.

Na mesma tela, escolha o modelo e o esforço para CAD e PDF de forma independente. As opções vêm de Codex, Claude e Antigravity. Confira o alcance e as fontes antes de enviar uma consulta. Para limitar o envio ao recorte, use **Somente seleção**.

Em **Novo relatório**, acompanhe a preparação, as 28 seções com evidência, os 15 grupos, a auditoria e a entrega. O percentual mede etapas verificadas e pode recuar em uma reabertura. Só chega a 100% quando o Editor confirma a entrega. O aviso **Entrega com conferência pendente** destaca onde ainda falta comprovação. A previsão de tempo usa o histórico do provedor ou o ritmo observado e exclui as pausas. A aba **Consumo** distingue os dados disponíveis em cada provedor.

No plano completo do ChatGPT, os pesos do indicador vêm de dez análises de projetos em PDF. A barra avança por registros do trabalho. Se a versão já conferida mudar, o painel identifica a revalidação e retira o visto antigo. Um controle ainda pendente fica fora da contagem de controles revistos. A data de protocolo sem comprovação fica indicada na capa para conferência.

Na revisão de um item, use **Ensinar à IA** para propor uma forma de conferir aquele assunto. Em **Ajustes › Inteligência artificial**, abra a **Central de conhecimento** para aprovar, recusar, suspender ou substituir uma orientação. Generalize a instrução e retire os dados do processo. Só as orientações aprovadas e ativas seguem para o grupo responsável nas próximas análises com aprendizado ligado.

Use **Importar histórico** para conferir as revisões vinculadas a comprovantes de despacho antes de salvar os indicadores agregados. Nos indicadores, examine os tamanhos das amostras e a origem dos dados. Uma retirada do despacho pode decorrer de uma escolha de redação ou do escopo do caso. As médias aparecem a partir de três medições válidas por provedor e versão. Entram nas médias apenas entregas em tentativa única com 15 grupos e revisão integral confirmados. A variação de cota em cinco horas inclui os demais usos da conta.

O visualizador 3D usa [estimativas complementares de altura e créditos do GlobalBuildingAtlas](src/Pmvni.Imoveis/Visor/ALTURAS.md). Trevos restituídos por imagem e calçadas ilustrativas servem à visualização. Confirme os dados em levantamento antes de usá-los em uma análise técnica.

## Guia rápido: Acompanhamento de processos

1. **Escolher a planilha.** Use "Escolher planilha…" na faixa ou Ajustes › Pastas e fontes de dados.
   - A planilha precisa seguir o modelo padrão, com a linha de cabeçalho que tem a coluna "Processo".
   - Com mais de uma aba, escolha a aba ao lado do título. O app lembra a aba pelo nome, então mudar a ordem das abas no Excel não troca a aba.
2. **Ver o andamento.** O resumo mostra quantos processos há em cada status (clicar num status filtra), a pizza e a aprovação.
   - O botão "Resumo" mostra ou esconde essa área.
   - Em telas baixas o resumo fica compacto sozinho, para a tabela não sumir.
3. **Encontrar um processo.** A caixa de pesquisa da barra de título filtra a tabela; "Filtrar" filtra por status, prioridade, aprovação e profissional.
   - As colunas Nº e Processo ficam fixas quando a tabela rola para o lado.
4. **Mudar um processo.** Clique uma vez na linha para abrir "Editar processo". Pelo teclado, escolha a linha com as setas e pressione Enter. O menu "…" (ou o botão direito) permite abrir a pasta e mudar status, aprovação e prioridade.
   - "Excluir processo" (ou Delete) tira o processo da planilha.
   - A data de Atualização vira hoje quando o status ou a aprovação mudam.
5. **Gravação.** Tudo é gravado direto na planilha, mexendo só nas células alteradas; formatação, listas, fórmulas e tabela ficam como estão.
   - Antes de cada gravação, uma cópia da planilha vai para a pasta de dados do app (as 15 últimas).
   - Se a planilha estiver aberta no Excel, a alteração fica guardada. O aviso "aguardando gravação" mostra o que falta, e o app grava sozinho quando a planilha for liberada (ou em "Gravar agora"), mesmo que o app seja fechado e aberto de novo.
6. **Preenchimento automático.** "Detectar local e autor" busca o local e o autor do projeto nos relatórios, na consulta QGIS e no carimbo das pranchas.
   - Só preenche célula vazia: nunca troca o que foi digitado.
   - A janela "Editar processo" mostra de onde veio cada valor preenchido automaticamente.

## Guia rápido: anexos compactados no Novo relatório

1. Em Relatórios › Novo relatório, escolha o processo (passo 1) e arraste os arquivos ou use "Anexar arquivos…" (passo 2).
2. Arquivos `.zip`, `.rar` e `.7z` são abertos pelo app. Cada arquivo de dentro vira um anexo, agrupado sob o nome do compactado.
   - O destino de cada um segue a regra do kit: matrícula, ART/RRT, requerimento, certidões e outros documentos vão para DOCUMENTOS; pranchas, DWG e o resto vão para o projeto.
   - Confira o destino na linha e troque se precisar.
3. Compactado grande pode demorar: "Cancelar abertura" para a abertura.
4. O app recusa e avisa quando o compactado:
   - tem senha;
   - está corrompido;
   - passa de 4 GB ou de 3.000 arquivos;
   - tem caminhos que saem da pasta.

   Arquivos com o mesmo nome dentro do compactado entram como "nome (2)".
5. Nada é copiado antes de "Analisar". A cópia vai para a pasta do processo e o arquivo original não muda.

## Para quem desenvolve

- **Código:** `src` (WinUI 3, .NET 10). **Testes:** `tests`, com `dotnet test EditorRelatoriosPMVNI.sln -c Release -p:Platform=x64`. Os projetos portáveis usam `net10.0` sem RID; os testes Web herdam `win-x64`.
- **Testes com o kit de desenvolvimento:** defina `PMVNI_KIT_RAIZ` para `%OneDriveConsumer%\PMVNI\SIDNEY JUNIOR\KIT DE TREINAMENTO DE IA (PMVNI)` ao executar `tests/Pmvni.Agentes.Testes` e `tests/Pmvni.Revisao.Testes`.
- **Build e publicação.** Execute `powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\build-release.ps1`. A [rotina de liberação](docs/auditoria/liberacao.md) seleciona testes pelo que mudou desde a última publicação e pelas dependências do Editor e do kit. Use `-SomentePlano` para revisar a seleção, `-SomenteTestes` para executar sem empacotar ou `-SuiteCompleta` para solicitar todas as suítes. `-SemGitHub` mantém a build local e `-SemLimpeza` preserva os relatórios. Com os respectivos programas disponíveis, defina `$env:PMVNI_TESTES_WORD='1'` para os testes do Word e `$env:PMVNI_TESTES_LIBREOFFICE='1'` para os do LibreOffice.
- **Reenvio de build validada:** `$v = Get-Content '.\Aplicativo\build-validada.json' -Raw | ConvertFrom-Json; & .\tools\publicar-github.ps1 -Exe '.\Aplicativo\Editor de Relatorios PMVNI.exe' -Compilacao $v.Compilacao`. O script exige o comprovante da build e confere o SHA-256 antes de criar a etiqueta e a Release. Uma compilação já publicada não é reenviada.
- **Notas técnicas:** [docs/notas-tecnicas.md](docs/notas-tecnicas.md). **Auditoria e pendências:** [docs/auditoria/plano.md](docs/auditoria/plano.md).
- **Telas para conferência:** o modo de captura (`tools\capturar-janela.cmd`, aberto pelo Explorador) grava um PNG de cada tela em `tests\saida\captura`.

### Instalador nativo do kit

O projeto `src/Pmvni.Kit` gera a janela WinUI 3 independente do Editor. Para gerar o executável único x64, use `dotnet publish src/Pmvni.Kit -c Release -p:Platform=x64 -o artifacts/kit-nativo`. Copie `Pmvni.Kit.exe` como `INSTALAR_KIT_PMVNI.exe` na raiz do kit mestre. O motor `00 - INDICE DO KIT/instalador.ps1` acompanha o kit. A janela e o Editor leem os eventos JSONL desse motor. Para testar sem configurar a estação, use `--janela --teste-raiz "<pasta isolada>" --kit-local "<kit>" --processos "<pasta de teste>"` no executável. Em automações, use `--nao-interativo` e aguarde o código de saída.
