"use client";

import Link from "next/link";
import { useEffect, useState } from "react";
import { Ban, PackageMinus, Pencil, Plus, Truck, Undo2 } from "lucide-react";
import { Sheet } from "@/components/Sheet";
import { area, danger, Empty, Field, FormFooter, input, json, notNumber, numOrNull, orNull, Panel, secondary, td, th, useCrmAction } from "@/components/crm/CrmKit";
import { ErrorNote } from "@/components/tasks/TaskBadges";
import { useT } from "@/i18n/client";
import { bff } from "@/lib/bff";
import { momentLabel, qty, sum } from "@/lib/crm";
import {
  isStockPart,
  issuable,
  newKey,
  partStageLabels,
  partStageTone,
  partPurchase,
  partUnitPrice,
  priceSourceText,
  returnable,
  type ServiceCard,
  type ServicePart,
  type ServicePartOption,
} from "@/lib/service";

const num = `${td} whitespace-nowrap text-right tabular-nums`;
const numTh = `${th} text-right`;

/**
 * Блок «Запчасти»: строки карточкой склада — артикул, наименование, количество, остаток и доступно, источник цены, закупочная цена, цена
 * продажи, сумма, статус выдачи; передать на склад и в снабжение, выдать из резерва, вернуть, отменить строку. Прежние строки (позиция 1С
 * или название) — как раньше. Ниже — заявки снабжения и складские документы по заявке.
 */
export function PartsPanel({ data, editable, onEditLegacy }: { data: ServiceCard; editable: boolean; onEditLegacy: (part: ServicePart | "new") => void }) {
  const t = useT();
  const r = data.ticket;
  const diagnosed = data.details?.warranty !== null && data.details?.warranty !== undefined;
  const [adding, setAdding] = useState<ServicePart | "new" | null>(null);
  const [issuing, setIssuing] = useState(false);
  const [returning, setReturning] = useState(false);
  const [cancelling, setCancelling] = useState<ServicePart | null>(null);
  const [run, busy, error] = useCrmAction();
  const parts = data.partLines;
  const toSupply = parts.filter((p) => isStockPart(p) && !p.cancelled && !p.requestId);
  const canIssue = parts.some((p) => issuable(p) > 0);
  const canReturn = parts.some((p) => returnable(p) > 0);
  const supply = () => {
    if (window.confirm(t("Передать {n} поз. на склад и в снабжение? Имеющееся на складе зарезервируется под заявку, недостающее уйдёт в закупку.", { n: toSupply.length })))
      void run(`service/tickets/${r.id}/parts/supply`, json("POST", { clientKey: newKey() }));
  };
  const actions = editable ? (
    <div className="flex flex-wrap justify-end gap-2">
      {toSupply.length > 0 && diagnosed && (
        <button type="button" onClick={supply} disabled={busy} className={secondary}>
          <Truck className="size-4" aria-hidden /> {t("На склад и в снабжение")}
        </button>
      )}
      {canIssue && (
        <button type="button" onClick={() => setIssuing(true)} disabled={busy} className={secondary}>
          <PackageMinus className="size-4" aria-hidden /> {t("Выдать")}
        </button>
      )}
      {canReturn && (
        <button type="button" onClick={() => setReturning(true)} disabled={busy} className={secondary}>
          <Undo2 className="size-4" aria-hidden /> {t("Возврат")}
        </button>
      )}
      <button type="button" onClick={() => setAdding("new")} className={secondary}>
        <Plus className="size-4" aria-hidden /> {t("Запчасть")}
      </button>
    </div>
  ) : undefined;
  return (
    <Panel title="Запчасти" action={actions}>
      <ErrorNote text={error} />
      {editable && toSupply.length > 0 && !diagnosed && (
        <p className="mb-3 rounded-lg bg-warn-soft px-3 py-2 text-sm text-warn">{t("Передать запчасти на склад можно после диагноза с решением по гарантии.")}</p>
      )}
      {parts.length === 0 ? (
        <Empty text="Запчастей нет." />
      ) : (
        <div className="-mx-4 overflow-x-auto">
          <table className="w-full min-w-[1040px] border-collapse">
            <thead>
              <tr>
                <th className={th}>{t("Артикул")}</th>
                <th className={th}>{t("Наименование")}</th>
                <th className={numTh}>{t("Кол-во")}</th>
                <th className={numTh}>{t("На складе")}</th>
                <th className={th}>{t("Источник цены")}</th>
                <th className={numTh}>{t("Закупка, сум")}</th>
                <th className={numTh}>{t("Цена, сум")}</th>
                <th className={numTh}>{t("Сумма, сум")}</th>
                <th className={th}>{t("Выдача")}</th>
                {editable && <th className={th} />}
              </tr>
            </thead>
            <tbody>
              {parts.map((p) => (
                <PartRow key={p.id} p={p} editable={editable} onEdit={() => (isStockPart(p) ? setAdding(p) : onEditLegacy(p))} onCancel={() => setCancelling(p)} />
              ))}
            </tbody>
          </table>
        </div>
      )}
      {((data.supply?.length ?? 0) > 0 || (data.documents?.length ?? 0) > 0) && (
        <div className="mt-4 grid gap-3 border-t border-line pt-3 text-sm sm:grid-cols-2">
          {(data.supply?.length ?? 0) > 0 && (
            <div>
              <div className="mb-1 text-xs font-medium text-ink-3">{t("Заявки снабжения")}</div>
              <ul className="space-y-1">
                {data.supply!.map((s) => (
                  <li key={s.id}>
                    <Link href={`/requests/${s.id}`} className="text-accent hover:underline">
                      {s.number}
                    </Link>{" "}
                    <span className="text-ink-3">· {t(s.statusLabel)} · {momentLabel(s.createdAt)}</span>
                  </li>
                ))}
              </ul>
            </div>
          )}
          {(data.documents?.length ?? 0) > 0 && (
            <div>
              <div className="mb-1 text-xs font-medium text-ink-3">{t("Документы склада")}</div>
              <ul className="space-y-1">
                {data.documents!.map((d) => (
                  <li key={d.id}>
                    <span className="font-medium text-ink">{d.number}</span> <span className="text-ink-3">· {momentLabel(d.at)}</span>
                    <div className="text-xs text-ink-2">
                      {d.lines}
                      {d.receiver ? ` · ${t("получил")}: ${d.receiver}` : ""}
                    </div>
                  </li>
                ))}
              </ul>
            </div>
          )}
        </div>
      )}
      <StockPartSheet ticketId={r.id} part={adding} onClose={() => setAdding(null)} />
      <IssueSheet ticketId={r.id} open={issuing} parts={parts} engineer={r.engineer?.name ?? ""} onClose={() => setIssuing(false)} />
      <ReturnSheet ticketId={r.id} open={returning} parts={parts} onClose={() => setReturning(false)} />
      <CancelPartSheet part={cancelling} onClose={() => setCancelling(null)} />
    </Panel>
  );
}

function PartRow({ p, editable, onEdit, onCancel }: { p: ServicePart; editable: boolean; onEdit: () => void; onCancel: () => void }) {
  const t = useT();
  const stock = isStockPart(p);
  const purchase = partPurchase(p);
  const price = partUnitPrice(p);
  const issued = p.issuedQty ?? 0;
  const returned = p.returnedQty ?? 0;
  // Изменить — прежнюю строку и строку склада, ещё не переданную на склад; переданную — только отменить невыданное.
  const canEdit = editable && !p.cancelled && (!stock || !p.requestId);
  const canCancel = editable && stock && !p.cancelled && issued < p.quantity;
  return (
    <tr className={p.cancelled ? "text-ink-3 line-through decoration-ink-3/50" : undefined}>
      <td className={`${td} whitespace-nowrap text-ink-2`}>{p.article ?? p.code ?? "—"}</td>
      <td className={td}>
        <div className="text-ink">{p.name}</div>
        {!stock && p.itemId && <div className="text-xs text-ink-3">{t("из 1С")}</div>}
        {(p.models?.length ?? 0) > 0 && <div className="text-xs text-ink-3">{t("подходит")}: {p.models!.join(", ")}</div>}
      </td>
      <td className={num}>
        {qty(p.quantity)} {p.unit ?? ""}
      </td>
      <td className={num}>
        {stock ? (
          <>
            {qty(p.onHand ?? 0)}
            <div className="text-xs text-ink-3">{t("доступно {n}", { n: qty(p.available ?? 0) })}</div>
          </>
        ) : (
          "—"
        )}
      </td>
      <td className={`${td} text-ink-2`}>{priceSourceText(p) ? t(priceSourceText(p)!) : "—"}</td>
      <td className={num}>{purchase ? `${sum(purchase.amount)}${purchase.currency ? ` ${purchase.currency}` : ""}` : "—"}</td>
      <td className={num}>{price !== null ? sum(price) : "—"}</td>
      <td className={num}>{sum(p.amount)}</td>
      <td className={td}>
        {stock && p.stage ? (
          <>
            <span className={`inline-flex whitespace-nowrap rounded-full px-2 py-0.5 text-xs font-medium ${partStageTone[p.stage]}`}>{t(partStageLabels[p.stage])}</span>
            <div className="mt-0.5 whitespace-nowrap text-xs text-ink-3">
              {[
                (p.reserved ?? 0) > 0 ? t("в резерве {n}", { n: qty(p.reserved!) }) : null,
                (p.onOrder ?? 0) > 0 ? t("заказано {n}", { n: qty(p.onOrder!) }) : null,
                issued > 0 ? t("выдано {n}", { n: qty(issued) }) : null,
                returned > 0 ? t("возвращено {n}", { n: qty(returned) }) : null,
              ]
                .filter(Boolean)
                .join(" · ")}
            </div>
            {p.requestNumber && <div className="text-xs text-ink-3">{p.requestNumber}</div>}
          </>
        ) : (
          <span className="text-ink-3">—</span>
        )}
      </td>
      {editable && (
        <td className={`${td} whitespace-nowrap text-right`}>
          {canEdit && (
            <button type="button" onClick={onEdit} className="text-ink-3 hover:text-accent" aria-label={t("Изменить")}>
              <Pencil className="size-4" aria-hidden />
            </button>
          )}
          {canCancel && (
            <button type="button" onClick={onCancel} className="ml-2 text-ink-3 hover:text-bad" aria-label={t("Отменить строку")}>
              <Ban className="size-4" aria-hidden />
            </button>
          )}
        </td>
      )}
    </tr>
  );
}

/**
 * Запчасть карточкой склада: поиск по артикулу и названию (склад — с остатком, каталог завода — карточка заведётся), подходящие к модели —
 * выше; нет в поиске — новый артикул и название. Количество; цену продажи даст КП (гарантия — бесплатно).
 */
function StockPartSheet({ ticketId, part, onClose }: { ticketId: string; part: ServicePart | "new" | null; onClose: () => void }) {
  const t = useT();
  const [picked, setPicked] = useState<{ stockItemId: string | null; article: string; name: string; note: string | null } | null>(null);
  const [manual, setManual] = useState({ article: "", name: "" });
  const [quantity, setQuantity] = useState("1");
  const [query, setQuery] = useState("");
  const [options, setOptions] = useState<ServicePartOption[]>([]);
  const [run, busy, error, setError] = useCrmAction();
  useEffect(() => {
    if (part === null) return;
    setQuery("");
    setOptions([]);
    setManual({ article: "", name: "" });
    if (part === "new") {
      setPicked(null);
      setQuantity("1");
    } else {
      setPicked({ stockItemId: part.stockItemId ?? null, article: part.article ?? "", name: part.name, note: null });
      setQuantity(String(part.quantity));
    }
  }, [part]);
  useEffect(() => {
    if (part === null || query.trim().length < 2) {
      setOptions([]);
      return;
    }
    let live = true;
    const timer = window.setTimeout(() => {
      bff<ServicePartOption[]>(`service/parts/search?q=${encodeURIComponent(query.trim())}&ticket=${ticketId}&take=15`)
        .then((list) => live && setOptions(list))
        .catch(() => live && setOptions([]));
    }, 250);
    return () => {
      live = false;
      window.clearTimeout(timer);
    };
  }, [part, query, ticketId]);
  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (notNumber([[t("Количество"), quantity]])) {
      setError(t("{field} — не число.", { field: t("Количество") }));
      return;
    }
    const body = picked
      ? { stockItemId: picked.stockItemId, article: picked.stockItemId ? null : picked.article, name: picked.name, quantity: numOrNull(quantity) }
      : { stockItemId: null, article: orNull(manual.article), name: orNull(manual.name), quantity: numOrNull(quantity) };
    if (part === "new") await run(`service/tickets/${ticketId}/parts`, json("POST", { itemId: null, price: null, amount: null, ...body }), onClose);
    else if (part) await run(`service/parts/${part.id}`, json("PUT", { itemId: null, price: null, amount: null, ...body }), onClose);
  };
  const remove = async () => {
    if (part && part !== "new" && window.confirm(t("Удалить запчасть?"))) await run(`service/parts/${part.id}`, json("DELETE"), onClose);
  };
  return (
    <Sheet open={part !== null} onClose={onClose} title={t(part === "new" ? "Новая запчасть" : "Запчасть")}
      footer={<FormFooter busy={busy} error={error} onCancel={onClose} extra={part && part !== "new" ? <button type="button" onClick={() => void remove()} className={danger}>{t("Удалить")}</button> : undefined} />}>
      <form id="crm-form" onSubmit={submit} className="grid gap-3 sm:grid-cols-2">
        <Field label="Запчасть" wide hint="артикул или название: склад и каталог завода; подходящие к модели оборудования заявки — выше">
          {picked ? (
            <div className="flex items-center gap-2">
              <div className={`${input} flex min-w-0 items-center gap-2 truncate`}>
                <span className="text-ink-3">{picked.article}</span> <span className="truncate">{picked.name}</span>
              </div>
              <button type="button" onClick={() => setPicked(null)} className={secondary}>
                {t("Другая")}
              </button>
            </div>
          ) : (
            <>
              <input value={query} onChange={(e) => setQuery(e.target.value)} className={input} placeholder={t("Артикул или название")} autoFocus />
              {options.length > 0 && (
                <ul className="mt-1.5 max-h-60 overflow-y-auto rounded-lg border border-line">
                  {options.map((o) => (
                    <li key={o.itemId ?? o.catalogPartId ?? o.article}>
                      <button type="button" onClick={() => {
                        setPicked({ stockItemId: o.itemId, article: o.article, name: o.name, note: null });
                        setOptions([]);
                      }} className="block w-full px-3 py-2 text-left text-sm hover:bg-muted">
                        <div className="flex items-center gap-2">
                          <span className="text-ink-3">{o.article}</span>
                          <span className="text-ink">{o.name}</span>
                          {o.fits && <span className="rounded-full bg-ok-soft px-1.5 text-xs text-ok">{t("подходит к модели")}</span>}
                        </div>
                        <div className="text-xs text-ink-3">
                          {o.itemId
                            ? t("на складе {n}, доступно {a}", { n: qty(o.onHand), a: qty(o.available) }) + (o.unitCost !== null ? ` · ${t("себестоимость {s} сум", { s: sum(o.unitCost) })}` : "")
                            : t("каталог завода — карточка склада заведётся")}
                        </div>
                      </button>
                    </li>
                  ))}
                </ul>
              )}
            </>
          )}
        </Field>
        {!picked && (
          <>
            <Field label="Новый артикул" hint="если в поиске нет — заведётся карточка склада">
              <input className={input} value={manual.article} onChange={(e) => setManual((m) => ({ ...m, article: e.target.value }))} maxLength={64} />
            </Field>
            <Field label="Название">
              <input className={input} value={manual.name} onChange={(e) => setManual((m) => ({ ...m, name: e.target.value }))} maxLength={300} />
            </Field>
          </>
        )}
        <Field label="Количество">
          <input inputMode="decimal" className={input} value={quantity} onChange={(e) => setQuantity(e.target.value)} required />
        </Field>
      </form>
    </Sheet>
  );
}

type Qty = Record<string, string>;

/** Строки выдачи или возврата: запчасть, сколько можно, поле количества. */
function QtyLines({ parts, max, values, onChange, hint }: { parts: ServicePart[]; max: (p: ServicePart) => number; values: Qty; onChange: (v: Qty) => void; hint: string }) {
  const t = useT();
  return (
    <div className="sm:col-span-2">
      <table className="w-full border-collapse">
        <thead>
          <tr>
            <th className={th}>{t("Запчасть")}</th>
            <th className={numTh}>{t(hint)}</th>
            <th className={`${numTh} w-28`}>{t("Количество")}</th>
          </tr>
        </thead>
        <tbody>
          {parts.map((p) => (
            <tr key={p.id}>
              <td className={td}>
                <div className="text-ink">{p.name}</div>
                <div className="text-xs text-ink-3">{p.article}</div>
              </td>
              <td className={num}>
                {qty(max(p))} {p.unit ?? ""}
              </td>
              <td className={`${td} text-right`}>
                <input inputMode="decimal" className={`${input} text-right`} value={values[p.id] ?? ""} onChange={(e) => onChange({ ...values, [p.id]: e.target.value })} />
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

/** Строки с количеством больше нуля; не число или больше доступного — ошибка. */
function linesOf(parts: ServicePart[], values: Qty, max: (p: ServicePart) => number, t: (s: string, v?: Record<string, string | number>) => string) {
  const lines: { partId: string; quantity: number }[] = [];
  for (const p of parts) {
    const text = (values[p.id] ?? "").trim();
    if (!text) continue;
    const n = numOrNull(text);
    if (n === null || n < 0) return { error: t("«{name}»: количество — не число.", { name: p.name }) };
    if (n > max(p)) return { error: t("«{name}»: больше {n} нельзя.", { name: p.name, n: qty(max(p)) }) };
    if (n > 0) lines.push({ partId: p.id, quantity: n });
  }
  return lines.length === 0 ? { error: t("Укажите количество хотя бы по одной запчасти.") } : { lines };
}

/**
 * Выдать из резерва заявки: гарантия — гарантийная выдача (списание на ремонт), платная — продажа клиенту по цене КП со списанием (нужны
 * согласованное КП и оплата до выдачи). Получатель — инженер заявки.
 */
function IssueSheet({ ticketId, open, parts, engineer, onClose }: { ticketId: string; open: boolean; parts: ServicePart[]; engineer: string; onClose: () => void }) {
  const t = useT();
  const ready = parts.filter((p) => issuable(p) > 0);
  const [values, setValues] = useState<Qty>({});
  const [receiver, setReceiver] = useState("");
  const [comment, setComment] = useState("");
  const [key, setKey] = useState("");
  const [run, busy, error, setError] = useCrmAction();
  useEffect(() => {
    if (!open) return;
    setValues(Object.fromEntries(parts.filter((p) => issuable(p) > 0).map((p) => [p.id, String(issuable(p))])));
    setReceiver(engineer);
    setComment("");
    setKey(newKey());
    // Только при открытии: значения по умолчанию — всё, что в резерве.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [open]);
  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    const result = linesOf(ready, values, issuable, t);
    if ("error" in result) {
      setError(result.error ?? null);
      return;
    }
    await run(`service/tickets/${ticketId}/issue`, json("POST", { lines: result.lines, receiver: orNull(receiver), comment: orNull(comment), clientKey: key }), onClose);
  };
  return (
    <Sheet open={open} onClose={onClose} title={t("Выдать запчасти")} subtitle={t("Из резерва заявки; выдача инженеру — это и есть списание")} size="xl"
      footer={<FormFooter busy={busy} error={error} onCancel={onClose} label="Выдать" />}>
      <form id="crm-form" onSubmit={submit} className="grid gap-3 sm:grid-cols-2">
        <QtyLines parts={ready} max={issuable} values={values} onChange={setValues} hint="В резерве" />
        <Field label="Кто получил">
          <input className={input} value={receiver} onChange={(e) => setReceiver(e.target.value)} maxLength={200} />
        </Field>
        <Field label="Комментарий">
          <input className={input} value={comment} onChange={(e) => setComment(e.target.value)} maxLength={500} />
        </Field>
      </form>
    </Sheet>
  );
}

/** Вернуть на склад: от инженера (не пригодилось) или от клиента; причина обязательна. Платная — продажа исправится, лишние деньги — аванс. */
function ReturnSheet({ ticketId, open, parts, onClose }: { ticketId: string; open: boolean; parts: ServicePart[]; onClose: () => void }) {
  const t = useT();
  const ready = parts.filter((p) => returnable(p) > 0);
  const [values, setValues] = useState<Qty>({});
  const [from, setFrom] = useState<"engineer" | "client">("engineer");
  const [reason, setReason] = useState("");
  const [key, setKey] = useState("");
  const [run, busy, error, setError] = useCrmAction();
  useEffect(() => {
    if (!open) return;
    setValues({});
    setFrom("engineer");
    setReason("");
    setKey(newKey());
  }, [open]);
  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    const result = linesOf(ready, values, returnable, t);
    if ("error" in result) {
      setError(result.error ?? null);
      return;
    }
    await run(`service/tickets/${ticketId}/returns`, json("POST", { lines: result.lines, from, reason: orNull(reason), clientKey: key }), onClose);
  };
  return (
    <Sheet open={open} onClose={onClose} title={t("Возврат запчастей на склад")} size="xl" footer={<FormFooter busy={busy} error={error} onCancel={onClose} label="Вернуть" />}>
      <form id="crm-form" onSubmit={submit} className="grid gap-3 sm:grid-cols-2">
        <QtyLines parts={ready} max={returnable} values={values} onChange={setValues} hint="Выдано" />
        <Field label="От кого">
          <select className={input} value={from} onChange={(e) => setFrom(e.target.value as "engineer" | "client")}>
            <option value="engineer">{t("От инженера — не пригодилось")}</option>
            <option value="client">{t("От клиента")}</option>
          </select>
        </Field>
        <Field label="Причина" wide>
          <textarea className={area} rows={2} value={reason} onChange={(e) => setReason(e.target.value)} required maxLength={500} />
        </Field>
      </form>
    </Sheet>
  );
}

/** Отменить строку: невыданный резерв вернётся в доступное, невыданное не закупается; часть выдана — строка останется на выданное. */
function CancelPartSheet({ part, onClose }: { part: ServicePart | null; onClose: () => void }) {
  const t = useT();
  const [reason, setReason] = useState("");
  const [run, busy, error] = useCrmAction();
  useEffect(() => setReason(""), [part]);
  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (part) await run(`service/parts/${part.id}/cancel`, json("POST", { reason: orNull(reason) }), onClose);
  };
  return (
    <Sheet open={part !== null} onClose={onClose} title={t("Запчасть больше не нужна")} subtitle={part?.name}
      footer={<FormFooter busy={busy} error={error} onCancel={onClose} label="Отменить строку" />}>
      <form id="crm-form" onSubmit={submit} className="grid gap-3">
        <p className="text-sm text-ink-2">
          {t("Невыданный резерв вернётся в доступный остаток, невыданное не будет закупаться. Если часть уже выдана — строка останется на выданное количество.")}
        </p>
        <Field label="Причина">
          <textarea className={area} rows={2} value={reason} onChange={(e) => setReason(e.target.value)} required maxLength={500} />
        </Field>
      </form>
    </Sheet>
  );
}

