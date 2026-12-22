// Gramática do despacho (src/Pmvni.App/Recursos/gramatica-despacho.js): para cada regra, frases que devem ser marcadas
// e frases parecidas que NÃO podem ser marcadas. Todos os textos são fictícios.
// Rodar: node --test tests/despachos/gramatica.test.mjs
import test from 'node:test';
import assert from 'node:assert/strict';
import { createRequire } from 'node:module';

const G = createRequire(import.meta.url)('../../src/Pmvni.App/Recursos/gramatica-despacho.js');

const resumo = (texto, achados) => achados.map((a) => a.regra + ' «' + texto.slice(a.de, a.ate) + '»');
const aplicar = (texto, a, i = 0) => texto.slice(0, a.de) + a.sugestoes[i] + texto.slice(a.ate);

/** A frase tem exatamente um achado, desta regra; aplicada a primeira sugestão, vira o texto certo. */
function marca(regra, errado, certo, opcoes) {
  const achados = G.verificar(errado, opcoes);
  assert.deepEqual(resumo(errado, achados).map((r) => r.split(' ')[0]), [regra], '«' + errado + '» → ' + JSON.stringify(resumo(errado, achados)));
  const [a] = achados;
  assert.ok(a.de >= 0 && a.ate > a.de && a.ate <= errado.length, 'intervalo dentro do texto');
  assert.ok(a.mensagem && a.mensagem.length <= 160, 'explicação curta: ' + a.mensagem);
  if (certo === undefined) return a;
  assert.ok(a.sugestoes.length, 'sem sugestão para «' + errado + '»');
  assert.equal(aplicar(errado, a), certo);
  assert.deepEqual(resumo(certo, G.verificar(certo, opcoes)), [], 'a correção sugerida não pode gerar outro aviso');
  return a;
}
/** A frase não tem achado nenhum, de regra nenhuma. */
function limpo(texto, opcoes) {
  assert.deepEqual(resumo(texto, G.verificar(texto, opcoes)), [], '«' + texto + '»');
}

// id da regra → { marca: [[errado, certo]], limpo: [frases parecidas e corretas] }
const CASOS = {
  'crase-partir': {
    marca: [
      ['O alvará vale à partir da emissão.', 'O alvará vale a partir da emissão.'],
      ['À partir de hoje, o prazo corre.', 'A partir de hoje, o prazo corre.'],
      ['VÁLIDO À PARTIR DESTA DATA', 'VÁLIDO A PARTIR DESTA DATA'],
    ],
    limpo: ['O alvará vale a partir da emissão.', 'A cobertura fica à parte do corpo principal.'],
  },
  'crase-verbo': {
    marca: [
      ['Restam três itens à corrigir.', 'Restam três itens a corrigir.'],
      ['O prazo começa à contar da ciência.', 'O prazo começa a contar da ciência.'],
    ],
    limpo: ['Restam três itens a corrigir.', 'O acesso fica à direita da guarita.', 'Encaminhar à fiscalização para vistoria.'],
  },
  'crase-pronome': {
    marca: [
      ['Cabe à ele comprovar a posse.', 'Cabe a ele comprovar a posse.'],
      ['Devolver o processo à esta seção.', 'Devolver o processo a esta seção.'],
      ['Entregar uma via à cada confrontante.', 'Entregar uma via a cada confrontante.'],
    ],
    limpo: ['A audiência começa à uma hora da tarde.', 'Encaminhar à elaboração do laudo.', 'Cabe a ele comprovar a posse.'],
  },
  'crase-masculino': {
    marca: [
      ['A escolha fica à critério do requerente.', 'A escolha fica a critério do requerente.'],
      ['Parecer emitido à pedido da fiscalização.', 'Parecer emitido a pedido da fiscalização.'],
      ['À princípio, o recuo atende.', 'A princípio, o recuo atende.'],
      ['Pagamento à prazo.', 'Pagamento a prazo.'],
    ],
    limpo: ['O muro fica à margem da via.', 'Pagamento à vista.', 'Encaminhar à parte interessada.', 'A escolha fica a critério do requerente.'],
  },
  'crase-hora': {
    marca: [
      ['A vistoria será as 14h.', 'A vistoria será às 14h.'],
      ['A vistoria será as 14h de sexta-feira.', 'A vistoria será às 14h de sexta-feira.'],
      ['Comparecer as 9h de amanhã.', 'Comparecer às 9h de amanhã.'],
      ['Atendimento das 8h as 17h.', 'Atendimento das 8h às 17h.'],
      ['Comparecer as 09:30 na recepção.', 'Comparecer às 09:30 na recepção.'],
      ['As 9h30 começa a vistoria.', 'Às 9h30 começa a vistoria.'],
    ],
    limpo: [
      'A vistoria será às 14h.',
      'O atendimento ocorre entre as 8h e as 17h.',
      'Aguardar até as 16h.',
      'A vistoria ficou agendada para as 10h.',
      'A equipe cumpre as 40h semanais.',
      'Foram contadas as 12h de trabalho.',
      'Foram compensadas as 8h de sexta-feira.',
      'A equipe conferiu as 12h de plantão.',
      'A vistoria foi marcada para as 14h de sexta-feira.',
      'Conferir as 14 pranchas.',
      'Desenhar as plantas nas escalas 1:50 e 1:100.',
    ],
  },
  'crase-apos-preposicao': {
    marca: [
      ['Em conformidade com à legislação municipal.', 'Em conformidade com a legislação municipal.'],
      ['Encaminhar para às secretarias responsáveis.', 'Encaminhar para as secretarias responsáveis.'],
      ['PERANTE À FISCALIZAÇÃO', 'PERANTE A FISCALIZAÇÃO'],
    ],
    limpo: [
      'O atendimento ocorrerá até às 16h.',
      'A vistoria foi realizada após a emissão do alvará.',
      'O desnível é igual ao previsto para a rampa.',
      'Solicitar acesso à documentação.',
      'O veículo para à direita da via.',
      'Entre à esquerda do edifício.',
      'A equipe para às vezes no ponto indicado.',
    ],
  },
  'crase-medida-em-que': {
    marca: [['À medida em que a obra avança, as parcelas vencem.', 'À medida que a obra avança, as parcelas vencem.']],
    limpo: ['À medida que a obra avança, as parcelas vencem.', 'Na medida em que o recuo não foi atendido, o pedido fica indeferido.'],
  },
  'crase-medida-que': {
    marca: [
      ['As etapas serão liberadas a medida que forem concluídas.', 'As etapas serão liberadas à medida que forem concluídas.'],
      ['A medida que a obra avança, novas vistorias são feitas.', 'À medida que a obra avança, novas vistorias são feitas.'],
    ],
    limpo: [
      'A medida que consta na planta difere da medida do levantamento.',
      'Conferir a medida que foi indicada no desenho.',
      'A medida que o município adotou reduz o prazo.',
      'À medida que a obra avança, novas vistorias são feitas.',
    ],
  },
  'a-nivel-de': {
    marca: [
      ['A nível de município, não há restrição.', 'Em nível de município, não há restrição.'],
      ['A questão será tratada à nível da secretaria.', 'A questão será tratada em nível da secretaria.'],
      ['O piso deve ficar a nível da calçada.', 'O piso deve ficar ao nível da calçada.'],
    ],
    limpo: ['A cota fica 2 m acima do nível do mar.', 'O piso está ao nível da calçada.', 'Em nível de município, não há restrição.'],
  },
  'haver-existir': {
    marca: [
      ['Haviam muitas pendências no projeto.', 'Havia muitas pendências no projeto.'],
      ['Houveram divergências entre as plantas.', 'Houve divergências entre as plantas.'],
      ['Na análise anterior haviam 3 erros de cota.', 'Na análise anterior havia 3 erros de cota.'],
    ],
    limpo: ['Os responsáveis haviam apresentado o projeto.', 'As vagas haviam sido demarcadas.', 'Havia muitas pendências no projeto.'],
  },
  'haver-auxiliar': {
    marca: [
      ['Devem haver duas vagas de garagem.', 'Deve haver duas vagas de garagem.'],
      ['Podem haver divergências de medida.', 'Pode haver divergências de medida.'],
      ['Devem haver medidas de segurança.', 'Deve haver medidas de segurança.'],
      ['Podem haver saídas de emergência.', 'Pode haver saídas de emergência.'],
    ],
    limpo: [
      'Deve haver duas vagas de garagem.',
      'Os autos devem haver sido remetidos à fiscalização.',
      'Os técnicos podem haver apresentado outra versão.',
      'Os requerentes podem haver entregue a documentação em outra unidade.',
      'Os fiscais devem haver concluído a vistoria.',
      'Os interessados podem haver requerido a prorrogação.',
      'Os fiscais podem haver revisto a planta.',
      'As partes podem haver proposto uma solução.',
      'Os fiscais podem haver composto a comissão.',
      'Os técnicos podem haver já entregue os documentos.',
    ],
  },
  'fazer-tempo': {
    marca: [
      ['Fazem dois anos que a obra parou.', 'Faz dois anos que a obra parou.'],
      ['Já fazem 6 meses desde o protocolo.', 'Já faz 6 meses desde o protocolo.'],
    ],
    limpo: ['Faz dois anos que a obra parou.', 'Os fiscais fazem duas vistorias por semana.', 'As equipes fazem 30 dias de treinamento.'],
  },
  'ha-atras': {
    marca: [
      ['O alvará venceu há dois anos atrás.', 'O alvará venceu há dois anos.'],
      ['Há muito tempo atrás o lote foi desmembrado.', 'Há muito tempo o lote foi desmembrado.'],
    ],
    limpo: ['O alvará venceu há dois anos.', 'Há uma edícula atrás da casa.', 'Há um galpão dois metros atrás.'],
  },
  'a-atras': {
    marca: [
      ['O projeto foi aprovado a dois anos atrás.', 'O projeto foi aprovado há dois anos.'],
      ['A obra começou a 3 meses atrás.', 'A obra começou há 3 meses.'],
    ],
    limpo: ['O projeto foi aprovado há dois anos.', 'O galpão fica a dois metros atrás da casa.'],
  },
  'a-muito-tempo': {
    marca: [
      ['A obra está parada a muito tempo.', 'A obra está parada há muito tempo.'],
      ['O lote foi desmembrado a pouco tempo.', 'O lote foi desmembrado há pouco tempo.'],
    ],
    limpo: ['A obra está parada há muito tempo.', 'O alvará vence daqui a pouco tempo.', 'A entrega ficou a pouco tempo do prazo final.'],
  },
  'a-tempo-passado': {
    marca: [
      ['O processo foi protocolado a 3 meses.', 'O processo foi protocolado há 3 meses.'],
      ['A vistoria foi realizada a duas semanas.', 'A vistoria foi realizada há duas semanas.'],
      ['A regularização está pendente a 30 dias.', 'A regularização está pendente há 30 dias.'],
      ['A obra está irregular a dois meses.', 'A obra está irregular há dois meses.'],
      ['O prazo expirou a duas semanas.', 'O prazo expirou há duas semanas.'],
    ],
    limpo: [
      'O processo foi protocolado há 3 meses.',
      'O alvará foi emitido a 10 dias do vencimento.',
      'A licença expirou a dois dias da conclusão da obra.',
      'A multa ficou limitada a 3 meses de aluguel.',
    ],
  },
  'daqui-ha': {
    marca: [['O prazo vence daqui há 30 dias.', 'O prazo vence daqui a 30 dias.']],
    limpo: ['O prazo vence daqui a 30 dias.', 'Daqui se vê que há 30 dias de atraso.'],
  },
  'mais-mas': {
    marca: [
      ['Apresentou o projeto, mais não anexou a ART.', 'Apresentou o projeto, mas não anexou a ART.'],
      ['O recuo não é frontal, mais sim lateral.', 'O recuo não é frontal, mas sim lateral.'],
      ['Não só faltou a matrícula, mais também o memorial.', 'Não só faltou a matrícula, mas também o memorial.'],
    ],
    limpo: [
      'Quanto mais pavimentos, mais também cresce a exigência de vagas.',
      'O lote precisa de mais vagas, mais área permeável e mais recuo.',
      'Apresentou o projeto, mas não anexou a ART.',
    ],
  },
  'mas-mais': {
    marca: [
      ['O prazo é de mas ou menos 30 dias.', 'O prazo é de mais ou menos 30 dias.'],
      ['A obra está cada vez mas atrasada.', 'A obra está cada vez mais atrasada.'],
      ['Responder o mas breve possível.', 'Responder o mais breve possível.'],
      ['O lote está vazio há mas de 5 anos.', 'O lote está vazio há mais de 5 anos.'],
      ['Sem mas para o momento, encaminho o processo.', 'Sem mais para o momento, encaminho o processo.'],
      ['Nada mas havendo a tratar, arquive-se.', 'Nada mais havendo a tratar, arquive-se.'],
    ],
    limpo: [
      'O prazo não é de 15, mas de 30 dias.',
      'Não informou nada, mas a obra continuou.',
      'Não informou nada mas a obra continuou.',
      'O projeto atende, mas o memorial está incompleto.',
    ],
  },
  'mau-mal': {
    marca: [
      ['O telhado está mau conservado.', 'O telhado está mal conservado.'],
      ['Vagas mau dimensionadas no subsolo.', 'Vagas mal dimensionadas no subsolo.'],
    ],
    limpo: ['O imóvel está em mau estado.', 'O telhado está mal conservado.', 'O mau uso do passeio gera multa.'],
  },
  'mal-mau': {
    marca: [
      ['O imóvel está em mal estado.', 'O imóvel está em mau estado.'],
      ['Constatado o mal uso do passeio público.', 'Constatado o mau uso do passeio público.'],
    ],
    limpo: ['O imóvel está em mau estado.', 'O requerente mal teve tempo de responder.', 'O telhado foi mal executado.'],
  },
  'aonde-onde': {
    marca: [
      ['Indicar o lote aonde está a edificação.', 'Indicar o lote onde está a edificação.'],
      ['Informar o endereço aonde se encontra o imóvel.', 'Informar o endereço onde se encontra o imóvel.'],
    ],
    limpo: ['Indicar o lote onde está a edificação.', 'Informar aonde o material será levado.'],
  },
  'afim-de': {
    marca: [['Juntar a matrícula afim de comprovar a posse.', 'Juntar a matrícula a fim de comprovar a posse.']],
    limpo: ['Juntar a matrícula a fim de comprovar a posse.', 'Trata-se de matéria afim, já analisada.'],
  },
  apartir: {
    marca: [
      ['Apartir desta data, o alvará perde a validade.', 'A partir desta data, o alvará perde a validade.'],
      ['Válido apartir de hoje.', 'Válido a partir de hoje.'],
    ],
    limpo: ['A partir desta data, o alvará perde a validade.', 'Não é possível apartar os lotes.'],
  },
  concerteza: {
    marca: [['Concerteza houve erro de cota.', 'Com certeza houve erro de cota.']],
    limpo: ['Com certeza houve erro de cota.', 'A certeza do prazo consta do termo.'],
  },
  porisso: {
    marca: [['Faltou a ART, porisso o pedido foi indeferido.', 'Faltou a ART, por isso o pedido foi indeferido.']],
    limpo: ['Faltou a ART, por isso o pedido foi indeferido.'],
  },
  derrepente: {
    marca: [['A obra parou derrepente.', 'A obra parou de repente.']],
    limpo: ['A obra parou de repente.'],
  },
  denovo: {
    marca: [['Apresentar denovo a planta de situação.', 'Apresentar de novo a planta de situação.']],
    limpo: ['Apresentar de novo a planta de situação.', 'O arquivo deNovo.dwg foi anexado.'],
  },
  devolta: {
    marca: [['O processo veio devolta sem o parecer.', 'O processo veio de volta sem o parecer.']],
    limpo: ['O processo veio de volta sem o parecer.', 'A devolução ocorreu ontem.'],
  },
  porenquanto: {
    marca: [['Porenquanto não há pendências.', 'Por enquanto não há pendências.']],
    limpo: ['Por enquanto não há pendências.'],
  },
  oque: {
    marca: [['Informar oque será demolido.', 'Informar o que será demolido.']],
    limpo: ['Informar o que será demolido.', 'O toque final cabe ao arquiteto.'],
  },
  envez: {
    marca: [['Usar telha cerâmica envez de fibrocimento.', 'Usar telha cerâmica em vez de fibrocimento.']],
    limpo: ['Usar telha cerâmica em vez de fibrocimento.'],
  },
  encima: {
    marca: [['A caixa fica encima da laje.', 'A caixa fica em cima da laje.']],
    limpo: ['A caixa fica em cima da laje.', 'O frontão encima a porta principal.'],
  },
  'em-baixo': {
    marca: [['O reservatório fica em baixo da escada.', 'O reservatório fica embaixo da escada.']],
    limpo: ['O reservatório fica embaixo da escada.', 'A fachada tem detalhe em baixo relevo.'],
  },
  'a-ver': {
    marca: [
      ['A exigência não tem nada haver com o recuo.', 'A exigência não tem nada a ver com o recuo.'],
      ['O parecer tem haver com a drenagem.', 'O parecer tem a ver com a drenagem.'],
    ],
    limpo: ['A exigência não tem nada a ver com o recuo.', 'Deve haver compatibilidade com a planta.', 'Pode haver com isso novo atraso.'],
  },
  menas: {
    marca: [['Apresentar menas pranchas.', 'Apresentar menos pranchas.']],
    limpo: ['Apresentar menos pranchas.', 'As condições amenas do terreno.'],
  },
  'meio-dia-e-meio': {
    marca: [['Atendimento até meio-dia e meio.', 'Atendimento até meio-dia e meia.']],
    limpo: ['Atendimento até meio-dia e meia.'],
  },
  'haja-visto': {
    marca: [
      ['Haja visto o parecer anterior, mantém-se a exigência.', 'Haja vista o parecer anterior, mantém-se a exigência.'],
      ['Mantém-se o prazo, haja visto o parecer.', 'Mantém-se o prazo, haja vista o parecer.'],
    ],
    limpo: [
      'Haja vista o parecer anterior, mantém-se a exigência.',
      'O fiscal havia visto o parecer.',
      'Embora o fiscal haja visto a irregularidade, não lavrou o auto.',
      'Não consta que o requerente haja visto o parecer.',
    ],
  },
  'sobre-pena': {
    marca: [
      ['Corrigir em 30 dias, sobre pena de arquivamento.', 'Corrigir em 30 dias, sob pena de arquivamento.'],
      ['Apresentar em 10 dias úteis sobre pena de multa.', 'Apresentar em 10 dias úteis sob pena de multa.'],
    ],
    limpo: [
      'Corrigir em 30 dias, sob pena de arquivamento.',
      'A lei dispõe sobre pena de multa.',
      'O parecer versa sobre a pena aplicada.',
      'Foi solicitado parecer sobre pena de multa.',
      'A consulta sobre pena de suspensão foi encaminhada.',
      'A assessoria prestou informações sobre pena de embargo.',
    ],
  },
  'perca-perda': {
    marca: [
      ['Houve perca do prazo recursal.', 'Houve perda do prazo recursal.'],
      ['O atraso causou a perca da validade do alvará.', 'O atraso causou a perda da validade do alvará.'],
    ],
    limpo: [
      'Houve perda do prazo recursal.',
      'Espera-se que o requerente não perca o prazo.',
      'Para que não se perca de vista o objetivo.',
    ],
  },
  seje: {
    marca: [['Caso seje necessário, apresentar novo memorial.', 'Caso seja necessário, apresentar novo memorial.']],
    limpo: ['Caso seja necessário, apresentar novo memorial.'],
  },
  esteje: {
    marca: [['Caso o recuo esteje em desacordo, corrigir.', 'Caso o recuo esteja em desacordo, corrigir.']],
    limpo: ['Caso o recuo esteja em desacordo, corrigir.'],
  },
  'verbo-irregular': {
    marca: [
      ['O fiscal interviu na obra.', 'O fiscal interveio na obra.'],
      ['O requerente manteu a irregularidade.', 'O requerente manteve a irregularidade.'],
    ],
    limpo: ['O fiscal interveio na obra.', 'O requerente manteve a irregularidade.'],
  },
  descriminar: {
    marca: [
      ['Áreas descriminadas no quadro.', 'Áreas discriminadas no quadro.'],
      ['Descriminar as áreas por pavimento.', 'Discriminar as áreas por pavimento.'],
    ],
    limpo: ['Áreas discriminadas no quadro.', 'Sem discriminação das áreas.'],
  },
  'comprimento-cumprimento': {
    marca: [
      ['Comprovar o comprimento das exigências.', 'Comprovar o cumprimento das exigências.'],
      ['Em comprimento ao despacho anterior, juntou a ART.', 'Em cumprimento ao despacho anterior, juntou a ART.'],
      ['Comprovar o comprimento do Código de Obras.', 'Comprovar o cumprimento do Código de Obras.'],
    ],
    limpo: [
      'Cotar o comprimento da rampa.',
      'O comprimento do lote é de 30 m.',
      'Comprovar o cumprimento das exigências.',
      'Conferir o comprimento do código de barras da guia.',
      'Verificar o comprimento do código de autenticação.',
    ],
  },
  'cumprimento-comprimento': {
    marca: [['Cotar o cumprimento da rampa.', 'Cotar o comprimento da rampa.']],
    limpo: ['Em cumprimento da lei, foi feita a vistoria.', 'Cotar o comprimento da rampa.'],
  },
  'obedecer-a': {
    marca: [
      ['O projeto deve obedecer o recuo mínimo.', 'O projeto deve obedecer ao recuo mínimo.'],
      ['A edificação não obedece os afastamentos.', 'A edificação não obedece aos afastamentos.'],
      ['O projeto obedece a legislação vigente.', 'O projeto obedece à legislação vigente.'],
      ['O projeto deve obedecer as restrições urbanísticas.', 'O projeto deve obedecer às restrições urbanísticas.'],
      ['OBEDECER OS LIMITES', 'OBEDECER AOS LIMITES'],
    ],
    limpo: [
      'O projeto deve obedecer ao recuo mínimo.',
      'A edificação obedece à legislação.',
      'O projeto deve obedecer a taxa de ocupação.',
      'O responsável deve obedecer a todas as normas vigentes.',
      'O responsável deve obedecer a esta norma.',
    ],
  },
  concordancia: {
    marca: [
      ['Corrigir os projeto apresentados.', 'Corrigir os projetos apresentados.'],
      ['Apresentar as planta de situação.', 'Apresentar as plantas de situação.'],
      ['Conferir o planta baixa.', 'Conferir a planta baixa.'],
      ['Falta um assinatura no carimbo.', 'Falta uma assinatura no carimbo.'],
      ['Conforme consta da projeto aprovado.', 'Conforme consta do projeto aprovado.'],
      ['Juntar duas projetos.', 'Juntar dois projetos.'],
      ['Juntar três cópia da matrícula.', 'Juntar três cópias da matrícula.'],
      ['Atraso devido à problemas no terreno.', 'Atraso devido a problemas no terreno.'],
      ['Multa devido à atraso na obra.', 'Multa devido ao atraso na obra.'],
      ['Esta documento substitui o anterior.', 'Este documento substitui o anterior.'],
      ['Corrigir cada pranchas.', 'Corrigir cada prancha.'],
      ['Os responsável técnicos assinam.', 'Os responsáveis técnicos assinam.'],
      ['Faltam as cota do corte.', 'Faltam as cotas do corte.'],
      ['OS PROJETO APRESENTADOS', 'OS PROJETOS APRESENTADOS'],
      ['Verificar se os projeto foram apresentados.', 'Verificar se os projetos foram apresentados.'],
      ['É necessário que os documento sejam legíveis.', 'É necessário que os documentos sejam legíveis.'],
      ['Foram analisadas 2 planta da edificação.', 'Foram analisadas 2 plantas da edificação.'],
      ['O projeto contém 3 pavimento.', 'O projeto contém 3 pavimentos.'],
      ['Apresentar 2 cópia da matrícula.', 'Apresentar 2 cópias da matrícula.'],
    ],
    limpo: [
      'Corrigir os projetos apresentados e as plantas de situação.',
      'O fiscal as vistoria todos os meses.',
      'A prefeitura os taxa conforme a tabela.',
      'Informo que as documento em relatório próprio.',
      'Não os registro por falta de dados.',
      'O imóvel fica na Rua Três lote 12.',
      'Indicar na prancha 2 planta e corte.',
      'O índice adotado é de 1,2 vaga por unidade.',
      'A quadra 2 lote 1 fica no bairro indicado.',
      'Sujeito a projeto específico.',
      'Referente a plantas de reforma.',
      'O(s) projeto(s) apresentado(s) e a(s) planta(s).',
      'Encaminhar à responsável pelo setor e aos responsáveis pela obra.',
      'Os requerentes e a profissional assinam o termo.',
      'A decisão da Corte foi publicada.',
      'O representante da Construções Modelo Ltda. assina o termo.',
      'A aba do Imóveis mostra o mapa e a consulta ao Leis.org abre a lei.',
    ],
  },
  'concordancia-verbal': {
    marca: [
      ['As plantas está em desacordo com o quadro.', 'As plantas estão em desacordo com o quadro.'],
      ['A área do lote devem ser corrigida.', 'A área do lote deve ser corrigida.'],
      ['O prazo venceu. Os projetos precisa de revisão.', 'O prazo venceu. Os projetos precisam de revisão.'],
      ['AS COTAS DO PAVIMENTO FOI ALTERADAS', 'AS COTAS DO PAVIMENTO FORAM ALTERADAS'],
    ],
    limpo: [
      'A planta e o memorial devem ser corrigidos.',
      'A área das vagas está indicada na planta.',
      'O número de vagas foi confirmado.',
      'Os documentos do imóvel foram apresentados.',
      'Quanto às plantas, está prevista nova conferência.',
      'O projeto da obra e a matrícula estão em análise.',
      'É necessário que os responsáveis façam a correção.',
      'Os responsáveis são os dois profissionais do projeto.',
      'A maioria das plantas está aprovada.',
    ],
  },
  'necessario-feminino': {
    marca: [
      ['É necessário a apresentação da matrícula.', 'É necessária a apresentação da matrícula.'],
      ['Para o alvará, será necessário a assinatura.', 'Para o alvará, será necessária a assinatura.'],
    ],
    limpo: [
      'É necessário apresentar a documentação.',
      'É necessário que a responsável assine.',
      'É necessário a cada interessado preencher o formulário.',
      'É necessário o protocolo da solicitação.',
      'O memorial é necessário à apresentação do projeto.',
      'É necessária a apresentação das peças e o pagamento da taxa.',
    ],
  },
  'infinitivo-modal': {
    marca: [
      ['O requerente deve apresenta a ART.', 'O requerente deve apresentar a ART.'],
      ['A responsável deverá informa o endereço.', 'A responsável deverá informar o endereço.'],
      ['O projeto deve indica as divisas.', 'O projeto deve indicar as divisas.'],
      ['O técnico deverá corrige a área.', 'O técnico deverá corrigir a área.'],
    ],
    limpo: [
      'O interessado deve a taxa do alvará.',
      'O projeto deve estar atualizado.',
      'O requerente pode apresentar a matrícula.',
      'A Prefeitura solicita a assinatura do responsável.',
    ],
  },
  'estar-sem-acento': {
    marca: [
      ['A anotação esta incorreta.', 'A anotação está incorreta.'],
      ['O projeto esta incompleto.', 'O projeto está incompleto.'],
      ['A obra esta irregular.', 'A obra está irregular.'],
    ],
    limpo: [
      'Esta anotação está incorreta.',
      'O fiscal apresentou esta nova planta.',
      'A obra esta semana terá uma nova vistoria.',
      'Encaminhe ao fiscal esta incorreta declaração.',
    ],
  },
  'crase-solicitacao': {
    marca: [
      ['Em atenção a solicitação do requerente, encaminha-se o processo.', 'Em atenção à solicitação do requerente, encaminha-se o processo.'],
      ['Em resposta a notificação nº 12, juntou o laudo.', 'Em resposta à notificação nº 12, juntou o laudo.'],
      ['Em resposta a notificação nº12, juntou o laudo.', 'Em resposta à notificação nº12, juntou o laudo.'],
    ],
    limpo: [
      'Em atenção a uma solicitação do requerente, foi feita a vistoria.',
      'Em resposta a solicitações anteriores, a equipe elaborou um parecer.',
      'A solicitação do requerente foi atendida.',
      'Em atenção ao pedido, foram juntadas duas cópias.',
    ],
  },
  'concordancia-participio': {
    marca: [
      ['Conforme a lei, as vagas devem ser demarcado.', 'Conforme a lei, as vagas devem ser demarcadas.'],
      ['O projeto deve ser corrigida.', 'O projeto deve ser corrigido.'],
      ['As cotas devem ser indicado na planta.', 'As cotas devem ser indicadas na planta.'],
    ],
    limpo: [
      'As vagas devem ser demarcadas.',
      'O memorial e a planta devem ser corrigidos.',
      'Conforme o projeto, deve ser demarcada uma vaga.',
      'As vagas podem ser de uso comum.',
    ],
  },
  pleonasmo: {
    marca: [
      ['A escada é o elo de ligação entre os pavimentos.', 'A escada é o elo entre os pavimentos.'],
      ['Segue anexo junto ao processo o memorial.', 'Segue anexo ao processo o memorial.'],
      ['A conclusão final do parecer é pelo indeferimento.', 'A conclusão do parecer é pelo indeferimento.'],
      ['O prazo máximo de até 30 dias.', 'O prazo máximo de 30 dias.'],
      ['O motivo é porque faltou a ART.', 'O motivo é que faltou a ART.'],
      ['Todos foram unânimes na decisão.', 'Foram unânimes na decisão.'],
      ['A água da chuva sai para fora.', 'A água da chuva sai.'],
    ],
    limpo: [
      'A escada é o elo entre os pavimentos.',
      'Segue anexo ao processo o memorial.',
      'O prazo é de até 30 dias.',
      'Subir a caixa para cima da laje.',
      'A tubulação desce para baixo da laje do térreo.',
      'A vistoria foi adiada para depois da regularização do imóvel.',
      'A reunião foi antecipada para antes do início das obras.',
      'A licença foi adiada para depois que a nova planta foi juntada.',
      'O anexo junto à divisa deve ser demolido.',
      'O anexo junto ao muro não consta da planta.',
      'Apresentar o documento anexo junto com o pedido.',
      'A garagem foi anexada junto à divisa.',
      'O acabamento final da fachada é diferente do provisório.',
      'O piso receberá acabamento final em cimento queimado.',
    ],
  },
  'palavra-repetida': {
    marca: [
      ['Apresentar a planta de de situação.', 'Apresentar a planta de situação.'],
      ['Conferir a a cota do piso.', 'Conferir a cota do piso.'],
      ['De de acordo com o parecer.', 'De acordo com o parecer.'],
    ],
    limpo: [
      'Os blocos A a C ficam no fundo.',
      'Se se confirmar a medida, o recuo atende.',
      'O prazo vence já já.',
      'A cor Rosa rosa não consta da paleta.',
      'Apresentar a planta de situação.',
    ],
  },
  'espaco-duplo': {
    marca: [['A área  total do lote.', 'A área total do lote.']],
    limpo: ['A área total do lote.', 'Fim da frase.  ', 'Linha um.\nLinha dois.'],
  },
  'espaco-antes-pontuacao': {
    marca: [
      ['Apresentar a ART , o RRT e a matrícula.', 'Apresentar a ART, o RRT e a matrícula.'],
      ['Falta a matrícula .', 'Falta a matrícula.'],
    ],
    limpo: ['Apresentar a ART, o RRT e a matrícula.', 'Arquivo em formato .dwg anexado.', 'Aguardando ... retorno do setor.'],
  },
  'falta-espaco': {
    marca: [
      ['Apresentar a ART,o RRT e a matrícula.', 'Apresentar a ART, o RRT e a matrícula.'],
      ['Faltam as cotas.Apresentar nova prancha.', 'Faltam as cotas. Apresentar nova prancha.'],
    ],
    limpo: ['Área de 125,40 m² e taxa de 48,5%.', 'Reunião às 10:30.', 'Consulte www.exemplo.com.br para detalhes.', 'Escala 1:100.'],
  },
  'pontuacao-repetida': {
    marca: [
      ['Apresentar a matrícula,, a ART e o RRT.', 'Apresentar a matrícula, a ART e o RRT.'],
      ['Falta a ART..', 'Falta a ART.'],
    ],
    limpo: ['Aguardando retorno...', 'Apresentar a matrícula, a ART e o RRT.'],
  },
  'minuscula-apos-ponto': {
    marca: [
      ['Falta a matrícula. apresentar o documento.', 'Falta a matrícula. Apresentar o documento.'],
      ['Recuo atendido. o afastamento lateral não atende.', 'Recuo atendido. O afastamento lateral não atende.'],
      ['Falta o RRT. apresentar o documento.', 'Falta o RRT. Apresentar o documento.'],
      ['Atenção! corrigir as cotas.', 'Atenção! Corrigir as cotas.'],
    ],
    limpo: [
      'Conforme o art. 12 da lei e o art. seguinte.',
      'Imóvel na Av. das Palmeiras, lote 5.',
      'Ver fls. 10 e segs. do processo.',
      'Itens: a) planta. b) corte. c) fachada.',
      'Edifício resid. unifamiliar, com proj. aprovado.',
      'Área aprox. igual à do lote.',
      'Empresa Exemplo Ltda. apresentou o projeto.',
      '1. apresentar a ART; 2. corrigir as cotas.',
      'O Sr. requerente e a Sra. responsável assinam.',
      'Falta a ART. apresentar o documento.', // "art." é abreviatura: na dúvida, sem aviso
      'Consulte www.exemplo.com.br para detalhes.',
      'O carimbo "Aprovado." fica no canto da prancha.',
      'Falta a matrícula.\napresentar o documento.', // outra linha: item de lista pode começar em minúscula
    ],
  },
  'parentese-sem-par': {
    marca: [['Apresentar a planta (escala 1:100.'], ['Apresentar a planta escala 1:100).']],
    limpo: ['Apresentar a planta (escala 1:100).', 'Itens: a) planta; b) corte; c) fachada.', '1) planta\n2) corte\nII) memorial'],
  },
  'aspas-sem-par': {
    marca: [['Usar o carimbo "Aprovado no projeto.'], ['Usar o carimbo “Aprovado no projeto.'], ['Usar o carimbo Aprovado” no projeto.']],
    limpo: [
      'Usar o carimbo "Aprovado" no projeto.',
      'Usar o carimbo “Aprovado” no projeto.',
      'Tubo de 4" de diâmetro.',
      'Conforme "lote 12" da planta.',
      'Tubo de 4" no trecho "ramal de entrada".',
      'Tubulação de 2” e 3” de diâmetro.',
      'Anotar os ângulos de 20°30’10” e 21°30’05”.',
      'Usar o carimbo “Lote 12” na planta.',
      "Caixa d'água de 1.000 L.",
    ],
  },
};

for (const r of G.regras) {
  test('regra ' + r.id, () => {
    const casos = CASOS[r.id];
    assert.ok(casos?.marca?.length && casos?.limpo?.length, 'a regra ' + r.id + ' precisa de casos que marcam e casos que não marcam');
    // O exemplo que acompanha a regra também é conferido: é ele que vai para a documentação.
    // Parênteses e aspas sem par só avisam: não há como adivinhar onde o sinal que falta deveria entrar.
    const doExemplo = marca(r.id, r.exemplo[0]);
    if (doExemplo.sugestoes.length) assert.equal(aplicar(r.exemplo[0], doExemplo), r.exemplo[1]);
    else assert.ok(['parentese-sem-par', 'aspas-sem-par'].includes(r.id), 'regra sem sugestão: ' + r.id);
    limpo(r.exemplo[1]);
    for (const [errado, certo] of casos.marca) marca(r.id, errado, certo);
    for (const texto of casos.limpo) limpo(texto);
  });
}

test('toda regra tem identificador próprio, nome e exemplo, e não sobra caso sem regra', () => {
  const ids = G.regras.map((r) => r.id);
  assert.equal(new Set(ids).size, ids.length);
  assert.deepEqual(Object.keys(CASOS).filter((id) => !ids.includes(id)), []);
  for (const r of G.regras) {
    assert.ok(r.nome && r.exemplo?.length === 2, r.id);
    assert.equal(G.nomeDaRegra(r.id), r.nome);
  }
  assert.ok(ids.length >= 50, 'regras entregues: ' + ids.length);
});

const DESPACHO_CORRETO = `DESPACHO DE ANÁLISE DE PROJETO

Trata-se de pedido de aprovação de projeto arquitetônico para construção de edificação residencial unifamiliar, com dois pavimentos e área total de 248,60 m², em lote situado na Rua das Acácias, n.º 120, Quadra B, Lote 7, Bairro Jardim Modelo.

Analisados os documentos juntados ao processo, verificou-se que o projeto não atende integralmente à legislação municipal. Há pendências a corrigir, descritas a seguir, e o requerente deverá atendê-las no prazo de 30 (trinta) dias, a partir da ciência deste despacho, sob pena de arquivamento.

1. Apresentar a ART ou o RRT do responsável técnico pelo projeto e pela execução da obra, devidamente quitado. O documento anexado refere-se a outro imóvel.
2. Corrigir a planta de situação: as cotas dos recuos frontal e lateral divergem das medidas indicadas na planta baixa. O recuo frontal deve obedecer ao mínimo de 4,00 m, conforme o art. 12 da Lei Complementar n.º 000/2000.
3. Indicar, na planta de cobertura, o sentido de caimento das águas e o destino das águas pluviais, que não podem ser lançadas sobre o lote vizinho.
4. Cotar o comprimento e a inclinação da rampa de acesso de veículos, cuja declividade máxima é de 20%.
5. Rever o quadro de áreas: a taxa de ocupação informada (62,5%) é maior que a permitida para a zona (60%), mas o coeficiente de aproveitamento está de acordo com a tabela de índices.
6. Demonstrar o cumprimento das exigências de acessibilidade previstas na NBR 9050, em especial quanto à largura das portas e à área de manobra do banheiro do pavimento térreo.

Observa-se ainda que: a) a edificação existente nos fundos do lote, onde hoje funciona um depósito, não consta do projeto; b) a caixa d'água está localizada em cima da laje do segundo pavimento, sem indicação de acesso para manutenção; c) o reservatório inferior fica embaixo da escada, em local de difícil inspeção.

Quanto ao muro de divisa, constatou-se em vistoria realizada há duas semanas que ele se encontra em mau estado de conservação e mal executado em alguns trechos, razão pela qual se recomenda o reparo antes do início da obra. A vistoria ocorreu das 9h às 11h, com a presença do proprietário.

O alvará anterior, emitido há mais de dois anos, perdeu a validade, haja vista o disposto no Código de Obras; por isso, a obra só poderá ser reiniciada depois da emissão de novo alvará. À medida que as pendências forem sanadas, o processo retornará para nova análise, a fim de verificar o atendimento de cada item.

Em nível municipal não há outra restrição ao uso pretendido. Caso seja necessário esclarecer algum ponto, o responsável técnico poderá agendar atendimento na Secretaria de Obras, de segunda a sexta-feira, entre as 8h e as 17h, ou das 13h às 17h nos dias de plantão.

A medida que consta na prancha 02 para a testada do lote (12,00 m) difere da que consta na matrícula (12,50 m); deve prevalecer a do registro, salvo retificação. Não se trata de erro de desenho, mas de divergência documental, e não há nada a opor quanto às demais dimensões. Devem ser respeitados os afastamentos mínimos, e pode haver necessidade de ajustar a implantação.

O interessado informou que pretende construir o muro frontal daqui a 60 dias e que, a princípio, manterá o portão existente. Informou também aonde serão levados os resíduos da demolição e onde ficará o canteiro de obras. A respeito do passeio público, a calçada deverá ser refeita a partir do alinhamento, com faixa livre de 1,20 m.

Diante do exposto, o projeto fica "em exigência" até que as correções sejam apresentadas (itens 1 a 6). Devem ser entregues duas cópias das pranchas corrigidas, assinadas pelo proprietário e pelo responsável técnico, além de uma cópia em arquivo digital (formato PDF). Dúvidas podem ser enviadas para o endereço atendimento@exemplo.gov.br ou tratadas pelo telefone (00) 0000-0000.

Encaminhe-se ao requerente para ciência e providências.`;

test('despacho fictício longo e correto sai sem nenhuma marcação', () => {
  assert.ok(DESPACHO_CORRETO.split(/\s+/).length > 550, 'texto longo');
  assert.deepEqual(resumo(DESPACHO_CORRETO, G.verificar(DESPACHO_CORRETO)), []);
  // Parágrafo por parágrafo, como a folha verifica cada campo.
  for (const paragrafo of DESPACHO_CORRETO.split('\n')) limpo(paragrafo);
});

test('os achados vêm em ordem, com intervalo certo em texto de várias linhas', () => {
  const texto = 'Corrigir os projeto.\nJuntar a matrícula afim de comprovar a posse.\nA vistoria será as 14h.';
  const achados = G.verificar(texto);
  assert.deepEqual(resumo(texto, achados), ['concordancia «os projeto»', 'afim-de «afim»', 'crase-hora «as 14h»']);
  for (const a of achados) assert.deepEqual(Object.keys(a).sort(), ['ate', 'de', 'mensagem', 'regra', 'sugestoes']);
  assert.ok(achados.every((a, i) => !i || achados[i - 1].de <= a.de));
});

test('duas regras nunca marcam o mesmo trecho: fica a mais específica', () => {
  // "à prazo" serve à crase antes de masculino e à concordância; "à partir" à crase de «a partir» e à crase antes de verbo.
  assert.deepEqual(resumo('Pagamento à prazo.', G.verificar('Pagamento à prazo.')), ['crase-masculino «à prazo»']);
  assert.deepEqual(resumo('Vale à partir de hoje.', G.verificar('Vale à partir de hoje.')), ['crase-partir «à partir»']);
  const texto = 'A  B  C';
  assert.deepEqual(resumo(texto, G.verificar(texto)), ['espaco-duplo «A  B»', 'espaco-duplo «B  C»']);
});

test('F7 mantém o espaço duplo ao lado de palavras repetidas, com os mesmos nomes e índices', () => {
  const texto = 'Conferir  ' + 'acessibilidade '.repeat(7) + 'da circulação';
  const achados = G.verificar(texto);
  assert.deepEqual(achados.map((a) => G.nomeDaRegra(a.regra)),
    ['Espaço duplo', 'Palavra repetida', 'Palavra repetida', 'Palavra repetida']);
  const [espaco, repetida] = achados;
  assert.deepEqual([espaco.de, espaco.ate, repetida.de], [7, 11, 10]);
  assert.equal(texto.slice(espaco.de, espaco.ate), 'r  a');
  assert.equal(aplicar(texto, espaco), texto.replace('  ', ' '));
  for (const a of achados) assert.deepEqual(Object.keys(a).sort(), ['ate', 'de', 'mensagem', 'regra', 'sugestoes']);
  assert.equal(G.verificar(texto, { desligadas: new Set(['espaco-duplo']) }).length, 3);
  assert.equal(G.nomeDaRegra('desconhecida'), 'desconhecida');
});

test('o contexto de uma marca não encobre os erros vizinhos, mas a mesma correção não se repete', () => {
  for (const [texto, esperados] of [
    ['Conferir  planta planta , por favor.', ['espaco-duplo «r  p»', 'palavra-repetida «planta planta»', 'espaco-antes-pontuacao «a ,»']],
    ['Corrigir  os projeto,apresentar a ART.', ['espaco-duplo «r  o»', 'concordancia «os projeto»', 'falta-espaco «o,a»']],
    ['Conferir 📐\u00a0\u00a0denovo.', ['espaco-duplo «📐\u00a0\u00a0d»', 'denovo «denovo»']],
    ['A a\u0301rea  denovo.', ['espaco-duplo «a  d»', 'denovo «denovo»']],
    ['(concerteza', ['parentese-sem-par «(concerteza»', 'concerteza «concerteza»']],
    ['Conferir denovo”.', ['denovo «denovo»', 'aspas-sem-par «denovo”»']],
    ['Corrigir os  projeto.', ['concordancia «os  projeto»']],
    ['A planta,,corrigir.', ['pontuacao-repetida «,,»']],
  ]) assert.deepEqual(resumo(texto, G.verificar(texto)), esperados, texto);
  marca('pontuacao-repetida', 'A planta,,corrigir.', 'A planta, corrigir.');
});

test('preserva links com consulta, e-mail, caminhos e identificadores sem mascarar a frase seguinte', () => {
  const tecnicos = [
    'https://exemplo.invalid/consulta?codigo=123&item=7',
    'https://exemplo.invalid/planta,final/arquivo?codigo=123',
    'https://exemplo.invalid/consulta?codigo=123,abc=4',
    'www.exemplo.invalid/busca?projeto=2',
    'mailto:obras@exemplo.invalid',
    'denovo@exemplo.invalid',
    'planta.Final.pdf',
    'planta,final.dwg',
    'ARQ_01/denovo.pdf',
    'C:\\Projetos\\planta,final.dwg',
    'C:\\Projetos\\planta,final',
    '..\\pasta\\planta,final',
    '\\\\servidor\\obras\\planta,final',
  ];
  for (const item of tecnicos) {
    limpo(item);
    limpo('Consulte «' + item + '».');
    const prefixo = 'Consulte ' + item + '. ';
    marca('concordancia', prefixo + 'Corrigir os projeto.', prefixo + 'Corrigir os projetos.');
  }
  marca('falta-espaco', 'O arquivo é planta.Final.pdf.Corrigir as cotas.', 'O arquivo é planta.Final.pdf. Corrigir as cotas.');
  marca('falta-espaco', 'Conferir a ART,o RRT e o arquivo planta.pdf.', 'Conferir a ART, o RRT e o arquivo planta.pdf.');
});

test('as sugestões mantêm o sentido físico de nível e oferecem uma só alternativa de altura', () => {
  const a = marca('a-nivel-de', 'O piso fica a nível da rua.', 'O piso fica ao nível da rua.');
  assert.deepEqual(a.sugestoes, ['ao nível da']);
});

test('preserva a posição da correção com acentos decompostos, espaços protegidos e pares substitutos', () => {
  const prefixo = 'Revisa\u0303o 📐 da a\u0301rea. ';
  const trecho = 'a\u0300\u00a0corrigir';
  const texto = prefixo + 'Há itens ' + trecho + '.';
  const achado = marca('crase-verbo', texto, prefixo + 'Há itens a\u00a0corrigir.');
  assert.equal(texto.slice(achado.de, achado.ate), trecho);
  const digitando = prefixo + 'apresentar';
  limpo(digitando, { cursor: digitando.length });
  marca('minuscula-apos-ponto', digitando, prefixo + 'Apresentar');
  const duplo = 'Conferir 📐  no desenho.';
  const achadoEspaco = marca('espaco-duplo', duplo, 'Conferir 📐 no desenho.');
  assert.equal(duplo.slice(achadoEspaco.de, achadoEspaco.ate), '📐  n');
});

test('regra desligada deixa de avisar; as outras continuam', () => {
  const texto = 'Corrigir os projeto, afim de aprovar.';
  assert.deepEqual(resumo(texto, G.verificar(texto, { desligadas: new Set(['concordancia']) })), ['afim-de «afim»']);
  assert.deepEqual(G.verificar(texto, { desligadas: new Set(['concordancia', 'afim-de']) }), []);
});

test('campo curto não recebe as regras de começo de frase', () => {
  const texto = 'Falta a matrícula. apresentar o documento.';
  assert.equal(G.verificar(texto).length, 1);
  assert.deepEqual(G.verificar(texto, { frases: false }), []);
});

test('o que ainda está sendo digitado não é avisado', () => {
  // Parêntese e aspas abertos com o cursor depois deles; palavra em minúscula ainda em digitação.
  const aberto = 'Apresentar a planta (escala';
  assert.equal(G.verificar(aberto).length, 1);
  assert.deepEqual(G.verificar(aberto, { cursor: aberto.length }), []);
  assert.equal(G.verificar(aberto, { cursor: 5 }).length, 1, 'cursor antes do parêntese: o aviso vale');
  const aspas = 'Usar o carimbo "Aprov';
  assert.equal(G.verificar(aspas).length, 1);
  assert.deepEqual(G.verificar(aspas, { cursor: aspas.length }), []);
  const frase = 'Falta a matrícula. apres';
  assert.equal(G.verificar(frase).length, 1);
  assert.deepEqual(G.verificar(frase, { cursor: frase.length }), []);
});

test('texto vazio, só espaços ou que não é texto não quebra', () => {
  for (const t of ['', '   ', '\n\n', null, undefined, 12]) assert.deepEqual(G.verificar(t), []);
});

test('texto grande é verificado depressa', () => {
  const texto = Array(40).fill(DESPACHO_CORRETO).join('\n'); // ~170 mil caracteres
  const inicio = performance.now();
  assert.deepEqual(G.verificar(texto), []);
  const ms = performance.now() - inicio;
  assert.ok(ms < 3000, 'levou ' + Math.round(ms) + ' ms');
});

test('muitas linhas com links e avisos não perdem ocorrências', () => {
  const linha = 'Conferir  matrícula em https://exemplo.invalid/consulta?codigo=123,abc=4.\n';
  const achados = G.verificar(linha.repeat(2000));
  assert.equal(achados.length, 2000);
  assert.ok(achados.every((a, n) => a.regra === 'espaco-duplo' && a.de === n * linha.length + linha.indexOf('r  m')));
});
