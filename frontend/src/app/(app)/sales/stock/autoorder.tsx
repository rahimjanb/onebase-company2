"use client";

import { useEffect, useState } from "react";
import Link from "next/link";
import { ChevronUp, ClipboardList, Copy, FileText, Loader2, Minus, PackagePlus, Plus, RotateCcw, Truck } from "lucide-react";
import { Button, SearchInput } from "@/components/ui";
import { TopChip } from "@/components/sales/outstock";
import { tNow, useT } from "@/i18n/client";
import { useSalesAccess } from "@/components/sales/SalesAccess";
import { bff } from "@/lib/bff";
import { plural } from "@/lib/format";
import { date as dateText, kg, money, monthName, num } from "@/lib/sales/format";
import { WEEKDAYS, dayMonthOf, weekdayOf } from "@/lib/sales/shipments";
import type { AutoOrderItem, AutoOrderTransfer, AutoOrderView } from "@/lib/sales/types";

// Автозаказ на «Рек. остатке»: регион → рекомендуемый заказ в коробках (сервер, StockService.AutoOrderAsync) → правка коробок → акт
// приёма-передачи в Excel (сервер собирает его по коробкам, названия, единицы и цены — свои; остатков завода в акте нет). Правки держатся
// в браузере по региону. Заказ «по графику» (как в «Полевом контроле»): объём и день — ближайший рейс дилера по графику отгрузок, состав —
// тем же набором, что у рейса (ShipmentScheduleService); «по продажам» — до запаса на 15 дней.

const storageKey = "onebase.autoorder";
const unitKey = "onebase.autoorder.unit";
const modeKey = "onebase.autoorder.mode";
type Mode = "plan" | "sale";
type Edits = Record<string, Record<string, number>>;
type Show = "rec" | "all" | "edited";
type Unit = "kg" | "boxes" | "pieces" | "sum";

const units: { key: Unit; label: string; short: string }[] = [
  { key: "kg", label: "кг", short: "кг" },
  { key: "boxes", label: "коробки", short: "кор." },
  { key: "pieces", label: "штуки", short: "шт" },
  { key: "sum", label: "деньги", short: "сум" },
];

function loadUnit(): Unit {
  try {
    const saved = window.localStorage.getItem(unitKey);
    return units.some((u) => u.key === saved) ? (saved as Unit) : "kg";
  } catch {
    return "kg";
  }
}

function loadMode(): Mode {
  try {
    return window.localStorage.getItem(modeKey) === "sale" ? "sale" : "plan";
  } catch {
    return "plan";
  }
}

function saveMode(mode: Mode) {
  try {
    window.localStorage.setItem(modeKey, mode);
  } catch {
    // нет хранилища — режим только до перезагрузки
  }
}

function saveUnit(unit: Unit) {
  try {
    window.localStorage.setItem(unitKey, unit);
  } catch {
    // приватный режим — выбор живёт до перезагрузки страницы
  }
}

function loadEdits(): Edits {
  try {
    const raw = window.localStorage.getItem(storageKey);
    return raw ? (JSON.parse(raw) as Edits) : {};
  } catch {
    return {};
  }
}

function saveEdits(edits: Edits) {
  try {
    window.localStorage.setItem(storageKey, JSON.stringify(edits));
  } catch {
    // приватный режим — правки живут до перезагрузки страницы
  }
}

const today = () => {
  const d = new Date();
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, "0")}-${String(d.getDate()).padStart(2, "0")}`;
};

const qtyOf = (it: AutoOrderItem, boxes: number) => Math.round(boxes * it.unitsPerBox * 1000) / 1000;
const kgOf = (it: AutoOrderItem, boxes: number) => boxes * (it.boxKg ?? 0);
const sumOf = (it: AutoOrderItem, boxes: number) => (it.price ? Math.round(qtyOf(it, boxes) * it.price) : 0);
// Для вставки в Excel: дробь с запятой, без разделителя тысяч — как ждёт русская и узбекская локаль.
const cellNum = (n: number) => n.toLocaleString("ru-RU", { useGrouping: false, maximumFractionDigits: 3 });
const qtyText = (it: AutoOrderItem, q: number) => num(q, it.unit === "кг" && q % 1 ? 1 : 0);

/** Килограммы строки в выбранной единице: коробки — по весу коробки, штуки — единицы Linko (шт или кг), деньги — по цене прайса. */
function kgIn(it: AutoOrderItem, kgValue: number | null | undefined, unit: Unit): number | null {
  if (kgValue == null) return null;
  if (unit === "kg") return kgValue;
  if (!it.boxKg) return null;
  return boxesIn(it, kgValue / it.boxKg, unit);
}

/** Коробки строки в выбранной единице. */
function boxesIn(it: AutoOrderItem, boxes: number, unit: Unit): number | null {
  if (unit === "boxes") return boxes;
  if (unit === "kg") return it.boxKg ? boxes * it.boxKg : null;
  const quantity = boxes * it.unitsPerBox;
  return unit === "pieces" ? quantity : it.price ? quantity * it.price : null;
}

/** Число в единице; у штук — с единицей Linko строки (весовой товар считается в кг). */
function UnitValue({ it, value, unit, suffix = false }: { it: AutoOrderItem; value: number | null; unit: Unit; suffix?: boolean }) {
  const t = useT();
  if (value == null) return <>—</>;
  const text =
    unit === "sum" ? money(value, t) : unit === "boxes" ? num(value, Math.abs(value) < 10 && value % 1 ? 1 : 0) : unit === "pieces" ? qtyText(it, value) : kg(value);
  const label = unit === "pieces" ? t(it.unit) : suffix ? t(units.find((u) => u.key === unit)!.short) : null;
  return (
    <>
      {text}
      {label && <span className="text-ink-3"> {label}</span>}
    </>
  );
}

/** Карточка «Автозаказ» над таблицей «Рек. остатка»: свёрнута до «Собрать заказ». */
export function AutoOrder({ initialRegion }: { initialRegion: string | null }) {
  const t = useT();
  const [open, setOpen] = useState(false);
  const [region, setRegion] = useState<string | null>(initialRegion);
  const [view, setView] = useState<AutoOrderView | null>(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    if (!open) return;
    let alive = true;
    setLoading(true);
    setError(null);
    bff<AutoOrderView>(`sales/stock/autoorder${region ? `?region=${encodeURIComponent(region)}` : ""}`)
      .then((v) => alive && setView(v))
      .catch((e: Error) => alive && setError(e.message))
      .finally(() => alive && setLoading(false));
    return () => {
      alive = false;
    };
  }, [open, region]);

  return (
    <section className="mt-6 rounded-xl border border-line bg-surface">
      <div className="flex flex-wrap items-center gap-3 px-4 py-3.5 sm:px-5">
        <span className="flex size-10 shrink-0 items-center justify-center rounded-lg bg-accent-soft text-accent">
          <ClipboardList className="size-5" aria-hidden />
        </span>
        <div className="min-w-0 flex-1">
          <h2 className="text-base font-semibold text-ink">{t("Автозаказ")}</h2>
          <p className="text-xs text-ink-3">{t("Заказ на склад региона в коробках: рекомендация, ваша правка и акт приёма-передачи в Excel")}</p>
        </div>
        {open ? (
          <Button size="sm" onClick={() => setOpen(false)}>
            <ChevronUp className="size-3.5" />
            {t("Свернуть")}
          </Button>
        ) : (
          <Button size="sm" variant="primary" onClick={() => setOpen(true)}>
            <PackagePlus className="size-3.5" />
            {t("Собрать заказ")}
          </Button>
        )}
      </div>
      {open && (
        <div className="border-t border-line">
          {error && <p className="mx-4 mt-4 rounded-lg bg-bad-soft px-3 py-2 text-sm text-bad sm:mx-5">{error}</p>}
          {!view && loading && (
            <div className="flex items-center gap-2 px-4 py-6 text-sm text-ink-3 sm:px-5">
              <Loader2 className="size-4 animate-spin" />
              {t("Загрузка…")}
            </div>
          )}
          {view && <AutoOrderPanel key={view.regionId} view={view} loading={loading} onRegion={setRegion} />}
        </div>
      )}
    </section>
  );
}

function AutoOrderPanel({ view, loading, onRegion }: { view: AutoOrderView; loading: boolean; onRegion: (id: string) => void }) {
  const { canExport } = useSalesAccess();
  const t = useT();
  const [edits, setEdits] = useState<Edits>(loadEdits);
  const [date, setDate] = useState(today);
  const [show, setShow] = useState<Show>("rec");
  const [query, setQuery] = useState("");
  const [unit, setUnitState] = useState<Unit>(loadUnit);
  const setUnit = (u: Unit) => {
    setUnitState(u);
    saveUnit(u);
  };
  const unitShort = t(units.find((u) => u.key === unit)!.short);
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<{ text: string; ok: boolean } | null>(null);
  const [mode, setModeState] = useState<Mode>(loadMode);
  const setMode = (m: Mode) => {
    setModeState(m);
    saveMode(m);
  };
  // «По графику» — коробки состава ближайшего рейса; рейса нет — по продажам.
  const planOn = mode === "plan" && !!view.trip;
  const recOf = (it: AutoOrderItem) => (planOn ? (view.trip!.boxes[String(it.productId)] ?? 0) : it.recBoxes);
  const mine = edits[view.regionId] ?? {};
  const boxesOf = (it: AutoOrderItem) => mine[String(it.productId)] ?? recOf(it);
  const edited = (it: AutoOrderItem) => mine[String(it.productId)] !== undefined && mine[String(it.productId)] !== recOf(it);

  const update = (change: (region: Record<string, number>) => Record<string, number> | null) =>
    setEdits((e) => {
      const region = change({ ...(e[view.regionId] ?? {}) });
      const next = { ...e };
      if (region && Object.keys(region).length > 0) next[view.regionId] = region;
      else delete next[view.regionId];
      saveEdits(next);
      return next;
    });

  const setBoxes = (it: AutoOrderItem, boxes: number) =>
    update((r) => ({ ...r, [String(it.productId)]: Math.min(1_000_000, Math.max(0, Math.round(boxes) || 0)) }));
  const resetRow = (it: AutoOrderItem) =>
    update((r) => {
      delete r[String(it.productId)];
      return r;
    });
  const resetAll = () => update(() => null);

  const editedCount = view.items.filter(edited).length;
  const recCount = view.items.filter((it) => recOf(it) > 0).length;
  const rows = view.items.filter((it) => (show === "all" ? true : show === "edited" ? edited(it) : recOf(it) > 0 || boxesOf(it) > 0));
  const needle = query.trim().toLowerCase();
  const visible = needle ? rows.filter((it) => `${it.name} ${it.code ?? ""} ${it.category}`.toLowerCase().includes(needle)) : rows;
  // Итоги — по всем позициям региона с коробками, а не только по видимым после поиска.
  const picked = view.items.map((it) => ({ it, boxes: boxesOf(it) })).filter((x) => x.boxes > 0);
  const totals = picked.reduce((a, x) => ({ boxes: a.boxes + x.boxes, kg: a.kg + kgOf(x.it, x.boxes), sum: a.sum + sumOf(x.it, x.boxes) }), { boxes: 0, kg: 0, sum: 0 });

  const flash = (text: string, ok = true) => {
    setMessage({ text, ok });
    setTimeout(() => setMessage(null), 3000);
  };

  const copy = async () => {
    const lines = [
      [t("Наименование"), t("Коробки"), t("Ед. изм."), t("Количество"), t("Вес, кг"), t("Цена, сум"), t("Сумма, сум")].join("\t"),
      ...picked.map(({ it, boxes }) => [it.name, boxes, it.unit, cellNum(qtyOf(it, boxes)), cellNum(kgOf(it, boxes)), it.price ?? "", sumOf(it, boxes) || ""].join("\t")),
    ];
    try {
      await navigator.clipboard.writeText(lines.join("\n"));
      flash(t("Таблица скопирована — вставьте в Excel"));
    } catch {
      flash(t("Не удалось скопировать"), false);
    }
  };

  const download = async () => {
    if (picked.length === 0) {
      flash(t("В заказе нет ни одной коробки"), false);
      return;
    }

    setBusy(true);
    const [y, m, d] = date.split("-");
    const name = `${t("Акт приёма-передачи")} ${view.regionName} ${d}.${m}.${y}`.replace(/[\\/:*?"<>|«»]/g, " ").replace(/\s+/g, " ").trim();
    try {
      const response = await fetch(`/bff/api/sales/stock/autoorder/act/${encodeURIComponent(name)}.xlsx`, {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ regionId: view.regionId, date, lines: picked.map(({ it, boxes }) => ({ productId: it.productId, boxes })) }),
      });
      if (!response.ok) {
        const text = await response.text();
        let error = text;
        try {
          const json = JSON.parse(text);
          error = json.error ?? json.detail ?? json.title ?? text;
        } catch {
          // не JSON
        }
        throw new Error(response.status === 403 ? tNow("Недостаточно прав.") : error ? tNow(error) : tNow("Ошибка {status}", { status: response.status }));
      }

      const url = URL.createObjectURL(await response.blob());
      const a = Object.assign(document.createElement("a"), { href: url, download: `${name}.xlsx` });
      document.body.append(a);
      a.click();
      a.remove();
      setTimeout(() => URL.revokeObjectURL(url), 10_000);
    } catch (e) {
      flash(
        e instanceof TypeError
          ? t("Нет связи с сервером OneBase — ответ не пришёл. Обновите страницу и проверьте, не выполнилось ли действие, затем повторите.")
          : (e as Error).message,
        false,
      );
    } finally {
      setBusy(false);
    }
  };

  const shows: { key: Show; label: string; count: number }[] = [
    { key: "rec", label: t("Рекомендованные"), count: recCount },
    { key: "all", label: t("Все товары"), count: view.items.length },
    { key: "edited", label: t("Изменённые"), count: editedCount },
  ];
  const caption = "mb-1.5 block text-xs font-medium text-ink-2";
  const control = "h-10 w-full rounded-lg border border-line bg-surface px-3 text-sm text-ink focus:border-accent focus:outline-none focus:ring-2 focus:ring-accent/20 max-lg:h-11";
  const th = "whitespace-nowrap px-3 py-2 text-[11px] font-semibold uppercase tracking-wide text-ink-3";
  const td = "px-3 py-2.5 align-middle";
  const step = "flex size-8 items-center justify-center rounded-md border border-line text-ink-2 hover:bg-muted disabled:opacity-40 max-lg:size-10";
  return (
    <>
      <div className="grid grid-cols-1 gap-3 px-4 pt-4 sm:grid-cols-2 sm:px-5 lg:grid-cols-[minmax(180px,220px)_170px_auto_auto] lg:items-end 2xl:grid-cols-[minmax(180px,220px)_170px_auto_auto_minmax(200px,1fr)]">
        <label className="block">
          <span className={caption}>{t("Склад региона")}</span>
          <select value={view.regionId} onChange={(e) => onRegion(e.target.value)} className={`${control} font-medium`}>
            {view.regions.map((r) => (
              <option key={r.id} value={r.id}>
                {r.name}
              </option>
            ))}
          </select>
        </label>
        <label className="block">
          <span className={caption}>{t("Дата акта")}</span>
          <input type="date" value={date} onChange={(e) => setDate(e.target.value || date)} className={control} />
        </label>
        <div className="min-w-0">
          <span className={caption}>{t("Показать")}</span>
          <div className="no-scrollbar flex max-w-full overflow-x-auto rounded-lg border border-line text-sm" role="group">
            {shows.map((s) => (
              <button
                key={s.key}
                type="button"
                onClick={() => setShow(s.key)}
                aria-pressed={show === s.key}
                disabled={s.key === "edited" && s.count === 0 && show !== "edited"}
                className={`flex h-10 shrink-0 items-center gap-1.5 whitespace-nowrap px-3 disabled:opacity-40 max-lg:h-11 ${show === s.key ? "bg-accent text-white" : "bg-surface text-ink hover:bg-muted"}`}
              >
                {s.label}
                <span className={`rounded-full px-1.5 text-[11px] tabular-nums ${show === s.key ? "bg-white/20" : "bg-muted text-ink-3"}`}>{num(s.count)}</span>
              </button>
            ))}
          </div>
        </div>
        <div className="min-w-0">
          <span className={caption}>{t("Единицы")}</span>
          <div
            className="no-scrollbar flex max-w-full overflow-x-auto rounded-lg border border-line text-sm"
            role="group"
            title={t("Остатки завода и склада и рекомендация: кг, коробки (по весу коробки), штуки (единицы Linko) или деньги (по прайсу)")}
          >
            {units.map((u) => (
              <button
                key={u.key}
                type="button"
                onClick={() => setUnit(u.key)}
                aria-pressed={unit === u.key}
                className={`flex h-10 shrink-0 items-center whitespace-nowrap px-3 max-lg:h-11 ${unit === u.key ? "bg-accent text-white" : "bg-surface text-ink hover:bg-muted"}`}
              >
                {t(u.label)}
              </button>
            ))}
          </div>
        </div>
        <div className="sm:col-span-2 lg:col-span-4 2xl:col-span-1">
          <span className={caption}>{t("Поиск")}</span>
          <SearchInput value={query} onChange={(e) => setQuery(e.target.value)} placeholder={t("Название, код или категория")} />
        </div>
      </div>

      <div className="mx-4 mt-4 grid grid-cols-2 gap-3 rounded-lg bg-muted px-4 py-3 sm:mx-5 sm:flex sm:flex-wrap sm:items-center sm:gap-x-8">
        <Fact label={t("Позиций")} value={num(picked.length)} />
        <Fact label={t("Коробок")} value={num(totals.boxes)} />
        <Fact label={t("Вес")} value={`${kg(totals.kg)} ${t("кг")}`} />
        <Fact label={t("Сумма")} value={`${money(totals.sum, t)} ${t("сум")}`} />
        {loading && <Loader2 className="size-4 animate-spin text-ink-3" />}
        {editedCount > 0 && (
          <div className="col-span-2 flex flex-wrap items-center gap-2 text-xs sm:ml-auto">
            <span className="rounded-full bg-accent-soft px-2.5 py-1 font-medium text-accent-strong">
              {t("Изменено вручную: {n}", { n: num(editedCount) })}
            </span>
            <button type="button" onClick={resetAll} className="inline-flex items-center gap-1 font-medium text-accent hover:underline max-lg:min-h-11">
              <RotateCcw className="size-3.5" />
              {t("Вернуть рекомендацию")}
            </button>
          </div>
        )}
      </div>

      <TripInfo view={view} mode={mode} onMode={setMode} />
      <DealerReservation view={view} />

      <div className="mt-3 max-h-[600px] overflow-auto">
        <table className="w-full min-w-max border-collapse text-sm">
          <thead className="sticky top-0 z-[2] bg-surface-solid shadow-[inset_0_-1px_0_var(--color-line)]">
            <tr>
              <th className={`${th} sticky left-0 z-[1] bg-surface-solid pl-4 text-left sm:pl-5`}>{t("Товар")}</th>
              <th
                className={`${th} text-right max-lg:hidden`}
                title={t("Доступно на складе завода: остаток минус бронь (подтверждённые перемещения к дилерам, которые ещё не отданы). В акт не попадает.")}
              >
                {t("Завод, доступно, {unit}", { unit: unitShort })}
              </th>
              <th
                className={`${th} text-right max-lg:hidden`}
                title={t("Доступно на складе региона: остаток минус бронь (подтверждённые перемещения со склада, которые ещё не отданы); от него считается рекомендация")}
              >
                {t("Склад, доступно, {unit}", { unit: unitShort })}
              </th>
              <th
                className={`${th} text-right max-lg:hidden`}
                title={t("Бронь дилера: товар подтверждённых перемещений на склад региона — уже забронирован для дилера на заводе и ещё не отдан. Рекомендация уменьшена на неё.")}
              >
                {t("Бронь дилера, {unit}", { unit: unitShort })}
              </th>
              <th className={`${th} text-right max-lg:hidden`}>{t("Рекомендация")}</th>
              <th className={`${th} text-center`}>{t("Коробки")}</th>
              <th className={`${th} text-right`}>{t("Количество")}</th>
              <th className={`${th} text-right`}>{t("Вес, кг")}</th>
              <th className={`${th} text-right`}>{t("Цена, сум")}</th>
              <th className={`${th} pr-4 text-right sm:pr-5`}>{t("Сумма, сум")}</th>
            </tr>
          </thead>
          <tbody>
            {visible.length === 0 && (
              <tr>
                <td colSpan={10} className="px-4 py-8 text-center text-sm text-ink-3">
                  {needle
                    ? t("Ничего не найдено")
                    : show === "edited"
                      ? t("Правок пока нет")
                      : t("Рекомендованного заказа нет — откройте «Все товары», чтобы добавить вручную")}
                </td>
              </tr>
            )}
            {visible.map((it) => {
              const boxes = boxesOf(it);
              const changed = edited(it);
              const bg = changed ? "bg-accent-soft" : "bg-surface-solid";
              return (
                <tr key={it.productId} className={`group/row border-b border-line ${changed ? "bg-accent-soft" : "hover:bg-muted"}`}>
                  <td className={`${td} sticky left-0 z-[1] pl-4 sm:pl-5 ${bg} ${changed ? "shadow-[inset_3px_0_0_var(--color-accent)]" : "group-hover/row:bg-muted-solid"}`}>
                    <span className="block min-w-[220px] max-w-[360px] max-lg:min-w-0 max-lg:max-w-[44vw]">
                      <span className={`block whitespace-normal font-medium ${boxes ? "text-ink" : "text-ink-2"}`}>
                        {it.name} {it.top && <TopChip />}
                      </span>
                      <span className="block text-xs text-ink-3">
                        {[it.code ? t("код {code}", { code: it.code }) : null, t(it.category), t("{n} {unit} в коробке", { n: num(it.unitsPerBox, 3), unit: t(it.unit) })]
                          .filter(Boolean)
                          .join(" · ")}
                      </span>
                      <span className="block text-xs text-ink-3 lg:hidden">
                        <Stock it={it} unit={unit} inline />
                      </span>
                    </span>
                  </td>
                  <td className={`${td} text-right tabular-nums max-lg:hidden`}>
                    <Factory it={it} unit={unit} />
                  </td>
                  <td className={`${td} text-right tabular-nums max-lg:hidden`}>
                    <Stock it={it} unit={unit} />
                  </td>
                  <td className={`${td} text-right tabular-nums max-lg:hidden`}>
                    {it.dealerReservedKg > 0 ? (
                      <span className="font-medium text-accent-strong" title={t("Подтверждено на склад региона {kg} кг — рекомендация уменьшена на эту бронь", { kg: kg(it.dealerReservedKg) })}>
                        <UnitValue it={it} value={kgIn(it, it.dealerReservedKg, unit)} unit={unit} />
                      </span>
                    ) : (
                      <span className="text-ink-3">—</span>
                    )}
                  </td>
                  <td className={`${td} text-right tabular-nums max-lg:hidden`}>
                    <Recommendation it={it} rec={recOf(it)} unit={unit} changed={changed} onReset={() => resetRow(it)} />
                  </td>
                  <td className={td}>
                    {/* На телефоне колонки «Рекомендация» нет — она под полем, чтобы коробки были видны без прокрутки вбок. */}
                    <div className="flex items-center justify-center gap-1">
                      <button type="button" className={step} onClick={() => setBoxes(it, boxes - 1)} disabled={boxes <= 0} aria-label={t("Меньше на коробку")}>
                        <Minus className="size-3.5" />
                      </button>
                      <input
                        type="number"
                        min={0}
                        step={1}
                        inputMode="numeric"
                        value={boxes || ""}
                        placeholder="0"
                        onChange={(e) => setBoxes(it, Number(e.target.value))}
                        aria-label={t("Коробок: {name}", { name: it.name })}
                        className="h-8 w-16 rounded-md border border-line bg-surface px-1 text-center font-semibold tabular-nums text-ink [appearance:textfield] focus:border-accent focus:outline-none focus:ring-2 focus:ring-accent/20 max-lg:h-10 [&::-webkit-inner-spin-button]:appearance-none [&::-webkit-outer-spin-button]:appearance-none"
                      />
                      <button type="button" className={step} onClick={() => setBoxes(it, boxes + 1)} aria-label={t("Больше на коробку")}>
                        <Plus className="size-3.5" />
                      </button>
                    </div>
                    <div className="mt-1 text-center text-xs lg:hidden">
                      <Recommendation it={it} rec={recOf(it)} unit={unit} changed={changed} onReset={() => resetRow(it)} short />
                    </div>
                  </td>
                  <td className={`${td} whitespace-nowrap text-right tabular-nums`}>
                    {boxes ? (
                      <>
                        {qtyText(it, qtyOf(it, boxes))} <span className="text-ink-3">{t(it.unit)}</span>
                      </>
                    ) : (
                      <span className="text-ink-3">—</span>
                    )}
                  </td>
                  <td className={`${td} text-right tabular-nums`}>
                    {boxes ? kg(kgOf(it, boxes)) : <span className="text-ink-3">—</span>}
                    {boxes > 0 && it.factoryFreeKg != null && kgOf(it, boxes) > it.factoryFreeKg + 0.001 && (
                      <span
                        className="block whitespace-nowrap text-[11px] font-medium text-warn"
                        title={t("Остаток завода {stock} кг, из них в брони {reserved} кг", { stock: kg(it.factoryKg), reserved: kg((it.factoryKg ?? 0) - it.factoryFreeKg) })}
                      >
                        {t("на заводе доступно {n} кг", { n: kg(it.factoryFreeKg) })}
                      </span>
                    )}
                  </td>
                  <td className={`${td} text-right tabular-nums text-ink-2`}>
                    {it.price ? num(it.price) : <span title={t("Товара нет в прайсе «{priceList}»", { priceList: view.priceList ?? "" })}>—</span>}
                  </td>
                  <td className={`${td} pr-4 text-right font-semibold tabular-nums sm:pr-5`}>{boxes && it.price ? num(sumOf(it, boxes)) : <span className="font-normal text-ink-3">—</span>}</td>
                </tr>
              );
            })}
          </tbody>
        </table>
      </div>

      <div className="flex flex-wrap items-center gap-3 border-t border-line px-4 py-3.5 sm:px-5">
        <p className="min-w-0 flex-1 text-xs leading-relaxed text-ink-3 max-lg:basis-full">
          {t("Рекомендация — заказ, который доводит доступный остаток склада (остаток − бронь: подтверждённые перемещения со склада, которые ещё не отданы) до запаса на {days} дн. продаж, минус бронь дилера (подтверждённые перемещения на склад региона), в целых коробках. Цена — прайс «{priceList}».", {
            days: view.coverDays,
            priceList: view.priceList ?? "Дилерга кириш нарх",
          })}
          {view.withoutBox > 0 && ` ${t("Без веса коробки и потому без автозаказа: {n} {products}.", { n: num(view.withoutBox), products: t(plural(view.withoutBox, ["товар", "товара", "товаров"])) })}`}
        </p>
        {message && <span className={`text-xs font-medium ${message.ok ? "text-ok" : "text-bad"}`}>{message.text}</span>}
        <div className="flex gap-2 max-sm:w-full max-sm:flex-col-reverse">
          <Button onClick={copy} className="max-sm:w-full">
            <Copy className="size-4" />
            {t("Копировать для Excel")}
          </Button>
          {/* Акт — выгрузка Excel: только с правом «Выгрузки Excel». */}
          {canExport && (
            <Button variant="primary" onClick={download} disabled={busy} className="max-sm:w-full">
              {busy ? <Loader2 className="size-4 animate-spin" /> : <FileText className="size-4" />}
              {t("Акт приёма-передачи")}
              <span className="rounded bg-white/20 px-1.5 py-px text-[10px] font-semibold uppercase">Excel</span>
            </Button>
          )}
        </div>
      </div>
    </>
  );
}

/**
 * Доступно на складе региона — остаток минус бронь (от него — рекомендация); остаток и бронь — в подсказке. inline — строкой под названием
 * на телефоне (там же доступное на заводе: колонки «Завод» на телефоне нет).
 */
function Stock({ it, unit, inline = false }: { it: AutoOrderItem; unit: Unit; inline?: boolean }) {
  const t = useT();
  const free = it.freeKg ?? it.stockKg;
  const v = (value: number | null | undefined) => <UnitValue it={it} value={kgIn(it, value, unit)} unit={unit} suffix={inline} />;
  if (inline) {
    return (
      <>
        {t("доступно на складе")} {v(free)}
        {it.factoryKg != null && (
          <>
            {" "}
            · {t("на заводе")} {v(it.factoryFreeKg ?? it.factoryKg)}
          </>
        )}
        {it.dealerReservedKg > 0 && (
          <>
            {" "}
            · <span className="font-medium text-accent-strong">{t("бронь дилера")} {v(it.dealerReservedKg)}</span>
          </>
        )}
      </>
    );
  }

  return (
    <span className={free > 0 ? "text-ink" : "text-ink-3"} title={t("Остаток {stock} кг, бронь {reserved} кг", { stock: kg(it.stockKg), reserved: kg(it.reservedKg) })}>
      {free > 0 ? v(free) : "0"}
    </span>
  );
}

/** Доступно на складе завода — остаток минус бронь: сколько можно отгрузить; остаток и бронь — в подсказке. В акт не попадает. */
function Factory({ it, unit }: { it: AutoOrderItem; unit: Unit }) {
  const t = useT();
  if (it.factoryKg == null) return <span className="text-ink-3" title={t("Остаток завода не загружен")}>—</span>;
  const free = it.factoryFreeKg ?? it.factoryKg;
  return (
    <span className={free > 0 ? "text-ink" : "text-ink-3"} title={t("Остаток {stock} кг, бронь {reserved} кг", { stock: kg(it.factoryKg), reserved: kg(it.factoryKg - free) })}>
      {free > 0 ? <UnitValue it={it} value={kgIn(it, free, unit)} unit={unit} /> : "0"}
    </span>
  );
}

/**
 * Рекомендация строки — в коробках или в выбранной единице; после правки — ссылка, возвращающая её. short — подпись под полем на
 * телефоне (там всегда коробки: поле рядом — в коробках).
 */
function Recommendation({ it, rec, unit, changed, onReset, short = false }: { it: AutoOrderItem; rec: number; unit: Unit; changed: boolean; onReset: () => void; short?: boolean }) {
  const t = useT();
  const boxes = rec ? t("{n} кор.", { n: num(rec) }) : short ? "0" : "—";
  const value = !rec || unit === "boxes" ? boxes : <UnitValue it={it} value={boxesIn(it, rec, unit)} unit={unit} suffix />;
  if (changed) {
    return (
      <button type="button" onClick={onReset} title={t("Вернуть рекомендацию")} className="inline-flex items-center gap-1 text-xs font-medium text-accent hover:underline max-lg:min-h-8">
        <RotateCcw className="size-3" />
        {short ? t("рек. {n}", { n: boxes }) : rec ? value : "0"}
      </button>
    );
  }

  return <span className="text-ink-3">{short ? (rec ? t("рек. {n}", { n: boxes }) : null) : value}</span>;
}

/**
 * Бронь дилера — подтверждённые в Linko и ещё не отданные перемещения на склад региона: сколько товара уже забронировано для дилера на
 * заводе и какими документами. Рекомендация уже уменьшена на неё (сервер).
 */
function DealerReservation({ view }: { view: AutoOrderView }) {
  const t = useT();
  const docs: AutoOrderTransfer[] = view.dealerTransfers ?? [];
  const total = docs.reduce((a, d) => a + d.weightKg, 0);
  if (docs.length === 0) {
    return (
      <p className="mx-4 mt-3 text-xs text-ink-3 sm:mx-5">
        {t("Бронь дилера: подтверждённых перемещений на склад «{region}» нет.", { region: view.regionName })}
      </p>
    );
  }

  return (
    <div className="mx-4 mt-3 rounded-lg border border-accent/30 bg-accent-soft px-4 py-3 text-sm sm:mx-5">
      <div className="flex flex-wrap items-baseline gap-x-2 gap-y-1">
        <span className="font-semibold text-ink">{t("Бронь дилера")}</span>
        <span className="font-semibold tabular-nums text-accent-strong">
          {kg(total)} {t("кг")}
        </span>
        <span className="text-xs text-ink-3">
          {t("подтверждено в Linko на склад «{region}», ещё не отдано — рекомендация уже уменьшена на эту бронь", { region: view.regionName })}
        </span>
      </div>
      <ul className="mt-1.5 flex flex-wrap gap-x-4 gap-y-1 text-xs text-ink-2">
        {docs.map((d) => (
          <li key={d.id} className="tabular-nums">
            {t("№{n} от {date}", { n: d.number ?? String(d.id), date: dateText(d.date) })} · {d.from} → {view.regionName} ·{" "}
            <span className="font-medium text-ink">{d.weightKg > 0 ? `${kg(d.weightKg)} ${t("кг")}` : t("без веса")}</span>
          </li>
        ))}
      </ul>
    </div>
  );
}

/**
 * Заказ «по графику» или «по продажам»: ближайший рейс дилера региона по графику отгрузок — день, вес, нехватка до 15 дней, запас дилера
 * сейчас и после рейса, план и рейсы месяца; недогруз к рейсу с причинами; запас после рейса больше месяца — красным. Региона нет в графике
 * или рейсов нет — заказ по продажам и почему.
 */
function TripInfo({ view, mode, onMode }: { view: AutoOrderView; mode: Mode; onMode: (m: Mode) => void }) {
  const t = useT();
  const trip = view.trip;
  if (!trip) {
    return (
      <p className="mx-4 mt-3 text-xs text-ink-3 sm:mx-5">
        {view.tripMissing === "noTrips"
          ? t("У «{region}» рейсов по графику впереди нет — заказ по продажам.", { region: view.regionName })
          : t("Региона «{region}» нет в графике отгрузок постоянных дилеров — заказ по продажам.", { region: view.regionName })}{" "}
        <Link href="/sales/primary/schedule" className="font-medium text-accent hover:underline">
          {t("График отгрузок")}
        </Link>
      </p>
    );
  }

  const day = `${t(WEEKDAYS[weekdayOf(trip.date)])} ${dayMonthOf(trip.date)}`;
  const cover = (v: number | null) => (v == null ? "—" : num(v));
  const seg = (m: Mode, label: string) => (
    <button
      type="button"
      onClick={() => onMode(m)}
      aria-pressed={mode === m}
      className={`h-8 px-3 text-xs font-medium ${mode === m ? "bg-accent text-white" : "bg-surface text-ink hover:bg-muted"}`}
    >
      {label}
    </button>
  );
  const parts = [
    trip.shortFactoryKg >= 1 && t("нет на заводе {kg} кг", { kg: kg(trip.shortFactoryKg) }),
    trip.cutByTruck && trip.truckMaxKg && t("урезано до макс. машины {kg} кг", { kg: kg(trip.truckMaxKg) }),
    trip.shortEnoughKg >= 1 && t("{kg} кг — дилеру хватает запаса (нехватка до {days} дн. {need} кг)", { kg: kg(trip.shortEnoughKg), days: view.coverDays, need: kg(trip.needKg) }),
  ].filter(Boolean);
  return (
    <div className={`mx-4 mt-3 flex flex-wrap items-center gap-x-4 gap-y-2 rounded-lg px-4 py-3 text-sm sm:mx-5 ${trip.tooMuch ? "bg-bad-soft" : "bg-muted"}`}>
      <span className="inline-flex items-center gap-2 text-xs text-ink-2">
        {t("Заказ:")}
        <span className="inline-flex overflow-hidden rounded-lg border border-line" role="group">
          {seg("plan", t("по графику"))}
          {seg("sale", t("по продажам"))}
        </span>
      </span>
      <span className="inline-flex items-center gap-1.5 text-ink">
        <Truck className="size-4 text-accent" aria-hidden />
        {t("Ближайший рейс по графику ({dealer}): {day} — {kg} кг", { dealer: trip.dealer, day, kg: kg(trip.planKg) })}
      </span>
      <span className="text-xs text-ink-3">
        {t("по продажам на {days} дн. нужно {need} кг · запас дилера сейчас {now} дн., после рейса ≈ {after} дн.", {
          days: view.coverDays,
          need: kg(trip.needKg),
          now: cover(trip.coverNow),
          after: cover(trip.coverAfter),
        })}
        {trip.monthPlanKg != null &&
          ` · ${t("план месяца {plan}{avg}, факт {fact}, осталось {rest} кг на {trips} рейс.", {
            plan: kg(trip.monthPlanKg),
            avg: trip.planIsAverage
              ? ` (${t("сред. 6 мес.")})`
              : trip.planSource === "lastPlan" && trip.planFromMonth
                ? ` (${t("план за {month}", { month: monthName(trip.planFromMonth, t) })})`
                : "",
            fact: kg(trip.monthFactKg),
            rest: kg(trip.monthRestKg),
            trips: num(trip.tripsLeft),
          })}`}
      </span>
      {trip.tooMuch && (
        <b className="text-bad">
          {t("⚠ после рейса запас {after} дн. — больше месяца. По продажам было бы ≈ {sale} дн.: уточнить объём с РМ", { after: cover(trip.coverAfter), sale: cover(trip.coverAfterSale) })}
        </b>
      )}
      {trip.shortKg > 0 && (
        <b className="text-warn">
          {t("Недогруз {kg} кг ({pct}) к рейсу по графику: {why}", {
            kg: kg(trip.shortKg),
            pct: `${num((trip.shortKg / Math.max(1, trip.planKg)) * 100)}%`,
            why: parts.join("; ") || "—",
          })}
        </b>
      )}
      {!trip.factoryChecked && <span className="text-xs text-ink-3">{t("рейс дальше ближайших дней — состав без учёта остатка завода")}</span>}
    </div>
  );
}

function Fact({ label, value }: { label: string; value: string }) {
  return (
    <div className="min-w-0">
      <div className="text-[10px] font-medium uppercase tracking-[0.08em] text-ink-3">{label}</div>
      <div className="text-base font-semibold tabular-nums text-ink">{value}</div>
    </div>
  );
}
