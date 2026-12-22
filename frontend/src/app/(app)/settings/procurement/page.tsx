import { SetupNav } from "@/components/procurement-setup/kit";
import { requireSetup, SetupHeader } from "@/components/procurement-setup/setup-page";
import { TypesSettings } from "@/components/procurement-setup/TypesSettings";
import { PageBody } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import type { ProcurementTypeRow, ServiceType, TermRow } from "@/lib/procurement-setup";
import { apiGet } from "@/lib/server-api";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Закупки · Настройки · OneBase") };
}

/** «Настройки → Закупки → Типы и процессы»: типы закупок, их правила и процессы. */
export default async function ProcurementSetupPage() {
  const path = "/settings/procurement";
  const catalog = await requireSetup(path);
  const [types, terms, service] = await Promise.all([
    apiGet<ProcurementTypeRow[]>("/api/procurement/setup/types?archived=true", path),
    apiGet<TermRow[]>("/api/procurement/setup/terms?archived=true", path),
    apiGet<ServiceType>("/api/procurement/setup/service-type", path),
  ]);
  return (
    <>
      <SetupHeader title="Типы и процессы" subtitle="Типы закупок, процессы, согласование, условия оплаты, документы и календарь" />
      <PageBody>
        <SetupNav />
        <TypesSettings types={types} terms={terms} catalog={catalog} service={service} />
      </PageBody>
    </>
  );
}
