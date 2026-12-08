# Análise dirigida por ocorrências frequentes — plano de implementação

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Fazer os 15 grupos dos plugins analise-claude e analise-chatgpt resolverem primeiro os erros que o setor cobra com frequência, com veredito ou lacuna nomeada, lendo cada valor decisivo uma vez (transcrição pelo grupo 5), e tratarem o resto das seções de forma leve, sem sessão nova nem processamento local.

**Architecture:** Um arquivo de dados compartilhado (`references/ocorrencias-frequentes.json`) é lido por `contexto-grupo.mjs`, que imprime para cada grupo um bloco "Prioridades do grupo" (ocorrências de que é dono, gatilhos, teto de recortes, regra de conferência leve). `matriz.mjs` ganha a ação `registrar_lote` para o grupo 5 (transcrição) e o grupo 2 (normas) gravarem dezenas de evidências numa chamada. `montar-dados.mjs` ordena por prioridade, grava `prioridades.json` para o auditor e agrega lacunas (`--lacunas`) para o item único do grupo 15. SKILL.md, agentes e referências recebem a nova ordem (grupo 5 sozinho antes dos grupos 3–14) e a reabertura por prioridade na auditoria.

**Tech Stack:** Node.js 26 (ES modules, `node:test`, `node:sqlite`), JSON, Markdown. Kit em OneDrive (sem git); testes e documentação no repositório do Editor (git).

**Spec:** `docs/superpowers/specs/2026-12-07-ocorrencias-frequentes-design.md`

## Global Constraints

- Kit: `C:\Users\smend\OneDrive\PMVNI\SIDNEY JUNIOR\KIT DE TREINAMENTO DE IA (PMVNI)\01 - PLUGINS\plugins\` (abaixo, `$KIT`). `analise-claude/skills/analise-claude/` e `analise-chatgpt/skills/analise-chatgpt/` (abaixo, `$AC` e `$AG`).
- Arquivos compartilhados são editados em `$AC` e copiados para `$AG` no fim de cada tarefa. `diff -rq $AG/scripts $AC/scripts; diff -rq $AG/references $AC/references` só pode listar: `resolver-kit.mjs`, `sessoes.mjs`, `conferencias-complementares.md`, `fontes-do-kit.md`, `grupos.json`, `integracao-editor.md`, `perfil-auditoria.json`, `perfil-grafica.json`.
- Versões finais: analise-claude `1.0.13` (`$KIT/analise-claude/.claude-plugin/plugin.json`), analise-chatgpt `1.1.16` (`$KIT/analise-chatgpt/.codex-plugin/plugin.json`). Mínimos do Editor (1.0.5 / 1.1.8) não mudam.
- IDs de evidência e de norma: `^[a-z][a-z0-9_.-]{0,99}$`. IDs de ocorrência: `OF-` + maiúsculas e hífens; de gatilho: `GT-` + idem.
- Nenhum campo novo chega a `dados.json`; `conferencia.json` não muda de forma. `checklist-mestre.md` e os perfis de modelo (`grupos.json`) não mudam.
- Nada de processamento local novo (OCR, vetores, leitura de prancha por script). Mudanças em scripts: montagem de contexto, gravação em lote, agregação, ordenação.
- Texto para o analista em português institucional, sem termos internos (`conferir`, `providencia`, títulos). Sem nomes de analistas, requerentes ou números de processo em arquivo versionado no repositório público.
- Testes: `tests/kit-scripts/*.test.mjs` no repositório do Editor, `node --test tests/kit-scripts/`. Cada teste resolve o kit por `process.env.PMVNI_KIT_PLUGINS ?? '<caminho de $KIT>'` e cria sua pasta de execução em `os.tmpdir()`.
- Commits só no repositório do Editor (testes, docs). O kit não tem git: a entrega é a rotina do AGENTS.md (espelhar em Z: e atualizar a estação).

## Review Focus

- Grupo não dono grava item com `id` de ocorrência (`OF-AFAST` no grupo 6): montar-dados deve manter o item do dono e renomear o intruso para `OF-AFAST-G06` com informe (Tarefa 4, teste `nao_dono_renomeado`).
- `registrar_lote` com ID já reservado por outro grupo (`em_leitura`): não pode roubar a reserva nem sobrescrever (Tarefa 3, teste `lote_respeita_reserva_alheia`).
- `transcricao-pranchas.json` ausente porque o grupo 5 falhou: o contexto dos grupos 3–14 diz o que fazer (seguir pela matriz e pelo texto compacto e registrar a limitação), nunca parar (Tarefa 2, teste `contexto_fallback_sem_transcricao`).
- Item do grupo 15 com o mesmo `id` de um prioritário: a prioridade final em `prioridades.json` é a do registro mesclado, e o ID incorporado por consolidação não aparece (Tarefa 4, teste `prioridades_apos_consolidacao`).
- `ocorrencias-frequentes.json` com `grupo_dono` cuja lista de `secoes` não contém a seção da ocorrência: o validador recusa, para o contexto nunca imprimir uma prioridade na seção errada (Tarefa 1, teste `secao_pertence_ao_dono`).

---

### Task 1: Arquivo `ocorrencias-frequentes.json` e seu validador

**Files:**
- Create: `$AC/references/ocorrencias-frequentes.json` (copiar para `$AG/references/`)
- Create: `tests/kit-scripts/ocorrencias.test.mjs`
- Insumos (pasta privada): `C:\Users\smend\OneDrive\PMVNI\SIDNEY JUNIOR\ESTUDOS\2026-12-07-ocorrencias-frequentes\` (`relatorio-comparativo-despachos.txt`, `itens-dos-7-rpmvni.txt`)

**Interfaces:**
- Produces: JSON com `versao`, `ocorrencias[]`, `gatilhos[]`, `lacunas_agrupadas[]`, `tetos.recortes{}`; campos de cada ocorrência: `id, titulo, grupo_dono, secoes, grupos_que_citam, onde_olhar[], evidencias[], normas[], roteiro, redacao_exigencia, prioridade`; de cada gatilho: `id, condicao, fatos[], grupo_dono, secoes, acao, prioridade`. Lido pelas Tarefas 2, 4 e 5.

Decisões fixas (o executor redige `onde_olhar`, `roteiro` e `redacao_exigencia` a partir dos insumos):

| id | grupo_dono | secoes | grupos_que_citam | evidencias (IDs da matriz) |
|---|---|---|---|---|
| OF-TITULARIDADE | 2 | [3] | [1, 14] | area_lote_matricula, titular_matricula |
| OF-ART | 1 | [2] | [3] | rt_projeto, rt_execucao |
| OF-CARIMBO | 1 | [2] | [5] | carimbo_dados |
| OF-COTAS | 5 | [7] | [6, 7] | cadeias_cotas |
| OF-SITUACAO | 5 | [6] | [2, 6] | cotas_divisas_situacao, cotas_divisas_implantacao, largura_via, largura_calcada |
| OF-COMPATIBILIZACAO | 5 | [25] | [7, 8] | compatibilizacao_vistas |
| OF-NIVEIS | 3 | [4] | [7, 10] | niveis_testada, nivel_calcada, nivel_terreo |
| OF-TOPOGRAFIA-CONTENCAO | 3 | [4] | [14] | levantamento_topografico, muro_contencao |
| OF-CALCADA | 3 | [19] | [10, 11] | largura_calcada, largura_via, portao_sobre_passeio |
| OF-ZONA-QUADRO | 4 | [5] | [6] | zona_declarada, zona_mapa |
| OF-QUADRO-AREAS | 6 | [8] | [14] | quadro_areas, area_construida_quadro, area_demolir |
| OF-PERMEABILIDADE | 6 | [9] | [3, 12] | area_permeavel_quadro, area_permeavel_implantacao, area_lote_quadro, zona_tp_min |
| OF-TO-CA | 6 | [9] | [7] | projecao_quadro, area_construida_quadro, area_lote_quadro, zona_to_max, zona_ca_max |
| OF-AFAST | 7 | [10] | [6, 12] | afast_frente, afast_fundos, afast_lat_dir, afast_lat_esq, zona_afastamentos |
| OF-AFAST-FRONTAL-OCUPADO | 7 | [10] | [11] | elementos_afastamento_frontal |
| OF-ABERTURA-DIVISA | 7 | [10] | [8] | aberturas_junto_divisa |
| OF-ALTURA-PAVIMENTOS | 7 | [11] | [6, 13] | altura_total, pavimentos_declarados, zona_gabarito |
| OF-PE-DIREITO-AMBIENTES | 8 | [12] | [9] | pe_direito_por_ambiente, areas_ambientes |
| OF-ILUMINACAO-VENTILACAO | 8 | [13, 14] | [12] | quadro_esquadrias, vaos_por_ambiente |
| OF-CIRCULACOES | 9 | [15] | [10] | circulacao_largura_min |
| OF-ESCADAS | 9 | [16] | [10, 13] | escada_largura, escada_espelho, escada_piso, escada_degraus |
| OF-GUARDA-CORPO | 9 | [16] | [10] | guarda_corpo_altura |
| OF-ROTA-ACESSIVEL | 10 | [17] | [9, 11] | rampa_pedestres_inclinacao, sanitario_pcd |
| OF-VAGAS | 11 | [18] | [6, 10] | vagas_quantidade, vaga_dimensoes, manobra_largura, zona_vagas |
| OF-ACESSO-RAMPA-VEICULOS | 11 | [18] | [3] | acesso_veiculos_largura, rampa_veiculos_inclinacao, rampa_veiculos_comprimento |
| OF-COBERTURA | 12 | [20] | [5, 7] | cobertura_platibanda, cobertura_caimento |
| OF-INSTALACOES | 12 | [21] | [] | reservatorio_volume, esgoto_solucao, pluvial_destino |
| OF-EXISTENTE | 14 | [24] | [1, 6] | area_existente_licenciada, area_demolir |

Regra fixa para OF-ILUMINACAO-VENTILACAO (divergência entre analistas resolvida): contam os vãos abertos para o exterior, inclusive portas externas envidraçadas ou vazadas; portas internas e portas para áreas cobertas fechadas não contam. Escrever isso no `roteiro`.

| gatilho | grupo_dono | secoes | fatos | condicao (resumo) |
|---|---|---|---|---|
| GT-CBMES | 13 | [22] | area_construida_quadro, altura_total, uso_declarado | > 900 m² ou > 9 m ou uso coletivo |
| GT-COMPLEMENTARES | 4 | [23] | area_construida_quadro | > 750 m² (LC 70 art. 11) |
| GT-EIV | 4 | [23] | area_construida_quadro, uso_declarado, unidades | porte ou uso dos arts. 49/58–60 do PDM |
| GT-CONSELHO-PDM | 4 | [23] | zona_declarada, uso_declarado | exceção que dependa do art. 16 do PDM |
| GT-APP | 3 | [4] | app_distancia | curso d'água a menos de 15 m de qualquer elemento |
| GT-FAIXA-DOMINIO | 3 | [4] | faixa_dominio | BR/ES: 40 m do eixo e 5 m não edificáveis; DER 15 m + 3 m |
| GT-ALTA-TENSAO | 3 | [4] | linha_alta_tensao | linha ou servidão no lote |
| GT-PERIMETRO | 2 | [3] | lote_perimetro_urbano | lote fora do perímetro urbano |
| GT-PARCELAMENTO | 2 | [3] | matricula_individual | lote sem matrícula própria ou parcelamento não aprovado |
| GT-SUBSOLO | 7 | [11] | cota_media_testada, nivel_laje_subsolo | laje de teto acima de 1,50 m da cota média da testada |
| GT-MEZANINO | 7 | [11] | area_mezanino, area_piso_inferior | mezanino > 50% do piso inferior |
| GT-AMPLIACAO-SEM-LICENCA | 14 | [24] | area_existente_licenciada | obra existente sem licenciamento anterior |
| GT-GABARITO-ZRC1 | 7 | [11] | zona_declarada, pavimentos_declarados | ZRC1 com 5 pavimentos (art. 4º da Lei 1.743/2025 × Anexo VI) |

`lacunas_agrupadas`: a lista da seção 6.1 do design. `tetos.recortes`: a tabela da seção 6.1 do design (grupo 5 = 30, grupo 15 = 2).

`normas`: para cada ocorrência e gatilho, IDs no formato `norma_<id do catálogo>_<dispositivo>` (`norma_codigo-obras_art-97`, `norma_pdm_anexo-vi`, `norma_pdm_art-67`, `norma_nbr-9050_6.8`, `norma_codigo-florestal_art-4`). Dispositivos: coluna "Base legal citada" do relatório comparativo. Catálogo: `node $AC/scripts/consultar-norma.mjs --catalogo`.

- [ ] **Step 1: Escrever o teste do validador**

`tests/kit-scripts/ocorrencias.test.mjs`, `node:test` + `node:assert/strict`. Lê `$AC/references/ocorrencias-frequentes.json` e `$AC/references/grupos.json`.

```js
test('ids_unicos_e_formato', ...)            // OF-/GT- únicos, /^(OF|GT)-[A-Z0-9-]+$/
test('secao_pertence_ao_dono', ...)          // cada secoes[i] ∈ grupos.json[grupo_dono].secoes
test('evidencias_e_normas_validas', ...)     // /^[a-z][a-z0-9_.-]{0,99}$/ em evidencias, fatos e normas
test('tetos_para_15_grupos', ...)            // chaves "1".."15", inteiros ≥ 0, "5" ≥ 20
test('contem_as_28_ocorrencias_e_13_gatilhos', ...) // os ids das duas tabelas acima
test('sem_dados_pessoais', ...)              // JSON.stringify não casa /\b\d{4,5}\/20\d\d\b/ nem os nomes de PMVNI_NOMES_PRIVADOS (variável de ambiente; sem ela, pula)
test('espelhado_no_chatgpt', ...)            // bytes iguais em $AG/references/
```

- [ ] **Step 2: Rodar e ver falhar** — `node --test tests/kit-scripts/ocorrencias.test.mjs`. Esperado: FAIL (arquivo ausente).

- [ ] **Step 3: Escrever o JSON** em `$AC/references/ocorrencias-frequentes.json` com as tabelas acima e os textos redigidos dos insumos. `roteiro` ≤ 600 caracteres; `redacao_exigencia` ≤ 300; `onde_olhar` de 1 a 4 entradas. Copiar para `$AG/references/`.

- [ ] **Step 4: Rodar e ver passar** — `node --test tests/kit-scripts/ocorrencias.test.mjs`. Esperado: 7 passed.

- [ ] **Step 5: Commit** — `git add tests/kit-scripts/ocorrencias.test.mjs && git commit -m "test: validador do arquivo de ocorrências frequentes do kit"`.

---

### Task 2: Bloco "Prioridades do grupo" no `contexto-grupo.mjs`

**Files:**
- Modify: `$AC/scripts/contexto-grupo.mjs` (após a linha `juntar('Seções do grupo', …)`, antes de `const retorno`), copiar para `$AG/scripts/`
- Test: `tests/kit-scripts/contexto-grupo.test.mjs`

**Interfaces:**
- Consumes: JSON da Tarefa 1.
- Produces: na saída de `node contexto-grupo.mjs N`, a seção `## Prioridades do grupo` com os subtítulos fixos `### Resolver primeiro`, `### Citar, não repetir`, `### Gatilhos`, `### Conferência leve`, `### Teto de recortes e ordem de leitura`; para N=5 a seção `## Transcrição das pranchas`; para N=2 a seção `## Normas a registrar`. A Tarefa 5 cita esses títulos no SKILL.md.

Textos fixos que o bloco imprime (copiar literalmente):
- Resolver primeiro: "Cada ocorrência abaixo vira exatamente um item em `itens-grupo-NN.json`, com `id` igual ao id da ocorrência e `prioridade: 1`. Falta comprovar só com o dado exato que falta e a vista onde você procurou; «confira nos autos» não é aceito."
- Conferência leve: "Nas demais partes das seções, item só para não conformidade concreta ou divergência entre peças. Lacuna genérica vai para `secoes[].lacunas` (textos curtos) e não vira item. Nunca crie item para: {lacunas_agrupadas}."
- Teto e ordem: "Abra no máximo {teto} recortes. Ordem obrigatória: `inventario-pecas.json` → `transcricao-pranchas.json` → `node S/matriz.mjs --resumo` → texto compacto → recorte só do valor decisivo. Antes de NÃO ATENDE, reconfirme o valor decisivo no recorte registrado. Se `transcricao-pranchas.json` não existir, siga pela matriz e pelo texto compacto e registre a limitação na seção."
- Grupos 12, 13 e 14 acrescentam: "Modo leve: zero recorte além do teto, só texto compacto e matriz." Grupo 13: "Incêndio: só o gatilho GT-CBMES e a reserva declarada viram item."
- Grupo 5 (`## Transcrição das pranchas`): grave `transcricao-pranchas.json` `{"id_execucao":"…","pranchas":[{"peca","pagina","vistas":[{"nome","recorte","cotas":[{"valor","unidade","entre","a_confirmar"}],"niveis":[],"areas":[],"rotulos":[]}],"quadros":{"areas":…,"esquadrias":…},"lacunas":[]}]}`; prancha com camada de texto: transcreva do texto compacto e abra recorte só para ligar cota a vista; sem texto: por recortes dentro do teto; autoconferência (cadeias fecham, áreas fecham com o quadro, níveis coincidem) antes de gravar, divergência marcada `a_confirmar: true`; na matriz, registre só estes IDs numa chamada `registrar_lote`: {união de `evidencias` das ocorrências e `fatos` dos gatilhos, menos os `zona_*`}.
- Grupo 2 (`## Normas a registrar`): "Registre numa chamada `registrar_lote`, como `normativo` com `fonte.caminho_pdf`, hash e página, o texto curto de cada dispositivo: {lista de `normas` de todas as ocorrências e gatilhos}. Os grupos reservam esses IDs antes de chamar consultar-norma."

Assinaturas a criar no script: `function blocoPrioridades(oc, grupo) → string`, `function blocoTranscricao(oc) → string`, `function blocoNormas(oc) → string`, com `const oc = JSON.parse(await ler('ocorrencias-frequentes.json'))`.

- [ ] **Step 1: Escrever os testes** (`spawnSync(process.execPath, [script, String(n)])` para cada plugin):

```js
test('todos_os_grupos_tem_prioridades', ...)      // N=1..15: saída contém '## Prioridades do grupo' e exit 0
test('dono_recebe_roteiro', ...)                  // N=7 contém 'OF-AFAST' e 'afast_lat_esq'; N=6 contém 'OF-AFAST' só sob '### Citar, não repetir'
test('gatilho_no_dono', ...)                      // N=13 contém 'GT-CBMES'; N=9 não contém 'GT-'
test('modo_leve', ...)                            // N=12,13,14 contêm 'Modo leve'; N=7 não
test('grupo5_transcricao', ...)                   // N=5 contém '## Transcrição das pranchas' e 'registrar_lote' e 'afast_frente'; N=7 não contém '## Transcrição'
test('grupo2_normas', ...)                        // N=2 contém '## Normas a registrar' e 'norma_pdm_anexo-vi'
test('contexto_fallback_sem_transcricao', ...)    // N=3..14 contêm 'Se `transcricao-pranchas.json` não existir'
test('tamanho_do_bloco', ...)                     // bytes(N) − bytes_antes(N) ≤ 5120 para N∉{2,5}; ≤ 8192 para 2 e 5 (bytes_antes: tabela fixa medida antes da mudança: 1:13250, 5:18864, 12:10435, 15:19370; para os outros, medir uma vez e fixar)
test('mesma_saida_nos_dois_plugins', ...)         // saída de $AC e $AG iguais após remover linhas que contenham 'claude-' ou 'gpt-'
```

- [ ] **Step 2: Rodar e ver falhar** — `node --test tests/kit-scripts/contexto-grupo.test.mjs`. Esperado: FAIL em todos menos `mesma_saida_nos_dois_plugins`.

- [ ] **Step 3: Implementar** as três funções e as três chamadas `juntar(...)` em `$AC/scripts/contexto-grupo.mjs`. Copiar para `$AG/scripts/`.

- [ ] **Step 4: Rodar e ver passar** — `node --test tests/kit-scripts/contexto-grupo.test.mjs`. Esperado: 9 passed. Rodar também `node --test tests/kit-scripts/ocorrencias.test.mjs`.

- [ ] **Step 5: Commit** — `git add tests/kit-scripts/contexto-grupo.test.mjs && git commit -m "test: bloco de prioridades do contexto-grupo"`.

---

### Task 3: Ação `registrar_lote` na matriz

**Files:**
- Modify: `$AC/scripts/matriz.mjs` (função `aplicar(m,q)`, antes de `nomeValido(q.id)`), copiar para `$AG/scripts/`
- Test: `tests/kit-scripts/matriz-lote.test.mjs`

**Interfaces:**
- Consumes: `aplicar(m, q)` exportado; `atualizar(f, mudar)` exportado.
- Produces: pedido `{"acao":"registrar_lote","grupo":N,"evidencias":{"<id>":{significado,tipo,valor,unidade,fonte{arquivo,sha256,pagina,local,recorte}},…}}` → resposta `{"acao":"lote","grupo":N,"resultados":{"<id>":{"acao":"registrada"|"reaproveitada"|"em_leitura"|"recusada","erro"?:string}}}`. Usado pelos textos da Tarefa 2 e 5.

Semântica: para cada ID, em ordem: `nomeValido`; se já em `m.evidencias` → `reaproveitada` (sem sobrescrever); se reservado por outro grupo → `em_leitura`; senão valida como `registrar` (mesmas regras de tipo, fonte, sha, `fontes_entrada`) e grava `{...e, grupo}`; erro de validação → `recusada` com a mensagem, sem lançar. Uma reserva do próprio grupo para o ID é consumida. Tudo dentro da mesma chamada de `atualizar` (uma trava).

- [ ] **Step 1: Escrever os testes** (matriz em memória `{grupos:[],evidencias:{},atribuicoes:{}}` e `aplicar`; mais um teste de ponta a ponta com `atualizar` numa pasta temporária com `id-execucao.txt`):

```js
const SHA = 'a'.repeat(64), fonte = { arquivo: 'p.pdf', sha256: SHA, pagina: 1, local: 'quadro' };
test('lote_grava_varios', ...)                  // 3 ids válidos → 3 'registrada', m.evidencias tem os 3 com grupo 5
test('lote_nao_sobrescreve', ...)               // id já registrado → 'reaproveitada', valor antigo mantido
test('lote_respeita_reserva_alheia', ...)       // m.atribuicoes.x = {grupo:7,chave:'k'} → 'em_leitura' para x; os outros gravam
test('lote_recusa_sem_parar', ...)              // id 'Inválido' e id sem fonte → 'recusada' com erro; válido no mesmo lote → 'registrada'
test('lote_consome_reserva_propria', ...)       // reserva do grupo 5 para y → 'registrada' e atribuicoes sem y
test('lote_ponta_a_ponta', ...)                 // atualizar(tmp/matriz-evidencias.json, m => aplicar(m, pedido)) grava o arquivo e --resumo lista os ids
test('acoes_antigas_intactas', ...)             // reservar → extrair; registrar com chave → registrada (regressão)
```

- [ ] **Step 2: Rodar e ver falhar** — `node --test tests/kit-scripts/matriz-lote.test.mjs`. Esperado: FAIL "Ação desconhecida." nos testes de lote.

- [ ] **Step 3: Implementar** em `aplicar`: ramo `if (q.acao==='registrar_lote')` que extrai a validação de `registrar` para `function validarEvidencia(m, e)` (lança a mesma mensagem) e a reutiliza nos dois ramos. Atualizar o comentário de cabeçalho (linha 4) com a ação nova. Copiar para `$AG/scripts/`.

- [ ] **Step 4: Rodar e ver passar** — `node --test tests/kit-scripts/matriz-lote.test.mjs`. Esperado: 7 passed.

- [ ] **Step 5: Commit** — `git add tests/kit-scripts/matriz-lote.test.mjs && git commit -m "test: registrar_lote da matriz de evidências"`.

---

### Task 4: Prioridade, `prioridades.json` e `--lacunas` no `montar-dados.mjs`

**Files:**
- Modify: `$AC/scripts/montar-dados.mjs` (ordenação na linha `const chave = …`; gravação após `await gravar(join(pasta,'dados.json'), montado)`; opção CLI no bloco final; `lerGrupos` reaproveitado), copiar para `$AG/scripts/`
- Test: `tests/kit-scripts/montar-dados.test.mjs`

**Interfaces:**
- Consumes: `montar(pasta, { soCandidatos })` exportado.
- Produces: `montar(pasta, { soCandidatos?, soLacunas? })`; com `soLacunas` devolve `{ lacunas: [{texto, grupos:[n], secoes:[s]}], grupos_lidos:[n] }` sem gravar; `node montar-dados.mjs --lacunas` imprime isso. Sem opções, grava também `prioridades.json` `{ "<id final>": 1|2 }` e inclui `prioridades: {1: n1, 2: n2}` no retorno. Ordem: `[ATENDE?0:1, prioridade, secao, grupo, ordem]`. A Tarefa 5 cita `prioridades.json` e `--lacunas`.

`--lacunas` lê `grupo-NN.json` (não `itens-grupo-NN.json`) dos grupos 1 a 14 com o mesmo `id_execucao`, concatena `secoes[].lacunas` (strings), remove duplicatas por texto normalizado (minúsculas, sem acentos, espaços colapsados) e devolve com grupos e seções de origem.

- [ ] **Step 1: Escrever os testes** (pasta temporária com `id-execucao.txt`, `itens-grupo-06.json`, `itens-grupo-07.json`, `itens-grupo-15.json`, `grupo-06.json`, `grupo-07.json`; sem `dados-base.json`):

```js
test('ordem_por_prioridade', ...)            // itens: A ATENDE p2, B NAO_ATENDE p1, C NAO_ATENDE p2, D ATENDE p1 → dados.json ordem D, A, B, C
test('campo_nao_publicado', ...)             // nenhum item de dados.json tem 'prioridade'
test('prioridades_json', ...)                // {D:1, A:2, B:1, C:2}; item sem campo → 2
test('nao_dono_renomeado', ...)              // grupo 7 item id 'OF-AFAST' e grupo 6 item id 'OF-AFAST' → ids 'OF-AFAST' (grupo 7) e 'OF-AFAST-G06'; informe contém 'repetido'
test('referencia_resolve_para_dono', ...)    // grupo 6 texto '[[OF-AFAST]]' → 'item NN' do item do grupo 7
test('prioridades_apos_consolidacao', ...)   // grupo 15 consolidar manter B incorporar C; item do 15 com id B e prioridade 2 → prioridades.json sem C e B:2
test('lacunas_agrega_sem_duplicatas', ...)   // grupo-06 lacunas ['Escala gráfica ausente','Padrão de energia'], grupo-07 ['escala grafica ausente'] → 2 lacunas; a primeira com grupos [6,7]
test('lacunas_nao_grava', ...)               // soLacunas não cria dados.json nem prioridades.json
```

- [ ] **Step 2: Rodar e ver falhar** — `node --test tests/kit-scripts/montar-dados.test.mjs`. Esperado: FAIL em `ordem_por_prioridade`, `prioridades_json`, `prioridades_apos_consolidacao`, `lacunas_*`; PASS nos dois de regressão (`nao_dono_renomeado`, `referencia_resolve_para_dono`).

- [ ] **Step 3: Implementar**: `const prioridadeDe = i => i.prioridade === 1 ? 1 : 2;` na chave de ordenação; `await gravar(join(pasta,'prioridades.json'), Object.fromEntries(finais.map(i => [i.id, prioridadeDe(i)])))`; `async function lacunas(pasta, idExecucao) → {lacunas, grupos_lidos}`; opção `--lacunas` no bloco CLI; atualizar o comentário de cabeçalho (linhas 4–5 e 7). Copiar para `$AG/scripts/`.

- [ ] **Step 4: Rodar e ver passar** — `node --test tests/kit-scripts/montar-dados.test.mjs`. Esperado: 8 passed.

- [ ] **Step 5: Commit** — `git add tests/kit-scripts/montar-dados.test.mjs && git commit -m "test: prioridade, prioridades.json e --lacunas no montar-dados"`.

---

### Task 5: Referências, SKILL.md, agentes, versões e contrato

**Files:**
- Modify (compartilhados, `$AC` → `$AG`): `references/fluxo-tecnico.md`, `references/auditoria-final.md`, `references/evidencias-compartilhadas.md`
- Modify: `$AC/SKILL.md`, `$AG/SKILL.md`
- Modify: `$KIT/analise-claude/agents/grupo.md`, `$KIT/analise-claude/agents/auditor.md`
- Modify: `$KIT/analise-claude/.claude-plugin/plugin.json` (`1.0.13`; descrição: "Equivalente ao analise-chatgpt 1.1.16"), `$KIT/analise-chatgpt/.codex-plugin/plugin.json` (`1.1.16`)
- Modify: `docs/contratos-kit-2026-11-29.md` (C6 e novo C9)
- Test: `tests/kit-scripts/documentacao.test.mjs`

**Interfaces:**
- Consumes: títulos da Tarefa 2 (`## Prioridades do grupo`, `## Transcrição das pranchas`, `## Normas a registrar`), ação da Tarefa 3 (`registrar_lote`), artefatos da Tarefa 4 (`prioridades.json`, `--lacunas`).

Textos a inserir:
- `fluxo-tecnico.md`, nova seção antes de "## Ordem de fechamento e limites": `## P11. Ocorrências frequentes e conferência leve` — três parágrafos: (1) o arquivo `ocorrencias-frequentes.json` define as conferências prioritárias, um dono por ocorrência, item com o id da ocorrência e `prioridade: 1`, Falta comprovar só com dado e vista nomeados; (2) o grupo 5 transcreve as pranchas (`transcricao-pranchas.json`) e registra as evidências listadas por `registrar_lote`; os demais leem antes de abrir recorte; teto de recortes por grupo; (3) conferência leve do restante: lacunas em `secoes[].lacunas`, consolidadas pelo grupo 15 em um item `OF-LACUNAS` a partir de `montar-dados.mjs --lacunas`.
- `auditoria-final.md`, em "Reabertura seletiva do original": acrescentar "e todo item com prioridade 1 em `prioridades.json`" à lista de casos; frase "Reabra pelo PNG já salvo em `fonte.recorte`; gere recorte novo só se o registrado faltar."
- `evidencias-compartilhadas.md`: parágrafo sobre `registrar_lote` (formato do pedido e da resposta, uso pelos grupos 2 e 5) e sobre `transcricao-pranchas.json` como arquivo de leitura dos grupos.
- SKILL.md (ambos), etapa 2 "Ordem e paralelismo": substituir por (a) grupos 1 e 2 em paralelo (texto atual); (b) grupo 5 sozinho, que grava `transcricao-pranchas.json` e registra em lote as evidências das ocorrências; (c) grupos 3, 4, 6 a 14 em paralelo até o limite; (d) registro de cada grupo em série, um `--registrar-grupo` por vez (texto atual); (e) grupo 15 e gráfico; (f) montagem e auditor. Na seção "Análise e auditoria", no parágrafo do auditor: "O coordenador informa ao auditor o caminho de `prioridades.json`; o auditor reabre o original em todo item de prioridade 1, além dos casos decisivos." Na linha do grupo 15: "e emite o item `OF-LACUNAS` a partir de `node <plugin>/scripts/montar-dados.mjs --lacunas`".
- `agents/grupo.md`: linha "Resolva primeiro o bloco «Prioridades do grupo» do contexto; respeite o teto de recortes; consulte `transcricao-pranchas.json` antes de abrir uma peça." `agents/auditor.md`: linha "Leia `prioridades.json`: todo item de prioridade 1 é reaberto no original pelo recorte registrado."
- `docs/contratos-kit-2026-11-29.md`: C6 → "analise-claude **1.0.13**, analise-chatgpt **1.1.16**"; novo "## C9. Ocorrências frequentes (2026-12-07)" com quatro linhas: arquivo compartilhado; ordem (b) grupo 5 sozinho; `registrar_lote`; `prioridades.json` e `--lacunas` são internos à execução e não entram no .rpmvni.

- [ ] **Step 1: Escrever os testes**:

```js
test('versoes', ...)                     // plugin.json: 1.0.13 e 1.1.16; descrição do claude contém '1.1.16'
test('skill_ordem_nova', ...)            // ambos SKILL.md contêm '(b) grupo 5' (case-insensitive), 'transcricao-pranchas.json', 'prioridades.json', '--lacunas'
test('referencias_atualizadas', ...)     // fluxo-tecnico contém '## P11.'; auditoria-final contém 'prioridades.json'; evidencias-compartilhadas contém 'registrar_lote'
test('agentes_claude', ...)              // grupo.md contém 'Prioridades do grupo'; auditor.md contém 'prioridades.json'
test('contrato_c9', ...)                 // contratos-kit contém '## C9.' e '1.0.13' e '1.1.16'
test('espelhamento_total', ...)          // diff -rq entre $AC e $AG (scripts e references) lista só os 8 arquivos permitidos
```

- [ ] **Step 2: Rodar e ver falhar** — `node --test tests/kit-scripts/documentacao.test.mjs`. Esperado: FAIL exceto `espelhamento_total`.

- [ ] **Step 3: Editar os arquivos** conforme os textos acima; copiar as três referências para `$AG/references/`.

- [ ] **Step 4: Rodar tudo** — `node --test tests/kit-scripts/`. Esperado: todos passed.

- [ ] **Step 5: Commit** — `git add tests/kit-scripts/documentacao.test.mjs docs/contratos-kit-2026-11-29.md && git commit -m "docs: contrato C9 e versões dos plugins de análise; testes de documentação do kit"`.

---

### Task 6: Ensaio ponta a ponta sobre a execução de referência

**Files:**
- Create: `tests/kit-scripts/ensaio-referencia.test.mjs` (pulado com `test.skip` quando a pasta de referência não existir)
- Insumo: pasta de execução de referência (caminho em `LEIA-ME.md` da pasta privada), copiada para `os.tmpdir()` antes de qualquer gravação

**Interfaces:**
- Consumes: tudo das Tarefas 1–5.

- [ ] **Step 1: Escrever o teste**:

```js
test('contexto_dos_15_grupos_gera', ...)        // 15 execuções com exit 0 e '## Prioridades do grupo'
test('montar_dados_na_copia', ...)              // copiar a pasta de referência; acrescentar prioridade:1 ao primeiro item de itens-grupo-07.json; montar() → dados.json com 103 itens, prioridades.json com 103 chaves, exatamente 1 valor 1, e o item de prioridade 1 é o primeiro NAO_* do relatório
test('gerar_rpmvni_na_copia', ...)              // spawn node gerar-rpmvni.mjs dados.json conferencia.json ensaio.rpmvni → exit 0; o zip contém manifesto.json com app_versao 'analise-claude 1.0.13'; projeto.json sem a palavra 'prioridade'
test('lacunas_na_copia', ...)                   // montar(pasta,{soLacunas:true}) devolve array (vazio: os grupo-NN.json antigos não têm lacunas) sem erro
```

- [ ] **Step 2: Rodar** — `node --test tests/kit-scripts/ensaio-referencia.test.mjs`. Esperado: 4 passed (ou skipped sem a pasta).

- [ ] **Step 3: Conferir no Editor** — abrir `ensaio.rpmvni` pela importação de análise do Editor instalado; esperado: importa sem aviso de contrato e renderiza os 103 itens. Registrar o resultado em uma linha no `LEIA-ME.md` da pasta privada.

- [ ] **Step 4: Commit** — `git add tests/kit-scripts/ensaio-referencia.test.mjs && git commit -m "test: ensaio ponta a ponta do kit sobre uma execução copiada"`.

---

### Task 7: Entrega do kit e piloto de medição

**Files:**
- Create: `tools/medir-analise/codexlog.py` (cópia de `codexlog.py` da pasta privada, sem caminhos pessoais fixos: pasta de sessões por argumento)
- Modify: `CHANGELOG.md` (entrada "Kit: analise-claude 1.0.13 / analise-chatgpt 1.1.16 — análise dirigida por ocorrências frequentes")
- Append: `LEIA-ME.md` da pasta privada (resultado do piloto)

- [ ] **Step 1: Rotina de entrega do AGENTS.md** — espelhar o kit mestre em Z: pelo modo oficial "espelhar" e atualizar a estação pelo modo "atualizar" (comandos do instalador pelo Explorer). Conferir que `C:\Users\smend\.claude\plugins\cache\pmvni-local\analise-claude\1.0.13\` existe e que o Editor lista os plugins nas versões novas. Sem publicar Release do Editor: o executável não mudou.

- [ ] **Step 2: Commit** — `git add tools/medir-analise/codexlog.py CHANGELOG.md && git commit -m "chore: kit 1.0.13/1.1.16 e ferramenta de medição das sessões"`.

- [ ] **Step 3: Piloto** — o analista roda, pelo Editor, uma nova análise do processo de referência (mesmas peças) com o analise-chatgpt 1.1.16.

- [ ] **Step 4: Medir** — `python -I tools/medir-analise/codexlog.py <pasta de sessões do dia>` e a leitura da matriz e da auditoria da nova execução (mesmos comandos `node -e` da linha de base). Comparar com a seção 2 do design pelos critérios da seção 9: itens ≤ 45, recortes dos grupos ≤ 150, consultas de norma ≤ 200, imagens da auditoria ≤ 100, os 13 itens mantidos reaparecendo. Anotar a tabela no `LEIA-ME.md` privado.

- [ ] **Step 5: Decidir** — se um critério falhar, abrir a correção como tarefa nova a partir do número que falhou (teto, lista de normas, ordem); não ajustar às cegas.

---

## Self-review (feito ao escrever)

- Cobertura do design: 6.1 → T1; 6.2 e 6.4 → T2 (+T5 ordem); 6.3 → T3 (+T2 texto do grupo 2); 6.5 e 6.6 → T4; 6.7 e 6.8 → T5; 7 testes → T1–T6; 9 medição → T7; 10 insumos → pasta privada já criada.
- Nomes cruzados: `registrar_lote` (T3) usado em T2 e T5; `prioridades.json` e `--lacunas` (T4) usados em T5 e T6; títulos `## Prioridades do grupo`, `## Transcrição das pranchas`, `## Normas a registrar` (T2) usados em T5 e T6; `OF-LACUNAS` (T4/T5) coerente com o design 6.5.
- Review Focus: cada linha tem teste nomeado em T1, T2, T3 ou T4.
- Proporção: o plano decide dados (tabelas), assinaturas e testes; não transcreve corpos de função.
