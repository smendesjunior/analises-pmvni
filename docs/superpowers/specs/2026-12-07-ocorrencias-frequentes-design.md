# Análise dirigida por ocorrências frequentes — design (07/12/2026)

Plugins afetados: `analise-claude` (1.0.12 → 1.0.13) e `analise-chatgpt` (1.1.15 → 1.1.16), no kit mestre
`KIT DE TREINAMENTO DE IA (PMVNI)\01 - PLUGINS\plugins\`. O Editor não muda.

Este repositório é público. Nomes de requerentes, números de processo e caminhos de pastas de processo não entram
aqui: ficam na pasta privada de insumos (seção 10).

## 1. Intenção

Hoje cada grupo de análise varre as seções do checklist "procurando omissões" e gera um item por subtema, quase
sempre "Falta comprovar" genérico. O analista oculta a maior parte. Medido nos quatro relatórios do plugin 1.1.x
(26/11 a 07/12): 269 itens gerados, 48 mantidos (18%). Dos 267 "Falta comprovar" em sete relatórios, 192 foram
ocultados; "Divergência interna" e "Não atende" foram mantidos em 74% e 59% dos casos.

O que o analista mantém coincide com o que as quatro analistas do setor cobram nos despachos de correção
(relatório comparativo de despachos e marcações, 2025–2026): titularidade e matrícula, ART, levantamento
topográfico e níveis, cotas de divisas e planta de situação, afastamentos, permeabilidade e índices com
divergência, calçada, corredores, escadas, rampas, pé-direito, iluminação e ventilação, esgoto, CBMES.

Objetivo: a IA chega ao projeto já sabendo o que procurar e onde, resolve esses pontos com veredito ou lacuna
nomeada, e trata o resto da seção de forma leve. Sem nova sessão, sem processamento local novo, sem aumentar
cota.

## 2. Diagnóstico de consumo (execução de referência, 07/12)

Processo comercial de 5 pranchas sem camada de texto, analisado pelo analise-chatgpt 1.1.14. Fonte: pasta de
execução do Editor (matriz, grupo-NN.json, auditoria-final.json) e 25 logs de sessão do Codex.

- 25 sessões, 1.145 chamadas ao modelo, 2,65 M tokens de entrada nova, 373 k de saída, 521 imagens enviadas.
- Grupos geraram 485 recortes (preparar-peca PNG) e registraram 69 evidências na matriz; `evidencias_usadas`
  entre 3 e 10 por grupo. Reaproveitamento praticamente nulo. Grupo 5: 83 recortes; grupo 8: 73; grupo 9: 54.
- 563 consultas de norma, repetidas entre sessões (grupo 10: 87; grupo 12: 70; auditoria lote 4: 67).
- Grupos 12 e 13: 67 recortes e 118 consultas de norma para 22 itens; 1 mantido.
- Auditoria: 7 lotes, 331 recortes reabertos para 103 itens.
- Coordenador: 364 chamadas, 26,7 M tokens de entrada (quase tudo cache).
- 70% das pranchas de projeto do acervo têm camada de texto (400–1.000 palavras); 30% têm o texto explodido em
  vetores, onde só a visão lê as cotas.

Esses números são a linha de base. A próxima execução é comparada com eles (seção 9).

## 3. Metas, não metas, antimetas

Metas
- Todo erro frequente recebe ATENDE, NÃO ATENDE, DIVERGÊNCIA INTERNA ou "Falta comprovar" com o dado
  exato que falta e a vista onde se procurou. "Confira nos autos" genérico é proibido nesses itens.
- Cada valor decisivo é lido uma vez, registrado com recorte, e reaproveitado.
- Itens por relatório caem para a ordem de 30 a 45; lotes de auditoria de 7 para 3.
- Recortes gerados pelos grupos caem para a ordem de 100; consultas de norma para a ordem de 150.

Não metas
- Não criar agente, grupo ou sessão novos. Permanecem 15 grupos, auditor e gráfico.
- Não criar processamento local novo (OCR, extração vetorial, scripts de leitura de prancha). Decisão do
  usuário: a tentativa anterior de processamento local quebrou a análise. Mudanças em scripts existentes
  limitam-se a montagem de contexto, gravação em lote na matriz, agregação de registros e ordenação.
- Não alterar o Editor, o contrato do .rpmvni, o schema de dados.json nem a lista de campos públicos dos itens.
- Não alterar checklist-mestre.md (critério de mérito) nem os perfis de modelo por grupo (contrato C7).

Antimetas (fracasso mesmo que funcione)
- Forçar "Não atende" onde a peça não está na seleção (ART, CBMES, matrícula). Ali o resultado honesto é
  "Falta comprovar: documento X".
- Esconder descumprimento raro só porque não é frequente: os gatilhos (seção 6.1) existem para isso.
- Aumentar a cota em troca de precisão.

## 4. Restrições

- Os dois plugins compartilham `references/` e `scripts/`, exceto SKILL.md, grupos.json, perfil-*.json,
  conferencias-complementares.md, fontes-do-kit.md, integracao-editor.md, resolver-kit.mjs e sessoes.mjs.
  Toda mudança em arquivo compartilhado é feita nos dois, byte a byte (`diff -rq` zero fora dessa lista).
- O subagente de grupo só lê a saída de `contexto-grupo.mjs N`, mais os arquivos da pasta da execução que o
  contexto nomear (hoje `inventario-pecas.json`; passa a incluir `transcricao-pranchas.json`).
- O coordenador não lê referências dos agentes e não edita registros de grupo.
- montar-dados.mjs publica só `id, titulo, situacao, verificacao, providencia, base_legal, referencia, conferir`.
  Campos novos nos itens-grupo são internos e nunca chegam ao dados.json. IDs de item são texto livre: o Editor já
  recebeu `G01-TITULO`, `g06-taxa-ocupacao`, `imovel-reserva`; não há padrão `Gnn-k` a preservar.
- `matriz.mjs` aceita IDs `^[a-z][a-z0-9_.-]{0,99}$` (sem dois-pontos nem maiúsculas) e exige, para
  `declarado|medido|documental|normativo`, `fonte.arquivo`, `fonte.sha256` e `fonte.local`.
- Versões sobem nos dois plugin.json; o Editor exige no mínimo 1.0.5 / 1.1.8 (contrato C6), portanto subir é seguro.
- Entrega pela rotina do AGENTS.md: validar, espelhar o kit em Z:, atualizar a estação, publicar.

## 5. Abordagens consideradas

1. **Arquivo de ocorrências frequentes injetado pelo contexto-grupo** (escolhida). Dado isolado, versionável,
   calibrável com os .rpmvni; mudanças pequenas nos scripts que já montam contexto, matriz e dados; zero sessão
   a mais.
2. Marcar prioridades dentro do checklist-mestre.md. Sem arquivo novo, mas mistura prioridade com critério de
   mérito num arquivo de 28 seções que a auditoria também usa; cada aprendizado reabre o checklist. Rejeitada.
3. Agente de triagem antes dos grupos. Sessão e cota a mais; repete o que os grupos já fazem. Rejeitada.
4. Camada local de extração (texto com coordenadas, vetores, OCR do Windows). Mais exata para números, mas o
   usuário recusou processamento local após a experiência anterior; OCR testado leu mal fontes CAD. Rejeitada.
   Em seu lugar, a transcrição pela IA (seção 6.2).

## 6. Decisões de projeto

### 6.1 `references/ocorrencias-frequentes.json` (novo, compartilhado)

```json
{
  "versao": "2026-12-07",
  "ocorrencias": [
    {
      "id": "OF-AFAST",
      "titulo": "Afastamentos frente, fundos e laterais",
      "grupo_dono": 7,
      "secoes": [10],
      "grupos_que_citam": [6, 12],
      "onde_olhar": ["implantação: cotas das faces até as divisas", "planta de cada pavimento: menor distância parede–divisa", "cobertura: projeção de beirais e calhas"],
      "evidencias": ["afast_frente", "afast_fundos", "afast_lat_dir", "afast_lat_esq", "zona_afastamentos"],
      "normas": ["norma_pdm_anexo-vi", "norma_codigo-obras_art-77"],
      "roteiro": "Reserve as evidências. Compare cada face com o mínimo da zona. ATENDE com a medida; NÃO ATENDE com a diferença; sem cota em uma face: Falta comprovar, nomeando a face e a vista.",
      "redacao_exigencia": "Cotar os afastamentos da edificação às divisas de frente, fundos e laterais em todos os pavimentos, inclusive beirais e projeções.",
      "prioridade": 1
    }
  ],
  "gatilhos": [
    {
      "id": "GT-CBMES",
      "condicao": "área construída total declarada acima de 900 m² ou altura acima de 9 m, ou uso não residencial unifamiliar",
      "fatos": ["area_construida_quadro", "altura_total"],
      "grupo_dono": 13,
      "secoes": [22],
      "acao": "Exigir aprovação do projeto de segurança contra incêndio pelo CBMES antes do alvará; item único, Falta comprovar, com a área e a altura que disparam a exigência.",
      "prioridade": 1
    }
  ],
  "lacunas_agrupadas": [
    "escala gráfica", "zoneamento sem base", "atividade da loja", "histórico do processo", "composição de áreas sem divergência",
    "padrão de energia", "ventilação permanente", "detalhamento de esquadrias", "beirais", "reservatórios", "equipamentos complementares",
    "detalhamento de incêndio além da aprovação do CBMES", "compatibilização com projetos complementares"
  ],
  "tetos": { "recortes": { "1": 8, "2": 6, "3": 10, "4": 4, "5": 30, "6": 8, "7": 10, "8": 12, "9": 8, "10": 6, "11": 8, "12": 4, "13": 4, "14": 4, "15": 2 } }
}
```

- **Ocorrências**: os 23 tópicos comuns e os parâmetros recorrentes do relatório comparativo, calibrados pelos
  itens mantidos nos quatro .rpmvni de 1.1.x. Entre 25 e 35 entradas. Sem analista, despacho ou processo de origem.
- **Um `grupo_dono` por ocorrência.** O item do dono usa o próprio id da ocorrência como `id` do item
  (`"id": "OF-AFAST"`), para que `[[OF-AFAST]]` dos outros grupos resolva no montar-dados. Outros grupos nunca
  criam item sobre o mesmo tema.
- **Gatilhos**: conferências condicionais para os pontos críticos raros. `condicao` é texto para o agente;
  `fatos` são IDs da matriz que o agente reserva para decidir; `acao` diz o que fazer quando dispara. Quando a
  condição não é verificável, o gatilho vira lacuna nomeada no item do dono, não item próprio. Lista inicial:
  CBMES (>900 m² ou >9 m); projetos complementares (>750 m²); EIV por porte ou uso; APP de 15 m; faixa de domínio
  DNIT/DER; linha de alta tensão; lote fora do perímetro urbano; parcelamento irregular ou lote sem matrícula
  própria; subsolo pela cota média da testada; mezanino acima de 50% do piso; ampliação ou "reforma" de obra
  sem licenciamento anterior; zona declarada no quadro diferente da zona usada nos índices; exceção que dependa
  do Conselho do PDM; conflito de gabarito ZRC1 (Lei 1.743/2025 art. 4º × Anexo VI).
- **`lacunas_agrupadas`**: temas ocultados em todos os relatórios; nunca viram item autônomo.
- **`tetos.recortes`**: por grupo. Grupo 15 fica com 2 para a contraprova pontual que o contexto já prevê.
- IDs de evidência e de norma seguem a regra da matriz: minúsculas, `_`, `.`, `-`. Convenção de norma:
  `norma_<id do catálogo>_<dispositivo>`, por exemplo `norma_codigo-obras_art-97`, `norma_pdm_anexo-vi`.

### 6.2 Transcrição das pranchas pelo grupo 5 (pré-tratamento pela IA)

- Ordem de execução: (a) grupos 1 e 2 em paralelo; (b) grupo 5 sozinho; (c) grupos 3, 4, 6 a 14 em paralelo até o
  limite de agentes; (d) registro de cada grupo em série, um `--registrar-grupo` por vez, como hoje; (e) grupo 15 e
  gráfico; (f) montagem e auditoria.
- O grupo 5 grava `transcricao-pranchas.json` na pasta da execução: por peça, página e vista, as cotas, níveis,
  áreas, rótulos, quadro de áreas e quadro de esquadrias, cada valor com o `recorte` de origem, mais a lista de
  lacunas da transcrição. É um arquivo de leitura para os outros grupos, como `inventario-pecas.json`; o contexto
  deles passa a nomeá-lo e a mandar consultá-lo antes de abrir qualquer recorte.
- Na matriz, o grupo 5 registra só os IDs listados em `evidencias` das ocorrências e dos gatilhos, numa única
  chamada em lote (seção 6.3). Nada de uma chamada por cota.
- Pranchas com camada de texto (o texto compacto do preparar-peca mostra): transcreve a partir do texto e abre
  recorte só para associar cota a vista. Pranchas sem texto: transcreve por recortes, dentro do teto de 30.
- Autoconferência antes de gravar: cadeias parciais fecham com a geral (P04); áreas dos ambientes fecham com o
  quadro; níveis dos cortes coincidem com as plantas. Divergência vira valor marcado `"a_confirmar": true` na
  transcrição e achado candidato de DIVERGÊNCIA INTERNA no grupo 5.
- O que o grupo 5 não ler fica em `lacunas` da transcrição, com o recorte. O grupo dono do item lê o ponto, não a
  prancha.

### 6.3 Gravação em lote na matriz e normas resolvidas uma vez

- `matriz.mjs` ganha a ação `registrar_lote`: `{"acao":"registrar_lote","grupo":N,"evidencias":{"id":{…},…}}`.
  Reserva e registra cada ID na mesma transação da trava, com a mesma validação de `registrar`; ID já registrado
  volta `reaproveitada` e não é sobrescrito; erro de validação em um ID não impede os outros (resposta por ID).
  Nenhuma mudança nas ações existentes.
- O grupo 2 continua registrando `zona_*` e passa a registrar, no mesmo lote, os dispositivos listados em
  `normas` de todas as ocorrências e gatilhos, como `normativo` com `fonte.caminho_pdf` e hash, texto curto do
  dispositivo e página. Os grupos reservam esses IDs antes de chamar consultar-norma; o consultar-norma fica para
  o que não estiver na matriz. O grupo 2 recebe a lista de normas pelo contexto; o custo é uma leitura por norma,
  feita uma vez, em vez de 563 consultas espalhadas.

### 6.4 Bloco "Prioridades do grupo" no contexto-grupo.mjs

Novo bloco, impresso logo após "Seções do grupo", montado a partir do JSON:

1. Ocorrências de que o grupo é dono: id, título, onde olhar, evidências a reservar, normas, roteiro, redação da
   exigência. Instrução: "resolva estas primeiro; cada uma vira exatamente um item com `id` igual ao da ocorrência
   e `prioridade: 1`; Falta comprovar só com o dado e a vista nomeados".
2. Ocorrências que o grupo cita: "não crie item; cite `[[OF-…]]` quando o tema aparecer".
3. Gatilhos de que o grupo é dono: condição, fatos a reservar, ação.
4. Regra de conferência leve para o restante das seções: "item só para não conformidade concreta ou divergência;
   lacuna genérica vai para `secoes[].lacunas` e não vira item; temas de `lacunas_agrupadas` nunca viram item".
5. Teto de recortes do grupo e a ordem obrigatória: inventário → transcrição → matriz (`--resumo`) → texto compacto
   → recorte, só do valor decisivo. Antes de NÃO ATENDE, reconfirmar o valor decisivo no recorte registrado.
6. Grupos 12, 13 e 14: modo leve explícito. Incêndio: gatilho do CBMES e reserva declarada; nada mais vira item.
7. Grupo 5: a instrução da transcrição (seção 6.2) e a lista completa de `evidencias` e `fatos` do JSON.
8. Grupo 2: a lista completa de `normas` do JSON.

O bloco acrescenta de 1 a 3 KB ao contexto de cada grupo; no grupo 5 e no grupo 2, de 3 a 5 KB.

### 6.5 Item único de lacunas

Cada grupo grava lacunas genéricas em `secoes[].lacunas` (lista de textos curtos) no `grupo-NN.json`.
`montar-dados.mjs --lacunas` agrega essas listas dos grupos 1 a 14 e imprime uma lista única, sem duplicatas,
com o grupo e a seção de origem. O grupo 15 a consome e emite um item `OF-LACUNAS`, situação `NAO_COMPROVADO`,
`prioridade: 2`, título "Documentos e informações não apresentados". Nenhum outro grupo cria item para tema de
`lacunas_agrupadas`.

### 6.6 Ordem do relatório e prioridade

Itens-grupo ganham o campo interno `prioridade` (1 ou 2; ausente = 2). montar-dados.mjs ordena por
`[ATENDE?0:1, prioridade, secao, grupo, ordem]`: o relatório continua abrindo com os ATENDE, e dentro de cada
bloco os prioritários vêm primeiro. O campo não é publicado. Depois das renomeações e da consolidação do
grupo 15, montar-dados grava `prioridades.json` (`{ "ID final": 1|2 }`) na pasta da execução, para o coordenador
e o auditor; dados.json e conferencia.json não mudam.

### 6.7 Auditoria

- Reabertura do original: todo item de prioridade 1 (lido de `prioridades.json`), mais os critérios atuais
  (NAO_ATENDE, DIVERGENCIA_INTERNA, NAO_COMPROVADO com medida, ATENDE com margem < 5% ou fonte única), sempre pelo
  PNG já salvo em cache-pecas (`fonte.recorte`); gerar recorte novo só se o registrado faltar.
- Demais itens: pelo registro da matriz e pelas contas.
- Lotes de 15 mantidos. O coordenador passa ao auditor o caminho de `prioridades.json`.

### 6.8 Arquivos alterados

Compartilhados (iguais nos dois plugins): `references/ocorrencias-frequentes.json` (novo),
`scripts/contexto-grupo.mjs`, `scripts/matriz.mjs` (ação `registrar_lote`), `scripts/montar-dados.mjs`
(ordenação, `prioridades.json`, `--lacunas`), `references/fluxo-tecnico.md` (seção "P11. Ocorrências frequentes
e conferência leve"), `references/auditoria-final.md` (reabertura por prioridade), `references/evidencias-
compartilhadas.md` (lote e transcrição).

Por plugin: SKILL.md (ordem (a)–(f), arquivo de ocorrências, `prioridades.json` no pedido ao auditor);
`agents/grupo.md` e `agents/auditor.md` no analise-claude (uma linha cada); plugin.json 1.0.13 e 1.1.16.

Editor (só documentação): `docs/contratos-kit-2026-11-29.md`, C6 com as versões novas e C9 com o arquivo de
ocorrências, a ordem (b) e `prioridades.json`.

## 7. O que fica para o construtor

- Redação final de cada ocorrência e gatilho (roteiro, onde olhar, exigência), a partir do relatório comparativo e
  dos itens mantidos. `providencia` do item nasce de `redacao_exigencia`.
- Mapeamento `normas` → ids do catálogo (`consultar-norma.mjs --catalogo`): `codigo-obras`, `pdm`, `nbr-9050`,
  `lei-10098-2000`, `decreto-5296-2004`, `codigo-florestal`, `parcelamento-solo`, NTs do CBMES.
- Valores dos tetos por grupo, dentro da ordem de grandeza da tabela.
- Forma final do bloco no contexto e tamanho do JSON de exemplo.
- Testes mínimos: `node contexto-grupo.mjs N` para N de 1 a 15 nos dois plugins, com `diff` entre plugins igual
  ao de hoje; `registrar_lote` com dois IDs válidos, um inválido e um já existente; montar-dados com itens-grupo de
  exemplo contendo `prioridade` e `[[OF-…]]`, conferindo ordem, `prioridades.json` e ausência do campo em
  dados.json; `--lacunas` com dois grupos; gerar-rpmvni sobre uma cópia da pasta de execução de referência, com o
  manifesto aceito pelo Editor.

## 8. Riscos e mitigação

- Grupo 5 lê errado e propaga: autoconferência por soma; reconfirmação do valor decisivo pelo grupo dono antes de
  NÃO ATENDE; reabertura do original pelo auditor em todo prioritário.
- Grupo 5 estoura o teto em prancha densa: registra lacunas da transcrição; os grupos donos fazem leitura
  pontual. O teto é de recortes, não de páginas: nenhuma prancha fica sem transcrição parcial.
- Grupo 2 (Sonnet, esforço baixo) na etapa (a) com 20 a 30 normas a mais: cada norma é uma consulta pelo artigo
  conhecido, sem busca por termo; se o tempo da etapa (a) crescer mais de 5 minutos no piloto, as normas passam
  para o grupo 5 na etapa (b).
- Ordem (b) alonga o tempo de parede em 5 a 10 minutos: aceito; não gasta cota.
- Coordenador ignora a ordem nova: a instrução entra na etapa 2 do SKILL.md, onde já está a ordem atual.
- `registrar_lote` com defeito trava a matriz: a ação roda dentro da mesma trava e do mesmo validador das ações
  atuais; teste com ID inválido antes de publicar.
- Gatilho não dispara em caso raro: a seção 1 do checklist (enquadramento) continua integral no grupo 1;
  o gatilho é camada adicional, não substituição.

## 9. Medição

Sem instrumento novo dentro do plugin. Depois da primeira execução com a versão nova, repetir fora do plugin a
mesma leitura feita para a linha de base: logs de sessão do Codex (chamadas, entrada nova, imagens),
matriz (evidências e recortes por grupo), auditoria-final.json (recortes reabertos), .rpmvni (itens gerados e
mantidos). Critério de aceitação do piloto: itens ≤ 45, recortes dos grupos ≤ 150, consultas de norma ≤ 200,
imagens da auditoria ≤ 100, e os 13 itens mantidos da execução de referência reaparecendo com veredito igual ou
melhor.

## 10. Insumos (pasta privada)

`C:\Users\smend\OneDrive\PMVNI\SIDNEY JUNIOR\ESTUDOS\2026-12-07-ocorrencias-frequentes\`, com `LEIA-ME.md`
listando: o relatório comparativo de despachos em texto; os itens dos sete .rpmvni (gerados, mantidos, ocultos);
os caminhos dos quatro .rpmvni de 1.1.x e da execução de referência; o resumo dos logs do Codex da linha de base.
