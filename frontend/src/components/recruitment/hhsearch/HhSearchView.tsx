"use client";

import Link from "next/link";
import { usePathname, useRouter, useSearchParams } from "next/navigation";
import { useCallback, useEffect, useState } from "react";
import { Ban, Globe, Loader2, MapPin, Play, RefreshCw, Settings2, Sparkles } from "lucide-react";
import { button, field, primary } from "@/components/ai/form";
import { ErrorText, useAction } from "@/components/recruitment/ui";
import { useT } from "@/i18n/client";
import {
  analysisLabel,
  eligibilityLabel,
  eligibilityShort,
  eligibilityTone,
  experienceText,
  groupHint,
  groupLabel,
  groupTone,
  hhSearchApi,
  money,
  recommendationLabel,
  recommendationTone,
  reviewLabel,
  type Eligibility,
  type MatchGroup,
  type ProspectFilters,
  type ProspectRow,
  type SearchPage,
  type SearchStatus,
} from "@/lib/hh-search";
import { hhIntegrationPath } from "@/lib/integrations";
import { when } from "@/lib/recruitment";
import { CategoryPill, FreshnessPills, MatchRing, Pill, toneSoftOf } from "./parts";

const SORTS: [string, string][] = [
  ["score", "по проценту соответствия"],
  ["experience", "по опыту"],
  ["updated", "по дате обновления резюме"],
  ["salary_asc", "по зарплате: сначала меньше"],
  ["salary_desc", "по зарплате: сначала больше"],
  ["found", "по дате обнаружения"],
];

const STATUSES: [string, string][] = [
  ["active", "все, кроме скрытых"],
  ["new", "новые"],
  ["viewed", "просмотренные"],
  ["awaiting", "ждут решения HR"],
  ["shortlisted", "отобраны для проверки"],
  ["rejected", "не подходят"],
  ["contacts", "открыты контакты"],
  ["in_base", "в базе OneBase"],
  ["dismissed", "скрытые"],
];

const FILTER_KEYS = ["vacancyId", "minScore", "minExperience", "city", "salaryFrom", "salaryTo", "foundFrom", "status", "sort", "page", "group", "eligibility"] as const;

const GROUPS: MatchGroup[] = ["A", "B", "C", "D"];
const ELIGIBILITY: Eligibility[] = ["eligible", "needs_review", "insufficient_data", "not_eligible", "already_unlocked"];

function readFilters(params: URLSearchParams): ProspectFilters {
  const num = (k: string) => (params.get(k) ? Number(params.get(k)) : undefined);
  return {
    vacancyId: params.get("vacancy") ?? params.get("vacancyId") ?? undefined,
    minScore: num("minScore"),
    minExperience: num("minExperience"),
    city: params.get("city") ?? undefined,
    salaryFrom: num("salaryFrom"),
    salaryTo: num("salaryTo"),
    foundFrom: params.get("foundFrom") ?? undefined,
    status: params.get("status") ?? undefined,
    sort: params.get("sort") ?? undefined,
    page: num("page"),
    group: params.get("group") ?? undefined,
    eligibility: params.get("eligibility") ?? undefined,
  };
}

/**
 * HR → «Подбор» → «HeadHunter AI Search»: полоса состояния (подключение, последний и следующий поиск, доступ и остаток пакета HH, AI-анализ),
 * панель (найдено, новые, 90 %+, ждут решения, просмотренные, открытые контакты, в базе — нажатие фильтрует), фильтры и сортировка (в адресе
 * страницы), карточки найденных с крупным процентом соответствия и кратким выводом AI — каждая открывает подробную карточку. Платные контакты
 * при нажатии не открываются.
 */
export function HhSearchView() {
  const t = useT();
  const router = useRouter();
  const pathname = usePathname();
  const params = useSearchParams();
  const filters = readFilters(params);
  const [page, setPage] = useState<SearchPage | null>(null);
  const { busy, error, run } = useAction();
  const key = params.toString();

  const load = useCallback(() => hhSearchApi.list(readFilters(new URLSearchParams(key))).then(setPage), [key]);
  useEffect(() => {
    run("load", load);
  }, [load]); // eslint-disable-line react-hooks/exhaustive-deps

  // Идёт поиск — обновлять, пока не закончится.
  const running = page?.status.runningId;
  useEffect(() => {
    if (!running) return;
    const timer = setInterval(() => void load().catch(() => undefined), 5000);
    return () => clearInterval(timer);
  }, [running, load]);

  const set = (patch: Partial<ProspectFilters>) => {
    const next = new URLSearchParams(params);
    for (const [k, v] of Object.entries({ ...patch, page: patch.page ?? undefined })) {
      const name = k === "vacancyId" ? "vacancy" : k;
      if (k === "vacancyId") next.delete("vacancyId");
      if (v === undefined || v === null || v === "") next.delete(name);
      else next.set(name, String(v));
    }
    router.replace(`${pathname}?${next.toString()}`, { scroll: false });
  };

  if (!page) return error ? <ErrorText error={error} /> : <HhSearchSkeleton />;
  const status = filters.status ?? "active";
  const kpi = (label: string, value: number, s: string, tone: "accent" | "ok" | "warn" | "neutral" | "bad" = "neutral") => (
    <button
      key={s}
      type="button"
      onClick={() => set({ status: s === status ? undefined : s })}
      aria-pressed={s === status}
      className={`rounded-[14px] border bg-surface px-4 py-3 text-left outline-none hover:border-accent/60 focus-visible:ring-2 focus-visible:ring-accent max-md:px-3 ${s === status ? "border-accent ring-2 ring-accent/20" : "border-line"}`}
    >
      <span className="block truncate text-[12px] font-medium text-ink-3">{t(label)}</span>
      <span className="mt-1 flex items-baseline gap-2">
        <span className="text-[26px] font-bold leading-none tabular-nums text-ink max-md:text-[22px]">{value}</span>
        <span aria-hidden className={`size-2 rounded-full ${tone === "ok" ? "bg-ok" : tone === "accent" ? "bg-accent" : tone === "warn" ? "bg-warn" : tone === "bad" ? "bg-bad" : "bg-ink-4"}`} />
      </span>
    </button>
  );

  return (
    <div className="space-y-4">
      <StatusStrip status={page.status} canManage={page.canManage} busy={busy} onRun={() => run("run", async () => {
        await hhSearchApi.run(filters.vacancyId ?? null);
        await load();
      })} />

      <div className="grid grid-cols-2 gap-3 sm:grid-cols-4 xl:grid-cols-7">
        {kpi("Всего найдено", page.kpis.total, "active", "accent")}
        {kpi("Новые", page.kpis.new, "new", "accent")}
        {kpi("90 % и выше", page.kpis.high, "high", "ok")}
        {kpi("Ждут решения HR", page.kpis.awaiting, "awaiting", "warn")}
        {kpi("Просмотренные", page.kpis.viewed, "viewed")}
        {kpi("Открыты контакты", page.kpis.contactsOpened, "contacts", "ok")}
        {kpi("В базе OneBase", page.kpis.inBase, "in_base")}
      </div>

      {/* Группы Match Score: A — Highly Recommended … D — Low Match (пороги — у вакансии). */}
      <div className="flex flex-wrap gap-2" role="group" aria-label={t("Группа соответствия")}>
        <button
          type="button"
          onClick={() => set({ group: undefined })}
          aria-pressed={!filters.group}
          className={`rounded-full border px-3 py-1.5 text-[13px] font-medium outline-none focus-visible:ring-2 focus-visible:ring-accent ${!filters.group ? "border-accent bg-accent-soft text-accent-strong" : "border-line bg-surface text-ink-2 hover:text-ink"}`}
        >
          {t("Все группы")}
        </button>
        {GROUPS.map((g) => (
          <button
            key={g}
            type="button"
            title={t(groupHint[g])}
            onClick={() => set({ group: filters.group === g ? undefined : g })}
            aria-pressed={filters.group === g}
            className={`inline-flex items-center gap-1.5 rounded-full border px-3 py-1.5 text-[13px] font-medium outline-none focus-visible:ring-2 focus-visible:ring-accent ${filters.group === g ? "border-accent bg-accent-soft text-accent-strong" : "border-line bg-surface text-ink-2 hover:text-ink"}`}
          >
            <span className={`grid size-5 place-items-center rounded-full text-[11px] font-bold ${toneSoftOf(groupTone[g])}`}>{g}</span>
            {t(groupLabel[g])}
          </button>
        ))}
      </div>

      <div className="flex flex-wrap items-end gap-2 rounded-[14px] border border-line bg-surface p-3">
        <label className="flex min-w-[220px] flex-1 flex-col gap-1 text-[12px] text-ink-3">
          {t("Вакансия")}
          <select className={field} value={filters.vacancyId ?? ""} onChange={(e) => set({ vacancyId: e.target.value || undefined })}>
            <option value="">{t("Все вакансии")}</option>
            {page.vacancies.map((v) => (
              <option key={v.id} value={v.id}>
                {v.title} ({v.found})
              </option>
            ))}
          </select>
        </label>
        <NumberFilter label="Соответствие от, %" value={filters.minScore} onChange={(v) => set({ minScore: v })} placeholder={String(page.status.minScore)} />
        <label className="flex w-[130px] flex-col gap-1 text-[12px] text-ink-3">
          {t("Опыт от")}
          <select className={field} value={filters.minExperience ?? ""} onChange={(e) => set({ minExperience: e.target.value ? Number(e.target.value) : undefined })}>
            <option value="">{t("любой")}</option>
            <option value="12">{t("1 года")}</option>
            <option value="36">{t("3 лет")}</option>
            <option value="72">{t("6 лет")}</option>
          </select>
        </label>
        <TextFilter label="Город" value={filters.city} onChange={(v) => set({ city: v })} />
        <NumberFilter label="Зарплата от" value={filters.salaryFrom} onChange={(v) => set({ salaryFrom: v })} wide />
        <NumberFilter label="Зарплата до" value={filters.salaryTo} onChange={(v) => set({ salaryTo: v })} wide />
        <label className="flex w-[150px] flex-col gap-1 text-[12px] text-ink-3">
          {t("Найден с")}
          <input type="date" className={field} value={filters.foundFrom ?? ""} onChange={(e) => set({ foundFrom: e.target.value || undefined })} />
        </label>
        <label className="flex w-[200px] flex-col gap-1 text-[12px] text-ink-3">
          {t("Статус")}
          <select className={field} value={status} onChange={(e) => set({ status: e.target.value === "active" ? undefined : e.target.value })}>
            {STATUSES.map(([k, l]) => (
              <option key={k} value={k}>
                {t(l)}
              </option>
            ))}
          </select>
        </label>
        <label className="flex w-[230px] flex-col gap-1 text-[12px] text-ink-3">
          {t("Допуск к платным контактам")}
          <select className={field} value={filters.eligibility ?? ""} onChange={(e) => set({ eligibility: e.target.value || undefined })}>
            <option value="">{t("любой")}</option>
            {ELIGIBILITY.map((k) => (
              <option key={k} value={k}>
                {t(eligibilityLabel[k])}
              </option>
            ))}
          </select>
        </label>
        <label className="flex w-[230px] flex-col gap-1 text-[12px] text-ink-3">
          {t("Сортировка")}
          <select className={field} value={filters.sort ?? "score"} onChange={(e) => set({ sort: e.target.value === "score" ? undefined : e.target.value })}>
            {SORTS.map(([k, l]) => (
              <option key={k} value={k}>
                {t(l)}
              </option>
            ))}
          </select>
        </label>
        {FILTER_KEYS.some((k) => k !== "page" && k !== "sort" && filters[k] !== undefined) && (
          <button type="button" className={button} onClick={() => router.replace(pathname, { scroll: false })}>
            {t("Сбросить")}
          </button>
        )}
      </div>

      <div className="flex items-center justify-between text-[13px] text-ink-3">
        <span>{t("Найдено: {n}", { n: page.total })}</span>
        {busy === "load" && <Loader2 className="size-4 animate-spin" />}
      </div>

      {page.items.length === 0 ? (
        <Empty status={page.status} filtered={page.kpis.total > 0} />
      ) : (
        <ul className="grid gap-3 lg:grid-cols-2">
          {page.items.map((p) => (
            <li key={p.id}>
              <ProspectCard p={p} vacancyId={filters.vacancyId} />
            </li>
          ))}
        </ul>
      )}

      {page.total > page.pageSize && (
        <nav className="flex items-center justify-center gap-2" aria-label={t("Страницы")}>
          <button type="button" className={button} disabled={page.page <= 1} onClick={() => set({ page: page.page - 1 })}>
            {t("Назад")}
          </button>
          <span className="text-[13px] tabular-nums text-ink-2">
            {page.page} / {Math.ceil(page.total / page.pageSize)}
          </span>
          <button type="button" className={button} disabled={page.page * page.pageSize >= page.total} onClick={() => set({ page: page.page + 1 })}>
            {t("Вперёд")}
          </button>
        </nav>
      )}
      <ErrorText error={error} />
    </div>
  );
}

function StatusStrip({ status: s, canManage, busy, onRun }: { status: SearchStatus; canManage: boolean; busy: string | null; onRun: () => void }) {
  const t = useT();
  const items: React.ReactNode[] = [
    <span key="hh" className={`inline-flex items-center gap-1.5 ${s.connected ? "text-ok" : "text-bad"}`}>
      <Globe className="size-3.5" />
      {s.connected ? t("HH.uz подключён") : t("HH.uz не подключён")}
    </span>,
    <span key="auto">{s.autoEnabled ? t("автопоиск включён") : t("автопоиск выключен")}</span>,
    <span key="last">{t("последний поиск: {when}", { when: s.lastSuccessAt ? when(s.lastSuccessAt) : "—" })}</span>,
    s.nextRunAt && <span key="next">{t("следующий: {when}", { when: when(s.nextRunAt) })}</span>,
    s.canSearch === false && (
      <span key="access" className="text-bad">
        {t("нет доступа к поиску по базе HH")}
      </span>
    ),
    (s.unlimitedApi || s.packageLeft != null) && (
      <span key="pkg">{s.unlimitedApi ? t("пакет запросов API: без ограничения") : t("пакет запросов API: осталось {n}", { n: (s.packageLeft ?? 0).toLocaleString("ru-RU") })}</span>
    ),
    s.viewsLeftApi != null && <span key="views">{t("просмотров через API сегодня: {n}", { n: s.viewsLeftApi })}</span>,
    <span key="ai" className={s.aiAllowed ? "text-ok" : "text-warn"}>
      <Sparkles className="mr-1 inline size-3.5" />
      {s.aiAllowed ? t("AI-анализ резюме HH разрешён") : t("AI-анализ резюме HH выключен (нет разрешения)")}
    </span>,
  ].filter(Boolean);
  return (
    <div className="flex flex-wrap items-center justify-between gap-3 rounded-[14px] border border-line bg-surface px-4 py-3">
      <p className="flex flex-wrap items-center gap-x-3 gap-y-1 text-[13px] text-ink-2">
        {items.map((x, i) => (
          <span key={i} className="inline-flex items-center gap-3">
            {i > 0 && <span aria-hidden className="text-ink-4">·</span>}
            {x}
          </span>
        ))}
      </p>
      <div className="flex flex-wrap gap-2">
        {s.runningId ? (
          <span className="inline-flex items-center gap-2 text-[13px] font-medium text-accent-strong">
            <RefreshCw className="size-4 animate-spin" />
            {t("Идёт поиск…")}
          </span>
        ) : (
          canManage &&
          s.connected && (
            <button type="button" className={primary} disabled={!!busy} onClick={onRun}>
              {busy === "run" ? <Loader2 className="size-4 animate-spin" /> : <Play className="size-4" />}
              {t("Запустить поиск сейчас")}
            </button>
          )
        )}
        <Link href="/hr/recruitment/hh-search/settings" className={button}>
          <Settings2 className="size-4" />
          {t("Настройки поиска")}
        </Link>
      </div>
    </div>
  );
}

/** Компактная карточка найденного: ФИО (если контакты открыты) или желаемая должность, город, опыт, навыки, зарплата, процент, вакансия, вывод AI. */
function ProspectCard({ p, vacancyId }: { p: ProspectRow; vacancyId?: string }) {
  const t = useT();
  const m = p.match;
  const href = `/hr/recruitment/hh-search/${p.id}${m ? `?vacancy=${m.vacancyId}` : vacancyId ? `?vacancy=${vacancyId}` : ""}`;
  return (
    <Link
      href={href}
      className="flex h-full gap-4 rounded-[14px] border border-line bg-surface p-4 outline-none transition hover:border-accent/60 hover:shadow-sm focus-visible:ring-2 focus-visible:ring-accent"
    >
      <div className="flex shrink-0 flex-col items-center gap-1.5">
        <MatchRing score={m?.score ?? null} preliminary={m?.basis === "short"} />
        {m?.group && (
          <span title={t(groupHint[m.group])} className={`rounded-md px-1.5 py-0.5 text-[11px] font-bold ${toneSoftOf(groupTone[m.group])}`}>
            {m.group}
          </span>
        )}
        {m?.confidence != null ? (
          <span className="text-[11px] tabular-nums text-ink-3">{t("достоверность {n}%", { n: m.confidence })}</span>
        ) : (
          m?.score != null && <span className="text-[11px] tabular-nums text-ink-3">{t("полнота {n}%", { n: m.completeness ?? 0 })}</span>
        )}
      </div>
      <div className="min-w-0 flex-1">
        <div className="flex flex-wrap items-start justify-between gap-2">
          <div className="min-w-0">
            <p className="truncate text-[15px] font-semibold text-ink">{p.name ?? p.title ?? t("Резюме без названия")}</p>
            {p.name && p.title && <p className="truncate text-[13px] text-ink-2">{p.title}</p>}
          </div>
          <div className="flex flex-wrap gap-1">
            {p.status === "New" && <Pill tone="accent">{t("новый")}</Pill>}
            {p.inBase && <Pill tone="ok">{t("в базе")}</Pill>}
            {p.contactsOpened && <Pill tone="ok">{t("контакты открыты")}</Pill>}
            {p.doNotContact && (
              <Pill tone="bad">
                <Ban className="size-3" />
                {t("запрет связи")}
              </Pill>
            )}
            {p.status === "Dismissed" && <Pill>{t("скрыт")}</Pill>}
          </div>
        </div>
        <p className="mt-1 flex flex-wrap items-center gap-x-3 gap-y-0.5 text-[13px] text-ink-2">
          {p.area && (
            <span className="inline-flex items-center gap-1">
              <MapPin className="size-3.5 text-ink-4" />
              {p.area}
            </span>
          )}
          <span>{t("опыт {x}", { x: experienceText(p.experienceMonths) })}</span>
          {p.salaryAmount != null && <span>{money(p.salaryAmount, p.salaryCurrency)}</span>}
        </p>
        {p.skills.length > 0 && (
          <p className="mt-1.5 flex flex-wrap gap-1">
            {p.skills.map((s) => (
              <span key={s} className="rounded-md bg-muted px-1.5 py-0.5 text-[11px] text-ink-2">
                {s}
              </span>
            ))}
          </p>
        )}
        {m && (
          <div className="mt-2 border-t border-line pt-2">
            <p className="flex flex-wrap items-center gap-1.5 text-[12px] text-ink-3">
              <span className="font-medium text-ink-2">
                {m.vacancyTitle}
              </span>
              {m.score != null && !m.group && <CategoryPill score={m.score} />}
              {m.group && <Pill tone={groupTone[m.group]}>{t(groupLabel[m.group])}</Pill>}
              {m.eligibility && (
                <Pill tone={eligibilityTone[m.eligibility]} title={m.whyShort ?? undefined}>
                  {t(eligibilityShort[m.eligibility])}
                </Pill>
              )}
              {m.industryScore != null && <Pill tone={m.industryScore >= 70 ? "ok" : m.industryScore >= 50 ? "warn" : "bad"}>{t("отрасль {n}%", { n: m.industryScore })}</Pill>}
              {m.recommendation && !m.eligibility && <Pill tone={recommendationTone[m.recommendation]}>{t(recommendationLabel[m.recommendation])}</Pill>}
              {m.analysisStatus !== "Done" && <Pill tone={m.analysisStatus === "Failed" ? "bad" : "neutral"}>{t(analysisLabel[m.analysisStatus])}</Pill>}
              {m.review !== "New" && <Pill tone={m.review === "Rejected" ? "bad" : "ok"}>{t(reviewLabel[m.review])}</Pill>}
              {p.matches > 1 && <span>{t("+ ещё вакансий: {n}", { n: p.matches - 1 })}</span>}
            </p>
            {m.lastIndustry && <p className="mt-1 text-[12px] text-ink-3">{t("Последняя отрасль: {x}", { x: m.lastIndustry })}</p>}
            {m.summary ? (
              <p className="mt-1 line-clamp-2 text-[13px] text-ink-2">{m.summary}</p>
            ) : (
              m.whyShort && <p className="mt-1 line-clamp-2 text-[13px] text-ink-2">{m.whyShort}</p>
            )}
          </div>
        )}
        <p className="mt-1.5 flex flex-wrap items-center gap-x-1.5 gap-y-1 text-[11px] text-ink-4">
          <span>{t("найден {when}", { when: when(p.firstFoundAt) })}</span>
          <FreshnessPills freshness={p.freshness} ageDays={p.resumeAgeDays} status={p.jobSearchStatus} />
        </p>
      </div>
    </Link>
  );
}

function Empty({ status, filtered }: { status: SearchStatus; filtered: boolean }) {
  const t = useT();
  return (
    <div className="rounded-[14px] border border-dashed border-line bg-surface px-6 py-10 text-center">
      <p className="text-[15px] font-semibold text-ink">{filtered ? t("По этим условиям никого нет") : t("Кандидатов из базы HH пока нет")}</p>
      <p className="mx-auto mt-1 max-w-xl text-[13px] text-ink-3">
        {filtered
          ? t("Измените фильтры или сбросьте их.")
          : !status.connected
            ? t("Подключите HH.uz в «Настройки → Интеграции → HR → HH.uz», проверьте доступ к базе резюме и запустите поиск.")
            : t("Запустите поиск — OneBase найдёт резюме по каждой открытой вакансии и оценит соответствие.")}
      </p>
      {!filtered && !status.connected && (
        <Link href={hhIntegrationPath} className={`${button} mt-4`}>
          {t("Настройки HH.uz")}
        </Link>
      )}
    </div>
  );
}

function NumberFilter({ label, value, onChange, placeholder, wide }: { label: string; value?: number; onChange: (v?: number) => void; placeholder?: string; wide?: boolean }) {
  const t = useT();
  const [draft, setDraft] = useState(value?.toString() ?? "");
  useEffect(() => setDraft(value?.toString() ?? ""), [value]);
  return (
    <label className={`flex flex-col gap-1 text-[12px] text-ink-3 ${wide ? "w-[140px]" : "w-[120px]"}`}>
      {t(label)}
      <input
        inputMode="numeric"
        className={field}
        value={draft}
        placeholder={placeholder}
        onChange={(e) => setDraft(e.target.value.replace(/[^\d]/g, ""))}
        onBlur={() => onChange(draft ? Number(draft) : undefined)}
        onKeyDown={(e) => e.key === "Enter" && onChange(draft ? Number(draft) : undefined)}
      />
    </label>
  );
}

function TextFilter({ label, value, onChange }: { label: string; value?: string; onChange: (v?: string) => void }) {
  const t = useT();
  const [draft, setDraft] = useState(value ?? "");
  useEffect(() => setDraft(value ?? ""), [value]);
  return (
    <label className="flex w-[150px] flex-col gap-1 text-[12px] text-ink-3">
      {t(label)}
      <input className={field} value={draft} onChange={(e) => setDraft(e.target.value)} onBlur={() => onChange(draft.trim() || undefined)}
        onKeyDown={(e) => e.key === "Enter" && onChange(draft.trim() || undefined)} />
    </label>
  );
}

export function HhSearchSkeleton() {
  return (
    <div className="space-y-4" aria-busy>
      <div className="h-14 animate-pulse rounded-[14px] bg-muted" />
      <div className="grid grid-cols-2 gap-3 sm:grid-cols-4 xl:grid-cols-7">
        {Array.from({ length: 7 }, (_, i) => (
          <div key={i} className="h-[74px] animate-pulse rounded-[14px] bg-muted" />
        ))}
      </div>
      <div className="grid gap-3 lg:grid-cols-2">
        {Array.from({ length: 4 }, (_, i) => (
          <div key={i} className="h-40 animate-pulse rounded-[14px] bg-muted" />
        ))}
      </div>
    </div>
  );
}
