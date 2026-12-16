using System.Text;
using Microsoft.EntityFrameworkCore;
using OneBase.Application.Abstractions;
using OneBase.Application.Procurement;
using OneBase.Domain.Crm;

namespace OneBase.Application.Crm;

internal sealed partial class SheetsImportSession
{
    // ---------- Пользователи ----------

    private readonly List<(Guid Id, string[] Keys)> users = [];
    private readonly Dictionary<string, Guid> singleNames = [];
    private readonly Dictionary<string, List<(string Sheet, int Row)>> unknownPeople = new(StringComparer.OrdinalIgnoreCase);

    public async Task LoadUsersAsync(CancellationToken ct)
    {
        var people = await db.Users.AsNoTracking().Where(u => u.IsActive)
            .Select(u => new { u.Id, u.FirstName, u.LastName, u.FullName, u.Login }).ToListAsync(ct);
        foreach (var u in people)
        {
            users.Add((u.Id, new[] { u.FullName, $"{u.LastName} {u.FirstName}", $"{u.FirstName} {u.LastName}", u.Login }
                .Select(TableImport.Norm).Where(k => k.Length > 0).Distinct().ToArray()));
        }

        // В таблице менеджер — по имени («Мухаммад»): имя или фамилия, которые есть только у одного пользователя, узнаются.
        foreach (var group in people.SelectMany(u => new[] { (Key: TableImport.Norm(u.FirstName), u.Id), (Key: TableImport.Norm(u.LastName), u.Id) }
                     .Concat(TableImport.Norm(u.FullName).Split(' ').Select(w => (Key: w, u.Id))))
                     .Where(x => x.Key.Length > 2).GroupBy(x => x.Key).Where(g => g.Select(x => x.Id).Distinct().Count() == 1))
        {
            singleNames[group.Key] = group.First().Id;
        }
    }

    /// <summary>Сотрудник по имени из таблицы; не найден — null и строка в отчёт «кого завести».</summary>
    private Guid? Person(string name, string sheet, int row)
    {
        var key = TableImport.Norm(name);
        if (key.Length == 0)
        {
            return null;
        }

        var exact = users.Where(u => u.Keys.Contains(key)).Select(u => u.Id).Distinct().ToList();
        if (exact.Count == 1)
        {
            return exact[0];
        }

        if (singleNames.TryGetValue(key, out var id))
        {
            return id;
        }

        if (!unknownPeople.TryGetValue(name.Trim(), out var rows))
        {
            unknownPeople[name.Trim()] = rows = [];
        }

        rows.Add((sheet, row));
        return null;
    }

    /// <summary>Сотрудники из таблицы, которых нет среди пользователей OneBase: поле пустое, после заведения пользователя — загрузить ещё раз.</summary>
    public void ReportUnknownPeople()
    {
        foreach (var (name, rows) in unknownPeople.OrderBy(p => p.Key))
        {
            var where = string.Join(", ", rows.GroupBy(r => r.Sheet).Select(g => $"«{g.Key}» — {g.Count()}"));
            Unmatched.Add(new SheetsImportIssue("", 0,
                $"Сотрудник «{name}» не найден среди пользователей OneBase ({where}): менеджер или инженер остаётся пустым. Заведите пользователя "
                + "(«Настройки → Пользователи и роли») и загрузите файл ещё раз — поле заполнится."));
        }
    }

    // ---------- Справочники ----------

    private readonly Dictionary<(CrmDictionaryKind, string), CrmDictionaryItem> dictionary = [];
    private readonly Dictionary<CrmDictionaryKind, int> nextSort = [];
    private Section? dictionarySection;

    public async Task LoadDictionaryAsync(CancellationToken ct)
    {
        foreach (var item in await db.CrmDictionary.ToListAsync(ct))
        {
            dictionary.TryAdd((item.Kind, CrmImportService.DictionaryKey(item.Name)), item);
            nextSort[item.Kind] = Math.Max(nextSort.GetValueOrDefault(item.Kind), item.SortOrder + 1);
        }
    }

    /// <summary>Значение справочника по названию; нового нет — заводится (при записи) и попадает в отчёт.</summary>
    private Guid? Dict(CrmDictionaryKind kind, string name)
    {
        var text = Text(name, 200);
        if (text is null)
        {
            return null;
        }

        var key = (kind, CrmImportService.DictionaryKey(text));
        if (dictionary.TryGetValue(key, out var item))
        {
            return item.Id;
        }

        item = new CrmDictionaryItem { Kind = kind, Name = text, SortOrder = nextSort.GetValueOrDefault(kind) };
        nextSort[kind] = item.SortOrder + 1;
        dictionary[key] = item;
        if (apply)
        {
            db.CrmDictionary.Add(item);
        }

        dictionarySection ??= Open("dictionary", "Справочники CRM (новые значения)", "Справочники");
        dictionarySection.Rows++;
        dictionarySection.New++;
        Notes.Add(new SheetsImportIssue("Справочники", 0, $"Новое значение справочника «{KindTitle(kind)}»: {text}."));
        return item.Id;
    }

    private static string KindTitle(CrmDictionaryKind kind) => kind switch
    {
        CrmDictionaryKind.Direction => "Направление",
        CrmDictionaryKind.Segment => "Сегмент",
        CrmDictionaryKind.Source => "Источник",
        CrmDictionaryKind.Manufacturer => "Производитель",
        CrmDictionaryKind.LossReason => "Причина отказа",
        CrmDictionaryKind.Region => "Регион",
        _ => kind.ToString(),
    };

    /// <summary>«Справочники» таблицы: направления, сегменты, регионы, производители, причины отказа, источники — недостающие заводятся.</summary>
    public void ReadDictionaries(ReportDocument doc)
    {
        if (SheetGrid.Find(doc, "Справочники", "Направление") is not { HeaderRow: > 0 } grid)
        {
            return;
        }

        var columns = new (string Title, CrmDictionaryKind Kind)[]
        {
            ("Направление", CrmDictionaryKind.Direction),
            ("Сегмент", CrmDictionaryKind.Segment),
            ("Регион", CrmDictionaryKind.Region),
            ("Производитель", CrmDictionaryKind.Manufacturer),
            ("Причина отказа", CrmDictionaryKind.LossReason),
            ("Источник", CrmDictionaryKind.Source),
        };
        foreach (var (title, dictKind) in columns)
        {
            var col = grid.Col(title);
            foreach (var row in grid.DataRows())
            {
                if (grid.Cell(row, col) is { Length: > 0 } value)
                {
                    Dict(dictKind, value);
                }
            }
        }
    }

    // ---------- Клиенты ----------

    /// <summary>Клиент для ссылок с других листов: Id (новый — ещё не в базе), название, сущность (загруженная или новая).</summary>
    private sealed record ClientRef(Guid Id, string Name, CrmClient Entity);

    private readonly Dictionary<string, ClientRef> clients = new(StringComparer.Ordinal);
    private readonly Dictionary<Guid, CrmClient> dbClients = [];
    private readonly Dictionary<string, CrmClient> dbByInn = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CrmClient> dbByName = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CrmClient> dbByLegal = new(StringComparer.Ordinal);
    private readonly HashSet<Guid> matchedClients = [];

    public async Task LoadClientsAsync(CancellationToken ct)
    {
        foreach (var client in await db.CrmClients.Include(c => c.Directions).Include(c => c.Contacts).ToListAsync(ct))
        {
            dbClients[client.Id] = client;
            if (client.Inn is { } inn)
            {
                dbByInn.TryAdd(inn, client);
            }

            dbByName.TryAdd(TableImport.Norm(client.Name), client);
            if (client.LegalName is { } legal)
            {
                dbByLegal.TryAdd(TableImport.Norm(legal), client);
            }
        }
    }

    /// <summary>Клиент по названию из листа операций: из листа «Клиенты» или уже в OneBase; «Розничные покупатели» заводятся сами.</summary>
    private ClientRef? ClientByName(string name)
    {
        var key = TableImport.Norm(name);
        if (key.Length == 0)
        {
            return null;
        }

        if (clients.TryGetValue(key, out var found))
        {
            return found;
        }

        if (dbByName.TryGetValue(key, out var existing))
        {
            return clients[key] = new ClientRef(existing.Id, existing.Name, existing);
        }

        if (key.StartsWith("розничн", StringComparison.Ordinal))
        {
            var retail = new CrmClient
            {
                Name = name.Trim(),
                Status = CrmClientStatus.Active,
                Notes = "Розница: продажи за наличные в кассе (так в таблице, лист «Запчасти оплаты»).",
                CreatedById = ctx.UserId,
            };
            if (apply)
            {
                db.CrmClients.Add(retail);
            }

            Notes.Add(new SheetsImportIssue("", 0, $"Клиент «{retail.Name}» заведён для розничных продаж (в листе «Клиенты» его нет)."));
            clientSection!.New++;
            clientSection.Rows++;
            return clients[key] = new ClientRef(retail.Id, retail.Name, retail);
        }

        return null;
    }

    private Section? clientSection;

    private sealed record ClientRow(
        string Name,
        string? Legal,
        string InnText,
        string? Inn,
        string Region,
        string Segment,
        string StatusText,
        CrmClientStatus Status,
        bool Equipment,
        bool Clips,
        bool Chicken,
        Guid? Manager,
        string Source,
        string? Phone,
        string? Address,
        string? ClipSupplier,
        string? ClipSizes,
        string? Notes,
        (string Position, string Name, string Phone)[] Contacts);

    public void ReadClients(ReportDocument doc)
    {
        clientSection = Open("clients", "Клиенты", "Клиенты");
        var contactSection = Open("contacts", "Контакты клиентов", "Клиенты");
        if (SheetGrid.Find(doc, "Клиенты", "Клиент") is not { HeaderRow: > 0 } g)
        {
            Errors.Add(new SheetsImportIssue("Клиенты", 0, "Нет листа «Клиенты» со столбцом «Клиент» — клиенты не загружены."));
            return;
        }

        int name = g.Col("Клиент"), legal = g.Col("Юр. название"), inn = g.Col("ИНН"), region = g.Col("Регион"), segment = g.Col("Сегмент"),
            status = g.Col("Статус"), eq = g.Col("Оборудование"), clips = g.Col("Клипсы и петли"), chicken = g.Col("Курица"), manager = g.Col("Ответственный"),
            source = g.Col("Источник"), comment = g.Col("Комментарий"), category = g.Col("Реестр: категория"), district = g.Col("Район"),
            address = g.Col("Юр. адрес"), products = g.Col("Виды продукции"), callStatus = g.Col("Обзвон: статус"), callDate = g.Col("Обзвон: дата"),
            volume = g.Col("Объём производства"), needClips = g.Col("Нужны клипсы"), needLoops = g.Col("Нужны петли"), clipper = g.Col("Текущий клипсатор"),
            supplier = g.Col("Текущий поставщик"), clipPrice = g.Col("Цена клипс"), loopPrice = g.Col("Цена петель"), extra = g.Col("Нужно доп. оборудование");
        var contactCols = new[] { "Основной контакт", "Доп. контакт 1", "Доп. контакт 2", "Доп. контакт 3" }
            .Select(p => (Position: g.Col($"{p}: должность"), Name: g.Col($"{p}: имя"), Phone: g.Col($"{p}: телефон"))).ToArray();

        var parsed = new List<(int Row, string Key, string Hash, ClientRow Data)>();
        var names = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var row in g.DataRows())
        {
            var title = g.Cell(row, name);
            if (title.Length == 0)
            {
                continue;
            }

            clientSection.Rows++;
            var key = TableImport.Norm(title);
            if (title.Length > 200)
            {
                Errors.Add(new SheetsImportIssue(g.Name, row, $"Название клиента длиннее 200 знаков — строка пропущена: «{title[..60]}…»."));
                clientSection.Skipped++;
                continue;
            }

            if (names.TryGetValue(key, out var first))
            {
                Duplicates.Add(new SheetsImportIssue(g.Name, row, $"Клиент «{title}» уже есть в строке {first} — повтор пропущен."));
                clientSection.Skipped++;
                continue;
            }

            names[key] = row;
            var innText = g.Cell(row, inn);
            var digits = new string(innText.Where(char.IsDigit).ToArray());
            string? innValue = null;
            if (digits.Length > 0)
            {
                if (digits.Length is 9 or 14)
                {
                    innValue = digits;
                }
                else
                {
                    Warnings.Add(new SheetsImportIssue(g.Name, row, $"«{title}»: ИНН «{innText}» — не 9 и не 14 цифр (похоже на телефон) — записан в заметки, не в ИНН."));
                }
            }

            var statusText = g.Cell(row, status);
            var statusValue = MapClientStatus(statusText);
            if (statusValue is null)
            {
                Warnings.Add(new SheetsImportIssue(g.Name, row, $"«{title}»: статус «{statusText}» не узнан — «потенциальный»."));
            }

            var contacts = contactCols.Select(c => (Position: g.Cell(row, c.Position), Name: g.Cell(row, c.Name), Phone: g.Cell(row, c.Phone))).ToArray();
            var mainPhone = contacts.Select(c => c.Phone).FirstOrDefault(p => p.Length > 0);
            var notes = Join("\n\n", Text(g.Cell(row, comment), 2000), Lines(
                ("Статус в таблице", statusValue is CrmClientStatus.Active && TableImport.Norm(statusText) != "клиент" ? statusText : null),
                ("ИНН в таблице", innValue is null && digits.Length > 0 ? innText : null),
                ("Реестр: категория", g.Cell(row, category)),
                ("Район", g.Cell(row, district)),
                ("Виды продукции", g.Cell(row, products)),
                ("Обзвон", Join(", ", g.Cell(row, callStatus), Date(g.Cell(row, callDate)) is { } cd ? Fmt(cd) : null)),
                ("Объём производства, т/мес", g.Cell(row, volume)),
                ("Текущий клипсатор", g.Cell(row, clipper)),
                ("Цена клипс у поставщика", g.Cell(row, clipPrice)),
                ("Цена петель у поставщика", g.Cell(row, loopPrice)),
                ("Нужно доп. оборудование", g.Cell(row, extra))));
            var managerName = g.Cell(row, manager);
            var managerId = Person(managerName, g.Name, row);
            var data = new ClientRow(
                title,
                Text(g.Cell(row, legal), 300),
                innText,
                innValue,
                g.Cell(row, region),
                g.Cell(row, segment),
                statusText,
                statusValue ?? CrmClientStatus.Lead,
                Yes(g.Cell(row, eq)),
                Yes(g.Cell(row, clips)),
                Yes(g.Cell(row, chicken)),
                managerId,
                g.Cell(row, source),
                Text(mainPhone ?? "", 200),
                Text(g.Cell(row, address), 500),
                Text(g.Cell(row, supplier), 200),
                Text(Join("; ", g.Cell(row, needClips), g.Cell(row, needLoops) is { Length: > 0 } loops ? $"петли {loops}" : null) ?? "", 500),
                Text(notes ?? "", 4000),
                contacts);
            var hash = SheetGrid.Hash([title, data.Legal, innText, data.Region, data.Segment, statusText, data.Equipment.ToString(), data.Clips.ToString(),
                data.Chicken.ToString(), managerName, managerId?.ToString(), data.Source, data.Phone, data.Address, data.ClipSupplier, data.ClipSizes, data.Notes]);
            parsed.Add((row, key, hash, data));
        }

        var lines = Keyed(parsed);
        var keys = lines.Select(l => l.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var line in lines)
        {
            var client = Client(g.Name, line, keys);
            if (client is null)
            {
                continue;
            }

            clients[TableImport.Norm(line.Data.Name)] = new ClientRef(client.Id, client.Name, client);
            Contacts(g.Name, line, client, contactSection);
        }

        ClientsFound = clients.Count;
        FindDuplicateClients(lines);
    }

    private static CrmClientStatus? MapClientStatus(string text) => TableImport.Norm(text) switch
    {
        "" or "лид" => CrmClientStatus.Lead,
        "в работе" or "клиент" or "постоянный клиент" => CrmClientStatus.Active,
        "неактивный" => CrmClientStatus.Sleeping,
        "отказ" => CrmClientStatus.Lost,
        var other => CrmImportService.ParseStatus(other),
    };

    private CrmClient? Client(string sheet, Line<ClientRow> line, HashSet<string> keys)
    {
        var d = line.Data;
        var (act, link) = Match(sheet, Entities.Client, line, keys);
        if (link is not null)
        {
            if (!dbClients.TryGetValue(link.EntityId, out var linked))
            {
                Errors.Add(new SheetsImportIssue(sheet, line.Row, $"«{d.Name}»: клиент, перенесённый раньше, в OneBase не найден — строка пропущена."));
                clientSection!.Skipped++;
                return null;
            }

            if (act == Act.Same)
            {
                clientSection!.Same++;
            }
            else
            {
                clientSection!.Changed++;
                if (apply)
                {
                    var before = Snapshot(linked);
                    Fill(linked, d, overwrite: true, sheet, line.Row);
                    Change("client", linked.Id, linked.Id, sheet, line.Row, before, Snapshot(linked));
                }

                Relink(link, line);
            }

            return linked;
        }

        // Уже есть в OneBase (заведён вручную или прошлой загрузкой без сопоставления): по ИНН, названию, юр. названию — связывается, пустые
        // поля дополняются, ничего не перезаписывается.
        var existing = (d.Inn is { } inn && dbByInn.TryGetValue(inn, out var byInn) ? byInn : null)
                       ?? (dbByName.TryGetValue(TableImport.Norm(d.Name), out var byName) ? byName : null)
                       ?? (d.Legal is { } legal && dbByLegal.TryGetValue(TableImport.Norm(legal), out var byLegal) ? byLegal : null);
        if (existing is not null && matchedClients.Add(existing.Id))
        {
            clientSection!.Matched++;
            if (!string.Equals(TableImport.Norm(existing.Name), TableImport.Norm(d.Name), StringComparison.Ordinal))
            {
                Notes.Add(new SheetsImportIssue(sheet, line.Row, $"«{d.Name}» уже есть в OneBase как «{existing.Name}» (совпал ИНН или юр. название) — связаны, не задвоены."));
            }

            if (apply)
            {
                Fill(existing, d, overwrite: false, sheet, line.Row);
            }

            Link(sheet, line.Key, line.Row, Entities.Client, existing.Id, line.Hash);
            return existing;
        }

        var client = new CrmClient { Name = d.Name, CreatedById = ctx.UserId };
        Fill(client, d, overwrite: true, sheet, line.Row);
        if (apply)
        {
            db.CrmClients.Add(client);
        }

        clientSection!.New++;
        Link(sheet, line.Key, line.Row, Entities.Client, client.Id, line.Hash);
        return client;
    }

    private static object Snapshot(CrmClient c) => new
    {
        c.Name, c.LegalName, c.Inn, Status = c.Status.ToString(), c.SegmentId, c.RegionId, c.SourceId, c.ManagerId, c.Phone, c.Address,
        c.ClipSupplier, c.ClipSizes, c.Notes,
    };

    /// <summary>Поля клиента из строки: overwrite — все (клиент из таблицы); иначе только пустые (клиент, заведённый в OneBase).</summary>
    private void Fill(CrmClient c, ClientRow d, bool overwrite, string sheet, int row)
    {
        T? Pick<T>(T? current, T? value) => overwrite || current is null || current is string { Length: 0 } ? value : current;

        c.Name = overwrite ? d.Name : c.Name;
        c.LegalName = Pick(c.LegalName, d.Legal);
        if (d.Inn is { } inn && (overwrite || c.Inn is null) && c.Inn != inn)
        {
            if (dbByInn.TryGetValue(inn, out var other) && other.Id != c.Id)
            {
                Duplicates.Add(new SheetsImportIssue(sheet, row, $"«{d.Name}»: ИНН {inn} уже у клиента «{other.Name}» в OneBase — ИНН не записан, проверьте, не один ли это клиент."));
            }
            else
            {
                c.Inn = inn;
                dbByInn[inn] = c;
            }
        }

        if (overwrite)
        {
            c.Status = d.Status;
        }

        c.SegmentId = Pick(c.SegmentId, Dict(CrmDictionaryKind.Segment, d.Segment));
        c.RegionId = Pick(c.RegionId, Dict(CrmDictionaryKind.Region, d.Region));
        c.SourceId = Pick(c.SourceId, Dict(CrmDictionaryKind.Source, d.Source));
        c.ManagerId = Pick(c.ManagerId, d.Manager);
        c.Phone = Pick(c.Phone, d.Phone);
        c.Address = Pick(c.Address, d.Address);
        c.ClipSupplier = Pick(c.ClipSupplier, d.ClipSupplier);
        c.ClipSizes = Pick(c.ClipSizes, d.ClipSizes);
        if (overwrite)
        {
            // Записи истории без даты — тоже из таблицы (лист «История»), их блок в заметках сохраняется.
            var undated = c.Notes?.IndexOf(UndatedTitle, StringComparison.Ordinal) ?? -1;
            c.Notes = undated >= 0 ? Text(Join("\n\n", d.Notes, c.Notes![undated..]) ?? "", 4000) : d.Notes;
        }
        else if (d.Notes is { } notes && (c.Notes is null || !c.Notes.Contains(notes, StringComparison.Ordinal)))
        {
            c.Notes = Text(Join("\n\n", c.Notes, notes) ?? "", 4000);
        }

        if (d.Equipment)
        {
            AddDirection(c, "Оборудование");
        }

        if (d.Clips)
        {
            AddDirection(c, "Клипсы и петли");
        }

        if (d.Chicken)
        {
            AddDirection(c, "Курица");
        }

        if (overwrite)
        {
            c.UpdatedAt = now;
        }
    }

    /// <summary>Направление клиента (только добавляется; новое — заводится в справочнике).</summary>
    private void AddDirection(CrmClient client, string direction)
    {
        if (Dict(CrmDictionaryKind.Direction, direction) is { } id && client.Directions.All(d => d.DirectionId != id))
        {
            client.Directions.Add(new CrmClientDirection { ClientId = client.Id, DirectionId = id });
        }
    }

    private void Contacts(string sheet, Line<ClientRow> client, CrmClient entity, Section section)
    {
        var slots = new[] { "основной", "доп1", "доп2", "доп3" };
        var parsed = new List<(int Row, string Key, string Hash, (string Position, string Name, string Phone, bool Primary) Data)>();
        for (var i = 0; i < client.Data.Contacts.Length; i++)
        {
            var (position, name, phone) = client.Data.Contacts[i];
            if (name.Length == 0 && phone.Length == 0)
            {
                continue;
            }

            section.Rows++;
            parsed.Add((client.Row, $"{client.Key}#{slots[i]}", SheetGrid.Hash(position, name, phone), (position, name, phone, i == 0)));
        }

        var keys = parsed.Select(p => p.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var (row, key, hash, c) in parsed)
        {
            var line = new Line<(string Position, string Name, string Phone, bool Primary)>(row, key, hash, c);
            var name = Text(c.Name, 200) ?? Text(c.Position, 200) ?? "Контакт";
            var (act, link) = links.TryGetValue((sheet, key), out var l) ? (l.Hash == hash ? Act.Same : Act.Changed, l) : (Act.New, (CrmSheetImportLink?)null);
            if (link is not null)
            {
                seen.Add(link.Id);
                var contact = entity.Contacts.FirstOrDefault(x => x.Id == link.EntityId);
                if (act == Act.Same || contact is null)
                {
                    section.Same++;
                    continue;
                }

                section.Changed++;
                if (apply)
                {
                    contact.Name = name;
                    contact.Position = Text(c.Position, 200);
                    contact.Phone = Text(c.Phone, 200);
                    contact.UpdatedAt = now;
                }

                Relink(link, line);
                continue;
            }

            var digits = Digits(c.Phone);
            var same = entity.Contacts.FirstOrDefault(x =>
                (digits.Length >= 7 && Digits(x.Phone).EndsWith(digits[^7..], StringComparison.Ordinal))
                || (c.Name.Length > 0 && TableImport.Norm(x.Name) == TableImport.Norm(c.Name)));
            if (same is not null)
            {
                section.Matched++;
                Link(sheet, key, row, Entities.Contact, same.Id, hash);
                continue;
            }

            var created = new CrmContact
            {
                ClientId = entity.Id,
                Name = name,
                Position = Text(c.Position, 200),
                Phone = Text(c.Phone, 200),
                IsPrimary = c.Primary && entity.Contacts.All(x => !x.IsPrimary),
            };
            if (apply)
            {
                // Явно: новый контакт у клиента, который уже есть в OneBase, найденный только через entity.Contacts, EF записал бы как правку
                // несуществующей строки (ключ задан заранее) — и вся загрузка откатилась бы с ошибкой «affected 0 row(s)».
                db.CrmContacts.Add(created);
                entity.Contacts.Add(created);
            }

            section.New++;
            Link(sheet, key, row, Entities.Contact, created.Id, hash);
        }
    }

    private static string Digits(string? value) => new((value ?? "").Where(char.IsDigit).ToArray());

    /// <summary>
    /// Возможные дубли среди клиентов таблицы: один телефон у разных клиентов и названия, одинаковые после латиницы-кириллицы
    /// («Sulsherjaxon» и «SulSherJahon», «Domashniy Vkus» и «Домашний вкус»). Не объединяются — решает человек.
    /// </summary>
    private void FindDuplicateClients(List<Line<ClientRow>> lines)
    {
        foreach (var group in lines.SelectMany(l => l.Data.Contacts.Select(c => Digits(c.Phone)).Where(p => p.Length >= 9).Select(p => (Phone: p[^9..], Line: l)))
                     .GroupBy(x => x.Phone).Where(g => g.Select(x => x.Line.Key).Distinct().Count() > 1))
        {
            var who = group.GroupBy(x => x.Line.Key).Select(x => x.First().Line).ToList();
            Duplicates.Add(new SheetsImportIssue("Клиенты", who[0].Row,
                $"Один телефон …{group.Key[^7..]} у клиентов {string.Join(", ", who.Select(w => $"«{w.Data.Name}» (строка {w.Row})"))} — возможно, это один клиент."));
        }

        foreach (var group in lines.GroupBy(l => Skeleton(l.Data.Name)).Where(g => g.Key.Length >= 4 && g.Count() > 1))
        {
            Duplicates.Add(new SheetsImportIssue("Клиенты", group.First().Row,
                $"Похожие названия: {string.Join(", ", group.Select(w => $"«{w.Data.Name}» (строка {w.Row})"))} — возможно, это один клиент."));
        }
    }

    /// <summary>Название без формы собственности, латиницей, «x» = «h», без «y» и повторов букв — для поиска похожих.</summary>
    public static string Skeleton(string name)
    {
        var text = TableImport.Norm(name);
        foreach (var form in new[] { "mchj", "xk", "ooo", "llc", "мчж", "хк", "ооо", "чп", "ип" })
        {
            text = System.Text.RegularExpressions.Regex.Replace(text, $@"(^| ){form}( |$)", " ");
        }

        var sb = new StringBuilder();
        foreach (var ch in text)
        {
            sb.Append(Translit(ch));
        }

        var latin = sb.ToString().Replace("kh", "h").Replace('x', 'h').Replace("y", "").Replace("'", "").Replace(" ", "");
        var result = new StringBuilder();
        foreach (var ch in latin.Where(char.IsLetterOrDigit))
        {
            if (result.Length == 0 || result[^1] != ch)
            {
                result.Append(ch);
            }
        }

        return result.ToString();
    }

    private static string Translit(char c) => c switch
    {
        'а' => "a", 'б' => "b", 'в' => "v", 'г' => "g", 'д' => "d", 'е' => "e", 'ж' => "j", 'з' => "z", 'и' => "i", 'й' => "y", 'к' => "k",
        'л' => "l", 'м' => "m", 'н' => "n", 'о' => "o", 'п' => "p", 'р' => "r", 'с' => "s", 'т' => "t", 'у' => "u", 'ф' => "f", 'х' => "h",
        'ц' => "ts", 'ч' => "ch", 'ш' => "sh", 'щ' => "sh", 'ъ' => "", 'ы' => "i", 'ь' => "", 'э' => "e", 'ю' => "yu", 'я' => "ya", 'ў' => "o",
        'қ' => "q", 'ғ' => "g", 'ҳ' => "h",
        _ => c.ToString(),
    };
}
