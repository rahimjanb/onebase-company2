import Link from "next/link";
import { ArrowRight, UserRound } from "lucide-react";
import { SetupNav } from "@/components/procurement-setup/kit";
import { requireSetup, SetupHeader } from "@/components/procurement-setup/setup-page";
import { AssignmentProblemsSection } from "@/components/requests/process/AssignmentProblemsSection";
import { PageBody } from "@/components/shell/PageHeader";
import { getT } from "@/i18n/server";
import type { SupplySettings } from "@/lib/departments";
import type { AssignmentProblems } from "@/lib/procurement-process";
import { apiTry } from "@/lib/server-api";

export async function generateMetadata() {
  const t = await getT();
  return { title: t("Ответственные · Закупки · Настройки · OneBase") };
}

/** Кто сейчас на месте и кто заменяет, пока не выбран — как решает сервер (ProcurementProcessSubject.SlotAsync). */
const slotFallback: Record<string, string> = {
  director: "Пока не выбран — все сотрудники с ролью «Директор».",
  finance: "Пока не выбран — сотрудники с ролью «Финансы».",
  supply_head: "Пока не выбран — руководители отдела «Снабжение».",
};

/**
 * «Настройки → Закупки → Ответственные»: места из настроек снабжения, на которые ссылаются этапы процессов (директор, финансист,
 * руководитель снабжения), и — тем, кто назначает ответственных, — этапы без исполнителя и работа отключённых сотрудников с передачей.
 */
export default async function ResponsiblePage() {
  const path = "/settings/procurement/responsible";
  const catalog = await requireSetup(path);
  const [supply, problems] = await Promise.all([
    apiTry<SupplySettings>("/api/procurement/settings"),
    apiTry<AssignmentProblems>("/api/procurement/process/assignment-problems"),
  ]);
  const t = await getT();
  const chosen: Record<string, string | null | undefined> = {
    director: supply?.directorApproverName,
    finance: supply?.financeApproverName,
    supply_head: supply?.supplyApproverName,
  };
  return (
    <>
      <SetupHeader title="Ответственные" subtitle="Места в процессах и работа, которую нужно назначить" />
      <PageBody>
        <SetupNav />
        <section aria-labelledby="slots">
          <h2 id="slots" className="text-base font-semibold text-ink">
            {t("Места в процессах")}
          </h2>
          <p className="mt-1 text-sm text-ink-2">
            {t("Этап может назначаться не на конкретного сотрудника, а на место — тогда при смене человека схемы менять не нужно.")}
          </p>
          <div className="mt-3 grid gap-3 md:grid-cols-3">
            {catalog.workflow.slots.map((s) => (
              <div key={s.code} className="rounded-2xl border border-line bg-surface p-4">
                <p className="flex items-center gap-2 font-semibold text-ink">
                  <UserRound className="size-4 text-accent-strong" aria-hidden />
                  {t(s.title)}
                </p>
                {supply ? (
                  chosen[s.code] ? (
                    <p className="mt-1 text-sm text-ink">{chosen[s.code]}</p>
                  ) : (
                    <p className="mt-1 text-sm text-ink-2">{t(slotFallback[s.code] ?? s.description ?? "")}</p>
                  )
                ) : (
                  <p className="mt-1 text-sm text-ink-2">{t(s.description ?? "")}</p>
                )}
              </div>
            ))}
          </div>
          <Link href="/settings/departments/supply" className="mt-3 inline-flex items-center gap-1.5 text-sm font-medium text-accent hover:text-accent-strong">
            {t("Выбрать сотрудников — «Настройки → Отделы → Снабжение»")}
            <ArrowRight className="size-4" aria-hidden />
          </Link>
        </section>

        {problems ? (
          <AssignmentProblemsSection problems={problems} empty="Всё назначено: этапов без исполнителя и работы отключённых сотрудников нет." />
        ) : (
          <p className="mt-8 rounded-lg border border-line bg-muted px-3 py-2 text-sm text-ink-2">
            {t("Этапы без исполнителя и работу отключённых сотрудников видит тот, у кого есть право «Назначать ответственных» в закупках.")}
          </p>
        )}
      </PageBody>
    </>
  );
}
