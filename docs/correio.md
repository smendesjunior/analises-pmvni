# E-mail no Editor 9

## Primeira abertura

Abra **E-mail** na barra lateral. Se já usava o correio do Editor, confira as contas importadas. Em uma estação nova, escolha **Adicionar conta**. Cada conta tem acesso, pastas, identidades, assinaturas e etiquetas próprios. Contas com endereços semelhantes permanecem separadas.

Cada perfil sincroniza em uma janela do Editor por vez. Se outra janela já estiver usando o E-mail, trabalhe nela ou feche-a e escolha **Tentar abrir e-mail novamente**. Os demais módulos continuam disponíveis nas outras janelas.

Um clique seleciona uma mensagem. Para ler, dê dois cliques ou pressione **Enter**. Para selecionar várias mensagens sem abrir a leitura, marque as caixas ao lado dos contatos. A caixa do cabeçalho seleciona as linhas já carregadas. Para mover, arquivar, excluir ou aplicar etiquetas em conjunto, selecione mensagens da mesma conta. Ao chegar ao fim da lista, a próxima página carrega automaticamente. O botão **Carregar mais** continua disponível.

Para usar o menu em várias mensagens, clique com o botão direito em uma das linhas marcadas ou pressione **Shift+F10** nela. Confira a quantidade na janela de destino. Ao clicar fora das linhas marcadas, o comando vale só para aquela mensagem. As ações de conversa inteira têm opções próprias.

Na janela de escrita, escolha a conta e a identidade em **De**. Se a conta estiver desconectada, use **Conectar**. Ao trocar de conta, confira a assinatura antes de enviar. O rascunho salvo na conta anterior permanece nela. O cartão institucional usa a imagem original com altura de referência de 6 cm e largura proporcional. A exibição se adapta ao espaço disponível.

### Armazenamento e recuperação

O Editor consulta as mensagens no servidor IMAP. Os arquivos de trabalho são temporários. As configurações, os rascunhos e os envios pendentes ficam no cofre do Windows. Anexos que você salva permanecem na pasta escolhida.

O Editor não copia o perfil antigo. Se houver itens registrados no cofre de uma versão anterior, abra **Ajustes › E-mail › Recuperar itens locais** para consultar a cópia existente.

### Acesso ao servidor

Para o domínio municipal, a configuração sugerida usa `email-ssl.com.br`, o endereço completo como login, IMAP 993 e SMTP 465 com TLS direto. Na configuração manual confirme os servidores, as portas e o método de autenticação indicado pelo provedor. Testar a conexão dispensa o envio de uma mensagem. O Editor rejeita certificados inválidos.

Para o Gmail, informe o endereço ou escolha **Conectar conta** em uma conta importada. Clique em **Entrar com o Google**. O navegador padrão abre a página do Google. Escolha a mesma conta, autorize o acesso ao Gmail e volte ao Editor. O Editor verifica o recebimento e o envio antes de salvar a autorização.

No primeiro acesso pelo Google, conecte o computador à rede da Prefeitura. O Editor procura o cadastro do aplicativo nas unidades da Engenharia e nos endereços do servidor, inclusive quando a unidade Z: está indisponível. Ele verifica o SHA-256 e guarda uma cópia privada protegida pelo Windows para o usuário atual. Depois disso, só é preciso ter acesso à internet. O login funciona independentemente da instalação e da atualização do kit.

A TI pode substituir o [cliente Google para desktop](https://developers.google.com/identity/protocols/oauth2/native-app) do Editor com a [permissão de correio IMAP e SMTP](https://developers.google.com/workspace/gmail/imap/xoauth2-protocol). Use o JSON de aplicativo para computador baixado do Google Cloud, com o objeto `installed`. Coloque-o em `%ProgramData%\PMVNI\google-oauth-desktop.json` para a estação ou, na ausência desse arquivo, em `%LOCALAPPDATA%\PMVNI\google-oauth-desktop.json` para o usuário atual. Restrinja o acesso ao arquivo. A troca do cadastro distribuído exige atualizar a impressão no Editor. Mantenha o JSON fora do Git e das publicações externas. Cada conta exige autorização individual no navegador. Se o aplicativo dispensar o segredo, a TI pode definir `PMVNI_GOOGLE_CLIENT_ID` e reabrir o Editor. O cadastro manual em **Configurações avançadas** tem prioridade sobre a variável de ambiente, que tem prioridade sobre os arquivos.

Quando a conta permitir, **Configurações avançadas › Acesso ao Gmail › Senha de app do Google** oferece outra forma de conexão. Clique em **Criar senha de app no Google** e use o código de 16 caracteres. O Google exige [verificação em duas etapas](https://support.google.com/accounts/answer/185833?hl=pt-BR) para essa opção. A senha comum do Gmail não serve.

O fluxo da Microsoft oferece autorização por código de dispositivo. O cofre do Editor é protegido para o usuário atual do Windows.

Em **Quem salva em Enviados?**, escolha **O provedor já salva** quando o serviço fizer o arquivamento. Use **O Editor deve salvar** somente quando o provedor não criar a cópia. Na dúvida, mantenha **Verificar e pedir confirmação**. O Editor procura a mensagem no servidor antes de acrescentar outra cópia.

## Ler e trabalhar em equipe

- **Não lidos**. A lista mantém as conversas com mensagens não lidas em um grupo no topo, inclusive na Entrada unificada. As pastas carregam os não lidos primeiro. Em buscas, o Editor reagrupa os resultados à medida que chegam. A ordenação escolhida vale dentro de cada grupo.
- **Processos**. O nome do contato aparece em verde e negrito. Quando o assunto identifica um processo ou a prévia traz uma referência explícita sem ambiguidade, clique no número verde abaixo do nome para abrir a pasta. As etiquetas aparecem em maiúsculas e mantêm o nome cadastrado.
- **Balões**. Recebidos aparecem em azul à esquerda e enviados em verde à direita. A posição e o texto da direção continuam visíveis em alto contraste.
- **Organizar o espaço**. Arraste os divisores entre pastas, lista e leitura. Use as setas com o divisor em foco. Dois cliques restauram a medida padrão. Em **Exibir** há opções de densidade, entrada unificada, ordem e leitura ampla. Janelas estreitas mostram uma área por vez.
- **Conversa**. O Editor abre os cartões já encontrados e confere as demais referências em segundo plano. A linha de progresso sob o assunto desaparece ao terminar. **Novas mensagens** mostra o restante sem interromper a edição. Uma falha na consulta deixa o aviso de histórico parcial. Para abrir o processo, clique no número verde da mensagem ou do assunto de uma nova mensagem. Se aparecerem duas pastas, escolha o nome correto.
- **Prévias na lista**. Na densidade normal, o Editor usa a prévia enviada pelo servidor. Quando falta, aguarda o fim da rolagem e solicita só o começo do texto das mensagens visíveis. A consulta não marca a mensagem como lida. Em modo compacto, o espaço fica disponível para mais linhas.
- **Conversas**. O horário, a direção e a conta identificam cada mensagem. O botão de resposta abre a edição junto ao histórico. Enter cria uma linha. Use o comando de envio para concluir. A expansão para janela preserva o conteúdo em edição.
- **Etiquetas**. A lista mostra a equipe abaixo do assunto. No menu do botão direito, **Etiquetas desta mensagem** altera apenas o e-mail clicado. **Etiquetas das mensagens marcadas** altera o lote da mesma conta. **Etiquetas da conversa inteira** inclui as respostas em outras pastas. No cartão, use **Etiquetas** para decidir entre a mensagem e a conversa inteira. O elo e o texto **herdada** indicam o que veio de outras mensagens. Um responsável explícito prevalece sobre os responsáveis herdados. Uma categoria herdada continua visível. No filtro, **Todas** limpa somente o responsável.
- **Etiquetas entre computadores**. A partir da versão 9.0.11, o Editor compartilha o nome, a cor, o tipo e a ordem das etiquetas na mesma conta. O Editor consulta a conta ao conectar, ao salvar, ao atualizar as pastas e a cada 20 segundos com o E-mail aberto. A corrente indica uma etiqueta herdada de outra mensagem da conversa. Se ficar sem rede, guarda a edição localmente e tenta de novo ao reconectar. Em **Gerenciar etiquetas**, edite a etiqueta em uma estação e use **Atualizar pastas** na outra para consultar a mudança. A partir da 9.0.12, mudar só a cor mantém, por exemplo, o nome que outra pessoa alterou enquanto o formulário estava aberto.
- **Novas mensagens**. A aba de etiqueta aberta incorpora as mensagens recebidas da conta, inclusive respostas que herdam a etiqueta do histórico carregado. Se a consulta for interrompida ou ficar incompleta, use **Atualizar** para conferir as pastas novamente.
- **Servidor**. A pasta técnica cujo nome começa com `PMVNI-Etiquetas-v1-` fica oculta no Editor e pode aparecer em outros clientes. Preserve essa pasta para manter o catálogo compartilhado. A atribuição de etiquetas às mensagens depende das permissões e do suporte a palavras-chave ou marcadores do provedor. A seleção de **Meus processos** é individual por estação.
- **Mensagens da etiqueta**. Clique na etiqueta na lateral para consultar as pastas da conta, incluindo mensagens antigas e respostas que herdaram a marca. Os lotes chegam automaticamente. O número ao lado da etiqueta conta as mensagens não lidas. Se a consulta ficar incompleta, use **Atualizar** para repetir.
- **Pesquisar**. Ctrl+K ou Ctrl+F abrem a pesquisa de e-mail. Enter executa e Esc fecha o campo. Combine termos como `de:ana tem:anexo etiqueta:Urgente`, `processo:3210/2026 arquivo:parecer.pdf` ou `é:não-lido é:estrela`. Escolha pasta, conta ou todas as contas na busca avançada. **Carregar mais** percorre os resultados restantes. A cobertura depende das contas conectadas e dos metadados já disponíveis para calcular heranças.
- Em **Ajustes › E-mail › Meus processos**, deixe **Acompanhar automaticamente** ligado e use **Escolher analista**. Se já escolheu as etiquetas de analista, o acompanhamento começa sozinho. Cada conta precisa da própria seleção. Você também pode começar em **Favoritos › Acompanhar**.
- **Aguardando resposta** e **Acompanhar** mostram os envios identificados na pasta Enviados com número do processo, etiqueta de analista da conversa e destinatário diferente de suas identidades em Para ou Cc. Uma nova mensagem sua reinicia o prazo. Uma resposta externa identificada na conversa encerra a espera. Avisos automáticos reconhecidos e mensagens para si mesmo ficam de fora.
- O lembrete aparece neste computador depois de **5 dias úteis** a partir do dia seguinte ao envio, na mesma hora local. A contagem pula fins de semana e feriados recorrentes nacionais, estaduais do ES e municipais de Venda Nova do Imigrante. Pontos facultativos contam como dias úteis. O Editor não envia cobranças.
- A coluna **Sem resposta** mostra os dias corridos desde o último envio e os dias úteis já completos. As conversas com maior espera vêm primeiro. Clique na coluna para inverter a ordem. Em janelas estreitas, os dias aparecem na linha do e-mail. O total ao lado de cada favorito conta conversas. Um prazo manual sem espera aparece em **Acompanhar** sem contador de dias.
- Mantenha o Editor aberto, a conta conectada e os avisos habilitados. O Editor confere os envios ao conectar, após enviar e a cada cinco minutos. Atualiza os contadores na tela a cada minuto e revê o histórico antes de alertar. Ao ativar ou atualizar, recupera os envios antigos em lotes, sem disparar avisos de prazos vencidos antes do início do acompanhamento. Ao reabrir, retoma de onde parou.
- Na barra de **Acompanhar** e **Aguardando resposta**, use **Filtrar** para acessar **Busca avançada** ou **Salvar pesquisa**. O menu de ordenação permite voltar a **Sem resposta** depois de ordenar por outro campo.
- Para definir uma data e hora próprias, clique com o botão direito em uma mensagem e escolha **Acompanhar com prazo**. Esse prazo tem prioridade e permanece mesmo após uma resposta. Em **Conversa neste computador**, use **Encerrar acompanhamento automático** para interromper a espera atual ou **Aguardando resposta** para marcar uma conversa manualmente. Desligar a opção nos ajustes preserva os prazos manuais.
- **Outras vistas**. Com anexos usa a estrutura da mensagem. Adiados reúne as conversas ocultas até uma data. Fixar, silenciar e adiar são escolhas locais. As regras locais atuam enquanto o Editor está aberto.
- **Meus processos**. Clique com o botão direito na pasta e use **Escolher analista**. Selecione as etiquetas de responsável das contas desejadas. A faixa de filtros indica a escolha, que também fica disponível em **Ajustes › E-mail** neste computador. A vista combina o número do processo no assunto com as etiquetas da mensagem, incluindo as herdadas na conversa carregada. Sem etiquetas selecionadas, aparecem os processos de todos os responsáveis. Cada conta mostra os resultados à medida que as pastas respondem. Para buscar além do lote carregado ou retomar uma pasta que demorou, use **Continuar pesquisa**. A pesquisa livre continua independente.
- **Voltar**. Entre novamente pelo trilho para ir à Entrada. As abas de conversa, busca e anexos permanecem disponíveis na sessão. As notificações levam à mensagem identificada pelo aviso.

## Pessoas, Agenda, Tarefas e Conversa

Use **Navegação** na faixa do E-mail e confira a conta ativa antes de importar ou editar dados.

- Em **Pessoas**, pesquise contatos e grupos, importe ou exporte vCards e revise os endereços antes de usar um grupo no compositor. Uma alteração no contato também atualiza os grupos que o identificam pelo vínculo. Um endereço digitado diretamente no grupo continua independente.
- Em **Agenda** e **Tarefas**, importe um arquivo de calendário, confira a data e o fuso do compromisso e acompanhe o período desejado. **Concluir** e **Reabrir** alteram a situação de uma tarefa. Editar o título conserva o progresso.
- Para sincronizar, abra **Provedores** na área correspondente. Informe o endereço HTTPS da coleção CardDAV para contatos ou CalDAV para compromissos e tarefas. Abra **Provedores** novamente para atualizar. Um calendário ICS por HTTPS serve para consulta. Para consultar um diretório, use o endereço LDAPS com a base de pesquisa. Itens identificados como locais ficam neste computador.
- **Conversa** abre as mensagens instantâneas. Escolha o perfil IRC ou XMPP, o servidor e a opção de TLS indicada pelo provedor. Use **Conectar** e **Nova conversa** para falar com o contato ou entrar na sala. **Histórico** consulta os registros locais preservados. As respostas de e-mail continuam na aba da respectiva mensagem.

## Enviar e conferir

Revise a identidade, os endereços, os anexos e o assunto. Use Cco para ocultar destinatários dos demais. A assinatura institucional identifica o analista no corpo da mensagem. A assinatura digital verifica a autoria e a integridade do conteúdo. Para S/MIME, confira os certificados de e-mail no Windows. Para OpenPGP, abra **Gerenciar › Chaves OpenPGP** na conta, importe sua chave pessoal protegida e as chaves públicas necessárias. Confira a impressão digital com cada contato por um canal independente. Selecione o método em **Identidades, assinaturas e certificados**. O Editor aceita PGP/MIME. A chave pessoal e a senha da instalação anterior precisam ser fornecidas pelo titular.

Em **Novo e-mail**, use **Formatação** para mostrar ou ocultar os controles de texto, links, listas, tabelas e imagens. Clique em **Anexar**, arraste ou cole os arquivos. A faixa mostra o nome e o tamanho de cada arquivo e pode exibir uma miniatura se a imagem ou o PDF couber no limite da prévia. Com vários anexos, clique no contador para comparar a posição e o tamanho em bytes. **Remover** retira o item escolhido da mensagem e conserva o arquivo no disco.

Os rascunhos são gravados no servidor. Se a conexão falhar, o Editor informa que há uma recuperação pendente neste computador. Reabra **Pendências** antes de abandonar a estação. O atraso de **Desfazer envio** termina antes da submissão SMTP. Um agendamento depende da conexão e do Editor aberto. Se o horário passar com o Editor fechado, revise a mensagem ao retornar.

| Aviso | O que fazer |
| --- | --- |
| Enviado. Cópia em Enviados pendente. | Confira a pasta em **Pendências**. A nova tentativa de arquivamento não repete o envio. |
| Envio a confirmar | A conexão caiu sem confirmação suficiente. Confira Enviados e os destinatários. Preparar outra mensagem exige revisão e pode resultar em duplicidade. |
| Aceite parcial | Confira os endereços recusados. Em caso de queda, aguarde a conferência de Enviados e consulte os demais destinatários. Se todos os demais confirmarem, use **Recebido** e trate as recusas. Antes de preparar outra mensagem, retire quem já recebeu. |
| A pasta mudou | Atualize a lista. Uma referência da geração anterior não pode ser usada para gravar alterações. |

Em **Ajustes › E-mail** escolha os avisos do Windows, o som e a exibição opcional de remetente e assunto. A exibição de remetente e assunto no aviso fica desativada por padrão. Verifique também as permissões de notificações do Editor no Windows. Em **Ajustes › Geral › Na próxima abertura** escolha se o correio inicia em segundo plano. O monitor encerra com o Editor.

## Documentos do processo

Na conversa, a faixa horizontal reúne os anexos. Use as setas para percorrê-los. O menu de cada arquivo reúne suas ações. O PDF abre em uma aba, e o visor de imagem permite avançar ou voltar entre as imagens.

O selo do processo vem do assunto de cada mensagem. Clique ou use Enter ou Espaço. Quando houver mais de uma pasta candidata, escolha pelo número e pelo nome. Use **Salvar no processo** para escolher anexos, processo e subpasta. Arquivos homônimos ganham um nome livre. **Desfazer** verifica o conteúdo da cópia e mantém arquivos alterados posteriormente.

Para preparar um envio a partir de Relatórios, Despachos ou Processos, use **Enviar por e-mail**, escolha os arquivos e revise o compositor. **Exportar todo o histórico em PDF** reúne as mensagens por conta e pasta com marcadores. Os anexos são relacionados pelo nome. Para imprimir uma mensagem, use o menu do cartão. Uma exportação interrompida não publica o PDF incompleto.
Se algum envio ficar pendente, consulte **Pendências** antes de repetir a operação.
