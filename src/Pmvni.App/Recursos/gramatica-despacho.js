/* Gramática do despacho: regras locais para os erros mais comuns do português formal.
   Recebe um texto e devolve os trechos suspeitos, cada um com explicação curta e sugestões. Nada sai do computador.
   É um corretor por regras: só entra a regra que quase nunca erra. Na dúvida, ela fica de fora (regra que erra irrita mais do que ajuda).
   Testes: node --test tests/despachos/gramatica.test.mjs */
(function (raiz) {
  'use strict';

  // Limites de palavra que respeitam acentos e hífen ("meio-dia" e "guarda-corpo" são uma palavra só).
  const A = '(?<![\\p{L}\\p{N}_]|[\\p{L}\\p{N}]-)',
    Z = '(?![\\p{L}\\p{N}_]|-[\\p{L}\\p{N}])',
    E = '[ \\t\\u00a0]+'; // espaço dentro da mesma linha
  const R = (fonte, sinais = 'giu') => new RegExp(fonte, sinais);
  const lista = (texto) => texto.trim().split(/\s+/).join('|');

  /** Repete no texto novo as maiúsculas do original: "À PARTIR" → "A PARTIR", "As" → "Às". */
  function caixa(original, novo) {
    if (!original || !novo) return novo;
    const letras = original.replace(/[^\p{L}]/gu, '');
    if (letras.length > 1 && letras === letras.toUpperCase() && letras !== letras.toLowerCase()) return novo.toUpperCase();
    if (original[0] !== original[0].toLowerCase()) return novo[0].toUpperCase() + novo.slice(1);
    return novo;
  }
  const primeira = (trecho) => trecho.split(/[ \t\u00a0]+/)[0];

  const regras = [];
  /** Regra por expressão regular: o trecho casado é o trecho marcado.
      sugestao: texto, lista ou função (m, texto) → texto | lista | null (null = não marca).
      mensagem: texto ou função (m, sugestoes) → texto. */
  function regra(id, nome, exemplo, padrao, sugestao, mensagem, extra = {}) {
    regras.push({ id, nome, exemplo, padrao, sugestao, mensagem, ...extra });
  }
  /** Regra livre: buscar(texto, opcoes) devolve [{ de, ate, sugestoes, mensagem }]. */
  function regraLivre(id, nome, exemplo, buscar, extra = {}) {
    regras.push({ id, nome, exemplo, buscar, ...extra });
  }

  /* ============================ Crase ============================ */
  const VERBOS_APOS_A = lista(`fazer ser ter apresentar corrigir contar realizar executar atender cumprir regularizar constar comprovar
    indicar incluir anexar juntar complementar esclarecer adequar retificar prever garantir obter permitir evitar verificar analisar
    aprovar emitir protocolar providenciar solicitar informar observar respeitar seguir manter construir demolir ampliar reformar
    instalar utilizar usar ocupar pagar recolher assinar entregar enviar encaminhar considerar definir demonstrar representar
    identificar numerar dimensionar cotar detalhar especificar prosseguir ocorrer existir haver vigorar vencer expirar saber
    combinar discutir decidir resolver sanar suprir`);
  regra('crase-partir', 'Crase em «à partir de»', ['Válido à partir de hoje.', 'Válido a partir de hoje.'],
    R(A + 'à' + E + 'partir' + Z), (m) => caixa(m[0], 'a partir'),
    'Crase: não há crase antes de verbo. Use «a partir».');
  regra('crase-verbo', 'Crase antes de verbo', ['Há itens à corrigir.', 'Há itens a corrigir.'],
    R(A + 'à(' + E + ')(' + VERBOS_APOS_A + ')' + Z), (m) => caixa(m[0], 'a') + m[1] + m[2],
    (m) => 'Crase: não há crase antes de verbo. Use «a ' + m[2].toLowerCase() + '».');
  regra('crase-pronome', 'Crase antes de pronome', ['Cabe à ele comprovar.', 'Cabe a ele comprovar.'],
    R(A + 'à(' + E + ')(' + lista(`ele eles ela elas você vocês mim nós este estes esta estas esse esses essa essas isto isso alguém
      ninguém quem cada qualquer quaisquer todos todas um uns vossa`) + ')' + Z),
    (m) => caixa(m[0], 'a') + m[1] + m[2],
    (m) => 'Crase: não há crase antes de «' + m[2].toLowerCase() + '». Use «a ' + m[2].toLowerCase() + '».');
  regra('crase-masculino', 'Crase antes de palavra masculina', ['Fica à critério do requerente.', 'Fica a critério do requerente.'],
    R(A + 'à(' + E + ')(' + lista(`respeito pedido critério prazo cargo título princípio favor tempo par despeito exemplo contento rigor
      fim pé bordo ponto propósito meu seu nosso longo curto médio serviço domicílio gosto lápis vapor gás óleo cavalo`) + ')' + Z),
    (m) => caixa(m[0], 'a') + m[1] + m[2],
    (m) => 'Crase: não há crase antes de palavra masculina. Use «a ' + m[2].toLowerCase() + '».');
  // "entre as 14h e as 16h", "até as 14h", "para as 9h" ficam sem crase: a palavra anterior decide. Só horas do relógio (0 a 23):
  // "as 40h semanais" é duração.
  const HORA = '(?:(?:[01]?\\d|2[0-3])h(?:[0-5]\\d)?(?:min)?|(?:[01]\\d|2[0-3]):[0-5]\\d)';
  const AGENDAMENTO = R(A + '(?:será|ocorrerá|começa|começará|inicia|iniciará|comparecer|compareça|das' + E + HORA + ')' + E + '$', 'iu');
  const DIA = R('^' + E + 'de' + E + '(?:hoje|amanhã|ontem|(?:segunda|terça|quarta|quinta|sexta)(?:-feira)?|sábado|domingo)' + Z, 'iu');
  regra('crase-hora', 'Crase antes de hora', ['A vistoria será as 14h.', 'A vistoria será às 14h.'],
    R('(?<!' + A + '(?:' + lista('entre desde após até para e durante todas ambas sobre perante com contra ante são eram') + ')' + E + ')' +
      A + 'as(' + E + HORA + ')' + Z +
      '(?!' + E + '(?:semanais|diárias|mensais|seguintes|restantes|anteriores|trabalhadas|previstas|aulas?)' + Z + ')'),
    (m, texto) => {
      // Distinguir «as 8h de trabalho» de «comparecer às 8h de amanhã».
      const depois = texto.slice(m.index + m[0].length, m.index + m[0].length + 40);
      if (/^\s+de\b/iu.test(depois) && !(DIA.test(depois) && AGENDAMENTO.test(texto.slice(Math.max(0, m.index - 40), m.index)))) return null;
      return caixa(m[0].slice(0, 2), 'às') + m[1];
    }, 'Crase: use «às» antes de hora.');
  regra('crase-apos-preposicao', 'Crase depois de preposição', ['De acordo com à lei.', 'De acordo com a lei.'],
    // «Entre» e «para» também podem ser verbos. Evitar direções e locuções adverbiais.
    R('(?<=' + A + '(?:com|para|perante|desde|sem|após|sob|sobre)' + E + ')às?' + Z +
      '(?=' + E + '(?:' + lista('legislação leis? normas? exigências? solicitaç(?:ão|ões) secretarias? prefeituras? fiscalização documentação análise aprovação regularização vistoria obras?') + ')' + Z + ')'),
    (m) => caixa(m[0], m[0].length === 2 ? 'as' : 'a'), 'Depois dessa preposição, use apenas o artigo, sem crase.');
  // Só com pedido determinado. Em «resposta a solicitações» e «resposta a uma solicitação» não há artigo definido.
  regra('crase-solicitacao', 'Crase em resposta a pedido identificado',
    ['Em atenção a solicitação do interessado.', 'Em atenção à solicitação do interessado.'],
    R('(?<=' + A + 'em' + E + '(?:atenção|resposta)' + E + ')a(?=' + E + '(?:solicitação|notificação)' + E +
      '(?:d[oa]s?' + E + '\\p{L}|n[º°][ \\t\\u00a0]*\\d))'),
    (m) => caixa(m[0], 'à'), 'O pedido está identificado. A preposição «a» e o artigo «a» formam «à».');
  regra('crase-medida-em-que', '«À medida em que»', ['À medida em que a obra avança.', 'À medida que a obra avança.'],
    R(A + 'à' + E + 'medida' + E + 'em' + E + 'que' + Z),
    (m) => [caixa(m[0], 'à medida que'), caixa(m[0], 'na medida em que')],
    '«À medida em que» mistura duas expressões: use «à medida que» (proporção) ou «na medida em que» (causa).');
  // "A medida que consta na planta" é substantivo e fica sem crase. Só entram os casos em que a frase seguinte mostra a ideia de proporção.
  regra('crase-medida-que', '«A medida que» sem crase', ['As etapas serão liberadas a medida que forem concluídas.', 'As etapas serão liberadas à medida que forem concluídas.'],
    R(A + 'a(' + E + 'medida' + E + 'que)(?=' + E + '(?:forem|vão' + E + 'sendo|(?:(?:os?|as?)' + E + ')?\\p{L}+' + E + '(?:' +
      lista('avança avançam avançar avançarem evolui evoluem evoluir evoluírem progride progridem progredir progredirem') + '))' + Z + ')'),
    (m) => caixa(m[0][0], 'à') + m[1], 'Crase: a locução que indica proporção é «à medida que».');

  /* ============================ «A nível de» ============================ */
  regra('a-nivel-de', '«A nível de»', ['A nível de município, não há restrição.', 'Em nível de município, não há restrição.'],
    R(A + '[aà]' + E + 'nível' + E + '(d[eoa]s?)' + Z),
    (m, texto) => {
      const base = 'nível ' + m[1].toLowerCase();
      if (/^\s+(?:calçada|passeio|rua|via|solo|terreno|piso|mar|sarjeta|meio-fio|acesso|soleira|pavimento)(?!\p{L})/iu.test(texto.slice(m.index + m[0].length)))
        return caixa(m[0], 'ao ' + base);
      return [caixa(m[0], 'em ' + base), caixa(m[0], 'no âmbito ' + m[1].toLowerCase())];
    }, (m, s) => s.length === 1 ? 'Para indicar a mesma altura, use «ao nível».' : 'Para delimitar o assunto, prefira «em nível de» ou «no âmbito de».');

  /* ============================ Haver e fazer impessoais ============================ */
  const SINGULAR_DE = {
    haviam: 'havia', houveram: 'houve', haverão: 'haverá', haveriam: 'haveria', hajam: 'haja', houvessem: 'houvesse',
    podem: 'pode', devem: 'deve', podiam: 'podia', deviam: 'devia', poderão: 'poderá', deverão: 'deverá', poderiam: 'poderia',
    deveriam: 'deveria', vão: 'vai', iam: 'ia', fazem: 'faz', faziam: 'fazia', farão: 'fará', fariam: 'faria',
  };
  const NUMERAIS = 'um|uma|dois|duas|três|quatro|cinco|seis|sete|oito|nove|dez|onze|doze|quinze|vinte|trinta',
    QUANTOS = '(?:\\d+|' + NUMERAIS + '|alguns|algumas|vári[oa]s|pouc[oa]s|muit[oa]s|uns|umas)',
    TEMPO = '(?:anos?|meses|mês|dias?|semanas?|horas?|minutos?|décadas?)',
    TEMPO_LONGO = '(?:anos?|meses|mês|dias?|semanas?|décadas?)';
  regra('haver-existir', '«Haver» no sentido de existir', ['Haviam muitas pendências no projeto.', 'Havia muitas pendências no projeto.'],
    R(A + '(haviam|houveram|haverão|haveriam|hajam|houvessem)(?=' + E + '(?:\\d+|' + NUMERAIS + '|' +
      lista(`muit[oa]s vári[oa]s divers[oa]s algumas alguns pouc[oa]s outr[oa]s tant[oa]s inúmer[oa]s erros pendências irregularidades
        divergências problemas falhas exigências inconsistências documentos dúvidas pessoas casos motivos razões indícios condições
        vagas diferenças alterações`) + ')' + Z + ')'),
    (m) => caixa(m[0], SINGULAR_DE[m[1].toLowerCase()]),
    (m, s) => '«Haver» no sentido de existir fica no singular: «' + s[0].toLowerCase() + '».');
  regra('haver-auxiliar', '«Devem haver», «podem haver»', ['Devem haver duas vagas de garagem.', 'Deve haver duas vagas de garagem.'],
    R(A + '(podem|devem|podiam|deviam|poderão|deverão|poderiam|deveriam|vão|iam)(' + E + 'haver)' + Z +
      '(?!' + E + '(?:(?:já|também|ainda)' + E + ')?(?:sido|pago|entregue|aceito|impresso|\\p{L}*(?:feito|dito|visto|posto|aberto|escrito)|\\p{L}+[aií]do)' + Z + ')'),
    (m) => caixa(m[0], SINGULAR_DE[m[1].toLowerCase()]) + m[2],
    (m, s) => '«Haver» no sentido de existir é impessoal: «' + s[0].toLowerCase() + '».');
  // Só com "que" ou "desde" depois: "os servidores fazem 30 dias de curso" é outro verbo fazer.
  regra('fazer-tempo', '«Fazer» indicando tempo', ['Fazem dois anos que a obra parou.', 'Faz dois anos que a obra parou.'],
    R(A + '(fazem|faziam|farão|fariam)(?=' + E + '(?:(?:quase|mais' + E + 'de|cerca' + E + 'de|exatamente|aproximadamente)' + E + ')?' +
      QUANTOS + E + TEMPO_LONGO + E + '(?:que|desde)' + Z + ')'),
    (m) => caixa(m[0], SINGULAR_DE[m[1].toLowerCase()]),
    (m, s) => '«Fazer» indicando tempo fica no singular: «' + s[0].toLowerCase() + '».');

  /* ============================ «Há» e «a» com tempo ============================ */
  const COM_TEMPO = R('(?:' + A + TEMPO + '|' + A + 'tempos?)' + Z, 'iu'),
    NAO_E_LUGAR = '(?!' + E + 'd[eoa]s?' + Z + ')'; // "atrás do muro" é lugar
  regra('ha-atras', '«Há … atrás»', ['O alvará venceu há dois anos atrás.', 'O alvará venceu há dois anos.'],
    R(A + '(há(?:' + E + '[\\p{L}\\d]+){1,4}?)' + E + 'atrás' + Z + NAO_E_LUGAR),
    (m) => (COM_TEMPO.test(m[1]) ? m[1] : null),
    'Redundância: «há» já indica tempo passado. Tire o «atrás».');
  regra('a-atras', '«A … atrás»', ['O projeto foi aprovado a dois anos atrás.', 'O projeto foi aprovado há dois anos.'],
    R(A + 'a(' + E + QUANTOS + E + TEMPO + ')' + E + 'atrás' + Z + NAO_E_LUGAR),
    (m) => caixa(m[0][0], 'há') + m[1], 'Tempo passado pede «há»: «há dois anos».');
  regra('a-muito-tempo', '«A muito tempo»', ['A obra está parada a muito tempo.', 'A obra está parada há muito tempo.'],
    R('(?<!' + A + '(?:daqui|dali|hoje|agora)' + E + ')' + A + 'a(' + E + '(?:muito|pouco|algum|bastante)' + E + 'tempo)' + Z + NAO_E_LUGAR),
    (m) => caixa(m[0][0], 'há') + m[1], 'Tempo passado pede «há»: «há muito tempo».');
  regra('a-tempo-passado', '«A» no lugar de «há»', ['O processo foi protocolado a 3 meses.', 'O processo foi protocolado há 3 meses.'],
    R('(?<=' + A + '(?:' + lista(`protocolad[oa]s? aprovad[oa]s? emitid[oa]s? expedid[oa]s? concluíd[oa]s? construíd[oa]s? vencid[oa]s?
      realizad[oa]s? apresentad[oa]s? iniciad[oa]s? paralisad[oa]s? parad[oa]s? pendentes? irregular(?:es)? expirou expiraram venceu venceram ocorreu ocorreram`) + ')' + E + ')a(' + E + QUANTOS + E +
      TEMPO + ')' + Z + '(?!' + E + '(?:d[eoa]s?|atrás)' + Z + ')'),
    (m) => 'há' + m[1], 'Tempo passado pede «há»: «há dois anos».');
  regra('daqui-ha', '«Daqui há»', ['O prazo vence daqui há 30 dias.', 'O prazo vence daqui a 30 dias.'],
    R(A + '(daqui|dali)(' + E + ')há' + Z), (m) => m[1] + m[2] + 'a', 'Tempo futuro ou distância pede «a»: «daqui a».');

  /* ============================ Mas / mais, mal / mau, onde / aonde ============================ */
  regra('mais-mas', '«Mais» no lugar de «mas»', ['Apresentou o projeto, mais não anexou a ART.', 'Apresentou o projeto, mas não anexou a ART.'],
    R('(?<=[,;]' + E + ')mais(?=' + E + '(não|sim|também)' + Z + ')'),
    (m, texto) => {
      // "não só …, mais também" é o erro; "quanto mais …, mais também …" é correto.
      if (m[1].toLowerCase() === 'também' && !/(?:não|nao)\s+(?:só|apenas|somente)(?![\p{L}])[^.!?\n]*$/iu.test(texto.slice(0, m.index))) return null;
      return caixa(m[0], 'mas');
    }, '«Mais» indica quantidade. A ideia de oposição pede «mas».');
  regra('mas-mais', '«Mas» no lugar de «mais»', ['O prazo é de mas ou menos 30 dias.', 'O prazo é de mais ou menos 30 dias.'],
    R(A + 'mas(?=' + E + 'ou' + E + 'menos' + Z + ')|(?<=' + A + 'cada' + E + 'vez' + E + ')mas' + Z +
      '|(?<=' + A + '(?:o|a|os|as)' + E + ')mas(?=' + E + '(?:breve|rápid[oa]|cedo|tardar|próxim[oa]|importante|adequad[oa]|indicad[oa])' + Z + ')' +
      // "não é de 15, mas de 30 dias" está certo: aqui só depois de palavra que pede quantidade.
      '|(?<=' + A + '(?:há|faz|por|com|possui|tem|durante|após|são|foram|contém|totalizando)' + E + ')mas(?=' + E + 'de' + E + '(?:\\d+|' + NUMERAIS + ')' + Z + ')' +
      '|(?<=' + A + 'sem' + E + ')mas(?=' + E + '(?:para' + E + 'o' + E + 'momento|delongas)' + Z + ')' +
      '|(?<=' + A + 'nada' + E + ')mas(?=' + E + '(?:a' + E + '(?:declarar|acrescentar|tratar|opor|exigir|relatar|informar)|havendo|para' + E + 'o' + E + 'momento)' + Z + ')'),
    (m) => caixa(m[0], 'mais'), '«Mas» indica oposição. A ideia de quantidade pede «mais».');
  regra('mau-mal', '«Mau» antes de particípio', ['O telhado está mau conservado.', 'O telhado está mal conservado.'],
    R(A + 'mau(' + E + '(?:' + lista(`executad dimensionad conservad instalad posicionad elaborad acabad projetad construíd localizad
      iluminad ventilad calculad redigid formulad preenchid sinalizad planejad resolvid fixad assentad impermeabilizad compactad
      apresentad representad cotad definid interpretad utilizad usad aproveitad distribuíd orientad informad vedad nivelad alinhad
      ajustad feit`) + ')[oa]s?)' + Z),
    (m) => caixa(m[0].slice(0, 3), 'mal') + m[1], '«Mau» é o contrário de «bom». Antes de particípio use «mal» (contrário de «bem»).');
  // Só depois de artigo ou preposição: "eu mal uso", "mal tempo houve" são o advérbio.
  regra('mal-mau', '«Mal» antes de substantivo', ['O imóvel está em mal estado.', 'O imóvel está em mau estado.'],
    R('(?<=' + A + '(?:o|do|de|em|no|ao|um|pelo|por|seu|esse|este|com|sob)' + E + ')mal(' + E + '(?:' + lista(`estado uso funcionamento cheiro
      desempenho exemplo aspecto comportamento gosto resultado hábito negócio atendimento dimensionamento posicionamento acabamento
      aproveitamento planejamento sinal caráter momento humor jeito pagador`) + '))' + Z),
    (m) => caixa(m[0].slice(0, 3), 'mau') + m[1], '«Mal» é o contrário de «bem». Antes de substantivo use «mau» (contrário de «bom»).');
  regra('aonde-onde', '«Aonde» com lugar fixo', ['Indicar o lote aonde está a edificação.', 'Indicar o lote onde está a edificação.'],
    R(A + 'aonde(?=' + E + '(?:se' + E + ')?(?:' + lista(`está estão estava estavam encontra encontram encontra-se encontram-se fica ficam
      consta constam localiza localizam situa situam existe existem há havia mora moram reside residem funciona funcionam`) + ')' + Z + ')'),
    (m) => caixa(m[0], 'onde'), '«Aonde» indica movimento (a + onde). Para lugar fixo use «onde».');

  /* ============================ Palavras e locuções trocadas ============================ */
  // Maiúscula no meio da palavra ("deNovo", "oQue") é nome de arquivo ou de programa, não engano de escrita.
  const simples = (id, nome, exemplo, fonte, certo, mensagem) =>
    regra(id, nome, exemplo, R(A + '(?:' + fonte + ')' + Z),
      (m) => (/^.[\p{Ll}\s-]*$/u.test(m[0]) || m[0] === m[0].toUpperCase() ? caixa(m[0], certo) : null), mensagem);
  simples('afim-de', '«Afim de»', ['Juntar a matrícula afim de comprovar a posse.', 'Juntar a matrícula a fim de comprovar a posse.'],
    'afim(?=' + E + 'de' + Z + ')', 'a fim', 'Para indicar finalidade escreve-se separado: «a fim de».');
  simples('apartir', '«Apartir»', ['Apartir desta data.', 'A partir desta data.'], 'apartir', 'a partir', 'Escreve-se separado: «a partir».');
  simples('concerteza', '«Concerteza»', ['Concerteza houve erro.', 'Com certeza houve erro.'], 'concerteza|comcerteza', 'com certeza', 'Escreve-se separado: «com certeza».');
  simples('porisso', '«Porisso»', ['Porisso o pedido foi indeferido.', 'Por isso o pedido foi indeferido.'], 'porisso', 'por isso', 'Escreve-se separado: «por isso».');
  simples('derrepente', '«Derrepente»', ['Derrepente a obra parou.', 'De repente a obra parou.'], 'derr?epente', 'de repente', 'Escreve-se separado: «de repente».');
  simples('denovo', '«Denovo»', ['Apresentar denovo a planta.', 'Apresentar de novo a planta.'], 'denovo', 'de novo', 'Escreve-se separado: «de novo».');
  simples('devolta', '«Devolta»', ['O processo veio devolta.', 'O processo veio de volta.'], 'devolta', 'de volta', 'Escreve-se separado: «de volta».');
  simples('porenquanto', '«Porenquanto»', ['Porenquanto não há pendências.', 'Por enquanto não há pendências.'], 'porenquanto', 'por enquanto', 'Escreve-se separado: «por enquanto».');
  simples('oque', '«Oque»', ['Informar oque será demolido.', 'Informar o que será demolido.'], 'oque', 'o que', 'Escreve-se separado: «o que».');
  simples('envez', '«Envez»', ['Usar telha cerâmica envez de fibrocimento.', 'Usar telha cerâmica em vez de fibrocimento.'], 'envez', 'em vez', 'Escreve-se separado: «em vez de».');
  simples('encima', '«Encima de»', ['A caixa fica encima da laje.', 'A caixa fica em cima da laje.'],
    'encima(?=' + E + 'd[eoa]s?' + Z + ')', 'em cima', 'Escreve-se separado: «em cima de».');
  simples('em-baixo', '«Em baixo de»', ['O reservatório fica em baixo da escada.', 'O reservatório fica embaixo da escada.'],
    'em' + E + 'baixo(?=' + E + 'd[eoa]s?' + Z + ')', 'embaixo', 'Escreve-se junto: «embaixo de».');
  regra('a-ver', '«Haver» no lugar de «a ver»', ['A exigência não tem nada haver com o recuo.', 'A exigência não tem nada a ver com o recuo.'],
    R('(?<=' + A + '(?:nada|tudo|tem|têm|tinha|tinham|ter|tendo)' + E + ')(?:a' + E + ')?haver(?=' + E + 'com' + Z + ')'),
    () => 'a ver', 'Para dizer que uma coisa se relaciona com outra use «a ver»: «nada a ver».');
  simples('menas', '«Menas»', ['Apresentar menas pranchas.', 'Apresentar menos pranchas.'], 'menas', 'menos', '«Menos» não varia: não existe «menas».');
  simples('meio-dia-e-meio', '«Meio-dia e meio»', ['Atendimento até meio-dia e meio.', 'Atendimento até meio-dia e meia.'],
    'meio-dia' + E + 'e' + E + 'meio', 'meio-dia e meia', 'É meio-dia e meia (hora): «meia» concorda com «hora».');
  // No meio da oração, «que o fiscal haja visto» pode ser o verbo ver.
  const INICIO_ORACAO = '(?<=(?:^|[,;:.!?\\n])[ \\t\\u00a0]*)';
  regra('haja-visto', '«Haja visto»', ['Haja visto o parecer anterior.', 'Haja vista o parecer anterior.'],
    R(INICIO_ORACAO + 'haja' + E + 'visto' + Z),
    (m) => m[0].slice(0, -1) + (m[0].endsWith('O') ? 'A' : 'a'), 'A locução não varia: «haja vista».');
  // Após um prazo ou no início da oração. «Parecer sobre pena de multa» trata de um assunto.
  regra('sobre-pena', '«Sobre pena de»', ['Corrigir em 30 dias, sobre pena de arquivamento.', 'Corrigir em 30 dias, sob pena de arquivamento.'],
    R('(?:' + INICIO_ORACAO + '|(?<=' + A + TEMPO + '(?:' + E + '(?:úteis|corridos))?' + E + '))' +
      'sobre(?=' + E + 'pena' + E + 'de' + E + '(?:' + lista(`arquivamento indeferimento multa embargo cancelamento nulidade caducidade perda
        suspensão demolição interdição autuação notificação sanção sanções responsabilização aplicação não ser ter`) + ')' + Z + ')'),
    (m) => caixa(m[0], 'sob'), 'A expressão é «sob pena de».');
  regra('perca-perda', '«Perca» no lugar de «perda»', ['Houve perca do prazo.', 'Houve perda do prazo.'],
    R('(?<=' + A + '(?:a|da|na|uma|sem|em|com|houve|haverá|de|pela|por)' + E + ')perca(?=' + E + '(?:d[eoa]s?|total|parcial)' + Z + ')(?!' + E + 'de' + E + 'vista)'),
    () => 'perda', '«Perca» é do verbo perder (que ele perca). O substantivo é «perda».');
  simples('seje', '«Seje»', ['Caso seje necessário.', 'Caso seja necessário.'], 'seje', 'seja', 'A forma correta é «seja».');
  simples('esteje', '«Esteje»', ['Caso esteje em desacordo.', 'Caso esteja em desacordo.'], 'esteje', 'esteja', 'A forma correta é «esteja».');
  const FORMAS = { interviu: 'interveio', interviram: 'intervieram', manteu: 'manteve', manteram: 'mantiveram', deteu: 'deteve', obteu: 'obteve', proporam: 'propuseram' };
  regra('verbo-irregular', 'Verbo irregular', ['O fiscal interviu na obra.', 'O fiscal interveio na obra.'],
    R(A + '(' + Object.keys(FORMAS).join('|') + ')' + Z), (m) => caixa(m[0], FORMAS[m[1].toLowerCase()]),
    (m, s) => 'A forma correta do verbo é «' + s[0].toLowerCase() + '».');
  regra('descriminar', '«Descriminar» no lugar de «discriminar»', ['Áreas descriminadas no quadro.', 'Áreas discriminadas no quadro.'],
    R(A + 'descrimin(ad[oa]s?|ar|ação|ações|ando|a|am|ou|e|em)' + Z), (m) => caixa(m[0], 'discrimin' + m[1].toLowerCase()),
    '«Descriminar» é deixar de considerar crime. Para detalhar ou listar use «discriminar».');
  regra('comprimento-cumprimento', '«Comprimento» no lugar de «cumprimento»', ['Comprovar o comprimento das exigências.', 'Comprovar o cumprimento das exigências.'],
    R(A + 'comprimento(?=' + E + '(?:d[eoa]s?|às?|aos?)' + E + '(?:' + lista(`exigências? prazos? normas? legislação leis? condicionantes?
      determinaç(?:ão|ões) obrigaç(?:ão|ões) requisitos? disposto notificaç(?:ão|ões) despacho decreto regulamento pendências?
      solicitaç(?:ão|ões) ordem ordens contrato termo acordo`) + '|código' + E + '(?:civil|sanitário|tributário|ambiental|de' + E + '(?:obras|posturas|defesa)))' + Z + ')'),
    (m) => caixa(m[0], 'cumprimento'), '«Comprimento» é medida. Para atender a uma obrigação use «cumprimento».');
  regra('cumprimento-comprimento', '«Cumprimento» no lugar de «comprimento»', ['Cotar o cumprimento da rampa.', 'Cotar o comprimento da rampa.'],
    R(A + 'cumprimento(?=' + E + 'd[eoa]s?' + E + '(?:' + lista(`lote terreno parede fachada rampa viga corredor muro testada vaga laje escada
      calçada tubulação tubo barra peça sala pilar degrau patamar passeio meio-fio`) + ')' + Z + ')'),
    (m) => caixa(m[0], 'comprimento'), '«Cumprimento» é o ato de cumprir. A medida é «comprimento».');
  regra('obedecer-a', 'Regência de «obedecer»', ['O projeto deve obedecer o recuo mínimo.', 'O projeto deve obedecer ao recuo mínimo.'],
    R(A + '((?:des)?obede(?:cer|cerá|cerão|ce|cem|ceu|ceram|cendo|ça|çam|cia|ciam))(' + E + ')(os?|as|a(?=' + E + 'legislação' + E + 'vigente' + Z + '))(?=' + E + '\\p{L})'),
    (m) => {
      const artigo = m[3].toLowerCase();
      const forma = artigo.startsWith('a') ? 'à' + artigo.slice(1) : 'a' + artigo;
      return m[1] + m[2] + (m[0] === m[0].toUpperCase() ? forma.toUpperCase() : forma);
    }, (m, s) => 'Regência: quem obedece, obedece «a» algo. Use «' + s[0].toLowerCase() + '».');

  /* ============================ Concordância de artigo e substantivo ============================ */
  // singular[/plural]:gênero (m, f ou x = serve aos dois). Só substantivos comuns do despacho; a regra não tenta adivinhar outros.
  const SUBSTANTIVOS = `projeto:m planta:f documento:m exigência:f lote:m área:f prancha:f processo:m requerimento:m alvará:m licença:f
    taxa:f cota:f medida:f parede:f janela:f porta:f vaga:f pavimento:m recuo:m afastamento:m índice:m terreno:m imóvel/imóveis:m
    edificação/edificações:f construção/construções:f obra:f escada:f rampa:f calçada:f fachada:f cobertura:f garagem/garagens:f
    unidade:f sala:f dormitório:m banheiro:m cozinha:f norma:f lei:f artigo:m item/itens:m anexo:m memorial/memoriais:m quadro:m
    tabela:f carimbo:m assinatura:f matrícula:f certidão/certidões:f declaração/declarações:f proprietário:m dimensão/dimensões:f
    informação/informações:f correção/correções:f pendência:f irregularidade:f divergência:f observação/observações:f legenda:f
    detalhe:m cômodo:m ambiente:m eixo:m abertura:f instalação/instalações:f vistoria:f etapa:f prazo:m dia:m mês/meses:m ano:m
    cópia:f página:f parâmetro:m desenho:m elevação/elevações:f laje:f viga:f pilar/pilares:m muro:m piso:m telhado:m reservatório:m
    fossa:f sumidouro:m rede:f ligação/ligações:f fato:m atraso:m erro:m excesso:m descumprimento:m tamanho:m zoneamento:m
    parecer/pareceres:m pedido:m protocolo:m problema:m motivo:m tipo:m volume:m aumento:m acréscimo:m desnível/desníveis:m uso:m
    número:m despacho:m relatório:m cálculo:m croqui:m levantamento:m registro:m responsável/responsáveis:x requerente:x
    profissional/profissionais:x nota:f nível/níveis:m medição/medições:f solicitação/solicitações:f alteração/alterações:f
    análise:f aprovação/aprovações:f regularização/regularizações:f legislação/legislações:f situação/situações:f
    localização/localizações:f implantação/implantações:f ocupação/ocupações:f ventilação/ventilações:f iluminação/iluminações:f
    circulação/circulações:f numeração/numerações:f descrição/descrições:f especificação/especificações:f condição/condições:f
    documentação/documentações:f tubulação/tubulações:f fundação/fundações:f demolição/demolições:f ampliação/ampliações:f reforma:f
    testada:f divisa:f quadra:f rua:f avenida:f inscrição/inscrições:f zona:f faixa:f altura:f largura:f profundidade:f distância:f
    inclinação/inclinações:f declividade:f capacidade:f quantidade:f finalidade:f atividade:f propriedade:f responsabilidade:f
    necessidade:f possibilidade:f conformidade:f`;
  const NOMES = new Map(); // forma em minúsculas → { g, n, s, p }
  for (const item of SUBSTANTIVOS.trim().split(/\s+/)) {
    const [formas, g] = item.split(':'),
      [s, p = s + 's'] = formas.split('/');
    NOMES.set(s, { g, n: 's', s, p });
    NOMES.set(p, { g, n: 'p', s, p });
  }
  // Determinantes sem ambiguidade. O "a" sozinho fica de fora: pode ser preposição ("referente a plantas", "sujeito a projeto").
  const FAMILIAS = [
    ['o', 'a', 'os', 'as'], ['um', 'uma', 'uns', 'umas'], ['do', 'da', 'dos', 'das'], ['no', 'na', 'nos', 'nas'], ['ao', 'à', 'aos', 'às'],
    ['pelo', 'pela', 'pelos', 'pelas'], ['este', 'esta', 'estes', 'estas'], ['esse', 'essa', 'esses', 'essas'],
    ['aquele', 'aquela', 'aqueles', 'aquelas'], ['seu', 'sua', 'seus', 'suas'], ['nosso', 'nossa', 'nossos', 'nossas'],
    ['meu', 'minha', 'meus', 'minhas'], ['algum', 'alguma', 'alguns', 'algumas'], ['nenhum', 'nenhuma', null, null],
    ['outro', 'outra', 'outros', 'outras'], [null, null, 'muitos', 'muitas'], [null, null, 'vários', 'várias'],
    [null, null, 'diversos', 'diversas'], [null, null, 'dois', 'duas'],
  ];
  const DETERMINANTES = new Map(); // forma → { g, n, familia }
  for (const familia of FAMILIAS)
    familia.forEach((forma, i) => {
      if (!forma || (forma === 'a' && familia[0] === 'o')) return;
      DETERMINANTES.set(forma, { g: i % 2 ? 'f' : 'm', n: i > 1 ? 'p' : 's', familia });
    });
  const NUMERAIS_SEM_GENERO = ['três', 'quatro', 'cinco', 'seis', 'sete', 'oito', 'nove', 'dez', '2', '3', '4', '5', '6', '7', '8', '9', '10'];
  const ANTES_DE_QUANTIDADE = /^(?:analisad[oa]s|apresentad[oa]s|solicitad[oa]s|exigid[oa]s|apresentar|anexar|juntar|conferir|indicar|demarcar|cotar|possui|contém|existem|há)$/iu;
  for (const numeral of NUMERAIS_SEM_GENERO) DETERMINANTES.set(numeral, { g: 'x', n: 'p', familia: null });
  DETERMINANTES.set('cada', { g: 'x', n: 's', familia: null });
  const formaDe = (d, g, n) => (d.familia ? d.familia[(n === 'p' ? 2 : 0) + (g === 'f' ? 1 : 0)] : null);
  // "o", "os", "as" e "nos" também são pronomes. Depois destas palavras é quase sempre pronome: "que as planta", "não os documento".
  const ANTES_DE_PRONOME = new Set(lista(`eu ele ela você que não se já também quem lhe me te nunca sempre onde quando como porque
    pois enquanto caso conforme talvez só apenas`).split('|'));
  // Substantivos que também são verbo na terceira pessoa ("o fiscal as vistoria", "a prefeitura os taxa"): com "o/os/as/nos" só entram
  // quando a palavra anterior mostra que ali cabe um artigo.
  const TAMBEM_VERBO = new Set(lista(`planta plantas cota cotas taxa taxas obra obras reforma reformas vistoria vistorias nota notas porta
    portas legenda legendas tabela tabelas divisa divisas quadra quadras cozinha cozinhas vaga vagas`).split('|'));
  const ANTES_DE_ARTIGO = R('^(?:' + lista(`de em com para por sobre entre sem conforme segundo após até contra desde perante sob durante
    mediante exceto salvo inclusive todos todas ambos ambas e ou mas nem`) + '|\\p{L}+(?:[aei]r|ndo|m|ou|eu|iu))$', 'iu');
  // "Rua Três lote 5", "bloco dois sala 3": o numeral é nome, não quantidade.
  const ROTULOS = new Set(lista(`rua avenida av alameda travessa rodovia via quadra qd lote lt bloco item artigo art sala pavimento número
    nº casa apartamento apto loja km linha página folha prancha anexo tabela quadro figura nível eixo etapa fase zona setor`).split('|'));
  const PAR = R(A + '(' + [...DETERMINANTES.keys()].join('|') + ')(' + E + ')(' + [...NOMES.keys()].join('|') + ')(?![\\p{L}\\p{N}_(/]|[-.][\\p{L}\\p{N}])');
  regraLivre('concordancia', 'Concordância de artigo e substantivo', ['Corrigir os projeto apresentados.', 'Corrigir os projetos apresentados.'],
    (texto) => {
      const achados = [];
      for (const m of texto.matchAll(PAR)) {
        const det = m[1].toLowerCase(),
          d = DETERMINANTES.get(det),
          nome = NOMES.get(m[3].toLowerCase());
        const genero = d.g !== 'x' && nome.g !== 'x' && d.g !== nome.g,
          numero = d.n !== nome.n;
        if (!genero && !numero) continue;
        // Substantivo com inicial maiúscula é nome próprio ("da Construções Modelo Ltda.", "a aba do Imóveis"). Tudo em maiúsculas é título.
        if (m[3] !== m[3].toLowerCase() && !(m[3] === m[3].toUpperCase() && m[1] === m[1].toUpperCase())) continue;
        const anterior = /([\p{L}\p{N}º°]+)[ \t\u00a0]+$/u.exec(texto.slice(Math.max(0, m.index - 40), m.index))?.[1] || '';
        // Um algarismo pode ser número de lote, de prancha ou a parte decimal de uma medida.
        if (/^\d/u.test(det) && !ANTES_DE_QUANTIDADE.test(anterior)) continue;
        // O verbo plural confirma o artigo em «verificar se os projeto foram entregues».
        const sujeitoPlural = /^(?:os|as)$/.test(det) && numero &&
          /^[ \t\u00a0]+(?:são|eram|foram|serão|sejam|estão|estavam|estejam|devem|deverão|podem)(?!\p{L})/iu.test(texto.slice(m.index + m[0].length));
        if (!sujeitoPlural && /^(?:os?|as|nos)$/.test(det)) {
          if (ANTES_DE_PRONOME.has(anterior.toLowerCase())) continue;
          if (TAMBEM_VERBO.has(m[3].toLowerCase()) && anterior && !ANTES_DE_ARTIGO.test(anterior)) continue;
        }
        if (!d.familia || d.familia[2] === 'dois') {
          if (ROTULOS.has(anterior.toLowerCase()) || (anterior && m[1][0] !== m[1][0].toLowerCase())) continue;
        }
        const g = nome.g === 'x' ? d.g : nome.g,
          crase = /^às?$/.test(det),
          sugestoes = [];
        // 1) o determinante acompanha o substantivo escrito; 2) o substantivo acompanha o número do determinante.
        const comNome = formaDe(d, g, nome.n) ?? (numero ? null : det),
          comDeterminante = numero ? (d.familia ? formaDe(d, g, d.n) : det) : null;
        if (comNome) sugestoes.push(caixa(m[1], comNome) + m[2] + m[3]);
        if (comDeterminante) {
          const novo = caixa(m[1], comDeterminante) + m[2] + caixa(m[3], d.n === 'p' ? nome.p : nome.s);
          if (d.n === 'p') sugestoes.unshift(novo);
          else sugestoes.push(novo);
        }
        // "devido à pendências", "devido à problemas": o mais provável é a preposição sozinha.
        if (crase && nome.n === 'p') sugestoes.splice(0, sugestoes.length, caixa(m[1], 'a') + m[2] + m[3], caixa(m[1], formaDe(d, g, 'p')) + m[2] + m[3]);
        if (!sugestoes.length) continue;
        const unicas = [...new Set(sugestoes)];
        achados.push({
          de: m.index, ate: m.index + m[0].length, sugestoes: unicas,
          mensagem: crase && nome.n === 'p' ? 'Crase: «' + det + '» não combina com «' + m[3].toLowerCase() + '». Use «' + unicas[0].toLowerCase() + '».'
            : crase && genero ? 'Crase: «' + m[3].toLowerCase() + '» é palavra masculina. Use «' + unicas[0].toLowerCase() + '».'
            : 'Concordância: «' + det + '» e «' + m[3].toLowerCase() + '» não combinam em ' +
              (genero && numero ? 'gênero e número' : genero ? 'gênero' : 'número') + '.',
        });
      }
      return achados;
    });

  // Sujeito simples no início do período. Só considerar o núcleo conhecido e, opcionalmente, um complemento nominal.
  // «As áreas do lote estão» concorda com «áreas». Não adivinhar a estrutura de coordenações ou inversões.
  const VERBOS = [['está', 'estão'], ['foi', 'foram'], ['será', 'serão'], ['deve', 'devem'], ['pode', 'podem'], ['precisa', 'precisam']];
  const SUJEITO = R('(?:^|(?<=[.!?\\n])[ \\t\\u00a0]+)([oa]s?)' + E + '(\\p{L}+)(?:' + E + 'd([oa]s?)' + E + '(\\p{L}+))?' +
    E + '(' + VERBOS.flat().join('|') + ')' + Z, 'gimu');
  function concordam(artigo, substantivo) {
    const nome = NOMES.get(substantivo.toLowerCase()), det = artigo.toLowerCase();
    return nome && (nome.g === 'x' || nome.g === (det[0] === 'a' ? 'f' : 'm')) && nome.n === (det.length === 1 ? 's' : 'p');
  }
  regraLivre('concordancia-verbal', 'Concordância do verbo com o sujeito', ['As plantas está no processo.', 'As plantas estão no processo.'],
    (texto) => {
      const achados = [];
      for (const m of texto.matchAll(SUJEITO)) {
        const [, artigo, nucleo, complemento, nome, verbo] = m;
        if (!concordam(artigo, nucleo) || (nome && !concordam(complemento, nome))) continue;
        const par = VERBOS.find((formas) => formas.includes(verbo.toLowerCase()));
        if (!par) continue;
        const correto = par[artigo.length - 1];
        if (verbo.toLowerCase() === correto) continue;
        const ate = m.index + m[0].length;
        achados.push({
          de: ate - verbo.length, ate, sugestoes: [caixa(verbo, correto)],
          mensagem: 'O verbo deve concordar com «' + nucleo.toLowerCase() + '». Use «' + correto + '».',
        });
      }
      return achados;
    }, { frase: true });

  // Formas frequentes em exigências. Só intervir com os dois lados identificados.
  regra('necessario-feminino', 'Concordância de «necessário»', ['É necessário a vistoria.', 'É necessária a vistoria.'],
    R('(?<=' + A + '(?:é|será)' + E + ')necessário(?=' + E + 'a' + E + '(?:' +
      lista('apresentação indicação assinatura comprovação entrega juntada correção regularização aprovação vistoria emissão autorização retificação') + ')' + Z + ')'),
    (m) => caixa(m[0], 'necessária'), 'Com o artigo «a», o adjetivo concorda com o substantivo feminino. Use «necessária».');
  regra('infinitivo-modal', 'Infinitivo após «dever» ou «poder»', ['Deve apresenta a planta.', 'Deve apresentar a planta.'],
    R('(?<=' + A + '(?:deve|devem|deverá|deverão|pode|podem)' + E + ')(?:' +
      lista('apresenta informa indica comprova anexa solicita corrige entrega regulariza demonstra identifica retifica') + ')(?=' + E + '(?:os?|as?|um|uma)' + Z + ')'),
    (m) => caixa(m[0], m[0].toLowerCase() === 'corrige' ? 'corrigir' : m[0].toLowerCase() + 'r'),
    (m, s) => 'A segunda forma verbal fica no infinitivo. Use «' + s[0].toLowerCase() + '».');
  regra('estar-sem-acento', 'Verbo «está» sem acento', ['A planta esta incompleta.', 'A planta está incompleta.'],
    R('(?<=(?:^|[.!?\\n])[ \\t\\u00a0]*[oa]' + E + '(?:' +
      lista('anotação planta projeto documento requerimento levantamento matrícula certidão declaração informação medida cota quadro obra desenho') + ')' + E +
      ')esta(?=' + E + '(?:(?:in)?(?:corret[oa]|complet[oa]|adequad[oa])|(?:ir)?regular)' + Z + ')'),
    (m) => caixa(m[0], 'está'), 'O verbo «estar» leva acento nesta forma. Use «está».');
  const PARTICIPIO = R(INICIO_ORACAO + '([oa]s?)' + E + '(\\p{L}+)' + E + '(devem?|podem?)' + E + 'ser' + E +
    '((?:demarcad|indicad|corrigid|apresentad|cotad|informad|anexad|identificad|comprovad|regularizad)[oa]s?)' + Z);
  regraLivre('concordancia-participio', 'Concordância do particípio', ['As vagas devem ser demarcado.', 'As vagas devem ser demarcadas.'],
    (texto) => {
      const achados = [];
      for (const m of texto.matchAll(PARTICIPIO)) {
        const [, artigo, nucleo, verbo, forma] = m;
        if (!concordam(artigo, nucleo) || /m$/iu.test(verbo) !== (artigo.length === 2)) continue;
        const esperado = forma.toLowerCase().replace(/[oa]s?$/u, artigo.toLowerCase());
        if (esperado === forma.toLowerCase()) continue;
        const ate = m.index + m[0].length;
        achados.push({
          de: ate - forma.length, ate, sugestoes: [caixa(forma, esperado)],
          mensagem: 'O particípio deve concordar com «' + nucleo.toLowerCase() + '». Use «' + esperado + '».',
        });
      }
      return achados;
    });

  /* ============================ Pleonasmos ============================ */
  const PLEONASMOS = [
    ['elo' + E + 'de' + E + 'ligação', 'elo'], ['conclus(?:ão|ões)' + E + 'fina(?:l|is)', primeira],
    // Em obra, o acabamento final é uma fase distinta do provisório.
    ['acabamentos?' + E + 'fina(?:l|is)(?=' + E + 'd[oa]' + E + '(?:texto|redação|relatório)' + Z + ')', primeira],
    // Uma construção também é um anexo: «o anexo junto à divisa». Com «junto com», a expressão liga dois termos.
    ['(?:(?<=' + A + '(?:segue|seguem)' + E + ')anex[oa]s?|anex(?:ar|ad[oa]s?|ou|aram))' + E + 'junt[oa]s?' +
      '(?!' + E + '(?:com|a|ao|aos|às?)' + Z + ')(?=$|[.,;:!?]|' + E + '\\p{L})', primeira],
    ['anex(?:[oa]s?|ar|ad[oa]s?|ou|aram)' + E + 'junt[oa]s?(?=' + E + '(?:aos?' + E + '(?:processo|autos|pedido|requerimento)|à' + E + '(?:petição|documentação))' + Z + ')', primeira],
    // "Desce para baixo da laje" indica o lugar de chegada e não é pleonasmo: por isso o NAO_E_LUGAR.
    ['sub(?:ir|iu|indo|iram|a|am|irá)' + E + 'para' + E + 'cima' + Z + NAO_E_LUGAR, primeira],
    ['desc(?:er|eu|endo|eram|e|em|erá)' + E + 'para' + E + 'baixo' + Z + NAO_E_LUGAR, primeira],
    ['entr(?:ar|ou|ando|aram|a|am|ará)' + E + 'para' + E + 'dentro' + Z + NAO_E_LUGAR, primeira],
    ['sa(?:ir|iu|indo|íram|i|em|irá)' + E + 'para' + E + 'fora' + Z + NAO_E_LUGAR, primeira],
    ['repet(?:ir|iu|indo|iram|e|em|irá)' + E + '(?:de' + E + 'novo|novamente)', primeira], ['reincid(?:ir|iu|indo|iram|e|em|irá)' + E + 'novamente', primeira],
    ['retorn(?:ar|ou|ando|aram|a|am|ará)' + E + 'de' + E + 'volta', primeira],
    // «Depois da vistoria» e «antes que a obra comece» fixam o momento da ação.
    ['adi(?:ar|ou|ando|aram|a|am|ará|ad[oa]s?)' + E + 'para' + E + 'depois(?!' + E + '(?:d[eoa]s?|que)' + Z + ')', primeira],
    ['antecip(?:ar|ou|ando|aram|a|am|ará|ad[oa]s?)' + E + 'para' + E + 'antes(?!' + E + '(?:d[eoa]s?|que)' + Z + ')', primeira],
    ['(?:prev(?:er|iu|endo|ê|eem|isto|ista)|planej(?:ar|ou|ando|aram|a|am|ad[oa]s?))' + E + 'antecipadamente', primeira],
    ['erário' + E + 'público', 'erário'], ['consenso' + E + 'geral', 'consenso'], ['certeza' + E + 'absoluta', 'certeza'],
    ['fatos?' + E + '(?:rea(?:l|is)|verídicos?)', primeira], ['ambos' + E + 'os' + E + 'dois', 'ambos'], ['ambas' + E + 'as' + E + 'duas', 'ambas'],
    ['metades' + E + 'iguais', 'metades'], ['(?:razão|motivo)' + E + 'é' + E + 'porque', (m) => m.replace(/porque$/i, 'que')],
    ['interlig(?:ar|ou|ando|aram|a|am|ad[oa]s?)' + E + 'entre' + E + 'si', primeira], ['máxim[oa]' + E + 'de' + E + 'até', (m) => m.replace(/[ \t\u00a0]+até$/i, '')],
    ['tod[oa]s' + E + '(?:foram|são)' + E + 'unânimes', (m) => caixa(m, m.replace(/^\p{L}+[ \t\u00a0]+/u, ''))],
  ];
  regra('pleonasmo', 'Pleonasmo', ['A escada é o elo de ligação entre os pavimentos.', 'A escada é o elo entre os pavimentos.'],
    R(A + '(?:' + PLEONASMOS.map(([fonte], i) => '(?<p' + i + '>' + fonte + ')').join('|') + ')' + Z),
    (m) => {
      const certo = PLEONASMOS[PLEONASMOS.findIndex((_, k) => m.groups['p' + k] !== undefined)][1];
      return typeof certo === 'function' ? certo(m[0]) : caixa(m[0], certo);
    }, (m, s) => 'Pleonasmo: a ideia já está dita. Basta «' + s[0].toLowerCase() + '».');

  /* ============================ Palavra repetida, espaços e pontuação ============================ */
  // O menu inclui uma letra de cada lado do espaço. Não separar o par UTF-16 de um caractere vizinho.
  function comLaterais(texto, inicio, fim, troca, mensagem) {
    let de = Math.max(0, inicio - 1);
    if (de && /[\uDC00-\uDFFF]/u.test(texto[de]) && /[\uD800-\uDBFF]/u.test(texto[de - 1])) de--;
    const ate = Math.min(texto.length, fim + (texto.codePointAt(fim) > 0xffff ? 2 : 1));
    return { de, ate, inicio, fim, sugestoes: [texto.slice(de, inicio) + troca + texto.slice(fim, ate)], mensagem };
  }
  // O F7 usa os mesmos achados. Resolver a pontuação repetida antes do espaço logo após o sinal.
  regra('pontuacao-repetida', 'Pontuação repetida', ['Apresentar a matrícula,, a ART e o RRT.', 'Apresentar a matrícula, a ART e o RRT.'],
    /([,;])\1+|(?<!\.)\.\.(?!\.)/g,
    (m, texto) => m[0][0] + (/^\p{L}/u.test(texto.slice(m.index + m[0].length)) ? ' ' : ''), 'Pontuação repetida.', { basica: true });
  regra('palavra-repetida', 'Palavra repetida', ['Apresentar a planta de de situação.', 'Apresentar a planta de situação.'],
    R(A + '(\\p{L}+)[ \\t\\u00a0]+\\1' + Z),
    (m, texto) => {
      const [a, b] = m[0].split(/[ \t\u00a0]+/);
      // Letras soltas são rótulos ("blocos A a C", "5 m m"); só "a a", "e e" e "o o" são engano certo.
      if (a.length === 1 && !(a === b && /^[aeo]$/.test(a))) return null;
      // Caixa diferente só vale no começo da frase ("De de acordo"); no meio dela, "Rosa rosa" pode ser nome e cor.
      if (a !== b && !(b === b.toLowerCase() && a === b[0].toUpperCase() + b.slice(1) && /(?:^|[.!?:]\s+|\n\s*)$/.test(texto.slice(Math.max(0, m.index - 4), m.index)))) return null;
      if (['se', 'já', 'logo'].includes(a.toLowerCase())) return null;
      return a;
    }, (m, s) => 'Palavra repetida: «' + s[0].toLowerCase() + '» aparece duas vezes seguidas.', { basica: true });
  regraLivre('espaco-duplo', 'Espaço duplo', ['A área  total do lote.', 'A área total do lote.'], (texto) =>
    [...texto.matchAll(/(?<=[^\s])[ \u00a0]{2,}(?=[^\s,.;:!?])/g)].map((m) =>
      comLaterais(texto, m.index, m.index + m[0].length, ' ', 'Espaço duplo: basta um espaço entre as palavras.')), { basica: true });
  regraLivre('espaco-antes-pontuacao', 'Espaço antes da pontuação', ['Apresentar a ART , o RRT e a matrícula.', 'Apresentar a ART, o RRT e a matrícula.'], (texto) =>
    [...texto.matchAll(/(?<=[^\s])[ \u00a0]+(?=[,.;:!?](?:[\s"”»)\]]|$))/gm)].map((m) =>
      comLaterais(texto, m.index, m.index + m[0].length, '', 'Espaço sobrando antes da pontuação.')), { basica: true });
  regraLivre('falta-espaco', 'Falta de espaço depois da pontuação', ['Apresentar a ART,o RRT e a matrícula.', 'Apresentar a ART, o RRT e a matrícula.'], (texto) => {
    const achados = [];
    // Vírgula e afins seguidos de letra; ponto final entre palavra em minúsculas e palavra com inicial maiúscula ("cotas.Falta").
    for (const m of texto.matchAll(/[,;:!?](?=\p{L})|(?<=\p{Ll}{2})\.(?=\p{Lu}\p{Ll})/gu)) {
      achados.push(comLaterais(texto, m.index, m.index + 1, m[0] + ' ', 'Falta um espaço depois da pontuação.'));
    }
    return achados;
  }, { basica: true });

  /* ============================ Minúscula depois de ponto final ============================ */
  const ABREVIATURAS = new Set(lista(`art arts n nº n° inc al fl fls p pp pág págs av r rod est trav pç jd res cond ed bl ap apto sl lj cj
    qd lt km dr dra drs sr sra srs srta eng engª arq prof profa profª ex exmo exma ilmo ilma obs ref cf vide v seg segs ss aprox máx
    mín min max ltda cia ind com dept depto sec séc resp téc reg insc mat proc prot req doc docs esp gov adm mun fed etc hab pav pavto
    térr sup inf dir esq c d tb jan fev mar abr mai jun jul ago set out nov dez h hs hrs m cm mm un und tot qtd qtde tel cel fone cap
    tít núm vol par cód cx e i ie eg pg ob id op cit ibid anex apres anál repres numer respons`).split('|'));
  // Palavras curtas que de fato terminam frases. As outras de até três letras podem ser abreviatura e ficam sem aviso.
  const CURTAS_COMUNS = new Set(lista('é há já lá não sim bem mal ali aí cá só vez mês ano dia lei uso rua luz gás pé ele ela nós').split('|'));
  /** O ponto depois desta palavra pode ser de abreviatura? Na dúvida, sim: a regra só fala quando o ponto é final com certeza. */
  function pareceAbreviatura(antes) {
    const base = antes.toLowerCase();
    if (ABREVIATURAS.has(base) || ABREVIATURAS.has(base.replace(/[º°ª]+$/, ''))) return true;
    if (/^\p{N}+$/u.test(antes) || /^\p{L}$/u.test(antes)) return true; // "1. apresentar", "a. corrigir", iniciais
    const letras = antes.replace(/[^\p{L}]/gu, '');
    if (letras !== antes) return false; // "m²", "12h30", "5A": fim de frase
    if (letras.length >= 2 && antes === antes.toUpperCase()) return false; // sigla (RRT, IPTU): palavra inteira
    if (letras.length <= 3 && !CURTAS_COMUNS.has(base)) return true;
    // Palavra cortada ("proj.", "resid.", "constr."): em português quase nenhuma palavra termina nestas consoantes, nem em duas consoantes.
    if (/[bcdfghjknpqtvwyç]$/.test(base)) return true;
    return /[^aeiouáéíóúâêôãõàü][rlsmzx]$/.test(base);
  }
  regraLivre('minuscula-apos-ponto', 'Minúscula depois de ponto final', ['Falta a matrícula. apresentar o documento.', 'Falta a matrícula. Apresentar o documento.'],
    (texto, opcoes) => {
      const achados = [];
      for (const m of texto.matchAll(/([\p{L}\p{N}º°ª²³%]+)(["”»)\]]?)([.!?])(["”»)\]]?)[ \t\u00a0]+(\p{Ll}[\p{L}\p{N}-]*)/gu)) {
        const [, antes, , sinal, fecha, palavra] = m,
          inicio = m.index + m[0].length - palavra.length,
          fim = inicio + palavra.length,
          depois = texto.slice(fim, fim + 2);
        if (opcoes.cursor === fim) continue; // a palavra ainda está sendo digitada
        if (fecha) continue; // o ponto é da citação e a frase de fora continua: o aviso "Aprovado." fica no canto
        // Alíneas ("a) apresentar"), abreviaturas ("p. ex."), endereços e arquivos ficam como estão.
        if (/^\p{Ll}$/u.test(palavra) && /^[).]/.test(depois)) continue;
        if (/^(?:www|https?|ftp)$/i.test(palavra) || depois[0] === '@' || /^[.:]\S/.test(depois)) continue;
        if (ABREVIATURAS.has(palavra) && depois[0] === '.') continue;
        if (sinal === '.' && (pareceAbreviatura(antes) || (m.index > 0 && texto[m.index - 1] === '.'))) continue; // "S.A. e"
        achados.push({
          de: inicio, ate: fim, sugestoes: [palavra[0].toUpperCase() + palavra.slice(1)],
          mensagem: 'Depois de ponto final a frase começa com maiúscula.',
        });
      }
      return achados;
    }, { frase: true });

  /* ============================ Parênteses e aspas sem par ============================ */
  function comVizinha(texto, i, depois, mensagem) {
    // O sinal sozinho é um alvo pequeno demais: marca também a palavra de dentro.
    let de = i, ate = i + 1;
    if (depois) {
      const m = /^.[ \t\u00a0]*[\p{L}\p{N}]+/u.exec(texto.slice(i));
      if (m) ate = i + m[0].length;
    } else {
      const m = /[\p{L}\p{N}]+[ \t\u00a0]*$/u.exec(texto.slice(0, i));
      if (m) de = m.index;
    }
    return { de, ate, inicio: i, fim: i + 1, sugestoes: [], mensagem };
  }
  // Quem abriu o parêntese ou as aspas e ainda está digitando depois deles não precisa de aviso.
  const aindaDigitando = (opcoes, i) => typeof opcoes.cursor === 'number' && opcoes.cursor > i;
  regraLivre('parentese-sem-par', 'Parêntese sem par', ['Apresentar a planta (escala 1:100.', 'Apresentar a planta (escala 1:100).'], (texto, opcoes) => {
    const abertos = [],
      achados = [];
    for (const m of texto.matchAll(/[()]/g)) {
      if (m[0] === '(') abertos.push(m.index);
      else if (abertos.length) abertos.pop();
      // "a) apresentar", "1) corrigir", "II) juntar": marcador de alínea, não parêntese esquecido.
      else if (!/(?:^|[\s;:,.(])(?:\p{L}|\d{1,2}|[ivxIVX]{1,4})$/u.test(texto.slice(Math.max(0, m.index - 6), m.index))) {
        achados.push(comVizinha(texto, m.index, false, 'Parêntese fechado sem ter sido aberto.'));
      }
    }
    for (const i of abertos) {
      if (aindaDigitando(opcoes, i)) continue;
      achados.push(comVizinha(texto, i, true, 'Parêntese aberto e não fechado.'));
    }
    return achados;
  }, { basica: true });
  regraLivre('aspas-sem-par', 'Aspas sem par', ['Usar o carimbo "Aprovado no projeto.', 'Usar o carimbo "Aprovado" no projeto.'], (texto, opcoes) => {
    const achados = [];
    // Aspas depois de número podem ser polegadas ou segundos (4", 20°15'30"): só avisa quando a conta não fecha de nenhum jeito.
    const retas = [...texto.matchAll(/"/g)].map((m) => m.index),
      semMedida = retas.filter((i) => !/\d/.test(texto[i - 1] || ''));
    if (retas.length % 2 && semMedida.length % 2) {
      const i = semMedida.at(-1);
      if (!aindaDigitando(opcoes, i)) {
        achados.push(comVizinha(texto, i, /^"[\p{L}\p{N}]/u.test(texto.slice(i, i + 3)), 'Aspas sem par: faltou abrir ou fechar.'));
      }
    }
    for (const [abre, fecha] of ['“”', '«»']) {
      const abertos = [];
      for (const m of texto.matchAll(new RegExp('[' + abre + fecha + ']', 'g'))) {
        if (m[0] === abre) abertos.push(m.index);
        else if (abertos.length) abertos.pop();
        else if (!(fecha === '”' && /\d/u.test(texto[m.index - 1]))) {
          achados.push(comVizinha(texto, m.index, false, 'Aspas fechadas sem terem sido abertas.'));
        }
      }
      for (const i of abertos) {
        if (aindaDigitando(opcoes, i)) continue;
        achados.push(comVizinha(texto, i, true, 'Aspas abertas e não fechadas.'));
      }
    }
    return achados;
  });

  /* ============================ Verificação ============================ */
  // Proteger o identificador, não a frase inteira. Em «planta.Final.pdf.Corrigir», o último ponto é da frase.
  const ENDERECO = /^(?:(?:https?|ftp|file):\/\/|www\.|mailto:|[a-z]:[\\/]|\\\\|\.{1,2}[\\/]|\/|[\p{L}\d_.-]+[\\/])|^[^@]+@[^@]+\.[^@]+$/iu;
  const ARQUIVO = /\.(?:pdf|dwg|dxf|ifc|dgn|rvt|docx?|odt|xlsx?|ods|csv|txt|zip|rar|png|jpe?g|tiff?|kml|kmz|shp|geojson|rpmvni)(?=$|[.,;:!?)\]])/iu;
  function trechosTecnicos(texto) {
    const protegido = new Uint8Array(texto.length);
    for (const m of texto.matchAll(/[^\s<>"“”«»]+/gu)) {
      const token = m[0].replace(/^[([{]+/u, '');
      const endereco = ENDERECO.test(token), arquivo = endereco ? null : ARQUIVO.exec(token);
      if (!arquivo && !endereco) continue;
      const inicio = m.index + m[0].length - token.length;
      let tamanho = arquivo ? arquivo.index + arquivo[0].length : token.length;
      while (tamanho && /[.,;:!?)\]}]/u.test(token[tamanho - 1])) tamanho--;
      protegido.fill(1, inicio, inicio + tamanho);
    }
    return protegido;
  }

  /** Devolve os achados do texto, em ordem: [{ regra, de, ate, mensagem, sugestoes }].
      opcoes.desligadas: Set com ids de regras desligadas.
      opcoes.frases === false: campo curto (nome, número, data), sem as regras de começo de frase.
      opcoes.cursor: posição do cursor no texto, para não avisar sobre o que ainda está sendo digitado. */
  function verificar(texto, opcoes = {}) {
    if (typeof texto !== 'string' || !texto.trim()) return [];
    if (!/\p{M}/u.test(texto)) return verificarTexto(texto, opcoes);
    // Colagens podem separar letra e acento. A seleção e o cursor do Editor usam índices UTF-16 do original.
    const origem = [];
    let composto = '';
    for (const m of texto.matchAll(/\P{M}\p{M}*|\p{M}+/gu)) {
      const parte = m[0].normalize('NFC');
      for (let i = 0; i < parte.length; i++) origem.push(m.index + i);
      composto += parte;
    }
    origem.push(texto.length);
    const cursor = typeof opcoes.cursor === 'number' ? origem.findIndex((i) => i >= opcoes.cursor) : undefined;
    return verificarTexto(composto, { ...opcoes, cursor }).map((a) => ({ ...a, de: origem[a.de], ate: origem[a.ate] }));
  }
  function verificarTexto(texto, opcoes) {
    const achados = [];
    let protegido, ocupado, ordem = 0;
    // As regras vêm da mais específica para a mais geral: quando duas marcam o mesmo trecho, fica a primeira.
    // Os vizinhos só ampliam o alvo do clique. Para conflito e proteção de identificadores, vale o miolo [inicio, fim).
    const livre = (inicio, fim) => {
      protegido ??= trechosTecnicos(texto);
      // Consultar só os caracteres do achado, sem percorrer novamente a lista inteira a cada ocorrência.
      ocupado ??= new Uint16Array(texto.length);
      for (let i = inicio; i < fim; i++) if (protegido[i] || (ocupado[i] && ocupado[i] !== ordem)) return false;
      ocupado.fill(ordem, inicio, fim);
      return true;
    };
    for (const r of regras) {
      ordem++;
      if (opcoes.desligadas?.has(r.id) || (r.frase && opcoes.frases === false)) continue;
      if (r.buscar) {
        for (const { inicio, fim, ...a } of r.buscar(texto, opcoes)) {
          if (livre(inicio ?? a.de, fim ?? a.ate)) achados.push({ regra: r.id, ...a });
        }
        continue;
      }
      r.padrao.lastIndex = 0;
      for (const m of texto.matchAll(r.padrao)) {
        const s = typeof r.sugestao === 'function' ? r.sugestao(m, texto) : r.sugestao;
        if (s === null || s === undefined) continue;
        const sugestoes = (Array.isArray(s) ? s : [s]).filter((x) => x !== m[0]);
        if (!sugestoes.length) continue;
        const achado = {
          regra: r.id, de: m.index, ate: m.index + m[0].length,
          mensagem: typeof r.mensagem === 'function' ? r.mensagem(m, sugestoes) : r.mensagem, sugestoes,
        };
        if (livre(achado.de, achado.ate)) achados.push(achado);
      }
    }
    return achados.sort((a, b) => a.de - b.de || a.ate - b.ate);
  }

  const api = {
    verificar,
    /** As regras entregues: { id, nome, exemplo: [errado, certo], basica, frase }. */
    regras: regras.map(({ id, nome, exemplo, basica, frase }) => ({ id, nome, exemplo, basica: !!basica, frase: !!frase })),
    nomeDaRegra: (id) => regras.find((r) => r.id === id)?.nome || id,
  };
  if (typeof module === 'object' && module.exports) module.exports = api;
  else raiz.GramaticaDespacho = api;
})(typeof globalThis === 'object' ? globalThis : this);
