/**
 * Метка «preview» тестовой системы (deploy/preview) у логотипа OneBase и Sales Base: видна только при data-preview на <html>
 * (корневой макет по PREVIEW=true, стили .preview-tag в globals.css), в рабочем OneBase скрыта. Для тёмного фона сайдбара и шапки.
 */
export function PreviewTag() {
  return (
    <span className="preview-tag items-center rounded-md bg-white/12 px-1.5 py-0.5 text-[11px] font-semibold leading-4 tracking-wide text-white/90">
      preview
    </span>
  );
}
