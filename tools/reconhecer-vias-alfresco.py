"""Reconhece vias cadastradas no texto da obra e exporta vínculos com evidência."""
import argparse
import hashlib
import json
import re
import struct
import unicodedata
from pathlib import Path


def normalizar(s):
    s = ''.join(c for c in unicodedata.normalize('NFD', s.upper()) if not unicodedata.combining(c))
    return re.sub(r'\s+', ' ', s)


def nomes(dbf, campo):
    data = dbf.read_bytes()
    header, length = struct.unpack_from('<HH', data, 8)
    offset = 1
    for i in range(32, header-1, 32):
        size = data[i+16]
        if data[i:i+11].rstrip(b'\0').decode() == campo:
            break
        offset += size
    else:
        raise ValueError(campo)
    for pos in range(header, len(data)-length+1, length):
        if data[pos] != 42:
            yield data[pos+offset:pos+offset+size].strip().decode('utf-8')


def canon(s):
    return re.sub(r'\b(?:AVENIDA|AVN|AV)\.?\s+', 'AVENIDA ', normalizar(s))


def executar(a, shapes, destino):
    banco = a/'BANCO DE DADOS JSON'
    load = lambda f: json.loads(f.read_text(encoding='utf-8-sig'))
    docs = load(banco/'indice.json')['Documentos']
    revisoes = load(a/'vinculos-imoveis-alfresco-v1.json')
    conhecidos = {v['Relativo'] for v in revisoes}
    ruas = {}
    for nome in nomes(shapes/'Logradouro.dbf','NomeLogra'):
        key = canon(nome.strip())
        if re.match(r'^(RUA|AVENIDA|ESTRADA|RODOVIA|TRAVESSA|PRACA|ALAMEDA) [A-Z0-9]', key):
            ruas[key] = re.sub(r'^Avn ', 'Avenida ', nome.title())
    via = re.compile(r'(?<!\w)(?:'+ '|'.join(map(re.escape,sorted(ruas,key=len,reverse=True))) + r')(?!\w)')
    contexto = re.compile(r'\b(?:LOCALIZAD[OA]|SITUAD[OA]|LOC\.|ENDERECO (?:DA OBRA|DO IMOVEL|DO TERRENO))\s*[:,\-]?\s*(?:(?:NA|NO|A|EM)\s+)?$')
    dominio = re.compile(r'\b(?:OBRA|PROJETO|IMOVEL|CONSTRUCAO|TERRENO|LOTE|EDIFICACAO|PAVIMENTOS?|RESIDENCIAL|HABITE.SE|AREA)\b')
    bairros = {canon(n.strip()): n.strip().title() for n in nomes(shapes/'Bairros.dbf','BAIRRO') if n.strip()}
    bairro = re.compile(r'^[\s,.-]*(?:BAIRRO\s+)?('+'|'.join(map(re.escape,sorted(bairros,key=len,reverse=True)))+r')\b')
    for doc in docs:
        r = doc['Relativo']
        if r in conhecidos or doc['Dados']['Enderecos']: continue
        raw = load(banco/doc['JsonOCR'])
        if raw['Relativo'].replace('\\','/') != r: raise ValueError(r)
        txt = raw['Texto']
        t = canon(txt)
        encontrados = {}
        for m in via.finditer(t):
            antes = t[max(0,m.start()-180):m.start()]
            ancora = contexto.search(antes)
            if not ancora or not dominio.search(antes[:ancora.start()]): continue
            if re.search(r'RECIBO|ARRECADACAO|RESIDENTE|DOMICILIAD|SEDE DA|SEDE DE|PREFEITURA|PESSOA JURIDICA|CNPJ|CPF|CONFRONTA', antes): continue
            # Evita aceitar um prefixo que também seja nome de outra rua.
            depois = t[m.end():m.end()+65]
            if not re.match(r'^(?:$|[.,;:/\-]|\s+(?:\d|BAIRRO|EM|S/N|LOTE|N[º°.]|VILA|MEDINDO|VENDA|CADASTR|CEP|CENTRO|ESQUINA|QUADRA|NO BAIRRO)\b)', depois): continue
            numero = re.match(r"^\s*,\s*(?:(?:N[º°.°'’]*|NO)\s*)?(\d{1,5}|S/N)(?=\s*[,;-])", depois)
            sufixo = ', '+numero[1] if numero else ''
            regiao = bairro.match(depois[numero.end():] if numero else depois)
            if regiao: sufixo += ', bairro '+bairros[regiao[1]]
            encontrados[ruas[m.group()]+sufixo] = t[max(0,m.start()-125):m.end()+60]
        if len(encontrados)!=1: continue
        key, trecho = next(iter(encontrados.items()))
        revisoes.append(dict(Relativo=r,Sha256Texto=hashlib.sha256(txt.replace('\r\n','\n').encode()).hexdigest().upper(),Enderecos=[key],Inscricoes=doc['Dados']['Inscricoes'],Loteamentos=doc['Dados']['Loteamentos'],TerrenosCandidatos=doc['Dados']['TerrenosCandidatos'],Fundamento='Via do cadastro municipal identificada no campo de localização do imóvel. Trecho normalizado: '+trecho))
    destino.write_text(json.dumps(revisoes,indent=2,ensure_ascii=False),encoding='utf-8')
    print(len(revisoes)-len(conhecidos),'novos vínculos')

if __name__=='__main__':
    p=argparse.ArgumentParser(description=__doc__)
    for nome in ('alfresco','shapes','saida'): p.add_argument(nome,type=Path)
    args=p.parse_args()
    if args.saida.resolve() == (args.alfresco/'vinculos-imoveis-alfresco-v1.json').resolve(): p.error('Use uma saída de trabalho.')
    executar(args.alfresco,args.shapes,args.saida)

