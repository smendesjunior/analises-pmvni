# Contratos entre Editor, plugins e instalador (revisão de 29/11/2026)

Documento de referência das quatro frentes da revisão do kit PMVNI. Cada frente implementa a sua parte; o que está aqui é o que as outras esperam. Atualizado em 21/12/2026: três rotas (ChatGPT, Claude e Antigravity) na análise e no comparativo, versões, normas licenciadas com texto (C8) e os contratos novos C10 e C11. Caminhos: KIT = `%USERPROFILE%\OneDrive\PMVNI\SIDNEY JUNIOR\KIT DE TREINAMENTO DE IA (PMVNI)`; PLUGINS = `KIT\01 - PLUGINS\plugins`; EDITOR = `%USERPROFILE%\OneDrive\Aplicativos IA\Editor de Relatorios PMVNI`.

## Diretrizes do usuário (valem para tudo)
1. A análise nunca é interrompida. Informação divergente, faltando ou não confirmável vira registro no item do relatório (situação e texto); nada para a análise nem pergunta ao usuário no meio.
2. O produto final é sempre o `.rpmvni`, nem que parcial.
3. Evitar retrabalho e economizar tempo e cota.
4. As imagens do projeto (figuras) não são da IA: ficam com o analista no Editor.

## C1. Entrega sempre final, com "Obs." nos itens a conferir (decisão do usuário, 29/11/2026)
- NÃO existe pacote "parcial": nada de flag `parcial`, de item extra de pendências nem de relatório marcado como incompleto. O `.rpmvni` sai sempre como relatório final.
- `exigir(cond, msg, { bloqueia, itens })`: só são bloqueantes (lançam sempre) os casos em que não há como montar um pacote: entrada/JSON ilegível, nenhum item, capa ilegível, modelo (CSS) incompatível. Todo o resto (perfil efetivo, auditoria não concluída, objeção persistente, gráfica, consulta QGIS, vínculos, divergências de manifesto) nunca bloqueia: vira uma observação no(s) item(ns) afetado(s).
- A observação vai num campo PRÓPRIO do item: `conferir` (texto; vários motivos separados por "; "). O gerador NUNCA mexe na `verificacao` por causa disso. Texto do motivo curto, em linguagem institucional, sem jargão interno (nada de "perfil efetivo", "hash", "sessão").
- O Editor exibe o campo no relatório (tela e PDF) como um parágrafo ao fim da verificação: "Obs.: resultado a conferir pelo analista — <conferir>", enquanto o campo estiver visível. O modelo rev18 e o CSS do kit NÃO mudam: o Editor monta esse parágrafo nos dados efetivos (DadosEfetivos/Recompositor) antes de renderizar. A conferência do kit/renderer deve aceitar o campo `conferir` no item (confira e ajuste no Editor e no gerador se o campo extra for recusado).
- Na janela do grupo (janela flutuante), o item com `conferir` visível mostra no topo um aviso destacado (amarelo) com o motivo e o botão "Marcar como conferido", que esconde o campo (`DefinirVisibilidadeDoCampo(item, "conferir", false)`: entra no histórico, Desfazer volta; a marca "aparece" do campo também o traz de volta). Escondido, some do relatório e do PDF.
- Ao abrir, o InfoBar do Editor informa quantos itens ainda têm "Obs." a conferir (só os visíveis) e se atualiza quando o analista marca como conferido; nenhuma marca de "incompleto", e não bloqueia exportação.
- Mapeamento do aviso para o item: pelo ID/grupo/seção a que se refere (perfil de um grupo → itens desse grupo; objeção da auditoria → o item da objeção; consulta QGIS/mapa → itens de localização/território; vista gráfica → itens dos índices/diagrama). Aviso sem item identificável → no item mais próximo da seção correspondente; em último caso, no primeiro item do grupo 15.
- O gerador aplica isso sempre (não há modo); grava no `manifesto.json` o campo opcional `avisos: [{mensagem, itens:[ids]}]` só para rastreio interno.
- O Editor aceita o campo opcional `avisos` no manifesto e, ao abrir, informa quantos itens têm "Obs." a conferir (InfoBar existente), sem tratar o relatório como incompleto. A validação de entrega do Editor (`ValidarEntrega`) separa o que é bloqueante (pacote ilegível, modelo incompatível, processo claramente errado na capa) do resto, que vira "Obs." no item afetado (pelo próprio Editor, se a pendência for detectada nele) em vez de recusar a entrega. O laço de tentativas nunca é infinito: no limite, o Editor aceita o pacote com as "Obs.".

## C2. Mapa de localização gerado pelo Editor
- A IA não desenha mais o mapa. Ela escreve as observações (`localizacao.texto`, `observacoes`, `obs_mapa.linhas`) e a ficha.
- No `dados.json`, quando houver feição/inscrição identificada na base QGIS, `localizacao.origem_grafica = "mapa_nativo"` e sem `imagem`. O gerador aceita isso sem PNG.
- O Editor, na importação (`CompletarMapaDaEntrega` / `MapaParaAnalise`), gera o mapa nativo (quadro do lote, cotas, Obs.) e põe a imagem. Sem base ou sem feição: usa o aviso `aviso-mapa-indisponivel.png` e a lacuna fica registrada no item de localização; nunca bloqueia.
- O relatório territorial em PDF é fonte documental. A consulta direta à base municipal fornece o mapa mesmo quando há PDF anexado.

## C3. Vistas de implantação e volumetria
- Opcionais. Só se valida o PNG (perfil gráfico, hashes) quando `painel.imagem` existir. Sem imagem, o Editor desenha o esquema nativo a partir dos rótulos e a nota do diagrama registra o motivo.

## C4. Trava de análise em curso
- Arquivo `%USERPROFILE%\.pmvni-kit-execucao.lock`. O Editor o cria e o mantém aberto (`FileShare.ReadWrite | FileShare.Delete`) enquanto uma análise roda; ao terminar, fecha e apaga.
- O instalador considera "análise em curso" se o arquivo existe e não pode ser aberto em modo exclusivo, ou se existe com menos de 12 h e há processo `codex`/`claude` ativo. Arquivo órfão (sem processo e abrível) é apagado.

## C5. Kit da sessão
- O Editor passa `PMVNI_KIT_RAIZ` (o kit dos Ajustes) no ambiente da sessão da IA. `resolver-kit.mjs` lê `PMVNI_KIT_RAIZ` primeiro, depois `PMVNI_KIT_ROOT` (legado), depois o `pmvni-kit.json`.
- O instalador grava `pmvni-kit.json` em `~\.codex` e em `~\.claude`.

## C6. Versões (atualizado em 21/12/2026)
- Análise: analise-chatgpt **1.1.28**, analise-claude **1.0.25** e analise-antigravity **1.0.7**. Comparativo: comparativo-chatgpt e comparativo-claude **1.0.3**, comparativo-antigravity **1.0.0**.
- A versão fica no `plugin.json` de cada plugin: na raiz e em `.codex-plugin` (ChatGPT), em `.claude-plugin` (Claude) e na raiz (Antigravity). A descrição de cada um cita o equivalente e a versão dele.
- O Editor exige no mínimo: análise 1.1.8 (ChatGPT), 1.0.5 (Claude) e 1.0.0 (Antigravity); comparativo 1.0.0 nos três.
- `gerar-rpmvni.mjs` lê a versão do próprio plugin.json para o manifesto (não fixa no código).
- CSS do modelo continua `7993bda5266ebfe5eac4f4274a5818f5df24ba2c55263a5308d166d0e9e9b21c`.

## C7. Modelos (três rotas; atualizado em 21/12/2026)
- Cada plugin de análise traz o padrão de modelo e esforço: por grupo em `references\grupos.json`; da auditoria final em `perfil-auditoria.json`; do agente gráfico em `perfil-grafica.json`.
  - Claude: grupos 1 e 2 em `claude-sonnet-5-5`/low; 9, 10, 12, 13 e 14 em `claude-sonnet-5-5`/medium; 3 a 8, 11 e 15 em `claude-opus-5-5`/medium; auditoria e gráfico em `claude-opus-5-5`/medium (decisão do usuário, 29/11/2026).
  - ChatGPT: todos os grupos em `gpt-6.1-terra` (1 e 2 em low, os demais em medium); auditoria em high; gráfico em medium.
  - Antigravity: a mesma distribuição do Claude, com `gemini-4-carbon` no lugar do Sonnet e `gemini-4-hydrogen` no lugar do Opus. O `agy` não tem opção de esforço: o modelo é passado como `<família>-<esforço>`.
- Esses arquivos são só o padrão. O analista troca modelo e esforço nos Ajustes do Editor; a escolha fica na estação (`%LOCALAPPDATA%\EditorRelatoriosPMVNI\perfis-do-plugin*.local.json`) e é aplicada apenas na cópia do plugin da execução (`plugin-da-execucao`), nunca no kit. A tabela de `conferencias-complementares.md` trata só dos recursos auxiliares: a auditoria final segue `perfil-auditoria.json`.
- A auditoria é integral no registro (matriz e scripts de cálculo); reabre a peça original (pelo recorte do achado) só nos achados decisivos: NAO_ATENDE, DIVERGENCIA_INTERNA, NAO_COMPROVADO com medida e ATENDE com margem < 5% ou fonte única.
- O Editor nunca encerra a análise por tentativas: depois de 8 sessões seguidas sem entrega, pausa 15 min e recomeça com sessão nova; só o cancelamento do analista termina.
- Coordenador: `claude-sonnet-5-5` (Claude), o Terra mais novo instalado ou `gpt-6.1-terra` (ChatGPT) e `gemini-4-carbon` (Antigravity).

## C9. Ocorrências frequentes (2026-12-07; gatilhos revistos em 21/12/2026)
- `references/ocorrencias-frequentes.json`, idêntico nos três plugins de análise: 28 ocorrências com grupo dono (item com o id da ocorrência e prioridade 1), 13 gatilhos, lacunas agrupadas e teto de recortes por grupo; o contexto de cada grupo imprime o bloco «Prioridades do grupo».
- Toda norma citada numa ocorrência ou num gatilho tem de existir no catálogo do kit (`norma_<id do catálogo>_<dispositivo>`). Lei que só existe incorporada a outra é citada pelo dispositivo do texto compilado, nunca por artigo próprio. A Lei 1.743/2025 entrou no kit em 21/12/2026 (id `lei-1743-2025`, original do portal da Câmara): o gatilho do gabarito da ZRC1 cita o art. 4º dela e o Anexo VI do PDM, que divergem, e não decide.
- Ordem de execução: (a) grupos 1 e 2; (b) grupo 5 sozinho, que grava `transcricao-pranchas.json` e registra em lote as evidências das ocorrências; (c) grupos 3, 4 e 6 a 14; (d) registro em série; (e) grupo 15 e gráfico; (f) montagem e auditoria.
- `matriz.mjs` ganha a ação `registrar_lote` (vários IDs na mesma trava, resposta por ID, sem sobrescrever); as ações existentes não mudam.
- `prioridades.json` e `montar-dados.mjs --lacunas` são internos à execução: o campo `prioridade` ordena o relatório e orienta a reabertura do auditor, mas não entra no dados.json nem no .rpmvni; o contrato do Editor não muda.

## C8. Legislação
- `KIT\00 - INDICE DO KIT\catalogo_legislacao.json`: uma linha por norma real, com `id` curto, título, esfera, caminho do JSON, modo (texto/licenciada), vigência estruturada (`vigente|substituida|revogada|a_confirmar`), assuntos e páginas sem texto.
- `consultar-norma.mjs --catalogo [assunto]` e aceita o `id` no lugar do caminho. Falta de arquivo, JSON corrompido ou norma licenciada devolvem JSON `{"situacao":"LACUNA", ...}` com código 0.
- Um gerador (`KIT\00 - INDICE DO KIT\atualizar-indice.mjs`) refaz hashes do `indice_do_kit.json` e o catálogo; o instalador o roda antes de espelhar.
- Normas importadas pelo Editor continuam no formato `pmvni.norma.v1`; o roteiro de teste do Editor nunca escreve no kit real.
- Norma licenciada (ABNT), desde 21/12/2026: quando o PDF está no kit (o analista o pôs lá e ele consta do inventário), o índice tem o texto (`modo: "texto_por_pagina"`) e o campo `licenca`, um aviso de uso que o catálogo repete na linha da norma e o `consultar-norma.mjs` devolve em cada resposta (citar item e página e parafrasear, sem transcrever trechos longos). A licenciada importada pelo Editor sem PDF no kit continua só como referência (`modo: "referencia_licenciada"`, `pdf_no_kit: false`) e a consulta devolve LACUNA. O texto de norma licenciada nunca entra neste repositório, nem em teste.

## C10. Lições do analista (21/12/2026)
- O Editor grava, na estação, um veredito por relatório revisado em `<dados>\aprendizado\vereditos\` (esquema `pmvni.veredito.v1`): o que o analista fez com cada item da IA (mantido, editado, retirado, reclassificado, levado ao despacho) e os itens que ele acrescentou. Reemitir sobrescreve; nada disso vai para o `.rpmvni` nem para o kit.
- Ao preparar uma análise, o Editor resume os vereditos em `references\licoes-do-analista.json` (esquema `pmvni.licoes.v1`) na cópia do plugin da execução, nos três provedores. O arquivo nunca existe no kit mestre; ausente, ilegível ou de outro esquema significa "sem lições".
- Formato: `{ esquema, gerado_em, relatorios, itens: [{ id, grupo, secao, relatorios, mantidos, editados, removidos, reclassificados, no_despacho, redacao_do_analista? }], acrescentados: [{ grupo, secao, titulo, providencia, relatorios }] }`. O `id` é o do item da IA (o da ocorrência ou do gatilho), sem o sufixo de colisão `-GNN`; `grupo` e `secao` podem ser `null`; `mantidos + editados + removidos = relatorios`.
- O Editor só entrega números e textos. Os limiares e a redação ficam no kit: `contexto-grupo.mjs` (idêntico nos três plugins) imprime o bloco «Lições do analista» depois de «Prioridades do grupo», só no grupo dono da lição: o `grupo` do arquivo; sem ele, o `grupo_dono` do id em `ocorrencias-frequentes.json` (itens) ou o grupo da seção em `grupos.json` (acrescentados).
- Regras do kit (constantes `LICOES_*`): retirado em 60% ou mais de pelo menos 3 relatórios → só apontar com evidência direta, senão `conferir`; situação trocada em 50% ou mais de pelo menos 3 → conferir a situação; redação do analista com 2 ou mais edições → seguir o estilo; acrescentado em 2 ou mais relatórios → verificar se o caso ocorre. Item mantido não gera linha. Até 8 linhas e 1.200 caracteres, contando a linha final fixa: as lições ajustam rigor e redação; não dispensam conferência do checklist nem o item de cada ocorrência de «Resolver primeiro» e não substituem a evidência.
- O kit trata o arquivo como não confiável e falha em silêncio: acima de 1 MB, JSON inválido ou outro esquema → sem bloco; entrada com tipo errado, contagem negativa ou incoerente (`mantidos + editados + removidos ≠ relatorios`, `reclassificados > editados`) → ignorada; textos viram uma linha e são cortados (400 caracteres na redação, 160 no título).
- Cabe ao Editor: mandar só ids estáveis do catálogo (`OF-…`, `GT-…`); mandar `grupo` nulo ou o do dono; não levar dado pessoal de outro processo em `redacao_do_analista` e `titulo`; gravar apenas na cópia da execução, nunca no plugin instalado.

## C11. Comparativo de projetos (três rotas, 21/12/2026)
- Plugins `comparativo-chatgpt`, `comparativo-claude` e `comparativo-antigravity`: sessão única, sem subagentes, com os mesmos cinco scripts e o mesmo `comparacao-contrato.md` (idênticos nos três); cada um traz o seu `perfil-comparativo.json` (modelo e esforço padrão).
- O Editor copia o plugin para `plugin-da-execucao` na pasta `<dados>\comparativos\<data-hora>-<id>`, grava `entrada-comparativo.json` e `pedido.txt`, acompanha `andamento.txt` e só aceita `comparacao.json` com o `id_execucao` da execução.
- Rota Antigravity: lançada pelo `agy` como a análise (modelo `<família>-<esforço>`, ambiente sem `GEMINI_*`, `GOOGLE_*`, `VERTEX*` e `CLOUDSDK_*`, conta conferida por `agy usage`). O `comparativo-antigravity` tem o `plugin.json` na raiz, não entra nos catálogos nem é instalado: o Editor o lê do kit ou de `~\.gemini\config\plugins\comparativo-antigravity` (vale a maior versão) e o pedido manda ler o `SKILL.md` da cópia da execução.
- Saída da sessão do `agy` (stream-json): `init` → `sessao` e `modelo_efetivo` no `execucao.json`; `result` com `status` ERROR → `erro_do_servico`; recusa de cota → `cota_esgotada` (reconhecida nos três provedores). Sem entrega, o relatório sai inconclusivo com o motivo.
- Ajustes: `comparativo.local.json` aceita `"plugin": "antigravity"` e `"antigravity": {"modelo","esforco"}` (modelo `gemini-*` sem o nível no nome; níveis low, medium, high e xhigh). `entrada-comparativo.json.tratamento_dos_dados` cita o plugin do comparativo do provedor.
