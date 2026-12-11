namespace FixHub.Api.Services;

// Чистит загруженные фото от метаданных. Телефон кладёт в JPEG координаты места съёмки (GPS) и модель устройства,
// а /uploads отдаётся всем без входа, так что по фото можно узнать, где человек живёт.
// Без внешних библиотек: файл не перекодируется, из него вырезаются служебные блоки.
// JPEG: убираем EXIF/XMP (APP1), IPTC (APP13) и комментарии; оставляем только поворот кадра (Orientation),
// иначе вертикальные фото станут лежать на боку. PNG: убираем eXIf, tEXt, zTXt, iTXt, tIME и всё после IEND.
// Возвращает null, если файл повреждён или устроен не так, как должен
public static class ImageSanitizer
{
    private static readonly byte[] PngSignature = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

    public static byte[]? Clean(byte[] data, string extension) => extension switch
    {
        ".jpg" => CleanJpeg(data),
        ".png" => CleanPng(data),
        _ => null
    };

    // ---------- JPEG ----------

    private static byte[]? CleanJpeg(byte[] d)
    {
        if (d.Length < 4 || d[0] != 0xFF || d[1] != 0xD8)
            return null;

        var body = new MemoryStream(d.Length);
        var orientation = 1;
        var i = 2;
        var reachedScan = false;

        while (i < d.Length)
        {
            if (d[i] != 0xFF)
                return null;

            // перед маркером могут стоять байты-заполнители 0xFF
            while (i < d.Length && d[i] == 0xFF) i++;
            if (i >= d.Length)
                return null;

            var marker = d[i++];

            // маркеры без длины (TEM, RSTn): в заголовке их быть не должно, просто копируем
            if (marker == 0x01 || (marker >= 0xD0 && marker <= 0xD7))
            {
                body.WriteByte(0xFF);
                body.WriteByte(marker);
                continue;
            }

            // конец файла раньше начала данных изображения
            if (marker == 0xD8 || marker == 0xD9)
                return null;

            if (i + 2 > d.Length)
                return null;

            var length = (d[i] << 8) | d[i + 1];
            if (length < 2 || i + length > d.Length)
                return null;

            var segment = new ReadOnlySpan<byte>(d, i + 2, length - 2);

            if (marker == 0xE1)
            {
                // EXIF: забираем из него только поворот кадра, сам блок выбрасываем
                var o = ReadOrientation(segment);
                if (o != 1) orientation = o;
            }
            else if (marker != 0xED && marker != 0xFE)
            {
                body.WriteByte(0xFF);
                body.WriteByte(marker);
                body.Write(d, i, length);
            }

            i += length;

            if (marker == 0xDA)
            {
                // дальше идут сами данные изображения: копируем как есть
                body.Write(d, i, d.Length - i);
                reachedScan = true;
                break;
            }
        }

        if (!reachedScan)
            return null;

        var result = new MemoryStream(d.Length);
        result.WriteByte(0xFF);
        result.WriteByte(0xD8);
        if (orientation is >= 2 and <= 8)
            WriteOrientationSegment(result, orientation);
        body.Position = 0;
        body.CopyTo(result);
        return result.ToArray();
    }

    // Поворот кадра из EXIF (1 — без поворота). Любая ошибка разбора означает «без поворота»
    private static int ReadOrientation(ReadOnlySpan<byte> app1)
    {
        // "Exif\0\0" + TIFF-заголовок
        if (app1.Length < 14 || app1[0] != 'E' || app1[1] != 'x' || app1[2] != 'i' || app1[3] != 'f' || app1[4] != 0 || app1[5] != 0)
            return 1;

        var tiff = app1[6..].ToArray();
        bool little;
        if (tiff[0] == 'I' && tiff[1] == 'I') little = true;
        else if (tiff[0] == 'M' && tiff[1] == 'M') little = false;
        else return 1;

        int U16(int at) => little ? tiff[at] | (tiff[at + 1] << 8) : (tiff[at] << 8) | tiff[at + 1];
        long U32(int at) => little
            ? (uint)(tiff[at] | (tiff[at + 1] << 8) | (tiff[at + 2] << 16) | (tiff[at + 3] << 24))
            : (uint)((tiff[at] << 24) | (tiff[at + 1] << 16) | (tiff[at + 2] << 8) | tiff[at + 3]);

        if (tiff.Length < 8 || U16(2) != 42)
            return 1;

        var ifd = U32(4);
        if (ifd < 8 || ifd + 2 > tiff.Length)
            return 1;

        var count = U16((int)ifd);
        for (var n = 0; n < count; n++)
        {
            var entry = (int)ifd + 2 + n * 12;
            if (entry + 12 > tiff.Length)
                return 1;

            // тег 0x0112 (Orientation), тип SHORT, одно значение
            if (U16(entry) == 0x0112 && U16(entry + 2) == 3 && U32(entry + 4) == 1)
            {
                var value = U16(entry + 8);
                return value is >= 1 and <= 8 ? value : 1;
            }
        }

        return 1;
    }

    // Минимальный EXIF из одного тега: только поворот кадра
    private static void WriteOrientationSegment(Stream output, int orientation)
    {
        byte[] segment =
        {
            0xFF, 0xE1, 0x00, 0x22,                         // APP1, длина 34
            (byte)'E', (byte)'x', (byte)'i', (byte)'f', 0, 0,
            (byte)'M', (byte)'M', 0x00, 0x2A, 0, 0, 0, 8,   // TIFF-заголовок, IFD0 по смещению 8
            0x00, 0x01,                                     // один тег
            0x01, 0x12, 0x00, 0x03, 0, 0, 0, 1,             // Orientation, SHORT, 1 значение
            0x00, (byte)orientation, 0x00, 0x00,            // значение
            0, 0, 0, 0                                      // следующего IFD нет
        };
        output.Write(segment, 0, segment.Length);
    }

    // ---------- PNG ----------

    private static byte[]? CleanPng(byte[] d)
    {
        if (d.Length < 8 + 12 || !d.AsSpan(0, 8).SequenceEqual(PngSignature))
            return null;

        var output = new MemoryStream(d.Length);
        output.Write(d, 0, 8);

        var i = 8;
        var first = true;
        while (i + 12 <= d.Length)
        {
            var length = ((long)d[i] << 24) | ((long)d[i + 1] << 16) | ((long)d[i + 2] << 8) | d[i + 3];
            if (length > d.Length - i - 12)
                return null;

            var type = System.Text.Encoding.ASCII.GetString(d, i + 4, 4);
            var total = (int)length + 12;

            if (first && type != "IHDR")
                return null;
            first = false;

            if (type is not ("eXIf" or "tEXt" or "zTXt" or "iTXt" or "tIME"))
                output.Write(d, i, total);

            i += total;

            // после IEND всё лишнее отбрасываем
            if (type == "IEND")
                return output.ToArray();
        }

        // файл оборван: IEND не встретился
        return null;
    }
}
