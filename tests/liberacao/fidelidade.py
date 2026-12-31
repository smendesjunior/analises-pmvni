"""Regressão isolada do cache do verificador sem abrir o Editor."""
from pathlib import Path
from types import SimpleNamespace
from tempfile import TemporaryDirectory
from unittest.mock import Mock
import json
import sys
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / 'tools'))
import fidelidade as f


class Identidade(unittest.TestCase):
    def test_nome_e_pasta(self):
        with TemporaryDirectory() as tmp:
            f.CORPUS = Path(tmp)
            f.LOCAL = Path(tmp) / 'config.txt'
            (f.CORPUS / 'teste.json').write_text('{}')
            for nome in ('TESTE', '../outro', 'dados', 'teste.', 'dados_modelo'):
                with self.subTest(nome=nome), self.assertRaises(SystemExit):
                    f.LOCAL.write_text(json.dumps({'casos_locais': [{'nome': nome, 'dados': 'x'}]}))
                    f.casos()

    def test_reuso_so_com_a_mesma_entrada(self):
        with TemporaryDirectory() as tmp:
            ex = f.Execucao.__new__(f.Execucao)
            ex.run, ex.cache = Path(tmp), {}
            ex.verificador = Mock(return_value=SimpleNamespace(returncode=3))
            a, b = ex.run / 'a.json', ex.run / 'b.json'
            a.write_text('1')
            b.write_text('1')
            caso = dict(nome='exemplo', dados=a, instrucoes=False)
            ex.pdf_editor(caso)
            ex.pdf_editor(caso)
            self.assertEqual(ex.verificador.call_count, 1)
            a.write_text('2')
            ex.pdf_editor(caso)
            ex.pdf_editor(dict(caso, instrucoes=True))
            b.write_text('2')
            ex.pdf_editor(dict(caso, instrucoes=True, dados=b))
            self.assertEqual(ex.verificador.call_count, 4)


if __name__ == '__main__':
    unittest.main()
