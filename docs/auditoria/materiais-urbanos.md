# Materiais e mobiliário do visor 3D

Auditoria de 12 de dezembro de 2026. A cena usa Three.js r128, WebGL e coordenadas métricas locais. Os testes deste registro usaram o WebGL do Edge e a base do próprio Editor. A conferência visual de uma rua não atesta a fidelidade construtiva das demais.

## Causas e correções

| Componente | Achado | Mudança aplicada |
| --- | --- | --- |
| Terreno | Uma falha de leitura do WebP interrompia toda a cena. O raster de 4.096 × 4.443 pixels exige cuidado com mipmaps no WebGL 1. | Aviso e relevo neutro se a imagem falhar. Bordas fixas e filtro linear em imagens incompatíveis com mipmaps no WebGL 1. No WebGL 2, mipmaps e anisotropia limitada à GPU. |
| Coberturas | A textura era projetada em planta, mesmo nas águas inclinadas. A ordem dos vértices podia inverter normais. | Desdobramento pela direção e inclinação do perfil. Faces voltadas para cima e material PBR neutro no modo ilustrativo. A cor areia continua indicando vínculo incerto. |
| Fachadas ilustrativas | A interpolação entre o terreno e o telhado inclinava as esquadrias e esticava os pavimentos. Vidro e balcão tinham a mesma cor. | Referência vertical comum, supressão de janelas no embasamento e na empena, vidro diferenciado e orientação de luz corrigida também nos pátios. |
| Sacadas e sombras | Sobreposição de montantes e corrimão. Sombras de contato podiam competir no buffer de profundidade. | Montantes terminam sob a barra. Sombras com deslocamento de profundidade e escrita de profundidade desativada. |
| Pisos | As juntas mudavam de tamanho conforme o zoom. Havia atribuição de pedra pelo nome de duas avenidas e ausência de diferenciação dos códigos locais. | Módulos fixos em metros com redução progressiva de contraste. O código SQLink do trecho tem precedência sobre o acabamento legado. |
| Vegetação | A escala não uniforme das copas distorcia a normal. A luz vinha de direção diferente da aplicada aos prédios. | Inversa transposta da transformação das instâncias. Direção luminosa comum, textura de vegetação em canteiros e planos verticais das sebes. |
| Recursos da GPU | Após perda e restauração simuladas do contexto, o r128 tentava destruir buffers do contexto anterior. | Descarte dos recursos da GPU na perda e repintura sob demanda na recuperação, preservando dados locais. Liberação definitiva de mapas e materiais compartilhados ao fechar. |

Não foram encontrados arquivos de imagem externos obrigatórios ausentes no caminho testado. A cena usa WebP embutido, texturas geradas na memória, cores por vértice e shaders próprios. O terreno e os símbolos não exigem download. A verificação de uma imagem corrompida foi deliberada e restrita ao teste.

## Biblioteca e uso

A função `criarMateriaisUrbanos` fica em `src/Pmvni.Imoveis/Visor/cena3d.html`. Os padrões são procedurais próprios do Editor. As imagens não derivam de fotografias de terceiros. O catálogo fornece `asfalto`, `concreto`, `intertravado`, `paralelepipedo`, `pisoVermelho`, `calcada`, `ceramica`, `telhaMetalica`, `fibrocimento`, `vidro`, `alvenaria`, `pintura`, `madeira`, `pedra`, `metal`, `vegetacao`, `solo` e `cobertura` neutra. Todos são acabamentos ilustrativos até haver identificação por ativo.

- `materiaisUrbanos.obter(tipo, corOpcional)` fornece um material compartilhado. Para variar propriedades por objeto, clone o material. Os mapas de cor, normais tangentes e rugosidade de 128 × 128 são criados por tipo sob demanda. Uma nova cor reutiliza os mapas. Cada trio ocupa aproximadamente 256 KiB de texels RGBA8 incluindo mipmaps.
- `materiaisUrbanos.mapear(geometria)` produz UV em metros em malhas trianguladas sem índice, com uma base ortonormal por face. Converta com `toNonIndexed()` antes de separar as projeções de um vértice compartilhado. Nas coberturas da base, o mapeamento orientado pela fachada ou pelo perfil mantém a continuidade.
- O shader viário continua agrupando pistas, marcações e passeios. A malha de marcos conserva as cores individuais fornecidas na base e a seleção. A biblioteca disponibiliza acabamento PBR quando identificado. Não foi inferido um material construtivo específico para cada prédio do município.

## Fontes e limites da interpretação

O levantamento local utiliza o diretório `SQLink PMU` da base municipal QGIS em EPSG 31984. O código lê as geometrias e os campos do cadastro ativo. As tabelas consultadas foram `Infraestrutura viaria.csv`, `Calcadas.csv`, `Sinalizacao.csv` e `Pontos de onibus.csv`. Os registros de origem permanecem na base municipal. Esta auditoria não atribui licença pública a esses arquivos.

| Campo | Códigos do cadastro usados no desenho |
| --- | --- |
| `tipo_pav` | 1 asfalto, 2 bloco sextavado, 5 intertravado |
| `pav_calcad` | 1 concreto, 2 bloco de concreto, 3 pedra natural, 4 revestimento, 5 sem pavimento |
| `tipo_sinal` | Somente 2 vertical |
| `abrigo` | Somente a indicação afirmativa gera cobertura e banco |

A projeção dos extremos usa o eixo compatível a menos de 3 m e a orientação do segmento. O eixo não informa o lado da calçada. As duas margens reproduzem a largura média. O tamanho dos blocos, a tinta, o padrão de juntas e as marcações preexistentes são ilustrativos. Os trechos sem correspondência mantêm a convenção visual anterior. A BR-262 com plataforma própria e suas alças continuam com o tratamento específico daquela malha.

O arquivo `mobiliario.js` cria instâncias por conjunto de peças e um único atlas local de sinais. Os desenhos são simplificações próprias dos símbolos identificados pelo cadastro. A conferência dos sinais de regulamentação, entre eles R-1, R-2 e R-3, usou o [Manual Brasileiro de Sinalização de Trânsito, volume I, do Contran](https://www.gov.br/dnit/pt-br/rodovias/operacoes-rodoviarias/faixa-de-dominio/regulamentacao-atual/manual-de-sinalizacao-vertical-de-regulamentacao-contran/%40%40download/file#page=36). A posição da haste ou referência do abrigo vem da coordenada do ponto. A orientação é estimada pelo eixo mais próximo em 24 m. Dimensões, altura livre, aparência, banco e implantação dos apoios são estimativas. Na ausência de pictograma específico, o painel exibe o código de cadastro. Nenhum ciclo de semáforo é simulado. O resultado não serve como instrução de trânsito.

No recorte de teste com os eixos de `municipio3d.json`, 957 registros verticais incluíam um sem geometria. Outros três não tinham eixo compatível no raio adotado. Foram preparados 953 painéis em 951 suportes, pois duas posições tinham pares de sinais diferentes. Os 19 pontos de ônibus tinham 11 abrigos e 18 placas S-14 coincidentes. O ponto sem placa tinha abrigo. Os objetos são descartados por distância e pelo volume visível da câmera, em até cinco lotes de instâncias. Os resultados podem mudar com os logradouros ativos no Editor.

Os 106 registros horizontais ficaram fora desta modelagem. O CSV atribui a H-23 o significado de retorno, enquanto o GeoJSON identifica faixas de pedestres nesse código. Também há divergências em H-17 e H-18. O registro de tipo 6 ficou fora do conjunto vertical.

## Verificação

Executados com Node e a versão do Three.js distribuída no Editor.

```powershell
node --test tests/visor/*.test.cjs tests/Pmvni.Imoveis.Testes/visor-geometria.cjs
```

Passaram 53 testes no conjunto disponível no momento desta auditoria, incluindo os oito de materiais e três de mobiliário. Foram verificadas consistência de canais entre aberturas, escala das águas, posição das janelas, orientação de normais, descarte, códigos SQLink, transição de 3 m, registros coincidentes, bases de apoio, frustum e ativação das instâncias.

No Edge em modo de teste, com Intel Iris Xe via ANGLE Direct3D 11 e janela de 1.050 × 690, o ensaio isolado de materiais abriu a base embutida em 9,3 a 11,4 s até observar o primeiro quadro. A vista geral teve 5.916.826 triângulos e 20 chamadas. A aproximação ao estádio teve 503.493 triângulos e 46 chamadas. No último ensaio isolado, o heap JavaScript informado na vista geral foi de aproximadamente 587 MB. Essa leitura não mede a VRAM. O contador do renderizador registrou oito texturas e chegou a zero texturas e zero geometrias após fechar. A restauração do contexto completou com erro WebGL zero. O ensaio com WebP inválido manteve o relevo e exibiu o aviso.

Uma cena sintética separada permitiu inspecionar as transições de materiais e outra exibiu sinalização com parada de ônibus, banco, cobertura, PARE, lombada e velocidade. Os testes sintéticos não validam a posição de cada peça em campo.

Um ensaio complementar no Edge injetou em memória 975 pontos e 1.762 linhas da base SQLink real sobre os eixos embutidos, com marcos e espaços. O renderizador registrou 6.143.801 triângulos em 28 chamadas na vista geral e 597.726 em 67 chamadas no estádio. O heap JavaScript informado foi de aproximadamente 745 MB na vista geral. A recuperação do contexto e o descarte também passaram. Esses ensaios não medem o consumo total do processo WinUI nem o custo de abertura do QGIS.
