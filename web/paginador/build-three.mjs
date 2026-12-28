import { build } from 'esbuild';
import { readFile, writeFile } from 'node:fs/promises';
import { fileURLToPath } from 'node:url';
import path from 'node:path';

// O mesmo script é usado offline pelo WebView2 e via require() nos testes de geometria.
export async function empacotarThree({ conferir }) {
  const aqui = path.dirname(fileURLToPath(import.meta.url));
  const destino = path.resolve(aqui, '../../src/Pmvni.Imoveis/Visor');
  const origem = path.join(aqui, 'node_modules/three');
  const pacote = JSON.parse(await readFile(path.join(origem, 'package.json'), 'utf8'));
  const projeto = JSON.parse(await readFile(path.join(aqui, 'package.json'), 'utf8'));
  if (pacote.version !== projeto.devDependencies.three || pacote.license !== 'MIT')
    throw new Error('Confira a versão e a licença do Three.js instalado com npm ci.');

  const resultado = await build({
    absWorkingDir: aqui,
    entryPoints: ['src/visor/three.js'],
    bundle: true,
    format: 'iife',
    globalName: 'THREE',
    target: 'chrome120',
    // Evita incorporar milhares de linhas de GLSL com espaços finais no JS gerado.
    supported: { 'template-literal': false },
    minify: true,
    legalComments: 'eof',
    write: false,
    banner: { js: '// Three.js ' + pacote.version + ' + OrbitControls (MIT). Ver three-LICENSE.txt.' },
    // Os testes de ciclo de vida substituem temporariamente os controles e o renderizador.
    footer: { js: 'THREE={...THREE};if(typeof module==="object"&&module.exports)module.exports=THREE;' },
  });
  const normalizar = s => s.replaceAll('\r\n', '\n');
  for (const [nome, conteudo] of [
    ['three.min.js', resultado.outputFiles[0].text],
    ['three-LICENSE.txt', await readFile(path.join(origem, 'LICENSE'), 'utf8')],
  ]) {
    const arquivo = path.join(destino, nome);
    if (!conferir) await writeFile(arquivo, normalizar(conteudo));
    else if (normalizar(await readFile(arquivo, 'utf8')) !== normalizar(conteudo))
      throw new Error('Recurso diferente das fontes: ' + arquivo);
  }
  console.log((conferir ? 'Conferido' : 'Gerado') + ' Three.js ' + pacote.version + ' com OrbitControls.');
}
