# Secretaria de Obras e Serviços Públicos | Verificador de autenticidade

Cada PDF recebe um código único. O QR abre diretamente o resultado. Também é possível colar o código na [página de consulta](https://validador-obras.arquiteturavni.workers.dev/). O PDF fica no arquivo privado da Secretaria e a consulta dispensa o envio de arquivos.

**Dados públicos opcionais.** Quem tiver o QR ou o link poderá consultar o número da petição, o profissional responsável, o requerente, a data da aprovação e o aprovador, quando esses dados constarem do registro. Confira esses campos antes de publicar. Códigos antigos continuam funcionando no mesmo endereço, mesmo quando o registro informa apenas a situação das assinaturas.

| Resultado da consulta | Significado |
| --- | --- |
| **Código não verificado** | A consulta foi concluída e o código ainda não consta no registro. Se a emissão for recente, aguarde a atualização e consulte novamente. |
| **Código verificado** | A Secretaria registrou o código da aprovação ou do despacho. Para despachos, confira a data e o emitente. |
| **Demonstração** | O QR de amostra é sempre identificado como demonstração, sem valor oficial. |
| **Consulta indisponível** | O serviço falhou ao consultar o registro. A situação do código continua desconhecida. Tente novamente mais tarde. |

**Alcance da consulta.** O resultado confirma apenas a situação do código no registro. Uma cópia alterada pode exibir o mesmo QR. A consulta não comprova a integridade do PDF ou da prancha impressa nem a validade jurídica das assinaturas. Para conferir assinaturas ICP-Brasil, use o PDF original no [VALIDAR](https://validar.iti.gov.br/). A integração automática descrita no [guia do ITI](https://validar.iti.gov.br/guia-desenvolvedor.html) depende de acesso ao PDF, que a Secretaria mantém privado.

## Estação do Editor

1. Em **Ajustes › E-mail**, confirme que a conta `aprovacao.projetos@vendanova.es.gov.br` está ativa. O endereço da conta e o usuário IMAP devem corresponder a essa caixa. O Editor reutiliza a autenticação do módulo E-mail. Uma identidade alternativa de outra conta não dá acesso ao arquivo.
2. Em **Ajustes › Profissional e assinatura › Configurar QR…**, informe a chave de publicação de 64 caracteres hexadecimais recebida por canal privado e clique em **Salvar**. O Editor protege a chave com DPAPI para o usuário atual do Windows. As estações que atualizam os mesmos códigos devem usar a mesma chave.
3. Abra **Relatórios › Processos aprovados**. Pesquise pelo número ou requerente e escolha o processo. Clique com o botão direito numa via para abrir, salvar uma cópia, copiar o arquivo ou o nome, preparar um e-mail ou mover a via para a lixeira. Antes de enviar uma mensagem, confira os destinatários e o anexo.

O Editor organiza a pasta **PROCESSOS** por ano e processo. Na primeira gravação, reproduz a estrutura da pasta correspondente no computador ou na rede, sem copiar os demais arquivos. As pranchas ficam em **PROJETO › PROJETO APROVADO** e os despachos em **DESPACHOS › etapa**. As etapas antigas que ficavam na raiz do processo são agrupadas em DESPACHOS. Cada PDF é arquivado por IMAP como anexo de uma mensagem privada sem destinatários. A retenção depende da conta institucional. Mover o anexo para a lixeira não revoga o registro público.

## Emissão de despachos

O QR de 14 mm ocupa a posição do antigo brasão lateral, abaixo da inscrição vertical. Nos modelos, ele abre o verificador. Na emissão, o Editor coloca o código individual no DOCX e no PDF antes da assinatura. O DOCX continua editável. O código começa com `D-` e identifica uma única emissão. A página pública informa a data do despacho e quem o emitiu. Confira os dados em **Ajustes › Profissional e assinatura** antes de emitir.

Antes de gravar o PDF, o Editor protege a pendência no perfil do Windows. Depois de gravar, arquiva e confere o anexo no IMAP e registra o código. Se o registro ficar pendente, conserve o PDF e o recibo originais juntos. Abra **Ajustes › Profissional e assinatura › Atualizar QR de PDF…** e selecione o PDF exato. Outra estação pode retomar o registro quando o recibo traz a prova da emissão e a mesma chave estava configurada nos dois computadores. Sem essa prova, use o mesmo perfil do Windows e a pendência local. Uma cópia modificada ou reimpressa não corresponde à emissão.

## Emissão de projeto aprovado

1. Clique em **Emitir projeto aprovado** e selecione os PDFs. O Editor abre as pranchas diretamente para edição. Posicione o carimbo em cada PDF. A data do alvará e o número da petição são opcionais.
2. Clique em **Conferir pranchas** para revisar a prévia antes de assinar. O Editor gera um identificador próprio para cada PDF e inclui o QR automaticamente. Dois PDFs do mesmo processo recebem códigos diferentes. Confira as marcações e os dados públicos, clique em **Escolher pasta…** e confirme a emissão.
3. Escolha **Arquivar e registrar** para guardar a primeira via assinada na pasta institucional por IMAP. O Editor relê o anexo para conferir a cópia e só então publica o registro do código. Se escolher **Aguardar**, os PDFs ficam salvos localmente. Para concluir o registro depois, abra **Ajustes › Profissional e assinatura › Atualizar QR de PDF…** e selecione a primeira via.
4. Se a gravação ou a conferência do anexo falhar, o Editor interrompe a publicação. Se o registro público falhar depois da gravação privada, repita a atualização com o mesmo PDF. O Editor confere a cópia já arquivada antes de tentar registrar o código novamente. O Editor recusa QR ilegível ou incompatível. Em caso de dúvida, recupere a via digital original.

**Nome do PDF arquivado.** O Editor usa o número do processo, a data da aprovação e o requerente. Por exemplo, a via do processo `12345/2026` pode ser salva como `12345-2026 - 2026-12-30 - Nome do Requerente.pdf`. Campos ausentes aparecem como `Processo não informado`, `Data não informada` ou `Requerente não informado`. O identificador privado fica fora do nome do arquivo.

O carimbo mantém a proporção 1024 × 850 do SVG. O QR fica à direita do campo **Petição**, sob a faixa **APROVADO**, e mede cerca de **12,52 mm de lado** na escala padrão, incluindo a margem branca. O QR acompanha a escala do carimbo. Para uso em papel, confira a leitura em uma impressão de teste antes da tiragem e amplie o conjunto se necessário.

## Projetos anteriores no Google Drive

Na coassinatura, use a primeira via original e acrescente apenas a assinatura incremental. O Editor confere os dados do QR, as páginas, seus recursos, anotações, anexos e campos anteriores. Uma ferramenta que redesenhe a página ou inclua uma anotação visível também pode provocar recusa. Preserve as duas vias e confira as assinaturas no VALIDAR do ITI.

O Google Drive continua atendendo apenas às emissões que já usavam esse arquivo. Para atualizar uma delas, selecione a via assinada em **Ajustes › Profissional e assinatura › Atualizar QR de PDF…**. O Editor identifica a origem pelo identificador assinado da primeira via. O QR antigo permanece o mesmo. Não é preciso transferir esses PDFs para a pasta IMAP. A substituição de uma via existente exige uma ETag forte fornecida pelo Drive. Quando essa informação falta, o Editor preserva a via anterior e interrompe a substituição.

Preserve a conta, o projeto Google com a API Drive ativa e o ID da pasta privada original. O cadastro OAuth usa o escopo [drive.file](https://developers.google.com/workspace/drive/api/guides/api-specific-auth). Se o Google solicitar nova autorização, abra **Ajustes › Profissional e assinatura › Configurar QR… › Drive anterior…** e reconecte a mesma conta à pasta original. Mantenha a pasta e os arquivos privados.

## Operação do Worker

Nas pranchas, o código de consulta é um HMAC truncado a 128 bits. Nos despachos, é um valor aleatório de 128 bits com o prefixo `D-`, registrado separadamente. O identificador privado permanece nos metadados da primeira revisão assinada do PDF. O Worker recebe o hash, a contagem de assinaturas, uma prova HMAC de publicação e os dados públicos opcionais da primeira via. O identificador do arquivo, as credenciais, o certificado e o documento permanecem privados. A segunda etapa tem precedência. Não há rota de download. A consulta da amostra é identificada como demonstração.

### Migração do registro público

A versão com a migração `registro-v1` usa um Durable Object SQLite por código, ligado a `PMVNI_REGISTROS`. Antes de implantar, confirme disponibilidade, limites e custos do plano institucional. Preserve o KV original e uma cópia de segurança. Suspenda temporariamente as gravações da versão antiga, aguarde a propagação dos últimos registros e confira exemplos das duas etapas e de despachos antes de habilitar as novas gravações.

A primeira gravação de cada código lê os registros antigos e guarda as duas etapas juntas no objeto. As consultas continuam lendo o KV até essa migração. Sem o novo vínculo o Worker só consulta o acervo antigo e recusa gravações com HTTP 503. Após iniciar a migração, preserve o vínculo e a classe nas atualizações. Voltar diretamente à versão que só lê o KV ocultaria as alterações novas. Para reverter, suspenda gravações e reconcilie antes os registros dos dois armazenamentos com o arquivo institucional. O arquivo privado e o Worker têm confirmações independentes. Uma falha depois do arquivamento exige retomar com a mesma via.

Para manter a instalação existente, preserve o domínio, o namespace e o segredo. Use a conta institucional no Wrangler. Na pasta `worker`, execute `npm test` e `npx wrangler deploy`. Não recrie o namespace nem altere o segredo em atualizações comuns.

Em ambiente novo, configure o namespace com `npx wrangler kv namespace create PMVNI_HASHES`, ajuste o ID em `wrangler.toml` e o domínio em `AutenticidadeProjeto.Base`. Defina `HMAC_SECRET` pelo prompt de `npx wrangler secret put HMAC_SECRET`, usando 32 bytes aleatórios representados por 64 caracteres hexadecimais minúsculos. Guarde a chave em cofre institucional com acesso restrito. Não a grave no repositório, logs, scripts ou na pasta de projetos. Uma troca sem migração impede atualizar os códigos antigos. Teste o QR e o bloqueio de acesso ao PDF antes de emitir.

Para testar a integração local com certificados fictícios e transporte simulado, execute na raiz do repositório

```powershell
dotnet test tests/Pmvni.Revisao.Testes -p:Platform=x64 --filter "FullyQualifiedName~AutenticidadeTestes|FullyQualifiedName~RegistroProjetoTestes|FullyQualifiedName~DriveProjetosTestes|FullyQualifiedName~NomePdfAprovadoTestes|FullyQualifiedName~DestinoArquivoImapTestes|FullyQualifiedName~QrDoDespacho"
dotnet test tests/Pmvni.Correio.Testes -p:Platform=x64 --filter "FullyQualifiedName~ProjetosImapTestes"
node --test worker/test/consulta.test.js
```
