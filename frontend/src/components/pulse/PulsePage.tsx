"use client";

import Link from "next/link";
import { useRouter } from "next/navigation";
import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { ArrowDownUp, ChevronDown, ChevronLeft, ChevronRight, FileDown, Layers, RefreshCw, Send, Share2, Sparkles } from "lucide-react";
import { useT } from "@/i18n/client";
import { bff } from "@/lib/bff";
import {
  departmentCounts,
  discussQuestion,
  filterEvents,
  LEVEL_LABEL,
  LEVELS,
  pluralForm,
  sortEvents,
  taskDepartmentFor,
  whenLabel,
  type PulseChat,
  type PulseEvent,
  type PulseLevel,
  type PulseSort,
  type PulseView,
} from "@/lib/pulse";
import type { DepartmentTasks, WorkProject } from "@/lib/tasks";
import { PageBody, PageHeader } from "@/components/shell/PageHeader";
import { Modal } from "@/components/files/Modal";
import { Sheet } from "@/components/analytik/simulator/SimSheet";
import { TaskForm } from "@/components/tasks/TaskForm";
import { EventCard, HeroCard, HeroTitle, PlanCard, Reasons, deptIcon, LevelBadge, DeptBadge } from "./PulseCards";
import { tone } from "./PulseViz";
import styles from "./pulse.module.css";

type Work = { departments: DepartmentTasks[]; projects: WorkProject[] };

const MOBILE_LIMIT = 3;

/**
 * Страница «Аналитик → Пульс компании» (макеты «Пульс компании · Все события — Laptop / Mobile»): день в двух словах и счётчики уровней
 * (клик — фильтр), чипы отделов, главное событие дня, все события сеткой (телефон — по одному, первые 3 и «Ещё N»), план на день.
 * Переход из карусели (?event=) прокручивает к событию и подсвечивает его 2 секунды. Действия: задача из события (форма задачи с
 * заполненными полями), задачи по плану пачкой, Telegram (чаты автоотчётов), PDF, «Обсудить с AI», пересобрать (управляющий Аналитиком).
 */
export function PulsePage({ view, canTasks, initialEvent }: { view: PulseView | null; canTasks: boolean; initialEvent: string | null }) {
  const t = useT();
  const router = useRouter();
  const [department, setDepartment] = useState<string | null>(null);
  const [level, setLevel] = useState<PulseLevel | null>(null);
  const [sort, setSort] = useState<PulseSort>("important");
  const [highlight, setHighlight] = useState<string | null>(null);
  const [details, setDetails] = useState<PulseEvent | null>(null);
  const [showAll, setShowAll] = useState(false);
  const [work, setWork] = useState<Work | null>(null);
  const [taskFor, setTaskFor] = useState<PulseEvent | null>(null);
  const [created, setCreated] = useState<number | null>(null);
  const [telegram, setTelegram] = useState(false);
  const [busy, setBusy] = useState<string | null>(null);
  const [message, setMessage] = useState<{ text: string; bad?: boolean } | null>(null);

  const events = useMemo(() => view?.events ?? [], [view]);
  const hero = events.find((e) => e.isHero) ?? null;
  const filtered = useMemo(() => sortEvents(filterEvents(events, department, level), sort), [events, department, level, sort]);
  const heroVisible = hero !== null && filtered.some((e) => e.id === hero.id);
  const rest = filtered.filter((e) => e.id !== hero?.id);
  const chips = departmentCounts(events);

  // Переход к событию (?event= из карусели или пункт плана): показать все, прокрутить, подсветить рамкой 2 секунды.
  const go = useCallback((id: string) => {
    setDepartment(null);
    setLevel(null);
    setShowAll(true);
    requestAnimationFrame(() => {
      document.getElementById(`pulse-${id}`)?.scrollIntoView({ behavior: "smooth", block: "center" });
      setHighlight(id);
    });
  }, []);
  const started = useRef(false);
  useEffect(() => {
    if (started.current || !initialEvent || !view) return;
    started.current = true;
    if (view.events.some((e) => e.id === initialEvent)) go(initialEvent);
  }, [initialEvent, view, go]);
  useEffect(() => {
    if (!highlight) return;
    const timer = setTimeout(() => setHighlight(null), 2000);
    return () => clearTimeout(timer);
  }, [highlight]);
  const mark = (e: PulseEvent) => (highlight === e.id ? styles.highlight : null);

  const loadWork = useCallback(async (): Promise<Work> => {
    if (work) return work;
    const loaded = { departments: await bff<DepartmentTasks[]>("work/departments"), projects: await bff<WorkProject[]>("work/projects") };
    setWork(loaded);
    return loaded;
  }, [work]);

  const openTask = async (e: PulseEvent) => {
    setMessage(null);
    try {
      await loadWork();
      setTaskFor(e);
    } catch (err) {
      setMessage({ text: (err as Error).message, bad: true });
    }
  };

  const link = (e: PulseEvent) => `${window.location.origin}/analytik/pulse?date=${view!.date}&event=${e.id}`;
  const description = (e: PulseEvent) =>
    [e.description, ...e.reasons.map((r) => `• ${r}`), "", `${t("Из «Пульса компании»")}: ${link(e)}`].filter((x, i, a) => x !== "" || a[i - 1] !== "").join("\n");

  /** «Создать N задач»: по пункту плана — задача в отделе события (или своём), высокий приоритет, ссылка на событие. */
  const createPlan = async () => {
    if (!view) return;
    setBusy("plan");
    setMessage(null);
    try {
      const w = await loadWork();
      const creatable = w.departments.filter((d) => d.hasTasks);
      let done = 0;
      const failed: string[] = [];
      for (const item of view.plan) {
        const e = events.find((x) => x.id === item.eventId) ?? null;
        const dept = taskDepartmentFor(e, creatable);
        if (!dept) {
          failed.push(item.text);
          continue;
        }
        try {
          await bff("work/tasks", {
            method: "POST",
            body: JSON.stringify({ title: item.text.slice(0, 200), description: e ? description(e) : null, assigneeId: null, priority: "High", department: dept }),
          });
          done++;
        } catch {
          failed.push(item.text);
        }
      }
      setCreated(done);
      setMessage(failed.length ? { text: t("Не создано: {list}", { list: failed.join("; ") }), bad: true } : { text: t("Задачи созданы — они в разделе «Задачи».") });
    } catch (err) {
      setMessage({ text: (err as Error).message, bad: true });
    } finally {
      setBusy(null);
    }
  };

  const rebuild = async () => {
    setBusy("rebuild");
    setMessage(null);
    try {
      await bff("analytik/pulse/rebuild", { method: "POST" });
      router.replace("/analytik/pulse");
      router.refresh();
    } catch (err) {
      setMessage({ text: (err as Error).message, bad: true });
    } finally {
      setBusy(null);
    }
  };

  const discuss = () => view && router.push(`/analytik/chat?q=${encodeURIComponent(discussQuestion(view))}&send=1`);

  const share = async () => {
    const url = `${window.location.origin}/analytik/pulse${view ? `?date=${view.date}` : ""}`;
    try {
      if (navigator.share) await navigator.share({ title: t("Пульс компании"), url });
      else {
        await navigator.clipboard.writeText(url);
        setMessage({ text: t("Ссылка скопирована.") });
      }
    } catch {
      // отменено
    }
  };

  if (!view) {
    return (
      <div className={`${styles.root} min-h-full`}>
        <MobileHeader title={t("Пульс компании")} subtitle={null} onShare={null} />
        <div className="max-lg:hidden">
          <PageHeader title={t("Пульс компании")} back="/analytik" breadcrumbs={[{ label: "OneBase", href: "/" }, { label: t("Аналитик"), href: "/analytik" }, { label: t("Пульс компании") }]} variant="display" />
        </div>
        <PageBody variant="display">
          <div className="rounded-[18px] border border-dashed border-line bg-surface px-6 py-14 text-center">
            <Sparkles className="mx-auto mb-3 size-7 text-violet-strong" aria-hidden />
            <p className="text-[15px] font-semibold text-ink">{t("Пульса за этот день нет")}</p>
            <p className="mt-1 text-[13px] text-ink-2">{t("Пульс собирается каждое утро после загрузки вчерашних продаж.")}</p>
            <Link href="/analytik/pulse" className="mt-4 inline-block text-[13px] font-semibold text-accent-strong hover:underline">
              {t("Открыть последний пульс")}
            </Link>
          </div>
        </PageBody>
      </div>
    );
  }

  const generated = whenLabel(view.generatedAt);
  const generatedText =
    generated.kind === "today"
      ? t("Сформирован сегодня в {time}", { time: generated.time })
      : generated.kind === "yesterday"
        ? t("Сформирован вчера в {time}", { time: generated.time })
        : t("Сформирован {date} в {time}", { date: generated.date, time: generated.time });
  const n = view.counts.total;
  const important = { one: t("{n} важное событие", { n }), few: t("{n} важных события", { n }), many: t("{n} важных событий", { n }) }[pluralForm(n)];
  const eventsText = { one: t("{n} событие", { n }), few: t("{n} события", { n }), many: t("{n} событий", { n }) }[pluralForm(n)];
  const caption = `${generatedText} · ${t("по данным за {day}", { day: view.dataLabel })} · ${important}`;
  const visibleRest = showAll ? rest : rest.slice(0, MOBILE_LIMIT);
  const period = (
    <span className="inline-flex items-center gap-1 rounded-xl border border-line bg-surface px-1 py-1 text-[13px] font-semibold text-ink">
      {view.prev ? (
        <Link href={`/analytik/pulse?date=${view.prev}`} aria-label={t("Предыдущий день")} className="grid size-7 place-items-center rounded-lg text-ink-2 hover:bg-muted">
          <ChevronLeft className="size-4" />
        </Link>
      ) : (
        <span className="grid size-7 place-items-center text-ink-4" aria-hidden>
          <ChevronLeft className="size-4" />
        </span>
      )}
      <span className="px-1">{view.label}</span>
      {view.next ? (
        <Link href={`/analytik/pulse?date=${view.next}`} aria-label={t("Следующий день")} className="grid size-7 place-items-center rounded-lg text-ink-2 hover:bg-muted">
          <ChevronRight className="size-4" />
        </Link>
      ) : (
        <span className="grid size-7 place-items-center text-ink-4" aria-hidden>
          <ChevronRight className="size-4" />
        </span>
      )}
    </span>
  );
  const button = "inline-flex h-10 items-center gap-2 rounded-xl border border-line bg-surface px-3.5 text-[13px] font-semibold text-ink transition-colors hover:border-line-strong disabled:opacity-60";
  const actions = (
    <div className="flex flex-wrap items-center gap-2">
      {view.canRebuild && (
        <button type="button" onClick={rebuild} disabled={busy !== null} className={button} title={t("Пересобрать пульс по свежим данным")}>
          <RefreshCw className={`size-4 ${busy === "rebuild" ? "animate-spin" : ""}`} aria-hidden />
          {busy === "rebuild" ? t("Собираем…") : t("Обновить")}
        </button>
      )}
      {view.canSend && (
        <button type="button" onClick={() => setTelegram(true)} className={button}>
          <Send className="size-4" aria-hidden />
          {t("Отправить в Telegram")}
        </button>
      )}
      <a href={`/bff/api/analytik/pulse/${view.id}/pdf/${encodeURIComponent(`Пульс компании — ${view.label}`)}.pdf`} className={button}>
        <FileDown className="size-4" aria-hidden />
        PDF
      </a>
      <button type="button" onClick={discuss} className="inline-flex h-10 items-center gap-2 rounded-xl bg-[linear-gradient(135deg,#7c3aed,#5b3fd1)] px-4 text-[13px] font-semibold text-white transition-opacity hover:opacity-90">
        <Sparkles className="size-4" aria-hidden />
        {t("Обсудить с AI")}
      </button>
    </div>
  );

  return (
    <div className={`${styles.root} min-h-full max-lg:pb-24`}>
      <MobileHeader title={t("Пульс компании")} subtitle={`${view.label} · ${eventsText}`} onShare={share} />
      <div className="max-lg:hidden">
        <PageHeader
          variant="display"
          back="/analytik"
          breadcrumbs={[{ label: "OneBase", href: "/" }, { label: t("Аналитик"), href: "/analytik" }, { label: t("Пульс компании") }]}
          title={
            <span className="inline-flex flex-wrap items-center gap-3">
              {t("Пульс компании")}
              {period}
            </span>
          }
          subtitle={caption}
          actions={actions}
        />
      </div>
      <PageBody variant="display">
        <div className="flex flex-col gap-6 max-md:gap-5">
          <div className="flex justify-center lg:hidden">{period}</div>
          <Summary view={view} level={level} onLevel={(l) => setLevel((cur) => (cur === l ? null : l))} />

          <div className="flex flex-col gap-2 lg:hidden">{actions}</div>

          {message && (
            <p role="status" className={`rounded-xl px-4 py-2.5 text-[13px] ${message.bad ? "bg-bad-soft text-bad" : "bg-ok-soft text-ok"}`}>
              {message.text}
            </p>
          )}

          {view.partial && <p className="text-[12px] text-ink-3">{t("Показаны события по вашим правам — часть отделов скрыта.")}</p>}

          {events.length > 0 && (
            <div className="flex items-center gap-3">
              <div className="-mx-4 flex min-w-0 flex-1 gap-2 overflow-x-auto px-4 pb-1 sm:mx-0 sm:flex-wrap sm:overflow-visible sm:px-0" role="toolbar" aria-label={t("Отделы")}>
                <Chip active={department === null} onClick={() => setDepartment(null)} icon={<Layers className="size-4" aria-hidden />} label={t("Все")} count={events.length} />
                {chips.map((c) => {
                  const Icon = deptIcon(events.find((e) => e.department === c.code)?.departmentIcon ?? "");
                  return (
                    <Chip
                      key={c.code}
                      active={department === c.code}
                      onClick={() => setDepartment((cur) => (cur === c.code ? null : c.code))}
                      icon={<Icon className="size-4" aria-hidden />}
                      label={t(c.name)}
                      count={c.count}
                    />
                  );
                })}
              </div>
              <button
                type="button"
                onClick={() => setSort((s) => (s === "important" ? "new" : "important"))}
                className="inline-flex shrink-0 items-center gap-1.5 text-[12.5px] font-medium text-ink-2 hover:text-ink max-md:hidden"
              >
                <ArrowDownUp className="size-3.5" aria-hidden />
                {sort === "important" ? t("Сначала важные") : t("Сначала новые")}
              </button>
            </div>
          )}

          {events.length === 0 && (
            <div className="rounded-[18px] border border-dashed border-line bg-surface px-6 py-12 text-center text-[13px] text-ink-2">
              {t("Заметных событий по вашим разделам за этот день нет.")}
            </div>
          )}

          {hero && heroVisible && (
            <section className="flex flex-col gap-3">
              <HeroTitle />
              <HeroCard event={hero} ai={view.aiWritten} onTask={canTasks ? () => openTask(hero) : null} highlight={mark(hero)} />
            </section>
          )}

          {(rest.length > 0 || view.plan.length > 0) && (
            <section className="flex flex-col gap-3">
              <h2 className="flex items-baseline gap-2 text-[17px] font-bold text-ink">
                <span className="max-md:hidden">{t("Все важные события")}</span>
                <span className="md:hidden">{t("Все события")}</span>
                <span className="text-[13px] font-semibold text-ink-3">{rest.length}</span>
              </h2>
              <div className="grid gap-4 md:grid-cols-2 xl:grid-cols-3">
                {rest.map((e, i) => (
                  <div key={e.id} className={!showAll && i >= MOBILE_LIMIT ? "max-md:hidden" : undefined}>
                    <EventCard event={e} onOpen={() => setDetails(e)} onTask={canTasks ? () => openTask(e) : null} highlight={mark(e)} />
                  </div>
                ))}
                {!showAll && rest.length > visibleRest.length && (
                  <button
                    type="button"
                    onClick={() => setShowAll(true)}
                    className="inline-flex h-12 items-center justify-center gap-1.5 rounded-2xl border border-line bg-surface text-[13.5px] font-semibold text-accent-strong md:hidden"
                  >
                    {(() => {
                      const more = rest.length - visibleRest.length;
                      return { one: t("Ещё {n} событие", { n: more }), few: t("Ещё {n} события", { n: more }), many: t("Ещё {n} событий", { n: more }) }[pluralForm(more)];
                    })()}
                    <ChevronDown className="size-4" aria-hidden />
                  </button>
                )}
                <PlanCard plan={view.plan} ai={view.summaryByAi} onGo={go} onCreate={canTasks ? createPlan : null} created={busy === "plan" ? null : created} />
              </div>
            </section>
          )}

          {(view.aiNote || view.notes.length > 0) && (
            <div className="space-y-1 text-[11.5px] text-ink-3">
              {view.aiNote && <p>{t(view.aiNote)}</p>}
              {view.notes.map((n) => (
                <p key={n}>{n}</p>
              ))}
            </div>
          )}
        </div>
      </PageBody>

      <Sheet
        open={details !== null}
        onClose={() => setDetails(null)}
        label={details?.title ?? ""}
        header={
          details && (
            <div className="flex min-w-0 flex-wrap items-center gap-1.5">
              <LevelBadge level={details.level} />
              <DeptBadge event={details} />
            </div>
          )
        }
      >
        {details && (
          <div className="flex flex-col gap-4 p-4">
            <h3 className="text-[18px] font-bold leading-snug text-ink">{details.title}</h3>
            <div className="flex flex-wrap items-baseline gap-2">
              <span className={`text-[26px] font-bold tabular-nums ${tone(details.level).text}`}>{details.metric.value}</span>
              {details.metric.delta && <span className="text-[13px] font-bold text-ink-2">{details.metric.delta}</span>}
            </div>
            <p className="text-[13.5px] leading-snug text-ink-2">{details.description}</p>
            <Reasons event={details} ai={view.aiWritten} />
            <div className="flex gap-2">
              {details.action && (
                <Link href={details.action.href} className="grid h-11 flex-1 place-items-center rounded-xl bg-accent text-[13.5px] font-semibold text-white">
                  {t(details.action.label)}
                </Link>
              )}
              {canTasks && (
                <button
                  type="button"
                  onClick={() => {
                    const e = details;
                    setDetails(null);
                    void openTask(e);
                  }}
                  className="h-11 rounded-xl bg-muted px-4 text-[13.5px] font-semibold text-ink"
                >
                  + {t("Задача")}
                </button>
              )}
            </div>
          </div>
        )}
      </Sheet>

      {work && taskFor && (
        <TaskForm
          open
          onClose={() => setTaskFor(null)}
          departments={work.departments}
          projects={work.projects}
          prefill={{
            title: taskFor.title.slice(0, 200),
            description: description(taskFor),
            department: taskDepartmentFor(taskFor, work.departments.filter((d) => d.hasTasks)),
            source: t("Из «Пульса компании»"),
          }}
          onCreated={() => {
            setTaskFor(null);
            setMessage({ text: t("Задача создана.") });
          }}
        />
      )}

      {telegram && <TelegramDialog pulseId={view.id} onClose={() => setTelegram(false)} onSent={(text) => setMessage({ text })} />}
    </div>
  );
}

function Chip({ active, onClick, icon, label, count }: { active: boolean; onClick: () => void; icon: React.ReactNode; label: string; count: number }) {
  return (
    <button
      type="button"
      onClick={onClick}
      aria-pressed={active}
      className={`inline-flex h-10 shrink-0 items-center gap-2 rounded-full border px-3.5 text-[13px] font-semibold transition-colors ${
        active ? "border-transparent bg-ink text-surface-solid" : "border-line bg-surface text-ink hover:border-line-strong"
      }`}
    >
      {icon}
      {label}
      <span className={`text-[11px] ${active ? "opacity-70" : "text-ink-3"}`}>{count}</span>
    </button>
  );
}

/** «День в двух словах» и четыре счётчика уровней — нажатие фильтрует события по уровню. */
function Summary({ view, level, onLevel }: { view: PulseView; level: PulseLevel | null; onLevel: (l: PulseLevel) => void }) {
  const t = useT();
  return (
    <section className="flex flex-col gap-4 rounded-[18px] border border-violet/25 bg-[linear-gradient(100deg,var(--color-violet-soft),var(--color-surface)_60%)] p-5 lg:flex-row lg:items-center max-md:p-4">
      <div className="flex min-w-0 flex-1 gap-4">
        <span className="grid size-11 shrink-0 place-items-center rounded-xl bg-[linear-gradient(135deg,#8b5cf6,#3b76f6)] text-white max-md:size-9">
          <Sparkles className="size-5" aria-hidden />
        </span>
        <div className="min-w-0">
          <div className="text-[12px] font-semibold text-violet-strong">{t("День в двух словах")}</div>
          <p className="mt-1 text-[14px] leading-relaxed text-ink">{view.summary}</p>
          {!view.summaryByAi && <p className="mt-1 text-[11px] text-ink-3">{t("Собрано по правилам OneBase из цифр отделов.")}</p>}
        </div>
      </div>
      <div className="grid shrink-0 grid-cols-4 gap-2.5">
        {LEVELS.map((l) => {
          const c = tone(l);
          return (
            <button
              key={l}
              type="button"
              onClick={() => onLevel(l)}
              aria-pressed={level === l}
              className={`flex min-w-[78px] flex-col items-center rounded-xl px-3 py-2.5 ring-inset transition-shadow max-md:min-w-0 max-md:px-1 ${c.soft} ${level === l ? "ring-2 ring-current" : ""} ${c.text}`}
            >
              <span className="text-[22px] font-bold leading-none tabular-nums">{view.counts[l]}</span>
              <span className="mt-1 text-[11px] font-semibold">{t(LEVEL_LABEL[l])}</span>
            </button>
          );
        })}
      </div>
    </section>
  );
}

/** Своя шапка на телефоне и планшете: «назад», название и день, «поделиться». */
function MobileHeader({ title, subtitle, onShare }: { title: string; subtitle: string | null; onShare: (() => void) | null }) {
  const t = useT();
  return (
    <header className="sticky top-0 z-20 flex items-center gap-3 border-b border-line bg-page/90 px-4 py-3 backdrop-blur lg:hidden">
      <Link href="/analytik" aria-label={t("Назад")} className="grid size-10 shrink-0 place-items-center rounded-full border border-line bg-surface text-ink">
        <ChevronLeft className="size-5" />
      </Link>
      <div className="min-w-0 flex-1 text-center">
        <h1 className="truncate text-[16px] font-bold text-ink">{title}</h1>
        {subtitle && <p className="truncate text-[11.5px] text-ink-3">{subtitle}</p>}
      </div>
      {onShare ? (
        <button type="button" onClick={onShare} aria-label={t("Поделиться")} className="grid size-10 shrink-0 place-items-center rounded-full border border-line bg-surface text-ink">
          <Share2 className="size-[18px]" />
        </button>
      ) : (
        <span className="size-10 shrink-0" />
      )}
    </header>
  );
}

/** «Отправить в Telegram»: чаты получателей автоотчётов; текст — то, что видит отправитель. */
function TelegramDialog({ pulseId, onClose, onSent }: { pulseId: string; onClose: () => void; onSent: (text: string) => void }) {
  const t = useT();
  const [chats, setChats] = useState<PulseChat[] | null>(null);
  const [chat, setChat] = useState<string>("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  useEffect(() => {
    bff<PulseChat[]>("analytik/pulse/telegram/chats")
      .then((list) => {
        setChats(list);
        setChat(list[0]?.id ?? "");
      })
      .catch((e: Error) => setError(e.message));
  }, []);
  const send = async () => {
    setBusy(true);
    setError(null);
    try {
      await bff(`analytik/pulse/${pulseId}/telegram`, { method: "POST", body: JSON.stringify({ chatId: chat }) });
      onSent(t("Пульс поставлен в очередь отправки Telegram."));
      onClose();
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setBusy(false);
    }
  };
  return (
    <Modal title={t("Отправить в Telegram")} onClose={onClose}>
      <div className="space-y-4 p-5">
        <p className="text-[13px] text-ink-2">{t("Уйдёт текст: день в двух словах, события и план — только то, что видите вы. Чаты — получатели автоотчётов.")}</p>
        {chats === null && !error && <p className="text-[13px] text-ink-3">{t("Загрузка…")}</p>}
        {chats && chats.length === 0 && <p className="text-[13px] text-ink-2">{t("Нет чатов: добавьте получателей в «Настройки → Telegram → Автоотчёты».")}</p>}
        {chats && chats.length > 0 && (
          <select value={chat} onChange={(e) => setChat(e.target.value)} className="h-10 w-full rounded-lg border border-line bg-surface px-3 text-[13.5px] text-ink">
            {chats.map((c) => (
              <option key={c.id} value={c.id}>
                {c.title}
              </option>
            ))}
          </select>
        )}
        {error && <p className="text-[13px] text-bad">{error}</p>}
        <div className="flex justify-end gap-2">
          <button type="button" onClick={onClose} className="h-10 rounded-lg px-4 text-[13px] font-semibold text-ink-2 hover:bg-muted">
            {t("Отмена")}
          </button>
          <button type="button" onClick={send} disabled={!chat || busy} className="h-10 rounded-lg bg-accent px-4 text-[13px] font-semibold text-white disabled:opacity-60">
            {busy ? t("Отправляем…") : t("Отправить")}
          </button>
        </div>
      </div>
    </Modal>
  );
}
