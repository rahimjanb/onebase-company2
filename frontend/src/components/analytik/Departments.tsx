"use client";

import { useT } from "@/i18n/client";
import { DataTable, type Column } from "@/components/sales/DataTable";
import {
  compact,
  date,
  kpiValue,
  num,
  type Block,
  type SalesBlock,
  type SalesRegionRow,
} from "@/lib/analytik";
import { BarList, Card, Empty, KpiGrid, LineChart, Notes, PeriodPicker } from "./ui";

const pct = (v: number | null) => (v == null ? null : Math.round(v * 10) / 10);

export function SalesView({ data }: { data: SalesBlock }) {
  const t = useT();
  const columns: Column<SalesRegionRow>[] = [
    { key: "name", label: "Регион", value: (r) => r.name },
    { key: "revenue", label: "Выручка", align: "right", value: (r) => r.revenue, render: (r) => compact(r.revenue) },
    { key: "kg", label: "Кг", align: "right", value: (r) => r.kg, render: (r) => num(r.kg) },
    { key: "akb", label: "АКБ", align: "right", value: (r) => r.akb },
    {
      key: "change",
      label: "К прошлому, %",
      align: "right",
      value: (r) => pct(r.changePercent),
      render: (r) => <span className={r.changePercent == null ? "text-ink-4" : r.changePercent >= 0 ? "text-ok" : "text-bad"}>{kpiValue(r.changePercent, "%")}</span>,
    },
    { key: "plan", label: "План месяца, кг", align: "right", value: (r) => r.planKg, render: (r) => num(r.planKg) },
    { key: "execution", label: "Выполнение, %", align: "right", value: (r) => pct(r.execution), render: (r) => kpiValue(r.execution, "%") },
    {
      key: "forecast",
      label: "Прогноз, %",
      align: "right",
      value: (r) => pct(r.forecastExecution),
      render: (r) => (
        <span className={r.forecastExecution == null ? "text-ink-4" : r.forecastExecution >= 95 ? "text-ok" : r.forecastExecution >= 80 ? "text-warn" : "text-bad"}>
          {kpiValue(r.forecastExecution, "%")}
        </span>
      ),
    },
  ];
  return (
    <div className="space-y-4">
      <PeriodPicker period={data.period} />
      {data.scope && <p className="text-xs text-accent-strong">{t("Показана ваша область продаж")}: {data.scope}</p>}
      <KpiGrid kpis={data.kpis} columns="sm:grid-cols-4 2xl:grid-cols-8" compact />
      <div className="grid gap-4 xl:grid-cols-[minmax(0,1.6fr)_minmax(0,1fr)]">
        <Card title="Продажи по дням" subtitle={data.dataThrough ? `${t("данные по")} ${date(data.dataThrough)}` : undefined}>
          {data.daily.length === 0 ? (
            <Empty text="Нет продаж по дням за период" hint={data.scope ? "Для области из нескольких регионов показываются итоги регионов." : undefined} />
          ) : (
            <LineChart
              labels={data.daily.map((d) => date(d.date))}
              series={[{ name: "Выручка", values: data.daily.map((d) => d.revenue), color: "var(--color-accent)" }]}
              format={(v) => compact(v)}
            />
          )}
        </Card>
        <Card title="Выручка по регионам">
          {data.regions.length === 0 ? (
            <Empty text="Нет данных по регионам за период" />
          ) : (
            <BarList
              rows={data.regions.slice(0, 10).map((r) => ({
                key: r.id,
                label: r.name,
                value: r.revenue,
                text: compact(r.revenue),
                tone: r.changePercent != null && r.changePercent < -10 ? "bad" : "accent",
                sub: r.changePercent != null ? `${t("к прошлому периоду")} ${kpiValue(r.changePercent, "%")}` : undefined,
              }))}
            />
          )}
        </Card>
      </div>
      {data.plan && (
        <Card
          title={`${t("План месяца")} ${String(data.plan.month).padStart(2, "0")}.${data.plan.year}`}
          subtitle={`${t("План")} ${kpiValue(data.plan.planKg, "кг")} · ${t("факт по плану")} ${kpiValue(data.plan.planFactKg ?? data.plan.factKg, "кг")} · ${t("выполнение")} ${kpiValue(data.plan.execution, "%")} · ${t("прогноз на конец месяца")} ${kpiValue(data.plan.forecastExecution, "%")} · ${t("данные по")} ${date(data.plan.dataThrough)}`}
          href="/sales"
        >
          <p className="text-xs text-ink-3">{t("Прогноз месяца = факт ÷ прошедшие дни × дни месяца — как на странице «Продажи».")}</p>
        </Card>
      )}
      <DataTable title={t("Регионы")} columns={columns} rows={data.regions} rowKey={(r) => r.id} />
      <Notes notes={data.notes} sources={data.sources} />
    </div>
  );
}

export function FinanceView({ data }: { data: Block & { period: import("@/lib/analytik").Period; payments: { type: string; amount: number; count: number; previousAmount: number | null }[] } }) {
  const t = useT();
  return (
    <div className="space-y-4">
      <PeriodPicker period={data.period} />
      <KpiGrid kpis={data.kpis} columns="sm:grid-cols-3" />
      <Card title="Оплаты точек по видам">
        {data.payments.length === 0 ? (
          <Empty text="Оплат за период нет или они вам не видны" />
        ) : (
          <BarList rows={data.payments.map((p) => ({ key: p.type, label: t(p.type === "cash" ? "Наличные" : p.type === "bank" ? "Банк" : p.type), value: p.amount, text: `${compact(p.amount)} ${t("сум")}`, sub: `${num(p.count)} ${t("оплат")}${p.previousAmount != null ? ` · ${t("прошлый период")} ${compact(p.previousAmount)}` : ""}` }))} />
        )}
      </Card>
      <Card title="Чего нет в финансовых данных OneBase">
        <Notes notes={data.notes} sources={data.sources} />
      </Card>
    </div>
  );
}
