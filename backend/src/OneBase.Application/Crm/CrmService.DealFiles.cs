using Microsoft.EntityFrameworkCore;
using OneBase.Application.Abstractions;
using OneBase.Application.Field;
using OneBase.Domain.Crm;

namespace OneBase.Application.Crm;

/// <summary>Файл договора в карточке сделки: кто загрузил и когда.</summary>
public sealed record CrmDealFileRow(Guid Id, string FileName, long SizeBytes, string? UploadedBy, DateTimeOffset UploadedAt);

/// <summary>Скачивание файла договора: имя, тип содержимого и ключ в хранилище.</summary>
public sealed record CrmFileDownload(string FileName, string ContentType, string ObjectKey);

public sealed partial class CrmService
{
    // ---------- Файлы договора сделки ----------

    /// <summary>Файл договора — до 5 МБ.</summary>
    public const long MaxDealFileBytes = 5L * 1024 * 1024;

    /// <summary>Файлов договора у сделки — до 10 (договор, приложения, допсоглашения).</summary>
    public const int MaxDealFiles = 10;

    /// <summary>Форматы договора: расширение → тип содержимого и начало файла (подпись формата). PDF может начинаться не с первого байта.</summary>
    private static readonly Dictionary<string, (string ContentType, byte[][] Signatures)> DealFileTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".pdf"] = ("application/pdf", ["%PDF"u8.ToArray()]),
        [".docx"] = ("application/vnd.openxmlformats-officedocument.wordprocessingml.document", [[0x50, 0x4B, 0x03, 0x04]]),
        // .doc — старый формат Word или RTF, сохранённый с расширением .doc.
        [".doc"] = ("application/msword", [[0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1], "{\\rtf"u8.ToArray()]),
        [".jpg"] = ("image/jpeg", [[0xFF, 0xD8, 0xFF]]),
        [".jpeg"] = ("image/jpeg", [[0xFF, 0xD8, 0xFF]]),
        [".png"] = ("image/png", [[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]]),
    };

    private const string DealFileFormats = "Договор — PDF, Word (DOC, DOCX) или фото (JPG, PNG).";

    /// <summary>Файлы договора сделки — в порядке загрузки. Видит каждый, кто видит сделку (право crm.use — проверяет контроллер).</summary>
    public async Task<IReadOnlyList<CrmDealFileRow>> DealFilesAsync(Guid dealId, CancellationToken ct)
    {
        if (!await db.CrmDeals.AnyAsync(x => x.Id == dealId, ct))
        {
            throw new FieldNotFoundException("Сделка не найдена.");
        }

        return await db.CrmDealFiles.AsNoTracking().Where(f => f.DealId == dealId).OrderBy(f => f.CreatedAt)
            .Select(f => new CrmDealFileRow(f.Id, f.FileName, f.SizeBytes, f.UploadedBy != null ? f.UploadedBy.FullName : null, f.CreatedAt))
            .ToListAsync(ct);
    }

    /// <summary>
    /// Файл договора к сделке — менеджер сделки или руководитель продаж (как и остальные изменения сделки). Проверяются размер (до 5 МБ),
    /// формат по расширению и по началу файла, число файлов у сделки. Содержимое — в хранилище, описание — в базе, запись — в аудите.
    /// </summary>
    public async Task<Guid> AddDealFileAsync(CrmContext ctx, Guid dealId, string? fileName, Stream content, IFileStorage storage, CancellationToken ct)
    {
        var deal = await db.CrmDeals.AsNoTracking().FirstOrDefaultAsync(x => x.Id == dealId, ct) ?? throw new FieldNotFoundException("Сделка не найдена.");
        RequireEdit(ctx, deal.ManagerId, "Сделку");
        var name = Work.WorkTaskService.SafeFileName(fileName);
        if (!DealFileTypes.TryGetValue(Path.GetExtension(name), out var type))
        {
            throw new FieldValidationException(DealFileFormats);
        }

        if (await db.CrmDealFiles.CountAsync(f => f.DealId == dealId, ct) >= MaxDealFiles)
        {
            throw new FieldValidationException($"У сделки уже {MaxDealFiles} файлов договора — удалите лишний.");
        }

        // Читаем не больше лимита и байта сверху: размер проверяется по содержимому, а не со слов клиента.
        var buffer = new byte[MaxDealFileBytes + 1];
        var size = 0;
        int read;
        while (size < buffer.Length && (read = await content.ReadAsync(buffer.AsMemory(size), ct)) > 0)
        {
            size += read;
        }

        if (size == 0)
        {
            throw new FieldValidationException("Файл пустой.");
        }

        if (size > MaxDealFileBytes)
        {
            throw new FieldValidationException("Файл больше 5 МБ — сожмите скан или сохраните PDF меньшего размера.");
        }

        if (!HasSignature(buffer.AsSpan(0, size), type.Signatures, anywhereInFirstKb: type.ContentType == "application/pdf"))
        {
            throw new FieldValidationException($"Файл «{name}» не похож на {Path.GetExtension(name).TrimStart('.').ToUpperInvariant()} — проверьте его и загрузите снова.");
        }

        var file = new CrmDealFile
        {
            DealId = dealId,
            FileName = name,
            ContentType = type.ContentType,
            SizeBytes = size,
            ObjectKey = string.Empty,
            UploadedById = ctx.UserId,
            CreatedAt = clock.GetUtcNow(),
        };
        file.ObjectKey = $"crm/deals/{dealId:N}/{file.Id:N}";
        await storage.PutAsync(file.ObjectKey, new MemoryStream(buffer, 0, size, writable: false), size, file.ContentType, ct);
        db.CrmDealFiles.Add(file);
        Audit(ctx, "crm.deal.file.add", "crm.deal", dealId, new { file.FileName, file.SizeBytes });
        await db.SaveChangesAsync(ct);
        return file.Id;
    }

    /// <summary>Скачать файл договора может каждый, кто видит сделку (право crm.use — проверяет контроллер).</summary>
    public async Task<CrmFileDownload> DealFileAsync(Guid fileId, CancellationToken ct)
    {
        var f = await db.CrmDealFiles.AsNoTracking().FirstOrDefaultAsync(x => x.Id == fileId, ct) ?? throw new FieldNotFoundException("Файл не найден.");
        return new CrmFileDownload(f.FileName, f.ContentType, f.ObjectKey);
    }

    /// <summary>Удалить файл договора — менеджер сделки или руководитель продаж.</summary>
    public async Task DeleteDealFileAsync(CrmContext ctx, Guid fileId, IFileStorage storage, CancellationToken ct)
    {
        var f = await db.CrmDealFiles.Include(x => x.Deal).FirstOrDefaultAsync(x => x.Id == fileId, ct) ?? throw new FieldNotFoundException("Файл не найден.");
        RequireEdit(ctx, f.Deal!.ManagerId, "Сделку");
        db.CrmDealFiles.Remove(f);
        Audit(ctx, "crm.deal.file.delete", "crm.deal", f.DealId, new { f.FileName, f.SizeBytes });
        await db.SaveChangesAsync(ct);
        await DeleteObjectsAsync(storage, [f.ObjectKey], ct);
    }

    /// <summary>
    /// Удаление сделки (<see cref="DeleteDealAsync"/>, только руководитель) вместе с файлами договора: записи удаляет каскад в базе,
    /// содержимое — из хранилища.
    /// </summary>
    public async Task DeleteDealWithFilesAsync(CrmContext ctx, Guid id, IFileStorage storage, CancellationToken ct)
    {
        var keys = await db.CrmDealFiles.AsNoTracking().Where(f => f.DealId == id).Select(f => f.ObjectKey).ToListAsync(ct);
        await DeleteDealAsync(ctx, id, ct);
        await DeleteObjectsAsync(storage, keys, ct);
    }

    /// <summary>
    /// Содержимое удалённых файлов — из хранилища, после записи в базе. Хранилище недоступно — в нём остаётся лишний объект: записи о файле уже
    /// нет, на работу это не влияет, поэтому ошибка пользователю не показывается.
    /// </summary>
    private static async Task DeleteObjectsAsync(IFileStorage storage, IEnumerable<string> keys, CancellationToken ct)
    {
        foreach (var key in keys)
        {
            try
            {
                await storage.DeleteAsync(key, ct);
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                // Лишний объект в хранилище безвреден (см. выше).
            }
        }
    }

    /// <summary>Начинается ли файл с одной из подписей формата; для PDF подпись ищется в первом килобайте.</summary>
    public static bool HasSignature(ReadOnlySpan<byte> data, byte[][] signatures, bool anywhereInFirstKb = false)
    {
        foreach (var signature in signatures)
        {
            if (data.StartsWith(signature) || (anywhereInFirstKb && data[..Math.Min(data.Length, 1024)].IndexOf(signature) >= 0))
            {
                return true;
            }
        }

        return false;
    }
}
