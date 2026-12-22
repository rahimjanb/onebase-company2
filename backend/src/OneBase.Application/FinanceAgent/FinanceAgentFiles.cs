using System.IO.Compression;
using System.Text;
using OneBase.Domain.FinanceAgent;

namespace OneBase.Application.FinanceAgent;

/// <summary>Итог проверки файла: вид по содержимому, тип и расширение для хранения — или причина отказа (для сотрудника).</summary>
public sealed record FinanceAgentFileCheck(FinanceAgentFileKind Kind, string ContentType, string Extension, string? Error)
{
    public bool Ok => Error is null;

    public static FinanceAgentFileCheck Reject(string error) => new(FinanceAgentFileKind.Text, "application/octet-stream", ".bin", error);
}

/// <summary>
/// Проверка присланных файлов до сохранения: вид определяется по сигнатуре (первым байтам и структуре), а не по имени. Отклоняются:
/// неизвестные форматы и программы, расширение не того вида, документы Office с макросами и зашифрованные, PDF с JavaScript и запуском
/// программ, архивы-«бомбы», HEIC. Содержимое не исполняется и не открывается внешними программами — только читаются байты.
/// </summary>
public static class FinanceAgentFiles
{
    /// <summary>Bot API отдаёт ботам файлы до 20 МБ.</summary>
    public const int MaxFileMbLimit = 20;

    /// <summary>Распакованное содержимое DOCX/XLSX — не больше (защита от zip-бомбы).</summary>
    public const long MaxUnpackedBytes = 200L * 1024 * 1024;

    public const int MaxZipEntries = 5000;

    public static readonly IReadOnlyList<FinanceAgentFileKind> AllKinds = Enum.GetValues<FinanceAgentFileKind>();

    /// <summary>Подписи видов для людей.</summary>
    public static string Label(FinanceAgentFileKind kind) => kind switch
    {
        FinanceAgentFileKind.Pdf => "PDF",
        FinanceAgentFileKind.Docx => "Word (DOCX)",
        FinanceAgentFileKind.Doc => "Word (DOC)",
        FinanceAgentFileKind.Xlsx => "Excel (XLSX)",
        FinanceAgentFileKind.Xls => "Excel (XLS)",
        FinanceAgentFileKind.Image => "фото и скриншоты",
        FinanceAgentFileKind.Voice => "голосовые",
        FinanceAgentFileKind.Text => "текст",
        _ => kind.ToString(),
    };

    /// <summary>Разрешённые виды из настройки «pdf,docx,image»; пусто или ничего известного — все.</summary>
    public static IReadOnlySet<FinanceAgentFileKind> ParseKinds(string? value)
    {
        var set = (value ?? "").Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(k => Enum.TryParse<FinanceAgentFileKind>(k, true, out var kind) ? kind : (FinanceAgentFileKind?)null)
            .OfType<FinanceAgentFileKind>()
            .ToHashSet();
        return set.Count == 0 ? AllKinds.ToHashSet() : set;
    }

    /// <summary>Виды для хранения в настройке: null — все.</summary>
    public static string? FormatKinds(IEnumerable<FinanceAgentFileKind>? kinds)
    {
        var set = kinds?.Distinct().OrderBy(k => k).ToList();
        return set is null || set.Count == 0 || set.Count == AllKinds.Count ? null : string.Join(',', set.Select(k => k.ToString().ToLowerInvariant()));
    }

    /// <summary>
    /// Определить вид файла по содержимому. fileName — имя от отправителя (может отсутствовать у фото и голосовых); его расширение должно
    /// совпадать с содержимым.
    /// </summary>
    public static FinanceAgentFileCheck Check(ReadOnlySpan<byte> data, string? fileName)
    {
        if (data.Length == 0)
        {
            return FinanceAgentFileCheck.Reject("Файл пустой.");
        }

        var ext = Path.GetExtension(fileName ?? "").ToLowerInvariant();
        var detected = Detect(data);
        if (detected.Error is not null)
        {
            return detected;
        }

        if (ext.Length > 0 && !ExtensionFits(detected, ext))
        {
            return FinanceAgentFileCheck.Reject($"Расширение «{ext}» не совпадает с содержимым файла ({Label(detected.Kind)}). Файл не принят.");
        }

        return detected;
    }

    private static FinanceAgentFileCheck Detect(ReadOnlySpan<byte> data)
    {
        if (StartsWith(data, "%PDF-"u8))
        {
            return CheckPdf(data);
        }

        if (StartsWith(data, [0x50, 0x4B, 0x03, 0x04]))
        {
            return CheckOpenXml(data);
        }

        if (StartsWith(data, [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1]))
        {
            return CheckOle(data);
        }

        if (StartsWith(data, [0xFF, 0xD8, 0xFF]))
        {
            return new(FinanceAgentFileKind.Image, "image/jpeg", ".jpg", null);
        }

        if (StartsWith(data, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]))
        {
            return new(FinanceAgentFileKind.Image, "image/png", ".png", null);
        }

        if (data.Length >= 12 && StartsWith(data, "RIFF"u8) && data.Slice(8, 4).SequenceEqual("WEBP"u8))
        {
            return new(FinanceAgentFileKind.Image, "image/webp", ".webp", null);
        }

        if (data.Length >= 12 && StartsWith(data, "RIFF"u8) && data.Slice(8, 4).SequenceEqual("WAVE"u8))
        {
            return new(FinanceAgentFileKind.Voice, "audio/wav", ".wav", null);
        }

        if (StartsWith(data, "OggS"u8))
        {
            return new(FinanceAgentFileKind.Voice, "audio/ogg", ".ogg", null);
        }

        if (data.Length >= 12 && data.Slice(4, 4).SequenceEqual("ftyp"u8))
        {
            var brand = Encoding.ASCII.GetString(data.Slice(8, 4));
            if (brand is "heic" or "heix" or "hevc" or "heim" or "heis" or "mif1" or "msf1")
            {
                return FinanceAgentFileCheck.Reject("Формат HEIC не поддерживается: пришлите снимок как фото (не файлом) или в JPG/PNG.");
            }

            if (brand.StartsWith("M4A", StringComparison.Ordinal))
            {
                return new(FinanceAgentFileKind.Voice, "audio/mp4", ".m4a", null);
            }
        }

        if (StartsWith(data, "ID3"u8) || (data.Length >= 2 && data[0] == 0xFF && (data[1] & 0xE0) == 0xE0))
        {
            return new(FinanceAgentFileKind.Voice, "audio/mpeg", ".mp3", null);
        }

        if (StartsWith(data, "MZ"u8) || StartsWith(data, [0x7F, 0x45, 0x4C, 0x46]) || StartsWith(data, [0xCF, 0xFA, 0xED, 0xFE]) || StartsWith(data, "#!"u8))
        {
            return FinanceAgentFileCheck.Reject("Программы и скрипты не принимаются.");
        }

        if (StartsWith(data, "Rar!"u8) || StartsWith(data, [0x37, 0x7A, 0xBC, 0xAF]) || StartsWith(data, [0x1F, 0x8B]))
        {
            return FinanceAgentFileCheck.Reject("Архивы не принимаются: пришлите документы по отдельности.");
        }

        if (IsText(data))
        {
            return new(FinanceAgentFileKind.Text, "text/plain; charset=utf-8", ".txt", null);
        }

        return FinanceAgentFileCheck.Reject("Формат файла не поддерживается. Можно: PDF, Word, Excel, фото, скриншоты, голосовые.");
    }

    private static FinanceAgentFileCheck CheckPdf(ReadOnlySpan<byte> data)
    {
        // Активное содержимое: JavaScript и запуск программ. Бухгалтерским документам они не нужны, а у открывшего файл — исполнятся.
        if (Contains(data, "/JavaScript"u8) || Contains(data, "/Launch"u8))
        {
            return FinanceAgentFileCheck.Reject("PDF содержит JavaScript или запуск программ — такой файл не принимается.");
        }

        // /Encrypt не повод отказать: выписки банков часто зашифрованы без пароля на открытие (только запрет печати и правки).
        return new(FinanceAgentFileKind.Pdf, "application/pdf", ".pdf", null);
    }

    private static FinanceAgentFileCheck CheckOpenXml(ReadOnlySpan<byte> data)
    {
        try
        {
            using var zip = new ZipArchive(new MemoryStream(data.ToArray(), writable: false), ZipArchiveMode.Read);
            if (zip.Entries.Count > MaxZipEntries)
            {
                return FinanceAgentFileCheck.Reject("Файл повреждён или слишком сложен (много частей).");
            }

            long unpacked = 0;
            bool word = false, excel = false, types = false;
            foreach (var entry in zip.Entries)
            {
                unpacked += entry.Length;
                if (unpacked > MaxUnpackedBytes)
                {
                    return FinanceAgentFileCheck.Reject("Файл после распаковки слишком большой — не принят.");
                }

                var name = entry.FullName.Replace('\\', '/');
                if (name.EndsWith("vbaProject.bin", StringComparison.OrdinalIgnoreCase) || name.EndsWith("vbaData.xml", StringComparison.OrdinalIgnoreCase))
                {
                    return MacroError;
                }

                if (name.Contains("activeX", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    return FinanceAgentFileCheck.Reject("Документ содержит встроенные программы (ActiveX) — не принят.");
                }

                word |= name.Equals("word/document.xml", StringComparison.OrdinalIgnoreCase);
                excel |= name.Equals("xl/workbook.xml", StringComparison.OrdinalIgnoreCase);
                if (name.Equals("[Content_Types].xml", StringComparison.OrdinalIgnoreCase))
                {
                    types = true;
                    using var reader = new StreamReader(entry.Open());
                    var text = ReadLimited(reader, 1_000_000);
                    if (text.Contains("macroEnabled", StringComparison.OrdinalIgnoreCase) || text.Contains("vbaProject", StringComparison.OrdinalIgnoreCase))
                    {
                        return MacroError;
                    }
                }
            }

            if (types && word)
            {
                return new(FinanceAgentFileKind.Docx, "application/vnd.openxmlformats-officedocument.wordprocessingml.document", ".docx", null);
            }

            if (types && excel)
            {
                return new(FinanceAgentFileKind.Xlsx, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", ".xlsx", null);
            }

            return FinanceAgentFileCheck.Reject("Архивы не принимаются: пришлите документы по отдельности.");
        }
        catch (InvalidDataException)
        {
            return FinanceAgentFileCheck.Reject("Файл повреждён — не открывается.");
        }
    }

    private static FinanceAgentFileCheck CheckOle(ReadOnlySpan<byte> data)
    {
        // Старые форматы Office (OLE): имена потоков в каталоге — UTF-16LE.
        if (Contains(data, Utf16("_VBA_PROJECT")) || Contains(data, Utf16("Macros")))
        {
            return MacroError;
        }

        if (Contains(data, Utf16("EncryptedPackage")) || Contains(data, Utf16("EncryptionInfo")))
        {
            return FinanceAgentFileCheck.Reject("Документ защищён паролем: пришлите копию без пароля.");
        }

        if (Contains(data, Utf16("WordDocument")))
        {
            return new(FinanceAgentFileKind.Doc, "application/msword", ".doc", null);
        }

        if (Contains(data, Utf16("Workbook")) || Contains(data, Utf16("Book")))
        {
            return new(FinanceAgentFileKind.Xls, "application/vnd.ms-excel", ".xls", null);
        }

        return FinanceAgentFileCheck.Reject("Формат файла не поддерживается. Можно: PDF, Word, Excel, фото, скриншоты, голосовые.");
    }

    private static readonly FinanceAgentFileCheck MacroError = FinanceAgentFileCheck.Reject("Документ с макросами не принимается: сохраните его без макросов (DOCX, XLSX или PDF).");

    private static bool ExtensionFits(FinanceAgentFileCheck detected, string ext) => detected.Kind switch
    {
        FinanceAgentFileKind.Pdf => ext == ".pdf",
        FinanceAgentFileKind.Docx => ext == ".docx",
        FinanceAgentFileKind.Doc => ext == ".doc",
        FinanceAgentFileKind.Xlsx => ext == ".xlsx",
        FinanceAgentFileKind.Xls => ext == ".xls",
        FinanceAgentFileKind.Image => ext is ".jpg" or ".jpeg" or ".png" or ".webp" && (ext == detected.Extension || (ext == ".jpeg" && detected.Extension == ".jpg")),
        FinanceAgentFileKind.Voice => ext is ".ogg" or ".oga" or ".opus" or ".mp3" or ".m4a" or ".wav",
        FinanceAgentFileKind.Text => ext is ".txt" or ".csv",
        _ => false,
    };

    /// <summary>Текст UTF-8 без управляющих символов (кроме перевода строки и табуляции); проверяются первые 64 КБ.</summary>
    private static bool IsText(ReadOnlySpan<byte> data)
    {
        var slice = data;
        if (data.Length > 65536)
        {
            // Обрезка посреди символа на границе 64 КБ — не повод отказать: последний (возможно, неполный) символ отбрасывается.
            slice = data[..65536];
            var i = slice.Length - 1;
            while (i > 0 && slice.Length - i < 4 && (slice[i] & 0xC0) == 0x80)
            {
                i--;
            }

            if (slice[i] >= 0xC0)
            {
                slice = slice[..i];
            }
        }

        try
        {
            var text = new UTF8Encoding(false, true).GetString(slice);
            return text.All(c => c is '\n' or '\r' or '\t' or '\uFEFF' || !char.IsControl(c));
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }

    private static string ReadLimited(StreamReader reader, int max)
    {
        var buffer = new char[max];
        var read = reader.ReadBlock(buffer, 0, max);
        return new string(buffer, 0, read);
    }

    private static byte[] Utf16(string s) => Encoding.Unicode.GetBytes(s);

    private static bool StartsWith(ReadOnlySpan<byte> data, ReadOnlySpan<byte> prefix) => data.Length >= prefix.Length && data[..prefix.Length].SequenceEqual(prefix);

    private static bool Contains(ReadOnlySpan<byte> data, ReadOnlySpan<byte> needle) => data.IndexOf(needle) >= 0;
}
