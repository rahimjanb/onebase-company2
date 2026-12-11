"use client";

import Link from "next/link";
import { useCallback, useEffect, useState } from "react";
import { Loader2, Play, Plus, Square, Trash2 } from "lucide-react";
import { button, field, primary } from "@/components/ai/form";
import { Card, ErrorText, Label, useAction } from "@/components/recruitment/ui";
import { useT } from "@/i18n/client";
import {
  hhSearchApi,
  openingStatusLabel,
  queryOriginLabel,
  runStatusLabel,
  type ContactOpening,
  type ResumeQuery,
  type SearchRun,
  type SearchSettings,
  type SearchText,
  type SettingsInput,
  type VacancySearch,
} from "@/lib/hh-search";
import { hhIntegrationPath } from "@/lib/integrations";
import { when } from "@/lib/recruitment";
import { CompanyProfileCard, FeedbackCard, VacancyProfileEditor } from "./MatchingSettings";
import { Pill } from "./parts";

const NUMBERS: [keyof SettingsInput, string, string?][] = [
  ["intervalMinutes", "Интервал поиска, минут"],
  ["minScore", "Показывать от, % соответствия", "ниже — скрыты в списке по умолчанию"],
  ["resultsPerVacancy", "Резюме на вакансию за запуск"],
  ["searchRequestsPerDay", "Запросов поиска в сутки"],
  ["fullResumesPerDay", "Полных резюме в сутки (всего)", "расходует пакет запросов API HH"],
  ["autoFullResumesPerDay", "Из них автоматически", "0 — только кнопкой HR"],
  ["contactsPerDay", "Платных открытий контактов в сутки", "каждое — с подтверждением HR"],
  ["aiPerVacancyRun", "AI-анализов на вакансию за запуск"],
  ["aiPerDay", "AI-анализов в сутки"],
  ["notifyMinScore", "Уведомлять о кандидатах от, %"],
  ["retentionDays", "Хранить найденных (не в базе), дней"],
  ["maxResumeAgeDays", "Резюме обновлено не позже, дней", "старше — не ищем и контакты не открываем"],
];

const FIELDS: [string, string][] = [
  ["title", "в желаемой должности"],
  ["skills", "в навыках"],
  ["experience", "в опыте работы"],
  ["skills,experience", "в навыках и опыте"],
  ["everywhere", "везде"],
];
const LOGICS: [string, string][] = [
  ["all", "все слова"],
  ["any", "любое из слов"],
  ["phrase", "точная фраза"],
  ["except", "исключить"],
];
const EXPERIENCE: [string, string][] = [
  ["noExperience", "без опыта"],
  ["between1And3", "1–3 года"],
  ["between3And6", "3–6 лет"],
  ["moreThan6", "больше 6 лет"],
];

/**
 * «HeadHunter AI Search» → настройки: поиск по расписанию (включён, интервал, пороги, суточные числа расхода HH и AI, уведомления, срок
 * хранения), «Запустить поиск сейчас» / «Остановить», поиск по каждой вакансии (участие, приоритет, веса пяти критериев — в сумме 100, порог,
 * запрос поиска: составленный AI, по названию или заданный HR), история запусков.
 */
export function HhSearchSettingsView() {
  const t = useT();
  const [s, setS] = useState<SearchSettings | null>(null);
  const [form, setForm] = useState<SettingsInput>({});
  const [vacancies, setVacancies] = useState<VacancySearch[] | null>(null);
  const [runs, setRuns] = useState<SearchRun[]>([]);
  const [openings, setOpenings] = useState<ContactOpening[]>([]);
  const [open, setOpen] = useState<string | null>(null);
  const { busy, error, run } = useAction();

  const apply = (x: SearchSettings) => {
    setS(x);
    setForm(
      Object.fromEntries(
        NUMBERS.map(([k]) => [k, x[k as keyof SearchSettings]]).concat([["enabled", x.enabled], ["notifyNew", x.notifyNew], ["jobSearchStatuses", x.jobSearchStatuses]]),
      ) as SettingsInput,
    );
  };
  const reload = useCallback(async () => {
    const [settings, list, history, journal] = await Promise.all([hhSearchApi.settings(), hhSearchApi.vacancies(), hhSearchApi.runs(), hhSearchApi.openings()]);
    apply(settings);
    setVacancies(list);
    setRuns(history);
    setOpenings(journal);
  }, []);
  useEffect(() => {
    run("load", reload);
  }, [reload]); // eslint-disable-line react-hooks/exhaustive-deps

  const running = runs.find((r) => r.status === "Running");
  useEffect(() => {
    if (!running) return;
    const timer = setInterval(() => void reload().catch(() => undefined), 4000);
    return () => clearInterval(timer);
  }, [running, reload]);

  if (!s) return error ? <ErrorText error={error} /> : <div className="h-64 animate-pulse rounded-[14px] bg-muted" aria-busy />;
  const manage = s.canManage;

  return (
    <div className="space-y-4">
      <Card
        title="Поиск по расписанию"
        actions={
          manage && s.connected ? (
            running ? (
              <button type="button" className={button} disabled={!!busy || running.stopRequested} onClick={() => run("stop", async () => {
                await hhSearchApi.stop(running.id);
                await reload();
              })}>
                <Square className="size-4" />
                {running.stopRequested ? t("Останавливается…") : t("Остановить")}
              </button>
            ) : (
              <button type="button" className={primary} disabled={!!busy} onClick={() => run("run", async () => {
                await hhSearchApi.run(null);
                await reload();
              })}>
                {busy === "run" ? <Loader2 className="size-4 animate-spin" /> : <Play className="size-4" />}
                {t("Запустить поиск сейчас")}
              </button>
            )
          ) : undefined
        }
      >
        <ul className="mb-4 space-y-1 text-[13px] text-ink-2">
          <li className={s.connected ? "text-ok" : "text-bad"}>
            {s.connected ? t("HH.uz подключён.") : t("HH.uz не подключён — подключите в «Настройки → Интеграции → HR → HH.uz».")}{" "}
            <Link href={hhIntegrationPath} className="text-accent-strong hover:underline">{t("Настройки HH.uz и «Проверить доступ HH»")}</Link>
          </li>
          {s.access ? (
            <li>
              {t("Доступ (проверен {when}): поиск по базе — {a}, просмотр найденных — {b}, пакет запросов API — {c}.", {
                when: when(s.access.checkedAt),
                a: s.access.canSearch == null ? t("не проверено") : s.access.canSearch ? t("есть") : t("нет"),
                b: s.access.canViewFound == null ? t("не проверено") : s.access.canViewFound ? t("есть") : t("нет"),
                c: s.access.unlimitedApi ? t("без ограничения") : s.access.packageLeft != null ? t("осталось {n}", { n: s.access.packageLeft.toLocaleString("ru-RU") }) : t("нет"),
              })}
            </li>
          ) : (
            <li className="text-warn">{t("Доступ к базе резюме ещё не проверялся — нажмите «Проверить доступ HH» в настройках HH.uz.")}</li>
          )}
          <li className={s.aiOnHhData ? "text-ok" : "text-warn"}>
            {s.aiOnHhData
              ? t("AI-анализ резюме из HH разрешён.")
              : t("AI-анализ резюме из HH выключен: нет разрешения передавать AI резюме, полученные через API HH (соглашение HH, п. 4.6). Включается в настройках HH.uz («Настройки → Интеграции») после решения юриста.")}
          </li>
          <li>
            {t("Последний запуск: {a}; успешный: {b}; следующий: {c}.", {
              a: s.lastRunAt ? when(s.lastRunAt) : "—",
              b: s.lastSuccessAt ? when(s.lastSuccessAt) : "—",
              c: s.nextRunAt ? when(s.nextRunAt) : t("автопоиск выключен"),
            })}
          </li>
          {running && (
            <li className="font-medium text-accent-strong">
              {t("Идёт поиск: вакансий {a} из {b}, найдено {c}, новых {d}.", { a: running.vacanciesDone, b: running.vacancies, c: running.found, d: running.new })}
            </li>
          )}
        </ul>

        <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-3">
          <label className="flex items-center gap-2 text-sm sm:col-span-2 lg:col-span-3">
            <input type="checkbox" className="size-4 accent-[var(--color-accent)]" disabled={!manage} checked={!!form.enabled} onChange={(e) => setForm({ ...form, enabled: e.target.checked })} />
            {t("Искать автоматически по расписанию")}
          </label>
          {NUMBERS.map(([k, label, hint]) => {
            const range = s.ranges[k as string];
            return (
              <Label key={k} label={label} hint={hint ? t(hint) : range ? t("от {a} до {b}", { a: range.min, b: range.max }) : undefined}>
                <input type="number" className={field} disabled={!manage} min={range?.min} max={range?.max} value={(form[k] as number | undefined) ?? ""}
                  onChange={(e) => setForm({ ...form, [k]: e.target.value === "" ? undefined : Number(e.target.value) })} />
              </Label>
            );
          })}
          <label className="flex items-center gap-2 text-sm">
            <input type="checkbox" className="size-4 accent-[var(--color-accent)]" disabled={!manage} checked={!!form.notifyNew} onChange={(e) => setForm({ ...form, notifyNew: e.target.checked })} />
            {t("Уведомлять HR о новых кандидатах")}
          </label>
          <fieldset className="sm:col-span-2 lg:col-span-3">
            <legend className="mb-1.5 text-[13px] font-medium text-ink-2">{t("Ищем и открываем контакты, если на HH стоит")}</legend>
            <div className="flex flex-wrap gap-x-5 gap-y-2">
              {(s.jobSearchStatusOptions ?? []).map((o) => (
                <label key={o.code} className={`flex items-center gap-2 text-sm ${o.selectable ? "" : "text-ink-4"}`}>
                  <input
                    type="checkbox"
                    className="size-4 accent-[var(--color-accent)]"
                    disabled={!manage || !o.selectable}
                    checked={o.selectable && (form.jobSearchStatuses ?? []).includes(o.code)}
                    onChange={(e) => {
                      const current = form.jobSearchStatuses ?? [];
                      setForm({ ...form, jobSearchStatuses: e.target.checked ? [...current, o.code] : current.filter((c) => c !== o.code) });
                    }}
                  />
                  {t(o.label)}
                  {!o.selectable && <span className="text-[12px]">{t("— никогда")}</span>}
                </label>
              ))}
            </div>
            <p className="mt-1.5 text-[12px] text-ink-3">
              {t("Платные контакты HH открываются только у тех, кто правда ищет работу: резюме обновлялось не раньше срока выше и статус — из отмеченных. Иначе OneBase не откроет контакт и ничего не спишет.")}
            </p>
          </fieldset>
        </div>
        {manage && (
          <div className="mt-4 flex gap-2">
            <button type="button" className={primary} disabled={!!busy} onClick={() => run("save", async () => apply(await hhSearchApi.saveSettings(form)))}>
              {t("Сохранить настройки")}
            </button>
          </div>
        )}
        <p className="mt-3 text-[12px] text-ink-3">
          {t("Права: смотреть найденных — «Подбор: просмотр»; запускать поиск, менять настройки и решения — «Подбор: управление». Платные контакты открываются только кнопкой HR с подтверждением.")}
        </p>
      </Card>

      <CompanyProfileCard key={JSON.stringify(s.company)} s={s} onSaved={(x) => {
        apply(x);
        void hhSearchApi.vacancies().then(setVacancies, () => undefined);
      }} />

      <Card title="Вакансии в поиске">
        {!vacancies || vacancies.length === 0 ? (
          <p className="text-sm text-ink-3">{t("Открытых вакансий нет.")}</p>
        ) : (
          <ul className="divide-y divide-line">
            {vacancies.map((v) => (
              <li key={v.vacancyId} className="py-3">
                <div className="flex flex-wrap items-center justify-between gap-2">
                  <div className="min-w-0">
                    <p className="text-[14px] font-medium text-ink">
                      {v.title}
                      {v.priority && <Pill tone="warn">{t("приоритетная")}</Pill>}
                      {!v.enabled && <Pill>{t("не участвует")}</Pill>}
                    </p>
                    <p className="text-[12px] text-ink-3">
                      {v.query ? `${t(queryOriginLabel[v.queryOrigin ?? "rules"])}: ${v.query.texts.map((x) => x.text).join(" · ")}` : t("запрос составится при первом поиске")}
                      {" · "}
                      {v.lastRunAt ? t("последний проход {when}: найдено {a}, новых {b}", { when: when(v.lastRunAt), a: v.lastFound, b: v.lastNew }) : t("ещё не искали")}
                      {v.lastError && <span className="text-bad"> · {v.lastError}</span>}
                    </p>
                  </div>
                  <div className="flex flex-wrap gap-2">
                    <Link href={`/hr/recruitment/hh-search?vacancy=${v.vacancyId}`} className={button}>
                      {t("Кандидаты ({n})", { n: v.matches })}
                    </Link>
                    {manage && (
                      <button type="button" className={button} disabled={!!busy || !!running || !s.connected || !v.enabled} onClick={() => run("one", async () => {
                        await hhSearchApi.run(v.vacancyId);
                        await reload();
                      })}>
                        <Play className="size-4" />
                        {t("Искать")}
                      </button>
                    )}
                    <button type="button" className={button} aria-expanded={open === v.vacancyId} onClick={() => setOpen(open === v.vacancyId ? null : v.vacancyId)}>
                      {open === v.vacancyId ? t("Свернуть") : t("Настроить")}
                    </button>
                  </div>
                </div>
                {open === v.vacancyId && (
                  <VacancyEditor v={v} s={s} manage={manage} busy={!!busy} onSave={(input) => run("vacancy", async () => setVacancies(await hhSearchApi.saveVacancy(v.vacancyId, input)))}
                    onBuild={() => run("profile", async () => setVacancies(await hhSearchApi.buildProfile(v.vacancyId)))} />
                )}
              </li>
            ))}
          </ul>
        )}
      </Card>

      {vacancies && vacancies.length > 0 && <FeedbackCard vacancies={vacancies} />}

      <Card title="История запусков">
        {runs.length === 0 ? (
          <p className="text-sm text-ink-3">{t("Запусков ещё не было.")}</p>
        ) : (
          <ul className="divide-y divide-line">
            {runs.map((r) => (
              <li key={r.id} className="py-2.5 text-[13px]">
                <details>
                  <summary className="flex cursor-pointer flex-wrap items-center gap-2">
                    <span className="tabular-nums text-ink-3">{when(r.startedAt)}</span>
                    <Pill tone={r.status === "Done" ? "ok" : r.status === "Running" ? "accent" : r.status === "Failed" ? "bad" : "neutral"}>{t(runStatusLabel[r.status])}</Pill>
                    <span className="text-ink-2">{r.trigger === "manual" ? t("кнопкой HR") : t("по расписанию")}</span>
                    <span className="text-ink">{t("найдено {a}, новых {b}, обновлено {c}, на AI-анализ {d}", { a: r.found, b: r.new, c: r.updated, d: r.analyzed })}</span>
                  </summary>
                  {r.message && <p className="mt-1 text-ink-2">{r.message}</p>}
                  {r.details.length > 0 && (
                    <ul className="mt-1 space-y-0.5 pl-4 text-ink-2">
                      {r.details.map((d) => (
                        <li key={d.vacancyId}>
                          {d.title}: {t("найдено {a}, новых {b}, обновлено {c}", { a: d.found, b: d.new, c: d.updated })}
                          {d.full > 0 && `, ${t("полных резюме {n}", { n: d.full })}`}
                          {d.error && <span className="text-bad"> · {d.error}</span>}
                        </li>
                      ))}
                    </ul>
                  )}
                </details>
              </li>
            ))}
          </ul>
        )}
      </Card>
      <Card title="Журнал платных открытий контактов">
        {openings.length === 0 ? (
          <p className="text-sm text-ink-3">{t("Платных открытий ещё не было.")}</p>
        ) : (
          <div className="overflow-x-auto rounded-xl border border-line">
            <table className="w-full min-w-[640px] border-collapse text-left text-[13px]">
              <thead>
                <tr className="bg-muted/50 text-ink-3">
                  <th className="px-3 py-2 font-semibold">{t("Когда")}</th>
                  <th className="px-3 py-2 font-semibold">{t("Кто подтвердил")}</th>
                  <th className="px-3 py-2 font-semibold">{t("Кандидат")}</th>
                  <th className="px-3 py-2 font-semibold">{t("Итог")}</th>
                </tr>
              </thead>
              <tbody>
                {openings.map((o) => (
                  <tr key={o.id} className="border-t border-line align-top">
                    <td className="whitespace-nowrap px-3 py-2 tabular-nums text-ink-2">{when(o.at)}</td>
                    <td className="px-3 py-2 text-ink">{o.user ?? "—"}</td>
                    <td className="px-3 py-2">
                      {o.prospectId ? (
                        <Link href={`/hr/recruitment/hh-search/${o.prospectId}`} className="text-accent-strong hover:underline">{o.title ?? o.resumeId}</Link>
                      ) : (
                        <span className="text-ink-3">{t("данные удалены")}</span>
                      )}
                      {o.vacancyTitle && <span className="text-ink-3"> · {o.vacancyTitle}</span>}
                    </td>
                    <td className="px-3 py-2">
                      <Pill tone={o.status === "Opened" ? "ok" : o.status === "Uncertain" ? "warn" : o.status === "Failed" || o.status === "Hidden" ? "bad" : "neutral"}>{t(openingStatusLabel[o.status])}</Pill>
                      {o.error && <span className="mt-0.5 block text-[12px] text-ink-3">{o.error}</span>}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </Card>
      <ErrorText error={error} />
    </div>
  );
}

function VacancyEditor({ v, s, manage, busy, onSave, onBuild }: {
  v: VacancySearch;
  s: SearchSettings;
  manage: boolean;
  busy: boolean;
  onSave: (input: Parameters<typeof hhSearchApi.saveVacancy>[1]) => void;
  onBuild: () => void;
}) {
  const t = useT();
  const [weights, setWeights] = useState<Record<string, number>>(v.weights);
  const [minScore, setMinScore] = useState<string>(v.minScore?.toString() ?? "");
  const blank: ResumeQuery = { texts: [{ text: v.title, logic: "all", field: "title", period: "all_time" }], areas: [], relocation: null, experience: [], salaryFrom: null, salaryTo: null, currency: null, orderBy: "relevance", hhVacancyId: null, professionalRoles: [] };
  const [query, setQuery] = useState<ResumeQuery>(v.query ?? blank);
  const sum = Object.values(weights).reduce((a, b) => a + (Number.isFinite(b) ? b : 0), 0);
  const setText = (i: number, patch: Partial<SearchText>) => setQuery({ ...query, texts: query.texts.map((x, j) => (j === i ? { ...x, ...patch } : x)) });

  return (
    <div className="mt-3 grid gap-4 rounded-xl bg-muted/40 p-4 lg:grid-cols-2">
      <VacancyProfileEditor v={v} tax={s.taxonomy} manage={manage} busy={busy} onSave={onSave} onBuild={onBuild} />
      <div className="space-y-3">
        <div className="flex flex-wrap gap-4 text-sm">
          <label className="flex items-center gap-2">
            <input type="checkbox" className="size-4 accent-[var(--color-accent)]" disabled={!manage} checked={v.enabled} onChange={(e) => onSave({ enabled: e.target.checked })} />
            {t("Участвует в поиске")}
          </label>
          <label className="flex items-center gap-2">
            <input type="checkbox" className="size-4 accent-[var(--color-accent)]" disabled={!manage} checked={v.priority} onChange={(e) => onSave({ priority: e.target.checked })} />
            {t("Приоритетная (отдельные уведомления)")}
          </label>
        </div>
        <div>
          <p className="text-[13px] font-semibold text-ink">{t("Веса критериев AI-разбора резюме (входят в Match Score)")}</p>
          <div className="mt-2 grid max-w-sm gap-2">
            {s.criteria.map((c) => (
              <label key={c.code} className="flex items-center justify-between gap-2 text-[13px] text-ink-2">
                {t(c.label)}
                <input type="number" min={0} max={100} className={`${field} w-20`} disabled={!manage} value={weights[c.code] ?? 0}
                  onChange={(e) => setWeights({ ...weights, [c.code]: Number(e.target.value) })} />
              </label>
            ))}
          </div>
          <p className={`mt-1 text-[12px] ${sum === 100 ? "text-ink-3" : "text-bad"}`}>
            {t("Сумма — {n} из 100.", { n: sum })} {t("Оценки уже найденных пересчитаются сразу, без нового вызова AI.")}
          </p>
          {manage && (
            <div className="mt-2 flex flex-wrap gap-2">
              <button type="button" className={button} disabled={busy || sum !== 100} onClick={() => onSave({ weights })}>
                {t("Сохранить веса")}
              </button>
              <button type="button" className={button} disabled={busy} onClick={() => {
                const d = Object.fromEntries(s.criteria.map((c) => [c.code, c.defaultWeight]));
                setWeights(d);
                onSave({ weights: d });
              }}>
                {t("По умолчанию (30/25/20/15/10)")}
              </button>
            </div>
          )}
        </div>
        <Label label="Свой порог соответствия, %" hint={t("пусто — общий ({n} %)", { n: s.minScore })}>
          <div className="flex gap-2">
            <input type="number" min={0} max={100} className={`${field} w-24`} disabled={!manage} value={minScore} onChange={(e) => setMinScore(e.target.value)} />
            {manage && (
              <button type="button" className={button} disabled={busy} onClick={() => onSave(minScore === "" ? { clearMinScore: true } : { minScore: Number(minScore) })}>
                {t("Сохранить")}
              </button>
            )}
          </div>
        </Label>
      </div>

      <div className="space-y-2">
        <p className="text-[13px] font-semibold text-ink">{t("Запрос поиска по базе HH")}</p>
        <p className="text-[12px] text-ink-3">
          {v.queryOrigin ? t(queryOriginLabel[v.queryOrigin]) : t("Составится при первом поиске: AI по описанию вакансии, без AI — по названию и городу.")}
          {v.queryBuiltAt && ` · ${when(v.queryBuiltAt)}`}
        </p>
        {query.texts.map((x, i) => (
          <div key={i} className="flex flex-wrap gap-1.5">
            <input className={`${field} min-w-[180px] flex-1`} disabled={!manage} value={x.text} onChange={(e) => setText(i, { text: e.target.value })} aria-label={t("Слова поиска")} />
            <select className={`${field} w-auto`} disabled={!manage} value={x.field} onChange={(e) => setText(i, { field: e.target.value })}>
              {FIELDS.map(([k, l]) => <option key={k} value={k}>{t(l)}</option>)}
            </select>
            <select className={`${field} w-auto`} disabled={!manage} value={x.logic} onChange={(e) => setText(i, { logic: e.target.value })}>
              {LOGICS.map(([k, l]) => <option key={k} value={k}>{t(l)}</option>)}
            </select>
            {manage && query.texts.length > 1 && (
              <button type="button" className={button} aria-label={t("Удалить условие")} onClick={() => setQuery({ ...query, texts: query.texts.filter((_, j) => j !== i) })}>
                <Trash2 className="size-4" />
              </button>
            )}
          </div>
        ))}
        {manage && query.texts.length < 5 && (
          <button type="button" className={button} onClick={() => setQuery({ ...query, texts: [...query.texts, { text: "", logic: "all", field: "skills,experience", period: "all_time" }] })}>
            <Plus className="size-4" />
            {t("Условие")}
          </button>
        )}
        <p className="text-[12px] text-ink-3">{t("Можно писать варианты через OR: «сисадмин OR \"системный администратор\"».")}</p>
        <div className="flex flex-wrap gap-3 text-[13px] text-ink-2">
          {EXPERIENCE.map(([k, l]) => (
            <label key={k} className="flex items-center gap-1.5">
              <input type="checkbox" className="size-4 accent-[var(--color-accent)]" disabled={!manage} checked={(query.experience ?? []).includes(k)}
                onChange={(e) => setQuery({ ...query, experience: e.target.checked ? [...(query.experience ?? []), k] : (query.experience ?? []).filter((x) => x !== k) })} />
              {t(l)}
            </label>
          ))}
        </div>
        <Label label="Регионы HH (ID через запятую)" hint={t("2759 — Ташкент; пусто — без фильтра по региону")}>
          <input className={field} disabled={!manage} value={(query.areas ?? []).join(", ")}
            onChange={(e) => setQuery({ ...query, areas: e.target.value.split(/[,\s]+/).filter(Boolean), relocation: e.target.value.trim() ? "living_or_relocation" : null })} />
        </Label>
        {manage && (
          <div className="flex flex-wrap gap-2">
            <button type="button" className={primary} disabled={busy || !query.texts.some((x) => x.text.trim())} onClick={() => onSave({ query })}>
              {t("Сохранить запрос")}
            </button>
            {v.queryOrigin === "hr" && (
              <button type="button" className={button} disabled={busy} onClick={() => onSave({ resetQuery: true })}>
                {t("Вернуть автоматический")}
              </button>
            )}
          </div>
        )}
      </div>
    </div>
  );
}
