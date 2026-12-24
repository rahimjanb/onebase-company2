"use client";

import Link from "next/link";
import { useRouter } from "next/navigation";
import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { ArrowLeft, Ban, Check, CircleAlert, CloudCheck, Copy, Eye, Loader2, MoreHorizontal, PencilLine, Send, Undo2, X } from "lucide-react";
import { useT } from "@/i18n/client";
import { bff } from "@/lib/bff";
import { dateLabel, momentLabel, type ClientRow, type StockItem } from "@/lib/crm";
import {
  calcForm,
  equipmentPrint,
  formFromDraft,
  formFromQuote,
  formSnapshot,
  groupedText,
  lossLines,
  mergeUnits,
  newLine,
  parseNum,
  placeLine,
  problems as findProblems,
  quoteBody,
  type LineForm,
  type QuoteForm,
} from "@/lib/quote-form";
import { longDate, quoteStatusLabels, type LineSource, type Quote, type QuoteClientCard, type QuoteDraft, type QuoteStatus } from "@/lib/quotes";
import { downloadQuotePdf, openQuotePdf } from "@/lib/quotePdfRender";
import palette from "../CrmPalette.module.css";
import { json } from "../CrmKit";
import { AddSheet, LineSheet } from "./QuoteAdd";
import { InvoiceSheet } from "./QuoteInvoice";
import { QuoteBuyer } from "./QuoteBuyer";
import { QuoteMargin } from "./QuoteMargin";
import { AsideCards, MobileFooter, MobileParams, TermsCard, TotalBar, TotalCard, type TotalActions } from "./QuoteParams";
import { QuoteSpec } from "./QuoteSpec";
import s from "./quote.module.css";
import { Ctx, focusRing, KpSheet, primaryButton, secondaryButton, useQuote, type QuoteCtx } from "./ui";

type SaveResult = { ok: true; quote: Quote } | { ok: false; error: string };
type Toast = { text: string; tone?: "ok" | "bad"; undo?: () => void };
type Ask =
  | { kind: "loss"; lines: number[]; reason: string | null }
  | { kind: "plan"; manual: number }
  | { kind: "reason"; action: "fix" | "Rejected" | "Draft" | "cancel" };

const errorText = (e: unknown) => (e instanceof Error ? e.message : String(e));

const statusTone: Record<QuoteStatus, string> = {
  Draft: "bg-[var(--kp-plate)] text-[var(--kp-ink2)]",
  Sent: "bg-[var(--kp-accent-soft)] text-[var(--kp-accent-ink)]",
  Accepted: "bg-[var(--kp-ok-soft)] text-[var(--kp-ok-ink)]",
  Rejected: "bg-[var(--kp-bad-soft)] text-[var(--kp-bad-ink)]",
  Cancelled: "bg-[var(--kp-plate)] text-[var(--kp-ink3)] line-through",
};

/**
 * «CRM → КП → Новое КП» и правка КП (ТЗ 21.12.2026): своя шапка (назад, путь, заголовок, статус, автосохранение, предпросмотр PDF),
 * покупатель, спецификация с маржой по позициям и ценой вручную, «Маржа по КП», условия; справа — документ, ценообразование, курсы,
 * сертификат и логистика и тёмный итог («Сохранить КП», «Скачать PDF»); на телефоне — шаги 1–4 и закреплённый подвал. Верхняя строка
 * приложения и навигация CRM не меняются.
 *
 * Черновик сохраняется сам через 2 с после последней правки, если КП можно сохранить (клиент, позиции с количеством и себестоимостью или
 * ценой, нужные курсы); уход со страницы с несохранёнными правками — с вопросом. Выставленное КП — только просмотр и «Создать копию КП»;
 * «Исправить» — правка с причиной (журнал «было → стало»), как раньше. Себестоимость, маржа и прибыль — только с правом
 * «Себестоимость и маржа в КП»; в PDF их нет никогда.
 */
export function QuoteScreen({ quote, draft, unit = null }: { quote: Quote | null; draft: QuoteDraft | null; unit?: string | null }) {
  const t = useT();
  const router = useRouter();
  const seesCost = quote?.seesCost ?? draft?.seesCost ?? true;
  const [server, setServer] = useState<Quote | null>(quote);
  const [form, setForm] = useState<QuoteForm>(() => (quote ? formFromQuote(quote) : formFromDraft(draft!, unit)));
  const [savedSnap, setSavedSnap] = useState(() => formSnapshot(form));
  const formRef = useRef(form);
  formRef.current = form;
  const idRef = useRef<string | null>(quote?.id ?? null);
  const [card, setCard] = useState<QuoteClientCard | null>(draft?.clientCard ?? null);
  const [cardLoading, setCardLoading] = useState(false);
  const [fixing, setFixing] = useState(false);
  const [saving, setSaving] = useState(false);
  const [savedAt, setSavedAt] = useState<Date | null>(null);
  const [saveError, setSaveError] = useState<string | null>(null);
  const [showErrors, setShowErrors] = useState(false);
  const [adding, setAdding] = useState<LineSource | null>(null);
  const [invoicing, setInvoicing] = useState(false);
  // «Для оборудования» в шторке добавления: последний выбор (undefined — ещё не выбирали: первая единица КП).
  const [unitChoice, setUnitChoice] = useState<string | null | undefined>(undefined);
  const [editing, setEditing] = useState<string | null>(null);
  const [toast, setToast] = useState<Toast | null>(null);
  const [flash, setFlash] = useState<string | null>(null);
  const [ask, setAsk] = useState<Ask | null>(null);
  const [pdfBusy, setPdfBusy] = useState(false);
  const [busy, setBusy] = useState(false);

  const status: QuoteStatus = server?.status ?? "Draft";
  const canEdit = server ? server.canEdit : true;
  const mode = !canEdit ? "view" : status === "Draft" ? "edit" : fixing ? "fix" : "view";
  const editable = mode !== "view";
  const locked = !!server?.serviceTicket;
  const plan = parseNum(form.margin) ?? 0;
  const calc = useMemo(() => calcForm(form, seesCost), [form, seesCost]);
  const issues = useMemo(() => findProblems(form, calc, seesCost), [form, calc, seesCost]);
  const snap = useMemo(() => formSnapshot(form), [form]);
  const dirty = snap !== savedSnap;
  const equipment = useMemo(() => mergeUnits(card?.equipment ?? [], server?.units ?? []), [card, server]);
  const addUnit = unitChoice === undefined || (unitChoice !== null && !form.equipmentIds.includes(unitChoice)) ? (form.equipmentIds[0] ?? null) : unitChoice;

  const set = useCallback((patch: Partial<QuoteForm>) => setForm((f) => ({ ...f, ...patch })), []);
  const setLine = useCallback(
    (key: string, patch: Partial<LineForm>) => setForm((f) => ({ ...f, lines: f.lines.map((l) => (l.key === key ? { ...l, ...patch } : l)) })),
    [],
  );

  // ---------- Тост ----------

  useEffect(() => {
    if (!toast) return;
    const timer = setTimeout(() => setToast(null), toast.undo ? 6000 : 3500);
    return () => clearTimeout(timer);
  }, [toast]);

  // ---------- Сохранение ----------

  const chain = useRef<Promise<unknown>>(Promise.resolve());
  const save = useCallback(
    (reason: string | null = null): Promise<SaveResult> => {
      const run = async (): Promise<SaveResult> => {
        const sent = formRef.current;
        const sentSnap = formSnapshot(sent);
        setSaving(true);
        setSaveError(null);
        try {
          let id = idRef.current;
          const body = quoteBody(sent, seesCost, reason);
          if (!id) {
            id = (await bff<{ id: string }>("crm/quotes", json("POST", body))).id;
            idRef.current = id;
            // Новое КП сохранено: адрес — его, без перезагрузки страницы.
            window.history.replaceState(window.history.state, "", `/crm/quotes/${id}`);
            // Сделку поменяли, пока КП создавалось, — досылаем привязку.
            const latestDeal = formRef.current.dealId;
            if (latestDeal !== sent.dealId) await bff(`crm/quotes/${id}/deal`, json("PUT", { dealId: latestDeal }));
          } else {
            await bff(`crm/quotes/${id}`, json("PUT", body));
          }
          const fresh = await bff<Quote>(`crm/quotes/${id}`);
          setServer(fresh);
          setSavedSnap(sentSnap);
          // С сервера — в отправленные строки (по ключам): id строки, цена и нижняя граница последнего сохранения.
          const keys = sent.lines.map((l) => l.key);
          setForm((f) => ({
            ...f,
            lines: f.lines.map((l) => {
              const saved = fresh.lines[keys.indexOf(l.key)];
              return saved ? { ...l, id: saved.id, savedPrice: saved.price, priceFloor: saved.priceFloor ?? null } : l;
            }),
          }));
          setSavedAt(new Date());
          return { ok: true, quote: fresh };
        } catch (e) {
          const error = errorText(e);
          setSaveError(error);
          return { ok: false, error };
        } finally {
          setSaving(false);
        }
      };
      const next = chain.current.then(run, run);
      chain.current = next;
      return next;
    },
    [seesCost],
  );

  // Автосохранение черновика: через 2 с после последней правки, если КП можно сохранить (и пока не висит «Отменить» удаления).
  useEffect(() => {
    if (mode !== "edit" || !dirty || issues.length > 0 || toast?.undo) return;
    const timer = setTimeout(() => void save(), 2000);
    return () => clearTimeout(timer);
  }, [snap, mode, dirty, issues.length, toast, save]);

  // Уход со страницы: черновик, который можно сохранить, — сохраняется по дороге; нельзя — вопрос.
  const tRef = useRef(t);
  tRef.current = t;
  const leave = useRef({ dirty, canSave: false, save });
  leave.current = { dirty: dirty && editable, canSave: mode === "edit" && issues.length === 0, save };
  useEffect(() => {
    const onBeforeUnload = (e: BeforeUnloadEvent) => {
      if (!leave.current.dirty) return;
      e.preventDefault();
      e.returnValue = "";
    };
    const onClick = (e: MouseEvent) => {
      if (!leave.current.dirty || e.defaultPrevented || e.button !== 0 || e.metaKey || e.ctrlKey || e.shiftKey || e.altKey) return;
      const a = (e.target as Element | null)?.closest?.("a[href]") as HTMLAnchorElement | null;
      if (!a || a.target === "_blank" || a.hasAttribute("download")) return;
      const url = new URL(a.href, window.location.href);
      if (url.origin !== window.location.origin || url.pathname === window.location.pathname) return;
      if (leave.current.canSave) {
        void leave.current.save();
        return;
      }
      if (!window.confirm(tRef.current("В КП есть несохранённые изменения, и его пока нельзя сохранить. Уйти без сохранения?"))) {
        e.preventDefault();
        e.stopPropagation();
      }
    };
    window.addEventListener("beforeunload", onBeforeUnload);
    document.addEventListener("click", onClick, true);
    return () => {
      window.removeEventListener("beforeunload", onBeforeUnload);
      document.removeEventListener("click", onClick, true);
    };
  }, []);
  /** Показать первую ошибку: подсветить поля и прокрутить к ней. */
  const revealProblems = () => {
    setShowErrors(true);
    const first = issues[0];
    if (!first) return;
    setToast({ text: t(first.text), tone: "bad" });
    requestAnimationFrame(() => {
      const target = first.line
        ? [document.getElementById(`kp-line-${first.line}`), document.getElementById(`kp-card-${first.line}`)].find((el) => el && el.offsetParent !== null)
        : null;
      target?.scrollIntoView({ behavior: "smooth", block: "center" });
      target?.querySelector<HTMLElement>("input[aria-invalid=true], input")?.focus({ preventScroll: true });
    });
  };

  const doSave = async (reason: string | null) => {
    const r = await save(reason);
    if (r.ok) {
      setToast({ text: mode === "fix" ? t("Исправление сохранено") : t("КП сохранено") });
      if (mode === "fix") setFixing(false);
    } else setToast({ text: r.error, tone: "bad" });
  };

  /** «Сохранить КП»: проверки, вопрос про строки в убыток, в режиме исправления — причина. */
  const onSave = () => {
    if (issues.length > 0) {
      revealProblems();
      return;
    }
    const loss = seesCost ? lossLines(calc) : [];
    if (mode === "fix") {
      setAsk({ kind: "reason", action: "fix" });
      return;
    }
    if (loss.length > 0) {
      setAsk({ kind: "loss", lines: loss, reason: null });
      return;
    }
    void doSave(null);
  };

  // ---------- Клиент, остатки ----------

  const loadCard = useCallback(async (clientId: string) => {
    setCardLoading(true);
    try {
      const c = await bff<QuoteClientCard>(`crm/quotes/client/${clientId}`);
      setCard(c);
      return c;
    } catch {
      return null;
    } finally {
      setCardLoading(false);
    }
  }, []);

  useEffect(() => {
    if (quote) void loadCard(quote.client.id);
    const ids = [...new Set((quote?.lines ?? []).filter((l) => l.source === "Stock" && l.itemId).map((l) => l.itemId!))];
    if (ids.length === 0) return;
    bff<StockItem[]>(`crm/quotes/stock?${ids.map((id) => `ids=${id}`).join("&")}`)
      .then((items) => {
        const byId = new Map(items.map((i) => [i.id, i.available]));
        setForm((f) => ({ ...f, lines: f.lines.map((l) => (l.itemId && byId.has(l.itemId) ? { ...l, available: byId.get(l.itemId)! } : l)) }));
      })
      .catch(() => {});
  }, [quote, loadCard]);

  const pickClient = async (c: ClientRow) => {
    setForm((f) => ({
      ...f,
      client: { id: c.id, name: c.name },
      buyerName: c.legalName?.trim() || c.name,
      buyerCity: c.region?.name ?? "",
      dealId: null,
      equipmentIds: [],
      equipmentText: "",
      lines: f.lines.map((l) => ({ ...l, equipmentId: null })),
    }));
    setCard(null);
    const loaded = await loadCard(c.id);
    const first = loaded?.equipment[0];
    if (loaded)
      setForm((f) =>
        f.client?.id !== c.id
          ? f
          : {
              ...f,
              buyerCity: f.buyerCity || loaded.city || "",
              ...(first && f.equipmentIds.length === 0 ? { equipmentIds: [first.id], equipmentText: f.equipmentText.trim() ? f.equipmentText : equipmentPrint(first) } : {}),
            },
      );
  };

  // ---------- Позиции ----------

  const addLine = (source: LineSource, patch: Partial<LineForm>) => {
    const line = newLine(source, seesCost ? form.margin : "", { equipmentId: addUnit, ...patch });
    // Позиция для единицы — в конец её группы; без привязки — в конец.
    setForm((f) => ({ ...f, lines: placeLine(f.lines, line, f.equipmentIds) }));
    setAdding(null);
    setTimeout(() => {
      const row = [document.getElementById(`kp-line-${line.key}`), document.getElementById(`kp-card-${line.key}`)].find((el) => el && el.offsetParent !== null);
      row?.scrollIntoView({ behavior: "smooth", block: "nearest" });
      row?.querySelector<HTMLInputElement>("input:not([disabled])")?.focus({ preventScroll: true });
    }, 60);
  };

  // ---------- Сделка ----------

  const [dealBusy, setDealBusy] = useState(false);
  const deals = card?.deals ?? [];
  const canLinkDeal = !!form.client && (server ? server.canEdit : true);
  /** Сделка КП: у нового — в форму (уйдёт с созданием), у сохранённого — сразу на сервер (в журнал КП и историю сделки). */
  const chooseDeal = async (dealId: string | null) => {
    const id = idRef.current;
    if (!id) {
      set({ dealId });
      return;
    }
    const title = deals.find((d) => d.id === dealId)?.title ?? "";
    const moved = !!dealId && !!formRef.current.dealId;
    setDealBusy(true);
    try {
      await bff(`crm/quotes/${id}/deal`, json("PUT", { dealId }));
      set({ dealId });
      setServer((q) => (q ? { ...q, deal: dealId ? { id: dealId, name: title } : null } : q));
      setToast({
        text: !dealId
          ? t("КП отвязано от сделки")
          : moved
            ? t("КП перенесено в сделку «{d}»", { d: title })
            : t("КП привязано к сделке «{d}»", { d: title }),
      });
    } catch (e) {
      setToast({ text: errorText(e), tone: "bad" });
    } finally {
      setDealBusy(false);
    }
  };

  /** «Из инвойса»: позиции, расходы и ссылка уже в форме — тост с тем, что добавилось; «Отменить» возвращает форму как была. */
  const applyInvoice = (next: QuoteForm, added: number, overhead: number, currency: string) => {
    const before = formRef.current;
    setForm(next);
    setToast({
      text:
        overhead > 0
          ? t("Из инвойса: {n} поз., к «Сертификат и логистика» +{s} {c}", { n: added, s: groupedText(overhead), c: currency })
          : t("Из инвойса: {n} поз.", { n: added }),
      undo: () => setForm(before),
    });
  };

  const removeLine = (key: string) => {
    const index = form.lines.findIndex((l) => l.key === key);
    const line = form.lines[index];
    if (!line) return;
    setForm((f) => ({ ...f, lines: f.lines.filter((l) => l.key !== key) }));
    setToast({
      text: t("Позиция удалена"),
      undo: () =>
        setForm((f) => {
          const lines = [...f.lines];
          lines.splice(Math.min(index, lines.length), 0, line);
          return { ...f, lines };
        }),
    });
  };

  const moveLine = (key: string, to: number) =>
    setForm((f) => {
      const from = f.lines.findIndex((l) => l.key === key);
      if (from < 0 || to < 0 || to >= f.lines.length || from === to) return f;
      const lines = [...f.lines];
      const [line] = lines.splice(from, 1);
      lines.splice(to, 0, line);
      return { ...f, lines };
    });

  const highlight = (key: string) => {
    const row = [document.getElementById(`kp-line-${key}`), document.getElementById(`kp-card-${key}`)].find((el) => el && el.offsetParent !== null);
    row?.scrollIntoView({ behavior: "smooth", block: "center" });
    setFlash(null);
    requestAnimationFrame(() => setFlash(key));
    setTimeout(() => setFlash((f) => (f === key ? null : f)), 1700);
  };

  const applyPlan = (resetManual: boolean) => {
    setForm((f) => ({ ...f, lines: f.lines.map((l) => (resetManual || parseNum(l.price) === null ? { ...l, margin: f.margin, price: "" } : l)) }));
    setAsk(null);
  };

  const onApplyPlan = () => {
    const manual = form.lines.filter((l) => parseNum(l.price) !== null).length;
    if (manual > 0) setAsk({ kind: "plan", manual });
    else applyPlan(false);
  };

  // ---------- PDF, статус, копия ----------

  const pdf = async (open: boolean) => {
    // Вкладку — сразу по нажатию, до загрузки pdfmake: иначе браузер посчитает её всплывающим окном и заблокирует.
    const win = open ? window.open("", "_blank") : null;
    if (open && !win) {
      setToast({ text: t("Браузер заблокировал новую вкладку. Разрешите всплывающие окна или нажмите «Скачать PDF»."), tone: "bad" });
      return;
    }
    setPdfBusy(true);
    try {
      let q = server;
      if (editable && (dirty || !q)) {
        if (mode === "fix") throw new Error(t("Сначала сохраните исправление: в PDF попадает сохранённое КП."));
        if (issues.length > 0) {
          setShowErrors(true);
          throw new Error(t("Сначала заполните КП: {e}", { e: t(issues[0].text) }));
        }
        const r = await save();
        if (!r.ok) throw new Error(r.error);
        q = r.quote;
      }
      if (!q) throw new Error(t("Сначала заполните КП."));
      if (!q.supplier.name?.trim()) throw new Error(t("Заполните реквизиты поставщика: CRM → Настройки → «Коммерческие предложения (КП)»."));
      if (win) await openQuotePdf(q, win);
      else await downloadQuotePdf(q);
    } catch (e) {
      win?.close();
      setToast({ text: errorText(e), tone: "bad" });
    } finally {
      setPdfBusy(false);
    }
  };

  const refresh = async (id: string) => setServer(await bff<Quote>(`crm/quotes/${id}`));

  const changeStatus = async (target: QuoteStatus, reason: string | null = null) => {
    if (!server) return;
    setBusy(true);
    try {
      if (target === "Sent" && dirty) {
        if (issues.length > 0) {
          revealProblems();
          return;
        }
        const r = await save();
        if (!r.ok) throw new Error(r.error);
      }
      await bff(`crm/quotes/${server.id}/status`, json("POST", { status: target, reason }));
      await refresh(server.id);
      setFixing(false);
      setToast({ text: t("Статус: {s}", { s: t(quoteStatusLabels[target]) }) });
    } catch (e) {
      setToast({ text: errorText(e), tone: "bad" });
    } finally {
      setBusy(false);
    }
  };

  const cancelQuote = async (reason: string) => {
    if (!server) return;
    setBusy(true);
    try {
      await bff(`crm/quotes/${server.id}/cancel`, json("POST", { reason }));
      await refresh(server.id);
      setFixing(false);
      setToast({ text: t("КП отменено") });
    } catch (e) {
      setToast({ text: errorText(e), tone: "bad" });
    } finally {
      setBusy(false);
    }
  };

  const copyQuote = async () => {
    if (!server) return;
    setBusy(true);
    try {
      const r = await bff<{ id: string }>(`crm/quotes/${server.id}/copy`, json("POST"));
      router.push(`/crm/quotes/${r.id}`);
    } catch (e) {
      setToast({ text: errorText(e), tone: "bad" });
      setBusy(false);
    }
  };

  const stopFixing = () => {
    if (server) {
      const restored = formFromQuote(server);
      setForm(restored);
      setSavedSnap(formSnapshot(restored));
    }
    setFixing(false);
    setShowErrors(false);
  };

  // Ctrl/⌘ + S — «Сохранить КП».
  const onSaveRef = useRef(onSave);
  onSaveRef.current = onSave;
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if ((e.metaKey || e.ctrlKey) && e.key.toLowerCase() === "s") {
        e.preventDefault();
        onSaveRef.current();
      }
    };
    document.addEventListener("keydown", onKey);
    return () => document.removeEventListener("keydown", onKey);
  }, []);

  // ---------- Разметка ----------

  const ctx: QuoteCtx = {
    form, calc, plan, seesCost, editable, locked, showErrors, problems: issues, set, setLine, flash, equipment,
    deals: server?.deal && !deals.some((d) => d.id === server.deal!.id)
      ? [{ id: server.deal.id, title: server.deal.name, stage: "", amount: 0, currency: "", closed: false }, ...deals]
      : deals,
    canLinkDeal, dealBusy, chooseDeal: (id) => void chooseDeal(id),
  };
  const number = server?.number ?? null;
  const autoNumber = number ?? draft?.number ?? null;
  const title = number ? t("КП № {n}", { n: number }) : t("Новое КП");
  const subtitle = [
    `№ ${form.number.trim() || autoNumber || "—"} ${t("от {d}", { d: form.date ? longDate(form.date) : "—" })}`,
    form.validUntil ? t("действует до {d}", { d: dateLabel(form.validUntil) }) : null,
  ]
    .filter(Boolean)
    .join(" · ");
  const totals: TotalActions = {
    onSave,
    onPdf: () => void pdf(false),
    saving,
    pdfBusy,
    saveLabel: mode === "fix" ? t("Сохранить исправление") : t("Сохранить КП"),
    canSave: editable,
  };
  const autosave = <AutosaveStatus mode={mode} saving={saving} dirty={dirty} savedAt={savedAt} error={saveError} issue={issues[0]?.text ?? null} isNew={!server} onRetry={() => void save()} />;

  return (
    <Ctx.Provider value={ctx}>
      <div className={`${palette.palette} ${s.kp} min-h-full`}>
        <div className="mx-auto w-full max-w-[1600px] px-4 pb-0 pt-3 md:px-8 md:pt-6">
          {/* Шапка: компьютер */}
          <header className="mb-5 max-md:hidden">
            <Link href="/crm/quotes" className={`mb-3 inline-flex items-center gap-1.5 rounded text-[13px] font-medium text-[var(--kp-ink2)] hover:text-[var(--kp-ink)] ${focusRing}`}>
              <ArrowLeft className="size-4" aria-hidden /> {t("Назад")}
            </Link>
            <nav aria-label={t("Навигация")} className="mb-2 flex items-center gap-1.5 text-xs text-[var(--kp-ink3)]">
              <Link href="/" className={`rounded hover:text-[var(--kp-ink)] ${focusRing}`}>
                OneBase
              </Link>
              <span aria-hidden>/</span>
              <Link href="/crm" className={`rounded hover:text-[var(--kp-ink)] ${focusRing}`}>
                {t("CRM")}
              </Link>
              <span aria-hidden>/</span>
              <Link href="/crm/quotes" className={`rounded hover:text-[var(--kp-ink)] ${focusRing}`}>
                {t("КП")}
              </Link>
              <span aria-hidden>/</span>
              <span className="text-[var(--kp-ink2)]" aria-current="page">
                {number ? t("№ {n}", { n: number }) : t("Новое КП")}
              </span>
            </nav>
            <div className="flex flex-wrap items-end justify-between gap-x-6 gap-y-3">
              <div className="min-w-0">
                <div className="flex flex-wrap items-center gap-3">
                  <h1 className="text-[28px] font-semibold leading-tight tracking-[-0.5px]">{title}</h1>
                  <StatusChip status={status} />
                </div>
                <p className="mt-1.5 text-sm text-[var(--kp-ink2)]">{subtitle}</p>
              </div>
              <div className="flex flex-wrap items-center gap-3">
                {autosave}
                <button type="button" onClick={() => void pdf(true)} disabled={pdfBusy} className={secondaryButton}>
                  {pdfBusy ? <Loader2 className="size-4 animate-spin" aria-hidden /> : <Eye className="size-4" aria-hidden />}
                  {t("Предпросмотр PDF")}
                </button>
                {server && (
                  <ActionsMenu server={server} mode={mode} busy={busy} onStatus={(st) => void changeStatus(st)} onAsk={(action) => setAsk({ kind: "reason", action })}
                    onCopy={() => void copyQuote()} onFix={() => setFixing(true)} onStopFix={stopFixing} />
                )}
              </div>
            </div>
          </header>

          {/* Шапка: телефон, 60px */}
          <header className="-mx-4 mb-3 flex h-[60px] items-center gap-3 px-4 md:hidden">
            <Link href="/crm/quotes" aria-label={t("Назад к КП")}
              className={`grid size-10 shrink-0 place-items-center rounded-full border border-[var(--kp-border)] bg-[var(--kp-card)] ${focusRing}`}>
              <ArrowLeft className="size-5" aria-hidden />
            </Link>
            <div className="min-w-0 flex-1">
              <div className="flex items-center gap-2">
                <h1 className="truncate text-[17px] font-semibold">{title}</h1>
                <StatusChip status={status} />
              </div>
              <p className="truncate text-[12px] text-[var(--kp-ink3)]">
                № {form.number.trim() || autoNumber || "—"} · {t("до {d}", { d: form.validUntil ? dateLabel(form.validUntil) : "—" })}
              </p>
            </div>
            <button type="button" onClick={() => void pdf(true)} disabled={pdfBusy} aria-label={t("Предпросмотр PDF")}
              className={`grid size-10 shrink-0 place-items-center rounded-full border border-[var(--kp-border)] bg-[var(--kp-card)] ${focusRing}`}>
              {pdfBusy ? <Loader2 className="size-4 animate-spin" aria-hidden /> : <Eye className="size-4" aria-hidden />}
            </button>
            {server && (
              <ActionsMenu server={server} mode={mode} busy={busy} compact onStatus={(st) => void changeStatus(st)} onAsk={(action) => setAsk({ kind: "reason", action })}
                onCopy={() => void copyQuote()} onFix={() => setFixing(true)} onStopFix={stopFixing} />
            )}
          </header>
          <div className="mb-3 md:hidden">{autosave}</div>

          <Banner server={server} mode={mode} canEdit={canEdit} busy={busy} onCopy={() => void copyQuote()} onFix={() => setFixing(true)} onStopFix={stopFixing} />

          <div className={s.layout}>
            <div className={s.main}>
              <QuoteBuyer card={card} cardLoading={cardLoading} canChangeClient={!server} onPick={(c) => void pickClient(c)}
                onClear={() => {
                  setForm((f) => ({ ...f, client: null, equipmentIds: [], lines: f.lines.map((l) => ({ ...l, equipmentId: null })) }));
                  setCard(null);
                }} />
              <QuoteSpec onAdd={setAdding} onRemove={removeLine} onMove={moveLine} onEdit={setEditing} onInvoice={seesCost ? () => setInvoicing(true) : undefined} />
              {seesCost && form.lines.length > 0 && <QuoteMargin onHighlight={highlight} onApplyPlan={onApplyPlan} />}
              <div className="max-md:hidden">
                <TermsCard />
              </div>
              <MobileParams autoNumber={autoNumber} />
              {server && <Journal server={server} />}
            </div>
            <aside className={`${s.aside} max-md:hidden`} aria-label={t("Параметры КП")}>
              <AsideCards autoNumber={autoNumber} />
              <div className={s.asideTotal}>
                <TotalCard {...totals} />
              </div>
            </aside>
          </div>
          <TotalBar {...totals} />
          <MobileFooter {...totals} />
          <div className="h-10 max-md:hidden" />
        </div>

        {toast && (
          <div role="status" aria-live="polite"
            className="pointer-events-none fixed inset-x-0 bottom-[calc(env(safe-area-inset-bottom)+150px)] z-[70] flex justify-center px-4 md:bottom-28 min-[1200px]:bottom-8">
            <div className={`pointer-events-auto flex max-w-[480px] items-center gap-4 rounded-xl px-4 py-3 text-sm shadow-[var(--kp-shadow-pop)] ${
              toast.tone === "bad" ? "bg-[var(--kp-bad)] text-white" : "bg-[var(--kp-ink)] text-[var(--kp-card)]"
            }`}>
              <span className="min-w-0 flex-1">{toast.text}</span>
              {toast.undo && (
                <button type="button" onClick={() => (toast.undo!(), setToast(null))} className={`shrink-0 font-semibold underline-offset-2 hover:underline ${focusRing}`}>
                  {t("Отменить")}
                </button>
              )}
              <button type="button" onClick={() => setToast(null)} aria-label={t("Закрыть")} className={`-mr-1 grid size-6 shrink-0 place-items-center rounded opacity-80 hover:opacity-100 ${focusRing}`}>
                <X className="size-4" aria-hidden />
              </button>
            </div>
          </div>
        )}

        <AddSheet source={adding} onClose={() => setAdding(null)} onAdd={addLine} unit={addUnit} onUnit={setUnitChoice} />
        {seesCost && <InvoiceSheet open={invoicing} onClose={() => setInvoicing(false)} onApplied={applyInvoice} />}
        <LineSheet lineKey={editing} onClose={() => setEditing(null)} />
        <AskSheet ask={ask} onClose={() => setAsk(null)} busy={busy || saving} quoteNumber={server?.number ?? ""}
          onLoss={() => {
            setAsk(null);
            void doSave(null);
          }}
          onPlan={applyPlan}
          onReason={(action, reason) => {
            setAsk(null);
            if (action === "fix") void doSave(reason);
            else if (action === "cancel") void cancelQuote(reason);
            else void changeStatus(action, reason);
          }}
        />
      </div>
    </Ctx.Provider>
  );
}

function StatusChip({ status }: { status: QuoteStatus }) {
  const t = useT();
  return <span className={`inline-flex h-6 shrink-0 items-center rounded-full px-2.5 text-[12px] font-medium ${statusTone[status]}`}>{t(quoteStatusLabels[status])}</span>;
}

/** Статус автосохранения: «Сохраняем…», «Сохранено в 14:32», «Не сохранено: …» (с «Повторить»), черновик без клиента — что мешает. */
function AutosaveStatus({ mode, saving, dirty, savedAt, error, issue, isNew, onRetry }: {
  mode: string;
  saving: boolean;
  dirty: boolean;
  savedAt: Date | null;
  error: string | null;
  issue: string | null;
  isNew: boolean;
  onRetry: () => void;
}) {
  const t = useT();
  if (mode !== "edit") return mode === "fix" ? <span className="text-[13px] font-medium text-[var(--kp-warn-ink)]">{t("Исправление: сохраните с причиной")}</span> : null;
  const time = savedAt ? savedAt.toLocaleTimeString("ru-RU", { hour: "2-digit", minute: "2-digit" }) : null;
  let body: React.ReactNode;
  if (saving)
    body = (
      <>
        <Loader2 className="size-3.5 animate-spin" aria-hidden /> {t("Сохраняем…")}
      </>
    );
  else if (error && dirty)
    body = (
      <>
        <CircleAlert className="size-3.5 text-[var(--kp-bad)]" aria-hidden />
        <span className="max-w-[320px] truncate text-[var(--kp-bad-ink)]" title={error}>
          {t("Не сохранено: {e}", { e: error })}
        </span>
        <button type="button" onClick={onRetry} className={`font-medium text-[var(--kp-accent-ink)] hover:underline ${focusRing}`}>
          {t("Повторить")}
        </button>
      </>
    );
  else if (dirty && issue)
    body = (
      <span className="max-w-[340px] truncate" title={t(issue)}>
        {isNew ? t("Сохранится, когда будет: {e}", { e: t(issue).replace(/\.$/, "") }) : t("Не сохранено: {e}", { e: t(issue) })}
      </span>
    );
  else if (dirty) body = t("Изменения сохранятся автоматически");
  else if (time)
    body = (
      <>
        <CloudCheck className="size-3.5 text-[var(--kp-ok)]" aria-hidden /> {t("Сохранено в {time}", { time })}
      </>
    );
  else if (isNew) body = t("Черновик сохранится автоматически");
  else
    body = (
      <>
        <CloudCheck className="size-3.5 text-[var(--kp-ok)]" aria-hidden /> {t("Сохранено")}
      </>
    );
  return (
    <span role="status" aria-live="polite" className="inline-flex min-w-0 items-center gap-1.5 text-[12.5px] text-[var(--kp-ink3)]">
      {body}
    </span>
  );
}

/** Выставленное, принятое, отказ, отменённое или чужое КП — что можно сделать. */
function Banner({ server, mode, canEdit, busy, onCopy, onFix, onStopFix }: {
  server: Quote | null;
  mode: string;
  canEdit: boolean;
  busy: boolean;
  onCopy: () => void;
  onFix: () => void;
  onStopFix: () => void;
}) {
  const t = useT();
  if (!server) return null;
  let text: string | null = null;
  if (server.status === "Cancelled")
    text = t("КП отменено {when}: {reason}. Чтобы предложить снова — создайте копию.", { when: momentLabel(server.cancelledAt), reason: server.cancelReason ?? "" });
  else if (mode === "fix") text = t("Исправление выставленного КП: изменения попадут в журнал «было → стало», причина обязательна.");
  else if (server.status !== "Draft")
    text = server.sentAt
      ? t("КП выставлено клиенту {when} — только просмотр. Изменения — в копии КП.", { when: momentLabel(server.sentAt) })
      : t("КП выставлено клиенту — только просмотр. Изменения — в копии КП.");
  else if (!canEdit) text = t("Только просмотр: клиент другого менеджера.");
  const service = server.serviceTicket;
  if (!text && !service) return null;
  return (
    <div className="mb-4 space-y-2">
      {text && (
        <div className={`flex flex-wrap items-center gap-3 rounded-xl border px-4 py-3 text-[13.5px] ${
          mode === "fix" ? "border-[var(--kp-warn-border)] bg-[var(--kp-warn-field)] text-[var(--kp-warn-ink)]" : "border-[var(--kp-border)] bg-[var(--kp-card)] text-[var(--kp-ink2)]"
        }`}>
          <span className="min-w-0 flex-1">{text}</span>
          {mode === "fix" ? (
            <button type="button" onClick={onStopFix} className={`${secondaryButton} h-9`}>
              {t("Отменить исправление")}
            </button>
          ) : (
            <>
              {canEdit && server.status !== "Draft" && server.status !== "Cancelled" && (
                <button type="button" onClick={onFix} disabled={busy} className={`${secondaryButton} h-9`}>
                  <PencilLine className="size-4" aria-hidden /> {t("Исправить")}
                </button>
              )}
              {server.status !== "Draft" && (
                <button type="button" onClick={onCopy} disabled={busy} className={`${primaryButton} h-9`}>
                  <Copy className="size-4" aria-hidden /> {t("Создать копию КП")}
                </button>
              )}
            </>
          )}
        </div>
      )}
      {service && (
        <div className="rounded-xl border border-[var(--kp-border)] bg-[var(--kp-card)] px-4 py-3 text-[13.5px] text-[var(--kp-ink2)]">
          {t("КП собрано из сервисной заявки")}{" "}
          <Link href={`/service/${service.id}`} className={`font-medium text-[var(--kp-accent-ink)] hover:underline ${focusRing}`}>
            {service.name}
          </Link>
          {t(": позиции и количество запчастей меняются в заявке, здесь — цены, маржа и условия.")}
        </div>
      )}
    </div>
  );
}

/** «Ещё»: статус (выставлено, принято, отказ, в черновик), исправить, копия, отменить КП. */
function ActionsMenu({ server, mode, busy, compact = false, onStatus, onAsk, onCopy, onFix, onStopFix }: {
  server: Quote;
  mode: string;
  busy: boolean;
  compact?: boolean;
  onStatus: (status: QuoteStatus) => void;
  onAsk: (action: "Rejected" | "Draft" | "cancel") => void;
  onCopy: () => void;
  onFix: () => void;
  onStopFix: () => void;
}) {
  const t = useT();
  const [open, setOpen] = useState(false);
  const ref = useRef<HTMLDivElement>(null);
  useEffect(() => {
    if (!open) return;
    const close = (e: MouseEvent | KeyboardEvent) => {
      if (e instanceof KeyboardEvent ? e.key === "Escape" : !ref.current?.contains(e.target as Node)) setOpen(false);
    };
    document.addEventListener("mousedown", close);
    document.addEventListener("keydown", close);
    return () => {
      document.removeEventListener("mousedown", close);
      document.removeEventListener("keydown", close);
    };
  }, [open]);
  const can = server.canEdit;
  const st = server.status;
  const items: { key: string; label: string; icon: React.ReactNode; run: () => void; danger?: boolean }[] = [
    ...(can && st === "Draft" ? [{ key: "sent", label: t("Выставлено клиенту"), icon: <Send className="size-4" />, run: () => onStatus("Sent") }] : []),
    ...(can && st === "Sent"
      ? [
          { key: "acc", label: t("Принято клиентом"), icon: <Check className="size-4" />, run: () => onStatus("Accepted") },
          { key: "rej", label: t("Отказ…"), icon: <X className="size-4" />, run: () => onAsk("Rejected") },
        ]
      : []),
    ...(can && st !== "Draft" && st !== "Cancelled"
      ? [
          { key: "draft", label: t("Вернуть в черновик…"), icon: <Undo2 className="size-4" />, run: () => onAsk("Draft") },
          mode === "fix"
            ? { key: "stopfix", label: t("Отменить исправление"), icon: <X className="size-4" />, run: onStopFix }
            : { key: "fix", label: t("Исправить с причиной"), icon: <PencilLine className="size-4" />, run: onFix },
        ]
      : []),
    { key: "copy", label: t("Создать копию КП"), icon: <Copy className="size-4" />, run: onCopy },
    ...(can && st !== "Cancelled" ? [{ key: "cancel", label: t("Отменить КП…"), icon: <Ban className="size-4" />, run: () => onAsk("cancel"), danger: true }] : []),
  ];
  return (
    <div ref={ref} className="relative">
      <button type="button" onClick={() => setOpen((o) => !o)} disabled={busy} aria-haspopup="menu" aria-expanded={open} aria-label={t("Действия с КП")}
        className={compact ? `grid size-10 place-items-center rounded-full border border-[var(--kp-border)] bg-[var(--kp-card)] ${focusRing}` : `${secondaryButton} w-10 px-0`}>
        {busy ? <Loader2 className="size-4 animate-spin" aria-hidden /> : <MoreHorizontal className="size-4" aria-hidden />}
      </button>
      {open && (
        <ul role="menu" className="absolute right-0 top-[calc(100%+6px)] z-40 min-w-[240px] rounded-xl border border-[var(--kp-border)] bg-[var(--kp-card)] py-1.5 shadow-[var(--kp-shadow-pop)]">
          {items.map((item) => (
            <li key={item.key} role="none">
              <button type="button" role="menuitem"
                onClick={() => {
                  setOpen(false);
                  item.run();
                }}
                className={`flex w-full items-center gap-2.5 px-3.5 py-2 text-left text-[13.5px] hover:bg-[var(--kp-head)] ${focusRing} ${item.danger ? "text-[var(--kp-bad-ink)]" : "text-[var(--kp-ink)]"}`}>
                <span className="opacity-80" aria-hidden>
                  {item.icon}
                </span>
                {item.label}
              </button>
            </li>
          ))}
        </ul>
      )}
    </div>
  );
}

/** Вопросы: строки в убыток; маржа КП ко всем при ценах вручную; причина (исправление, отказ, возврат в черновик, отмена). */
function AskSheet({ ask, onClose, busy, quoteNumber, onLoss, onPlan, onReason }: {
  ask: Ask | null;
  onClose: () => void;
  busy: boolean;
  quoteNumber: string;
  onLoss: () => void;
  onPlan: (resetManual: boolean) => void;
  onReason: (action: "fix" | "Rejected" | "Draft" | "cancel", reason: string) => void;
}) {
  const t = useT();
  const { form } = useQuote();
  const [reason, setReason] = useState("");
  useEffect(() => setReason(""), [ask]);
  if (!ask) return <KpSheet open={false} onClose={onClose} title="">{null}</KpSheet>;
  if (ask.kind === "loss")
    return (
      <KpSheet open onClose={onClose} title={t("Позиции в убыток")}
        footer={
          <div className="flex justify-end gap-2">
            <button type="button" onClick={onClose} className={secondaryButton}>
              {t("Вернуться")}
            </button>
            <button type="button" onClick={onLoss} disabled={busy} className={primaryButton}>
              {t("Сохранить в убыток")}
            </button>
          </div>
        }>
        <p className="text-[14px] leading-relaxed">
          {t("Строки {lines} продаются ниже себестоимости (маржа меньше нуля). Сохранить КП так?", { lines: ask.lines.join(", ") })}
        </p>
      </KpSheet>
    );
  if (ask.kind === "plan")
    return (
      <KpSheet open onClose={onClose} title={t("Применить {p} % ко всем", { p: form.margin })}
        footer={
          <div className="flex flex-wrap justify-end gap-2">
            <button type="button" onClick={() => onPlan(false)} className={secondaryButton}>
              {t("Только без ручной цены")}
            </button>
            <button type="button" onClick={() => onPlan(true)} className={primaryButton}>
              {t("Всем, сбросить ручные цены")}
            </button>
          </div>
        }>
        <p className="text-[14px] leading-relaxed">
          {t("У {n} поз. цена вручную. Сбросить её на расчётную цену с маржой {p} % или оставить как есть?", { n: ask.manual, p: form.margin })}
        </p>
      </KpSheet>
    );
  const titles = {
    fix: t("Причина исправления"),
    Rejected: t("Причина отказа"),
    Draft: t("Причина возврата в черновик"),
    cancel: t("Отменить КП № {n}", { n: quoteNumber }),
  } as const;
  const hints = {
    fix: t("КП уже выставлено: изменения попадут в журнал «было → стало»."),
    Rejected: t("Почему клиент отказался — видно в журнале КП."),
    Draft: t("КП снова станет черновиком и будет сохраняться автоматически."),
    cancel: t("КП останется в списке с пометкой «Отменено»; удалить его нельзя."),
  } as const;
  return (
    <KpSheet open onClose={onClose} title={titles[ask.action]}
      footer={
        <div className="flex justify-end gap-2">
          <button type="button" onClick={onClose} className={secondaryButton}>
            {t("Отмена")}
          </button>
          <button type="button" disabled={busy || !reason.trim()} onClick={() => onReason(ask.action, reason.trim())}
            className={ask.action === "cancel" ? `${primaryButton} bg-[var(--kp-bad)] hover:bg-[var(--kp-bad-ink)]` : primaryButton}>
            {ask.action === "fix" ? t("Сохранить исправление") : ask.action === "cancel" ? t("Отменить КП") : t("Подтвердить")}
          </button>
        </div>
      }>
      <label className="block">
        <span className="mb-1.5 block text-[12.5px] font-medium text-[var(--kp-ink2)]">{t("Причина")}</span>
        <textarea value={reason} onChange={(e) => setReason(e.target.value)} maxLength={1000} rows={3} autoFocus className={`${s.field} h-auto min-h-[84px] py-2.5`} />
      </label>
      <p className="mt-2 text-[12px] text-[var(--kp-ink3)]">{hints[ask.action]}</p>
    </KpSheet>
  );
}

const changeLabels: Record<string, string> = { update: "исправление", status: "статус", cancel: "отмена" };

/** Журнал: исправления, статусы и отмены (кто, когда, причина); кто создал и когда выставлено. */
function Journal({ server }: { server: Quote }) {
  const t = useT();
  return (
    <details className="group rounded-xl border border-[var(--kp-border)] bg-[var(--kp-card)] max-md:rounded-2xl">
      <summary className={`flex cursor-pointer list-none items-center justify-between gap-3 px-4 py-3.5 text-[13.5px] md:px-5 ${focusRing}`}>
        <span className="font-semibold">{t("Журнал КП")}</span>
        <span className="text-[12.5px] text-[var(--kp-ink3)]">
          {t("Создал {who} {when}", { who: server.createdBy?.name ?? "—", when: momentLabel(server.createdAt) })}
          {server.sentAt ? ` · ${t("выставлено {when}", { when: momentLabel(server.sentAt) })}` : ""}
        </span>
      </summary>
      <ul className="divide-y divide-[var(--kp-divider)] border-t border-[var(--kp-divider)] text-[13px]">
        {server.changes.length === 0 ? (
          <li className="px-4 py-3 text-[var(--kp-ink3)] md:px-5">{t("Исправлений и смен статуса пока не было.")}</li>
        ) : (
          server.changes.map((c) => (
            <li key={c.id} className="px-4 py-2.5 md:px-5">
              <span className="text-[var(--kp-ink3)]">{momentLabel(c.at)}</span> · {c.actor?.name ?? "—"} · {t(changeLabels[c.action] ?? c.action)}: {c.reason}
            </li>
          ))
        )}
      </ul>
    </details>
  );
}
