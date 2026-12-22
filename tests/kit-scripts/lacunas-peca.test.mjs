import test from 'node:test';
import assert from 'node:assert/strict';
import { join } from 'node:path';
import { createHash } from 'node:crypto';
import { existsSync, readFileSync, mkdirSync, copyFileSync, readdirSync } from 'node:fs';
import { cli, gravar, pastaTeste, provedores } from './lacunas-apoio.mjs';

function pranchaPdf() {
  const desenho = 'BT /F1 12 Tf 10 20 Td (Prancha de ensaio) Tj ET\n';
  const objetos = ['<< /Type /Catalog /Pages 2 0 R >>','<< /Type /Pages /Kids [3 0 R] /Count 1 >>',
    '<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 100] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>',
    '<< /Length '+desenho.length+' >>\nstream\n'+desenho+'endstream','<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>'];
  let pdf='%PDF-1.4\n', entradas=['0000000000 65535 f '];
  for(const [i,objeto] of objetos.entries()) {
    entradas.push(String(pdf.length).padStart(10,'0')+' 00000 n ');
    pdf+=(i+1)+' 0 obj\n'+objeto+'\nendobj\n';
  }
  return Buffer.from(pdf+'xref\n0 6\n'+entradas.join('\n')+'\ntrailer\n<< /Size 6 /Root 1 0 R >>\nstartxref\n'+pdf.length+'\n%%EOF\n');
}

for (const provedor of provedores) test('preparo '+provedor+' lê PDF em caminho longo com acento, inclusive com saída em pasta longa', t=>{
  const pasta=pastaTeste(t), plugin='analise-'+provedor;
  const longo=join(pasta,'pranchas com revisão '.repeat(6)+'A','projeto completo '.repeat(8)+'B');
  const bytes=pranchaPdf(), sha=createHash('sha256').update(bytes).digest('hex');
  // O próprio cwd precisa permitir iniciar o Node. O subdiretório de saída do Poppler cruza os 260.
  const saida=join(pasta,'a'.repeat(Math.max(2,232-pasta.length)),'x');
  for(const [arquivo,cwd] of [[join(longo,'projeção.pdf'),join(pasta,'inicial')],[join(pasta,'prancha.pdf'),saida]]) {
    gravar(arquivo,bytes);
    gravar(join(cwd,'entrada-editor.json'),{pecas:[{sha256:sha,caminho:arquivo}]});
    const r=cli(plugin,'preparar-peca',[sha,'texto'],cwd);
    assert.match(readFileSync(r.arquivo,'utf8'),/Prancha de ensaio/);
    assert.equal(cli(plugin,'preparar-peca',[sha,'texto'],cwd).reutilizado,true);
    const img=cli(plugin,'preparar-peca',[sha,'pagina','1','72','0','0','50','50'],cwd);
    assert.ok(cwd===saida ? img.arquivo.length>260 : arquivo.length>260);
    assert.equal(readFileSync(img.arquivo).subarray(1,4).toString(),'PNG');
    assert.equal(createHash('sha256').update(readFileSync(arquivo)).digest('hex'),sha);
    gravar(arquivo,'alterado');
    cli(plugin,'preparar-peca',[sha,'texto'],cwd,{erro:/conteúdo alterado/});
  }
});

for (const provedor of provedores) test('preparo '+provedor+' usa o Poppler pelo Git e pelo WinGet e recusa cache adulterado',
  {skip:process.platform!=='win32'},t=>{
  const pasta=pastaTeste(t), cwd=join(pasta,'execucao'), plugin='analise-'+provedor;
  const textoGit=join(process.env.ProgramFiles,'Git','ucrt64','bin','pdftotext.exe');
  const bin=join(process.env.LOCALAPPDATA,'PMVNI','ferramentas','poppler','Library','bin');
  assert.ok(existsSync(textoGit),'O teste de fallback exige o extrator de texto do Git para Windows.');
  assert.ok(existsSync(join(bin,'pdftoppm.exe')),'O teste exige o Poppler da instalação local PMVNI.');
  const bytes=pranchaPdf(), sha=createHash('sha256').update(bytes).digest('hex'), arquivo=join(cwd,'prancha.pdf');
  gravar(arquivo,bytes);
  gravar(join(cwd,'entrada-editor.json'),{pecas:[{sha256:sha,caminho:arquivo}]});
  const local=join(pasta,'config'), env={LOCALAPPDATA:local,PATH:join(pasta,'sem-path')};
  const pacote=join(local,'Microsoft','WinGet','Packages','oschwartz10612.Poppler.fixture');
  mkdirSync(join(pacote,'a-vazio'),{recursive:true});
  gravar(join(pacote,'a-vazio','leia.txt'),'sem binários');
  // O enumerador busca diretórios físicos. O diretório físico de teste recebe uma cópia do pacote.
  const real=join(pacote,'c-bin');
  mkdirSync(real);
  for(const arquivo of readdirSync(bin).filter(n=>n.toLowerCase()==='pdftoppm.exe'||n.endsWith('.dll'))) {
    copyFileSync(join(bin,arquivo),join(real,arquivo));
  }
  const tex=cli(plugin,'preparar-peca',[sha,'texto'],cwd,{env});
  assert.match(readFileSync(tex.arquivo,'utf8'),/Prancha de ensaio/);
  const img=cli(plugin,'preparar-peca',[sha,'pagina','1','72'],cwd,{env});
  assert.equal(readFileSync(img.arquivo).subarray(1,4).toString(),'PNG');
  gravar(img.arquivo,'cache divergente');
  cli(plugin,'preparar-peca',[sha,'pagina','1','72'],cwd,{env,erro:/cache inconsistente/});
});
