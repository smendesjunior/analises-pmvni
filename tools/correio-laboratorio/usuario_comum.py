"""Reduz os privilégios da própria coleta descartável para os de uma sessão comum."""

import ctypes as ct
import os
from pathlib import Path


def integridade_media():
    # Executar somente depois de runas /trustlevel:0x20000 e da verificação
    # de isolamento em medir.py. O usuário padrão da Sandbox tem nível alto.
    if (os.environ.get("USERNAME", "").lower() != "wdagutilityaccount" or
            Path(__file__).parent != Path("C:/Lab") or
            ct.WinDLL("shell32").IsUserAnAdmin()):
        raise RuntimeError("Exige o processo de laboratório sem privilégios administrativos.")
    seguranca = ct.WinDLL("advapi32", use_last_error=True)
    kernel = ct.WinDLL("kernel32")
    rotulo = 25  # TokenIntegrityLevel
    medio = 8192

    class Rotulo(ct.Structure):
        _fields_ = [("sid", ct.c_void_p), ("atributos", ct.c_uint32)]

    def conferir(ok):
        if not ok:
            raise ct.WinError(ct.get_last_error())

    def nivel():
        dados = ct.create_string_buffer(256)
        n = ct.c_uint32()
        conferir(seguranca.GetTokenInformation(token, rotulo, dados, ct.sizeof(dados), ct.byref(n)))
        sid = ct.c_void_p(Rotulo.from_buffer(dados).sid)
        seguranca.GetSidSubAuthorityCount.restype = ct.POINTER(ct.c_ubyte)
        seguranca.GetSidSubAuthority.restype = ct.POINTER(ct.c_uint32)
        ultimo = seguranca.GetSidSubAuthorityCount(sid)[0] - 1
        return seguranca.GetSidSubAuthority(sid, ultimo)[0]

    token = ct.c_void_p()
    kernel.GetCurrentProcess.restype = ct.c_void_p
    atual = ct.c_void_p(kernel.GetCurrentProcess())
    # TOKEN_QUERY | TOKEN_ADJUST_DEFAULT, exclusivamente para o próprio processo.
    conferir(seguranca.OpenProcessToken(atual, 0x08 | 0x80, ct.byref(token)))
    try:
        origem = nivel()
        if origem > medio:
            sid = ct.c_void_p()
            conferir(seguranca.ConvertStringSidToSidW("S-1-16-8192", ct.byref(sid)))
            try:
                novo = Rotulo(sid, 0x20)  # SE_GROUP_INTEGRITY
                tamanho = ct.sizeof(novo) + seguranca.GetLengthSid(sid)
                conferir(seguranca.SetTokenInformation(token, rotulo, ct.byref(novo), tamanho))
            finally:
                kernel.LocalFree(sid)
        efetivo = nivel()
        if efetivo != medio or ct.WinDLL("shell32").IsUserAnAdmin():
            raise RuntimeError("A coleta não está em nível de integridade médio.")
        return {"inicial": origem, "efetivo": efetivo}
    finally:
        kernel.CloseHandle(token)
