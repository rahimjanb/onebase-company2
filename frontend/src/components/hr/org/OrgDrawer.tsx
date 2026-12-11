"use client";

import { useEffect, useLayoutEffect, useRef, useState } from "react";

/** Видимый на экране элемент узла дерева: на странице два вида (ноутбук и телефон), один из них скрыт. */
export function visibleOrgElement(id: string | null): HTMLElement | null {
  if (!id) return null;
  for (const el of document.querySelectorAll<HTMLElement>(`[data-org-id="${CSS.escape(id)}"]`)) if (el.offsetParent !== null) return el;
  return null;
}

type Rect = { top: number; left: number; width: number; height: number };

/**
 * Оболочка панели узла «Оргструктуры» (ТЗ OrgDetailsDrawer): затемнение #03060D 72% на всю страницу (клик закрывает), поверх него — синяя рамка
 * выбранной карточки дерева (позиция из DOM-узла карточки, следует за открытым узлом), справа — непрозрачная панель min(480px, 50vw) на всю
 * высоту: шапка и подвал зафиксированы, тело прокручивается. На телефоне — снизу, как остальные листы. Выезд справа 240 мс и затемнение 200 мс,
 * при «уменьшить движение» — без сдвига. role="dialog", фокус — на «Закрыть», Tab не выходит из панели, Esc закрывает; после закрытия фокус
 * возвращается на карточку дерева. suspended — поверх открыто окно правки: клавиши панели не перехватывают.
 */
export function OrgDrawer({
  labelledBy,
  highlightId,
  onClose,
  suspended = false,
  header,
  footer,
  children,
  bodyRef,
}: {
  labelledBy: string;
  highlightId: string | null;
  onClose: () => void;
  suspended?: boolean;
  header: React.ReactNode;
  footer?: React.ReactNode;
  children: React.ReactNode;
  bodyRef?: React.Ref<HTMLDivElement>;
}) {
  const panel = useRef<HTMLDivElement>(null);
  const overlay = useRef<HTMLDivElement>(null);
  const close = useRef(onClose);
  const paused = useRef(suspended);
  const lastId = useRef(highlightId);
  useEffect(() => {
    close.current = onClose;
    paused.current = suspended;
    lastId.current = highlightId;
  });

  // Открытие: блокировка прокрутки страницы, анимация, фокус на «Закрыть», ловушка Tab и Esc; закрытие — фокус на карточку узла.
  useEffect(() => {
    const previous = document.activeElement as HTMLElement | null;
    const scroller = document.querySelector<HTMLElement>("[data-app-scroll]");
    const overflow = scroller?.style.overflow ?? "";
    if (scroller) scroller.style.overflow = "hidden";
    const reduce = window.matchMedia("(prefers-reduced-motion: reduce)").matches;
    const side = window.matchMedia("(min-width: 768px)").matches;
    overlay.current?.animate([{ opacity: 0 }, { opacity: 1 }], { duration: 200, easing: "ease-out" });
    if (!reduce)
      panel.current?.animate([{ transform: side ? "translateX(100%)" : "translateY(100%)" }, { transform: "none" }], { duration: 240, easing: "ease-out" });
    else panel.current?.animate([{ opacity: 0 }, { opacity: 1 }], { duration: 200, easing: "ease-out" });

    const focusables = () =>
      [...(panel.current?.querySelectorAll<HTMLElement>("button, [href], input, select, textarea, [tabindex]:not([tabindex='-1'])") ?? [])].filter(
        (el) => !el.hasAttribute("disabled") && el.offsetParent !== null,
      );
    const frame = requestAnimationFrame(() => (panel.current?.querySelector<HTMLElement>("[data-autofocus]") ?? focusables()[0])?.focus({ preventScroll: true }));
    const onKey = (e: KeyboardEvent) => {
      if (paused.current || e.defaultPrevented) return;
      if (e.key === "Escape") {
        e.stopPropagation();
        close.current();
      } else if (e.key === "Tab") {
        const list = focusables();
        if (list.length === 0) return;
        const first = list[0];
        const last = list[list.length - 1];
        const inside = panel.current?.contains(document.activeElement) ?? false;
        if (!inside || (e.shiftKey && document.activeElement === first)) {
          e.preventDefault();
          (e.shiftKey ? last : first).focus();
        } else if (!e.shiftKey && document.activeElement === last) {
          e.preventDefault();
          first.focus();
        }
      }
    };
    document.addEventListener("keydown", onKey);
    return () => {
      cancelAnimationFrame(frame);
      document.removeEventListener("keydown", onKey);
      if (scroller) scroller.style.overflow = overflow;
      const card = visibleOrgElement(lastId.current);
      (card && card.isConnected ? card : previous)?.focus?.({ preventScroll: true });
    };
  }, []);

  // Рамка выбранной карточки: прокрутить карточку в видимую часть (если её не видно) и обвести поверх затемнения; пересчёт при изменении окна.
  const [rect, setRect] = useState<Rect | null>(null);
  useLayoutEffect(() => {
    const measure = () => {
      const el = visibleOrgElement(highlightId);
      if (!el || !window.matchMedia("(min-width: 768px)").matches) return setRect(null);
      const r = el.getBoundingClientRect();
      setRect(r.width > 0 ? { top: r.top, left: r.left, width: r.width, height: r.height } : null);
    };
    const el = visibleOrgElement(highlightId);
    if (el) {
      const r = el.getBoundingClientRect();
      if (r.bottom < 0 || r.top > window.innerHeight) el.scrollIntoView({ block: "center", inline: "nearest" });
    }
    measure();
    // После изменения окна дерево перестраивается (ветка на узком экране — другая карточка того же узла): мерить через кадр, когда раскладка готова.
    let frame = 0;
    const later = () => {
      cancelAnimationFrame(frame);
      frame = requestAnimationFrame(() => (frame = requestAnimationFrame(measure)));
    };
    window.addEventListener("resize", later);
    const ro = new ResizeObserver(later);
    ro.observe(document.documentElement);
    if (el) ro.observe(el);
    return () => {
      cancelAnimationFrame(frame);
      window.removeEventListener("resize", later);
      ro.disconnect();
    };
  }, [highlightId]);

  return (
    <div className="fixed inset-0 z-50">
      <div ref={overlay} className="absolute inset-0 bg-[#03060d]/[0.72]" onClick={onClose} aria-hidden />
      {rect && (
        <div
          aria-hidden
          className="pointer-events-none absolute rounded-[18px] border-2 border-[#3d7bff] shadow-[0_0_24px_#3d7bff66] transition-[top,left,width,height] duration-200 motion-reduce:transition-none"
          style={{ top: rect.top - 2, left: rect.left - 2, width: rect.width + 4, height: rect.height + 4 }}
        />
      )}
      <div
        ref={panel}
        data-org-panel
        role="dialog"
        aria-modal="true"
        aria-labelledby={labelledBy}
        className="absolute inset-x-0 bottom-0 top-[64px] flex flex-col overflow-hidden rounded-t-3xl border-t border-line-strong bg-surface text-ink shadow-2xl md:inset-y-0 md:left-auto md:right-0 md:top-0 md:w-[min(480px,50vw)] md:rounded-none md:border-l md:border-t-0 md:shadow-[-24px_0_60px_#000000aa]"
      >
        <div className="mx-auto mt-2 h-1 w-10 shrink-0 rounded-full bg-line-strong md:hidden" aria-hidden />
        {header}
        <div ref={bodyRef} className="min-h-0 flex-1 overflow-y-auto overscroll-contain">
          {children}
        </div>
        {footer && <div className="shrink-0 border-t border-line px-6 pb-[calc(18px+env(safe-area-inset-bottom))] pt-3.5">{footer}</div>}
      </div>
    </div>
  );
}
