"use client";

import { useCallback, useEffect, useId, useLayoutEffect, useMemo, useRef, useState } from "react";
import { createPortal } from "react-dom";
import { Calendar, Check, Layers, Loader2, Plus, Truck, X } from "lucide-react";
import { useMediaQuery } from "@/components/tasks/TaskFormParts";
import { showTaskToast } from "@/components/tasks/TaskToast";
import { useT } from "@/i18n/client";
import { bff } from "@/lib/bff";
import {
  dateLabel,
  formKey,
  options,
  qty,
  sum,
  todayIso,
  type FormData,
  type Ref,
  type SaleDocumentView,
  type SaleForm,
  type SalePosted,
  type SaleRow,
  type StockItem,
} from "@/lib/crm";
import {
  canSave,
  chipFor,
  draftFromDocument,
  draftFromRow,
  draftLine,
  draftSnapshot,
  dueFor,
  duplicateOf,
  filledLines,
  headerIssues,
  legacySaleBody,
  lineFromArticle,
  lineFromItem,
  originalOf,
  pickable,
  positionsWord,
  saleDocumentBody,
  saleTotals,
  termChips,
  withStock,
  type SaleDraft,
  type SaleLine,
} from "@/lib/crm-sale";
import { json, useCrmAction } from "../CrmKit";
import palette from "../CrmPalette.module.css";
import { DesktopLines, MobileLines, type LinesProps } from "./SaleLines";
import { ClientCard, ClientSearch, field, Hint, ItemSearch, Label, Select, Step, TermChips } from "./SaleParts";
import styles from "./SaleDialog.module.css";
import { downloadWaybillOrToast, WaybillButton } from "./Waybill";

type Props = { open: boolean; onClose: () => void; form: FormData; sale: SaleRow | null; client?: Ref | null };

/**
 * Окно «Новая отгрузка» (CRM → Продажи): клиент с долгом и просрочкой, дата и направление; позиции со склада (остаток «сейчас → после»,
 * больше остатка — не сохранить) и без склада; срок оплаты по отсрочке клиента (чипы), накладная, продавец, примечание. Сохраняется одной
 * продажей: товар списывается со склада продаж, не хватает — не записывается ничего. На компьютере — окно 680 px, на телефоне — на весь экран.
 * Исправление: продажа из документа — целиком (те же товары и количества — на месте, иначе исправление со сторно), строка до документов
 * продаж — одна позиция, как раньше. Причина исправления обязательна.
 */
export function SaleDialog(props: Props) {
  return props.open ? <SaleWindow {...props} /> : null;
}

const stockUrl = (clientId: string | null, ids: string[]) => {
  const params = new URLSearchParams();
  if (clientId) params.set("client", clientId);
  ids.forEach((id) => params.append("id", id));
  return `crm/stock/items?${params}`;
};

function SaleWindow({ onClose, form, sale, client: preset = null }: Props) {
  const t = useT();
  const uid = useId();
  const desktop = useMediaQuery("(min-width: 768px)");
  const mobile = !desktop;
  const mode: "new" | "document" | "legacy" = !sale ? "new" : sale.saleDocumentId ? "document" : "legacy";
  const keySeq = useRef(0);
  const nextKey = () => `l${++keySeq.current}`;
  const [client, setClient] = useState<Ref | null>(sale?.client ?? preset);
  const [draft, setDraft] = useState<SaleDraft>(() =>
    sale && !sale.saleDocumentId
      ? draftFromRow(sale, nextKey())
      : {
          clientId: sale?.client.id ?? preset?.id ?? null,
          date: sale?.date ?? todayIso(),
          directionId: null,
          lines: sale ? [] : [draftLine(nextKey())],
          dueDate: "",
          termDays: null,
          documentNumber: "",
          managerId: null,
          notes: "",
          reason: "",
        },
  );
  const [baseline, setBaseline] = useState(() => draftSnapshot(draft));
  const [touched, setTouched] = useState(false);
  const [loading, setLoading] = useState(mode === "document");
  const [loadError, setLoadError] = useState<string | null>(null);
  const [docNumber, setDocNumber] = useState<string | null>(sale?.saleNumber ?? null);
  const [docLines, setDocLines] = useState(1);
  const [hints, setHints] = useState<SaleForm | null>(null);
  const [originals, setOriginals] = useState<Record<string, number>>({});
  const [attempted, setAttempted] = useState(false);
  const [searchOpen, setSearchOpen] = useState(false);
  const [flashKey, setFlashKey] = useState<string | null>(null);
  const [noteOpen, setNoteOpen] = useState(() => draft.notes !== "");
  const [directionRequired, setDirectionRequired] = useState(mode === "new" || (mode === "legacy" && sale?.direction != null));
  const [clientKey] = useState(formKey);
  const termTouched = useRef(mode !== "new");
  const focusTarget = useRef<string | null>(null);
  const panel = useRef<HTMLDivElement>(null);
  const clientInput = useRef<HTMLInputElement>(null);
  const [run, busy, error, setError] = useCrmAction();

  const card = hints?.client && hints.client.id === draft.clientId ? hints.client : null;
  const chips = useMemo(() => termChips(card), [card]);
  const locked = sale != null && !sale.canEdit;
  const opts = { attempted, directionRequired, reasonRequired: sale != null };
  const head = headerIssues(draft, opts);
  const totals = saleTotals(draft.lines);
  const dirty = touched && draftSnapshot(draft) !== baseline;
  const savable = !loading && !loadError && !locked && canSave(draft, opts);

  /** Изменение от человека: окно считается изменённым (закрыть — с подтверждением). */
  const update = (change: Partial<SaleDraft> | ((d: SaleDraft) => SaleDraft)) => {
    setTouched(true);
    setDraft((d) => (typeof change === "function" ? change(d) : { ...d, ...change }));
  };

  // Продажа из документа: позиции и остатки их товаров (к доступному добавляется списанное этой продажей).
  useEffect(() => {
    if (mode !== "document" || !sale?.saleDocumentId) return;
    let stale = false;
    (async () => {
      try {
        const view = await bff<SaleDocumentView>(`crm/sale-documents/${sale.saleDocumentId}`);
        const ids = [...new Set(view.lines.flatMap((l) => (l.item ? [l.item.id] : [])))];
        const items = ids.length ? await bff<StockItem[]>(stockUrl(view.client.id, ids)) : [];
        if (stale) return;
        const loaded = draftFromDocument(view, items, () => nextKey());
        setDraft(loaded.draft);
        setBaseline(draftSnapshot(loaded.draft));
        setOriginals(loaded.originals);
        setDocNumber(view.number);
        setDocLines(view.lines.length);
        setNoteOpen(loaded.draft.notes !== "");
        setDirectionRequired(loaded.draft.directionId != null);
        if (view.status === "Cancelled") setLoadError(t("Продажа {number} отменена — исправлять нечего.", { number: view.number }));
      } catch (e) {
        if (!stale) setLoadError(e instanceof Error ? e.message : String(e));
      } finally {
        if (!stale) setLoading(false);
      }
    })();
    return () => {
      stale = true;
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  // Карточка клиента и подсказки: долг, просрочка, отсрочка, менеджер; в новой отгрузке — срок оплаты по отсрочке и единственное направление.
  useEffect(() => {
    let stale = false;
    bff<SaleForm>(`crm/sales/form${draft.clientId ? `?client=${draft.clientId}` : ""}`)
      .then((f) => {
        if (stale) return;
        setHints(f);
        if (mode !== "new") return;
        setDraft((d) => {
          let next = d;
          if (!termTouched.current) {
            const days = f.client?.termDays ?? f.clientTermDays ?? f.defaultTermDays;
            next = { ...next, termDays: days, dueDate: dueFor(next.date, days) };
          }
          if (!next.directionId && f.clientDirections.length === 1) next = { ...next, directionId: f.clientDirections[0] };
          return next;
        });
      })
      .catch(() => !stale && setHints(null));
    return () => {
      stale = true;
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [draft.clientId]);

  // Исправление: какой чип отсрочки соответствует сроку оплаты (не совпал — срок введён вручную, чипы не выбраны).
  useEffect(() => {
    if (mode === "new" || loading) return;
    setDraft((d) => (d.termDays == null ? { ...d, termDays: chipFor(d.date, d.dueDate, card?.termDays ?? null, chips) } : d));
  }, [mode, loading, card, chips]);

  // Фокус: при открытии — в поиск клиента (если клиента нет) или в окно; при закрытии — туда, откуда открыли. Фон не прокручивается.
  useEffect(() => {
    const opener = document.activeElement instanceof HTMLElement ? document.activeElement : null;
    if (!draft.clientId) clientInput.current?.focus();
    else panel.current?.focus({ preventScroll: true });
    const scroller = document.querySelector<HTMLElement>("[data-app-scroll]") ?? document.body;
    const overflow = scroller.style.overflow;
    scroller.style.overflow = "hidden";
    return () => {
      scroller.style.overflow = overflow;
      if (opener?.isConnected) opener.focus({ preventScroll: true });
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  // После выбора товара — фокус в его количество (или в поиск пустой строки).
  useLayoutEffect(() => {
    const target = focusTarget.current;
    if (!target) return;
    const el = panel.current?.querySelector<HTMLElement>(`[data-focus="${target}"]`);
    if (el) {
      focusTarget.current = null;
      el.focus();
      el.scrollIntoView({ block: "nearest" });
    }
  });

  const requestClose = useCallback(() => {
    if (busy) return;
    if (dirty && !window.confirm(t("Закрыть без сохранения?"))) return;
    onClose();
  }, [busy, dirty, onClose, t]);

  const flash = (key: string) => {
    setFlashKey(null);
    requestAnimationFrame(() => setFlashKey(key));
    window.setTimeout(() => setFlashKey((k) => (k === key ? null : k)), 1700);
  };

  // ---------- Клиент, дата, срок ----------

  const pickClient = (c: Ref | null) => {
    setClient(c);
    update({ clientId: c?.id ?? null });
    if (!c) focusTarget.current = null;
    if (!c) requestAnimationFrame(() => clientInput.current?.focus());
  };
  const setDate = (date: string) => update((d) => ({ ...d, date, dueDate: d.termDays != null && date ? dueFor(date, d.termDays) : d.dueDate }));
  const pickTerm = (days: number) => {
    termTouched.current = true;
    update((d) => ({ ...d, termDays: days, dueDate: dueFor(d.date, days) }));
  };
  const setDue = (dueDate: string) => {
    termTouched.current = true;
    update({ dueDate, termDays: null });
  };

  // ---------- Позиции ----------

  const changeLine = (key: string, patch: Partial<SaleLine>) => update((d) => ({ ...d, lines: d.lines.map((l) => (l.key === key ? { ...l, ...patch } : l)) }));
  const removeLine = (key: string) => {
    const at = draft.lines.findIndex((l) => l.key === key);
    const rest = draft.lines.filter((l) => l.key !== key);
    // Последняя позиция не удаляется, а очищается: остаётся пустая строка с поиском товара.
    const lines = rest.length > 0 ? rest : [draftLine(nextKey())];
    // Фокус — в соседнюю позицию (кнопка удаления исчезла), иначе в поиск пустой строки или «Добавить позицию».
    const next = lines[Math.min(at, lines.length - 1)];
    focusTarget.current = next.draft ? (desktop ? `${next.key}:search` : "add") : `${next.key}:qty`;
    update({ lines });
  };
  const place = (line: SaleLine) => {
    const target = draft.lines.find((l) => l.draft);
    const key = target?.key ?? line.key;
    update((d) => ({ ...d, lines: target ? d.lines.map((l) => (l.key === target.key ? { ...line, key } : l)) : [...d.lines, line] }));
    focusTarget.current = `${key}:qty`;
    setSearchOpen(false);
  };
  const pickItem = (item: StockItem) => {
    const dup = duplicateOf(draft.lines, item.id);
    if (dup) {
      // Повторно товар не добавляется — подсвечивается его строка; пустая строка поиска убирается.
      update((d) => ({ ...d, lines: d.lines.filter((l) => !l.draft) }));
      setSearchOpen(false);
      focusTarget.current = `${dup}:qty`;
      flash(dup);
      return;
    }
    if (!pickable(item, originals)) return;
    place(lineFromItem(nextKey(), item, originalOf(originals, item.id)));
  };
  const pickArticle = (text: string) => place(lineFromArticle(nextKey(), text, hints?.articles));
  const addPosition = () => {
    if (mode === "legacy") return;
    if (mobile) return setSearchOpen(true);
    const draftRow = draft.lines.find((l) => l.draft);
    const key = draftRow?.key ?? nextKey();
    if (!draftRow) setDraft((d) => ({ ...d, lines: [...d.lines, draftLine(key)] }));
    focusTarget.current = `${key}:search`;
    if (draftRow) panel.current?.querySelector<HTMLElement>(`[data-focus="${key}:search"]`)?.focus();
  };

  /** Остатки товаров позиций — заново с сервера (после ошибки сохранения: остаток мог уменьшиться). */
  const refreshStock = async () => {
    const ids = [...new Set(filledLines(draft.lines).flatMap((l) => (l.itemId ? [l.itemId] : [])))];
    if (mode === "legacy" || ids.length === 0) return;
    try {
      const items = await bff<StockItem[]>(stockUrl(draft.clientId, ids));
      setDraft((d) => ({ ...d, lines: withStock(d.lines, items) }));
    } catch {
      // Остатки не обновились — ошибка сохранения уже показана.
    }
  };

  // ---------- Сохранение ----------

  const save = async () => {
    if (busy || loading || loadError || locked) return;
    setAttempted(true);
    if (!canSave(draft, { ...opts, attempted: true })) {
      requestAnimationFrame(() => panel.current?.querySelector<HTMLElement>('[aria-invalid="true"]')?.focus());
      return;
    }
    const count = filledLines(draft.lines).length;
    // Продажа с номером — в сообщении «Скачать накладную» (бланк «Накладной лист» по этой продаже).
    const done = (posted?: SalePosted) => {
      showTaskToast({
        tone: "ok",
        text: t("Отгрузка сохранена · {n} {positions} на {amount} сум", { n: count, positions: t(positionsWord(count)), amount: sum(totals.amount) }),
        ...(posted?.id && posted.number ? { action: t("Скачать накладную"), onAction: () => void downloadWaybillOrToast(posted.id, posted.number) } : {}),
      });
      onClose();
    };
    const ok =
      mode === "legacy" && sale
        ? await run(`crm/sales/${sale.id}`, json("PUT", legacySaleBody(draft, sale, clientKey)), done)
        : mode === "document" && sale?.saleDocumentId
          ? await run<SalePosted>(`crm/sale-documents/${sale.saleDocumentId}`, json("PUT", saleDocumentBody(draft, clientKey, draft.reason.trim())), done)
          : await run<SalePosted>("crm/sale-documents", json("POST", saleDocumentBody(draft, clientKey, null)), done);
    if (!ok) void refreshStock();
  };

  const cancelSale = () => {
    if (!sale || busy) return;
    if (!draft.reason.trim()) {
      setAttempted(true);
      setError(t("Укажите причину отмены в поле «Причина исправления»."));
      requestAnimationFrame(() => panel.current?.querySelector<HTMLElement>(`#${CSS.escape(`${uid}-reason`)}`)?.focus());
      return;
    }
    const what = docNumber ? t("продажу {number}", { number: docNumber }) : t("отгрузку «{name}»", { name: sale.article });
    if (!window.confirm(t("Отменить {what} от {date}? Товар со склада вернётся на склад, долг клиента пересчитается.", { what, date: dateLabel(draft.date) }))) return;
    void run(`crm/sales/${sale.id}/cancel`, json("POST", { reason: draft.reason.trim() }), () => {
      showTaskToast({ tone: "ok", text: t("Отгрузка отменена") });
      onClose();
    });
  };

  // ---------- Клавиатура: Esc — закрыть (с подтверждением), Tab не уходит из окна ----------

  const onKeyDown = (e: React.KeyboardEvent) => {
    if (e.key === "Escape") {
      e.stopPropagation();
      if (searchOpen) setSearchOpen(false);
      else requestClose();
      return;
    }
    if (e.key !== "Tab" || !panel.current) return;
    const focusable = [...panel.current.querySelectorAll<HTMLElement>("a[href],button:not([disabled]),input:not([disabled]),select:not([disabled]),textarea:not([disabled]),[tabindex]:not([tabindex='-1'])")]
      .filter((el) => el.tabIndex >= 0 && el.offsetParent !== null);
    if (focusable.length === 0) return;
    const [first, last] = [focusable[0], focusable[focusable.length - 1]];
    if (e.shiftKey && (document.activeElement === first || document.activeElement === panel.current)) {
      e.preventDefault();
      last.focus();
    } else if (!e.shiftKey && document.activeElement === last) {
      e.preventDefault();
      first.focus();
    }
  };

  // ---------- Разметка ----------

  const id = (name: string) => `${uid}-${name}`;
  const editTitle = docNumber ? t("Отгрузка № {number}", { number: docNumber }) : t("Отгрузка от {date}", { date: dateLabel(sale?.date) });
  const title = sale ? editTitle : t("Новая отгрузка");
  const managers = form.manages ? form.managers : form.managers.filter((m) => m.id === form.userId);
  const lineManager = sale?.manager ?? null;
  const directionList = options(form, "direction", draft.directionId);
  const mixedDirections = draft.directionId == null && draft.lines.some((l) => l.directionId != null);
  const quantities = totals.quantities.map((q) => `${qty(q.quantity)} ${t(q.unit)}`).join(", ");
  const positions = `${totals.count} ${t(positionsWord(totals.count))}`;

  const linesProps: LinesProps = {
    lines: draft.lines,
    attempted,
    legacy: mode === "legacy",
    flashKey,
    uid,
    clientId: draft.clientId,
    originals,
    onChange: changeLine,
    onRemove: removeLine,
    onPick: pickItem,
    onPickArticle: pickArticle,
    onAdd: addPosition,
    onLastPriceEnter: addPosition,
  };

  const stepOne = (
    <Step n={1} title="Кому и когда" mobile={mobile}>
      {client && draft.clientId ? (
        <ClientCard client={client} card={card} mobile={mobile} onChange={sale ? null : () => pickClient(null)} />
      ) : (
        <div>
          <Label htmlFor={id("client")} text="Клиент" required />
          <ClientSearch id={id("client")} inputRef={clientInput} invalid={head.client} describedBy={head.client ? id("client-err") : undefined} onPick={pickClient} />
          <Hint id={id("client-err")} text={head.client ? t("Выберите клиента") : null} error />
        </div>
      )}
      <div className="mt-4 grid grid-cols-1 gap-3 sm:grid-cols-2">
        <div>
          <Label htmlFor={id("date")} text="Дата отгрузки" required />
          <div className="relative">
            <input id={id("date")} type="date" value={draft.date} onChange={(e) => setDate(e.target.value)} required aria-invalid={head.date || undefined}
              aria-describedby={head.date ? id("date-err") : undefined} className={`${field({ invalid: head.date })} ${styles.date} pr-10`} />
            <Calendar className="pointer-events-none absolute right-3 top-1/2 size-4 -translate-y-1/2 text-ink-3" aria-hidden />
          </div>
          <Hint id={id("date-err")} text={head.date ? t("Укажите дату отгрузки") : null} error />
        </div>
        <div>
          <Label htmlFor={id("direction")} text="Направление" required={directionRequired} />
          <Select id={id("direction")} icon={<Layers />} value={draft.directionId ?? ""} invalid={head.direction}
            describedBy={head.direction ? id("direction-err") : undefined} onChange={(v) => update({ directionId: v || null })}>
            <option value="">{t(mixedDirections ? "Разные у позиций" : "Выберите направление")}</option>
            {directionList.map((d) => (
              <option key={d.id} value={d.id}>
                {d.name}
                {d.isActive ? "" : ` (${t("отключено")})`}
              </option>
            ))}
          </Select>
          <Hint id={id("direction-err")} text={head.direction ? t("Выберите направление") : null} error />
        </div>
      </div>
    </Step>
  );

  const stepTwo = (
    <Step n={2} title="Что отгружаем" mobile={mobile}
      extra={totals.count > 0 ? (
        <span className="rounded-full bg-[var(--ov-track)] px-2 py-0.5 text-[11.5px] font-medium tabular-nums text-ink-2">{positions}</span>
      ) : null}>
      {loading ? (
        <div className="flex items-center gap-2 rounded-xl border border-line px-3 py-6 text-[13px] text-ink-3">
          <Loader2 className="size-4 animate-spin" aria-hidden /> {t("Загружаем позиции отгрузки…")}
        </div>
      ) : mobile ? (
        <MobileLines {...linesProps} />
      ) : (
        <DesktopLines {...linesProps} />
      )}
      {head.lines && (
        <p className="mt-2 text-[12px] font-medium text-[var(--ov-bad-ink)]" role="alert">
          {t("Добавьте хотя бы одну позицию")}
        </p>
      )}
      {mode === "document" && !loading && (
        <p className="mt-2 text-[11.5px] text-ink-3">
          {t("Другие товары или количество — исправление продажи: прежнее вернётся на склад, новое спишется. Цены, суммы и остальное — правка на месте.")}
        </p>
      )}
      {!loading && totals.count > 0 && (
        <div className={`mt-3 flex items-baseline justify-between gap-3 ${mobile ? "border-t border-[var(--ov-divider)] pt-3" : "px-1"}`}>
          <span className="text-[12.5px] tabular-nums text-ink-2">
            {mobile ? `${positions} · ${quantities}` : `${positions} · ${t("всего")} ${quantities}`}
          </span>
          <span className="shrink-0 text-[15px] font-semibold tabular-nums text-ink">
            {mobile ? `${sum(totals.amount)} ${t("сум")}` : t("Итого {sum} сум", { sum: sum(totals.amount) })}
          </span>
        </div>
      )}
    </Step>
  );

  const stepThree = (
    <Step n={3} title="Оплата и документы" mobile={mobile}>
      <Label htmlFor={id("due")} text="Срок оплаты" required />
      <div className="flex flex-col gap-2.5 md:flex-row md:items-center">
        <div className="relative md:w-[170px] md:shrink-0">
          <input id={id("due")} type="date" value={draft.dueDate} min={draft.date || undefined} onChange={(e) => setDue(e.target.value)} aria-invalid={head.due || undefined}
            aria-describedby={id("due-hint")} className={`${field({ invalid: head.due, hi: draft.termDays != null })} ${styles.date} pr-10`} />
          <Calendar className="pointer-events-none absolute right-3 top-1/2 size-4 -translate-y-1/2 text-ink-3" aria-hidden />
        </div>
        <TermChips chips={chips} value={draft.termDays} onPick={pickTerm} />
      </div>
      <Hint id={id("due-hint")} error={head.due}
        text={head.dueEarly ? t("Срок оплаты не может быть раньше отгрузки") : head.due ? t("Укажите срок оплаты") : draft.termDays != null
          ? t("Дата отгрузки + {n} дн. отсрочки", { n: draft.termDays })
          : t("Срок введён вручную")} />
      <div className="mt-4 grid grid-cols-1 gap-3 sm:grid-cols-2">
        <div>
          <Label htmlFor={id("doc")} text="Накладная / реализация 1С" />
          <input id={id("doc")} value={draft.documentNumber} onChange={(e) => update({ documentNumber: e.target.value })} maxLength={100} autoComplete="off"
            placeholder={t("Например, РТ-004512")} aria-describedby={id("doc-hint")} className={field()} />
          <Hint id={id("doc-hint")} text={t("Можно добавить позже")} />
        </div>
        <div>
          <Label htmlFor={id("seller")} text="Продавец" />
          {sale ? (
            <Select id={id("seller")} value="" onChange={() => undefined} disabled describedBy={id("seller-hint")}>
              <option value="">{lineManager?.name ?? t("Менеджер клиента")}</option>
            </Select>
          ) : (
            <Select id={id("seller")} value={draft.managerId ?? ""} onChange={(v) => update({ managerId: v || null })} describedBy={id("seller-hint")}>
              <option value="">{card?.manager ? t("Менеджер клиента · {name}", { name: card.manager.name }) : t("Менеджер клиента")}</option>
              {managers.map((m) => (
                <option key={m.id} value={m.id}>
                  {m.name}
                </option>
              ))}
            </Select>
          )}
          <Hint id={id("seller-hint")}
            text={sale ? t("Продавец отгрузки при исправлении не меняется") : client ? t("По умолчанию — менеджер, закреплённый за {client}", { client: client.name }) : t("По умолчанию — менеджер клиента")} />
        </div>
      </div>
      {noteOpen ? (
        <div className="mt-4">
          <Label htmlFor={id("notes")} text="Примечание" />
          <textarea id={id("notes")} value={draft.notes} onChange={(e) => update({ notes: e.target.value })} maxLength={2000} rows={3} autoFocus={draft.notes === ""}
            className="min-h-[84px] w-full rounded-[9px] border border-line bg-surface px-3 py-2.5 text-[16px] text-ink outline-none transition-colors placeholder:text-ink-4 hover:border-line-strong focus:border-accent focus:ring-[3px] focus:ring-accent/15 md:text-[14px]" />
        </div>
      ) : (
        <button type="button" onClick={() => setNoteOpen(true)} className="mt-3.5 inline-flex items-center gap-1 text-[13px] font-semibold text-[var(--ov-link)] hover:underline">
          <Plus className="size-3.5" aria-hidden />
          {t("Добавить примечание")}
        </button>
      )}
      {sale && (
        <div className="mt-4 border-t border-[var(--ov-divider)] pt-4">
          <Label htmlFor={id("reason")} text="Причина исправления" required />
          <input id={id("reason")} value={draft.reason} onChange={(e) => update({ reason: e.target.value })} maxLength={1000} autoComplete="off" disabled={locked}
            aria-invalid={head.reason || undefined} aria-describedby={id("reason-hint")} className={field({ invalid: head.reason })} />
          <Hint id={id("reason-hint")} error={head.reason}
            text={head.reason ? t("Укажите причину — она попадёт в журнал исправлений") : t("Обязательна для исправления и отмены: кто, когда и почему — в журнале исправлений")} />
          {(mode === "legacy" || docLines === 1) && (
            <p className="mt-2 text-[11.5px] text-ink-3">
              {t("Оплачено {paid} из {amount} сум, долг {debt} сум.", { paid: sum(sale.paid), amount: sum(sale.amount), debt: sum(sale.debt) })}
            </p>
          )}
          <div className="mt-3 flex flex-wrap gap-2">
            {mode === "document" && sale.saleDocumentId && docNumber && <WaybillButton saleDocumentId={sale.saleDocumentId} number={docNumber} />}
            {!locked && (
              <button type="button" onClick={cancelSale} disabled={busy || loading || loadError != null}
                className="inline-flex h-9 items-center rounded-lg border border-bad/40 px-3 text-[13px] font-medium text-bad hover:bg-bad-soft disabled:opacity-50">
                {t("Отменить отгрузку")}
              </button>
            )}
          </div>
        </div>
      )}
    </Step>
  );

  const errorBox = (error || loadError || locked) && (
    <p role="alert" className="rounded-lg bg-bad-soft px-3 py-2 text-[12.5px] font-medium text-[var(--ov-bad-ink)]">
      {loadError ?? error ?? t("Клиента ведёт другой менеджер — изменить может он или руководитель продаж.")}
    </p>
  );

  const saveButton = (
    <button type="button" onClick={save} disabled={!savable || busy} aria-describedby={error ? id("save-error") : undefined}
      className={`inline-flex items-center justify-center gap-2 rounded-[9px] bg-accent px-4 font-semibold text-white transition-colors hover:bg-[var(--ov-accent-hover)] disabled:cursor-not-allowed disabled:opacity-50 ${
        mobile ? "h-[50px] w-full text-[15px]" : "h-[42px] text-[14px]"}`}>
      {busy ? <Loader2 className="size-4 animate-spin" aria-hidden /> : <Check className="size-4" aria-hidden />}
      {t(busy ? "Сохраняем…" : "Сохранить отгрузку")}
    </button>
  );

  const dueText = draft.dueDate ? t("до {date}", { date: dateLabel(draft.dueDate) }) : "";

  const body = (
    <div ref={panel} tabIndex={-1} onKeyDown={onKeyDown} role="dialog" aria-modal="true" aria-labelledby={id("title")}
      className={`relative flex flex-col outline-none ${
        mobile ? "h-full w-full bg-[var(--sd-page)]" : "max-h-[calc(100dvh-64px)] w-[680px] max-w-full overflow-hidden rounded-2xl bg-surface shadow-[var(--sd-shadow)]"}`}
      onClick={(e) => e.stopPropagation()}>
      {mobile ? (
        <header className="grid h-14 shrink-0 grid-cols-[40px_1fr_40px] items-center border-b border-line bg-surface px-2 pt-[env(safe-area-inset-top)] [box-sizing:content-box]">
          <button type="button" onClick={requestClose} aria-label={t("Закрыть")} className="grid size-10 place-items-center rounded-full bg-muted text-ink-2">
            <X className="size-5" />
          </button>
          <div className="min-w-0 text-center">
            <h2 id={id("title")} className="truncate text-[15px] font-semibold text-ink">
              {title}
            </h2>
            <p className="truncate text-[11.5px] text-ink-3">{t("Продажи")}</p>
          </div>
          <span />
        </header>
      ) : (
        <header className="flex shrink-0 items-center gap-3 border-b border-line px-6 py-4">
          <span className="grid size-[34px] shrink-0 place-items-center rounded-[9px] bg-accent-soft text-accent-strong" aria-hidden>
            <Truck className="size-[18px]" />
          </span>
          <div className="min-w-0 flex-1">
            <h2 id={id("title")} className="truncate text-[18px] font-semibold leading-6 text-ink">
              {title}
            </h2>
            <p className="truncate text-[12px] text-ink-3">{t("Продажи · списание со склада")}</p>
          </div>
          <button type="button" onClick={requestClose} aria-label={t("Закрыть")} className="grid size-8 shrink-0 place-items-center rounded-lg text-ink-3 hover:bg-muted hover:text-ink">
            <X className="size-[18px]" />
          </button>
        </header>
      )}
      <div className={`min-h-0 flex-1 overflow-y-auto overscroll-contain ${mobile ? "space-y-3 p-4" : "px-6 py-5"}`}>
        {mobile ? (
          <>
            {stepOne}
            {stepTwo}
            {stepThree}
          </>
        ) : (
          <div className="divide-y divide-[var(--ov-divider)] [&>*]:py-5 [&>*:first-child]:pt-0 [&>*:last-child]:pb-0">
            {stepOne}
            {stepTwo}
            {stepThree}
          </div>
        )}
      </div>
      {mobile ? (
        <footer className="shrink-0 space-y-2.5 border-t border-line bg-surface px-4 pb-[calc(12px+env(safe-area-inset-bottom))] pt-3">
          {errorBox && <div id={id("save-error")}>{errorBox}</div>}
          <div className="flex items-baseline justify-between gap-3">
            <span className="text-[12.5px] text-ink-3">
              {t("К оплате")} {dueText}
            </span>
            <span className="text-[17px] font-semibold tabular-nums text-ink">
              {sum(totals.amount)} {t("сум")}
            </span>
          </div>
          {saveButton}
        </footer>
      ) : (
        <footer className="shrink-0 space-y-3 border-t border-line bg-[var(--ov-head)] px-6 py-3.5">
          {errorBox && <div id={id("save-error")}>{errorBox}</div>}
          <div className="flex items-center justify-between gap-4">
            <div className="min-w-0">
              <p className="text-[12px] text-ink-3">{t("К оплате")}</p>
              <p className="truncate tabular-nums">
                <span className="text-[18px] font-semibold text-ink">
                  {sum(totals.amount)} {t("сум")}
                </span>
                {dueText && <span className="ml-2 text-[12px] text-ink-3">{dueText}</span>}
              </p>
            </div>
            {/* «Сохранить» раньше «Отмены» по Tab (порядок ТЗ), на экране — справа. */}
            <div className="flex shrink-0 flex-row-reverse gap-2">
              {saveButton}
              <button type="button" onClick={requestClose} disabled={busy}
                className="inline-flex h-[42px] items-center rounded-[9px] border border-line bg-surface px-4 text-[14px] font-medium text-ink hover:bg-muted disabled:opacity-50">
                {t("Отмена")}
              </button>
            </div>
          </div>
        </footer>
      )}
      {mobile && searchOpen && (
        <ItemSearch clientId={draft.clientId} originals={originals} added={new Set(filledLines(draft.lines).flatMap((l) => (l.itemId ? [l.itemId] : [])))}
          onPick={pickItem} onPickArticle={pickArticle} onClose={() => setSearchOpen(false)} fullScreen focusKey="mobile-search" />
      )}
    </div>
  );

  const host = typeof document === "undefined" ? null : (document.querySelector<HTMLElement>("[data-app-shell]") ?? document.body);
  // Палитра CRM — на внешнем слое: у .palette свой фон страницы (в тёмной теме прозрачный), окну он не нужен; затемнение — стилем.
  const overlay = (
    <div className={`${palette.palette} ${styles.dialog} fixed inset-0 z-50 flex overscroll-contain ${mobile ? "" : "items-center justify-center p-8"}`}
      style={{ backgroundColor: mobile ? "transparent" : "rgb(0 0 0 / 0.4)" }}
      onMouseDown={(e) => {
        if (e.target === e.currentTarget) e.currentTarget.dataset.down = "1";
      }}
      onClick={(e) => {
        const down = e.currentTarget.dataset.down === "1";
        delete e.currentTarget.dataset.down;
        if (down && e.target === e.currentTarget) requestClose();
      }}>
      {body}
    </div>
  );
  return host ? createPortal(overlay, host) : overlay;
}
