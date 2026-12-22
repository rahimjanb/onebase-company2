using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using OneBase.Domain.FinanceAgent;

namespace OneBase.Application.FinanceAgent;

/// <summary>Текст ДДС: названия, контрагенты, суммы, даты, валюты, разделы и типы статей — без базы.</summary>
public static class CashFlowText
{
    private static readonly HashSet<string> LegalForms = new(StringComparer.Ordinal)
    {
        "ооо", "ooo", "оао", "зао", "пао", "ао", "чп", "ип", "мчж", "mchj", "mchjsi", "xk", "хк", "qk", "qmj", "aj", "аж", "ат", "yatt", "ятт",
        "llc", "ltd", "gmbh", "inc", "corp", "jsc", "plc", "сп", "ук", "tov", "тов",
    };

    /// <summary>Обрезать пробелы, схлопнуть внутренние, ограничить длину; пусто — null.</summary>
    public static string? Clean(string? value, int max)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var text = string.Join(' ', value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return text.Length <= max ? text : text[..max];
    }

    /// <summary>Для сравнения: нижний регистр, ё → е, только буквы и цифры через пробел.</summary>
    public static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "";
        }

        var sb = new StringBuilder(value.Length);
        foreach (var ch in value.ToLowerInvariant())
        {
            var c = ch switch { 'ё' => 'е', '‘' or '’' or 'ʻ' or 'ʼ' or '`' => '\'', _ => ch };
            sb.Append(char.IsLetterOrDigit(c) || c == '\'' ? c : ' ');
        }

        return string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>Контрагент для сравнения: без регистра, кавычек и правовой формы («ООО "Alpha"» = «Alpha MChJ» = «alpha»).</summary>
    public static string CounterpartyKey(string? value) =>
        string.Join(' ', Normalize(value).Replace("'", "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => !LegalForms.Contains(w)));

    /// <summary>Слова назначения для правила: нормализованные, от двух букв, без повторов.</summary>
    public static IReadOnlyList<string> Words(string? value) =>
        Normalize(value).Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => w.Length >= 2).Distinct().ToList();

    /// <summary>ИНН/СТИР: только цифры (9–14); иначе null.</summary>
    public static string? Inn(string? value)
    {
        var digits = new string((value ?? "").Where(char.IsDigit).ToArray());
        return digits.Length is >= 9 and <= 14 ? digits : null;
    }

    /// <summary>Статья (группа) и подстатья: «От покупателей: запчасти» → («От покупателей», «запчасти»).</summary>
    public static (string Group, string? Sub) SplitItem(string name)
    {
        var i = name.IndexOf(':');
        if (i <= 0 || i == name.Length - 1)
        {
            return (name.Trim(), null);
        }

        var sub = name[(i + 1)..].Trim();
        return (name[..i].Trim(), sub.Length == 0 ? null : sub);
    }

    public static CashFlowSection? ParseSection(string? text)
    {
        var t = Normalize(text);
        if (t.Length == 0)
        {
            return null;
        }

        return t switch
        {
            _ when t.StartsWith("операц") || t == "operating" => CashFlowSection.Operating,
            _ when t.StartsWith("инвест") || t == "investing" => CashFlowSection.Investing,
            _ when t.StartsWith("финанс") || t == "financing" => CashFlowSection.Financing,
            _ when t.StartsWith("техн") || t.StartsWith("перемещ") || t == "technical" => CashFlowSection.Technical,
            _ => null,
        };
    }

    public static CashFlowItemKind? ParseKind(string? text)
    {
        var t = Normalize(text);
        return t switch
        {
            _ when t.StartsWith("поступ") || t.StartsWith("приход") || t == "inflow" => CashFlowItemKind.Inflow,
            _ when t.StartsWith("плат") || t.StartsWith("расход") || t.StartsWith("выплат") || t.StartsWith("списан") || t == "outflow" => CashFlowItemKind.Outflow,
            _ when t.StartsWith("перемещ") || t == "transfer" => CashFlowItemKind.Transfer,
            _ => null,
        };
    }

    public static string SectionCode(CashFlowSection section) => section.ToString().ToLowerInvariant();

    public static string KindCode(CashFlowItemKind kind) => kind.ToString().ToLowerInvariant();

    public static string SectionTitle(CashFlowSection section) => section switch
    {
        CashFlowSection.Operating => "Операционная деятельность",
        CashFlowSection.Investing => "Инвестиционная деятельность",
        CashFlowSection.Financing => "Финансовая деятельность",
        _ => "Технические операции",
    };

    /// <summary>
    /// Сумма из файла: «1 234 567,89», «1,234,567.89», «-1234.5», «(1 234)» (минус), «1234 сум». Неразбираемое — null.
    /// </summary>
    public static decimal? ParseAmount(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var t = text.Trim();
        var negative = false;
        if (t.StartsWith('(') && t.EndsWith(')'))
        {
            negative = true;
            t = t[1..^1];
        }

        var sb = new StringBuilder();
        foreach (var ch in t)
        {
            if (char.IsDigit(ch) || ch is ',' or '.')
            {
                sb.Append(ch);
            }
            else if (ch is '-' or '−' or '–' && sb.Length == 0)
            {
                negative = !negative;
            }
            else if (ch is ' ' or ' ' or ' ' or '\'' or '+')
            {
                // разделители разрядов
            }
            else if (char.IsLetter(ch) && sb.Length > 0)
            {
                break; // «1234 сум»
            }
            else if (char.IsLetter(ch) || ch is '$' or '€' or '₽')
            {
                // валюта перед числом
            }
            else
            {
                return null;
            }
        }

        var s = sb.ToString();
        if (s.Length == 0)
        {
            return null;
        }

        // Десятичный разделитель — последний из «,» и «.», если после него не ровно три цифры при нескольких группах.
        var lastComma = s.LastIndexOf(',');
        var lastDot = s.LastIndexOf('.');
        string normalized;
        if (lastComma >= 0 && lastDot >= 0)
        {
            var decimalSep = lastComma > lastDot ? ',' : '.';
            var thousands = decimalSep == ',' ? '.' : ',';
            normalized = s.Replace(thousands.ToString(), "").Replace(decimalSep, '.');
        }
        else if (lastComma >= 0)
        {
            normalized = s.Count(c => c == ',') > 1 || (s.Length - lastComma - 1 == 3 && lastComma > 0 && s.Length > 7)
                ? s.Replace(",", "")
                : s.Replace(',', '.');
        }
        else if (lastDot >= 0 && s.Count(c => c == '.') > 1)
        {
            normalized = s.Replace(".", "");
        }
        else
        {
            normalized = s;
        }

        if (!decimal.TryParse(normalized, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value))
        {
            return null;
        }

        return negative ? -value : value;
    }

    /// <summary>Дата из файла: ГГГГ-ММ-ДД (Excel), ДД.ММ.ГГГГ, ДД/ММ/ГГГГ, число Excel (дни от 1899-12-30). Год 2000–2100.</summary>
    public static DateOnly? ParseDate(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var t = text.Trim();
        var space = t.IndexOf(' ');
        if (space > 0)
        {
            t = t[..space]; // «21.12.2026 10:15»
        }

        DateOnly date;
        if (DateOnly.TryParseExact(t, ["yyyy-MM-dd", "dd.MM.yyyy", "d.M.yyyy", "dd/MM/yyyy", "d/M/yyyy", "dd.MM.yy", "yyyy.MM.dd"], CultureInfo.InvariantCulture,
                DateTimeStyles.None, out date))
        {
            return date.Year is >= 2000 and <= 2100 ? date : null;
        }

        if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var serial) && serial is >= 36526 and <= 73051 && serial == Math.Floor(serial))
        {
            return DateOnly.FromDateTime(new DateTime(1899, 12, 30).AddDays(serial));
        }

        return null;
    }

    /// <summary>Код валюты: «UZS», «сум», «so'm» → UZS; «$», «USD», «доллар» → USD; «€», «EUR», «евро» → EUR; «RUB», «руб», «₽» → RUB.</summary>
    public static string? Currency(string? text)
    {
        var t = Normalize(text).Replace("'", "");
        if (t.Length == 0)
        {
            return text?.Trim() switch { "$" => "USD", "€" => "EUR", "₽" => "RUB", _ => null };
        }

        return t switch
        {
            "uzs" or "сум" or "сумы" or "сўм" or "som" or "sum" or "узс" => "UZS",
            "usd" or "доллар" or "долл" or "доллары" => "USD",
            "eur" or "евро" => "EUR",
            "rub" or "руб" or "рубль" or "рубли" or "rur" => "RUB",
            _ when t.Length == 3 && t.All(char.IsAsciiLetter) => t.ToUpperInvariant(),
            _ => null,
        };
    }

    /// <summary>Допуск курса из файла относительно курса 1С или плана: ±30 % (расчётный курс бухгалтера отличается от биржевого, ошибка колонки — в разы).</summary>
    public const decimal FileRateTolerance = 0.3m;

    /// <summary>
    /// Проверка валютной строки файла: курс, получившийся из файла (сумма в сумах / сумма в валюте), против известного курса. Курс около 1
    /// (±1 %) — почти наверняка сумы в колонке валютной суммы: ни у одной валюты курс к суму не близок к 1; проверяется и без известного курса.
    /// null — расхождения нет.
    /// </summary>
    public static string? FileRateWarning(decimal amount, decimal amountUzs, string currency, decimal? referenceRate)
    {
        if (currency == "UZS" || amount <= 0 || amountUzs <= 0)
        {
            return null;
        }

        var implied = amountUzs / amount;
        if (implied is >= 0.99m and <= 1.01m)
        {
            return $"Курс по файлу — около 1 сума за {currency}: похоже, в колонке суммы в валюте указаны сумы. Проверьте сумму в валюте — от неё зависит остаток счёта.";
        }

        if (referenceRate is > 0 and var rate && (implied > rate * (1 + FileRateTolerance) || implied < rate * (1 - FileRateTolerance)))
        {
            var ru = CultureInfo.GetCultureInfo("ru-RU");
            return $"Курс по файлу {implied.ToString("#,0.##", ru)} сильно отличается от курса {rate.ToString("#,0.##", ru)} за {currency} — проверьте суммы строки.";
        }

        return null;
    }

    /// <summary>Ключ строки выписки: одна и та же строка (юрлицо, счёт, дата, направление, сумма, валюта, контрагент, назначение, номер,
    /// номер в банке) и номер её повтора в файле — две одинаковые строки одного файла остаются двумя операциями.</summary>
    public static string SourceKey(Guid legalEntityId, string? account, DateOnly date, CashFlowDirection direction, decimal amount, string currency, string? counterparty,
        string? purpose, string? documentNumber, string? bankReference, int occurrence)
    {
        var raw = string.Join('\u001f', legalEntityId.ToString("N"), Normalize(account), date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), direction.ToString(),
            amount.ToString("0.00", CultureInfo.InvariantCulture), currency, CounterpartyKey(counterparty), Normalize(purpose), Normalize(documentNumber),
            Normalize(bankReference), occurrence.ToString(CultureInfo.InvariantCulture));
        return "import:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));
    }
}

// ---------- Классификатор ----------

/// <summary>Операция для определения статьи.</summary>
public sealed record CashFlowClassifyInput(Guid LegalEntityId, CashFlowDirection Direction, Guid? AccountId, string? Counterparty, string? CounterpartyInn, string? Purpose);

/// <summary>Правило для классификатора (из базы).</summary>
public sealed record CashFlowRuleCandidate(
    Guid Id,
    Guid? LegalEntityId,
    CashFlowDirection? Direction,
    Guid? AccountId,
    string? CounterpartyInn,
    string? Counterparty,
    string? PurposeWords,
    Guid ItemId,
    string ItemName,
    CashFlowItemKind ItemKind,
    Guid? ProjectId,
    int Priority);

/// <summary>История контрагента: сколько подтверждённых людьми операций (вручную или из файла) этой статьи.</summary>
public sealed record CashFlowHistoryStat(Guid ItemId, string ItemName, CashFlowItemKind ItemKind, int Count);

/// <summary>
/// Итог: статья (разнесено — уверенность не ниже порога автоматического разнесения и источник — правило), предложенная статья (ждёт
/// человека), проект, кто определил, правило, уверенность и обоснование.
/// </summary>
public sealed record CashFlowClassifyResult(Guid? ItemId, Guid? SuggestedItemId, Guid? ProjectId, CashFlowClassifiedBy By, Guid? RuleId, int Confidence, string Note);

/// <summary>
/// Определение статьи без AI. Порядок: подтверждённое правило → история контрагента. Уверенность:
/// правило с контрагентом (ИНН или название) и словами назначения — 99; только с контрагентом — 97, но 85, если у контрагента по истории
/// несколько статей (разные виды операций одним правилом не разносятся автоматически); только по словам назначения — 90. Правила одного
/// приоритета и точности с разными статьями — конфликт: не разносится. История (без правила) — только предложение: одна статья у контрагента
/// в 3+ операциях — 85, в 2 — 80, в одной — 70; несколько статей — без предложения. Автоматически разносит только правило.
/// </summary>
public static class CashFlowClassifier
{
    /// <summary>Статья подходит направлению: поступления — для поступлений, платежи — для списаний, перемещения — для обоих.</summary>
    public static bool Fits(CashFlowItemKind kind, CashFlowDirection direction) =>
        kind == CashFlowItemKind.Transfer || (kind == CashFlowItemKind.Inflow) == (direction == CashFlowDirection.In);

    public static bool Matches(CashFlowRuleCandidate rule, CashFlowClassifyInput op)
    {
        if (rule.LegalEntityId is { } entity && entity != op.LegalEntityId)
        {
            return false;
        }

        if (rule.Direction is { } direction && direction != op.Direction)
        {
            return false;
        }

        if (!Fits(rule.ItemKind, op.Direction))
        {
            return false;
        }

        if (rule.AccountId is { } account && account != op.AccountId)
        {
            return false;
        }

        if (rule.CounterpartyInn is { Length: > 0 } inn && CashFlowText.Inn(op.CounterpartyInn) != inn)
        {
            return false;
        }

        if (rule.Counterparty is { Length: > 0 } name)
        {
            var want = CashFlowText.CounterpartyKey(name);
            var have = CashFlowText.CounterpartyKey(op.Counterparty);
            if (want.Length == 0 || !have.Contains(want, StringComparison.Ordinal))
            {
                return false;
            }
        }

        if (rule.PurposeWords is { Length: > 0 } words)
        {
            var purpose = CashFlowText.Normalize(op.Purpose);
            if (CashFlowText.Words(words).Any(w => !purpose.Contains(w, StringComparison.Ordinal)))
            {
                return false;
            }
        }

        return true;
    }

    private static bool HasCounterparty(CashFlowRuleCandidate r) => r.CounterpartyInn is { Length: > 0 } || r.Counterparty is { Length: > 0 };

    private static bool HasWords(CashFlowRuleCandidate r) => r.PurposeWords is { Length: > 0 };

    /// <summary>Точность правила: ИНН — 4, название — 3, слова — 2, счёт — 1, направление — 1 (суммой).</summary>
    public static int Specificity(CashFlowRuleCandidate r) =>
        (r.CounterpartyInn is { Length: > 0 } ? 4 : 0) + (r.Counterparty is { Length: > 0 } ? 3 : 0) + (HasWords(r) ? 2 : 0) + (r.AccountId is null ? 0 : 1)
        + (r.Direction is null ? 0 : 1);

    public static int RuleConfidence(CashFlowRuleCandidate r, int counterpartyItems) => (HasCounterparty(r), HasWords(r)) switch
    {
        (true, true) => 99,
        (true, false) => counterpartyItems > 1 ? 85 : 97,
        _ => 90,
    };

    public static CashFlowClassifyResult Classify(CashFlowClassifyInput op, IEnumerable<CashFlowRuleCandidate> rules, IReadOnlyList<CashFlowHistoryStat> history,
        int autoThreshold, int reviewThreshold)
    {
        var fitting = history.Where(h => Fits(h.ItemKind, op.Direction)).ToList();
        var matched = rules.Where(r => Matches(r, op)).OrderByDescending(r => r.Priority).ThenByDescending(Specificity).ToList();
        if (matched.Count > 0)
        {
            var top = matched[0];
            var rivals = matched.Where(r => r.Priority == top.Priority && Specificity(r) == Specificity(top) && r.ItemId != top.ItemId).ToList();
            if (rivals.Count > 0)
            {
                var names = string.Join(", ", new[] { top.ItemName }.Concat(rivals.Select(r => r.ItemName)).Distinct());
                return new CashFlowClassifyResult(null, null, null, CashFlowClassifiedBy.None, null, 0, $"Правила противоречат друг другу: {names}. Нужна ручная проверка.");
            }

            var confidence = RuleConfidence(top, fitting.Count);
            var note = $"Правило: {Describe(top)} → «{top.ItemName}»."
                       + (HasCounterparty(top) && !HasWords(top) && fitting.Count > 1 ? $" У контрагента {fitting.Count} статьи по истории — проверьте." : "");
            if (confidence >= autoThreshold)
            {
                return new CashFlowClassifyResult(top.ItemId, null, top.ProjectId, CashFlowClassifiedBy.Rule, top.Id, confidence, note);
            }

            return confidence >= reviewThreshold
                ? new CashFlowClassifyResult(null, top.ItemId, top.ProjectId, CashFlowClassifiedBy.Rule, top.Id, confidence, note)
                : new CashFlowClassifyResult(null, null, null, CashFlowClassifiedBy.None, top.Id, confidence, note + " Уверенность ниже порога — ручная проверка.");
        }

        if (fitting.Count == 1)
        {
            var h = fitting[0];
            var confidence = h.Count >= 3 ? 85 : h.Count == 2 ? 80 : 70;
            var note = $"История контрагента: {h.Count} {Plural(h.Count)} со статьёй «{h.ItemName}».";
            // История только предлагает: автоматически разносят правила.
            return confidence >= reviewThreshold
                ? new CashFlowClassifyResult(null, h.ItemId, null, CashFlowClassifiedBy.History, null, Math.Min(confidence, autoThreshold - 1), note)
                : new CashFlowClassifyResult(null, null, null, CashFlowClassifiedBy.None, null, confidence, note + " Мало истории — ручная проверка.");
        }

        if (fitting.Count > 1)
        {
            var names = string.Join(", ", fitting.OrderByDescending(h => h.Count).Select(h => $"«{h.ItemName}» ({h.Count})"));
            return new CashFlowClassifyResult(null, null, null, CashFlowClassifiedBy.None, null, 0,
                $"У контрагента несколько статей: {names}. Автоматически не разносится — нужна ручная проверка или правило со словами назначения.");
        }

        return new CashFlowClassifyResult(null, null, null, CashFlowClassifiedBy.None, null, 0, "Нет правила и истории — ручная проверка.");
    }

    public static string Describe(CashFlowRuleCandidate r)
    {
        var parts = new List<string>();
        if (r.CounterpartyInn is { Length: > 0 } inn)
        {
            parts.Add($"ИНН {inn}");
        }

        if (r.Counterparty is { Length: > 0 } name)
        {
            parts.Add($"контрагент «{name}»");
        }

        if (r.PurposeWords is { Length: > 0 } words)
        {
            parts.Add($"назначение содержит «{words}»");
        }

        if (r.Direction is { } d)
        {
            parts.Add(d == CashFlowDirection.In ? "поступление" : "списание");
        }

        return parts.Count == 0 ? "без условий" : string.Join(", ", parts);
    }

    private static string Plural(int n) => (n % 10, n % 100) switch
    {
        (1, not 11) => "операция",
        ( >= 2 and <= 4, not (>= 12 and <= 14)) => "операции",
        _ => "операций",
    };
}

// ---------- Колонки файла ----------

/// <summary>Колонка выписки или реестра операций.</summary>
public enum CashFlowColumn
{
    Date,
    Type,
    Item,
    Section,
    Counterparty,
    Inn,
    Project,
    Currency,
    Amount,
    AmountUzs,
    Income,
    Expense,
    Account,
    Purpose,
    DocumentNumber,
    BankReference,
}

/// <summary>Найденная шапка: номер строки (с 0) и колонки (номер с 0) — по названиям заголовков.</summary>
public sealed record CashFlowLayout(int HeaderRow, IReadOnlyDictionary<CashFlowColumn, int> Columns)
{
    public int? this[CashFlowColumn column] => Columns.TryGetValue(column, out var i) ? i : null;

    public bool CanRead => Columns.ContainsKey(CashFlowColumn.Date)
                           && (Columns.ContainsKey(CashFlowColumn.Amount) || Columns.ContainsKey(CashFlowColumn.Income) || Columns.ContainsKey(CashFlowColumn.Expense)
                               || Columns.ContainsKey(CashFlowColumn.AmountUzs));
}

/// <summary>Шапка выписки или реестра: заголовки узнаются по названиям (рус., узб., англ.), порядок колонок любой.</summary>
public static class CashFlowLayouts
{
    private static readonly (CashFlowColumn Column, string[] Names)[] Synonyms =
    [
        (CashFlowColumn.Date, ["дата", "дата операции", "дата платежа", "дата проводки", "дата документа", "sana", "date"]),
        (CashFlowColumn.Type, ["тип операции", "тип", "вид операции", "приход расход", "operation type", "type"]),
        (CashFlowColumn.Item, ["статья", "статья ддс", "статья движения денежных средств", "cash flow item", "item"]),
        (CashFlowColumn.Section, ["раздел", "вид деятельности", "раздел ддс", "section"]),
        (CashFlowColumn.Counterparty, ["контрагент", "наименование контрагента", "плательщик получатель", "получатель плательщик", "плательщик", "получатель",
            "корреспондент", "kontragent", "counterparty"]),
        (CashFlowColumn.Inn, ["инн", "инн контрагента", "стир", "stir", "inn", "tin"]),
        (CashFlowColumn.Project, ["проект", "проект направление", "направление", "project"]),
        (CashFlowColumn.Currency, ["валюта", "валюта счета", "valyuta", "currency"]),
        (CashFlowColumn.Amount, ["сумма", "сумма в валюте счета", "сумма в валюте", "сумма операции", "summa", "amount"]),
        (CashFlowColumn.AmountUzs, ["сумма сум", "сумма в сумах", "сумма uzs", "сумма в узс", "сумма в национальной валюте", "amount uzs"]),
        // Выписка банка по счёту клиента: «Кредит» — зачисление, «Дебет» — списание (направления видны в предпросмотре до загрузки).
        (CashFlowColumn.Income, ["приход", "поступление", "поступления", "зачислено", "кредит", "кредит оборот", "обороты по кредиту", "income", "credit"]),
        (CashFlowColumn.Expense, ["расход", "списание", "списано", "выплата", "дебет", "дебет оборот", "обороты по дебету", "expense", "debit"]),
        (CashFlowColumn.Account, ["счет", "расчетный счет", "банковский счет", "счет организации", "hisob", "account"]),
        (CashFlowColumn.Purpose, ["назначение платежа", "назначение", "назначение платежа комментарий", "комментарий", "описание", "tolov maqsadi", "purpose", "description"]),
        (CashFlowColumn.DocumentNumber, ["номер документа", "документ", "номер", "номер платежного поручения", "document number"]),
        (CashFlowColumn.BankReference, ["id операции", "идентификатор операции", "референс", "id транзакции", "номер операции в банке", "transaction id", "reference"]),
    ];

    public static CashFlowColumn? Recognize(string header)
    {
        var h = CashFlowText.Normalize(header);
        if (h.Length == 0)
        {
            return null;
        }

        foreach (var (column, names) in Synonyms)
        {
            if (names.Contains(h))
            {
                return column;
            }
        }

        return null;
    }

    /// <summary>Шапка — строка среди первых 25 с наибольшим числом узнанных заголовков (не меньше трёх и с датой и суммой).</summary>
    public static CashFlowLayout? Detect(IReadOnlyList<IReadOnlyList<string>> rows)
    {
        CashFlowLayout? best = null;
        for (var r = 0; r < Math.Min(rows.Count, 25); r++)
        {
            var columns = new Dictionary<CashFlowColumn, int>();
            for (var c = 0; c < rows[r].Count; c++)
            {
                if (Recognize(rows[r][c]) is { } column && !columns.ContainsKey(column))
                {
                    columns[column] = c;
                }
            }

            var layout = new CashFlowLayout(r, columns);
            if (columns.Count >= 3 && layout.CanRead && (best is null || columns.Count > best.Columns.Count))
            {
                best = layout;
            }
        }

        return best;
    }

    /// <summary>Шапка справочника статей: «Статья», «Раздел», «Тип» (и «Когда использовать»).</summary>
    public static (int HeaderRow, int Name, int Section, int Kind, int? Hint)? DetectItems(IReadOnlyList<IReadOnlyList<string>> rows)
    {
        for (var r = 0; r < Math.Min(rows.Count, 25); r++)
        {
            int? name = null, section = null, kind = null, hint = null;
            for (var c = 0; c < rows[r].Count; c++)
            {
                var h = CashFlowText.Normalize(rows[r][c]);
                if (h is "статья" or "статья ддс" or "название")
                {
                    name ??= c;
                }
                else if (h is "раздел" or "вид деятельности" or "раздел ддс")
                {
                    section ??= c;
                }
                else if (h is "тип" or "тип статьи" or "тип операции")
                {
                    kind ??= c;
                }
                else if (h.StartsWith("когда использовать") || h is "подсказка" or "описание" or "комментарий")
                {
                    hint ??= c;
                }
            }

            if (name is { } n && section is { } s && kind is { } k)
            {
                return (r, n, s, k, hint);
            }
        }

        return null;
    }
}
