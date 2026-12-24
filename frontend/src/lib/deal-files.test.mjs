// Файлы договора сделки (lib/deal-files.ts): проверка файла до загрузки, подписи размера, адреса: node --test src/lib/deal-files.test.mjs.
import assert from "node:assert/strict";
import { test } from "node:test";
import { DEAL_FILE_ACCEPT, MAX_DEAL_FILE_BYTES, dealFileProblem, dealFileUrl, dealFilesPath, fileSizeLabel } from "./deal-files.ts";

test("до загрузки: формат по расширению (без учёта регистра), пустой файл, лимит 5 МБ включительно", () => {
  assert.equal(MAX_DEAL_FILE_BYTES, 5 * 1024 * 1024);
  assert.equal(dealFileProblem({ name: "Договор № 15.pdf", size: 120_000 }), null);
  assert.equal(dealFileProblem({ name: "СКАН.JPG", size: 1 }), null);
  assert.equal(dealFileProblem({ name: "Приложение.docx", size: MAX_DEAL_FILE_BYTES }), null);
  assert.equal(dealFileProblem({ name: "Договор.pdf", size: MAX_DEAL_FILE_BYTES + 1 }), "Файл больше 5 МБ — сожмите скан или сохраните PDF меньшего размера.");
  assert.equal(dealFileProblem({ name: "Договор.pdf", size: 0 }), "Файл пустой.");
  for (const name of ["setup.exe", "Договор.xlsx", "Договор", "pdf"]) {
    assert.equal(dealFileProblem({ name, size: 10 }), "Договор — PDF, Word (DOC, DOCX) или фото (JPG, PNG).", name);
  }
  assert.equal(DEAL_FILE_ACCEPT, ".pdf,.doc,.docx,.jpg,.jpeg,.png");
});

test("размер: килобайты целыми, мегабайты с одной цифрой после запятой", () => {
  assert.equal(fileSizeLabel(10), "1 КБ");
  assert.equal(fileSizeLabel(850 * 1024), "850 КБ");
  assert.equal(fileSizeLabel(1.25 * 1024 * 1024), "1,3 МБ");
  assert.equal(fileSizeLabel(MAX_DEAL_FILE_BYTES), "5 МБ");
});

test("адреса: список и загрузка — у сделки, скачивание — по файлу через BFF", () => {
  assert.equal(dealFilesPath("d1"), "crm/deals/d1/files");
  assert.equal(dealFileUrl("f1"), "/bff/api/crm/deal-files/f1");
});
