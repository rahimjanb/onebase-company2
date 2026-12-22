// «AI-финансист» в интерфейсе (lib/finance-agent.ts): размер файла, строка запроса, адрес оригинала, предупреждение про группы, webhook:
// node --test src/lib/finance-agent.test.mjs.
import assert from "node:assert/strict";
import { test } from "node:test";
import {
  accessLevelLabel,
  documentFileUrl,
  documentStatusLabel,
  fileKinds,
  fileSize,
  groupBlindSpot,
  groupStatusLabel,
  query,
  webhookReady,
} from "./finance-agent.ts";

test("размер файла — Б, КБ, МБ с запятой", () => {
  assert.equal(fileSize(512), "512 Б");
  assert.equal(fileSize(2048), "2 КБ");
  assert.equal(fileSize(1536), "1,5 КБ");
  assert.equal(fileSize(5 * 1024 * 1024), "5 МБ");
  assert.equal(fileSize(Math.round(2.4 * 1024 * 1024)), "2,4 МБ");
});

test("строка запроса — без пустых значений, с кодированием", () => {
  assert.equal(query({}), "");
  assert.equal(query({ status: "", search: undefined, take: 50 }), "?take=50");
  assert.equal(query({ search: "счёт №5", skip: 0 }), "?search=%D1%81%D1%87%D1%91%D1%82%20%E2%84%965&skip=0");
});

test("оригинал скачивается только через API", () => {
  assert.equal(documentFileUrl("abc"), "/bff/api/finance-agent/documents/abc/file");
});

test("бот не видит файлов в группе без админа и с privacy mode", () => {
  assert.equal(groupBlindSpot({ status: "active", botIsAdmin: false }, { canReadAllGroupMessages: false }), true);
  assert.equal(groupBlindSpot({ status: "active", botIsAdmin: true }, { canReadAllGroupMessages: false }), false);
  assert.equal(groupBlindSpot({ status: "active", botIsAdmin: false }, { canReadAllGroupMessages: true }), false);
  assert.equal(groupBlindSpot({ status: "pending", botIsAdmin: false }, { canReadAllGroupMessages: false }), false);
});

test("webhook — только https и не localhost", () => {
  assert.equal(webhookReady("https://one.example.uz"), true);
  assert.equal(webhookReady("http://one.example.uz"), false);
  assert.equal(webhookReady("https://localhost:3180"), false);
  assert.equal(webhookReady("не адрес"), false);
});

test("подписи есть у всех статусов, уровней и видов файлов", () => {
  assert.deepEqual(Object.keys(documentStatusLabel), ["received", "needs_legal_entity", "processing", "processed", "failed"]);
  assert.deepEqual(Object.keys(groupStatusLabel), ["pending", "active", "disabled", "left"]);
  assert.deepEqual(Object.keys(accessLevelLabel), ["view", "submit", "approve"]);
  assert.deepEqual(fileKinds.map((k) => k.key), ["pdf", "docx", "doc", "xlsx", "xls", "image", "voice", "text"]);
});
