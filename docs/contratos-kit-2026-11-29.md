# Contratos entre Editor, plugins e instalador (revisão de 29/11/2026)

Documento de referência das quatro frentes da revisão do kit PMVNI. Cada frente implementa a sua parte; o que está aqui é o que as outras esperam. Caminhos: KIT = `%USERPROFILE%\OneDrive\PMVNI\SIDNEY JUNIOR\KIT DE TREINAMENTO DE IA (PMVNI)`; PLUGINS = `KIT\01 - PLUGINS\plugins`; EDITOR = `%USERPROFILE%\OneDrive\Aplicativos IA\Editor de Relatorios PMVNI`.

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

## C6. Versões
- analise-claude **1.0.13**, analise-chatgpt **1.1.16** (plugin.json e `.claude-plugin`/`.codex-plugin`); o Editor exige no mínimo 1.0.5 / 1.1.8.
- `gerar-rpmvni.mjs` lê a versão do próprio plugin.json para o manifesto (não fixa no código).
- O Editor exige no mínimo essas versões.
- CSS do modelo continua `7993bda5266ebfe5eac4f4274a5818f5df24ba2c55263a5308d166d0e9e9b21c`.

## C7. Modelos (rota Claude)
- `references\grupos.json` do analise-claude: grupos 1, 2, 9, 10, 12, 13 e 14 em `claude-sonnet-5-5`; grupos 3 a 8, 11 e 15, gráfico e auditoria em `claude-opus-5-5`; auditoria com esforço `medium` (decisão do usuário, 29/11/2026).
- A auditoria é integral no registro (matriz e scripts de cálculo); reabre a peça original (pelo recorte do achado) só nos achados decisivos: NAO_ATENDE, DIVERGENCIA_INTERNA, NAO_COMPROVADO com medida e ATENDE com margem < 5% ou fonte única.
- O Editor nunca encerra a análise por tentativas: depois de 8 sessões seguidas sem entrega, pausa 15 min e recomeça com sessão nova; só o cancelamento do analista termina.
- O Editor lança o coordenador com `--model claude-sonnet-5-5`.
- Rota ChatGPT: mantém os modelos atuais; ganha `references\perfil-grafica.json` lido pelo gerador e pelo Editor (no lugar do valor fixo).

## C9. Ocorrências frequentes (2026-12-07)
- `references/ocorrencias-frequentes.json`, compartilhado pelos dois plugins: 28 ocorrências com grupo dono (item com o id da ocorrência e prioridade 1), 13 gatilhos, lacunas agrupadas e teto de recortes por grupo; o contexto de cada grupo imprime o bloco «Prioridades do grupo».
- Ordem de execução: (a) grupos 1 e 2; (b) grupo 5 sozinho, que grava `transcricao-pranchas.json` e registra em lote as evidências das ocorrências; (c) grupos 3, 4 e 6 a 14; (d) registro em série; (e) grupo 15 e gráfico; (f) montagem e auditoria.
- `matriz.mjs` ganha a ação `registrar_lote` (vários IDs na mesma trava, resposta por ID, sem sobrescrever); as ações existentes não mudam.
- `prioridades.json` e `montar-dados.mjs --lacunas` são internos à execução: o campo `prioridade` ordena o relatório e orienta a reabertura do auditor, mas não entra no dados.json nem no .rpmvni; o contrato do Editor não muda.

## C8. Legislação
- `KIT\00 - INDICE DO KIT\catalogo_legislacao.json`: uma linha por norma real, com `id` curto, título, esfera, caminho do JSON, modo (texto/licenciada), vigência estruturada (`vigente|substituida|revogada|a_confirmar`), assuntos e páginas sem texto.
- `consultar-norma.mjs --catalogo [assunto]` e aceita o `id` no lugar do caminho. Falta de arquivo, JSON corrompido ou norma licenciada devolvem JSON `{"situacao":"LACUNA", ...}` com código 0.
- Um gerador (`KIT\00 - INDICE DO KIT\atualizar-indice.mjs`) refaz hashes do `indice_do_kit.json` e o catálogo; o instalador o roda antes de espelhar.
- Normas importadas pelo Editor continuam no formato `pmvni.norma.v1`; o roteiro de teste do Editor nunca escreve no kit real.
