"use client";

import { Download, FileSpreadsheet, Printer } from "lucide-react";
import { useEffect, useRef, useState } from "react";
import { useT } from "@/i18n/client";
import type { OrgTree } from "@/lib/hr-org";
import { printElement } from "@/lib/print";

/** «Экспорт»: Excel — дерево с отступами и итогами (сервер), PDF — дерево как на экране (печать выбранного блока, альбомный лист). */
export function OrgExport({ tree }: { tree: OrgTree }) {
  const t = useT();
  const [open, setOpen] = useState(false);
  const box = useRef<HTMLDivElement>(null);
  useEffect(() => {
    if (!open) return;
    const close = (e: MouseEvent | KeyboardEvent) => {
      if (e instanceof KeyboardEvent ? e.key === "Escape" : !box.current?.contains(e.target as Node)) setOpen(false);
    };
    document.addEventListener("mousedown", close);
    document.addEventListener("keydown", close);
    return () => {
      document.removeEventListener("mousedown", close);
      document.removeEventListener("keydown", close);
    };
  }, [open]);

  const item = "flex w-full items-center gap-2.5 rounded-lg px-3 py-2 text-left text-[13.5px] text-ink hover:bg-muted";
  const file = encodeURIComponent(t("Оргструктура"));
  return (
    <div ref={box} className="relative">
      <button
        type="button"
        aria-haspopup="menu"
        aria-expanded={open}
        disabled={tree.root.length === 0}
        onClick={() => setOpen((v) => !v)}
        className="flex h-10 items-center gap-1.5 rounded-[10px] border border-line bg-surface px-3.5 text-[13.5px] font-medium text-ink hover:bg-muted disabled:opacity-50"
      >
        <Download aria-hidden className="size-4" strokeWidth={1.8} />
        {t("Экспорт")}
      </button>
      {open && (
        <div role="menu" className="absolute right-0 top-11 z-30 w-[260px] rounded-xl border border-line bg-surface-solid p-1.5 shadow-xl">
          <a role="menuitem" href={`/bff/api/hr/org/xlsx/${file}.xlsx`} onClick={() => setOpen(false)} className={item}>
            <FileSpreadsheet aria-hidden className="size-4 text-ok" strokeWidth={1.8} />
            <span>
              <span className="block font-medium">Excel</span>
              <span className="block text-[12px] text-ink-3">{t("дерево с отступами и итогами")}</span>
            </span>
          </a>
          <button
            role="menuitem"
            type="button"
            onClick={() => {
              setOpen(false);
              window.setTimeout(() => printElement(document.querySelector<HTMLElement>("[data-org-print]"), true), 50);
            }}
            className={item}
          >
            <Printer aria-hidden className="size-4 text-bad" strokeWidth={1.8} />
            <span>
              <span className="block font-medium">PDF</span>
              <span className="block text-[12px] text-ink-3">{t("как на экране — через печать")}</span>
            </span>
          </button>
        </div>
      )}
    </div>
  );
}
