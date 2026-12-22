import { notFound } from "next/navigation";
import { RequestDetailView } from "@/components/requests/RequestDetailView";
import { requireRequests } from "@/components/requests/RequestListPage";
import { getT } from "@/i18n/server";
import type { RequestDetail, RequestNav } from "@/lib/procurement";
import type { RequestPayments } from "@/lib/procurement-payments";
import type { RequestProcess } from "@/lib/procurement-process";
import { apiGet, apiGetOrNull, apiTry } from "@/lib/server-api";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Заявка · OneBase") };
}

/** Карточка заявки на закупку: доступ решает API (чужую заявку не показывает — «Нет доступа»). */
export default async function RequestPage({ params, searchParams }: { params: Promise<{ id: string }>; searchParams: Promise<{ files?: string; start?: string }> }) {
  const me = await requireRequests();
  const { id } = await params;
  const [detail, nav] = await Promise.all([apiGetOrNull<RequestDetail>(`/api/procurement/requests/${id}`, `/requests/${id}`), apiGet<RequestNav>("/api/procurement/nav", `/requests/${id}`)]);
  if (!detail) notFound();
  // Заявка по типу закупки идёт по процессу: ход процесса, этапы и действия — отдельным запросом.
  // Платежи — снабжению и финансам (кому не положено, блока нет).
  const [process, payments] = detail.typed
    ? await Promise.all([
        apiGetOrNull<RequestProcess>(`/api/procurement/process/requests/${id}`, `/requests/${id}`),
        apiTry<RequestPayments>(`/api/procurement/process/requests/${id}/payments`),
      ])
    : [null, null];
  const mine = detail.can.edit || detail.can.submit || detail.can.cancel || (process?.canStart ?? false);
  return (
    <RequestDetailView
      detail={detail}
      process={process}
      payments={payments}
      meId={me?.id ?? null}
      filesFailed={(await searchParams).files === "failed"}
      startFailed={(await searchParams).start === "failed" && (process?.canStart ?? false)}
      backHref={mine || !nav.readsAll ? "/requests/my" : "/requests/all"}
    />
  );
}
