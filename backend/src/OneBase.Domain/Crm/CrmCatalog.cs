using OneBase.Domain.Common;

namespace OneBase.Domain.Crm;

/// <summary>
/// Модель оборудования: производитель (справочник CRM) и модель, тип машины, для какого продукта, ориентир цены закупки и цены клиенту
/// с валютой. Из листа «Каталог» таблицы CRM и из каталога запчастей (модели, у которых есть схемы деталей).
/// </summary>
public class CrmCatalogModel : Entity
{
    public Guid? ManufacturerId { get; set; }
    public CrmDictionaryItem? Manufacturer { get; set; }

    public required string Model { get; set; }

    /// <summary>Тип оборудования: «Шприц-наполнитель», «Клипсатор», «Флоу-пак».</summary>
    public string? Type { get; set; }

    /// <summary>Для какого продукта: «Колбасы, фарш, эмульсия».</summary>
    public string? Product { get; set; }

    public decimal? PurchasePrice { get; set; }
    public decimal? ClientPrice { get; set; }

    /// <summary>Валюта цен: EUR, USD, UZS.</summary>
    public string? Currency { get; set; }

    public string? Comment { get; set; }
}

/// <summary>
/// Деталь из каталога завода: производитель, артикул (как в каталоге) и ключ артикула без пробелов и дефисов, название из каталога и
/// по-русски, тип детали (износная, критичная… — заполняет сервис), комментарий. Где и сколько стоит — применяемость (CrmCatalogUsage).
/// </summary>
public class CrmCatalogPart : Entity
{
    public Guid? ManufacturerId { get; set; }
    public CrmDictionaryItem? Manufacturer { get; set; }

    public required string Article { get; set; }

    /// <summary>Артикул заглавными без пробелов, дефисов и точек — для поиска и сопоставления.</summary>
    public required string ArticleKey { get; set; }

    public string? Name { get; set; }
    public string? NameRu { get; set; }

    /// <summary>Тип детали: износная, критичная, износная и критичная, разовая.</summary>
    public string? PartType { get; set; }

    public string? Comment { get; set; }
}

/// <summary>
/// Применяемость детали: модель → узел → позиция на схеме → деталь, сколько на машину; название как в каталоге этой модели (у одного
/// артикула в разных моделях оно бывает разным), источник (файл каталога завода, страница) и комментарий.
/// </summary>
public class CrmCatalogUsage : Entity
{
    public Guid ModelId { get; set; }
    public CrmCatalogModel? CatalogModel { get; set; }

    public Guid PartId { get; set; }
    public CrmCatalogPart? Part { get; set; }

    /// <summary>Узел или группа: «Выталкиватель», «Лопастной насос RVF 300».</summary>
    public required string Node { get; set; }

    /// <summary>Позиция на схеме: «1», «12a».</summary>
    public required string Position { get; set; }

    /// <summary>Номер повтора: одна деталь бывает в узле дважды без позиции (разные схемы) — 1, 2…</summary>
    public int Seq { get; set; } = 1;

    /// <summary>Сколько на одну машину (бывает в метрах — см. комментарий).</summary>
    public decimal? Quantity { get; set; }

    public string? Name { get; set; }
    public string? NameRu { get; set; }
    public string? PartType { get; set; }

    /// <summary>Файл каталога завода и страница.</summary>
    public string? Source { get; set; }

    public string? Comment { get; set; }
}
