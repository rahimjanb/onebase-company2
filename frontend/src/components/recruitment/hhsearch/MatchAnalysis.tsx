"use client";

import { useState } from "react";
import { Briefcase, CheckCircle2, CircleHelp, Download, Loader2, RotateCcw, ShieldAlert, ShieldCheck, ShieldX, Sparkles, XCircle } from "lucide-react";
import { button, primary } from "@/components/ai/form";
import { textarea } from "@/components/recruitment/ui";
import { useT } from "@/i18n/client";
import {
  criterionStateLabel,
  duration,
  eligibilityLabel,
  eligibilityTone,
  evidenceSourceLabel,
  experienceText,
  groupHint,
  groupLabel,
  groupTone,
  industryLevelLabel,
  monthYear,
  profileOriginLabel,
  toneText,
  type Breakdown,
  type CriterionScore,
  type Evidence,
  type MatchReason,
  type MatchView,
  type Tone,
} from "@/lib/hh-search";
import { when } from "@/lib/recruitment";
import { Pill, toneSoftOf } from "./parts";

/** Текст причины на языке интерфейса: шаблон с подстановками переводится словарём, иначе — готовый русский текст. */
function useReason() {
  const t = useT();
  return (r: MatchReason) => (r.template ? t(r.template, r.params) : r.text);
}

const pctTone = (n: number | null | undefined): Tone => (n == null ? "neutral" : n >= 80 ? "ok" : n >= 65 ? "accent" : n >= 50 ? "warn" : "bad");

const EligibilityIcon = ({ e }: { e: MatchView["eligibility"] }) =>
  e === "eligible" || e === "already_unlocked" ? <ShieldCheck className="size-4" /> : e === "not_eligible" ? <ShieldX className="size-4" /> : <ShieldAlert className="size-4" />;

/**
 * Итог отраслевого анализа под резюме в карточке: группа A–D, достоверность, допуск к платному открытию контактов с причиной, оценки по
 * направлениям (отрасль, навыки, опыт, обязанности, управление, каналы продаж), «Почему AI рекомендует этого кандидата?» и ручная проверка HR
 * для «нужна проверка» (допуск — только с причиной; низкое соответствие и недостаток данных так не допускаются).
 */
export function MatchSummary({ m, canManage, busy, hasFull, onDecide, onFull }: {
  m: MatchView | null;
  canManage: boolean;
  busy: string | null;
  hasFull: boolean;
  onDecide: (decision: "approve" | "reject" | "reset", note: string | null) => void;
  onFull?: () => void;
}) {
  const t = useT();
  const reason = useReason();
  const [note, setNote] = useState("");
  const b = m?.breakdown;
  if (!m || !b) {
    return m ? <p className="rounded-[14px] border border-dashed border-line px-4 py-3 text-[13px] text-ink-3">{t("Отраслевой анализ ещё не выполнен — он появится после ближайшего поиска.")}</p> : null;
  }

  const e = m.eligibility ?? b.eligibility;
  const scores: [string, number | null, boolean][] = [
    ["Industry Match", b.industryMatch, b.criteria.find((c) => c.code === "industry")?.state === "na"],
    ["Skills Match", b.skillsMatch, false],
    ["Experience Match", b.experienceMatch, false],
    ["Duties Match", b.dutiesMatch, false],
    ["Management Match", b.managementMatch, b.criteria.find((c) => c.code === "management")?.state === "na"],
    ["Sales Channel Match", b.channelMatch, b.channelMatch == null && b.industry.channels == null],
  ];

  return (
    <section className="@container space-y-4 rounded-[14px] border border-line bg-surface p-5 max-md:p-4" aria-label={t("Отраслевой анализ")}>
      <div className="flex flex-wrap items-start gap-3">
        <span title={t(groupHint[b.group])} className={`inline-flex items-center gap-2 rounded-[10px] px-3 py-1.5 text-[14px] font-semibold ${toneSoftOf(groupTone[b.group])}`}>
          <span className="text-[18px] font-bold">{b.group}</span>
          {t(groupLabel[b.group])}
        </span>
        <span className={`inline-flex items-center gap-1.5 rounded-[10px] px-3 py-1.5 text-[13px] font-semibold ${toneSoftOf(eligibilityTone[e ?? "insufficient_data"])}`}>
          <EligibilityIcon e={e} />
          {t(eligibilityLabel[e ?? "insufficient_data"])}
        </span>
        <span className="inline-flex items-center gap-1.5 rounded-[10px] bg-muted px-3 py-1.5 text-[13px] text-ink-2" title={t("Насколько выводы подтверждаются сведениями резюме")}>
          {t("Evidence Confidence")}: <b className="tabular-nums text-ink">{b.confidence}%</b>
        </span>
        <span className="text-[12px] text-ink-3">{b.basis === "ai" ? t("AI-разбор и отраслевой анализ") : t("отраслевой анализ по правилам (без AI)")}</span>
      </div>
      <p className="text-[13px] text-ink-2">{reason(b.eligibilityReason)}</p>

      <div className="grid grid-cols-2 gap-2 @min-[520px]:grid-cols-3 @min-[920px]:grid-cols-6">
        {scores.map(([label, value, na]) => (
          <div key={label} className="rounded-xl border border-line px-3 py-2">
            <p className="truncate text-[11px] font-medium text-ink-3">{t(label)}</p>
            <p className={`mt-0.5 text-[20px] font-bold tabular-nums leading-tight ${value == null ? "text-ink-4" : toneText[pctTone(value)]}`}>
              {na ? <span className="text-[13px] font-medium">{t("не требуется")}</span> : value == null ? <span className="text-[13px] font-medium">{t("нет данных")}</span> : `${value}%`}
            </p>
          </div>
        ))}
      </div>

      <div className="rounded-xl bg-accent-soft/50 px-4 py-3">
        <p className="flex items-center gap-1.5 text-[13px] font-semibold text-ink">
          <Sparkles className="size-4 text-accent-strong" />
          {e === "not_eligible" ? t("Почему AI не рекомендует этого кандидата?") : t("Почему AI рекомендует этого кандидата?")}
        </p>
        <ul className="mt-1.5 list-disc space-y-0.5 pl-5 text-[13px] text-ink-2">
          {b.why.map((w, i) => (
            <li key={i}>{reason(w)}</li>
          ))}
        </ul>
        {m.summary && <p className="mt-2 text-[13px] text-ink-2">{m.summary}</p>}
      </div>

      {(b.strengths.length > 0 || b.gaps.length > 0 || b.lowReasons.length > 0) && (
        <div className="grid gap-3 @min-[640px]:grid-cols-3">
          <ReasonList title="Сильные стороны" items={b.strengths} tone="ok" />
          <ReasonList title="Недостающие компетенции" items={b.gaps} tone="warn" />
          <ReasonList title="Причины низкого соответствия" items={b.lowReasons} tone="bad" />
        </div>
      )}

      {/* Ручная проверка HR и подсказки по допуску */}
      {e === "insufficient_data" && !hasFull && (
        <div className="flex flex-wrap items-center gap-2 rounded-xl border border-line px-3 py-2.5 text-[13px] text-ink-2">
          <CircleHelp className="size-4 text-ink-3" />
          {t("Чтобы оценить кандидата, нужно полное резюме: оно загружается без открытия контактов (1 запрос из пакета API HH).")}
          {canManage && onFull && (
            <button type="button" className={button} disabled={!!busy} onClick={onFull}>
              <Download className="size-4" />
              {t("Загрузить полное резюме")}
            </button>
          )}
        </div>
      )}
      {canManage && e === "needs_review" && (
        <div className="space-y-2 rounded-xl border border-warn/40 bg-warn-soft/40 px-3 py-3">
          <p className="text-[13px] font-medium text-ink">{t("Ручная проверка HR: если кандидат подходит, допустите его к открытию контакта — с причиной.")}</p>
          <textarea className={textarea} rows={2} value={note} maxLength={1000} placeholder={t("Что проверили (например: «опыт управления подтвердил по телефону через HH-чат»)")}
            onChange={(ev) => setNote(ev.target.value)} />
          <div className="flex flex-wrap gap-2">
            <button type="button" className={primary} disabled={!!busy || note.trim().length === 0} onClick={() => onDecide("approve", note.trim())}>
              {busy === "eligibility" ? <Loader2 className="size-4 animate-spin" /> : <CheckCircle2 className="size-4" />}
              {t("Проверено — допустить")}
            </button>
            <button type="button" className={button} disabled={!!busy} onClick={() => onDecide("reject", note.trim() || null)}>
              <XCircle className="size-4" />
              {t("Не подходит")}
            </button>
          </div>
        </div>
      )}
      {m.decision && (
        <p className="flex flex-wrap items-center gap-2 text-[12px] text-ink-3">
          {m.decision === "approve" ? t("Допущен HR") : t("HR отметил: не подходит")}
          {m.decisionBy && ` · ${m.decisionBy}`}
          {m.decisionAt && ` · ${when(m.decisionAt)}`}
          {m.decisionNote && ` · «${m.decisionNote}»`}
          {canManage && (
            <button type="button" className="inline-flex items-center gap-1 text-accent-strong hover:underline" disabled={!!busy} onClick={() => onDecide("reset", null)}>
              <RotateCcw className="size-3" />
              {t("Снять решение")}
            </button>
          )}
        </p>
      )}
    </section>
  );
}

function ReasonList({ title, items, tone }: { title: string; items: MatchReason[]; tone: Tone }) {
  const t = useT();
  const reason = useReason();
  if (items.length === 0) return null;
  return (
    <div>
      <p className={`text-[12px] font-semibold ${tone === "ok" ? "text-ok" : tone === "bad" ? "text-bad" : "text-warn"}`}>{t(title)}</p>
      <ul className="mt-1 space-y-0.5 text-[13px] text-ink-2">
        {items.map((x, i) => (
          <li key={i}>• {reason(x)}</li>
        ))}
      </ul>
    </div>
  );
}

function EvidenceList({ items }: { items: Evidence[] }) {
  const t = useT();
  if (items.length === 0) return null;
  return (
    <ul className="mt-1 space-y-0.5">
      {items.map((e, i) => (
        <li key={i} className="text-[12px] text-ink-3">
          <span className="rounded bg-muted px-1 py-px text-[10px] font-medium text-ink-2">{t(evidenceSourceLabel[e.source] ?? e.source)}</span> «{e.text}»
          {!e.verified && <span className="ml-1 text-warn">{t("не подтверждено")}</span>}
        </li>
      ))}
    </ul>
  );
}

/**
 * Раздел «Match Score по критериям и отраслевой профиль»: семь критериев Match Score с весами под роль, состоянием (оценено / нет данных / не требуется) и
 * доказательствами; отраслевой профиль кандидата по каждому месту работы (товары, каналы, модель, команда, результаты — с источником); профиль
 * компетенций вакансии.
 */
export function IndustryAnalysis({ m }: { m: MatchView | null }) {
  const t = useT();
  const b: Breakdown | null | undefined = m?.breakdown;
  if (!m || !b) return <p className="text-[14px] text-ink-3">{t("Отраслевой анализ ещё не выполнен.")}</p>;
  const p = m.profile;
  return (
    <div className="space-y-6">
      <div>
        <h3 className="text-[15px] font-semibold text-ink">{t("Match Score: {n}%", { n: b.score })}</h3>
        <p className="text-[12px] text-ink-3">
          {t("Веса — под роль вакансии; неприменимые критерии не считаются нулём, их вес перераспределён; «нет данных» — половина веса и меньше достоверность.")}
        </p>
        <div className="mt-3 space-y-3">
          {b.criteria.map((c) => (
            <CriterionRow key={c.code} c={c} />
          ))}
        </div>
      </div>

      <div>
        <h3 className="text-[15px] font-semibold text-ink">{t("Отраслевой профиль кандидата")}</h3>
        <p className="text-[12px] text-ink-3">
          {t("Отрасль — по должности, обязанностям и отрасли компании по данным HH, но не по одному названию компании. Неизвестное — «нет данных», а не «нет».")}
        </p>
        <p className="mt-2 text-[13px] text-ink-2">
          {t("Отраслевая совместимость")}: <b>{b.industry.score != null ? `${b.industry.score}%` : t("не определена")}</b>
          {b.industry.score != null && ` · ${t(industryLevelLabel[b.industry.level] ?? b.industry.level)} · ${t("адаптация — {x}", { x: t(b.industry.adaptation) })}`}
          {b.industry.relevantMonths > 0 && ` · ${t("профильный опыт {x}", { x: experienceText(b.industry.relevantMonths) })}`}
        </p>
        <ul className="mt-3 space-y-3">
          {b.candidate.jobs.map((j) => (
            <li key={j.index} className="rounded-xl border border-line p-3">
              <p className="flex flex-wrap items-baseline gap-x-2 text-[14px]">
                <Briefcase className="size-3.5 self-center text-ink-4" />
                <b className="text-ink">{j.position ?? "—"}</b>
                <span className="text-ink-2">{j.company ?? ""}</span>
                <span className="text-[12px] text-ink-3">
                  {[monthYear(j.start), j.end ? monthYear(j.end) : t("по настоящее время")].filter(Boolean).join(" — ")}
                  {duration(j.start, j.end) && ` · ${duration(j.start, j.end)}`}
                </span>
              </p>
              <div className="mt-1.5 flex flex-wrap gap-1">
                {j.role !== "other" && <Pill tone="accent">{t(roleLabel(j.role))}</Pill>}
                {j.products.map((x) => (
                  <Pill key={x.code} tone="ok" title={x.evidence.map((e) => e.text).join(" | ")}>{t(x.label)}</Pill>
                ))}
                {j.channels.map((x) => (
                  <Pill key={x.code} title={x.evidence.map((e) => e.text).join(" | ")}>{t(x.label)}</Pill>
                ))}
                {j.teamSize != null && <Pill tone="ok">{t("команда {n} чел.", { n: j.teamSize })}</Pill>}
                {j.hhIndustry && <Pill>{t("отрасль по HH: {x}", { x: j.hhIndustry })}</Pill>}
                {j.products.length === 0 && j.channels.length === 0 && <span className="text-[12px] text-ink-4">{t("товары и каналы не установлены")}</span>}
              </div>
              <EvidenceList items={[...j.management, ...j.results]} />
            </li>
          ))}
        </ul>
        {b.candidate.unknown.length > 0 && (
          <p className="mt-2 text-[12px] text-ink-3">{t("Не установлено по резюме: {x}.", { x: b.candidate.unknown.map((u) => t(unknownLabel[u] ?? u)).join(", ") })}</p>
        )}
      </div>

      {p && (
        <div>
          <h3 className="text-[15px] font-semibold text-ink">{t("Профиль компетенций вакансии")}</h3>
          <p className="text-[12px] text-ink-3">{t(profileOriginLabel[p.origin] ?? p.origin)}</p>
          <dl className="mt-2 grid gap-x-6 gap-y-1.5 text-[13px] sm:grid-cols-2">
            <Row label="Роль" value={t(roleLabel(p.role))} />
            <Row label="Отрасль и товары" value={p.products.map((x) => t(taxLabel(x))).join(", ") || "—"} />
            <Row label="Каналы продаж" value={p.channels.map((x) => t(taxLabel(x))).join(", ") || "—"} />
            <Row label="Модель работы" value={p.model ? t(taxLabel(p.model)) : "—"} />
            <Row label="Тип продаж" value={p.salesType?.toUpperCase() ?? "—"} />
            <Row label="Управление командой" value={p.managementRequired ? t("требуется") : t("не требуется")} />
            <Row label="Опыт" value={t("от {x}", { x: experienceText(p.requiredMonths) })} />
            <Row label="Обязанности" value={p.duties.map((x) => t(taxLabel(x))).join(", ") || "—"} />
            <Row label="Обязательные навыки" value={[...p.mustSkills.map((x) => t(taxLabel(x))), ...p.skillTerms].join(", ") || "—"} />
            {p.critical.length > 0 && <Row label="Критические требования" value={p.critical.join("; ")} />}
          </dl>
          <p className="mt-2 text-[12px] text-ink-3">
            {t("Веса")}: {Object.entries(p.weights).filter(([, w]) => w > 0).map(([k, w]) => `${t(criterionLabel[k] ?? k)} ${w}`).join(" · ")}
          </p>
        </div>
      )}
    </div>
  );
}

function CriterionRow({ c }: { c: CriterionScore }) {
  const t = useT();
  const pct = c.ratio == null ? null : Math.round(c.ratio * 100);
  const tone = c.state !== "scored" ? "neutral" : pctTone(pct);
  return (
    <div>
      <div className="flex flex-wrap items-baseline justify-between gap-2 text-[13px]">
        <span className="font-medium text-ink">
          {t(c.label)} <span className="text-[12px] font-normal text-ink-3">· {t("вес {n}", { n: c.weight })}</span>
        </span>
        <span className="tabular-nums text-ink-2">
          {c.state === "scored" ? `${pct}%` : t(criterionStateLabel[c.state])}
          {c.state !== "na" && <span className="text-ink-4"> · {t("{n} баллов", { n: c.points.toFixed(1).replace(".", ",") })}</span>}
        </span>
      </div>
      <div className="mt-1 h-2 overflow-hidden rounded-full bg-muted" aria-hidden>
        {c.state !== "na" && (
          <div className={`h-full rounded-full ${tone === "ok" ? "bg-ok" : tone === "accent" ? "bg-accent" : tone === "warn" ? "bg-warn" : tone === "bad" ? "bg-bad" : "bg-ink-4/40"}`}
            style={{ width: `${c.state === "scored" ? pct : 50}%`, backgroundImage: c.state === "unknown" ? "repeating-linear-gradient(45deg, transparent 0 4px, rgba(255,255,255,.5) 4px 8px)" : undefined }} />
        )}
      </div>
      {c.note && <p className="mt-1 text-[12px] text-ink-3">{c.note}</p>}
      <EvidenceList items={c.evidence} />
    </div>
  );
}

function Row({ label, value }: { label: string; value: string }) {
  const t = useT();
  return (
    <div className="flex gap-2">
      <dt className="w-[170px] shrink-0 text-ink-3">{t(label)}</dt>
      <dd className="text-ink">{value}</dd>
    </div>
  );
}

const criterionLabel: Record<string, string> = {
  skills: "Профессиональные навыки",
  experience: "Релевантный опыт",
  industry: "Отраслевая совместимость",
  duties: "Соответствие обязанностям",
  results: "Практические результаты",
  management: "Управленческий опыт",
  conditions: "Соответствие условиям вакансии",
};

const unknownLabel: Record<string, string> = {
  products: "товары и отрасль",
  channels: "каналы продаж",
  duties: "обязанности",
  skills: "навыки",
  results: "результаты",
  management: "управление",
};

/** Подписи кодов справочника на клиенте (совпадают с сервером; переводятся словарём). */
const TAX: Record<string, string> = {
  sales_agent: "Торговый агент", sales_supervisor: "Супервайзер", sales_manager: "Менеджер по продажам", sales_head: "Руководитель продаж",
  merchandiser: "Мерчендайзер", retail_seller: "Продавец-консультант", accountant: "Бухгалтер", sysadmin: "Системный администратор", hr: "HR-специалист",
  marketer: "Маркетолог", other: "Другая роль",
  confectionery: "Кондитерские изделия и сладости", bakery: "Хлеб и выпечка", snacks: "Снеки", beverages: "Напитки", dairy: "Молочная продукция",
  grocery: "Бакалея", meat: "Мясо и колбасы", food: "Продукты питания", fmcg: "Товары повседневного спроса (FMCG)", household_chemicals: "Бытовая химия",
  personal_care: "Косметика и гигиена", paper_goods: "Бумажная продукция", tobacco: "Табачная продукция", alcohol: "Алкоголь", pharma: "Фармацевтика",
  industrial_chemicals: "Промышленная химия", equipment: "Оборудование и техника", energy: "Нефтепродукты и энергетика", metals: "Металлы",
  construction_materials: "Строительные материалы", electronics: "Электроника и бытовая техника", furniture: "Мебель", apparel: "Одежда, обувь, текстиль",
  auto: "Автомобили и автотовары", banking: "Банки, страхование, финансы", telecom: "Телеком", it_services: "IT и программное обеспечение",
  logistics: "Логистика и перевозки", real_estate: "Недвижимость", restaurants: "Рестораны и общепит (как работодатель)",
  retail_outlets: "Розничные торговые точки, продуктовые магазины", wholesale_distribution: "Дистрибьюторы и оптовые клиенты",
  key_accounts: "Торговые сети (ключевые клиенты)", horeca: "HoReCa: рестораны, кафе, отели", pharmacies: "Аптеки",
  b2b_enterprise: "Предприятия (B2B, заводы, тендеры)", b2c_end_customers: "Конечные покупатели (B2C)", online: "Онлайн и маркетплейсы",
  field_route: "Полевые продажи по маршруту (визиты в торговые точки)", long_cycle_b2b: "Длинный цикл B2B (проекты, тендеры)",
  counter_retail: "Продажи в салоне или зале (B2C)", telesales: "Продажи по телефону",
  manage_agents: "Управление торговыми агентами и командой", plan_control: "Контроль выполнения планов продаж", territory: "Развитие территории",
  routes: "Контроль маршрутов", receivables: "Дебиторская задолженность", merchandising: "Представленность и выкладка товара",
  assortment_stock: "Ассортимент и остатки", outlet_negotiation: "Переговоры с торговыми точками", distribution: "Работа с дистрибуцией",
  order_collection: "Сбор заказов", new_clients: "Поиск и привлечение новых клиентов", sales_analysis: "Анализ продаж и отчётность",
  tax_accounting: "Налоговый учёт и отчётность", primary_docs: "Первичная документация", payroll: "Расчёт зарплаты", servers: "Обслуживание серверов",
  networks: "Сети и доступ", backup: "Резервное копирование", user_support: "Поддержка пользователей", mass_hiring: "Массовый подбор",
  interviews: "Интервью и оценка кандидатов", onboarding: "Адаптация персонала", campaigns: "Рекламные кампании", market_research: "Анализ рынка",
  "1c": "1С", excel: "Excel", crm: "CRM", negotiation: "Переговоры", presentation: "Презентации", merch_skill: "Мерчендайзинг", distribution_skill: "Дистрибуция",
  tax: "Налоговый учёт", reporting: "Финансовая отчётность", windows_server: "Windows Server", linux: "Linux", active_directory: "Active Directory",
  networking: "Сетевые технологии", kerio: "Kerio", virtualization: "Виртуализация", backup_skill: "Резервное копирование", hh_skill: "Работа с HeadHunter",
  interviewing: "Проведение интервью", seo: "SEO", smm: "SMM", performance: "Performance и контекстная реклама", analytics_skill: "Маркетинговая аналитика",
};

export const taxLabel = (code: string) => TAX[code] ?? code;
export const roleLabel = (code: string) => TAX[code] ?? code;
