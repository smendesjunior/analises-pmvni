// Apenas lê o kit. Os documentos novos são montados fora dele por preparar.ps1.
import { createHash } from 'node:crypto';
import { createReadStream } from 'node:fs';
import { readFile, stat, writeFile } from 'node:fs/promises';
import { join } from 'node:path';
import { pathToFileURL } from 'node:url';

const [raiz, tipo, novo] = process.argv.slice(2);
const indice = '00 - INDICE DO KIT/indice_do_kit.json';
const legenda = '00 - INDICE DO KIT/INDICE_DO_KIT.md';
const gerador = '00 - INDICE DO KIT/atualizar-indice.mjs';
const motor = '00 - INDICE DO KIT/instalador.ps1';
const leia = 'LEIA-ME.md';
const assinaturas = '06 - COMPLEMENTOS/Assinaturas/assinaturas.zip';
const restrito = 'MANTER (RESTRITO)';
const referencia = '| 06 - COMPLEMENTOS | Instaladores complementares, incluindo o Correio |';
const descricao = '| 06 - COMPLEMENTOS | Cartões institucionais de uso interno em Assinaturas/assinaturas.zip. Importe os cartões ao escrever um e-mail no Editor. |';
const antigos = ['Aplicativo.zip', 'Aplicativo.sha256', 'Correio.ps1', 'Como usar.txt',
    'Instalar correio.cmd', 'Reverter correio.cmd'].map(nome => '06 - COMPLEMENTOS/Correio/' + nome);

function exigir(condicao, mensagem) {
    if (!condicao) throw new Error(mensagem);
}

async function sha(caminho) {
    const h = createHash('sha256');
    for await (const parte of createReadStream(caminho)) h.update(parte);
    return h.digest('hex');
}

function substituir(texto, anterior, atual) {
    const novo = texto.replace(anterior, () => atual);
    exigir(novo !== texto || texto.includes(atual), 'Formato do documento diferente do revisado.');
    return novo;
}

// O gerador oficial reutiliza a marca se tamanho e mtime continuarem iguais.
// Recalcular incondicionalmente os hashes das entradas desta mudança.
async function dadosDoArquivo(caminho) {
    const info = await stat(caminho);
    const kb = info.size / 1024;
    return {
        sha256: await sha(caminho),
        tamanho_kb: kb >= 100 ? String(Math.round(kb)) : kb.toFixed(1),
        marca: info.size + ':' + Math.trunc(info.mtimeMs / 1000)
    };
}

// NormaDoKit.Criar representa uma norma licenciada sem licença de cópia
// por um índice sem páginas. O gerador de dezembro também inclui esse
// formato em json_sem_pdf. Nenhum outro aviso autoriza a transição.
async function somenteReferenciasLicenciadas(resultado, entradas) {
    if (resultado.situacao === 'OK') return true;
    const leg = resultado.legislacao;
    if (resultado.situacao !== 'COM_PENDENCIAS' || !leg?.json_sem_pdf?.length ||
        Object.entries(leg).some(([nome, itens]) => nome !== 'json_sem_pdf' && Array.isArray(itens) && itens.length)) return false;
    for (const rel of leg.json_sem_pdf) {
        const entrada = entradas.get(rel);
        if (!entrada || !/^03 - LEGISLACAO\/IMPORTADAS PELO EDITOR\/lg_[0-9a-f]{32}\/referencia\.json$/i.test(rel)) return false;
        const dados = await readFile(join(raiz, rel));
        if (createHash('sha256').update(dados).digest('hex') !== entrada.sha256) return false;
        const n = JSON.parse(dados.toString('utf8').replace(/^\uFEFF/, ''));
        if (n.esquema !== 'pmvni.norma.v1' || n.modo !== 'referencia_licenciada' || n.pdf_no_kit !== false ||
            n.arquivo !== 'referencia.pdf' || !/^[0-9a-f]{64}$/i.test(n.sha256) ||
            !Array.isArray(n.paginas) || n.paginas.length || !Array.isArray(n.dispositivos) || n.dispositivos.length)
            return false;
    }
    return true;
}

async function conferir() {
    exigir(tipo === 'anterior' || tipo === 'nativo', 'Escolha o inventário anterior ou o nativo.');
    const anterior = tipo === 'anterior';
    const inventario = JSON.parse(await readFile(join(raiz, indice), 'utf8'));
    const lista = inventario.arquivos;
    exigir(lista.length === inventario.total_arquivos && inventario.legenda_situacao[restrito],
        'O inventário ou a legenda está incompleto.');
    const unicos = new Set();
    const entradas = new Map();
    for (const linha of lista) {
        const nome = linha.caminho.normalize('NFC').toLowerCase();
        exigir(!unicos.has(nome) && !/[:\\]|(^|\/)\.{0,2}(\/|$)/.test(nome), 'Caminho duplicado ou inválido no inventário.');
        exigir(linha.caminho === indice || /^[a-f0-9]{64}$/.test(linha.sha256), 'Hash ausente ou inválido no inventário.');
        if (/^(?:06 - )?complementos\/(?:correio|assinaturas)\//.test(nome))
            exigir(anterior ? antigos.includes(linha.caminho) : linha.caminho === assinaturas,
                'Entrada de correio inesperada no inventário.');
        unicos.add(nome);
        entradas.set(linha.caminho, linha);
    }
    exigir(entradas.has(indice), 'Falta o registro do próprio índice.');
    const necessarios = [gerador, motor, 'INSTALAR_KIT_PMVNI.exe', leia, legenda, ...(anterior ? antigos : [assinaturas])];
    for (const rel of necessarios) {
        const entrada = entradas.get(rel);
        exigir(entrada && entrada.sha256 === await sha(join(raiz, rel)), 'Hash divergente em ' + rel);
    }
    if (anterior) {
        const resumo = (await readFile(join(raiz, antigos[1]), 'utf8')).trim().toLowerCase();
        exigir(resumo === entradas.get(antigos[0]).sha256, 'A soma publicada do pacote anterior diverge.');
    } else {
        exigir(entradas.get(assinaturas).situacao === restrito, 'A classificação de acesso está incorreta.');
    }
    const explique = await readFile(join(raiz, leia), 'utf8');
    exigir(explique.split(anterior ? referencia : descricao).length === 2, 'A linha de complementos do guia mudou.');

    // Somente a versão auditada. O instalador normalmente aceita uma falha ou
    // demora do gerador como aviso. Na transição o inventário deve estar estável.
    exigir(entradas.get(gerador).sha256 === '3aeb7114c27c52326f9d6561c7a960241ca6735473ae3315d5a4082428e7092b' &&
        entradas.get(motor).sha256 === 'aa229cf0caa3b776029875c2d92e0d8c152925db59da0810975b0e49ad7fd8c3',
        'O instalador ou gerador mudou. Revise a nova versão antes de preparar a transição.');
    const oficial = await import(pathToFileURL(join(raiz, gerador)).href);
    const resultado = await oficial.atualizarIndice({ raiz, simular: true });
    exigir(await somenteReferenciasLicenciadas(resultado, entradas) && resultado.total_arquivos === lista.length &&
        !resultado.removidas.length && !resultado.novas.length && !resultado.gravados.length &&
        !resultado.hashes_alterados.length, 'Há mudanças preexistentes ou pendências no kit. Confira o gerador oficial com --simular.');
    if (!novo) return;
    exigir(anterior, 'A conversão já foi feita.');
    inventario.arquivos = lista.filter(a => !antigos.includes(a.caminho));
    const arquivo = {
        caminho: assinaturas, tipo: 'zip', o_que_e: 'Cartões institucionais de assinatura do e-mail nativo',
        situacao: restrito, recomendacao: 'Usar apenas internamente. Importar pelo Editor ao escrever uma mensagem.',
        conteudo: 'Índice JSON e imagens PNG. Sem código executável.'
    };
    inventario.arquivos.push(arquivo);
    inventario.total_arquivos = inventario.arquivos.length;
    const agora = new Date();
    inventario.gerado_em = new Date(agora.getTime() - agora.getTimezoneOffset() * 60000).toISOString().slice(0, 19);
    const data = agora.toLocaleDateString('pt-BR', { day: '2-digit', month: '2-digit', year: 'numeric' });
    let tabela = substituir(await readFile(join(raiz, legenda), 'utf8'), /^Inventário de .* com \d+ entradas em indice_do_kit\.json\.$/m,
        'Inventário de ' + data + ' com ' + inventario.total_arquivos + ' entradas em indice_do_kit.json.');
    for (const [situacao, significado] of Object.entries(inventario.legenda_situacao)) {
        const quantidade = inventario.arquivos.filter(a => a.situacao === situacao).length;
        const re = new RegExp('^\\| ' + situacao.replace(/[.*+?^$()|[\]{}\\]/g, '\\$&') + ' \\| \\d+ \\| .*\\|$', 'm');
        tabela = substituir(tabela, re, '| ' + situacao + ' | ' + quantidade + ' | ' + significado + ' |');
    }
    await writeFile(join(novo, leia), substituir(explique, referencia, descricao), { flag: 'wx' });
    await writeFile(join(novo, legenda), tabela, { flag: 'wx' });
    for (const linha of [entradas.get(leia), entradas.get(legenda), arquivo])
        Object.assign(linha, await dadosDoArquivo(join(novo, linha.caminho)));
    await writeFile(join(novo, indice), JSON.stringify(inventario, null, 4), { flag: 'wx' });
}

try {
    await conferir();
} catch (erro) {
    console.error('Conferência do inventário interrompida. ' + erro.message);
    process.exitCode = 1;
}
