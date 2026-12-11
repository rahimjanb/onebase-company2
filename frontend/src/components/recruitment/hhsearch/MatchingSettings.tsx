"use client";

import { useEffect, useState } from "react";
import { Loader2, Sparkles } from "lucide-react";
import { button, field, primary } from "@/components/ai/form";
import { Card, ErrorText, Label, useAction } from "@/components/recruitment/ui";
import { useT } from "@/i18n/client";
import {
  groupLabel,
  hhSearchApi,
  profileOriginLabel,
  type Feedback,
  type MatchThresholds,
  type SearchSettings,
  type Taxonomy,
  type TaxonomyItem,
  type VacancySearch,
} from "@/lib/hh-search";
import { when } from "@/lib/recruitment";
import { Confirm } from "./HhProspectView";
import { Pill } from "./parts";

/** Выбор нескольких кодов справочника флажками. */
function Codes({ items, value, onChange, disabled }: { items: TaxonomyItem[]; value: string[]; onChange: (v: string[]) => void; disabled: boolean }) {
  const t = useT();
  return (
    <div className="flex flex-wrap gap-1.5">
      {items.map((i) => {
        const on = value.includes(i.code);
        return (
          <button key={i.code} type="button" disabled={disabled} aria-pressed={on}
            onClick={() => onChange(on ? value.filter((x) => x !== i.code) : [...value, i.code])}
            className={`rounded-full border px-2.5 py-1 text-[12px] ${on ? "border-accent bg-accent-soft text-accent-strong" : "border-line bg-surface text-ink-2 hover:text-ink"} disabled:opacity-60`}>
            {t(i.label)}
          </button>
        );
      })}
    </div>
  );
}

/**
 * Профиль компании: что компания продаёт и по каким каналам. Подставляется в профиль вакансии продаж, если в её тексте товары и каналы не
 * указаны (например, «Торговый агент» без описания). Изменение пересчитывает оценки без AI.
 */
export function CompanyProfileCard({ s, onSaved }: { s: SearchSettings; onSaved: (s: SearchSettings) => void }) {
  const t = useT();
  const { busy, error, run } = useAction();
  const tax = s.taxonomy;
  const [products, setProducts] = useState<string[]>(s.company?.products ?? []);
  const [channels, setChannels] = useState<string[]>(s.company?.channels ?? []);
  const [model, setModel] = useState<string>(s.company?.model ?? "");
  if (!tax) return null;
  const manage = s.canManage;
  return (
    <Card title="Профиль компании для отраслевого анализа">
      <p className="text-[13px] text-ink-3">
        {t("Что продаёт компания и как. Если в вакансии продаж товары и каналы не написаны, AI Search берёт их отсюда — так агент по продуктам питания окажется выше агента по промышленной химии.")}
      </p>
      <div className="mt-3 space-y-3">
        <Label label="Товары и услуги компании">
          <Codes items={tax.products} value={products} onChange={setProducts} disabled={!manage} />
        </Label>
        <Label label="Каналы продаж">
          <Codes items={tax.channels} value={channels} onChange={setChannels} disabled={!manage} />
        </Label>
        <Label label="Модель продаж">
          <select className={`${field} max-w-md`} disabled={!manage} value={model} onChange={(e) => setModel(e.target.value)}>
            <option value="">{t("не указана")}</option>
            {tax.models.map((m) => (
              <option key={m.code} value={m.code}>
                {t(m.label)}
              </option>
            ))}
          </select>
        </Label>
      </div>
      {manage && (
        <button type="button" className={`${primary} mt-3`} disabled={!!busy}
          onClick={() => run("company", async () => onSaved(await hhSearchApi.saveSettings({ companyProducts: products, companyChannels: channels, companyModel: model })))}>
          {busy ? <Loader2 className="size-4 animate-spin" /> : null}
          {t("Сохранить профиль компании")}
        </button>
      )}
      <ErrorText error={error} />
    </Card>
  );
}

/**
 * Профиль компетенций вакансии и пороги групп: роль, товары, каналы, модель работы, управление, требуемый опыт; составлен по тексту вакансии,
 * AI (кнопкой — платный вызов, только данные вакансии) или уточнён HR. Пороги A/B/C и достоверность для допуска к платным контактам — свои у
 * вакансии. Любое изменение пересчитывает оценки найденных по правилам, без AI.
 */
export function VacancyProfileEditor({ v, tax, manage, busy, onSave, onBuild }: {
  v: VacancySearch;
  tax: Taxonomy | null;
  manage: boolean;
  busy: boolean;
  onSave: (input: Parameters<typeof hhSearchApi.saveVacancy>[1]) => void;
  onBuild: () => void;
}) {
  const t = useT();
  const p = v.profile;
  const [role, setRole] = useState(p?.role ?? "other");
  const [products, setProducts] = useState<string[]>(p?.products ?? []);
  const [channels, setChannels] = useState<string[]>(p?.channels ?? []);
  const [model, setModel] = useState(p?.model ?? "");
  const [management, setManagement] = useState(p?.managementRequired ?? false);
  const [months, setMonths] = useState(String(p?.requiredMonths ?? 12));
  const [th, setTh] = useState<MatchThresholds>(v.thresholds);
  const [confirmAi, setConfirmAi] = useState(false);
  useEffect(() => {
    setRole(p?.role ?? "other");
    setProducts(p?.products ?? []);
    setChannels(p?.channels ?? []);
    setModel(p?.model ?? "");
    setManagement(p?.managementRequired ?? false);
    setMonths(String(p?.requiredMonths ?? 12));
    setTh(v.thresholds);
  }, [v]); // eslint-disable-line react-hooks/exhaustive-deps

  const thValid = th.highly > th.recommended && th.recommended > th.review && [th.highly, th.recommended, th.review, th.minConfidence].every((x) => x >= 0 && x <= 100);
  const num = (k: keyof MatchThresholds, label: string) => (
    <Label label={label}>
      <input type="number" min={0} max={100} className={`${field} w-24`} disabled={!manage} value={th[k]} onChange={(e) => setTh({ ...th, [k]: Number(e.target.value) })} />
    </Label>
  );

  return (
    <div className="space-y-3 rounded-xl border border-line bg-surface p-4 lg:col-span-2">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <p className="text-[13px] font-semibold text-ink">{t("Профиль компетенций вакансии (отраслевой анализ)")}</p>
        <p className="text-[12px] text-ink-3">
          {v.profileOrigin ? t(profileOriginLabel[v.profileOrigin] ?? v.profileOrigin) : t("составится при первой оценке")}
          {v.profileBuiltAt && ` · ${when(v.profileBuiltAt)}`}
        </p>
      </div>
      {tax && (
        <div className="grid gap-3 lg:grid-cols-2">
          <Label label="Роль">
            <select className={field} disabled={!manage} value={role} onChange={(e) => setRole(e.target.value)}>
              {tax.roles.map((r) => (
                <option key={r.code} value={r.code}>
                  {t(r.label)}
                </option>
              ))}
              <option value="other">{t("Другая роль")}</option>
            </select>
          </Label>
          <Label label="Модель работы">
            <select className={field} disabled={!manage} value={model} onChange={(e) => setModel(e.target.value)}>
              <option value="">{t("не указана")}</option>
              {tax.models.map((m) => (
                <option key={m.code} value={m.code}>
                  {t(m.label)}
                </option>
              ))}
            </select>
          </Label>
          <div className="lg:col-span-2">
            <Label label="Отрасль: товары и услуги">
              <Codes items={tax.products} value={products} onChange={setProducts} disabled={!manage} />
            </Label>
          </div>
          <div className="lg:col-span-2">
            <Label label="Каналы продаж и клиенты">
              <Codes items={tax.channels} value={channels} onChange={setChannels} disabled={!manage} />
            </Label>
          </div>
          <label className="flex items-center gap-2 text-sm">
            <input type="checkbox" className="size-4 accent-[var(--color-accent)]" disabled={!manage} checked={management} onChange={(e) => setManagement(e.target.checked)} />
            {t("Нужен опыт управления командой")}
          </label>
          <Label label="Требуемый опыт, месяцев">
            <input type="number" min={0} max={240} className={`${field} w-24`} disabled={!manage} value={months} onChange={(e) => setMonths(e.target.value)} />
          </Label>
        </div>
      )}
      {p && (
        <p className="text-[12px] text-ink-3">
          {t("Обязанности")}: {p.duties.length} · {t("навыки")}: {p.mustSkills.length + p.skillTerms.length}
          {p.critical.length > 0 && ` · ${t("критические требования")}: ${p.critical.join("; ")}`}
        </p>
      )}
      {manage && (
        <div className="flex flex-wrap gap-2">
          <button type="button" className={primary} disabled={busy}
            onClick={() => onSave({ profile: { role, products, channels, model, managementRequired: management, requiredMonths: Number(months) || 0 } })}>
            {t("Сохранить профиль")}
          </button>
          {v.profileOrigin === "hr" && (
            <button type="button" className={button} disabled={busy} onClick={() => onSave({ resetProfile: true })}>
              {t("Вернуть автоматический")}
            </button>
          )}
          {v.profileOrigin !== "hr" && (
            <button type="button" className={button} disabled={busy} onClick={() => setConfirmAi(true)}>
              <Sparkles className="size-4" />
              {t("Составить профиль AI")}
            </button>
          )}
        </div>
      )}

      <div className="border-t border-line pt-3">
        <p className="text-[13px] font-semibold text-ink">{t("Пороги групп и допуск к платным контактам")}</p>
        <p className="text-[12px] text-ink-3">
          {t("A — {a}, B — {b}, C — {c}, ниже — D (контакты не предлагаются). Открыть контакт можно только при достоверности от порога и без пробелов, требующих проверки.", {
            a: groupLabel.A,
            b: groupLabel.B,
            c: groupLabel.C,
          })}
        </p>
        <div className="mt-2 flex flex-wrap gap-3">
          {num("highly", "A от, %")}
          {num("recommended", "B от, %")}
          {num("review", "C от, %")}
          {num("minConfidence", "Достоверность от, %")}
        </div>
        {!thValid && <p className="mt-1 text-[12px] text-bad">{t("Пороги групп должны убывать: A > B > C, все — от 0 до 100.")}</p>}
        {manage && (
          <div className="mt-2 flex flex-wrap gap-2">
            <button type="button" className={button} disabled={busy || !thValid} onClick={() => onSave({ thresholds: th })}>
              {t("Сохранить пороги")}
            </button>
            {!v.defaultThresholds && (
              <button type="button" className={button} disabled={busy} onClick={() => onSave({ resetThresholds: true })}>
                {t("По умолчанию (80/65/50, достоверность 50)")}
              </button>
            )}
          </div>
        )}
      </div>

      {confirmAi && (
        <Confirm title="Составить профиль вакансии с помощью AI?" onCancel={() => setConfirmAi(false)} onConfirm={() => {
          setConfirmAi(false);
          onBuild();
        }}>
          <p>{t("AI прочитает описание вакансии OneBase (резюме HH в модель не уходят) и определит роль, отрасль, каналы продаж, обязанности и требования. Это один платный вызов AI.")}</p>
          <p className="mt-2">{t("Профиль, уточнённый HR, не заменяется. После составления оценки найденных пересчитаются без AI.")}</p>
        </Confirm>
      )}
    </div>
  );
}

/**
 * Обратная связь HR: как HR решал по группам A–D, причины отказов, исходы подбора и подсказки, где правила и решения HR расходятся. Правила и веса
 * сами не меняются — менять их решает HR в профиле вакансии.
 */
export function FeedbackCard({ vacancies }: { vacancies: VacancySearch[] }) {
  const t = useT();
  const [vacancyId, setVacancyId] = useState<string>("");
  const [data, setData] = useState<Feedback | null>(null);
  const { error, run } = useAction();
  useEffect(() => {
    run("feedback", async () => setData(await hhSearchApi.feedback(vacancyId || null)));
  }, [vacancyId]); // eslint-disable-line react-hooks/exhaustive-deps

  return (
    <Card title="Обратная связь HR по оценкам">
      <p className="text-[13px] text-ink-3">
        {t("Решения HR, причины отказов и исход подбора сохраняются вместе с оценкой. Подсказки ниже ничего не меняют сами: правила и веса меняет HR в профиле вакансии.")}
      </p>
      <label className="mt-3 flex max-w-md flex-col gap-1 text-[12px] text-ink-3">
        {t("Вакансия")}
        <select className={field} value={vacancyId} onChange={(e) => setVacancyId(e.target.value)}>
          <option value="">{t("Все вакансии")}</option>
          {vacancies.map((v) => (
            <option key={v.vacancyId} value={v.vacancyId}>
              {v.title}
            </option>
          ))}
        </select>
      </label>
      {data && (
        <div className="mt-3 space-y-3">
          <div className="overflow-x-auto">
            <table className="w-full min-w-[640px] text-[13px]">
              <thead>
                <tr className="text-left text-[12px] text-ink-3">
                  <th className="py-1.5 pr-3 font-medium">{t("Группа")}</th>
                  <th className="py-1.5 pr-3 font-medium">{t("Всего")}</th>
                  <th className="py-1.5 pr-3 font-medium">{t("Отобраны")}</th>
                  <th className="py-1.5 pr-3 font-medium">{t("Не подходят")}</th>
                  <th className="py-1.5 pr-3 font-medium">{t("В воронке")}</th>
                  <th className="py-1.5 pr-3 font-medium">{t("Собеседование")}</th>
                  <th className="py-1.5 pr-3 font-medium">{t("Оффер")}</th>
                  <th className="py-1.5 font-medium">{t("Наняты")}</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-line tabular-nums">
                {data.groups.map((g) => (
                  <tr key={g.group}>
                    <td className="py-1.5 pr-3 font-medium text-ink">
                      {g.group} · {t(g.label)}
                    </td>
                    <td className="py-1.5 pr-3">{g.total}</td>
                    <td className="py-1.5 pr-3">{g.shortlisted}</td>
                    <td className="py-1.5 pr-3">{g.rejected}</td>
                    <td className="py-1.5 pr-3">{g.added}</td>
                    <td className="py-1.5 pr-3">{g.interview}</td>
                    <td className="py-1.5 pr-3">{g.offer}</td>
                    <td className="py-1.5">{g.hired}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          {data.reasons.length > 0 && (
            <p className="flex flex-wrap items-center gap-1.5 text-[13px] text-ink-2">
              {t("Причины отказов")}:
              {data.reasons.map((r) => (
                <Pill key={r.code}>
                  {t(r.label)} · {r.count}
                </Pill>
              ))}
            </p>
          )}
          {data.suggestions.length > 0 ? (
            <ul className="list-disc space-y-0.5 pl-5 text-[13px] text-warn">
              {data.suggestions.map((s, i) => (
                <li key={i}>{t(s.template, { ...s.params, reason: s.params.reason ? t(s.params.reason) : "" })}</li>
              ))}
            </ul>
          ) : (
            <p className="text-[13px] text-ink-3">{t("Расхождений между оценками и решениями HR пока не видно.")}</p>
          )}
        </div>
      )}
      <ErrorText error={error} />
    </Card>
  );
}
