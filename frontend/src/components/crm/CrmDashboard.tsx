"use client";

import Link from "next/link";
import { usePathname, useRouter } from "next/navigation";
import { AlertTriangle } from "lucide-react";
import { useT } from "@/i18n/client";
import {
  clientHref,
  clientStatusLabels,
  dateLabel,
  dealHref,
  money,
  moneyList,
  monthLabel,
  stageLabels,
  sum,
  warrantyLabels,
  type ClientStatus,
  type Dashboard,
  type Money,
} from "@/lib/crm";
import { card, Empty, input, Panel, td, th } from "./CrmKit";
import { ActivityItem } from "./CrmLists";

export function Kpi({ label, value, note, href, tone }: { label: string; value: string; note?: string; href?: string; tone?: "bad" }) {
  const t = useT();
  const body = (
    <>
      <div className="text-xs font-medium text-ink-3">{t(label)}</div>
      <div className={`mt-1 text-lg font-semibold tabular-nums ${tone === "bad" ? "text-bad" : "text-ink"}`}>{value}</div>
      {note && <div className="mt-0.5 text-xs text-ink-3">{note}</div>}
    </>
  );
  const box = `${card} block p-4`;
  return href ? (
    <Link href={href} className={`${box} hover:border-line-strong`}>
      {body}
    </Link>
  ) : (
    <div className={box}>{body}</div>
  );
}

/** Полосы по валюте: доля каждой строки от максимума в своей валюте (валюты не складываются). */
function Bars({ rows }: { rows: { key: string; label: string; amounts: Money[]; note?: string }[] }) {
  const max = new Map<string, number>();
  for (const r of rows) for (const m of r.amounts) max.set(m.currency, Math.max(max.get(m.currency) ?? 0, m.amount));
  return (
    <ul className="space-y-2.5">
      {rows.map((r) => (
        <li key={r.key}>
          <div className="flex items-baseline justify-between gap-2 text-sm">
            <span className="text-ink-2">{r.label}</span>
            <span className="tabular-nums text-ink">{moneyList(r.amounts)}</span>
          </div>
          {r.amounts.map((m) => (
            <div key={m.currency} className="mt-1 h-1.5 overflow-hidden rounded-full bg-muted" aria-hidden>
              <div className="h-full rounded-full bg-accent" style={{ width: `${max.get(m.currency) ? Math.max(2, (m.amount / max.get(m.currency)!) * 100) : 0}%` }} />
            </div>
          ))}
          {r.note && <div className="mt-0.5 text-xs text-ink-3">{r.note}</div>}
        </li>
      ))}
    </ul>
  );
}

/** Обзор CRM за год: воронка, выигранные и проигранные, выручка по месяцам, менеджеры, мои шаги, гарантии, платежи клиентов. */
export function CrmDashboardView({ data, manages }: { data: Dashboard; manages: boolean }) {
  const t = useT();
  const router = useRouter();
  const pathname = usePathname();
  const years = Array.from({ length: 5 }, (_, i) => new Date().getFullYear() - i);
  return (
    <div className="space-y-4">
      <div className="flex items-center gap-2">
        <label className="text-sm text-ink-2" htmlFor="crm-year">
          {t("Год")}
        </label>
        <select id="crm-year" value={data.year} onChange={(e) => router.push(`${pathname}?year=${e.target.value}`)} className={`${input} w-auto`}>
          {years.map((y) => (
            <option key={y} value={y}>
              {y}
            </option>
          ))}
        </select>
      </div>

      <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-5">
        <Kpi label="Долг клиентов, сум" value={sum(data.receivables.debt)} note={t("просрочено: {v}", { v: sum(data.receivables.overdue) })} href="/crm/debts"
          tone={data.receivables.overdue > 0 ? "bad" : undefined} />
        <Kpi label="Воронка" value={moneyList(data.pipeline)} note={t("открытых сделок: {n}", { n: data.openDeals })} href="/crm/deals" />
        <Kpi label="С учётом вероятности" value={moneyList(data.weighted)} note={t("сумма × вероятность этапа")} />
        <Kpi label="Выиграно за год" value={moneyList(data.won)} note={t("сделок: {n}; комиссия: {c}", { n: data.wonDeals, c: moneyList(data.wonCommission) })}
          href={`/crm/deals?view=table&stage=won&year=${data.year}`} />
        <Kpi label="Мои шаги" value={t("{a} просрочено · {b} на сегодня", { a: data.overdueSteps, b: data.todaySteps })} href="/crm/activities"
          tone={data.overdueSteps > 0 ? "bad" : undefined} />
      </div>

      <div className="grid gap-4 lg:grid-cols-3">
        <Panel title="Воронка по этапам">
          {data.stages.every((s) => s.deals === 0) ? (
            <Empty text="Открытых сделок нет." />
          ) : (
            <Bars rows={data.stages.map((s) => ({ key: s.stage, label: `${t(stageLabels[s.stage])} · ${s.deals}`, amounts: s.amount, note: t("с вероятностью: {v}", { v: moneyList(s.weighted) }) }))} />
          )}
        </Panel>
        <Panel title="Выручка по месяцам">
          {data.revenue.length === 0 ? (
            <Empty text="Выигранных сделок за год нет." />
          ) : (
            <Bars rows={data.revenue.map((m) => ({ key: m.month, label: `${monthLabel(m.month)} · ${t("сделок: {n}", { n: m.deals })}`, amounts: m.amount }))} />
          )}
        </Panel>
        <Panel title="Клиенты">
          <ul className="space-y-1.5 text-sm">
            {data.clientsByStatus.map((c) => (
              <li key={c.name} className="flex justify-between">
                <Link href={`/crm/clients?status=${c.name}`} className="text-ink-2 hover:text-accent">
                  {t(clientStatusLabels[c.name as ClientStatus] ?? c.name)}
                </Link>
                <span className="tabular-nums text-ink">{c.count}</span>
              </li>
            ))}
            <li className="flex justify-between border-t border-line pt-1.5 font-medium">
              <span>{t("Всего")}</span>
              <span className="tabular-nums">{data.clients}</span>
            </li>
          </ul>
          {(data.lostDeals > 0 || data.wonByDirection.length > 0) && (
            <div className="mt-4 space-y-3 text-sm">
              {data.wonByDirection.length > 0 && (
                <div>
                  <h3 className="mb-1 text-xs font-semibold text-ink-3">{t("Выиграно по направлениям")}</h3>
                  {data.wonByDirection.map((d) => (
                    <div key={d.name} className="flex justify-between">
                      <span className="text-ink-2">{d.name || t("Без направления")}</span>
                      <span className="tabular-nums">{d.count}</span>
                    </div>
                  ))}
                </div>
              )}
              {data.lostDeals > 0 && (
                <div>
                  <h3 className="mb-1 text-xs font-semibold text-ink-3">{t("Проиграно: {n}", { n: data.lostDeals })}</h3>
                  {data.lossReasons.map((d) => (
                    <div key={d.name} className="flex justify-between">
                      <span className="text-ink-2">{d.name || t("Причина не выбрана")}</span>
                      <span className="tabular-nums">{d.count}</span>
                    </div>
                  ))}
                </div>
              )}
            </div>
          )}
        </Panel>
      </div>

      {data.receivables.top.length > 0 && (
        <Panel title="Долги клиентов" action={<Link href="/crm/debts" className="text-xs text-accent hover:underline">{t("Все долги")}</Link>}>
          <div className="overflow-x-auto">
            <table className="w-full min-w-[560px] border-collapse">
              <thead>
                <tr>
                  <th className={th}>{t("Клиент")}</th>
                  <th className={`${th} text-right`}>{t("Долг, сум")}</th>
                  <th className={`${th} text-right`}>{t("Просрочено, сум")}</th>
                  <th className={th}>{t("Последняя отгрузка")}</th>
                </tr>
              </thead>
              <tbody>
                {data.receivables.top.map((r) => (
                  <tr key={r.client.id}>
                    <td className={td}>
                      <Link href={clientHref(r.client.id)} className="text-ink hover:text-accent">
                        {r.client.name}
                      </Link>
                    </td>
                    <td className={`${td} text-right tabular-nums`}>{sum(r.debt)}</td>
                    <td className={`${td} text-right tabular-nums ${r.overdue > 0 ? "font-medium text-bad" : "text-ink-3"}`}>{r.overdue ? sum(r.overdue) : "—"}</td>
                    <td className={`${td} whitespace-nowrap text-ink-2`}>{dateLabel(r.lastSale)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          {data.receivables.debtors > data.receivables.top.length && (
            <p className="mt-2 text-xs text-ink-3">{t("Должников всего: {n}", { n: data.receivables.debtors })}</p>
          )}
        </Panel>
      )}

      <div className="grid gap-4 lg:grid-cols-2">
        <Panel title="Мои шаги на неделю" action={<Link href="/crm/activities?view=week" className="text-xs text-accent hover:underline">{t("Все шаги")}</Link>}>
          {data.mySteps.length === 0 ? (
            <Empty text="Шагов на ближайшую неделю нет." />
          ) : (
            <ul className="divide-y divide-line">
              {data.mySteps.map((a) => (
                <ActivityItem key={a.id} a={a} showClient />
              ))}
            </ul>
          )}
        </Panel>
        <Panel title="Платежи клиентов на 30 дней">
          {data.paymentsDue.length === 0 ? (
            <Empty text="Платежей к сроку нет." />
          ) : (
            <ul className="divide-y divide-line text-sm">
              {data.paymentsDue.map((p, i) => (
                <li key={`${p.dealId}-${p.dueDate}-${i}`} className="flex items-baseline justify-between gap-2 py-2">
                  <div className="min-w-0">
                    <Link href={dealHref(p.dealId)} className="font-medium text-ink hover:text-accent">
                      {p.deal}
                    </Link>
                    <Link href={clientHref(p.client.id)} className="block truncate text-xs text-ink-3 hover:text-accent">
                      {p.client.name}
                    </Link>
                  </div>
                  <div className="shrink-0 text-right">
                    <div className="tabular-nums text-ink">{money(p.amount, p.currency)}</div>
                    <div className={`text-xs ${p.overdue ? "text-bad" : "text-ink-3"}`}>
                      {p.overdue && <AlertTriangle className="mr-1 inline size-3" aria-hidden />}
                      {dateLabel(p.dueDate)}
                    </div>
                  </div>
                </li>
              ))}
            </ul>
          )}
        </Panel>
      </div>

      <div className="grid gap-4 lg:grid-cols-2">
        <Panel title="Менеджеры">
          {data.managers.length === 0 ? (
            <Empty text="Данных пока нет." />
          ) : (
            <div className="overflow-x-auto">
              <table className="w-full min-w-[560px] border-collapse">
                <thead>
                  <tr>
                    <th className={th}>{t("Менеджер")}</th>
                    <th className={`${th} text-right`}>{t("Клиенты")}</th>
                    <th className={`${th} text-right`}>{t("Открыто")}</th>
                    <th className={`${th} text-right`}>{t("Выиграно")}</th>
                    <th className={`${th} text-right`}>{t("Контакты за 30 дн.")}</th>
                    <th className={`${th} text-right`}>{t("Просрочено")}</th>
                  </tr>
                </thead>
                <tbody>
                  {data.managers.map((m) => (
                    <tr key={m.manager?.id ?? "none"}>
                      <td className={td}>
                        {m.manager ? (
                          manages ? (
                            <Link href={`/crm/deals?view=table&manager=${m.manager.id}`} className="hover:text-accent">
                              {m.manager.name}
                            </Link>
                          ) : (
                            m.manager.name
                          )
                        ) : (
                          <span className="text-ink-3">{t("Без менеджера")}</span>
                        )}
                        {m.won.length > 0 && <div className="text-xs text-ink-3">{moneyList(m.won)}</div>}
                      </td>
                      <td className={`${td} text-right tabular-nums`}>{m.clients}</td>
                      <td className={`${td} text-right tabular-nums`}>{m.openDeals}</td>
                      <td className={`${td} text-right tabular-nums`}>{m.wonDeals}</td>
                      <td className={`${td} text-right tabular-nums`}>{m.activities30}</td>
                      <td className={`${td} text-right tabular-nums ${m.overdueSteps > 0 ? "text-bad" : ""}`}>{m.overdueSteps}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </Panel>
        <Panel title="Гарантия кончается в 60 дней" action={<Link href="/crm/equipment?warranty=expiring" className="text-xs text-accent hover:underline">{t("Всё оборудование")}</Link>}>
          {data.warrantyEnding.length === 0 ? (
            <Empty text="Гарантия ни у кого не кончается." />
          ) : (
            <ul className="divide-y divide-line text-sm">
              {data.warrantyEnding.map((e) => (
                <li key={e.id} className="flex items-baseline justify-between gap-2 py-2">
                  <div className="min-w-0">
                    <div className="font-medium text-ink">{[e.manufacturer?.name, e.model].filter(Boolean).join(" ")}</div>
                    <Link href={clientHref(e.client.id)} className="block truncate text-xs text-ink-3 hover:text-accent">
                      {e.client.name}
                      {e.serialNumber && ` · ${e.serialNumber}`}
                    </Link>
                  </div>
                  <span className="shrink-0 text-xs text-warn" title={t(warrantyLabels.expiring)}>
                    {dateLabel(e.warrantyUntil)}
                  </span>
                </li>
              ))}
            </ul>
          )}
        </Panel>
      </div>
    </div>
  );
}
