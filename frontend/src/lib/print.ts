// Печать (PDF) только выбранного блока страницы: остальное скрыто стилями @media print (globals.css, data-ai-print), на время печати — светлая тема.
// Используют AI-консультант (ответ или переписка) и HR → «Оргструктура» (дерево как на экране).

/** Напечатать только el; landscape — альбомная страница (широкое дерево). */
export function printElement(el: HTMLElement | null, landscape = false) {
  if (!el) return;
  const root = document.documentElement;
  const theme = root.getAttribute("data-theme");
  let page: HTMLStyleElement | null = null;
  if (landscape) {
    page = document.createElement("style");
    page.textContent = "@page { size: A4 landscape; margin: 10mm; }";
    document.head.appendChild(page);
  }
  el.setAttribute("data-ai-print-target", "");
  root.setAttribute("data-ai-print", "");
  root.setAttribute("data-theme", "light");
  const done = () => {
    el.removeAttribute("data-ai-print-target");
    root.removeAttribute("data-ai-print");
    if (theme === null) root.removeAttribute("data-theme");
    else root.setAttribute("data-theme", theme);
    page?.remove();
    window.removeEventListener("afterprint", done);
  };
  window.addEventListener("afterprint", done);
  window.print();
}
