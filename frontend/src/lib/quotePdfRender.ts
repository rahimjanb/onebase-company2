// КП в PDF в браузере: pdfmake и шрифт Roboto грузятся только по нажатию кнопки (около 2,7 МБ), документ — quoteDocDefinition.

import { quoteDocDefinition, quoteFileName, quotePdfInput, type QuotePdfSource } from "./quotePdf.ts";

let loaded: Promise<typeof import("pdfmake/build/pdfmake").default> | null = null;

function pdfMake() {
  loaded ??= Promise.all([import("pdfmake/build/pdfmake"), import("pdfmake/build/vfs_fonts")])
    .then(([lib, fonts]) => {
      const pdf = lib.default;
      pdf.addVirtualFileSystem(fonts.default);
      // Логотип — data URL из настроек; загрузка картинок по ссылкам не нужна и запрещена.
      pdf.setUrlAccessPolicy(() => false);
      return pdf;
    })
    .catch((e) => {
      loaded = null;
      throw e;
    });
  return loaded;
}

async function build(q: QuotePdfSource) {
  return (await pdfMake()).createPdf(quoteDocDefinition(quotePdfInput(q)));
}

/** Скачать файл «КП_15-12-2_Покупатель.pdf». */
export async function downloadQuotePdf(q: QuotePdfSource): Promise<void> {
  await (await build(q)).download(quoteFileName(q));
}

/**
 * Открыть в новой вкладке (просмотр и печать). Вкладку открывает вызывающий сразу по нажатию — иначе браузер её заблокирует, — а сюда
 * передаёт её; при ошибке вкладка закрывается.
 */
export async function openQuotePdf(q: QuotePdfSource, win: Window): Promise<void> {
  try {
    await (await build(q)).open(win);
  } catch (e) {
    win.close();
    throw e;
  }
}
