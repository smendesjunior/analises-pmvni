# Auditoria dos visores QGIS e dos mapas de relatório

**Editor de Relatórios PMVNI · 12 de dezembro de 2026 · Venda Nova do Imigrante, ES**

A varredura percorreu os **17.695 registros cadastrais**, as **8.298 edificações** e os **6.297 lotes com geometria utilizável**. Para cada lote, gerou a ficha e o mapa SVG, verificou o índice de origem, a zona quando única, a sinalização hídrica e o posicionamento dos textos. O verificador encontrou quatro mapas com colisão de textos na primeira rodada e nenhum após os ajustes. A verificação usa as caixas de texto do SVG com os nomes de proprietários desligados.

**Prioridade para a integração** · Preservar os bloqueios de emissão quando o cadastro da edificação aponta outro lote. Manter visíveis as limitações da hidrografia, do zoneamento e das faixas viárias. As bases originais foram lidas sem alterações.

## Base geográfica

A comparação por SHA-256 de 88 arquivos entre a pasta configurada na rede e a cópia do kit encontrou conteúdo idêntico. Foram conferidos os componentes dos 14 conjuntos vetoriais, uma tabela auxiliar, dois projetos QGZ, o cadastro SQLite e 14 arquivos GeoJSON. Os projetos `Mapa PDM.qgz` e `AUC_APP.qgz` referenciam respectivamente oito e quatro camadas vetoriais. Os campos e as referências espaciais dessas camadas são compatíveis com a leitura do Editor. O cruzamento métrico usa SIRGAS 2000 / UTM 24S.

| Grupo | Camadas e feições utilizadas |
|---|---|
| Ordenamento | Zoneamento 185, AUC 7, perímetro urbano 10, bairros 43, limite municipal 1 |
| Cadastro | Lotes 6.297, edificações 8.298, numeração predial 2.387 |
| Parcelamento | Loteamentos 45, quadras 255, números de lote 2.825 |
| Hidrografia | Eixos municipais 265, cursos AGERH 777 |
| Sistema viário | Logradouros 457, faixa estimada da BR-262 1 |
| Mobilidade | Vias 881, calçadas 881, placas 1.063, ônibus 19, ciclistas 16, logística 7 |

O JSON tem **24.720 feições em 21 camadas**. São 14 camadas cartográficas de origem, uma faixa derivada do eixo municipal e seis de mobilidade. O painel também controla elementos como rótulos e faixas. A camada estadual de domínio do DER, a 15ª fonte cartográfica prevista, estava ausente. O visor e o relatório informam indisponibilidade. Uma base sintética com a camada presente verificou o cruzamento e a legenda.

- **75 registros sem geometria** abrangem 45 lotes, 18 edificações, sete trechos de hidrografia, quatro de vias e um ponto de numeração predial. O código mantém a correspondência com o registro SHP mesmo quando os descarta do desenho.
- **40 polígonos inválidos** foram corrigidos em memória. A validação topológica após o reparo não encontrou polígonos inválidos. A correção da fonte exige revisão cartográfica.
- **5 quadras e 12 vias** não trazem o respectivo nome no campo esperado. Dos 2.825 números de lote, 2.821 identificam um único polígono. Os quatro restantes ficam sem associação automática.
- O leitor confere o alinhamento entre geometria e atributos, registros excluídos, codificação dos campos e sistema de coordenadas. Uma fonte incompatível gera aviso e fica fora do cruzamento.

## Vínculos e divergências cadastrais

A base contém 16.121 registros ativos, 1.134 baixados, 439 inativos e um paralisado. A contagem de vínculo considera todos os estados. A normalização encontrou **14 chaves repetidas**. Em 13 delas havia apenas um registro ativo e em uma não havia nenhum. A seleção automática de cadastro exige um único ativo.

| Vínculo encontrado pelo motor | Registros |
|---|---:|
| Inscrição confirmada no lote | 5.910 |
| Mesmo terreno, unidade diferente | 10.761 |
| Inscrição anterior | 37 |
| Pela edificação | 21 |
| Ambíguo | 233 |
| Sem lote | 733 |
| **Total** | **17.695** |

- Entre os registros **ativos**, 220 têm vínculo ambíguo e 145 ficaram sem lote. Priorizar esses 365 casos evita misturar as pendências atuais com a revisão histórica.
- **5.164 edificações** cabem integralmente em um lote sem interseção de área com outro. As outras 3.134 exigem seleção explícita do terreno para gerar relatório por lote. Tocar a divisa por si só não implica ocupação do vizinho.
- **142 edificações** apresentam chave de terreno diferente da chave do lote espacial. Renumerações e inscrições anteriores podem explicar parte das diferenças. Em **27 casos** o vínculo cadastral aponta para outro lote. O botão de relatório pela edificação fica bloqueado nesses conflitos e a ficha orienta a conferir o terreno.
- O seletor salva o identificador SHP e a assinatura da geometria. Ao reabrir, verifica também a inscrição. Indicações antigas dependem de uma correspondência única. A região desenhada com autointerseção volta para revisão, sem descarte silencioso de um trecho.

## Triagem territorial

As contagens se sobrepõem. Incluem diferenças pequenas entre limites vetoriais e servem para localizar situações que pedem conferência técnica.

| Sinal nos lotes | Lotes | Critério |
|---|---:|---|
| Zona a conferir | 1.028 | Sem uma única sigla cobrindo o lote por inteiro |
| Mais de uma zona | 918 | Interseção com área positiva em siglas diferentes |
| Sobreposição entre zonas | 145 | Porção do mesmo lote coberta por mais de uma sigla |
| Cobertura parcial por AUC | 583 | A união dos polígonos da camada cobre parte do lote |
| Perímetro urbano parcial | 159 | Limite urbano atravessa o lote |
| Faixa hídrica estimada sobre o lote | 972 | Distância ao eixo menor que a menor largura indicada em trecho não canalizado |
| Largura ou margem a conferir | 94 | Valor indisponível, contato com limite ou distância na faixa de incerteza |
| Canalização a conferir | 171 | Trecho canalizado com sobreposição estimada ou faixa incerta |
| Área verde ou preservação | 22 | Indicação textual em quadra ou número de lote |
| BR-262 a menos de 40 m | 279 | Referência gráfica parametrizada a partir do eixo municipal |

### Como interpretar os alertas

O cruzamento usa a geometria completa do lote, considera furos e reúne trechos da mesma zona. Uma faixa estreita de outra zona continua visível para revisão. A [Prefeitura publica o material do PDM](https://www.vendanova.es.gov.br/secretaria.php?id=6). O anexo cartográfico oficial não pôde ser confrontado integralmente com os polígonos locais. A correspondência nos projetos QGIS, por si só, não atesta a vigência jurídica de cada recorte.

Na hidrografia, a distância é calculada até o eixo antes de arredondar. A consulta cobre 250 m e se amplia quando uma faixa maior informada pode alcançar o lote, até 500 m. Esses valores delimitam a pesquisa do programa. Os códigos 1530 e 3015 representam duas larguras, de 15 e 30 m. Dos 58 registros desses códigos, 56 têm geometria utilizável. Sem orientação segura da margem, o desenho mostra a maior largura dos dois lados e o texto identifica a incerteza. A camada AGERH auxilia na aproximação do nome. Os 33 trechos canalizados recebem traço diferenciado.

A [Lei municipal nº 1.695/2025](https://camaravni.camarasempapel.com.br/Arquivo/Documents/legislacao/image/L16952025.pdf), que alterou a [Lei nº 1.468/2022](https://camaravni.camarasempapel.com.br/Arquivo/Documents/legislacao/image/L14682022.pdf), indica a borda da calha para a medição e trata separadamente as canalizações abrangidas pelo diagnóstico municipal. A regra de 5 m por lado a partir do eixo depende do enquadramento previsto no art. 5º. O atributo de canalização é insuficiente para aplicá-la automaticamente. A avaliação deve considerar o diagnóstico, a inundação e o enquadramento no [Código Florestal, art. 4º](https://www.planalto.gov.br/ccivil_03/_ato2011-2014/2012/lei/l12651.htm). O material consultado não oferece cobertura suficiente para excluir nascentes, risco de inundação, declividade ou outras restrições ambientais.

Na BR-262, os 40 m correspondem à referência estimada usada pelo Editor. O [DNIT orienta a consultar a documentação da faixa de domínio do trecho](https://www.gov.br/dnit/pt-br/rodovias/operacoes-rodoviarias/faixa-de-dominio). A faixa não edificável exige avaliação própria conforme a [Lei nº 6.766/1979](https://www.planalto.gov.br/ccivil_03/leis/l6766.htm) e a legislação aplicável. O sistema não soma um recuo genérico a essa estimativa.

## Alterações de interface, navegação e desempenho

**Mapa 2D** · O painel nativo permite filtrar camadas por nome e sinônimo. A lista se adapta à largura disponível. A ordem de desenho, a seleção e os rótulos consideram a visibilidade das camadas. A inscrição de uma edificação sem lote único deixa de ocultar o rótulo de outro prédio isolado com a mesma inscrição. A revisão da região mantém o desenho, com Backspace para desfazer, Enter para confirmar e Esc para cancelar.

**Vista 3D** · A alternância conserva o centro do mapa. Há atalhos de navegação, enquadramento municipal, legenda e aviso de aproximação. O clique em telhado identifica o bloco. A indicação de um lote depende da correspondência espacial. Alturas são vinculadas pelo contorno, com proteção contra identificadores reutilizados. As restrições legais devem ser consultadas na ficha, no 2D e no relatório.

Na cena foram confrontados os 8.298 blocos atuais e seis elementos visuais adicionais. Dos 8.304 elementos, 6.701 têm altura disponível, incluindo 281 complementados pelo Atlas, e 1.603 ficam sem altura. Há nove identificadores repetidos. O traçado municipal da BR-262 tem cerca de 18,32 km e 1.271 vértices. O perfil anterior correspondia a cerca de 16,00 km e 294 vértices. A cena desconsidera o perfil incompatível e sinaliza a aproximação do relevo.

**Relatórios** · A ficha, o mapa e a demarcação usam o mesmo cálculo territorial. O relatório distingue canal e curso aberto, lista as ressalvas das fontes, conserva a análise territorial quando falta a captura e impede que uma solicitação cancelada substitua o resultado mais recente. O desenho adapta a quebra de títulos e procura posições alternativas para as cotas.

**Desempenho** · O visor reaproveita índices espaciais e o vínculo do prédio. Evita calcular bairros aproximados quando existe cobertura oficial e redesenhar a base a cada movimento de medição ou demarcação. Na última execução local, a preparação do JSON de 4.117.938 bytes levou cerca de 4,1 s. Essa medição depende da máquina e da carga concorrente. Não representa o tempo de abertura do aplicativo.

## Próximas melhorias propostas

1. **Qualidade dos dados** · Priorizar os 27 conflitos explícitos de edificação, os 365 registros ativos sem solução única e os quatro números de lote sem vínculo único. Gerar uma lista de revisão restrita ao ambiente municipal e preservar o histórico de renumerações.
2. **Fontes oficiais** · Integrar polígonos atualizados do DER, as plantas por trecho do DNIT e as camadas do diagnóstico socioambiental. Exibir órgão, versão, data e cobertura de cada camada em um painel de fontes. Conferir os 145 recortes sobrepostos antes de aplicar qualquer tolerância automática.
3. **Navegação** · Oferecer conjuntos salvos de camadas para cadastro, restrições ambientais e mobilidade. Preservar seleção, extensão e ordem ao trocar de conjunto, com restauração do padrão. Manter o mesmo vocabulário e os mesmos atalhos nas duas vistas.
4. **3D** · Renovar o perfil da rodovia e as alturas com a mesma versão das projeções. Vínculos incertos devem continuar visíveis no painel de qualidade.

## Verificação e repetição

- **244 testes de Imóveis** passaram em Release, incluindo a varredura integral com base local. Também passaram **50 testes selecionados de revisão** e **14 testes de integração de mapas na entrega**. Foram cobertos, entre outros, o alinhamento SHP/DBF, o sistema de coordenadas, a seleção gravada, a alteração da geometria, a demarcação, os mapas e o HTML do relatório.
- A compilação do Editor em Release x64 com as alterações compartilhadas terminou sem erros ou avisos.
- **26 testes JavaScript** passaram. O Edge foi exercitado em tema claro e escuro, zoom de 125% e duas larguras no 2D, com seleção, busca, medição, desenho e revisão. No 3D, o ensaio usou WebGL por software e verificou a abertura, a seleção de edifício e lote, a câmera e a volta ao 2D.
- A cobertura integral se refere aos registros, feições válidas e mapas gerados na configuração descrita. As interações foram verificadas por cenários com a ponte do WebView simulada. A falha de satélite também foi simulada. Ficaram fora a consulta on-line ao GPI/BCI, a validação dos pixels de ortofotos e satélite, a inspeção visual de todos os PDFs e a verificação em campo. A instalação e a publicação pertencem à integração final.

Para repetir na raiz do Editor em PowerShell, defina `PMVNI_QGIS_TESTE` com a pasta municipal que contém as camadas e execute em uma sessão de testes. A saída da varredura contém apenas totais e classes de erro.

```powershell
$env:PMVNI_AUDITORIA_VISOR = Join-Path $env:TEMP 'auditoria-visor-pmvni.json'
dotnet test tests/Pmvni.Imoveis.Testes/Pmvni.Imoveis.Testes.csproj -c Release -p:Platform=x64
dotnet test tests/Pmvni.Revisao.Testes/Pmvni.Revisao.Testes.csproj -p:Platform=x64 --filter "FullyQualifiedName~TerrenoNoMapa|FullyQualifiedName~MapaDaJanela|FullyQualifiedName~MapaDoRelatorio|FullyQualifiedName~AjustesVisor"
dotnet test tests/Pmvni.Agentes.Testes/Pmvni.Agentes.Testes.csproj -p:Platform=x64 --filter "FullyQualifiedName~EdificacoesDoMapaTestes|FullyQualifiedName~LocalizacaoTestes|FullyQualifiedName~MapaDaEntregaTestes|FullyQualifiedName~ObservacoesDoMapaTestes"
node --test tests/visor/mapa2d.test.cjs tests/Pmvni.Imoveis.Testes/visor-geometria.cjs tests/visor/cobertura3d.test.cjs tests/visor/relevo-viario.test.cjs tests/visor/integracao3d.test.cjs
```
