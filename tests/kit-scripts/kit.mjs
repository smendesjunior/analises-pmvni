// Localiza o kit mestre dos plugins de análise para os testes dos scripts.
import { join } from 'node:path';
import { homedir } from 'node:os';
import { readFileSync } from 'node:fs';

export const KIT = process.env.PMVNI_KIT_PLUGINS
  ?? join(process.env.OneDriveConsumer || join(homedir(), 'OneDrive'), 'PMVNI', 'SIDNEY JUNIOR', 'KIT DE TREINAMENTO DE IA (PMVNI)', '01 - PLUGINS', 'plugins');
export const AC = join(KIT, 'analise-claude', 'skills', 'analise-claude');
export const AG = join(KIT, 'analise-chatgpt', 'skills', 'analise-chatgpt');
export const AA = join(KIT, 'analise-antigravity', 'skills', 'analise-antigravity');
export const RAIZ_AC = join(KIT, 'analise-claude');
export const RAIZ_AG = join(KIT, 'analise-chatgpt');

export const lerJson = f => JSON.parse(readFileSync(f, 'utf8'));
export const lerTexto = f => readFileSync(f, 'utf8');

// Arquivos que podem diferir entre os plugins de análise em scripts/ e references/.
export const DIFERENCAS_PERMITIDAS = new Set([
  'resolver-kit.mjs', 'sessoes.mjs', 'conferencias-complementares.md', 'fontes-do-kit.md',
  'grupos.json', 'integracao-editor.md', 'perfil-auditoria.json', 'perfil-grafica.json',
]);
