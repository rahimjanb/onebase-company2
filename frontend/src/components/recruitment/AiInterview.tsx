"use client";

import { useEffect, useState } from "react";
import { FileText, Loader2 } from "lucide-react";
import { button } from "@/components/ai/form";
import { Badge, Card, ErrorText, useAction } from "@/components/recruitment/ui";
import { useT } from "@/i18n/client";
import {
  aiQuestionsApi,
  categoryLabel,
  recommendationTone,
  scoreTone,
  type AiInterviewApplication,
  type AiInterviewItem,
  type AiInterviewView,
} from "@/lib/ai-questions";
import { when } from "@/lib/recruitment";

/**
 * Вкладка «AI-интервью» кандидата: по каждому отклику — вопросы AI-рекрутера из набора вакансии и уточнения, ответы кандидата, оценки 0–10 с
 * обоснованием, подтверждённые знания и пробелы; итоговый отчёт с рекомендацией (решение принимает HR); «Сформировать отчёт».
 */
export function AiInterviewTab({ candidateId }: { candidateId: string }) {
  const t = useT();
  const [view, setView] = useState<AiInterviewView | null>(null);
  const { busy, error, run } = useAction();

  useEffect(() => {
    run("load", async () => setView(await aiQuestionsApi.interview(candidateId)));
  }, [candidateId]); // eslint-disable-line react-hooks/exhaustive-deps

  // Отчёт формируется в очереди — обновлять, пока не будет готов.
  const pending = view?.applications.some((a) => a.reportPending);
  useEffect(() => {
    if (!pending) return;
    const timer = setInterval(() => aiQuestionsApi.interview(candidateId).then(setView, () => undefined), 4000);
    return () => clearInterval(timer);
  }, [pending, candidateId]);

  if (!view) return error ? <ErrorText error={error} /> : <p className="text-sm text-ink-3">{t("Загрузка…")}</p>;
  if (view.applications.length === 0) return <p className="text-sm text-ink-3">{t("Кандидат пока не рассматривается ни на одну вакансию.")}</p>;

  return (
    <div className="space-y-4">
      {view.applications.map((a) => (
        <ApplicationInterview
          key={a.applicationId}
          a={a}
          canManage={view.canManage}
          busy={!!busy}
          onReport={() => run("report", async () => setView(await aiQuestionsApi.report(a.applicationId)))}
        />
      ))}
      <ErrorText error={error} />
    </div>
  );
}

function ApplicationInterview({ a, canManage, busy, onReport }: { a: AiInterviewApplication; canManage: boolean; busy: boolean; onReport: () => void }) {
  const t = useT();
  const children = (id: string) => a.items.filter((i) => i.parentItemId === id);
  const roots = a.items.filter((i) => !i.parentItemId);
  const asked = a.items.filter((i) => i.category !== "clarifying").length;
  return (
    <Card
      title={a.vacancyTitle}
      actions={
        canManage &&
        a.items.length > 0 && (
          <button className={button} disabled={busy || a.reportPending} onClick={onReport}>
            {a.reportPending ? <Loader2 className="size-4 animate-spin" /> : <FileText className="size-4" />}
            {a.reportPending ? t("Отчёт формируется…") : t("Сформировать отчёт")}
          </button>
        )
      }
    >
      {a.items.length === 0 ? (
        <p className="text-sm text-ink-3">{t("AI-рекрутер ещё не задавал вопросов по этой вакансии.")}</p>
      ) : (
        <>
          <p className="text-sm text-ink-2">
            {t("Набор вопросов: версия {v} · задано {n} из {max} в переписке", { v: a.setVersion ?? "—", n: asked, max: a.budget })}
          </p>
          <ol className="mt-3 space-y-2">
            {roots.map((item) => (
              <li key={item.id}>
                <Item item={item} />
                {children(item.id).map((c) => (
                  <div key={c.id} className="ml-5 mt-2 border-l-2 border-line pl-3">
                    <Item item={c} />
                  </div>
                ))}
              </li>
            ))}
          </ol>
        </>
      )}
      {a.report && <Report a={a} />}
    </Card>
  );
}

function Item({ item }: { item: AiInterviewItem }) {
  const t = useT();
  return (
    <div className="rounded-lg border border-line px-3 py-2 text-sm">
      <div className="flex flex-wrap items-baseline justify-between gap-2">
        <p className="text-ink">
          {item.code && <span className="mr-1.5 font-mono text-[11px] text-ink-3">{item.code}</span>}
          {item.question}
        </p>
        {item.score != null ? (
          <Badge className={scoreTone(item.score)}>
            {item.score}/10 · {t(item.scoreLabel ?? "")}
          </Badge>
        ) : (
          <Badge className="bg-muted text-ink-3">{item.status === "skipped" ? t("пропущен") : t("ждём ответ")}</Badge>
        )}
      </div>
      <p className="mt-0.5 text-xs text-ink-3">
        {[t(categoryLabel[item.category] ?? item.category), item.competency, when(item.askedAt), item.language].filter(Boolean).join(" · ")}
      </p>
      {item.answer && <p className="mt-1 text-ink-2">«{item.answer}»</p>}
      {item.rationale && <p className="mt-1 text-xs text-ink-2">{item.rationale}</p>}
      {(item.confirmed.length > 0 || item.gaps.length > 0) && (
        <div className="mt-1.5 flex flex-wrap gap-1">
          {item.confirmed.map((c) => (
            <Badge key={`c-${c}`} className="bg-ok-soft text-ok">
              {c}
            </Badge>
          ))}
          {item.gaps.map((g) => (
            <Badge key={`g-${g}`} className="bg-warn-soft text-warn">
              {g}
            </Badge>
          ))}
        </div>
      )}
      {item.needsFollowUp && <p className="mt-1 text-xs text-warn">{t("Нужно уточнение")}</p>}
    </div>
  );
}

function Report({ a }: { a: AiInterviewApplication }) {
  const t = useT();
  const r = a.report!;
  const list = (label: string, items: string[]) =>
    items.length > 0 && (
      <div>
        <dt className="text-ink-3">{t(label)}</dt>
        <dd className="text-ink">{items.join("; ")}</dd>
      </div>
    );
  return (
    <div className="mt-4 border-t border-line pt-3">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h3 className="text-sm font-semibold text-ink">{t("Итоговый отчёт")}</h3>
        <Badge className={recommendationTone[r.recommendation] ?? "bg-muted text-ink-2"}>{t(r.recommendationLabel)}</Badge>
      </div>
      <p className="mt-1 text-xs text-ink-3">
        {[when(r.createdAt), r.trigger === "hr" ? t("по кнопке HR") : t("по завершении первичного отбора"), t("решение о найме принимает HR")].join(" · ")}
      </p>
      <dl className="mt-2 grid gap-2 text-sm sm:grid-cols-2">
        <div>
          <dt className="text-ink-3">{t("Вопросов задано / оценено")}</dt>
          <dd className="text-ink tabular-nums">
            {r.asked} / {r.answered}
          </dd>
        </div>
        <div>
          <dt className="text-ink-3">{t("Средняя оценка")}</dt>
          <dd className="text-ink tabular-nums">{r.average != null ? `${r.average}/10` : "—"}</dd>
        </div>
        {Object.keys(r.categoryScores).length > 0 && (
          <div className="sm:col-span-2">
            <dt className="text-ink-3">{t("По категориям")}</dt>
            <dd className="text-ink">
              {Object.entries(r.categoryScores)
                .map(([c, v]) => `${t(categoryLabel[c] ?? c)}: ${v}`)
                .join(" · ")}
            </dd>
          </div>
        )}
        {list("Сильные компетенции", r.strong)}
        {list("Недостающие знания", r.gaps)}
        {r.summary?.experience && (
          <div className="sm:col-span-2">
            <dt className="text-ink-3">{t("Опыт")}</dt>
            <dd className="text-ink">{r.summary.experience}</dd>
          </div>
        )}
        {list("Профессиональные навыки", r.summary?.skills ?? [])}
        {list("Сильные стороны", r.summary?.strengths ?? [])}
        {list("Слабые стороны", r.summary?.weaknesses ?? [])}
        {r.summary?.salary && (
          <div>
            <dt className="text-ink-3">{t("Зарплатные ожидания")}</dt>
            <dd className="text-ink">{r.summary.salary}</dd>
          </div>
        )}
        {r.summary?.fit && (
          <div className="sm:col-span-2">
            <dt className="text-ink-3">{t("Соответствие вакансии")}</dt>
            <dd className="text-ink">{r.summary.fit}</dd>
          </div>
        )}
      </dl>
      {r.toVerify.length > 0 && (
        <div className="mt-2 text-sm">
          <p className="text-ink-3">{t("Проверить на живом собеседовании")}</p>
          <ul className="mt-1 list-disc space-y-0.5 pl-5 text-ink">
            {r.toVerify.map((q) => (
              <li key={q}>{q}</li>
            ))}
          </ul>
        </div>
      )}
      {r.error && <p className="mt-2 text-xs text-ink-3">{r.error}</p>}
    </div>
  );
}
