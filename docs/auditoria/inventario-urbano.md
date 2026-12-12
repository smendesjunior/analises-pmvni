# Inventário urbano de Venda Nova do Imigrante

Levantamento de 2026-12-12. O roteiro contém **328 alvos** em 17 seções, incluindo 31 áreas territoriais e 26 vias ou classes de circulação. O cadastro reúne **577 registros**, dos quais 565 têm posição e 12 aguardam localização. Há 21 registros associados a 37 identificadores de modelo distintos. Uma instituição pode ocupar vários blocos e um bloco pode abrigar diversas instituições.

**108 alvos sem vínculo** exigem investigação. Outros 17 têm apenas correspondência com nomes de eixos e 8 remetem exclusivamente a registros sem posição. As classes com amostras continuam abertas. Nenhuma dessas contagens certifica a fidelidade arquitetônica ou a cobertura integral de um lugar.

## Leitura das contagens

- Cada linha de `levantamento.txt` conta uma vez na sua seção. A lista de pontos inclui achados adicionais, referências históricas e serviços instalados no mesmo imóvel.
- A comparação usa nomes e apelidos completos da mesma categoria, sem distinguir caixa, pontuação ou acentos. Há também associações editoriais explícitas por ID para grafias, grupos e serviços compartilhados. O cruzamento não move pontos.
- **Sem vínculo** indica ausência de associação neste cruzamento. Outras camadas do visor podem representar o elemento. **Eixo** indica somente o nome da via em `municipio3d.json`, após expandir abreviaturas. O levantamento transversal permanece necessário.
- **Sem posição** exige rever a implantação. **Amostra** indica exemplos de uma classe ou parte de um conjunto. **Com posição** exige conferir identidade, acessos, implantação e representação. Coordenadas podem indicar entradas, eixos ou referências cartográficas.
- **Com FID** indica vínculo com ao menos uma malha do visor. Conferir geometria, altura, coberturas, materiais e fachadas, em especial nos casos históricos ou provisórios. Praças, trevos e demais estruturas desenhadas em outras camadas podem ter geometria sem FID de edifício.

| Seção | Alvos | Sem vínculo | Eixo | Sem posição | Amostra | Com posição | Com FID |
| --- | --- | --- | --- | --- | --- | --- | --- |
| Acessos e marcos | 19 | 12 | 0 | 0 | 3 | 4 | 0 |
| Administração e serviços públicos | 31 | 2 | 0 | 2 | 1 | 20 | 6 |
| Cultura e turismo | 23 | 9 | 0 | 0 | 2 | 12 | 0 |
| Espaços públicos | 20 | 14 | 0 | 0 | 2 | 4 | 0 |
| Religião | 21 | 4 | 0 | 0 | 3 | 13 | 1 |
| Educação | 25 | 0 | 0 | 5 | 1 | 17 | 2 |
| Saúde | 14 | 3 | 0 | 1 | 3 | 7 | 0 |
| Combustíveis | 7 | 0 | 0 | 0 | 0 | 6 | 1 |
| Comércio | 25 | 8 | 0 | 0 | 7 | 9 | 1 |
| Bancos e serviços | 20 | 6 | 0 | 0 | 1 | 13 | 0 |
| Hospedagem e alimentação | 14 | 6 | 0 | 0 | 2 | 6 | 0 |
| Esporte | 14 | 3 | 0 | 0 | 7 | 2 | 2 |
| Transporte | 4 | 1 | 0 | 0 | 2 | 1 | 0 |
| Infraestrutura | 15 | 11 | 0 | 0 | 4 | 0 | 0 |
| Paisagem | 19 | 14 | 0 | 0 | 1 | 4 | 0 |
| Vias e mobilidade | 26 | 8 | 17 | 0 | 0 | 1 | 0 |
| Território | 31 | 7 | 0 | 0 | 0 | 24 | 0 |
| **Total** | 328 | 108 | 17 | 8 | 39 | 143 | 13 |

## Situações registradas no cadastro

| Situação | Registros |
| --- | --- |
| alças estimadas | 12 |
| fachada pendente | 33 |
| parcial | 23 |
| pendente | 12 |
| referência | 494 |
| trechos restituídos | 3 |

## Localizações pendentes

| ID | Nome | Motivo ou providência |
| --- | --- | --- |
| cnes-7144024 | SAMU 192 Espírito Santo A 70 | Coordenada do CNES incompatível com a rodovia. Conferir localização. |
| cnes-9470379 | Laboratório Municipal de Venda Nova do Imigrante | Coordenada do CNES fora do bairro. |
| cnes-9217428 | Laboclin Laboratório de Análises Clínicas | Coordenada do CNES fora do bairro. |
| inep-32030169 | EMEIEF Pindobas | Nova sede de dois pavimentos inaugurada em 27/08/2026. Descartadas as posições anteriores. |
| inep-32082916 | EMEI Vila Betânia | Ativa no Censo 2025. Não reutilizar posição da antiga EMEI Vovó Helena Sossai. |
| inep-32071370 | EMEI Vovó Helena Sossai | Censo 2025 com situação 2. Nova unidade inaugurada em 27/08/2026 na Tapera. Posição antiga em Vila Betânia descartada. |
| pmvni-semear | Projeto Semear de Vargem Grande | Sede transferida de São Roque em 2026. Ponto de 2022 desatualizado. |
| pmvni-anexo | Secretaria Municipal de Serviços de Interior e Transportes | Anexo sem implantação confirmada. |
| pmvni-fazenda | Secretaria Municipal de Fazenda | A referência municipal situa a Sala do Empreendedor e do Cidadão ao lado do Fórum. Conferir mudança de uso. |
| pmvni-tutelar | Conselho Tutelar | Desconsiderado o ponto antigo de Vila da Mata no CNEFE. |
| pmvni-conviver | Centro de Convivência do Idoso | Conferir implantação. |
| mpes-promotoria | Promotoria de Justiça de Venda Nova do Imigrante | CNEFE estimado, descartado. Licitação para a nova sede em 2026. Conferir mudança. |

## Conferência item a item

Os códigos apontam para a lista nominal ao final. As associações por amostra não pretendem enumerar todos os exemplares de uma classe.

### Acessos e marcos

| Alvo | Cruzamento | IDs | Situação e pendências |
| --- | --- | --- | --- |
| Portal de entrada | Sem vínculo | — | Identificar e localizar. |
| BR-262 sentido Vitória | Com posição | br-vitoria | referência (1) |
| BR-262 sentido Belo Horizonte | Com posição | br-belo-horizonte | referência (1) |
| Trevo central | Com posição | trevo-10 | alças estimadas (1) |
| Trevo São João de Viçosa | Com posição | trevo-1, trevo-2 | alças estimadas (2) |
| Trevo do Supermercado Pizzol | Sem vínculo | — | Identificar e localizar. |
| Acesso a Caxixe | Sem vínculo | — | Identificar e localizar. |
| Acesso a Alto Bananeiras | Sem vínculo | — | Identificar e localizar. |
| Acesso a Vargem Grande | Sem vínculo | — | Identificar e localizar. |
| Acesso a Pindobas | Sem vínculo | — | Identificar e localizar. |
| Acesso à Rodovia Pedro Cola | Sem vínculo | — | Identificar e localizar. |
| Interseções BR-262 | Amostra | trevo-12 | alças estimadas (1) Rever abrangência. |
| Viadutos | Sem vínculo | — | Identificar e localizar. |
| Pontes urbanas | Amostra | 74 itens na lista de Acessos e marcos | Separar os vãos urbanos e rurais do conjunto municipal. referência (74) Rever abrangência. |
| Rotatórias | Amostra | trevo-11 | alças estimadas (1) Rever abrangência. |
| Monumentos dos trevos | Sem vínculo | — | Identificar e localizar. |
| Letreiros turísticos | Sem vínculo | — | Identificar e localizar. |
| Marcos da imigração italiana | Sem vínculo | — | Identificar e localizar. |
| Placas monumentais dos bairros | Sem vínculo | — | Identificar e localizar. |

### Administração e serviços públicos

| Alvo | Cruzamento | IDs | Situação e pendências |
| --- | --- | --- | --- |
| Prefeitura Municipal | Com FID | cnefe-220007053 | parcial (1) |
| Câmara Municipal | Com FID | pmvni-camara | parcial (1) |
| Fórum Desembargador José Vieira Coelho | Com posição | cnefe-109275554 | fachada pendente (1) |
| Ministério Público | Sem posição | mpes-promotoria | pendente (1) |
| Defensoria Pública | Com posição | dpes-vni | fachada pendente (1) |
| Delegacia da Polícia Civil | Com posição | cnefe-223920644 | referência (1) |
| Polícia Militar | Com posição | cnefe-39934675, cnefe-39938439 | referência (2) |
| Bombeiro Militar | Com posição | cnefe-201308291 | referência (1) |
| Defesa Civil | Sem vínculo | — | Identificar e localizar. |
| CIRETRAN | Com posição | cnefe-109275518 | referência (1) |
| Correios | Com posição | cnefe-39934558, cnefe-216756609, cnefe-196636207 | referência (3) |
| Centro Agroambiental | Com posição | cnefe-97791889 | referência (1) |
| INCAPER | Com posição | incaper-vni | referência (1) |
| IDAF | Com posição | idaf-vni | referência (1) |
| CESAN | Com posição | cnefe-39931850, cnefe-39934696 | referência (2) |
| EDP | Com posição | cnefe-97791888 | referência (1) |
| Almoxarifado Central | Com posição | cnefe-98505796 | referência (1) |
| Secretaria Municipal de Obras | Com FID | pmvni-secretaria-6 | parcial (1) |
| Secretaria Municipal de Agricultura | Com posição | pmvni-agricultura | referência (1) |
| Secretaria Municipal de Educação | Com FID | pmvni-secretaria-10 | parcial (1) |
| Secretaria Municipal de Saúde | Com FID | pmvni-secretaria-5 | parcial (1) |
| Secretaria Municipal de Assistência Social | Com FID | pmvni-secretaria-4 | parcial (1) |
| Secretaria Municipal de Turismo | Com posição | pmvni-turismo | referência (1) |
| Conselho Tutelar | Sem posição | pmvni-tutelar | pendente (1) |
| CRAS | Com posição | cnefe-39934751 | referência (1) |
| CREAS | Com posição | cnefe-39932929 | referência (1) |
| Sedes descentralizadas | Sem vínculo | — | Identificar e localizar. |
| Cartório de Registro de Imóveis | Com posição | cnefe-196634303 | referência (1) |
| Galeria Via Veneto | Com posição | cnefe-39936843 | referência (1) |
| Cartório de Registro Civil | Com posição | tjes-registro-civil | referência (1) |
| Outros cartórios | Amostra | cnefe-109275557, tjes-tabelionato-notas | referência (2) Rever abrangência. |

### Cultura e turismo

| Alvo | Cruzamento | IDs | Situação e pendências |
| --- | --- | --- | --- |
| Centro de Eventos Padre Cleto Caliman | Com posição | cnefe-39933304 | fachada pendente (1) |
| Complexo da Festa da Polenta | Amostra | cnefe-39933304 | fachada pendente (1) Rever abrangência. |
| AFEPOL | Com posição | cnefe-39933274 | referência (1) |
| Centro Cultural e Turístico Máximo Zandonadi | Com posição | cnefe-215218641 | referência (1) |
| AMENA | Com posição | cnefe-39933289 | referência (1) |
| Biblioteca Pública Municipal | Com posição | cnefe-39933306 | referência (1) |
| Posto de Informações Turísticas | Com posição | pmvni-loja-agroturismo | referência (1) |
| Loja do Agroturismo e Artesanato | Com posição | pmvni-loja-agroturismo | referência (1) |
| Feira da Agricultura Familiar | Com posição | pmvni-feira | referência (1) |
| Casarão do Scabello | Sem vínculo | — | Identificar e localizar. |
| Casa Nostra | Sem vínculo | — | Identificar e localizar. |
| Orquidário Sávio Caliman | Com posição | osm-453724670 | referência (1) |
| Fazenda Saúde | Com posição | osm-453709370, cnefe-39935567, cnefe-39935568 | referência (3) |
| Fazenda Bella Toza | Sem vínculo | — | Identificar e localizar. |
| Sítio Lourenção | Com posição | osm-453709917 | referência (1) |
| Cervejaria Altezza | Sem vínculo | — | Identificar e localizar. |
| Cervejaria Grecco | Sem vínculo | — | Identificar e localizar. |
| Vinícola Tonole | Com posição | cnefe-196901953 | referência (1) |
| Cachaça Temosinha | Sem vínculo | — | Identificar e localizar. |
| Casa Velha Colha e Pague | Sem vínculo | — | Identificar e localizar. |
| Casarões históricos | Sem vínculo | — | Identificar e localizar. |
| Arquitetura da imigração italiana | Sem vínculo | — | Identificar e localizar. |
| Outros espaços de eventos | Amostra | osm-1034884609 | referência (1) Rever abrangência. |

### Espaços públicos

| Alvo | Cruzamento | IDs | Situação e pendências |
| --- | --- | --- | --- |
| Praça Padre Emílio | Com posição | osm-361783471 | parcial (1) |
| Praça Dom Bosco | Com posição | cnefe-39932904 | parcial (1) |
| Monumento a Dom Bosco | Sem vínculo | — | Identificar e localizar. |
| Praça São Pedro | Sem vínculo | — | Conferir se é outra denominação da Praça Padre Emílio. |
| Praça Nova Batista Pagotto | Sem vínculo | — | Identificar e localizar. |
| Praça Vila da Mata | Com posição | osm-361783433 | referência (1) |
| Praça Aldo Minete | Com posição | osm-476632243 | referência (1) |
| Praças de São João de Viçosa | Sem vínculo | — | Há um parquinho no cadastro. Falta identificar a praça. |
| Praças de Caxixe | Sem vínculo | — | Identificar e localizar. |
| Praças de Vargem Grande | Sem vínculo | — | Identificar e localizar. |
| Praças de Alto Bananeiras | Sem vínculo | — | Identificar e localizar. |
| Outras praças | Amostra | cnefe-39936964, cnefe-223920604, cnefe-196708899 | referência (3) Rever abrangência. |
| Pistas de skate | Sem vínculo | — | Identificar e localizar. |
| Academias populares | Sem vínculo | — | Identificar e localizar. |
| Parques infantis | Amostra | cnefe-201308264 | referência (1) Rever abrangência. |
| Áreas de convivência | Sem vínculo | — | Identificar e localizar. |
| Jardins públicos | Sem vínculo | — | Identificar e localizar. |
| Mirantes urbanos | Sem vínculo | — | Identificar e localizar. |
| Áreas de caminhada | Sem vínculo | — | Identificar e localizar. |
| Outros espaços públicos de lazer | Sem vínculo | — | Identificar e localizar. |

### Religião

| Alvo | Cruzamento | IDs | Situação e pendências |
| --- | --- | --- | --- |
| Igreja Matriz São Pedro Apóstolo | Com FID | cnefe-39933264 | parcial (1) |
| Igreja Santa Terezinha | Com posição | cnefe-94369988 | fachada pendente (1) |
| Igreja São João Batista | Com posição | cnefe-39938774 | referência (1) |
| Igreja Católica de Alto Bananeiras | Com posição | cnefe-39935445 | referência (1) |
| Igreja de Pindobas | Sem vínculo | — | Identificar e localizar. |
| Igreja Nossa Senhora da Saúde | Sem vínculo | — | Identificar e localizar. |
| Igreja Católica de Caxixe | Com posição | cnefe-39937609 | referência (1) |
| Igreja São Pedro de Alto Caxixe | Com posição | osm-9533128953 | Rever possível correspondência com a Igreja Católica de Caxixe. referência (1) |
| Igreja Católica de São Rafael | Sem vínculo | — | Identificar e localizar. |
| Igreja São José do Alto Viçosa | Com posição | cnefe-215837507 | Conferir invocação e denominação da comunidade. referência (1) |
| Igreja São José da Rodovia Pedro Cola | Com posição | osm-1054760110 | referência (1) |
| Primeira Igreja Batista | Sem vínculo | — | Identificar e localizar. |
| Assembleia de Deus Central | Com posição | cnefe-39932878 | referência (1) |
| Igreja Cristã Maranata | Com posição | cnefe-39931613 | referência (1) |
| Igreja Presbiteriana | Com posição | cnefe-223920724 | referência (1) |
| Igreja Universal | Com posição | cnefe-39931659 | referência (1) |
| Assembleia de Deus Monte Sião | Com posição | cnefe-39934150 | referência (1) |
| Fraternidade Espírita Boa Nova | Com posição | cnefe-39934867 | referência (1) |
| Outras igrejas e capelas | Amostra | cnefe-94370453, cnefe-99842412, cnefe-197215050 | referência (3) Rever abrangência. |
| Cemitérios | Amostra | cnefe-39935749, cnefe-215837514, cnefe-104689890 | referência (3) Rever abrangência. |
| Capelas mortuárias | Amostra | cnefe-104689890, cnefe-39937628 | referência (2) Rever abrangência. |

### Educação

| Alvo | Cruzamento | IDs | Situação e pendências |
| --- | --- | --- | --- |
| IFES | Com FID | inep-32115032 | parcial (1) |
| Fioravante Caliman | Com posição | inep-32030177 | fachada pendente (1) |
| EEEF Domingos Perim | Com posição | inep-32030142 | referência (1) |
| Liberal Zandonadi | Com posição | inep-32030150 | referência (1) |
| Atílio Pizzol | Com posição | inep-32030126 | referência (1) |
| EMEF Caxixe | Com posição | inep-32030134 | referência (1) |
| EMEIEF Pindobas | Sem posição | inep-32030169 | pendente (1) |
| Antenor Honório Pizzol | Com posição | inep-32066562 | referência (1) |
| Antônio Roberto Feitosa | Com posição | inep-32030380 | referência (1) |
| EMEI Caxixe | Com posição | inep-32081685 | referência (1) |
| Flor de Ipê | Com posição | inep-32081693 | referência (1) |
| James Yung | Com posição | inep-32073658 | referência (1) |
| Jardim Camargo | Com posição | inep-32071388 | referência (1) |
| EMEI Vila Betânia | Sem posição | inep-32082916 | pendente (1) |
| EMEI Vila da Mata | Com posição | inep-32071361 | referência (1) |
| Vovó Elvira | Com posição | inep-32071396 | referência (1) |
| Vovó Helena Sossai | Sem posição | inep-32071370 | pendente (1) |
| Novas escolas de Vargem Grande | Sem posição | inep-32030169 | pendente (1) Rever abrangência. |
| Projeto Semear | Sem posição | pmvni-semear | pendente (1) |
| COOPEDUCAR | Com posição | inep-32073739 | referência (1) |
| APAE | Com posição | inep-32030037 | referência (1) |
| FAVENI | Com FID | cnefe-39931936 | parcial (1) |
| SENAC | Com posição | cnefe-201374648 | referência (1) |
| Antigo Colégio Salesiano | Com posição | cnefe-39931981 | referência (1) |
| Outras escolas | Amostra | inep-32071957, cnefe-223920554, cnefe-39939063 | referência (3) Rever abrangência. |

### Saúde

| Alvo | Cruzamento | IDs | Situação e pendências |
| --- | --- | --- | --- |
| Hospital Padre Máximo | Com posição | cnefe-99324822 | fachada pendente (1) |
| Policlínica | Com posição | cnefe-99324821 | referência (1) |
| Unidade de Saúde da Família de Vila da Mata | Com posição | cnefe-39934756 | referência (1) |
| Unidade de Saúde da Família do Bairro Minete | Com posição | cnefe-39936250 | referência (1) |
| Unidade de Saúde da Família de São João de Viçosa | Com posição | cnefe-39939100 | referência (1) |
| Unidade de Saúde da Família de Vargem Grande | Com posição | cnes-2466228 | referência (1) |
| Unidade de Saúde da Família de Alto Caxixe | Com posição | cnefe-39937626 | referência (1) |
| Farmácia Básica Municipal | Sem vínculo | — | Identificar e localizar. |
| Centro de Especialidades | Sem vínculo | — | Identificar e localizar. |
| Atendimento psicossocial | Sem vínculo | — | Identificar e localizar. |
| SAMU | Sem posição | cnes-7144024 | pendente (1) |
| Clínicas médicas | Amostra | cnes-550019, osm-4701409738 | referência (2) Rever abrangência. |
| Laboratórios | Amostra | cnes-9470379, cnes-9217428, cnes-2913240 | pendente (2), referência (1) Rever abrangência. |
| Outros equipamentos de saúde | Amostra | cnes-3046109, cnes-6059538 | referência (2) Rever abrangência. |

### Combustíveis

| Alvo | Cruzamento | IDs | Situação e pendências |
| --- | --- | --- | --- |
| Posto Esmig | Com FID | anp-1018160 | parcial (1) |
| Posto VNI | Com posição | anp-1269467 | fachada pendente (1) |
| Posto Mieis | Com posição | anp-162034 | fachada pendente (1) |
| Posto Venturim | Com posição | anp-1018822 | fachada pendente (1) |
| Posto Caliman | Com posição | anp-1261946 | fachada pendente (1) |
| Posto Imigrante | Com posição | anp-1010175 | fachada pendente (1) |
| Posto Rota 262 | Com posição | anp-1271691 | fachada pendente (1) |

### Comércio

| Alvo | Cruzamento | IDs | Situação e pendências |
| --- | --- | --- | --- |
| Supermercado Central | Com posição | cnefe-39933462 | referência (1) |
| Multi Show Supermercados | Com posição | cnefe-39934206 | referência (1) |
| Pagotto Centro | Com FID | osm-3919305334 | parcial (1) |
| Pagotto Vila Betânia | Com posição | cnefe-39932586 | fachada pendente (1) |
| Pagotto Providência | Sem vínculo | — | Identificar e localizar. |
| Supermercado Mieis | Com posição | cnefe-39937615 | referência (1) |
| Pizzol Vila Betânia | Sem vínculo | — | O estabelecimento Pizol de Esplanada tem outra localização. |
| Pizzol São João de Viçosa | Com posição | cnefe-94370680 | referência (1) |
| Supermercado Pontual | Com posição | cnefe-39939130 | referência (1) |
| Supermercado Nutribem | Com posição | cnefe-39932075 | fachada pendente (1) |
| Vila Supermercados | Sem vínculo | — | Identificar e localizar. |
| Supermercado Pravato | Sem vínculo | — | Identificar e localizar. |
| Mercado Imigrante | Com posição | cnefe-39934608 | referência (1) |
| Perim Café | Com posição | cnefe-39936845 | referência (1) |
| Casa Universo | Sem vínculo | — | Identificar e localizar. |
| Galerias comerciais do Centro | Amostra | cnefe-39936843 | referência (1) Rever abrangência. |
| Materiais de construção | Amostra | cnefe-39938721, cnefe-39936841, cnefe-39934826, cnefe-201303544, cnefe-94370536, cnefe-39937619 | referência (6) Rever abrangência. |
| Concessionárias | Amostra | cnefe-39936537 | referência (1) Rever abrangência. |
| Máquinas agrícolas | Amostra | cnefe-39933914, cnefe-223920536, cnefe-39933269 | referência (3) Rever abrangência. |
| Oficinas e centros automotivos | Amostra | cnefe-39936258, osm-13112569325 | referência (2) Rever abrangência. |
| Móveis e eletrodomésticos | Amostra | cnefe-39931663, cnefe-224714971, cnefe-39938577, cnefe-39934654, cnefe-39934630 | referência (5) Rever abrangência. |
| Armazéns e centros de distribuição | Amostra | osm-232914173 | referência (1) Rever abrangência. |
| Comércios de esquina | Sem vínculo | — | Identificar e localizar. |
| Fachadas comerciais marcantes | Sem vínculo | — | Identificar e localizar. |
| Comércio da BR-262 | Sem vínculo | — | Identificar e localizar. |

### Bancos e serviços

| Alvo | Cruzamento | IDs | Situação e pendências |
| --- | --- | --- | --- |
| Banco do Brasil | Com posição | cnefe-109275526 | referência (1) |
| Banestes | Com posição | cnefe-39931739 | referência (1) |
| Bradesco | Com posição | cnefe-196634343 | referência (1) |
| Caixa Econômica Federal | Com posição | cnefe-39931904 | fachada pendente (1) |
| Sicoob Centro | Sem vínculo | — | Conferir unidade distinta do Sicoob de São Pedro. |
| Sicoob Vila Betânia | Com posição | cnefe-100726188 | referência (1) |
| Sicoob São João de Viçosa | Com posição | cnefe-39939101 | referência (1) |
| CDL | Sem vínculo | — | Identificar e localizar. |
| Rádio FMZ | Com posição | cnefe-39933262 | referência (1) |
| Rádio Comunitária | Com posição | cnefe-39933424 | referência (1) |
| Farmácia Catelan | Sem vínculo | — | Identificar e localizar. |
| Farmácia Feitosa Centro | Com posição | cnefe-196634246 | referência (1) |
| Farmácia Feitosa Vila Betânia | Sem vínculo | — | Identificar e localizar. |
| Farmácia Santa Terezinha Centro | Com posição | cnefe-39931685 | referência (1) |
| Farmácia Santa Terezinha Vila Betânia | Com posição | cnefe-39932829 | referência (1) |
| Farmácia Venda Nova | Com posição | cnefe-39931695 | referência (1) |
| Farmácia São Pedro | Sem vínculo | — | Identificar e localizar. |
| Farmácia Roriz | Sem vínculo | — | Identificar e localizar. |
| Farmácia São Bento | Com posição | cnefe-196635874 | referência (1) |
| Outras instituições financeiras | Amostra | osm-11506061459, cnefe-216007074 | referência (2) Rever abrangência. |

### Hospedagem e alimentação

| Alvo | Cruzamento | IDs | Situação e pendências |
| --- | --- | --- | --- |
| Alpes Hotel | Com posição | cnefe-39934570 | fachada pendente (1) |
| Hotel Canal | Com posição | cnefe-39931646 | fachada pendente (1) |
| Pousada Bella Vista | Com posição | cnefe-196901728 | referência (1) |
| Pousada do Nonno | Com posição | cnefe-112618597 | referência (1) |
| Pousada Benaflo | Sem vínculo | — | Identificar e localizar. |
| Casato Caliman | Sem vínculo | — | Identificar e localizar. |
| Recanto La Bella Vista | Sem vínculo | — | Identificar e localizar. |
| Refúgio Della Birra | Com posição | cnefe-196901601 | referência (1) |
| Refúgio Tapera | Sem vínculo | — | Identificar e localizar. |
| Chalés Vale das Pedras | Sem vínculo | — | Identificar e localizar. |
| Paraíso Bar | Com posição | cnefe-39935066 | referência (1) |
| Restaurantes do Centro | Amostra | cnefe-39934562, cnefe-109275478 | referência (2) Rever abrangência. |
| Restaurantes da BR-262 | Sem vínculo | — | Identificar e localizar. |
| Outras hospedagens | Amostra | cnefe-39933430, cnefe-39938667, cnefe-39934152, osm-817354088 | fachada pendente (1), referência (3) Rever abrangência. |

### Esporte

| Alvo | Cruzamento | IDs | Situação e pendências |
| --- | --- | --- | --- |
| Estádio Olímpio Perim | Com FID | cnefe-39933154 | parcial (1) |
| CREVEN | Com posição | osm-11518891432 | referência (1) |
| Ginásio do Fioravante Caliman | Com posição | ginasio-fioravante | fachada pendente (1) |
| Ginásio do IFES | Com FID | ginasio-ifes | parcial (1) |
| Quadras municipais | Amostra | cnefe-201376279, cnefe-201303625, cnefe-39934110, cnefe-39934083 | Conferir a titularidade. referência (4) Rever abrangência. |
| Campos de São João de Viçosa | Amostra | cnefe-201308269 | referência (1) Rever abrangência. |
| Campos de Caxixe | Amostra | cnefe-39937595 | referência (1) Rever abrangência. |
| Campos de Vargem Grande | Amostra | cnefe-39935195 | referência (1) Rever abrangência. |
| Outros campos | Amostra | cnefe-223920647, cnefe-39935657, cnefe-216756825, cnefe-197188347 | referência (4) Rever abrangência. |
| Ginásios poliesportivos | Amostra | cnefe-39938775, cnefe-39935747, cnefe-94370456, cnefe-39935638 | referência (4) Rever abrangência. |
| Pista de skate da Praça Padre Emílio | Sem vínculo | — | Identificar e localizar. |
| Academias ao ar livre | Sem vínculo | — | Identificar e localizar. |
| Clubes recreativos | Amostra | cnefe-94369539, cnefe-216967055 | referência (2) Rever abrangência. |
| Outros complexos esportivos | Sem vínculo | — | Identificar e localizar. |

### Transporte

| Alvo | Cruzamento | IDs | Situação e pendências |
| --- | --- | --- | --- |
| Terminal Rodoviário | Com posição | cnefe-39934560 | fachada pendente (1) |
| Pontos de embarque e desembarque | Amostra | 19 itens na lista de Transporte | referência (19) Rever abrangência. |
| Abrigos de ônibus | Amostra | 11 itens na lista de Transporte | referência (11) Rever abrangência. |
| Estacionamentos públicos | Sem vínculo | — | A titularidade dos estacionamentos ainda requer conferência. |

### Infraestrutura

| Alvo | Cruzamento | IDs | Situação e pendências |
| --- | --- | --- | --- |
| Reservatórios elevados | Sem vínculo | — | O tipo do reservatório de Camargo não está comprovado. |
| Estações da CESAN | Amostra | cnefe-196706469 | referência (1) Rever abrangência. |
| Subestações elétricas | Sem vínculo | — | Identificar e localizar. |
| Torres de telecomunicações | Amostra | osm-7898644505, osm-7898655845, osm-7898655846, osm-7898655851, osm-7898673098, osm-7898685712, osm-10921973558 | referência (7) Rever abrangência. |
| Torre de TV | Sem vínculo | — | As torres do OSM não comprovam a função de transmissão de TV. |
| Mirante da Torre de TV | Sem vínculo | — | Identificar e localizar. |
| Antenas de rádio | Sem vínculo | — | Identificar e localizar. |
| Transmissão de energia | Sem vínculo | — | Identificar e localizar. |
| Iluminação pública | Sem vínculo | — | Identificar e localizar. |
| Galpões industriais | Sem vínculo | — | Identificar e localizar. |
| Silos | Amostra | osm-232914173, osm-1015829874 | referência (2) Rever abrangência. |
| Armazéns agrícolas | Amostra | osm-232914173 | referência (1) Rever abrangência. |
| Beneficiadoras de café | Sem vínculo | — | Identificar e localizar. |
| Cooperativas agrícolas | Sem vínculo | — | Identificar e localizar. |
| Outras estruturas industriais | Sem vínculo | — | Identificar e localizar. |

### Paisagem

| Alvo | Cruzamento | IDs | Situação e pendências |
| --- | --- | --- | --- |
| Pedra do Rêgo | Com posição | osm-655973489 | referência (1) |
| Morro do Filletti | Sem vínculo | — | Identificar e localizar. |
| Pedra do Já 7 | Sem vínculo | — | Identificar e localizar. |
| Serra do Engano | Sem vínculo | — | Identificar e localizar. |
| Sete Curvas | Sem vínculo | — | Identificar e localizar. |
| Lago de Alto Bananeiras | Com posição | osm-343506419 | referência (1) |
| Cachoeira de Alto Bananeiras | Sem vínculo | — | Identificar e localizar. |
| Caxixe Frio | Com posição | osm-3918603111 | referência (1) |
| Rampa de voo livre | Com posição | osm-969854703 | referência (1) |
| Rio Viçosa | Sem vínculo | — | Identificar e localizar. |
| Córregos urbanos | Sem vínculo | — | Identificar e localizar. |
| Lagos e reservatórios | Amostra | osm-343506419, cnefe-39891324 | referência (2) Rever abrangência. |
| Áreas de preservação permanente | Sem vínculo | — | Identificar e localizar. |
| Fragmentos florestais | Sem vínculo | — | Identificar e localizar. |
| Encostas | Sem vínculo | — | Identificar e localizar. |
| Montanhas e rochas | Sem vínculo | — | Identificar e localizar. |
| Áreas agrícolas | Sem vínculo | — | Identificar e localizar. |
| Cafezais | Sem vínculo | — | Identificar e localizar. |
| Taludes e contenções | Sem vínculo | — | Identificar e localizar. |

### Vias e mobilidade

| Alvo | Cruzamento | IDs | Situação e pendências |
| --- | --- | --- | --- |
| BR-262 | Eixo | — | Eixo 3D — BR 262. Conferir traçado e seções. |
| Avenida Domingos Perim | Eixo | — | Eixo 3D — AVENIDA DOMINGOS PERIM. Conferir traçado e seções. |
| Avenida Evandi Américo Comarela | Eixo | — | Eixo 3D — AVENIDA EVANDI AMERICO COMARELA. Conferir traçado e seções. |
| Avenida Ângelo Altoé | Eixo | — | Eixo 3D — AVN ANGELO ALTOÉ. Conferir traçado e seções. |
| Avenida Elizabeth Minete Perim | Eixo | — | Eixo 3D — AVENIDA  ELIZABETH MINETE PERIM. Conferir traçado e seções. |
| Avenida Lorenzo Zandonadi | Sem vínculo | — | A base 3D registra Rua Lorenzo Zandonadi. Confirmar a denominação oficial. |
| Avenida Antônio Roberto Feitosa | Eixo | — | Eixo 3D — AVENIDA ANTONIO ROBERTO FEITOSA. Conferir traçado e seções. |
| Avenida 29 de Julho | Eixo | — | Eixo 3D — AVENIDA 29 DE JULHO. Conferir traçado e seções. |
| Avenida Prefeito Nicolau Falchetto | Eixo | — | Eixo 3D — AVENIDA PREFEITO NICOLAU FALCHETTO. Conferir traçado e seções. |
| Avenida Nona Vitória | Eixo | — | Eixo 3D — AVENIDA NONA VITORIA. Conferir traçado e seções. |
| Avenida 24 de Junho | Eixo | — | Eixo 3D — AVENIDA 24 DE JUNHO. Conferir traçado e seções. |
| Avenida Nelson Mieis | Eixo | — | Eixo 3D — AV. NELSON MIEIS. Conferir traçado e seções. |
| Avenida Máximo Zandonadi | Sem vínculo | — | A base 3D registra Avenida Máximo Zandonade. |
| Avenida Elisa Lorenzon Altoé | Eixo | — | Eixo 3D — AVENIDA ELISA LORENZON ALTOE. Conferir traçado e seções. |
| Rua Lourenço Lorenção | Eixo | — | Eixo 3D — RUA LOURENCO LORENCAO. Conferir traçado e seções. |
| Rua Ângelo Perim | Eixo | — | Eixo 3D — RUA ANGELO PERIM. Conferir traçado e seções. |
| Rodovia Pedro Cola | Eixo | — | Eixo 3D — RODOVIA PEDRO COLA. Conferir traçado e seções. |
| Rodovia dos Produtores | Eixo | — | Eixo 3D — RODOVIA DOS PRODUTORES. Conferir traçado e seções. |
| ES-166 | Sem vínculo | — | Identificar, delimitar e levantar. |
| ES-477 | Eixo | — | Eixo 3D — ROD  ES-477, ROD ES 477. Conferir traçado e seções. |
| Marginais da BR-262 | Sem vínculo | — | Identificar, delimitar e levantar. |
| Ruas transversais | Sem vínculo | — | Identificar, delimitar e levantar. |
| Acessos aos equipamentos públicos | Sem vínculo | — | Identificar, delimitar e levantar. |
| Ruas comerciais | Sem vínculo | — | Identificar, delimitar e levantar. |
| Acessos aos bairros e distritos | Sem vínculo | — | Identificar, delimitar e levantar. |
| Ciclovia Isaldino Monhol | Com posição | ciclovia-domingos | trechos restituídos (1) |

### Território

| Alvo | Cruzamento | IDs | Situação e pendências |
| --- | --- | --- | --- |
| Centro | Com posição | osm-3573535330 | Registros com o mesmo nome de bairro na malha municipal — 45. referência (1) |
| Esplanada | Com posição | osm-3573535423 | Registros com o mesmo nome de bairro na malha municipal — 36. referência (1) |
| Vila Betânia | Com posição | osm-3573536219 | referência (1) |
| Santa Cruz | Com posição | osm-3573535943 | Registros com o mesmo nome de bairro na malha municipal — 24. referência (1) |
| São Pedro | Com posição | osm-3573536162 | Registros com o mesmo nome de bairro na malha municipal — 38. referência (1) |
| São Miguel | Com posição | osm-3573536262 | referência (1) |
| São Rafael | Com posição | osm-3573536165 | Registros com o mesmo nome de bairro na malha municipal — 11. referência (1) |
| Vila da Mata | Com posição | osm-3573536269 | Registros com o mesmo nome de bairro na malha municipal — 23. referência (1) |
| Providência | Com posição | osm-3502259988, osm-3573535893 | referência (2) |
| Marmim | Com posição | osm-3573535598 | Registros com o mesmo nome de bairro na malha municipal — 17. referência (1) |
| Olímpio Perim | Sem vínculo | — | Registros com o mesmo nome de bairro na malha municipal — 2. |
| Minete | Com posição | osm-3573535604 | Registros com o mesmo nome de bairro na malha municipal — 7. referência (1) |
| Lavrinhas | Com posição | osm-3502259986, osm-3573535560 | Registros com o mesmo nome de bairro na malha municipal — 5. referência (2) |
| Bananeiras | Com posição | osm-3502259981, osm-3573535183 | Registros com o mesmo nome de bairro na malha municipal — 27. referência (2) |
| Alto Bananeiras | Sem vínculo | — | Conferir possível variante Alto da Bananeira. |
| Tapera | Com posição | osm-3502263695, osm-3573536182 | Registros com o mesmo nome de bairro na malha municipal — 11. referência (2) |
| Sossai | Sem vínculo | — | Conferir relação com Vale do Sossai. |
| Trinta de Dezembro | Com posição | osm-3573536296 | referência (1) |
| Vale da Estação | Sem vínculo | — | Identificar, delimitar e levantar. |
| São João de Viçosa | Com posição | osm-416645933 | Registros com o mesmo nome de bairro na malha municipal — 35. referência (1) |
| Bicuíba | Com posição | osm-3573535207 | Registros com o mesmo nome de bairro na malha municipal — 16. referência (1) |
| Viçosinha | Com posição | osm-3502263697 | Registros com o mesmo nome de bairro na malha municipal — 3. referência (1) |
| Camargo | Com posição | osm-3502259984 | Registros com o mesmo nome de bairro na malha municipal — 6. referência (1) |
| Caxixe | Sem vínculo | — | Registros com o mesmo nome de bairro na malha municipal — 14. |
| Alto Caxixe | Com posição | osm-416657725 | referência (1) |
| Campos Verdes | Sem vínculo | — | Conferir se corresponde a Campo Verde, em Caxixe. |
| Vargem Grande | Com posição | osm-3502263696 | Registros com o mesmo nome de bairro na malha municipal — 7. referência (1) |
| Pindobas | Com posição | osm-3502259987 | referência (1) |
| São Roque | Com posição | osm-3502263694 | referência (1) |
| São Antônio | Sem vínculo | — | Distinguir Santo Antônio da Serra e Santo Antônio do Oriente. |
| Sapucaia | Com posição | osm-3502259991 | referência (1) |

## Distribuição pelas áreas do cadastro

Agrupamento pelo campo `bairroQgis` de cada registro. Mantêm-se os nomes da malha municipal. Um ponto de localidade, uma grafia alternativa ou um endereço não comprovam o limite territorial. Registros sem atribuição incluem áreas rurais, casos sem posição e sobreposições.

| Área | Registros | Com posição | Com modelo | FIDs distintos |
| --- | --- | --- | --- | --- |
| 30 DE DEZEMBRO | 3 | 3 | 0 | 0 |
| BANANEIRAS | 27 | 27 | 0 | 0 |
| BELA VISTA - CAXIXE | 2 | 2 | 0 | 0 |
| BICUÍBA | 16 | 16 | 0 | 0 |
| BRAMBILA | 1 | 1 | 0 | 0 |
| CAMARGO | 6 | 6 | 0 | 0 |
| CAMPO VERDE - CAXIXE | 8 | 8 | 0 | 0 |
| CAXIXE | 14 | 14 | 0 | 0 |
| CENTRO | 45 | 45 | 1 | 2 |
| CHÁCARAS TAPERA | 2 | 2 | 0 | 0 |
| ESPLANADA | 36 | 36 | 12 | 15 |
| LAVRINHAS | 5 | 5 | 0 | 0 |
| MARMIM | 17 | 17 | 0 | 0 |
| MINETE | 7 | 7 | 0 | 0 |
| OLÍMPIO PERIM | 2 | 2 | 0 | 0 |
| PROVIDÊNCIA 1 | 11 | 11 | 0 | 0 |
| RESIDENCIAL DO BOSQUE | 1 | 1 | 0 | 0 |
| SANTA CRUZ | 24 | 24 | 2 | 11 |
| SANTO ANTÔNIO DA SERRA | 3 | 3 | 0 | 0 |
| Sem atribuição pela malha | 132 | 120 | 0 | 0 |
| SÃO DOMINGOS | 7 | 7 | 0 | 0 |
| SÃO JOSÉ DO ALTO VIÇOSA | 7 | 7 | 0 | 0 |
| SÃO JOÃO DE VIÇOSA | 35 | 35 | 0 | 0 |
| SÃO PEDRO | 38 | 38 | 1 | 1 |
| SÃO RAFAEL | 11 | 11 | 4 | 7 |
| TAPERA | 11 | 11 | 0 | 0 |
| VALE DA PEDRA | 1 | 1 | 0 | 0 |
| VALE DO SOSSAI | 2 | 2 | 0 | 0 |
| VARGEM GRANDE | 7 | 7 | 0 | 0 |
| VICENTE ZANDONADE | 4 | 4 | 0 | 0 |
| VILA BETÂNEA | 48 | 48 | 0 | 0 |
| VILA DA MATA | 23 | 23 | 1 | 1 |
| VILA DORDENONI - CAXIXE | 6 | 6 | 0 | 0 |
| VILA SÃO MIGUEL | 12 | 12 | 0 | 0 |
| VIÇOSINHA | 3 | 3 | 0 | 0 |

## Lista nominal e pendências por registro

Os FIDs indicam a identidade original usada pelo visor. Os IDs do inventário permitem consultar no JSON o endereço, as fontes, as coordenadas em SIRGAS 2000 / UTM 24S, os polígonos disponíveis e os níveis de confiança. As ressalvas específicas complementam as verificações gerais acima.

### Acessos e marcos · 88 registros

| ID | Registro | Bairro ou localidade | Situação | FIDs | Ressalva específica |
| --- | --- | --- | --- | --- | --- |
| trevo-6 | Acesso da Avenida Ângelo Altoé | VILA SÃO MIGUEL | alças estimadas | — | — |
| trevo-3 | Avenida 24 de Junho · alças de acesso | BICUÍBA | alças estimadas | — | — |
| trevo-4 | Avenida Nona Vitória · acesso ao eixo | BANANEIRAS | alças estimadas | — | — |
| br-belo-horizonte | BR-262 sentido Belo Horizonte | — | referência | — | Extremo do eixo municipal. Não identifica portal ou monumento. |
| br-vitoria | BR-262 sentido Vitória | — | referência | — | Extremo do eixo municipal. Não identifica portal ou monumento. |
| trevo-12 | Conexão lateral com a BR-262 | CENTRO | alças estimadas | — | — |
| osm-1015829889 | Ponte • 1015829889 | SÃO DOMINGOS | referência | — | — |
| osm-1034586240 | Ponte • 1034586240 | BANANEIRAS | referência | — | — |
| osm-1034586250 | Ponte • 1034586250 | — | referência | — | — |
| osm-1218155377 | Ponte • 1218155377 | MARMIM | referência | — | — |
| osm-224767985 | Ponte • 224767985 | — | referência | — | — |
| osm-232920365 | Ponte • 232920365 | SÃO JOÃO DE VIÇOSA | referência | — | — |
| osm-242548330 | Ponte • 242548330 | BICUÍBA | referência | — | — |
| osm-333883283 | Ponte • 333883283 | — | referência | — | — |
| osm-519141836 | Ponte • 519141836 | SÃO JOÃO DE VIÇOSA | referência | — | — |
| osm-583719878 | Ponte • 583719878 | TAPERA | referência | — | — |
| osm-583719880 | Ponte • 583719880 | TAPERA | referência | — | — |
| osm-749946994 | Ponte • 749946994 | — | referência | — | — |
| osm-749946995 | Ponte • 749946995 | — | referência | — | — |
| osm-750611962 | Ponte • 750611962 | — | referência | — | — |
| osm-759955236 | Ponte • 759955236 | TAPERA | referência | — | — |
| osm-765220338 | Ponte • 765220338 | — | referência | — | — |
| osm-816524192 | Ponte • 816524192 | — | referência | — | — |
| osm-816542371 | Ponte • 816542371 | SÃO JOÃO DE VIÇOSA | referência | — | — |
| osm-816542389 | Ponte • 816542389 | VIÇOSINHA | referência | — | — |
| osm-816542391 | Ponte • 816542391 | VIÇOSINHA | referência | — | — |
| osm-816542416 | Ponte • 816542416 | — | referência | — | — |
| osm-816542424 | Ponte • 816542424 | BICUÍBA | referência | — | — |
| osm-816906305 | Ponte • 816906305 | — | referência | — | — |
| osm-817388409 | Ponte • 817388409 | — | referência | — | — |
| osm-817388417 | Ponte • 817388417 | — | referência | — | — |
| osm-817536791 | Ponte • 817536791 | — | referência | — | — |
| osm-817536793 | Ponte • 817536793 | — | referência | — | — |
| osm-817536801 | Ponte • 817536801 | — | referência | — | — |
| osm-817536803 | Ponte • 817536803 | — | referência | — | — |
| osm-817536806 | Ponte • 817536806 | — | referência | — | — |
| osm-817863608 | Ponte • 817863608 | — | referência | — | — |
| osm-818059263 | Ponte • 818059263 | — | referência | — | — |
| osm-829471861 | Ponte • 829471861 | TAPERA | referência | — | — |
| osm-831656061 | Ponte • 831656061 | — | referência | — | — |
| osm-832501682 | Ponte • 832501682 | — | referência | — | — |
| osm-832501685 | Ponte • 832501685 | — | referência | — | — |
| osm-832534438 | Ponte • 832534438 | — | referência | — | — |
| osm-832849402 | Ponte • 832849402 | — | referência | — | — |
| osm-832849405 | Ponte • 832849405 | — | referência | — | — |
| osm-834090711 | Ponte • 834090711 | LAVRINHAS | referência | — | — |
| osm-834108751 | Ponte • 834108751 | BANANEIRAS | referência | — | — |
| osm-834108753 | Ponte • 834108753 | BANANEIRAS | referência | — | — |
| osm-834121528 | Ponte • 834121528 | VILA BETÂNEA | referência | — | — |
| osm-834164333 | Ponte • 834164333 | BANANEIRAS | referência | — | — |
| osm-834170810 | Ponte • 834170810 | LAVRINHAS | referência | — | — |
| osm-834180164 | Ponte • 834180164 | VALE DA PEDRA | referência | — | — |
| osm-834223926 | Ponte • 834223926 | BICUÍBA | referência | — | — |
| osm-859144154 | Ponte • 859144154 | — | referência | — | — |
| osm-859144155 | Ponte • 859144155 | — | referência | — | — |
| osm-826786256 | Ponte • Avenida Domingos Perim | PROVIDÊNCIA 1 | referência | — | — |
| osm-232912820 | Ponte • Avenida Elizabeth Perim | SÃO PEDRO | referência | — | — |
| osm-232908456 | Ponte • Avenida Máximo Zandonade | VILA SÃO MIGUEL | referência | — | — |
| osm-834121531 | Ponte • Avenida Máximo Zandonade | VILA BETÂNEA | referência | — | — |
| osm-343375607 | Ponte • Estrada Auto Bananeiras | BANANEIRAS | referência | — | — |
| osm-361782687 | Ponte • Estrada para Lavrinhas | — | referência | — | — |
| osm-834108756 | Ponte • Estrada particular da Minete Pedras Ornamentais | BANANEIRAS | referência | — | — |
| osm-817536787 | Ponte • Rodovia dos Produtores | BRAMBILA | referência | — | — |
| osm-1015829928 | Ponte • Rodovia Federal Deputado Aloízio Santos | CAMARGO | referência | — | — |
| osm-293551087 | Ponte • Rodovia Federal Deputado Aloízio Santos | SÃO JOÃO DE VIÇOSA | referência | — | — |
| osm-388757599 | Ponte • Rodovia Federal Deputado Aloízio Santos | — | referência | — | — |
| osm-438332538 | Ponte • Rodovia Federal Deputado Aloízio Santos | MARMIM | referência | — | — |
| osm-830715512 | Ponte • Rodovia Federal Deputado Aloízio Santos | — | referência | — | — |
| osm-1015829909 | Ponte • Rodovia Pedro Cola | SÃO DOMINGOS | referência | — | — |
| osm-232908455 | Ponte • Rua Alberto Zavarize | VILA BETÂNEA | referência | — | — |
| osm-1034869418 | Ponte • Rua Antonio Venturim | CENTRO | referência | — | — |
| osm-834151702 | Ponte • Rua Dom João Batista | VILA BETÂNEA | referência | — | — |
| osm-1034869409 | Ponte • Rua dos Jacrandás | OLÍMPIO PERIM | referência | — | — |
| osm-232912815 | Ponte • Rua Irmãos Zanetii | MINETE | referência | — | — |
| osm-834090708 | Ponte • Rua Justina M. Zandonadi | VICENTE ZANDONADE | referência | — | — |
| osm-1034869420 | Ponte • Rua Lourenção | CENTRO | referência | — | — |
| osm-232908461 | Ponte • Rua Lourenzo Zandonadi | VILA BETÂNEA | referência | — | — |
| osm-834137160 | Ponte • Rua Santa Maria | VILA BETÂNEA | referência | — | — |
| osm-232912823 | Ponte • Rua São Pedro | SÃO PEDRO | referência | — | — |
| osm-232913103 | Ponte • Rua Selina Maria Busato Minete | MINETE | referência | — | — |
| trevo-9 | Retorno dos canteiros centrais | SANTA CRUZ | alças estimadas | — | — |
| trevo-5 | Retorno entre as avenidas marginais | BANANEIRAS | alças estimadas | — | — |
| trevo-11 | Rotatória lateral da Avenida Elisa Lorenzon Altoé | CENTRO | alças estimadas | — | — |
| trevo-1 | São João de Viçosa · acesso da Rodovia Euzaudino Venturim | SÃO JOÃO DE VIÇOSA | alças estimadas | — | — |
| trevo-2 | São João de Viçosa · retorno entre as marginais | SÃO JOÃO DE VIÇOSA | alças estimadas | — | — |
| trevo-8 | Travessia da Avenida Ângelo Altoé | VILA BETÂNEA | alças estimadas | — | — |
| trevo-7 | Travessia das marginais · acesso da Avenida Miguel | VILA SÃO MIGUEL | alças estimadas | — | — |
| trevo-10 | Trevo central · Avenida Domingos Perim | SÃO PEDRO | alças estimadas | — | — |

### Administração e serviços públicos · 38 registros

| ID | Registro | Bairro ou localidade | Situação | FIDs | Ressalva específica |
| --- | --- | --- | --- | --- | --- |
| cnefe-223920644 | 11ª Delegacia Regional de Venda Nova do Imigrante | VILA SÃO MIGUEL | referência | — | Polícia Civil informa 29 de Junho. CNEFE identifica 29 de Julho. Conferir a denominação. |
| cnefe-39933449 | Agência da Receita Estadual | SANTA CRUZ | referência | — | — |
| cnefe-39934558 | Agência dos Correios – Centro | CENTRO | referência | — | — |
| cnefe-98505796 | Almoxarifado Central da Prefeitura | VILA BETÂNEA | referência | — | — |
| pmvni-camara | Câmara Municipal de Venda Nova do Imigrante | ESPLANADA | parcial | 3295 | Alturas divergentes na base. A sede e seus ocupantes compartilham a mesma malha. Mesmo edifício da Prefeitura. O e-SIC usa a variante Comarella. |
| tjes-registro-civil | Cartório de Registro Civil das Pessoas Naturais | CENTRO | referência | — | Posição da Galeria Via Veneto. Endereço conforme TJES 2023. |
| cnefe-196634303 | Cartório do 1º Ofício | CENTRO | referência | — | Entrada e saída compartilham posição no cadastro. |
| cnefe-109275557 | Cartório Eleitoral | MARMIM | referência | — | — |
| cnefe-97791889 | Centro Agroambiental | PROVIDÊNCIA 1 | referência | — | — |
| pmvni-conviver | Centro de Convivência do Idoso | São Rafael | pendente | — | Conferir implantação. |
| cnefe-39934751 | Centro de Referência de Assistência Social | VILA DA MATA | referência | — | Número também informado pelo CNES para a unidade de saúde próxima. Confirmar blocos e acessos. |
| cnefe-39932929 | Centro de Referência Especializado de Assistência Social | VILA DA MATA | referência | — | CNEFE e página da Secretaria coincidem. Carta de Serviços menciona Rua Ângelo Perim. Confirmar sede atual. |
| pmvni-tutelar | Conselho Tutelar | Vila Betânia | pendente | — | Desconsiderado o ponto antigo de Vila da Mata no CNEFE. |
| cnefe-201308291 | Corpo de Bombeiros Militar – 2ª Companhia do 4º BBM | SÃO JOÃO DE VIÇOSA | referência | — | — |
| cnefe-196636207 | Correios – Caxixe | CAMPO VERDE - CAXIXE | referência | — | — |
| cnefe-216756609 | Correios – São João de Viçosa | SÃO JOÃO DE VIÇOSA | referência | — | — |
| dpes-vni | Defensoria Pública do Estado do Espírito Santo | MARMIM | fachada pendente | — | Base cadastral preservada. A cobertura na ortofoto parece maior. Sem reprodução de fachada até confirmação visual individual. Atendimento no Fórum. O diretório da DPES usa a variante Marmin. |
| cnefe-109275518 | DETRAN – CIRETRAN de Venda Nova do Imigrante | ESPLANADA | referência | — | — |
| cnefe-109275554 | Fórum Desembargador José Vieira Coelho | MARMIM | fachada pendente | — | Base cadastral preservada. A cobertura na ortofoto parece maior. Sem reprodução de fachada até confirmação visual individual. O TJES indica Marmin. O CNEFE traz Santa Cruz. Verificar divisa. |
| cnefe-39938440 | Galpão da Prefeitura – Caxixe | CAMPO VERDE - CAXIXE | referência | — | — |
| cnefe-39936564 | Garagem da Prefeitura | VILA SÃO MIGUEL | referência | — | — |
| idaf-vni | IDAF – Posto de Atendimento de Venda Nova do Imigrante | PROVIDÊNCIA 1 | referência | — | — |
| incaper-vni | Incaper – Escritório Local de Desenvolvimento Rural | PROVIDÊNCIA 1 | referência | — | — |
| cnefe-39934675 | Polícia Militar – 2º Pelotão da 2ª Companhia Independente | CENTRO | referência | — | A PMES usa a variante Lourenção. |
| cnefe-39938439 | Polícia Militar – Destacamento de Alto Caxixe | CAMPO VERDE - CAXIXE | referência | — | — |
| cnefe-220007053 | Prefeitura Municipal de Venda Nova do Imigrante | ESPLANADA | parcial | 3295 | Alturas divergentes na base. A sede e seus ocupantes compartilham a mesma malha. CNEFE também registra Prefeitura no endereço 39931937 junto à educação a distância. Selecionado o registro municipal específico. Conferir projeção. |
| mpes-promotoria | Promotoria de Justiça de Venda Nova do Imigrante | Vila Betânia | pendente | — | CNEFE estimado, descartado. Licitação para a nova sede em 2026. Conferir mudança. |
| pmvni-secretaria-8 | Secretaria Municipal de Administração | ESPLANADA | parcial | 3295 | Alturas divergentes na base. A sede e seus ocupantes compartilham a mesma malha. |
| pmvni-agricultura | Secretaria Municipal de Agricultura e Produção Animal | PROVIDÊNCIA 1 | referência | — | — |
| pmvni-secretaria-4 | Secretaria Municipal de Assistência Social, Trabalho e Direitos Humanos | ESPLANADA | parcial | 3295 | Alturas divergentes na base. A sede e seus ocupantes compartilham a mesma malha. |
| pmvni-secretaria-10 | Secretaria Municipal de Educação | ESPLANADA | parcial | 3295 | Alturas divergentes na base. A sede e seus ocupantes compartilham a mesma malha. |
| pmvni-esporte | Secretaria Municipal de Esporte e Lazer | VILA BETÂNEA | referência | — | — |
| pmvni-fazenda | Secretaria Municipal de Fazenda | Marmim | pendente | — | A referência municipal situa a Sala do Empreendedor e do Cidadão ao lado do Fórum. Conferir mudança de uso. |
| pmvni-secretaria-6 | Secretaria Municipal de Obras e Serviços Públicos | ESPLANADA | parcial | 3295 | Alturas divergentes na base. A sede e seus ocupantes compartilham a mesma malha. |
| pmvni-secretaria-5 | Secretaria Municipal de Saúde | ESPLANADA | parcial | 3295 | Alturas divergentes na base. A sede e seus ocupantes compartilham a mesma malha. |
| pmvni-anexo | Secretaria Municipal de Serviços de Interior e Transportes | Esplanada | pendente | — | Anexo sem implantação confirmada. |
| pmvni-turismo | Secretaria Municipal de Turismo, Cultura e Artesanato | VILA BETÂNEA | referência | — | — |
| tjes-tabelionato-notas | Tabelionato de Notas | CENTRO | referência | — | Posição da Galeria Via Veneto. Endereço conforme TJES 2023. |

### Combustíveis · 7 registros

| ID | Registro | Bairro ou localidade | Situação | FIDs | Ressalva específica |
| --- | --- | --- | --- | --- | --- |
| anp-1018160 | Auto Posto Esmig Ltda | SANTA CRUZ | parcial | 2116 | Dimensões verticais e detalhes de fachada sujeitos a conferência. Validar cobertura e acessos em campo. |
| anp-1010175 | Auto Posto Falqueto Ltda | BANANEIRAS | fachada pendente | — | Dimensões verticais e detalhes de fachada sujeitos a conferência. Sem reprodução de fachada até confirmação visual individual. Nome popular Posto Imigrante informado no inventário, confirmar uso atual. |
| anp-162034 | Auto Posto Mieis Ltda | CAXIXE | fachada pendente | — | Dimensões verticais e detalhes de fachada sujeitos a conferência. Sem reprodução de fachada até confirmação visual individual. Validar cobertura e acessos em campo. |
| anp-1271691 | Auto Posto Rota 262 Ltda | BANANEIRAS | fachada pendente | — | Dimensões verticais e detalhes de fachada sujeitos a conferência. Sem reprodução de fachada até confirmação visual individual. Cadastro ANP sem coordenada. O CNEFE identifica Posto Ipiranga próximo ao nº 3240, sem vínculo comprovado. |
| anp-1269467 | Auto Posto VNI Ltda | CENTRO | fachada pendente | — | Dimensões verticais e detalhes de fachada sujeitos a conferência. Sem reprodução de fachada até confirmação visual individual. CNEFE 2022 identifica Posto Primavera nas proximidades. Confirmar alteração de nome. |
| anp-1018822 | Auto Serviço Venturim Ltda | SÃO JOÃO DE VIÇOSA | fachada pendente | — | Deslocamento sistemático na ortofoto de São João. Prevalece a projeção cadastral. Sem reprodução de fachada até confirmação visual individual. Validar cobertura e acessos em campo. |
| anp-1261946 | Caliman Combustíveis Ltda | OLÍMPIO PERIM | fachada pendente | — | Modelo provisório. A ortofoto anterior mostra gramado. Conferir a numeração e a situação em campo. Sem reprodução de fachada até confirmação visual individual. CNEFE 2022 identifica acessos pela Pedro Cola, em Providência. Conferir limite do bairro. |

### Comércio · 58 registros

| ID | Registro | Bairro ou localidade | Situação | FIDs | Ressalva específica |
| --- | --- | --- | --- | --- | --- |
| cnefe-39933914 | Alex Tratores e Implementos Agrícolas | MARMIM | referência | — | — |
| osm-1053038134 | Artelatte Queijos Artesanais | SÃO JOSÉ DO ALTO VIÇOSA | referência | — | — |
| cnefe-99992226 | Auto Peças Venda Nova | BANANEIRAS | referência | — | — |
| cnefe-94370150 | Bar e Supermercado Vinco | VICENTE ZANDONADE | referência | — | — |
| cnefe-39933269 | Botacin Máquinas e Equipamentos | SÃO PEDRO | referência | — | — |
| cnefe-39934826 | Brasilnova Material de Construção | CENTRO | referência | — | — |
| cnefe-224714971 | Capixaba Móveis – Caxixe | VILA DORDENONI - CAXIXE | referência | — | — |
| cnefe-39931663 | Capixaba Móveis – São Pedro | SÃO PEDRO | referência | — | — |
| cnefe-39936537 | Concessionária Fiat Podium Veículos | VILA SÃO MIGUEL | referência | — | — |
| cnefe-39936841 | Construbom Material de Construção | CENTRO | referência | — | — |
| cnefe-39937619 | Depósito de Material de Construção Mieis | CAXIXE | referência | — | — |
| cnefe-39938879 | Distribuidora Auto Peças GF | BICUÍBA | referência | — | — |
| comercial-esmig | Edifício comercial Esmig | SANTA CRUZ | parcial | 2207, 2208, 2209, 2210, 2211, 2212, 2213, 2214, 7872, 7873 | Dimensões verticais e detalhes de fachada sujeitos a conferência. |
| lateral-sl | Edifício contíguo à SL Diesel | ESPLANADA | parcial | 3719 | Dimensões verticais e detalhes de fachada sujeitos a conferência. Identificação relativa na fotografia do conjunto. Ocupação comercial atual a confirmar. |
| evandi-361 | Edifício da Evandi, 361 | ESPLANADA | parcial | 3121, 3122 | Dimensões verticais e detalhes de fachada sujeitos a conferência. |
| lorenzo-2132 | Edifício da Lorenzo Zandonadi, 128 | VILA BETÂNEA | fachada pendente | — | Dimensões verticais e detalhes de fachada sujeitos a conferência. Sem reprodução de fachada até confirmação visual individual. Identificação pelo número predial do QGIS. Uso comercial e composição de fachada estimados. |
| lorenzo-2220 | Edifício da Lorenzo Zandonadi, 151 | VILA BETÂNEA | fachada pendente | — | Dimensões verticais e detalhes de fachada sujeitos a conferência. Sem reprodução de fachada até confirmação visual individual. Identificação pelo número predial do QGIS. Uso comercial e composição de fachada estimados. |
| lorenzo-2221 | Edifício da Lorenzo Zandonadi, 161 e 165 | VILA BETÂNEA | fachada pendente | — | Dimensões verticais e detalhes de fachada sujeitos a conferência. Sem reprodução de fachada até confirmação visual individual. Identificação pelo número predial do QGIS. Uso comercial e composição de fachada estimados. |
| lorenzo-2166 | Edifício da Lorenzo Zandonadi, 162 | VILA BETÂNEA | fachada pendente | — | Dimensões verticais e detalhes de fachada sujeitos a conferência. Sem reprodução de fachada até confirmação visual individual. Identificação pelo número predial do QGIS. Uso comercial e composição de fachada estimados. |
| lorenzo-2167 | Edifício da Lorenzo Zandonadi, 174 | VILA BETÂNEA | fachada pendente | — | Dimensões verticais e detalhes de fachada sujeitos a conferência. Sem reprodução de fachada até confirmação visual individual. Identificação pelo número predial do QGIS. Uso comercial e composição de fachada estimados. |
| lorenzo-2223 | Edifício da Lorenzo Zandonadi, 175 | VILA BETÂNEA | fachada pendente | — | Dimensões verticais e detalhes de fachada sujeitos a conferência. Sem reprodução de fachada até confirmação visual individual. Identificação pelo número predial do QGIS. Uso comercial e composição de fachada estimados. |
| lorenzo-2169 | Edifício da Lorenzo Zandonadi, 200 · ala norte | VILA BETÂNEA | fachada pendente | — | Dimensões verticais e detalhes de fachada sujeitos a conferência. Sem reprodução de fachada até confirmação visual individual. Identificação pelo número predial do QGIS. Uso comercial e composição de fachada estimados. |
| lorenzo-2168 | Edifício da Lorenzo Zandonadi, 200 · ala sul | VILA BETÂNEA | fachada pendente | — | Dimensões verticais e detalhes de fachada sujeitos a conferência. Sem reprodução de fachada até confirmação visual individual. Identificação pelo número predial do QGIS. Uso comercial e composição de fachada estimados. |
| cnefe-39938577 | Eletromóveis Bandeira | CAXIXE | referência | — | — |
| cnefe-39938721 | Espadeto Materiais de Construção | SÃO JOÃO DE VIÇOSA | referência | — | — |
| osm-9530546142 | Estrela H Motos | VILA BETÂNEA | referência | — | — |
| cnefe-39936843 | Galeria Via Veneto | CENTRO | referência | — | — |
| cnefe-201303544 | Hidronova Material de Construção – Minete | SÃO RAFAEL | referência | — | — |
| cnefe-94370536 | Hidronova Material de Construção – São João de Viçosa | SÃO JOÃO DE VIÇOSA | referência | — | — |
| cnefe-39932786 | Hortifruti e Supermercado Codesso | VILA BETÂNEA | fachada pendente | — | Dimensões verticais e detalhes de fachada sujeitos a conferência. Sem reprodução de fachada até confirmação visual individual. |
| cnefe-39933918 | Imigrante Pneus | MARMIM | referência | — | — |
| cnefe-223920536 | Imigrante Tratores | MARMIM | referência | — | — |
| osm-13905413729 | JF Bike | VILA DA MATA | referência | — | — |
| cnefe-39931742 | Lojas Paris | ESPLANADA | referência | — | — |
| cnefe-39933462 | Mercado Central | VILA BETÂNEA | referência | — | — |
| cnefe-39934608 | Mercado Imigrante | CENTRO | referência | — | — |
| cnefe-219982785 | Mercado Tapera | TAPERA | referência | — | — |
| cnefe-98505780 | Mercado Terra Nostra | VILA BETÂNEA | referência | — | — |
| cnefe-39934630 | Móveis Curbani | CENTRO | referência | — | — |
| cnefe-39934654 | Móveis Furlan | CENTRO | referência | — | — |
| cnefe-39934206 | Multi Show Supermercado – Providência | PROVIDÊNCIA 1 | referência | — | — |
| cnefe-220007377 | Multi Show Supermercado – Santa Cruz | SANTA CRUZ | fachada pendente | — | Dimensões verticais e detalhes de fachada sujeitos a conferência. Sem reprodução de fachada até confirmação visual individual. |
| osm-3919305334 | Pagotto | CENTRO | parcial | 3356, 3355 | Dimensões verticais e detalhes de fachada sujeitos a conferência. |
| cnefe-39936845 | Perim Café | CENTRO | referência | — | — |
| osm-232913821 | Perim Center | ESPLANADA | parcial | 3331, 3332, 3333, 3334, 3335, 3336, 3337, 3338 | Implantação pelo nº 441 e pelo Edifício Perim Center. Marcador externo divergente descartado. |
| cnefe-39936258 | Retífica Venda Nova | MINETE | referência | — | — |
| cnefe-201377312 | Shopping WG | CENTRO | referência | — | — |
| sl-diesel | SL Diesel • Texaco | ESPLANADA | parcial | 3705, 3706, 3707 | Dimensões verticais e detalhes de fachada sujeitos a conferência. Referência histórica da cena municipal. Operação atual não confirmada. |
| cnefe-94370680 | Supermercado e Açougue Pizzol – São João de Viçosa | SÃO JOÃO DE VIÇOSA | referência | — | — |
| cnefe-39891073 | Supermercado e Bar Melhor Preço | BICUÍBA | referência | — | — |
| cnefe-39937615 | Supermercado Mieis | CAXIXE | referência | — | — |
| cnefe-39932075 | Supermercado Nutribem | MARMIM | fachada pendente | — | Dimensões verticais e detalhes de fachada sujeitos a conferência. Sem reprodução de fachada até confirmação visual individual. |
| cnefe-39932586 | Supermercado Pagotto – Vila Betânia | VILA BETÂNEA | fachada pendente | — | Dimensões verticais e detalhes de fachada sujeitos a conferência. Sem reprodução de fachada até confirmação visual individual. |
| cnefe-39931737 | Supermercado Pizol – Esplanada | ESPLANADA | referência | — | Grafia Pizol no CNEFE. Verificar identidade e eventual relação com a unidade de Vila Betânia. |
| cnefe-39939130 | Supermercado Pontual | SÃO JOÃO DE VIÇOSA | referência | — | — |
| osm-11507992260 | Tossi Motos | ESPLANADA | referência | — | — |
| osm-13112569325 | Vendap Pneus - Venda Nova | BICUÍBA | referência | — | — |
| osm-9370813531 | Zandonade Cafés Especiais | Zona Rural | referência | — | — |

### Educação · 28 registros

| ID | Registro | Bairro ou localidade | Situação | FIDs | Ressalva específica |
| --- | --- | --- | --- | --- | --- |
| cnefe-39931981 | Antigo Colégio Salesiano | SANTA CRUZ | referência | — | Registro censitário de 2022. Confirmar uso atual e relação com o complexo Fioravante Caliman. |
| inep-32030037 | APAE de Venda Nova do Imigrante | BANANEIRAS | referência | — | Associação cadastrada no CNES 7855834. Censo Escolar 2025 registra situação 2 do CAEE. Não pressupor atividade escolar atual. |
| cnefe-39890700 | Centro de Treinamento Rural do Incaper | Viçosinha | referência | — | — |
| inep-32073739 | COOPEDUCAR Centro Educacional e Cultura Saber | VILA BETÂNEA | referência | — | — |
| inep-32030142 | EEEFM Domingos Perim | 30 DE DEZEMBRO | referência | — | O CNEFE registra Centro. IJSN registra 30 de Dezembro. |
| inep-32030177 | EEEFM Fioravante Caliman | SANTA CRUZ | fachada pendente | — | Dimensões verticais e detalhes de fachada sujeitos a conferência. Sem reprodução de fachada até confirmação visual individual. CNEFE identifica Salesianos no nº 675. Conferir blocos e acessos. |
| inep-32030126 | EMEF Atílio Pizzol | SÃO JOÃO DE VIÇOSA | referência | — | Compartilhamento com a rede estadual anunciado para 2026. |
| inep-32030134 | EMEF Caxixe | CAXIXE | referência | — | Compartilhamento com a rede estadual anunciado para 2026. IJSN registra Rua Principal. |
| inep-32030150 | EMEF Liberal Zandonadi | VILA BETÂNEA | referência | — | Municipalizada em 2025. A coordenada CNEFE é estimada e foi descartada. |
| inep-32066562 | EMEI Antenor Honório Pizzol | SÃO JOÃO DE VIÇOSA | referência | — | CNEFE sem nome de rua. Endereço do IJSN. |
| inep-32030380 | EMEI Antônio Roberto Feitosa | TAPERA | referência | — | Endereço do IJSN, conferir numeração. |
| inep-32081685 | EMEI Caxixe | CAXIXE | referência | — | — |
| inep-32081693 | EMEI Flor de Ipê | SÃO PEDRO | referência | — | CNEFE identifica creche no nº 100. Ponto IJSN a cerca de 40 m. |
| inep-32073658 | EMEI James Yung | VILA DORDENONI - CAXIXE | referência | — | Numeração 92 no IJSN e 11 no CNEFE, conferir numeração atual. |
| inep-32071388 | EMEI Jardim Camargo | CAMARGO | referência | — | IJSN informa Rua São Francisco de Assis. Posição próxima à do CNEFE. |
| inep-32082916 | EMEI Vila Betânia | Vila Betânia | pendente | — | Ativa no Censo 2025. Não reutilizar posição da antiga EMEI Vovó Helena Sossai. |
| inep-32071361 | EMEI Vila da Mata | VILA DA MATA | referência | — | Escola ativa em 2025. Confirmar acesso atual no cadastro municipal. |
| inep-32071396 | EMEI Vovó Elvira | SÃO JOÃO DE VIÇOSA | referência | — | Entre dois registros de 2022, utilizado o endereço que coincide com a rua do cadastro IJSN. |
| inep-32071370 | EMEI Vovó Helena Sossai | Tapera | pendente | — | Censo 2025 com situação 2. Nova unidade inaugurada em 27/08/2026 na Tapera. Posição antiga em Vila Betânia descartada. |
| inep-32030169 | EMEIEF Pindobas | Vargem Grande | pendente | — | Nova sede de dois pavimentos inaugurada em 27/08/2026. Descartadas as posições anteriores. |
| inep-32071957 | Escola Fundação Deolindo Perim | VILA DA MATA | referência | — | — |
| cnefe-39931936 | FAVENI – Faculdade Venda Nova do Imigrante | ESPLANADA | parcial | 3331, 3332, 3333, 3334, 3335, 3336, 3337, 3338 | Implantação pelo nº 441 e pelo Edifício Perim Center. Marcador externo divergente descartado. A instituição informa ocupação do 3º ao 5º andar. Sede expandida em 2023. O endereço anterior no IJSN fica na Av. Ângelo Altoé, 920. |
| inep-32115032 | IFES - Campus Venda Nova do Imigrante | SÃO RAFAEL | parcial | 7627, 7628, 7629, 7630, 7631, 7632, 7633 | Dimensões verticais e detalhes de fachada sujeitos a conferência. CNEFE identifica Escola Técnica. Ponto IJSN a cerca de 28 m. Bairro São Rafael confirmado pelo IFES. |
| cnefe-220007298 | Núcleo de Prática Jurídica do Grupo FAVENI | MARMIM | referência | — | — |
| cnefe-39939063 | Oficina Escola de Artesanato em Mármore e Granito | SÃO JOÃO DE VIÇOSA | referência | — | — |
| pmvni-semear | Projeto Semear de Vargem Grande | Vargem Grande | pendente | — | Sede transferida de São Roque em 2026. Ponto de 2022 desatualizado. |
| cnefe-201374648 | SENAC | PROVIDÊNCIA 1 | referência | — | — |
| cnefe-223920554 | UNIP – Universidade Paulista | MARMIM | referência | — | — |

### Esporte · 36 registros

| ID | Registro | Bairro ou localidade | Situação | FIDs | Ressalva específica |
| --- | --- | --- | --- | --- | --- |
| cnefe-196636210 | Campo Bom de Bola 2 | CAMPO VERDE - CAXIXE | referência | — | — |
| cnefe-215219490 | Campo de bocha da Rua da Fortuna | VICENTE ZANDONADE | referência | — | — |
| cnefe-201376290 | Campo de bocha de Lavrinhas | Lavrinhas | referência | — | — |
| cnefe-39935737 | Campo de bocha de Pindobas | Pindobas | referência | — | — |
| cnefe-223920647 | Campo de futebol de Bananeiras | VILA SÃO MIGUEL | referência | — | — |
| cnefe-39935657 | Campo de futebol de Bela Aurora | Bela Aurora | referência | — | — |
| cnefe-39937595 | Campo de futebol de Caxixe | CAXIXE | referência | — | — |
| cnefe-39935195 | Campo de futebol de Vargem Grande | VARGEM GRANDE | referência | — | — |
| osm-1054806707 | Campo de São José do Alto Viçosa | SÃO JOSÉ DO ALTO VIÇOSA | referência | — | — |
| osm-656859172 | Campo esportivo • 656859172 | — | referência | — | — |
| osm-656859179 | Campo esportivo • 656859179 | — | referência | — | — |
| cnefe-216756825 | Campo society de Bicuíba | BICUÍBA | referência | — | — |
| cnefe-197188347 | Campo society de Providência | SANTO ANTÔNIO DA SERRA | referência | — | — |
| cnefe-201308269 | Campo society de São João de Viçosa | SÃO JOÃO DE VIÇOSA | referência | — | — |
| cnefe-94369539 | Clube Recreativo Dom Bosco | VILA BETÂNEA | referência | — | — |
| osm-11518891432 | CREVEN - Clube Recreativo Venda Nova | SANTA CRUZ | referência | — | — |
| cnefe-216967055 | Cuícas Clube | BICUÍBA | referência | — | — |
| cnefe-39933154 | Estádio Olímpio Perim | VILA DA MATA | parcial | 4455 | A prefeitura denomina o estádio Olímpio Perim. A variante Pereira fica apenas como termo de busca. Prefeitura usa Olímpio Perim. A denominação Olímpio Pereira consta no inventário inicial. Acesso do campo na Avenida Domingos Perim, conferir acesso lateral pela Rua Antônio Venturim. |
| cnefe-39935638 | Ginásio de Bela Aurora | Bela Aurora 2 | referência | — | — |
| cnefe-39938775 | Ginásio de Esportes Antônio Paste | SÃO JOÃO DE VIÇOSA | referência | — | — |
| cnefe-39935747 | Ginásio de esportes de Pindobas | Pindobas | referência | — | — |
| cnefe-94370456 | Ginásio de esportes de São Roque | São Roque | referência | — | — |
| ginasio-fioravante | Ginásio do Fioravante Caliman | SANTA CRUZ | fachada pendente | — | Dimensões verticais e detalhes de fachada sujeitos a conferência. Sem reprodução de fachada até confirmação visual individual. |
| ginasio-ifes | Ginásio do IFES | SÃO RAFAEL | parcial | 7632 | Dimensões verticais e detalhes de fachada sujeitos a conferência. |
| osm-224768210 | Parque Selva Sassiri | — | referência | — | — |
| osm-656859174 | Piscina Avanci | — | referência | — | — |
| cnefe-39934083 | Quadra de esporte de Bananeiras | VILA SÃO MIGUEL | referência | — | — |
| cnefe-39934110 | Quadra de Esporte Máximo Zandonadi | BANANEIRAS | referência | — | — |
| cnefe-39938936 | Quadra de esportes de Camargo | CAMARGO | referência | — | — |
| cnefe-215837508 | Quadra de São José do Alto Viçosa | SÃO JOSÉ DO ALTO VIÇOSA | referência | — | — |
| cnefe-215218649 | Quadra de tênis de Vila Betânia | VILA BETÂNEA | referência | — | — |
| cnefe-201303625 | Quadra esportiva do Minete | SÃO RAFAEL | referência | — | — |
| cnefe-201376279 | Quadra Poliesportiva de Lavrinhas | Lavrinhas | referência | — | — |
| osm-969854703 | Rampa de Vôo Livre de Venda Nova | — | referência | — | — |
| cnefe-99842410 | Sede esportiva de Vargem Grande | VARGEM GRANDE | referência | — | — |
| osm-453709917 | Sítio Lourenção | TAPERA | referência | — | — |

### Hospedagem e alimentação · 51 registros

| ID | Registro | Bairro ou localidade | Situação | FIDs | Ressalva específica |
| --- | --- | --- | --- | --- | --- |
| cnefe-196904145 | Aldeia Bar e Restaurante | LAVRINHAS | referência | — | — |
| cnefe-39934570 | Alpes Hotel | CENTRO | fachada pendente | — | Dimensões verticais e detalhes de fachada sujeitos a conferência. Sem reprodução de fachada até confirmação visual individual. Recepção no nº 14 e hotel no nº 64 pelo CNEFE, com pontos distantes cerca de quatro metros. |
| osm-11044135324 | Barcelos | SÃO RAFAEL | referência | — | — |
| osm-2405635999 | Café Colonial Altoé da Montanha | BANANEIRAS | referência | — | — |
| cnefe-196299828 | Chalé Tonoli | Alto Providência | referência | — | — |
| osm-310952799 | Currasceria Trevo | SANTA CRUZ | referência | — | — |
| osm-3662161316 | Espaço Gourmet | SÃO PEDRO | referência | — | — |
| cnefe-39931646 | Hotel Canal | SÃO PEDRO | fachada pendente | — | Dimensões verticais e detalhes de fachada sujeitos a conferência. Sem reprodução de fachada até confirmação visual individual. |
| cnefe-39933430 | Hotel Esmig | SANTA CRUZ | fachada pendente | — | Dimensões verticais e detalhes de fachada sujeitos a conferência. Sem reprodução de fachada até confirmação visual individual. |
| cnefe-39934152 | Hotel Solar do Imigrante | BANANEIRAS | referência | — | — |
| cnefe-39938667 | Hotel Venturim | SÃO JOÃO DE VIÇOSA | referência | — | — |
| osm-1054752101 | Lanchonete Avanci | — | referência | — | — |
| osm-3662118127 | Lanchonete Corujão | ESPLANADA | referência | — | — |
| cnefe-39934562 | Lanchonete e Restaurante Parada Obrigatória | CENTRO | referência | — | — |
| cnefe-99992207 | Nossa Vida Restaurante | BANANEIRAS | referência | — | — |
| osm-6782790070 | Padaria Bel Pan | VILA BETÂNEA | fachada pendente | — | Dimensões verticais e detalhes de fachada sujeitos a conferência. Sem reprodução de fachada até confirmação visual individual. |
| cnefe-39935066 | Paraíso Bar e Piscina | Alto Tapera | referência | — | — |
| cnefe-99992224 | Paraná Churrascaria, Lanchonete e Pousada | BANANEIRAS | referência | — | — |
| osm-2517509666 | Pizza By Norbert | CENTRO | referência | — | — |
| osm-3662158746 | Pizzaria Monte Grappa | SANTA CRUZ | referência | — | — |
| osm-817354088 | Pousada Bela Aurora | Bela Aurora | referência | — | — |
| osm-817580655 | Pousada Bela Aurora • chalé 817580655 | Bela Aurora | referência | — | — |
| osm-817580656 | Pousada Bela Aurora • chalé 817580656 | Bela Aurora | referência | — | — |
| osm-817580657 | Pousada Bela Aurora • chalé 817580657 | Bela Aurora | referência | — | — |
| osm-817580658 | Pousada Bela Aurora • chalé 817580658 | Bela Aurora | referência | — | — |
| osm-817580659 | Pousada Bela Aurora • chalé 817580659 | Bela Aurora | referência | — | — |
| osm-817580660 | Pousada Bela Aurora • chalé 817580660 | Bela Aurora | referência | — | — |
| osm-817580661 | Pousada Bela Aurora • chalé 817580661 | Bela Aurora | referência | — | — |
| osm-817580662 | Pousada Bela Aurora • chalé 817580662 | Bela Aurora | referência | — | — |
| osm-817580663 | Pousada Bela Aurora • chalé 817580663 | Bela Aurora | referência | — | — |
| osm-817580664 | Pousada Bela Aurora • chalé 817580664 | Bela Aurora | referência | — | — |
| osm-817580665 | Pousada Bela Aurora • chalé 817580665 | Bela Aurora | referência | — | — |
| osm-817580667 | Pousada Bela Aurora • chalé 817580667 | Bela Aurora | referência | — | — |
| osm-817580668 | Pousada Bela Aurora • chalé 817580668 | Bela Aurora | referência | — | — |
| cnefe-196901728 | Pousada Bela Vista | Alto Tapera | referência | — | — |
| cnefe-112618597 | Pousada do Nonno | Tapera | referência | — | — |
| cnefe-94369750 | Restaurante Betânea | VILA BETÂNEA | referência | — | — |
| osm-3662163248 | Restaurante Betânea | VILA BETÂNEA | referência | — | — |
| cnefe-39931527 | Restaurante Don Quixote | SÃO PEDRO | referência | — | — |
| cnefe-39933429 | Restaurante e Churrascaria Gauchão | SANTA CRUZ | referência | — | — |
| cnefe-39934743 | Restaurante e Lanchonete Gimenes | VILA DA MATA | referência | — | — |
| osm-3662158218 | Restaurante e Parada DiLuca | SANTA CRUZ | referência | — | — |
| cnefe-39931655 | Restaurante Natureba | SÃO PEDRO | fachada pendente | — | Dimensões verticais e detalhes de fachada sujeitos a conferência. Sem reprodução de fachada até confirmação visual individual. |
| osm-2335669354 | Restaurante Parque Selva Sassiri | — | referência | — | — |
| osm-6910623810 | Restaurante Sabor Caseiro | SÃO PEDRO | referência | — | — |
| cnefe-223920643 | Restaurante Santo Expedito | VILA SÃO MIGUEL | referência | — | — |
| cnefe-224219573 | Restaurante Tapera | CHÁCARAS TAPERA | referência | — | — |
| cnefe-39932987 | Restaurante Vila da Mata | VILA DA MATA | referência | — | — |
| cnefe-109275478 | Restaurante Visconde | CENTRO | referência | — | — |
| cnefe-196901601 | Rifugio della Birra | Alto Tapera | referência | — | — |
| osm-1053043558 | TôaTôa Choperia & Petiscaria | SÃO JOSÉ DO ALTO VIÇOSA | referência | — | — |

### Infraestrutura · 17 registros

| ID | Registro | Bairro ou localidade | Situação | FIDs | Ressalva específica |
| --- | --- | --- | --- | --- | --- |
| osm-232914173 | Armazém de Café | ESPLANADA | referência | — | — |
| cnefe-220480210 | Café Zandonadi | SÃO RAFAEL | referência | — | — |
| cnefe-196706469 | CESAN – Estação elevatória de esgoto bruto | VILA SÃO MIGUEL | referência | — | — |
| cnefe-39934696 | CESAN – Vila da Mata | VILA DA MATA | referência | — | — |
| cnefe-39931850 | Escritório da CESAN | ESPLANADA | referência | — | — |
| cnefe-97791888 | Escritório da EDP | PROVIDÊNCIA 1 | referência | — | — |
| cnefe-39936565 | Estação de tratamento de esgoto – Bananeiras | BANANEIRAS | referência | — | — |
| cnefe-39891324 | Reservatório da CESAN – Camargo | Camargo | referência | — | — |
| osm-1015829874 | Silo • 1015829874 | SÃO DOMINGOS | referência | — | — |
| osm-10921973558 | Torre de telecomunicações • 10921973558 | — | referência | — | — |
| osm-7898644505 | Torre de telecomunicações • 7898644505 | — | referência | — | — |
| osm-7898655845 | Torre de telecomunicações • 7898655845 | — | referência | — | — |
| osm-7898655846 | Torre de telecomunicações • 7898655846 | — | referência | — | — |
| osm-7898655851 | Torre de telecomunicações • 7898655851 | — | referência | — | — |
| osm-7898673098 | Torre de telecomunicações • 7898673098 | BANANEIRAS | referência | — | — |
| osm-7898685712 | Torre de telecomunicações • 7898685712 | — | referência | — | — |
| cnefe-39891062 | Torrefação Café Pedra Azul | BICUÍBA | referência | — | — |

### Paisagem · 5 registros

| ID | Registro | Bairro ou localidade | Situação | FIDs | Ressalva específica |
| --- | --- | --- | --- | --- | --- |
| osm-7211572895 | Caverna de Santa Bárbara | — | referência | — | — |
| osm-6145242490 | Pedra do Campo | — | referência | — | — |
| osm-343506419 | Represa de Alto Bananeira | — | referência | — | — |
| osm-655973489 | Serra da Pedra do Rego | — | referência | — | — |
| osm-655973453 | Serra da Povoação | — | referência | — | — |

### Espaços públicos · 12 registros

| ID | Registro | Bairro ou localidade | Situação | FIDs | Ressalva específica |
| --- | --- | --- | --- | --- | --- |
| osm-1034869421 | Parque • 1034869421 | VILA DA MATA | referência | — | — |
| osm-232908457 | Parque • 232908457 | VILA BETÂNEA | referência | — | — |
| osm-670418153 | Parque • 670418153 | SÃO PEDRO | referência | — | — |
| cnefe-201308264 | Parquinho de São João de Viçosa | SÃO JOÃO DE VIÇOSA | referência | — | — |
| osm-759952411 | pomar clube | SANTA CRUZ | referência | — | — |
| osm-476632243 | Praça Aldo Minete | SÃO PEDRO | referência | — | — |
| cnefe-39936964 | Praça de lazer da Rua La Ville | 30 DE DEZEMBRO | referência | — | O CNEFE também indica um ponto adjacente sem numeração. Verificar nome oficial. |
| cnefe-39932904 | Praça Dom Bosco | VILA BETÂNEA | parcial | — | Jardins, mobiliário e percursos estimados na ortofoto municipal. Conferir em campo. Verificar denominação antes de associar à Praça Dom Bosco ou à Praça Santa Martha. |
| cnefe-196708899 | Praça Municipal de Camargo | CAMARGO | referência | — | — |
| osm-361783471 | Praça Municipal Padre Emílio | SÃO PEDRO | parcial | — | Jardins, mobiliário e percursos estimados na ortofoto municipal. Conferir em campo. |
| cnefe-223920604 | Praça Tancredo Neves | VILA SÃO MIGUEL | referência | — | Acesso pela Rua Luiza Barros. Há outros dois registros na mesma praça. |
| osm-361783433 | Praça Vila da Mata | VILA DA MATA | referência | — | — |

### Religião · 61 registros

| ID | Registro | Bairro ou localidade | Situação | FIDs | Ressalva específica |
| --- | --- | --- | --- | --- | --- |
| cnefe-39891103 | Assembleia de Deus – Bicuíba | BICUÍBA | referência | — | — |
| cnefe-39938932 | Assembleia de Deus – Camargo | CAMARGO | referência | — | — |
| cnefe-39932878 | Assembleia de Deus Central | VILA BETÂNEA | referência | — | — |
| cnefe-223920551 | Assembleia de Deus – Marmim | MARMIM | referência | — | — |
| cnefe-39934150 | Assembleia de Deus Monte Sião | BANANEIRAS | referência | — | — |
| cnefe-224715001 | Assembleia de Deus Palavra de Vida | VILA DORDENONI - CAXIXE | referência | — | — |
| cnefe-196708013 | Assembleia de Deus – Vargem Grande | VARGEM GRANDE | referência | — | — |
| cnefe-219981945 | Capela de Oração da Tapera | VALE DO SOSSAI | referência | — | — |
| cnefe-197215050 | Capela de Viçosinha | Viçosinha | referência | — | — |
| cnefe-39937628 | Capela mortuária de Caxixe | CAXIXE | referência | — | — |
| cnefe-104689890 | Capela mortuária e cemitério de Providência | SANTO ANTÔNIO DA SERRA | referência | — | — |
| cnefe-215837514 | Cemitério de Alto São José | SÃO JOSÉ DO ALTO VIÇOSA | referência | — | — |
| cnefe-39935749 | Cemitério de Pindobas | Pindobas | referência | — | — |
| cnefe-39935750 | Centro Catequético de Pindobas | Pindobas | referência | — | — |
| cnefe-39937498 | Deus é Amor – Caxixe | VILA DORDENONI - CAXIXE | referência | — | — |
| cnefe-94369987 | Escola Catequética Santa Teresinha | VILA BETÂNEA | referência | — | — |
| cnefe-39934867 | Fraternidade Espírita Boa Nova | TAPERA | referência | — | — |
| cnefe-196901925 | Igreja Adventista do Sétimo Dia – Alto Tapera | Alto Tapera | referência | — | — |
| cnefe-39938598 | Igreja Adventista do Sétimo Dia – Caxixe | CAMPO VERDE - CAXIXE | referência | — | — |
| cnefe-39938808 | Igreja Adventista do Sétimo Dia – São João de Viçosa | SÃO JOÃO DE VIÇOSA | referência | — | — |
| cnefe-105145223 | Igreja Adventista do Sétimo Dia – Vargem Grande | VARGEM GRANDE | referência | — | — |
| cnefe-94369769 | Igreja Adventista do Sétimo Dia – Vila Betânia | VILA BETÂNEA | referência | — | — |
| cnefe-39932928 | Igreja Adventista do Sétimo Dia – Vila da Mata | VILA DA MATA | referência | — | — |
| cnefe-39938386 | Igreja Batista – Caxixe | CAMPO VERDE - CAXIXE | referência | — | — |
| cnefe-196706371 | Igreja Batista da Família | BANANEIRAS | referência | — | — |
| cnefe-39936840 | Igreja Batista Nova Aliança | CENTRO | referência | — | — |
| cnefe-216756756 | Igreja Batista Vida na Graça | SÃO JOÃO DE VIÇOSA | referência | — | — |
| cnefe-39935445 | Igreja Católica de Alto Bananeiras | Alto Bananeiras | referência | — | O mapa turístico identifica o lago nas proximidades da igreja. |
| cnefe-112619591 | Igreja Católica de Alto Colina | Viçosinha | referência | — | — |
| cnefe-215837507 | Igreja Católica de Alto São José | SÃO JOSÉ DO ALTO VIÇOSA | referência | — | — |
| cnefe-39938930 | Igreja Católica de Camargo | CAMARGO | referência | — | — |
| cnefe-39937609 | Igreja Católica de Caxixe | CAXIXE | referência | — | Verificar invocação e correspondência com São Pedro de Alto Caxixe. |
| cnefe-39891097 | Igreja Cristã Maranata – Bicuíba | BICUÍBA | referência | — | — |
| cnefe-216007114 | Igreja Cristã Maranata – Caxixe | CAXIXE | referência | — | — |
| cnefe-39937517 | Igreja Cristã no Brasil | VILA DORDENONI - CAXIXE | referência | — | — |
| cnefe-98656758 | Igreja Cristã Reformada | VILA BETÂNEA | referência | — | — |
| cnefe-99992526 | Igreja da Vila da Mata | VILA DA MATA | referência | — | — |
| cnefe-39935636 | Igreja de Bela Aurora | Bela Aurora 2 | referência | — | — |
| osm-1054760110 | Igreja de São José | — | referência | — | — |
| osm-9533128953 | Igreja de São Pedro | CAXIXE | referência | — | — |
| cnefe-94370453 | Igreja de São Roque | São Roque | referência | — | — |
| cnefe-94369493 | Igreja do Evangelho Quadrangular | VILA BETÂNEA | referência | — | — |
| cnefe-219981921 | Igreja Evangélica Aliança com Deus | VALE DO SOSSAI | referência | — | — |
| cnefe-39936315 | Igreja Evangélica Luterana do Brasil | MINETE | referência | — | — |
| cnefe-39936399 | Igreja Evangélica para Todos os Povos | MINETE | referência | — | — |
| cnefe-39934680 | Igreja Flua Rio do Leão | CENTRO | referência | — | — |
| cnefe-196635901 | Igreja Internacional da Graça de Deus – Caxixe | BELA VISTA - CAXIXE | referência | — | — |
| cnefe-223920526 | Igreja Internacional da Graça de Deus – Marmim | MARMIM | referência | — | — |
| cnefe-39931613 | Igreja Maranata – São Pedro | SÃO PEDRO | referência | — | O CNEFE indica Catarina Zandonade Busato. Conferir possível acesso por Adelaide Bragato Minete. |
| cnefe-39933264 | Igreja Matriz São Pedro Apóstolo | SÃO PEDRO | parcial | 2043 | Dimensões verticais e detalhes de fachada sujeitos a conferência. O CNEFE distingue o acesso da igreja e o da secretaria paroquial, ambos no nº 450. |
| cnefe-223013590 | Igreja Mundial | PROVIDÊNCIA 1 | referência | — | — |
| cnefe-39932968 | Igreja Nação dos Escolhidos | VILA DA MATA | referência | — | — |
| cnefe-39938412 | Igreja Pentecostal Arca de Jesus | CAMPO VERDE - CAXIXE | referência | — | — |
| cnefe-39931456 | Igreja Pentecostal Deus é Amor – São Pedro | SÃO PEDRO | referência | — | — |
| cnefe-223920724 | Igreja Presbiteriana do Brasil – Marmim | MARMIM | referência | — | — |
| cnefe-94369988 | Igreja Santa Teresinha | VILA BETÂNEA | fachada pendente | — | Dimensões verticais e detalhes de fachada sujeitos a conferência. Sem reprodução de fachada até confirmação visual individual. |
| cnefe-39938774 | Igreja São João Batista | SÃO JOÃO DE VIÇOSA | referência | — | — |
| cnefe-99842412 | Igreja São Valentim | VARGEM GRANDE | referência | — | — |
| cnefe-39931659 | Igreja Universal do Reino de Deus | SÃO PEDRO | referência | — | — |
| cnefe-39933303 | Salão das Testemunhas de Jeová | SÃO PEDRO | referência | — | — |
| cnefe-39933265 | Secretaria Paroquial São Pedro | SÃO PEDRO | referência | — | — |

### Saúde · 15 registros

| ID | Registro | Bairro ou localidade | Situação | FIDs | Ressalva específica |
| --- | --- | --- | --- | --- | --- |
| osm-4701409738 | Clínica Imaginus - Serviços de Diagnóstico por Imagem | ESPLANADA | referência | — | — |
| cnes-6059538 | Farmácia Cidadã Estadual de Venda Nova do Imigrante | MARMIM | referência | — | O CNEFE de 2022 indicava Rua Buganvílias. Confirmar mudança de endereço. |
| cnefe-99324822 | Hospital Padre Máximo | VILA BETÂNEA | fachada pendente | — | Dimensões verticais e detalhes de fachada sujeitos a conferência. Sem reprodução de fachada até confirmação visual individual. CNEFE compartilha o ponto com a Policlínica. CNES deslocado para oeste. Conferir acessos de cada unidade. |
| cnes-9217428 | Laboclin Laboratório de Análises Clínicas | Vila Betânia | pendente | — | Coordenada do CNES fora do bairro. |
| cnes-2913240 | Laboratório Diagcenter | ESPLANADA | referência | — | Mesmo endereço da FAVENI. Conferir acesso e pavimento. |
| cnes-9470379 | Laboratório Municipal de Venda Nova do Imigrante | Vila Betânia | pendente | — | Coordenada do CNES fora do bairro. |
| cnes-550019 | Ortoclínica Venda Nova do Imigrante | SÃO PEDRO | referência | — | — |
| cnefe-99324821 | Policlínica de Venda Nova do Imigrante | VILA BETÂNEA | referência | — | CNEFE compartilha o ponto com o hospital. Coordenada do CNES fora do bairro, desconsiderada. |
| cnes-7144024 | SAMU 192 Espírito Santo A 70 | Bicuíba | pendente | — | Coordenada do CNES incompatível com a rodovia. Conferir localização. |
| cnefe-39937626 | Unidade de Saúde da Família de Alto Caxixe | CAXIXE | referência | — | O ponto CNEFE e o CNES divergem em cerca de 860 m. Confirmar endereço atual. |
| cnefe-39939100 | Unidade de Saúde da Família de São João de Viçosa | SÃO JOÃO DE VIÇOSA | referência | — | Coordenada do CNES fora do bairro, desconsiderada. |
| cnes-2466228 | Unidade de Saúde da Família de Vargem Grande | VARGEM GRANDE | referência | — | — |
| cnefe-39934756 | Unidade de Saúde da Família de Vila da Mata | VILA DA MATA | referência | — | — |
| cnefe-39936250 | Unidade de Saúde da Família do Bairro Minete | MINETE | referência | — | CNES e CNEFE divergem em cerca de 200 m. Usado o acesso do CNEFE. |
| cnes-3046109 | Vacin Centro de Imunização | CENTRO | referência | — | — |

### Bancos e serviços · 25 registros

| ID | Registro | Bairro ou localidade | Situação | FIDs | Ressalva específica |
| --- | --- | --- | --- | --- | --- |
| cnefe-109275526 | Banco do Brasil | ESPLANADA | referência | — | — |
| cnefe-39931739 | Banestes – Esplanada | ESPLANADA | referência | — | — |
| cnefe-196634343 | Bradesco | CENTRO | referência | — | — |
| cnefe-39931904 | Caixa Econômica Federal | ESPLANADA | fachada pendente | — | Dimensões verticais e detalhes de fachada sujeitos a conferência. Sem reprodução de fachada até confirmação visual individual. |
| cnefe-39938713 | Drogaria São João | SÃO JOÃO DE VIÇOSA | referência | — | — |
| cnefe-196634246 | Farmácia Feitosa – Centro | CENTRO | referência | — | Usada posição CNEFE. A posição do CNES ativo diverge do endereço. |
| cnefe-39931696 | Farmácia Manipolare | CENTRO | referência | — | — |
| cnefe-39931644 | Farmácia Preço Baixo | SÃO PEDRO | referência | — | — |
| cnefe-39931685 | Farmácia Santa Terezinha – Centro | CENTRO | referência | — | Numeração 80 no CNEFE e 92 no CNES. |
| cnefe-39932829 | Farmácia Santa Terezinha – Vila Betânia | VILA BETÂNEA | referência | — | — |
| cnefe-196635874 | Farmácia São Bento – Caxixe | BELA VISTA - CAXIXE | referência | — | No CNES, bairro Bela Vista. |
| cnefe-39931603 | Farmácia Trevo | SÃO PEDRO | referência | — | — |
| cnefe-39931695 | Farmácia Venda Nova | CENTRO | referência | — | — |
| cnefe-39931876 | Farmácias Pague Fácil – Esplanada | ESPLANADA | referência | — | — |
| cnefe-39932787 | Farmácias Pague Fácil – Vila Betânia | VILA BETÂNEA | fachada pendente | — | Dimensões verticais e detalhes de fachada sujeitos a conferência. Sem reprodução de fachada até confirmação visual individual. |
| cnefe-39938590 | Farmes – Caxixe | CAXIXE | referência | — | — |
| cnefe-39932948 | Farmes – Vila da Mata | VILA DA MATA | referência | — | — |
| cnefe-39933424 | Rádio Comunitária FMZ | SANTA CRUZ | referência | — | — |
| cnefe-39933262 | Rádio FMZ | SÃO PEDRO | referência | — | — |
| cnefe-216007074 | Sicoob – Caxixe | CAXIXE | referência | — | — |
| cnefe-39939101 | Sicoob – São João de Viçosa | SÃO JOÃO DE VIÇOSA | referência | — | — |
| cnefe-39931670 | Sicoob – São Pedro | SÃO PEDRO | referência | — | — |
| cnefe-100726188 | Sicoob – Vila Betânia | VILA BETÂNEA | referência | — | — |
| osm-11506061459 | Sicredi | ESPLANADA | referência | — | — |
| cnefe-39931611 | Unidade Administrativa do Sicoob | SÃO PEDRO | referência | — | — |

### Território · 45 registros

| ID | Registro | Bairro ou localidade | Situação | FIDs | Ressalva específica |
| --- | --- | --- | --- | --- | --- |
| osm-3573536296 | 30 de Dezembro | 30 DE DEZEMBRO | referência | — | — |
| osm-416657725 | Alto Caxixe | VILA DORDENONI - CAXIXE | referência | — | — |
| osm-3918603109 | Alto Caxixe Frio | — | referência | — | — |
| osm-3502259977 | Alto da Bananeira | — | referência | — | — |
| osm-3502259978 | Alto Tapera | — | referência | — | — |
| osm-3502259979 | Alto Vargem Grande | — | referência | — | — |
| osm-3502259980 | Alto Viçosinha | — | referência | — | — |
| osm-7626085192 | Alto Viçosinha | — | referência | — | — |
| osm-3502259981 | Bananeiras | — | referência | — | — |
| osm-3573535183 | Bananeiras | BANANEIRAS | referência | — | — |
| osm-3502259982 | Bela Aurora | — | referência | — | — |
| osm-3573535207 | Bicuíba | BICUÍBA | referência | — | — |
| osm-3502259983 | Cachoeira Alegre | — | referência | — | — |
| osm-3502259984 | Camargo | — | referência | — | — |
| osm-3918603111 | Caxixe Frio | — | referência | — | — |
| osm-3573535330 | Centro | CENTRO | referência | — | — |
| osm-3573535423 | Esplanada | ESPLANADA | referência | — | — |
| osm-3502259986 | Lavrinhas | — | referência | — | — |
| osm-3573535560 | Lavrinhas | LAVRINHAS | referência | — | — |
| osm-3573535598 | Marmin | MARMIM | referência | — | — |
| osm-3573535604 | Minete | MINETE | referência | — | — |
| osm-3502259987 | Pindobas | — | referência | — | — |
| osm-3502259988 | Providência | SÃO DOMINGOS | referência | — | — |
| osm-3573535893 | Providência | PROVIDÊNCIA 1 | referência | — | — |
| osm-3573535913 | Residencial do Bosque | RESIDENCIAL DO BOSQUE | referência | — | — |
| osm-3573535943 | Santa Cruz | SANTA CRUZ | referência | — | — |
| osm-3502259989 | Santo Antônio da Serra | — | referência | — | — |
| osm-3573535982 | Santo Antônio da Serra | SANTO ANTÔNIO DA SERRA | referência | — | — |
| osm-3502259990 | Santo Antônio do Oriente | — | referência | — | — |
| osm-416645933 | São João de Viçosa | SÃO JOÃO DE VIÇOSA | referência | — | — |
| osm-3502263693 | São José de Alto Viçosa | SÃO JOSÉ DO ALTO VIÇOSA | referência | — | — |
| osm-3573536162 | São Pedro | SÃO PEDRO | referência | — | — |
| osm-3573536165 | São Rafael | SÃO RAFAEL | referência | — | — |
| osm-3502263694 | São Roque | — | referência | — | — |
| osm-3502259991 | Sapucaia | — | referência | — | — |
| osm-3502259992 | Saúde | — | referência | — | — |
| osm-3502263695 | Tapera | — | referência | — | — |
| osm-3573536182 | Tapera | TAPERA | referência | — | — |
| osm-3502263696 | Vargem Grande | VARGEM GRANDE | referência | — | — |
| osm-268703298 | Venda Nova do Imigrante | CENTRO | referência | — | — |
| osm-3573536212 | Vicente Zandonade | VICENTE ZANDONADE | referência | — | — |
| osm-3502263697 | Viçozinha | — | referência | — | — |
| osm-3573536219 | Vila Betânea | VILA BETÂNEA | referência | — | — |
| osm-3573536269 | Vila da Mata | VILA DA MATA | referência | — | — |
| osm-3573536262 | Vila São Miguel | VILA SÃO MIGUEL | referência | — | — |

### Transporte · 30 registros

| ID | Registro | Bairro ou localidade | Situação | FIDs | Ressalva específica |
| --- | --- | --- | --- | --- | --- |
| pmu-onibus-1 | Abrigo de ônibus • BR-262 | SÃO JOÃO DE VIÇOSA | referência | — | Abrigo identificado no cadastro. |
| pmu-onibus-12 | Abrigo de ônibus • BR-262 | BANANEIRAS | referência | — | Abrigo identificado no cadastro. |
| pmu-onibus-13 | Abrigo de ônibus • BR-262 | BANANEIRAS | referência | — | Abrigo identificado no cadastro. |
| pmu-onibus-14 | Abrigo de ônibus • BR-262 | BANANEIRAS | referência | — | Abrigo identificado no cadastro. |
| pmu-onibus-15 | Abrigo de ônibus • BR-262 | VILA BETÂNEA | referência | — | Abrigo identificado no cadastro. |
| pmu-onibus-16 | Abrigo de ônibus • BR-262 | MARMIM | referência | — | Abrigo identificado no cadastro. |
| pmu-onibus-17 | Abrigo de ônibus • BR-262 | CHÁCARAS TAPERA | referência | — | Abrigo identificado no cadastro. |
| pmu-onibus-3 | Abrigo de ônibus • BR-262 | SÃO JOÃO DE VIÇOSA | referência | — | Abrigo identificado no cadastro. |
| pmu-onibus-5 | Abrigo de ônibus • BR-262 | SÃO JOÃO DE VIÇOSA | referência | — | Abrigo identificado no cadastro. |
| pmu-onibus-7 | Abrigo de ônibus • BR-262 | BICUÍBA | referência | — | Abrigo identificado no cadastro. |
| pmu-onibus-9 | Abrigo de ônibus • BR-262 | BICUÍBA | referência | — | Abrigo identificado no cadastro. |
| osm-13905369772 | Bicicletário • 13905369772 | CENTRO | referência | — | — |
| osm-13905413710 | Bicicletário • 13905413710 | VILA DA MATA | referência | — | — |
| osm-13905421992 | Bicicletário • 13905421992 | VILA DA MATA | referência | — | — |
| osm-13905432481 | Bicicletário • 13905432481 | ESPLANADA | referência | — | — |
| osm-13905435425 | Bicicletário • 13905435425 | VILA DA MATA | referência | — | — |
| osm-361773164 | Estacionamento • 361773164 | VILA BETÂNEA | referência | — | — |
| osm-656859178 | Estacionamento • 656859178 | — | referência | — | — |
| osm-750611967 | Estacionamento • 750611967 | — | referência | — | — |
| osm-817837905 | Estacionamento • 817837905 | — | referência | — | — |
| osm-423025240 | Estacionamento Restaurante Parque Selva Sassiri | — | referência | — | — |
| pmu-onibus-18 | Ponto de ônibus • Av. Domingos Perim | VILA DA MATA | referência | — | Sem abrigo indicado. |
| pmu-onibus-19 | Ponto de ônibus • Av. Domingos Perim | PROVIDÊNCIA 1 | referência | — | Sem abrigo indicado. |
| pmu-onibus-10 | Ponto de ônibus • BR-262 | BANANEIRAS | referência | — | Sem abrigo indicado. |
| pmu-onibus-11 | Ponto de ônibus • BR-262 | BANANEIRAS | referência | — | Sem abrigo indicado. |
| pmu-onibus-2 | Ponto de ônibus • BR-262 | SÃO JOÃO DE VIÇOSA | referência | — | Sem abrigo indicado. |
| pmu-onibus-6 | Ponto de ônibus • BR-262 | SÃO JOÃO DE VIÇOSA | referência | — | Sem abrigo indicado. |
| pmu-onibus-8 | Ponto de ônibus • BR-262 | BICUÍBA | referência | — | Sem abrigo indicado. |
| pmu-onibus-4 | Ponto de ônibus • R. Santa Barbara | SÃO JOÃO DE VIÇOSA | referência | — | Sem abrigo indicado. |
| cnefe-39934560 | Terminal Rodoviário de Venda Nova do Imigrante | CENTRO | fachada pendente | — | Dimensões verticais e detalhes de fachada sujeitos a conferência. Sem reprodução de fachada até confirmação visual individual. |

### Cultura e turismo · 26 registros

| ID | Registro | Bairro ou localidade | Situação | FIDs | Ressalva específica |
| --- | --- | --- | --- | --- | --- |
| osm-1015889664 | Administrativo IFES | SÃO RAFAEL | parcial | 7627 | Dimensões verticais e detalhes de fachada sujeitos a conferência. |
| cnefe-39933274 | AFEPOL | SÃO PEDRO | referência | — | Endereço distinto do acesso do Centro de Eventos no CNEFE. |
| cnefe-39935568 | Agroindústria Fazenda Saúde | Providência Fazenda Carnielli | referência | — | — |
| cnefe-39933289 | AMENA – Casa da Cultura | SÃO PEDRO | referência | — | O Município também usa Rua Elizabete Perim, 123. |
| cnefe-39933306 | Biblioteca Pública Municipal | SÃO RAFAEL | referência | — | Bairro São Rafael na Carta de Serviços, São Pedro no CNEFE. |
| osm-1015889666 | Cantina IFES | SÃO RAFAEL | parcial | 7628 | Dimensões verticais e detalhes de fachada sujeitos a conferência. |
| cnefe-39934845 | Casa Vecchia – Agroturismo | TAPERA | referência | — | — |
| cnefe-215218641 | Centro Cultural e Turístico Máximo Zandonadi | VILA BETÂNEA | referência | — | Município usa Rua do Ipê ou Rua dos Ipês. O CNEFE registrou Máximo Zandonadi. |
| cnefe-39933304 | Centro de Eventos Padre Cleto Caliman | SÃO RAFAEL | fachada pendente | — | Conjunto histórico anterior à reconstrução de 2026. Conferir a nova cobertura e os acessos. Sem reprodução de fachada até confirmação visual individual. Acesso do complexo. A implantação individual dos pavilhões continua pendente. |
| osm-1034884609 | Centro de Eventos Tomatão | CAMPO VERDE - CAXIXE | referência | — | — |
| cnefe-196460560 | Cervejaria Aurora | Bela Aurora | referência | — | — |
| cnefe-196301363 | Cervejaria Piwo | VIÇOSINHA | referência | — | — |
| osm-453708797 | Fábrica de Laticínios Carnielli | SÃO DOMINGOS | referência | — | — |
| osm-1015442633 | Fazenda Carnielli | SÃO DOMINGOS | referência | — | — |
| osm-9588366730 | Fazenda Experimental de Venda Nova do Imigrante - FEVN | — | referência | — | — |
| osm-453709370 | Fazenda Saúde | — | referência | — | — |
| pmvni-feira | Feira da Agricultura Familiar | SANTA CRUZ | referência | — | Atividade no Polentão. Acesso do centro de eventos, sem posição das barracas. |
| cnefe-39935516 | Loja de Produtos Caseiros Carnielli | SÃO DOMINGOS | referência | — | — |
| pmvni-loja-agroturismo | Loja do Agroturismo e Artesanato | CENTRO | referência | — | Ponto de informações turísticas no mesmo local, próximo à Rodoviária. Confirmar posição. |
| cnefe-102138351 | Museu do Ex-Militar da Guarda Nacional | SÃO PEDRO | referência | — | — |
| cnefe-39938722 | Orquidário Casa das Orquídeas | SÃO JOÃO DE VIÇOSA | referência | — | — |
| osm-453724670 | Orquidário Sávio Caliman | LAVRINHAS | referência | — | — |
| cnefe-39890743 | Pesque e Pague Sítio 3 Lagos | Viçosinha | referência | — | — |
| cnefe-39935567 | Restaurante Fazenda Saúde | Providência Fazenda Carnielli | referência | — | Acesso compartilhado com outros estabelecimentos no CNEFE. |
| osm-656859173 | Sítio Avanci | — | referência | — | — |
| cnefe-196901953 | Vinhos Tonoli | Alto Tapera | referência | — | Grafia Tonoli no CNEFE. Conferir identidade comercial e denominação. |

### Vias e mobilidade · 35 registros

| ID | Registro | Bairro ou localidade | Situação | FIDs | Ressalva específica |
| --- | --- | --- | --- | --- | --- |
| ciclovia-domingos | Ciclovia da Avenida Domingos Perim | CENTRO | trechos restituídos | — | Pintura e interrupções aproximadas. Dois fragmentos próximos ao estádio têm baixa confiança. Confirmar extensão, largura e denominação oficial. |
| ciclovia-evandi | Percurso ciclável · Avenida Evandi Américo Comarela | ESPLANADA | trechos restituídos | — | Vagas e subdivisões estimadas pela extensão das filas e pela pintura visível. Passeio oeste ajustado à face externa das edificações do SHP entre os acessos transversais. Interrupções onde a seção estreita não confirma vagas. Trilha no canteiro atribuída ao uso ciclável pela informação local. Confirmar implantação atual e contagens em campo. |
| ciclovia-lorenzo | Percurso ciclável · Rua Lorenzo Zandonadi | VILA BETÂNEA | trechos restituídos | — | Contorno estimado. Uso atual e denominação sujeitos a conferência. |
| osm-310952815 | Semáforo • 310952815 | CENTRO | referência | — | — |
| osm-3919305335 | Semáforo • 3919305335 | SANTA CRUZ | referência | — | — |
| osm-3919305336 | Semáforo • 3919305336 | SANTA CRUZ | referência | — | — |
| osm-3919305337 | Semáforo • 3919305337 | SANTA CRUZ | referência | — | — |
| osm-3919305338 | Semáforo • 3919305338 | SANTA CRUZ | referência | — | — |
| osm-3919305339 | Semáforo • 3919305339 | SANTA CRUZ | referência | — | — |
| osm-3919305340 | Semáforo • 3919305340 | SANTA CRUZ | referência | — | — |
| osm-13277708114 | Travessia • 13277708114 | ESPLANADA | referência | — | — |
| osm-13277708123 | Travessia • 13277708123 | ESPLANADA | referência | — | — |
| osm-13277708124 | Travessia • 13277708124 | SÃO PEDRO | referência | — | — |
| osm-13277708127 | Travessia • 13277708127 | SÃO PEDRO | referência | — | — |
| osm-13277708130 | Travessia • 13277708130 | ESPLANADA | referência | — | — |
| osm-13277708133 | Travessia • 13277708133 | ESPLANADA | referência | — | — |
| osm-13277708134 | Travessia • 13277708134 | SÃO PEDRO | referência | — | — |
| osm-13277708136 | Travessia • 13277708136 | ESPLANADA | referência | — | — |
| osm-13277708137 | Travessia • 13277708137 | SÃO PEDRO | referência | — | — |
| osm-13277708147 | Travessia • 13277708147 | ESPLANADA | referência | — | — |
| osm-13905416069 | Travessia • 13905416069 | CENTRO | referência | — | — |
| osm-13905416070 | Travessia • 13905416070 | CENTRO | referência | — | — |
| osm-13905416071 | Travessia • 13905416071 | CENTRO | referência | — | — |
| osm-13905416072 | Travessia • 13905416072 | CENTRO | referência | — | — |
| osm-13905416073 | Travessia • 13905416073 | CENTRO | referência | — | — |
| osm-13905416074 | Travessia • 13905416074 | CENTRO | referência | — | — |
| osm-13907211997 | Travessia • 13907211997 | CENTRO | referência | — | — |
| osm-2330477915 | Travessia • 2330477915 | SÃO PEDRO | referência | — | — |
| osm-2330488640 | Travessia • 2330488640 | SÃO PEDRO | referência | — | — |
| osm-7786793708 | Travessia • 7786793708 | ESPLANADA | referência | — | — |
| osm-7787062643 | Travessia • 7787062643 | SÃO PEDRO | referência | — | — |
| osm-7787093546 | Travessia • 7787093546 | TAPERA | referência | — | — |
| osm-7787137875 | Travessia • 7787137875 | SÃO PEDRO | referência | — | — |
| osm-7808439497 | Travessia • 7808439497 | VILA DA MATA | referência | — | — |
| osm-7808439498 | Travessia • 7808439498 | VILA DA MATA | referência | — | — |

## Reprodução e fontes

Na raiz do repositório, execute `python tools/urbano/relatorio.py`. A geração usa a biblioteca padrão do Python e os arquivos locais abaixo.

- [Roteiro mínimo](../../tools/urbano/levantamento.txt) e [regras de associação](../../tools/urbano/relatorio.py).
- [Inventário publicado](../../src/Pmvni.Imoveis/Visor/lugares.json) e [eixos do visor](../../src/Pmvni.Imoveis/Visor/municipio3d.json).
- [Fontes oficiais, método de seleção e licenças](../../tools/urbano/fontes-oficiais.md).
- © OpenStreetMap contributors · ODbL 1.0 · https://www.openstreetmap.org/copyright
