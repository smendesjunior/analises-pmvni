import { chromium } from 'playwright';
import { readFile, writeFile } from 'node:fs/promises';
import { join } from 'node:path';
import { randomUUID } from 'node:crypto';

const [acao, perfil, pasta] = process.argv.slice(2);
if (!perfil || !['login', 'analisar'].includes(acao)) throw new Error('Comando do DeepSeek Chat inválido.');
const login = acao === 'login';
const browser = await chromium.launchPersistentContext(perfil, { channel: 'msedge', headless: !login });
try {
  const page = browser.pages()[0];
  const editor = page.locator('textarea:visible, [contenteditable="true"]:visible').first();
  async function abrir() {
    const rede = await page.goto('https://chat.deepseek.com/', { waitUntil: 'domcontentloaded', timeout: 45000 });
    if (!login && rede?.status() !== 200) throw new Error(`DeepSeek Chat HTTP ${rede?.status()}. Abra o login nos Ajustes.`);
    try { await editor.waitFor({ timeout: login ? 240000 : 15000 }); }
    catch { throw new Error('Sessão do DeepSeek indisponível. Entre ou conclua a verificação pelo login nos Ajustes.'); }
  }
  await abrir();
  if (login) {
    console.log('Sessão do DeepSeek Chat aberta.');
  } else {
    if (!pasta) throw new Error('Pasta da análise indisponível.');
    const pedidos = JSON.parse(await readFile(join(pasta, 'pedidos.json'), 'utf8'));
    let modo;
    async function selecionarModo() {
      const candidatos = page.getByText(/^(Modo (Especialista|Perito)|Expert Mode|Pensamento Profundo|DeepThink(?: \(R1\))?)$/i);
      const nomes = await candidatos.allTextContents();
      const escolha = nomes.find(x => /Especialista|Perito|Expert/i.test(x)) ?? nomes[0];
      if (!escolha) throw new Error('Modo de raciocínio desconhecido nesta versão do Chat.');
      const controle = page.getByText(escolha, { exact: true }).first();
      const selecionado = () => controle.evaluate(el => !!el.closest('[aria-pressed=true], [aria-selected=true], [data-state=on]'));
      if (!await selecionado()) await controle.click();
      if (!await selecionado()) throw new Error(`O Chat não confirmou o modo ${escolha}.`);
      if (modo && modo !== escolha) throw new Error('O modo de raciocínio mudou durante a análise.');
      modo = escolha;
    }
    async function solicitar(pedido, etapa) {
      const id = randomUUID().replaceAll('-', '');
      const inicio = `PMVNI_INICIO_${id}`, fim = `PMVNI_FIM_${id}`;
      await editor.fill(`${pedido}\nEntregue somente um objeto JSON completo entre duas linhas isoladas com ${inicio} e ${fim}.`);
      const enviar = page.locator('[role=button].ds-button--primary.ds-button--filled.ds-button--circle:not(.ds-button--disabled)');
      await enviar.waitFor({ timeout: 60000 });
      const falhasHttp = new Set();
      const observar = resposta => {
        const requisicao = resposta.request();
        const origem = new URL(resposta.url()).hostname;
        if (resposta.status() >= 400 && origem.endsWith('.deepseek.com') && ['fetch', 'xhr'].includes(requisicao.resourceType()))
          falhasHttp.add(resposta.status());
      };
      page.on('response', observar);
      try {
        await enviar.click();
        console.log(`${etapa} enviado · ${modo}`);
        const respostas = page.locator('.ds-markdown');
        const resposta = respostas.filter({ hasText: inicio }).filter({ hasText: fim }).last();
        for (let tentativa = 1; tentativa <= 7; tentativa++) {
          if (await resposta.waitFor({ timeout: 25000 }).then(() => true, () => false)) {
            const texto = await resposta.innerText();
            const json = texto.slice(texto.indexOf(inicio) + inicio.length, texto.indexOf(fim)).trim()
              .replace(/^```(?:json)?\s*/i, '').replace(/\s*```$/, '');
            return JSON.parse(json);
          }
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
    const lotes = [];
    for (let i = 0; i < pedidos.lotes.length; i++) {
      if (i) await abrir();
      await selecionarModo();
      const anexo = 'Prancha-ficticia-P01.pdf';
      const roteiro = `Roteiro-lote-${i + 1}.txt`;
      await page.locator('input[type=file]').setInputFiles([join(pasta, anexo), join(pasta, roteiro)]);
      await page.getByText('Prancha-ficticia-P01', { exact: false }).first().waitFor({ timeout: 30000 });
      await page.getByText(`Roteiro-lote-${i + 1}`, { exact: false }).first().waitFor({ timeout: 30000 });
      const retorno = await solicitar(pedidos.lotes[i], `Lote ${i + 1}/${pedidos.lotes.length}`);
      lotes.push(retorno);
      await writeFile(join(pasta, `lote-${i + 1}.json`), JSON.stringify(retorno, null, 2), { flag: 'wx' });
      console.log(`Lote ${i + 1}/${pedidos.lotes.length} recebido · ${modo}`);
    }
    await abrir();
    await selecionarModo();
    await page.locator('input[type=file]').setInputFiles(join(pasta, 'Prancha-ficticia-P01.pdf'));
    await page.getByText('Prancha-ficticia-P01', { exact: false }).first().waitFor({ timeout: 30000 });
    const auditoria = await solicitar(`${pedidos.auditoria}\nRespostas a auditar:\n${JSON.stringify(lotes)}`, 'Auditoria');
    await writeFile(join(pasta, 'resposta.json'), JSON.stringify({ modo, lotes, auditoria }, null, 2), { flag: 'wx' });
    console.log('Auditoria recebida.');
  }
} finally {
  await browser.close();
}
