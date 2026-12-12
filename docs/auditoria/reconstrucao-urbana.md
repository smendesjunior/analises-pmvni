# Venda Nova do Imigrante no Editor 6.9.1

Levantamento de 12 de dezembro de 2026. Entrega parcial, com recorte nas vias centrais. As referências visuais e o relevo ajustado servem à visualização. Não constituem levantamento topográfico ou arquitetônico.

## O que está disponível

O botão **Lugares** da aba Imóveis pesquisa nomes, variantes, bairros e endereços. Permite filtrar a categoria e desligar os rótulos. A ficha do ponto mostra a origem, as incertezas, os demais ocupantes e o comando de troca de vista. A ficha cadastral do Editor continua vinculada à feição ativa. Em 3D, a fachada e a cobertura de um marco pertencem à mesma seleção vermelha. Calçadas, pátios e vagas ficam fora desse destaque.

O [inventário nominal](inventario-urbano.md) percorre os 328 alvos do roteiro. Dos 577 registros, 565 têm posição de referência e 12 continuam sem coordenadas. Há 108 alvos ainda sem vínculo. Uma posição de pesquisa não autoriza substituir um bloco. A [auditoria dos modelos](marcos.md) discrimina os 36 blocos exibidos com referência visual individual e os 51 estudos fora da visualização. O estádio tem rotina própria, totalizando 37 identificadores ligados a 21 registros. Duas praças têm intervenção parcial independente. Os outros prédios continuam brancos, assim como as coberturas.

Em particular, as frentes padronizadas da Lorenzo foram retiradas, o Hotel Esmig tem divergência entre a torre e a planta e o estudo do Polentão representa uma configuração histórica. A [Prefeitura documenta a reconstrução do espaço](https://www.vendanova.es.gov.br/noticia.php?id=6242). Fórum, Hospital Padre Máximo, outros postos, igrejas, escolas, anexos e comércio dependem de fotografias individuais e de confirmação das projeções. A Prefeitura e a Câmara compartilham um modelo, conforme a [localização da Câmara](https://www.camaravni.es.gov.br/pagina/ler/3009/fale-conosco). Não se atribuiu certeza de levantamento às alturas, materiais ou detalhes deduzidos de imagens.

## Continuidade das vias e compatibilização dos pisos

O [diagnóstico métrico](corredores-vni.md) detalha as 457 feições de logradouros, as extensões com medidas no SQLink e as divergências de nomes. A leitura da ortofoto percorreu a Evandi Américo Comarela, a Ângelo Altoé, a Domingos Perim, a Elizabeth Minete Perim e a Lorenzo Zandonadi entre os extremos dos respectivos eixos urbanos. Foram examinados também os acessos à BR-262. A cobertura de medidas de largura varia ao longo de cada via. As lacunas mantêm a seção básica da cena quando a ortofoto não permite identificar detalhes com segurança. A denominação da Lorenzo permanece Rua no cadastro de logradouros.

* A Evandi tem 1.939,7 m no eixo principal. O nivelamento acompanha a seção da pista e se estende pelos bolsões. Na sede municipal, a célula do modelo de elevação mede aproximadamente 24 m e mistura a encosta com o acesso. Um plano local amostrado na pista limita a declividade longitudinal a 1,8% e faz transição para o terreno natural. A inclinação transversal de 0,9% e o desnível de 12 cm das guias são parâmetros visuais estimados. O DEM de origem permanece intacto.
* As áreas de estacionamento, os passeios, os caminhos, a pintura e os canteiros são recortados em metros contra a planta das construções e entre si. Foram gerados 96 polígonos de estacionamento, 120 polígonos de passeio, 40 áreas ajardinadas, cinco ilhas, 109 luminárias estimadas e 703 linhas de separação de vagas. Os números contam partes geométricas após o recorte. O programa filtra marcações conflitantes. Há 145 copas adicionais interpretadas na ortofoto, sujeitas à exclusão de conflitos com a circulação.
* A revisão da Evandi e da Ângelo Altoé usa Logradouro.shp para reservar a semipista da BR de 6,40 m e mais 20 cm para guia e arredondamento. Após os recortes, a checagem com a camada exportada para o Editor encontrou 0 m² de interseção de passeios e bolsões detalhados com essa pista e nenhum segmento de guia ou divisão de vagas nela. O teste se refere à faixa definida no modelo. A largura real varia.
* Na Evandi, o passeio a oeste do canteiro passava por dentro das plantas em cerca de 200 m de seu eixo e desaparecia no recorte. A revisão acompanha as frentes registradas e se interrompe nos acessos. O segundo trecho estimado de ciclovia atravessava uma construção em 21 m. O percurso revisto soma 292,1 m até a travessia. O gerador verifica os eixos dos 13 caminhos e da ciclovia de evandi.json contra as edificações. Na Lorenzo, o encontro com a Dom João Batista recebeu uma transição entre as larguras das bocas observadas na ortofoto, com ajuste visual de até 1,10 m no perfil e retirada do tracejado central automático onde há ciclofaixa. Os eixos cadastrais foram preservados.
* Na Domingos, o ajuste visual do eixo conserva as duas pontas. Dez fragmentos de pintura somam cerca de 345,5 m, com duas ocorrências de baixa confiança junto ao estádio. Na Lorenzo, o eixo ciclável de aproximadamente 595,6 m é distinto das seis travessias pintadas de vermelho. Na Evandi, o uso ciclável do caminho do canteiro inclui a informação local do solicitante. O percurso e a cor precisam de conferência de campo.
* O ensaio com a base ativa exibiu 565 sinais verticais e seis abrigos em 3D. O filtro omitiu 392 posições de mobiliário em conflito com a pista, bolsões, faixas ou ciclovias. As posições permanecem no cadastro. As larguras aproximadas da cena podem provocar exclusões indevidas, sujeitas à conferência. Árvores, abrigos e placas têm cota da seção e componentes instanciados. A classificação de acessibilidade, as rampas, a sinalização completa, os portais, o mobiliário de todas as praças, a vegetação e as demais comunidades não estão integralmente levantados.

## Vista de rua

Em Imóveis, selecione uma edificação ou um lote em 2D e use **Street View** junto a Camadas e Satélite. O Editor valida a referência anterior pela geometria e, quando necessário, estima a câmera pela testada e o eixo viário. O caminho passa pelo navegador padrão com uma [URL de panorama do Maps](https://developers.google.com/maps/documentation/urls/get-started#street-view-action). Só se consulta o serviço por ação do usuário. Sem direção confiável, o botão fica indisponível.

No ensaio local, obtiveram-se 6.078 destinos entre 6.297 lotes e 6.388 entre 8.298 edificações. Os 2.129 registros restantes não receberam destino. Esses totais medem o cálculo geométrico. A existência de panorama depende do serviço. O lote e a edificação da Prefeitura produziram a mesma [vista da Evandi](https://www.google.com/maps/@?api=1&map_action=pano&viewpoint=-20.3297506%2C-41.1314219&heading=255.0). A conferência visual no Edge confirmou a fachada no panorama de abril de 2026. O Maps rotulou a rua com 666 naquela posição de câmera. O número do cadastro da sede continua 385. O ponto legado distante na Rua São Lourenço foi rejeitado.

## Arquitetura e verificação

O aplicativo usa .NET 10, WinUI, WebView2, o Canvas 2D e o Three.js/WebGL local. DadosVisor fornece a base ativa, os recursos incorporados e o inventário. As coordenadas métricas usam SIRGAS 2000 / UTM 24S, EPSG:31984. A origem local do motor 3D é E 268305,43 e N 7755933,60, com Z para sul. Em 2D a unidade do quadro é o decímetro. As coordenadas geográficas para consulta externa são convertidas separadamente.

Foram mantidos o motor, o agrupamento por setor, o descarte por campo visual e a liberação de recursos no fechamento. A [auditoria de materiais](materiais-urbanos.md) registra a iluminação, UV, normais, texturas procedurais e limites do PBR. O MSAA é combinado com resolução adicional, limitada a quatro milhões de pixels para a ampliação extra e a duas vezes a resolução CSS. Em 1440 × 900, o Edge ativou MSAA com fator 1,757. O recorte dos pisos nos planos do DEM reduziu as subdivisões de triângulos estreitos.

O ensaio WebGL com as camadas reais escolheu a Prefeitura no 2D, encontrou somente a malha especial no 3D e recebeu a mensagem de cadastro da mesma feição ao clicar no telhado e na fachada. A última execução da galeria levou 13,55 segundos até a primeira seleção e registrou 907 MB de memória JavaScript no fim, antes da liberação. A medição não inclui VRAM. Faltam medições em outras placas gráficas, garantia de ausência de interferências locais e validação de campo. O teste visual usa uma ponte simulada para registrar as mensagens que, no aplicativo, acionam a ficha nativa.

No Editor 6.9.0 instalado, a pesquisa em Lugares abriu a ficha nativa da Prefeitura, selecionou em vermelho a projeção de 562,29 m² e habilitou o botão junto a Satélite. O clique abriu a vista da Evandi no Edge. A ficha informou ausência de correspondência para a inscrição da edificação e divergência em relação à inscrição do terreno. O vínculo fiscal permanece pendente. Não houve troca de inscrições. A revisão 6.9.1 altera as superfícies da cena e mantém esse fluxo.

## Dados e reprodução

O [catálogo das fontes](../../tools/urbano/fontes-oficiais.md) inclui a pesquisa municipal, IBGE/CNEFE, INEP, ANP e CNES. Os dados de [© colaboradores do OpenStreetMap](https://www.openstreetmap.org/copyright) são mantidos em recorte separado sob ODbL 1.0. O registro por ponto informa o endereço da fonte, a data e as ressalvas de uso disponíveis. A ortofoto municipal Venda_Nova.tif, o SHP, os dados pessoais e os panoramas não acompanham este levantamento. O Street View foi consultado interativamente, sem importar imagens ou extrair geometrias. Ver [diretrizes do Google](https://about.google/brand-resource-center/products-and-services/geo-guidelines/).

O Editor não requer Python em execução. O preparo offline utilizou os componentes disponíveis de Python, PyProj, Shapely, PyShp, Node e o motor local. Nenhum pacote de fotogrametria ou de aprendizado foi necessário. Não houve treinamento com panoramas. Para atualizar, edite o arquivo de origem do corredor ou modelo individual, valide as fontes e regenere o inventário incorporado. A lista positiva de fachadas fica em marcos.js.

```powershell
python -X utf8 tools/urbano/validar_fontes.py
python -X utf8 tools/urbano/gerar.py $qgis
python -X utf8 tools/urbano/relatorio.py
python -X utf8 tools/urbano/corredores.py artifacts/urbano/camadas.json
node --test tests/visor/*.test.cjs tests/Pmvni.Imoveis.Testes/visor-geometria.cjs tests/liberacao/*.test.mjs
dotnet test tests/Pmvni.Imoveis.Testes/Pmvni.Imoveis.Testes.csproj -c Release -p:Platform=x64
python -X utf8 tools/urbano/capturar.py Prefeitura Sede Canteiro Lorenzo
```

A variável `$qgis` aponta para a pasta 2 - QGIS da estação. O arquivo local de ensaio `artifacts/urbano/camadas.json` é a saída de `DadosVisor.Gerar(BaseQgis.Carregar(pasta))`. O diagnóstico aceita ainda o JSON de origem do Overpass em `--osm`. As capturas usam Edge e Playwright locais. Não publique as camadas de ensaio nem capturas com inscrições. O leitor de SHP avisou sobre a orientação de anéis da feição 6354 e a tratou como exterior. A revisão topológica permanece pendente.
