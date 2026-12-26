"""Controle do laboratório. Usa apenas arquivos e mensagens descartáveis locais."""

import errno
import json
import os
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

from servidor import CONTAS, Laboratorio, gravar_json, processar_controle


def violacao(codigo):
    erro = PermissionError(errno.EACCES, "bloqueio de teste")
    erro.winerror = codigo
    return erro


class ControleLaboratorio(unittest.TestCase):
    def setUp(self):
        temporario = tempfile.TemporaryDirectory()
        self.addCleanup(temporario.cleanup)
        self.controle = Path(temporario.name) / "controle.json"
        self.estatisticas = Path(temporario.name) / "estatisticas.json"
        self.lab = Laboratorio(64)
        self.caixa = self.lab.contas[CONTAS[0]]["INBOX"]
        self.inicial = self.caixa.proximo
        gravar_json(self.estatisticas, {})

    def executar(self):
        processar_controle(self.lab, self.controle, self.estatisticas)

    def ordem(self, acao):
        gravar_json(self.controle, {"acao": acao})
        self.executar()

    def contadores(self):
        return json.loads(self.estatisticas.read_text(encoding="utf-8"))

    def unica(self):
        self.assertFalse(self.controle.exists())
        self.assertEqual(self.inicial + 1, self.caixa.proximo)
        self.assertEqual({"controlado": 1}, self.contadores())

    def test_estatisticas_sem_liberar_pasta_ou_alterar_contadores(self):
        self.ordem("restringir")
        antes = self.contadores()
        self.lab.estatisticas["FETCH"] += 2
        self.ordem("estatisticas")
        self.ordem("estatisticas")
        self.assertEqual(antes | {"FETCH": 2}, self.contadores())
        self.assertIn(id(self.caixa), self.lab.restritas)
        self.assertEqual(self.inicial, self.caixa.proximo)
        self.ordem("liberar")
        self.assertNotIn(id(self.caixa), self.lab.restritas)

    def test_repeticao_limitada_a_primitiva_bloqueada(self):
        for metodo, codigo in (("read_text", 32), ("write_text", 33), ("replace", 5), ("unlink", 32)):
            with self.subTest(metodo=metodo):
                self.inicial = self.caixa.proximo
                self.lab.estatisticas.clear()
                gravar_json(self.controle, {"acao": "receber"})
                operacao = getattr(Path, metodo)
                chamadas = []

                def bloquear(caminho, *args, **kwargs):
                    chamadas.append(caminho)
                    if metodo == "unlink":
                        self.assertEqual({"controlado": 1}, self.contadores())
                    if len(chamadas) <= 2:
                        raise violacao(codigo)
                    return operacao(caminho, *args, **kwargs)

                with patch.object(Path, metodo, bloquear), patch("servidor.time.sleep") as esperar:
                    self.executar()
                self.assertEqual(3, len(chamadas))
                self.assertEqual(2, esperar.call_count)
                self.unica()

    def test_falha_persistente_nao_confirma_nem_reaplica_acao(self):
        gravar_json(self.controle, {"acao": "receber"})
        with patch.object(Path, "unlink", side_effect=violacao(32)), patch("servidor.time.sleep") as esperar:
            with self.assertRaises(PermissionError):
                self.executar()
        self.assertEqual(40, esperar.call_count)
        self.assertTrue(self.controle.is_file())
        self.assertEqual(self.inicial + 1, self.caixa.proximo)
        self.assertEqual({"controlado": 1}, self.contadores())

    def test_falhas_da_acao_e_erros_de_disco_nao_sao_repetidos(self):
        gravar_json(self.controle, {"acao": "receber"})
        with patch("servidor.time.sleep") as esperar:
            with patch.object(self.lab, "controlar", side_effect=violacao(32)) as aplicar:
                with self.assertRaises(PermissionError):
                    self.executar()
                aplicar.assert_called_once()
            with patch.object(Path, "replace", side_effect=OSError(errno.ENOSPC, "sem espaço")):
                with self.assertRaises(OSError) as resultado:
                    self.executar()
                self.assertEqual(errno.ENOSPC, resultado.exception.errno)
            esperar.assert_not_called()
        self.assertTrue(self.controle.exists())
        self.assertEqual(self.inicial + 1, self.caixa.proximo)
        self.assertEqual({}, self.contadores())

    def test_ordem_invalida_nao_altera_mensagens(self):
        self.controle.write_bytes(b"{")
        self.executar()
        self.assertEqual({"ordensInvalidas": 1}, self.contadores())
        self.assertEqual(self.inicial, self.caixa.proximo)
        self.assertFalse(self.controle.exists())

    @unittest.skipUnless(os.name == "nt", "Bloqueios de arquivo do Windows")
    def test_leitura_substituicao_e_remocao_com_bloqueios_reais(self):
        import msvcrt

        gravar_json(self.controle, {"acao": "receber"})
        with self.controle.open("r+b") as leitura, self.estatisticas.open("rb") as destino:
            msvcrt.locking(leitura.fileno(), msvcrt.LK_NBLCK, 1)
            with self.controle.open("rb") as exclusao:
                # Remover cada trava somente ao observar a falha anterior.
                bloqueados = iter((leitura, destino, exclusao))

                def liberar(_):
                    next(bloqueados).close()

                with patch("servidor.time.sleep", side_effect=liberar) as esperar:
                    self.executar()
                self.assertEqual(3, esperar.call_count)
        self.unica()


if __name__ == "__main__":
    unittest.main()
