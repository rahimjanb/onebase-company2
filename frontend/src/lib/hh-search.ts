import { bff } from "@/lib/bff";
import type { Freshness } from "@/lib/hh-freshness";

/** HR → «Подбор» → «HeadHunter AI Search»: найденные в базе резюме hh.uz, соответствие вакансиям, настройки и запуски поиска. */

export type Criterion = { code: string; label: string; defaultWeight: number };

export type HhAccessBrief = {
  checkedAt: string;
  canSearch: boolean | null;
  canViewFound: boolean | null;
  unlimitedApi: boolean;
  packageLeft: number | null;
  limits: { leftApi: number | null; limitApi: number | null } | null;
  errors: string[];
};

export type SearchSettings = {
  enabled: boolean;
  intervalMinutes: number;
  minScore: number;
  resultsPerVacancy: number;
  searchRequestsPerDay: number;
  autoFullResumesPerDay: number;
  fullResumesPerDay: number;
  contactsPerDay: number;
  aiPerVacancyRun: number;
  aiPerDay: number;
  notifyNew: boolean;
  notifyMinScore: number;
  retentionDays: number;
  lastRunAt: string | null;
  lastSuccessAt: string | null;
  nextRunAt: string | null;
  connected: boolean;
  hhEnabled: boolean;
  aiOnHhData: boolean;
  access: HhAccessBrief | null;
  runningId: string | null;
  criteria: Criterion[];
  ranges: Record<string, { min: number; max: number }>;
  canManage: boolean;
  company: CompanyProfile | null;
  taxonomy: Taxonomy | null;
  /** Свежесть резюме (07.12): ищем и открываем контакты только у обновлённых не раньше стольких дней назад. */
  maxResumeAgeDays: number;
  /** Статусы поиска работы на HH, при которых ищем и открываем контакты. */
  jobSearchStatuses: string[];
  /** Справочник статусов: selectable = false — «не ищет работу» и «вышел на новое место», не допускаются никогда. */
  jobSearchStatusOptions: { code: string; label: string; selectable: boolean }[];
};

export type SettingsInput = Partial<
  Omit<
    SearchSettings,
    "lastRunAt" | "lastSuccessAt" | "nextRunAt" | "connected" | "hhEnabled" | "aiOnHhData" | "access" | "runningId" | "criteria" | "ranges" | "canManage" | "company" | "taxonomy" | "jobSearchStatusOptions"
  >
> & { companyProducts?: string[]; companyChannels?: string[]; companyModel?: string };

export type SearchText = { text: string; logic: string; field: string; period: string };

export type ResumeQuery = {
  texts: SearchText[];
  areas: string[] | null;
  relocation: string | null;
  experience: string[] | null;
  salaryFrom: number | null;
  salaryTo: number | null;
  currency: string | null;
  orderBy: string;
  hhVacancyId: string | null;
  professionalRoles: string[] | null;
};

export type VacancySearch = {
  vacancyId: string;
  code: string;
  title: string;
  city: string | null;
  enabled: boolean;
  priority: boolean;
  weights: Record<string, number>;
  defaultWeights: boolean;
  minScore: number | null;
  query: ResumeQuery | null;
  queryOrigin: "ai" | "rules" | "hr" | null;
  queryBuiltAt: string | null;
  status: string;
  lastRunAt: string | null;
  lastSuccessAt: string | null;
  lastFound: number;
  lastNew: number;
  lastUpdated: number;
  lastError: string | null;
  matches: number;
  profile: VacancyProfile | null;
  profileOrigin: "rules" | "ai" | "hr" | "auto" | null;
  profileBuiltAt: string | null;
  thresholds: MatchThresholds;
  defaultThresholds: boolean;
};

export type RunVacancy = { vacancyId: string; code: string; title: string; status: string; found: number; new: number; updated: number; full: number; error: string | null };

export type SearchRun = {
  id: string;
  trigger: "auto" | "manual";
  vacancyId: string | null;
  status: "Running" | "Done" | "Failed" | "Stopped" | "Skipped";
  startedAt: string;
  finishedAt: string | null;
  stopRequested: boolean;
  vacancies: number;
  vacanciesDone: number;
  requests: number;
  found: number;
  new: number;
  updated: number;
  analyzed: number;
  fullResumes: number;
  errors: number;
  message: string | null;
  details: RunVacancy[];
};

export type MatchBrief = {
  id: string;
  vacancyId: string;
  vacancyCode: string;
  vacancyTitle: string;
  score: number | null;
  category: string | null;
  completeness: number | null;
  unconfirmed: number | null;
  basis: "short" | "full" | null;
  analysisStatus: "Pending" | "Done" | "Failed" | "Skipped";
  analysisNote: string | null;
  summary: string | null;
  recommendation: string | null;
  review: "New" | "Shortlisted" | "Rejected" | "Added";
  group: MatchGroup | null;
  eligibility: Eligibility | null;
  industryScore: number | null;
  confidence: number | null;
  lastIndustry: string | null;
  whyShort: string | null;
};

export type ProspectRow = {
  id: string;
  name: string | null;
  title: string | null;
  area: string | null;
  experienceMonths: number | null;
  salaryAmount: number | null;
  salaryCurrency: string | null;
  skills: string[];
  status: "New" | "Viewed" | "InBase" | "Dismissed";
  doNotContact: boolean;
  inBase: boolean;
  contactsOpened: boolean;
  firstFoundAt: string;
  hhUpdatedAt: string | null;
  match: MatchBrief | null;
  matches: number;
  /** Статус поиска работы на HH (null — HH не сообщил) и свежесть резюме по настройкам (lib/hh-freshness). */
  jobSearchStatus: string | null;
  freshness: Freshness | null;
  resumeAgeDays: number | null;
};

export type SearchKpis = { total: number; new: number; high: number; awaiting: number; viewed: number; contactsOpened: number; inBase: number };

export type SearchStatus = {
  connected: boolean;
  autoEnabled: boolean;
  lastRunAt: string | null;
  lastSuccessAt: string | null;
  nextRunAt: string | null;
  runningId: string | null;
  aiAllowed: boolean;
  canSearch: boolean | null;
  canViewFound: boolean | null;
  packageLeft: number | null;
  unlimitedApi: boolean;
  viewsLeftApi: number | null;
  accessCheckedAt: string | null;
  minScore: number;
};

export type VacancyOption = { id: string; code: string; title: string; found: number };

export type SearchPage = {
  kpis: SearchKpis;
  status: SearchStatus;
  vacancies: VacancyOption[];
  items: ProspectRow[];
  total: number;
  page: number;
  pageSize: number;
  canManage: boolean;
};

export type Quote = { text: string; verified: boolean };

export type CriterionResult = {
  code: string;
  label: string;
  weight: number;
  status: "met" | "partial" | "not_met" | "not_stated";
  points: number;
  ratio: number;
  confirmed: boolean;
  capped: boolean;
  requirement: string | null;
  candidate: string | null;
  quotes: Quote[];
  missing: string | null;
  comment: string | null;
};

export type RequirementCheck = { requirement: string; status: "confirmed" | "listed" | "unconfirmed" | "mismatch"; quote: string | null; comment: string | null; verified: boolean };

export type SkillCheck = { group: string; name: string; confirmed: boolean };

export type SalaryComparison = { status: "within" | "below" | "above" | "unknown"; candidate: number | null; currency: string | null; from: number | null; to: number | null; difference: number | null };

export type MatchDetails = {
  criteria: CriterionResult[];
  requirements: RequirementCheck[];
  totalExperienceMonths: number | null;
  relevantExperienceMonths: number | null;
  skills: SkillCheck[];
  strengths: string[];
  weaknesses: string[];
  missing: string[];
  unconfirmed: string[];
  mismatches: string[];
  toVerify: string[];
  recommendation: string;
  recommendationText: string | null;
  confidence: number | null;
  hiddenProtected: number;
  full: boolean;
  salary: SalaryComparison;
};

export type ScoreVersion = {
  version: number;
  score: number;
  completeness: number;
  unconfirmed: number;
  basis: string;
  model: string | null;
  createdAt: string;
  group: MatchGroup | null;
  eligibility: Eligibility | null;
  eligibilityReason: string | null;
  industryScore: number | null;
  confidence: number | null;
};

export type MatchView = MatchBrief & {
  vacancyCity: string | null;
  salaryFrom: number | null;
  salaryTo: number | null;
  employment: string | null;
  conditions: string | null;
  details: MatchDetails | null;
  weights: Record<string, number>;
  analyzedAt: string | null;
  model: string | null;
  version: number;
  reviewNote: string | null;
  reviewedAt: string | null;
  applicationId: string | null;
  resumeRowId: string;
  firstFoundAt: string;
  searchRank: number | null;
  history: ScoreVersion[];
  breakdown: Breakdown | null;
  eligibilityReason: string | null;
  decision: "approve" | "reject" | null;
  decisionNote: string | null;
  decisionAt: string | null;
  decisionBy: string | null;
  reviewReason: string | null;
  profile: VacancyProfile | null;
};

export type Job = { company: string | null; position: string | null; start: string | null; end: string | null; description: string | null; industry: string | null; area: string | null };
export type Education = { kind: "primary" | "additional" | "attestation" | "elementary"; name: string | null; organization: string | null; result: string | null; year: number | null };

export type ResumeData = {
  id: string;
  full: boolean;
  title: string | null;
  area: string | null;
  salaryAmount: number | null;
  salaryCurrency: string | null;
  experienceMonths: number | null;
  jobs: Job[];
  educationLevel: string | null;
  education: Education[];
  skills: string[];
  about: string | null;
  languages: string[];
  employments: string[];
  schedules: string[];
  workFormats: string[];
  relocation: string | null;
  relocationAreas: string[];
  businessTrips: string | null;
  professionalRoles: string[];
  driverLicenses: string[];
  certificates: string[];
  createdAt: string | null;
  updatedAt: string | null;
  siteUrl: string | null;
  apiUrl: string | null;
  hiddenFields: string[];
  pdfUrl: string | null;
};

export type ResumeEntry = { id: string; resumeId: string; full: boolean; fullFetchedAt: string | null; firstFoundAt: string; lastSeenAt: string; data: ResumeData; raw: unknown };

export type ProspectContacts = { firstName: string | null; lastName: string | null; middleName: string | null; contacts: { kind: string; value: string | null; verified: boolean }[]; sites: string[]; fullName: string | null };

export type ProspectEvent = { at: string; kind: string; actor: string | null; vacancyCode: string | null; vacancyTitle: string | null; text: string | null };

export type ContactOpening = {
  id: string;
  at: string;
  status: "Confirmed" | "Sending" | "Opened" | "Failed" | "Uncertain" | "Hidden";
  user: string | null;
  prospectId: string | null;
  title: string | null;
  resumeId: string;
  vacancyCode: string | null;
  vacancyTitle: string | null;
  error: string | null;
  completedAt: string | null;
};

export type ContactQuote = {
  prospectId: string;
  title: string | null;
  area: string | null;
  vacancyId: string | null;
  vacancyCode: string | null;
  vacancyTitle: string | null;
  score: number | null;
  recommendation: string | null;
  reason: string | null;
  cost: string;
  packageLeft: number | null;
  unlimitedApi: boolean;
  contactsLeftToday: number;
  partlyHidden: string[];
  canOpen: boolean;
  blocked: string | null;
  alreadyOpened: boolean;
  eligibility: Eligibility | null;
  eligibilityReason: string | null;
  group: MatchGroup | null;
  confidence: number | null;
  resumeUpdatedAt: string | null;
  jobSearchStatus: string | null;
  freshness: Freshness | null;
  maxResumeAgeDays: number;
};

export type ContactResult = { status: "Opened" | "Failed" | "Uncertain"; message: string; contacts: ProspectContacts | null };

export const openingStatusLabel: Record<ContactOpening["status"], string> = {
  Confirmed: "подтверждено HR",
  Sending: "отправляется в HH",
  Opened: "открыты",
  Failed: "не открыты (не списано)",
  Uncertain: "без ответа HH",
  Hidden: "контакты скрыты соискателем",
};

export type ProspectView = {
  id: string;
  status: ProspectRow["status"];
  doNotContact: boolean;
  contactsHidden: boolean;
  candidateId: string | null;
  firstFoundAt: string;
  lastSeenAt: string;
  firstViewedAt: string | null;
  contacts: ProspectContacts | null;
  contactsOpenedAt: string | null;
  contactsOpenedBy: string | null;
  resumes: ResumeEntry[];
  matches: MatchView[];
  events: ProspectEvent[];
  openVacancies: VacancyOption[];
  canManage: boolean;
  aiAllowed: boolean;
  canViewFound: boolean | null;
  fullLeftToday: number;
  contactsLeftToday: number;
  canOpenContacts: boolean;
  opening: ContactOpening | null;
  hhUpdatedAt: string | null;
  jobSearchStatus: string | null;
  freshness: Freshness | null;
  /** Почему платные контакты не откроются (резюме устарело, не ищет работу) — null, если свежее. */
  freshnessReason: string | null;
  resumeAgeDays: number | null;
  maxResumeAgeDays: number;
};

export type ProspectFilters = {
  vacancyId?: string;
  minScore?: number;
  minExperience?: number;
  city?: string;
  salaryFrom?: number;
  salaryTo?: number;
  foundFrom?: string;
  status?: string;
  sort?: string;
  page?: number;
  group?: string;
  eligibility?: string;
};

// ---------- Отраслевой анализ (Match Score, допуск к платным контактам) ----------

export type MatchGroup = "A" | "B" | "C" | "D";
export type Eligibility = "eligible" | "needs_review" | "not_eligible" | "insufficient_data" | "already_unlocked";

export type Evidence = { source: string; text: string; verified: boolean };
export type ProfileTag = { code: string; label: string; evidence: Evidence[] };
export type MatchReason = { template: string; params: Record<string, string>; text: string };

export type CandidateJobProfile = {
  index: number;
  company: string | null;
  position: string | null;
  start: string | null;
  end: string | null;
  months: number | null;
  role: string;
  products: ProfileTag[];
  channels: ProfileTag[];
  model: string | null;
  duties: string[];
  teamSize: number | null;
  management: Evidence[];
  results: Evidence[];
  hhIndustry: string | null;
  area: string | null;
  recent: boolean;
  hasDescription: boolean;
};

export type CandidateIndustryProfile = {
  jobs: CandidateJobProfile[];
  lastIndustry: string | null;
  products: string[];
  channels: string[];
  models: string[];
  salesType: string | null;
  managementMonths: number;
  maxTeamSize: number | null;
  skills: string[];
  skillEvidence: Evidence[];
  results: Evidence[];
  full: boolean;
  unknown: string[];
};

export type CriterionScore = {
  code: string;
  label: string;
  weight: number;
  state: "scored" | "unknown" | "na";
  ratio: number | null;
  points: number;
  source: string;
  strength: number;
  evidence: Evidence[];
  note: string | null;
};

export type IndustryCompatibility = {
  score: number | null;
  products: number | null;
  channels: number | null;
  model: number | null;
  level: string;
  adaptation: string;
  relevantMonths: number;
  knockOut: boolean;
};

export type MatchThresholds = { highly: number; recommended: number; review: number; minConfidence: number };

export type Breakdown = {
  score: number;
  group: MatchGroup;
  confidence: number;
  industryMatch: number | null;
  skillsMatch: number | null;
  experienceMatch: number | null;
  dutiesMatch: number | null;
  managementMatch: number | null;
  channelMatch: number | null;
  criteria: CriterionScore[];
  industry: IndustryCompatibility;
  candidate: CandidateIndustryProfile;
  why: MatchReason[];
  strengths: MatchReason[];
  gaps: MatchReason[];
  lowReasons: MatchReason[];
  eligibility: Eligibility;
  eligibilityReason: MatchReason;
  basis: "ai" | "rules";
  engineVersion: number;
  thresholds: MatchThresholds;
};

export type VacancyProfile = {
  role: string;
  title: string;
  department: string | null;
  products: string[];
  channels: string[];
  model: string | null;
  salesType: string | null;
  audience: string | null;
  geography: string | null;
  duties: string[];
  mustSkills: string[];
  skillTerms: string[];
  preferredExperience: string[];
  managementRequired: boolean;
  requiredMonths: number;
  technical: string[];
  critical: string[];
  origin: string;
  weights: Record<string, number>;
  evidence: Evidence[];
};

export type ProfileInput = {
  role?: string;
  products?: string[];
  channels?: string[];
  model?: string;
  managementRequired?: boolean;
  requiredMonths?: number;
  duties?: string[];
  mustSkills?: string[];
  critical?: string[];
};

export type TaxonomyItem = { code: string; label: string; group: string };
export type Taxonomy = { roles: TaxonomyItem[]; products: TaxonomyItem[]; channels: TaxonomyItem[]; models: TaxonomyItem[]; duties: TaxonomyItem[]; skills: TaxonomyItem[] };
export type CompanyProfile = { products: string[]; channels: string[]; model: string | null };

export type FeedbackGroup = { group: MatchGroup; label: string; total: number; shortlisted: number; rejected: number; added: number; interview: number; offer: number; hired: number };
export type FeedbackCount = { code: string; label: string; count: number };
export type Feedback = { vacancyId: string | null; groups: FeedbackGroup[]; reasons: FeedbackCount[]; eligibility: FeedbackCount[]; suggestions: MatchReason[] };

export const groupLabel: Record<MatchGroup, string> = { A: "Highly Recommended", B: "Recommended", C: "Needs Review", D: "Low Match" };
export const groupHint: Record<MatchGroup, string> = {
  A: "сильное профессиональное и отраслевое соответствие",
  B: "подходит, есть отдельные пробелы",
  C: "нужно дополнительное изучение HR",
  D: "низкая совместимость — платные контакты не предлагаются",
};
export const groupTone: Record<MatchGroup, Tone> = { A: "ok", B: "accent", C: "warn", D: "bad" };

export const eligibilityLabel: Record<Eligibility, string> = {
  eligible: "можно рассматривать открытие контакта",
  needs_review: "нужна проверка HR",
  not_eligible: "низкое соответствие — не открывать",
  insufficient_data: "недостаточно данных для оценки",
  already_unlocked: "контакт уже открыт",
};
export const eligibilityShort: Record<Eligibility, string> = {
  eligible: "Допущен",
  needs_review: "Проверка HR",
  not_eligible: "Не открывать",
  insufficient_data: "Мало данных",
  already_unlocked: "Контакт открыт",
};
export const eligibilityTone: Record<Eligibility, Tone> = { eligible: "ok", needs_review: "warn", not_eligible: "bad", insufficient_data: "neutral", already_unlocked: "accent" };

export const criterionStateLabel: Record<CriterionScore["state"], string> = { scored: "оценено", unknown: "нет данных", na: "не требуется" };

export const evidenceSourceLabel: Record<string, string> = {
  vacancy: "вакансия",
  company: "профиль компании",
  position: "должность",
  hh_industry: "отрасль компании (HH)",
  description: "обязанности",
  skills: "навыки",
  about: "о себе",
  ai: "AI, цитата из резюме",
  hh: "данные HH",
  hr: "HR",
};

export const profileOriginLabel: Record<string, string> = {
  rules: "по тексту вакансии",
  ai: "составлен AI по описанию",
  hr: "уточнён HR",
  auto: "по тексту вакансии (AI не дал профиль)",
};

export const reviewReasonLabel: Record<string, string> = {
  industry: "не та отрасль или модель продаж",
  skills: "не хватает навыков",
  experience: "мало опыта",
  management: "нет управленческого опыта",
  salary: "зарплатные ожидания",
  location: "город",
  other: "другое",
};

export const industryLevelLabel: Record<string, string> = { very_high: "очень высокая", high: "высокая", medium: "средняя", low: "низкая", unknown: "не определена" };

// ---------- Подписи и цвета ----------

/** Категория процента: 90–100 очень высокое, 75–89 высокое, 60–74 среднее, ниже — низкое. */
export const categoryOf = (score: number | null) => (score == null ? null : score >= 90 ? "very_high" : score >= 75 ? "high" : score >= 60 ? "medium" : "low");

export const categoryLabel: Record<string, string> = {
  very_high: "очень высокое соответствие",
  high: "высокое соответствие",
  medium: "среднее соответствие",
  low: "низкое соответствие",
};

export type Tone = "ok" | "accent" | "warn" | "bad" | "neutral";

export const scoreTone = (score: number | null): Tone =>
  score == null ? "neutral" : score >= 90 ? "ok" : score >= 75 ? "accent" : score >= 60 ? "warn" : "bad";

export const toneText: Record<Tone, string> = { ok: "text-ok", accent: "text-accent-strong", warn: "text-warn", bad: "text-bad", neutral: "text-ink-3" };
export const toneSoft: Record<Tone, string> = {
  ok: "bg-ok-soft text-ok",
  accent: "bg-accent-soft text-accent-strong",
  warn: "bg-warn-soft text-warn",
  bad: "bg-bad-soft text-bad",
  neutral: "bg-muted text-ink-2",
};
export const toneStroke: Record<Tone, string> = {
  ok: "var(--color-ok)",
  accent: "var(--color-accent)",
  warn: "var(--color-warn)",
  bad: "var(--color-bad)",
  neutral: "var(--color-ink-4)",
};

export const recommendationLabel: Record<string, string> = {
  pass_to_hr: "передать HR",
  additional_check: "нужна дополнительная проверка",
  insufficient_info: "недостаточно информации",
  not_recommended: "низкое соответствие",
};

export const recommendationTone: Record<string, Tone> = { pass_to_hr: "ok", additional_check: "warn", insufficient_info: "neutral", not_recommended: "bad" };

export const criterionStatusLabel: Record<CriterionResult["status"], string> = {
  met: "подтверждено",
  partial: "частично",
  not_met: "не соответствует",
  not_stated: "не указано в резюме",
};

export const requirementStatusLabel: Record<RequirementCheck["status"], string> = {
  confirmed: "подтверждено опытом",
  listed: "только перечислено",
  unconfirmed: "нет сведений",
  mismatch: "не соответствует",
};

export const requirementTone: Record<RequirementCheck["status"], Tone> = { confirmed: "ok", listed: "accent", unconfirmed: "neutral", mismatch: "bad" };

export const skillGroupLabel: Record<string, string> = {
  professional: "Профессиональные навыки",
  technical: "Технические навыки",
  tools: "Программы и инструменты",
  languages: "Языки",
  other: "Дополнительные компетенции",
};

export const prospectStatusLabel: Record<ProspectRow["status"], string> = { New: "новый", Viewed: "просмотрен", InBase: "в базе OneBase", Dismissed: "скрыт" };

export const reviewLabel: Record<MatchBrief["review"], string> = { New: "ждёт решения HR", Shortlisted: "отобран для проверки", Rejected: "не подходит", Added: "в воронке подбора" };

export const analysisLabel: Record<MatchBrief["analysisStatus"], string> = { Pending: "ждёт AI-анализа", Done: "оценено", Failed: "анализ не выполнен", Skipped: "AI-анализ пропущен" };

export const runStatusLabel: Record<SearchRun["status"], string> = { Running: "идёт", Done: "готово", Failed: "остановлен с ошибкой", Stopped: "остановлен HR", Skipped: "пропущен" };

export const queryOriginLabel: Record<string, string> = { ai: "составлен AI по описанию", rules: "по названию и городу", hr: "задан HR" };

export const eventLabel: Record<string, string> = {
  found: "найден",
  resume_added: "ещё одно резюме",
  resume_updated: "резюме обновилось",
  analyzed: "AI-оценка",
  rescored: "пересчёт по весам",
  analysis_requested: "запрошен анализ",
  notified: "уведомление HR",
  viewed: "открыл карточку",
  full_loaded: "полное резюме",
  contacts_opened: "контакты открыты",
  contacts_failed: "контакты не открыты",
  review: "решение HR",
  comment: "комментарий",
  added_to_base: "добавлен в базу",
  vacancy_added: "оценка для вакансии",
  dismissed: "скрыт",
  restored: "возвращён",
  eligibility: "допуск к контактам",
  eligibility_review: "ручная проверка HR",
};

/** «4 г. 2 мес.»; нет — «—». */
export const experienceText = (months: number | null | undefined) => {
  if (months == null) return "—";
  const y = Math.floor(months / 12);
  const m = months % 12;
  return y > 0 ? (m > 0 ? `${y} г. ${m} мес.` : `${y} г.`) : `${m} мес.`;
};

export const money = (amount: number | null | undefined, currency?: string | null) =>
  amount == null ? "—" : `${amount.toLocaleString("ru-RU")} ${currency === "UZS" || !currency ? "сум" : currency}`;

/** Продолжительность работы по датам начала и окончания (окончания нет — по сегодня). */
export const duration = (start: string | null, end: string | null) => {
  if (!start) return null;
  const s = new Date(start);
  const e = end ? new Date(end) : new Date();
  const months = (e.getFullYear() - s.getFullYear()) * 12 + e.getMonth() - s.getMonth() + 1;
  return months > 0 ? experienceText(months) : null;
};

export const monthYear = (date: string | null) => (date ? new Date(date).toLocaleDateString("ru-RU", { month: "short", year: "numeric" }) : null);

// ---------- API ----------

const base = "hr/recruitment/hh-search";
const send = (method: string, data?: unknown): RequestInit => ({ method, body: JSON.stringify(data ?? {}) });

const qs = (f: ProspectFilters) => {
  const p = new URLSearchParams();
  for (const [k, v] of Object.entries(f)) if (v !== undefined && v !== null && v !== "") p.set(k, String(v));
  const s = p.toString();
  return s ? `?${s}` : "";
};

export const hhSearchApi = {
  list: (f: ProspectFilters) => bff<SearchPage>(`${base}/prospects${qs(f)}`),
  prospect: (id: string) => bff<ProspectView>(`${base}/prospects/${id}`),
  review: (id: string, matchId: string, review: string, note: string | null, reason?: string | null) =>
    bff<ProspectView>(`${base}/prospects/${id}/review`, send("POST", { matchId, review, note, reason: reason ?? null })),
  eligibility: (matchId: string, decision: "approve" | "reject" | "reset", note: string | null) =>
    bff<{ id: string; eligibility: Eligibility; eligibilityReason: string | null }>(`${base}/matches/${matchId}/eligibility`, send("POST", { decision, note })),
  feedback: (vacancyId: string | null) => bff<Feedback>(`${base}/feedback${vacancyId ? `?vacancyId=${vacancyId}` : ""}`),
  taxonomy: () => bff<Taxonomy>(`${base}/taxonomy`),
  buildProfile: (vacancyId: string) => bff<VacancySearch[]>(`${base}/vacancies/${vacancyId}/profile`, send("POST")),
  comment: (id: string, text: string) => bff<ProspectView>(`${base}/prospects/${id}/comment`, send("POST", { text })),
  dismiss: (id: string, dismiss: boolean) => bff<ProspectView>(`${base}/prospects/${id}/dismiss`, send("POST", { dismiss })),
  full: (id: string, resumeRowId: string) => bff<ProspectView>(`${base}/prospects/${id}/full`, send("POST", { resumeRowId })),
  addToBase: (id: string, vacancyId: string | null) => bff<{ candidateId: string }>(`${base}/prospects/${id}/add-to-base`, send("POST", { vacancyId })),
  contactsQuote: (id: string, vacancyId: string | null) => bff<ContactQuote>(`${base}/prospects/${id}/contacts/quote${vacancyId ? `?vacancyId=${vacancyId}` : ""}`),
  openContacts: (id: string, vacancyId: string | null) => bff<ContactResult>(`${base}/prospects/${id}/contacts/open`, send("POST", { vacancyId })),
  checkContacts: (id: string) => bff<ContactResult>(`${base}/prospects/${id}/contacts/check`, send("POST")),
  openings: () => bff<ContactOpening[]>(`${base}/contact-openings?take=50`),
  analyze: (matchId: string) => bff<void>(`${base}/matches/${matchId}/analyze`, send("POST")),
  addVacancy: (id: string, vacancyId: string) => bff<{ matchId: string }>(`${base}/prospects/${id}/matches`, send("POST", { vacancyId })),
  settings: () => bff<SearchSettings>(`${base}/settings`),
  saveSettings: (input: SettingsInput) => bff<SearchSettings>(`${base}/settings`, send("PUT", input)),
  vacancies: () => bff<VacancySearch[]>(`${base}/vacancies`),
  saveVacancy: (
    id: string,
    input: {
      enabled?: boolean;
      priority?: boolean;
      weights?: Record<string, number>;
      minScore?: number | null;
      clearMinScore?: boolean;
      query?: ResumeQuery;
      resetQuery?: boolean;
      thresholds?: MatchThresholds;
      resetThresholds?: boolean;
      profile?: ProfileInput;
      resetProfile?: boolean;
    },
  ) =>
    bff<VacancySearch[]>(`${base}/vacancies/${id}`, send("PUT", input)),
  run: (vacancyId: string | null) => bff<SearchRun>(`${base}/runs`, send("POST", { vacancyId })),
  runs: () => bff<SearchRun[]>(`${base}/runs?take=20`),
  stop: (id: string) => bff<SearchRun>(`${base}/runs/${id}/stop`, send("POST")),
};
