import { SupplierTermsSettings } from "@/components/procurement-setup/PartyTermsSettings";
import type { TermRow } from "@/lib/procurement-setup";
import { SetupNav } from "@/components/procurement-setup/kit";
import { requireSetup, SetupHeader } from "@/components/procurement-setup/setup-page";
import { PageBody } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import { apiGet } from "@/lib/server-api";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Поставщики · Закупки · Настройки · OneBase") };
}

/** «Настройки → Закупки → Поставщики»: условия поставщиков — оплата, валюта, доставка, менеджер. */
export default async function SupplierTermsPage() {
  const path = "/settings/procurement/suppliers";
  const catalog = await requireSetup(path);
  const terms = await apiGet<TermRow[]>("/api/procurement/setup/terms?archived=true", path);
  return (
    <>
      <SetupHeader title="Поставщики" subtitle="Условия оплаты, доставки и договорённости с поставщиками" />
      <PageBody>
        <SetupNav />
        <SupplierTermsSettings terms={terms} catalog={catalog} />
      </PageBody>
    </>
  );
}
