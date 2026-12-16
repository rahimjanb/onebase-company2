using OneBase.Domain.Common;
using OneBase.Domain.Identity;

namespace OneBase.Domain.Crm;

/// <summary>Что загружалось: выгрузка таблицы CRM (все листы) или каталога запчастей. Хранится строкой.</summary>
public enum CrmSheetImportKind
{
    Crm,
    Parts,
}

/// <summary>
/// Загрузка выгрузки Google-таблицы (после подтверждения предпросмотра): файл и его отпечаток, кто и когда, итоги по разделам и отчёт —
/// ошибки, возможные дубли, несопоставленные строки, предупреждения (JSON). Не правится и не удаляется.
/// </summary>
public class CrmSheetImportRun : Entity
{
    public CrmSheetImportKind Kind { get; set; }
    public required string FileName { get; set; }

    /// <summary>SHA-256 файла (hex).</summary>
    public required string FileHash { get; set; }

    public Guid? ActorId { get; set; }
    public User? Actor { get; set; }

    /// <summary>Итоги: найдено клиентов, продаж, ремонтов, товаров, ошибок, дублей, несопоставленных (JSON).</summary>
    public required string Totals { get; set; }

    /// <summary>Отчёт целиком: разделы и списки строк (JSON).</summary>
    public required string Report { get; set; }
}

/// <summary>
/// Сопоставление «строка таблицы → запись OneBase»: лист, старый идентификатор строки (Key — номер записи, № потребности, название
/// клиента или отпечаток строки с номером повтора), номер строки листа, какая запись и её Id, отпечаток значений строки (Hash). Повторная
/// загрузка по нему узнаёт уже перенесённое: та же строка — без изменений, другие значения — исправление записи, новой строки — новая запись.
/// </summary>
public class CrmSheetImportLink
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public CrmSheetImportKind Kind { get; set; }
    public required string Sheet { get; set; }
    public required string Key { get; set; }

    /// <summary>Номер строки листа при последней загрузке.</summary>
    public int Row { get; set; }

    /// <summary>client, contact, equipment, deal, activity, service, request, sale, receipt, item, stock, part, model.</summary>
    public required string Entity { get; set; }

    public Guid EntityId { get; set; }

    /// <summary>Отпечаток значений строки (SHA-1 hex).</summary>
    public required string Hash { get; set; }

    public Guid RunId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? UpdatedAt { get; set; }
}
