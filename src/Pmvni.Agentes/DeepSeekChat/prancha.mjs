import { writeFile } from 'node:fs/promises';

const linhas = [
  'P01 / PAGINA 1 - PROJETO INTEGRALMENTE FICTICIO - PESQUISA',
  'Obra nova: residencia unifamiliar, uma unidade, dois pavimentos.',
  'Lote 4, Q7, Rua das Acacias 120, inscricao 01020030004001.',
  'Lote retangular: 30 x 40 m, 1.200 m2. Projecao: 300 m2.',
  'Area computavel: 450 m2. Area permeavel: 240 m2.',
  'Implantacao: frente 5 m, fundos 15 m, lateral A 6 m e B 9 m.',
  'Corte indicado: 6,20 m desde piso terreo. Altura ao terreno ausente.',
  'Terreo: sala 18 m2, J1 janela 1,50 x 1,20 m, abertura util sem medida.',
  'Banheiro B1: piso 4 m2. Janela sem cota. Porta P1, largura 0,80 m.',
  'Circulacao interna indicada com largura de 0,92 m.',
  'Escada: 16 espelhos; altura e pisos sem cota, sem guarda-corpo descrito.',
  'Uma vaga declarada, sem cotas. Acesso da rua indicado, sem perfil.',
  'Calha indicada; destino da agua pluvial nao informado.',
  'Croqui esquematico sem escala. Unica peca entregue pelo processo.',
  'Sem responsabilidade tecnica, matricula, topografia ou memoriais.',
  'Sem despacho anterior, licencas ou fontes normativas no processo.',
];
const stream = '0.8 w 75 115 300 240 re S 135 205 150 120 re S\nBT /F1 11 Tf 15 TL 55 748 Td\n' +
  linhas.map(l => `(${l}) Tj T*`).join('\n') + '\nET\n';
const objetos = [
  '<< /Type /Catalog /Pages 2 0 R >>', '<< /Type /Pages /Kids [3 0 R] /Count 1 >>',
  '<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /Font << /F1 4 0 R >> >> /Contents 5 0 R >>',
  '<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>', `<< /Length ${stream.length} >>\nstream\n${stream}endstream`,
];
let pdf = '%PDF-1.4\n';
const offsets = objetos.map((objeto, i) => {
  const inicio = pdf.length;
  pdf += `${i + 1} 0 obj\n${objeto}\nendobj\n`;
  return inicio;
});
const xref = pdf.length;
pdf += 'xref\n0 6\n0000000000 65535 f \n' + offsets.map(n => `${String(n).padStart(10, '0')} 00000 n \n`).join('');
await writeFile(process.argv[2], pdf + `trailer\n<< /Size 6 /Root 1 0 R >>\nstartxref\n${xref}\n%%EOF\n`, { encoding: 'ascii', flag: 'wx' });
