import { DictionariesView, type DictionaryTab } from "@/components/finance-agent/cash-flow/DictionariesView";
import { financeAgentCrumbs, requireFinanceAgent } from "@/components/finance-agent/guard";
import { PageBody, PageHeader } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import type { AccountView, CashFlowOptions, ItemView, PageParams, RuleView } from "@/lib/cash-flow";
import { apiGet } from "@/lib/server-api";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Справочники · AI-финансист · OneBase") };
}

const tabs: DictionaryTab[] = ["items", "rules", "accounts", "settings"];

/** Справочники ДДС: статьи, правила разнесения, счета и кассы, пороги уверенности. */
export default async function CashFlowDictionariesPage({ searchParams }: { searchParams: Promise<PageParams> }) {
  await requireFinanceAgent();
  const path = "/finance-agent/dictionaries";
  const requested = (await searchParams).tab;
  const tab = tabs.find((x) => x === requested) ?? "items";
  const base = "/api/finance-agent/cash-flow";
  const [options, items, rules, accounts] = await Promise.all([
    apiGet<CashFlowOptions>(`${base}/options`, path),
    apiGet<ItemView[]>(`${base}/items`, path),
    apiGet<RuleView[]>(`${base}/rules`, path),
    apiGet<AccountView[]>(`${base}/accounts`, path),
  ]);
  const t = await getT();
  return (
    <>
      <PageHeader title={t("Справочники")} subtitle={t("Статьи ДДС, правила разнесения, счета и кассы")}
        breadcrumbs={financeAgentCrumbs(t, { label: t("Справочники") })} />
      <PageBody>
        <DictionariesView options={options} items={items} rules={rules} accounts={accounts} tab={tab} />
      </PageBody>
    </>
  );
}
