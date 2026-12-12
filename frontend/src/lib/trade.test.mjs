// ВЭД и партии сырья в интерфейсе (lib/trade.ts): шаги поставки, подписи этапов и статей, килограммы, ссылки:
// node --test src/lib/trade.test.mjs.
import assert from "node:assert/strict";
import { test } from "node:test";
import { costKindLabels, costKinds, kgNumber, lotHref, lotNumber, shipmentHref, shipmentStageLabels, shipmentStages, shipmentStageTone, shipmentSteps } from "./trade.ts";

test("шаги поставки: факт, план, растаможка без плана", () => {
  const steps = shipmentSteps({
    orderedOn: "2026-10-01", shipPlanned: "2026-11-01", shippedOn: "2026-11-05", arrivalPlanned: "2026-12-01", arrivedOn: null,
    clearedOn: null, deliveryPlanned: "2026-12-20", deliveredOn: null,
  });
  assert.deepEqual(steps.map((s) => s.key), ["ordered", "shipped", "arrived", "cleared", "delivered"]);
  assert.equal(steps[1].done, "2026-11-05");
  assert.equal(steps[2].done, null);
  assert.equal(steps[2].plan, "2026-12-01");
  assert.equal(steps[3].plan, null);
});

test("у каждого этапа и статьи затрат есть подпись и цвет", () => {
  for (const s of shipmentStages) {
    assert.ok(shipmentStageLabels[s], s);
    assert.ok(shipmentStageTone[s], s);
  }
  assert.equal(costKinds.length, Object.keys(costKindLabels).length);
  for (const k of costKinds) assert.ok(costKindLabels[k], k);
});

const nbsp = "\u00a0";

test("килограммы: разряды и до трёх знаков", () => {
  assert.equal(kgNumber(19500), `19${nbsp}500`);
  assert.equal(kgNumber(12.3456), "12,346");
  assert.equal(kgNumber(0), "0");
});

test("ссылки и номер партии", () => {
  assert.equal(shipmentHref("a"), "/crm/shipments/a");
  assert.equal(lotHref("b"), "/crm/lots/b");
  assert.equal(lotNumber(12), "№ 12");
});
