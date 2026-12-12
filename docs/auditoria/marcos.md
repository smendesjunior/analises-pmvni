# Marcos urbanos no visor 3D

Levantamento e ensaios de 12/12/2026.

## O que aparece no visor

O visor usa **41 blocos com referência visual individual e implantação cadastral**. O conjunto de ensaio contém 87 identificadores. Os **46 restantes são estudos inativos**. A contagem é por bloco. A Prefeitura e a Câmara ocupam uma só edificação, enquanto o mesmo edifício comercial pode reunir diversas feições do QGIS.

A presença de um nome no mapa, de um endereço no inventário ou de um telhado na ortofoto não autoriza a exibição de uma fachada. A seleção de modelos em [marcos.js](../../src/Pmvni.Imoveis/Visor/marcos.js) depende da lista `referencias`, das peças originais de `municipio3d.json` e da correspondência com uma única projeção ativa. O visor chama `MarcosVNI.preparar` com a configuração padrão. Somente os testes de geometria usam `somenteEstudo=true`. Os blocos sem modelo especial seguem a representação comum da cena. O estádio tem rotina própria.

Os modelos ativos aproveitam referências fotográficas descritas nas notas do projeto municipal. Essas notas registram a base da interpretação, sem atestar que todos os vãos, cores ou alturas foram medidos. O recorte pode excluir elementos da fotografia que estão fora da planta cadastral. Uma vistoria de campo e referências autorizadas das demais faces ainda são necessárias para verificar a fidelidade arquitetônica.

### Blocos ativos

| Conjunto | FID de referência da versão 5.4 | Blocos | Base visual e ressalvas |
|---|---|---:|---|
| Prefeitura e Câmara | 3295 | 1 | Pilotis, galerias e entrada da sede. A referência de 17 m diverge dos 11,5 m da base auxiliar. Lanternim, esquadrias e portas têm medidas aproximadas. |
| Matriz São Pedro Apóstolo | 2043 | 1 | Nave, entrada curva, painel e campanário. A cota da entrada situa a nave acima da galeria posterior. Vitrais, degraus e inclinações são interpretações. |
| Vizinhos da sede na Av. Evandi Américo Comarela | 3121, 3122, 3331–3338 | 10 | Fachada com lojas e varandas no nº 361. Quinas arredondadas, faixas horizontais e eixo envidraçado no nº 441. Cada feição conserva a sua planta. |
| IFES | 7627–7633 | 7 | Bloco frontal com pano de vidro convexo, pavilhões, alas de ensino, bloco de serviço e ginásio. Os acabamentos e a modulação vertical são estimados. Nos blocos 7627–7631, os peitoris térreos acompanham a inclinação do terreno por parede. |
| Hotel Esmig | 5564 | 1 | Apenas a porção cadastrada da fachada. Altura, esquadrias e letreiro estimados. |
| Fioravante Caliman | 3403, 3404, 3407, 3408 | 4 | Entrada voltada ao estacionamento, ala Salesianos, galeria e ginásio. Fotos enviadas em 12/12/2026 e ortofoto municipal. Rampa, pórtico, gradil, vãos, altura das palmeiras, claraboias e curvatura da cobertura estimados. |
| Posto Esmig | 2116 | 1 | Cobertura aberta, pilares e testeira interpretados das fotos. As ilhas têm posição aproximada. |
| Edifício comercial Esmig | 2207–2214, 7872, 7873 | 10 | Frente clara, comércio no térreo e janelas em faixas. O recuo da alvenaria impede sua sobreposição às vitrines e janelas altas. |
| Supermercado Pagotto no Centro | 3355, 3356 | 2 | Ala triangular da lanchonete e salão contíguo, com testeiras e vitrines. Estas plantas pertencem à unidade central. |
| SL Diesel e vizinho | 3705–3707, 3719 | 4 | Frente do galpão, compartimentos posteriores e edifício contíguo com quatro níveis de sacadas. |

### Estudos inativos

Os desenhos abaixo ficam disponíveis para verificar recortes e manter o histórico técnico. **Nenhum deles substitui o bloco comum na cena como fachada especial.** Cada caso exige validação de referência individual e implantação antes de uma eventual inclusão.

| Conjunto | Identificadores | Blocos | Pendência |
|---|---|---:|---|
| Vila Betânia, Avenida Lorenzo Zandonadi | 206, 2226, 2228, 2236 | 4 | Padaria Bel Pan, Pague Fácil, Hortifruti Codesso e Pagotto. A identificação utilizou o cadastro municipal, CNEFE ou OSM e ortofoto. Os cinco exaustores aparentes do Codesso não permitem deduzir a fachada. |
| Outros edifícios da Avenida Lorenzo Zandonadi | 2132, 2166–2169, 2220, 2221, 2223 | 8 | Numeração municipal disponível. Fachadas e ocupação comercial a confirmar. Os dois pontos atribuídos ao Restaurante Betânea divergem. A ortofoto tampouco confirma o estabelecimento no nº 331. |
| Igreja Santa Teresinha e anexo | 2412, 2413 | 2 | A planta triangular e a cruz aparecem na ortofoto. Faltam imagens dos detalhes da entrada e dos vitrais. |
| Marginais da BR na área central | 1809, 1810, 1812, 1823, 1911, 2820, 2886, 3097 | 8 | Hotel Canal, Restaurante Natureba, Multi Show, Nutribem e Caixa Econômica Federal. Os registros históricos ajudam a localizar as frentes. A ocupação e os detalhes de rua precisam de confirmação. |
| Fórum Desembargador José Vieira Coelho | 2883 | 1 | A planta é menor que a cobertura aparente na ortofoto. Faltam referências dos vãos e da galeria. |
| Hospital Padre Máximo e entorno | 3809–3811 | 3 | Acesso à emergência, anexos, ocupação do bloco defronte e esquadrias pendentes de verificação. |
| Centro de Eventos Padre Cleto Caliman | 5886–5891, 7618, 7619 | 8 | O pavilhão histórico e sete anexos antecedem a reconstrução de 2026. A configuração atual, as arquibancadas e as fachadas aguardam confirmação. |
| EEEFM Fioravante Caliman | 3406 | 1 | Anexo sem referência de fachada confirmada. |
| Demais postos | 4346, 5441, 7515, 6809, 1190, 7621 | 6 | VNI, Rota 262, Imigrante, Venturim, Mieis e Caliman. Faltam referências individuais das testeiras e apoios. A ortofoto próxima ao Venturim apresenta deslocamento de cerca de 34 m. No Caliman, a imagem antecede a construção e os números 118 e 130 aparecem em lotes contíguos. |
| Hotel Esmig | 5562, 5563 | 2 | Os fundos não têm documentação própria de fachada. A peça anterior do bloco frontal abrange cerca de 62 m, excede a planta de aproximadamente 21 m e coloca a torre fora do perímetro cadastral. A referência visual do mural não resolve a divergência. |
| Rodovenda e Alpes Hotel | 1003572, 1003578, 1003574 | 3 | Restituições visuais da base anterior, sem FID de edificação correspondente no QGIS. |

## Implantação e seleção

A origem local do terreno está em SIRGAS 2000 / UTM zona 24S, EPSG:31984. Em metros, o leste mede 268305,43 + X e o norte mede 7755933,60 − Z.

1. O adaptador do Editor associa as feições da camada corrente às projeções da base 5.4. Uma grade de 16 m reduz a busca. O código compara área e distância entre os contornos nos dois sentidos. Para algumas plantas revistas, a comparação aceita uma segunda referência com tolerância de 16 cm, que acomoda o arredondamento das coordenadas.
2. Se houver dois candidatos, um novo pátio interno, uma referência espacial diferente ou um contorno incompatível, a fachada especial fica desativada. O índice de uma nova exportação, isoladamente, não identifica o edifício.
3. O gerador orienta o anel vigente, compõe as peças e recorta os triângulos contra a planta, inclusive nas reentrâncias. O recorte interpola as cotas dos novos vértices. [detalhes.js](../../src/Pmvni.Imoveis/Visor/detalhes.js) acrescenta peças antes dessa operação. A base acompanha a área da projeção.
4. Os pisos externos usam a marca `externa`. A subdivisão pelas arestas da malha altimétrica faz os pisos acompanharem as mudanças de declive. O destaque da edificação exclui os pisos externos.
5. As peças do marco substituem o bloco comum e recebem a seleção vermelha e o vínculo da ficha do cadastro ativo. `fidOriginal` liga a feição ao inventário da versão de referência. As coberturas aparecem em branco. A iluminação distingue as águas do telhado. A cor de exibição não informa o material real.

## Fontes e direitos de uso

- Prefeitura Municipal de Venda Nova do Imigrante, cartografia do projeto QGIS do kit local, camadas de edificações, lotes e logradouros, base auxiliar de endereços e ortofotos municipais de Venda Nova, São João/Camargo e Caxixe. Foram examinados os recortes georreferenciados, o contorno e os endereços relevantes. Nenhum raster, cadastro de pessoas ou banco administrativo integral acompanha os programas. A data de aquisição das ortofotos não foi confirmada. O uso da base municipal segue a autorização do projeto e não pressupõe licença pública de redistribuição dos originais.
- Visor municipal 5.4, arquivo `municipio3d.json`. Os perfis e notas anteriores permanecem na fonte. Altimetria de terreno derivada do IEMA/GEOBASES, 2012–2015. Estimativas antigas de altura também usam Google Research Open Buildings 2.5D Temporal V1, 2023, CC BY 4.0, com dados Copernicus Sentinel-2. Ver [atribuição do produto](https://developers.google.com/earth-engine/datasets/catalog/GOOGLE_Research_open-buildings-temporal_v1) e [fonte complementar do visor](../../src/Pmvni.Imoveis/Visor/ALTURAS.md).
- [Prefeitura, endereço da sede](https://www.vendanova.es.gov.br/faleconosco.php), [TJES, endereço da comarca, p. 48](https://www.tjes.jus.br/corregedoria/wp-content/uploads/2020/09/Enderecos-Ramais_COMARCAS_20_07_2020.pdf#page=48), [SESA, Hospital Padre Máximo](https://saude.es.gov.br/maternidadessus) e [Polícia Científica, referência da Policlínica](https://pci.es.gov.br/agenda-de-contatos-2). As páginas foram usadas para conferir identificação e endereço.
- A [notícia municipal de 27/07/2026](https://www.vendanova.es.gov.br/noticia.php?id=6242) confirma a reconstrução do Polentão. A representação histórica permanece em estudo.
- [ANP, Censo Escolar e CNEFE](../../tools/urbano/fontes-oficiais.md) e [OpenStreetMap](https://www.openstreetmap.org/copyright), © colaboradores do OpenStreetMap, ODbL 1.0, foram usados para conferir identidade e posição relativa. O catálogo de POIs registra datas, licença e referência por item.

## Verificação e manutenção

- Em `node --test tests/visor/marcos.test.cjs`, os nove testes passaram. A primeira verificação usa a configuração real. Os ensaios com o catálogo completo incluem os modelos inativos para conferir os triângulos, as áreas, as reentrâncias, a orientação, as mudanças de FID e a rejeição de candidatos ambíguos. Há testes específicos para as vitrines do Esmig e as janelas em terreno inclinado no IFES.
- O ensaio local reproduziu a quantização em decímetros de 8.298 feições da camada municipal e carregou o adaptador do Editor. A configuração normal recuperou os **41 blocos ativos**. Os três remapeamentos corresponderam às referências 2207, 3356 e 3705.
- A união das projeções das peças internas no Shapely, em grade de 0,0001 m, apresentou área excedente máxima de 0,00283 m². A área sem cobertura ficou abaixo de 0,01 m² por bloco. Esses limites medem a consistência geométrica do recorte. A exatidão cartográfica depende dos dados de origem.
- O ensaio WebGL no Edge mostrou sobreposição de planos nas vitrines do Esmig e o terreno encobrindo parte de uma janela do bloco 7627. Novas vistas após a correção mostraram as vitrines e o peitoril visíveis. A frente do Hotel Esmig voltou à representação comum. A inspeção da cena não equivale à comparação direta com fotografias originais de todas as faces.

Para atualizar um caso, confira o vínculo no inventário, o contorno QGIS e a correspondência com a referência autorizada. Registre a proveniência, a data e os limites do levantamento. Revise o conteúdo de `municipio3d.json`, as referências de planta em `revisoes` e, se aplicável, a composição em `marcos.js`. Só inclua um FID em `referencias` quando a fachada estiver identificada e compatível com a projeção do cadastro. Repita os testes de geometria, a inspeção visual e a seleção no visor.
