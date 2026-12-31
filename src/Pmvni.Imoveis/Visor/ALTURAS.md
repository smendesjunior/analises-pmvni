# Alturas estimadas no visualizador 3D

O arquivo `alturas.json` contém estimativas auxiliares em metros, com uma casa decimal para renderização. Essa resolução numérica não representa precisão de levantamento. O visualizador preserva o contorno cadastral. Edificações alteradas, recentes, encobertas ou sobrepostas podem não corresponder ao levantamento de origem. Não use estes valores para decidir sobre gabarito, licenciamento, número de pavimentos, afastamento ou conformidade de um projeto.

## Atribuição

Xiao Xiang Zhu, Sining Chen, Fahong Zhang, Yilei Shi e Yuanyuan Wang, [GlobalBuildingAtlas](https://doi.org/10.14459/2025mp1782307), Technical University of Munich, 2025. A camada de alturas e os modelos LoD1 são oferecidos sob [CC BY-NC 4.0](https://creativecommons.org/licenses/by-nc/4.0/). Consulte o [aviso de licença da fonte](https://github.com/zhu-xlab/GlobalBuildingAtlas#license-notice). A tabela derivada de estimativas de altura fica sob CC BY-NC 4.0. A atribuição se refere aos dados. Os autores originais não validaram esta adaptação.

Foi usada a conversão Parquet de Mark Litwintschik via [Source Cooperative](https://source.coop/tge-labs/globalbuildingatlas-lod1). O recorte e a associação espacial foram feitos localmente pelo projeto PMVNI. Nenhuma identificação de proprietário, inscrição municipal ou geometria cadastral foi enviada ao provedor.

## Reprodução

Em um diretório temporário, instale DuckDB para Python com a extensão httpfs e faça o recorte por caixa envolvente. As coordenadas estão em longitude e latitude.

```sql
LOAD httpfs;
COPY (
  SELECT height, var, source, hex(ST_AsWKB(geometry)) AS shape
  FROM read_parquet('https://s3.us-west-2.amazonaws.com/us-west-2.opendata.source.coop/tge-labs/globalbuildingatlas-lod1/w045_s20_w040_s25.parquet')
  WHERE bbox.xmin >= -41.24 AND bbox.xmax <= -41.025
    AND bbox.ymin >= -20.48 AND bbox.ymax <= -20.26
    AND height BETWEEN 2.5 AND 100
) TO 'vni.csv' (HEADER);
```

Depois, na raiz do projeto, com pyproj, Shapely 2.1 ou superior e pyshp instalados, execute o comando com os caminhos locais corretos.

```text
python tools/estimar_alturas.py CAMINHO/edificacao.shp CAMINHO/vni.csv src/Pmvni.Imoveis/Visor/alturas.json
```

O script transforma o recorte em SIRGAS 2000 / UTM zona 24S (EPSG 31984). Aplica um filtro conservador sobre o campo var, exige interseção sobre união de pelo menos 50% e cobertura de pelo menos 60% de ambos os contornos. Descarta segundo candidato competitivo, caixas duplicadas e polígonos externos atribuídos a mais de um bloco. A chave é a caixa envolvente local em decímetros inteiros. O filtro é uma heurística de visualização. Alterações em qualquer das bases exigem repetir a associação.

Nas novas gerações, cada registro guarda `altura` e `contorno`. O campo `contorno` identifica os vértices externos e os pátios em decímetros UTM por FNV-1a de 64 bits. Uma mudança detectável nessa resolução invalida a associação. O arquivo antigo contém apenas alturas numéricas. A cena mantém esses valores como estimativas visuais sem confirmação de contorno e sinaliza essa condição na seleção. Para atualizar a associação, gere a tabela novamente com as duas bases.
