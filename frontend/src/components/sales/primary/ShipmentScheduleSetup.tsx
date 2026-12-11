"use client";

import Link from "next/link";
import { useState } from "react";
import { Loader2, Plus, RotateCcw, Save, Trash2 } from "lucide-react";
import { useT } from "@/i18n/client";
import { Alert, Note } from "@/components/sales/bits";
import { Button } from "@/components/ui";
import { bff } from "@/lib/bff";
import { num } from "@/lib/sales/format";
import { CYCLE_WEEKS, WEEKDAYS, WORK_DAYS, dayMonthOf, slotOf, toggleSlot, toggleWeekday } from "@/lib/sales/shipments";
import type { ShipmentScheduleSetup, ShipmentScheduleSetupRow } from "@/lib/sales/types";
import { slotsText } from "./ShipmentSchedule";

// Правка графика отгрузок: строка — постоянный дилер (подпись как в файле графика), контрагент первички (регион дилера, прямой клиент завода
// или склад вне справочника регионов), дни машин в 4-недельном цикле Пн–Сб, машина мин–макс в тоннах. Сохраняется целиком (PUT); проверки —
// на сервере, ошибка приходит текстом.

type Row = {
  key: string;
  id: string | null;
  name: string;
  counterparty: string;
  slots: number[];
  min: string;
  max: string;
  car: string;
  isActive: boolean;
  binding: ShipmentScheduleSetupRow["binding"] | null;
  partyName: string | null;
};

const tonsText = (kg: number | null) => (kg == null ? "" : String(Math.round((kg / 1000) * 10) / 10).replace(".", ","));
const kgOf = (text: string) => {
  const v = Number(text.replace(",", ".").trim());
  return text.trim() === "" || !Number.isFinite(v) || v <= 0 ? null : Math.round(v * 1000);
};

const toRows = (setup: ShipmentScheduleSetup): Row[] =>
  setup.rows.map((r) => ({
    key: r.id,
    id: r.id,
    name: r.name,
    counterparty: r.counterparty,
    slots: r.slots,
    min: tonsText(r.truckMinKg),
    max: tonsText(r.truckMaxKg),
    car: r.car ?? "",
    isActive: r.isActive,
    binding: r.binding,
    partyName: r.partyName,
  }));

export function ShipmentScheduleSetupForm({ initial, canManage }: { initial: ShipmentScheduleSetup; canManage: boolean }) {
  const t = useT();
  const [setup, setSetup] = useState(initial);
  const [rows, setRows] = useState<Row[]>(() => toRows(initial));
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<{ text: string; ok: boolean } | null>(null);
  const [dirty, setDirty] = useState(false);

  const change = (key: string, patch: Partial<Row>) => {
    setRows((rs) => rs.map((r) => (r.key === key ? { ...r, ...patch, binding: patch.counterparty !== undefined ? null : r.binding } : r)));
    setDirty(true);
    setMessage(null);
  };
  const add = () => {
    setRows((rs) => [...rs, { key: `new-${Date.now()}`, id: null, name: "", counterparty: "", slots: [], min: "", max: "", car: "", isActive: true, binding: null, partyName: null }]);
    setDirty(true);
  };
  const remove = (key: string) => {
    setRows((rs) => rs.filter((r) => r.key !== key));
    setDirty(true);
  };
  const reset = () => {
    setRows(toRows(setup));
    setDirty(false);
    setMessage(null);
  };

  const save = async () => {
    setBusy(true);
    setMessage(null);
    try {
      const saved = await bff<ShipmentScheduleSetup>("sales/primary/schedule/setup", {
        method: "PUT",
        body: JSON.stringify({
          rows: rows.map((r) => ({
            id: r.id,
            name: r.name,
            counterparty: r.counterparty,
            slots: r.slots,
            truckMinKg: kgOf(r.min),
            truckMaxKg: kgOf(r.max),
            car: r.car,
            isActive: r.isActive,
          })),
        }),
      });
      setSetup(saved);
      setRows(toRows(saved));
      setDirty(false);
      setMessage({ text: t("График сохранён — рейсы и состав пересчитаны."), ok: true });
    } catch (e) {
      setMessage({ text: (e as Error).message, ok: false });
    } finally {
      setBusy(false);
    }
  };

  const groups: { kind: "region" | "client" | "stock"; label: string }[] = [
    { kind: "region", label: t("Регионы — склад дилера") },
    { kind: "client", label: t("Прямые клиенты завода") },
    { kind: "stock", label: t("Склады вне справочника регионов") },
  ];
  const known = new Set(setup.counterparties.map((c) => c.key));
  const input = "h-9 w-full rounded-lg border border-line bg-surface px-2 text-sm text-ink focus:border-accent focus:outline-none focus:ring-2 focus:ring-accent/20 disabled:bg-muted";
  const th = "whitespace-nowrap px-1.5 py-2 text-[11px] font-semibold uppercase tracking-wide text-ink-3";
  const anchor = setup.anchor;

  return (
    <>
      <Alert tone="info" className="mb-4">
        {t("Цикл — 4 недели Пн–Сб: 1-я неделя начинается с понедельника {date}, дальше цикл повторяется. Отметьте дни машин каждого дилера; вес рейса считается из плана первички месяца. Завод отгружает до {cap} т в день — дни сверх этого в календаре красные.", {
          date: dayMonthOf(anchor),
          cap: num(setup.dayCapKg / 1000),
        })}
      </Alert>

      <div className="overflow-x-auto rounded-xl border border-line bg-surface">
        <table className="w-full min-w-max border-collapse text-sm">
          <thead>
            <tr className="border-b border-line">
              <th className={`${th} text-left`} rowSpan={2}>
                {t("Дилер")}
              </th>
              <th className={`${th} text-left`} rowSpan={2}>
                {t("Контрагент первички")}
              </th>
              {Array.from({ length: CYCLE_WEEKS }, (_, w) => (
                <th key={w} colSpan={WORK_DAYS} className={`${th} border-l border-line text-center`}>
                  {t("{n}-я неделя", { n: w + 1 })}
                </th>
              ))}
              <th className={`${th} text-right`} rowSpan={2}>
                {t("Рейсов / 4 нед.")}
              </th>
              <th className={`${th} text-left`} rowSpan={2}>
                {t("Машина, т")}
                <div className="font-normal normal-case tracking-normal">{t("мин – макс")}</div>
              </th>
              <th className={`${th} text-left`} rowSpan={2}>
                {t("Машина")}
              </th>
              <th className={th} rowSpan={2}>
                {t("Вкл.")}
              </th>
              <th rowSpan={2} />
            </tr>
            <tr className="border-b border-line">
              {Array.from({ length: CYCLE_WEEKS }, (_, w) =>
                WEEKDAYS.slice(0, WORK_DAYS).map((d, i) => (
                  <th key={`${w}-${i}`} className={`px-0.5 py-1 text-center text-[10px] font-medium text-ink-3 ${i === 0 ? "border-l border-line" : ""}`}>
                    {t(d)}
                  </th>
                )),
              )}
            </tr>
          </thead>
          <tbody>
            {rows.length === 0 && (
              <tr>
                <td colSpan={4 + CYCLE_WEEKS * WORK_DAYS + 3} className="px-3 py-8 text-center text-ink-3">
                  {t("В графике пока нет дилеров.")}
                </td>
              </tr>
            )}
            {rows.map((r) => (
              <tr key={r.key} className={`border-b border-line align-top ${r.isActive ? "" : "opacity-60"}`}>
                <td className="min-w-[170px] px-1.5 py-1.5">
                  <input value={r.name} onChange={(e) => change(r.key, { name: e.target.value })} disabled={!canManage} placeholder="Дилер Хоразм" className={input} aria-label={t("Дилер")} />
                  <div className="mt-0.5 text-[11px] text-ink-3">{slotsText(r.slots, t)}</div>
                </td>
                <td className="min-w-[190px] px-1.5 py-1.5">
                  <select value={r.counterparty} onChange={(e) => change(r.key, { counterparty: e.target.value })} disabled={!canManage} className={input} aria-label={t("Контрагент первички")}>
                    <option value="">{t("— выберите —")}</option>
                    {r.counterparty && !known.has(r.counterparty) && <option value={r.counterparty}>{t("{name} — нет в первичке", { name: r.counterparty })}</option>}
                    {groups.map((g) => (
                      <optgroup key={g.kind} label={g.label}>
                        {setup.counterparties
                          .filter((c) => c.kind === g.kind)
                          .map((c) => (
                            <option key={`${c.kind}-${c.key}`} value={c.key}>
                              {c.name !== c.key ? `${c.key} · ${c.name}` : c.key}
                            </option>
                          ))}
                      </optgroup>
                    ))}
                  </select>
                  {r.binding === "none" && <div className="mt-0.5 text-[11px] font-medium text-bad">{t("не найден в первичке: факта не будет")}</div>}
                  {r.binding && r.binding !== "none" && r.partyName && r.partyName !== r.name && <div className="mt-0.5 text-[11px] text-ink-3">{t("в первичке: {name}", { name: r.partyName })}</div>}
                </td>
                {Array.from({ length: CYCLE_WEEKS }, (_, w) =>
                  Array.from({ length: WORK_DAYS }, (_, d) => {
                    const slot = slotOf(w, d);
                    const on = r.slots.includes(slot);
                    return (
                      <td key={slot} className={`px-0.5 py-1.5 text-center ${d === 0 ? "border-l border-line" : ""}`}>
                        <button
                          type="button"
                          disabled={!canManage}
                          onClick={() => change(r.key, { slots: toggleSlot(r.slots, slot) })}
                          onDoubleClick={() => change(r.key, { slots: toggleWeekday(r.slots, d) })}
                          aria-pressed={on}
                          title={t("{week}-я неделя, {day} · двойной клик — этот день во всех неделях", { week: w + 1, day: t(WEEKDAYS[d]) })}
                          className={`size-7 rounded-md border text-[11px] font-semibold ${on ? "border-accent bg-accent text-white" : "border-line bg-surface text-ink-4 hover:bg-muted"} disabled:cursor-default`}
                        >
                          {on ? "✓" : ""}
                        </button>
                      </td>
                    );
                  }),
                )}
                <td className="px-1.5 py-1.5 text-right tabular-nums text-ink">{num(r.slots.length)}</td>
                <td className="px-1.5 py-1.5">
                  <div className="flex items-center gap-1">
                    <input value={r.min} onChange={(e) => change(r.key, { min: e.target.value })} disabled={!canManage} inputMode="decimal" placeholder="—" className={`${input} w-16 text-right`} aria-label={t("Мин. машины, т")} />
                    <span className="text-ink-3">–</span>
                    <input value={r.max} onChange={(e) => change(r.key, { max: e.target.value })} disabled={!canManage} inputMode="decimal" placeholder="—" className={`${input} w-16 text-right`} aria-label={t("Макс. машины, т")} />
                  </div>
                </td>
                <td className="min-w-[120px] px-1.5 py-1.5">
                  <input value={r.car} onChange={(e) => change(r.key, { car: e.target.value })} disabled={!canManage} placeholder="Исузу 9 т" className={input} aria-label={t("Машина")} />
                </td>
                <td className="px-1.5 py-1.5 text-center">
                  <input type="checkbox" checked={r.isActive} onChange={(e) => change(r.key, { isActive: e.target.checked })} disabled={!canManage} className="mt-2 size-4 accent-[var(--color-accent)]" aria-label={t("В графике")} />
                </td>
                <td className="px-1.5 py-1.5">
                  {canManage && (
                    <button type="button" onClick={() => remove(r.key)} title={t("Убрать из графика")} className="flex size-9 items-center justify-center rounded-lg text-ink-3 hover:bg-bad-soft hover:text-bad">
                      <Trash2 className="size-4" />
                    </button>
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>

      <div className="mt-4 flex flex-wrap items-center gap-3">
        {canManage ? (
          <>
            <Button size="sm" onClick={add}>
              <Plus className="size-3.5" />
              {t("Добавить дилера")}
            </Button>
            <Button size="sm" variant="primary" onClick={save} disabled={busy || !dirty}>
              {busy ? <Loader2 className="size-3.5 animate-spin" /> : <Save className="size-3.5" />}
              {t("Сохранить график")}
            </Button>
            {dirty && (
              <Button size="sm" onClick={reset} disabled={busy}>
                <RotateCcw className="size-3.5" />
                {t("Отменить правки")}
              </Button>
            )}
          </>
        ) : (
          <span className="text-sm text-ink-3">{t("Менять график может пользователь с правом «Продажи: оргструктура и цели».")}</span>
        )}
        <Link href="/sales/primary/schedule" className="text-sm font-medium text-accent hover:underline">
          {t("← К графику отгрузок")}
        </Link>
        {message && <span className={`text-sm ${message.ok ? "text-ok" : "text-bad"}`}>{message.text}</span>}
      </div>
      <Note>
        {t(
          "Клик по клетке — машина в этот день недели этой недели цикла; двойной клик — тот же день во всех 4 неделях. Регион — склад дилера в Linko: по нему факт первички, план первички и состав рейса (остаток и продажи региона). Прямой клиент и склад вне справочника — только факт и среднее за 6 месяцев; состав их рейса — по их отгрузкам. Машина мин–макс: вес рейса не меньше мин. и не больше макс.; ближайший рейс добирается до мин. ходовыми товарами. Выключенный дилер остаётся в списке, но рейсов не получает.",
        )}
      </Note>
    </>
  );
}
