namespace OneBase.Application.Sales;

public enum SaleDateField
{
    /// <summary>Дата создания заказа (created_date) — день ввода, для отчёта не годится (заказы вводят задним числом).</summary>
    Created,

    /// <summary>Плановая дата доставки (date_delivery) — назначается и на воскресенье, когда приёмок нет.</summary>
    Delivery,

    /// <summary>Приёмка магазином (accepted_time) — дата реализации; так же считает супер-отчёт Linko.</summary>
    Accepted,
}

/// <summary>Настройки аналитики продаж (секция "Sales" в appsettings).</summary>
public sealed class SalesOptions
{
    public const string Section = "Sales";

    /// <summary>
    /// Статусы заказов, которые считаются продажей во всех расчётах «Продаж»: вторичка, история и АКБ по месяцам, скорость
    /// остатка, аутсток. Доставлен (delivered) и отдан (given): у «отдан» в Linko есть приёмка — товар принят, статус не переставлен;
    /// у отменённых и недоставленных приёмки нет. Так считает «Полевой контроль» (статус не фильтруется с 01.10.2026).
    /// </summary>
    public string[] SoldStatuses { get; set; } = ["delivered", "given"];

    /// <summary>
    /// Статусы «в пути» — «отдан» (given, у курьера): в идущем месяце в факт не входят, а показываются в «Качестве данных» («у курьера,
    /// войдут после доставки»), в закрытом — продажа (к закрытию их почти не остаётся: 7–28 заказов в месяц). Как «Полевой контроль»: его
    /// колонка «У курьера, кг» и факт идущего месяца только по «доставлен» (сверено 05.12.2026: разница по филиалам — ровно «отдан»). Пусто —
    /// «отдан» всегда в факте, как было до 05.12.2026.
    /// </summary>
    public string[] InTransitStatuses { get; set; } = ["given"];

    /// <summary>
    /// Статусы заказов «Первичка → Экспорт»: только доставленные — так экспорт сверен с «Полевым контролем» до килограмма
    /// (у «Завода» в сентябре 2026 ещё 27 отданных заказов на 12,9 т, в экспорт по странам они не входят).
    /// </summary>
    public string[] ExportSoldStatuses { get; set; } = ["delivered"];

    /// <summary>
    /// Статусы «доставленных» заказов Sales Base (/api/field, sales.example.com): только доставленные — поведение Sales Base
    /// от правил вторички не зависит и не меняется.
    /// </summary>
    public string[] FieldSoldStatuses { get; set; } = ["delivered"];

    /// <summary>Статусы возвратов, которые вычитаются из продаж.</summary>
    public string[] ReturnStatuses { get; set; } = ["delivered"];

    public SaleDateField DateField { get; set; } = SaleDateField.Accepted;

    /// <summary>
    /// Сегодняшний день в отчётах вторички и первички: true — отчётный день сегодня (данные на время последней синхронизации, прогноз
    /// и темп считают сегодня отработанным днём); false — вчера, последний полный день (как «Полевой контроль»).
    /// </summary>
    public bool IncludeToday { get; set; } = true;

    /// <summary>
    /// Филиалы заказов, которые не входят во вторичку. «Завод» — экспорт и крупный опт (Казахстан, Монголия,
    /// Киргизия…), не регион: в республике он завысил бы факт на треть. Показывается отдельным блоком.
    /// Сравнение по названию филиала, без учёта регистра.
    /// </summary>
    public string[] ExcludedBranches { get; set; } = ["Завод"];

    /// <summary>
    /// Филиалы заказов, которых во вторичке нет совсем: ни региона, ни блока «Экспорт и опт», ни месяцев, отчётного дня, АКБ по месяцам,
    /// визитов, «Проблемных агентов», остатка и аутстока. «К К Мерч» — сетевые магазины (заказы оформляет админ), в «Полевом контроле»
    /// это не регион. На первичку не влияет. Сравнение по названию филиала, без учёта регистра.
    /// </summary>
    public string[] IgnoredBranches { get; set; } = ["К К Мерч"];

    /// <summary>
    /// Старые филиалы Linko: «Жиззах (эски)», «Андижон (эски) 2» — это прежние Жиззах и Андижон до переноса точек
    /// в новый филиал. Филиал, чьё название без этого окончания (регулярное выражение) совпадает с названием региона,
    /// считается в этом регионе — так же сводит «Полевой контроль». Пусто — не объединять.
    /// </summary>
    public string OldBranchSuffix { get; set; } = @"\s*\(эски\)\s*\d*$";

    /// <summary>
    /// Категории отчёта: название → типы товаров Linko (product.type), через запятую. Помадка — пять фасовок
    /// одной категорией (в планах — «Могуль»); «Снек» (Twizos) в отчёте называется «Придзел»; «Импорт» — пять типов «Импорт …»
    /// (конфеты, кофе, мармелад, сироп, шоколад): у него есть план первички. Cripzel (снеки на развес, продаются с 18.11.2026) — свой тип
    /// Linko «Снек кг» (53) внутри «Снек»: отдельная категория (24.11.2026), иначе подтип ушёл бы в «Придзел» к Twizos; в конце списка, чтобы
    /// номера прежних категорий (−1…−9, ссылки на их страницы) не сдвинулись. Типы, которых здесь нет (бонус, оборудование),
    /// в категории не входят и показываются в диагностике с весом и суммой.
    /// </summary>
    public Dictionary<string, string> Categories { get; set; } = new()
    {
        ["Бамбук"] = "4",
        ["Кекс"] = "10",
        ["Трубочки"] = "9",
        ["Печенье"] = "6",
        ["Шоколад"] = "5",
        ["Песочный"] = "7",
        ["Придзел"] = "22",
        ["Помадка"] = "8,17,18,19,20,21",
        ["Импорт"] = "11,12,13,14,15",
        ["Cripzel"] = "53",
    };

    /// <summary>
    /// ТОП-товары — коды товаров Linko (product.code), без учёта регистра; в appsettings — 59 кодов списка ТОП «Полевого контроля».
    /// Читаются через <see cref="TopProductSet"/>: метка «ТОП» в ассортименте и фильтр ТОП в «Продажах по SKU» (пусто — меток нет).
    /// В аутстоке пусто — ТОП считаются все товары категорий отчёта (<see cref="Categories"/>), а типы вне отчёта — «кроме ТОПа».
    /// </summary>
    public string[] TopProducts { get; set; } = [];

    /// <summary>
    /// Дилеры программы «2% кешбэк за оплату в срок» — имена, как в таблицах взаиморасчётов («Дилер Хоразм»; сравнение без регистра и лишних
    /// пробелов). Кешбэк в акте сверки начисляется только им, как в «Полевом контроле» (список bonus2 таблицы DSO: 16 дилеров на 05.12.2026);
    /// остальным (дилеры «без срока», сети, прямые клиенты) — нет. Пусто — всем контрагентам, как было до 05.12.2026.
    /// </summary>
    public string[] CashbackDealers { get; set; } = [];

    /// <summary>
    /// Выведенные из ассортимента SKU — коды товаров Linko (список «Полевого контроля», 57 кодов на 21.11.2026). Читаются через
    /// <see cref="RetiredProductSet"/>: не считаются в каталоге ассортимента и не попадают в «Рек. остаток» и автозаказ. Пусто — выведенных нет.
    /// </summary>
    public string[] RetiredProducts { get; set; } = [];

    /// <summary>
    /// Категория отчёта → слова в названии весового показателя плана Linko («Сентябрь Бамбук Бухоро»,
    /// «Сентябрь Могуль + Шоколад …»). «Могуль» — так в планах называется помадка. Показатель без этих слов — план
    /// без разбивки по категориям.
    /// </summary>
    public Dictionary<string, string[]> PlanIndicatorCategories { get; set; } = new()
    {
        ["Бамбук"] = ["бамбук"],
        ["Кекс"] = ["кекс"],
        ["Трубочки"] = ["трубоч"],
        ["Печенье"] = ["печен", "фрулли", "frulli"], // «Ноябрь Фрулли Термез 700» — печенье FRULLI (065–068, 254–256, 342–344)
        ["Шоколад"] = ["шоколад"],
        ["Песочный"] = ["песоч"],
        ["Придзел"] = ["придзел", "twizos", "снек"],
        ["Помадка"] = ["помадк", "могул"],
        ["Импорт"] = ["импорт"],
        ["Cripzel"] = ["cripzel", "крипзел"],
    };

    /// <summary>
    /// Категории отчёта, которых нет в «АКБ по месяцам» (DOC-filters §1: «Песочный» скрыт — 2–155 точек, в общей картине он только занимал
    /// строку). В карточках категорий и в плане они остаются. Названия категорий отчёта (<see cref="Categories"/>), без учёта регистра.
    /// </summary>
    public string[] AkbChartHiddenCategories { get; set; } = ["Песочный"];

    /// <summary>Категории отчёта, к которым относится показатель плана Linko.</summary>
    public IReadOnlyList<string> PlanCategoriesOf(string? indicatorName)
    {
        // В порядке упоминания в названии: «Могуль + Шоколад» → Помадка, Шоколад.
        var text = (indicatorName ?? string.Empty).ToLowerInvariant();
        return PlanIndicatorCategories
            .Select(c => (c.Key, At: c.Value.Select(w => text.IndexOf(w.ToLowerInvariant(), StringComparison.Ordinal)).Where(i => i >= 0).DefaultIfEmpty(-1).Min()))
            .Where(c => c.At >= 0)
            .OrderBy(c => c.At)
            .Select(c => c.Key)
            .ToList();
    }

    /// <summary>
    /// Вакансия в Linko — незакрытая позиция, а не агент: в имени есть «вакан» («вакант», «Вакан (Термиз туман)») или ID равен нулю.
    /// Вакансии не входят в рейтинг «Проблемных агентов», в медианы региона и в численность ТП.
    /// </summary>
    public string[] VacancyMarkers { get; set; } = ["вакан"];

    public bool IsVacancy(long id, string? name) => IsVacancy(id, name, VacancyMarkers);

    /// <summary>Вакансия для Sales Base (кандидаты из Linko): прежнее слово «вакант» — поведение Sales Base не меняется.</summary>
    public string[] FieldVacancyMarkers { get; set; } = ["вакант"];

    public bool IsFieldVacancy(long id, string? name) => IsVacancy(id, name, FieldVacancyMarkers);

    private static bool IsVacancy(long id, string? name, string[] markers) =>
        id == 0 || (name is { } n && markers.Any(m => n.Contains(m, StringComparison.OrdinalIgnoreCase)));

    /// <summary>Тип товара → название категории отчёта.</summary>
    public IReadOnlyDictionary<long, string> CategoryByType() =>
        Categories
            .SelectMany(c => c.Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(t => long.TryParse(t, out var id) ? (Id: id, Name: c.Key) : (Id: -1, Name: c.Key)))
            .Where(x => x.Id >= 0)
            .GroupBy(x => x.Id)
            .ToDictionary(g => g.Key, g => g.First().Name);

    /// <summary>
    /// Склады завода. Перемещение со склада завода на склад региона — отгрузка дилеру (первичка);
    /// остаток завода в остаток страны не входит — он ещё не отгружен дилерам.
    /// </summary>
    public string[] FactoryStocks { get; set; } = ["Завод"];

    /// <summary>
    /// Склады экспорта: перемещение с завода туда — экспорт, а не отгрузка дилеру; в первичку не входит, показывается отдельно.
    /// </summary>
    public string[] ExportStocks { get; set; } = ["Экспорт"];

    public bool IsExportStock(string? stockName) =>
        stockName is { } name && ExportStocks.Any(s => string.Equals(s.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// ДМП (дополнительное место продаж — стеллажи в магазинах): типы товаров Linko с оборудованием, по названию без учёта регистра, вместе
    /// с подтипами. Путь стеллажа: перемещение с завода на склад дилера → заказ магазина со строкой стеллажа. Пусто — раздела нет.
    /// </summary>
    public string[] DmpProductTypes { get; set; } = ["Оборудование"];

    /// <summary>
    /// Стеллаж ДМП — товар из <see cref="DmpProductTypes"/>, в названии которого есть одно из этих слов (без учёта регистра): в «Оборудовании»
    /// лежат и плакаты, ценники, шелфтолкеры, каталоги — они не стеллажи (как «Полевой контроль»: стеллаж один — «Стеллаж TWIZOS одинарный»).
    /// Пусто — весь тип, как было до 05.12.2026.
    /// </summary>
    public string[] DmpProductNames { get; set; } = ["стеллаж"];

    /// <summary>«ДМП на маршруте»: заказы этих статусов — не заказ дня (отменённые); остальные — по дате создания, даже если ещё не доставлены.</summary>
    public string[] DmpRouteSkippedStatuses { get; set; } = ["cancelled"];

    /// <summary>Категория отчёта, под которую стоит стеллаж (Twizos — «Придзел»): её вес магазина показывается рядом со всем весом.</summary>
    public string? DmpFocusCategory { get; set; } = "Придзел";

    /// <summary>Статусы заказа магазина со стеллажом: «доставлен» — стеллаж установлен.</summary>
    public string[] DmpInstalledStatuses { get; set; } = ["delivered"];

    /// <summary>Статусы заказа магазина со стеллажом: «отдан» — стеллаж выдан, доставка не подтверждена.</summary>
    public string[] DmpIssuedStatuses { get; set; } = ["given"];

    /// <summary>
    /// Типы торговых точек Linko, заказы которых с филиала «Завод» — экспорт («Первичка → Экспорт»).
    /// Тип EXPORT стоит и у части магазинов других филиалов — их заказы в экспорт не входят.
    /// </summary>
    public string[] ExportMarketTypes { get; set; } = ["EXPORT"];

    public bool IsExportMarketType(string? type) =>
        type is { } name && ExportMarketTypes.Any(t => string.Equals(t.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Страна экспорта — по словам в названии или адресе торговой точки (отдельного поля страны в Linko нет):
    /// страна → слова (без учёта регистра). Точка без совпадений показывается своим названием.
    /// </summary>
    public Dictionary<string, string[]> ExportCountries { get; set; } = new()
    {
        ["Таджикистан"] = ["tojikiston", "tajikistan", "таджикистан", "тожикистон", "dushanbe", "душанбе", "hujand", "khujand", "худжанд"],
        ["Киргизия"] = ["kyrgyz", "киргиз", "кыргыз", "bishkek", "бишкек"],
        ["Казахстан"] = ["kazakh", "казахстан", "qazaq", "aktobe", "актобе", "almaty", "алматы"],
        ["Азербайджан"] = ["azerbaijan", "азербайджан", "baku", "баку"],
        ["Армения"] = ["armenia", "армения", "yerevan", "ереван"],
        ["Монголия"] = ["mongolia", "монголия", "ulaanbaatar", "улан-батор"],
        ["Афганистан"] = ["afghanistan", "афганистан"],
        ["Ирак"] = ["iraq", "ирак"],
        ["Латвия"] = ["latvia", "латвия"],
        // Россия — по точкам, как в «Полевом контроле»: «Дагестан ФАЙДА» (Россия, СКФО) и «ООО ВЛАДКОН» (в Linko — Москва, у эталона — Уфа);
        // другие российские точки — «Россия». Порядок важен: первое совпадение.
        ["Россия (Дагестан)"] = ["dagestan", "дагестан", "ставропол", "скфо"],
        ["Россия (Уфа)"] = ["владкон", "vladkon"],
        ["Россия"] = ["russia", "россия"],
        ["Туркменистан"] = ["turkmen", "туркмен"],
        ["Грузия"] = ["georgia", "грузия"],
        ["Палестина"] = ["palestine", "палестин"],
    };

    /// <summary>Страна экспортной точки по названию и адресу; null — слова не найдены.</summary>
    public string? ExportCountryOf(string name, string? address)
    {
        var text = $"{name} {address}".ToLowerInvariant();
        return ExportCountries.FirstOrDefault(c => c.Value.Any(w => text.Contains(w.ToLowerInvariant()))).Key;
    }

    /// <summary>Статусы перемещений, которые считаются отгрузкой: отдано (given) или уже принято (accepted).</summary>
    public string[] ShippedTransferStatuses { get; set; } = ["given", "accepted"];

    /// <summary>
    /// Статусы заказов, которые держат бронь склада заказа. По умолчанию — ни один (решение 20.11.2026: бронь — только подтверждённые
    /// перемещения): у заказов Linko статуса «подтверждён» нет, а «не доставлен» (not_delivered) — это и экспортные заказы завода, и висящие
    /// с лета заказы — бронью они не считаются.
    /// </summary>
    public string[] ReservedOrderStatuses { get; set; } = [];

    /// <summary>
    /// Бронь склада-отправителя — только подтверждённые перемещения (approved — «подтверждён»: одобрено, товар со склада ещё не ушёл). Отданные
    /// (given — «в пути») бронью не считаются: Linko уже списал их с остатка отправителя (20.11.2026 у 25 товаров завода «в пути» было больше
    /// всего остатка), и вычитать их ещё раз нельзя.
    /// </summary>
    public string[] ReservedTransferStatuses { get; set; } = ["approved"];

    /// <summary>
    /// Филиалы, заказы которых — тоже первичка: контрагенты завода помимо складов дилеров. «Завод» — базары, сети, фирменный магазин (точки
    /// не экспортного типа, <see cref="ExportMarketTypes"/>; экспорт — «Первичка → Экспорт»), «К К Мерч» — сетевые магазины. Без учёта регистра.
    /// Во вторичку эти заказы по-прежнему не входят (<see cref="ExcludedBranches"/>, <see cref="IgnoredBranches"/>).
    /// </summary>
    public string[] PrimaryOrderBranches { get; set; } = ["Завод", "К К Мерч"];

    /// <summary>
    /// Статусы заказов первички (<see cref="PrimaryOrderBranches"/>): доставлен и отдан — у этих точек «отдан» и есть отгрузка; «не доставлен» —
    /// заказ в пути (таблица первички записывает его в день создания: «Хавас» и «Ассорти» 13.10.2026, магазины Makro в июне). Отменённые не входят.
    /// </summary>
    public string[] PrimaryOrderStatuses { get; set; } = ["delivered", "given", "not_delivered"];

    /// <summary>
    /// Точки, заказы которых в первичку не входят, — название (без учёта регистра) или id точки Linko: «Дегустатсия + Акция» (id 27896,
    /// филиал «Завод») — дегустации и акции, не продажа контрагенту.
    /// </summary>
    public string[] PrimaryExcludedMarkets { get; set; } = ["Дегустатсия + Акция"];

    public bool IsPrimaryOrderBranch(string? branchName) => IsBranchIn(PrimaryOrderBranches, branchName);

    /// <summary>
    /// Каналы вторички — точки завода, которые в закрытом месяце считаются отдельными регионами (как в «Полевом контроле»: «Урикзор» —
    /// базар, «Сети» — ключевые клиенты): заказы этих точек Linko из филиалов <see cref="PrimaryOrderBranches"/> («Завод», «К К Мерч») в
    /// проданных статусах (<see cref="SoldStatuses"/>: доставлен и отдан), по дате реализации, по строкам. В идущем месяце не учитываются —
    /// подключаются, когда месяц закрыт. В АКБ и ТТ артикула не входят (у канала нет полевой базы ТТ). Регион канала — виртуальный филиал
    /// с отрицательным id (−1, −2 … по порядку списка); направление — по названию: канал из «Настроек продаж» или новое с этим названием.
    /// </summary>
    public List<SalesChannelRegion> ChannelRegions { get; set; } = [];

    private Dictionary<long, (long BranchId, string Name, DateOnly? Since)>? _channelMarkets;

    /// <summary>Регион-канал точки (виртуальный филиал, название и первый месяц) или null — точка не канал.</summary>
    public (long BranchId, string Name, DateOnly? Since)? ChannelOf(long? marketId)
    {
        var map = _channelMarkets ??= ChannelRegions
            .SelectMany((c, i) => c.Markets.Select(m => (Market: m, BranchId: ChannelBranchId(i), c.Name, Since: c.SinceMonth())))
            .GroupBy(x => x.Market)
            .ToDictionary(g => g.Key, g => (g.First().BranchId, g.First().Name.Trim(), g.First().Since));
        return marketId is { } id && map.TryGetValue(id, out var channel) ? channel : null;
    }

    /// <summary>Виртуальный филиал канала с номером index в <see cref="ChannelRegions"/>: −1, −2 …</summary>
    public static long ChannelBranchId(int index) => -(index + 1);

    /// <summary>Строка канала: виртуальный филиал (отрицательный id), не филиал Linko.</summary>
    public static bool IsChannelBranch(long? branchId) => branchId < 0;

    public bool IsPrimaryExcludedMarket(long id, string? name) =>
        PrimaryExcludedMarkets.Any(m => m.Trim() == id.ToString(System.Globalization.CultureInfo.InvariantCulture)
                                        || (name is { } n && string.Equals(m.Trim(), n.Trim(), StringComparison.OrdinalIgnoreCase)));

    /// <summary>
    /// Склад Linko → регион, в котором он считается: «Коканд бозор» — склад дилера Коканда, «Андижон эски 2», «Андижон эски склад»,
    /// «Жиззах (эски)» — прежние склады Андижона и Жиззаха. Склад без записи — регион со своим названием. Без учёта регистра:
    /// словарь с OrdinalIgnoreCase (привязка настроек его сохраняет), поэтому запись из настроек с тем же складом в другом регистре
    /// заменяет запись из кода, а не добавляется второй. Первичка сводит по нему строки дилеров (<see cref="StockRegionName"/>);
    /// остаток и аутсток — пока по названию склада.
    /// </summary>
    public Dictionary<string, string> StockRegionAliases { get; set; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Коканд бозор"] = "Коканд",
        ["Андижон эски 2"] = "Андижон",
        ["Андижон эски склад"] = "Андижон",
        ["Жиззах (эски)"] = "Жиззах",
    };

    /// <summary>
    /// Регион склада: название из <see cref="StockRegionAliases"/>, иначе название самого склада (без пробелов по краям). Ключ ищется
    /// по словарю без учёта регистра; ключи с пробелами по краям (так бывает в настройках) — перебором.
    /// </summary>
    public string StockRegionName(string stockName)
    {
        var name = stockName.Trim();
        var alias = StockRegionAliases.TryGetValue(name, out var exact)
            ? exact
            : StockRegionAliases.FirstOrDefault(a => string.Equals(a.Key.Trim(), name, StringComparison.OrdinalIgnoreCase)).Value;
        return string.IsNullOrWhiteSpace(alias) ? name : alias.Trim();
    }

    /// <summary>
    /// Первичка: склад прежнего дилера → его старый филиал (регион справочника), главнее <see cref="StockRegionAliases"/>. Как в таблице
    /// первички (ГП): у каждого дилера своя строка и свой план — «Андижон эски склад» (Юнусхон, до 01.2026) — «Андижон (эски) 1»,
    /// «Андижон эски 2» (02–07.2026) — «Андижон (эски) 2», «Жиззах (эски)» (до 07.2026) — «Жиззах (эски)». Вторичка,
    /// остаток и аутсток по-прежнему сводят старые филиалы к текущему региону. Без учёта регистра.
    /// </summary>
    public Dictionary<string, string> PrimaryStockRegions { get; set; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Андижон эски склад"] = "Андижон (эски) 1",
        ["Андижон эски 2"] = "Андижон (эски) 2",
        ["Жиззах (эски)"] = "Жиззах (эски)",
    };

    /// <summary>Регион склада в первичке: <see cref="PrimaryStockRegions"/>, иначе <see cref="StockRegionName"/>.</summary>
    public string PrimaryStockRegion(string stockName)
    {
        var name = stockName.Trim();
        var region = PrimaryStockRegions.TryGetValue(name, out var exact)
            ? exact
            : PrimaryStockRegions.FirstOrDefault(a => string.Equals(a.Key.Trim(), name, StringComparison.OrdinalIgnoreCase)).Value;
        return string.IsNullOrWhiteSpace(region) ? StockRegionName(name) : region.Trim();
    }

    /// <summary>
    /// Названия прямых клиентов первички — как в таблице первички (ГП): регулярное выражение по названию точки Linko (без учёта регистра) →
    /// название строки. Точки с одним названием — одна строка: «Макро» — «Макро РЦ» и магазины Makro филиала «К К Мерч» (M015, М135 …).
    /// Первое подходящее правило; точка без правила — под своим названием Linko.
    /// </summary>
    public Dictionary<string, string> PrimaryClientNames { get; set; } = new()
    {
        ["^Murod D/63$"] = "Мурод бозор/Д63",
        ["^Низомидин Урикзор$"] = "Низомиддин",
        [@"\(Havas\)"] = "Хавас",
        ["^ASSORTI DISCOUNT MARKET$"] = "Assorti Diskount Market",
        [@"\(Барака\)"] = "Барака маркет",
        [@"\(Eng yaqin\)"] = "Энг якин маркет",
        ["^Bolajon citymall$"] = "Болажон Сити молл",
        [@"^Макро РЦ$|^[MМ]\s?\d{3}\b"] = "Макро",
        // Сеть «Элнур»: магазины EL/EM с номером — одна строка, как в таблице первички (ГП) и «Полевом контроле» (декабрь 2026: 13 строк, АКБ
        // первички 29 вместо 15); «Элнур Маркет» — своя точка.
        [@"^Элнур\s+[EЕ][LMМ]\s?\d+$"] = "Элнур Магазин",
        ["^Depo Optom$"] = "Депо Оптом",
        ["^Fayz Super Optom$"] = "Файз Супер Оптом",
    };

    /// <summary>
    /// Точки, которые таблица первички (ГП) делит на две строки по статусу заказа: регулярное выражение по названию точки Linko → статус заказа →
    /// название строки; «*» — остальные статусы и возвраты. «Ятт Илгоров»: заказы «отдан» — «Фирменный магазин», остальные (мелкие заказы
    /// базара за наличные) — «Накт пул бозор». Проверяются раньше <see cref="PrimaryClientNames"/>.
    /// </summary>
    public Dictionary<string, Dictionary<string, string>> PrimaryClientStatusNames { get; set; } = new()
    {
        ["^Ятт Илгоров$"] = new(StringComparer.OrdinalIgnoreCase) { ["given"] = "Фирменный магазин", ["*"] = "Накт пул бозор" },
    };

    /// <summary>
    /// Название строки прямого клиента: по <see cref="PrimaryClientStatusNames"/> (статус заказа; у возврата — null, он идёт в «*»),
    /// иначе по <see cref="PrimaryClientNames"/>; null — правила нет (неверное выражение пропускается).
    /// </summary>
    public string? PrimaryClientName(string marketName, string? status = null)
    {
        var name = marketName.Trim();
        var splits = _clientSplits ??= PrimaryClientStatusNames
            .Select(r => (Regex: string.IsNullOrWhiteSpace(r.Key) ? null : ClientRule(r.Key), Names: StatusNames(r.Value)))
            .Where(r => r.Regex is not null && r.Names.Count > 0)
            .Select(r => (Regex: r.Regex!, r.Names))
            .ToList();
        foreach (var (regex, names) in splits.Where(s => s.Regex.IsMatch(name)))
        {
            if (status is not null && names.TryGetValue(status.Trim(), out var byStatus))
            {
                return byStatus;
            }

            if (names.TryGetValue("*", out var other))
            {
                return other;
            }
        }

        var rules = _clientNames ??= PrimaryClientNames
            .Where(r => !string.IsNullOrWhiteSpace(r.Key) && !string.IsNullOrWhiteSpace(r.Value))
            .Select(r => (Regex: ClientRule(r.Key), Name: r.Value.Trim()))
            .Where(r => r.Regex is not null)
            .Select(r => (Regex: r.Regex!, r.Name))
            .ToList();
        return rules.FirstOrDefault(r => r.Regex.IsMatch(name)).Name;
    }

    private static Dictionary<string, string> StatusNames(Dictionary<string, string>? names)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (status, title) in names ?? [])
        {
            if (!string.IsNullOrWhiteSpace(status) && !string.IsNullOrWhiteSpace(title))
            {
                result[status.Trim()] = title.Trim();
            }
        }

        return result;
    }

    private static System.Text.RegularExpressions.Regex? ClientRule(string pattern)
    {
        try
        {
            return new System.Text.RegularExpressions.Regex(pattern.Trim(),
                System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant,
                TimeSpan.FromMilliseconds(100));
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private List<(System.Text.RegularExpressions.Regex Regex, string Name)>? _clientNames;
    private List<(System.Text.RegularExpressions.Regex Regex, Dictionary<string, string> Names)>? _clientSplits;

    /// <summary>
    /// Прайс-лист Linko с ценой, по которой дилер продаёт дальше («Дилердан чикиш нарх»): по нему считается «сумма по цене продажи дилера»
    /// в первичке (количество × максимальная цена прайса). «Сумма (цена дилера)» — цена самого перемещения или заказа (у отгрузок дилерам
    /// это прайс «Дилерга кириш нарх»). Цены завода в Linko нет — «суммы завода» в первичке нет.
    /// </summary>
    public string PrimaryDealerPriceList { get; set; } = "Дилердан чикиш нарх";

    /// <summary>
    /// Вес коробки, кг, по коду товара Linko — для коробок первички там, где название его не даёт («304 KEKO декор»), даёт только вес штуки
    /// («230-гр») или вес пачки вместо коробки («493 … 0.18-кг», в коробке 10 пачек). Значения — как в таблице первички (ГП): кг ÷ коробки
    /// у этих артикулов одинаковы во всех строках 2026 года. Главнее веса из названия; остальные товары — по названию, как раньше.
    /// </summary>
    public Dictionary<string, decimal> PrimaryBoxKg { get; set; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["304"] = 1m, ["118"] = 2.3m, ["130"] = 2.3m, ["324"] = 3m, ["492"] = 3m, ["493"] = 1.8m, ["256"] = 3m, ["254"] = 3m,
        ["131"] = 4m, ["132"] = 4m, ["133"] = 4m, ["054"] = 2m, ["056"] = 3m, ["076"] = 3m, ["088"] = 2.5m, ["338"] = 1.5m,
        ["A008"] = 0.48m, ["A009"] = 0.492m, ["A010"] = 0.51m,
    };

    /// <summary>
    /// База скорости продаж для запаса на складах: столько дней до последнего полного дня данных (вчера или последняя приёмка не позже
    /// вчера), вторичка нетто возвратов. 87 — как база «Полевого контроля» (три месяца без первых дней); дни в нуле из аутстока вычитаются.
    /// </summary>
    public int StockVelocityDays { get; set; } = 87;

    /// <summary>
    /// Прайс Linko с входной ценой дилера («Дилерга кириш нарх») — по нему считается стоимость рекомендуемого остатка:
    /// штуки × цена за единицу учёта, последняя по времени строка товара.
    /// </summary>
    public string StockPriceList { get; set; } = "Дилерга кириш нарх";

    /// <summary>
    /// Утренний снимок остатков (sales.StockMornings) — первая успешная загрузка остатков Linko за день, если она закончилась раньше этого
    /// часа по Ташкенту: позже это уже не утро (за день склады отгрузили и приняли товар). Фоновая загрузка идёт с 00:00 каждые
    /// Sales:Sync:IntervalMinutes, поэтому в обычный день снимок — около полуночи. Меньше 0 — снимки не пишутся.
    /// </summary>
    public int StockMorningUntilHour { get; set; } = 9;

    /// <summary>Сколько дней хранить утренние снимки остатков (аутсток смотрит не дальше семи месяцев назад).</summary>
    public int StockMorningKeepDays { get; set; } = 400;

    /// <summary>Кто передаёт товар в акте приёма-передачи автозаказа (как в бланке Linko: «Начальник отдела продажи передает …»).</summary>
    public string TransferActSender { get; set; } = "Ritm Admin";

    /// <summary>
    /// График отгрузок постоянным дилерам: понедельник, с которого идёт 4-недельный цикл дней машин (sales."DealerSchedules".Slots).
    /// 23.11.2026 — как в «Полевом контроле» (график от 25.11.2026).
    /// </summary>
    public DateOnly ShipmentCycleAnchor { get; set; } = new(2026, 11, 23);

    /// <summary>Сколько завод отгружает в день, кг: день графика сверх этого — красным (в «Полевом контроле» — 40 т).</summary>
    public decimal ShipmentDayCapKg { get; set; } = 40_000;

    /// <summary>
    /// Окно плана рейсов, дней с сегодняшнего: рейсы в нём по очереди разбирают доступный остаток завода, и по ним считается, что нужно
    /// произвести. 8 — как в «Полевом контроле».
    /// </summary>
    public int ShipmentPlanDays { get; set; } = 8;

    /// <summary>Дозагрузка машины до минимума: ходовые товары дилера доводятся до стольких дней запаса (15 своих + 5 сверху).</summary>
    public int ShipmentTopUpDays { get; set; } = 20;

    /// <summary>Вес рейса округляется до стольких кг.</summary>
    public decimal ShipmentTripRoundKg { get; set; } = 50;

    /// <summary>Дилер не брал товар дольше стольких дней — предупреждение «уточнить у РМ».</summary>
    public int ShipmentLateDays { get; set; } = 21;

    /// <summary>Дилеры, у которых самый крупный рейс месяца меньше этого, кг, в календаре по умолчанию скрыты (кнопка «Показать»).</summary>
    public decimal ShipmentSmallTripKg { get; set; } = 1000;

    public bool IsFactoryStock(string? stockName) =>
        stockName is { } name && FactoryStocks.Any(s => string.Equals(s.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Основная валюта выручки (как Linko пишет её в заказе: «SUM»). Выручку в других валютах курса нет —
    /// она не складывается с основной, а показывается отдельно. Заказ без валюты считается в основной.
    /// </summary>
    public string BaseCurrency { get; set; } = "SUM";

    public bool IsBaseCurrency(string? currency) =>
        string.IsNullOrWhiteSpace(currency) || string.Equals(currency.Trim(), BaseCurrency.Trim(), StringComparison.OrdinalIgnoreCase);

    public bool IsExcludedBranch(string? branchName) => IsBranchIn(ExcludedBranches, branchName);

    public bool IsIgnoredBranch(string? branchName) => IsBranchIn(IgnoredBranches, branchName);

    /// <summary>Исключённые и пропускаемые филиалы в нижнем регистре — для SQL (lower(branch) in …): их нет во вторичке.</summary>
    public string[] NotSecondaryBranchesLower() =>
        ExcludedBranches.Concat(IgnoredBranches).Select(b => b.Trim().ToLowerInvariant()).Distinct().ToArray();

    private static bool IsBranchIn(string[] branches, string? branchName) =>
        branchName is { } name && branches.Any(b => string.Equals(b.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase));

    public SalesSyncOptions Sync { get; set; } = new();

    /// <summary>
    /// Должности Linko, чьи планы из staff_balance не считаются планом ТП: у супервайзеров план — это план их команды,
    /// и при суммировании он задвоил бы планы агентов. Сравнение — «содержит», без учёта регистра.
    /// </summary>
    public string[] StaffPlanExcludeJobs { get; set; } = ["Супервайзер", "Supervisor"];

    /// <summary>
    /// Должности Linko, которые не продают: их визиты — это доставки, а не визиты ТП. Такие сотрудники не попадают
    /// в список ТП, конверсию, «визиты без заказа» и «Проблемных агентов». Их заказы (если есть) остаются в факте.
    /// Сравнение — «содержит», без учёта регистра.
    /// </summary>
    public string[] NonSalesJobs { get; set; } = ["Доставщик", "Курьер", "Экспедитор"];

    /// <summary>
    /// Должности Linko, которые считаются торговыми представителями (ТП): только они входят в численность ТП («АКБ на агента»,
    /// «действующие ТП»), в медианы региона и в «Проблемных агентов». Операторы, супервайзеры, админы оформляют заказы, но не ТП —
    /// их продажи остаются в итогах региона. Человек из оргструктуры OneBase считается ТП всегда. Пусто — ТП все. Пользователь без должности —
    /// агент, которого API пользователей Linko не отдаёт и который заведён по визитам (595 «Кибрай 1», 477, 496), — тоже ТП.
    /// </summary>
    public string[] SalesRepJobs { get; set; } = ["Агент"];

    public FlagThresholds Flags { get; set; } = new();
}

/// <summary>Регион-канал вторички (<see cref="SalesOptions.ChannelRegions"/>): название, направление и точки Linko.</summary>
public sealed class SalesChannelRegion
{
    /// <summary>Название региона: «Урикзор», «Сети».</summary>
    public string Name { get; set; } = "";

    /// <summary>Направление (канал): «Базар», «КА».</summary>
    public string Direction { get; set; } = "";

    /// <summary>Подпись направления, если его нет в «Настройках продаж»: «Ключевые клиенты».</summary>
    public string? Description { get; set; }

    /// <summary>Id точек Linko.</summary>
    public long[] Markets { get; set; } = [];

    /// <summary>
    /// С какого месяца канал считается («2026-08»): продажи раньше в отчёт не входят — как в «Полевом контроле», где «Урикзор»
    /// начинается с августа 2026. Пусто — с начала данных.
    /// </summary>
    public string? Since { get; set; }

    /// <summary>Первый день месяца <see cref="Since"/>; null — не задан или не в формате «гггг-ММ».</summary>
    public DateOnly? SinceMonth() =>
        DateOnly.TryParseExact($"{Since?.Trim()}-01", "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out var month) ? month : null;
}

public sealed class SalesSyncOptions
{
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Синхронизация каждые N минут круглые сутки (от 00:00 по Ташкенту: 00:00, 00:30, …). 0 — только по <see cref="Times"/>.
    /// Обычный запуск — изменения с прошлого раза (заказы, возвраты, оплаты — по last_tm, визиты — за 2 дня), поэтому частый запуск лёгкий.
    /// </summary>
    public int IntervalMinutes { get; set; } = 30;

    /// <summary>
    /// Дополнительные запуски — время по Ташкенту, каждый день (при IntervalMinutes = 0 — единственное расписание). Между запусками данные
    /// Linko в OneBase не меняются: свежие подтягивает кнопка «Обновить» в «Продажах». Пусто и IntervalMinutes = 0 — автоматической
    /// синхронизации нет.
    /// </summary>
    public string[] Times { get; set; } = ["11:00", "17:00"];

    /// <summary>Сколько месяцев истории загружать при первой синхронизации.</summary>
    public int BackfillMonths { get; set; } = 12;

    /// <summary>
    /// Сверка с Linko — первый запуск по расписанию после этого часа по Ташкенту, раз в сутки (при запуске каждые 30 минут — в 03:00, ночью): справочники
    /// и остатки целиком (пропавшие в Linko строки остатков удаляются), документы текущего и прошлого месяца заново. -1 — выключена.
    /// </summary>
    public int ReconcileHour { get; set; } = 3;
}

/// <summary>Пороги флагов «Проблемных агентов». Доли — от 0 до 1.</summary>
public sealed class FlagThresholds
{
    /// <summary>Минимум визитов за месяц, чтобы агента оценивать.</summary>
    public int MinVisits { get; set; } = 20;

    public decimal ConversionCritical { get; set; } = 0.15m;
    public decimal ConversionCriticalOfMedian { get; set; } = 0.50m;
    public decimal ConversionRisk { get; set; } = 0.25m;
    public decimal ConversionRiskOfMedian { get; set; } = 0.70m;

    /// <summary>«Ходит, но не продаёт» (риск): сумма с визита ниже этой доли медианы.</summary>
    public decimal SumPerVisitRiskOfMedian { get; set; } = 0.40m;

    /// <summary>«Мелкий чек» (риск): средний чек ниже этой доли медианы...</summary>
    public decimal SmallCheckOfMedian { get; set; } = 0.50m;

    /// <summary>...при конверсии не ниже этой...</summary>
    public decimal SmallCheckMinConversion { get; set; } = 0.25m;

    /// <summary>...и не меньше этого числа заказов.</summary>
    public int SmallCheckMinOrders { get; set; } = 20;

    /// <summary>«Узкий ассортимент» (критично): категорий не больше этого числа. Риск — на одну меньше цели.</summary>
    public int NarrowAssortmentCritical { get; set; } = 2;

    /// <summary>
    /// «Узкий ассортимент» оценивается, только если регион ТП продаёт не меньше стольких категорий (категория региона — её продают хотя бы
    /// двое его ТП), как «Полевой контроль»: в регионе с тремя ходовыми категориями «три» — не узко.
    /// </summary>
    public int NarrowAssortmentRegionMin { get; set; } = 4;

    /// <summary>Категории, которые «Узкий ассортимент» не считает (как «Полевой контроль»: «Песочный» — 2–155 точек по стране).</summary>
    public string[] NarrowAssortmentSkipCategories { get; set; } = ["Песочный"];

    public decimal TempoCritical { get; set; } = 0.75m;
    public decimal TempoRisk { get; set; } = 0.90m;
}
