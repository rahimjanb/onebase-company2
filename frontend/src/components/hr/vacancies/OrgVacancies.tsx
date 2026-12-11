"use client";

import { BriefcaseBusiness, ExternalLink, Info, Search, Send, X } from "lucide-react";
import Link from "next/link";
import { useRouter, useSearchParams } from "next/navigation";
import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { Sheet } from "@/components/analytik/simulator/SimSheet";
import { Check, VacancyFields, buttonCls, inputCls, labelCls, primaryCls, vacancyBody, type VacancyDraft } from "@/components/hr/vacancies/VacancyFields";
import { useT } from "@/i18n/client";
import { bff } from "@/lib/bff";
import { plural } from "@/lib/format";
import {
  clampHeadcount,
  filterVacancies,
  groupVacancies,
  pathLine,
  rowsForNode,
  searchVacancies,
  vacancyCounts,
  type OrgVacancies as OrgVacanciesData,
  type OrgVacancyFilter,
  type OrgVacancyRequest,
  type OrgVacancyRow,
} from "@/lib/org-vacancies";
import type { HiringRequest } from "@/lib/recruitment";

const VACANCY: Record<string, string> = { Draft: "черновик", Open: "открыта", Paused: "на паузе", Closed: "закрыта" };

/**
 * «Заявки на сотрудника» → «Вакансии оргструктуры»: каждая вакансия штатного расписания (узел оргструктуры) — сколько свободно и какие
 * заявки её уже закрывают. HR открывает вакансию по ставке (поля, открыть сразу, поиск HH), руководитель отдела подаёт заявку в HR.
 * ?orgNode= — переход из «Оргструктуры»: ветка узла и его панель.
 */
export function OrgVacancies({ onRequest }: { onRequest: (r: HiringRequest) => void }) {
  const t = useT();
  const router = useRouter();
  const params = useSearchParams();
  const nodeParam = params.get("orgNode");
  const [data, setData] = useState<OrgVacanciesData | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [filter, setFilter] = useState<OrgVacancyFilter>(nodeParam ? "all" : "free");
  const [query, setQuery] = useState("");
  const [open, setOpen] = useState<string | null>(null);
  const opened = useRef<string | null>(null);

  const load = useCallback(async () => {
    try {
      setData(await bff<OrgVacanciesData>("hr/org/vacancies"));
      setError(null);
    } catch (e) {
      setError((e as Error).message);
    }
  }, []);
  useEffect(() => {
    void load();
  }, [load]);

  // Переход из «Оргструктуры»: узел с вакансиями — сразу его панель (один раз на параметр).
  useEffect(() => {
    if (!data || !nodeParam || opened.current === nodeParam) return;
    opened.current = nodeParam;
    if (data.rows.some((r) => r.nodeId === nodeParam)) setOpen(nodeParam);
    setFilter("all");
  }, [data, nodeParam]);

  const scope = useMemo(() => (data ? rowsForNode(data.rows, nodeParam) : []), [data, nodeParam]);
  const counts = vacancyCounts(scope);
  const groups = groupVacancies(searchVacancies(filterVacancies(scope, filter), query));
  const branch = useMemo(() => {
    if (!data || !nodeParam) return null;
    const own = data.rows.find((r) => r.nodeId === nodeParam);
    if (own) return own.title;
    const child = data.rows.find((r) => r.ancestorIds.includes(nodeParam));
    return child ? child.path[child.ancestorIds.indexOf(nodeParam)] : t("узел без вакансий");
  }, [data, nodeParam, t]);
  const current = data?.rows.find((r) => r.nodeId === open) ?? null;
  const total = scope.reduce((s, r) => ({ vacancies: s.vacancies + r.vacancies, free: s.free + r.free, covered: s.covered + Math.min(r.covered, r.vacancies) }), {
    vacancies: 0,
    free: 0,
    covered: 0,
  });

  if (error) return <p className="rounded-xl bg-bad-soft px-4 py-3 text-[13px] text-bad">{error}</p>;
  if (!data) return <p className="text-sm text-ink-3">{t("Загрузка…")}</p>;
  if (!data.available)
    return (
      <p className="flex items-start gap-2 rounded-xl border border-line bg-surface px-4 py-3 text-[13px] text-ink-2">
        <Info aria-hidden className="mt-0.5 size-4 shrink-0 text-ink-3" />
        {t(data.reason ?? "Нет доступа.")}
      </p>
    );

  return (
    <div className="grid gap-4">
      <div className="flex flex-wrap items-end justify-between gap-3">
        <dl className="flex flex-wrap gap-x-8 gap-y-2">
          <Stat label={t("Вакансий в расписании")} value={total.vacancies} />
          <Stat label={t("Без заявки")} value={total.free} tone={total.free > 0 ? "bad" : undefined} />
          <Stat label={t("В работе")} value={total.covered} />
        </dl>
        <Link href="/hr/org" className="inline-flex items-center gap-1 text-[13px] text-accent-strong hover:underline">
          <ExternalLink aria-hidden className="size-3.5" />
          {t("Оргструктура")}
        </Link>
      </div>

      {nodeParam && (
        <div className="flex flex-wrap items-center gap-2 rounded-xl border border-line bg-surface px-3.5 py-2.5 text-[13px] text-ink-2">
          {t("Ветка: {name}", { name: branch ?? "" })}
          <button type="button" onClick={() => router.replace("/hr/recruitment/requests")} className="inline-flex items-center gap-1 text-accent-strong hover:underline">
            <X aria-hidden className="size-3.5" />
            {t("показать все")}
          </button>
        </div>
      )}

      <div className="flex flex-wrap items-center gap-2">
        {(
          [
            ["free", "Без заявки"],
            ["work", "В работе"],
            ["all", "Все"],
          ] as const
        ).map(([k, label]) => (
          <button
            key={k}
            type="button"
            aria-pressed={filter === k}
            onClick={() => setFilter(k)}
            className={`h-9 rounded-full border px-3.5 text-[13px] font-medium ${filter === k ? "border-ink bg-ink text-surface-solid" : "border-line bg-surface text-ink-2 hover:text-ink"}`}
          >
            {t(label)} <span className="tabular-nums opacity-70">{counts[k]}</span>
          </button>
        ))}
        <label className="relative ml-auto w-full sm:w-64">
          <Search aria-hidden className="pointer-events-none absolute left-3 top-1/2 size-4 -translate-y-1/2 text-ink-3" />
          <input value={query} onChange={(e) => setQuery(e.target.value)} placeholder={t("Регион, роль, PM")} aria-label={t("Поиск")} className={`${inputCls} h-9 pl-9`} />
        </label>
      </div>

      {groups.length === 0 ? (
        <div className="rounded-2xl border border-dashed border-line px-6 py-10 text-center text-[14px] text-ink-3">
          {filter === "free" && scope.length > 0
            ? t("Все вакансии оргструктуры уже в заявках.")
            : scope.length === 0
              ? t("В оргструктуре нет вакансий. Вакансии ставит HR в «Оргструктуре» — у узла поле «Вакансии».")
              : t("Ничего не найдено.")}
        </div>
      ) : (
        groups.map((g) => (
          <section key={g.key} className="grid gap-2">
            <h3 className="truncate px-1 text-[12.5px] text-ink-3">
              <span className="font-semibold text-ink-2">{t(g.title)}</span>
              {g.rows[0].path.length > 1 && ` · ${g.rows[0].path.slice(0, -1).join(" › ")}`}
            </h3>
            <ul className="overflow-hidden rounded-2xl border border-line bg-surface">
              {g.rows.map((r) => (
                <li key={r.nodeId} className="border-b border-line last:border-b-0">
                  <button
                    type="button"
                    data-org-vacancy={r.nodeId}
                    onClick={() => setOpen(r.nodeId)}
                    className="flex w-full flex-wrap items-center gap-x-4 gap-y-2 px-4 py-3 text-left hover:bg-muted focus-visible:bg-muted focus-visible:outline-none sm:px-5"
                  >
                    <span className="min-w-0 flex-1 basis-[220px]">
                      <span className="block truncate text-[14.5px] font-semibold text-ink">{r.title}</span>
                      <span className="block truncate text-[12.5px] text-ink-2">
                        {r.position}
                        {r.kind === "region" && r.personName ? ` · ${t("СВР {name}", { name: r.personName })}` : ""}
                      </span>
                    </span>
                    <span className="text-[12.5px] tabular-nums text-ink-2">
                      {t(plural(r.vacancies, ["{n} вакансия", "{n} вакансии", "{n} вакансий"]), { n: r.vacancies })} ·{" "}
                      {t("{filled} из {positions} занято", { filled: r.filled, positions: r.positions })}
                    </span>
                    <span className="flex flex-wrap gap-1.5">
                      {r.free > 0 && <Chip tone="bad" text={t("Без заявки: {n}", { n: r.free })} />}
                      {r.requests.map((q) => (
                        <Chip key={q.id} tone={q.status === "Submitted" ? "warn" : "ok"} text={requestChip(q, t)} />
                      ))}
                    </span>
                  </button>
                </li>
              ))}
            </ul>
          </section>
        ))
      )}

      {current && (
        <VacancyPanel
          key={current.nodeId}
          row={current}
          data={data}
          onClose={() => setOpen(null)}
          onDone={async (request) => {
            onRequest(request);
            await load();
          }}
        />
      )}
    </div>
  );
}

function requestChip(q: OrgVacancyRequest, t: ReturnType<typeof useT>) {
  if (q.status === "Submitted") return t("№ {n} ждёт HR", { n: q.number });
  return `${q.vacancyCode ?? `№ ${q.number}`} · ${t(VACANCY[q.vacancyStatus ?? ""] ?? "вакансия")}`;
}

function Stat({ label, value, tone }: { label: string; value: number; tone?: "bad" }) {
  return (
    <div>
      <dt className="text-[12px] text-ink-3">{label}</dt>
      <dd className={`text-[22px] font-semibold tabular-nums ${tone === "bad" ? "text-bad" : "text-ink"}`}>{value}</dd>
    </div>
  );
}

function Chip({ tone, text }: { tone: "bad" | "warn" | "ok"; text: string }) {
  const cls = { bad: "bg-bad-soft text-bad", warn: "bg-warn-soft text-warn", ok: "bg-ok-soft text-ok" }[tone];
  return <span className={`inline-flex h-6 shrink-0 items-center rounded-md px-2 text-[12px] font-medium ${cls}`}>{text}</span>;
}

type OpenResult = { request: HiringRequest; searchStarted: boolean; searchError: string | null };

/**
 * Панель вакансии оргструктуры: ставки узла, заявки, которые их закрывают, и действие — HR открывает вакансию (поля, открыть сразу, поиск
 * HH), руководитель отдела подаёт заявку в HR. Свободных ставок нет — новая заявка не нужна.
 */
function VacancyPanel({
  row,
  data,
  onClose,
  onDone,
}: {
  row: OrgVacancyRow;
  data: OrgVacanciesData;
  onClose: () => void;
  onDone: (request: HiringRequest) => Promise<void>;
}) {
  const t = useT();
  const [draft, setDraft] = useState<VacancyDraft>({
    title: row.position,
    city: row.city ?? "",
    employment: "full",
    salaryFrom: "",
    salaryTo: "",
    description: "",
    requirements: "",
    conditions: "",
    headcount: String(Math.max(1, row.free)),
  });
  const [openNow, setOpenNow] = useState(true);
  const [search, setSearch] = useState(false);
  const [reason, setReason] = useState("");
  const [desiredStart, setDesiredStart] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [opened, setOpened] = useState<OpenResult | null>(null);
  const [sent, setSent] = useState<HiringRequest | null>(null);

  const mode = opened || sent ? "done" : row.free <= 0 ? "full" : data.canOpen && row.departmentId ? "open" : row.canRequest && row.departmentId ? "request" : "none";
  const headcount = clampHeadcount(draft.headcount, row.free);

  const submit = async () => {
    setBusy(true);
    setError(null);
    try {
      if (mode === "open") {
        const res = await bff<OpenResult>(`hr/org/vacancies/${row.nodeId}/open`, {
          method: "POST",
          body: JSON.stringify({ vacancy: { ...vacancyBody(draft, row.departmentId!), headcount }, open: openNow, startSearch: search, comment: reason.trim() || null }),
        });
        setOpened(res);
        await onDone(res.request);
      } else {
        const res = await bff<HiringRequest>(`hr/org/vacancies/${row.nodeId}/request`, {
          method: "POST",
          body: JSON.stringify({
            position: draft.title.trim(),
            headcount,
            reason: reason.trim() || null,
            requirements: draft.requirements.trim() || null,
            salaryFrom: draft.salaryFrom ? Number(draft.salaryFrom) : null,
            salaryTo: draft.salaryTo ? Number(draft.salaryTo) : null,
            desiredStart: desiredStart || null,
          }),
        });
        setSent(res);
        await onDone(res);
      }
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setBusy(false);
    }
  };

  const result = opened?.request ?? null;

  return (
    <Sheet
      open
      onClose={onClose}
      label="Вакансия оргструктуры"
      width="md:w-[560px]"
      header={
        <div className="min-w-0">
          <div className="flex items-center gap-2 text-[11.5px] font-semibold uppercase tracking-[0.04em] text-accent-strong">
            <BriefcaseBusiness aria-hidden className="size-3.5" />
            {t("Вакансия оргструктуры")}
          </div>
          <div className="mt-0.5 truncate text-[12px] text-ink-3">{pathLine(row) || t("Управляющая команда")}</div>
        </div>
      }
      footer={
        mode === "open" || mode === "request" ? (
          <button type="button" disabled={busy || draft.title.trim().length < 2} onClick={() => void submit()} className={primaryCls}>
            {mode === "open" ? <BriefcaseBusiness aria-hidden className="size-4" /> : <Send aria-hidden className="size-4" />}
            {busy ? t("Сохранение…") : mode === "request" ? t("Отправить в HR") : openNow ? t("Открыть вакансию") : t("Создать черновик вакансии")}
          </button>
        ) : (
          <button type="button" onClick={onClose} className={buttonCls}>
            {t("Закрыть")}
          </button>
        )
      }
    >
      <div className="grid gap-4 py-4">
        <div>
          <span className="block text-[17px] font-bold text-ink">{row.title}</span>
          <span className="block text-[13px] text-ink-2">
            {row.department ? `${t(row.department)} · ` : ""}
            {row.kind === "region" ? t("СВР: {name}", { name: row.personName ?? t("нет") }) : row.personName ? row.personName : t("ФИО не указано")}
          </span>
        </div>

        <dl className="grid grid-cols-4 gap-2 rounded-xl bg-muted px-3.5 py-3">
          {(
            [
              ["Ставок", row.positions],
              ["Занято", row.filled],
              ["Вакансий", row.vacancies],
              ["Без заявки", row.free],
            ] as const
          ).map(([label, value]) => (
            <div key={label}>
              <dt className="text-[11.5px] text-ink-3">{t(label)}</dt>
              <dd className={`text-[18px] font-semibold tabular-nums ${label === "Без заявки" && value > 0 ? "text-bad" : "text-ink"}`}>{value}</dd>
            </div>
          ))}
        </dl>

        {row.requests.length > 0 && (
          <section className="grid gap-2">
            <h3 className="text-[12px] font-semibold uppercase tracking-[0.05em] text-ink-3">{t("Уже в работе")}</h3>
            <ul className="grid gap-1.5">
              {row.requests.map((q) => (
                <li key={q.id} className="flex flex-wrap items-center gap-x-3 gap-y-1 rounded-lg border border-line px-3 py-2 text-[13px]">
                  <span className="font-medium text-ink">
                    {q.kind === "Replacement" ? t("Замена: {name}", { name: q.replacedName ?? "—" }) : t("Заявка № {n}", { n: q.number })}
                  </span>
                  <span className="tabular-nums text-ink-2">{t("{n} чел.", { n: q.headcount })}</span>
                  <Chip tone={q.status === "Submitted" ? "warn" : "ok"} text={requestChip(q, t)} />
                  {q.vacancyId && (
                    <Link href={`/hr/recruitment/vacancies/${q.vacancyId}`} className="ml-auto inline-flex items-center gap-1 text-accent-strong hover:underline">
                      <ExternalLink aria-hidden className="size-3.5" />
                      {t("в «Подборе»")}
                    </Link>
                  )}
                </li>
              ))}
            </ul>
          </section>
        )}

        {mode === "done" && (
          <div className="grid gap-2 rounded-xl border border-ok/40 bg-ok-soft px-3.5 py-3 text-[13px] text-ink">
            {result ? (
              <>
                <span>
                  {t("Вакансия {code}", { code: result.vacancyCode ?? "" })} «{result.vacancyTitle}» · {t(VACANCY[result.vacancyStatus ?? ""] ?? "")}
                </span>
                <span className="flex flex-wrap gap-3">
                  {result.vacancyId && (
                    <Link href={`/hr/recruitment/vacancies/${result.vacancyId}`} className="inline-flex items-center gap-1 text-accent-strong hover:underline">
                      <ExternalLink aria-hidden className="size-3.5" />
                      {t("Открыть в «Подборе»")}
                    </Link>
                  )}
                  <Link href="/hr/recruitment/hh-search" className="inline-flex items-center gap-1 text-accent-strong hover:underline">
                    <Search aria-hidden className="size-3.5" />
                    {t("Поиск HH")}
                  </Link>
                </span>
                {opened?.searchStarted && <span className="text-[12.5px] text-ink-2">{t("Поиск кандидатов на HH запущен — результаты в «Подборе» → «HeadHunter AI Search».")}</span>}
                {opened?.searchError && <span className="text-[12.5px] text-warn">{t("Поиск HH не запущен: {error}", { error: opened.searchError })}</span>}
              </>
            ) : (
              sent && <span>{t("Заявка № {n} отправлена в HR — решение придёт уведомлением.", { n: sent.number })}</span>
            )}
          </div>
        )}

        {mode === "full" && <p className="rounded-lg bg-muted px-3 py-2 text-[13px] text-ink-2">{t("Все вакансии узла уже в работе — новая заявка не нужна.")}</p>}
        {mode === "none" && (
          <p className="rounded-lg bg-muted px-3 py-2 text-[13px] text-ink-2">
            {row.departmentId
              ? t("Заявку по этой ставке подаёт руководитель отдела «{name}» или HR.", { name: t(row.department ?? "—") })
              : t("У ветки не указан отдел — заявку не к чему привязать.")}
          </p>
        )}

        {(mode === "open" || mode === "request") && (
          <section className="grid gap-3">
            <h3 className="text-[12px] font-semibold uppercase tracking-[0.05em] text-ink-3">{mode === "open" ? t("Вакансия") : t("Заявка в HR")}</h3>
            {mode === "open" ? (
              <>
                <VacancyFields draft={draft} onChange={setDraft} maxHeadcount={row.free} />
                <fieldset className="grid gap-2 rounded-xl border border-line p-3">
                  <legend className="px-1 text-[12.5px] font-medium text-ink-2">{t("Что сделать")}</legend>
                  <Check checked={openNow} onChange={setOpenNow} title={t("Открыть вакансию сразу")} hint={t("Иначе — черновик, его можно дополнить в «Подборе».")} />
                  <Check
                    checked={search}
                    onChange={setSearch}
                    title={t("Запустить поиск на HeadHunter")}
                    hint={t("HeadHunter AI Search подберёт резюме по вакансии; открытие контактов — платное, только с подтверждением.")}
                  />
                </fieldset>
              </>
            ) : (
              <>
                <label>
                  <span className={labelCls}>{t("Должность")} *</span>
                  <input value={draft.title} onChange={(e) => setDraft({ ...draft, title: e.target.value })} maxLength={200} className={`${inputCls} h-10`} />
                </label>
                <div className="grid grid-cols-2 gap-3">
                  <label>
                    <span className={labelCls}>{t("Сколько человек")}</span>
                    <input type="number" min={1} max={row.free} value={draft.headcount} onChange={(e) => setDraft({ ...draft, headcount: e.target.value })} className={`${inputCls} h-10 tabular-nums`} />
                  </label>
                  <label>
                    <span className={labelCls}>{t("Когда нужен")}</span>
                    <input type="date" value={desiredStart} onChange={(e) => setDesiredStart(e.target.value)} className={`${inputCls} h-10`} />
                  </label>
                  <label>
                    <span className={labelCls}>{t("Зарплата от, сум")}</span>
                    <input type="number" min={0} value={draft.salaryFrom} onChange={(e) => setDraft({ ...draft, salaryFrom: e.target.value })} className={`${inputCls} h-10 tabular-nums`} />
                  </label>
                  <label>
                    <span className={labelCls}>{t("до, сум")}</span>
                    <input type="number" min={0} value={draft.salaryTo} onChange={(e) => setDraft({ ...draft, salaryTo: e.target.value })} className={`${inputCls} h-10 tabular-nums`} />
                  </label>
                </div>
                <label>
                  <span className={labelCls}>{t("Требования к кандидату")}</span>
                  <textarea value={draft.requirements} onChange={(e) => setDraft({ ...draft, requirements: e.target.value })} rows={2} className={`${inputCls} py-2`} />
                </label>
              </>
            )}
            <label>
              <span className={labelCls}>{mode === "open" ? t("Комментарий к заявке") : t("Причина")}</span>
              <input value={reason} onChange={(e) => setReason(e.target.value)} maxLength={500} className={`${inputCls} h-10`} placeholder={t("Новые маршруты, рост объёма…")} />
            </label>
            {row.free > 1 && headcount > row.free && <p className="text-[12.5px] text-warn">{t("Свободно ставок: {n}.", { n: row.free })}</p>}
          </section>
        )}

        {error && <p className="rounded-lg bg-bad-soft px-3 py-2 text-[13px] text-bad">{error}</p>}
      </div>
    </Sheet>
  );
}
