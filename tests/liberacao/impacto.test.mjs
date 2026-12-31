import { test } from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { join, resolve } from 'node:path';
import { tmpdir } from 'node:os';
import { mkdtempSync, writeFileSync, renameSync, rmSync } from 'node:fs';
import { catalogo, diferencas, planejar } from '../../tools/impacto.mjs';

const base = 'build-20261212012029';
const repo = resolve(import.meta.dirname, '../..');
const c = catalogo(repo);
const plano = (...arquivos) => planejar(c,{base,arquivos});
test('o pacote PDF.js e o manifesto passam pela conferência de legislação', () => {
    for (const nome of ['VERSAO.json','build/pdf.min.mjs','web/pdf_viewer.css'])
        assert.ok(plano('src/Pmvni.Legislacao/web/pdfjs/'+nome).bundles.includes('legislacao'), nome);
});
test('verifica as páginas sob demanda antes de qualquer cenário que navegue nos módulos', () => {
    for (const p of [planejar(c, {base, arquivos:[], completa:true}), plano('src/Pmvni.App/MainWindow.Paginas.cs')])
        assert.deepEqual(p.cenarios.slice(0,2), ['abertura','paginas']);
});
test('o módulo nativo testa contas, comandos, instalação e integração com os avisos', () => {
    for (const caminho of ['App/Correio/PaginaCorreio.xaml', 'Correio/Transporte/CorreioMailKit.cs',
        'App/MainWindow.Correio.cs', 'Revisao/Pastas/AnexosDoCorreio.cs', 'App/Logica/NotificacoesWindows.cs',
        'App/Logica/ComponentesDoKit.cs']) {
        const p = plano('src/Pmvni.' + caminho);
        assert.ok(p.cenarios.includes('correio'), caminho);
        assert.ok(p.cenarios.includes('correio-integracao'), caminho);
        assert.ok(projetos(p).includes('Correio'), caminho);
        assert.ok(projetos(p).includes('Revisao'), caminho);
    }
    const completa = planejar(c, {base, arquivos:[], completa:true});
    assert.ok(completa.cenarios.includes('correio-integracao'));
    assert.ok(projetos(completa).includes('Correio'));
});

const classes = p => p.dotnet.flatMap(t => t.classes);
const projetos = p => p.dotnet.map(t => t.projeto.split('/').at(-1).split('.')[1]);

test('a janela de aprendizado e andamento participa da entrega e das mudanças pertinentes', () => {
    for (const arq of ['App/MainWindow.Conhecimento.cs', 'App/MainWindow.HistoricoDasRevisoes.cs', 'App/MainWindow.CapturaAprendizado.cs',
        'App/Paginas/PaginaNovoRelatorio.ChatGpt.cs', 'Agentes/PrevisaoDoPlugin.cs', 'Agentes/MonitorAnaliseChatGpt.cs',
        'Agentes/IndicadoresPorVersao.cs', 'Revisao/Aprendizado/CentralDeConhecimento.cs'])
        assert.ok(plano('src/Pmvni.' + arq).janelas.includes('aprendizado'), arq);
    assert.ok(planejar(c, {base, arquivos:[], completa:true}).janelas.includes('aprendizado'));
    assert.ok(!plano('src/Pmvni.App/MainWindow.WhatsApp.cs').janelas.includes('aprendizado'));
});

test('importação de anexos verifica a lista e a extração em uma janela isolada', () => {
    for (const arquivo of ['App/Controles/LinhaCategoriaAnexos.xaml', 'App/Controles/LinhaCategoriaAnexos.xaml.cs',
        'App/MainWindow.NovoRelatorio.cs', 'App/MainWindow.CapturaAnexos.cs', 'App/Paginas/PaginaNovoRelatorio.xaml',
        'Revisao/Pastas/Compactados.cs', 'Revisao/Pastas/Arquivamento.cs']) {
        const p = plano('src/Pmvni.' + arquivo);
        assert.ok(p.janelas.includes('anexos'), arquivo);
        const revisao = p.dotnet.find(t => t.projeto.includes('Pmvni.Revisao.Testes'));
        assert.ok(revisao && (!revisao.classes.length || revisao.classes.includes('CompactadosTestes')), arquivo);
    }
    assert.ok(planejar(c, {base, arquivos:[], completa:true}).janelas.includes('anexos'));
    assert.ok(!plano('src/Pmvni.App/MainWindow.WhatsApp.cs').janelas.includes('anexos'));
});

test('a janela de andamento do despacho confere o cancelamento ao mudar tela, fluxo ou captura', () => {
    for (const arq of ['Paginas/PaginaNovoDespacho.xaml', 'Paginas/PaginaNovoDespacho.xaml.cs',
        'MainWindow.NovoDespacho.cs', 'MainWindow.CapturaEditor.cs'])
        assert.ok(plano('src/Pmvni.App/' + arq).janelas.includes('progresso'), arq);
    assert.ok(planejar(c, {base, arquivos:[], completa:true}).janelas.includes('progresso'));
    assert.ok(!plano('src/Pmvni.App/MainWindow.WhatsApp.cs').janelas.includes('progresso'));
});

test('a lista e o salvamento de rascunhos exercitam o despacho e os controles da faixa', () => {
    for (const arquivo of ['Logica/RascunhosGuardados.cs', 'Despachos/ListaRascunhos.xaml',
        'Despachos/ListaRascunhos.xaml.cs', 'MainWindow.RascunhosDespacho.cs']) {
        const p = plano('src/Pmvni.App/' + arquivo);
        const revisao = p.dotnet.find(t => t.projeto.includes('Pmvni.Revisao.Testes'));
        assert.ok(revisao && (!revisao.classes.length || revisao.classes.includes('RascunhosDespachoTestes')), arquivo);
        assert.ok(p.cenarios.includes('despacho') && p.cenarios.includes('edicao'), arquivo);
        assert.ok(p.python.includes('tests/despachos/editor_web.py'), arquivo);
    }
});

test('alterações no instalador selecionam a simulação da instalação em PowerShell', () => {
    for (const arquivo of ['tools/instalar.ps1','tools/instalar.cmd','tests/liberacao/instalador.ps1'])
        assert.ok(plano(arquivo).node.includes('tests/liberacao/instalador.test.mjs'), arquivo);
});

test('mudanças na leitura do processo verificam o diálogo e os dados que chegam à planilha', () => {
    for (const arquivo of ['App/Acompanhamento/DetectorProcesso.cs','App/MainWindow.EditarProcesso.cs',
        'Acompanhamento/DadosDoProcesso.cs','Revisao/Pastas/Processos.cs']) {
        const p = plano('src/Pmvni.' + arquivo);
        assert.ok(p.janelas.includes('editar-processo'), arquivo);
        assert.ok(classes(p).some(t => t.includes('DetectorProcessoTestes')), arquivo);
    }
    assert.ok(planejar(c, {base, arquivos:[], completa:true}).janelas.includes('editar-processo'));
    assert.ok(!plano('src/Pmvni.App/MainWindow.WhatsApp.cs').janelas.includes('editar-processo'));
});

test('a precisão é verificada também ao mudar apenas o indicador da janela', () => {
    for (const arquivo of ['App/Logica/VereditoDaLinha.cs', 'Revisao/RecalculoLinha.cs', 'Revisao/ContaIndice.cs']) {
        const p = plano('src/Pmvni.' + arquivo);
        assert.ok(classes(p).some(t => t.includes('PrecisaoIndicesTestes')), arquivo);
    }
});


test('a entrega verifica o leitor de leis nas mensagens, índices e controles que ele usa', () => {
    for (const arquivo of ['src/Pmvni.Legislacao/AcervoLegislacao.cs', 'src/Pmvni.App/Legislacao/SessaoLegislacao.cs',
        'src/Pmvni.App/MainWindow.LeituraPadronizada.cs', 'src/Pmvni.App/MainWindow.ListaLeis.cs',
        'src/Pmvni.App/MainWindow.CapturaLeis.cs', 'web/paginador/src/legislacao/leitor.ts']) {
        assert.ok(plano(arquivo).janelas.includes('leis'), arquivo);
    }
    assert.ok(planejar(c, {base, arquivos:[], completa:true}).janelas.includes('leis'));
    assert.ok(!plano('src/Pmvni.App/MainWindow.WhatsApp.cs').janelas.includes('leis'));
});


test('a entrega confere na janela a fila de gravação em planilha fictícia', () => {
    for (const arquivo of ['Acompanhamento/GravadorPlanilha.cs', 'App/MainWindow.Acompanhamento.cs',
        'App/MainWindow.EditarProcesso.cs', 'App/Paginas/PaginaAcompanhamento.xaml']) {
        assert.ok(plano('src/Pmvni.' + arquivo).janelas.includes('acompanhamento'), arquivo);
    }
    assert.ok(planejar(c, {base, arquivos:[], completa:true}).janelas.includes('acompanhamento'));
    assert.ok(!plano('src/Pmvni.App/MainWindow.WhatsApp.cs').janelas.includes('acompanhamento'));
});

test('Git inclui origem e destino de renomeação, índice, edição e arquivo novo com acento', t => {
    const pasta = mkdtempSync(join(tmpdir(), 'pmvni-delta-'));
    t.after(() => rmSync(pasta,{recursive:true, force:true}));
    const git = (...args) => execFileSync('git',args,{cwd:pasta, windowsHide:true});
    const gravar = (f,s) => writeFileSync(join(pasta,f),s);
    git('init','-q');
    gravar('antes.cs','texto');
    gravar('Directory.Build.props','<Version>6.8.0</Version>');
    git('add','.');
    git('-c','user.name=Teste','-c','user.email=teste@example.invalid','-c','commit.gpgsign=false','commit','-qm','base');
    git('tag',base);
    renameSync(join(pasta,'antes.cs'),join(pasta,'depois.cs'));
    git('add','.');
    gravar('ação nova.cs','novo');
    gravar('Directory.Build.props','<Version>6.8.1</Version>');
    assert.deepEqual(diferencas(pasta), {base, soVersao:true, arquivos:['Directory.Build.props','antes.cs','ação nova.cs','depois.cs'].sort()});
    gravar('Directory.Build.props','<LangVersion>latest</LangVersion>');
    assert.equal(diferencas(pasta).soVersao,false);
});

test('o emissor confere marcas, navegação entre PDFs e encerramento na janela do executável', () => {
    for (const arquivo of ['App/Despachos/JanelaAprovacao.cs', 'App/Logica/LoteAprovacao.cs',
            'App/VigiaDoSeletor.cs', 'App/Perguntas.cs',
            'App/MainWindow.Aprovacao.cs', 'Revisao/Despachos/CarimboAprovado.cs', 'Revisao/Despachos/ObservacaoPrancha.cs']) {
        const p = plano('src/Pmvni.' + arquivo);
        assert.ok(p.janelas.includes('aprovacao'), arquivo);
    }
    assert.ok(!plano('src/Pmvni.App/MainWindow.WhatsApp.cs').janelas.includes('aprovacao'));
});

test('só versão, documentação e notas não acionam cenários funcionais', () => {
    const p = planejar(c,{base,arquivos:['Directory.Build.props','CHANGELOG.md','README.md'],soVersao:true});
    assert.deepEqual([p.dotnet,p.node,p.python,p.cenarios],[[],[],[],['abertura']]);
});

test('a página e a sessão do Gemini verificam a navegação e o WebView do Editor', () => {
    for (const arquivo of ['MainWindow.PaginaGemini.cs', 'MainWindow.GeminiWeb.cs']) {
        const p = plano('src/Pmvni.App/' + arquivo);
        assert.ok(p.cenarios.includes('comandos') && p.cenarios.includes('sites'), arquivo);
        for (const classe of ['FaixasTestes', 'TrilhoTestes', 'PesquisaGeralTestes'])
            assert.ok(classes(p).includes(classe), arquivo + ' · ' + classe);
    }
});

test('o atendimento do WhatsApp verifica os comandos, o motor integrado e o tema sem abrir o perfil', () => {
    assert.ok(!planejar(c,{base,arquivos:[],completa:true}).cenarios.includes('atendimento-whatsapp'));
    for (const arquivo of ['Recursos/tema-whatsapp.css', 'Recursos/atendimento-whatsapp.js', 'Logica/FotoAvisoWhatsApp.cs',
        'MainWindow.AtendentesWhatsApp.cs', 'MainWindow.AtendimentoWhatsApp.cs', 'MainWindow.OpcoesAtendimento.cs',
        'MainWindow.AtendimentoAutoteste.cs', 'Controles/FaixaDeOpcoes.Atendimento.cs']) {
        const p = plano('src/Pmvni.App/' + arquivo);
        assert.deepEqual(p.node, ['tests/visor/atendimento-whatsapp.test.cjs', 'tests/visor/foto-whatsapp.test.cjs',
            'tests/visor/tema-whatsapp.test.cjs'], arquivo);
        assert.deepEqual(projetos(p), ['Revisao'], arquivo);
        assert.ok(classes(p).includes('CopiaExtensaoWhatsAppTestes'), arquivo);
        assert.ok(classes(p).includes('FotoAvisoWhatsAppTestes'), arquivo);
        const cenarios = arquivo.startsWith('Controles/') ? ['abertura','comandos','baloes'] : ['abertura','comandos'];
        assert.deepEqual(p.cenarios, cenarios, arquivo);
        assert.deepEqual(p.python,[], arquivo);
    }
});

test('regressões de interface e imóveis exercitam o executável e as pontes', () => {
    const completo = planejar(c,{base,arquivos:[],completa:true});
    for (const [arquivo,cenario] of [
        ['Controles/Baloes.cs','baloes'], ['Controles/AreaDeAvisos.cs','avisos'],
        ['MainWindow.Imoveis.cs','imoveis'], ['Sites/ScriptsSites.cs','imoveis'],
        ['Logica/EvidenciasPdf.cs','pdf']
    ]) {
        assert.ok(completo.cenarios.includes(cenario), cenario);
        assert.ok(plano('src/Pmvni.App/' + arquivo).cenarios.includes(cenario), arquivo);
    }
});

test('avisos do Windows e WhatsApp verificam o contador e o trilho', () => {
    for (const arquivo of ['NotificacoesWindows.cs', 'MainWindow.WhatsApp.cs', 'Logica/PendenciasWhatsApp.cs']) {
        const p = plano('src/Pmvni.App/' + arquivo);
        assert.ok(classes(p).includes('PendenciasWhatsAppTestes'));
        assert.ok(classes(p).includes('TrilhoTestes'));
    }
});

test('CAD inclui o projeto nativo fora da solução e as pontes no navegador', () => {
    const p = plano('src/Pmvni.App/Cad/DocumentoCad.cs');
    assert.ok(projetos(p).includes('Cad'));
    assert.ok(classes(p).includes('LeituraCadTestes'));
    assert.ok(classes(p).includes('ParametrosZonaCadTestes'));
    assert.ok(p.node.includes('tests/cad/conferencias.test.cjs'));
    assert.ok(p.cenarios.includes('cad') && !p.cenarios.includes('pdf'));
});
test('consultas ocultas e log acionam os testes dos respectivos módulos', () => {
    for (const arquivo of ['MainWindow.Ged.cs', 'MainWindow.Bci.cs', 'Logica/EsperaGed.cs','Sites/ConsultaGed.cs']) {
        const p = plano('src/Pmvni.App/' + arquivo);
        assert.ok(p.cenarios.includes('sites'), arquivo);
        assert.ok(classes(p).includes('EsperaGedTestes') && classes(p).includes('BciTestes'), arquivo);
        assert.ok(p.node.includes('tests/visor/consulta-ged.test.cjs'), arquivo);
    }
    assert.ok(classes(plano('src/Pmvni.App/RegistroErros.cs')).includes('RegistroErrosTestes'));
});

test('PDF exercita a seleção e o recurso empacotado sem correio ou edição', () => {
    const p = plano('src/Pmvni.App/Recursos/pdf.js');
    assert.deepEqual(p.cenarios,['abertura','comandos','pdfjs','pdf']);
    assert.deepEqual(p.python,['tests/pdf/fluxo_selecao.py']);
    assert.ok(classes(p).includes('PerguntasPdfTestes'));
    assert.deepEqual(p.node,['tests/visor/pranchas-pdf.test.cjs']);
    assert.ok(plano('src/Pmvni.App/Correio/LerPdfEmail.js').node.includes('tests/visor/pdf-email.test.cjs'));
});

test('despacho e relevo incluem os consumidores de HTML, sem reexecutar scripts', () => {
    const p = plano('src/Pmvni.App/Recursos/despacho.html','src/Pmvni.Imoveis/Visor/cena3d.html','tests/visor/relevo-viario.test.cjs');
    assert.ok(p.node.includes('tests/Pmvni.Imoveis.Testes/visor-geometria.cjs'));
    assert.ok(p.node.includes('tests/visor/rolagem-despacho.test.cjs'));
    assert.equal(p.node.filter(n => n.endsWith('relevo-viario.test.cjs')).length,1);
    assert.ok(p.cenarios.includes('despacho'));
    assert.ok(classes(p).includes('TextoRicoTestes'));
});

test('alterações do inventário cobrem a busca e a seleção nas duas vistas', () => {
    for (const nome of ['lugares.js','lugares.json']) {
        const p = plano('src/Pmvni.Imoveis/Visor/'+nome);
        assert.equal(p.node.filter(n => n==='tests/visor/lugares.test.cjs').length,1);
        assert.ok(p.node.includes('tests/visor/mapa2d.test.cjs'));
        assert.ok(p.node.includes('tests/visor/integracao3d.test.cjs'));
        assert.equal(p.completa,false);
    }
});

test('uma classe de teste alterada seleciona apenas a sua classe e outras declaradas no arquivo', () => {
    const p = plano('tests/Pmvni.Revisao.Testes/AjustesTestes.cs');
    assert.deepEqual(classes(p),['AjustesKitTestes','AjustesTestes']);
    assert.deepEqual(projetos(p),['Revisao']);
    assert.deepEqual(p.cenarios,['abertura']);
});

test('fonte compartilhada sem regra segue ProjectReference transitivo e Compile Include', () => {
    const p = plano('src/Pmvni.Arquivos/ArquivoNovo.cs');
    for (const nome of ['Acompanhamento','Agentes','Legislacao','Revisao','Web']) assert.ok(projetos(p).includes(nome));
    assert.ok(!projetos(p).includes('Cad'));
    assert.ok(projetos(plano('src/Pmvni.App/Logica/ListaLegislacao.cs')).includes('Web'));
    assert.ok(projetos(plano('tests/Pmvni.Legislacao.Testes/Ficticios/PdfLegislacaoFicticio.cs')).includes('Web'));
});

test('paginador ativa checagem de tipos, recursos, edição e atalhos', () => {
    const p = plano('web/paginador/src/edicao.ts');
    assert.ok(p.typecheck && classes(p).includes('EdicaoTelaTestes') && classes(p).includes('AtalhosTestes'));
    assert.ok(!p.cenarios.includes('pdf'));
});

test('sem referência, sob demanda ou com mudança global cobre os oito projetos e descarta o brilho', () => {
    for (const p of [planejar(c,{base:null, arquivos:[]}),planejar(c,{base, arquivos:[], completa:true}),plano('Directory.Build.props')]) {
        assert.equal(p.dotnet.length, c.testes.size);
        assert.ok(c.testes.size >= 8);
        assert.ok(!p.cenarios.includes('brilho'));
    }
});

test('nomes de módulos em documentação não disparam execução nem testes do kit', () => {
    const p = plano('docs/auditoria/ui-3.2-processos-despachos.md','docs/Pdf.md','rascunhos/WhatsApp.md');
    assert.deepEqual([p.dotnet,p.node,p.python,p.cenarios],[[],[],[],['abertura']]);
});

test('pesquisa local aciona o projeto que a implementa sem confundir as telas', () => {
    const imoveis = plano('src/Pmvni.Imoveis/DeteccaoPesquisa.cs');
    assert.ok(classes(imoveis).includes('DeteccaoPesquisaTestes'));
    const normas = plano('src/Pmvni.Legislacao/TextoPesquisa.cs');
    assert.ok(classes(normas).includes('IndiceTestes'));
    assert.ok(!classes(normas).includes('PesquisaGeralTestes'));
});

test('correção do índice da 6.8.0 não abre leitor de PDF nem dispara suítes completas', () => {
    const p = plano('src/Pmvni.Legislacao/NormaDoKit.cs','tests/Pmvni.Legislacao.Testes/AcervoTestes.cs');
    assert.deepEqual(projetos(p),['Legislacao','Revisao']);
    assert.ok(classes(p).includes('AcervoTestes'));
    assert.ok(p.dotnet.every(t => t.classes.length));
    assert.deepEqual(p.cenarios,['abertura']);
});

test('JS gerado acompanha o grupo de fontes alterado', () => {
    assert.deepEqual(plano('web/paginador/src/legislacao/leitor.ts').bundles,['legislacao']);
    assert.deepEqual(plano('web/paginador/src/folhas.ts').bundles,['paginador']);
    assert.deepEqual(plano('web/paginador/build.mjs').bundles,['paginador','legislacao','three']);
    assert.deepEqual(plano('web/paginador/package-lock.json').bundles,['paginador','legislacao','three']);
    for (const fonte of ['web/paginador/build-three.mjs','web/paginador/src/visor/three.js',
        'src/Pmvni.Imoveis/Visor/three.min.js','src/Pmvni.Imoveis/Visor/three-LICENSE.txt']) {
        const p = plano(fonte);
        assert.deepEqual(p.bundles,['three'], fonte);
        assert.ok(p.node.includes('tests/visor/ciclo3d.test.cjs'), fonte);
        assert.ok(p.node.includes('tests/visor/palmeiras.test.cjs'), fonte);
    }
    assert.deepEqual(plano('src/Pmvni.App/Recursos/pdf.js').bundles,[]);
});

test('cadastro do QGIS não é CAD e respeita os consumidores do cache', () => {
    const p = plano('src/Pmvni.Imoveis/Cadastro.cs','src/Pmvni.Imoveis/CacheBaseQgis.cs');
    assert.ok(classes(p).includes('CacheBaseQgisTestes'));
    assert.ok(!projetos(p).includes('Cad') && !p.cenarios.includes('cad'));
    assert.ok(classes(p).includes('TerrenoNoMapaTestes'));
    assert.ok(!classes(p).includes('AuditoriaVisorTestes') && !classes(p).includes('BaseRealTestes'));
});

test('o vínculo da figura acompanha as referências, a imagem e a recomposição', () => {
    const p = plano('src/Pmvni.Revisao/LegendaFigura.cs');
    for (const classe of ['FiguraSvgTestes','FigurasTestes','ReferenciasCruzadasTestes','RecomposicaoTestes'])
        assert.ok(classes(p).includes(classe));
    assert.deepEqual(p.cenarios,['abertura','edicao']);
});

test('o motor de interface seleciona a verificação de comandos', () => {
    for (const arquivo of ['Motor.xaml', 'MotorInterface.cs', 'Variantes.xaml', 'Tipografia.xaml', 'Tipografia.cs']) {
        const p = plano('src/Pmvni.App/Interface/' + arquivo);
        assert.ok(p.cenarios.includes('comandos'), arquivo);
    }
});
