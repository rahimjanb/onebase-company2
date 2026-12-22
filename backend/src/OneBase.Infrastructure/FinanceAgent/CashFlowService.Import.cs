using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using OneBase.Application.Abstractions;
using OneBase.Application.Field;
using OneBase.Application.FinanceAgent;
using OneBase.Domain.Crm;
using OneBase.Domain.FinanceAgent;

namespace OneBase.Infrastructure.FinanceAgent;

// Загрузка выписки банка или реестра операций (Excel, CSV): предпросмотр, загрузка, оригинал файла в хранилище, подтверждение загрузки.
public sealed partial class CashFlowService
{
    public const int ImportMaxRows = 20_000;
    public const long ImportMaxBytes = 30L * 1024 * 1024;
    private const int PreviewRows = 400;

    private sealed class ParsedRow
    {
        public int Row { get; init; }
        public DateOnly? Date { get; set; }
        public CashFlowDirection Direction { get; set; }
        public decimal Amount { get; set; }
        public string Currency { get; set; } = "UZS";
        public decimal? FileUzs { get; set; }
        public decimal? AmountUzs { get; set; }
        public string? RateSource { get; set; }
        public string? Counterparty { get; set; }
        public string? Inn { get; set; }
        public string? AccountName { get; set; }
        public FinanceBankAccount? Account { get; set; }
        public string? ItemText { get; set; }
        public CashFlowItem? Item { get; set; }
        public Guid? ProjectId { get; set; }
        public string? Purpose { get; set; }
        public string? DocumentNumber { get; set; }
        public string? BankReference { get; set; }
        public string? SourceKey { get; set; }
        public string Status { get; set; } = "new";
        public List<string> Messages { get; } = [];
        public bool Failed { get; set; }

        public bool Loadable(bool duplicates) => Status is "new" or "warning" || (duplicates && Status == "duplicate");
    }

    private sealed record ParsedFile(
        string Sheet,
        IReadOnlyList<string> Sheets,
        int HeaderRow,
        IReadOnlyList<CashFlowImportColumnView> Columns,
        List<ParsedRow> Rows,
        Dictionary<string, string> NewAccounts,
        List<string> UnknownProjects,
        string Sha256,
        bool LoadedBefore);

    public async Task<CashFlowImportPreview> PreviewImportAsync(Guid userId, Stream content, string fileName, CashFlowImportOptions options, CancellationToken ct)
    {
        var actor = await ActorAsync(userId, ct);
        Require(actor, options.LegalEntityId, FinanceLegalEntityAccessLevel.Submit);
        var bytes = await ReadAllAsync(content, ct);
        var file = await ParseAsync(options, bytes, fileName, ct);
        var dup = options.IncludePossibleDuplicates;
        var load = file.Rows.Where(r => r.Loadable(dup)).ToList();
        var shown = file.Rows.Where(r => r.Status != "new").Take(PreviewRows).Concat(file.Rows.Where(r => r.Status == "new").Take(100))
            .OrderBy(r => r.Row).Select(r => new CashFlowImportRowView(r.Row, r.Date, r.Failed ? null : Code(r.Direction), r.Failed ? null : r.Amount,
                r.Failed ? null : r.Currency, r.AmountUzs, r.Counterparty, r.Account?.Name ?? r.AccountName, r.Item?.Name ?? r.ItemText, r.Purpose, r.Status,
                r.Messages.Count == 0 ? null : string.Join("\n", r.Messages))) // по строке на сообщение: интерфейс переводит каждое отдельно
            .ToList();
        return new CashFlowImportPreview(Path.GetFileName(fileName), file.Sheet, file.Sheets, file.HeaderRow + 1, file.Columns, file.Rows.Count, load.Count,
            file.Rows.Count(r => r.Status == "loaded"), file.Rows.Count(r => r.Status == "duplicate"), file.Rows.Count(r => r.Status == "error"),
            load.Count(r => r.Item is not null), load.Count(r => r.Item is null),
            load.Where(r => r.Direction == CashFlowDirection.In).Sum(r => r.AmountUzs ?? 0), load.Where(r => r.Direction == CashFlowDirection.Out).Sum(r => r.AmountUzs ?? 0),
            load.Min(r => r.Date), load.Max(r => r.Date), file.NewAccounts.Keys.Order().ToList(), file.UnknownProjects, load.Count(r => r.AmountUzs is null),
            file.LoadedBefore, shown);
    }

    /// <summary>
    /// Загрузить строки файла: новые (и похожие на имеющиеся, если разрешено); уже загруженные (тот же ключ строки) и с ошибками — пропускаются.
    /// Оригинал файла — в хранилище. Статья — из файла (если есть в справочнике), иначе по правилам и истории. Подтверждённые — только с правом
    /// подтверждения и по явному выбору; иначе строки ждут подтверждения и в факт не входят.
    /// </summary>
    public async Task<CashFlowImportResult> ImportAsync(Guid userId, Stream content, string fileName, CashFlowImportOptions options, CancellationToken ct)
    {
        var actor = await ActorAsync(userId, ct);
        Require(actor, options.LegalEntityId, FinanceLegalEntityAccessLevel.Submit);
        if (options.Confirm)
        {
            Require(actor, options.LegalEntityId, FinanceLegalEntityAccessLevel.Approve);
        }

        var bytes = await ReadAllAsync(content, ct);
        var file = await ParseAsync(options, bytes, fileName, ct);
        var load = file.Rows.Where(r => r.Loadable(options.IncludePossibleDuplicates)).ToList();
        if (load.Count == 0)
        {
            throw new FieldValidationException("Загружать нечего: строки уже загружены, похожи на имеющиеся или с ошибками.");
        }

        var name = Cut(Path.GetFileName(fileName), 255) ?? "file";
        var import = new CashFlowImport
        {
            LegalEntityId = options.LegalEntityId, FileName = name, Sha256 = file.Sha256, RowsTotal = file.Rows.Count, RowsCreated = load.Count,
            RowsSkipped = file.Rows.Count(r => !r.Loadable(options.IncludePossibleDuplicates) && r.Status != "error"), RowsFailed = file.Rows.Count(r => r.Status == "error"),
            CreatedById = userId, CreatedAt = Now,
        };
        var ext = Path.GetExtension(name).ToLowerInvariant() is var e && e is ".xlsx" or ".xlsm" or ".xls" or ".csv" or ".txt" ? e : ".bin";
        var now = Now;
        var key = $"finance-documents/{options.LegalEntityId:N}/{now:yyyy}/{now:MM}/imports/{import.Id:N}/original{ext}";
        // Оригинал сохраняется до записи операций: нет хранилища — нет и загрузки (понятный ответ вместо ошибки 500).
        try
        {
            await storage.PutAsync(key, new MemoryStream(bytes), bytes.LongLength, ContentType(ext), ct);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            throw new FieldConflictException("Хранилище файлов недоступно — оригинал не сохранён, операции не загружены. Повторите позже или сообщите администратору.");
        }

        import.StorageKey = key;

        var accountsCreated = 0;
        if (options.CreateAccounts)
        {
            foreach (var (accountName, currency) in file.NewAccounts)
            {
                var n = CashFlowText.Normalize(accountName);
                var account = new FinanceBankAccount
                {
                    LegalEntityId = options.LegalEntityId, Name = accountName, Currency = currency,
                    Kind = n.Contains("карт") || n.Contains("card") ? FinanceAccountKind.Card : n.Contains("касс") || n.Contains("kassa") ? FinanceAccountKind.Cash : FinanceAccountKind.Bank,
                };
                db.FinanceBankAccounts.Add(account);
                accountsCreated++;
                foreach (var row in load.Where(r => r.Account is null && r.AccountName is not null && CashFlowText.Normalize(r.AccountName) == n))
                {
                    row.Account = account;
                }
            }
        }

        var classifier = await ClassifierAsync([options.LegalEntityId], ct);
        int classified = 0, suggested = 0;
        db.CashFlowImports.Add(import);
        foreach (var row in load)
        {
            var op = new CashFlowOperation
            {
                LegalEntityId = options.LegalEntityId, AccountId = row.Account?.Id, Date = row.Date!.Value, Direction = row.Direction, Amount = row.Amount, Currency = row.Currency,
                AmountUzs = row.AmountUzs, RateSource = row.RateSource, Counterparty = row.Counterparty, CounterpartyInn = row.Inn, ProjectId = row.ProjectId, Purpose = row.Purpose,
                DocumentNumber = row.DocumentNumber, BankReference = row.BankReference, Source = CashFlowOperationSource.Import, SourceKey = row.SourceKey, ImportId = import.Id,
                CreatedById = userId, CreatedAt = now,
            };
            if (row.Item is { } item)
            {
                (op.ItemId, op.ClassifiedBy, op.Confidence, op.ClassificationNote) = (item.Id, CashFlowClassifiedBy.Import, 100, "Статья из файла (разнесено до загрузки).");
            }
            else
            {
                Classify(op, classifier.Classify(op));
                if (op.ItemId is not null)
                {
                    classified++;
                }
                else if (op.SuggestedItemId is not null)
                {
                    suggested++;
                }
            }

            if (options.Confirm)
            {
                SetConfirmed(op, userId);
                if (op.ClassifiedBy == CashFlowClassifiedBy.Import)
                {
                    classifier.Learn(op);
                }
            }

            db.CashFlowOperations.Add(op);
            Change(op, userId, "created", null, null, Cut($"загрузка «{name}», строка {row.Row}" + (options.Confirm ? ", подтверждена" : ""), 2000));
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex)
        {
            db.ChangeTracker.Clear();
            await DeleteQuietlyAsync(key);
            if (ex is DbUpdateException u && IsUnique(u))
            {
                throw new FieldConflictException("Строки этого файла уже загрузили (возможно, одновременно) — обновите предпросмотр.");
            }

            throw;
        }

        await AuditAsync(userId, "cashflow.import.created", nameof(CashFlowImport), import.Id,
            new { import.FileName, import.RowsTotal, import.RowsCreated, import.RowsSkipped, import.RowsFailed, options.Confirm, accountsCreated }, ct);
        return new CashFlowImportResult(import.Id, load.Count, import.RowsSkipped, import.RowsFailed, classified, suggested, options.Confirm ? load.Count : 0, accountsCreated);
    }

    private async Task DeleteQuietlyAsync(string key)
    {
        try
        {
            await storage.DeleteAsync(key, CancellationToken.None);
        }
        catch (Exception)
        {
            // Файл без записи загрузки — мусор в хранилище, не ошибка для пользователя (проверка восстановления его покажет).
        }
    }

    private static string ContentType(string ext) => ext switch
    {
        ".xlsx" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        ".xlsm" => "application/vnd.ms-excel.sheet.macroEnabled.12",
        ".xls" => "application/vnd.ms-excel",
        ".csv" or ".txt" => "text/csv",
        _ => "application/octet-stream",
    };

    private static async Task<byte[]> ReadAllAsync(Stream content, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await content.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > ImportMaxBytes)
            {
                throw new FieldValidationException($"Файл больше {ImportMaxBytes / 1024 / 1024} МБ — разделите его на части.");
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.Length > 0 ? buffer.ToArray() : throw new FieldValidationException("Файл пустой.");
    }

    /// <summary>Разбор файла: лист, шапка, строки (дата, направление, сумма, валюта, сумма в сумах, счёт, статья, проект), ключи строк, повторы.</summary>
    private async Task<ParsedFile> ParseAsync(CashFlowImportOptions options, byte[] bytes, string fileName, CancellationToken ct)
    {
        var document = Read(new MemoryStream(bytes), fileName);
        ReportSheet sheet;
        CashFlowLayout layout;
        if (!string.IsNullOrWhiteSpace(options.Sheet))
        {
            sheet = document.Sheets.FirstOrDefault(s => string.Equals(s.Name.Trim(), options.Sheet.Trim(), StringComparison.OrdinalIgnoreCase))
                    ?? throw new FieldValidationException($"В файле нет листа «{options.Sheet.Trim()}».");
            layout = CashFlowLayouts.Detect(sheet.Rows) ?? throw new FieldValidationException(
                $"На листе «{sheet.Name}» не нашли шапку операций: нужны колонки «Дата» и «Сумма» (или «Приход» и «Расход»).");
        }
        else
        {
            var found = document.Sheets.Select(s => (Sheet: s, Layout: CashFlowLayouts.Detect(s.Rows))).FirstOrDefault(x => x.Layout is not null);
            (sheet, layout) = found.Layout is { } l ? (found.Sheet, l) : throw new FieldValidationException(
                "Не нашли шапку операций: нужны колонки «Дата» и «Сумма» (или «Приход» и «Расход»), а также контрагент или назначение.");
        }

        var entityId = options.LegalEntityId;
        var accounts = await db.FinanceBankAccounts.AsNoTracking().Where(a => a.LegalEntityId == entityId).ToListAsync(ct);
        var accountByName = accounts.GroupBy(a => CashFlowText.Normalize(a.Name)).ToDictionary(g => g.Key, g => g.First());
        var items = await db.CashFlowItems.AsNoTracking().Where(i => i.LegalEntityId == null || i.LegalEntityId == entityId).ToListAsync(ct);
        // Статья юрлица важнее общей с тем же названием.
        var itemByName = items.OrderBy(i => i.LegalEntityId is null).GroupBy(i => CashFlowText.Normalize(i.Name)).ToDictionary(g => g.Key, g => g.First());
        var projects = await db.CrmDictionary.AsNoTracking().Where(d => d.Kind == CrmDictionaryKind.Direction && d.IsActive).ToListAsync(ct);
        var projectByName = projects.GroupBy(p => CashFlowText.Normalize(p.Name)).ToDictionary(g => g.Key, g => g.First().Id);

        var header = sheet.Rows[layout.HeaderRow];
        var columns = layout.Columns.OrderBy(c => c.Value)
            .Select(c => new CashFlowImportColumnView(c.Value + 1, c.Value < header.Count ? header[c.Value].Trim() : "", c.Key.ToString().ToLowerInvariant())).ToList();
        var hasIncomeExpense = layout[CashFlowColumn.Income] is not null || layout[CashFlowColumn.Expense] is not null;
        var today = Today;
        var rows = new List<ParsedRow>();
        var newAccounts = new Dictionary<string, string>(StringComparer.Ordinal);
        var unknownProjects = new SortedSet<string>(StringComparer.CurrentCultureIgnoreCase);
        var occurrences = new Dictionary<string, int>(StringComparer.Ordinal);

        for (var r = layout.HeaderRow + 1; r < sheet.Rows.Count; r++)
        {
            var cells = sheet.Rows[r];
            string Cell(CashFlowColumn column) => layout[column] is { } i && i < cells.Count ? cells[i] : "";
            if (cells.All(string.IsNullOrWhiteSpace))
            {
                continue;
            }

            var dateText = Cell(CashFlowColumn.Date);
            var amountCells = new[] { CashFlowColumn.Amount, CashFlowColumn.Income, CashFlowColumn.Expense, CashFlowColumn.AmountUzs }.Select(Cell).ToList();
            var date = CashFlowText.ParseDate(dateText);
            // Строка итогов («Итого», «Всего», «Остаток на…», «Обороты») — первая заполненная ячейка; без даты и сумм — служебная. Пропускаются.
            var first = CashFlowText.Normalize(cells.First(c => !string.IsNullOrWhiteSpace(c)));
            if (date is null
                && ((string.IsNullOrWhiteSpace(dateText) && amountCells.All(string.IsNullOrWhiteSpace))
                    || first.StartsWith("итого") || first.StartsWith("всего") || first.StartsWith("остаток") || first.StartsWith("обороты")))
            {
                continue;
            }

            var row = new ParsedRow { Row = r + 1, Date = date };
            rows.Add(row);
            void Fail(string message)
            {
                row.Failed = true;
                row.Messages.Add(message);
            }

            if (date is null)
            {
                Fail(string.IsNullOrWhiteSpace(dateText) ? "Нет даты." : $"Дата «{dateText.Trim()}» не распознана.");
            }
            else if (date > today)
            {
                Fail($"Дата {date:dd.MM.yyyy} — в будущем.");
            }

            decimal? signed = null;
            if (hasIncomeExpense)
            {
                var income = CashFlowText.ParseAmount(Cell(CashFlowColumn.Income)) is { } i ? Math.Abs(i) : 0;
                var expense = CashFlowText.ParseAmount(Cell(CashFlowColumn.Expense)) is { } x ? Math.Abs(x) : 0;
                if (income > 0 && expense > 0)
                {
                    Fail("Заполнены и приход, и расход.");
                }
                else if (income > 0 || expense > 0)
                {
                    signed = income > 0 ? income : -expense;
                }
            }

            var amountText = Cell(CashFlowColumn.Amount);
            if (signed is null && layout[CashFlowColumn.Amount] is not null && !string.IsNullOrWhiteSpace(amountText))
            {
                signed = CashFlowText.ParseAmount(amountText);
                if (signed is null)
                {
                    Fail($"Сумма «{amountText.Trim()}» не распознана.");
                }
            }

            row.FileUzs = CashFlowText.ParseAmount(Cell(CashFlowColumn.AmountUzs));
            var currencyText = Cell(CashFlowColumn.Currency);
            if (signed is null && layout[CashFlowColumn.Amount] is null && !hasIncomeExpense && row.FileUzs is { } uzsOnly)
            {
                signed = uzsOnly; // есть только «Сумма, сум»
                currencyText = string.IsNullOrWhiteSpace(currencyText) ? "UZS" : currencyText;
            }

            if (!row.Failed && (signed is null || signed == 0))
            {
                Fail(signed is null ? "Нет суммы." : "Сумма — ноль.");
            }

            var amount = Math.Round(Math.Abs(signed ?? 0), 2);
            var typeKind = CashFlowText.ParseKind(Cell(CashFlowColumn.Type));
            row.Direction = signed < 0 ? CashFlowDirection.Out : CashFlowDirection.In;
            if (!hasIncomeExpense && signed > 0 && typeKind == CashFlowItemKind.Outflow)
            {
                row.Direction = CashFlowDirection.Out; // выписка с положительными суммами и колонкой «Тип»: «Расход»
            }
            else if (signed < 0 && typeKind == CashFlowItemKind.Inflow)
            {
                row.Messages.Add("Тип «поступление», а сумма со знаком минус — загружено как списание.");
            }

            row.Amount = amount;
            row.AccountName = CashFlowText.Clean(Cell(CashFlowColumn.Account), 200);
            if (row.AccountName is not null && accountByName.TryGetValue(CashFlowText.Normalize(row.AccountName), out var account))
            {
                row.Account = account;
            }

            if (!string.IsNullOrWhiteSpace(currencyText))
            {
                var currency = CashFlowText.Currency(currencyText);
                if (currency is null)
                {
                    Fail($"Валюта «{currencyText.Trim()}» не распознана.");
                }

                row.Currency = currency ?? "UZS";
            }
            else
            {
                row.Currency = row.Account?.Currency ?? "UZS";
            }

            if (row.Account is { } a && a.Currency != row.Currency)
            {
                row.Messages.Add($"Валюта строки {row.Currency}, а счёта «{a.Name}» — {a.Currency}.");
            }

            if (row.AccountName is not null && row.Account is null)
            {
                newAccounts.TryAdd(row.AccountName, row.Currency);
                if (!options.CreateAccounts)
                {
                    row.Messages.Add($"Счёта «{row.AccountName}» нет — загрузится без счёта (или включите создание счетов).");
                }
            }

            row.Counterparty = CashFlowText.Clean(Cell(CashFlowColumn.Counterparty), 300);
            row.Inn = CashFlowText.Inn(Cell(CashFlowColumn.Inn));
            row.Purpose = CashFlowText.Clean(Cell(CashFlowColumn.Purpose), 2000);
            row.DocumentNumber = CashFlowText.Clean(Cell(CashFlowColumn.DocumentNumber), 100);
            row.BankReference = CashFlowText.Clean(Cell(CashFlowColumn.BankReference), 100);

            row.ItemText = CashFlowText.Clean(Cell(CashFlowColumn.Item), 200);
            if (row.ItemText is not null)
            {
                if (!itemByName.TryGetValue(CashFlowText.Normalize(row.ItemText), out var item))
                {
                    row.Messages.Add($"Статьи «{row.ItemText}» нет в справочнике — без статьи.");
                }
                else if (!CashFlowClassifier.Fits(item.Kind, row.Direction))
                {
                    row.Messages.Add($"Статья «{item.Name}» не подходит к {(row.Direction == CashFlowDirection.In ? "поступлению" : "списанию")} — без статьи.");
                }
                else
                {
                    row.Item = item;
                }
            }

            var projectText = CashFlowText.Clean(Cell(CashFlowColumn.Project), 200);
            if (projectText is not null)
            {
                if (projectByName.TryGetValue(CashFlowText.Normalize(projectText), out var projectId))
                {
                    row.ProjectId = projectId;
                }
                else
                {
                    unknownProjects.Add(projectText);
                    row.Messages.Add($"Проекта «{projectText}» нет в справочнике направлений — без проекта.");
                }
            }

            if (row.Failed)
            {
                row.Status = "error";
                continue;
            }

            var baseKey = CashFlowText.SourceKey(entityId, row.AccountName, row.Date!.Value, row.Direction, row.Amount, row.Currency, row.Counterparty, row.Purpose,
                row.DocumentNumber, row.BankReference, 0);
            var occurrence = occurrences.GetValueOrDefault(baseKey);
            occurrences[baseKey] = occurrence + 1;
            row.SourceKey = occurrence == 0
                ? baseKey
                : CashFlowText.SourceKey(entityId, row.AccountName, row.Date!.Value, row.Direction, row.Amount, row.Currency, row.Counterparty, row.Purpose,
                    row.DocumentNumber, row.BankReference, occurrence);
            row.Status = row.Messages.Count > 0 ? "warning" : "new";
        }

        // Сумма в сумах: сум — сама сумма; иначе — из файла (если больше нуля), иначе курс 1С на дату, иначе курс плана.
        var valid = rows.Where(r => !r.Failed).ToList();
        if (valid.Count > 0)
        {
            // Курсы нужны и строкам с суммой в сумах из файла — для сверки курса, получившегося из файла.
            var foreign = valid.Where(r => r.Currency != "UZS").ToList();
            var rates = foreign.Count == 0 ? null : await RatesAsync(foreign.Select(r => r.Currency), foreign.Min(r => r.Date!.Value), foreign.Max(r => r.Date!.Value), ct);
            foreach (var row in valid)
            {
                if (row.Currency == "UZS")
                {
                    (row.AmountUzs, row.RateSource) = (row.Amount, "uzs");
                }
                else if (row.FileUzs is { } fileUzs && fileUzs != 0)
                {
                    (row.AmountUzs, row.RateSource) = (Math.Round(Math.Abs(fileUzs), 2), "file");
                    if (CashFlowText.FileRateWarning(row.Amount, row.AmountUzs.Value, row.Currency, rates!.Rate(row.Currency, row.Date!.Value)?.Rate) is { } note)
                    {
                        row.Messages.Add(note);
                        row.Status = row.Status == "new" ? "warning" : row.Status;
                    }
                }
                else
                {
                    (row.AmountUzs, row.RateSource) = rates!.Convert(row.Amount, row.Currency, row.Date!.Value);
                }
            }

            // Уже загруженные строки (тот же ключ, в том числе удалённые операции) и похожие на имеющиеся операции.
            var keys = valid.Select(r => r.SourceKey!).ToList();
            var loaded = new HashSet<string>(await db.CashFlowOperations.AsNoTracking().Where(o => o.LegalEntityId == entityId && o.SourceKey != null && keys.Contains(o.SourceKey))
                .Select(o => o.SourceKey!).ToListAsync(ct), StringComparer.Ordinal);
            var from = valid.Min(r => r.Date!.Value).AddDays(-3);
            var to = valid.Max(r => r.Date!.Value).AddDays(3);
            var existing = await db.CashFlowOperations.AsNoTracking()
                .Where(o => o.LegalEntityId == entityId && o.DeletedAt == null && o.Status != CashFlowOperationStatus.Rejected && o.Date >= from && o.Date <= to)
                .Select(o => new { o.Date, o.Direction, o.Amount, o.Currency, o.Counterparty, o.SourceKey }).ToListAsync(ct);
            var fileKeys = new HashSet<string>(keys, StringComparer.Ordinal);
            var similar = existing.Where(x => x.SourceKey is null || !fileKeys.Contains(x.SourceKey)).ToLookup(x => (x.Direction, x.Amount, x.Currency));
            foreach (var row in valid)
            {
                if (loaded.Contains(row.SourceKey!))
                {
                    row.Status = "loaded";
                    continue;
                }

                var key = CashFlowText.CounterpartyKey(row.Counterparty);
                var twin = similar[(row.Direction, row.Amount, row.Currency)]
                    .FirstOrDefault(x => Math.Abs(x.Date.DayNumber - row.Date!.Value.DayNumber) <= 3 && SameCounterparty(key, x.Counterparty));
                if (twin is not null)
                {
                    row.Status = "duplicate";
                    row.Messages.Add($"Похожа на операцию {twin.Date:dd.MM.yyyy} на ту же сумму{(twin.Counterparty is null ? "" : $" ({twin.Counterparty})")} — возможно, уже учтена.");
                }
            }
        }

        var sha = Convert.ToHexStringLower(SHA256.HashData(bytes));
        var before = await db.CashFlowImports.AsNoTracking().AnyAsync(i => i.LegalEntityId == entityId && i.Sha256 == sha, ct);
        return new ParsedFile(sheet.Name, document.Sheets.Select(s => s.Name).ToList(), layout.HeaderRow, columns, rows, newAccounts, unknownProjects.ToList(), sha, before);
    }

    // ---------- Загрузки ----------

    public async Task<List<CashFlowImportView>> ImportsAsync(Guid userId, Guid? legalEntityId, CancellationToken ct)
    {
        var actor = await ActorAsync(userId, ct);
        var scope = Scope(actor, legalEntityId);
        return await db.CashFlowImports.AsNoTracking().Where(i => scope.Contains(i.LegalEntityId)).OrderByDescending(i => i.CreatedAt).Take(200)
            .Select(i => new CashFlowImportView(i.Id, i.LegalEntityId, i.LegalEntity!.Name, i.FileName, i.RowsTotal, i.RowsCreated, i.RowsSkipped, i.RowsFailed,
                db.CashFlowOperations.Count(o => o.ImportId == i.Id && o.DeletedAt == null && o.Status == CashFlowOperationStatus.Pending), i.StorageKey != null,
                i.CreatedBy!.FullName, i.CreatedAt))
            .ToListAsync(ct);
    }

    public async Task<(string FileName, string ContentType, Stream Content)> ImportFileAsync(Guid userId, Guid importId, CancellationToken ct)
    {
        var actor = await ActorAsync(userId, ct);
        var import = await db.CashFlowImports.AsNoTracking().FirstOrDefaultAsync(i => i.Id == importId, ct) ?? throw new FieldNotFoundException("Загрузка не найдена.");
        Require(actor, import.LegalEntityId, FinanceLegalEntityAccessLevel.View);
        if (import.StorageKey is null)
        {
            throw new FieldNotFoundException("Файла загрузки нет.");
        }

        var buffer = new MemoryStream();
        await storage.DownloadAsync(import.StorageKey, buffer, ct);
        buffer.Position = 0;
        await AuditAsync(userId, "cashflow.import.downloaded", nameof(CashFlowImport), import.Id, new { import.FileName }, ct);
        return (import.FileName, ContentType(Path.GetExtension(import.StorageKey)), buffer);
    }

    /// <summary>Подтвердить все ждущие операции загрузки (после проверки) — право подтверждения.</summary>
    public async Task<int> ConfirmImportAsync(Guid userId, Guid importId, CancellationToken ct)
    {
        var actor = await ActorAsync(userId, ct);
        var import = await db.CashFlowImports.AsNoTracking().FirstOrDefaultAsync(i => i.Id == importId, ct) ?? throw new FieldNotFoundException("Загрузка не найдена.");
        Require(actor, import.LegalEntityId, FinanceLegalEntityAccessLevel.View);
        Require(actor, import.LegalEntityId, FinanceLegalEntityAccessLevel.Approve);
        var ops = await db.CashFlowOperations.Where(o => o.ImportId == importId && o.DeletedAt == null && o.Status == CashFlowOperationStatus.Pending).ToListAsync(ct);
        foreach (var op in ops)
        {
            SetConfirmed(op, userId);
            op.Version++;
            op.UpdatedAt = Now;
            Change(op, userId, "confirmed", "status", "ждёт подтверждения", "подтверждена");
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            throw new FieldConflictException("Операции загрузки меняли одновременно — повторите.");
        }

        await AuditAsync(userId, "cashflow.import.confirmed", nameof(CashFlowImport), importId, new { ops.Count }, ct);
        return ops.Count;
    }
}
