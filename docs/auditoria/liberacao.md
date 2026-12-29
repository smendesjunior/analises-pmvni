## Testes de liberação por mudança

A rotina compara o código atual com a última etiqueta de build alcançável e inclui alterações locais, arquivos novos, remoções e os dois caminhos de cada renomeação. Compara também os hashes dos plugins e dos modelos do kit com a última publicação confirmada nesta estação. Uma build local não substitui essa referência.

### Transição do Editor 8.x para o 9.0.0

A versão 8.7.11 verifica a existência de `Components` e de 64 dígitos hexadecimais em `Components.CorreioSha256` antes de baixar a atualização. Para as estações ainda na série 8, a publicação mantém esse bloco de compatibilidade. O SHA-256 identifica o executável único do Editor que contém o e-mail nativo e coincide com `Sha256` na raiz do manifesto. O script confere a cópia destinada ao envio contra `build-validada.json` antes de criar a etiqueta. A liberação dispensa o pacote de e-mail do kit.

O Editor 8 troca o executável antes de tentar sincronizar componentes. Ele pode indicar uma pendência do kit na janela antiga até o usuário reiniciar. A versão 9 lê as versões de ChatGPT, Claude e Antigravity em `Plugins`. Se a pendência continuar após reiniciar, confira esses plugins em Ajustes › Kit PMVNI. Mantenha os arquivos das estações antigas disponíveis até encerrar a transição.

O teste local `node --test tests/liberacao/manifesto.test.mjs` usa apenas a função de geração do manifesto e um arquivo fictício. `RegrasAtualizacaoTestes` confere a leitura pela versão 9 e a troca com o kit indisponível. Para incluir as sessões IMAP e SMTP sintéticas nos testes da liberação, defina `PMVNI_TESTAR_TRANSPORTE=1` com Python e o pacote `cryptography` disponíveis.

### Comandos de validação

```powershell
# Ver os arquivos, os motivos, as classes e os cenários previstos, sem compilar
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\build-release.ps1 -SomentePlano

# Rodar o plano antes de gerar o executável
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\build-release.ps1 -SomenteTestes

# Gerar a candidata local e verificar o próprio executável
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\build-release.ps1 -SemGitHub -SemLimpeza

# Gerar, validar e publicar o commit
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tools\build-release.ps1
```

Escolha o comando conforme a necessidade. Para publicar, basta o último. A liberação executa o próprio plano. Use `-SuiteCompleta` para solicitar todas as suítes de entrega. Sem etiqueta de referência, o primeiro plano é completo. Na falta de um comprovante do kit para a etiqueta, a rotina valida seus componentes e guarda a referência na próxima publicação.

| Mudança | O que a rotina confere |
| --- | --- |
| Versão, notas e documentação comum | Integridade e abertura do novo executável |
| Tema e atendimento do WhatsApp | Tema, comandos, faixa e navegação |
| DWG | CAD nativo, comandos, scripts e seleção no Edge |
| PDF | Cálculos, seleção, recurso PDF.js, leitura e interação com a lateral |
| Despachos e relatório | Edição, formatação, prévia, modelos e pontes com o WebView afetados |
| Fontes do paginador | Tipos, correspondência entre fontes e JavaScript embutido, testes do leitor ou relatório |
| Novo relatório e anexos | Rolagem, remoção de arquivos, duplicatas, avisos e limpeza de cópias temporárias |
| Planilha e edição de processo | Detecção de campos, gravação, conflitos e retomada da fila em planilha fictícia |
| Legislação | Seleção de texto, pesquisa, anexos e navegação pelo sumário de documentos fictícios |
| Progresso do despacho | Temas, janela estreita, foco e cancelamento |
| Relatório e aprovação | Controles da revisão, prancha PDF, marcações, prévia, seletor de pasta e fechamento das janelas |
| Kit | Scripts afetados, consumidores, catálogos e integração com o Editor |

A captura de aprovação abre o seletor de pasta real do Windows. O próprio monitor informa quando observa o diálogo pertencente à janela de aprovação. A captura confere o vínculo, cancela a seleção, verifica o registro de diagnóstico e segue com a pasta temporária do ensaio. A medição de resposta das unidades pode acrescentar até 30 segundos a esse teste.

O plano considera tanto as referências de projeto quanto fontes vinculadas por `Compile Include`. Onde não houver uma regra de módulo, amplia a execução aos projetos consumidores. Em `dotnet`, a lista vazia de classes significa o projeto inteiro. Os cenários da janela só rodam no executável empacotado. A abertura verifica carimbo, versão, WebView2, saída do processo e execução sem elevação. O empacotamento verifica o formato e o SHA-256 do binário antes de substituir a cópia anterior.

O script usa o kit registrado na estação ou `PMVNI_KIT_RAIZ`. Requer Git, Node.js 24 ou superior e o SDK .NET 10. Para os cenários de navegador, use Edge, Playwright e PyMuPDF no Python. A rotina localiza o Playwright do Node também pelo pacote Python ou por `PLAYWRIGHT_PATH`. Para mudanças no paginador, mantenha as dependências de `web/paginador` instaladas. Os testes de entrega não atualizam referências nem ativam ensaios com bases reais ou consultas pagas. Alguns ensaios dependem de Word, LibreOffice ou de uma referência sintética do kit e podem aparecer como ignorados.

Com `-SemLimpeza`, consulte `tests/saida/plano.json`, os relatórios TRX e JUnit em `tests/saida/resultados` e o resultado do pacote em `tests/saida/autoteste.json`. Uma falha interrompe a entrega. As contagens e os cenários ficam em `Aplicativo/build-validada.json`. A referência da publicação fica em `Aplicativo/ultima-publicacao.json`.

Ao criar um módulo ou mudar uma integração, atualize `tools/impacto.mjs` ou `tools/impacto-kit.mjs` e acrescente um caso em `tests/liberacao`. Rode `node --test tests/liberacao/*.test.mjs` para conferir a seleção.
