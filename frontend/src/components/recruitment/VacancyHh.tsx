"use client";

import Link from "next/link";
import { useEffect, useState } from "react";
import { Archive, ArchiveRestore, CircleAlert, ExternalLink, Loader2, RefreshCw } from "lucide-react";
import { button, primary } from "@/components/ai/form";
import { Sheet } from "@/components/Sheet";
import { Card, ErrorText, useAction } from "@/components/recruitment/ui";
import { useT } from "@/i18n/client";
import { hhIntegrationPath } from "@/lib/integrations";
import {
  hhStateLabel,
  hhVacancyUrl,
  publishedOnHh,
  recruitmentApi,
  vacancySourceLabel,
  when,
  type HhVacancyState,
  type Vacancy,
  type VacancySource,
} from "@/lib/recruitment";
import { hhApi, type VacancyHhEvent } from "@/lib/recruitment-flow";

/*
 * Вакансии OneBase и HeadHunter в одном списке (ТЗ 04.12): метка источника (не меняется), состояние и дата синхронизации с HH, закрытие вакансии
 * с галочкой «Закрыть и на HH» (успех — только когда HH подтвердил), блок HH в карточке вакансии с журналом синхронизации, архив.
 */

/** Источник вакансии: OneBase или HeadHunter. */
export function SourceBadge({ source }: { source: VacancySource }) {
  return (
    <span
      className={`inline-flex shrink-0 items-center whitespace-nowrap rounded-[7px] px-2 py-[3px] text-[11px] font-semibold ${
        source === "HeadHunter" ? "bg-bad-soft text-bad" : "bg-accent-soft text-accent-strong"
      }`}
    >
      {vacancySourceLabel[source]}
    </span>
  );
}

/** Метка «Архив» рядом со статусом. */
export function ArchiveBadge() {
  const t = useT();
  return (
    <span className="inline-flex shrink-0 items-center gap-1 whitespace-nowrap rounded-[7px] bg-muted px-2 py-[3px] text-[11px] font-semibold text-ink-3">
      <Archive aria-hidden className="size-3" />
      {t("Архив")}
    </span>
  );
}

/** Ячейка «Синхронизация»: дата последней сверки с HH, ошибка — значком с текстом в подсказке; не связана с HH — «—». */
export function HhSyncCell({ v }: { v: { hhVacancyId: string | null; hhState: HhVacancyState | null; hhSyncedAt: string | null; hhSyncError: string | null } }) {
  const t = useT();
  if (!v.hhVacancyId) return <span className="text-[13px] text-ink-4">—</span>;
  const state = v.hhState ? t(hhStateLabel[v.hhState]) : t("ещё не сверялась с HH");
  const short = v.hhSyncedAt
    ? new Date(v.hhSyncedAt).toLocaleString("ru-RU", { day: "2-digit", month: "2-digit", hour: "2-digit", minute: "2-digit" })
    : "—";
  return (
    <span className="flex min-w-0 items-center gap-1.5" title={v.hhSyncError ? t(v.hhSyncError) : `${state} · ${when(v.hhSyncedAt)}`}>
      {v.hhSyncError && <CircleAlert aria-label={t("Ошибка синхронизации")} className="size-3.5 shrink-0 text-bad" />}
      <span className={`truncate text-[12px] tabular-nums ${v.hhSyncError ? "text-bad" : "text-ink-2"}`}>{short}</span>
    </span>
  );
}

type Closable = {
  id: string;
  title: string;
  source: VacancySource;
  hhVacancyId: string | null;
  hhState: HhVacancyState | null;
  /** Кандидаты в работе — получат отказ «вакансия закрыта». */
  active: number;
};

/**
 * «Закрыть вакансию»: кандидаты в работе получат отказ «вакансия закрыта»; опубликованную на HH можно закрыть и там (галочка; у вакансии из HH
 * — включена). Результат HH — честно: «HH подтвердил» или «HH не подтвердил: …» (вакансия в OneBase уже закрыта, на HH — можно повторить).
 */
export function CloseVacancyDialog({ vacancy, onClose, onDone }: { vacancy: Closable | null; onClose: () => void; onDone: (notice: { ok: boolean; text: string }) => void }) {
  const t = useT();
  const onHh = !!vacancy && publishedOnHh(vacancy);
  const [alsoHh, setAlsoHh] = useState(false);
  const { busy, error, run } = useAction();
  useEffect(() => setAlsoHh(!!vacancy && vacancy.source === "HeadHunter"), [vacancy]);
  if (!vacancy) return null;
  const close = () =>
    run("close", async () => {
      await recruitmentApi.vacancyStatus(vacancy.id, "Closed");
      if (onHh && alsoHh) {
        try {
          const result = await hhApi.closeOnHh(vacancy.id);
          onDone({ ok: result.confirmed, text: result.confirmed ? result.message : `${t("Вакансия закрыта в OneBase.")} ${t(result.message)}` });
        } catch (e) {
          onDone({ ok: false, text: `${t("Вакансия закрыта в OneBase.")} ${t("HH не подтвердил закрытие: {error}", { error: t((e as Error).message) })}` });
        }
      } else {
        onDone({ ok: true, text: onHh ? "Вакансия закрыта в OneBase. На HH она остаётся опубликованной." : "Вакансия закрыта." });
      }
    });
  return (
    <Sheet
      open
      onClose={onClose}
      title={t("Закрыть вакансию?")}
      subtitle={vacancy.title}
      footer={
        <div className="flex justify-end gap-2">
          <button type="button" className={button} onClick={onClose} disabled={!!busy}>
            {t("Отмена")}
          </button>
          <button type="button" className={primary} onClick={() => void close()} disabled={!!busy}>
            {busy && <Loader2 className="size-4 animate-spin" />}
            {t(onHh && alsoHh ? "Закрыть здесь и на HH" : "Закрыть")}
          </button>
        </div>
      }
    >
      <div className="space-y-3 text-sm text-ink-2">
        <p>
          {vacancy.active > 0
            ? t("Кандидаты в работе ({n}) получат отказ «вакансия закрыта». История вакансии и кандидатов сохранится.", { n: vacancy.active })
            : t("Вакансия перестанет быть активной. История вакансии и кандидатов сохранится.")}
        </p>
        {onHh && (
          <label className="flex items-start gap-2 rounded-lg border border-line bg-muted/40 p-3">
            <input type="checkbox" className="mt-0.5 size-4 accent-[var(--color-accent)]" checked={alsoHh} onChange={(e) => setAlsoHh(e.target.checked)} />
            <span>
              <span className="font-medium text-ink">{t("Закрыть и на HH")}</span>
              <span className="block text-xs text-ink-3">
                {t("Вакансия уйдёт в архив hh.uz и перестанет принимать отклики. Вернуть её на HH можно только повторной публикацией на hh.ru (платно).")}
              </span>
            </span>
          </label>
        )}
        <ErrorText error={error} />
      </div>
    </Sheet>
  );
}

const eventTone: Record<VacancyHhEvent["kind"], string> = {
  imported: "text-accent-strong",
  updated: "text-ink-2",
  state: "text-ink-2",
  archived: "text-warn",
  restored: "text-ok",
  closed_on_hh: "text-ok",
  close_failed: "text-bad",
  error: "text-bad",
  linked: "text-ok",
  skipped: "text-warn",
};

/** Журнал синхронизации вакансий с HH: строки со временем, вакансией (в общем журнале) и тем, кто запустил. */
export function HhSyncLog({ events, withVacancy = false }: { events: VacancyHhEvent[]; withVacancy?: boolean }) {
  const t = useT();
  if (events.length === 0) return <p className="text-sm text-ink-3">{t("Записей пока нет.")}</p>;
  return (
    <ul className="divide-y divide-line text-sm">
      {events.map((e) => (
        <li key={e.id} className="flex flex-wrap items-baseline gap-x-3 gap-y-0.5 py-2">
          <span className="w-32 shrink-0 text-xs tabular-nums text-ink-3">{when(e.at)}</span>
          {withVacancy && (
            <span className="shrink-0 text-xs text-ink-3">
              {e.vacancyId ? (
                <Link href={`/hr/recruitment/vacancies/${e.vacancyId}`} className="hover:text-accent-strong hover:underline">
                  {e.vacancyTitle}
                </Link>
              ) : e.hhVacancyId ? (
                `HH ${e.hhVacancyId}`
              ) : (
                t("Все вакансии")
              )}
            </span>
          )}
          <span className={`min-w-0 flex-1 ${e.error ? "text-bad" : eventTone[e.kind]}`}>{t(e.message)}</span>
          {e.actor && <span className="shrink-0 text-xs text-ink-4">{e.actor}</span>}
        </li>
      ))}
    </ul>
  );
}

/**
 * Карточка вакансии → «HeadHunter»: источник, ссылка на hh.uz, состояние и последняя синхронизация, ошибка, «Закрыть на HH» (вакансия закрыта в
 * OneBase, а на HH ещё опубликована), архив и журнал синхронизации этой вакансии.
 */
export function VacancyHhCard({ v, canManage, onChange }: { v: Vacancy; canManage: boolean; onChange: (v: Vacancy) => void }) {
  const t = useT();
  const [events, setEvents] = useState<VacancyHhEvent[] | null>(null);
  const [notice, setNotice] = useState<{ ok: boolean; text: string } | null>(null);
  const { busy, error, run } = useAction();
  const loadLog = () => (v.hhVacancyId ? hhApi.syncLog(v.id, 20).then(setEvents, () => setEvents([])) : Promise.resolve(setEvents([])));
  useEffect(() => {
    void loadLog();
  }, [v.id, v.hhState, v.hhSyncedAt]); // eslint-disable-line react-hooks/exhaustive-deps

  const canCloseOnHh = canManage && v.status === "Closed" && publishedOnHh(v);
  return (
    <Card
      title="Источник и HeadHunter"
      actions={
        <div className="flex flex-wrap items-center gap-2">
          {canCloseOnHh && (
            <button className={button} disabled={!!busy} onClick={() => run("hh", async () => {
              try {
                const result = await hhApi.closeOnHh(v.id);
                setNotice({ ok: result.confirmed, text: result.message });
              } catch (e) {
                setNotice({ ok: false, text: t("HH не подтвердил закрытие: {error}", { error: t((e as Error).message) }) });
              }
              onChange(await recruitmentApi.vacancy(v.id));
            })}>
              {busy === "hh" ? <Loader2 className="size-4 animate-spin" /> : <RefreshCw className="size-4" />}
              {t("Закрыть на HH")}
            </button>
          )}
          {canManage && v.status === "Closed" && !v.archivedAt && (
            <button className={button} disabled={!!busy} onClick={() => run("archive", async () => onChange(await recruitmentApi.archiveVacancy(v.id, true)))}>
              <Archive className="size-4" />
              {t("В архив")}
            </button>
          )}
          {canManage && v.archivedAt && (
            <button className={button} disabled={!!busy} onClick={() => run("unarchive", async () => onChange(await recruitmentApi.archiveVacancy(v.id, false)))}>
              <ArchiveRestore className="size-4" />
              {t("Из архива")}
            </button>
          )}
        </div>
      }
    >
      <dl className="grid gap-x-6 gap-y-2 text-sm sm:grid-cols-[auto_1fr]">
        <dt className="text-ink-3">{t("Источник")}</dt>
        <dd className="flex flex-wrap items-center gap-2">
          <SourceBadge source={v.source} />
          <span className="text-xs text-ink-3">
            {v.source === "HeadHunter"
              ? t("Импортирована из hh.uz: название, город, зарплату и описание берём из HH, когда они там меняются. Отдел, рекрутер и AI-настройки — поля OneBase.")
              : t("Создана в OneBase. На HH сама не публикуется.")}
          </span>
        </dd>
        {v.hhVacancyId && (
          <>
            <dt className="text-ink-3">{t("Вакансия на HH")}</dt>
            <dd>
              <a href={hhVacancyUrl(v.hhVacancyId)} target="_blank" rel="noreferrer" className="inline-flex items-center gap-1 text-accent-strong hover:underline">
                {v.hhVacancyId}
                <ExternalLink className="size-3.5" />
              </a>
              {v.hhState && <span className="ml-2 text-ink-2">· {t(hhStateLabel[v.hhState])}</span>}
            </dd>
            <dt className="text-ink-3">{t("Синхронизация")}</dt>
            <dd className={v.hhSyncError ? "text-bad" : undefined}>
              {v.hhSyncedAt ? when(v.hhSyncedAt) : t("ещё не сверялась")}
              {v.hhSyncError && <span className="block text-xs">{t(v.hhSyncError)}</span>}
            </dd>
          </>
        )}
        {v.archivedAt && (
          <>
            <dt className="text-ink-3">{t("В архиве")}</dt>
            <dd>{t("с {when} — кандидаты, отклики и история сохранены", { when: when(v.archivedAt) })}</dd>
          </>
        )}
      </dl>
      {canManage && v.status === "Open" && v.hhState === "archived" && (
        <p className="mt-3 rounded-lg bg-warn-soft px-3 py-2 text-sm text-warn">
          {t("В OneBase вакансия открыта, а на hh.uz — в архиве: отклики с HH не придут. Вернуть её на HH можно только повторной публикацией на hh.ru (платно).")}
        </p>
      )}
      {!v.hhVacancyId && v.source === "OneBase" && canManage && (
        <p className="mt-3 text-xs text-ink-3">
          {t("Чтобы брать отклики с HH, свяжите вакансию с вакансией hh.uz в")}{" "}
          <Link href={hhIntegrationPath} className="text-accent-strong hover:underline">{t("настройках HH.uz")}</Link>.
        </p>
      )}
      {notice && <p className={`mt-3 rounded-lg px-3 py-2 text-sm ${notice.ok ? "bg-ok-soft text-ok" : "bg-bad-soft text-bad"}`}>{t(notice.text)}</p>}
      <ErrorText error={error} />
      {v.hhVacancyId && (
        <div className="mt-4">
          <p className="mb-1 text-xs font-semibold uppercase tracking-[0.3px] text-ink-4">{t("Журнал синхронизации")}</p>
          {events === null ? <p className="text-sm text-ink-3">{t("Загрузка…")}</p> : <HhSyncLog events={events} />}
        </div>
      )}
    </Card>
  );
}
