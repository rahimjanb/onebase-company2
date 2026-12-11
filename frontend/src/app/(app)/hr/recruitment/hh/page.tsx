import { redirect } from "next/navigation";
import { hhIntegrationPath } from "@/lib/integrations";

/** Настройки HH.uz переехали в «Настройки → Интеграции → HR → HH.uz»; старые ссылки и закладки ведут туда. */
export default function Page() {
  redirect(hhIntegrationPath);
}
