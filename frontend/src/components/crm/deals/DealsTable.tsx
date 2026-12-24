"use client";

import Link from "next/link";
import { MoreVertical } from "lucide-react";
import { useT } from "@/i18n/client";
import { clientHref, dateLabel, dealHref, money, monthLabel, stageLabels, type DealRow, type Page } from "@/lib/crm";
import { hasAmount } from "@/lib/crm-deals";
import { Pager } from "../CrmLists";
import { DealTile } from "./DealsBoard";
import { focusRing, fullMoney, stageColor } from "./ui";

const th = "h-11 whitespace-nowrap border-b border-[var(--ov-divider)] px-3 text-left text-[13px] font-normal text-ink-3 first:pl-5 last:pr-5";
const td = "border-b border-[var(--ov-divider)] px-3 py-3 align-top text-sm first:pl-5 last:pr-5";

/**
 * Вид «Таблица»: те же колонки, что раньше, в палитре страницы (шапка — --ov-head, разделители строк — --ov-divider). На телефоне — список
 * карточек сделок (таблица не помещается). Пустой результат показывает экран страницы («Ничего не найдено»).
 */
export function DealsTable({ data, onMenu }: { data: Page<DealRow>; onMenu: (deal: DealRow) => void }) {
  const t = useT();
  return (
    <>
      <div className="overflow-x-auto rounded-xl border border-line bg-surface max-lg:hidden">
        <table className="w-full min-w-[1040px] border-collapse">
          <thead>
            <tr className="bg-[var(--ov-head)]">
              <th scope="col" className={th}>{t("Сделка")}</th>
              <th scope="col" className={th}>{t("Этап")}</th>
              <th scope="col" className={`${th} text-right`}>{t("Сумма")}</th>
              <th scope="col" className={`${th} text-right`}>{t("Комиссия")}</th>
              <th scope="col" className={th}>{t("Направление")}</th>
              <th scope="col" className={th}>{t("Менеджер")}</th>
              <th scope="col" className={th}>{t("Закрытие")}</th>
              <th scope="col" className={th}>{t("Следующий шаг")}</th>
              <th scope="col" className={`${th} w-12`}>
                <span className="sr-only">{t("Действия")}</span>
              </th>
            </tr>
          </thead>
          <tbody>
            {data.items.map((d) => (
              <tr key={d.id} className="last:[&>td]:border-0 hover:bg-[var(--ov-head)]">
                <td className={td}>
                  <Link href={dealHref(d.id)} className={`rounded font-medium text-ink hover:text-[var(--ov-link)] ${focusRing}`}>
                    {d.title}
                  </Link>
                  <Link href={clientHref(d.client.id)} className={`mt-0.5 block w-fit rounded text-xs text-ink-3 hover:text-[var(--ov-link)] ${focusRing}`}>
                    {d.client.name}
                  </Link>
                </td>
                <td className={`${td} whitespace-nowrap`}>
                  <span className="inline-flex items-center gap-2 text-ink">
                    <span className="size-2 rounded-full" style={{ background: stageColor(d.stage) }} aria-hidden />
                    {t(stageLabels[d.stage])}
                  </span>
                  <div className="mt-0.5 pl-4 text-xs tabular-nums text-ink-3">{d.probability}%</div>
                </td>
                <td className={`${td} whitespace-nowrap text-right tabular-nums`}>
                  {hasAmount(d) ? <span className="font-semibold text-ink">{fullMoney(d)}</span> : <span className="text-ink-3">{t("Сумма не указана")}</span>}
                </td>
                <td className={`${td} whitespace-nowrap text-right tabular-nums text-ink-2`}>
                  {d.commission ? money(d.commission, d.currency) : "—"}
                  {d.scheme === "Direct" && <div className="mt-0.5 text-xs text-ink-3">{t("прямой договор")}</div>}
                </td>
                <td className={`${td} text-ink-2`}>{[d.direction?.name, d.manufacturer?.name].filter(Boolean).join(" · ") || "—"}</td>
                <td className={`${td} text-ink-2`}>{d.manager?.name ?? "—"}</td>
                <td className={`${td} whitespace-nowrap tabular-nums text-ink-2`}>
                  {d.contractDate ? dateLabel(d.contractDate) : dateLabel(d.expectedCloseDate)}
                  {d.revenueMonth && <div className="text-xs text-ink-3">{t("выручка {m}", { m: monthLabel(d.revenueMonth) })}</div>}
                </td>
                <td className={td}>
                  {d.nextStep ? (
                    <span className={d.overdue ? "text-bad" : "text-ink-2"}>
                      {dateLabel(d.nextStepDue)} · {d.nextStep}
                    </span>
                  ) : (
                    <span className="text-ink-3">—</span>
                  )}
                </td>
                <td className={`${td} py-2`}>
                  <button type="button" onClick={() => onMenu(d)} aria-haspopup="dialog" aria-label={t("Действия со сделкой «{name}»", { name: d.title })}
                    className={`grid size-8 place-items-center rounded-lg text-ink-3 hover:bg-muted hover:text-ink ${focusRing}`}>
                    <MoreVertical className="size-4" aria-hidden />
                  </button>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      <ul className="flex flex-col gap-2.5 lg:hidden">
        {data.items.map((d) => (
          <DealTile key={d.id} deal={d} variant="list" onMenu={onMenu} stage />
        ))}
      </ul>
      <Pager page={data.page} pageSize={data.pageSize} total={data.total} />
    </>
  );
}
