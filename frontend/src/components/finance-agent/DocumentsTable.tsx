"use client";

import { useState } from "react";
import { Download, Loader2, MessageSquare, Search, Users } from "lucide-react";
import { button, field } from "@/components/ai/form";
import { useT } from "@/i18n/client";
import {
  documentFileUrl,
  documentStatusLabel,
  fileKinds,
  fileSize,
  tashkentTime,
  type DocumentStatus,
  type FinAgentDocument,
  type FinAgentDocumentPage,
} from "@/lib/finance-agent";
import { financeAgentApi } from "@/lib/finance-agent-api";

const statusTone: Record<DocumentStatus, string> = {
  received: "bg-accent/10 text-accent",
  needs_legal_entity: "bg-warn-soft text-warn",
  processing: "bg-muted text-ink-2",
  processed: "bg-ok-soft text-ok",
  failed: "bg-bad-soft text-bad",
};

const pageSize = 50;

/** Документы из Telegram: номер, файл, юрлицо, откуда, кто прислал, статус; оригинал — скачиванием через API. */
export function DocumentsTable({ initial, entities, compact = false }: { initial: FinAgentDocumentPage; entities: { id: string; name: string }[]; compact?: boolean }) {
  const t = useT();
  const [page, setPage] = useState(initial);
  const [entity, setEntity] = useState("");
  const [status, setStatus] = useState("");
  const [search, setSearch] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  async function load(next: { entity?: string; status?: string; search?: string; more?: boolean }) {
    const e = next.entity ?? entity;
    const s = next.status ?? status;
    const q = next.search ?? search;
    setBusy(true);
    setError(null);
    try {
      const result = await financeAgentApi.documents({ legalEntityId: e || undefined, status: s || undefined, search: q.trim() || undefined, skip: next.more ? page.items.length : 0, take: pageSize });
      setPage(next.more ? { items: [...page.items, ...result.items], total: result.total } : result);
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setBusy(false);
    }
  }

  return (
    <section className="rounded-xl border border-line bg-surface">
      {!compact && (
        <form
          className="flex flex-wrap items-center gap-2 border-b border-line p-3"
          onSubmit={(e) => {
            e.preventDefault();
            void load({});
          }}
        >
          <div className="relative w-full sm:w-auto sm:min-w-[220px] sm:flex-1">
            <Search className="pointer-events-none absolute left-3 top-1/2 size-4 -translate-y-1/2 text-ink-3" />
            <input className={`${field} pl-9`} value={search} onChange={(e) => setSearch(e.target.value)} placeholder={t("Номер, имя файла или подпись")} />
          </div>
          {/* Ширина — на обёртке: у общего класса поля w-full. */}
          <div className="w-full sm:w-56">
            <select className={field} value={entity} onChange={(e) => { setEntity(e.target.value); void load({ entity: e.target.value }); }}>
              <option value="">{t("Все юрлица")}</option>
              {entities.map((e) => (
                <option key={e.id} value={e.id}>{e.name}</option>
              ))}
            </select>
          </div>
          <div className="w-full sm:w-52">
            <select className={field} value={status} onChange={(e) => { setStatus(e.target.value); void load({ status: e.target.value }); }}>
              <option value="">{t("Все статусы")}</option>
              {(Object.keys(documentStatusLabel) as DocumentStatus[]).map((s) => (
                <option key={s} value={s}>{t(documentStatusLabel[s])}</option>
              ))}
            </select>
          </div>
          {busy && <Loader2 className="size-4 animate-spin text-ink-3" />}
        </form>
      )}
      {error && <p className="px-4 pt-3 text-sm text-bad">{error}</p>}
      {page.items.length === 0 ? (
        <p className="p-6 text-center text-sm text-ink-3">{t("Документов пока нет.")}</p>
      ) : (
        <>
        {/* Телефон — карточки, без прокрутки вбок. */}
        <ul className="divide-y divide-line md:hidden">
          {page.items.map((d) => (
            <Card key={d.id} doc={d} />
          ))}
        </ul>
        <div className="hidden overflow-x-auto md:block">
          <table className="w-full min-w-[760px] text-sm">
            <thead>
              <tr className="border-b border-line text-left text-xs text-ink-3">
                <th className="px-4 py-2 font-medium">№</th>
                <th className="px-2 py-2 font-medium">{t("Файл")}</th>
                <th className="px-2 py-2 font-medium">{t("Юрлицо")}</th>
                <th className="px-2 py-2 font-medium">{t("Откуда")}</th>
                <th className="px-2 py-2 font-medium">{t("Прислал")}</th>
                <th className="px-2 py-2 font-medium">{t("Статус")}</th>
                <th className="px-2 py-2 font-medium">{t("Когда")}</th>
                <th className="px-4 py-2" />
              </tr>
            </thead>
            <tbody>
              {page.items.map((d) => (
                <Row key={d.id} doc={d} />
              ))}
            </tbody>
          </table>
        </div>
        </>
      )}
      {!compact && page.items.length < page.total && (
        <div className="border-t border-line p-3 text-center">
          <button type="button" className={button} onClick={() => load({ more: true })} disabled={busy}>
            {t("Показать ещё ({n})", { n: page.total - page.items.length })}
          </button>
        </div>
      )}
    </section>
  );
}

function StatusBadge({ doc }: { doc: FinAgentDocument }) {
  const t = useT();
  return <span className={`inline-flex rounded-md px-2 py-0.5 text-xs font-medium ${statusTone[doc.status]}`}>{t(documentStatusLabel[doc.status])}</span>;
}

function Source({ doc }: { doc: FinAgentDocument }) {
  const t = useT();
  return (
    <span className="inline-flex min-w-0 items-center gap-1">
      {doc.fromPrivateChat ? <MessageSquare className="size-3.5 shrink-0" /> : <Users className="size-3.5 shrink-0" />}
      <span className="truncate">{doc.fromPrivateChat ? t("Личка") : (doc.groupTitle ?? t("Группа"))}</span>
    </span>
  );
}

function Card({ doc }: { doc: FinAgentDocument }) {
  const t = useT();
  const kind = fileKinds.find((k) => k.key === doc.kind)?.label ?? doc.kind;
  return (
    <li className="flex gap-3 px-4 py-3 text-sm">
      <div className="min-w-0 flex-1">
        <div className="flex items-baseline gap-2">
          <span className="font-mono text-xs text-ink-3">№{doc.number}</span>
          <span className="truncate font-medium" title={doc.fileName}>{doc.fileName}</span>
        </div>
        <div className="mt-0.5 text-xs text-ink-3">
          {t(kind)} · {fileSize(doc.sizeBytes)} · {tashkentTime(doc.createdAt)}
        </div>
        {doc.caption && <div className="mt-1 line-clamp-2 text-xs text-ink-2">{doc.caption}</div>}
        <div className="mt-1.5 flex flex-wrap items-center gap-x-3 gap-y-1 text-xs text-ink-2">
          <StatusBadge doc={doc} />
          <span>{doc.legalEntityName ?? t("юрлицо не выбрано")}</span>
          <Source doc={doc} />
          {doc.senderName && <span>{doc.senderName}</span>}
        </div>
        {doc.statusText && <div className="mt-1 text-xs text-ink-3">{doc.statusText}</div>}
      </div>
      <a href={documentFileUrl(doc.id)} className="self-start rounded-md p-2 text-ink-3 hover:bg-muted hover:text-ink" title={t("Скачать оригинал")} download>
        <Download className="size-4" />
      </a>
    </li>
  );
}

function Row({ doc }: { doc: FinAgentDocument }) {
  const t = useT();
  const kind = fileKinds.find((k) => k.key === doc.kind)?.label ?? doc.kind;
  return (
    <tr className="border-b border-line last:border-0 align-top">
      <td className="px-4 py-2.5 font-mono text-xs text-ink-2">{doc.number}</td>
      <td className="max-w-[280px] px-2 py-2.5">
        <div className="truncate font-medium" title={doc.fileName}>{doc.fileName}</div>
        <div className="text-xs text-ink-3">
          {t(kind)} · {fileSize(doc.sizeBytes)}
        </div>
        {doc.caption && <div className="mt-0.5 line-clamp-2 text-xs text-ink-2">{doc.caption}</div>}
      </td>
      <td className="px-2 py-2.5">{doc.legalEntityName ?? <span className="text-ink-3">—</span>}</td>
      <td className="max-w-[200px] px-2 py-2.5 text-ink-2">
        <Source doc={doc} />
      </td>
      <td className="px-2 py-2.5 text-ink-2">{doc.senderName ?? "—"}</td>
      <td className="px-2 py-2.5">
        <StatusBadge doc={doc} />
        {doc.statusText && <div className="mt-0.5 text-xs text-ink-3">{doc.statusText}</div>}
      </td>
      <td className="whitespace-nowrap px-2 py-2.5 text-xs text-ink-3">{tashkentTime(doc.createdAt)}</td>
      <td className="px-4 py-2.5 text-right">
        <a href={documentFileUrl(doc.id)} className="inline-flex rounded-md p-1.5 text-ink-3 hover:bg-muted hover:text-ink" title={t("Скачать оригинал")} download>
          <Download className="size-4" />
        </a>
      </td>
    </tr>
  );
}
