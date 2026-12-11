"use client";

import Link from "next/link";
import { usePathname, useRouter, useSearchParams } from "next/navigation";
import { useEffect, useState } from "react";
import {
  Ban, CheckCircle2, ChevronDown, CircleHelp, Download, EyeOff, FileText, Loader2, Lock, Mail, Phone, RotateCcw, Sparkles, ThumbsUp, UserPlus, UserRound,
  XCircle,
} from "lucide-react";
import { button, field, primary } from "@/components/ai/form";
import { ErrorText, textarea, useAction } from "@/components/recruitment/ui";
import { useLocale, useT } from "@/i18n/client";
import {
  analysisLabel,
  eventLabel,
  hhSearchApi,
  money,
  prospectStatusLabel,
  recommendationLabel,
  recommendationTone,
  requirementStatusLabel,
  requirementTone,
  reviewLabel,
  reviewReasonLabel,
  skillGroupLabel,
  openingStatusLabel,
  eligibilityLabel,
  eligibilityTone,
  groupHint,
  groupTone,
  type ContactQuote,
  type MatchView,
  type ProspectView,
  type ResumeEntry,
} from "@/lib/hh-search";
import { experienceLong, languageParts, monthsBetween, monthYearLong, placeLine, rawName } from "@/lib/hh-resume";
import { day, when } from "@/lib/recruitment";
import { IndustryAnalysis, MatchSummary } from "./MatchAnalysis";
import { jobStatusLabel } from "@/lib/hh-freshness";
import { Breakdown, Bullets, CategoryPill, Fact, FreshnessPills, MatchRing, Pill, toneSoftOf } from "./parts";

/** Разделы под резюме; старые ссылки «?tab=…» открывают и прокручивают к нужному. */
const SECTION_OF_TAB: Record<string, string> = { industry: "industry", analysis: "analysis", skills: "analysis", original: "original", history: "history" };

/**
 * Карточка кандидата из базы HH — одной страницей, как резюме на hh.uz: шапка (имя после открытия контактов, город, переезд, командировки,
 * отметки, контакты) и резюме (должность, ожидания, специализации, опыт работы по местам, навыки, о себе, языки, образование, дополнительно).
 * Справа — оценка OneBase для выбранной вакансии (процент, группа, допуск, рекомендация AI, зарплата против вилки) и действия HR. Ниже резюме —
 * отраслевой анализ и раскрывающиеся разделы: Match Score по критериям, AI-разбор, история, ответ API HH. Пол, возраст, фото и гражданство
 * OneBase не загружает. Недоступные данные не показываются как настоящие; платные контакты при открытии карточки не открываются.
 */
export function HhProspectView({ id }: { id: string }) {
  const t = useT();
  const router = useRouter();
  const pathname = usePathname();
  const params = useSearchParams();
  const [v, setV] = useState<ProspectView | null>(null);
  const [confirmFull, setConfirmFull] = useState(false);
  const [quote, setQuote] = useState<ContactQuote | null>(null);
  const [confirmCheck, setConfirmCheck] = useState(false);
  const [notice, setNotice] = useState<{ tone: "ok" | "warn" | "bad"; text: string } | null>(null);
  const [section] = useState(() => SECTION_OF_TAB[params.get("tab") ?? ""] ?? null);
  const { busy, error, run } = useAction();
  const loaded = v != null;

  useEffect(() => {
    run("load", async () => setV(await hhSearchApi.prospect(id)));
  }, [id]); // eslint-disable-line react-hooks/exhaustive-deps

  useEffect(() => {
    if (loaded && section) document.getElementById(`hh-${section}`)?.scrollIntoView({ block: "start" });
  }, [loaded, section]);

  // AI-анализ в очереди — обновлять, пока не будет готов.
  const pending = v?.matches.some((m) => m.analysisStatus === "Pending" && m.analysisNote?.startsWith("В очереди"));
  useEffect(() => {
    if (!pending) return;
    const timer = setInterval(() => hhSearchApi.prospect(id).then(setV, () => undefined), 5000);
    return () => clearInterval(timer);
  }, [pending, id]);

  const setParam = (k: string, value: string | null) => {
    const next = new URLSearchParams(params);
    if (value) next.set(k, value);
    else next.delete(k);
    next.delete("tab");
    router.replace(`${pathname}?${next.toString()}`, { scroll: false });
  };

  if (!v) return error ? <ErrorText error={error} /> : <div className="h-64 animate-pulse rounded-[14px] bg-muted" aria-busy />;

  const match = v.matches.find((m) => m.vacancyId === params.get("vacancy")) ?? v.matches[0] ?? null;
  const entry = (match && v.resumes.find((r) => r.id === match.resumeRowId)) ?? v.resumes[0];
  const act = (key: string, fn: () => Promise<ProspectView | void>) => run(key, async () => {
    const next = await fn();
    setV(next ?? (await hhSearchApi.prospect(id)));
  });

  const uncertain = v.opening?.status === "Uncertain" || (v.opening?.status === "Sending" && Date.now() - new Date(v.opening.at).getTime() > 120_000);
  // Активное «Открыть контакт» — только у кандидата, допущенного отраслевым анализом (или HR после ручной проверки).
  const eligible = match?.eligibility === "eligible";
  // И только у того, кто правда ищет работу: резюме свежее срока из настроек и на HH не стоит «Не ищет работу» (07.12).
  const fresh = v.freshness == null || v.freshness === "fresh";
  const canAskContacts = v.canOpenContacts && !v.contacts && !v.contactsHidden && !v.doNotContact && !uncertain && eligible && fresh;
  const lockedContacts = v.canOpenContacts && !v.contacts && !v.contactsHidden && !v.doNotContact && !uncertain && !eligible && !!match?.eligibility && fresh;
  const askContacts = () => run("quote", async () => setQuote(await hhSearchApi.contactsQuote(id, match?.vacancyId ?? null)));
  const openContacts = () => {
    const vacancyId = quote?.vacancyId ?? null;
    setQuote(null);
    run("contacts", async () => {
      const res = await hhSearchApi.openContacts(id, vacancyId);
      setNotice({ tone: res.status === "Opened" ? "ok" : res.status === "Uncertain" ? "warn" : "bad", text: res.message });
      setV(await hhSearchApi.prospect(id));
    });
  };
  const checkContacts = () => {
    setConfirmCheck(false);
    run("check", async () => {
      const res = await hhSearchApi.checkContacts(id);
      setNotice({ tone: res.status === "Opened" ? "ok" : "warn", text: res.message });
      setV(await hhSearchApi.prospect(id));
    });
  };

  return (
    <div className="space-y-4">
      <ResumeHeader v={v} entry={entry}>
        <Contacts v={v} m={match} busy={busy} onAsk={canAskContacts ? askContacts : undefined} locked={lockedContacts}
          onCheck={uncertain && v.canOpenContacts ? () => setConfirmCheck(true) : undefined} uncertain={uncertain} />
      </ResumeHeader>

      <div className="grid items-start gap-4 lg:grid-cols-[minmax(0,1fr)_340px]">
        {/* Оценка OneBase и действия HR — справа; на телефоне — сразу под шапкой */}
        <aside className="space-y-4 lg:sticky lg:top-4 lg:col-start-2 lg:row-start-1" aria-label={t("Оценка OneBase")}>
          <Evaluation v={v} m={match} busy={busy} onVacancy={(vacancyId) => setParam("vacancy", vacancyId)}
            onAddVacancy={(vacancyId) => act("vacancy", async () => {
              await hhSearchApi.addVacancy(id, vacancyId);
              setParam("vacancy", vacancyId);
            })} />
          <section className="space-y-2 rounded-[14px] border border-line bg-surface p-4" aria-label={t("Действия")}>
            {v.canManage && (!v.candidateId || (match && match.review !== "Added")) && (
              <button type="button" className={`${primary} w-full justify-center`} disabled={!!busy || v.doNotContact}
                title={v.doNotContact ? t("По этому человеку действует запрет связи") : undefined}
                onClick={() => run("base", async () => {
                  const res = await hhSearchApi.addToBase(id, match?.vacancyId ?? null);
                  router.push(`/hr/recruitment/candidates/${res.candidateId}`);
                })}>
                {busy === "base" ? <Loader2 className="size-4 animate-spin" /> : <UserPlus className="size-4" />}
                <span className="truncate">{match ? t("В базу OneBase и к этой вакансии") : t("Добавить в базу OneBase")}</span>
              </button>
            )}
            {v.canManage && match && match.review !== "Added" && (
              <>
                {match.review !== "Shortlisted" && (
                  <button type="button" className={`${button} w-full`} disabled={!!busy} onClick={() => act("review", () => hhSearchApi.review(id, match.id, "shortlisted", null))}>
                    <ThumbsUp className="size-4" />
                    {t("Отобрать для проверки")}
                  </button>
                )}
                {match.review !== "Rejected" && (
                  <label className="block">
                    <span className="sr-only">{t("Не подходит — причина")}</span>
                    <select className={`${button} w-full pr-8`} value="" disabled={!!busy} aria-label={t("Не подходит — причина")}
                      onChange={(e) => e.target.value && act("review", () => hhSearchApi.review(id, match.id, "rejected", null, e.target.value))}>
                      <option value="">{t("Не подходит — причина…")}</option>
                      {Object.entries(reviewReasonLabel).map(([k, l]) => (
                        <option key={k} value={k}>
                          {t(l)}
                        </option>
                      ))}
                    </select>
                  </label>
                )}
                {match.review !== "New" && (
                  <button type="button" className={`${button} w-full`} disabled={!!busy} onClick={() => act("review", () => hhSearchApi.review(id, match.id, "new", null))}>
                    <RotateCcw className="size-4" />
                    {t("Снять решение")}
                  </button>
                )}
              </>
            )}
            {v.canManage && match && v.aiAllowed && (
              <button type="button" className={`${button} w-full`} disabled={!!busy} onClick={() => act("analyze", () => hhSearchApi.analyze(match.id))}>
                {busy === "analyze" ? <Loader2 className="size-4 animate-spin" /> : <Sparkles className="size-4" />}
                {match.analysisStatus === "Done" ? t("Пересчитать AI-оценку") : t("Проанализировать")}
              </button>
            )}
            {v.canManage && !entry.full && (
              <button type="button" className={`${button} w-full`} disabled={!!busy || v.fullLeftToday <= 0} onClick={() => setConfirmFull(true)}
                title={v.fullLeftToday <= 0 ? t("Суточное число полных резюме исчерпано") : undefined}>
                <Download className="size-4" />
                {t("Загрузить полное резюме")}
              </button>
            )}
            {entry.data.siteUrl && (
              <a href={entry.data.siteUrl} target="_blank" rel="noopener noreferrer" className={`${button} w-full`}>
                <FileText className="size-4" />
                {t("Резюме на hh.uz")}
              </a>
            )}
            {v.canManage && (
              <button type="button" className={`${button} w-full`} disabled={!!busy} onClick={() => act("dismiss", () => hhSearchApi.dismiss(id, v.status !== "Dismissed"))}>
                <EyeOff className="size-4" />
                {v.status === "Dismissed" ? t("Вернуть в список") : t("Скрыть")}
              </button>
            )}
            {notice && (
              <p className={`rounded-xl px-3 py-2 text-[13px] ${notice.tone === "ok" ? "bg-ok-soft text-ok" : notice.tone === "warn" ? "bg-warn-soft text-warn" : "bg-bad-soft text-bad"}`} role="status">
                {notice.text}
              </p>
            )}
            <ErrorText error={error} />
          </section>
        </aside>

        <div className="min-w-0 space-y-4 lg:col-start-1 lg:row-start-1">
          <ResumeBody entry={entry} m={match} />

          {/* Отраслевой анализ выбранной вакансии: группа, допуск, «почему», ручная проверка HR */}
          <div id="hh-summary" className="scroll-mt-4">
            <MatchSummary m={match} canManage={v.canManage} busy={busy} hasFull={entry.full}
              onDecide={(decision, note) => match && act("eligibility", async () => {
                await hhSearchApi.eligibility(match.id, decision, note);
              })}
              onFull={v.fullLeftToday > 0 ? () => setConfirmFull(true) : undefined} />
          </div>

          {match?.breakdown && (
            <Section id="hh-industry" title="Match Score по критериям и отраслевой профиль" open={section === "industry"}
              hint={t("Match Score {n}% · группа {g}", { n: match.breakdown.score, g: match.breakdown.group })}>
              <IndustryAnalysis m={match} />
            </Section>
          )}
          <Section id="hh-analysis" title="AI-разбор резюме" open={section === "analysis"}
            hint={!match ? undefined : match.details ? t("AI Match Score {n}% · оценка v{v}", { n: match.score ?? 0, v: match.version }) : t(analysisLabel[match.analysisStatus])}>
            <Analysis m={match} entry={entry} />
          </Section>
          <Section id="hh-history" title="История и комментарии" open hint={t("записей: {n}", { n: v.events.length })}>
            <History v={v} onComment={(text) => act("comment", () => hhSearchApi.comment(id, text))} busy={!!busy} />
          </Section>
          <Section id="hh-original" title="Ответ API HH" open={section === "original"} hint={`ID ${entry.resumeId}`}>
            <Original entry={entry} />
          </Section>
        </div>
      </div>

      {confirmFull && (
        <Confirm
          title="Загрузить полное резюме?"
          onCancel={() => setConfirmFull(false)}
          onConfirm={() => {
            setConfirmFull(false);
            act("full", () => hhSearchApi.full(id, entry.id));
          }}
        >
          <p>{t("Полное резюме (обязанности, навыки, курсы) загружается через API HH и расходует 1 запрос из пакета запросов к API HH и дневной лимит просмотров.")}</p>
          <p className="mt-2">{t("Контакты при этом не открываются и не списываются. Сегодня по настройкам OneBase можно ещё: {n}.", { n: v.fullLeftToday })}</p>
          {v.canViewFound === false && <p className="mt-2 text-bad">{t("По последней проверке у компании нет доступа к просмотру найденных резюме — HH, скорее всего, откажет.")}</p>}
        </Confirm>
      )}

      {quote && (
        <Confirm title="Открыть контакты HeadHunter?" confirmLabel={quote.canOpen ? "Подтвердить и открыть" : "Закрыть"}
          onCancel={() => setQuote(null)} onConfirm={quote.canOpen ? openContacts : () => setQuote(null)}>
          <dl className="space-y-1.5">
            <div><dt className="inline text-ink-3">{t("Кандидат")}: </dt><dd className="inline text-ink">{[quote.title, quote.area].filter(Boolean).join(", ") || "—"}</dd></div>
            <div><dt className="inline text-ink-3">{t("Вакансия")}: </dt><dd className="inline text-ink">{quote.vacancyTitle ?? "—"}{quote.score != null && ` · ${quote.score}%`}</dd></div>
            {quote.eligibility && (
              <div><dt className="inline text-ink-3">{t("Допуск по отраслевому анализу")}: </dt><dd className="inline text-ink">{t(eligibilityLabel[quote.eligibility])}{quote.group && ` · ${t("группа {g}", { g: quote.group })}`}{quote.confidence != null && ` · ${t("достоверность {n}%", { n: quote.confidence })}`}</dd></div>
            )}
            <div>
              <dt className="inline text-ink-3">{t("Резюме обновлено")}: </dt>
              <dd className={`inline ${quote.freshness === "fresh" ? "text-ink" : "text-bad"}`}>
                {quote.resumeUpdatedAt ? day(quote.resumeUpdatedAt) : t("неизвестно")}
                {" · "}
                {quote.jobSearchStatus ? t(jobStatusLabel(quote.jobSearchStatus)!) : t("статус поиска работы HH не сообщил")}
                {" · "}
                {t("допускается не старше {n} дн.", { n: quote.maxResumeAgeDays })}
              </dd>
            </div>
            {(quote.recommendation || quote.reason) && (
              <div><dt className="inline text-ink-3">{t("Причина рекомендации AI")}: </dt><dd className="inline text-ink">{[quote.recommendation, quote.reason].filter(Boolean).join(" — ")}</dd></div>
            )}
          </dl>
          <p className="mt-3 rounded-lg bg-warn-soft px-3 py-2 text-warn">
            <b>{t("Платное действие.")}</b> {quote.cost}
          </p>
          <p className="mt-2 text-[13px] text-ink-3">
            {t("Сегодня по настройкам OneBase можно открыть ещё: {n}.", { n: quote.contactsLeftToday })}
            {quote.unlimitedApi ? ` ${t("Пакет запросов API: без ограничения.")}` : quote.packageLeft != null ? ` ${t("Пакет запросов API: осталось {n}.", { n: quote.packageLeft.toLocaleString("ru-RU") })}` : ""}
          </p>
          {quote.partlyHidden.length > 0 && (
            <p className="mt-2 text-[13px] text-warn">{t("Соискатель скрыл часть данных: {x} — их HH не покажет.", { x: quote.partlyHidden.join(", ") })}</p>
          )}
          {!quote.canOpen && quote.blocked && <p className="mt-2 font-medium text-bad">{quote.blocked}</p>}
        </Confirm>
      )}

      {confirmCheck && (
        <Confirm title="Проверить, открылись ли контакты?" onCancel={() => setConfirmCheck(false)} onConfirm={checkContacts}>
          <p>{t("OneBase запросит обычный просмотр резюме: если компания уже открыла контакты, HH их покажет — они сохранятся без нового списания. Если не покажет — значит, открытия не было, и контакты можно открыть снова.")}</p>
          <p className="mt-2 text-[13px] text-ink-3">{t("Проверка расходует 1 запрос из пакета API HH (не контакт).")}</p>
        </Confirm>
      )}
    </div>
  );
}

/** Шапка как на hh.uz: заглушка вместо фото, имя (после открытия контактов), город и готовность к переезду, отметки, контакты. */
function ResumeHeader({ v, entry, children }: { v: ProspectView; entry: ResumeEntry; children: React.ReactNode }) {
  const t = useT();
  const r = entry.data;
  const name = v.contacts?.fullName ?? null;
  const place = placeLine([r.area, r.relocation, r.businessTrips]);
  const searchStatus = rawName(entry.raw, "job_search_status");
  const phoneVerified = v.contacts?.contacts.some((c) => c.kind !== "email" && c.verified) ?? false;
  return (
    <section className="rounded-[14px] border border-line bg-surface p-6 max-md:p-4" aria-label={t("Кандидат")}>
      <div className="flex gap-5 max-sm:flex-col max-sm:gap-3">
        <span className="grid size-24 shrink-0 place-items-center rounded-2xl bg-muted text-ink-4 max-sm:size-16" aria-hidden>
          <UserRound className="size-12 max-sm:size-9" strokeWidth={1.25} />
        </span>
        <div className="min-w-0 flex-1">
          <h2 className="text-[24px] font-semibold leading-tight text-ink max-sm:text-[20px]">{name ?? t("Кандидат")}</h2>
          {place && <p className="mt-1.5 text-[15px] text-ink">{place}</p>}
          <p className="mt-3 flex flex-wrap gap-2">
            {r.updatedAt && <Tag>{t("Обновлено {d}", { d: day(r.updatedAt) })}</Tag>}
            {searchStatus && <Tag tone="warn">{searchStatus}</Tag>}
            {phoneVerified && (
              <Tag tone="ok">
                <CheckCircle2 className="size-3.5" />
                {t("Телефон подтверждён")}
              </Tag>
            )}
            <Tag>{entry.full ? t("Полное резюме") : t("Краткое резюме из выдачи поиска")}</Tag>
            <Tag>{t("Найден в OneBase {d}", { d: day(v.firstFoundAt) })}</Tag>
          </p>
          {children}
        </div>
      </div>
    </section>
  );
}

function Tag({ tone, children }: { tone?: "ok" | "warn"; children: React.ReactNode }) {
  const color = tone === "ok" ? "bg-ok-soft text-ok" : tone === "warn" ? "bg-warn-soft text-warn" : "bg-muted text-ink-2";
  return <span className={`inline-flex items-center gap-1.5 rounded-lg px-2.5 py-1 text-[13px] ${color}`}>{children}</span>;
}

/** Контакты в шапке: открытые — телефоны и почта; закрытые — почему и кнопка платного открытия (только допущенному кандидату). */
function Contacts({ v, m, busy, onAsk, locked, onCheck, uncertain }: {
  v: ProspectView;
  m: MatchView | null;
  busy: string | null;
  onAsk?: () => void;
  locked: boolean;
  onCheck?: () => void;
  uncertain: boolean;
}) {
  const t = useT();
  if (v.contacts) {
    return (
      <div className="mt-4 border-t border-line pt-4">
        <ul className="space-y-1.5 text-[15px] text-ink">
          {v.contacts.contacts.map((c) => (
            <li key={`${c.kind}-${c.value}`} className="flex flex-wrap items-center gap-2">
              {c.kind === "email" ? <Mail className="size-4 text-ink-3" /> : <Phone className="size-4 text-ink-3" />}
              <a className="hover:underline" href={c.kind === "email" ? `mailto:${c.value}` : `tel:${(c.value ?? "").replace(/[^\d+]/g, "")}`}>{c.value}</a>
              {c.verified && <span className="inline-flex items-center gap-1 text-[12px] text-ok"><CheckCircle2 className="size-3.5" />{t("подтверждён")}</span>}
            </li>
          ))}
          {v.contacts.sites.map((s) => (
            <li key={s} className="text-[14px] text-ink-2">{s}</li>
          ))}
        </ul>
        <p className="mt-2 text-[12px] text-ink-3">{t("Контакты открыты {when}{by}", { when: v.contactsOpenedAt ? when(v.contactsOpenedAt) : "—", by: v.contactsOpenedBy ? ` · ${v.contactsOpenedBy}` : "" })}</p>
      </div>
    );
  }
  return (
    <div className="mt-4 space-y-2 border-t border-line pt-4 text-[13px] text-ink-2">
      <p className="flex items-start gap-2">
        <Lock className="mt-0.5 size-4 shrink-0 text-ink-3" />
        <span>
          {v.doNotContact
            ? t("По этому человеку действует запрет связи — контакты не открываются.")
            : v.contactsHidden
              ? t("Соискатель скрыл телефоны и почту — открывать контакты бессмысленно (HH всё равно спишет оплату).")
              : v.freshnessReason
                ? <span className="text-bad">{t(v.freshnessReason)}</span>
                : t("ФИО, телефон и почта скрыты. Открытие контактов в HH платное — только кнопкой HR с подтверждением.")}
        </span>
      </p>
      {v.opening && (
        <p className="text-ink-3">
          {t("Последнее открытие: {status} · {when}{by}", { status: t(openingStatusLabel[v.opening.status]), when: when(v.opening.at), by: v.opening.user ? ` · ${v.opening.user}` : "" })}
          {v.opening.error && <span className="block">{v.opening.error}</span>}
        </p>
      )}
      {uncertain && (
        <p className="rounded-xl border border-warn/40 bg-warn-soft px-3 py-2 text-warn">
          {t("Открытие контактов осталось без ответа HH ({when}) — контакт мог быть списан. Повторно вслепую не открываем.", { when: when(v.opening!.at) })}
        </p>
      )}
      {!v.canOpenContacts && !v.contactsHidden && !v.doNotContact && (
        <p className="text-ink-3">{t("Открывать платные контакты может сотрудник с правом «Подбор персонала: открытие платных контактов HH».")}</p>
      )}
      <div className="flex flex-wrap gap-2">
        {onAsk && (
          <button type="button" className={primary} disabled={!!busy} onClick={onAsk}>
            {busy === "quote" || busy === "contacts" ? <Loader2 className="size-4 animate-spin" /> : <Lock className="size-4" />}
            {t("Открыть контакты HeadHunter")}
          </button>
        )}
        {locked && m?.eligibility && (
          <a href="#hh-summary" className={`inline-flex items-center gap-1.5 rounded-[10px] px-3 py-2 text-[13px] ${toneSoftOf(eligibilityTone[m.eligibility])}`}
            title={m.eligibilityReason ?? undefined}>
            <Lock className="size-4" />
            {t("Платные контакты: {x}", { x: t(eligibilityLabel[m.eligibility]) })}
          </a>
        )}
        {onCheck && (
          <button type="button" className={button} disabled={!!busy} onClick={onCheck}>
            {busy === "check" ? <Loader2 className="size-4 animate-spin" /> : <RotateCcw className="size-4" />}
            {t("Проверить, открылись ли контакты")}
          </button>
        )}
      </div>
    </div>
  );
}

/** Резюме как на hh.uz: должность и ожидания, специализации и условия, опыт работы по местам, навыки, о себе, языки, образование, дополнительно. */
function ResumeBody({ entry, m }: { entry: ResumeEntry; m: MatchView | null }) {
  const t = useT();
  const locale = useLocale();
  const r = entry.data;
  const total = experienceLong(r.experienceMonths, t);
  const relevant = m?.details?.relevantExperienceMonths != null ? experienceLong(m.details.relevantExperienceMonths, t) : null;
  const travel = rawName(entry.raw, "travel_time");
  const schools = r.education.filter((e) => e.kind === "primary" || e.kind === "elementary");
  const courses = r.education.filter((e) => e.kind === "additional");
  const tests = r.education.filter((e) => e.kind === "attestation");
  const relocation = r.relocation ? `${r.relocation}${r.relocationAreas.length ? `: ${r.relocationAreas.join(", ")}` : ""}` : null;
  return (
    <article className="rounded-[14px] border border-line bg-surface p-6 max-md:p-4">
      <h2 className="text-[24px] font-semibold leading-tight text-ink max-sm:text-[20px]">{r.title ?? t("Резюме без названия")}</h2>
      {r.salaryAmount != null && <p className="mt-1 text-[18px] font-semibold tabular-nums text-ink">{money(r.salaryAmount, r.salaryCurrency)}</p>}
      <dl className="mt-4 space-y-1 text-[15px]">
        <Line label="Специализации" value={r.professionalRoles.join(", ")} />
        <Line label="Тип занятости" value={r.employments.join(", ")} />
        <Line label="График работы" value={r.schedules.join(", ")} />
        <Line label="Формат работы" value={r.workFormats.join(", ")} />
      </dl>

      <Block title={total ? t("Опыт работы: {x}", { x: total }) : t("Опыт работы")}>
        {relevant && <p className="-mt-2 mb-3 text-[13px] text-ink-3">{t("по профилю вакансии — {x} (по AI-оценке)", { x: relevant })}</p>}
        {!entry.full && r.jobs.length > 0 && (
          <p className="mb-4 rounded-lg bg-warn-soft px-3 py-2 text-[13px] text-warn">{t("В кратком резюме из выдачи поиска нет обязанностей и достижений — они есть в полном резюме.")}</p>
        )}
        {r.jobs.length === 0 ? (
          <p className="text-[14px] text-ink-3">{t("Опыт работы в резюме не указан.")}</p>
        ) : (
          <ol className="space-y-6">
            {r.jobs.map((j, i) => {
              const months = monthsBetween(j.start, j.end);
              return (
                <li key={i} className="grid gap-x-6 gap-y-1 sm:grid-cols-[150px_minmax(0,1fr)]">
                  <div className="text-[14px] leading-snug text-ink">
                    <p>
                      {monthYearLong(j.start, locale) ?? "—"} —{" "}
                      <span className="whitespace-nowrap">{j.end ? monthYearLong(j.end, locale) : t("сейчас")}</span>
                    </p>
                    {months && <p className="mt-1 text-ink-3">{experienceLong(months, t)}</p>}
                  </div>
                  <div className="min-w-0">
                    <p className="text-[16px] font-semibold text-ink">{j.company ?? t("Компания не указана")}</p>
                    {(j.area || j.industry) && <p className="text-[13px] text-ink-3">{[j.area, j.industry].filter(Boolean).join(" · ")}</p>}
                    <p className="mt-2 text-[15px] font-semibold text-ink">{j.position ?? "—"}</p>
                    {j.description && <p className="mt-1 whitespace-pre-line text-[15px] leading-relaxed text-ink">{j.description}</p>}
                  </div>
                </li>
              );
            })}
          </ol>
        )}
      </Block>

      {r.skills.length > 0 ? (
        <Block title={t("Навыки")}>
          <p className="flex flex-wrap gap-2">
            {r.skills.map((s) => (
              <span key={s} className="max-w-full truncate rounded-lg bg-muted px-3 py-1.5 text-[14px] text-ink" title={s}>
                {s}
              </span>
            ))}
          </p>
        </Block>
      ) : (
        !entry.full && (
          <Block title={t("Навыки")}>
            <p className="text-[14px] text-ink-3">{t("В кратком резюме навыков нет — они есть в полном резюме.")}</p>
          </Block>
        )
      )}

      {r.about && (
        <Block title={t("Обо мне")}>
          <p className="whitespace-pre-line text-[15px] leading-relaxed text-ink">{r.about}</p>
        </Block>
      )}

      {r.languages.length > 0 && (
        <Block title={t("Языки")}>
          <p className="flex flex-wrap gap-2">
            {r.languages.map((x) => {
              const l = languageParts(x);
              return (
                <span key={x} className="rounded-lg bg-muted px-3 py-1.5 text-[14px] text-ink">
                  {l.name}
                  {l.level && <span className="text-ink-3"> · {l.level}</span>}
                </span>
              );
            })}
          </p>
        </Block>
      )}

      <Block title={t("Образование")}>
        {r.educationLevel && <Labeled label="Уровень">{r.educationLevel}</Labeled>}
        <EducationList items={schools} />
        {courses.length > 0 && (
          <Labeled label="Повышение квалификации, курсы">
            <EducationList items={courses} />
          </Labeled>
        )}
        {tests.length > 0 && (
          <Labeled label="Тесты, экзамены">
            <EducationList items={tests} />
          </Labeled>
        )}
        {r.certificates.length > 0 && (
          <Labeled label="Сертификаты">
            <ul className="space-y-1 text-[15px] text-ink">
              {r.certificates.map((c) => (
                <li key={c}>{c}</li>
              ))}
            </ul>
          </Labeled>
        )}
        {!r.educationLevel && r.education.length === 0 && r.certificates.length === 0 && <p className="text-[14px] text-ink-3">{t("Образование в резюме не указано.")}</p>}
      </Block>

      {(relocation || r.businessTrips || travel || r.driverLicenses.length > 0) && (
        <Block title={t("Дополнительно")}>
          <dl className="space-y-1 text-[15px]">
            <Line label="Переезд" value={relocation} />
            <Line label="Командировки" value={r.businessTrips} />
            <Line label="Желательное время в пути до работы" value={travel} />
            <Line label="Водительские права" value={r.driverLicenses.length ? t("категории {x}", { x: r.driverLicenses.join(", ") }) : null} />
          </dl>
        </Block>
      )}

      <p className="mt-8 border-t border-line pt-4 text-[12px] text-ink-3">
        {t("Пол, возраст, дату рождения, фото и гражданство OneBase не загружает — они не должны влиять на отбор.")}
        {r.createdAt && ` ${t("Резюме опубликовано {d}.", { d: day(r.createdAt) })}`}
      </p>
    </article>
  );
}

function Block({ title, children }: { title: string; children: React.ReactNode }) {
  return (
    <section className="mt-8">
      <h3 className="mb-4 text-[20px] font-semibold leading-tight text-ink">{title}</h3>
      {children}
    </section>
  );
}

function Line({ label, value }: { label: string; value: string | null | undefined }) {
  const t = useT();
  if (!value) return null;
  return (
    <div>
      <dt className="inline text-ink-3">{t(label)}: </dt>
      <dd className="inline text-ink">{value}</dd>
    </div>
  );
}

function Labeled({ label, children }: { label: string; children: React.ReactNode }) {
  const t = useT();
  return (
    <div className="mb-4 last:mb-0">
      <p className="mb-1 text-[14px] text-ink-3">{t(label)}</p>
      <div className="text-[15px] text-ink">{children}</div>
    </div>
  );
}

function EducationList({ items }: { items: ResumeEntry["data"]["education"] }) {
  if (items.length === 0) return null;
  return (
    <ul className="mb-4 space-y-3 last:mb-0">
      {items.map((e, i) => (
        <li key={i}>
          <p className="text-[15px] text-ink">{e.name ?? "—"}</p>
          {(e.organization || e.result || e.year) && (
            <p className="text-[14px] text-ink-3">{[e.organization, e.result, e.year].filter(Boolean).join(" • ")}</p>
          )}
        </li>
      ))}
    </ul>
  );
}

/**
 * Оценка OneBase для выбранной вакансии: переключатель вакансий, процент соответствия, группа и допуск к контактам, статусы, рекомендация AI,
 * ожидания кандидата против вилки вакансии.
 */
function Evaluation({ v, m, busy, onVacancy, onAddVacancy }: {
  v: ProspectView;
  m: MatchView | null;
  busy: string | null;
  onVacancy: (vacancyId: string) => void;
  onAddVacancy: (vacancyId: string) => void;
}) {
  const t = useT();
  const r = (m && v.resumes.find((x) => x.id === m.resumeRowId)?.data) ?? v.resumes[0].data;
  const others = v.openVacancies.filter((o) => !v.matches.some((x) => x.vacancyId === o.id));
  const s = m?.details?.salary;
  // «8 000 000 — 12 000 000 сум»: валюта один раз, чтобы вилка помещалась в строку панели.
  const num = (x: number | null) => (x != null ? x.toLocaleString("ru-RU") : "…");
  const range = m && (m.salaryFrom != null || m.salaryTo != null) ? `${num(m.salaryFrom)} — ${num(m.salaryTo)} сум` : null;
  const verdict = !s || s.status === "unknown"
    ? null
    : s.status === "within" ? t("в пределах вилки")
    : s.status === "above" ? t("выше вилки на {d}", { d: money(s.difference) })
    : t("ниже вилки на {d}", { d: money(Math.abs(s.difference ?? 0)) });
  return (
    <section className="rounded-[14px] border border-line bg-surface p-4" aria-label={t("Соответствие вакансии")}>
      <p className="text-[12px] font-medium text-ink-3">{t("Соответствие вакансии")}</p>
      {v.matches.length > 1 ? (
        <div className="mt-2 space-y-1">
          {v.matches.map((x) => (
            <button key={x.id} type="button" onClick={() => onVacancy(x.vacancyId)} aria-pressed={x.id === m?.id}
              className={`flex w-full items-center gap-2 rounded-[10px] border px-3 py-1.5 text-left text-[13px] ${x.id === m?.id ? "border-accent bg-accent-soft text-ink" : "border-line text-ink-2 hover:border-accent/60"}`}>
              <span className="min-w-0 flex-1 truncate">{x.vacancyTitle}</span>
              <b className="shrink-0 tabular-nums">{x.score != null ? `${x.score}%` : "—"}</b>
            </button>
          ))}
        </div>
      ) : m ? (
        <p className="mt-1 text-[14px] font-medium text-ink">
          {m.vacancyTitle}
        </p>
      ) : (
        <p className="mt-1 text-[13px] text-ink-3">{t("Нет соответствия вакансии.")}</p>
      )}
      {v.canManage && others.length > 0 && (
        <select className={`${field} mt-2`} value="" disabled={!!busy} aria-label={t("Оценить для другой вакансии…")}
          onChange={(e) => e.target.value && onAddVacancy(e.target.value)}>
          <option value="">{t("Оценить для другой вакансии…")}</option>
          {others.map((o) => (
            <option key={o.id} value={o.id}>
              {o.title}
            </option>
          ))}
        </select>
      )}

      {m && (
        <div className="mt-4 flex items-center gap-4">
          <MatchRing score={m.score} size={96} preliminary={m.basis === "short"} />
          <div className="min-w-0 space-y-1.5">
            {m.group ? (
              <a href="#hh-summary" title={t(groupHint[m.group])} className={`inline-flex rounded-md px-2 py-0.5 text-[12px] font-bold ${toneSoftOf(groupTone[m.group])}`}>
                {t("Группа {g}", { g: m.group })}
              </a>
            ) : (
              m.score != null && <CategoryPill score={m.score} />
            )}
            {m.confidence != null && <p className="text-[12px] tabular-nums text-ink-3">{t("достоверность {n}%", { n: m.confidence })}</p>}
            {m.eligibility && (
              <a href="#hh-summary" title={m.eligibilityReason ?? undefined}
                className={`inline-flex items-center gap-1 rounded-md px-2 py-0.5 text-[12px] font-semibold ${toneSoftOf(eligibilityTone[m.eligibility])}`}>
                {t(eligibilityLabel[m.eligibility])}
              </a>
            )}
          </div>
        </div>
      )}

      <p className="mt-3 flex flex-wrap gap-1">
        <Pill tone={v.status === "New" ? "accent" : "neutral"}>{t(prospectStatusLabel[v.status])}</Pill>
        {m && <Pill tone={m.review === "Rejected" ? "bad" : m.review === "New" ? "neutral" : "ok"}>{t(reviewLabel[m.review])}</Pill>}
        {m?.basis === "short" && <Pill tone="warn">{t("предварительно — по краткому резюме")}</Pill>}
        {m?.completeness != null && (
          <Pill tone={m.completeness >= 50 ? "ok" : m.completeness >= 40 ? "warn" : "bad"}>{t("полнота анализа {n}%", { n: m.completeness })}</Pill>
        )}
        {m?.unconfirmed != null && m.unconfirmed > 0 && <Pill tone="warn">{t("неподтверждённых критериев: {n}", { n: m.unconfirmed })}</Pill>}
        <FreshnessPills freshness={v.freshness} ageDays={v.resumeAgeDays} status={v.jobSearchStatus} />
        {v.doNotContact && (
          <Pill tone="bad">
            <Ban className="size-3" />
            {t("запрет связи")}
          </Pill>
        )}
        {v.candidateId && (
          <Link href={`/hr/recruitment/candidates/${v.candidateId}`} className="inline-flex">
            <Pill tone="ok">{t("в базе OneBase — открыть карточку")}</Pill>
          </Link>
        )}
      </p>

      {m?.recommendation && (
        <p className="mt-3 text-[13px] text-ink">
          <span className="text-ink-3">{t("Рекомендация AI")}: </span>
          <Pill tone={recommendationTone[m.recommendation]}>{t(recommendationLabel[m.recommendation])}</Pill>
          {m.details?.recommendationText && <span className="mt-1 block text-ink-2">{m.details.recommendationText}</span>}
        </p>
      )}
      {m && m.analysisStatus !== "Done" && (
        <p className={`mt-2 text-[13px] ${m.analysisStatus === "Failed" ? "text-bad" : "text-ink-3"}`}>
          {t(analysisLabel[m.analysisStatus])}
          {m.analysisNote && `: ${m.analysisNote}`}
        </p>
      )}

      {m && (
        <dl className="mt-3 space-y-1 border-t border-line pt-3 text-[13px]">
          <div className="flex flex-wrap justify-between gap-x-3">
            <dt className="shrink-0 text-ink-3">{t("Ожидания кандидата")}</dt>
            <dd className="ml-auto whitespace-nowrap text-right tabular-nums text-ink">{r.salaryAmount != null ? money(r.salaryAmount, r.salaryCurrency) : t("не указаны")}</dd>
          </div>
          <div className="flex flex-wrap justify-between gap-x-3">
            <dt className="shrink-0 text-ink-3">{t("Вилка вакансии")}</dt>
            <dd className="ml-auto whitespace-nowrap text-right tabular-nums text-ink">{range ?? t("не указана")}</dd>
          </div>
          {verdict && <dd className={`text-right ${s?.status === "above" ? "text-warn" : "text-ink-2"}`}>{verdict}</dd>}
        </dl>
      )}
    </section>
  );
}

/** Раскрывающийся раздел под резюме (вместо прежних вкладок). */
function Section({ id, title, hint, open, children }: { id: string; title: string; hint?: string; open?: boolean; children: React.ReactNode }) {
  const t = useT();
  return (
    <details id={id} open={open} className="group scroll-mt-4 rounded-[14px] border border-line bg-surface">
      <summary className="flex cursor-pointer list-none items-center justify-between gap-3 rounded-[14px] px-5 py-4 hover:bg-muted/40 max-md:px-4 [&::-webkit-details-marker]:hidden">
        <span className="min-w-0">
          <span className="block text-[16px] font-semibold text-ink">{t(title)}</span>
          {hint && <span className="block truncate text-[12px] text-ink-3">{hint}</span>}
        </span>
        <ChevronDown className="size-4 shrink-0 text-ink-3 transition-transform group-open:rotate-180" aria-hidden />
      </summary>
      <div className="@container border-t border-line px-5 py-5 max-md:px-4">{children}</div>
    </details>
  );
}

function Analysis({ m, entry }: { m: MatchView | null; entry: ResumeEntry }) {
  const t = useT();
  if (!m) return <p className="text-[13px] text-ink-3">{t("Нет соответствия вакансии.")}</p>;
  const d = m.details;
  if (!d) return <p className="text-[13px] text-ink-3">{t(analysisLabel[m.analysisStatus])}{m.analysisNote ? `: ${m.analysisNote}` : ""}</p>;
  const checked = d.skills ?? [];
  const groups = ["professional", "technical", "tools", "languages", "other"];
  return (
    <div className="space-y-5">
      {m.summary && <p className="text-[14px] leading-relaxed text-ink">{m.summary}</p>}
      <div className="grid gap-5 @min-[760px]:grid-cols-[minmax(0,320px)_1fr]">
        <div>
          <p className="mb-2 text-[13px] font-semibold text-ink">{t("Расчёт AI Match Score")}</p>
          <Breakdown criteria={d.criteria} total={m.score} />
          <p className="mt-3 text-[12px] text-ink-3">
            {t("Полнота анализа {n}% — доля оценки, подтверждённая цитатами из резюме. Неподтверждённых критериев: {u}.", { n: m.completeness ?? 0, u: m.unconfirmed ?? 0 })}
            {m.basis === "short" && ` ${t("Оценка предварительная — по краткому резюме из выдачи поиска.")}`}
          </p>
        </div>
        <ul className="min-w-0 space-y-3">
          {d.criteria.map((c) => (
            <li key={c.code} className="rounded-xl border border-line p-3">
              <p className="flex flex-wrap items-baseline justify-between gap-2 text-[14px] font-semibold text-ink">
                {t(c.label)}
                <span className="text-[13px] font-normal tabular-nums text-ink-2">
                  {t("вес {w}", { w: c.weight })} · <b className="text-ink">{c.points}</b>/{c.weight}
                </span>
              </p>
              <dl className="mt-1.5 grid gap-1.5 text-[13px] sm:grid-cols-2">
                {c.requirement && <Fact label="Требование вакансии">{c.requirement}</Fact>}
                {c.candidate && <Fact label="Данные кандидата">{c.candidate}</Fact>}
              </dl>
              {c.quotes.length > 0 && (
                <ul className="mt-1.5 space-y-1">
                  {c.quotes.map((q) => (
                    <li key={q.text} className="flex gap-1.5 text-[13px]">
                      {q.verified ? <CheckCircle2 className="mt-0.5 size-3.5 shrink-0 text-ok" /> : <XCircle className="mt-0.5 size-3.5 shrink-0 text-ink-4" />}
                      <span className={q.verified ? "text-ink" : "text-ink-3 line-through"}>«{q.text}»</span>
                      {!q.verified && <span className="text-[11px] text-ink-3">{t("нет в резюме — не засчитано")}</span>}
                    </li>
                  ))}
                </ul>
              )}
              {c.missing && <p className="mt-1 text-[13px] text-warn">{t("Нет данных или не хватает")}: {c.missing}</p>}
              {c.comment && <p className="mt-1 text-[13px] text-ink-2">{c.comment}</p>}
            </li>
          ))}
        </ul>
      </div>

      {d.requirements.length > 0 && (
        <div>
          <p className="mb-2 text-[13px] font-semibold text-ink">{t("Требования вакансии")}</p>
          <div className="overflow-x-auto rounded-xl border border-line">
            <table className="w-full min-w-[640px] border-collapse text-left text-[13px]">
              <thead>
                <tr className="bg-muted/50 text-ink-3">
                  <th className="px-3 py-2 font-semibold">{t("Требование")}</th>
                  <th className="px-3 py-2 font-semibold">{t("Итог")}</th>
                  <th className="px-3 py-2 font-semibold">{t("Подтверждение из резюме")}</th>
                  <th className="px-3 py-2 font-semibold">{t("Комментарий AI")}</th>
                </tr>
              </thead>
              <tbody>
                {d.requirements.map((x) => (
                  <tr key={x.requirement} className="border-t border-line align-top">
                    <td className="px-3 py-2 text-ink">{x.requirement}</td>
                    <td className="px-3 py-2"><Pill tone={requirementTone[x.status]}>{t(requirementStatusLabel[x.status])}</Pill></td>
                    <td className="px-3 py-2 text-ink-2">{x.quote ? `«${x.quote}»` : "—"}</td>
                    <td className="px-3 py-2 text-ink-2">{x.comment ?? "—"}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      )}

      {checked.length > 0 && (
        <div className="space-y-3">
          <p className="text-[13px] font-semibold text-ink">{t("Навыки по группам")}</p>
          <p className="text-[12px] text-ink-3">
            <CheckCircle2 className="mr-1 inline size-3.5 text-ok" />
            {t("подтверждён опытом")} · <CircleHelp className="mx-1 inline size-3.5 text-ink-4" />
            {t("только перечислен в резюме")}
          </p>
          {groups.map((g) => {
            const items = checked.filter((s) => s.group === g);
            return items.length === 0 ? null : (
              <div key={g}>
                <p className="text-[12px] font-semibold text-ink-3">{t(skillGroupLabel[g])}</p>
                <p className="mt-1 flex flex-wrap gap-1.5">
                  {items.map((s) => (
                    <span key={s.name} className={`inline-flex items-center gap-1 rounded-md px-2 py-1 text-[13px] ${s.confirmed ? "bg-ok-soft text-ink" : "bg-muted text-ink-2"}`}>
                      {s.confirmed ? <CheckCircle2 className="size-3.5 text-ok" /> : <CircleHelp className="size-3.5 text-ink-4" />}
                      {s.name}
                    </span>
                  ))}
                </p>
              </div>
            );
          })}
        </div>
      )}

      <div className="grid gap-4 @min-[480px]:grid-cols-2 @min-[760px]:grid-cols-3">
        <Bullets title="Сильные стороны" items={d.strengths} tone="ok" />
        <Bullets title="Слабые стороны" items={d.weaknesses} tone="bad" />
        <Bullets title="Недостающие навыки" items={d.missing} tone="warn" />
        <Bullets title="Неподтверждённые требования" items={d.unconfirmed} tone="neutral" />
        <Bullets title="Несоответствия" items={d.mismatches} tone="bad" />
        <Bullets title="Проверить на собеседовании" items={d.toVerify} tone="accent" />
      </div>

      <p className="text-[12px] text-ink-4">
        {t("Оценка v{v} · {when} · модель {model}", { v: m.version, when: m.analyzedAt ? when(m.analyzedAt) : "—", model: m.model ?? "—" })}
        {d.confidence != null && ` · ${t("уверенность модели {n}%", { n: Math.round(d.confidence * 100) })}`}
        {d.hiddenProtected > 0 && ` · ${t("скрыто строк с личными признаками: {n}", { n: d.hiddenProtected })}`}
        {` · ${entry.full ? t("по полному резюме") : t("по краткому резюме")}`}
      </p>
      {m.history.length > 1 && (
        <div>
          <p className="mb-1 text-[13px] font-semibold text-ink">{t("Предыдущие оценки")}</p>
          <ul className="space-y-0.5 text-[13px] text-ink-2">
            {m.history.map((h) => (
              <li key={h.version} className="tabular-nums">
                v{h.version} · {when(h.createdAt)} · <b className="text-ink">{h.score}%</b> · {t("полнота {n}%", { n: h.completeness })} ·{" "}
                {h.model === "weights" ? t("пересчёт по новым весам") : h.basis === "short" ? t("по краткому резюме") : t("по полному резюме")}
              </li>
            ))}
          </ul>
        </div>
      )}
    </div>
  );
}

function Original({ entry }: { entry: ResumeEntry }) {
  const t = useT();
  const r = entry.data;
  return (
    <div className="space-y-3">
      <p className="text-[13px] text-ink-2">
        {t("Ответ API HH по этому резюме — без возраста, даты рождения, пола, фото, гражданства, ФИО и контактов (OneBase их не хранит).")}
      </p>
      <div className="flex flex-wrap gap-2">
        {r.siteUrl && (
          <a href={r.siteUrl} target="_blank" rel="noopener noreferrer" className={button}>
            <FileText className="size-4" />
            {t("Открыть на hh.uz")}
          </a>
        )}
        <span className="self-center text-[12px] text-ink-3">{t("Скачать PDF — на hh.uz под своим входом: файл через API без отдельного разрешения HH не загружается.")}</span>
      </div>
      <p className="text-[12px] text-ink-3">
        {entry.full ? t("Полное резюме, загружено {when}", { when: entry.fullFetchedAt ? when(entry.fullFetchedAt) : "—" }) : t("Краткое резюме из выдачи поиска")}
        {` · ID ${entry.resumeId}`}
      </p>
      <pre className="max-h-[520px] overflow-auto rounded-xl bg-muted/50 p-3 text-[12px] leading-relaxed text-ink-2">{JSON.stringify(entry.raw, null, 2)}</pre>
    </div>
  );
}

function History({ v, onComment, busy }: { v: ProspectView; onComment: (text: string) => void; busy: boolean }) {
  const t = useT();
  const [text, setText] = useState("");
  return (
    <div className="space-y-4">
      {v.canManage && (
        <div className="space-y-2">
          <textarea className={textarea} rows={2} placeholder={t("Комментарий HR")} value={text} onChange={(e) => setText(e.target.value)} />
          <button type="button" className={button} disabled={busy || !text.trim()} onClick={() => {
            onComment(text.trim());
            setText("");
          }}>
            {t("Добавить комментарий")}
          </button>
        </div>
      )}
      <ol className="space-y-2">
        {v.events.map((e, i) => (
          <li key={i} className="flex gap-3 border-b border-line pb-2 text-[13px] last:border-0 max-sm:flex-col max-sm:gap-0.5">
            <span className="shrink-0 whitespace-nowrap tabular-nums text-ink-3 sm:w-[120px] sm:whitespace-normal">{when(e.at)}</span>
            <span className="min-w-0">
              <b className="text-ink">{t(eventLabel[e.kind] ?? e.kind)}</b>
              {e.vacancyTitle && <span className="text-ink-3"> · {e.vacancyTitle}</span>}
              {e.actor && <span className="text-ink-3"> · {e.actor}</span>}
              {e.text && <span className="block text-ink-2">{e.text}</span>}
            </span>
          </li>
        ))}
      </ol>
    </div>
  );
}

/** Окно подтверждения действия, которое расходует ресурсы HH: «Подтвердить» / «Отмена». */
export function Confirm({ title, children, onConfirm, onCancel, confirmLabel = "Подтвердить" }: {
  title: string;
  children: React.ReactNode;
  onConfirm: () => void;
  onCancel: () => void;
  confirmLabel?: string;
}) {
  const t = useT();
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => e.key === "Escape" && onCancel();
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, [onCancel]);
  return (
    <div className="fixed inset-0 z-50 grid place-items-center bg-black/40 p-4" role="dialog" aria-modal aria-labelledby="hh-confirm-title">
      <div className="w-full max-w-md rounded-2xl border border-line bg-surface p-5 shadow-xl">
        <h3 id="hh-confirm-title" className="text-[16px] font-semibold text-ink">{t(title)}</h3>
        <div className="mt-2 text-[14px] leading-relaxed text-ink-2">{children}</div>
        <div className="mt-4 flex justify-end gap-2">
          <button type="button" className={button} onClick={onCancel} autoFocus>
            {t("Отмена")}
          </button>
          <button type="button" className={primary} onClick={onConfirm}>
            {t(confirmLabel)}
          </button>
        </div>
      </div>
    </div>
  );
}
