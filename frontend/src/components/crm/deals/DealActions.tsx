"use client";

import Link from "next/link";
import { useRouter } from "next/navigation";
import { useEffect, useState } from "react";
import { ArrowRight, Check, ChevronLeft, ChevronRight, ExternalLink, Loader2, Shuffle, UserRound } from "lucide-react";
import { Sheet } from "@/components/Sheet";
import { ErrorNote } from "@/components/tasks/TaskBadges";
import { useT } from "@/i18n/client";
import { bff } from "@/lib/bff";
import { dealHref, stageLabels, type DealCard, type DealRow, type DealStage, type FormData } from "@/lib/crm";
import { dealInput } from "@/lib/crm-deals";
import { json, ManagerSelect } from "../CrmKit";
import styles from "./deals.module.css";
import { focusRing, primaryButton, secondaryButton, stageColor } from "./ui";

type Mode = "menu" | "stage" | "manager";

const row = `flex min-h-12 w-full items-center gap-3 rounded-xl px-3 text-left text-[15px] text-ink hover:bg-muted ${focusRing}`;

/**
 * Меню сделки «⋮» (на доске и в мобильном списке): открыть, сменить этап (список этапов — замена перетаскиванию с клавиатуры и на телефоне),
 * назначить менеджера. На телефоне — нижняя шторка, на большом экране — диалог.
 */
export function DealActionsSheet({
  deal,
  form,
  onClose,
  onMove,
}: {
  deal: DealRow | null;
  form: FormData;
  onClose: () => void;
  onMove: (deal: DealRow, stage: DealStage) => void;
}) {
  const t = useT();
  const [mode, setMode] = useState<Mode>("menu");
  useEffect(() => {
    if (deal) setMode("menu");
  }, [deal]);
  if (!deal) return null;
  const title = mode === "stage" ? t("Сменить этап") : mode === "manager" ? t("Назначить менеджера") : deal.title;
  return (
    <Sheet open onClose={onClose} title={title} subtitle={mode === "menu" ? deal.client.name : deal.title}>
      {/* Шторка рисуется в корне приложения (портал): токены страницы (цвета этапов) — на её содержимом. */}
      <div className={styles.deals}>
        {mode !== "menu" && (
          <button type="button" onClick={() => setMode("menu")} className={`mb-2 inline-flex h-9 items-center gap-1 rounded-lg px-2 text-sm text-ink-2 hover:bg-muted ${focusRing}`}>
            <ChevronLeft className="size-4" aria-hidden /> {t("Назад")}
          </button>
        )}
        {mode === "menu" && (
          <ul className="-mx-1 space-y-0.5">
            <li>
              <Link href={dealHref(deal.id)} className={row} onClick={onClose}>
                <ExternalLink className="size-5 text-ink-3" aria-hidden />
                <span className="flex-1">{t("Открыть сделку")}</span>
              </Link>
            </li>
            <li>
              <button type="button" className={row} onClick={() => setMode("stage")}>
                <Shuffle className="size-5 text-ink-3" aria-hidden />
                <span className="flex-1">{t("Сменить этап")}</span>
                <span className="text-sm text-ink-3">{t(stageLabels[deal.stage])}</span>
                <ChevronRight className="size-4 text-ink-3" aria-hidden />
              </button>
            </li>
            <li>
              <button type="button" className={row} onClick={() => setMode("manager")}>
                <UserRound className="size-5 text-ink-3" aria-hidden />
                <span className="flex-1">{t("Назначить менеджера")}</span>
                <span className="max-w-[40%] truncate text-sm text-ink-3">{deal.manager?.name ?? t("Без менеджера")}</span>
                <ChevronRight className="size-4 text-ink-3" aria-hidden />
              </button>
            </li>
          </ul>
        )}
        {mode === "stage" && (
          <ul className="-mx-1 space-y-0.5" aria-label={t("Этапы")}>
            {form.stages.map((s) => {
              const current = s.stage === deal.stage;
              return (
                <li key={s.stage}>
                  <button
                    type="button"
                    aria-current={current ? "true" : undefined}
                    disabled={current}
                    onClick={() => {
                      onClose();
                      onMove(deal, s.stage);
                    }}
                    className={`${row} disabled:cursor-default ${current ? "bg-accent-soft" : ""}`}
                  >
                    <span className="size-2.5 shrink-0 rounded-full" style={{ background: stageColor(s.stage) }} aria-hidden />
                    <span className="flex-1">{t(stageLabels[s.stage])}</span>
                    <span className="text-sm tabular-nums text-ink-3">{s.probability}%</span>
                    {current ? <Check className="size-4 text-accent" aria-label={t("Текущий этап")} /> : <ArrowRight className="size-4 text-ink-3" aria-hidden />}
                  </button>
                </li>
              );
            })}
          </ul>
        )}
        {mode === "manager" && <ManagerForm deal={deal} form={form} onDone={onClose} />}
      </div>
    </Sheet>
  );
}

/** Смена менеджера: карточка сделки целиком — и PUT со всеми полями, чтобы не стереть остальное. Чужую сделку менеджер не переназначает. */
function ManagerForm({ deal, form, onDone }: { deal: DealRow; form: FormData; onDone: () => void }) {
  const t = useT();
  const router = useRouter();
  const [value, setValue] = useState<string | null>(deal.manager?.id ?? null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const locked = !form.manages && deal.manager !== null && deal.manager.id !== form.userId;
  const managers = form.manages ? form.managers : form.managers.filter((m) => m.id === form.userId || m.id === deal.manager?.id);
  const save = async (e: React.FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setError(null);
    try {
      const card = await bff<DealCard>(`crm/deals/${deal.id}`);
      await bff(`crm/deals/${deal.id}`, json("PUT", dealInput(card, { managerId: value })));
      router.refresh();
      onDone();
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setBusy(false);
    }
  };
  return (
    <form onSubmit={save} className="space-y-4">
      <label className="block">
        <span className="mb-1 block text-xs font-medium text-ink-2">{t("Менеджер")}</span>
        <ManagerSelect managers={managers} value={value} onChange={setValue} disabled={locked || busy} />
        {locked && <span className="mt-1 block text-xs text-ink-3">{t("Менеджера меняет руководитель продаж.")}</span>}
      </label>
      <ErrorNote text={error} />
      <div className="flex justify-end gap-2">
        <button type="button" onClick={onDone} className={secondaryButton}>
          {t("Отмена")}
        </button>
        <button type="submit" disabled={locked || busy || value === (deal.manager?.id ?? null)} className={`${primaryButton} disabled:opacity-50`}>
          {busy && <Loader2 className="size-4 animate-spin" aria-hidden />}
          {t("Сохранить")}
        </button>
      </div>
    </form>
  );
}
