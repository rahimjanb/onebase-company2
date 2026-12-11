"use client";

import { useEffect, useState } from "react";
import { Check, Loader2, Pencil, Plus, RefreshCw, Sparkles, Trash2 } from "lucide-react";
import { button, danger, field, primary } from "@/components/ai/form";
import { Badge, Card, ErrorText, Label, textarea, useAction } from "@/components/recruitment/ui";
import { useT } from "@/i18n/client";
import {
  aiQuestionsApi,
  categoryLabel,
  difficultyLabel,
  levelLabel,
  modeLabel,
  originLabel,
  QUESTION_CATEGORIES,
  versionStatusLabel,
  type AiQuestion,
  type AiQuestionSet,
  type AiQuestionsView,
  type QuestionCategory,
  type QuestionInput,
} from "@/lib/ai-questions";
import { when } from "@/lib/recruitment";

/** Вкладки страницы (вакансия, кандидат): кнопки как у остальных переключателей подбора. */
export function PageTabs({ tabs, current, onChange }: { tabs: [string, string][]; current: string; onChange: (key: string) => void }) {
  const t = useT();
  return (
    <div className="flex flex-wrap gap-1.5" role="tablist">
      {tabs.map(([key, label]) => (
        <button key={key} role="tab" aria-selected={current === key} className={current === key ? primary : button} onClick={() => onChange(key)}>
          {t(label)}
        </button>
      ))}
    </div>
  );
}

type DraftQuestion = QuestionInput & { key: string };

const toDraft = (q: AiQuestion): DraftQuestion => ({
  key: q.id,
  category: q.category,
  competency: q.competency,
  text: q.text,
  difficulty: q.difficulty,
  expected: q.expected,
  approved: q.approved,
  origin: q.origin,
});

/**
 * Вкладка «AI-вопросы» вакансии: профиль должности из анализа описания, действующий набор вопросов по категориям, правка HR (новая версия),
 * новая генерация (в очереди — статус обновляется сам), настройки (уровень, сложность, количество, категории, вопросов в переписке), версии.
 */
export function AiQuestionsTab({ vacancyId }: { vacancyId: string }) {
  const t = useT();
  const [view, setView] = useState<AiQuestionsView | null>(null);
  const [draft, setDraft] = useState<DraftQuestion[] | null>(null);
  const [note, setNote] = useState("");
  const [settingsOpen, setSettingsOpen] = useState(false);
  const [opened, setOpened] = useState<AiQuestionSet | null>(null);
  const { busy, error, run } = useAction();

  useEffect(() => {
    run("load", async () => setView(await aiQuestionsApi.view(vacancyId)));
  }, [vacancyId]); // eslint-disable-line react-hooks/exhaustive-deps

  // Генерация идёт в очереди — обновлять, пока не закончится.
  useEffect(() => {
    if (!view?.generating) return;
    const timer = setInterval(() => {
      aiQuestionsApi.view(vacancyId).then(setView, () => undefined);
    }, 4000);
    return () => clearInterval(timer);
  }, [view?.generating, vacancyId]);

  if (!view) return error ? <ErrorText error={error} /> : <p className="text-sm text-ink-3">{t("Загрузка…")}</p>;
  const act = (what: string, action: () => Promise<AiQuestionsView>) => run(what, async () => setView(await action()));
  const active = view.active;
  const manage = view.canManage;

  return (
    <div className="space-y-4">
      <Card
        title="AI-вопросы для отбора"
        actions={
          manage &&
          !draft && (
            <div className="flex flex-wrap gap-2">
              {active && (
                <button className={button} disabled={!!busy || view.generating} onClick={() => setDraft(active.questions.map(toDraft))}>
                  <Pencil className="size-4" />
                  {t("Изменить")}
                </button>
              )}
              <button className={primary} disabled={!!busy || view.generating} onClick={() => act("generate", () => aiQuestionsApi.generate(vacancyId))}>
                {view.generating ? <Loader2 className="size-4 animate-spin" /> : <Sparkles className="size-4" />}
                {view.generating ? t("Генерируется…") : active ? t("Сгенерировать новый набор") : t("Сгенерировать вопросы")}
              </button>
            </div>
          )
        }
      >
        {active ? (
          <p className="text-sm text-ink-2">
            {t("Версия {v} · {origin} · {date}", { v: active.version, origin: t(originLabel[active.origin] ?? active.origin), date: when(active.createdAt) })}
            {active.createdBy ? ` · ${active.createdBy}` : ""}
            {active.answers > 0 ? ` · ${t("ответов кандидатов: {n}", { n: active.answers })}` : ""}
          </p>
        ) : view.generating ? (
          <p className="text-sm text-ink-2">{t("AI анализирует описание вакансии и составляет вопросы — это займёт до минуты.")}</p>
        ) : (
          <p className="text-sm text-ink-3">
            {view.hasSubstance
              ? t("Набора вопросов ещё нет.")
              : t("Добавьте в вакансию описание обязанностей или требования — по ним AI составит вопросы. Можно сгенерировать и по одному названию.")}
          </p>
        )}
        {active?.note && <p className="mt-1 text-xs text-ink-3">{active.note}</p>}
        {view.outdated && !view.generating && (
          <p className="mt-3 rounded-lg bg-warn-soft px-3 py-2 text-sm text-warn">
            {t("Описание вакансии или настройки изменились после этой версии. Сгенерируйте новый набор — прежняя версия и ответы кандидатов сохранятся.")}
          </p>
        )}
        {view.lastError && !view.generating && <p className="mt-3 rounded-lg bg-bad-soft px-3 py-2 text-sm text-bad">{view.lastError}</p>}
        <ErrorText error={error} />
      </Card>

      {active?.profile && !draft && <ProfileCard set={active} />}

      {draft ? (
        <DraftEditor
          draft={draft}
          setDraft={setDraft}
          note={note}
          setNote={setNote}
          busy={!!busy}
          onCancel={() => setDraft(null)}
          onSave={() =>
            act("save", async () => {
              const next = await aiQuestionsApi.save(
                vacancyId,
                draft.map(({ key: _key, ...q }) => q),
                note || null,
                active?.id ?? null,
              );
              setDraft(null);
              setNote("");
              return next;
            })
          }
        />
      ) : (
        active && <QuestionList questions={active.questions} />
      )}

      <Card
        title="Настройки"
        actions={
          manage && (
            <button className={button} onClick={() => setSettingsOpen(!settingsOpen)}>
              {settingsOpen ? t("Свернуть") : t("Изменить")}
            </button>
          )
        }
      >
        {settingsOpen ? (
          <SettingsForm view={view} busy={!!busy} onSave={(input) => act("settings", async () => { const next = await aiQuestionsApi.settings(vacancyId, input); setSettingsOpen(false); return next; })} />
        ) : (
          <dl className="grid gap-x-6 gap-y-1.5 text-sm sm:grid-cols-[auto_1fr]">
            <dt className="text-ink-3">{t("Уровень должности")}</dt>
            <dd>{t(levelLabel[view.settings.level] ?? view.settings.level)}</dd>
            <dt className="text-ink-3">{t("Сложность")}</dt>
            <dd>{t(difficultyLabel[view.settings.difficulty] ?? view.settings.difficulty)}</dd>
            <dt className="text-ink-3">{t("Вопросов по категориям")}</dt>
            <dd>
              {QUESTION_CATEGORIES.filter((c) => view.settings.categories[c] !== "off")
                .map((c) => `${t(categoryLabel[c])}: ${view.settings.counts[c]}${view.settings.categories[c] === "auto" ? ` (${t("если относится")})` : ""}`)
                .join(" · ")}
            </dd>
            <dt className="text-ink-3">{t("В переписке")}</dt>
            <dd>{t("до {n} вопросов из набора — остальные в отчёт «проверить на собеседовании»", { n: view.settings.chatBudget })}</dd>
            <dt className="text-ink-3">{t("Автоматически")}</dt>
            <dd>{view.settings.autoGenerate ? t("набор создаётся сам при создании и открытии вакансии") : t("только по кнопке")}</dd>
          </dl>
        )}
      </Card>

      {view.versions.length > 0 && (
        <Card title="Версии">
          <ul className="divide-y divide-line text-sm">
            {view.versions.map((r) => (
              <li key={r.id} className="flex flex-wrap items-center justify-between gap-2 py-2">
                <div className="min-w-0">
                  <span className="font-medium text-ink">{t("Версия {v}", { v: r.version })}</span>{" "}
                  <Badge className={r.status === "Active" ? "bg-ok-soft text-ok" : r.status === "Failed" ? "bg-bad-soft text-bad" : "bg-muted text-ink-2"}>
                    {t(versionStatusLabel[r.status] ?? r.status)}
                  </Badge>
                  <p className="text-xs text-ink-3">
                    {[when(r.createdAt), t(originLabel[r.origin] ?? r.origin), r.status !== "Failed" ? t("вопросов: {n}", { n: r.questions }) : null,
                      r.answers > 0 ? t("ответов: {n}", { n: r.answers }) : null, r.error ?? r.note].filter(Boolean).join(" · ")}
                  </p>
                </div>
                {r.status === "Archived" && (
                  <span className="flex gap-2">
                    <button className={button} disabled={!!busy} onClick={() => run("version", async () => setOpened(await aiQuestionsApi.version(vacancyId, r.id)))}>
                      {t("Открыть")}
                    </button>
                    {manage && (
                      <button className={button} disabled={!!busy} onClick={() => act("activate", () => aiQuestionsApi.activate(vacancyId, r.id))}>
                        {t("Сделать действующей")}
                      </button>
                    )}
                  </span>
                )}
              </li>
            ))}
          </ul>
          {opened && (
            <div className="mt-3 border-t border-line pt-3">
              <div className="mb-2 flex items-center justify-between">
                <p className="text-sm font-semibold text-ink">{t("Версия {v}", { v: opened.version })}</p>
                <button className={button} onClick={() => setOpened(null)}>
                  {t("Закрыть")}
                </button>
              </div>
              <QuestionList questions={opened.questions} plain />
            </div>
          )}
        </Card>
      )}
    </div>
  );
}

function ProfileCard({ set }: { set: AiQuestionSet }) {
  const t = useT();
  const p = set.profile!;
  const rows: [string, string | null | undefined][] = [
    ["Уровень", p.level ? (levelLabel[p.level] ?? p.level) : null],
    ["О должности", p.summary],
    ["Ключевые задачи", p.keyTasks?.join("; ")],
    ["Обязательные навыки", p.mandatorySkills?.join("; ")],
    ["Дополнительные навыки", p.optionalSkills?.join("; ")],
    ["Практические знания", p.practicalKnowledge?.join("; ")],
    ["Опыт", p.experience],
    ["Коммуникация", p.communication?.join("; ")],
    ["Управление", p.management?.join("; ")],
  ];
  return (
    <Card title="Профиль компетенций">
      <dl className="grid gap-x-6 gap-y-1.5 text-sm sm:grid-cols-[auto_1fr]">
        {rows
          .filter(([, value]) => value)
          .map(([label, value]) => (
            <div key={label} className="contents">
              <dt className="text-ink-3">{t(label)}</dt>
              <dd className="text-ink">{value}</dd>
            </div>
          ))}
      </dl>
    </Card>
  );
}

function QuestionList({ questions, plain = false }: { questions: AiQuestion[]; plain?: boolean }) {
  const t = useT();
  const groups = QUESTION_CATEGORIES.map((c) => [c, questions.filter((q) => q.category === c)] as const).filter(([, list]) => list.length > 0);
  const body = (
    <div className="space-y-4">
      {groups.map(([category, list]) => (
        <section key={category}>
          <h3 className="text-sm font-semibold text-ink">
            {t(categoryLabel[category])} <span className="font-normal text-ink-3">· {list.length}</span>
          </h3>
          <ol className="mt-1.5 space-y-2">
            {list.map((q) => (
              <li key={q.id} className="rounded-lg border border-line px-3 py-2">
                <p className="text-sm text-ink">
                  <span className="mr-1.5 font-mono text-[11px] text-ink-3">{q.code}</span>
                  {q.text}
                </p>
                <p className="mt-0.5 text-xs text-ink-3">
                  {[q.competency, t(difficultyLabel[q.difficulty] ?? q.difficulty), t(originLabel[q.origin] ?? q.origin)].join(" · ")}
                  {q.approved && (
                    <span className="ml-1.5 inline-flex items-center gap-0.5 text-ok">
                      <Check className="size-3" />
                      {t("утверждён")}
                    </span>
                  )}
                </p>
                {q.expected && <p className="mt-0.5 text-xs text-ink-2">{t("Хороший ответ")}: {q.expected}</p>}
              </li>
            ))}
          </ol>
        </section>
      ))}
    </div>
  );
  return plain ? body : <Card title="Вопросы">{body}</Card>;
}

function DraftEditor({
  draft,
  setDraft,
  note,
  setNote,
  busy,
  onCancel,
  onSave,
}: {
  draft: DraftQuestion[];
  setDraft: (d: DraftQuestion[]) => void;
  note: string;
  setNote: (n: string) => void;
  busy: boolean;
  onCancel: () => void;
  onSave: () => void;
}) {
  const t = useT();
  const update = (key: string, patch: Partial<DraftQuestion>) => setDraft(draft.map((q) => (q.key === key ? { ...q, ...patch } : q)));
  return (
    <Card title="Правка набора — сохранится новой версией">
      <ol className="space-y-3">
        {draft.map((q, i) => (
          <li key={q.key} className="rounded-lg border border-line p-3">
            <div className="flex flex-wrap items-center gap-2">
              <span className="font-mono text-[11px] text-ink-3">{i + 1}</span>
              <select aria-label={t("Категория")} className={`${field} w-auto`} value={q.category} onChange={(e) => update(q.key, { category: e.target.value as QuestionCategory })}>
                {QUESTION_CATEGORIES.map((c) => (
                  <option key={c} value={c}>
                    {t(categoryLabel[c])}
                  </option>
                ))}
              </select>
              <select aria-label={t("Сложность")} className={`${field} w-auto`} value={q.difficulty ?? "standard"} onChange={(e) => update(q.key, { difficulty: e.target.value })}>
                {["basic", "standard", "advanced"].map((d) => (
                  <option key={d} value={d}>
                    {t(difficultyLabel[d])}
                  </option>
                ))}
              </select>
              <label className="flex items-center gap-1.5 text-sm text-ink-2">
                <input type="checkbox" checked={q.approved} onChange={(e) => update(q.key, { approved: e.target.checked })} />
                {t("утверждён (сохранится при новой генерации)")}
              </label>
              <button className={`${danger} ml-auto`} aria-label={t("Удалить вопрос")} onClick={() => setDraft(draft.filter((x) => x.key !== q.key))}>
                <Trash2 className="size-4" />
              </button>
            </div>
            <textarea className={`${textarea} mt-2`} aria-label={t("Вопрос")} value={q.text} onChange={(e) => update(q.key, { text: e.target.value })} />
            <div className="mt-2 grid gap-2 sm:grid-cols-2">
              <input className={field} placeholder={t("Компетенция")} value={q.competency ?? ""} onChange={(e) => update(q.key, { competency: e.target.value })} />
              <input className={field} placeholder={t("Хороший ответ (для оценки)")} value={q.expected ?? ""} onChange={(e) => update(q.key, { expected: e.target.value })} />
            </div>
          </li>
        ))}
      </ol>
      <div className="mt-3 flex flex-wrap items-center gap-2">
        <button
          className={button}
          onClick={() =>
            setDraft([...draft, { key: `new-${Date.now()}`, category: "professional", competency: "", text: "", difficulty: "standard", expected: null, approved: true, origin: "hr" }])
          }
        >
          <Plus className="size-4" />
          {t("Добавить вопрос")}
        </button>
      </div>
      <Label label="Что изменили (необязательно)" className="mt-3">
        <input className={field} value={note} onChange={(e) => setNote(e.target.value)} />
      </Label>
      <div className="mt-3 flex gap-2">
        <button className={primary} disabled={busy || draft.length === 0 || draft.some((q) => q.text.trim().length < 10)} onClick={onSave}>
          {t("Сохранить версию")}
        </button>
        <button className={button} onClick={onCancel}>
          {t("Отмена")}
        </button>
      </div>
    </Card>
  );
}

function SettingsForm({ view, busy, onSave }: { view: AiQuestionsView; busy: boolean; onSave: (input: AiQuestionsView["settings"]) => void }) {
  const t = useT();
  const [s, setS] = useState(view.settings);
  return (
    <div className="space-y-3">
      <div className="grid gap-3 sm:grid-cols-3">
        <Label label="Уровень должности">
          <select className={field} value={s.level} onChange={(e) => setS({ ...s, level: e.target.value })}>
            {Object.entries(levelLabel).map(([k, v]) => (
              <option key={k} value={k}>
                {t(v)}
              </option>
            ))}
          </select>
        </Label>
        <Label label="Сложность">
          <select className={field} value={s.difficulty} onChange={(e) => setS({ ...s, difficulty: e.target.value })}>
            {["auto", "basic", "standard", "advanced"].map((d) => (
              <option key={d} value={d}>
                {t(difficultyLabel[d])}
              </option>
            ))}
          </select>
        </Label>
        <Label label="Вопросов в переписке">
          <input className={field} type="number" min={1} max={30} value={s.chatBudget} onChange={(e) => setS({ ...s, chatBudget: Number(e.target.value) })} />
        </Label>
      </div>
      <div className="grid gap-2 sm:grid-cols-2">
        {QUESTION_CATEGORIES.map((c) => (
          <div key={c} className="flex items-center gap-2 text-sm">
            <span className="w-44 text-ink-2">{t(categoryLabel[c])}</span>
            <select
              aria-label={t("Когда задавать")}
              className={`${field} w-auto`}
              value={s.categories[c]}
              onChange={(e) => setS({ ...s, categories: { ...s.categories, [c]: e.target.value as "on" | "off" | "auto" } })}
            >
              {(["on", "auto", "off"] as const).map((m) => (
                <option key={m} value={m}>
                  {t(modeLabel[m])}
                </option>
              ))}
            </select>
            <input
              aria-label={t("Количество")}
              className={`${field} w-20`}
              type="number"
              min={0}
              max={15}
              value={s.counts[c]}
              disabled={s.categories[c] === "off"}
              onChange={(e) => setS({ ...s, counts: { ...s.counts, [c]: Number(e.target.value) } })}
            />
          </div>
        ))}
      </div>
      <label className="flex items-center gap-2 text-sm text-ink-2">
        <input type="checkbox" checked={s.autoGenerate} onChange={(e) => setS({ ...s, autoGenerate: e.target.checked })} />
        {t("Создавать набор автоматически при создании и открытии вакансии")}
      </label>
      <button className={primary} disabled={busy} onClick={() => onSave(s)}>
        <RefreshCw className="size-4" />
        {t("Сохранить настройки")}
      </button>
    </div>
  );
}
