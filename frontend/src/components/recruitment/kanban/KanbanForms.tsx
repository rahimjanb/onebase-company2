"use client";

import { useEffect, useState } from "react";
import { Modal } from "@/components/files/Modal";
import { button, field, primary } from "@/components/ai/form";
import { ErrorText, Label, textarea, useAction } from "@/components/recruitment/ui";
import { useT } from "@/i18n/client";
import { flowApi, type Slot } from "@/lib/recruitment-flow";
import { kanbanApi, offerStatusLabel, type ColumnKey, type KanbanCard, type KanbanDetail, type Option, type ReasonOption } from "@/lib/recruitment-kanban";

/*
 * Формы переходов доски подбора: отказ (причина обязательна), приглашение на собеседование, оффер, ответ на оффер, стажировка и её итог,
 * повторное открытие. Каждая форма зовёт API доски и отдаёт обновлённую карточку — доска перезагружается.
 */

type Done = (detail?: KanbanDetail) => void;

const today = () => new Date(Date.now() + 5 * 3600_000).toISOString().slice(0, 10);

export function RejectDialog({ card, reasons, preset, onClose, onDone }: { card: KanbanCard; reasons: ReasonOption[]; preset?: { code: string; comment: string }; onClose: () => void; onDone: Done }) {
  const t = useT();
  const [code, setCode] = useState(preset?.code ?? "");
  const [comment, setComment] = useState(preset?.comment ?? "");
  const { busy, error, run } = useAction();
  return (
    <Modal title={t("Отказ: {name}", { name: card.name })} onClose={onClose}>
      <p className="mb-3 text-sm text-ink-2">{t("Причина сохраняется в заявке и истории; кандидату она не отправляется. Профиль и переписка остаются — заявку можно открыть снова.")}</p>
      <Label label="Причина отказа">
        <select className={field} value={code} onChange={(e) => setCode(e.target.value)}>
          <option value="">{t("— выберите причину —")}</option>
          {reasons.map((r) => (
            <option key={r.code} value={r.code}>
              {t(r.label)}
            </option>
          ))}
        </select>
      </Label>
      <Label label="Комментарий" hint={code === "OTHER" ? "Для «Другой причины» комментарий обязателен." : undefined} className="mt-3">
        <textarea className={textarea} rows={3} value={comment} onChange={(e) => setComment(e.target.value)} />
      </Label>
      <ErrorText error={error} />
      <div className="mt-4 flex justify-end gap-2">
        <button type="button" className={button} onClick={onClose}>
          {t("Отмена")}
        </button>
        <button
          type="button"
          className={primary}
          disabled={!code || busy !== null || (code === "OTHER" && !comment.trim())}
          onClick={() => run("reject", async () => {
            await kanbanApi.move(card.applicationId, "rejected", card.stage, code, comment.trim() || null);
            onDone();
          })}
        >
          {busy ? t("Сохраняю…") : t("Отказать")}
        </button>
      </div>
    </Modal>
  );
}

/** Приглашение: варианты времени — кандидату в Telegram (он выберет), или конкретное время (кандидат подтвердит, или HR уже договорился). */
export function InviteDialog({ card, onClose, onDone }: { card: KanbanCard; onClose: () => void; onDone: Done }) {
  const t = useT();
  const [mode, setMode] = useState<"propose" | "book">("propose");
  const [day, setDay] = useState(today());
  const [slots, setSlots] = useState<Slot[] | null>(null);
  const [time, setTime] = useState("");
  const [confirmed, setConfirmed] = useState(false);
  const { busy, error, setError, run } = useAction();

  useEffect(() => {
    if (mode !== "book") return;
    setSlots(null);
    setTime("");
    flowApi.daySlots(card.vacancyId, day).then(setSlots, (e: Error) => setError(e.message));
  }, [mode, day, card.vacancyId, setError]);

  return (
    <Modal title={t("Собеседование: {name}", { name: card.name })} onClose={onClose}>
      <div className="mb-3 flex gap-2">
        {(["propose", "book"] as const).map((m) => (
          <button key={m} type="button" onClick={() => setMode(m)} className={`rounded-lg border px-3 py-1.5 text-sm ${mode === m ? "border-accent bg-accent-soft text-accent-strong" : "border-line text-ink-2"}`}>
            {m === "propose" ? t("Отправить варианты времени") : t("Назначить время")}
          </button>
        ))}
      </div>
      {mode === "propose" ? (
        <p className="text-sm text-ink-2">
          {t("Кандидату в Telegram уйдут три свободных варианта по графику интервьюеров вакансии — он выберет номером. Нет диалога — варианты будут видны в карточке, свяжитесь сами.")}
        </p>
      ) : (
        <div className="grid gap-3 sm:grid-cols-2">
          <Label label="День">
            <input type="date" className={field} value={day} min={today()} onChange={(e) => setDay(e.target.value)} />
          </Label>
          <Label label="Время">
            <select className={field} value={time} onChange={(e) => setTime(e.target.value)} disabled={!slots}>
              <option value="">{slots === null ? t("Загружаю…") : slots.length === 0 ? t("Нет свободного времени") : t("— выберите —")}</option>
              {(slots ?? []).map((s) => (
                <option key={s.startsAt} value={s.startsAt}>
                  {new Date(s.startsAt).toLocaleTimeString("ru-RU", { hour: "2-digit", minute: "2-digit", timeZone: "Asia/Tashkent" })}
                </option>
              ))}
            </select>
          </Label>
          <label className="flex items-center gap-2 text-sm text-ink-2 sm:col-span-2">
            <input type="checkbox" checked={confirmed} onChange={(e) => setConfirmed(e.target.checked)} />
            {t("Кандидат уже подтвердил время (договорились по телефону)")}
          </label>
        </div>
      )}
      <ErrorText error={error} />
      <div className="mt-4 flex justify-end gap-2">
        <button type="button" className={button} onClick={onClose}>
          {t("Отмена")}
        </button>
        <button
          type="button"
          className={primary}
          disabled={busy !== null || (mode === "book" && !time)}
          onClick={() => run("invite", async () => {
            if (mode === "propose") await flowApi.propose(card.applicationId);
            else await flowApi.book(card.applicationId, time, null, null, confirmed);
            // Приглашение само переводит заявку в «Собеседование» (если автопереходы выключены — переносим явно).
            const fresh = await kanbanApi.card(card.applicationId);
            if (fresh.card.column !== "interview" && fresh.card.moves.includes("interview")) await kanbanApi.move(card.applicationId, "interview", fresh.card.stage);
            onDone();
          })}
        >
          {busy ? t("Отправляю…") : mode === "propose" ? t("Отправить") : t("Назначить")}
        </button>
      </div>
    </Modal>
  );
}

export function OfferDialog({ card, onClose, onDone }: { card: KanbanCard; onClose: () => void; onDone: Done }) {
  const t = useT();
  const [position, setPosition] = useState(card.vacancy);
  const [salary, setSalary] = useState("");
  const [currency, setCurrency] = useState("UZS");
  const [conditions, setConditions] = useState("");
  const [expires, setExpires] = useState("");
  const [send, setSend] = useState(true);
  const [message, setMessage] = useState("");
  const { busy, error, run } = useAction();
  const amount = salary.replace(/\s/g, "") ? Number(salary.replace(/\s/g, "").replace(",", ".")) : null;
  const preview = [
    `Предлагаем Вам должность «${position}».`,
    amount ? `Заработная плата: ${amount.toLocaleString("ru-RU")} ${currency}.` : null,
    conditions.trim() || null,
    expires ? `Просим ответить до ${expires.split("-").reverse().join(".")}.` : null,
  ].filter(Boolean).join("\n");
  return (
    <Modal title={t("Оффер: {name}", { name: card.name })} onClose={onClose} wide>
      <p className="mb-3 text-sm text-ink-2">{t("Финансовые условия утверждаете вы — AI-рекрутер офферы не отправляет. Заявка перейдёт в «Оффер», ответ кандидата отмечается в карточке.")}</p>
      <div className="grid gap-3 sm:grid-cols-2">
        <Label label="Должность" className="sm:col-span-2">
          <input className={field} value={position} onChange={(e) => setPosition(e.target.value)} />
        </Label>
        <Label label="Зарплата">
          <input className={field} inputMode="numeric" value={salary} onChange={(e) => setSalary(e.target.value)} placeholder="7 500 000" />
        </Label>
        <Label label="Валюта">
          <select className={field} value={currency} onChange={(e) => setCurrency(e.target.value)}>
            {["UZS", "USD", "RUB"].map((c) => (
              <option key={c}>{c}</option>
            ))}
          </select>
        </Label>
        <Label label="Условия" className="sm:col-span-2">
          <textarea className={textarea} rows={2} value={conditions} onChange={(e) => setConditions(e.target.value)} />
        </Label>
        <Label label="Ответить до">
          <input type="date" className={field} value={expires} min={today()} onChange={(e) => setExpires(e.target.value)} />
        </Label>
        <label className="flex items-center gap-2 self-end pb-2 text-sm text-ink-2">
          <input type="checkbox" checked={send} onChange={(e) => setSend(e.target.checked)} />
          {t("Отправить кандидату в Telegram")}
        </label>
        {send && (
          <Label label="Текст сообщения" hint="Пусто — текст ниже по полям оффера." className="sm:col-span-2">
            <textarea className={textarea} rows={4} value={message} onChange={(e) => setMessage(e.target.value)} placeholder={preview} />
          </Label>
        )}
      </div>
      <ErrorText error={error} />
      <div className="mt-4 flex justify-end gap-2">
        <button type="button" className={button} onClick={onClose}>
          {t("Отмена")}
        </button>
        <button
          type="button"
          className={primary}
          disabled={busy !== null || !position.trim() || (amount !== null && Number.isNaN(amount))}
          onClick={() => run("offer", async () => {
            onDone(await kanbanApi.offer(card.applicationId, {
              position: position.trim(), salary: amount, currency, conditions: conditions.trim() || null, expiresOn: expires || null, sendMessage: send, message: message.trim() || null,
            }));
          })}
        >
          {busy ? t("Отправляю…") : t("Утвердить и отправить")}
        </button>
      </div>
    </Modal>
  );
}

export function OfferResponseDialog({ detail, recruiters, internshipAfterOffer, onClose, onDone }: {
  detail: KanbanDetail; recruiters: Option[]; internshipAfterOffer: boolean; onClose: () => void; onDone: Done;
}) {
  const t = useT();
  const offer = detail.offers.find((o) => o.status === "Pending" || o.status === "Negotiation")!;
  const [status, setStatus] = useState("Accepted");
  const [note, setNote] = useState("");
  const [start, setStart] = useState(today());
  const [end, setEnd] = useState("");
  const [supervisor, setSupervisor] = useState("");
  const { busy, error, run } = useAction();
  return (
    <Modal title={t("Ответ на оффер: {name}", { name: detail.card.name })} onClose={onClose}>
      <p className="mb-3 text-sm text-ink-2">{t("Оффер: {position}, статус — {status}.", { position: offer.position, status: t(offerStatusLabel[offer.status]) })}</p>
      <div className="mb-3 flex flex-wrap gap-2">
        {(["Accepted", "Negotiation", "Declined"] as const).map((s) => (
          <button key={s} type="button" onClick={() => setStatus(s)} className={`rounded-lg border px-3 py-1.5 text-sm ${status === s ? "border-accent bg-accent-soft text-accent-strong" : "border-line text-ink-2"}`}>
            {t(offerStatusLabel[s])}
          </button>
        ))}
      </div>
      {status === "Accepted" && internshipAfterOffer && (
        <div className="grid gap-3 sm:grid-cols-2">
          <Label label="Стажировка с">
            <input type="date" className={field} value={start} onChange={(e) => setStart(e.target.value)} />
          </Label>
          <Label label="по">
            <input type="date" className={field} value={end} min={start} onChange={(e) => setEnd(e.target.value)} />
          </Label>
          <Label label="Руководитель стажировки" className="sm:col-span-2">
            <select className={field} value={supervisor} onChange={(e) => setSupervisor(e.target.value)}>
              <option value="">{t("— не назначен —")}</option>
              {recruiters.map((r) => (
                <option key={r.id} value={r.id}>
                  {r.name}
                </option>
              ))}
            </select>
          </Label>
        </div>
      )}
      {status === "Accepted" && !internshipAfterOffer && <p className="text-sm text-ink-2">{t("Стажировка в настройках выключена — заявка сразу перейдёт в «Закрыто».")}</p>}
      <Label label="Комментарий" className="mt-3">
        <textarea className={textarea} rows={2} value={note} onChange={(e) => setNote(e.target.value)} />
      </Label>
      <ErrorText error={error} />
      <div className="mt-4 flex justify-end gap-2">
        <button type="button" className={button} onClick={onClose}>
          {t("Отмена")}
        </button>
        <button
          type="button"
          className={primary}
          disabled={busy !== null}
          onClick={() => run("response", async () => {
            onDone(await kanbanApi.offerResponse(offer.id, { status, note: note.trim() || null, startOn: start || null, endOn: end || null, supervisorId: supervisor || null }));
          })}
        >
          {busy ? t("Сохраняю…") : t("Сохранить")}
        </button>
      </div>
    </Modal>
  );
}

export function InternshipDialog({ card, recruiters, onClose, onDone }: { card: KanbanCard; recruiters: Option[]; onClose: () => void; onDone: Done }) {
  const t = useT();
  const [start, setStart] = useState(today());
  const [end, setEnd] = useState("");
  const [supervisor, setSupervisor] = useState("");
  const [comment, setComment] = useState("");
  const { busy, error, run } = useAction();
  return (
    <Modal title={t("Стажировка: {name}", { name: card.name })} onClose={onClose}>
      <div className="grid gap-3 sm:grid-cols-2">
        <Label label="Начало">
          <input type="date" className={field} value={start} onChange={(e) => setStart(e.target.value)} />
        </Label>
        <Label label="Плановое окончание">
          <input type="date" className={field} value={end} min={start} onChange={(e) => setEnd(e.target.value)} />
        </Label>
        <Label label="Руководитель" className="sm:col-span-2">
          <select className={field} value={supervisor} onChange={(e) => setSupervisor(e.target.value)}>
            <option value="">{t("— не назначен —")}</option>
            {recruiters.map((r) => (
              <option key={r.id} value={r.id}>
                {r.name}
              </option>
            ))}
          </select>
        </Label>
        <Label label="Комментарий" className="sm:col-span-2">
          <input className={field} value={comment} onChange={(e) => setComment(e.target.value)} />
        </Label>
      </div>
      <ErrorText error={error} />
      <div className="mt-4 flex justify-end gap-2">
        <button type="button" className={button} onClick={onClose}>
          {t("Отмена")}
        </button>
        <button
          type="button"
          className={primary}
          disabled={busy !== null || !start}
          onClick={() => run("internship", async () => {
            onDone(await kanbanApi.internship(card.applicationId, { startOn: start, endOn: end || null, supervisorId: supervisor || null, comment: comment.trim() || null }));
          })}
        >
          {busy ? t("Сохраняю…") : t("Перевести на стажировку")}
        </button>
      </div>
    </Modal>
  );
}

export function InternshipResultDialog({ detail, onClose, onDone }: { detail: KanbanDetail; onClose: () => void; onDone: Done }) {
  const t = useT();
  const internship = detail.internships.find((i) => i.status === "Active")!;
  const [passed, setPassed] = useState(true);
  const [score, setScore] = useState(4);
  const [result, setResult] = useState("");
  const [comment, setComment] = useState("");
  const { busy, error, run } = useAction();
  return (
    <Modal title={t("Итог стажировки: {name}", { name: detail.card.name })} onClose={onClose}>
      <div className="mb-3 flex gap-2">
        {[true, false].map((p) => (
          <button key={String(p)} type="button" onClick={() => setPassed(p)} className={`rounded-lg border px-3 py-1.5 text-sm ${passed === p ? "border-accent bg-accent-soft text-accent-strong" : "border-line text-ink-2"}`}>
            {p ? t("Пройдена — принять на работу") : t("Не пройдена")}
          </button>
        ))}
      </div>
      <div className="grid gap-3">
        <Label label="Итоговая оценка (1–5)">
          <select className={field} value={score} onChange={(e) => setScore(Number(e.target.value))}>
            {[5, 4, 3, 2, 1].map((s) => (
              <option key={s}>{s}</option>
            ))}
          </select>
        </Label>
        <Label label="Результаты стажировки">
          <textarea className={textarea} rows={2} value={result} onChange={(e) => setResult(e.target.value)} />
        </Label>
        <Label label="Комментарий руководителя">
          <textarea className={textarea} rows={2} value={comment} onChange={(e) => setComment(e.target.value)} />
        </Label>
      </div>
      <ErrorText error={error} />
      <div className="mt-4 flex justify-end gap-2">
        <button type="button" className={button} onClick={onClose}>
          {t("Отмена")}
        </button>
        <button
          type="button"
          className={primary}
          disabled={busy !== null}
          onClick={() => run("result", async () => {
            onDone(await kanbanApi.internshipResult(internship.id, { passed, score, result: result.trim() || null, supervisorComment: comment.trim() || null }));
          })}
        >
          {busy ? t("Сохраняю…") : t("Сохранить итог")}
        </button>
      </div>
    </Modal>
  );
}

export function ReopenDialog({ card, onClose, onDone }: { card: KanbanCard; onClose: () => void; onDone: Done }) {
  const t = useT();
  const [column, setColumn] = useState<ColumnKey>("candidates");
  const [comment, setComment] = useState("");
  const { busy, error, run } = useAction();
  return (
    <Modal title={t("Открыть заявку снова: {name}", { name: card.name })} onClose={onClose}>
      <p className="mb-3 text-sm text-ink-2">{t("Причина закрытия снимается, история остаётся. Кандидат снова в работе по этой вакансии.")}</p>
      <Label label="Куда вернуть">
        <select className={field} value={column} onChange={(e) => setColumn(e.target.value as ColumnKey)}>
          <option value="applications">{t("Заявки на вакансию")}</option>
          <option value="candidates">{t("Кандидаты")}</option>
        </select>
      </Label>
      <Label label="Комментарий" className="mt-3">
        <input className={field} value={comment} onChange={(e) => setComment(e.target.value)} />
      </Label>
      <ErrorText error={error} />
      <div className="mt-4 flex justify-end gap-2">
        <button type="button" className={button} onClick={onClose}>
          {t("Отмена")}
        </button>
        <button type="button" className={primary} disabled={busy !== null} onClick={() => run("reopen", async () => {
          await kanbanApi.reopen(card.applicationId, column, comment.trim() || null);
          onDone();
        })}>
          {busy ? t("Сохраняю…") : t("Открыть снова")}
        </button>
      </div>
    </Modal>
  );
}
