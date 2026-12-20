using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;

namespace Bf3;

public static class Chunk
{
    public static byte[] Read(Stream source, long offset, int size, bool compressed)
    {
        const int limit = 128 * 1024 * 1024;
        if (size is <= 0 or > limit || offset < 0 || offset > source.Length - size)
            throw new InvalidDataException("Invalid archive range");
        source.Seek(offset, SeekOrigin.Begin);
        byte[] bytes = new byte[size];
        source.ReadExactly(bytes);
        if (!compressed) return bytes;
        int Big(int index) => BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(index));
        int total = 0;
        for (int i = 0; i < size;)
        {
            if (size-i < 8 || Big(i) is <= 0 or > 65536 || Big(i+4) <= 0 || Big(i+4) > size-i-8)
                throw new InvalidDataException("Invalid Frostbite segment");
            total += Big(i);
            if (total > limit) throw new InvalidDataException("Chunk too large");
            i += 8 + Big(i+4);
        }
        var output = new byte[total];
        int cursor = 0;
        for (int i = 0; i < size;)
        {
            int length = Big(i), packed = Big(i+4);
            i += 8;
            var destination = output.AsSpan(cursor, length);
            if (length == 65536 && packed == length) bytes.AsSpan(i, packed).CopyTo(destination);
            else
            {
                // The mount SDK supports raw DEFLATE. Skip the zlib header and Adler trailer.
                if (packed < 6 || (bytes[i] & 15) != 8 || (bytes[i+1] & 32) != 0 ||
                    (bytes[i]*256 + bytes[i+1]) % 31 != 0) throw new InvalidDataException("Invalid zlib header");
                using var stream = new MemoryStream(bytes, i+2, packed-6, false);
                using var zlib = new DeflateStream(stream, CompressionMode.Decompress);
                zlib.ReadExactly(destination);
                if (zlib.ReadByte() != -1) throw new InvalidDataException("Segment size mismatch");
            }
            cursor += length;
            i += packed;
        }
        return output;
    }
}
