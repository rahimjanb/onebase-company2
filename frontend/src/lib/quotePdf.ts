// КП в PDF: описание документа для pdfmake (шрифт Roboto из сборки pdfmake) — тот же вид, что у образца владельца (КП № 15/12-2): шапка
// с логотипом и контактами, номер и срок действия, «Поставщик» и «Покупатель», «Спецификация цен», итоги с НДС, сумма прописью, «Условия»,
// подпись, подвал с реквизитами и номером страницы. Размеры и отступы сняты с образца (A4, поля 40 pt). Без импортов, кроме ./quotes.ts.

import { longDate, qtyText, shortDate, sumInWords, sumText, type Quote, type QuoteEquipment, type QuoteSupplier } from "./quotes.ts";

const INK = "#1c2622";
const MUTED = "#66756d";
const RULE = "#d9e3dd";
const BOX = "#f6faf8";
const WIDTH = 515.28; // A4 595.28 − поля 2 × 40

export type QuotePdfInput = Pick<
  Quote,
  | "number"
  | "date"
  | "validUntil"
  | "buyerName"
  | "buyerCity"
  | "equipmentText"
  | "vatPercent"
  | "subtotal"
  | "vatAmount"
  | "total"
  | "paymentTerms"
  | "deliveryTime"
  | "deliveryTerms"
  | "warranty"
  | "remark"
> & {
  supplier: QuoteSupplier;
  /** equipment — единица оборудования, для которой позиция («тип модель, S/N …»); null — без привязки. */
  lines: (Pick<Quote["lines"][number], "article" | "name" | "quantity" | "unit" | "price" | "amount"> & { equipment: string | null })[];
};

/** КП (или его часть) для PDF: строки — с привязкой к единице, единицы — для их названий. */
export type QuotePdfSource = Omit<QuotePdfInput, "lines"> & {
  units?: Pick<QuoteEquipment, "id" | "text" | "print" | "serial">[] | null;
  lines: (Pick<Quote["lines"][number], "article" | "name" | "quantity" | "unit" | "price" | "amount"> & { equipmentId?: string | null; equipment?: string | null })[];
};

/** Единица в PDF: «тип модель, S/N …» (как unitTitle в quote-form.ts). */
const unitName = (e: Pick<QuoteEquipment, "text" | "print" | "serial">) => (e.print ? (e.serial ? `${e.print}, S/N ${e.serial}` : e.print) : e.text);

/**
 * Только то, что видит клиент: себестоимость, маржа, наценка, прибыль, «цена вручную» и заметка для своих в PDF не попадают — даже если
 * вызывающий передал КП целиком. Привязка строки к единице оборудования — названием единицы.
 */
export function quotePdfInput(q: QuotePdfSource): QuotePdfInput {
  const units = new Map((q.units ?? []).map((u) => [u.id, unitName(u)]));
  return {
    number: q.number,
    date: q.date,
    validUntil: q.validUntil,
    buyerName: q.buyerName,
    buyerCity: q.buyerCity,
    equipmentText: q.equipmentText,
    vatPercent: q.vatPercent,
    subtotal: q.subtotal,
    vatAmount: q.vatAmount,
    total: q.total,
    paymentTerms: q.paymentTerms,
    deliveryTime: q.deliveryTime,
    deliveryTerms: q.deliveryTerms,
    warranty: q.warranty ?? null,
    remark: q.remark ?? null,
    supplier: q.supplier,
    lines: q.lines.map((l) => ({
      article: l.article,
      name: l.name,
      quantity: l.quantity,
      unit: l.unit,
      price: l.price,
      amount: l.amount,
      equipment: (l.equipmentId ? units.get(l.equipmentId) : null) ?? l.equipment ?? null,
    })),
  };
}

/** Группы позиций по оборудованию в PDF — только если групп больше одной (одна единица уже напечатана у покупателя). */
export function pdfUnitHeads(lines: Pick<QuotePdfInput["lines"][number], "equipment">[]): (string | null)[] {
  const groups = new Set(lines.map((l) => l.equipment ?? null));
  if (groups.size < 2) return lines.map(() => null);
  return lines.map((l, i) => (i === 0 || (l.equipment ?? null) !== (lines[i - 1].equipment ?? null) ? (l.equipment ? `Для оборудования: ${l.equipment}` : "Прочие позиции") : null));
}

type Node = Record<string, unknown> | string;

const join = (parts: (string | null | undefined)[], sep: string) => parts.filter((p) => p && p.trim()).join(sep);

/**
 * Подпись разрядкой: «П О С Т А В Щ И К» (разрядка снята с образца). Как в образце, пробел между словами — без разрядки: слова — отдельными
 * кусками текста, пробел — своим, без интервала.
 */
const caps = (text: string, fontSize: number, color: string, spacing: number, extra: Record<string, unknown> = {}): Node => ({
  text: text
    .toUpperCase()
    .split(" ")
    .flatMap((word, i) => [...(i > 0 ? [{ text: " ", characterSpacing: 0 }] : []), { text: word, characterSpacing: spacing }]),
  fontSize,
  bold: true,
  color,
  ...extra,
});

/** Блок «Поставщик» или «Покупатель»: подпись, название, строки. */
function party(label: string, accent: string, name: string, rows: string[]): Node {
  return {
    stack: [
      caps(label, 7, accent, 1.2),
      { text: name, fontSize: 9.5, bold: true, color: INK, margin: [0, 4, 0, 0] },
      ...rows.map((row) => ({ text: row, fontSize: 8.5, color: INK, margin: [0, 1.5, 0, 0] })),
    ],
  };
}

/** Описание документа pdfmake. Пустые реквизиты пропускаются (строки и разделители). */
export function quoteDocDefinition(q: QuotePdfInput): Record<string, unknown> {
  const s = q.supplier;
  const accent = s.accentColor || "#2c7c58";
  const supplierName = s.name ?? "";
  const bank = join([s.bankAccount ? `р/с ${s.bankAccount}` : null, s.bankName ? `в ${s.bankName}` : null, s.mfo ? `МФО ${s.mfo}` : null], ", ");
  const footerBank = join([s.bankAccount ? `р/с ${s.bankAccount}` : null, s.bankName, s.mfo ? `МФО ${s.mfo}` : null], ", ");
  const vat = q.vatPercent;
  const vatText = vat > 0 ? `${String(vat).replace(".", ",")}%` : "";

  const head = [
    { text: "№", alignment: "center" },
    { text: "Артикул" },
    { text: "Наименование" },
    { text: "Кол-во", alignment: "right" },
    { text: "Ед.", alignment: "center" },
    { text: "Цена, сум", alignment: "right" },
    { text: "Сумма, сум", alignment: "right" },
  ].map((cell) => ({ ...cell, fontSize: 7.5, bold: true, color: "#ffffff", fillColor: accent }));
  const heads = pdfUnitHeads(q.lines);
  const body = q.lines.flatMap((line, i) => [
    ...(heads[i]
      ? [[{ text: heads[i], colSpan: 7, fontSize: 8.5, bold: true, color: accent, fillColor: BOX, margin: [0, 1, 0, 0] }, {}, {}, {}, {}, {}, {}]]
      : []),
    [
      { text: String(i + 1), fontSize: 8, color: MUTED, alignment: "center" },
      { text: line.article ?? "", fontSize: 8, color: MUTED },
      { text: line.name, fontSize: 9, color: INK },
      { text: qtyText(line.quantity), fontSize: 9, color: INK, alignment: "right" },
      { text: line.unit, fontSize: 9, color: MUTED, alignment: "center" },
      { text: sumText(line.price), fontSize: 9, color: INK, alignment: "right" },
      { text: sumText(line.amount), fontSize: 9, bold: true, color: INK, alignment: "right" },
    ],
  ]);
  const rows = 1 + body.length;

  const totals: Node[][] =
    vat > 0
      ? [
          [{ text: "Сумма без НДС", fontSize: 9, color: MUTED }, { text: sumText(q.subtotal), fontSize: 9.5, color: INK }],
          [{ text: `НДС ${vatText}`, fontSize: 9, color: MUTED }, { text: sumText(q.vatAmount), fontSize: 9.5, color: INK }],
          [{ text: "Итого с НДС", fontSize: 9.5, bold: true, color: "#ffffff" }, { text: `${sumText(q.total)} сум`, fontSize: 12, bold: true, color: "#ffffff" }],
        ]
      : [[{ text: "Итого без НДС", fontSize: 9.5, bold: true, color: "#ffffff" }, { text: `${sumText(q.total)} сум`, fontSize: 12, bold: true, color: "#ffffff" }]];
  const last = totals.length - 1;

  const conditions = [
    ["Условия оплаты", q.paymentTerms],
    ["Срок поставки", q.deliveryTime],
    ["Условия поставки", q.deliveryTerms],
    ["Гарантия", q.warranty],
    ["Цены действительны до", shortDate(q.validUntil)],
    ["Примечание", q.remark],
  ].filter(([, value]) => value && value.trim()) as [string, string][];

  const contacts = join([s.phone, s.email, s.website], "   ·   ");
  const signContacts = join([s.phone, s.email], "  ·  ");

  return {
    pageSize: "A4",
    pageMargins: [40, 84, 40, 56],
    info: { title: `КП ${q.number} — ${q.buyerName}`, author: supplierName, subject: "Коммерческое предложение" },
    defaultStyle: { font: "Roboto", fontSize: 9, color: INK, lineHeight: 1.18 },
    header: () => ({
      margin: [40, 26, 40, 0],
      stack: [
        {
          columns: [
            s.logo ? { image: s.logo, width: 112 } : { text: supplierName, fontSize: 14, bold: true, color: accent, width: "auto" },
            { width: "*", text: join([contacts, s.officeAddress], "\n"), alignment: "right", fontSize: 7.5, color: MUTED, lineHeight: 1.4, margin: [0, 3, 0, 0] },
          ],
        },
        { canvas: [{ type: "line", x1: 0, y1: 0, x2: WIDTH, y2: 0, lineWidth: 1.2, lineColor: accent }], margin: [0, 8, 0, 0] },
      ],
    }),
    footer: (page: number, pages: number) => ({
      margin: [40, 8, 40, 0],
      stack: [
        { canvas: [{ type: "line", x1: 0, y1: 0, x2: WIDTH, y2: 0, lineWidth: 0.5, lineColor: RULE }] },
        {
          margin: [0, 6, 0, 0],
          columns: [
            {
              width: "*",
              stack: [
                { text: join([supplierName, s.inn ? `ИНН ${s.inn}` : null, footerBank], "  ·  "), fontSize: 6.6, color: MUTED, lineHeight: 1.2 },
                {
                  text: join([s.legalAddress ? `Юр. адрес: ${s.legalAddress}` : null, s.officeAddress ? `Офис: ${s.officeAddress}` : null], "  ·  "),
                  fontSize: 6.6,
                  color: MUTED,
                  lineHeight: 1.2,
                  margin: [0, 1.5, 0, 0],
                },
              ],
            },
            { width: 40, text: `${page} / ${pages}`, fontSize: 8, bold: true, color: accent, alignment: "right" },
          ],
        },
      ],
    }),
    content: [
      {
        columns: [
          {
            width: "*",
            stack: [
              caps("Коммерческое предложение", 8, accent, 1.6),
              { text: `№ ${q.number}  от ${longDate(q.date)}`, fontSize: 19, bold: true, color: INK, margin: [0, 3, 0, 0] },
            ],
          },
          {
            width: "auto",
            stack: [
              caps("Действительно до", 7, MUTED, 1.2, { alignment: "right", margin: [0, 2, -1.2, 0] }),
              { text: shortDate(q.validUntil), fontSize: 13, bold: true, color: accent, alignment: "right", margin: [0, 2, 0, 0] },
            ],
          },
        ],
      },
      {
        margin: [0, 14, 0, 0],
        table: {
          widths: ["*", "*"],
          body: [
            [
              party("Поставщик", accent, supplierName, [s.inn ? `ИНН ${s.inn}` : "", s.legalAddress ?? "", bank].filter(Boolean)),
              party("Покупатель", accent, q.buyerName, [q.buyerCity ?? "", q.equipmentText ? `Оборудование: ${q.equipmentText}` : ""].filter(Boolean)),
            ],
          ],
        },
        layout: {
          fillColor: () => BOX,
          hLineWidth: () => 0,
          vLineWidth: (i: number) => (i === 1 ? 6 : 0),
          vLineColor: () => "#ffffff",
          paddingLeft: () => 12,
          paddingRight: () => 12,
          paddingTop: () => 10,
          paddingBottom: () => 11.5,
        },
      },
      { text: "Спецификация цен", fontSize: 12, bold: true, color: accent, margin: [0, 14, 0, 6] },
      {
        table: { headerRows: 1, dontBreakRows: true, widths: [20, 62, "*", 34, 28, 70, 76], body: [head, ...body] },
        layout: {
          hLineWidth: (i: number) => (i === 0 || i === 1 ? 0 : i === rows ? 1 : 0.5),
          hLineColor: (i: number) => (i === rows ? accent : RULE),
          vLineWidth: () => 0,
          paddingLeft: () => 5,
          paddingRight: (i: number) => (i === 0 || i === 6 ? 6 : 5),
          paddingTop: () => 4.5,
          paddingBottom: () => 4.5,
        },
      },
      {
        margin: [0, 6, 0, 0],
        unbreakable: true,
        columns: [
          { width: "*", text: "" },
          {
            width: 260,
            table: { widths: ["*", "auto"], body: totals.map((row) => row.map((cell) => ({ ...(cell as object), alignment: "right" }))) },
            layout: {
              fillColor: (i: number) => (i === last ? accent : null),
              hLineWidth: () => 0,
              vLineWidth: () => 0,
              paddingLeft: () => 8,
              paddingRight: () => 8,
              paddingTop: (i: number) => (i === last ? 7 : 3),
              paddingBottom: (i: number) => (i === last ? 7 : 3),
            },
          },
        ],
      },
      {
        margin: [0, 8, 0, 0],
        fontSize: 8.5,
        lineHeight: 1.2,
        color: INK,
        text: [{ text: "Всего к оплате: ", bold: true }, `${sumInWords(q.total)}${vat > 0 ? `, включая НДС ${vatText}.` : ", без НДС."}`],
      },
      { text: "Условия", fontSize: 12, bold: true, color: accent, margin: [0, 19, 0, 4] },
      {
        table: {
          widths: [136, "*"],
          body: conditions.map(([label, value]) => [{ text: label, fontSize: 8.5, color: MUTED }, { text: value, fontSize: 9, color: INK }]),
        },
        layout: {
          hLineWidth: (i: number) => (i === 0 || i === conditions.length ? 0 : 0.5),
          hLineColor: () => RULE,
          vLineWidth: () => 0,
          paddingLeft: () => 0,
          paddingRight: () => 0,
          paddingTop: () => 4,
          paddingBottom: () => 4,
        },
      },
      {
        margin: [0, 16, 0, 0],
        unbreakable: true,
        stack: [
          { text: "С уважением,", fontSize: 8.5, color: MUTED },
          ...(s.signerName ? [{ text: s.signerName, fontSize: 11, bold: true, color: INK, margin: [0, 2, 0, 0] }] : []),
          { text: join([join([s.signerTitle, supplierName], ", "), signContacts], "\n"), fontSize: 8.5, color: MUTED, margin: [0, 1, 0, 0] },
        ],
      },
    ],
  };
}

/** Имя файла: «КП_15-12-2_Покупатель.pdf» (без знаков, недопустимых в именах файлов). */
export function quoteFileName(q: Pick<Quote, "number" | "buyerName">): string {
  const clean = (text: string) => text.replace(/[\\/:*?"<>|«»]+/g, "-").replace(/\s+/g, "_").replace(/-+/g, "-").replace(/^[-_]+|[-_]+$/g, "");
  return `КП_${clean(q.number)}_${clean(q.buyerName)}.pdf`;
}
