# Revisão dos cálculos e da IA de DWG e PDF

## Plano e critérios de aceitação

1. Reproduzir a falha com seleções em ordens diferentes, números vizinhos, rótulos parecidos e troca de desenho.
2. Separar os dados selecionados do entorno, das outras folhas e do histórico. Usar rótulos, unidades, coordenadas e medidas calibradas. Se houver mais de uma interpretação, indicar o dado a confirmar.
3. Executar o comando pronto ao clicar e exibir o resultado na lateral. Preservar o rascunho. Manter a edição, a gravação de parâmetros e o envio ao relatório sob confirmação do analista.
4. Conferir as fórmulas com resultados conhecidos e repetir os fluxos pela interface. Validar também cancelamento, dados incompletos e resposta tardia.

## O que conferir no DWG

- Inverter a seleção da cota total e das parciais, trocar a direção das linhas e selecionar por janela. O resultado deve acompanhar a geometria.
- Selecionar o contorno, o texto de área e o lote em ordens diferentes. Conferir também lotes côncavos, contornos sobrepostos e rótulos como “impermeável” e “não computável”.
- Conferir níveis, rampas, escadas, larguras, escalas e unidades. Uma medida sem limite de referência permite mostrar o valor. Ela não permite concluir que está conforme.
- Executar os 13 comandos antes e depois da seleção. Trocar de folha e editar o desenho durante a consulta. A resposta antiga não deve alterar o novo contexto.
- Conferir o reconhecimento, o quadro de áreas, a revisão e a prévia dos parâmetros da zona. Uma classificação corrigida pelo analista prevalece sobre uma resposta tardia.

## O que conferir no PDF

- Selecionar “Desnível 60 cm” e “Projeção horizontal 12 m” com outra cota no entorno. A calculadora de rampa deve indicar 5% e mostrar as origens. Uma segunda medida conflitante dentro do recorte exige revisão.
- Usar os 12 cálculos com vírgulas, unidades diferentes, números fora de faixa e denominadores nulos. A calculadora também aceita medições calibradas de distância, perímetro, diâmetro e lados de retângulo. As dimensões de um gabarito são simuladas.
- Abrir a calculadora antes de selecionar. Se faltarem dados, desenhar a seleção ou completar os campos na lateral. Em digitalizações sem texto, é possível pedir a leitura visual pelo botão “Ler com IA”.
- Manter um rascunho e escolher uma pergunta pronta, um favorito ou “Repetir”. Cada clique deve iniciar uma consulta com o modelo e o alcance escolhidos. A consulta deve ser cancelável. Os comandos que precisam de código, valor, anexo ou segunda seleção devem indicar essa dependência.
- Conferir “Somente seleção” sem região e depois com duas regiões. O primeiro caso deve interromper o envio. O segundo deve usar os recortes mascarados, sem incluir o entorno ou a conversa anterior.
- Desenhar a seleção rente às letras de uma cota. O texto deve ser lido. Cortar a cota ao meio com a borda deve deixá-la fora da leitura e mostrar o aviso para ampliar a região.
- Selecionar em página girada, em página com caixa de recorte deslocada e depois de usar Girar. O recorte e o texto devem corresponder ao trecho visível.
- Selecionar mais da metade de uma folha A0 ou A1. O resumo da resposta deve indicar o recorte reduzido.
- Trocar de página, de arquivo ou cancelar durante a captura. A resposta antiga não deve chegar à nova consulta.

## Como repetir

Use uma cópia de validação com dados separados. Os testes do navegador usam Edge e Playwright. O caso de PDF também requer PyMuPDF. Se o Playwright do Node estiver instalado fora da árvore do projeto, defina `PLAYWRIGHT_PATH` para a pasta do módulo e confira se os grupos de interface foram executados.

```powershell
node --test tests/cad/*.test.cjs
python -X utf8 tests/pdf/fluxo_selecao.py
dotnet test tests/cad/nativo -c Release -p:Platform=x64
dotnet test tests/Pmvni.Revisao.Testes -c Release -p:Platform=x64 --filter "FullyQualifiedName~PdfTestes|FullyQualifiedName~ModeloPranchaTestes|FullyQualifiedName~DicasComandosTestes"
.\tools\build-release.ps1 -SuiteCompleta -SemGitHub -SemLimpeza -PastaSaida "$env:TEMP\validacaoPranchas"
```

O autoteste do Editor usa o PDF.js e o WebView2 empacotados. A resposta do provedor é simulada nesse teste. Para avaliar o modelo configurado, use apenas dados fictícios e confira a resposta contra medidas conhecidas.
