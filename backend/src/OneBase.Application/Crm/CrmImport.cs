using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using OneBase.Application.Abstractions;
using OneBase.Application.Field;
using OneBase.Application.Procurement;
using OneBase.Domain.Audit;
using OneBase.Domain.Crm;

namespace OneBase.Application.Crm;

/// <summary>Лист файла в итоге загрузки: вид (clients, equipment, deals, activities), какой столбец куда пошёл, сколько строк и что с ними стало.</summary>
public sealed record CrmImportPart(
    string Kind,
    string Sheet,
    IReadOnlyList<string> Columns,
    int Rows,
    int Created,
    int Updated,
    int Skipped,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> Warnings);

/// <summary>
/// Итог загрузки CRM из Excel (или проверки файла — DryRun, ничего не сохранено): листы по видам; новые клиенты, которых не было ни в базе, ни
/// на листе «Клиенты» (заведены по листам оборудования, сделок и истории); новые значения справочников; менеджеры из файла, которых нет среди
/// пользователей (записи остались без менеджера); листы, которые не узнаны.
/// </summary>
public sealed record CrmImportResult(
    bool DryRun,
    IReadOnlyList<CrmImportPart> Parts,
    int NewClients,
    IReadOnlyList<string> NewDictionary,
    IReadOnlyList<string> UnknownManagers,
    IReadOnlyList<string> IgnoredSheets);

/// <summary>
/// Загрузка CRM из таблицы (Google Таблицы → «Скачать → Microsoft Excel», или Excel, CSV): один файл, листы узнаются сами — по названию листа
/// («Клиенты», «Оборудование у клиентов», «Сделки», «История») или по заголовкам. Порядок — клиенты, оборудование, сделки, история.
/// <list type="bullet">
/// <item>Клиент ищется по ИНН, без ИНН — по названию (без регистра). Найден — заполняются только пустые поля (правки в OneBase файл не
/// затирает), нет — создаётся. На листах оборудования, сделок и истории незнакомый клиент заводится («новые клиенты» в итоге).</item>
/// <item>Справочники (направления, сегменты, регионы, источники, производители, причины отказа): значение ищется по названию, нового —
/// добавляется.</item>
/// <item>Менеджер — по имени и фамилии (в любом порядке), логину, почте, единственной фамилии или имени среди пользователей.</item>
/// <item>Повторная загрузка того же файла ничего не задваивает: оборудование — по производителю и серийному номеру (без номера — клиент,
/// производитель, модель и год), сделки — по клиенту и названию, история — по клиенту, дате и тексту.</item>
/// <item>Столбцы с незнакомым заголовком — в примечание клиента, оборудования или сделки: из файла ничего не теряется.</item>
/// <item>История: шаг без срока — через неделю после записи; у клиента открытым остаётся только последний шаг из файла.</item>
/// </list>
/// Загружает руководитель продаж (crm.manage). dryRun — только проверка: всё считается так же, но не сохраняется.
/// </summary>
public sealed class CrmImportService(IAppDbContext db, IReportReader reader, TimeProvider clock)
{
    public const int MaxRows = 20_000;
    private const int MaxMessages = 100;

    private enum Kind { Clients, Equipment, Deals, Activities, Sales, Receipts, Requests }

    private static readonly string[] Notes = ["примечание", "примечания", "комментарий", "комментарии", "заметки", "заметка", "описание", "изох", "izoh"];
    private static readonly string[] Number = ["№", "n", "no", "п п", "номер п п"];
    private static readonly string[] ClientNames = ["клиент", "клиенты", "название клиента", "наименование клиента", "компания", "предприятие", "организация",
        "контрагент", "заказчик", "покупатель", "мясокомбинат", "название", "наименование", "mijoz", "мижоз"];
    private static readonly string[] Managers = ["менеджер", "ответственный", "ответственный менеджер", "куратор", "продавец", "менеджер по продажам"];

    private static readonly Dictionary<Kind, TableImport.Column[]> Headers = new()
    {
        [Kind.Clients] = TableImport.Columns(
            ("name", "Клиент", ClientNames),
            ("legal", "Юр. название", ["юр название", "юридическое название", "юрлицо", "юр лицо", "юридическое лицо", "полное название", "фирма"]),
            ("inn", "ИНН", ["инн", "стир", "inn", "stir"]),
            ("status", "Статус", ["статус", "состояние", "статус клиента"]),
            ("directions", "Направления", ["направление", "направления", "интерес", "интересы", "что покупает", "продукты"]),
            ("segment", "Сегмент", ["сегмент", "тип клиента", "тип", "категория", "вид деятельности", "отрасль", "профиль"]),
            ("region", "Регион", ["регион", "область", "вилоят", "город", "район", "локация", "viloyat"]),
            ("source", "Источник", ["источник", "откуда пришел", "откуда", "канал"]),
            ("manager", "Менеджер", Managers),
            ("phone", "Телефон", ["телефон", "тел", "телефоны", "номер телефона", "phone", "telefon"]),
            ("email", "Email", ["email", "e mail", "почта", "эл почта", "электронная почта"]),
            ("address", "Адрес", ["адрес", "манзил", "manzil"]),
            ("website", "Сайт", ["сайт", "веб сайт", "website", "web"]),
            ("contact", "Контактное лицо", ["контактное лицо", "контакт", "лпр", "фио", "директор", "руководитель", "собственник"]),
            ("position", "Должность", ["должность", "лавозим"]),
            ("contactPhone", "Телефон контакта", ["телефон контакта", "телефон контактного лица", "тел контакта", "мобильный", "моб телефон"]),
            ("clipSupplier", "Поставщик клипс", ["поставщик клипс", "чьи клипсы", "клипсы поставщик", "поставщик клипсы"]),
            ("clipSizes", "Размеры клипс", ["размеры клипс", "размер клипс", "клипсы размер", "размеры клипсы"]),
            ("notes", "Примечание", Notes),
            ("number", "№", Number)),
        [Kind.Equipment] = TableImport.Columns(
            ("client", "Клиент", ClientNames.Where(n => n is not ("название" or "наименование")).Append("где стоит").Append("владелец").ToArray()),
            ("inn", "ИНН", ["инн", "стир", "inn"]),
            ("manufacturer", "Производитель", ["производитель", "бренд", "марка", "изготовитель", "завод производитель"]),
            ("model", "Модель", ["модель", "оборудование", "наименование оборудования", "название оборудования", "наименование", "машина", "аппарат",
                "тип оборудования"]),
            ("serial", "Серийный номер", ["серийный номер", "серийный", "сер номер", "заводской номер", "зав номер", "s n", "sn", "serial"]),
            ("year", "Год выпуска", ["год выпуска", "год", "год изготовления"]),
            ("installed", "Дата монтажа", ["дата монтажа", "монтаж", "дата установки", "установка", "установлен", "дата запуска", "запуск", "пусконаладка"]),
            ("warranty", "Гарантия до", ["гарантия до", "гарантия", "окончание гарантии", "гарантия истекает", "срок гарантии"]),
            ("service", "Последний сервис", ["последний сервис", "последнее то", "последнее обслуживание", "дата то", "сервис", "то"]),
            ("inUse", "В работе", ["в работе", "работает", "используется", "состояние", "статус"]),
            ("notes", "Примечание", Notes),
            ("number", "№", Number)),
        [Kind.Deals] = TableImport.Columns(
            ("client", "Клиент", ClientNames.Where(n => n is not ("название" or "наименование")).ToArray()),
            ("inn", "ИНН", ["инн", "стир", "inn"]),
            ("title", "Сделка", ["сделка", "название сделки", "проект", "предмет сделки", "что продаем", "предложение"]),
            ("direction", "Направление", ["направление", "направления"]),
            ("manufacturer", "Производитель", ["производитель", "бренд", "марка"]),
            ("model", "Оборудование", ["оборудование", "модель", "товар", "наименование"]),
            ("stage", "Этап", ["этап", "этап сделки", "стадия", "статус", "статус сделки"]),
            ("probability", "Вероятность", ["вероятность", "шанс"]),
            ("amount", "Сумма", ["сумма", "сумма сделки", "стоимость", "цена", "бюджет", "сумма eur", "сумма usd", "сумма евро", "сумма контракта"]),
            ("currency", "Валюта", ["валюта", "currency"]),
            ("commission", "Комиссия %", ["комиссия", "комиссия продавца", "комиссия производителя", "процент комиссии", "агентские"]),
            ("rate", "Курс", ["курс", "курс валюты"]),
            ("manager", "Менеджер", Managers),
            ("expected", "Ожидаемое закрытие", ["ожидаемая дата", "ожидаемое закрытие", "дата закрытия", "план дата", "плановая дата", "срок"]),
            ("contractDate", "Дата договора", ["дата договора", "дата контракта", "договор дата"]),
            ("contractNumber", "№ договора", ["номер договора", "№ договора", "договор", "контракт", "номер контракта"]),
            ("revenueMonth", "Месяц выручки", ["месяц выручки", "месяц", "месяц продажи", "период"]),
            ("lossReason", "Причина отказа", ["причина отказа", "причина", "почему отказ", "причина проигрыша"]),
            ("notes", "Примечание", Notes),
            ("number", "№", Number)),
        [Kind.Activities] = TableImport.Columns(
            ("client", "Клиент", ClientNames.Where(n => n is not ("название" or "наименование")).ToArray()),
            ("inn", "ИНН", ["инн", "стир", "inn"]),
            ("date", "Дата", ["дата", "дата контакта", "дата звонка", "дата встречи", "когда"]),
            ("kind", "Тип", ["тип", "вид", "тип контакта", "канал", "способ", "действие"]),
            ("summary", "Что обсудили", ["что обсудили", "комментарий", "содержание", "описание", "итог", "результат", "суть", "заметка", "что сделано",
                "история", "примечание"]),
            ("nextStep", "Следующий шаг", ["следующий шаг", "следующее действие", "что дальше", "шаг", "задача", "план"]),
            ("due", "Срок шага", ["срок шага", "срок", "дата следующего шага", "дата следующего контакта", "следующий контакт", "когда следующий"]),
            ("deal", "Сделка", ["сделка", "проект"]),
            ("manager", "Менеджер", Managers.Append("автор").Append("кто").ToArray()),
            ("number", "№", Number)),
        [Kind.Sales] = TableImport.Columns(
            ("client", "Клиент", ClientNames.Where(n => n is not ("название" or "наименование")).ToArray()),
            ("inn", "ИНН", ["инн", "стир", "inn"]),
            ("date", "Дата отгрузки", ["дата", "дата отгрузки", "дата продажи", "дата реализации", "дата накладной", "отгрузка", "отгружено"]),
            ("article", "Позиция", ["артикул", "позиция", "товар", "наименование товара", "номенклатура", "продукция", "наименование", "размер", "модель"]),
            ("quantity", "Количество", ["штук", "шт", "количество", "кол во", "кол во шт", "количество шт", "qty", "миқдор", "miqdor"]),
            ("unit", "Единица", ["ед", "ед изм", "единица", "единица измерения"]),
            ("price", "Цена", ["цена", "цена за шт", "цена за единицу", "цена сум", "нарх", "narx"]),
            ("amount", "Сумма", ["сумма", "выручка", "выручка сум", "сумма сум", "сумма продажи", "стоимость", "итого", "сумма с ндс"]),
            ("due", "Срок оплаты", ["срок оплаты", "оплатить до", "плановая дата оплаты", "срок"]),
            ("paid", "Оплачено", ["оплачено", "оплачено сум", "оплата", "поступило", "поступление"]),
            ("paidOn", "Дата оплаты", ["дата оплаты", "оплачено дата", "дата поступления"]),
            ("debt", "Долг", ["долг", "долг сум", "задолженность", "остаток долга", "дебиторка", "не оплачено"]),
            ("direction", "Направление", ["направление", "направления"]),
            ("document", "Накладная", ["накладная", "номер накладной", "№ накладной", "реализация", "номер реализации", "документ", "номер документа", "счет фактура"]),
            ("manager", "Менеджер", Managers),
            ("notes", "Примечание", Notes),
            ("number", "№", Number)),
        [Kind.Receipts] = TableImport.Columns(
            ("client", "Клиент", ClientNames.Where(n => n is not ("название" or "наименование")).Append("плательщик").ToArray()),
            ("inn", "ИНН", ["инн", "стир", "inn"]),
            ("date", "Дата оплаты", ["дата", "дата оплаты", "дата поступления", "дата платежа"]),
            ("amount", "Сумма", ["сумма", "сумма оплаты", "оплачено", "поступило", "сумма сум", "сумма платежа"]),
            ("method", "Способ", ["способ", "способ оплаты", "вид оплаты", "форма оплаты", "тип оплаты", "тип"]),
            ("document", "Документ", ["документ", "номер документа", "платежное поручение", "номер платежки", "платежка", "ордер", "чек"]),
            ("direction", "Направление", ["направление", "за что"]),
            ("notes", "Примечание", Notes),
            ("number", "№", Number)),
        [Kind.Requests] = TableImport.Columns(
            ("client", "Клиент", ClientNames.Where(n => n is not ("название" or "наименование")).ToArray()),
            ("inn", "ИНН", ["инн", "стир", "inn"]),
            ("date", "Дата", ["дата", "дата запроса", "дата заявки"]),
            ("manufacturer", "Производитель", ["производитель", "бренд", "марка", "завод"]),
            ("product", "Тип", ["тип", "вид", "продукт", "товар", "категория"]),
            ("text", "Запрос", ["запрос", "заявка", "что нужно", "потребность", "наименование", "размер", "позиция"]),
            ("quantity", "Количество", ["количество", "кол во", "штук", "шт", "объем"]),
            ("price", "Цена", ["цена", "предложенная цена", "цена за шт"]),
            ("currency", "Валюта", ["валюта", "currency"]),
            ("needed", "Нужно к", ["срок", "нужно к", "к дате", "срок поставки", "когда нужно"]),
            ("status", "Статус", ["статус", "состояние", "результат"]),
            ("manager", "Менеджер", Managers),
            ("notes", "Комментарий", Notes),
            ("number", "№", Number)),
    };

    /// <summary>Что нужно листу, чтобы его узнать по заголовкам.</summary>
    private static bool Accepts(Kind kind, Dictionary<string, int> found) => kind switch
    {
        Kind.Clients => found.ContainsKey("name"),
        Kind.Equipment => found.ContainsKey("client") && found.ContainsKey("model") && (found.ContainsKey("manufacturer") || found.ContainsKey("serial")),
        Kind.Deals => found.ContainsKey("client") && (found.ContainsKey("stage") || found.ContainsKey("amount")),
        Kind.Sales => found.ContainsKey("client") && found.ContainsKey("date") && (found.ContainsKey("quantity") || found.ContainsKey("amount"))
                      && (found.ContainsKey("article") || found.ContainsKey("price")),
        Kind.Receipts => found.ContainsKey("client") && found.ContainsKey("date") && found.ContainsKey("amount"),
        Kind.Requests => found.ContainsKey("client") && found.ContainsKey("text")
                         && (found.ContainsKey("product") || found.ContainsKey("manufacturer") || found.ContainsKey("status") || found.ContainsKey("price")),
        _ => found.ContainsKey("client") && found.ContainsKey("date") && (found.ContainsKey("summary") || found.ContainsKey("nextStep")),
    };

    /// <summary>Общие столбцы (клиент, ИНН, менеджер, примечание, №) есть у всех видов и не говорят, что это за лист.</summary>
    private static readonly HashSet<string> Shared = ["name", "client", "inn", "manager", "notes", "number"];

    /// <summary>Сколько «своих» столбцов вида узнано на листе: по ним лист без говорящего названия (CSV, «Лист1») относится к виду.</summary>
    private static int Score(TableImport.Table table) => table.Columns.Keys.Count(k => !Shared.Contains(k));

    /// <summary>Вид листа по названию: «Оборудование у клиентов» — оборудование, не клиенты.</summary>
    private static Kind? ByName(string sheet)
    {
        var name = TableImport.Norm(sheet);
        return name.Contains("оборуд") || name.Contains("парк") ? Kind.Equipment
            : name.Contains("сделк") || name.Contains("воронк") || name.Contains("проект") ? Kind.Deals
            : name.Contains("истор") || name.Contains("звонк") || name.Contains("активност") || name.Contains("контакты с") ? Kind.Activities
            : name.Contains("продаж") || name.Contains("отгруз") || name.Contains("реализац") || name.Contains("покупк") ? Kind.Sales
            : name.Contains("оплат") || name.Contains("поступлен") || name.Contains("платеж") ? Kind.Receipts
            : name.Contains("запрос") || name.Contains("заявк") || name.Contains("расходник") ? Kind.Requests
            : name.Contains("клиент") || name.Contains("компани") ? Kind.Clients
            : null;
    }

    private static string Code(Kind kind) => JsonNamingPolicy.CamelCase.ConvertName(kind.ToString());

    public async Task<CrmImportResult> ImportAsync(CrmContext ctx, Stream content, string fileName, CancellationToken ct, bool dryRun = false)
    {
        if (!ctx.Manages)
        {
            throw new FieldForbiddenException("Загрузить CRM из таблицы может руководитель продаж.");
        }

        ReportDocument document;
        try
        {
            document = reader.Read(content, fileName, MaxRows);
        }
        catch (NotSupportedException e)
        {
            throw new FieldValidationException(e.Message);
        }

        // Листы → виды: сначала по названию листа (заголовки должны подойти), иначе — по заголовкам: вид, у которого узнано больше своих столбцов
        // («Клиент, ИНН, Статус, Телефон» — клиенты, хотя «Статус» подошёл бы и этапу сделки); поровну — клиенты, сделки, история, оборудование.
        var tables = new List<(Kind Kind, TableImport.Table Table)>();
        var ignored = new List<string>();
        foreach (var sheet in document.Sheets)
        {
            var single = new ReportDocument([sheet]);
            TableImport.Table? Try(Kind kind) => TableImport.Find(single, Headers[kind], found => Accepts(kind, found));
            var named = ByName(sheet.Name);
            var match = named is { } k && Try(k) is { } t ? (k, t)
                : new[] { Kind.Clients, Kind.Deals, Kind.Activities, Kind.Equipment, Kind.Sales, Kind.Receipts, Kind.Requests }.Select(x => (Kind: x, Table: Try(x))).Where(x => x.Table is not null)
                    .OrderByDescending(x => Score(x.Table!)).FirstOrDefault();
            if (match.Item2 is { } table)
            {
                tables.Add((match.Item1, table));
            }
            else if (sheet.Rows.Any(r => r.Any(c => !string.IsNullOrWhiteSpace(c))))
            {
                ignored.Add(sheet.Name);
            }
        }

        if (tables.Count == 0)
        {
            throw new FieldValidationException(
                "В файле не найдено ни одного листа CRM. Нужна строка заголовков: для клиентов — «Клиент» или «Название»; для оборудования — «Клиент», " +
                "«Модель» и «Производитель» или «Серийный номер»; для сделок — «Клиент» и «Этап» или «Сумма»; для истории — «Клиент», «Дата» и «Комментарий»; " +
                "для продаж — «Клиент», «Дата», «Артикул» или «Цена» и «Штук» или «Сумма»; для оплат — «Клиент», «Дата» и «Сумма»; для запросов — «Клиент», " +
                "«Запрос» и «Тип», «Производитель», «Статус» или «Цена».");
        }

        var run = await Run.LoadAsync(db, ctx, clock, ct);
        var parts = new List<CrmImportPart>();
        foreach (var (kind, table) in tables.OrderBy(x => x.Kind))
        {
            parts.Add(kind switch
            {
                Kind.Clients => run.Clients(table),
                Kind.Equipment => run.Equipment(table),
                Kind.Deals => run.Deals(table),
                Kind.Activities => run.Activities(table),
                Kind.Sales => run.Sales(table),
                Kind.Receipts => run.Receipts(table),
                _ => run.Requests(table),
            });
        }

        run.CloseOldSteps();
        if (!dryRun)
        {
            db.AuditLogs.Add(new AuditLog
            {
                ActorType = ActorType.User,
                ActorId = ctx.UserId.ToString(),
                Action = "crm.import",
                EntityType = "crm.import",
                EntityId = fileName.Length <= 100 ? fileName : fileName[..100],
                Data = JsonSerializer.Serialize(new
                {
                    file = fileName,
                    parts = parts.Select(p => new { p.Kind, p.Sheet, p.Created, p.Updated, p.Skipped, errors = p.Errors.Count }),
                    newClients = run.NewClients,
                }),
            });
            await db.SaveChangesAsync(ct);
        }

        return new CrmImportResult(dryRun, parts, run.NewClients, run.NewDictionary, run.UnknownManagers.Order().ToList(), ignored);
    }

    // ---------- Разбор значений ----------

    private static readonly string[] DateFormats =
    [
        "yyyy-MM-dd", "dd.MM.yyyy", "d.M.yyyy", "dd.MM.yy", "d.M.yy", "dd/MM/yyyy", "d/M/yyyy", "yyyy.MM.dd", "yyyy/MM/dd", "dd-MM-yyyy",
        "yyyy-MM-dd HH:mm:ss", "dd.MM.yyyy HH:mm", "dd.MM.yyyy HH:mm:ss",
    ];

    private static readonly string[][] MonthNames =
    [
        ["янв"], ["фев"], ["мар"], ["апр"], ["май", "мая"], ["июн"], ["июл"], ["авг"], ["сен"], ["окт"], ["ноя"], ["дек"],
    ];

    /// <summary>Дата из ячейки: 2025-03-14 (так даёт Excel), 14.03.2025, 14/03/2025, число дней Excel; не дата — null.</summary>
    public static DateOnly? ParseDate(string? value)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        if (DateTime.TryParseExact(text, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            return DateOnly.FromDateTime(parsed);
        }

        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var serial) && serial is > 20_000 and < 80_000
            ? DateOnly.FromDateTime(DateTime.FromOADate(Math.Floor(serial)))
            : null;
    }

    /// <summary>Месяц: дата (берётся её месяц), 2025-03, 03.2025, «Март 2025», «мар 25».</summary>
    public static DateOnly? ParseMonth(string? value)
    {
        if (ParseDate(value) is { } date)
        {
            return new DateOnly(date.Year, date.Month, 1);
        }

        var text = TableImport.Norm(value);
        if (Regex.Match(text, @"^(\d{4}) (\d{1,2})$") is { Success: true } ym && int.Parse(ym.Groups[2].Value) is >= 1 and <= 12 and var m1)
        {
            return new DateOnly(int.Parse(ym.Groups[1].Value), m1, 1);
        }

        if (Regex.Match(text, @"^(\d{1,2}) (\d{4})$") is { Success: true } my && int.Parse(my.Groups[1].Value) is >= 1 and <= 12 and var m2)
        {
            return new DateOnly(int.Parse(my.Groups[2].Value), m2, 1);
        }

        if (Regex.Match(text, @"^([а-я]+) (\d{2}|\d{4})$") is { Success: true } named)
        {
            var month = Array.FindIndex(MonthNames, names => names.Any(n => named.Groups[1].Value.StartsWith(n, StringComparison.Ordinal)));
            var year = int.Parse(named.Groups[2].Value);
            return month < 0 ? null : new DateOnly(year < 100 ? 2000 + year : year, month + 1, 1);
        }

        return null;
    }

    /// <summary>Число: «1 200 000», «1,200.50», «1.200,50», «120 000 €», «23%»; не число — null.</summary>
    public static decimal? ParseNumber(string? value)
    {
        // Точка или запятая в конце — от сокращения («1 250,50 сум.», «12,5 тыс.»), а не разделитель.
        var text = new string((value ?? "").Where(c => char.IsDigit(c) || c is '.' or ',' or '-').ToArray()).Trim('-').TrimEnd('.', ',');
        if (text.Length == 0 || !text.Any(char.IsDigit))
        {
            return null;
        }

        int comma = text.LastIndexOf(','), dot = text.LastIndexOf('.');
        if (comma >= 0 && dot >= 0)
        {
            text = comma > dot ? text.Replace(".", "").Replace(',', '.') : text.Replace(",", "");
        }
        else if (comma >= 0)
        {
            text = Regex.IsMatch(text, @"^\d{1,3}(,\d{3})+$") ? text.Replace(",", "") : text.Replace(',', '.');
        }
        else if (Regex.IsMatch(text, @"^\d{1,3}(\.\d{3}){2,}$"))
        {
            text = text.Replace(".", "");
        }

        if (!decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var number))
        {
            return null;
        }

        var scale = Regex.Match(value!.ToLowerInvariant(), @"(?<![\p{L}])(тыс|млн|млрд)") is { Success: true } m
            ? m.Groups[1].Value switch { "тыс" => 1_000m, "млн" => 1_000_000m, _ => 1_000_000_000m }
            : 1m;
        return (value.TrimStart().StartsWith('-') ? -number : number) * scale;
    }

    /// <summary>Процент: «23», «23%», «0,23» (так Excel хранит процентный формат) — 23; «1» — 1 % (доля — только меньше единицы).</summary>
    public static decimal? ParsePercent(string? value) =>
        ParseNumber(value) is { } number ? number is > 0 and < 1 && !(value ?? "").Contains('%') ? number * 100 : number : null;

    /// <summary>Валюта из текста: €, EUR, евро; $, USD, доллар; сум, UZS (отдельным словом: «Сумма» — не сумы).</summary>
    public static string? ParseCurrency(string? value)
    {
        var text = (value ?? "").ToLowerInvariant();
        return text.Contains('€') || text.Contains("eur") || text.Contains("евро") ? "EUR"
            : text.Contains('$') || text.Contains("usd") || text.Contains("долл") ? "USD"
            : Regex.IsMatch(text, @"(?<![\p{L}])(uzs|сум|сўм|so'm|som)(?![\p{L}])") ? "UZS"
            : null;
    }

    public static CrmClientStatus? ParseStatus(string? value)
    {
        var text = TableImport.Norm(value);
        return text.Length == 0 ? null
            : Enum.TryParse<CrmClientStatus>(text, true, out var exact) && Enum.IsDefined(exact) ? exact
            : Stem(text, "потер", "ушел", "отказ", "закрыт", "не работаем", "бывш") ? CrmClientStatus.Lost
            : Stem(text, "неактив", "спящ", "пауз", "заморож") ? CrmClientStatus.Sleeping
            : Stem(text, "лид", "потенц", "нов", "холод", "тепл", "горяч", "перспект") ? CrmClientStatus.Lead
            : Stem(text, "актив", "действ", "постоян", "работаем", "клиент") ? CrmClientStatus.Active
            : null;
    }

    public static CrmDealStage? ParseStage(string? value)
    {
        var text = TableImport.Norm(value);
        return text.Length == 0 ? null
            : Enum.TryParse<CrmDealStage>(text, true, out var exact) && Enum.IsDefined(exact) ? exact
            : Stem(text, "отказ", "проигр", "потер", "отмен", "lost") ? CrmDealStage.Lost
            : Stem(text, "заверш", "закрыт", "выигр", "успеш", "сдан", "won") ? CrmDealStage.Completed
            : Stem(text, "монтаж", "пусконалад", "установк") ? CrmDealStage.Installation
            : Stem(text, "отгруз", "поставк", "доставк", "в пути", "таможн") ? CrmDealStage.Shipment
            : Stem(text, "предоплат", "аванс", "оплат") ? CrmDealStage.Prepayment
            : Stem(text, "переговор", "согласовани", "торг", "подготовка договор", "подписани", "проект договор", "на подписи") ? CrmDealStage.Negotiation
            : Stem(text, "договор", "контракт", "подписан", "согласован") ? CrmDealStage.Contract
            : Stem(text, "кп", "коммерческ", "предложен", "счет", "расчет") ? CrmDealStage.Proposal
            : Stem(text, "квалиф", "выявлен", "потребност", "интерес") ? CrmDealStage.Qualification
            : Stem(text, "лид", "нов", "первичн", "контакт") ? CrmDealStage.Lead
            : null;
    }

    public static CrmActivityKind ParseKind(string? value)
    {
        var text = TableImport.Norm(value);
        // Сообщения — до звонков: «телеграм» начинается с «тел».
        return text.Length > 0 && Enum.TryParse<CrmActivityKind>(text, true, out var exact) && Enum.IsDefined(exact) ? exact
            : Stem(text, "сообщ", "telegram", "телеграм", "whatsapp", "ватсап", "смс", "sms") ? CrmActivityKind.Message
            : Stem(text, "звон", "тел", "созвон") ? CrmActivityKind.Call
            : Stem(text, "встреч") ? CrmActivityKind.Meeting
            : Stem(text, "выезд", "визит", "посещ") ? CrmActivityKind.Visit
            : Stem(text, "письм", "email", "e mail", "почт") ? CrmActivityKind.Email
            : CrmActivityKind.Note;
    }

    /// <summary>Способ оплаты: наличные, карта (терминал, Click, Payme, Uzcard, Humo), взаимозачёт, возврат товара; иначе — банк.</summary>
    public static CrmReceiptMethod ParseMethod(string? value)
    {
        var text = TableImport.Norm(value);
        return text.Length > 0 && Enum.TryParse<CrmReceiptMethod>(text, true, out var exact) && Enum.IsDefined(exact) ? exact
            : Stem(text, "возврат") ? CrmReceiptMethod.Return
            : Stem(text, "взаимозач", "зачет", "зачёт", "бартер") ? CrmReceiptMethod.Offset
            : Stem(text, "безнал", "перечисл", "банк", "р с", "п п") ? CrmReceiptMethod.Bank
            : Stem(text, "нал", "касс", "naqd") ? CrmReceiptMethod.Cash
            : Stem(text, "карт", "терминал", "click", "payme", "uzcard", "humo", "plastik", "пластик") ? CrmReceiptMethod.Card
            : CrmReceiptMethod.Bank;
    }

    public static CrmRequestStatus? ParseRequestStatus(string? value)
    {
        var text = TableImport.Norm(value);
        return text.Length == 0 ? null
            : Enum.TryParse<CrmRequestStatus>(text, true, out var exact) && Enum.IsDefined(exact) ? exact
            : Stem(text, "отказ", "отклон", "отмен", "не нужн", "не актуал") ? CrmRequestStatus.Declined
            : Stem(text, "выполн", "отгруж", "поставлен", "закрыт", "готов", "продан") ? CrmRequestStatus.Done
            : Stem(text, "заказ", "в пути", "ожида", "в работе") ? CrmRequestStatus.Ordered
            : Stem(text, "кп", "цена", "предлож", "отправ", "расчет", "счет") ? CrmRequestStatus.Quoted
            : Stem(text, "нов", "запрос", "принят") ? CrmRequestStatus.New
            : null;
    }

    /// <summary>Направление по названию листа продаж: «Клипсы», «Петли» — клипсы и петли, «Запчасти», «Курица»; иначе — нет.</summary>
    public static string? SheetDirection(string sheet)
    {
        var name = TableImport.Norm(sheet);
        return name.Contains("клипс") || name.Contains("петл") ? "Клипсы и петли"
            : name.Contains("запчаст") || name.Contains("запасн") ? "Запчасти"
            : name.Contains("куриц") || name.Contains("птиц") || name.Contains("tovuq") || name.Contains("товук") ? "Курица"
            : null;
    }

    private static readonly HashSet<string> NotInUse = ["нет", "не работает", "не используется", "списан", "списано", "продан", "продано", "демонтирован",
        "демонтировано", "простаивает", "простой", "false", "0", "no"];

    public static bool ParseInUse(string? value) => !NotInUse.Contains(TableImport.Norm(value));

    /// <summary>Гарантия: дата, или срок («12 мес», «1 год», «2 года») от даты монтажа.</summary>
    public static DateOnly? ParseWarranty(string? value, DateOnly? installed)
    {
        if (ParseDate(value) is { } date)
        {
            return date;
        }

        var text = TableImport.Norm(value);
        if (installed is not { } from || Regex.Match(text, @"^(\d{1,3})(?: ?([а-я]+)(?: .*)?)?$") is not { Success: true } m)
        {
            return null;
        }

        var n = int.Parse(m.Groups[1].Value);
        var unit = m.Groups[2].Value;
        return unit.StartsWith("мес", StringComparison.Ordinal) || (unit.Length == 0 && n > 5) ? from.AddMonths(n)
            : unit.StartsWith("год", StringComparison.Ordinal) || unit.StartsWith("лет", StringComparison.Ordinal) || unit.Length == 0 ? from.AddYears(n)
            : null;
    }

    /// <summary>Ключ значения справочника: как Norm, и «область» = «обл.», «город» = «г.», «район» = «р-н» — «Ташкентская область» найдёт «Ташкентская обл.».</summary>
    public static string DictionaryKey(string? name) =>
        string.Join(' ', TableImport.Norm(Regex.Replace(name ?? "", @"(?i)\bр-н\b", "район")).Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => w switch
            {
                "область" or "обл" or "вилояти" or "вилоят" => "обл",
                "город" or "г" or "шахри" or "шахар" => "г",
                "район" or "тумани" or "туман" => "район",
                "республика" or "респ" => "респ",
                _ => w,
            }));

    private static bool Stem(string text, params string[] stems) =>
        stems.Any(s => text == s || text.StartsWith(s, StringComparison.Ordinal) || text.Contains(" " + s, StringComparison.Ordinal));

    private static string? Cut(string? value, int max) => value is null ? null : value.Length <= max ? value : value[..max].TrimEnd();

    /// <summary>Одна загрузка: всё, что уже есть в базе и что добавлено из файла, — в памяти; новые записи добавляются в контекст.</summary>
    private sealed class Run
    {
        private readonly IAppDbContext db;
        private readonly CrmContext ctx;
        private readonly DateOnly today;
        private readonly DateTimeOffset now;
        private readonly Dictionary<string, CrmClient> byInn = [];
        private readonly Dictionary<string, CrmClient> byName = [];
        private readonly Dictionary<(CrmDictionaryKind, string), CrmDictionaryItem> dictionary = [];
        private readonly Dictionary<CrmDictionaryKind, int> nextSort = [];
        private readonly List<(Guid Id, string[] Keys)> users = [];
        private readonly Dictionary<string, int> equipmentBefore = [];
        private readonly Dictionary<string, int> equipmentSeen = [];
        private readonly Dictionary<(Guid, string), CrmDeal> deals = [];
        private readonly Dictionary<(Guid, string), int> dealsBefore = [];
        private readonly Dictionary<(Guid, string), int> dealsSeen = [];
        private readonly HashSet<string> activityKeys = [];
        private readonly Dictionary<string, int> salesBefore = [];
        private readonly Dictionary<string, int> salesSeen = [];
        private readonly Dictionary<string, int> receiptsBefore = [];
        private readonly Dictionary<string, int> receiptsSeen = [];
        private readonly Dictionary<string, int> requestsBefore = [];
        private readonly Dictionary<string, int> requestsSeen = [];
        private readonly List<(CrmActivity Activity, int Order)> importedSteps = [];

        public int NewClients { get; private set; }
        public List<string> NewDictionary { get; } = [];
        public HashSet<string> UnknownManagers { get; } = new(StringComparer.OrdinalIgnoreCase);

        private Run(IAppDbContext db, CrmContext ctx, DateTimeOffset now)
        {
            this.db = db;
            this.ctx = ctx;
            this.now = now;
            today = DateOnly.FromDateTime(now.UtcDateTime.AddHours(5));
        }

        public static async Task<Run> LoadAsync(IAppDbContext db, CrmContext ctx, TimeProvider clock, CancellationToken ct)
        {
            var run = new Run(db, ctx, clock.GetUtcNow());
            foreach (var client in await db.CrmClients.Include(c => c.Directions).Include(c => c.Contacts).ToListAsync(ct))
            {
                run.Remember(client);
            }

            foreach (var item in await db.CrmDictionary.ToListAsync(ct))
            {
                run.dictionary.TryAdd((item.Kind, DictionaryKey(item.Name)), item);
                run.nextSort[item.Kind] = Math.Max(run.nextSort.GetValueOrDefault(item.Kind), item.SortOrder + 1);
            }

            var people = await db.Users.AsNoTracking().Where(u => u.IsActive)
                .Select(u => new { u.Id, u.FirstName, u.LastName, u.FullName, u.Login, u.Email }).ToListAsync(ct);
            foreach (var u in people)
            {
                run.users.Add((u.Id, new[] { u.FullName, $"{u.LastName} {u.FirstName}", $"{u.FirstName} {u.LastName}", u.Login, u.Email ?? "" }
                    .Select(TableImport.Norm).Where(k => k.Length > 0).Distinct().ToArray()));
            }

            // Фамилия или имя, которые среди пользователей есть только у одного, тоже узнаются.
            foreach (var group in people.SelectMany(u => new[] { (Key: TableImport.Norm(u.LastName), u.Id), (Key: TableImport.Norm(u.FirstName), u.Id) })
                         .Where(x => x.Key.Length > 0).GroupBy(x => x.Key).Where(g => g.Select(x => x.Id).Distinct().Count() == 1))
            {
                run.singleNames[group.Key] = group.First().Id;
            }

            foreach (var e in await db.CrmEquipment.AsNoTracking().Select(e => new { e.ClientId, e.ManufacturerId, e.Model, e.SerialNumber, e.Year }).ToListAsync(ct))
            {
                var key = EquipmentKey(e.ClientId, e.ManufacturerId, e.Model, e.SerialNumber, e.Year);
                run.equipmentBefore[key] = run.equipmentBefore.GetValueOrDefault(key) + 1;
            }

            foreach (var deal in await db.CrmDeals.AsNoTracking().ToListAsync(ct))
            {
                var key = (deal.ClientId, TableImport.Norm(deal.Title));
                run.deals.TryAdd(key, deal);
                run.dealsBefore[key] = run.dealsBefore.GetValueOrDefault(key) + 1;
            }

            foreach (var a in await db.CrmActivities.AsNoTracking().Select(a => new { a.ClientId, a.Date, a.Summary }).ToListAsync(ct))
            {
                run.activityKeys.Add(ActivityKey(a.ClientId, a.Date, a.Summary));
            }

            foreach (var x in await db.CrmSales.AsNoTracking().IgnoreQueryFilters().Select(x => new { x.ClientId, x.Date, x.Article, x.Quantity, x.Amount }).ToListAsync(ct))
            {
                var key = SaleKey(x.ClientId, x.Date, x.Article, x.Quantity, x.Amount);
                run.salesBefore[key] = run.salesBefore.GetValueOrDefault(key) + 1;
            }

            foreach (var x in await db.CrmReceipts.AsNoTracking().IgnoreQueryFilters().Select(x => new { x.ClientId, x.Date, x.Amount, x.DocumentNumber }).ToListAsync(ct))
            {
                var key = ReceiptKey(x.ClientId, x.Date, x.Amount, x.DocumentNumber);
                run.receiptsBefore[key] = run.receiptsBefore.GetValueOrDefault(key) + 1;
            }

            foreach (var x in await db.CrmRequests.AsNoTracking().Select(x => new { x.ClientId, x.Date, x.Text }).ToListAsync(ct))
            {
                var key = ActivityKey(x.ClientId, x.Date, x.Text);
                run.requestsBefore[key] = run.requestsBefore.GetValueOrDefault(key) + 1;
            }

            return run;
        }

        private readonly Dictionary<string, Guid> singleNames = [];

        private void Remember(CrmClient client)
        {
            if (client.Inn is { } inn)
            {
                byInn.TryAdd(inn, client);
            }

            byName.TryAdd(TableImport.Norm(client.Name), client);
        }

        /// <summary>
        /// Строка уже загружена: таких строк в файле пока не больше, чем таких записей было в базе до загрузки. Повторная загрузка того же файла
        /// ничего не добавляет, а одинаковые строки одного файла (два аппарата одной модели без серийного номера, два заказа с одним названием) —
        /// разные записи.
        /// </summary>
        private static bool Loaded<TKey>(Dictionary<TKey, int> before, Dictionary<TKey, int> seen, TKey key) where TKey : notnull
        {
            var n = seen[key] = seen.GetValueOrDefault(key) + 1;
            return n <= before.GetValueOrDefault(key);
        }

        private static string EquipmentKey(Guid client, Guid? manufacturer, string model, string? serial, int? year) =>
            TableImport.Norm(serial) is { Length: > 0 } s ? $"s|{manufacturer}|{s}" : $"m|{client}|{manufacturer}|{TableImport.Norm(model)}|{year}";

        private static string ActivityKey(Guid client, DateOnly date, string summary) => $"{client}|{date:yyyy-MM-dd}|{TableImport.Norm(summary)}";

        private static string SaleKey(Guid client, DateOnly date, string article, decimal quantity, decimal amount) =>
            string.Create(CultureInfo.InvariantCulture, $"{client}|{date:yyyy-MM-dd}|{TableImport.Norm(article)}|{quantity:0.###}|{amount:0.00}");

        private static string ReceiptKey(Guid client, DateOnly date, decimal amount, string? document) =>
            string.Create(CultureInfo.InvariantCulture, $"{client}|{date:yyyy-MM-dd}|{amount:0.00}|{TableImport.Norm(document)}");

        // ---------- Общее для листов ----------

        /// <summary>Лист: строки после заголовков, значения по полям, незнакомые столбцы — «Заголовок: значение» для примечания.</summary>
        private sealed class Sheet(TableImport.Table table, TableImport.Column[] headers)
        {
            private readonly List<int> extra = Enumerable.Range(0, table.Rows.Skip(table.Header).Max(r => r.Count))
                .Where(i => !table.Columns.ContainsValue(i) && table.Title(i).Length > 0).ToList();

            public List<string> Errors { get; } = [];
            /// <summary>Лист длиннее предела строк или шире предела столбцов: прочитано не всё — первым предупреждением.</summary>
            public List<string> Warnings { get; } = table.Sheet.Truncated
                ? [$"Лист прочитан не полностью: в файле строк — {table.Sheet.TotalRows}, столбцов — {table.Sheet.TotalColumns}; прочитано строк — "
                   + $"{table.Sheet.Rows.Count}, столбцов — {table.Sheet.Rows.Max(r => r.Count)}. Остальное не загрузится — разбейте файл на части."]
                : [];

            public int Rows { get; private set; }

            public List<string> Columns()
            {
                var mapped = TableImport.Mapped(headers, table, "number");
                if (extra.Count > 0)
                {
                    mapped.Add($"Примечание ← {string.Join(", ", extra.Select(i => $"«{table.Title(i)}»"))}");
                }

                return mapped;
            }

            public string Title(string field) => table.Columns.TryGetValue(field, out var i) ? table.Title(i) : "";

            public IEnumerable<(int Line, Func<string, string?> Cell, string? Extra)> Lines()
            {
                for (var r = table.Header + 1; r < table.Rows.Count; r++)
                {
                    var row = table.Rows[r];
                    string Raw(int i) => i < row.Count ? row[i].Trim() : "";
                    string? Cell(string field)
                    {
                        if (!table.Columns.TryGetValue(field, out var i))
                        {
                            return null;
                        }

                        var value = Raw(i);
                        var norm = TableImport.Norm(value);
                        return norm.Length == 0 || TableImport.Blank.Contains(norm) ? null : value;
                    }

                    var known = table.Columns.Where(c => c.Key != "number").Any(c => TableImport.Norm(Raw(c.Value)).Length > 0);
                    var notes = extra.Where(i => TableImport.Norm(Raw(i)).Length > 0).Select(i => $"{table.Title(i)}: {Raw(i)}").ToList();
                    if (!known && notes.Count == 0)
                    {
                        continue;
                    }

                    Rows++;
                    yield return (r + 1, Cell, notes.Count == 0 ? null : string.Join("; ", notes));
                }
            }

            public void Error(int line, string text)
            {
                if (Errors.Count < MaxMessages)
                {
                    Errors.Add($"Строка {line}: {text}");
                }
            }

            public void Warn(int line, string text)
            {
                if (Warnings.Count < MaxMessages)
                {
                    Warnings.Add($"Строка {line}: {text}");
                }
            }
        }

        private Guid? Dictionary(CrmDictionaryKind kind, string? value, string label)
        {
            var name = Cut(value?.Trim(), 200);
            var key = DictionaryKey(name);
            if (name is null || key.Length == 0)
            {
                return null;
            }

            if (dictionary.TryGetValue((kind, key), out var item))
            {
                return item.Id;
            }

            item = new CrmDictionaryItem { Kind = kind, Name = name, SortOrder = nextSort.GetValueOrDefault(kind), IsActive = true };
            nextSort[kind] = item.SortOrder + 1;
            dictionary[(kind, key)] = item;
            db.CrmDictionary.Add(item);
            NewDictionary.Add($"{label}: {name}");
            return item.Id;
        }

        private Guid? Manager(string? value)
        {
            var key = TableImport.Norm(value);
            if (key.Length == 0)
            {
                return null;
            }

            var found = users.FirstOrDefault(u => u.Keys.Contains(key)).Id;
            if (found == Guid.Empty && !singleNames.TryGetValue(key, out found))
            {
                UnknownManagers.Add(value!.Trim());
                return null;
            }

            return found;
        }

        /// <summary>Клиент строки по ИНН или названию; нет — заводится (create = false — не заводится, null).</summary>
        private CrmClient? Client(Sheet sheet, int line, string? name, string? innText, CrmClientStatus status)
        {
            string? inn = null;
            if (innText is not null)
            {
                try
                {
                    inn = CrmService.NormalizeInn(innText);
                }
                catch (FieldValidationException e)
                {
                    sheet.Warn(line, $"{e.Message} ИНН не учтён.");
                }
            }

            if (inn is not null && byInn.TryGetValue(inn, out var withInn))
            {
                return withInn;
            }

            var title = name?.Trim();
            if (string.IsNullOrEmpty(title))
            {
                sheet.Error(line, "нет клиента — строка пропущена.");
                return null;
            }

            if (title.Length > 200)
            {
                sheet.Error(line, "название клиента длиннее 200 символов — строка пропущена.");
                return null;
            }

            if (byName.TryGetValue(TableImport.Norm(title), out var named))
            {
                if (inn is not null && named.Inn is null)
                {
                    named.Inn = inn;
                    byInn.TryAdd(inn, named);
                }

                return named;
            }

            var client = new CrmClient { Name = title, Inn = inn, Status = status, CreatedById = ctx.UserId };
            db.CrmClients.Add(client);
            Remember(client);
            NewClients++;
            return client;
        }

        // ---------- Клиенты ----------

        public CrmImportPart Clients(TableImport.Table table)
        {
            var sheet = new Sheet(table, Headers[Kind.Clients]);
            int created = 0, updated = 0, skipped = 0;
            foreach (var (line, cell, extra) in sheet.Lines())
            {
                var before = NewClients;
                var client = Client(sheet, line, cell("name"), cell("inn"), CrmClientStatus.Lead);
                if (client is null)
                {
                    continue;
                }

                var isNew = NewClients > before;
                if (isNew)
                {
                    NewClients--; // заведён листом «Клиенты» — не «новый клиент с других листов»
                }

                var changed = false;
                void Fill(Func<string?> get, Action<string> set, string? value, int max)
                {
                    if (get() is null && Cut(value?.Trim(), max) is { Length: > 0 } v)
                    {
                        set(v);
                        changed = true;
                    }
                }

                if (isNew && ParseStatus(cell("status")) is { } status)
                {
                    client.Status = status;
                }
                else if (isNew && cell("status") is { } unknownStatus)
                {
                    sheet.Warn(line, $"статус «{unknownStatus}» не узнан — «Лид».");
                }

                Fill(() => client.LegalName, v => client.LegalName = v, cell("legal"), 300);
                Fill(() => client.Phone, v => client.Phone = v, cell("phone"), 200);
                if (cell("email") is { } email && !Regex.IsMatch(email.Trim(), @"^[^@\s]+@[^@\s]+\.[^@\s]+$"))
                {
                    sheet.Warn(line, $"почта «{email}» не похожа на адрес — не учтена.");
                }
                else
                {
                    Fill(() => client.Email, v => client.Email = v, cell("email"), 200);
                }

                Fill(() => client.Address, v => client.Address = v, cell("address"), 500);
                Fill(() => client.Website, v => client.Website = v, cell("website"), 200);
                Fill(() => client.ClipSupplier, v => client.ClipSupplier = v, cell("clipSupplier"), 200);
                Fill(() => client.ClipSizes, v => client.ClipSizes = v, cell("clipSizes"), 500);
                if (client.SegmentId is null && Dictionary(CrmDictionaryKind.Segment, cell("segment"), "Сегмент") is { } segment)
                {
                    (client.SegmentId, changed) = (segment, true);
                }

                if (client.RegionId is null && Dictionary(CrmDictionaryKind.Region, cell("region"), "Регион") is { } region)
                {
                    (client.RegionId, changed) = (region, true);
                }

                if (client.SourceId is null && Dictionary(CrmDictionaryKind.Source, cell("source"), "Источник") is { } source)
                {
                    (client.SourceId, changed) = (source, true);
                }

                if (client.ManagerId is null && Manager(cell("manager")) is { } manager)
                {
                    (client.ManagerId, changed) = (manager, true);
                }

                foreach (var direction in (cell("directions") ?? "").Split([',', ';', '/', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (Dictionary(CrmDictionaryKind.Direction, direction, "Направление") is { } id && client.Directions.All(d => d.DirectionId != id))
                    {
                        var link = new CrmClientDirection { ClientId = client.Id, DirectionId = id };
                        client.Directions.Add(link);
                        db.CrmClientDirections.Add(link);

                        changed = true;
                    }
                }

                var notes = string.Join("\n", new[] { cell("notes"), extra }.Where(x => x is not null));
                Fill(() => client.Notes, v => client.Notes = v, notes.Length == 0 ? null : notes, 4000);
                if (Contact(sheet, line, client, cell("contact"), cell("position"), cell("contactPhone") ?? cell("phone"), cell("email")))
                {
                    changed = true;
                }

                if (isNew)
                {
                    created++;
                }
                else if (changed)
                {
                    client.UpdatedAt = now;
                    updated++;
                }
                else
                {
                    skipped++;
                }
            }

            return new CrmImportPart(Code(Kind.Clients), table.Sheet.Name, sheet.Columns(), sheet.Rows, created, updated, skipped, sheet.Errors, sheet.Warnings);
        }

        /// <summary>Контакт из строки клиента: такого имени у клиента ещё нет — добавляется (первый — основной). Без телефона и почты — в примечание.</summary>
        private bool Contact(Sheet sheet, int line, CrmClient client, string? name, string? position, string? phone, string? email)
        {
            var person = Cut(name?.Trim(), 200);
            if (person is null || client.Contacts.Any(c => TableImport.Norm(c.Name) == TableImport.Norm(person)))
            {
                return false;
            }

            var mail = email is not null && Regex.IsMatch(email.Trim(), @"^[^@\s]+@[^@\s]+\.[^@\s]+$") ? Cut(email.Trim(), 200) : null;
            if (phone is null && mail is null)
            {
                var note = $"Контакт: {person}{(position is null ? "" : $", {position.Trim()}")}";
                if (client.Notes?.Contains(note, StringComparison.Ordinal) == true)
                {
                    return false;
                }

                client.Notes = Cut(client.Notes is null ? note : $"{client.Notes}\n{note}", 4000);
                sheet.Warn(line, $"у контакта «{person}» нет телефона и почты — записан в примечание клиента.");
                return true;
            }

            var contact = new CrmContact
            {
                ClientId = client.Id, Name = person, Position = Cut(position?.Trim(), 200), Phone = Cut(phone?.Trim(), 200), Email = mail,
                IsPrimary = client.Contacts.Count == 0,
            };
            client.Contacts.Add(contact);
            db.CrmContacts.Add(contact);
            return true;
        }

        // ---------- Оборудование ----------

        public CrmImportPart Equipment(TableImport.Table table)
        {
            var sheet = new Sheet(table, Headers[Kind.Equipment]);
            int created = 0, skipped = 0;
            foreach (var (line, cell, extra) in sheet.Lines())
            {
                var model = Cut(cell("model")?.Trim(), 200);
                if (model is null)
                {
                    sheet.Error(line, "нет модели оборудования — строка пропущена.");
                    continue;
                }

                var client = Client(sheet, line, cell("client"), cell("inn"), CrmClientStatus.Active);
                if (client is null)
                {
                    continue;
                }

                var manufacturer = Dictionary(CrmDictionaryKind.Manufacturer, cell("manufacturer"), "Производитель");
                var serial = Cut(cell("serial")?.Trim(), 100);
                int? year = null;
                if (cell("year") is { } yearText)
                {
                    year = ParseNumber(yearText) is { } y && y == Math.Floor(y) && y >= 1950 && y <= today.Year + 1 ? (int)y
                        : ParseDate(yearText)?.Year;
                    if (year is null)
                    {
                        sheet.Warn(line, $"год «{yearText}» не узнан — не учтён.");
                    }
                }

                // С серийным номером аппарат один: повтор номера в файле — та же запись.
                var key = EquipmentKey(client.Id, manufacturer, model, serial, year);
                if (key.StartsWith("s|", StringComparison.Ordinal)
                        ? equipmentBefore.ContainsKey(key) || !equipmentSeen.TryAdd(key, 1)
                        : Loaded(equipmentBefore, equipmentSeen, key))
                {
                    skipped++;
                    continue;
                }

                var installed = Date(sheet, line, cell("installed"), "дата монтажа");
                var warranty = ParseWarranty(cell("warranty"), installed);
                if (cell("warranty") is { } warrantyText && warranty is null)
                {
                    sheet.Warn(line, $"гарантия «{warrantyText}» не узнана — не учтена.");
                }

                if (warranty < installed)
                {
                    sheet.Warn(line, "гарантия кончается раньше монтажа — не учтена.");
                    warranty = null;
                }

                var notes = string.Join("\n", new[] { cell("notes"), extra }.Where(x => x is not null));
                db.CrmEquipment.Add(new CrmEquipment
                {
                    ClientId = client.Id, ManufacturerId = manufacturer, Model = model, SerialNumber = serial, Year = year, InstalledOn = installed,
                    WarrantyUntil = warranty, LastServiceOn = Date(sheet, line, cell("service"), "дата сервиса"), InUse = ParseInUse(cell("inUse")),
                    Notes = Cut(notes.Length == 0 ? null : notes, 2000),
                });
                created++;
            }

            return new CrmImportPart(Code(Kind.Equipment), table.Sheet.Name, sheet.Columns(), sheet.Rows, created, 0, skipped, sheet.Errors, sheet.Warnings);
        }

        private static DateOnly? Date(Sheet sheet, int line, string? value, string what)
        {
            var date = ParseDate(value);
            if (value is not null && date is null)
            {
                sheet.Warn(line, $"{what} «{value}» не узнана — не учтена.");
            }

            return date;
        }

        // ---------- Сделки ----------

        public CrmImportPart Deals(TableImport.Table table)
        {
            var sheet = new Sheet(table, Headers[Kind.Deals]);
            var headerCurrency = ParseCurrency(sheet.Title("amount"));
            int created = 0, skipped = 0;
            foreach (var (line, cell, extra) in sheet.Lines())
            {
                var client = Client(sheet, line, cell("client"), cell("inn"), CrmClientStatus.Lead);
                if (client is null)
                {
                    continue;
                }

                var manufacturer = Dictionary(CrmDictionaryKind.Manufacturer, cell("manufacturer"), "Производитель");
                var direction = Dictionary(CrmDictionaryKind.Direction, cell("direction"), "Направление");
                // Название: из файла, иначе «Производитель Модель», иначе «Сделка: клиент».
                var equipment = string.Join(" ", new[] { cell("manufacturer"), cell("model") }.OfType<string>().Select(x => x.Trim()));
                var title = Cut(cell("title")?.Trim(), 300) ?? Cut(equipment.Length > 0 ? equipment : $"Сделка: {client.Name}", 300)!;
                var dealKey = (client.Id, TableImport.Norm(title));
                if (Loaded(dealsBefore, dealsSeen, dealKey))
                {
                    skipped++;
                    continue;
                }

                var stage = ParseStage(cell("stage"));
                if (stage is null && cell("stage") is { } unknownStage)
                {
                    sheet.Warn(line, $"этап «{unknownStage}» не узнан — «Лид».");
                }

                var deal = new CrmDeal
                {
                    ClientId = client.Id, Title = title, DirectionId = direction, ManufacturerId = manufacturer, Stage = stage ?? CrmDealStage.Lead,
                    Currency = "EUR", ManagerId = Manager(cell("manager")) ?? client.ManagerId, CreatedById = ctx.UserId,
                };
                deal.Probability = ParsePercent(cell("probability")) is { } p && p is >= 0 and <= 100 ? (int)Math.Round(p) : CrmStages.Probability(deal.Stage);
                if (cell("amount") is { } amountText)
                {
                    var amount = ParseNumber(amountText);
                    if (amount is null || amount < 0)
                    {
                        sheet.Warn(line, $"сумма «{amountText}» не узнана — 0.");
                    }

                    deal.Amount = Math.Round(amount is > 0 ? amount.Value : 0, 2);
                }

                deal.Currency = (cell("currency") is { } currencyText
                    ? ParseCurrency(currencyText) ?? (CrmService.Currencies.Contains(currencyText.Trim().ToUpperInvariant()) ? currencyText.Trim().ToUpperInvariant() : null)
                    : null) ?? ParseCurrency(cell("amount")) ?? headerCurrency ?? "EUR";
                deal.CommissionPercent = ParsePercent(cell("commission")) is { } commission && commission is >= 0 and <= 100 ? Math.Round(commission, 2) : null;
                // Комиссию платит завод только по прямому договору: есть комиссия — договор прямой.
                deal.Scheme = deal.CommissionPercent is null ? CrmDealScheme.ThroughUs : CrmDealScheme.Direct;
                deal.ExchangeRate = ParseNumber(cell("rate")) is { } rate && rate > 0 ? Math.Round(rate, 4) : null;
                deal.ExpectedCloseDate = Date(sheet, line, cell("expected"), "ожидаемая дата");
                deal.ContractDate = Date(sheet, line, cell("contractDate"), "дата договора");
                deal.ContractNumber = Cut(cell("contractNumber")?.Trim(), 100);
                deal.RevenueMonth = ParseMonth(cell("revenueMonth"));
                if (cell("revenueMonth") is { } monthText && deal.RevenueMonth is null)
                {
                    sheet.Warn(line, $"месяц выручки «{monthText}» не узнан — не учтён.");
                }

                var notes = string.Join("\n", new[] { cell("notes"), extra }.Where(x => x is not null));
                deal.Notes = Cut(notes.Length == 0 ? null : notes, 4000);
                if (deal.Stage == CrmDealStage.Lost)
                {
                    deal.LossReasonId = Dictionary(CrmDictionaryKind.LossReason, cell("lossReason"), "Причина отказа");
                    deal.LossComment = deal.LossReasonId is null ? "Без причины — загружено из таблицы." : null;
                }

                if (CrmStages.IsWon(deal.Stage) && deal.ContractDate is null && deal.RevenueMonth is null)
                {
                    // Иначе выигранная сделка не попала бы ни в выручку, ни в число выигранных на дашборде.
                    deal.ContractDate = deal.ExpectedCloseDate ?? today;
                    sheet.Warn(line, $"договор подписан, а даты договора и месяца выручки нет — дата договора {deal.ContractDate:dd.MM.yyyy}.");
                }

                if (deal.Stage is CrmDealStage.Lost or CrmDealStage.Completed)
                {
                    deal.ClosedOn = deal.ExpectedCloseDate ?? deal.ContractDate ?? today;
                }

                if (CrmStages.IsWon(deal.Stage) && client.Status is CrmClientStatus.Lead or CrmClientStatus.Sleeping)
                {
                    client.Status = CrmClientStatus.Active;
                }

                db.CrmDeals.Add(deal);
                deals.TryAdd(dealKey, deal);
                created++;
            }

            return new CrmImportPart(Code(Kind.Deals), table.Sheet.Name, sheet.Columns(), sheet.Rows, created, 0, skipped, sheet.Errors, sheet.Warnings);
        }

        // ---------- История ----------

        public CrmImportPart Activities(TableImport.Table table)
        {
            var sheet = new Sheet(table, Headers[Kind.Activities]);
            int created = 0, skipped = 0;
            foreach (var (line, cell, _) in sheet.Lines())
            {
                var date = ParseDate(cell("date"));
                if (date is null || date < new DateOnly(2000, 1, 1) || date > today.AddDays(366))
                {
                    sheet.Error(line, cell("date") is { } d ? $"дата «{d}» не узнана — строка пропущена." : "нет даты — строка пропущена.");
                    continue;
                }

                var step = Cut(cell("nextStep")?.Trim(), 500);
                var summary = Cut(cell("summary")?.Trim(), 4000) ?? (step is null ? null : $"Следующий шаг: {step}");
                if (summary is null)
                {
                    sheet.Error(line, "нет текста — строка пропущена.");
                    continue;
                }

                var client = Client(sheet, line, cell("client"), cell("inn"), CrmClientStatus.Lead);
                if (client is null)
                {
                    continue;
                }

                if (!activityKeys.Add(ActivityKey(client.Id, date.Value, summary)))
                {
                    skipped++;
                    continue;
                }

                var activity = new CrmActivity
                {
                    ClientId = client.Id, Date = date.Value, Kind = ParseKind(cell("kind")), Summary = summary,
                    DealId = cell("deal") is { } dealTitle && deals.TryGetValue((client.Id, TableImport.Norm(dealTitle)), out var deal) ? deal.Id : null,
                    AuthorId = Manager(cell("manager")) ?? ctx.UserId,
                };
                if (step is not null)
                {
                    activity.NextStep = step;
                    activity.NextStepDue = ParseDate(cell("due")) ?? date.Value.AddDays(7);
                    importedSteps.Add((activity, line));
                }

                db.CrmActivities.Add(activity);
                created++;
            }

            return new CrmImportPart(Code(Kind.Activities), table.Sheet.Name, sheet.Columns(), sheet.Rows, created, 0, skipped, sheet.Errors, sheet.Warnings);
        }

        // ---------- Продажи (журнал отгрузок) ----------

        /// <summary>
        /// Отгрузки: сумма — из файла или количество × цена; срок оплаты — из файла или дата + отсрочка клиента. «Оплачено» (или «Долг» — тогда
        /// оплачено = сумма − долг) заводится оплатой клиента по направлению отгрузки — так долг сразу верный.
        /// </summary>
        public CrmImportPart Sales(TableImport.Table table)
        {
            var sheet = new Sheet(table, Headers[Kind.Sales]);
            var sheetDirection = SheetDirection(table.Sheet.Name);
            int created = 0, skipped = 0;
            foreach (var (line, cell, extra) in sheet.Lines())
            {
                var date = ParseDate(cell("date"));
                if (date is null || date < new DateOnly(2000, 1, 1) || date > today.AddDays(366))
                {
                    sheet.Error(line, cell("date") is { } d ? $"дата «{d}» не узнана — строка пропущена." : "нет даты — строка пропущена.");
                    continue;
                }

                var article = Cut(cell("article")?.Trim(), 200);
                if (article is null)
                {
                    sheet.Error(line, "нет позиции (артикула) — строка пропущена.");
                    continue;
                }

                var price = ParseNumber(cell("price")) is { } pr && pr > 0 ? Math.Round(pr, 2) : (decimal?)null;
                var amount = ParseNumber(cell("amount"));
                var quantity = ParseNumber(cell("quantity")) ?? (price is { } unitPrice && amount > 0 ? amount / unitPrice : null);
                amount ??= quantity * price;
                if (quantity is not > 0 || amount is not > 0)
                {
                    sheet.Error(line, quantity is null || amount is null
                        ? "нужны количество и цена или сумма — строка пропущена."
                        : "количество и сумма должны быть больше нуля (возврат внесите оплатой со способом «Возврат») — строка пропущена.");
                    continue;
                }

                if (quantity >= 1_000_000_000_000m || amount >= 1_000_000_000_000m)
                {
                    sheet.Error(line, "слишком большое число — строка пропущена.");
                    continue;
                }

                var (qty, sum) = (Math.Round(quantity.Value, 3), Math.Round(amount.Value, 2));
                var client = Client(sheet, line, cell("client"), cell("inn"), CrmClientStatus.Active);
                if (client is null)
                {
                    continue;
                }

                if (Loaded(salesBefore, salesSeen, SaleKey(client.Id, date.Value, article, qty, sum)))
                {
                    skipped++;
                    continue;
                }

                var term = client.PaymentTermDays ?? CrmService.DefaultTermDays;
                var due = Date(sheet, line, cell("due"), "срок оплаты") ?? date.Value.AddDays(term);
                if (due < date || due > date.Value.AddDays(366))
                {
                    sheet.Warn(line, $"срок оплаты {due:dd.MM.yyyy} раньше отгрузки или позже года после неё — {date.Value.AddDays(term):dd.MM.yyyy}.");
                    due = date.Value.AddDays(term);
                }

                var direction = Dictionary(CrmDictionaryKind.Direction, cell("direction") ?? sheetDirection, "Направление");
                var notes = string.Join("\n", new[] { cell("notes"), extra }.Where(x => x is not null));
                var sale = new CrmSale
                {
                    ClientId = client.Id, DirectionId = direction, Date = date.Value, Article = article, Quantity = qty, Unit = Cut(cell("unit")?.Trim(), 16),
                    Price = price, Amount = sum, DueDate = due, DocumentNumber = Cut(cell("document")?.Trim(), 100), ManagerId = Manager(cell("manager")),
                    Notes = Cut(notes.Length == 0 ? null : notes, 2000), CreatedById = ctx.UserId,
                };
                db.CrmSales.Add(sale);
                created++;

                if (client.Status == CrmClientStatus.Lead || (client.Status != CrmClientStatus.Active && date >= today.AddDays(-90)))
                {
                    client.Status = CrmClientStatus.Active;
                }

                if (direction is { } id && client.Directions.All(x => x.DirectionId != id))
                {
                    var link = new CrmClientDirection { ClientId = client.Id, DirectionId = id };
                    client.Directions.Add(link);
                    db.CrmClientDirections.Add(link);
                }

                var paid = cell("paid") is { } paidText ? ParseNumber(paidText)
                    : cell("debt") is { } debtText && ParseNumber(debtText) is { } debt ? sum - debt
                    : null;
                if (paid is > 0)
                {
                    var paidOn = Date(sheet, line, cell("paidOn"), "дата оплаты") ?? date.Value;
                    var receipt = new CrmReceipt
                    {
                        ClientId = client.Id, DirectionId = direction, Date = paidOn, Amount = Math.Round(Math.Min(paid.Value, 999_999_999_999m), 2),
                        Method = CrmReceiptMethod.Bank, Notes = $"Оплата из таблицы продаж: {article}, {date.Value:dd.MM.yyyy}.", CreatedById = ctx.UserId,
                    };
                    db.CrmReceipts.Add(receipt);
                }
            }

            return new CrmImportPart(Code(Kind.Sales), table.Sheet.Name, sheet.Columns(), sheet.Rows, created, 0, skipped, sheet.Errors, sheet.Warnings);
        }

        // ---------- Оплаты ----------

        public CrmImportPart Receipts(TableImport.Table table)
        {
            var sheet = new Sheet(table, Headers[Kind.Receipts]);
            int created = 0, skipped = 0;
            foreach (var (line, cell, extra) in sheet.Lines())
            {
                var date = ParseDate(cell("date"));
                if (date is null || date < new DateOnly(2000, 1, 1) || date > today.AddDays(366))
                {
                    sheet.Error(line, cell("date") is { } d ? $"дата «{d}» не узнана — строка пропущена." : "нет даты — строка пропущена.");
                    continue;
                }

                if (ParseNumber(cell("amount")) is not { } amount || amount <= 0 || amount >= 1_000_000_000_000m)
                {
                    sheet.Error(line, cell("amount") is { } a ? $"сумма «{a}» не узнана или не больше нуля — строка пропущена." : "нет суммы — строка пропущена.");
                    continue;
                }

                var client = Client(sheet, line, cell("client"), cell("inn"), CrmClientStatus.Active);
                if (client is null)
                {
                    continue;
                }

                var sum = Math.Round(amount, 2);
                var document = Cut(cell("document")?.Trim(), 100);
                if (Loaded(receiptsBefore, receiptsSeen, ReceiptKey(client.Id, date.Value, sum, document)))
                {
                    skipped++;
                    continue;
                }

                var notes = string.Join("\n", new[] { cell("notes"), extra }.Where(x => x is not null));
                db.CrmReceipts.Add(new CrmReceipt
                {
                    ClientId = client.Id, DirectionId = Dictionary(CrmDictionaryKind.Direction, cell("direction"), "Направление"), Date = date.Value, Amount = sum,
                    Method = ParseMethod(cell("method")), DocumentNumber = document, Notes = Cut(notes.Length == 0 ? null : notes, 2000), CreatedById = ctx.UserId,
                });
                created++;
            }

            return new CrmImportPart(Code(Kind.Receipts), table.Sheet.Name, sheet.Columns(), sheet.Rows, created, 0, skipped, sheet.Errors, sheet.Warnings);
        }

        // ---------- Запросы на расходники ----------

        public CrmImportPart Requests(TableImport.Table table)
        {
            var sheet = new Sheet(table, Headers[Kind.Requests]);
            var headerCurrency = ParseCurrency(sheet.Title("price"));
            int created = 0, skipped = 0;
            foreach (var (line, cell, extra) in sheet.Lines())
            {
                var text = Cut(cell("text")?.Trim(), 1000) ?? Cut(cell("product")?.Trim(), 1000);
                if (text is null)
                {
                    sheet.Error(line, "нет запроса — строка пропущена.");
                    continue;
                }

                var date = Date(sheet, line, cell("date"), "дата") ?? today;
                if (date < new DateOnly(2000, 1, 1) || date > today.AddDays(366))
                {
                    sheet.Warn(line, $"дата {date:dd.MM.yyyy} вне допустимого — сегодня.");
                    date = today;
                }

                var client = Client(sheet, line, cell("client"), cell("inn"), CrmClientStatus.Lead);
                if (client is null)
                {
                    continue;
                }

                if (Loaded(requestsBefore, requestsSeen, ActivityKey(client.Id, date, text)))
                {
                    skipped++;
                    continue;
                }

                var status = ParseRequestStatus(cell("status"));
                if (status is null && cell("status") is { } unknown)
                {
                    sheet.Warn(line, $"статус «{unknown}» не узнан — «Новый».");
                }

                var notes = string.Join("\n", new[] { cell("notes"), extra }.Where(x => x is not null));
                var request = new CrmRequest
                {
                    ClientId = client.Id, Date = date, ManufacturerId = Dictionary(CrmDictionaryKind.Manufacturer, cell("manufacturer"), "Производитель"),
                    Product = Cut(cell("product")?.Trim(), 100), Text = text,
                    Quantity = ParseNumber(cell("quantity")) is { } q && q is > 0 and < 1_000_000_000_000m ? Math.Round(q, 3) : null,
                    Price = ParseNumber(cell("price")) is { } p && p is >= 0 and < 1_000_000_000_000m ? Math.Round(p, 2) : null,
                    Currency = (cell("currency") is { } c ? ParseCurrency(c) ?? (CrmService.Currencies.Contains(c.Trim().ToUpperInvariant()) ? c.Trim().ToUpperInvariant() : null) : null)
                               ?? ParseCurrency(cell("price")) ?? headerCurrency ?? "UZS",
                    NeededBy = Date(sheet, line, cell("needed"), "срок"), Status = status ?? CrmRequestStatus.New,
                    ManagerId = Manager(cell("manager")) ?? client.ManagerId ?? ctx.UserId, Comment = Cut(notes.Length == 0 ? null : notes, 2000), CreatedById = ctx.UserId,
                };
                request.ClosedOn = request.Status is CrmRequestStatus.Done or CrmRequestStatus.Declined ? date : null;
                db.CrmRequests.Add(request);
                created++;
            }

            return new CrmImportPart(Code(Kind.Requests), table.Sheet.Name, sheet.Columns(), sheet.Rows, created, 0, skipped, sheet.Errors, sheet.Warnings);
        }

        /// <summary>У клиента открытым остаётся последний шаг из файла (по дате записи, затем по строке); прежние — выполнены.</summary>
        public void CloseOldSteps()
        {
            foreach (var group in importedSteps.GroupBy(s => s.Activity.ClientId))
            {
                foreach (var (activity, _) in group.OrderByDescending(s => s.Activity.Date).ThenByDescending(s => s.Order).Skip(1))
                {
                    activity.NextStepDoneAt = now;
                }
            }
        }
    }
}
