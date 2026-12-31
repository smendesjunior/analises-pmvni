import { test } from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import { mkdtempSync, rmdirSync, unlinkSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';

test('a retomada confere a etiqueta e o TRX exige aprovação por classe selecionada',
    { skip: process.platform !== 'win32' }, () => {
    const env = { ...process.env };
    for (const nome of Object.keys(env)) if (nome.toLowerCase() === 'psmodulepath') delete env[nome];
    execFileSync('powershell.exe', ['-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass',
        '-File', join(import.meta.dirname, 'garantias.ps1')], { env, windowsHide:true, stdio:'pipe' });
});

test('a fidelidade isola as pastas e distingue as entradas do cache', () => {
    execFileSync('python', ['-B', '-X', 'utf8', join(import.meta.dirname, 'fidelidade.py')],
        { windowsHide:true, stdio:'pipe' });
});

test('a publicação entrega os contratos 8.x e 9.x com a mesma cópia verificada e sem pacote de e-mail',
    { skip: process.platform !== 'win32' }, () => {
    const env = { ...process.env };
    for (const nome of Object.keys(env)) if (nome.toLowerCase() === 'psmodulepath') delete env[nome];
    const pasta = mkdtempSync(join(tmpdir(), 'pmvni-manifesto-'));
    const exe = join(pasta, 'Editor ficticio.exe');
    const dados = Buffer.alloc(1_100_000, 9);
    dados.write('MZ');
    const hash = createHash('sha256').update(dados).digest('hex').toUpperCase();
    function gerar() {
        return JSON.parse(execFileSync('powershell.exe', ['-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass',
            '-File', join(import.meta.dirname, 'manifesto.ps1'), '-Exe', exe, '-Esperado', hash],
            { encoding:'utf8', windowsHide:true, timeout:30000, env, stdio:'pipe' }));
    }
    writeFileSync(exe, dados, {flag:'wx'});
    try {
        const manifesto = gerar();
        const plugins = {ChatGpt:'1.1.30', Claude:'1.0.27', Antigravity:'1.0.9'};
        assert.equal(manifesto.Version, '9.0.0');
        assert.equal(manifesto.Build, '20261226120000');
        assert.equal(manifesto.Size, dados.length);
        assert.equal(manifesto.Sha256, hash);
        assert.equal(manifesto.Url,
            'https://github.com/smendesjunior/analises-pmvni/releases/download/build-20261226120000/EditorRelatoriosPMVNI.exe');
        // Contrato de entrada de 8.7.11. O bloco Components e o campo de 64 hex eram obrigatórios.
        assert.deepEqual(manifesto.Components, {...plugins, CorreioSha256:hash});
        assert.match(manifesto.Components.CorreioSha256, /^[0-9A-F]{64}$/);
        // A versão 9 lê apenas os plugins, sem endereço nem hash de componente adicional.
        assert.deepEqual(manifesto.Plugins, plugins);
        assert.equal(manifesto.Notes, 'Ensaio');
        dados[20] = 0;
        writeFileSync(exe, dados);
        assert.throws(gerar, erro => erro.status !== 0 && /SHA-256/.test(erro.stderr));
    } finally {
        unlinkSync(exe);
        rmdirSync(pasta);
    }
});
