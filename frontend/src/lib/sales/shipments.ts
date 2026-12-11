/**
 * «Первичка → График отгрузок» (GET /api/sales/primary/schedule…): дни машин постоянных дилеров в 4-недельном цикле Пн–Сб, как в файле
 * «Доимий график» и в «Полевом контроле». Модуль без зависимостей — его проверяет node --test (src/lib/shipment-schedule.test.mjs).
 * Все суммы, рейсы и составы считает сервер; здесь — только сетка цикла, подписи и текст для Excel.
 */

/** Дни недели, Пн — 0 (ключи словаря). */
export const WEEKDAYS = ["Пн", "Вт", "Ср", "Чт", "Пт", "Сб", "Вс"] as const;

/** Недель в цикле и рабочих дней в неделе (Пн–Сб): день цикла = неделя × 6 + день недели. */
export const CYCLE_WEEKS = 4;
export const WORK_DAYS = 6;
export const CYCLE_DAYS = CYCLE_WEEKS * WORK_DAYS;

/** День цикла по неделе (0..3) и дню недели (Пн — 0 … Сб — 5). */
export const slotOf = (week: number, weekday: number) => week * WORK_DAYS + weekday;

/** Допустимые дни цикла без повторов, по порядку. */
export const cleanSlots = (slots: readonly number[]) => [...new Set(slots.filter((s) => Number.isInteger(s) && s >= 0 && s < CYCLE_DAYS))].sort((a, b) => a - b);

/** Включить или выключить один день цикла. */
export function toggleSlot(slots: readonly number[], slot: number): number[] {
  return cleanSlots(slots.includes(slot) ? slots.filter((s) => s !== slot) : [...slots, slot]);
}

/** День недели во всех 4 неделях: если он стоит не во всех неделях — включить во всех, иначе выключить. */
export function toggleWeekday(slots: readonly number[], weekday: number): number[] {
  const all = Array.from({ length: CYCLE_WEEKS }, (_, w) => slotOf(w, weekday));
  const on = all.every((s) => slots.includes(s));
  return cleanSlots(on ? slots.filter((s) => !all.includes(s)) : [...slots, ...all]);
}

/**
 * Дни машин словами: день недели во всех 4 неделях — просто «Ср»; не во всех — с номерами недель цикла: «Чт (1, 3 нед.)».
 * weekday — индекс в WEEKDAYS (перевод — у вызывающего), weeks — номера недель с 1 (null — каждую неделю).
 */
export function slotParts(slots: readonly number[]): { weekday: number; weeks: number[] | null }[] {
  const byDay = new Map<number, number[]>();
  for (const s of cleanSlots(slots)) {
    const day = s % WORK_DAYS;
    byDay.set(day, [...(byDay.get(day) ?? []), Math.floor(s / WORK_DAYS) + 1]);
  }

  return [...byDay.entries()].sort((a, b) => a[0] - b[0]).map(([weekday, weeks]) => ({ weekday, weeks: weeks.length === CYCLE_WEEKS ? null : weeks }));
}

/** Тонны с одним знаком после запятой («4,1»); 0 и пусто — «·», как в календаре «Полевого контроля». */
export function tons(kg: number | null | undefined): string {
  if (kg == null || Math.abs(kg) < 0.05) return "·";
  return (kg / 1000).toLocaleString("ru-RU", { minimumFractionDigits: 1, maximumFractionDigits: 1 }).replace(/ /g, " ");
}

/** День недели даты «ГГГГ-ММ-ДД»: Пн — 0 … Вс — 6. */
export function weekdayOf(iso: string): number {
  const [y, m, d] = iso.split("-").map(Number);
  return (new Date(Date.UTC(y, m - 1, d)).getUTCDay() + 6) % 7;
}

/** «05.12» из «2026-12-05». */
export const dayMonthOf = (iso: string | null | undefined) => (iso ? `${iso.slice(8, 10)}.${iso.slice(5, 7)}` : "—");

/** Число для Excel: без пробелов тысяч, запятая — десятичная (как вставляет русский Excel). */
const cell = (v: number | null | undefined, digits = 1) =>
  v == null ? "" : (Math.round(v * 10 ** digits) / 10 ** digits).toLocaleString("ru-RU", { useGrouping: false, maximumFractionDigits: digits });

export type TripLineLike = { code: string | null; name: string; boxes: number | null; quantity: number | null; unit: string | null; kg: number; sum: number | null; isReturn: boolean };

/** Состав рейса для вставки в Excel: шапка (уже переведённая) и строки «код, товар, коробки, количество, ед., кг, сумма»; возврат — с меткой. */
export function tripTsv(header: readonly string[], lines: readonly TripLineLike[], returnLabel: string): string {
  return [
    header.join("\t"),
    ...lines.map((l) => [l.code ?? "", l.isReturn ? `${l.name} · ${returnLabel}` : l.name, cell(l.boxes, 0), cell(l.quantity, 3), l.unit ?? "", cell(l.kg), cell(l.sum, 0)].join("\t")),
  ].join("\n");
}

/** Строки акта приёма-передачи из рейса (рекомендованного или отгруженного): только товары с коробками, без возвратов. */
export const actLines = (lines: readonly { productId: number | null; boxes: number | null; isReturn: boolean }[]) =>
  lines.filter((l) => l.productId != null && !l.isReturn && (l.boxes ?? 0) > 0).map((l) => ({ productId: l.productId as number, boxes: Math.round(l.boxes ?? 0) }));

// ---------------------------------------------------------------- экран «График отгрузок» (макет «Продажи · График отгрузок»)

export type CellLike = { day: number; kg: number; kind: "fact" | "plan" | "missed" };
export type DealerLike = { id: string; name: string; small: boolean; cells: readonly CellLike[] };

/** Число месяца «сегодня» для выбранного месяца: идущий — сегодняшнее, будущий — 0 (всё впереди), прошлый — null (впереди ничего). */
export function todayIn(today: string, year: number, month: number): number | null {
  const [y, m, d] = today.split("-").map(Number);
  if (y === year && m === month) return d;
  return year * 12 + month > y * 12 + m ? 0 : null;
}

/** Следующий рейс дилера в месяце: первый день «по графику» не раньше сегодняшнего (today — todayIn); null — рейсов впереди нет. */
export function nextTrip(cells: readonly CellLike[], today: number | null): { day: number; kg: number; isToday: boolean } | null {
  if (today == null) return null;
  const c = cells.filter((x) => x.kind === "plan" && x.day >= today).sort((a, b) => a.day - b.day)[0];
  return c ? { day: c.day, kg: c.kg, isToday: c.day === today } : null;
}

/** Сколько рейсов по графику сорвалось. */
export const failedCount = (cells: readonly CellLike[]) => cells.filter((c) => c.kind === "missed").length;

/**
 * Рейсы дня: дилер, вес, вид клетки и доля от самого крупного рейса дня (для полоски); мелкие дилеры — только если показаны (withSmall).
 * По убыванию веса.
 */
export function dayTrips(dealers: readonly DealerLike[], day: number, withSmall: boolean) {
  const list = dealers
    .filter((d) => withSmall || !d.small)
    .flatMap((d) => d.cells.filter((c) => c.day === day).map((c) => ({ id: d.id, name: d.name, kg: c.kg, kind: c.kind, small: d.small })))
    .sort((a, b) => Math.abs(b.kg) - Math.abs(a.kg));
  const max = Math.max(0, ...list.map((x) => Math.abs(x.kg)));
  return list.map((x) => ({ ...x, share: max > 0 ? Math.abs(x.kg) / max : 0 }));
}

/** После какой колонки дня — граница недели: суббота, за которой есть ещё дни. */
export const weekEnds = (days: readonly { weekday: number }[]) => days.map((d, i) => d.weekday >= 5 && i < days.length - 1);

/** Тонны для метрик: один знак после запятой, ноль — «0» (а не «·», как в клетке календаря). */
export function tonsValue(kg: number | null | undefined): string {
  if (kg == null) return "—";
  if (Math.abs(kg) < 0.05) return "0";
  return (kg / 1000).toLocaleString("ru-RU", { minimumFractionDigits: 1, maximumFractionDigits: 1 }).replace(/ /g, " ");
}

/**
 * Календарь для вставки в Excel: шапка (уже переведённая: «Дилер», дни, «Факт», «График», «План»), строки дилеров (без мелких — как в итоге),
 * тонны с запятой; «Итого за день» — последней строкой.
 */
export function calendarTsv(
  header: { dealer: string; fact: string; schedule: string; plan: string; total: string },
  days: readonly { day: number; factKgLarge: number; planKgLarge: number }[],
  dealers: readonly (DealerLike & { calendarFactKg: number; calendarPlanKg: number; planKg: number | null })[],
  totals: { calendarFactKgLarge: number; calendarPlanKgLarge: number; planKg: number },
): string {
  const t = (kg: number | null | undefined) => (kg == null || Math.abs(kg) < 0.05 ? "" : (Math.round(kg / 100) / 10).toLocaleString("ru-RU", { useGrouping: false }));
  const rows = dealers.filter((d) => !d.small);
  return [
    [header.dealer, ...days.map((d) => String(d.day)), header.fact, header.schedule, header.plan].join("\t"),
    ...rows.map((r) => [r.name, ...days.map((d) => t(r.cells.find((c) => c.day === d.day)?.kg)), t(r.calendarFactKg), t(r.calendarPlanKg), t(r.planKg)].join("\t")),
    [header.total, ...days.map((d) => t(d.factKgLarge + d.planKgLarge)), t(totals.calendarFactKgLarge), t(totals.calendarPlanKgLarge), t(totals.planKg)].join("\t"),
  ].join("\n");
}
