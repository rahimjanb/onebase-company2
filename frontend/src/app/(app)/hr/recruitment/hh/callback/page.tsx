import { HhCallback } from "@/components/integrations/HhSettings";
import { PageBody, PageHeader } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import { hhIntegrationPath } from "@/lib/integrations";

/**
 * Возврат с hh.ru после входа работодателя. Адрес прежний — это redirect_uri, уже указанный в приложениях на dev.hh.ru; сами настройки — в
 * «Настройки → Интеграции → HR → HH.uz». Без рамки «Подбора»: подключать может и администратор интеграций без прав подбора.
 */
export default async function HhCallbackPage() {
  const t = await getT();
  return (
    <>
      <PageHeader
        title="HH.uz"
        breadcrumbs={[
          { label: "OneBase", href: "/" },
          { label: t("Настройки"), href: "/settings" },
          { label: t("Интеграции"), href: "/settings/integrations" },
          { label: "HH.uz", href: hhIntegrationPath },
        ]}
      />
      <PageBody>
        <HhCallback />
      </PageBody>
    </>
  );
}
