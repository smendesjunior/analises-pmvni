# Diretriz provisória de interface do Editor de Relatórios PMVNI

**Uso interno · 30/12/2026 · referência de código 10.0.1**

Use esta diretriz nos próximos ajustes de interface do Editor, até nova orientação. Ela complementa `docs/interface/prompt-interface.md` e `docs/interface/manual-elementos.md`. Aplique apenas o que ajuda a tarefa solicitada e preserve o funcionamento dos relatórios.

## Como conferir o resultado

Use o esboço aprovado do Monitor como referência de composição. Compare a mesma tarefa em execução, com conteúdo e nos dois temas. Confira os painéis de navegação, a hierarquia de títulos, as pílulas, os indicadores e a resposta a clique e teclado. Preserve os ícones coloridos originais. Descarte molduras repetidas e ornamentos que não descrevem uma ação ou um dado. A conferência abrange todos os módulos e separa as barras nativas das páginas externas.

## Acabamento aprovado

A referência principal é Arc UI integrada ao WinUI 3. Preserve trilho, faixa, pílulas, tarefas e atalhos. Use base cinza sólida e título integrado. Reserve o verde para ações primárias, navegação ativa, identidade e indicadores. Aponte menus e selecione linhas com cinza neutro. As cores de aviso, erro e etiquetas continuam semânticas.

A aparência de todas as páginas e janelas parte de `Interface/AparenciaDoMotor.cs`. O padrão de 100% é o máximo da transparência da tinta. O desfoque de 10 px vale na amostra do compositor e no CSS dos visores internos. A difusão dos materiais do Windows depende do sistema. Respeite os modos de alto contraste, efeitos reduzidos e a escolha de desligar as animações. Mantenha papel e exportação independentes da interface.

No monitor, use `AnelDoMonitor` e `AnelDeProgresso` para progresso e ampliação. O número vem da tarefa. Para esperas pequenas, use o ProgressRing do motor com `ArcoDoMotor`. Conserve as barras com unidade, histórico ou previsão, além dos gráficos comparativos. O cenário de captura `aparencia` confere o perfil e as duas escalas do anel em temas claro e escuro.

## Antes de desenhar

1. **Defina a tarefa em uma frase.** Por exemplo, “localizar um processo com pendência e abrir a linha certa sem perder os filtros”. Identifique o que precisa estar visível para essa decisão. Na revisão, a folha tem prioridade. No Acompanhamento, são as linhas comparáveis. No monitor, são a etapa atual e a próxima ação possível.
2. **Compare com a tela atual.** Para uma mudança de composição, reúna uma captura com dados fictícios e uma ou duas referências pertinentes abaixo. Anote o comportamento a aproveitar e o que deve permanecer igual. Para um ajuste pontual, basta identificar o controle, o estado e a evidência do problema.
3. **Comece pelo menor ajuste eficaz.** Teste primeiro ordem de leitura, alinhamento, contraste, texto e espaço entre grupos. Mantenha trilho, faixa, abas, atalhos, largura útil da folha e posição dos comandos, salvo pedido específico. Cada cartão, gráfico ou selo deve ajudar a escolher, comparar ou agir.

## Como aplicar as sete referências

| Referência pública | Decisão para o Editor | Como conferir |
| --- | --- | --- |
| [affectUI · acompanhamento de tarefas](https://www.affectui.com/guides/agent-ui-react) | No monitor, separe atividade, decisão pendente e resultado. Deixe os detalhes disponíveis sob demanda. | Com a sessão em espera, é possível identificar o motivo sem abrir um registro técnico. |
| [Grainient · texturas](https://grainient.supply/noisy-grainy) | Estude contraste e profundidade. Use a difusão dos materiais do Editor, com alternativa sólida. Mantenha papel, tabelas e campos livres de texturas e gradientes animados. | Desligue transparência e confira se os grupos continuam identificáveis. |
| [Bencho · filtros](https://bencho.dev/blocks/filter-chips) | Reserve espaço para a marca de seleção. Mantenha o nome e a contagem legíveis durante a troca de estado. | Alterne o mesmo filtro duas vezes. Os controles vizinhos permanecem no lugar quando o conteúdo não muda. |
| [HorizonX · NexusFlow](https://horizonx.so/explore/nexusflow-dashboard) | Diferencie identificação, atividade e histórico. Use a ordem desses grupos para comparar a hierarquia entre painéis. | O processo selecionado e sua situação continuam reconhecíveis com os detalhes recolhidos. |
| [Transitions · menu](https://transitions.dev/transitions/menu-dropdown/) | Preserve a relação entre comando e menu. Reutilize a abertura nativa e o efeito do motor. Evite uma segunda animação. | Abra, pressione Esc e reabra de imediato. Confira foco, posição, clique e legibilidade do submenu. |
| [Arc UI · anexos](https://uiarc.dev/components/file-dropzone), [edição](https://uiarc.dev/components/inline-edit) e [calendário](https://uiarc.dev/components/calendar) | Ofereça alternativa ao arraste, diferencie edição de confirmação e preserve a navegação por teclado. Siga os atalhos e o formato de data do Editor. | Anexe pelo teclado. Cancele uma edição curta. Confira o foco e a distinção entre hoje, data selecionada e dia indisponível. |
| [BoardUI · tabelas e painéis](https://www.boardui.com/) | Aproxime busca, ordenação e filtros da tabela. Alinhe os valores comparáveis. Diferencie situação, data e ação por posição e texto. | Procure um requerente de nome longo. Distinga lista inicialmente vazia, filtro sem resultado e falha de leitura. |

Consulte exemplos públicos como referência de comportamento. Mantenha WinUI 3 e C# no aplicativo. Não instale bibliotecas, instruções de terceiros ou serviços externos por causa desta lista. Confira a licença antes de incorporar código ou ativos. Use dados fictícios e mantenha documentos, capturas internas e dados de processos fora dos serviços de referência.

## Onde implementar

Os caminhos desta seção partem de `src/Pmvni.App`. Confira a versão em uso antes de editar. Se um exemplo antigo divergir do código, identifique o comportamento coberto pelos testes e explicite qualquer mudança intencional.

**Recursos comuns.** Em `App.xaml`, localize o dicionário e siga `BasedOn`. Use `Interface/Motor.xaml` para bases e medidas, `Interface/BotoesDoMotor.xaml` para modelos de botão, `Estilos.xaml` e `Interface/Variantes.xaml` para especializações. Consulte `Interface/Tipografia.xaml` e `Interface/FormasDoMotor.xaml` para texto e forma. Preserve títulos verdes livres com `PmvniTituloLivre`, pílulas de identificação e cores do sistema em alto contraste. Confirme também as instâncias montadas em C#.

### Acompanhamento · filtro que continua acessível com zero resultados

Em `MainWindow.Acompanhamento.cs`, o cartão de situação é um `ToggleButton`. O conjunto `filtroStatus` determina a seleção. A regra abaixo resume a montagem existente e mostra por que o filtro ativo deve continuar disponível mesmo quando a contagem chega a zero.

```csharp
// Recorte didático do laço de situações. O conteúdo é montado pela tela.
var ativo = filtroStatus.Contains(Planilha.Normal(valor));
if (n == 0 && !ativo) continue;

var botao = new ToggleButton
{
    Style = (Style)Application.Current.Resources["PmvniCartaoStatus"],
    Content = conteudo,
    IsChecked = ativo
};
AutomationProperties.SetName(botao, $"{valor}: {n} processos");
```

Preserve o tratamento de clique existente. Ele atualiza o conjunto, recompõe o resumo e os filtros e preenche a lista. Confira `PmvniCartaoStatus` em `Estilos.xaml` e sua base `PmvniBaseToggleButton`. Ao recriar os cartões, verifique se o teclado continua no filtro correspondente. Se uma combinação não encontrar linhas, o usuário deve conseguir desfazê-la ali mesmo.

### Novo relatório · progresso e anexos

- Em `Paginas/PaginaNovoRelatorio.xaml.cs`, confira `BarraResumoEtapas`, `TextoPercentual` e `RotuloEstimado`. Mantenha o cálculo do provedor e do Editor. Sem percentual durante a execução, use o estado indeterminado. Identifique estimativas. Reserve 100% para a conclusão confirmada das etapas. A demonstração automática da web não representa o andamento de um processo.
- Em `Controles/LinhaCategoriaAnexos.xaml` e `Controles/LinhaCategoriaAnexos.xaml.cs`, preserve **Anexar arquivos**, o nome acessível da categoria e a lista abaixo da área de soltura. `RealcarDestino` indica que o destino aceita o arraste. Só atualize a quantidade com a lista resultante. Ao sair ou cancelar, remova o realce. Em falha, indique o arquivo, o motivo conhecido e como corrigir, mantendo os demais itens.

### Menus e edição · resposta sem deslocar o alvo

Use o ritmo de entrada e saída de `Controles/Movimento.cs` e `Interface/MotorInterface.cs`. Cada gesto tem uma resposta. O botão mantém sua área clicável e a pressão do controle externo evita uma segunda mola no ícone. Respeite `Movimento.Permitido` e preserve o estado final imediato quando as animações estiverem desligadas.

Nos visores próprios, confira `MotorInterface.Html` e o recurso da tela. Em `Recursos/despacho.html`, observe como `sairDoMenu` devolve o foco sem rolar a folha. Preserve a posição do cursor, os atalhos e a diferença entre editar, validar e salvar. Um ajuste de interface deve preservar papel, paginação, assinatura, mensagens recebidas, conteúdo externo e saída impressa.

## O que consultar nos dez repositórios

| Fonte e arquivo | Pergunta para orientar a decisão |
| --- | --- |
| [affectUI · ProgressTracker](https://github.com/flohoeller/affectui/blob/main/components/progress-tracker-clean.tsx) | O que confirma cada etapa e quais efeitos servem apenas à demonstração? |
| [Design Anti-Slop · estrutura](https://github.com/prathameshagrawal/design-anti-slop/blob/main/skills/design-anti-slop/SKILL.md) | O problema vem da aparência, da organização da tela ou de uma decisão que falta ao usuário? |
| [Impeccable · auditoria](https://github.com/pbakaus/impeccable/blob/main/skill/reference/audit.md) | Qual falha de foco, contraste, redimensionamento ou desempenho pode ser reproduzida? |
| [UI UX Pro Max · regras de UX](https://github.com/nextlevelbuilder/ui-ux-pro-max-skill/blob/main/src/ui-ux-pro-max/data/ux-guidelines.csv) | É possível corrigir o erro perto do campo e retomar a tarefa sem redigitar os demais dados? |
| [Taste Skill · composição](https://github.com/Leonxlnx/taste-skill/blob/main/skills/taste-skill/SKILL.md) | O comando está perto do resultado e o usuário conserva seleção e posição ao voltar? |
| [No Slop UI · revisão de telas](https://github.com/LeoStehlik/no-slop-ui/blob/master/examples/review-checklist.md) | Com os mesmos dados e filtros, é mais fácil localizar a linha que exige atenção? |
| [Anthropic · Frontend Design](https://github.com/anthropics/skills/blob/main/skills/frontend-design/SKILL.md) | O conteúdo, o vocabulário e a hierarquia identificam o trabalho da equipe municipal? |
| [No Slop Design · referências](https://github.com/agshinrajabov/no-slop-design/blob/main/SKILL.md) | Que detalhe observado ajuda a tarefa e qual recurso existente do Editor o representa? |
| [Hallmark · revisão de identidade](https://github.com/Nutlope/hallmark/blob/main/skills/hallmark/references/redesign.md) | Quais traços já reconhecidos precisam permanecer após o ajuste? |
| [Emil Kowalski · movimento](https://github.com/emilkowalski/skills/blob/main/skills/emil-design-eng/SKILL.md) | O efeito ainda ajuda após várias repetições? Pode ser interrompido sem salto ou bloqueio? |

## Verificação antes de aceitar uma mudança visual

- [ ] Compare antes e depois com os mesmos dados fictícios, escala, janela, ordem, filtros, seleção e rolagem. Execute a tarefa principal e uma recuperação de erro.
- [ ] Confira os estados pertinentes, inclusive vazio, carregando, selecionado, desabilitado, cancelado, erro e sucesso. Nenhum resultado depende exclusivamente de cor, animação ou dica de ponteiro.
- [ ] Teste [teclado e retorno do foco](https://learn.microsoft.com/en-us/windows/apps/design/accessibility/keyboard-accessibility), nomes acessíveis, rótulos longos, janela estreita, escalas de 100% e 150%, temas claro e escuro, [alto contraste](https://learn.microsoft.com/en-us/windows/apps/design/accessibility/high-contrast-themes) e movimento reduzido.
- [ ] Para uma regra compartilhada, confira duas telas, uma instância criada em C# e uma variante que deve permanecer distinta. Se atingir um visor, compare também a prévia e a saída impressa.
- [ ] Selecione os testes pertinentes em `tests/Pmvni.Revisao.Testes` e `tests/Pmvni.Agentes.Testes`. Exemplos úteis incluem `MotorInterfaceTestes`, `MovimentoTestes`, `MenusDoMotorTestes` e `ConfiabilidadeMonitorTestes`. Registre o resultado observado, a evidência e o que ficou sem verificação.
