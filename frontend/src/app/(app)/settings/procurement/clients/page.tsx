import { ClientTermsSettings } from "@/components/procurement-setup/PartyTermsSettings";
import type { ClientTermsView, TermRow } from "@/lib/procurement-setup";
import { SetupNav } from "@/components/procurement-setup/kit";
import { requireSetup, SetupHeader } from "@/components/procurement-setup/setup-page";
import { PageBody } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import { apiGet } from "@/lib/server-api";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Клиенты · Закупки · Настройки · OneBase") };
}

/** «Настройки → Закупки → Клиенты»: свои условия клиентов в закупках. */
export default async function ClientTermsPage() {
  const path = "/settings/procurement/clients";
  const catalog = await requireSetup(path);
  const [rows, terms] = await Promise.all([
    apiGet<ClientTermsView[]>("/api/procurement/setup/clients", path),
    apiGet<TermRow[]>("/api/procurement/setup/terms?archived=true", path),
  ]);
  return (
    <>
      <SetupHeader title="Клиенты" subtitle="Предоплата, предел долга и условия оплаты клиентов в закупках" />
      <PageBody>
        <SetupNav />
        <ClientTermsSettings rows={rows} terms={terms} catalog={catalog} />
      </PageBody>
    </>
  );
}
