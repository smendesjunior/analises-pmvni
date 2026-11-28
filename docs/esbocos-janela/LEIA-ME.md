# Janela flutuante de edição por grupo (desenho aprovado em 28/11/2026)

Os PNG desta pasta são o desenho aprovado. `0-padroes.png` fixa os componentes; `1` a `10` mostram cada tipo de grupo. O gerador está em `fonte/gerar.py`.

## Regras

1. A folha do relatório não é mais editável. Clicar num grupo (item, linha de tabela, chamada, figura, bloco de texto, capa, diagrama, mapa) o marca e abre a janela flutuante ao lado.
2. A janela tem cabeçalho (tipo do grupo em maiúsculas, título, Desfazer, Refazer, Histórico, Fechar), faixa de estado (situação à esquerda; chave "No relatório" à direita), corpo em seções e rodapé (estado das edições, "Restaurar original", "Concluir").
3. Cada caixa de texto: marca à esquerda (o texto aparece ou não), rótulo 12 px acima, orientação "como preencher" 12 px abaixo, e dois botões de 32 px à direita: ✓ valida a edição (verde preenchido quando há edição a validar) e IA (abre, abaixo da caixa, um pedido e o botão "Melhorar").
4. Digitar não aplica nada: só o ✓ (ou Enter) aplica. Esc volta a caixa ao texto gravado.
5. A situação é um menu no formato da etiqueta do relatório (Atende, Falta comprovar, Informações divergentes, Não atende).
6. Nenhum símbolo é digitado: comparação, operadores e escolhas são menus.
7. Valor calculado é só leitura; veredito (atende/difere) sempre com menu: Automático, Aceitar mesmo assim, Marcar como divergente, Marcar como não atende. Mudado à mão, ganha a etiqueta "Manual" e um motivo obrigatório.
8. Situação, volumetria e mapa são janelas simples: os dados vêm dos índices e do QGIS; a IA remodela o desenho por pedido, com versões e ✓.
9. O mapa leva no canto superior esquerdo o quadro do terreno do módulo Imóveis (`MapaSvg.QuadroDoLote`).
10. Glifos Segoe Fluent iguais aos de `Glifos.cs`; destaque `#1E7A46`.

## Decisões do usuário

- Mudar a situação não exige justificativa (fica só no histórico).
- Fechar a janela com edição não validada pergunta: Validar tudo, Descartar ou Voltar.
- O painel Propriedades sai de vez.
- A situação do grupo segue sozinha o veredito do cálculo (automático ou manual); trocada à mão, recebe a etiqueta "Manual".
