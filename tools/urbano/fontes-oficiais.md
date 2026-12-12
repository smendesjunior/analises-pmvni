# Referências de Venda Nova do Imigrante

Levantamento de 12/12/2026. O arquivo `fontes-oficiais.json` registra 288 estabelecimentos, instituições, equipamentos e atividades em 13 categorias. Antes do cruzamento com OSM e com a cena municipal, 274 registros têm ponto de referência e 14 aguardam localização. Há 257 pares distintos de coordenadas. Várias instituições podem ocupar o mesmo imóvel ou ter o mesmo acesso.

Cada item conserva identificador, nome de exibição, variantes, endereço, bairro, fontes, data, licença, qualidade posicional e ressalvas. A data pode indicar apenas o ano censitário. Para páginas sem data de publicação utilizou-se a data de consulta. Nomes de exibição foram revisados para leitura e busca. Denominações do censo de 2022 ainda precisam de atualização em campo, sobretudo no comércio.

## Bases de origem

| Base e seleção | Resultado no arquivo |
| --- | --- |
| [IBGE, CNEFE 2022, município 3205069](https://ftp.ibge.gov.br/Cadastro_Nacional_de_Enderecos_para_Fins_Estatisticos/Censo_Demografico_2022/Arquivos_CNEFE/CSV/Municipio/32_ES/3205069_VENDA_NOVA_DO_IMIGRANTE.zip) | 261 registros associados a 246 endereços com coordenada original de nível 1 |
| [IJSN e SEDU, edificações de ensino, camada 1007](https://ide.geobases.es.gov.br/catalogue/#/dataset/1007) | Duas posições históricas, EMEF Liberal Zandonadi e EMEI Vila da Mata. A publicação é de 2019 e a cobertura local pode remontar a 2016. Licença `public_domain` nos [metadados da IDE](https://ide.geobases.es.gov.br/api/v2/datasets/?filter%7Balternate%7D=geonode%3Aedifi_ensino_2019) |
| [INEP, Censo Escolar 2025, tabela Escola V2](https://www.gov.br/inep/pt-br/acesso-a-informacao/dados-abertos/microdados/censo-escolar) | 20 códigos de escolas. Situação 1 em 18 registros e situação 2 em dois. A tabela foi usada para identificação e situação escolar |
| [ANP, revendas de combustíveis automotivos no município](https://revendedoresapi.anp.gov.br/v1/combustivel?uf=ES&municipio=VENDA%20NOVA%20DO%20IMIGRANTE) | Sete códigos SIMP, seis coordenadas SIRGAS 2000 declaradas sem validação da ANP e um cadastro sem posição |
| [Ministério da Saúde, CNES](https://dadosabertos.saude.gov.br/dataset/cnes-cadastro-nacional-de-estabelecimentos-de-saude) | 23 estabelecimentos com código CNES selecionados. Cinco posições do CNES, 15 do CNEFE e três pendências de posição |
| [Prefeitura](https://www.vendanova.es.gov.br/telefonesUteis.php), [mapa turístico](https://www.vendanova.es.gov.br/mapaturistico.php), [Câmara](https://www.camaravni.es.gov.br/e-sic/), [IFES](https://vendanova.ifes.edu.br/index.php/sobre-o-campus) e diretórios institucionais | Endereços, ocupação de pavimentos, atividades e mudanças de sede. Os links específicos acompanham cada registro pesquisado |

O reuso dos dados federais abertos observa o [Decreto 8.777/2016, art. 4º](https://www.planalto.gov.br/ccivil_03/_ato2015-2018/2016/decreto/d8777.htm). O recorte não reproduz desenhos, imagens ou fotografias de páginas institucionais. Os dados do arquivo `osm-vni.json` e as suas correspondências são atribuídos a [© OpenStreetMap contributors, ODbL 1.0](https://www.openstreetmap.org/copyright).

## Interpretação e conferência

- A [metodologia do IBGE](https://www.ibge.gov.br/biblioteca/visualizacao/livros/liv102063.pdf) distingue os níveis de geocodificação. Aqui o ponto original pode representar uma entrada, uma porteira ou a posição de coleta. Uma fachada, um telhado ou o perímetro do lote exigem outra fonte.
- A chave `grupo` relaciona ocupantes identificados no mesmo endereço. Prefeitura e Câmara compartilham a sede. Defensoria e Fórum ocupam o mesmo prédio segundo a [Defensoria Pública](https://www.defensoria.es.def.br/enderecos/). A [FAVENI](https://faveni.edu.br/servico/secretaria-graduacao-presencial/) informa os andares 3º a 5º do Perim Center, no nº 441. Na [Câmara](https://www.camaravni.es.gov.br/e-sic/) o endereço é o nº 385, 4º andar.
- A [Prefeitura confirmou novas sedes em agosto de 2026](https://www.vendanova.es.gov.br/noticia.php?id=6286). As coordenadas antigas da EMEI Vovó Helena Sossai, da EMEIEF Pindobas e do Projeto Semear foram descartadas. A situação 2 do Censo 2025 é histórica. A APAE continua identificada como instituição, com ressalva sobre o atendimento escolar do CAEE.
- O Hospital Padre Máximo e a Policlínica têm pontos coincidentes no CNEFE e números diferentes no CNES. Os acessos precisam de verificação individual. A Secretaria de Saúde ocupa o [3º andar da Prefeitura](https://www.vendanova.es.gov.br/secretaria.php?id=5). As coordenadas do CNES incompatíveis com bairros e logradouros foram descartadas. Conferir especialmente Minete, Caxixe, SAMU e laboratórios.
- Os sete postos correspondem à consulta da ANP. O ponto do Rota 262 fica vazio nessa fonte. O nome Imigrante foi conservado como termo de busca do Auto Posto Falqueto no nº 2575. As coberturas e bombas precisam de validação independente.
- A Prefeitura usa [Estádio Olímpio Perim](https://www.vendanova.es.gov.br/noticia.php?id=6277). A grafia Olímpio Pereira foi preservada para busca. A [Praça Padre Emílio](https://www.vendanova.es.gov.br/noticia.php?id=1658) fica junto à Matriz. A equivalência com Praça São Pedro permanece em aberto.
- `equivalencias.json` associa 62 feições do recorte OSM a 59 registros. A conferência considerou nome, tipo, rua, filial e geometria em EPSG:31984. O acesso cadastral do estádio fica a cerca de 4 m do contorno OSM. O ponto da praça da Rua Giobbe Zandonadi está dentro da Praça Dom Bosco. A filial Pagotto da Vila Betânia é distinta do Pagotto do Centro. A loja de informações turísticas e o Rota 262 têm referência OSM sem posição nas respectivas fontes institucionais.

## Reproduzir as verificações

Na raiz do repositório, `python tools/urbano/validar_fontes.py` verifica o recorte, os campos permitidos, a coerência dos grupos, a integridade dos vínculos OSM e a presença de justificativas para coordenadas ausentes. Executa localmente, sem acesso à rede.

Para conferir os dados externos, use o ZIP municipal do IBGE, o JSON da ANP e a tabela `Tabela_Escola_2025_V2.csv` do [arquivo do INEP](https://download.inep.gov.br/dados_abertos/microdados_censo_escolar_2025_.zip). A consulta de 2026 leu apenas o intervalo da tabela com o município 3205069, mantendo o cabeçalho. Guarde os arquivos de origem fora do repositório público.

```powershell
python tools/urbano/validar_fontes.py --cnefe "$pasta/3205069_VENDA_NOVA_DO_IMIGRANTE.zip" --anp "$pasta/anp.json" --inep "$pasta/Tabela_Escola_2025_V2.csv"
```

Para revisão do CNES, filtre [a API por município 320506](https://apidadosabertos.saude.gov.br/cnes/estabelecimentos?codigo_municipio=320506&offset=0), pagine pelo número de registros devolvidos e descarte estabelecimentos desabilitados. Confira o endereço e a data por `codigoCnes`. No [WFS do GEOBASES](https://ide.geobases.es.gov.br/geoserver/wfs?service=WFS&version=1.0.0&request=GetFeature&outputFormat=application/json&srsName=EPSG:4326&bbox=-41.24,-20.50,-41.00,-20.23,EPSG:4326&typeName=geonode:edifi_ensino_2019), filtre `geocodigo=3205069` e confira `codEscola`. Mantenha verificação manual para mudanças de sede e usos compartilhados.

O recorte público foi revisado por nome e categoria. Foram excluídos domicílios particulares, dados de moradores, contatos, documentos pessoais e cadastros de profissionais individuais. O validador também rejeita campos inesperados e padrões usuais de contato ou documento. Na execução de 12/12/2026 passaram os testes do recorte e das três bases de referência. Sete entradas inválidas simuladas foram rejeitadas. Essas verificações medem integridade cadastral. Não medem fidelidade arquitetônica.
