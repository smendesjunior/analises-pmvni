// Plano de liberação. Não compila, não altera a árvore e não abre o Editor.
import { execFileSync } from 'node:child_process';
import { existsSync, readFileSync } from 'node:fs';
import { basename, join, posix, matchesGlob, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { inventarioKit, impactoKit } from './impacto-kit.mjs';

const ler = f => readFileSync(f, 'utf8').replace(/^\uFEFF/, '');
const git = (raiz, ...args) => execFileSync('git', ['-C', raiz, ...args],
    { encoding: 'utf8', windowsHide: true, maxBuffer: 32 * 1024 * 1024 });
const unicos = itens => [...new Set(itens)].sort();
const lista = (raiz, ...args) => git(raiz, ...args).split('\0').filter(Boolean);
const semVersao = texto => texto.replace(/<(Version|AssemblyVersion|FileVersion)>[^<]*<\/\1>/g, '').replace(/\r\n/g, '\n');

export function diferencas(raiz) {
    const tags = git(raiz, 'tag', '--merged', 'HEAD', '--list', 'build-*', '--sort=-refname').split(/\r?\n/);
    const base = tags.find(t => /^build-\d{14}$/.test(t)) ?? null;
    // Um diff do estado final inclui índice e árvore. Tratar renomeação como saída + entrada.
    const arquivos = unicos([...lista(raiz, 'diff', '--no-renames', '--name-only', '-z', base ?? 'HEAD', '--'),
        ...lista(raiz, 'ls-files', '-z', '--others', '--exclude-standard')]);
    const props = 'Directory.Build.props';
    const soVersao = !!(base && arquivos.includes(props) && existsSync(join(raiz, props)) &&
        lista(raiz, 'ls-tree', '-z', '--name-only', base, '--', props).length &&
        semVersao(git(raiz, 'show', base + ':' + props)) === semVersao(ler(join(raiz, props))));
    return { base, arquivos, soVersao };
}

export function catalogo(raiz) {
    const listaRepo = lista(raiz, 'ls-files', '-z', '--cached', '--others', '--exclude-standard', '--', 'src', 'tests');
    const arquivos = unicos(listaRepo.filter(f => /(?:\.csproj|\.cs|\.test\.[cm]?js|visor-geometria\.cjs)$/.test(f) && existsSync(join(raiz, f))));
    const projetos = new Map();
    for (const f of arquivos.filter(x => x.endsWith('.csproj'))) {
        const xml = ler(join(raiz, f)).replace(/<!--[\s\S]*?-->/g, '');
        const refs = [], fontes = [];
        for (const [, tipo, include] of xml.matchAll(/<(ProjectReference|Compile)\b[^>]*?\bInclude\s*=\s*["']([^"']+)["']/gi)) {
            for (const nome of include.split(';')) {
                const caminho = posix.join(posix.dirname(f), nome.trim().replaceAll('\\', '/'));
                (tipo.toLowerCase() === 'compile' ? fontes : refs).push(caminho);
            }
        }
        projetos.set(f, { refs, fontes, pasta: posix.dirname(f) + '/' });
    }
    function fechar(f, vistos = new Set()) {
        if (vistos.has(f)) return vistos;
        vistos.add(f);
        const p = projetos.get(f);
        if (!p) throw Error('Referência de projeto ausente: ' + f);
        for (const ref of p.refs) fechar(ref, vistos);
        return vistos;
    }
    const testes = new Map();
    for (const [f, p] of projetos) {
        if (!/^tests\/.*\.Testes\.csproj$/.test(f)) continue;
        const classes = new Map();
        for (const arq of arquivos.filter(x => x.startsWith(p.pasta) && x.endsWith('.cs'))) {
            const texto = ler(join(raiz, arq));
            if (!/\[\s*(?:Xunit\.)?(?:\w*(?:Fact|Theory)|FatoCom\w+)\b/.test(texto)) continue;
            const nomes = [...texto.matchAll(/^\s*public\s+(?:(?:sealed|partial)\s+)*class\s+(\w+)\b/gm)]
                .map(m => m[1]).filter(n => !/(Fixture|Attribute)$|^Colecao/.test(n));
            if (nomes.length) classes.set(arq, nomes);
        }
        testes.set(basename(f).split('.')[1], { projeto:f, classes, pasta:p.pasta,
            deps:[...fechar(f)].map(ref => projetos.get(ref)) });
    }
    if (!testes.size) throw Error('Nenhum projeto de teste encontrado.');
    return { testes, node:arquivos.filter(f => f.startsWith('tests/') && f.endsWith('js')) };
}

// A conferência de construção sob demanda depende da janela ainda não ter navegado.
const cenarios = ['paginas', 'comandos', 'sites', 'agentes', 'consumo', 'edicao', 'despacho', 'correio', 'correio-integracao', 'cad', 'pdfjs', 'pdf', 'avisos', 'baloes', 'imoveis'];
// Relações de comportamento que não aparecem nos ProjectReference (WinUI, recursos e pontes WebView).
// Cada linha associa uma mudança a cenários do pacote, a classes xUnit e a scripts.
const emissorAprovacao = /^src\/(?:Pmvni\.App\/(?:VigiaDoSeletor|Perguntas)\.cs$|.*(?:Aprovacao|PublicacaoPranchas|CarimboAprovado|ObservacaoPrancha|CertificacaoPrancha|GeometriaPrancha|PeticaoDaPrancha))/;
const deteccaoProcesso = /^src\/Pmvni\.(?:App\/(?:Acompanhamento\/DetectorProcesso|MainWindow\.(?:Acompanhamento|(?:Captura)?EditarProcesso))|Acompanhamento\/(?:DadosDoProcesso|FormularioProcesso|GravadorPlanilha)|Revisao\/Pastas\/Processos)\.cs$/i;
const telaAnexos = /^src\/Pmvni\.App\/(?:(?:Controles\/LinhaCategoriaAnexos|Paginas\/PaginaNovoRelatorio)\.xaml(?:\.cs)?|MainWindow\.(?:CapturaAnexos|NovoRelatorio)\.cs)$/i;
const regras = [
    [telaAnexos, 'agentes comandos', {Revisao:/Compactados|Arquivamento|FluxoNovoRelatorio|InterfaceGeral|PadraoInterface/}],
    [/\/(?:PastaDados|LimpezaDeTemporarios|App\.xaml)\.cs$/i, 'edicao', {Revisao:/MigracaoDePerfil|PastasTestes|Ajustes|ParametrosZonaCad/}],
    [deteccaoProcesso, 'comandos', {Acompanhamento:/DeteccaoProcesso|FormularioProcesso|Planilha/,Revisao:/DetectorProcesso|PastasTestes|ConferenciaAutomaticaCad/}],
    [/\/(?:Recalculo(?:Linha|Indices)|VereditoDaLinha|ContaEditavel|ContaIndice|LinhaDeConta)\.cs$/i, 'edicao',
        {Revisao:/PrecisaoIndices|RecalculoLinha|VereditoDaLinha|ContaEditavel|DependenciasIndices|SemIaPorPadrao/}],
    [/\/(?:Baloes|Dicas|FaixaDeOpcoes)\./i, 'baloes', {Revisao:/PadraoInterface/}],
    [/\/(?:AreaDeAvisos|NavegacaoAvisos)\./i, 'avisos', {Revisao:/NavegacaoAvisos/}],
    [/PaginaImoveis|MainWindow\.(?:Imoveis|Visor|Bci)|RelatorioHtml|ScriptsSites/i, 'imoveis', {}],
    [/\/(?:MainWindow\.xaml|App\.xaml|Program\.cs|Estilos\.xaml|Interface\/|Controles\/|IconesModulos|Faixa|Modulos|Glifos\.|ComandosApp|Trilho)/i,
        'comandos', {Revisao:/Faixas|Trilho|Interface|NomesAcessiveis|Atalhos|DicasComandos/}],
    [/Pmvni\.Imoveis\/DeteccaoPesquisa/, '', {Imoveis:/DeteccaoPesquisa|PesquisaTestes/,Revisao:/PesquisaGeral/}],
    [/Pmvni\.Legislacao\/TextoPesquisa/, '', {Legislacao:/Indice|LeituraPadronizada/,Web:/LeitorLegislacao/}],
    [/Pmvni\.App\/.*(?:Pesquisa|Atalhos)/i, 'comandos', {Revisao:/PesquisaGeral|Atalhos/}],
    [/\/(?:.*Ajustes|.*ModelosIa|.*ModeloIaAjuste)/i, 'agentes', {Revisao:/Ajustes|ModelosIa|ModeloIa|PaginaIa|PreDefinicoesModelos/}],
    [/^src\/Pmvni\.App\/MainWindow\.(?:PaginaGemini|GeminiWeb)\.cs$/i, 'comandos sites',
        {Revisao:/Trilho|Faixas|DicasComandos|PesquisaGeral|AjustesOpcoes|Atalhos/}],
    // O autoteste de atendimento exige perfil novo e roda no laboratório de instalação.
    [/WhatsApp|Atendimento|NotificacoesWindows/i, 'comandos', {Revisao:/Trilho|Faixas|WhatsApp/}, /whatsapp/i],
    [/Correio|NotificacoesWindows|ComponentesDoKit|RegrasAtualizacao|NavegacaoAvisos/i, 'correio correio-integracao',
        {Correio:/.*/, Revisao:/Correio|ComponentesDoKit|RegrasAtualizacao|NavegacaoAvisos/}, /correio|pdf-email|liberacao\/impacto\.test/i],
    [/\/Sites\/|PaginaSites|ConfigSites|CofreSites|MainWindow\.(?:Sites|Bci|Ged)|\/Logica\/(?:Bci|EsperaGed)/i,
        'sites', {Revisao:/ConfigSites|EsperaGed|Bci/}, /sites|consulta-ged/i],
    [/\/RegistroErros\.cs$/i, 'despacho', {Web:/RegistroErros|Seguranca/,Revisao:/MensagensDeErro/}],
    [/^src\/Pmvni\.App\/(?:Cad\/|Recursos\/cad[.-]|(?:MainWindow\.|Logica\/|Paginas\/)[^/]*Cad(?!astro))/i, 'cad comandos',
        {Cad:/.*/,Revisao:/ModelosIa|Faixas|CalculadoraCad|PerguntasCad|LeituraCad|ParametrosZonaCad/}, /^tests\/cad\//],
    [/\/(?:MainWindow\.|Catalogo|Pagina|CalculoDaSelecao|Evidencias|(?:Leitura)?Calculadora|Perguntas|Painel)?Pdf|CarimboAprovado/i, 'pdf pdfjs comandos',
        {Revisao:/Pdf|Faixas|ModelosIa/}, /pdf(?!-email)/i],
    [/Pmvni\.Legislacao\/(?:NormaDoKit|AcervoLegislacao|IndiceLegislacao|CatalogoLegislacao)\.cs/i, '',
        {Legislacao:/Acervo|Indice|ConcorrenciaELeitura/, Revisao:/ListaLegislacao/}],
    [/Pmvni\.Verificador\/Argumentos\.cs/i, '', {Web:/Verificador/}],
    [/Pmvni\.Legislacao\/web|\/legislacao\/|ListaLegislacao|SessaoLegislacao|MainWindow\.Legislacao/i, 'pdfjs',
        {Legislacao:/Recursos|VerificacaoPdf|ServidorLegislacao/, Web:/Legislacao|ExtratorPdf/, Revisao:/Legislacao|Atalhos/}],
    [/Pmvni\.Imoveis\/(?:CacheBaseQgis|BaseQgis|FontesQgis|Shapefile|Cadastro|ConsultaParaAnalise|Inscricoes)|Imoveis\.Testes\/BaseFicticia/, '',
        {Imoveis:/CacheBaseQgis|Camadas|Mapa|Visor|Shapefile|Pesquisa|Inscricoes|Vinculo|Relatorio|Territorial|Mobilidade|Sobreposicao|QuadroDoTerreno|DadosBci|DadosImovel/,
            Agentes:/Mapa|Localizacao/, Revisao:/TerrenoNoMapa|MapaDaJanela|MapaDoRelatorio|Bci/}, /mapa2d|integracao3d/],
    [/Pmvni\.Imoveis\/(?:Visor\.cs|PreparacaoVisor|CondicionantesTerritoriais|IndicacaoNoMapa)/, '',
        {Imoveis:/Camadas|Visor|Mapa|Vinculo|Condicionantes|Relatorio|Rotulagem/,Revisao:/TerrenoNoMapa|AjustesVisor/,Agentes:/Mapa/},
        /mapa2d|integracao3d|visor-geometria/],
    [/Pmvni\.Legislacao\/MensagensAnexo/, 'pdfjs', {Legislacao:/VerificacaoPdf|Acervo/, Revisao:/ListaLegislacao/,Web:/MensagensLegislacao/}],
    [/Pmvni\.Revisao\/ReferenciasCruzadas/, 'edicao',
        {Revisao:/ReferenciasCruzadas|Figuras|LinhasTabela|Pacote|ComandosTestes/,Web:/FigurasSessao|Recomposicao/}],
    [/\/(?:Visor\/|MainWindow\.Visor|.*cena3d|alturas\.json)|^web\/paginador\/(?:package.*\.json|build(?:-three)?\.mjs)/i, '', {Imoveis:/Visor|Mobilidade|TrechosLogradouro|Rotulagem|Cotas|Inscricoes|Vinculo|Sobreposicao/, Revisao:/AjustesVisor/},
        /(?:cobertura3d|relevo-viario|visor-geometria|\/visor\/.*(?:mapa|3d|lugares|materiais|marcos|mobiliario|espacos|detalhes|palmeiras))/i],
    [/\/(?:MainWindow\.(?:Bci|Mapa)|MapaLocalizacao|MapaSvg|MobilidadePmu|RelatorioHtml|DadosBci|MapaAusente|MotorMapa)/i, '',
        {Imoveis:/Mapa|Mobilidade|DadosBci|Relatorio|QuadroDoTerreno|Cotas|Rotulagem|Inscricoes|Vinculo/, Revisao:/Bci|Mapa|Terreno/, Agentes:/Mapa/}],
    [/PaginaImoveis|MainWindow\.Imoveis|TerrenoNoMapa|MapaDaJanela|MapaDoRelatorio|MapaParaAnalise|LinhaDoMapa/i, 'comandos',
        {Imoveis:/Mapa|Imoveis|QuadroDoTerreno/, Revisao:/Mapa|Terreno/, Agentes:/Mapa/}, /mapa/i],
    [/Pmvni\.Acompanhamento\/(?:.*Planilha|Modelo|PacoteXlsx|DadosDoProcesso|FormularioProcesso)/i, '',
        {Acompanhamento:/Planilha|FormularioProcesso|ColunaNova|Contagens/}],
    [/Alvaras?|PaginaAcompanhamento|MainWindow\.Acompanhamento/i, 'comandos',
        {Acompanhamento:/Alvara|Contagens|FormularioProcesso/}],
    [/Comparativo|CompararProjetos/i, 'comandos', {Composicao:/Comparativo/, Agentes:/Comparativo/, Revisao:/Comparacao/}, /comparativo/i],
    [/\/(?:IaAjusteItem|IaRecalculoIndices|FluxoReauditoria|SeletoresPerfilPlugin|LinhaDeCampo|LinhaDeConta|LinhasDoAmbiente|GruposNaJanela)\./,'edicao',
        {Revisao:/IaJanelaRelatorio|IaAjusteTexto|IaRevisao|GruposNaJanela|JanelaGrupo|FluxoReauditoria|Recalculo|ModelosIa|PreDefinicoesModelos/}],
    [/RenderizadorPdfNativo|JanelaAprovacao|TextoPdfAlvara/, 'edicao despacho', {Revisao:/Prancha|EmissaoDespacho|MarcasAprovacao/,Acompanhamento:/Alvara/}],
    [emissorAprovacao, 'despacho', {Revisao:/Prancha|MarcasAprovacao|AssinaturaDigital/}],
    [/PreenchimentoDocx|TextoRicoDocx|EmissaoDespacho|FormularioDespacho/, 'despacho',
        {Revisao:/CabecalhoRodape|LinhaDeAssinatura|CertificacaoDeOrigem|ReservaLibreOffice|AssinaturaDigital|ConversorWord/}],
    [/Despacho|RascunhosGuardados|TextoRico|Grupo.*Edicao|EdicaoNaPrevia/i, 'despacho edicao',
        {Revisao:/Despacho|GruposEdicao|GruposNaJanela|TextoRico|EdicaoNaPrevia|TextosFixos|IaAjusteTexto|PreenchimentoDocx|IntegridadeFormulario/, Web:/LayoutDespacho|EdicaoTela/}, /despacho|rico/i],
    [/Figura|RecortePrancha|PainelPrancha|QualidadeRecorte/, 'edicao',
        {Composicao:/Figura|RelatorioRenderer/, Revisao:/Figura|QualidadeRecorte|ReferenciasCruzadas|Prancha|ComandosTestes/, Web:/FigurasSessao|Recomposicao/}, /figura|recorte/],
    [/\/(?:.*Relatorios?\.|.*Edicao|.*JanelaGrupo|.*Revisao\.cs|TextoEditado|TextosRevisados|.*Campo.*\.cs|IaAjusteTexto|.*Figura)/i,
        'edicao', {Revisao:/JanelaGrupo|TextosDoRelatorio|IaAjusteTexto|IaRevisao|Figuras|CapaEditavel|InteracaoFigura|PainelPropriedades/,
            Web:/EdicaoTela|TextosDoRelatorio|FigurasSessao/}, /edicao|relatorio/i],
    [/Pmvni\.Composicao\/(?:ModeloOficial|Molde|Kit|RelatorioRenderer)|Pmvni\.Composicao\.Web\/|^web\/paginador\/(?!src\/(?:legislacao|visor)\/|build-three\.mjs)/i,
        'edicao', {Composicao:/Modelo|Molde|RelatorioRenderer|Kit/, Web:/Paginador|CorrecoesDoModelo|Recomposicao|EdicaoTela|TextosDoRelatorio|Ponte|Exportacao/,
            Revisao:/Atalhos|TextosDoRelatorio|CabecalhoRodape/}, /relatorio|modelo/i],
    [/^web\/paginador\/(?:package.*\.json|build\.mjs)/i, 'pdfjs', {Legislacao:/Recursos/,Web:/Legislacao|ExtratorPdf/}],
    [/\/(?:PerfisDoPlugin|TravaDoKit|TravaExecucao|OrquestradorAnalise\.Reauditoria)/i, 'agentes',
        {Agentes:/PerfilERegistro|Trava|Reauditoria|Orquestrador/}],
    [/MainWindow\.Agentes|OrquestradorAnalise|Consumo|Monitor|Provedores|FluxoNovoRelatorio|PaginaNovoRelatorio/i, 'agentes consumo',
        {Agentes:/Consumo|Monitor|Progresso|Antigravity|AnaliseChatGpt|Orquestrador|ContasEPlugins/,Revisao:/FluxoNovoRelatorio|PaginaIa|AjustesKit/}],
    [/\/(?:CaixaEdicaoPrevia|FechoDaPrevia)/, 'despacho', {Revisao:/EdicaoNaPrevia|GruposNaJanela|TextoRico/}],
    [/\/(?:ModeloPrancha|ModelosPrancha|RecortePrancha)/,'edicao',{Revisao:/Prancha|Figura/}],
    [/Pmvni\.Imoveis\/QuadroEdificacoes/, '', {Imoveis:/Quadro|Relatorio/,Agentes:/EdificacoesDoMapa/}],
    [/\/(?:PaginaNovoRelatorio|MainWindow\.ModelosDaAnalise)/,'agentes',{Revisao:/ModelosIa|FluxoNovoRelatorio/}],
    [/^tests\/corpus\/(?:[^/]+\.json$|img\/)/,'',{Web:/Paginador|Golden|Recomposicao/,Composicao:/Modelo|RelatorioRenderer/}],
    [/\/DicasComandos|\/DicasDoEditor/i, 'comandos', {Revisao:/Dicas|Faixas/}],
    [/\/MainWindow\.(?:Paginas\.cs|xaml(?:\.cs)?)$/i, 'paginas comandos', {}],
    [/\/(?:MainWindow\.Autotestes|Autoteste\.cs)/i, cenarios.join(' '), {}],
    [/\/(?:MainWindow\.AutotesteEdicao)/i, 'edicao', {Revisao:/JanelaGrupo|IaAjusteTexto/}],
    [/^src\/Pmvni\.(?:Kit|Instalador)\//, 'comandos', {Revisao:/ComponentesDoKit|InstaladorNativo/}],
    [/Atualiza|ComponentesDoKit|tools\/(?:publicar-github|build-release|instalar)\./i, '', {Revisao:/RegrasAtualizacao|ComponentesDoKit/}],
    [/^(?:tools\/(?:impacto|executar-testes|autoteste|build-release|publicar-github|instalar\.)|src\/Pmvni.App\/Autoteste\.cs|tests\/liberacao\/)/i,
        '', {}, /^tests\/liberacao\//],
    [/^tests\/referencias\/|^tests\/corpus\/(?:modelos|processos)/, '', {Composicao:/.*/, Revisao:/SemIaPorPadrao|Importacao|Pacote/, Web:/Golden/}],
    [/^tests\/corpus\/legislacao/, 'pdfjs', {Legislacao:/.*/, Web:/Legislacao/}],
    [/^tests\/corpus\/(?:agentes|fluxo-antigo|gemini-antigo)/, 'agentes', {Agentes:/.*/,Revisao:/Fluxo|RotaGemini/}],
    [/^docs\/contratos-kit/, '', {}, /documentacao\.test/],
];

export function planejar({testes, node}, {base, arquivos, soVersao, kit = {}, completa = false}) {
    const grupos = new Map(), scripts = new Set(), auto = new Set(), motivos = Object.create(null);
    let typecheck = false;
    function incluir(origem, cenas, filtros = {}, padrao = null) {
        const razoes = motivos[origem] ??= new Set();
        for (const cena of cenas.split(' ').filter(Boolean)) {
            auto.add(cena); razoes.add('exe/' + cena);
        }
        for (const [nome, filtro] of Object.entries(filtros)) {
            const p = testes.get(nome);
            if (!p) throw Error('Projeto de testes não encontrado: ' + nome);
            const classes = [...p.classes.values()].flat().filter(n => !['BaseRealTestes','PlanilhaRealTestes','AuditoriaVisorTestes'].includes(n) && filtro.test(n));
            if (filtro.source !== '.*' && !classes.length) throw Error('Sem classe de teste em ' + nome + ' para ' + filtro);
            if (filtro.source === '.*') grupos.set(nome, null);
            else if (grupos.get(nome) !== null) grupos.set(nome, new Set([...(grupos.get(nome) ?? []), ...classes]));
            razoes.add(nome);
        }
        if (padrao) for (const f of node.filter(x => padrao.test(x))) { scripts.add(f); razoes.add(f); }
    }
    const todos = () => Object.fromEntries([...testes.keys()].map(n => [n, /.*/]));
    if (completa || !base) {
        incluir(completa ? 'Suíte solicitada' : 'Sem build de referência', cenarios.join(' '), todos(), /.*/);
        typecheck = true;
    } else {
        if (kit.plugins) incluir('Plugins do kit', 'agentes consumo', {Agentes:/KitInstalavel|ContasEPlugins|Antigravity|DiarioConsumoPlugin/, Revisao:/ComponentesDoKit/});
        if (kit.comparativo) incluir('Comparativos do kit', '', {Agentes:/Comparativo/,Composicao:/Comparativo/}, /comparativo\.test/);
        for (const f of kit.node ?? []) { scripts.add(f); (motivos['Plugins do kit'] ??= new Set()).add(f); }
        if (kit.modelos) {
            if (kit.alterados.some(f => /DESPACHO|TEMPLATES_OFICIAIS/.test(f))) incluir('Modelos de despacho', 'despacho',
                {Revisao:/RegistroModelos|DespachoNoEditor|FormularioDespacho|PreviaModelo/});
            if (kit.alterados.some(f => /RELATORIO|TEMPLATES_OFICIAIS/.test(f))) incluir('Modelos de relatório', 'edicao',
                {Composicao:/Molde|ModeloOficial|RelatorioRenderer/,Web:/CorrecoesDoModelo|Paginador/});
        }
        for (const f of arquivos) {
            if (f === 'Directory.Build.props' && soVersao) continue;
            if (/^(Directory\.Build\.(props|targets)|Directory\.Packages\.props|global\.json|NuGet\.config)$/i.test(f)) {
                incluir(f, cenarios.join(' '), todos()); continue;
            }
            if (f === 'tests/despachos/editor_web.py' || f === 'tests/Pmvni.Imoveis.Testes/gpi-ficha.py' || f === 'tests/pdf/fluxo_selecao.py') { motivos[f] = new Set([f]); continue; }
            if (!/^(src|tests|tools|web)\/|^docs\/contratos-kit/.test(f)) continue;
            if (node.includes(f)) { scripts.add(f); motivos[f] = new Set([f]); continue; }
            if (/^tests\/kit-scripts\//.test(f)) {
                incluir(f, '', {}, /\/lacunas-apoio\.mjs$/.test(f) ? /\/lacunas-/ : /^tests\/kit-scripts\//); continue;
            }
            if (/^tests\/(visor|cad)\/.*\.[cm]?js$/.test(f)) {
                incluir(f, '', {}, new RegExp('^tests/' + f.split('/')[1] + '/')); continue;
            }
            if (/^web\/paginador\//.test(f)) typecheck = true;
            const proprio = [...testes].find(([,p]) => f.startsWith(p.pasta));
            if (proprio && f.endsWith('.cs') && proprio[1].classes.has(f)) {
                const nomes = proprio[1].classes.get(f).filter(n => !['BaseRealTestes','PlanilhaRealTestes','AuditoriaVisorTestes'].includes(n));
                if (nomes.length) incluir(f, '', {[proprio[0]]: new RegExp('^(' + nomes.join('|') + ')$')});
                continue;
            }
            const fonte = f.startsWith('src/');
            if (fonte || !proprio || f.endsWith('.cjs') || f.endsWith('/BaseFicticia.cs')) {
                for (const [padrao,...acao] of regras) if (padrao.test(f)) incluir(f, ...acao);
            }
            if (/^src\/Pmvni\.App\/.*\.xaml$/i.test(f)) incluir(f, '', {Revisao:/PadraoInterface/});
            if (/^src\/Pmvni\.App\/(?:Logica|Despachos)\//.test(f)) {
                const classe = basename(f, '.cs') + 'Testes';
                if ([...testes.get('Revisao').classes.values()].some(n => n.includes(classe)))
                    incluir(f, '', {Revisao:new RegExp('^' + classe + '$')});
            }
            // Dependências compiladas, inclusive as vinculadas por Include. Para um caminho
            // sem regra mais específica, ampliar apenas aos projetos consumidores.
            if (f === 'src/Pmvni.App/Pmvni.App.csproj') incluir(f, cenarios.join(' '));
            const ampliar = !motivos[f]?.size || f.endsWith('.csproj');
            for (const [nome, p] of testes) {
                if (motivos[f]?.has(nome)) continue;
                const ligado = p.deps.some(d => d.fontes.some(glob => matchesGlob(f, glob)));
                const consome = p.deps.some(d => f.startsWith(d.pasta));
                const dono = f.startsWith('src/Pmvni.' + nome + '/');
                if (ligado || dono || (consome && ampliar))
                    incluir(f, '', {[nome]:/.*/});
            }
            if (/^tests\/corpus\//.test(f) && !motivos[f]?.size) incluir(f, '', {Agentes:/.*/, Revisao:/.*/});
            if (fonte && !motivos[f]?.size) {
                if (f.startsWith('src/Pmvni.App/')) incluir(f, 'comandos', {Revisao:/InterfaceGeral|PadraoInterface/});
                else throw Error('Fonte sem cobertura. Cadastre a relação em tools/impacto.mjs: ' + f);
            }
        }
    }
    const python = [];
    if (auto.has('despacho') || arquivos.includes('tests/despachos/editor_web.py')) python.push('tests/despachos/editor_web.py');
    if (auto.has('pdf') || arquivos.includes('tests/pdf/fluxo_selecao.py')) python.push('tests/pdf/fluxo_selecao.py');
    if (completa || !base || arquivos.some(f => /ScriptsSites\.cs|PaginaSites\.cs|gpi-ficha\.py/.test(f)))
        python.push('tests/Pmvni.Imoveis.Testes/gpi-ficha.py');
    for (const arq of python) {
        for (const destinos of Object.values(motivos)) {
            if ((arq.endsWith('editor_web.py') && destinos.has('exe/despacho')) ||
                (arq.endsWith('gpi-ficha.py') && destinos.has('exe/sites')) || (arq.endsWith('fluxo_selecao.py') && destinos.has('exe/pdf'))) destinos.add(arq);
        }
    }
    const bundles = [];
    if (completa || !base || arquivos.some(f => /^web\/paginador\/(?!src\/(?:legislacao|visor)\/|build-three\.mjs)|^src\/Pmvni\.Composicao\.Web\/web\/paginador\.js/.test(f)))
        bundles.push('paginador');
    if (completa || !base || arquivos.some(f => /^web\/paginador\/(?:src\/legislacao\/|(?!build-three\.mjs)[^/]+$)|^src\/Pmvni\.Legislacao\/web\/(?:pdfjs\/|(?:leitor|extrator)\.js)/.test(f)))
        bundles.push('legislacao');
    if (completa || !base || arquivos.some(f => /^web\/paginador\/(?:src\/visor\/|package.*\.json|build(?:-three)?\.mjs)|^src\/Pmvni\.Imoveis\/Visor\/three(?:\.min\.js|-LICENSE\.txt)$/.test(f)))
        bundles.push('three');
    const janelas = [];
    const janelaAprendizado = /^src\/Pmvni\.(?:Revisao\/Aprendizado\/|Agentes\/(?:AprendizadoDaExecucao|MonitorAnaliseChatGpt|PrevisaoDoPlugin|IndicadoresPorVersao)\.cs|App\/(?:MainWindow\.(?:Conhecimento|HistoricoDasRevisoes|CapturaAprendizado|Aprendizado|NovoRelatorio|JanelaGrupo)\.cs|Paginas\/Pagina(?:Ajustes|Relatorios|NovoRelatorio)\.|Logica\/(?:FluxoNovoRelatorio|TextosDoAprendizado)\.cs))/u;
    if (completa || !base || arquivos.some(f => janelaAprendizado.test(f))) {
        janelas.push('aprendizado');
        motivos['Aprendizado e monitor da análise'] = new Set(['propostas','privacidade','revisões','progresso','entrega']);
    }
    if (completa || !base || arquivos.some(f => telaAnexos.test(f) || /^src\/Pmvni\.Revisao\/Pastas\/(?:Compactados|Arquivamento)\.cs$/i.test(f))) {
        janelas.push('anexos');
        motivos['Anexos do novo relatório'] = new Set(['rolagem','remoção','duplicatas','avisos','limpeza']);
    }
    if (completa || !base || arquivos.some(f => /^src\/Pmvni\.App\/(?:Paginas\/PaginaNovoDespacho\.xaml|MainWindow\.(?:NovoDespacho|CapturaEditor)\.cs)/.test(f))) {
        janelas.push('progresso');
        motivos['Andamento do despacho'] = new Set(['temas','largura estreita','foco','cancelamento']);
    }
    if (completa || !base || arquivos.some(f => deteccaoProcesso.test(f))) {
        janelas.push('editar-processo');
        motivos['Editar processo na planilha fictícia'] = new Set(['carimbo','campos detectados','gravação','reabertura']);
    }
    if (completa || !base || arquivos.some(f => /^(?:src\/Pmvni\.(?:Legislacao\/|App\/(?:Legislacao\/|MainWindow\.(?:LeituraPadronizada|Legislacao|ListaLeis|CapturaLeis)\.cs|Paginas\/PaginaLegislacao\.xaml))|web\/paginador\/src\/legislacao\/|tests\/corpus\/legislacao\/)/i.test(f))) {
        janelas.push('leis');
        motivos['Leitor de legislação com PDFs fictícios'] = new Set(['anexos','seleção','pesquisa','sumário','navegação']);
    }
    if (completa || !base || arquivos.some(f => /^src\/Pmvni\.(?:Acompanhamento\/|App\/(?:MainWindow\.(?:Acompanhamento|(?:Captura)?EditarProcesso)\.cs|Paginas\/PaginaAcompanhamento\.xaml))/.test(f))) {
        janelas.push('acompanhamento');
        motivos['Acompanhamento em planilha fictícia'] = new Set(['edição','conflito','fila após reabertura']);
    }
    if (completa || !base || arquivos.some(f => /^src\/.*(?:RenderizadorPdfNativo|Figura|Prancha|JanelaGrupo|Captura(?:JanelaRelatorio|Controles|Ia|FaixaRelatorio)|IaAjusteItem|PaginaRelatorios|SeletoresPerfilPlugin|LinhaDeCampo|LinhaDeConta)/.test(f))) {
        janelas.push('janela-relatorio');
        motivos['Relatório com prancha PDF'] = new Set(['controles','janela-ia','janela-relatorio','encerramento']);
    }
    if (completa || !base || arquivos.some(f => emissorAprovacao.test(f))) {
        janelas.push('aprovacao');
        motivos['Emissor de projeto aprovado'] = new Set(['marcações','navegação','prévia','encerramento']);
    }
    return {base, arquivos, python, bundles, janelas, completa: completa || !base, typecheck,
        dotnet:[...grupos].sort(([a],[b]) => a.localeCompare(b)).map(([nome, classes]) =>
            ({projeto:testes.get(nome).projeto, classes:[...(classes ?? [])].sort()})),
        node:[...scripts].sort(), cenarios:['abertura', ...cenarios.filter(c => auto.has(c))],
        motivos:Object.fromEntries(Object.entries(motivos).map(([arq,lista]) => [arq,[...lista]]))};
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
    const raiz = resolve(process.argv[2] || '.');
    if (process.argv.includes('--conferir-kit')) {
        const comprovante = JSON.parse(ler(process.argv.at(-1)));
        const esperado = comprovante.HashesKit ?? comprovante.hashesKit;
        const atual = inventarioKit(process.env.PMVNI_KIT_RAIZ);
        if (!esperado || Object.keys(esperado).length !== Object.keys(atual).length ||
            Object.keys(atual).some(k => atual[k] !== esperado[k])) throw Error('Kit alterado após os testes.');
        process.exit(0);
    }
    const mudancas = diferencas(raiz);
    const recibo = join(raiz, 'Aplicativo', 'ultima-publicacao.json');
    const anterior = existsSync(recibo) ? JSON.parse(ler(recibo)) : null;
    const mesmaBase = mudancas.base && mudancas.base === 'build-' + anterior?.Compilacao &&
        anterior.Commit === git(raiz,'rev-list','-1',mudancas.base).trim() && !anterior.AlteracoesLocais;
    const hashesKit = inventarioKit(process.env.PMVNI_KIT_RAIZ);
    const kit = impactoKit(raiz, mesmaBase ? anterior.HashesKit : null, hashesKit);
    const plano = planejar(catalogo(raiz), {...mudancas, kit, completa:process.argv.includes('--completa')});
    console.log(JSON.stringify({...plano, alteradosKit:kit.alterados, hashesKit}));
}
