using System.Globalization;
using OneBase.Application.Telegram.Weekly;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;
using static OneBase.Application.Telegram.Reports.ReportFormat;

namespace OneBase.Infrastructure.Telegram.Reports;

// Еженедельный PDF РОП и РМ — 10 страниц, как образцы «Полевого контроля»: итоги продаж, регионы и СВР, остатки дилеров и потери, что отгрузить,
// акции, DSO, спящие клиенты, ДМП, цели на неделю, задачи РМ (у РОП — команда по РМ и решения). У РОП регионы идут группами по РМ со строкой
// «Итого РМ …», в конце — «ИТОГО».
public sealed partial class WeeklyPdfRenderer
{
    private sealed partial class Doc
    {
        private IReadOnlyList<WeeklyRegionSummary> Summaries => r.RegionSummaries ?? [];

        private IReadOnlyList<WeeklyRegionGroup> RmGroups => r.Groups ?? [];

        private bool Rop => r.Role == "rop";

        private void GroupPages(IDocumentContainer doc)
        {
            doc.Page(p => Page(p, T("Итоги продаж"), T("Неделя и месяц по регионам: план, факт, прогноз"), Summary));
            doc.Page(p => Page(p, T("Регионы и СВР"), T("Кто выполняет, у кого ТП в красной зоне, какие категории отстают"), RegionTeams));
            doc.Page(p => Page(p, T("Остатки дилеров и потери"), T("Чего не хватает у дилеров и сколько продаж упущено из-за аутстока"), DealerStock));
            doc.Page(p => Page(p, T("Что отгрузить дилерам"), T("Приоритетные SKU и категории: Twizos, Могул, Кекс, Бамбук"), DealerShip));
            doc.Page(p => Page(p, T("Акции по СВР и ТП"), T("Как двигаются акции: участие по неделям, затраты, лучшие и отстающие ТП"), RegionPromo));
            doc.Page(p => Page(p, T("DSO и деньги дилеров"), T("Долг, просрочка, оборачиваемость к норме"), DealerMoney));
            doc.Page(p => Page(p, T("Спящие клиенты"), T("Кто не заказывает 15–30 и больше 30 дней — по регионам и СВР"), RegionSleeping));
            doc.Page(p => Page(p, T("ДМП: стеллажи TWIZOS"), T("Установка по регионам и закупы Twizos в ТТ со стеллажом"), RegionDmp));
            doc.Page(p => Page(p, F("Цели на неделю {0}", Range(r.WeeklyGoals.WeekFrom, r.WeeklyGoals.WeekTo)),
                T("По регионам и СВР: продажи по категориям, АКБ, акции, спящие клиенты, ДМП"), RegionGoals));
            if (Rop)
            {
                doc.Page(p => Page(p, T("Команда и решения"), F("Что делаем на неделе {0}", Range(r.WeeklyGoals.WeekFrom, r.WeeklyGoals.WeekTo)), RopDecisions));
            }
            else
            {
                doc.Page(p => Page(p, T("Задачи РМ"), F("Что делаем на неделе {0}", Range(r.WeeklyGoals.WeekFrom, r.WeeklyGoals.WeekTo)), RmTasks));
            }
        }

        // ---------- Общее ----------

        /// <summary>
        /// Строки по регионам отчёта (порядок — строки «Итогов»): у РОП после регионов каждой группы РМ — её итог (subtotal), без групп — подряд.
        /// row вернул null — регион пропускается.
        /// </summary>
        private IEnumerable<IReadOnlyList<Cell>> ByRegion(Func<Guid, IReadOnlyList<Cell>?> row, Func<WeeklyRegionGroup, IReadOnlyList<Cell>?> subtotal)
        {
            if (RmGroups.Count == 0)
            {
                foreach (var id in r.Regions.Select(x => x.RegionId))
                {
                    if (row(id) is { } line)
                    {
                        yield return line;
                    }
                }

                yield break;
            }

            foreach (var g in RmGroups)
            {
                foreach (var id in g.RegionIds)
                {
                    if (row(id) is { } line)
                    {
                        yield return line;
                    }
                }

                if (subtotal(g) is { } total)
                {
                    yield return total;
                }
            }
        }

        private string TotalLabel => RmGroups.Count > 0 ? T("ИТОГО") : T("Итого");

        private string GroupLabel(WeeklyRegionGroup g) => F("Итого {0}", g.Name);

        private WeeklyRegionSummary? Summary(Guid id) => Summaries.FirstOrDefault(s => s.RegionId == id);

        private WeeklyDealerMetrics? Dealer(Guid id) => r.DealerMetrics.FirstOrDefault(d => d.RegionId == id);

        private string DealerName(WeeklyDealerMetrics d) => d.Dealer ?? F("склад {0}", d.Region);

        /// <summary>Строк много (у РОП ~25) — таблица мельче, чтобы страница не переносилась.</summary>
        private (float Font, float Pad) Density(int rows) => rows > 16 ? (6.6f, 1.7f) : rows > 10 ? (7.2f, 2.2f) : (8f, 3f);

        private static string Million1(decimal? sum) => sum is { } s ? (s / 1_000_000).ToString("#,0.0", Ru) : "—";

        /// <summary>Категория отчёта в шапке — как в образцах: «Могул (Помадка)», «Twizos (Придзел)».</summary>
        private static string CategoryTitle(string name) =>
            WeeklyReportBuilder.FocusCategories.FirstOrDefault(f => string.Equals(f.Category, name, StringComparison.OrdinalIgnoreCase)) is { Label: { } label } f && label != f.Category
                ? $"{label} ({name})"
                : name;

        private static readonly string[] CategoryOrder = ["Бамбук", "Кекс", "Помадка", "Трубочки", "Придзел", "Шоколад", "Печенье"];

        /// <summary>Категория стеллажа подписью образцов: «Придзел» → «Twizos».</summary>
        private static string FocusLabel(string? category) =>
            WeeklyReportBuilder.FocusCategories.FirstOrDefault(f => string.Equals(f.Category, category, StringComparison.OrdinalIgnoreCase)).Label ?? category ?? "Twizos";

        /// <summary>Название SKU для таблицы: до 42 знаков по границе слова («318 KEKO декор 2,5 кг», «187-1 Вафельные трубочки шоколадной…»).</summary>
        private static string ShortSku(string name)
        {
            var clean = string.Join(' ', name.Split(' ', StringSplitOptions.RemoveEmptyEntries));
            if (clean.Length <= 42)
            {
                return clean;
            }

            var cut = clean[..42];
            var space = cut.LastIndexOf(' ');
            return (space > 20 ? cut[..space] : cut).TrimEnd(',', '.', '(', '-') + "…";
        }

        private static int CategoryIndex(string name) => Array.IndexOf(CategoryOrder, name) is var i && i >= 0 ? i : CategoryOrder.Length;

        // ---------- 2. Регионы и СВР ----------

        private void RegionTeams(IContainer c)
        {
            // Категории — те, у которых есть план хотя бы в одном регионе (без плана «% плана» не посчитать).
            var categories = Summaries.SelectMany(s => s.Categories.Where(x => x.PlanKg is > 0).Select(x => x.Name)).Distinct()
                .OrderBy(CategoryIndex).ThenBy(x => x, StringComparer.CurrentCulture).ToList();
            var money = r.KpiMetrics.Money;
            var cols = new List<Col>
            {
                new(T("Регион"), 1.2f, false), new(T("СВР"), 1.9f, false), new(T("КПУ СВР, объём")), new(T("Премия СВР, тыс.")), new(T("ТП"), 0.6f),
                new(T("ТП в красной зоне*")), new(T("Премии ТП, млн")),
            };
            cols.AddRange(categories.Select(x => new Col(CategoryTitle(x))));

            Cell CategoryCell(IEnumerable<WeeklyRegionSummary> rows, string name)
            {
                var own = rows.SelectMany(s => s.Categories).Where(x => x.Name == name && x.PlanKg is > 0).ToList();
                var pct = own.Count == 0 ? null : WeeklyReportMath.Ratio(own.Sum(x => x.FactKg), own.Sum(x => x.PlanKg));
                return new Cell(Percent(pct), Dot: PlanTone(pct));
            }

            IReadOnlyList<Cell> Line(string name, string? sv, IReadOnlyList<WeeklyRegionSummary> rows, bool total)
            {
                var one = rows.Count == 1 && !total ? rows[0] : null;
                var premiums = rows.Where(x => x.TpPremiums is not null).Select(x => x.TpPremiums!.Value).ToList();
                var red = rows.Sum(x => x.RedZone);
                return
                [
                    new(name, Bold: true, Total: total), Plain(total ? "" : sv ?? T("вакансия")),
                    one?.SvKpu is { } kpu ? new Cell(Percent(kpu), Dot: TargetTone(kpu, 0.8m, 0.6m)) : Plain("—"),
                    Plain(one is null ? "—" : money && one.Supervisor is not null ? Thousands(one.SvPremium) : "—"),
                    Plain(Number(rows.Sum(x => x.Agents))), new(Number(red), Color: red > 0 ? Tone.Bad : Tone.None),
                    Plain(money ? premiums.Count > 0 ? Million1(premiums.Sum()) : "0,0" : "—"),
                    .. categories.Select(x => CategoryCell(rows, x)),
                ];
            }

            var rows = ByRegion(id => Summary(id) is { } s ? Line(s.Region, s.Supervisor, [s], false) : null,
                g => Line(GroupLabel(g), null, Summaries.Where(s => g.RegionIds.Contains(s.RegionId)).ToList(), true)).ToList();
            var (font, pad) = Density(rows.Count);
            var vacancies = Summaries.Where(s => s.Supervisor is null).Select(s => s.Region).ToList();
            c.Column(col =>
            {
                col.Item().Element(x => Box(x, null, b => Table(b, cols, rows, Line(TotalLabel, null, Summaries, true), font, pad)));
                col.Item().Element(x => Note(x, F("* ТП с выполнением плана ниже {0} (80% от темпа месяца). Категории — % плана месяца: столбцы — категории с планом.", Percent((r.Calendar.MonthTempo ?? 1) * 0.8m))
                    + (vacancies.Count > 0 ? " " + F("Без СВР: {0}.", string.Join(", ", vacancies)) : "")
                    + (categories.Count == 0 ? " " + T("Планов по категориям нет ни в одном регионе — столбцов категорий нет.") : "")
                    + (money ? "" : " " + T("Премии не показаны: нет права на финансовые данные (finance.read)."))));
            });
        }

        // ---------- 3. Остатки дилеров и потери ----------

        private void DealerStock(IContainer c)
        {
            if (r.DealerMetrics.Count == 0)
            {
                c.Element(x => Box(x, null, b => b.Text(T("Нет данных по дилерам области.")).FontColor(C.Ink2)));
                return;
            }

            Cell Cover(WeeklyDealerMetrics d, string label)
            {
                var days = d.Categories?.FirstOrDefault(x => x.Name == label)?.DaysOfCover;
                return new Cell(days is { } v ? Number(Math.Round(v)) : "—", Color: days is < 7 ? Tone.Bad : days is < 14 ? Tone.Warn : Tone.None);
            }

            IReadOnlyList<Cell> Line(WeeklyDealerMetrics d) =>
            [
                new(d.Region, Bold: true), Plain(DealerName(d)), new(Number(d.ZeroSku), Color: d.ZeroSku >= 10 ? Tone.Bad : Tone.None),
                .. WeeklyReportBuilder.FocusCategories.Select(f => Cover(d, f.Label)),
                Plain(Number(d.LostKg is { } lk ? Math.Round(lk) : null)), Plain(Millions(d.LostSum)),
                Plain(d.Lost.FirstOrDefault() is { } l ? F("{0} · {1} дн.", ShortSku(l.Name), l.ZeroDays) : "—"),
            ];

            IReadOnlyList<Cell> Sum(string label, IReadOnlyList<WeeklyDealerMetrics> list) =>
            [
                new(label, Bold: true, Total: true), Plain(""), Plain(Number(list.Sum(d => d.ZeroSku))), .. WeeklyReportBuilder.FocusCategories.Select(_ => Plain("")),
                Plain(Number(list.Any(d => d.LostKg is not null) ? Math.Round(list.Sum(d => d.LostKg ?? 0)) : null)),
                Plain(list.Any(d => d.LostSum is not null) ? Millions(list.Sum(d => d.LostSum ?? 0)) : "—"), Plain(""),
            ];

            var rows = ByRegion(id => Dealer(id) is { } d ? Line(d) : null,
                g => Sum(GroupLabel(g), r.DealerMetrics.Where(d => g.RegionIds.Contains(d.RegionId)).ToList())).ToList();
            var (font, pad) = Density(rows.Count);
            var month = MonthName(r.DealerMetrics.FirstOrDefault(d => d.LostMonth is not null)?.LostMonth ?? r.DataThrough.Month);
            var cols = new List<Col> { new(T("Регион"), 1.1f, false), new(T("Дилер"), 1.6f, false), new(T("SKU в нуле*"), 0.8f) };
            cols.AddRange(WeeklyReportBuilder.FocusCategories.Select(f => new Col(F("Запас {0}, дн.", f.Label), 0.9f)));
            cols.AddRange([new(F("Упущено {0}, кг", month), 0.9f), new(T("Упущено, млн"), 0.9f), new(T("Главная потеря (дней без товара)"), 2.6f, false)]);
            var stockDate = r.DealerMetrics.Select(d => d.StockDate).FirstOrDefault(d => d is not null);
            c.Column(col =>
            {
                col.Item().Element(x => Box(x, null, b => Table(b, cols, rows, Sum(TotalLabel, r.DealerMetrics), font, pad)));
                col.Item().Element(x => Note(x, F("* SKU с продажами от 1 кг в день, которых нет на складе дилера. Запас = остаток ÷ продажи в день («Остатки» OneBase): красный — меньше 7 дней, жёлтый — меньше 14. Остатки на {0}. Упущено — оценка по дням без товара.",
                    stockDate is { } sd ? sd.ToString("dd.MM", CultureInfo.InvariantCulture) : "—")));
            });
        }

        // ---------- 4. Что отгрузить ----------

        private void DealerShip(IContainer c)
        {
            if (r.DealerMetrics.Count == 0)
            {
                c.Element(x => Box(x, null, b => b.Text(T("Нет данных по дилерам области.")).FontColor(C.Ink2)));
                return;
            }

            var labels = WeeklyReportBuilder.FocusCategories.Select(f => f.Label).Append("Прочее").ToList();
            decimal Ship(WeeklyDealerMetrics d, string label) => d.Categories?.FirstOrDefault(x => x.Name == label)?.ShipKg ?? 0;
            IReadOnlyList<Cell> Line(string region, string dealer, IReadOnlyList<WeeklyDealerMetrics> list, bool total) =>
            [
                new(region, Bold: true, Total: total), Plain(dealer), new(Number(Math.Round(list.Sum(d => d.ShipKg))), Bold: true),
                .. labels.Select(l => Plain(Number(Math.Round(list.Sum(d => Ship(d, l)))))),
            ];

            var rows = ByRegion(id => Dealer(id) is { } d ? Line(d.Region, DealerName(d), [d], false) : null,
                g => Line(GroupLabel(g), "", r.DealerMetrics.Where(d => g.RegionIds.Contains(d.RegionId)).ToList(), true)).ToList();
            var (font, pad) = Density(rows.Count);
            var priority = r.DealerMetrics.SelectMany(d => d.Ship.Select(s => (Dealer: d, Sku: s))).OrderByDescending(x => x.Sku.OrderKg).Take(12).ToList();
            c.Row(row =>
            {
                row.Spacing(10);
                row.RelativeItem(1.15f).Element(x => Box(x, T("Рекомендованная отгрузка до запаса, кг"), b => b.Column(cc =>
                {
                    var cols = new List<Col> { new(T("Регион"), 1.35f, false), new(T("Дилер"), 1.5f, false), new(T("Всего")) };
                    cols.AddRange(labels.Select(l => new Col(l == "Кекс" ? T("Кекс / Nillio") : T(l))));
                    cc.Item().Element(t => Table(t, cols, rows, Line(TotalLabel, "", r.DealerMetrics, true), font, pad));
                    cc.Item().Element(n => Note(n, T("Отгрузить = продажи в день × дни запаса − остаток, по SKU с продажами от 1 кг в день («Остатки» OneBase). Сверить с долгом дилера (стр. 6) до отгрузки. Twizos — новинка: база продаж мала, заказ Twizos сверять с продажами месяца.")));
                })));
                row.RelativeItem().Element(x => Box(x, T("Приоритетные SKU — отгрузить в первую очередь"), b =>
                {
                    if (priority.Count == 0)
                    {
                        b.Text(T("Отгружать до запаса нечего — у дилеров всё есть.")).FontColor(C.Ink2);
                        return;
                    }

                    Table(b, [new(T("Дилер"), 1.4f, false), new(T("SKU"), 2.4f, false), new(T("Остаток, кг")), new(T("Продажи в день")), new(T("Отгрузить, кг"))],
                        priority.Select(x => (IReadOnlyList<Cell>)
                        [
                            Plain(DealerName(x.Dealer)), Plain(ShortSku(x.Sku.Name)), Plain(Number(x.Sku.StockKg is { } st ? Math.Round(st) : null)), Plain(Kg1(x.Sku.KgPerDay)),
                            new(Number(Math.Round(x.Sku.OrderKg)), Bold: true),
                        ]), null, 7.2f, 2.4f);
                }));
            });
        }

        // ---------- 5. Акции ----------

        private void RegionPromo(IContainer c)
        {
            var p = r.PromotionMetrics;
            var days = r.Calendar.WeekWorkDaysDone;
            IReadOnlyList<Cell> Line(string name, string? sv, IReadOnlyList<WeeklyRegionPromo> list, WeeklyRegionPromo? one, bool total)
            {
                var sale = list.Sum(x => x.Sale);
                var cost = list.Sum(x => x.Cost);
                return
                [
                    new(name, Bold: true, Total: total), Plain(total ? "" : sv ?? T("вакансия")), Plain(Number(list.Sum(x => x.OutletsPrevWeek))),
                    new(Number(list.Sum(x => x.OutletsWeek)), Muted: F("{0} дн.", days)), Plain(Number(list.Sum(x => x.OutletsMonth))), Plain(Millions(sale)), Plain(Million2(cost)),
                    Plain(sale > 0 ? (cost / sale * 100).ToString("0.0", Ru) + "%" : "—"),
                    Plain(one?.Best is { } best ? $"{best} · {one.BestOutlets}" : ""), Plain(one?.Worst is { } worst ? $"{worst} · {one.WorstOutlets}" : ""),
                ];
            }

            var rows = ByRegion(id => Summary(id) is { } s ? Line(s.Region, s.Supervisor, [s.Promo], s.Promo, false) : null,
                g => Line(GroupLabel(g), null, Summaries.Where(s => g.RegionIds.Contains(s.RegionId)).Select(s => s.Promo).ToList(), null, true)).ToList();
            var (font, pad) = Density(rows.Count);
            c.Column(col =>
            {
                col.Item().Element(x => Box(x, null, b => Table(b,
                    [new(T("Регион"), 1.1f, false), new(T("СВР"), 1.7f, false), new(F("ТТ по акции {0}", Range(p.PrevWeekFrom, p.PrevWeekTo))),
                        new(F("ТТ {0}", Range(r.PeriodStart, r.PeriodEnd))), new(T("ТТ за месяц")), new(T("Продажи по акции, млн")), new(T("Затраты, млн")),
                        new(T("Затраты / продажи")), new(T("Лучший ТП (ТТ)"), 2f, false), new(T("Отстающий ТП (ТТ)"), 2f, false)],
                    rows, Line(TotalLabel, null, Summaries.Select(s => s.Promo).ToList(), null, true), font, pad)));
                col.Item().Element(x => Note(x, T("ТТ по акции — уникальные ТТ с заказом по любой акции (в т.ч. ручная скидка). Регион без строк акций — проверить, заведены ли акции у дилера.")));
            });
        }

        private static string Million2(decimal? sum) => sum is { } s ? (s / 1_000_000).ToString("#,0.00", Ru) : "—";

        // ---------- 6. DSO ----------

        private void DealerMoney(IContainer c)
        {
            if (!r.KpiMetrics.Money)
            {
                c.Element(x => Box(x, null, b => b.Text(T("Не показаны: нет права на финансовые данные (finance.read).")).FontColor(C.Ink2)));
                return;
            }

            if (r.DealerMetrics.All(d => d.Money is null))
            {
                var why = r.DataWarnings.Any(w => w.Code == "dso-no-payments")
                    ? T("Долги дилеров не показаны: реестр оплат не загружен — без оплат долг был бы суммой всех отгрузок.")
                    : T("Нет данных DSO — сверить названия дилеров в реестре оплат.");
                c.Element(x => Box(x, null, b => b.Column(col =>
                {
                    col.Item().Text(T("Нет данных")).FontSize(14).Bold().FontColor(C.Navy);
                    col.Item().PaddingTop(4).Text(why).FontSize(9).FontColor(C.Ink2);
                })));
                return;
            }

            Cell Status(WeeklyDealerMoney m) => m.Overdue > 0.5m ? new Cell(T("просрочка"), Color: Tone.Bad, Bold: true)
                : m.Dso is { } dso && m.Norm is { } norm && dso > norm ? new Cell(T("выше нормы"), Color: Tone.Warn, Bold: true)
                : m.Norm is null ? new Cell(T("норма не задана"), Color: Tone.None)
                : new Cell(T("в норме"), Color: Tone.Good, Bold: true);

            IReadOnlyList<Cell> Line(WeeklyDealerMetrics d) => d.Money is not { } m
                ?
                [
                    new(d.Region, Bold: true), Plain(DealerName(d)), new(T("нет данных DSO (сверить название дилера)"), Color: Tone.None), Plain(""), Plain(""), Plain(""), Plain(""),
                    Plain(""), Plain(""),
                ]
                :
                [
                    new(d.Region, Bold: true), Plain(DealerName(d)), Plain(Millions(m.Debt)), new(Millions(m.Overdue), Color: m.Overdue > 0.5m ? Tone.Bad : Tone.None),
                    Plain(m.Dso is { } dso ? dso.ToString("0.0", Ru) : "—"), Plain(m.Norm is { } n ? $"{n}" : "—"), Status(m),
                    Plain($"{Millions(m.PaidMonth)} / {Millions(m.ShippedMonth)}"), Plain(m.LastPay is { } lp ? lp.ToString("dd.MM", CultureInfo.InvariantCulture) : "—"),
                ];

            IReadOnlyList<Cell> Sum(string label, IReadOnlyList<WeeklyDealerMetrics> list)
            {
                var money = list.Select(d => d.Money).OfType<WeeklyDealerMoney>().ToList();
                return
                [
                    new(label, Bold: true, Total: true), Plain(""), Plain(Millions(money.Sum(m => m.Debt))),
                    new(Millions(money.Sum(m => m.Overdue)), Color: money.Sum(m => m.Overdue) > 0.5m ? Tone.Bad : Tone.None), Plain(""), Plain(""), Plain(""),
                    Plain($"{Millions(money.Sum(m => m.PaidMonth))} / {Millions(money.Sum(m => m.ShippedMonth))}"), Plain(""),
                ];
            }

            var rows = ByRegion(id => Dealer(id) is { } d ? Line(d) : null,
                g => Sum(GroupLabel(g), r.DealerMetrics.Where(d => g.RegionIds.Contains(d.RegionId)).ToList())).ToList();
            var (font, pad) = Density(rows.Count);
            var overdue = r.DealerMetrics.Where(d => d.Money?.Overdue > 0.5m).OrderByDescending(d => d.Money!.Overdue).Select(DealerName).ToList();
            c.Column(col =>
            {
                col.Item().Element(x => Box(x, null, b => Table(b,
                    [new(T("Регион"), 1.1f, false), new(T("Дилер"), 1.6f, false), new(T("Долг, млн")), new(T("Просрочка, млн")), new(T("DSO, дн.")), new(T("Норма, дн.")),
                        new(T("Статус"), 1.1f, false), new(T("Оплачено / отгружено в мес., млн"), 1.7f), new(T("Посл. оплата"))],
                    rows, Sum(TotalLabel, r.DealerMetrics), font, pad)));
                col.Item().Element(x => Note(x, F("Просрочка — открытые отгрузки со сроком оплаты до {0}.", Date(r.DataThrough))
                    + (overdue.Count > 0 ? " " + F("Отгрузки дилерам с просрочкой — только после оплаты: {0}.", string.Join(", ", overdue)) : "")));
            });
        }

        // ---------- 7. Спящие клиенты ----------

        private void RegionSleeping(IContainer c)
        {
            IReadOnlyList<Cell> Line(string name, string? sv, IReadOnlyList<WeeklyRegionClients> list, bool total)
            {
                var b = list.Sum(x => x.Base);
                var s15 = list.Sum(x => x.Sleeping15To30);
                var s30 = list.Sum(x => x.Sleeping30Plus);
                var n = list.Sum(x => x.New);
                return
                [
                    new(name, Bold: true, Total: total), Plain(total ? "" : sv ?? T("вакансия")), Plain(Number(b)), new(Number(s15), Color: Tone.Warn),
                    new(Number(s30), Color: Tone.Bad), Plain(b + n > 0 ? Percent((decimal)(s15 + s30) / (b + n)) : "—"), new(Number(n), Color: Tone.Good),
                ];
            }

            var rows = ByRegion(id => Summary(id) is { } s ? Line(s.Region, s.Supervisor, [s.Clients], false) : null,
                g => Line(GroupLabel(g), null, Summaries.Where(s => g.RegionIds.Contains(s.RegionId)).Select(s => s.Clients).ToList(), true)).ToList();
            var (font, pad) = Density(rows.Count);
            var top = r.ClientMetrics.Sleeping.Take(12).ToList();
            c.Row(row =>
            {
                row.Spacing(10);
                row.RelativeItem().Element(x => Box(x, null, b => b.Column(cc =>
                {
                    cc.Item().Element(t => Table(t,
                        [new(T("Регион"), 1.1f, false), new(T("СВР"), 1.8f, false), new(F("База {0}", MonthName(r.DataThrough.AddMonths(-1).Month))), new(T("Спят 15–30 дн.")),
                            new(T("Спят 30+ дн.")), new(T("Доля клиентов*")), new(T("Новые"))],
                        rows, Line(TotalLabel, null, Summaries.Select(s => s.Clients).ToList(), true), font, pad));
                    cc.Item().Element(n => Note(n, T("Спят 15–30 — последний заказ 15–30 дней назад; 30+ — брали в прошлом месяце, в этом нет. * Доля от клиентов прошлого месяца и новых этого месяца.")));
                })));
                row.RelativeItem().Element(x => Box(x, F("Топ-{0} спящих ТТ по объёму", top.Count), b =>
                {
                    if (top.Count == 0)
                    {
                        b.Text(T("Спящих ТТ нет.")).FontColor(C.Ink2);
                        return;
                    }

                    Table(b, [new(T("ТТ"), 2.4f, false), new(T("Регион"), 1.1f, false), new(T("ТП"), 1.9f, false), new(T("Без заказа")), new(T("Брала, кг"))],
                        top.Select(s => (IReadOnlyList<Cell>)
                        [
                            Plain(s.Name), Plain(s.Region ?? "—"), Plain(s.AgentName ?? "—"),
                            Plain(s.Bucket == WeeklySleepBuckets.Days30Plus ? T("30+ дн.") : F("{0} дн.", s.Days)), Plain(Kg1(s.Kg)),
                        ]), null, 7.2f, 2.4f);
                }));
            });
        }

        // ---------- 8. ДМП ----------

        private void RegionDmp(IContainer c)
        {
            var d = r.DmpMetrics;
            if (!d.Available)
            {
                DmpMissing(c);
                return;
            }

            var focus = FocusLabel(d.FocusCategory);
            var month = MonthName(r.DataThrough.Month);
            IReadOnlyList<Cell> Line(string name, IReadOnlyList<WeeklyDmpRegion> list, bool total)
            {
                var received = list.Sum(x => x.Received);
                if (!total && received == 0 && list.Sum(x => x.Installed) == 0)
                {
                    return [new(name, Bold: true), Plain(""), new(T("не поступали"), Color: Tone.None), Plain(""), Plain(""), Plain(""), Plain(""), Plain("")];
                }

                var installed = list.Sum(x => x.Installed);
                var share = received > 0 ? installed / received : (decimal?)null;
                return
                [
                    new(name, Bold: true, Total: total), Plain(Number(received)), new(Number(installed), Dot: TargetTone(share, 0.9m, 0.6m)),
                    new(Number(Math.Floor(list.Sum(x => x.Left))), Color: list.Sum(x => x.Left) > 0 ? Tone.Bad : Tone.None), Plain(Percent(share)),
                    new(Number(list.Sum(x => x.NoOrderAfter)), Color: list.Sum(x => x.NoOrderAfter) > 0 ? Tone.Bad : Tone.None),
                    new(Number(list.Sum(x => x.NeedReorder)), Color: list.Sum(x => x.NeedReorder) > 0 ? Tone.Warn : Tone.None), Plain(Kg1(list.Sum(x => x.FocusKgMonth))),
                ];
            }

            var regions = d.Regions ?? [];
            var rows = ByRegion(id => regions.FirstOrDefault(x => x.RegionId == id) is { } x ? Line(x.Region, [x], false) : null,
                g => Line(GroupLabel(g), regions.Where(x => g.RegionIds.Contains(x.RegionId)).ToList(), true)).ToList();
            var (font, pad) = Density(rows.Count);
            c.Column(col =>
            {
                col.Spacing(10);
                col.Item().Row(row =>
                {
                    row.Spacing(8);
                    row.RelativeItem().Element(x => Tile(x, T("Получено стеллажей"), Number(d.Received), Tone.None, t => t.Span(d.Product ?? "TWIZOS")));
                    row.RelativeItem().Element(x => Tile(x, T("Установлено"), Number(d.Installed), TargetTone(d.InstallShare, 0.9m, 0.6m),
                        t => t.Span(F("{0} от полученных", Percent(d.InstallShare)))));
                    row.RelativeItem().Element(x => Tile(x, T("Установить"), Number(Math.Floor(d.Left)), d.Left > 0 ? Tone.Bad : Tone.Good, t => t.Span(T("на складах дилеров"))));
                    row.RelativeItem().Element(x => Tile(x, T("Без заказа после установки"), Number(d.NoOrderAfter), d.NoOrderAfter > 0 ? Tone.Warn : Tone.Good,
                        t => t.Span(T("ТТ со стеллажом"))));
                    row.RelativeItem().Element(x => Tile(x, F("{0} в ТТ со стеллажом", focus), $"{Kg1(d.FocusKgMonth)} {T("кг")}", Tone.None, t => t.Span(month)));
                });
                col.Item().Element(x => Box(x, null, b => Table(b,
                    [new(T("Регион"), 1.2f, false), new(T("Получено")), new(T("Установлено")), new(T("Осталось")), new(T("% установки")),
                        new(T("Нет заказа после установки"), 1.4f), new(T("Нужен дозаказ (7+ дн.)"), 1.3f), new(F("{0} {1}, кг", focus, month))],
                    rows, Line(TotalLabel, regions, true), font, pad)));
                col.Item().Element(x => Note(x, F("ДМП на {0}: стеллажи — из раздела «ДМП» (приход с завода, установка заказом магазина). Дозаказ — 7+ дней без заказа.",
                    d.AsOf is { } asOf ? Date(asOf) : Date(r.DataThrough))));
            });
        }

        // ---------- 9. Цели ----------

        private void RegionGoals(IContainer c)
        {
            var g = r.WeeklyGoals;
            IReadOnlyList<Cell> Line(string name, string? sv, IReadOnlyList<WeeklyRegionGoals> list, bool total)
            {
                var sales = list.Where(x => x.SalesKg is not null).ToList();
                return
                [
                    new(name, Bold: true, Total: total), Plain(total ? "" : sv ?? T("вакансия")), new(sales.Count == 0 ? "—" : Number(sales.Sum(x => x.SalesKg!.Value)), Bold: true),
                    .. WeeklyReportBuilder.FocusCategories.Reverse().Select(f => list.Any(x => x.Categories.ContainsKey(f.Category))
                        ? Plain(Number(list.Sum(x => x.Categories.GetValueOrDefault(f.Category))))
                        : Plain("—")),
                    Plain(Number(list.Sum(x => x.Akb))), Plain(Number(list.Sum(x => x.Promo))), Plain(Number(list.Sum(x => x.ReturnSleeping))),
                    Plain(r.DmpMetrics.Available ? $"{Number(list.Sum(x => x.DmpInstall))} + {Number(list.Sum(x => x.DmpReorder))}" : "—"),
                ];
            }

            var rows = ByRegion(id => Summary(id) is { } s ? Line(s.Region, s.Supervisor, [s.Goals], false) : null,
                g2 => Line(GroupLabel(g2), null, Summaries.Where(s => g2.RegionIds.Contains(s.RegionId)).Select(s => s.Goals).ToList(), true)).ToList();
            var (font, pad) = Density(rows.Count);
            var cols = new List<Col> { new(T("Регион"), 1.1f, false), new(T("СВР"), 1.7f, false), new(T("Продажи, кг*")) };
            cols.AddRange(WeeklyReportBuilder.FocusCategories.Reverse().Select(f => new Col(f.Label)));
            cols.AddRange([new(T("АКБ недели, ТТ")), new(T("ТТ по акциям")), new(T("Вернуть спящих")), new(T("ДМП: установить + дозаказ"), 1.3f)]);
            c.Column(col =>
            {
                col.Item().Element(x => Box(x, null, b => Table(b, cols, rows, Line(TotalLabel, null, Summaries.Select(s => s.Goals).ToList(), true), font, pad)));
                col.Item().Element(x => Note(x, F("* Продажи — цели ТП: план месяца ÷ {0} рабочих дней × {1}{2}. Категории — план категории ÷ рабочие дни × {1} (есть только у категорий с планом). АКБ = уникальные ТТ прошлой полной недели × {3}; ТТ по акциям × {4}; вернуть {5} спящих 15–30 дней и {6} спящих 30+; ДМП — все неустановленные стеллажи + дозаказ в ТТ без заказа 7+ дней. Цели по ТП — в PDF СВР.",
                    g.MonthWorkDays > 0 ? g.MonthWorkDays : r.Calendar.MonthWorkDays, g.WeekWorkDays,
                    g.PlanOfNextMonth ? " (" + T("план следующего месяца") + ")" : "", g.AkbFactor.ToString("0.0#", Ru), g.PromoFactor.ToString("0.0#", Ru), "30%", "20%")));
            });
        }

        // ---------- 10. Задачи ----------

        /// <summary>Задачи недели — из цифр отчёта: отгрузки, зоны риска, просрочка, спящие, ДМП, вакансии СВР.</summary>
        private List<string> Tasks()
        {
            var tasks = new List<string>();
            var ship = r.DealerMetrics.Where(d => d.ShipKg >= 1).OrderByDescending(d => d.ShipKg).Take(3).ToList();
            if (ship.Count > 0)
            {
                tasks.Add(F("Отгрузки дилерам по стр. 4: {0}.", string.Join(", ", ship.Select(d => $"{DealerName(d)} — {Number(Math.Round(d.ShipKg))} {T("кг")}"))));
            }

            var risk = r.Regions.Where(x => x.Sales.ForecastExecution is < 1).OrderBy(x => x.Sales.ForecastExecution).Take(3).ToList();
            if (risk.Count > 0)
            {
                tasks.Add(F("Зоны риска (прогноз ниже всех): {0} — план действий с СВР до среды.",
                    string.Join(", ", risk.Select(x => $"{x.Name} {Percent(x.Sales.ForecastExecution)}"))));
            }

            var overdue = r.DealerMetrics.Where(d => d.Money?.Overdue > 0.5m).OrderByDescending(d => d.Money!.Overdue).Select(DealerName).ToList();
            if (overdue.Count > 0)
            {
                tasks.Add(F("Просрочка DSO: {0} — отгрузка только после оплаты.", string.Join(", ", overdue)));
            }

            var sleep = r.WeeklyGoals.Return15To30 + r.WeeklyGoals.Return30Plus;
            if (sleep > 0)
            {
                tasks.Add(F("Спящие клиенты: вернуть {0} ТТ за неделю (стр. 7, 9).", Number(sleep)));
            }

            if (r.DmpMetrics is { Available: true, Left: > 0 } dmp)
            {
                var most = (dmp.Regions ?? []).Where(x => x.Left >= 1).OrderByDescending(x => x.Left).Take(4).Select(x => $"{x.Region} {Number(Math.Floor(x.Left))}");
                tasks.Add(F("ДМП: установить {0} стеллажей, больше всего на складах: {1}.", Number(Math.Floor(dmp.Left)), string.Join(", ", most)));
            }

            var vacancies = Summaries.Where(s => s.Supervisor is null).Select(s => s.Region).ToList();
            if (vacancies.Count > 0)
            {
                tasks.Add(F("Вакансии СВР: {0}.", string.Join(", ", vacancies)));
            }

            return tasks;
        }

        private void TaskList(IContainer c, IReadOnlyList<string> tasks) => c.Column(list =>
        {
            list.Spacing(6);
            if (tasks.Count == 0)
            {
                list.Item().Text(T("Срочных задач по цифрам недели нет.")).FontColor(C.Ink2);
                return;
            }

            foreach (var (task, i) in tasks.Select((t, i) => (t, i)))
            {
                list.Item().Text($"{i + 1}. {task}").FontSize(10).LineHeight(1.3f);
            }
        });

        private void RmTasks(IContainer c) => c.Element(x => Box(x, T("Задачи РМ на неделю"), b => TaskList(b, Tasks())));

        private void RopDecisions(IContainer c) => c.Row(row =>
        {
            row.Spacing(10);
            row.RelativeItem().Element(x => Box(x, T("Команда по РМ"), b => b.Column(col =>
            {
                if (RmGroups.Count == 0)
                {
                    col.Item().Text(T("РМ не заданы: нет направлений в «Настройках продаж» и пользователей с ролью РМ и регионами.")).FontColor(C.Ink2);
                }
                else
                {
                    col.Item().Element(t => Table(t,
                        [new(T("РМ"), 1.6f, false), new(T("Факт, кг")), new(T("% плана")), new(T("Прогноз")), new(T("ТП в красной зоне"), 1.3f), new(T("Премии ТП, млн"))],
                        RmGroups.Select(g => (IReadOnlyList<Cell>)
                        [
                            Plain(g.Name), Plain(Number(g.Sales.MonthKg)), new(Percent(g.Sales.Execution), Dot: PlanTone(g.Sales.Execution)), Plain(Percent(g.Sales.ForecastExecution)),
                            Plain(F("{0} из {1}", g.RedZone, g.Agents)), Plain(r.KpiMetrics.Money ? Million1(g.TpPremiums ?? 0) : "—"),
                        ]), null, 8.5f));
                }

                if (r.Primary is { } primary)
                {
                    col.Item().Element(n => Note(n, (primary.PlanKg is { } plan
                            ? F("Первичка месяца: {0} кг из {1} ({2})", Number(primary.Kg), Number(plan), Percent(primary.Execution))
                            : F("Первичка месяца: {0} кг (плана первички нет)", Number(primary.Kg)))
                        + (primary.VsPrevMonth is { } vs ? ", " + F("к тем же дням прошлого месяца {0}", WeeklyTexts.Delta(vs)) : "") + "."));
                }
            })));
            row.RelativeItem().Element(x => Box(x, T("Решения на неделю"), b => TaskList(b, Tasks())));
        });
    }
}
