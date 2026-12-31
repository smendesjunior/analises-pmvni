using System.Buffers.Binary;
using System.IO.Compression;
using Pmvni.Composicao.Figuras;

namespace Pmvni.Composicao;

/// <summary>Confere os bytes exatos que serão incorporados. O paginador também exige a decodificação pelo navegador.</summary>
public static class ImagemDoRelatorio
{
    public const int LimiteBytes = 50 * 1024 * 1024;
    // Limita a superfície em RGBA a 256 MiB, mesmo para arquivos muito pequenos e repetitivos.
    const int LimitePixels = 64 * 1024 * 1024;

    public static bool Valida(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length > LimiteBytes || TamanhoImagem.Ler(bytes) is not { } t || (long)t.Largura * t.Altura > LimitePixels)
            return false;
        return CaminhoImagem.ExtensaoPelaAssinatura(bytes) switch
        {
            "png" => Png(bytes, t.Largura, t.Altura),
            "gif" => bytes.Length > 14 && bytes[13..].Contains((byte)0x3b),
            "jpg" => Jpeg(bytes),
            "webp" => true, // TamanhoImagem já verifica o comprimento do contêiner RIFF e do bloco inicial.
            _ => false
        };
    }

    static bool Jpeg(ReadOnlySpan<byte> bytes)
    {
        ReadOnlySpan<byte> scan = [0xff, 0xda], fim = [0xff, 0xd9];
        var inicio = bytes.IndexOf(scan);
        return inicio >= 0 && bytes[(inicio + 2)..].IndexOf(fim) >= 0;
    }

    // Os dados comprimidos podem ocupar vários IDAT. Conferir só dimensões ou IEND deixa passar um fluxo incompleto.
    static bool Png(ReadOnlySpan<byte> bytes, int largura, int altura)
    {
        if (bytes.Length < 45 || !bytes[12..16].SequenceEqual("IHDR"u8) || BinaryPrimitives.ReadUInt32BigEndian(bytes[8..]) != 13
            || bytes[26] != 0 || bytes[27] != 0 || bytes[28] > 1) return false;
        var profundidade = bytes[24];
        var cor = bytes[25];
        var canais = cor switch
        {
            0 when profundidade is 1 or 2 or 4 or 8 or 16 => 1,
            2 when profundidade is 8 or 16 => 3,
            3 when profundidade is 1 or 2 or 4 or 8 => 1,
            4 when profundidade is 8 or 16 => 2,
            6 when profundidade is 8 or 16 => 4,
            _ => 0
        };
        if (canais == 0) return false;
        using var idat = new BlocosPng();
        var paleta = false;
        for (var posicao = 8; posicao <= bytes.Length - 12;)
        {
            var bloco = bytes[posicao..];
            var tamanho = BinaryPrimitives.ReadInt32BigEndian(bloco);
            if (tamanho < 0 || tamanho > bloco.Length - 12) return false;
            var tipo = bloco[4..8];
            if (Crc32.Calcular(bloco.Slice(4, 4 + tamanho)) != BinaryPrimitives.ReadUInt32BigEndian(bloco[(8 + tamanho)..])) return false;
            if (tipo.SequenceEqual("PLTE"u8)) paleta = tamanho is > 0 and <= 768 && tamanho % 3 == 0;
            else if (tipo.SequenceEqual("IDAT"u8)) idat.Write(bloco.Slice(8, tamanho));
            else if (tipo.SequenceEqual("IEND"u8))
                return tamanho == 0 && (cor != 3 || paleta) && idat.Length > 0 &&
                    ConferirLinhas(idat, largura, altura, canais * profundidade, bytes[28] == 1);
            else if (posicao != 8 && (tipo[0] & 32) == 0) return false; // bloco crítico desconhecido
            posicao += tamanho + 12;
        }
        return false;
    }

    // Um EOF comum pode ser aceito pelo ZLibStream mesmo sem a soma Adler-32 final. Se o
    // descompressor ainda pedir dados depois do último IDAT, a imagem está truncada.
    sealed class BlocosPng : MemoryStream
    {
        public override int Read(byte[] buffer, int offset, int count) =>
            count > 0 && Position >= Length ? throw new EndOfStreamException() : base.Read(buffer, offset, count);
        public override int Read(Span<byte> buffer) =>
            !buffer.IsEmpty && Position >= Length ? throw new EndOfStreamException() : base.Read(buffer);
    }

    static bool ConferirLinhas(MemoryStream idat, int largura, int altura, int bits, bool entrelacada)
    {
        idat.Position = 0;
        using var zlib = new ZLibStream(idat, CompressionMode.Decompress);
        var linha = new byte[1 + (largura * bits + 7) / 8];
        bool Passagem(int inicioX, int inicioY, int passoX, int passoY)
        {
            if (inicioX >= largura || inicioY >= altura) return true;
            var pixels = (largura - inicioX + passoX - 1) / passoX;
            var tamanho = 1 + (pixels * bits + 7) / 8;
            for (var y = inicioY; y < altura; y += passoY)
            {
                zlib.ReadExactly(linha, 0, tamanho);
                if (linha[0] > 4) return false;
            }
            return true;
        }
        try
        {
            // Adam7 ou uma única passagem. A leitura adicional exige o fim do conteúdo descomprimido.
            var completa = entrelacada
                ? Passagem(0, 0, 8, 8) && Passagem(4, 0, 8, 8) && Passagem(0, 4, 4, 8)
                    && Passagem(2, 0, 4, 4) && Passagem(0, 2, 2, 4) && Passagem(1, 0, 2, 2) && Passagem(0, 1, 1, 2)
                : Passagem(0, 0, 1, 1);
            return completa && zlib.ReadByte() == -1;
        }
        catch (Exception e) when (e is InvalidDataException or IOException) { return false; }
    }
}
