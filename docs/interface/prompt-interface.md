# Prompt de manutenção da interface do Editor PMVNI

Use este texto ao implementar um ajuste visual. Substitua os três campos iniciais conforme o pedido.

Consulte também a [diretriz provisória de interface](diretriz-provisoria-ui.md) para escolher referências, localizar exemplos no código e definir como verificar o resultado.

> Ajuste solicitado — [o que deve mudar]

> Família e variante — [por exemplo, todos os ToggleSwitch ou apenas botões primários]

> Estado e referência — [por exemplo, pressionado, elemento 08 do manual]

Você está trabalhando no Editor de Relatórios PMVNI, em WinUI 3 e C#. Leia as instruções do projeto, este arquivo e o manual em `docs/interface/manual-elementos.md`. A referência é a coleção de 34 componentes do vídeo de Yash. Use-a para observar transições individuais, estados, tamanho aparente e hierarquia. Cada demonstração tem seu próprio cursor. O conjunto não representa uma tela do Editor.

1. **Preserve a estrutura.** Conserve trilho, ordem dos módulos, cabeçalhos, faixa de opções, abas, painéis, folha, dimensões úteis, atalhos, textos funcionais, comandos e fluxo de trabalho. Aplique o ajuste no alvo solicitado. Não redesenhe a janela, crie uma barra flutuante, substitua as abas ou adicione funções para imitar a composição do vídeo.
2. **Preserve a identidade.** Mantenha o fundo cinza, os acrílicos dos menus e janelas, os cantos arredondados e os títulos na cor de texto do tema, diretamente sobre o cartão. Use `PmvniTituloLivre` para os títulos. Nunca coloque pílulas ao redor de títulos de página, seção ou bloco. Reserve `PmvniPilulaVerde` e `PmvniTituloPilula` para identificadores e selos. Preserve os fundos opacos alternativos. No alto contraste prevalecem as cores do sistema. A paleta azul, os textos ingleses, as fotos e os atalhos de macOS pertencem à referência.
3. **Encontre a origem.** Inspecione `src/Pmvni.App/App.xaml` e siga `BasedOn` até `Interface/Motor.xaml`. Consulte `Estilos.xaml`, `Interface/Variantes.xaml`, `Recursos/IconesModulos.xaml`, `Interface/MotorInterface.cs` e `Controles/Movimento.cs`. Distinga interruptor (ToggleSwitch), botão de estado (ToggleButton) e alternador da faixa (AppBarToggleButton). Distingua botão comum, destaque, discreto, cartão e comando da faixa. Localize as instâncias criadas por C#, estilos explícitos, templates e atributos locais que possam mascarar o valor.
   Em Novo relatório, mantenha a área de soltura abaixo do título de cada categoria, em toda a largura, com a lista depois dela. Controle a altura mínima em PmvniAlturaSoltura e preserve a alternativa pelo botão Anexar arquivos.

4. **Altere a regra uma vez.** Se o valor pertence a várias famílias, declare uma medida ou pincel no motor e consuma a mesma chave em todas. Use a base da família para mudar todas as suas instâncias e uma variante nomeada para o que for específico dela. Uma página escolhe o estilo, organiza conteúdo e liga eventos. Evite estilos visuais repetidos, valores locais equivalentes e buscas recursivas na árvore visual. Preserve as chaves públicas e os nomes que o C# e os testes consultam.
   Para o raio de todas as ações, use `Interface/FormasDoMotor.cs` e a propriedade `RaioUnico`. Para uma única forma, altere `Interface/FormasDoMotor.xaml`. Confira as partes do Windows em `PartesDoMotor.cs` e o CSS de tela em `MotorInterface.cs`. Na faixa, mantenha a largura nativa do botão e o alinhamento do ícone. Não fixe a largura do comando que exibe rótulos.

5. **Movimente apenas o necessário.** Reuse `Movimento` e os tempos de `Ritmo`. Respeite `Permitido`, `TransparenciaPermitida`, a configuração do Windows, foco, cancelamento e alto contraste. Mova só o conteúdo visual. Preserve o tamanho, o local de clique e a legibilidade. Não sobreponha outra transição à nativa. Desative reprodução automática, pulsos contínuos e números fictícios. Sucesso só após confirmação, erro com motivo e ação de recuperação. Use o estado real da operação, inclusive quando o total for desconhecido.
6. **Respeite os limites de renderização.** Para controles dos visores internos, confira a ponte `MotorInterface.Html` e o CSS do recurso correspondente. Aparência de HTML próprio requer mapeamento explícito. Não modifique o conteúdo de sites externos, mensagens recebidas, desenhos, assinatura, papel, paginação, documentos gerados ou impressão para realizar um ajuste da interface.
7. **Comprove propagação.** Verifique ao menos duas superfícies que usam a família, uma instância criada em C# e uma variante que deve continuar distinta. Teste foco, teclado, ponteiro, desabilitado, seleção, erro, escala de 100% e 150%, janela estreita, claro, escuro, alto contraste e movimento reduzido quando aplicável. Rode os testes do motor e a rotina do projeto. Atualize o manual se a regra mudar. Relate o arquivo central alterado, as variantes atingidas, as exceções e o que foi efetivamente verificado. Não declare cobertura integral com base apenas na compilação.

## Prova de propagação

Compare três cópias isoladas do mesmo código. Registre as medidas normais. Na segunda, altere apenas `RaioUnico` para 2 DIP. Na terceira, altere apenas `PmvniOpacidadeControle` para 0,731. Recompile e reabra cada cópia. Compare todos os controles disponíveis e os estilos fora da tela. Separe os estados de ocultação e de junção de painéis, os controles sem par e as diferenças de geometria. Registre os valores reais e investigue desvios. A opacidade é multiplicativa quando os controles são aninhados. Use o marcador apenas para diagnóstico. A distribuição mantém `null` e `1`.

## Tipografia e movimento também são regras do motor

Para mudar fonte, peso, glifo, entrelinha ou tamanho, use `Interface/Tipografia.xaml` e o acesso tipado `Tipografia.cs`. Identifique a função do texto antes de escolher a chave. Título de página, seção, bloco, corpo, botão, menu, legenda e indicador têm papéis distintos. Preserve a família de ícones e o texto do documento. Confira rótulos longos, escala do Windows e o contraste dos atalhos. Use recuos de `Motor.xaml`. Para animações, ajuste `Ritmo` e confira pressão, soltura, cancelamento, realce de ponteiro, abertura, foco e movimento reduzido. Diferencie a duração observada no vídeo da escolhida para o aplicativo.

## Exemplo de pedido

“Deixe a resposta à pressão dos botões comuns mais curta, preservando menus e o tamanho dos controles.”

Comece em `Ritmo.Pressionar` e verifique todos os consumidores. Se o pedido valer só para o botão comum e o valor alcançar outras famílias, separe a duração por finalidade na base apropriada. Confira o rótulo, a âncora do menu e o foco durante a pressão. Evite editar cada tela.

## Evidências visuais

Mostre o estado real de cada família afetada no Editor. Abra o menu e o calendário, inclua as duas posições do interruptor, preencha a pesquisa, mostre as caixas de edição e a área de arquivos vazia e ativa. Preserve a diferença entre o vídeo, uma simulação e uma captura real. Mostre os controles em tamanho legível no celular. Para manter a estrutura, teste também a faixa em janela estreita. Não replique estilos de título em cada página.
