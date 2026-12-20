"use client";

import Link from "next/link";
import { useT } from "@/i18n/client";
import { card } from "./CrmKit";

/** Плитка показателя (подпись, значение, пояснение; со ссылкой — кликабельна) — общая для страниц CRM, финансов, сервиса и склада. */
export function Kpi({ label, value, note, href, tone }: { label: string; value: string; note?: string; href?: string; tone?: "bad" }) {
  const t = useT();
  const body = (
    <>
      <div className="text-xs font-medium text-ink-3">{t(label)}</div>
      <div className={`mt-1 text-lg font-semibold tabular-nums ${tone === "bad" ? "text-bad" : "text-ink"}`}>{value}</div>
      {note && <div className="mt-0.5 text-xs text-ink-3">{note}</div>}
    </>
  );
  const box = `${card} block p-4`;
  return href ? (
    <Link href={href} className={`${box} hover:border-line-strong`}>
      {body}
    </Link>
  ) : (
    <div className={box}>{body}</div>
  );
}
