import { requireService, serviceCrumbs } from "@/components/service/guard";
import { CashDeskView } from "@/components/service/ServicePayments";
import { PageBody, PageHeader } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import type { ServiceCashDesk } from "@/lib/service";
import { apiGet } from "@/lib/server-api";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Касса · Сервис · OneBase") };
}

/** «Сервис → Касса» (право service.cash): наличные у инженеров — принять с ПКО; деньги к возврату по отменённым заявкам. */
export default async function ServiceCashPage() {
  const options = await requireService("/service/cash");
  const t = await getT();
  const header = <PageHeader title={t("Касса сервиса")} subtitle={t("Наличные у инженеров и возвраты клиентам")} breadcrumbs={serviceCrumbs(t, { label: t("Касса") })} />;
  if (!options.cash) {
    return (
      <>
        {header}
        <PageBody>
          <p className="py-10 text-center text-sm text-ink-3">{t("Касса сервиса — для бухгалтера: нужно право «Сервис: касса (оплаты по заявкам, возвраты)».")}</p>
        </PageBody>
      </>
    );
  }
  const data = await apiGet<ServiceCashDesk>("/api/service/cash", "/service/cash");
  return (
    <>
      {header}
      <PageBody>
        <CashDeskView data={data} />
      </PageBody>
    </>
  );
}
