using OneBase.Domain.Common;
using OneBase.Domain.Identity;

namespace OneBase.Domain.Crm;

/// <summary>
/// Файл договора сделки (PDF, Word, скан или фото): содержимое — в хранилище файлов (ключ crm/deals/{сделка}/{файл}), описание — здесь.
/// Удаляется вместе со сделкой.
/// </summary>
public class CrmDealFile : Entity
{
    public Guid DealId { get; set; }
    public CrmDeal? Deal { get; set; }
    public required string FileName { get; set; }

    /// <summary>Тип содержимого — по расширению из разрешённых, не со слов браузера.</summary>
    public required string ContentType { get; set; }

    public long SizeBytes { get; set; }
    public required string ObjectKey { get; set; }
    public Guid? UploadedById { get; set; }
    public User? UploadedBy { get; set; }
}
