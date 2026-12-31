namespace Pmvni.Composicao;

/// <summary>CRC-32 (IEEE) dos blocos PNG e das entradas ZIP, acumulado em partes sem reter o arquivo.</summary>
public static class Crc32
{
    static readonly uint[] Tabela = Construir();

    static uint[] Construir()
    {
        var tabela = new uint[256];
        for (uint i = 0; i < tabela.Length; i++)
        {
            var valor = i;
            for (var bit = 0; bit < 8; bit++)
                valor = (valor >> 1) ^ ((valor & 1) == 0 ? 0 : 0xEDB88320u);
            tabela[i] = valor;
        }
        return tabela;
    }

    public static uint Calcular(ReadOnlySpan<byte> dados, uint anterior = 0)
    {
        var valor = ~anterior;
        foreach (var b in dados)
            valor = (valor >> 8) ^ Tabela[(byte)(valor ^ b)];
        return ~valor;
    }
}
