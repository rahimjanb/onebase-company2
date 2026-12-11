"use client";

import { BriefcaseBusiness, ChevronRight, ExternalLink, FileText, UserRoundX, Users } from "lucide-react";
import Link from "next/link";
import { useRouter } from "next/navigation";
import { useEffect, useState } from "react";
import { Sheet } from "@/components/analytik/simulator/SimSheet";
import { useLocale, useT } from "@/i18n/client";
import { formatDate } from "@/i18n/core";
import { bff } from "@/lib/bff";
import type { OrgNode, RegionAgent, RegionPeople, ReplacementRequestRef } from "@/lib/hr-org";
import { Avatar } from "./OrgBits";

const pct = (e: number | null) => (e === null ? "—" : `${Math.round(e * 100)}%`);
const tone = (e: number | null) => (e === null ? "text-ink-3" : e >= 0.85 ? "text-ok" : e >= 0.5 ? "text-warn" : "text-bad");

/** ТП региона в панели региона: филиалы Linko, выполнение плана по месяцам; нажатие — карточка агента с действиями. */
export function RegionPeopleSection({ node, onAgent }: { node: OrgNode; onAgent: (agent: RegionAgent, people: RegionPeople) => void }) {
  const t = useT();
  const [people, setPeople] = useState<RegionPeople | null>(null);
  const [error, setError] = useState<string | null>(null);
  useEffect(() => {
    let alive = true;
    setPeople(null);
    setError(null);
    bff<RegionPeople>(`hr/org/nodes/${node.id}/people`)
      .then((p) => alive && setPeople(p))
      .catch((e: Error) => alive && setError(e.message));
    return () => {
      alive = false;
    };
  }, [node.id, node.updatedAt]);

  const head = (
    <h3 className="mb-3 flex items-center gap-1.5 text-[12px] font-bold uppercase tracking-[0.06em] text-ink-2">
      <Users aria-hidden className="size-3.5" />
      {t("ТП региона")}
      {people?.agents.length ? <span className="tabular-nums">· {people.agents.length}</span> : null}
    </h3>
  );
  if (error) return <section>{head}<p className="text-[13px] text-bad">{error}</p></section>;
  if (!people) return <section>{head}<p className="text-[13px] text-ink-3">{t("Загружаем ТП и их план из «Продаж»…")}</p></section>;
  if (!people.available) return <section>{head}<p className="text-[13px] text-ink-3">{t(people.reason ?? "Нет доступа к данным «Продаж».")}</p></section>;
  if (people.branches.length === 0)
    return (
      <section>
        {head}
        <p className="text-[13px] text-ink-3">{t("У региона нет своего филиала в Linko — его ТП числятся в соседнем филиале.")}</p>
      </section>
    );

  const last = people.agents[0]?.months.length ? people.agents[0].months.length - 1 : 0;
  return (
    <section>
      {head}
      <p className="mb-2 text-[12px] text-ink-3">{t("Филиал Linko: {names}", { names: people.branches.join(", ") })}</p>
      {people.agents.length === 0 ? (
        <p className="text-[13px] text-ink-3">{t("ТП с планом или продажами за последние месяцы нет.")}</p>
      ) : (
        <div className="overflow-hidden rounded-[14px] border border-line bg-muted">
          {people.agents.map((a) => {
            const now = a.months[last];
            const prev = a.months[last - 1];
            return (
              <button
                key={a.agentId}
                type="button"
                onClick={() => onAgent(a, people)}
                className="flex w-full items-center gap-3 border-b border-line px-4 py-3 text-left last:border-b-0 hover:bg-surface"
              >
                <Avatar name={a.name.replace(/^\d+\s+/, "")} tone={a.proposed ? "warning" : "accent"} size={30} />
                <span className="min-w-0 flex-1">
                  <span className="block truncate text-[14px] font-semibold text-ink">{a.name}</span>
                  <span className="flex flex-wrap items-center gap-x-2 text-[12px] text-ink-3">
                    {a.isVacancy && <span className="text-warn">{t("вакансия")}</span>}
                    {a.proposed && (
                      <span className="inline-flex items-center gap-1 text-bad">
                        <UserRoundX aria-hidden className="size-3" />
                        {t("на замену")}
                      </span>
                    )}
                    {a.request && <span className="text-accent-strong">{t("заявка № {n}", { n: a.request.number })}</span>}
                  </span>
                </span>
                <span className="flex shrink-0 flex-col items-end text-[12px] tabular-nums">
                  <span className={`font-semibold ${tone(prev?.execution ?? null)}`}>{pct(prev?.execution ?? null)}</span>
                  <span className="text-ink-3">{t("сейчас {pct}", { pct: pct(now?.execution ?? null) })}</span>
                </span>
                <ChevronRight aria-hidden className="size-4 shrink-0 text-ink-3" />
              </button>
            );
          })}
        </div>
      )}
    </section>
  );
}

/**
 * Карточка ТП (из региона оргструктуры): план, факт и выполнение по месяцам, визиты и заказы; действия — заявка на замену (руководитель — с
 * причиной; HR — подтверждает предложение OneBase), открыть заявку, карточка агента в «Продажах».
 */
export function AgentPanel({
  agent,
  region,
  canConfirm,
  canRequest,
  onClose,
  onBack,
}: {
  agent: RegionAgent;
  region: string;
  canConfirm: boolean;
  canRequest: boolean;
  onClose: () => void;
  onBack: () => void;
}) {
  const t = useT();
  const locale = useLocale();
  const router = useRouter();
  const [form, setForm] = useState(false);
  const [note, setNote] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const system = agent.proposed && canConfirm;
  const closed = agent.months.slice(0, -1).at(-1);

  const submit = async () => {
    setBusy(true);
    setError(null);
    try {
      const made = await bff<ReplacementRequestRef>(`hr/org/replacements/${agent.agentId}/request`, { method: "POST", body: JSON.stringify({ note: note || null, system }) });
      router.push(`/hr/replacements?request=${made.id}`);
    } catch (e) {
      setError((e as Error).message);
      setBusy(false);
    }
  };

  const button = "flex h-9 items-center gap-1.5 rounded-[9px] border border-line px-3 text-[13px] font-medium text-ink hover:bg-muted";
  const primary = "flex h-9 items-center gap-1.5 rounded-[9px] bg-accent px-3.5 text-[13px] font-semibold text-white hover:bg-accent-strong disabled:opacity-60";
  return (
    <Sheet
      open
      onClose={onClose}
      label="Карточка ТП"
      width="md:w-[480px]"
      header={
        <div className="min-w-0">
          <button type="button" onClick={onBack} className="mb-0.5 text-[12.5px] text-accent-strong hover:underline">
            ← {region}
          </button>
          <div className="text-[11.5px] font-semibold uppercase tracking-[0.04em] text-ink-2">{t("Торговый представитель")}</div>
        </div>
      }
      footer={
        <div className="flex flex-wrap gap-2">
          {agent.request ? (
            <Link href={`/hr/replacements?request=${agent.request.id}`} className={primary}>
              <FileText aria-hidden className="size-3.5" />
              {t("Заявка на замену № {n}", { n: agent.request.number })}
            </Link>
          ) : (canRequest || system) && !agent.isVacancy ? (
            <button type="button" onClick={() => setForm(true)} className={primary}>
              <BriefcaseBusiness aria-hidden className="size-3.5" />
              {system ? t("Подтвердить замену") : t("Предложить на замену")}
            </button>
          ) : null}
          <Link href={`/sales/agents/${agent.agentId}${closed ? `?year=${closed.year}&month=${closed.month}` : ""}`} className={button}>
            <ExternalLink aria-hidden className="size-3.5" />
            {t("Карточка агента")}
          </Link>
        </div>
      }
    >
      <div className="grid gap-4 py-4">
        <div className="flex items-center gap-3.5">
          <Avatar name={agent.name.replace(/^\d+\s+/, "")} tone={agent.proposed ? "warning" : "accent"} size={42} />
          <div className="min-w-0">
            <span className="block text-[17px] font-bold text-ink">{agent.name}</span>
            <span className="block text-[13px] text-ink-2">{[agent.regionName, agent.isVacancy ? t("вакансия") : null].filter(Boolean).join(" · ")}</span>
          </div>
        </div>
        {agent.proposed && (
          <p className="flex items-start gap-2 rounded-lg bg-bad-soft px-3 py-2 text-[13px] text-bad">
            <UserRoundX aria-hidden className="mt-0.5 size-4 shrink-0" />
            {t("Три закрытых месяца подряд выполнение плана ниже 30% — OneBase предлагает замену.")}
          </p>
        )}
        <div className="overflow-x-auto rounded-xl border border-line">
          <table className="w-full text-[13px] tabular-nums">
            <thead className="bg-muted text-[12px] text-ink-3">
              <tr>
                <th className="px-3 py-2 text-left font-medium">{t("Месяц")}</th>
                <th className="px-3 py-2 text-right font-medium">{t("План, кг")}</th>
                <th className="px-3 py-2 text-right font-medium">{t("Факт, кг")}</th>
                <th className="px-3 py-2 text-right font-medium">{t("Выполнение")}</th>
                <th className="px-3 py-2 text-right font-medium">{t("Визиты")}</th>
                <th className="px-3 py-2 text-right font-medium">{t("Заказы")}</th>
              </tr>
            </thead>
            <tbody>
              {agent.months.map((m, i) => (
                <tr key={`${m.year}-${m.month}`} className="border-t border-line">
                  <td className="whitespace-nowrap px-3 py-2 text-ink">
                    {formatDate(new Date(Date.UTC(m.year, m.month - 1, 15)), locale, { month: "long" })} {m.year}
                    {i === agent.months.length - 1 && <span className="text-ink-3"> · {t("идёт")}</span>}
                  </td>
                  <td className="px-3 py-2 text-right text-ink-2">{m.planKg === null ? "—" : Math.round(m.planKg).toLocaleString("ru-RU")}</td>
                  <td className="px-3 py-2 text-right text-ink-2">{Math.round(m.factKg).toLocaleString("ru-RU")}</td>
                  <td className={`px-3 py-2 text-right font-semibold ${tone(m.execution)}`}>{pct(m.execution)}</td>
                  <td className="px-3 py-2 text-right text-ink-2">{m.visits}</td>
                  <td className="px-3 py-2 text-right text-ink-2">{m.orders}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
        {form && (
          <div className="grid gap-3 rounded-xl border border-accent/40 bg-accent-soft/40 p-3.5">
            <p className="text-[13px] text-ink-2">
              {system
                ? t("Появится заявка на замену в HR → «Заявки на замену»: там заполните вакансию, откройте её и запустите поиск.")
                : t("Заявка уйдёт HR в «Заявки на замену»: HR подтвердит, откроет вакансию и начнёт поиск.")}
            </p>
            <label className="block">
              <span className="mb-1 block text-[12.5px] font-medium text-ink-2">{system ? t("Комментарий (необязательно)") : `${t("Почему заменить")} *`}</span>
              <textarea
                value={note}
                onChange={(e) => setNote(e.target.value)}
                rows={3}
                maxLength={500}
                autoFocus
                className="w-full rounded-[9px] border border-line bg-surface px-3 py-2 text-[14px] text-ink outline-none focus:border-accent focus:ring-2 focus:ring-accent/25"
              />
            </label>
            <div className="flex gap-2">
              <button type="button" disabled={busy || (!system && note.trim().length < 3)} onClick={() => void submit()} className={primary}>
                {busy ? t("Сохранение…") : t("Создать заявку на замену")}
              </button>
              <button type="button" onClick={() => setForm(false)} className="h-9 px-2 text-[13px] text-ink-2 hover:text-ink">
                {t("Отмена")}
              </button>
            </div>
          </div>
        )}
        {error && <p className="rounded-lg bg-bad-soft px-3 py-2 text-[13px] text-bad">{error}</p>}
      </div>
    </Sheet>
  );
}

/** «Предложить на замену» человека из оргструктуры (PM, РОП, СВР региона): причина обязательна, заявка уходит HR. */
export function ReplaceNodeForm({ node, onCancel }: { node: OrgNode; onCancel: () => void }) {
  const t = useT();
  const router = useRouter();
  const [note, setNote] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const submit = async () => {
    setBusy(true);
    setError(null);
    try {
      const made = await bff<ReplacementRequestRef>(`hr/org/nodes/${node.id}/replace`, { method: "POST", body: JSON.stringify({ note, system: false }) });
      router.push(`/hr/replacements?request=${made.id}`);
    } catch (e) {
      setError((e as Error).message);
      setBusy(false);
    }
  };
  return (
    <div className="grid gap-3 rounded-xl border border-accent/40 bg-accent-soft/40 p-3.5">
      <p className="text-[13px] text-ink-2">
        {t("Заявка на замену «{name}» уйдёт HR в «Заявки на замену»: HR подтвердит, откроет вакансию и начнёт поиск.", { name: node.personName ?? node.title })}
      </p>
      <label className="block">
        <span className="mb-1 block text-[12.5px] font-medium text-ink-2">{t("Почему заменить")} *</span>
        <textarea
          value={note}
          onChange={(e) => setNote(e.target.value)}
          rows={3}
          maxLength={500}
          autoFocus
          className="w-full rounded-[9px] border border-line bg-surface px-3 py-2 text-[14px] text-ink outline-none focus:border-accent focus:ring-2 focus:ring-accent/25"
        />
      </label>
      {error && <p className="rounded-lg bg-bad-soft px-3 py-2 text-[13px] text-bad">{error}</p>}
      <div className="flex gap-2">
        <button
          type="button"
          disabled={busy || note.trim().length < 3}
          onClick={() => void submit()}
          className="flex h-9 items-center rounded-[9px] bg-accent px-3.5 text-[13px] font-semibold text-white hover:bg-accent-strong disabled:opacity-60"
        >
          {busy ? t("Сохранение…") : t("Создать заявку на замену")}
        </button>
        <button type="button" onClick={onCancel} className="h-9 px-2 text-[13px] text-ink-2 hover:text-ink">
          {t("Отмена")}
        </button>
      </div>
    </div>
  );
}
