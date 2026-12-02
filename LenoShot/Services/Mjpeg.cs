namespace LenoShot.Services;

/// <summary>Leitura de quadros JPEG que o ffmpeg entrega em sequência por um pipe (image2pipe / mjpeg).</summary>
public static class Mjpeg
{
    /// <summary>Tira do começo do buffer um JPEG completo (FFD8 … FFD9), se já chegou inteiro.</summary>
    public static bool TryTake(byte[] buffer, ref int length, out byte[] jpeg)
    {
        jpeg = [];
        var start = -1;
        for (var i = 0; i + 1 < length; i++)
            if (buffer[i] == 0xFF && buffer[i + 1] == 0xD8) { start = i; break; }
        if (start < 0)
        {
            length = 0;
            return false;
        }

        // No JPEG, FF dentro dos dados é sempre seguido de 00 ou de um marcador; FFD9 é o fim
        for (var i = start + 2; i + 1 < length; i++)
        {
            if (buffer[i] == 0xFF && buffer[i + 1] == 0xD9)
            {
                var end = i + 2;
                jpeg = buffer.AsSpan(start, end - start).ToArray();
                Buffer.BlockCopy(buffer, end, buffer, 0, length - end);
                length -= end;
                return true;
            }
        }

        if (start > 0)
        {
            Buffer.BlockCopy(buffer, start, buffer, 0, length - start);
            length -= start;
        }
        return false;
    }
}
