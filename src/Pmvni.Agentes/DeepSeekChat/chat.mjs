import { chromium } from 'playwright';
import { access, readFile, rename, writeFile } from 'node:fs/promises';
import { join } from 'node:path';
import { createHash, randomUUID } from 'node:crypto';
import { spawn } from 'node:child_process';
import { once } from 'node:events';
import { correspondeAoPlano, recuperarLotes } from './lotes.mjs';

const [acao, perfil, pasta, checkpoint] = process.argv.slice(2);
if (!perfil || !['login', 'analisar'].includes(acao)) throw new Error('Comando do DeepSeek Chat inválido.');
const chat = 'https://chat.deepseek.com/';
if (acao === 'login') {
  const candidatos = [process.env['ProgramFiles(x86)'], process.env.ProgramW6432, process.env.LOCALAPPDATA].filter(Boolean)
    .map(pasta => join(pasta, 'Microsoft', 'Edge', 'Application', 'msedge.exe'));
  let edge;
  for (const executavel of candidatos) {
    if (await access(executavel).then(() => true, () => false)) { edge = executavel; break; }
  }
  if (!edge) throw new Error('O Edge não foi encontrado para abrir a janela de login do DeepSeek.');
  const processo = spawn(edge, [`--user-data-dir=${perfil}`, '--new-window', chat], { windowsHide: false, stdio: 'ignore' });
  console.log('DeepSeek aberto no Edge. Conclua as verificações solicitadas pelo site e feche a janela para voltar ao Editor.');
  const [codigo] = await once(processo, 'exit');
  if (codigo !== 0) throw new Error('O Edge não pôde abrir o perfil de login do DeepSeek.');
  process.exit(0);
}
const browser = await chromium.launchPersistentContext(perfil, { channel: 'msedge', headless: true });
try {
  const page = browser.pages()[0];
  const editor = page.locator('textarea:visible, [contenteditable="true"]:visible').first();
  const orientacao = 'Abra Ajustes › Inteligência artificial › DeepSeek Chat e conclua a verificação solicitada pelo site antes de retomar.';
  const verificacao = page.getByText(/vamos confirmar que você é humano|verify (?:that )?you are human|verificação de segurança|security verification|complete a verificação/i).first();
  async function abrir() {
    const rede = await page.goto(chat, { waitUntil: 'domcontentloaded', timeout: 45000 });
    if (rede?.status() !== 200) throw new Error(`DeepSeek Chat HTTP ${rede?.status()}. ${orientacao}`);
    try { await editor.waitFor({ timeout: 15000 }); }
    catch { throw new Error('Sessão do DeepSeek indisponível. Entre ou conclua a verificação pelo login nos Ajustes.'); }
  }
  await abrir();
  {
    if (!pasta) throw new Error('Pasta da análise indisponível.');
    const arqPedidos = await readFile(join(pasta, 'pedidos.json'));
    const pedidos = JSON.parse(arqPedidos);
    if (!Array.isArray(pedidos.secoesPorLote) || pedidos.secoesPorLote.length !== pedidos.lotes?.length)
      throw new Error('Plano de seções do DeepSeek inválido.');
    const assinatura = createHash('sha256').update(arqPedidos);
    const anexo = 'Prancha-ficticia-P01.pdf';
    assinatura.update(await readFile(join(pasta, anexo)));
    for (let i = 0; i < pedidos.lotes.length; i++) assinatura.update(await readFile(join(pasta, `Roteiro-lote-${i + 1}.txt`)));
    const chave = assinatura.digest('hex');
    let pendentes;
    if (checkpoint) {
      try { pendentes = JSON.parse(await readFile(checkpoint, 'utf8')); }
      catch (erro) { if (erro.code !== 'ENOENT' && !(erro instanceof SyntaxError)) throw erro; }
    }
    let modo;
    async function selecionarModo() {
      const controle = page.getByText(/^(Pensamento Profundo|DeepThink(?: \(R1\))?)$/i).first();
      if (!await controle.isVisible()) throw new Error('O Chat não exibiu Pensamento Profundo. A análise foi pausada.');
      const escolha = (await controle.innerText()).trim();
      const selecionado = () => controle.evaluate(el => !!el.closest('[aria-pressed=true], [aria-selected=true], [data-state=on]'));
      if (!await selecionado()) await controle.click();
      if (!await selecionado()) throw new Error(`O Chat não confirmou o modo ${escolha}.`);
      if (modo && modo !== escolha) throw new Error('O modo de raciocínio mudou durante a análise.');
      modo = escolha;
    }
    async function solicitar(pedido, etapa) {
      await selecionarModo();
      const id = randomUUID().replaceAll('-', '');
      const inicio = `PMVNI_INICIO_${id}`, fim = `PMVNI_FIM_${id}`;
      await editor.fill(`${pedido}\nEntregue somente um objeto JSON completo entre duas linhas isoladas com ${inicio} e ${fim}.`);
      const enviar = page.locator('[role=button].ds-button--primary.ds-button--filled.ds-button--circle:not(.ds-button--disabled)');
      await enviar.waitFor({ timeout: 60000 });
      const falhasHttp = new Set();
      let recusa;
      const observar = resposta => {
        const requisicao = resposta.request();
        const endereco = new URL(resposta.url());
        const origem = endereco.hostname;
        if (resposta.status() >= 400 && origem.endsWith('.deepseek.com') && ['fetch', 'xhr'].includes(requisicao.resourceType()))
          falhasHttp.add(resposta.status());
        // O Chat pode rejeitar o próprio envio com HTTP 200 e JSON, em vez de abrir o fluxo de texto.
        if (origem === 'chat.deepseek.com' && endereco.pathname.endsWith('/completion') &&
            resposta.headers()['content-type']?.toLowerCase().includes('application/json')) {
          recusa = resposta.json().then(r => Number.isInteger(r?.code) ? r.code : null).catch(() => null);
        }
      };
      page.on('response', observar);
      try {
        await enviar.click();
        console.log(`${etapa} aguardando o Chat · ${modo}`);
        const respostas = page.locator('.ds-markdown');
        const resposta = respostas.filter({ hasText: inicio }).filter({ hasText: fim }).last();
        for (let tentativa = 1; tentativa <= 18; tentativa++) {
          if (await resposta.waitFor({ timeout: 10000 }).then(() => true, () => false)) {
            const texto = await resposta.innerText();
            const json = texto.slice(texto.indexOf(inicio) + inicio.length, texto.indexOf(fim)).trim()
              .replace(/^```(?:json)?\s*/i, '').replace(/\s*```$/, '');
            return JSON.parse(json);
          }
          const codigo = recusa && await recusa;
          if (codigo === 40303 || await verificacao.isVisible() || falhasHttp.has(401) || falhasHttp.has(403))
            throw new Error(`${etapa} pausado: o DeepSeek recusou o envio${codigo ? ` (${codigo})` : ''}. ${orientacao}`);
          if (Number.isInteger(codigo) && codigo !== 0) throw new Error(`${etapa}: o DeepSeek recusou o envio (código ${codigo}).`);
          const parcial = (await respostas.allTextContents()).join('\n\n');
          await writeFile(join(pasta, 'resposta-parcial.txt'), parcial.slice(-60000));
          const avisos = (await page.locator('body').innerText()).split('\n').filter(ln =>
            /server.*busy|servidor.*ocupado|too many requests|tente novamente|something went wrong|tente mais tarde|falha no envio|carregamento falhou/i.test(ln));
          const http = falhasHttp.size ? ` HTTP observado: ${[...falhasHttp].join(', ')}.` : '';
          if (avisos.length) throw new Error(`${etapa}: o Chat informou “${avisos.at(-1).slice(0, 120)}”.${http}`);
          if (falhasHttp.has(401) || falhasHttp.has(403)) throw new Error(`${etapa}: acesse o login nos Ajustes para verificar a sessão.${http}`);
          if (falhasHttp.has(429)) throw new Error(`${etapa}: limite de solicitações informado pelo Chat.${http}`);
          console.log(`${etapa} aguardando resposta · ${parcial.length} caracteres exibidos · rascunho ${(await editor.inputValue().catch(() => '')).length}.`);
        }
        throw new Error(`${etapa} sem resposta JSON completa no prazo do DeepSeek.`);
      } finally {
        page.off('response', observar);
      }
    }
    await selecionarModo();
    const lotes = recuperarLotes(pendentes, chave, modo, pedidos.secoesPorLote);
    async function salvarProgresso(concluido = false) {
      if (checkpoint) {
        const temporario = `${checkpoint}.${randomUUID()}.tmp`;
        await writeFile(temporario, JSON.stringify({ chave, modo, lotes, concluido }), { flag: 'wx' });
        await rename(temporario, checkpoint);
      }
    }
    if (lotes.length) console.log(`${lotes.length} lotes completos recuperados da execução anterior.`);
    const primeiroPendente = lotes.length;
    for (let i = primeiroPendente; i < pedidos.lotes.length; i++) {
      if (i > primeiroPendente) {
        await abrir();
        await selecionarModo();
      }
      const roteiro = `Roteiro-lote-${i + 1}.txt`;
      await page.locator('input[type=file]').setInputFiles([join(pasta, anexo), join(pasta, roteiro)]);
      await page.getByText('Prancha-ficticia-P01', { exact: false }).first().waitFor({ timeout: 30000 });
      await page.getByText(`Roteiro-lote-${i + 1}`, { exact: false }).first().waitFor({ timeout: 30000 });
      const retorno = await solicitar(pedidos.lotes[i], `Lote ${i + 1}/${pedidos.lotes.length}`);
      if (!correspondeAoPlano(retorno, pedidos.secoesPorLote[i]))
        throw new Error(`Lote ${i + 1}: o Chat não devolveu todas as seções com estados e referências válidos.`);
      lotes.push(retorno);
      await writeFile(join(pasta, `lote-${i + 1}.json`), JSON.stringify(retorno, null, 2), { flag: 'wx' });
      console.log(`Lote ${i + 1}/${pedidos.lotes.length} recebido · ${modo}`);
      await salvarProgresso();
    }
    await abrir();
    await selecionarModo();
    await page.locator('input[type=file]').setInputFiles(join(pasta, 'Prancha-ficticia-P01.pdf'));
    await page.getByText('Prancha-ficticia-P01', { exact: false }).first().waitFor({ timeout: 30000 });
    const auditoria = await solicitar(`${pedidos.auditoria}\nRespostas a auditar:\n${JSON.stringify(lotes)}`, 'Auditoria');
    await writeFile(join(pasta, 'resposta.json'), JSON.stringify({ modo, lotes, auditoria }, null, 2), { flag: 'wx' });
    await salvarProgresso(true);
    console.log('Auditoria recebida.');
  }
} finally {
  await browser.close();
}
