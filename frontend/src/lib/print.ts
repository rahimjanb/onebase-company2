// Печать (PDF) только выбранного блока страницы: остальное скрыто стилями @media print (globals.css, data-ai-print), на время печати — светлая тема.
// Использует AI-консультант (ответ или переписка).

/** Напечатать только el. */
export function printElement(el: HTMLElement | null) {
  if (!el) return;
  const root = document.documentElement;
  const theme = root.getAttribute("data-theme");
  el.setAttribute("data-ai-print-target", "");
  root.setAttribute("data-ai-print", "");
  root.setAttribute("data-theme", "light");
  const done = () => {
    el.removeAttribute("data-ai-print-target");
    root.removeAttribute("data-ai-print");
    if (theme === null) root.removeAttribute("data-theme");
    else root.setAttribute("data-theme", theme);
    window.removeEventListener("afterprint", done);
  };
  window.addEventListener("afterprint", done);
  window.print();
}
