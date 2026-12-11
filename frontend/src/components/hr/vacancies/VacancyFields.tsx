"use client";

import { useT } from "@/i18n/client";
import { employmentLabel } from "@/lib/recruitment";

/** Поля вакансии в форме HR (строки — как в полях ввода): должность, город, занятость, зарплата, описание, требования, условия, сколько человек. */
export type VacancyDraft = {
  title: string;
  city: string;
  employment: string;
  salaryFrom: string;
  salaryTo: string;
  description: string;
  requirements: string;
  conditions: string;
  headcount: string;
};

export const inputCls = "w-full rounded-[9px] border border-line bg-surface px-3 text-[14px] text-ink outline-none focus:border-accent focus:ring-2 focus:ring-accent/25";
export const labelCls = "mb-1 block text-[12.5px] font-medium text-ink-2";
export const primaryCls = "flex h-10 items-center gap-1.5 rounded-[10px] bg-accent px-4 text-[13.5px] font-semibold text-white hover:bg-accent-strong disabled:opacity-60";
export const buttonCls = "flex h-10 items-center gap-1.5 rounded-[10px] border border-line px-3.5 text-[13.5px] font-medium text-ink hover:bg-muted disabled:opacity-60";

/** Тело VacancyInput для API: пустые строки — null, числа — числами. */
export function vacancyBody(d: VacancyDraft, departmentId: string) {
  return {
    title: d.title.trim(),
    departmentId,
    description: d.description.trim() || null,
    requirements: d.requirements.trim() || null,
    conditions: d.conditions.trim() || null,
    salaryFrom: d.salaryFrom ? Number(d.salaryFrom) : null,
    salaryTo: d.salaryTo ? Number(d.salaryTo) : null,
    city: d.city.trim() || null,
    employmentType: d.employment || null,
    headcount: Number(d.headcount || 1),
    recruiterId: null,
  };
}

/** Поля вакансии; maxHeadcount — не больше свободных ставок узла. */
export function VacancyFields({ draft, onChange, maxHeadcount = 100 }: { draft: VacancyDraft; onChange: (d: VacancyDraft) => void; maxHeadcount?: number }) {
  const t = useT();
  const set = (patch: Partial<VacancyDraft>) => onChange({ ...draft, ...patch });
  return (
    <>
      <label>
        <span className={labelCls}>{t("Должность")} *</span>
        <input value={draft.title} onChange={(e) => set({ title: e.target.value })} maxLength={200} className={`${inputCls} h-10`} />
      </label>
      <div className="grid grid-cols-2 gap-3">
        <label>
          <span className={labelCls}>{t("Город")}</span>
          <input value={draft.city} onChange={(e) => set({ city: e.target.value })} maxLength={100} className={`${inputCls} h-10`} />
        </label>
        <label>
          <span className={labelCls}>{t("Занятость")}</span>
          <select value={draft.employment} onChange={(e) => set({ employment: e.target.value })} className={`${inputCls} h-10`}>
            {Object.entries(employmentLabel).map(([k, v]) => (
              <option key={k} value={k}>
                {t(v)}
              </option>
            ))}
          </select>
        </label>
        <label>
          <span className={labelCls}>{t("Зарплата от, сум")}</span>
          <input type="number" min={0} value={draft.salaryFrom} onChange={(e) => set({ salaryFrom: e.target.value })} className={`${inputCls} h-10 tabular-nums`} />
        </label>
        <label>
          <span className={labelCls}>{t("до, сум")}</span>
          <input type="number" min={0} value={draft.salaryTo} onChange={(e) => set({ salaryTo: e.target.value })} className={`${inputCls} h-10 tabular-nums`} />
        </label>
      </div>
      <label>
        <span className={labelCls}>{t("Описание")}</span>
        <textarea value={draft.description} onChange={(e) => set({ description: e.target.value })} rows={3} className={`${inputCls} py-2`} />
      </label>
      <label>
        <span className={labelCls}>{t("Требования")}</span>
        <textarea value={draft.requirements} onChange={(e) => set({ requirements: e.target.value })} rows={2} className={`${inputCls} py-2`} placeholder={t("Опыт продаж FMCG, свой транспорт…")} />
      </label>
      <label>
        <span className={labelCls}>{t("Условия")}</span>
        <textarea value={draft.conditions} onChange={(e) => set({ conditions: e.target.value })} rows={2} className={`${inputCls} py-2`} placeholder={t("График, оформление, бонусы…")} />
      </label>
      <label className="w-32">
        <span className={labelCls}>{t("Сколько человек")}</span>
        <input type="number" min={1} max={maxHeadcount} value={draft.headcount} onChange={(e) => set({ headcount: e.target.value })} className={`${inputCls} h-10 tabular-nums`} />
      </label>
    </>
  );
}

/** Галочка с пояснением («Открыть вакансию сразу», «Запустить поиск на HeadHunter»). */
export function Check({ checked, onChange, title, hint }: { checked: boolean; onChange: (v: boolean) => void; title: string; hint: string }) {
  return (
    <label className="flex cursor-pointer items-start gap-2.5">
      <input type="checkbox" checked={checked} onChange={(e) => onChange(e.target.checked)} className="mt-0.5 size-4 accent-[var(--color-accent)]" />
      <span>
        <span className="block text-[13.5px] font-medium text-ink">{title}</span>
        <span className="block text-[12px] text-ink-3">{hint}</span>
      </span>
    </label>
  );
}
