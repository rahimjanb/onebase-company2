import { TermsSettings } from "@/components/procurement-setup/TermsSettings";
import type { TermRow } from "@/lib/procurement-setup";
import { SetupNav } from "@/components/procurement-setup/kit";
import { requireSetup, SetupHeader } from "@/components/procurement-setup/setup-page";
import { PageBody } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import { apiGet } from "@/lib/server-api";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Условия оплаты · Закупки · Настройки · OneBase") };
}

/** «Настройки → Закупки → Условия оплаты»: шаблоны графика платежей поставщику и клиента. */
export default async function PaymentTermsPage() {
  const path = "/settings/procurement/terms";
  const catalog = await requireSetup(path);
  const terms = await apiGet<TermRow[]>("/api/procurement/setup/terms?archived=true", path);
  return (
    <>
      <SetupHeader title="Условия оплаты" subtitle="Шаблоны графика платежей поставщикам и клиентов" />
      <PageBody>
        <SetupNav />
        <TermsSettings terms={terms} catalog={catalog} />
      </PageBody>
    </>
  );
}
