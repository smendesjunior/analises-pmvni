# Consulta de autenticidade de projetos

O QR abre uma consulta pública por código opaco. O navegador calcula o SHA-256 do PDF selecionado e compara com a via vigente. O arquivo fica no dispositivo. Abrir o QR sem selecionar o arquivo não comprova a autenticidade da prancha impressa. Para verificar assinaturas ICP-Brasil, use o envio manual em [VALIDAR](https://validar.iti.gov.br/). A integração automática do [guia do ITI](https://validar.iti.gov.br/guia-desenvolvedor.html) depende de acesso ao PDF, que a Secretaria mantém privado.

## Estação do Editor

1. Em **Profissional e assinatura**, conecte a conta da Secretaria no navegador. O aplicativo usa o cadastro OAuth de computador da estação ou um JSON escolhido no diálogo. Ative a API Drive no projeto Google. O escopo [drive.file](https://developers.google.com/workspace/drive/api/guides/api-specific-auth) limita os arquivos acessíveis ao aplicativo.
2. Informe o ID da subpasta privada criada pelo Editor. Na primeira configuração, se a pasta original não estiver acessível, crie **Documentos do Editor PMVNI** pelo próprio diálogo e mova-a no Drive para dentro da pasta privada de autenticação. Nas estações seguintes, use o mesmo projeto Google e o mesmo ID. Não compartilhe a pasta nem os arquivos.
3. Configure a chave de publicação do Worker por canal privado. A chave e a renovação OAuth são protegidas com DPAPI para o usuário atual do Windows. Desconectar apaga a autorização local, preservando a chave. Revogue o acesso na conta Google se necessário. Quando o Google exigir nova autorização, reconecte usando a mesma pasta.
4. Em **Emitir processo aprovado**, escolha **Emitir com QR e enviar a primeira via**. Cada PDF tem um ID reservado, sem arquivo provisório. A arte vetorial mantém a proporção 1024 × 850 do SVG fornecido. Apenas o grupo de exemplo `qr-code-slot` é removido da base PDF. O Editor desenha o QR real antes da assinatura, na caixa original de 58 × 58 unidades em (64, 748). Para papel, amplie o conjunto se necessário e confira uma impressão antes da tiragem.
5. A primeira via pode ficar pendente de publicação. Para concluir, coassine o arquivo de forma incremental, sem reimprimir, otimizar ou recomprimir. Use **Publicar ou atualizar PDF assinado**. A checagem local confere a integridade CMS e a continuidade das revisões. Não valida a cadeia de confiança, o cargo nem a habilitação do titular. Confira os signatários e o resultado no ITI.
6. Se o registro falhar depois do envio privado, repita com o mesmo PDF. A atualização preserva o ID e exige a primeira via correspondente. O Editor recusa QR ilegível ou incompatível. Em caso de dúvida, recupere a via digital original. **Enviar outros arquivos privados** arquiva anexos sem registrar um QR.

## Operação do Worker

O código de consulta é um HMAC truncado a 128 bits. O ID do Drive permanece nos metadados da primeira revisão assinada do PDF. O Worker não recebe ID, credenciais Google, petição, nomes nem documento. Recebe o hash, a contagem de assinaturas e uma prova HMAC de publicação. O KV mantém uma entrada por código e etapa. A segunda tem precedência e a propagação pode levar algum tempo. Não há rota de download. A consulta da amostra é identificada como demonstração.

Para manter a instalação existente, preserve o domínio, o namespace e o segredo. Use a conta institucional no Wrangler. Na pasta `worker`, execute `npm test` e `npx wrangler deploy`. Não recrie o namespace nem altere o segredo em atualizações comuns.

Em ambiente novo, configure o namespace com `npx wrangler kv namespace create PMVNI_HASHES`, ajuste o ID em `wrangler.toml` e o domínio em `AutenticidadeProjeto.Base`. Defina `HMAC_SECRET` pelo prompt de `npx wrangler secret put HMAC_SECRET`, usando 32 bytes aleatórios representados por 64 caracteres hexadecimais minúsculos. Guarde a chave em cofre institucional com acesso restrito. Não a grave no repositório, logs, scripts ou na pasta de projetos. Uma troca sem migração impede atualizar os códigos antigos. Teste o QR e o bloqueio de acesso ao PDF antes de emitir.

Para testar a integração local com certificados fictícios e transporte simulado, execute na raiz do repositório

```powershell
dotnet test tests/Pmvni.Revisao.Testes -p:Platform=x64 --filter "FullyQualifiedName~AutenticidadeTestes|FullyQualifiedName~DriveProjetosTestes"
node --test worker/test/consulta.test.js
```
