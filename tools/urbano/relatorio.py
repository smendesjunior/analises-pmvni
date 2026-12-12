"""Cruza a lista mínima com o inventário publicado. Usa apenas a biblioteca padrão."""
from collections import Counter, defaultdict
from pathlib import Path
import json
import re
import unicodedata

RAIZ = Path(__file__).resolve().parents[2]
VISOR = RAIZ / "src/Pmvni.Imoveis/Visor"
SAIDA = RAIZ / "docs/auditoria/inventario-urbano.md"
SECOES = {
    "acesso": "Acessos e marcos", "administracao": "Administração e serviços públicos",
    "turismo": "Cultura e turismo", "praca": "Espaços públicos", "religiao": "Religião",
    "educacao": "Educação", "saude": "Saúde", "combustivel": "Combustíveis",
    "comercio": "Comércio", "servicos": "Bancos e serviços", "hospedagem": "Hospedagem e alimentação",
    "esporte": "Esporte", "transporte": "Transporte", "infraestrutura": "Infraestrutura",
    "natureza": "Paisagem", "via": "Vias e mobilidade", "territorio": "Território",
}

# Relações editoriais rastreáveis por ID, inclusive variações de grafia,
# conjuntos e ocupações compartilhadas. Não altera a categoria nem a geometria.
REFERENCIAS = {
    "Trevo central": "trevo-10",
    "Trevo São João de Viçosa": "trevo-1 trevo-2",
    "Fórum Desembargador José Vieira Coelho": "cnefe-109275554",
    "Prefeitura Municipal": "cnefe-220007053",
    "Ministério Público": "mpes-promotoria",
    "Delegacia da Polícia Civil": "cnefe-223920644",
    "Polícia Militar": "cnefe-39934675 cnefe-39938439",
    "Bombeiro Militar": "cnefe-201308291",
    "CIRETRAN": "cnefe-109275518",
    "Correios": "cnefe-39934558 cnefe-216756609 cnefe-196636207",
    "INCAPER": "incaper-vni",
    "IDAF": "idaf-vni",
    "CESAN": "cnefe-39931850 cnefe-39934696",
    "EDP": "cnefe-97791888",
    "Almoxarifado Central": "cnefe-98505796",
    "Secretaria Municipal de Obras": "pmvni-secretaria-6",
    "Secretaria Municipal de Agricultura": "pmvni-agricultura",
    "Secretaria Municipal de Assistência Social": "pmvni-secretaria-4",
    "Secretaria Municipal de Turismo": "pmvni-turismo",
    "Cartório de Registro de Imóveis": "cnefe-196634303",
    "Galeria Via Veneto": "cnefe-39936843",
    "Cartório de Registro Civil": "tjes-registro-civil",
    "Posto de Informações Turísticas": "pmvni-loja-agroturismo",
    "AMENA": "cnefe-39933289",
    "Sítio Lourenção": "osm-453709917",
    "Fazenda Saúde": "osm-453709370 cnefe-39935567 cnefe-39935568",
    "Igreja São Pedro de Alto Caxixe": "osm-9533128953",
    "Igreja São José do Alto Viçosa": "cnefe-215837507",
    "Igreja São José da Rodovia Pedro Cola": "osm-1054760110",
    "Igreja Presbiteriana": "cnefe-223920724",
    "Igreja Universal": "cnefe-39931659",
    "Fioravante Caliman": "inep-32030177",
    "Liberal Zandonadi": "inep-32030150",
    "Atílio Pizzol": "inep-32030126",
    "Antenor Honório Pizzol": "inep-32066562",
    "Antônio Roberto Feitosa": "inep-32030380",
    "Flor de Ipê": "inep-32081693",
    "James Yung": "inep-32073658",
    "Jardim Camargo": "inep-32071388",
    "Vovó Elvira": "inep-32071396",
    "Vovó Helena Sossai": "inep-32071370",
    "Projeto Semear": "pmvni-semear",
    "COOPEDUCAR": "inep-32073739",
    "APAE": "inep-32030037",
    "Policlínica": "cnefe-99324821",
    "SAMU": "cnes-7144024",
    "Multi Show Supermercados": "cnefe-39934206",
    "Pagotto Vila Betânia": "cnefe-39932586",
    "Pizzol São João de Viçosa": "cnefe-94370680",
    "Rádio Comunitária": "cnefe-39933424",
    "Farmácia São Bento": "cnefe-196635874",
    "CREVEN": "osm-11518891432",
    "Terminal Rodoviário": "cnefe-39934560",
    "Rampa de voo livre": "osm-969854703",
    "Caxixe Frio": "osm-3918603111",
    "Vila Betânia": "osm-3573536219",
    "São Miguel": "osm-3573536262",
    "Marmim": "osm-3573535598",
    "Trinta de Dezembro": "osm-3573536296",
    "Viçosinha": "osm-3502263697",
}

# Amostras para classes abertas. A existência de um estabelecimento ou de um
# trecho não comprova o universo, a propriedade pública ou a situação atual.
AMOSTRAS = {
    "Interseções BR-262": "trevo-12",
    "Rotatórias": "trevo-11",
    "Outros cartórios": "cnefe-109275557 tjes-tabelionato-notas",
    "Complexo da Festa da Polenta": "cnefe-39933304",
    "Outros espaços de eventos": "osm-1034884609",
    "Outras praças": "cnefe-39936964 cnefe-223920604 cnefe-196708899",
    "Parques infantis": "cnefe-201308264",
    "Outras igrejas e capelas": "cnefe-94370453 cnefe-99842412 cnefe-197215050",
    "Cemitérios": "cnefe-39935749 cnefe-215837514 cnefe-104689890",
    "Capelas mortuárias": "cnefe-104689890 cnefe-39937628",
    "Novas escolas de Vargem Grande": "inep-32030169",
    "Outras escolas": "inep-32071957 cnefe-223920554 cnefe-39939063",
    "Clínicas médicas": "cnes-550019 osm-4701409738",
    "Laboratórios": "cnes-9470379 cnes-9217428 cnes-2913240",
    "Outros equipamentos de saúde": "cnes-3046109 cnes-6059538",
    "Galerias comerciais do Centro": "cnefe-39936843",
    "Materiais de construção": "cnefe-39938721 cnefe-39936841 cnefe-39934826 cnefe-201303544 cnefe-94370536 cnefe-39937619",
    "Concessionárias": "cnefe-39936537",
    "Máquinas agrícolas": "cnefe-39933914 cnefe-223920536 cnefe-39933269",
    "Oficinas e centros automotivos": "cnefe-39936258 osm-13112569325",
    "Móveis e eletrodomésticos": "cnefe-39931663 cnefe-224714971 cnefe-39938577 cnefe-39934654 cnefe-39934630",
    "Armazéns e centros de distribuição": "osm-232914173",
    "Outras instituições financeiras": "osm-11506061459 cnefe-216007074",
    "Restaurantes do Centro": "cnefe-39934562 cnefe-109275478",
    "Outras hospedagens": "cnefe-39933430 cnefe-39938667 cnefe-39934152 osm-817354088",
    "Quadras municipais": "cnefe-201376279 cnefe-201303625 cnefe-39934110 cnefe-39934083",
    "Campos de São João de Viçosa": "cnefe-201308269",
    "Campos de Caxixe": "cnefe-39937595",
    "Campos de Vargem Grande": "cnefe-39935195",
    "Outros campos": "cnefe-223920647 cnefe-39935657 cnefe-216756825 cnefe-197188347",
    "Ginásios poliesportivos": "cnefe-39938775 cnefe-39935747 cnefe-94370456 cnefe-39935638",
    "Clubes recreativos": "cnefe-94369539 cnefe-216967055",
    "Estações da CESAN": "cnefe-196706469",
    "Armazéns agrícolas": "osm-232914173",
    "Lagos e reservatórios": "osm-343506419 cnefe-39891324",
}
GRUPOS = {
    "Pontes urbanas": lambda p: p["nome"].startswith("Ponte •"),
    "Torres de telecomunicações": lambda p: p["nome"].startswith("Torre de telecomunicações •"),
    "Silos": lambda p: p["subcategoria"] == "silo",
    "Abrigos de ônibus": lambda p: p["subcategoria"] == "abrigo",
    "Pontos de embarque e desembarque": lambda p: p["subcategoria"] in {"abrigo", "embarque"},
}
AVISOS = {
    "Pontes urbanas": "Separar os vãos urbanos e rurais do conjunto municipal.",
    "Quadras municipais": "Conferir a titularidade.",
    "Praça São Pedro": "Conferir se é outra denominação da Praça Padre Emílio.",
    "Praças de São João de Viçosa": "Há um parquinho no cadastro. Falta identificar a praça.",
    "Torre de TV": "As torres do OSM não comprovam a função de transmissão de TV.",
    "Pizzol Vila Betânia": "O estabelecimento Pizol de Esplanada tem outra localização.",
    "Sicoob Centro": "Conferir unidade distinta do Sicoob de São Pedro.",
    "Igreja São Pedro de Alto Caxixe": "Rever possível correspondência com a Igreja Católica de Caxixe.",
    "Igreja São José do Alto Viçosa": "Conferir invocação e denominação da comunidade.",
    "Estacionamentos públicos": "A titularidade dos estacionamentos ainda requer conferência.",
    "Alto Bananeiras": "Conferir possível variante Alto da Bananeira.",
    "São Antônio": "Distinguir Santo Antônio da Serra e Santo Antônio do Oriente.",
    "Campos Verdes": "Conferir se corresponde a Campo Verde, em Caxixe.",
    "Sossai": "Conferir relação com Vale do Sossai.",
    "Reservatórios elevados": "O tipo do reservatório de Camargo não está comprovado.",
    "Avenida Lorenzo Zandonadi": "A base 3D registra Rua Lorenzo Zandonadi. Confirmar a denominação oficial.",
    "Avenida Máximo Zandonadi": "A base 3D registra Avenida Máximo Zandonade.",
}

def chave(texto):
    s = unicodedata.normalize("NFD", texto.casefold())
    return " ".join(re.findall("[a-z0-9]+", "".join(c for c in s if not unicodedata.combining(c))))


def via(texto):
    s = re.sub(r"^(avn|av) ", "avenida ", chave(texto))
    return re.sub(r"^rod (es )", r"\1", s)


def alvos():
    secao = None
    entradas = defaultdict(list)
    for linha in Path(__file__).with_name("levantamento.txt").read_text(encoding="utf-8-sig").splitlines():
        linha = linha.strip()
        if not linha or linha.startswith("#"):
            continue
        if linha.startswith("[") and linha.endswith("]"):
            secao = linha[1:-1]
            continue
        if not secao or linha in entradas[secao]:
            raise ValueError(f"Entrada sem seção ou repetida em {secao} — {linha}")
        entradas[secao].append(linha)
    return entradas


def tabela(titulo, linhas):
    def formatar(celulas):
        return "| " + " | ".join(str(c).replace("|", r"\|").replace("\n", " ") for c in celulas) + " |"
    return [formatar(titulo), formatar(["---"] * len(titulo)), *map(formatar, linhas), ""]


def conferir(pontos, entradas, eixos):
    ids = {r["id"]: r for r in pontos}
    if len(ids) != len(pontos):
        raise ValueError("ID de ponto repetido")
    idx = defaultdict(set)
    locais = Counter(chave(r["bairroQgis"]) for r in pontos if r.get("bairroQgis"))
    for r in pontos:
        for nome in [r["nome"], *r["aliases"]]:
            idx[(r["categoria"], chave(nome))].add(r["id"])
    resultado = defaultdict(list)
    for secao, nomes in entradas.items():
        for nome in nomes:
            amostra = nome in AMOSTRAS or nome in GRUPOS
            if nome in GRUPOS:
                achados = [p["id"] for p in pontos if GRUPOS[nome](p)]
            elif nome in REFERENCIAS or nome in AMOSTRAS:
                achados = (REFERENCIAS.get(nome) or AMOSTRAS[nome]).split()
            else:
                achados = sorted(idx[secao, chave(nome)])
            erro = set(achados) - ids.keys()
            if erro:
                raise ValueError(f"Rever associação de {nome} — {sorted(erro)}")
            trechos = eixos[via(nome)] if secao == "via" else []
            avisos = []
            if nome in AVISOS:
                avisos.append(AVISOS[nome])
            if secao == "territorio" and locais[chave(nome)]:
                avisos.append(f"Registros com o mesmo nome de bairro na malha municipal — {locais[chave(nome)]}.")
            if trechos:
                avisos.append("Eixo 3D — " + ", ".join(sorted(set(trechos))) + ". Conferir traçado e seções.")
            if not achados:
                status = "Eixo" if trechos else "Sem vínculo"
                if not avisos:
                    avisos.append("Identificar, delimitar e levantar." if secao in {"territorio", "via"} else "Identificar e localizar.")
            else:
                regs = [ids[i] for i in achados]
                if not any(r["utm"] for r in regs):
                    status = "Sem posição"
                elif amostra:
                    status = "Amostra"
                elif any(r["modelos"] for r in regs):
                    status = "Com FID"
                else:
                    status = "Com posição"
                avisos.append(", ".join(f"{s} ({n})" for s, n in sorted(Counter(r["situacao"] for r in regs).items())))
                if amostra:
                    avisos.append("Rever abrangência.")
            codigos = ", ".join(achados) or "—"
            if nome in GRUPOS and len(achados) > 10:
                codigos = f"{len(achados)} itens na lista de {SECOES[ids[achados[0]]['categoria']]}"
            resultado[secao].append((nome, status, codigos, " ".join(avisos)))
    return resultado


def resumo(pontos):
    return len(pontos), sum(bool(r["utm"]) for r in pontos), sum(bool(r["modelos"]) for r in pontos), len(
        {fid for r in pontos for fid in r["modelos"]}
    )


def relatorio(inventario, entradas, ruas):
    pontos = inventario["pontos"]
    vias = defaultdict(list)
    for _, nome, vertices, *_ in ruas:
        if nome and len(vertices) >= 2:
            vias[via(nome)].append(nome)
    cruzamento = conferir(pontos, entradas, vias)
    situacoes = Counter(p["situacao"] for p in pontos)
    bairros = defaultdict(list)
    por_categoria = defaultdict(list)
    for p in pontos:
        por_categoria[p["categoria"]].append(p)
        bairros[p.get("bairroQgis") or "Sem atribuição pela malha"].append(p)
    total, pos, com_modelo, modelos = resumo(pontos)
    total_alvos = sum(map(len, entradas.values()))
    status = ["Sem vínculo", "Eixo", "Sem posição", "Amostra", "Com posição", "Com FID"]
    contagem = []
    geral = Counter()
    for secao, resultados in cruzamento.items():
        c = Counter(v[1] for v in resultados)
        contagem.append([SECOES.get(secao, secao), len(resultados), *(c[k] for k in status)])
        geral.update(c)
    contagem.append(["**Total**", total_alvos, *(geral[k] for k in status)])

    saida = [
        "# Inventário urbano de Venda Nova do Imigrante", "",
        f"Levantamento de {inventario['data']}. O roteiro contém **{total_alvos} alvos** em {len(entradas)} seções, "
        f"incluindo {len(entradas['territorio'])} áreas territoriais e {len(entradas['via'])} vias ou classes de circulação. "
        f"O cadastro reúne **{total} registros**, dos quais {pos} têm posição e {total-pos} aguardam localização. "
        f"Há {com_modelo} registros associados a {modelos} identificadores de modelo distintos. Uma instituição pode ocupar vários blocos e um bloco pode abrigar diversas instituições.", "",
        f"**{geral['Sem vínculo']} alvos sem vínculo** exigem investigação. Outros {geral['Eixo']} têm apenas correspondência com nomes de eixos e "
        f"{geral['Sem posição']} remetem exclusivamente a registros sem posição. As classes com amostras continuam abertas. "
        "Nenhuma dessas contagens certifica a fidelidade arquitetônica ou a cobertura integral de um lugar.", "",
        "## Leitura das contagens", "",
        "- Cada linha de `levantamento.txt` conta uma vez na sua seção. A lista de pontos inclui achados adicionais, referências históricas e serviços instalados no mesmo imóvel.",
        "- A comparação usa nomes e apelidos completos da mesma categoria, sem distinguir caixa, pontuação ou acentos. Há também associações editoriais explícitas por ID para grafias, grupos e serviços compartilhados. O cruzamento não move pontos.",
        "- **Sem vínculo** indica ausência de associação neste cruzamento. Outras camadas do visor podem representar o elemento. **Eixo** indica somente o nome da via em `municipio3d.json`, após expandir abreviaturas. O levantamento transversal permanece necessário.",
        "- **Sem posição** exige rever a implantação. **Amostra** indica exemplos de uma classe ou parte de um conjunto. **Com posição** exige conferir identidade, acessos, implantação e representação. Coordenadas podem indicar entradas, eixos ou referências cartográficas.",
        "- **Com FID** indica vínculo com ao menos uma malha do visor. Conferir geometria, altura, coberturas, materiais e fachadas, em especial nos casos históricos ou provisórios. Praças, trevos e demais estruturas desenhadas em outras camadas podem ter geometria sem FID de edifício.", "",
        *tabela(["Seção", "Alvos", *status], contagem),
        "## Situações registradas no cadastro", "",
        *tabela(["Situação", "Registros"], sorted(situacoes.items())),
        "## Localizações pendentes", "",
        *tabela(["ID", "Nome", "Motivo ou providência"], (
            (p["id"], p["nome"], p.get("observacao") or p.get("verificacao") or "Apurar a posição.")
            for p in pontos if not p["utm"])),
        "## Conferência item a item", "",
        "Os códigos apontam para a lista nominal ao final. As associações por amostra não pretendem enumerar todos os exemplares de uma classe.", ""
    ]
    for secao, resultados in cruzamento.items():
        saida += ["### " + SECOES.get(secao, secao), "",
                  *tabela(["Alvo", "Cruzamento", "IDs", "Situação e pendências"], resultados)]

    saida += [
        "## Distribuição pelas áreas do cadastro", "",
        "Agrupamento pelo campo `bairroQgis` de cada registro. Mantêm-se os nomes da malha municipal. Um ponto de localidade, uma grafia alternativa ou um endereço não comprovam o limite territorial. Registros sem atribuição incluem áreas rurais, casos sem posição e sobreposições.", "",
        *tabela(["Área", "Registros", "Com posição", "Com modelo", "FIDs distintos"],
                ([bairro, *resumo(grupo)] for bairro, grupo in sorted(bairros.items()))),
        "## Lista nominal e pendências por registro", "",
        "Os FIDs indicam a identidade original usada pelo visor. Os IDs do inventário permitem consultar no JSON o endereço, as fontes, as coordenadas em SIRGAS 2000 / UTM 24S, os polígonos disponíveis e os níveis de confiança. As ressalvas específicas complementam as verificações gerais acima.", ""
    ]
    for secao, grupo in sorted(por_categoria.items()):
        linhas = []
        for p in sorted(grupo, key=lambda p: (chave(p["nome"]), p["id"])):
            notas = " ".join(filter(None, (p.get("observacao"), p.get("verificacao"))))
            linhas.append([p["id"], p["nome"], p.get("bairroQgis") or p.get("bairro") or "—", p["situacao"],
                           ", ".join(map(str, p["modelos"])) or "—", notas or "—"])
        saida += [f"### {SECOES.get(secao, secao)} · {len(grupo)} registros", "",
                  *tabela(["ID", "Registro", "Bairro ou localidade", "Situação", "FIDs", "Ressalva específica"], linhas)]

    saida += [
        "## Reprodução e fontes", "",
        "Na raiz do repositório, execute `python tools/urbano/relatorio.py`. A geração usa a biblioteca padrão do Python e os arquivos locais abaixo.", "",
        "- [Roteiro mínimo](../../tools/urbano/levantamento.txt) e [regras de associação](../../tools/urbano/relatorio.py).",
        "- [Inventário publicado](../../src/Pmvni.Imoveis/Visor/lugares.json) e [eixos do visor](../../src/Pmvni.Imoveis/Visor/municipio3d.json).",
        "- [Fontes oficiais, método de seleção e licenças](../../tools/urbano/fontes-oficiais.md).",
        "- " + inventario["credito"], ""
    ]
    return "\n".join(saida)


if __name__ == "__main__":
    dados = json.loads((VISOR / "lugares.json").read_bytes())
    vias = json.loads((VISOR / "municipio3d.json").read_bytes())["roads"]
    texto = relatorio(dados, alvos(), vias)
    SAIDA.parent.mkdir(exist_ok=True, parents=True)
    SAIDA.write_bytes(texto.encode("utf-8"))
    print(SAIDA.relative_to(RAIZ))
