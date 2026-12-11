"use client";

import Link from "next/link";
import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { Briefcase, ChevronRight, CircleCheck, ListTree, Loader2, Network, RefreshCw, UserRoundCheck, UserRoundPlus, UserRoundX, Users } from "lucide-react";
import { useT } from "@/i18n/client";
import { bff } from "@/lib/bff";
import { barOf, monthLong, monthShort, replacementRows, staffingOf, type ReplacementRow, type Staffing, type StaffingDepartment } from "@/lib/dashboard-staffing";
import type { OrgTree, Replacements } from "@/lib/hr-org";
import { DashCard, outlineButton, Skeleton } from "./blocks";

const primaryButton =
  "inline-flex h-9 items-center justify-center gap-2 rounded-[10px] bg-accent px-3.5 text-[13px] font-semibold text-white transition-colors duration-150 hover:bg-accent-strong focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-accent disabled:opacity-60";

/** Узел в «Оргструктуре»: страница раскрывает путь к нему и открывает его панель (?node=). */
const orgNode = (id: string) => `/hr/org?node=${encodeURIComponent(id)}`;

type Load<T> = { status: "loading" } | { status: "ready"; data: T } | { status: "error"; error: string };

/**
 * «Обзор» → «Кадры: нехватка и замены» (ТЗ obzor-kadry-prompt.md, макет untitled.pen «Обзор — Dashboard · Кадры и замены»): сколько людей не
 * хватает по штатному расписанию «Оргструктуры», сколько из них уже ищут (открытые вакансии), где нехватка больше всего, регионы без СВР и
 * ТП на замену (три закрытых месяца подряд план < 30% — правило и данные «Агентов на замену»). Данные — /api/hr/org и /api/hr/org/replacements;
 * замены грузятся отдельно (три месяца продаж), блок не ждёт их. Видят HR и руководители отделов (me.hrOrg).
 */
export function StaffingBlock({ canManage, now }: { canManage: boolean; now: string }) {
  const t = useT();
  const [tree, setTree] = useState<Load<OrgTree>>({ status: "loading" });
  const [repl, setRepl] = useState<Load<Replacements>>({ status: "loading" });
  const [toast, setToast] = useState<string | null>(null);
  const replRef = useRef<HTMLElement>(null);

  const loadTree = useCallback(() => {
    setTree({ status: "loading" });
    bff<OrgTree>("hr/org").then(
      (data) => setTree({ status: "ready", data }),
      (e: Error) => setTree({ status: "error", error: e.message }),
    );
  }, []);
  const loadRepl = useCallback(() => {
    bff<Replacements>("hr/org/replacements").then(
      (data) => setRepl({ status: "ready", data }),
      (e: Error) => setRepl({ status: "error", error: e.message }),
    );
  }, []);
  useEffect(() => {
    loadTree();
    loadRepl();
  }, [loadTree, loadRepl]);
  useEffect(() => {
    if (!toast) return;
    const timer = window.setTimeout(() => setToast(null), 3500);
    return () => window.clearTimeout(timer);
  }, [toast]);

  const staffing = useMemo(() => (tree.status === "ready" ? staffingOf(tree.data) : null), [tree]);
  const rows = useMemo(() => (repl.status === "ready" && repl.data.available ? replacementRows(repl.data) : null), [repl]);
  const month = monthLong(now.slice(0, 7));
  const planMonths = repl.status === "ready" ? repl.data.months : [];
  const subtitle =
    planMonths.length > 0
      ? t("Штатное расписание на {month} {year} · план ТП за {from}–{to}", {
          month: t(month),
          year: now.slice(0, 4),
          from: t(monthLong(planMonths[0])),
          to: t(monthLong(planMonths[planMonths.length - 1])),
        })
      : t("Штатное расписание на {month} {year}", { month: t(month), year: now.slice(0, 4) });

  const request = async (list: ReplacementRow[]) => {
    for (const r of list) {
      await bff(`hr/org/replacements/${r.agentId}/request`, { method: "POST", body: JSON.stringify({ note: null, system: true }) });
    }
    setToast(list.length === 1 ? t("Заявка на замену создана") : t("Заявки на замену созданы: {n}", { n: list.length }));
    loadRepl();
  };

  const header = (
    <div className="flex flex-wrap items-center justify-between gap-3 border-b border-line px-6 py-[18px] max-sm:px-4">
      <div className="flex min-w-0 items-center gap-3">
        <span className="grid size-9 shrink-0 place-items-center rounded-[10px] bg-bad/12 text-bad" aria-hidden>
          <Users className="size-[18px]" />
        </span>
        <div className="min-w-0">
          <h2 className="text-[16px] font-bold leading-tight text-ink">{t("Кадры: нехватка и замены")}</h2>
          <p className="mt-0.5 text-[12px] text-ink-4">{subtitle}</p>
        </div>
      </div>
      <div className="flex shrink-0 items-center gap-2">
        <Link href="/hr/org" className={`${outlineButton} h-9 px-3.5`}>
          <Network className="size-4" aria-hidden />
          {t("Оргструктура")}
        </Link>
        {canManage && (
          <Link href="/hr/recruitment?new=1" className={primaryButton}>
            <Briefcase className="size-4" aria-hidden />
            {t("Открыть вакансию")}
          </Link>
        )}
      </div>
    </div>
  );

  if (tree.status === "error") {
    return (
      <DashCard className="overflow-hidden rounded-[18px]">
        {header}
        <div role="alert" className="flex flex-wrap items-center justify-center gap-3 px-6 py-10 text-center">
          <p className="text-[13px] text-ink-2">{t("Не удалось загрузить кадровые данные")}</p>
          <button type="button" className={`${outlineButton} h-9 px-3.5`} onClick={loadTree}>
            <RefreshCw className="size-4" aria-hidden />
            {t("Повторить")}
          </button>
        </div>
      </DashCard>
    );
  }

  if (staffing?.noStructure) {
    return (
      <DashCard className="overflow-hidden rounded-[18px]">
        {header}
        <div className="flex flex-wrap items-center justify-between gap-3 px-6 py-5">
          <p className="flex items-center gap-2.5 text-[13px] text-ink-2">
            <ListTree className="size-4 shrink-0 text-ink-3" aria-hidden />
            {t("Заполните оргструктуру, чтобы видеть нехватку сотрудников")}
          </p>
          <Link href="/hr/org" className={primaryButton}>
            {t("Заполнить")}
          </Link>
        </div>
      </DashCard>
    );
  }

  return (
    <DashCard className="relative overflow-hidden rounded-[18px]" aria-busy={tree.status === "loading"}>
      {header}
      <Metrics staffing={staffing} replacements={rows} replLoading={repl.status === "loading"} onReplacements={() => replRef.current?.scrollIntoView({ behavior: "smooth", block: "center" })} />
      <div className="grid grid-cols-1 xl:grid-cols-[minmax(0,1fr)_430px]">
        <Shortage staffing={staffing} />
        <section ref={replRef} aria-labelledby="staffing-repl" className="flex flex-col gap-3.5 border-line bg-violet/[0.03] p-6 max-sm:p-4 max-xl:border-t xl:border-l">
          <ReplacementsColumn
            load={repl}
            rows={rows}
            canConfirm={repl.status === "ready" && repl.data.canConfirm}
            threshold={repl.status === "ready" ? repl.data.threshold : 0.3}
            onRequest={request}
            onRetry={loadRepl}
          />
        </section>
      </div>
      {toast && (
        <div role="status" className="fixed bottom-6 right-6 z-50 rounded-xl border border-line-strong bg-surface px-4 py-3 text-[13px] font-semibold text-ink shadow-lg">
          {toast}
        </div>
      )}
    </DashCard>
  );
}

// ---------- Пять показателей ----------

function Metrics({ staffing: s, replacements, replLoading, onReplacements }: {
  staffing: Staffing | null;
  replacements: ReplacementRow[] | null;
  replLoading: boolean;
  onReplacements: () => void;
}) {
  const t = useT();
  const items: { label: string; value: number | null; tone: string; hint: string; href?: string; onClick?: () => void; loading?: boolean }[] = [
    { label: t("Не хватает людей"), value: s?.shortage ?? null, tone: "text-bad", hint: t("свободных ставок из {n}", { n: s?.positions ?? 0 }) },
    { label: t("В подборе"), value: s?.vacancies ?? null, tone: "text-ink", hint: t("открытых вакансий"), href: "/hr/recruitment" },
    {
      label: t("Без вакансии"),
      value: s?.withoutVacancy ?? null,
      tone: "text-warn",
      hint: s?.vacanciesOver ? t("вакансий открыто больше, чем свободных ставок") : t("ставки — HR ещё не открыл"),
      href: "/hr/recruitment/requests",
    },
    { label: t("Регионов без СВР"), value: s?.regionsWithoutSvr.length ?? null, tone: "text-warn", hint: t("ведёт «общий»"), href: "/hr/org?filter=nosvr" },
    {
      label: t("На замену"),
      value: replacements?.length ?? null,
      tone: "text-violet-strong",
      hint: t("ТП с планом < 30% 3 мес."),
      onClick: onReplacements,
      loading: replLoading,
    },
  ];
  return (
    <div className="grid grid-cols-2 border-b border-line sm:grid-cols-3 xl:grid-cols-5">
      {items.map((m, i) => {
        const body = (
          <>
            <span className="text-[12px] font-semibold text-ink-2">{m.label}</span>
            {s === null || m.loading ? (
              <Skeleton className="my-1 h-7 w-14" />
            ) : (
              <span className={`text-[28px] font-bold leading-tight tabular-nums ${m.tone}`}>{m.value ?? "—"}</span>
            )}
            <span className="text-[11px] text-ink-4">{m.hint}</span>
          </>
        );
        const cls = `flex min-w-0 flex-col gap-1 border-line px-6 py-[18px] text-left max-sm:px-4 ${i > 0 ? "xl:border-l" : ""} ${
          i % 3 !== 0 ? "sm:max-xl:border-l" : ""
        } ${i % 2 !== 0 ? "max-sm:border-l" : ""} ${i >= 3 ? "sm:max-xl:border-t" : ""} ${i >= 2 ? "max-sm:border-t" : ""}`;
        const interactive = "transition-colors duration-150 hover:bg-muted/60 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-accent";
        return m.href ? (
          <Link key={m.label} href={m.href} className={`${cls} ${interactive}`}>
            {body}
          </Link>
        ) : m.onClick ? (
          <button key={m.label} type="button" onClick={m.onClick} className={`${cls} ${interactive}`}>
            {body}
          </button>
        ) : (
          <div key={m.label} className={cls}>
            {body}
          </div>
        );
      })}
    </div>
  );
}

// ---------- Где нужны сотрудники ----------

function Shortage({ staffing: s }: { staffing: Staffing | null }) {
  const t = useT();
  return (
    <section aria-labelledby="staffing-where" className="flex min-w-0 flex-col gap-4 p-6 max-sm:p-4">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <h3 id="staffing-where" className="text-[15px] font-bold text-ink">
          {t("Где нужны сотрудники")}
        </h3>
        <div className="flex flex-wrap items-center gap-4 text-[11.5px] text-ink-3 max-md:hidden">
          <span className="inline-flex items-center gap-1.5">
            <span className="size-2.5 rounded-[3px] bg-bad" aria-hidden />
            {t("в подборе (вакансия)")}
          </span>
          <span className="inline-flex items-center gap-1.5">
            <span className="size-2.5 rounded-[3px] bg-warn/60" aria-hidden />
            {t("вакансия не открыта")}
          </span>
        </div>
      </div>

      {s === null ? (
        <div className="flex flex-col gap-2 rounded-[14px] border border-line bg-muted/30 p-4">
          {[0, 1, 2].map((i) => (
            <div key={i} className="flex items-center gap-4">
              <Skeleton className="h-9 w-[180px]" />
              <Skeleton className="h-2.5 flex-1" />
              <Skeleton className="h-9 w-16" />
            </div>
          ))}
        </div>
      ) : s.departments.length === 0 ? (
        <p className="flex items-center gap-2.5 rounded-[14px] border border-line bg-ok/5 px-4 py-4 text-[13px] font-medium text-ok">
          <CircleCheck className="size-[18px] shrink-0" aria-hidden />
          {t("Все ставки заняты")}
        </p>
      ) : (
        s.departments.map((d) => <Department key={d.nodeId} d={d} />)
      )}

      {s && s.unfilled.length > 0 && (
        <div className="flex flex-wrap items-center justify-between gap-3 rounded-xl border border-line px-4 py-3">
          <p className="flex min-w-0 items-start gap-2.5 text-[12.5px] text-ink-2">
            <ListTree className="mt-0.5 size-4 shrink-0 text-ink-3" aria-hidden />
            <span>
              {t("{names} — структура не заполнена, нехватку посчитать нельзя", { names: s.unfilled.map((u) => t(u.name)).join(", ") })}
            </span>
          </p>
          <Link href="/hr/org" className="inline-flex shrink-0 items-center gap-1 text-[12.5px] font-semibold text-accent-strong hover:text-ink">
            {t("Заполнить")} →
          </Link>
        </div>
      )}

      {s && s.regionsWithoutSvr.length > 0 && (
        <div className="flex flex-col gap-2.5">
          <p className="flex items-center gap-2 text-[13px] font-semibold text-ink">
            <UserRoundX className="size-4 text-warn" aria-hidden />
            {t("Регионы без супервайзера · {n}", { n: s.regionsWithoutSvr.length })}
          </p>
          <div className="flex flex-wrap gap-1.5">
            {s.regionsWithoutSvr.map((r) => (
              <Link
                key={r.nodeId}
                href={orgNode(r.nodeId)}
                className="rounded-lg bg-warn/12 px-2.5 py-1 text-[11px] font-semibold text-warn transition-colors duration-150 hover:bg-warn/20 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-warn"
              >
                {r.name}
              </Link>
            ))}
          </div>
        </div>
      )}
    </section>
  );
}

function Department({ d }: { d: StaffingDepartment }) {
  const t = useT();
  const max = Math.max(...d.units.map((u) => u.shortage), 1);
  const pct = d.positions > 0 ? Math.round((d.filled / d.positions) * 100) : 0;
  return (
    <div className="overflow-hidden rounded-[14px] border border-line bg-muted/30">
      <div className="flex flex-wrap items-center justify-between gap-3 border-b border-line px-4 py-3">
        <div className="flex min-w-0 items-center gap-3">
          <span className="grid size-8 shrink-0 place-items-center rounded-lg bg-accent/12 text-accent" aria-hidden>
            <Users className="size-4" />
          </span>
          <div className="min-w-0">
            <p className="text-[14px] font-bold text-ink">{t(d.name)}</p>
            <p className="text-[12px] text-ink-4">
              {t("{filled} из {positions} занято · {pct}%", { filled: d.filled, positions: d.positions, pct })}
              {d.head && ` · ${d.head}`}
            </p>
          </div>
        </div>
        <span className="rounded-lg bg-bad/12 px-2.5 py-1 text-[12px] font-semibold text-bad">{t("не хватает {n}", { n: d.shortage })}</span>
      </div>
      <ul className="divide-y divide-line">
        {d.units.map((u) => {
          const bar = barOf(u, max);
          return (
            <li key={u.nodeId}>
              <Link
                href={orgNode(u.nodeId)}
                className="group flex items-center gap-4 px-4 py-2.5 transition-colors duration-150 hover:bg-muted/60 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-accent max-md:gap-3"
              >
                <span className="min-w-0 shrink-0 md:w-[240px] max-md:flex-1">
                  <span className="block truncate text-[13px] font-semibold text-ink" title={u.name}>
                    {u.name}
                  </span>
                  <span className={`block truncate text-[11px] ${u.personMissing ? "text-warn" : "text-ink-4"}`}>
                    {u.personMissing ? t("ФИО не указано") : u.person ?? "—"} · {t("{filled} из {positions} занято", { filled: u.filled, positions: u.positions })}
                  </span>
                </span>
                <span className="flex h-2.5 flex-1 overflow-hidden rounded-full max-md:hidden" aria-hidden>
                  <span className="h-full bg-bad" style={{ width: `${bar.recruiting}%` }} />
                  <span className="h-full bg-warn/60" style={{ width: `${bar.notOpened}%` }} />
                </span>
                <span className="shrink-0 text-right">
                  <span className="block text-[14px] font-bold tabular-nums text-ink">{t("{n} чел.", { n: u.shortage })}</span>
                  <span className={`block text-[11px] font-semibold ${u.recruiting > 0 ? "text-bad" : "text-warn"}`}>
                    {u.recruiting > 0 ? t("{n} в подборе", { n: u.recruiting }) : t("вакансия не открыта")}
                  </span>
                </span>
                <ChevronRight className="size-4 shrink-0 text-ink-4 transition-colors group-hover:text-ink" aria-hidden />
              </Link>
            </li>
          );
        })}
      </ul>
      {d.more > 0 && (
        <Link href={orgNode(d.nodeId)} className="block border-t border-line px-4 py-2 text-[12px] font-semibold text-accent-strong hover:text-ink">
          {t("Ещё {n}", { n: d.more })} →
        </Link>
      )}
    </div>
  );
}

// ---------- Сотрудники на замену ----------

function ReplacementsColumn({ load, rows, canConfirm, threshold, onRequest, onRetry }: {
  load: Load<Replacements>;
  rows: ReplacementRow[] | null;
  canConfirm: boolean;
  threshold: number;
  onRequest: (rows: ReplacementRow[]) => Promise<void>;
  onRetry: () => void;
}) {
  const t = useT();
  const [busy, setBusy] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const run = async (key: string, list: ReplacementRow[]) => {
    setBusy(key);
    setError(null);
    try {
      await onRequest(list);
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setBusy(null);
    }
  };
  const open = (rows ?? []).filter((r) => !r.requested);
  const shown = (rows ?? []).slice(0, 5);
  const months = load.status === "ready" ? load.data.months : [];
  const rule = t("ТП, у которых план < {p}% три закрытых месяца подряд", { p: Math.round(threshold * 100) });

  return (
    <>
      <div className="flex items-center gap-2">
        <h3 id="staffing-repl" className="text-[15px] font-bold text-ink">
          {t("Сотрудники на замену")}
        </h3>
        {rows && rows.length > 0 && <span className="rounded-md bg-violet/12 px-2 py-0.5 text-[12px] font-bold text-violet-strong">{rows.length}</span>}
      </div>
      <p className="-mt-1.5 text-[12px] text-ink-4">{rule}</p>

      {load.status === "loading" ? (
        <div className="flex flex-col gap-2 rounded-[14px] border border-line bg-muted/30 p-4">
          {[0, 1, 2].map((i) => (
            <div key={i} className="flex items-center gap-3">
              <Skeleton className="size-[34px] rounded-full" />
              <Skeleton className="h-8 flex-1" />
              <Skeleton className="h-9 w-24" />
            </div>
          ))}
        </div>
      ) : load.status === "error" ? (
        <div role="alert" className="flex flex-col items-start gap-2 rounded-[14px] border border-line px-4 py-4">
          <p className="text-[13px] text-ink-2">{t("Не удалось загрузить агентов на замену")}</p>
          <button type="button" className={`${outlineButton} h-8 px-3`} onClick={onRetry}>
            <RefreshCw className="size-4" aria-hidden />
            {t("Повторить")}
          </button>
        </div>
      ) : !load.data.available ? (
        <p className="rounded-[14px] border border-line px-4 py-4 text-[13px] text-ink-3">{t(load.data.reason ?? "Нет доступа к данным «Продаж».")}</p>
      ) : shown.length === 0 ? (
        <div className="flex flex-col items-center gap-2 rounded-[14px] border border-line px-4 py-8 text-center">
          <UserRoundCheck className="size-6 text-ok" aria-hidden />
          <p className="max-w-[320px] text-[13px] text-ink-2">
            {t("Таких агентов нет: каждый ТП хотя бы в одном из трёх месяцев выполнил {p}% плана или больше.", { p: Math.round(threshold * 100) })}
          </p>
        </div>
      ) : (
        <ul className="divide-y divide-line overflow-hidden rounded-[14px] border border-line bg-muted/30">
          {shown.map((r) => (
            <li key={r.agentId} className="flex items-center gap-3 px-3.5 py-3">
              <Link href={`/sales/agents/${r.agentId}`} className="flex min-w-0 flex-1 items-center gap-3 rounded-lg focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-accent">
                <span className="grid size-[34px] shrink-0 place-items-center rounded-full bg-violet/12 text-[12px] font-bold text-violet-strong" aria-hidden>
                  {r.initials}
                </span>
                <span className="min-w-0">
                  <span className="block truncate text-[13px] font-semibold text-ink hover:underline">{r.name}</span>
                  <span className="block truncate text-[11px] text-ink-4">{[t("ТП"), r.region, r.direction].filter(Boolean).join(" · ")}</span>
                  {r.requested && <span className="mt-0.5 inline-block rounded bg-violet/12 px-1.5 text-[10.5px] font-semibold text-violet-strong">{t("заявка создана")}</span>}
                </span>
              </Link>
              <MonthBars months={r.months} />
              {canConfirm && r.requested && <span className="size-[30px] shrink-0" aria-hidden />}
              {canConfirm && !r.requested && (
                <button
                  type="button"
                  title={t("Подобрать замену")}
                  aria-label={t("Подобрать замену: {name}", { name: r.name })}
                  disabled={busy !== null}
                  onClick={() => void run(`one:${r.agentId}`, [r])}
                  className="grid size-[30px] shrink-0 place-items-center rounded-lg bg-violet/12 text-violet-strong transition-colors hover:bg-violet/20 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-violet disabled:opacity-60"
                >
                  {busy === `one:${r.agentId}` ? <Loader2 className="size-4 animate-spin" aria-hidden /> : <UserRoundPlus className="size-4" aria-hidden />}
                </button>
              )}
            </li>
          ))}
        </ul>
      )}

      {error && <p className="text-[12px] text-bad">{error}</p>}
      {load.status === "ready" && load.data.available && rows && rows.length > 0 && (
        <div className="flex items-center gap-3">
          {canConfirm && open.length > 0 && (
            <button
              type="button"
              disabled={busy !== null}
              onClick={() => void run("all", open)}
              className="inline-flex h-10 flex-1 items-center justify-center gap-2 rounded-[10px] bg-violet/12 text-[13px] font-semibold text-violet-strong transition-colors hover:bg-violet/20 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-violet disabled:opacity-60"
            >
              {busy === "all" ? <Loader2 className="size-4 animate-spin" aria-hidden /> : <UserRoundPlus className="size-4" aria-hidden />}
              {t("Подобрать замену всем {n}", { n: open.length })}
            </button>
          )}
          <Link href="/hr/replacements" className="ml-auto inline-flex shrink-0 items-center gap-1 text-[12.5px] font-semibold text-accent-strong hover:text-ink">
            {t("Все")} →
          </Link>
        </div>
      )}
      {months.length > 0 && load.status === "ready" && load.data.available && (rows?.length ?? 0) === 0 && (
        <Link href="/hr/replacements" className="self-end text-[12.5px] font-semibold text-accent-strong hover:text-ink">
          {t("Все")} →
        </Link>
      )}
    </>
  );
}

/** Три мини-столбика (трек 14×26, заливка снизу пропорционально %), над ними процент, под ними месяц. */
function MonthBars({ months }: { months: ReplacementRow["months"] }) {
  const t = useT();
  return (
    <span className="flex shrink-0 items-end gap-1.5" aria-label={months.map((m) => `${t(monthShort(m.key))}: ${m.pct ?? "—"}%`).join(", ")}>
      {months.map((m) => (
        <span key={m.key} className="flex w-[26px] flex-col items-center gap-0.5" aria-hidden>
          <span className="text-[9px] font-bold tabular-nums text-bad">{m.pct == null ? "—" : `${m.pct}%`}</span>
          <span className="relative h-[26px] w-[14px] overflow-hidden rounded-[4px] bg-ink/[0.06]">
            <span className="absolute inset-x-0 bottom-0 rounded-[3px] bg-bad" style={{ height: `${Math.min(100, Math.max(0, m.pct ?? 0))}%` }} />
          </span>
          <span className="text-[9px] text-ink-4">{t(monthShort(m.key))}</span>
        </span>
      ))}
    </span>
  );
}
