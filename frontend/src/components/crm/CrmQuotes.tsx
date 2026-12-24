"use client";

import Link from "next/link";
import { useEffect, useState } from "react";
import { Plus } from "lucide-react";
import { ErrorNote } from "@/components/tasks/TaskBadges";
import { useT } from "@/i18n/client";
import { bff } from "@/lib/bff";
import { dateLabel, type FormData, type Page, type Ref } from "@/lib/crm";
import { quoteStatusLabels, quoteStatuses, quoteStatusTone, sumText, type QuoteRow, type QuoteSettings, type QuoteStatus } from "@/lib/quotes";
import { card, Empty, Field, input, json, notNumber, numOrNull, Panel, primary, secondary, td, th, useCrmAction } from "./CrmKit";
import { FilterSelect, Pager, SearchBox, Toggle } from "./CrmLists";

export function QuoteStatusBadge({ status, expired = false }: { status: QuoteStatus; expired?: boolean }) {
  const t = useT();
  return (
    <span className={`inline-flex whitespace-nowrap rounded-full px-2 py-0.5 text-xs font-medium ${expired ? "bg-warn-soft text-warn" : quoteStatusTone[status]}`}>
      {expired ? t("Срок истёк") : t(quoteStatusLabels[status])}
    </span>
  );
}

const sum = (value: number) => sumText(value).replace(/ /g, " ");

// ---------- Список ----------

/** «CRM → КП»: поиск по номеру, клиенту, оборудованию и позициям; статус, свои. */
export function QuotesView({ data, form }: { data: Page<QuoteRow>; form: FormData }) {
  const t = useT();
  return (
    <div className="space-y-3">
      <div className="flex flex-wrap items-center gap-2">
        <SearchBox placeholder="Номер, клиент, оборудование, артикул" />
        <FilterSelect name="status" label="Статус" all="Все статусы" items={quoteStatuses.map((s) => ({ value: s, label: t(quoteStatusLabels[s]) }))} />
        {form.manages && <FilterSelect name="manager" label="Менеджер" all="Все менеджеры" items={form.managers.map((m) => ({ value: m.id, label: m.name }))} />}
        <Toggle name="mine" label="Мои" />
      </div>
      <div className={`${card} overflow-x-auto`}>
        {data.items.length === 0 ? (
          <Empty text="КП пока нет." />
        ) : (
          <table className="w-full min-w-[760px]">
            <thead>
              <tr>
                <th className={th}>{t("№")}</th>
                <th className={th}>{t("Дата")}</th>
                <th className={th}>{t("Клиент")}</th>
                <th className={th}>{t("Оборудование")}</th>
                <th className={`${th} text-right`}>{t("Итого с НДС, сум")}</th>
                <th className={th}>{t("Действительно до")}</th>
                <th className={th}>{t("Статус")}</th>
                <th className={th}>{t("Менеджер")}</th>
              </tr>
            </thead>
            <tbody>
              {data.items.map((q) => (
                <tr key={q.id} className="hover:bg-muted/50">
                  <td className={td}>
                    <Link href={`/crm/quotes/${q.id}`} className="font-medium text-accent hover:underline">
                      {q.number}
                    </Link>
                  </td>
                  <td className={td}>{dateLabel(q.date)}</td>
                  <td className={td}>
                    <Link href={`/crm/clients/${q.client.id}`} className="hover:text-accent">
                      {q.client.name}
                    </Link>
                    {q.deal && (
                      <Link href={`/crm/deals/${q.deal.id}`} className="mt-0.5 block text-xs text-ink-3 hover:text-accent">
                        {t("Сделка: {d}", { d: q.deal.name })}
                      </Link>
                    )}
                  </td>
                  <td className={`${td} text-ink-2`}>{q.equipmentText ?? "—"}</td>
                  <td className={`${td} text-right tabular-nums`}>{sum(q.total)}</td>
                  <td className={td}>{dateLabel(q.validUntil)}</td>
                  <td className={td}>
                    <QuoteStatusBadge status={q.status} expired={q.expired} />
                  </td>
                  <td className={`${td} text-ink-2`}>{q.manager?.name ?? "—"}</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </div>
      <Pager page={data.page} pageSize={data.pageSize} total={data.total} />
    </div>
  );
}

/** КП клиента в его карточке: последние, ссылка на все и «Новое КП». */
export function ClientQuotesPanel({ client }: { client: Ref }) {
  const t = useT();
  const [items, setItems] = useState<QuoteRow[] | null>(null);
  useEffect(() => {
    let stale = false;
    bff<Page<QuoteRow>>(`crm/quotes?client=${client.id}&pageSize=5`)
      .then((page) => !stale && setItems(page.items))
      .catch(() => !stale && setItems([]));
    return () => {
      stale = true;
    };
  }, [client.id]);
  return (
    <Panel
      title="Коммерческие предложения"
      action={
        <Link href={`/crm/quotes/new?client=${client.id}`} className={secondary}>
          <Plus className="size-4" aria-hidden /> {t("Новое КП")}
        </Link>
      }>
      {items === null ? (
        <p className="text-sm text-ink-3">{t("Загрузка…")}</p>
      ) : items.length === 0 ? (
        <Empty text="КП клиенту ещё не выставляли." />
      ) : (
        <ul className="divide-y divide-line">
          {items.map((q) => (
            <li key={q.id} className="flex flex-wrap items-center gap-2 py-2 text-sm">
              <Link href={`/crm/quotes/${q.id}`} className="font-medium text-accent hover:underline">
                {t("КП № {n}", { n: q.number })}
              </Link>
              <span className="text-ink-3">{dateLabel(q.date)}</span>
              <span className="min-w-0 flex-1 truncate text-ink-2">
                {[q.equipmentText, q.deal ? t("Сделка: {d}", { d: q.deal.name }) : null].filter(Boolean).join(" · ")}
              </span>
              <span className="tabular-nums">{sum(q.total)}</span>
              <QuoteStatusBadge status={q.status} expired={q.expired} />
            </li>
          ))}
          <li className="pt-2 text-sm">
            <Link href={`/crm/quotes?client=${client.id}`} className="text-accent hover:underline">
              {t("Все КП клиента")}
            </Link>
          </li>
        </ul>
      )}
    </Panel>
  );
}

const text = (value: number | null | undefined) => (value === null || value === undefined ? "" : String(value).replace(".", ","));
const n = (value: string) => numOrNull(value);

// ---------- Настройки КП ----------

type SettingsState = Record<
  | "supplierName"
  | "inn"
  | "legalAddress"
  | "bankAccount"
  | "bankName"
  | "mfo"
  | "officeAddress"
  | "phone"
  | "email"
  | "website"
  | "signerName"
  | "signerTitle"
  | "accentColor"
  | "vat"
  | "margin"
  | "duty"
  | "roundTo"
  | "paymentTerms"
  | "deliveryTime"
  | "deliveryTerms"
  | "warranty"
  | "validDays",
  string
> & { logo: string | null };

function settingsState(s: QuoteSettings): SettingsState {
  const p = s.supplier;
  return {
    supplierName: p.name ?? "",
    inn: p.inn ?? "",
    legalAddress: p.legalAddress ?? "",
    bankAccount: p.bankAccount ?? "",
    bankName: p.bankName ?? "",
    mfo: p.mfo ?? "",
    officeAddress: p.officeAddress ?? "",
    phone: p.phone ?? "",
    email: p.email ?? "",
    website: p.website ?? "",
    signerName: p.signerName ?? "",
    signerTitle: p.signerTitle ?? "",
    accentColor: p.accentColor,
    logo: p.logo,
    vat: text(s.vatPercent),
    margin: text(s.marginPercent),
    duty: text(s.dutyPercent),
    roundTo: text(s.roundTo),
    paymentTerms: s.paymentTerms ?? "",
    deliveryTime: s.deliveryTime ?? "",
    deliveryTerms: s.deliveryTerms ?? "",
    warranty: s.warranty ?? "",
    validDays: s.validDays ? String(s.validDays) : "",
  };
}

const supplierFields: [keyof SettingsState, string, string?][] = [
  ["supplierName", "Поставщик", "ООО «…»"],
  ["inn", "ИНН"],
  ["legalAddress", "Юридический адрес"],
  ["officeAddress", "Адрес офиса"],
  ["bankAccount", "Расчётный счёт"],
  ["bankName", "Банк"],
  ["mfo", "МФО"],
  ["phone", "Телефон"],
  ["email", "Почта"],
  ["website", "Сайт"],
  ["signerName", "Кто подписывает", "Иванов И. И."],
  ["signerTitle", "Должность", "Директор"],
];

/** «CRM → Настройки → КП» (руководитель продаж): реквизиты для шапки, блока «Поставщик», подписи и подвала; логотип; значения по умолчанию. */
export function QuoteSettingsPanel({ settings }: { settings: QuoteSettings }) {
  const t = useT();
  const [state, setState] = useState(() => settingsState(settings));
  const [run, busy, error, setError] = useCrmAction();
  const [saved, setSaved] = useState(false);
  const set = (patch: Partial<SettingsState>) => {
    setSaved(false);
    setState((s) => ({ ...s, ...patch }));
  };
  const pickLogo = (file: File | undefined) => {
    if (!file) return;
    if (!/^image\/(png|jpeg)$/.test(file.type) || file.size > 400_000) {
      setError(t("Логотип — картинка PNG или JPEG до 400 КБ."));
      return;
    }
    const reader = new FileReader();
    reader.onload = () => set({ logo: String(reader.result) });
    reader.readAsDataURL(file);
  };
  const submit = (e: React.FormEvent) => {
    e.preventDefault();
    const bad = notNumber([
      ["НДС", state.vat],
      ["Маржа", state.margin],
      ["Пошлина", state.duty],
      ["Округление", state.roundTo],
      ["Срок действия", state.validDays],
    ]);
    if (bad) {
      setError(t("{field} — не число.", { field: bad }));
      return;
    }
    void run(
      "crm/quote-settings",
      json("PUT", {
        supplierName: state.supplierName,
        inn: state.inn,
        legalAddress: state.legalAddress,
        bankAccount: state.bankAccount,
        bankName: state.bankName,
        mfo: state.mfo,
        officeAddress: state.officeAddress,
        phone: state.phone,
        email: state.email,
        website: state.website,
        signerName: state.signerName,
        signerTitle: state.signerTitle,
        logo: state.logo,
        accentColor: state.accentColor,
        vatPercent: n(state.vat),
        marginPercent: n(state.margin),
        dutyPercent: n(state.duty),
        roundTo: n(state.roundTo),
        paymentTerms: state.paymentTerms,
        deliveryTime: state.deliveryTime,
        deliveryTerms: state.deliveryTerms,
        warranty: state.warranty,
        validDays: n(state.validDays),
      }),
      () => setSaved(true),
    );
  };
  return (
    <Panel title="Коммерческие предложения (КП)">
      <form onSubmit={submit} className="space-y-4">
        <p className="text-sm text-ink-2">
          {t("Реквизиты печатаются в шапке, блоке «Поставщик», подписи и подвале КП. В выставленном КП сохраняются реквизиты на момент выставления.")}
        </p>
        <div className="grid gap-3 sm:grid-cols-2">
          {supplierFields.map(([name, label, placeholder]) => (
            <Field key={name} label={label} wide={name === "supplierName" || name === "legalAddress" || name === "officeAddress"}>
              <input value={state[name] as string} onChange={(e) => set({ [name]: e.target.value })} className={input} placeholder={placeholder} />
            </Field>
          ))}
          <Field label="Логотип" hint="PNG или JPEG до 400 КБ; печатается шириной 112 pt (≈ 4 см).">
            <div className="flex items-center gap-3">
              {state.logo ? (
                // eslint-disable-next-line @next/next/no-img-element -- data URL из настроек, не картинка сайта
                <img src={state.logo} alt={t("Логотип")} className="h-10 max-w-48 object-contain" />
              ) : (
                <span className="text-sm text-ink-3">{t("Нет — в шапке будет название")}</span>
              )}
              <label className={`${secondary} cursor-pointer`}>
                {t("Выбрать файл")}
                <input type="file" accept="image/png,image/jpeg" className="sr-only" onChange={(e) => pickLogo(e.target.files?.[0])} />
              </label>
              {state.logo && (
                <button type="button" onClick={() => set({ logo: null })} className="text-xs text-ink-3 hover:text-bad">
                  {t("Убрать")}
                </button>
              )}
            </div>
          </Field>
          <Field label="Цвет КП" hint="Заголовки, шапка таблицы, итог.">
            <div className="flex items-center gap-2">
              <input type="color" value={state.accentColor} onChange={(e) => set({ accentColor: e.target.value })} className="h-10 w-14 rounded border border-line" />
              <input value={state.accentColor} onChange={(e) => set({ accentColor: e.target.value })} className={`${input} w-28`} maxLength={7} />
            </div>
          </Field>
        </div>
        <h3 className="text-sm font-semibold text-ink">{t("Для нового КП")}</h3>
        <div className="grid gap-3 sm:grid-cols-3">
          <Field label="Маржа, %" hint="Цена = себестоимость ÷ (1 − маржа)">
            <input value={state.margin} onChange={(e) => set({ margin: e.target.value })} className={input} inputMode="decimal" />
          </Field>
          <Field label="НДС, %">
            <input value={state.vat} onChange={(e) => set({ vat: e.target.value })} className={input} inputMode="decimal" />
          </Field>
          <Field label="Пошлина под заказ, %">
            <input value={state.duty} onChange={(e) => set({ duty: e.target.value })} className={input} inputMode="decimal" />
          </Field>
          <Field label="Округление цены, сум">
            <input value={state.roundTo} onChange={(e) => set({ roundTo: e.target.value })} className={input} inputMode="decimal" />
          </Field>
          <Field label="Срок действия, дней" hint="Пусто — до конца месяца">
            <input value={state.validDays} onChange={(e) => set({ validDays: e.target.value })} className={input} inputMode="numeric" />
          </Field>
          <div />
          <Field label="Условия оплаты">
            <input value={state.paymentTerms} onChange={(e) => set({ paymentTerms: e.target.value })} className={input} maxLength={500} />
          </Field>
          <Field label="Срок поставки">
            <input value={state.deliveryTime} onChange={(e) => set({ deliveryTime: e.target.value })} className={input} maxLength={500} />
          </Field>
          <Field label="Условия поставки">
            <input value={state.deliveryTerms} onChange={(e) => set({ deliveryTerms: e.target.value })} className={input} maxLength={500} />
          </Field>
          <Field label="Гарантия" hint="Печатается в «Условиях» КП.">
            <input value={state.warranty} onChange={(e) => set({ warranty: e.target.value })} className={input} maxLength={500} placeholder="12 месяцев" />
          </Field>
        </div>
        <p className="text-xs text-ink-3">
          {t("Курсы EUR и USD для нового КП берутся из «Финансы → Платёжный календарь → Курсы плана»: сейчас EUR {eur}, USD {usd}. В КП курс можно поправить.", {
            eur: settings.eurRate ? sum(settings.eurRate) : "—",
            usd: settings.usdRate ? sum(settings.usdRate) : "—",
          })}
        </p>
        <ErrorNote text={error} />
        <div className="flex items-center gap-3">
          <button type="submit" disabled={busy} className={primary}>
            {t("Сохранить")}
          </button>
          {saved && <span className="text-sm text-ok">{t("Сохранено")}</span>}
        </div>
      </form>
    </Panel>
  );
}
