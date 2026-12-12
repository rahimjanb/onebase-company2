"use client";

import { Download } from "lucide-react";
import { card, Panel, secondary, td, th } from "@/components/crm/CrmKit";
import { Kpi } from "@/components/crm/CrmDashboard";
import { FilterSelect, SearchBox, Toggle } from "@/components/crm/CrmLists";
import { useT } from "@/i18n/client";
import { dateLabel, money, moneyList, qty } from "@/lib/crm";
import { goodsItemHref, type GoodsOptions, type GoodsPlan } from "@/lib/goods";
import { GoodsStatusBadge, price } from "./GoodsStock";

const num = `${td} whitespace-nowrap text-right tabular-nums`;
const numTh = `${th} text-right`;

/** Ячейка CSV: в кавычках, если есть разделитель, кавычка или перевод строки. */
const cell = (value: string | number | null) => {
  const text = value === null ? "" : String(value);
  return /[;"\n]/.test(text) ? `"${text.replace(/"/g, '""')}"` : text;
};

/** «Товары → План закупок»: что и сколько заказать по поставщикам на горизонт; выгрузка в CSV (Excel). */
export function GoodsPlanView({ plan, options }: { plan: GoodsPlan; options: GoodsOptions }) {
  const t = useT();
  const download = () => {
    const head = [t("Поставщик"), t("Товар"), t("Код"), t("Артикул"), t("Ед."), t("Остаток"), t("Минимум"), t("Расход в мес"), t("Срок поставки, дней"), t("Заказать"), t("Цена"), t("Валюта"), t("Сумма"), t("Заказать до")];
    const lines = plan.groups.flatMap((g) =>
      g.rows.map((r) => [g.supplier, r.name, r.code, r.article, r.unit, r.qty, r.minQty, r.perMonth, r.leadTimeDays, r.need, r.price, r.currency, r.amount, r.orderBy].map(cell).join(";")),
    );
    const blob = new Blob([`﻿${[head.map(cell).join(";"), ...lines].join("\n")}`], { type: "text/csv;charset=utf-8" });
    const link = document.createElement("a");
    link.href = URL.createObjectURL(blob);
    link.download = `plan-zakupok-${plan.date}.csv`;
    link.click();
    URL.revokeObjectURL(link.href);
  };
  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-center gap-2">
        <SearchBox placeholder="Товар, код, артикул" />
        <FilterSelect name="horizon" label="Горизонт" all="Запас на 3 мес после прихода"
          items={[1, 2, 6, 12].map((m) => ({ value: String(m), label: t("Запас на {n} мес после прихода", { n: m }) }))} />
        <FilterSelect name="months" label="Расход за" all="Расход за 12 мес" items={[3, 6, 24].map((m) => ({ value: String(m), label: t("Расход за {n} мес", { n: m }) }))} />
        <FilterSelect name="direction" label="Направление" all="Все направления" items={options.directions.map((d) => ({ value: d.id, label: d.name }))} />
        <Toggle name="wear" label="Износные детали" />
        <button type="button" onClick={download} disabled={plan.rows === 0} className={`${secondary} ml-auto`}>
          <Download className="size-4" aria-hidden /> {t("Скачать CSV")}
        </button>
      </div>
      <div className="grid gap-3 sm:grid-cols-3">
        <Kpi label="Позиций к заказу" value={String(plan.rows)} note={t("поставщиков: {n}", { n: plan.groups.length })} />
        <Kpi label="Сумма заказа" value={moneyList(plan.totals)} note={t("по закупочным ценам")} />
        <Kpi label="Без цены" value={String(plan.noPrice)} note={t("задайте закупочную цену в карточке товара")} tone={plan.noPrice > 0 ? "bad" : undefined} />
      </div>
      {plan.groups.length === 0 ? (
        <p className={`${card} px-4 py-10 text-center text-sm text-ink-3`}>{t("Заказывать нечего: запаса хватает на горизонт плана.")}</p>
      ) : (
        plan.groups.map((g) => (
          <Panel key={g.supplier} title={t(g.supplier)} action={<span className="text-sm font-semibold text-ink">{moneyList(g.totals)}</span>}>
            <div className="overflow-x-auto">
              <table className="w-full min-w-[980px] border-collapse">
                <thead>
                  <tr>
                    <th className={th}>{t("Товар")}</th>
                    <th className={numTh}>{t("Остаток")}</th>
                    <th className={numTh}>{t("Минимум")}</th>
                    <th className={numTh}>{t("Расход в мес")}</th>
                    <th className={numTh}>{t("Поставка, дн.")}</th>
                    <th className={numTh}>{t("Заказать")}</th>
                    <th className={numTh}>{t("Цена")}</th>
                    <th className={numTh}>{t("Сумма")}</th>
                    <th className={th}>{t("Заказать до")}</th>
                    <th className={th}>{t("Состояние")}</th>
                  </tr>
                </thead>
                <tbody>
                  {g.rows.map((r) => (
                    <tr key={r.itemId} className="hover:bg-muted/40">
                      <td className={td}>
                        <a href={goodsItemHref(r.itemId)} className="font-medium text-ink hover:text-accent">
                          {r.name}
                        </a>
                        <div className="text-xs text-ink-3">{[r.code, r.article, r.wearPart ? t("износная") : null].filter(Boolean).join(" · ")}</div>
                      </td>
                      <td className={num}>{qty(r.qty)}</td>
                      <td className={num}>{r.minQty ? qty(r.minQty) : "—"}</td>
                      <td className={num}>{r.perMonth ? qty(r.perMonth) : "—"}</td>
                      <td className={num}>{r.leadTimeDays}</td>
                      <td className={`${num} font-semibold`}>
                        {qty(r.need)} <span className="text-xs font-normal text-ink-3">{r.unit ?? ""}</span>
                      </td>
                      <td className={num}>{price(r.price, r.currency)}</td>
                      <td className={num}>{r.amount !== null && r.currency ? money(r.amount, r.currency) : "—"}</td>
                      <td className={`${td} whitespace-nowrap`}>{dateLabel(r.orderBy)}</td>
                      <td className={td}>
                        <GoodsStatusBadge status={r.status} />
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </Panel>
        ))
      )}
      <p className="text-xs text-ink-3">
        {t("Заказать = расход в месяц × (горизонт {h} мес + срок поставки) + минимум − остаток, вверх до целых. Расход — продажи 1С за {m} мес. без возвратов. Поставщик и цена — из настроек товара, иначе из последней закупки в 1С.", {
          h: plan.horizon,
          m: plan.months,
        })}
      </p>
    </div>
  );
}
