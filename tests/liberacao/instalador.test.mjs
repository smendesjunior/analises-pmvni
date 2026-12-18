import { test } from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { join } from 'node:path';

test('o instalador em PowerShell preserva a cópia anterior e respeita a instalação sem abrir o Editor',
    { skip: process.platform !== 'win32' }, () => {
    // Um Node iniciado pelo pwsh pode passar os módulos do PowerShell 7 ao executável 5.1.
    // Deixe o 5.1 montar os próprios caminhos, como na chamada pelo Explorer.
    const env = { ...process.env };
    for (const nome of Object.keys(env)) if (nome.toLowerCase() === 'psmodulepath') delete env[nome];
    const saida = execFileSync('powershell.exe', ['-NoProfile', '-ExecutionPolicy', 'Bypass', '-File',
        join(import.meta.dirname, 'instalador.ps1')], { encoding:'utf8', windowsHide:true, timeout:30000, env });
    assert.match(saida, /instalador-ok/);
});
