import { bff } from "@/lib/bff";

/** AI-вопросы вакансии и AI-интервью кандидата (HR → Подбор). */

export type QuestionCategory = "general" | "professional" | "situational" | "technical" | "behavioral" | "management";

export const QUESTION_CATEGORIES: QuestionCategory[] = ["general", "professional", "situational", "technical", "behavioral", "management"];

export const categoryLabel: Record<string, string> = {
  general: "Общие",
  professional: "Профессиональные",
  situational: "Практические ситуации",
  technical: "Технические",
  behavioral: "Поведенческие",
  management: "Управленческие",
  clarifying: "Уточняющие",
};

export const difficultyLabel: Record<string, string> = { basic: "базовая", standard: "средняя", advanced: "высокая", auto: "по уровню" };
export const levelLabel: Record<string, string> = { auto: "определить по описанию", junior: "Junior", middle: "Middle", senior: "Senior", lead: "Lead" };
export const modeLabel: Record<string, string> = { on: "всегда", off: "нет", auto: "если относится" };
export const originLabel: Record<string, string> = { ai: "AI", hr: "HR", "ai+hr": "AI + HR" };
export const versionStatusLabel: Record<string, string> = { Active: "действующая", Archived: "архив", Failed: "ошибка", Generating: "генерируется" };

export const recommendationTone: Record<string, string> = {
  pass_to_hr: "bg-ok-soft text-ok",
  additional_check: "bg-warn-soft text-warn",
  insufficient_info: "bg-muted text-ink-2",
};

export type AiQuestion = {
  id: string;
  code: string;
  order: number;
  category: QuestionCategory;
  categoryLabel: string;
  competency: string;
  text: string;
  difficulty: string;
  expected: string | null;
  origin: string;
  approved: boolean;
};

export type CompetencyProfile = {
  level?: string | null;
  summary?: string | null;
  keyTasks?: string[];
  competencies?: string[];
  mandatorySkills?: string[];
  optionalSkills?: string[];
  practicalKnowledge?: string[];
  experience?: string | null;
  communication?: string[];
  management?: string[];
  technical?: boolean;
  managerial?: boolean;
};

export type AiQuestionSet = {
  id: string;
  version: number;
  status: string;
  origin: string;
  createdAt: string;
  createdBy: string | null;
  note: string | null;
  model: string | null;
  error: string | null;
  profile: CompetencyProfile | null;
  questions: AiQuestion[];
  answers: number;
};

export type AiQuestionSettings = {
  level: string;
  difficulty: string;
  counts: Record<QuestionCategory, number>;
  categories: Record<QuestionCategory, "on" | "off" | "auto">;
  chatBudget: number;
  autoGenerate: boolean;
};

export type AiQuestionsView = {
  vacancyId: string;
  settings: AiQuestionSettings;
  active: AiQuestionSet | null;
  versions: { id: string; version: number; status: string; origin: string; createdAt: string; questions: number; answers: number; note: string | null; error: string | null }[];
  outdated: boolean;
  generating: boolean;
  lastError: string | null;
  hasSubstance: boolean;
  canManage: boolean;
};

export type QuestionInput = {
  category: QuestionCategory;
  competency: string | null;
  text: string;
  difficulty: string | null;
  expected: string | null;
  approved: boolean;
  origin: string | null;
};

export type AiInterviewItem = {
  id: string;
  code: string | null;
  category: string;
  categoryLabel: string;
  competency: string | null;
  question: string;
  status: "asked" | "answered" | "skipped";
  askedAt: string;
  answer: string | null;
  answeredAt: string | null;
  score: number | null;
  scoreLabel: string | null;
  rationale: string | null;
  confirmed: string[];
  gaps: string[];
  needsFollowUp: boolean;
  language: string | null;
  parentItemId: string | null;
};

export type AiInterviewReport = {
  id: string;
  createdAt: string;
  trigger: string;
  asked: number;
  answered: number;
  average: number | null;
  categoryScores: Record<string, number>;
  strong: string[];
  gaps: string[];
  toVerify: string[];
  summary: { experience: string | null; skills: string[]; strengths: string[]; weaknesses: string[]; salary: string | null; fit: string | null } | null;
  recommendation: string;
  recommendationLabel: string;
  error: string | null;
};

export type AiInterviewApplication = {
  applicationId: string;
  vacancyId: string;
  vacancyCode: string;
  vacancyTitle: string;
  setVersion: number | null;
  budget: number;
  items: AiInterviewItem[];
  report: AiInterviewReport | null;
  reportPending: boolean;
};

export type AiInterviewView = { candidateId: string; applications: AiInterviewApplication[]; canManage: boolean };

/** Оценка 0–10 по шкале ТЗ: цвет плашки. */
export const scoreTone = (score: number) =>
  score <= 3 ? "bg-bad-soft text-bad" : score <= 5 ? "bg-warn-soft text-warn" : score <= 7 ? "bg-muted text-ink-2" : "bg-ok-soft text-ok";

const base = "hr/recruitment";
const post = (body?: unknown): RequestInit => ({ method: "POST", body: JSON.stringify(body ?? {}) });

export const aiQuestionsApi = {
  view: (vacancyId: string) => bff<AiQuestionsView>(`${base}/vacancies/${vacancyId}/ai-questions`),
  version: (vacancyId: string, setId: string) => bff<AiQuestionSet>(`${base}/vacancies/${vacancyId}/ai-questions/versions/${setId}`),
  settings: (vacancyId: string, input: Partial<AiQuestionSettings>) =>
    bff<AiQuestionsView>(`${base}/vacancies/${vacancyId}/ai-questions/settings`, { method: "PUT", body: JSON.stringify(input) }),
  generate: (vacancyId: string) => bff<AiQuestionsView>(`${base}/vacancies/${vacancyId}/ai-questions/generate`, post()),
  save: (vacancyId: string, questions: QuestionInput[], note: string | null, basedOnSetId: string | null) =>
    bff<AiQuestionsView>(`${base}/vacancies/${vacancyId}/ai-questions`, post({ questions, note, basedOnSetId })),
  activate: (vacancyId: string, setId: string) => bff<AiQuestionsView>(`${base}/vacancies/${vacancyId}/ai-questions/versions/${setId}/activate`, post()),
  interview: (candidateId: string) => bff<AiInterviewView>(`${base}/candidates/${candidateId}/ai-interview`),
  report: (applicationId: string) => bff<AiInterviewView>(`${base}/applications/${applicationId}/ai-interview/report`, post()),
};
