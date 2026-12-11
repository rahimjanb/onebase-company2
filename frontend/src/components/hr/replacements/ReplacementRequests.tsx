"use client";

import { BriefcaseBusiness, ExternalLink, Info, Search, UserRoundX, XCircle } from "lucide-react";
import Link from "next/link";
import { useRouter, useSearchParams } from "next/navigation";
import { useEffect, useMemo, useState } from "react";
import { Sheet } from "@/components/analytik/simulator/SimSheet";
import { ReplacementPanel } from "@/components/hr/org/OrgReplacements";
import { Avatar } from "@/components/hr/org/OrgBits";
import { Check, VacancyFields, buttonCls, inputCls, labelCls, primaryCls, vacancyBody, type VacancyDraft } from "@/components/hr/vacancies/VacancyFields";
import { useLocale, useT } from "@/i18n/client";
import { formatDate } from "@/i18n/core";
import { bff } from "@/lib/bff";
import type { ReplacementCandidate, Replacements } from "@/lib/hr-org";
import type { HiringRequest } from "@/lib/recruitment";

/** Итог проверки окна: ТП последнего месяца, оцениваются (план во всех трёх месяцах), без плана, ниже 30% не каждый месяц. */
type ReplacementCheck = { agents: number; evaluated: number; noPlan: number; failedSome: number };
type Proposals = Replacements & { check?: ReplacementCheck | null };

export type ReplacementsView = { proposals: Proposals; requests: HiringRequest[]; canManage: boolean; canEditOrg: boolean };

type Filter = "new" | "work" | "closed" | "all";
type Row =
  | { key: string; type: "proposal"; c: ReplacementCandidate; at: string | null; group: Filter }
  | { key: string; type: "request"; r: HiringRequest; at: string; group: Filter };

const pct = (e: number | null) => (e === null ? "—" : `${Math.round(e * 100)}%`);

/** Группа строки: новые — ждут решения HR; в работе — открыта вакансия; закрыто — отклонено, отозвано или вакансия закрыта. */
function groupOf(r: HiringRequest): Filter {
  if (r.status === "Submitted") return "new";
  if (r.status === "Approved" && r.vacancyStatus && r.vacancyStatus !== "Closed") return "work";
  return "closed";
}

/**
 * HR → «Заявки на замену»: предложения OneBase (ТП, три закрытых месяца подряд ниже 30% плана) и заявки руководителей на замену своих
 * сотрудников. HR подтверждает, заполняет вакансию, открывает её, ставит +1 вакансию в штатное расписание и запускает поиск HH — или отклоняет.
 */
export function ReplacementRequests({ initial }: { initial: ReplacementsView }) {
  const t = useT();
  const locale = useLocale();
  const router = useRouter();
  const params = useSearchParams();
  const [data, setData] = useState(initial);
  useEffect(() => setData(initial), [initial]);
  const [filter, setFilter] = useState<Filter>("new");
  const [open, setOpen] = useState<string | null>(() => (params.get("request") ? `r:${params.get("request")}` : null));
  useEffect(() => {
    const id = params.get("request");
    if (id) setOpen(`r:${id}`);
  }, [params]);

  const rows = useMemo<Row[]>(() => {
    const requested = new Set(data.requests.filter((r) => groupOf(r) !== "closed").map((r) => r.replacedLinkoUserId).filter(Boolean));
    const proposals: Row[] = data.proposals.candidates
      .filter((c) => c.status !== "kept" && !c.request && !requested.has(c.agentId))
      .map((c) => ({ key: `p:${c.agentId}`, type: "proposal", c, at: null, group: "new" }));
    const requests: Row[] = data.requests.map((r) => ({ key: `r:${r.id}`, type: "request", r, at: r.createdAt, group: groupOf(r) }));
    return [...proposals, ...requests];
  }, [data]);
  const counts = { new: 0, work: 0, closed: 0, all: rows.length } as Record<Filter, number>;
  for (const r of rows) counts[r.group]++;
  const shown = rows.filter((r) => filter === "all" || r.group === filter);
  const current = rows.find((r) => r.key === open) ?? null;

  const reload = async () => setData(await bff<ReplacementsView>("hr/replacements"));
  const when = (iso: string) => formatDate(new Date(iso), locale, { day: "numeric", month: "short" });

  return (
    <div className="pb-24 lg:pb-6">
      <div className="mb-4 flex flex-wrap gap-2">
        {(
          [
            ["new", "Новые"],
            ["work", "В работе"],
            ["closed", "Закрытые"],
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
      </div>

      {!data.proposals.available && data.proposals.reason && (
        <p className="mb-4 flex items-start gap-2 rounded-xl border border-line bg-surface px-4 py-3 text-[13px] text-ink-2">
          <Info aria-hidden className="mt-0.5 size-4 shrink-0 text-ink-3" />
          {t(data.proposals.reason)}
        </p>
      )}

      {shown.length === 0 ? (
        <div className="rounded-2xl border border-dashed border-line px-6 py-10 text-center text-[14px] text-ink-3">
          {filter === "new"
            ? t("Новых заявок нет. Предложения OneBase появляются, когда ТП три закрытых месяца подряд выполняет план меньше чем на 30%; руководители выдвигают своих сотрудников из «Оргструктуры».")
            : t("Здесь пока пусто.")}
          {filter === "new" && data.proposals.check && data.proposals.months.length > 0 && <CheckLine data={data.proposals} />}
        </div>
      ) : (
        <ul className="overflow-hidden rounded-2xl border border-line bg-surface">
          {shown.map((row) => (
            <li key={row.key} className="border-b border-line last:border-b-0">
              <button
                type="button"
                data-replacement-row={row.key}
                onClick={() => setOpen(row.key)}
                className="flex w-full flex-wrap items-center gap-x-4 gap-y-2 px-4 py-3 text-left hover:bg-muted focus-visible:bg-muted focus-visible:outline-none sm:px-5"
              >
                {row.type === "proposal" ? (
                  <>
                    <span className="flex min-w-0 flex-1 basis-[240px] items-center gap-3">
                      <Avatar name={row.c.name.replace(/^\d+\s+/, "")} tone="warning" size={36} />
                      <span className="min-w-0">
                        <span className="block truncate text-[14.5px] font-semibold text-ink">{row.c.name}</span>
                        <span className="block truncate text-[12.5px] text-ink-2">{t("Торговый представитель — {region}", { region: row.c.orgNodeTitle ?? row.c.regionName })}</span>
                      </span>
                    </span>
                    <span className="text-[12.5px] text-bad">
                      {t("OneBase: план {list}", { list: row.c.months.map((m) => pct(m.execution)).join(" · ") })}
                    </span>
                    <Status tone="bad" text={t("Ждёт подтверждения HR")} />
                  </>
                ) : (
                  <>
                    <span className="flex min-w-0 flex-1 basis-[240px] items-center gap-3">
                      <Avatar name={(row.r.replacedName ?? row.r.position).replace(/^\d+\s+/, "")} tone={row.r.source === "system" ? "warning" : "accent"} size={36} />
                      <span className="min-w-0">
                        <span className="block truncate text-[14.5px] font-semibold text-ink">{row.r.replacedName ?? "—"}</span>
                        <span className="block truncate text-[12.5px] text-ink-2">{`№ ${row.r.number} · ${row.r.position} · ${row.r.department}`}</span>
                      </span>
                    </span>
                    <span className="text-[12.5px] text-ink-2">
                      {row.r.source === "system" ? t("OneBase · подтвердил {name}", { name: row.r.createdBy ?? "HR" }) : t("Руководитель: {name}", { name: row.r.createdBy ?? "—" })} ·{" "}
                      {when(row.r.createdAt)}
                    </span>
                    <RequestStatus r={row.r} />
                  </>
                )}
              </button>
            </li>
          ))}
        </ul>
      )}

      {current?.type === "proposal" && (
        <ReplacementPanel
          candidate={current.c}
          data={data.proposals}
          onClose={() => setOpen(null)}
          onChanged={(next) => setData((d) => ({ ...d, proposals: { ...d.proposals, candidates: d.proposals.candidates.map((c) => (c.agentId === next.agentId ? next : c)) } }))}
        />
      )}
      {current?.type === "request" && (
        <RequestPanel
          request={current.r}
          data={data}
          onClose={() => {
            setOpen(null);
            if (params.get("request")) router.replace("/hr/replacements");
          }}
          onChanged={reload}
        />
      )}
    </div>
  );
}

/** Что проверил OneBase: «Сентябрь–ноябрь 2026: проверено 76 ТП с планом — ниже 30% все три месяца: 0; в одном-двух месяцах: 5; без плана Linko: 49». */
function CheckLine({ data }: { data: Proposals }) {
  const t = useT();
  const locale = useLocale();
  const c = data.check!;
  const first = data.months[0];
  const last = data.months.at(-1)!;
  const month = (ym: string, year: boolean) => formatDate(new Date(`${ym}-01T12:00:00`), locale, year ? { month: "long", year: "numeric" } : { month: "long" });
  return (
    <p className="mx-auto mt-3 max-w-[640px] text-[12.5px] text-ink-2">
      {t("{from} — {to}: проверено ТП с планом Linko — {evaluated}; ниже 30% все три месяца — {failed}; ниже 30% в одном или двух месяцах — {some}; без плана хотя бы в одном месяце (не оцениваются) — {noPlan}.", {
        from: month(first, first.slice(0, 4) !== last.slice(0, 4)),
        to: month(last, true),
        evaluated: c.evaluated,
        failed: data.candidates.length,
        some: c.failedSome,
        noPlan: c.noPlan,
      })}
    </p>
  );
}

function Status({ tone, text }: { tone: "bad" | "accent" | "ok" | "muted"; text: string }) {
  const cls = { bad: "bg-bad-soft text-bad", accent: "bg-accent-soft text-accent-strong", ok: "bg-ok-soft text-ok", muted: "bg-muted text-ink-2" }[tone];
  return <span className={`inline-flex h-6 shrink-0 items-center rounded-md px-2 text-[12px] font-medium ${cls}`}>{text}</span>;
}

const VACANCY: Record<string, string> = { Draft: "черновик", Open: "открыта", Paused: "на паузе", Closed: "закрыта" };

function RequestStatus({ r }: { r: HiringRequest }) {
  const t = useT();
  if (r.status === "Submitted") return <Status tone="bad" text={t("Ждёт решения HR")} />;
  if (r.status === "Rejected") return <Status tone="muted" text={t("Отклонена")} />;
  if (r.status === "Cancelled") return <Status tone="muted" text={t("Отозвана")} />;
  return <Status tone={r.vacancyStatus === "Closed" ? "muted" : "ok"} text={`${r.vacancyCode ?? ""} · ${t(VACANCY[r.vacancyStatus ?? ""] ?? "вакансия")}`} />;
}

type ApproveResult = { request: HiringRequest; searchStarted: boolean; searchError: string | null; orgUpdated: boolean; orgError: string | null };

/** Заявка на замену: данные, решение HR (вакансия с полями, открыть сразу, +1 в штатном расписании, поиск HH) или отказ; итог одобрения. */
function RequestPanel({ request, data, onClose, onChanged }: { request: HiringRequest; data: ReplacementsView; onClose: () => void; onChanged: () => Promise<void> }) {
  const t = useT();
  const locale = useLocale();
  const region = request.position.includes(" — ") ? request.position.split(" — ").at(-1)! : "";
  const [draft, setDraft] = useState<VacancyDraft>({
    title: request.position,
    city: region,
    employment: "full",
    salaryFrom: request.salaryFrom?.toString() ?? "",
    salaryTo: request.salaryTo?.toString() ?? "",
    description: request.reason ?? "",
    requirements: request.requirements ?? "",
    conditions: "",
    headcount: String(request.headcount),
  });
  const [openNow, setOpenNow] = useState(true);
  const [addOrg, setAddOrg] = useState(!!request.orgNodeId && data.canEditOrg);
  const [search, setSearch] = useState(false);
  const [comment, setComment] = useState("");
  const [rejecting, setRejecting] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [result, setResult] = useState<ApproveResult | null>(null);

  const approve = async () => {
    setBusy(true);
    setError(null);
    try {
      const res = await bff<ApproveResult>(`hr/replacements/requests/${request.id}/approve`, {
        method: "POST",
        body: JSON.stringify({
          vacancy: vacancyBody(draft, request.departmentId),
          open: openNow,
          addOrgVacancy: addOrg,
          startSearch: search,
          comment: comment || null,
        }),
      });
      setResult(res);
      await onChanged();
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setBusy(false);
    }
  };

  const decide = async (path: "reject" | "cancel") => {
    setBusy(true);
    setError(null);
    try {
      await bff<HiringRequest>(`hr/replacements/requests/${request.id}/${path}`, { method: "POST", body: JSON.stringify({ comment: comment || null }) });
      await onChanged();
      onClose();
    } catch (e) {
      setError((e as Error).message);
      setBusy(false);
    }
  };

  const input = inputCls;
  const label = labelCls;
  const primary = primaryCls;
  const button = buttonCls;
  const deciding = request.status === "Submitted" && request.canDecide && !result;

  return (
    <Sheet
      open
      onClose={onClose}
      label="Заявка на замену"
      width="md:w-[560px]"
      header={
        <div className="min-w-0">
          <div className="flex items-center gap-2 text-[11.5px] font-semibold uppercase tracking-[0.04em] text-bad">
            <UserRoundX aria-hidden className="size-3.5" />
            {t("Заявка на замену № {n}", { n: request.number })}
          </div>
          <div className="mt-0.5 truncate text-[12px] text-ink-3">{`${request.department} · ${formatDate(new Date(request.createdAt), locale, { day: "numeric", month: "long" })}`}</div>
        </div>
      }
      footer={
        deciding && !rejecting ? (
          <div className="flex flex-wrap gap-2">
            <button type="button" disabled={busy || draft.title.trim().length < 2} onClick={() => void approve()} className={primary}>
              <BriefcaseBusiness aria-hidden className="size-4" />
              {busy ? t("Сохранение…") : openNow ? t("Открыть вакансию") : t("Создать черновик вакансии")}
            </button>
            <button type="button" onClick={() => setRejecting(true)} className={button}>
              <XCircle aria-hidden className="size-4" />
              {t("Отклонить")}
            </button>
          </div>
        ) : request.status === "Submitted" && request.canCancel && !request.canDecide ? (
          <button type="button" disabled={busy} onClick={() => void decide("cancel")} className={button}>
            {t("Отозвать заявку")}
          </button>
        ) : null
      }
    >
      <div className="grid gap-4 py-4">
        <div className="flex items-center gap-3.5">
          <Avatar name={(request.replacedName ?? request.position).replace(/^\d+\s+/, "")} tone={request.source === "system" ? "warning" : "accent"} size={42} />
          <div className="min-w-0">
            <span className="block text-[17px] font-bold text-ink">{request.replacedName ?? "—"}</span>
            <span className="block text-[13px] text-ink-2">{request.position}</span>
          </div>
        </div>
        <div className="grid gap-1 rounded-xl bg-muted px-3.5 py-3 text-[13px]">
          <span className="text-ink-2">
            {request.source === "system" ? t("Предложение OneBase · подтвердил {name}", { name: request.createdBy ?? "HR" }) : t("Выдвинул руководитель: {name}", { name: request.createdBy ?? "—" })}
          </span>
          {request.reason && <span className="text-ink">{request.reason}</span>}
          {request.replacedLinkoUserId && (
            <Link href={`/sales/agents/${request.replacedLinkoUserId}`} className="inline-flex w-fit items-center gap-1 text-accent-strong hover:underline">
              <ExternalLink aria-hidden className="size-3.5" />
              {t("Карточка агента в «Продажах»")}
            </Link>
          )}
        </div>

        {(result || (request.status === "Approved" && request.vacancyId)) && (
          <div className="grid gap-2 rounded-xl border border-ok/40 bg-ok-soft px-3.5 py-3 text-[13px] text-ink">
            {(() => {
              const r = result?.request ?? request;
              return (
                <>
                  <span>
                    {t("Вакансия {code}", { code: r.vacancyCode ?? "" })} «{r.vacancyTitle}» · {t(VACANCY[r.vacancyStatus ?? ""] ?? "")}
                  </span>
                  <span className="flex flex-wrap gap-3">
                    {r.vacancyId && (
                      <Link href={`/hr/recruitment/vacancies/${r.vacancyId}`} className="inline-flex items-center gap-1 text-accent-strong hover:underline">
                        <ExternalLink aria-hidden className="size-3.5" />
                        {t("Открыть в «Подборе»")}
                      </Link>
                    )}
                    <Link href="/hr/recruitment/hh-search" className="inline-flex items-center gap-1 text-accent-strong hover:underline">
                      <Search aria-hidden className="size-3.5" />
                      {t("Поиск HH")}
                    </Link>
                  </span>
                </>
              );
            })()}
            {result && (
              <ul className="grid gap-0.5 text-[12.5px] text-ink-2">
                {result.orgUpdated && <li>{t("+1 вакансия в штатном расписании.")}</li>}
                {result.orgError && <li className="text-warn">{t("Штатное расписание не изменено: {error}", { error: result.orgError })}</li>}
                {result.searchStarted && <li>{t("Поиск кандидатов на HH запущен — результаты в «Подборе» → «HeadHunter AI Search».")}</li>}
                {result.searchError && <li className="text-warn">{t("Поиск HH не запущен: {error}", { error: result.searchError })}</li>}
              </ul>
            )}
          </div>
        )}

        {request.status === "Rejected" && <p className="rounded-lg bg-muted px-3 py-2 text-[13px] text-ink-2">{t("Отклонена: {reason}", { reason: request.decisionComment ?? "—" })}</p>}

        {deciding && !rejecting && (
          <section className="grid gap-3">
            <h3 className="text-[12px] font-semibold uppercase tracking-[0.05em] text-ink-3">{t("Вакансия на замену")}</h3>
            <VacancyFields draft={draft} onChange={setDraft} />

            <fieldset className="grid gap-2 rounded-xl border border-line p-3">
              <legend className="px-1 text-[12.5px] font-medium text-ink-2">{t("Что сделать")}</legend>
              <Check checked={openNow} onChange={setOpenNow} title={t("Открыть вакансию сразу")} hint={t("Иначе — черновик, его можно дополнить в «Подборе».")} />
              {request.orgNodeId && data.canEditOrg && (
                <Check checked={addOrg} onChange={setAddOrg} title={t("+1 вакансия в штатном расписании")} hint={t("Регион или ставка заменяемого в «Оргструктуре».")} />
              )}
              <Check
                checked={search}
                onChange={setSearch}
                title={t("Запустить поиск на HeadHunter")}
                hint={t("HeadHunter AI Search подберёт резюме по вакансии; открытие контактов — платное, только с подтверждением.")}
              />
            </fieldset>
            <label>
              <span className={label}>{t("Комментарий автору заявки")}</span>
              <input value={comment} onChange={(e) => setComment(e.target.value)} maxLength={1000} className={`${input} h-10`} />
            </label>
          </section>
        )}

        {deciding && rejecting && (
          <section className="grid gap-3 rounded-xl border border-bad/40 bg-bad-soft/40 p-3.5">
            <label>
              <span className={label}>{t("Почему отклоняем")} *</span>
              <textarea value={comment} onChange={(e) => setComment(e.target.value)} rows={3} maxLength={1000} autoFocus className={`${input} py-2`} />
            </label>
            <div className="flex gap-2">
              <button type="button" disabled={busy || comment.trim().length < 2} onClick={() => void decide("reject")} className="h-10 rounded-[10px] bg-bad px-4 text-[13.5px] font-semibold text-white disabled:opacity-60">
                {t("Отклонить заявку")}
              </button>
              <button type="button" onClick={() => setRejecting(false)} className="h-10 px-2 text-[13.5px] text-ink-2 hover:text-ink">
                {t("Отмена")}
              </button>
            </div>
          </section>
        )}

        {request.status === "Submitted" && !request.canDecide && <p className="text-[13px] text-ink-3">{t("Ждёт решения HR.")}</p>}
        {error && <p className="rounded-lg bg-bad-soft px-3 py-2 text-[13px] text-bad">{error}</p>}
      </div>
    </Sheet>
  );
}
