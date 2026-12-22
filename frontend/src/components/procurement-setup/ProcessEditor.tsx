"use client";

import "@xyflow/react/dist/style.css";
import {
  Background,
  Controls,
  Handle,
  MarkerType,
  MiniMap,
  Position,
  ReactFlow,
  ReactFlowProvider,
  useNodesInitialized,
  useReactFlow,
  type Connection,
  type Edge,
  type Node,
  type NodeChangeset,
  type EdgeChangeset,
  type NodeProps,
} from "@xyflow/react";
import { useRouter } from "next/navigation";
import { useCallback, useEffect, useMemo, useRef, useState, useSyncExternalStore } from "react";
import {
  AlertTriangle,
  Ban,
  Bell,
  CheckCircle2,
  ClipboardList,
  Eye,
  FileText,
  Flag,
  Hourglass,
  ListChecks,
  ListOrdered,
  Loader2,
  Play,
  RotateCcw,
  Save,
  ShieldCheck,
  Split,
  Stamp,
  Trash2,
  Upload,
  Wallet,
  Zap,
  type LucideIcon,
} from "lucide-react";
import { Sheet } from "@/components/Sheet";
import { ErrorNote } from "@/components/tasks/TaskBadges";
import { useT } from "@/i18n/client";
import { bff } from "@/lib/bff";
import { stampRu } from "@/lib/procurement";
import {
  addNode,
  asGraph,
  connect,
  edgeTitle,
  edgeTone,
  exitsFor,
  freeSpot,
  indexProblems,
  kindTitleKey,
  moveNodes,
  openExits,
  removeEdge,
  removeNode,
  startViewport,
  updateNode,
  type DraftResult,
  type PublishResult,
  type SetupCatalog,
  type WfGraph,
  type WfNode,
  type WorkflowDefinitionView,
  type WorkflowProblem,
  type WorkflowVersionRow,
} from "@/lib/procurement-setup";
import { conditionRefs } from "./ConditionEditor";
import { textarea, useBusy } from "./kit";
import { NodeSettings } from "./NodeSettings";
import { StepList, useNodeSummary } from "./StepList";

export const kindIcon: Record<string, LucideIcon> = {
  start: Play,
  task: ClipboardList,
  check: ListChecks,
  approval: Stamp,
  condition: Split,
  wait: Hourglass,
  payment: Wallet,
  document: FileText,
  notify: Bell,
  action: Zap,
  end: Flag,
  cancel: Ban,
};

const toneStroke = { ok: "var(--color-ok)", bad: "var(--color-bad)", warn: "var(--color-warn)", muted: "var(--color-ink-3)" } as const;
const toneText = { ok: "text-ok", bad: "text-bad", warn: "text-warn", muted: "text-ink-3" } as const;
const DRAG_TYPE = "application/x-onebase-step";

type StepData = {
  node: WfNode;
  title: string;
  summary: string | null;
  exits: { kind: string; label: string; tone: keyof typeof toneText; open: boolean }[];
  problems: string[];
  readOnly: boolean;
};
type StepNode = Node<StepData, "step">;

export type ProcessEditorProps = {
  typeId: string;
  typeName: string;
  catalog: SetupCatalog;
  initial: WorkflowDefinitionView;
};

/** Компьютер — от 1024 px: схема правится только там, на телефоне — список этапов. */
function useWide() {
  return useSyncExternalStore(
    (notify) => {
      const query = window.matchMedia("(min-width: 1024px)");
      query.addEventListener("change", notify);
      return () => query.removeEventListener("change", notify);
    },
    () => window.matchMedia("(min-width: 1024px)").matches,
    () => true,
  );
}

/**
 * Конструктор процесса типа закупки. Схема — этапы и связи по их выходам: перетащить этап из палитры, соединить выход с этапом, настроить
 * в панели справа. «Проверить» — ошибки подсвечиваются на этапах; «Сохранить черновик» — черновик (с ошибками тоже); «Опубликовать» —
 * только схема без ошибок, новая версия для новых заявок (запущенные идут по своей). Версии — просмотр и откат. На телефоне — только
 * список этапов: схему меняют на компьютере.
 */
export default function ProcessEditor(props: ProcessEditorProps) {
  return (
    <ReactFlowProvider>
      <Editor {...props} />
    </ReactFlowProvider>
  );
}

function Editor({ typeId, typeName, catalog, initial }: ProcessEditorProps) {
  const t = useT();
  const router = useRouter();
  const wide = useWide();
  const flow = useReactFlow<StepNode, Edge>();
  const summary = useNodeSummary(catalog);
  const canEdit = catalog.canWorkflow;
  // На телефоне схема только для просмотра: проверка, сохранение, публикация и откат — на компьютере.
  const canChange = canEdit && wide;

  const [view, setView] = useState(initial);
  const [graph, setGraph] = useState<WfGraph>(() => asGraph(initial.draft ?? initial.published));
  const [draftVersion, setDraftVersion] = useState<number | null>(initial.draftVersion);
  const [dirty, setDirty] = useState(false);
  const [problems, setProblems] = useState<WorkflowProblem[] | null>(null);
  const [selected, setSelected] = useState<{ node?: string; edge?: string } | null>(null);
  const [viewing, setViewing] = useState<{ row: WorkflowVersionRow; graph: WfGraph } | null>(null);
  const [measured, setMeasured] = useState<Record<string, { width: number; height: number }>>({});
  const [names, setNames] = useState<Record<string, string>>({});
  const [message, setMessage] = useState<{ tone: "ok" | "bad"; text: string } | null>(null);
  const [dialog, setDialog] = useState<"publish" | "versions" | "preview" | "discard" | { rollback: WorkflowVersionRow } | null>(null);
  const [comment, setComment] = useState("");
  const { busy, error, setError, run } = useBusy();
  const wrapper = useRef<HTMLDivElement>(null);

  const shown = viewing?.graph ?? graph;
  const readOnly = !canEdit || viewing !== null;

  // Начальный вид — при открытии и при показе другой версии, когда размеры этапов уже известны; до этого холст скрыт.
  const nodesReady = useNodesInitialized();
  const viewKey = viewing ? `version:${viewing.row.id}` : "edit";
  const [placed, setPlaced] = useState<string | null>(null);
  useEffect(() => {
    if (placed === viewKey || (shown.nodes.length > 0 && !nodesReady)) return;
    const box = wrapper.current?.getBoundingClientRect();
    if (!box) return;
    if (shown.nodes.length > 0) void flow.setViewport(startViewport(flow.getNodesBounds(shown.nodes.map((n) => n.key)), box));
    setPlaced(viewKey);
  }, [nodesReady, placed, viewKey, shown, flow]);
  const index = useMemo(() => indexProblems(problems ?? []), [problems]);

  // Имена клиентов и поставщиков из условий развилок: в схеме хранится только id. Каждый id запрашивается один раз.
  const asked = useRef(new Set<string>());
  useEffect(() => {
    const refs = { clients: new Set<string>(), suppliers: new Set<string>() };
    for (const n of shown.nodes) conditionRefs(n.condition, catalog.workflow.fields, refs);
    const clients = [...refs.clients].filter((id) => !asked.current.has(id));
    const suppliers = [...refs.suppliers].filter((id) => !asked.current.has(id));
    if (clients.length === 0 && suppliers.length === 0) return;
    for (const id of [...clients, ...suppliers]) asked.current.add(id);
    bff<{ clients: Record<string, string>; suppliers: Record<string, string> }>("procurement/setup/names", {
      method: "POST",
      body: JSON.stringify({ clients, suppliers }),
    })
      .then((r) => setNames((prev) => ({ ...prev, ...r.clients, ...r.suppliers })))
      .catch(() => undefined);
  }, [shown, catalog.workflow.fields]);

  // Несохранённые изменения: браузер переспросит при уходе со страницы.
  useEffect(() => {
    if (!dirty) return;
    const warn = (e: BeforeUnloadEvent) => e.preventDefault();
    window.addEventListener("beforeunload", warn);
    return () => window.removeEventListener("beforeunload", warn);
  }, [dirty]);

  const edit = useCallback((next: (g: WfGraph) => WfGraph) => {
    setGraph((g) => next(g));
    setDirty(true);
    setMessage(null);
  }, []);

  const nodes: StepNode[] = useMemo(
    () =>
      shown.nodes.map((n) => {
        const open = new Set(openExits(shown, catalog.nodeKinds, n.key));
        return {
          id: n.key,
          type: "step" as const,
          position: { x: n.x, y: n.y },
          selected: selected?.node === n.key,
          deletable: !readOnly && n.kind !== "start",
          draggable: !readOnly,
          connectable: !readOnly,
          ...(measured[n.key] ? { measured: measured[n.key] } : {}),
          data: {
            node: n,
            title: t(kindTitleKey(n.kind, catalog.nodeKinds)),
            summary: summary(n),
            exits: exitsFor(n.kind, catalog.nodeKinds).map((kind) => ({ kind, label: t(edgeTitle[kind] ?? kind), tone: edgeTone[kind] ?? "muted", open: open.has(kind) })),
            problems: index.nodes.get(n.key) ?? [],
            readOnly,
          },
        };
      }),
    [shown, catalog.nodeKinds, selected, readOnly, measured, index, t, summary],
  );

  const edges: Edge[] = useMemo(
    () =>
      shown.edges.map((e) => {
        const bad = index.edges.has(e.key);
        const tone = edgeTone[e.kind] ?? "muted";
        const stroke = bad ? toneStroke.bad : toneStroke[tone];
        return {
          id: e.key,
          source: e.from,
          target: e.to,
          sourceHandle: e.kind,
          targetHandle: "in",
          type: "smoothstep",
          selected: selected?.edge === e.key,
          deletable: !readOnly,
          label: e.kind === "next" ? undefined : t(edgeTitle[e.kind] ?? e.kind),
          labelStyle: { fill: stroke, fontSize: 11, fontWeight: 600 },
          labelBgStyle: { fill: "var(--color-surface-solid)" },
          markerEnd: { type: MarkerType.ArrowClosed, color: stroke, width: 16, height: 16 },
          style: { stroke, strokeWidth: selected?.edge === e.key ? 2.5 : 1.5, strokeDasharray: e.kind === "returned" ? "5 4" : undefined },
        };
      }),
    [shown, selected, readOnly, index, t],
  );

  const onNodesChange = useCallback(
    (changes: NodeChangeset<StepNode>) => {
      const moved: Record<string, { x: number; y: number }> = {};
      const sizes: Record<string, { width: number; height: number }> = {};
      const removed: string[] = [];
      for (const c of changes) {
        if (c.type === "position" && c.position) moved[c.id] = c.position;
        else if (c.type === "dimensions" && c.dimensions) sizes[c.id] = c.dimensions;
        else if (c.type === "select" && c.selected) setSelected({ node: c.id });
        else if (c.type === "remove") removed.push(c.id);
      }
      if (Object.keys(sizes).length > 0) setMeasured((m) => ({ ...m, ...sizes }));
      if (readOnly) return;
      if (Object.keys(moved).length > 0) edit((g) => moveNodes(g, moved));
      if (removed.length > 0) {
        edit((g) => removed.reduce((acc, key) => (acc.nodes.find((n) => n.key === key)?.kind === "start" ? acc : removeNode(acc, key)), g));
        setSelected(null);
      }
    },
    [edit, readOnly],
  );

  const onEdgesChange = useCallback(
    (changes: EdgeChangeset<Edge>) => {
      const removed: string[] = [];
      for (const c of changes) {
        if (c.type === "select" && c.selected) setSelected({ edge: c.id });
        else if (c.type === "remove") removed.push(c.id);
      }
      if (!readOnly && removed.length > 0) {
        edit((g) => removed.reduce((acc, key) => removeEdge(acc, key), g));
        setSelected(null);
      }
    },
    [edit, readOnly],
  );

  const onConnect = useCallback(
    (c: Connection) => {
      if (readOnly || !c.source || !c.target || !c.sourceHandle) return;
      const result = connect(graph, catalog.nodeKinds, c.source, c.sourceHandle, c.target);
      if (result.error) {
        setMessage({ tone: "bad", text: t(result.error) });
        return;
      }
      setGraph(result.graph);
      setDirty(true);
      setMessage(null);
    },
    [graph, catalog.nodeKinds, readOnly, t],
  );

  // Перетащенный этап встаёт, куда его бросили; добавленный нажатием — на свободное место у центра холста, и холст переходит к нему.
  const add = (kind: string, at?: { x: number; y: number }) => {
    const title = t(kindTitleKey(kind, catalog.nodeKinds));
    let spot = at ? { x: at.x - 110, y: at.y } : null;
    if (!spot) {
      const box = wrapper.current?.getBoundingClientRect();
      const center = box ? flow.screenToFlowPosition({ x: box.left + box.width / 2, y: box.top + box.height / 3 }) : { x: 0, y: 0 };
      spot = freeSpot(graph, measured, center.x - 110, center.y);
      void flow.setCenter(spot.x + 110, spot.y + 55, { zoom: flow.getZoom(), duration: 250 });
    }
    const result = addNode(graph, kind, title, spot.x, spot.y);
    setGraph(result.graph);
    setDirty(true);
    setSelected({ node: result.key });
  };

  const check = () =>
    run(async () => {
      const found = await bff<WorkflowProblem[]>("procurement/setup/workflow/validate", { method: "POST", body: JSON.stringify({ graph }) });
      setProblems(found);
      setMessage(found.length === 0 ? { tone: "ok", text: t("Ошибок нет — схему можно публиковать.") } : { tone: "bad", text: t("Ошибок: {n}. Они подсвечены на этапах.", { n: found.length }) });
    });

  const saveDraft = async () => {
    const result = await bff<DraftResult>(`procurement/setup/types/${typeId}/workflow/draft`, {
      method: "PUT",
      body: JSON.stringify({ graph, version: draftVersion }),
    });
    setDraftVersion(result.version);
    setProblems(result.problems);
    setDirty(false);
    return result;
  };

  const reload = async () => {
    const fresh = await bff<WorkflowDefinitionView>(`procurement/setup/types/${typeId}/workflow`);
    setView(fresh);
    setDraftVersion(fresh.draftVersion);
    return fresh;
  };

  const save = () =>
    run(async () => {
      const result = await saveDraft();
      await reload();
      setMessage(
        result.problems.length === 0
          ? { tone: "ok", text: t("Черновик сохранён. Ошибок нет — можно публиковать.") }
          : { tone: "bad", text: t("Черновик сохранён. Ошибок: {n} — опубликовать можно после исправления.", { n: result.problems.length }) },
      );
    });

  const publish = () =>
    run(async () => {
      let version = draftVersion;
      if (dirty || version === null) version = (await saveDraft()).version;
      const result = await bff<PublishResult>(`procurement/setup/types/${typeId}/workflow/publish`, {
        method: "POST",
        body: JSON.stringify({ comment: comment.trim() || null, version }),
      });
      if (!result.published) {
        setProblems(result.problems);
        setDialog(null);
        setMessage({ tone: "bad", text: t("Не опубликовано: ошибок {n}. Они подсвечены на этапах.", { n: result.problems.length }) });
        return;
      }
      const fresh = await reload();
      setGraph(asGraph(fresh.published));
      setProblems([]);
      setDirty(false);
      setComment("");
      setDialog(null);
      setMessage({ tone: "ok", text: t("Опубликована версия {n}. Новые заявки пойдут по ней, запущенные — по своей версии.", { n: result.number ?? "" }) });
      router.refresh();
    });

  const discard = () =>
    run(async () => {
      if (draftVersion !== null) await bff(`procurement/setup/types/${typeId}/workflow/draft?version=${draftVersion}`, { method: "DELETE" });
      const fresh = await reload();
      setGraph(asGraph(fresh.draft ?? fresh.published));
      setDirty(false);
      setProblems(null);
      setSelected(null);
      setDialog(null);
      setMessage({ tone: "ok", text: t("Черновик удалён — показана действующая схема.") });
    });

  const openVersion = (row: WorkflowVersionRow) =>
    run(async () => {
      const g = await bff<unknown>(`procurement/setup/types/${typeId}/workflow/versions/${row.id}`);
      setViewing({ row, graph: asGraph(g) });
      setSelected(null);
      setDialog(null);
    });

  const rollback = (row: WorkflowVersionRow) =>
    run(async () => {
      const result = await bff<PublishResult>(`procurement/setup/types/${typeId}/workflow/versions/${row.id}/rollback`, {
        method: "POST",
        body: JSON.stringify({ comment: comment.trim() || null }),
      });
      if (!result.published) {
        setError(t("Версию {n} нельзя вернуть: она не проходит проверку сейчас — {problems}", { n: row.number, problems: result.problems.map((p) => t(p.message)).join("; ") }));
        return;
      }
      const fresh = await reload();
      setViewing(null);
      if (!dirty && fresh.draftVersion === null) setGraph(asGraph(fresh.published));
      setComment("");
      setDialog(null);
      setMessage({ tone: "ok", text: t("Возвращена схема версии {from} — опубликована как версия {n}.", { from: row.number, n: result.number ?? "" }) });
      router.refresh();
    });

  const selectedNode = selected?.node ? shown.nodes.find((n) => n.key === selected.node) : undefined;
  const selectedEdge = selected?.edge ? shown.edges.find((e) => e.key === selected.edge) : undefined;
  const nameOf = (key: string) => shown.nodes.find((n) => n.key === key)?.name?.trim() || key;
  const hasStart = graph.nodes.some((n) => n.kind === "start");
  const status = viewing
    ? t("Версия {n} — только просмотр", { n: viewing.row.number })
    : dirty
      ? t("Есть несохранённые изменения")
      : draftVersion !== null
        ? t("Черновик (не опубликован)")
        : view.publishedNumber
          ? t("Действует версия {n}", { n: view.publishedNumber })
          : t("Не опубликован");

  const toolbar = (
    <div className="flex flex-wrap items-center gap-2">
      <span className={`rounded-full px-2.5 py-1 text-xs font-medium ${dirty || draftVersion !== null ? "bg-warn-soft text-warn" : "bg-ok-soft text-ok"}`}>{status}</span>
      {view.publishedNumber && !viewing && (draftVersion !== null || dirty) && (
        <span className="text-xs text-ink-3">{t("действует версия {n}", { n: view.publishedNumber })}</span>
      )}
      <span className="flex-1" />
      {viewing ? (
        <>
          <button type="button" className={btn} onClick={() => setViewing(null)}>
            {t("Вернуться к редактированию")}
          </button>
          {canChange && viewing.row.id !== view.publishedVersionId && (
            <button type="button" className={btn} onClick={() => setDialog({ rollback: viewing.row })}>
              <RotateCcw className="size-4" />
              {t("Вернуть эту версию")}
            </button>
          )}
        </>
      ) : (
        <>
          <button type="button" className={btn} onClick={() => setDialog("preview")}>
            <ListOrdered className="size-4" />
            {t("Предпросмотр")}
          </button>
          <button type="button" className={btn} onClick={() => setDialog("versions")}>
            <Eye className="size-4" />
            {t("Версии")}
          </button>
          {canChange && (
            <>
              <button type="button" className={btn} onClick={check} disabled={busy}>
                <ShieldCheck className="size-4" />
                {t("Проверить")}
              </button>
              {draftVersion !== null && (
                <button type="button" className={btn} onClick={() => setDialog("discard")} disabled={busy}>
                  <Trash2 className="size-4" />
                  {t("Удалить черновик")}
                </button>
              )}
              <button type="button" className={btn} onClick={save} disabled={busy || !dirty}>
                <Save className="size-4" />
                {t("Сохранить черновик")}
              </button>
              <button type="button" className={primaryBtn} onClick={() => setDialog("publish")} disabled={busy || (!dirty && draftVersion === null)}>
                <Upload className="size-4" />
                {t("Опубликовать")}
              </button>
            </>
          )}
        </>
      )}
    </div>
  );

  const notes = (
    <>
      {message && (
        <p role="status" className={`mt-3 flex items-start gap-2 rounded-lg px-3 py-2 text-sm ${message.tone === "ok" ? "bg-ok-soft text-ok" : "bg-bad-soft text-bad"}`}>
          {message.tone === "ok" ? <CheckCircle2 className="mt-0.5 size-4 shrink-0" /> : <AlertTriangle className="mt-0.5 size-4 shrink-0" />}
          {message.text}
        </p>
      )}
      {!dialog && error && (
        <div className="mt-3">
          <ErrorNote text={error} />
        </div>
      )}
    </>
  );

  const sheets = (
    <>
      <Sheet open={dialog === "preview"} onClose={() => setDialog(null)} title={t("Предпросмотр процесса")} subtitle={typeName}>
        <div className="p-4">
          <StepList graph={shown} catalog={catalog} problems={index.nodes} />
        </div>
      </Sheet>

      <Sheet open={dialog === "versions"} onClose={() => setDialog(null)} title={t("Версии процесса")} subtitle={typeName}>
        <div className="space-y-2 p-4">
          <p className="text-xs text-ink-3">{t("Опубликованная версия не меняется. Запущенные заявки идут по своей версии; откат публикует схему старой версии новой версией.")}</p>
          {view.versions.length === 0 && <p className="text-sm text-ink-3">{t("Версий пока нет.")}</p>}
          {view.versions.map((v) => {
            const current = v.id === view.publishedVersionId;
            const draft = v.status === "Draft";
            return (
              <div key={v.id} className={`rounded-xl border p-3 ${current ? "border-ok/40" : "border-line"}`}>
                <p className="flex flex-wrap items-center gap-2 text-sm">
                  <span className="font-semibold text-ink">{draft ? t("Черновик") : t("Версия {n}", { n: v.number })}</span>
                  {current && <span className="rounded-full bg-ok-soft px-2 py-0.5 text-[11px] font-medium text-ok">{t("действует")}</span>}
                </p>
                <p className="mt-0.5 text-xs text-ink-3">
                  {draft
                    ? t("создан {date} · {who}", { date: stampRu(v.createdAt), who: v.createdBy ?? "—" })
                    : t("опубликована {date} · {who}", { date: stampRu(v.publishedAt), who: v.publishedBy ?? "—" })}
                </p>
                {v.comment && <p className="mt-1 text-sm text-ink-2">{v.comment}</p>}
                {!draft && (
                  <div className="mt-2 flex flex-wrap gap-2">
                    <button type="button" className={btn} onClick={() => openVersion(v)} disabled={busy}>
                      <Eye className="size-4" />
                      {t("Посмотреть")}
                    </button>
                    {canChange && !current && (
                      <button type="button" className={btn} onClick={() => setDialog({ rollback: v })} disabled={busy}>
                        <RotateCcw className="size-4" />
                        {t("Вернуть")}
                      </button>
                    )}
                  </div>
                )}
              </div>
            );
          })}
          <ErrorNote text={error} />
        </div>
      </Sheet>

      <Sheet
        open={dialog === "publish"}
        onClose={() => setDialog(null)}
        title={t("Опубликовать процесс")}
        subtitle={typeName}
        footer={
          <div className="flex justify-end gap-2">
            <button type="button" className={btn} onClick={() => setDialog(null)}>
              {t("Отмена")}
            </button>
            <button type="button" className={primaryBtn} onClick={publish} disabled={busy}>
              {busy ? <Loader2 className="size-4 animate-spin" /> : <Upload className="size-4" />}
              {t("Опубликовать")}
            </button>
          </div>
        }
      >
        <div className="space-y-3 p-4">
          <p className="text-sm text-ink-2">
            {t("Схема станет новой версией: по ней пойдут новые заявки этого типа. Заявки, которые уже идут, продолжат по своей версии.")}
          </p>
          <label className="block">
            <span className="mb-1 block text-xs font-medium text-ink-2">{t("Что изменилось (комментарий к версии)")}</span>
            <textarea className={textarea} rows={3} maxLength={1000} value={comment} onChange={(e) => setComment(e.target.value)} />
          </label>
          <ErrorNote text={error} />
        </div>
      </Sheet>

      <Sheet
        open={typeof dialog === "object" && dialog !== null}
        onClose={() => setDialog(null)}
        title={t("Вернуть версию")}
        subtitle={typeName}
        footer={
          <div className="flex justify-end gap-2">
            <button type="button" className={btn} onClick={() => setDialog(null)}>
              {t("Отмена")}
            </button>
            <button type="button" className={primaryBtn} onClick={() => typeof dialog === "object" && dialog && rollback(dialog.rollback)} disabled={busy}>
              <RotateCcw className="size-4" />
              {t("Вернуть")}
            </button>
          </div>
        }
      >
        <div className="space-y-3 p-4">
          <p className="text-sm text-ink-2">
            {t("Схема версии {n} будет опубликована новой версией. Черновик не меняется; запущенные заявки идут по своей версии.", {
              n: typeof dialog === "object" && dialog ? dialog.rollback.number : "",
            })}
          </p>
          <label className="block">
            <span className="mb-1 block text-xs font-medium text-ink-2">{t("Почему возвращаете (комментарий)")}</span>
            <textarea className={textarea} rows={2} maxLength={1000} value={comment} onChange={(e) => setComment(e.target.value)} />
          </label>
          <ErrorNote text={error} />
        </div>
      </Sheet>

      <Sheet
        open={dialog === "discard"}
        onClose={() => setDialog(null)}
        title={t("Удалить черновик?")}
        subtitle={typeName}
        footer={
          <div className="flex justify-end gap-2">
            <button type="button" className={btn} onClick={() => setDialog(null)}>
              {t("Отмена")}
            </button>
            <button type="button" className={dangerBtn} onClick={discard} disabled={busy}>
              <Trash2 className="size-4" />
              {t("Удалить черновик")}
            </button>
          </div>
        }
      >
        <div className="space-y-3 p-4">
          <p className="text-sm text-ink-2">{t("Несохранённые и сохранённые в черновике изменения пропадут; действующая версия не меняется.")}</p>
          <ErrorNote text={error} />
        </div>
      </Sheet>
    </>
  );

  if (!wide) {
    return (
      <div>
        {toolbar}
        <p className="mt-3 rounded-lg border border-line bg-muted px-3 py-2 text-sm text-ink-2">{t("Схему процесса меняют на компьютере — на телефоне её можно посмотреть списком этапов.")}</p>
        {notes}
        <div className="mt-4">
          <StepList graph={shown} catalog={catalog} problems={index.nodes} />
        </div>
        {sheets}
      </div>
    );
  }

  return (
    <div>
      {toolbar}
      {notes}
      {index.general.length > 0 && (
        <ul className="mt-3 space-y-1 rounded-lg bg-bad-soft px-3 py-2 text-sm text-bad" role="alert">
          {index.general.map((m, i) => (
            <li key={i} className="flex gap-2">
              <AlertTriangle className="mt-0.5 size-4 shrink-0" aria-hidden />
              {t(m)}
            </li>
          ))}
        </ul>
      )}
      <div className="mt-3 flex h-[calc(100dvh-300px)] min-h-[520px] overflow-hidden rounded-2xl border border-line bg-surface">
        {!readOnly && (
          <aside className="w-48 shrink-0 overflow-y-auto border-r border-line p-2" aria-label={t("Этапы для схемы")}>
            <p className="px-1 pb-2 text-[11px] font-semibold uppercase tracking-wide text-ink-3">{t("Добавить этап")}</p>
            {catalog.nodeKinds
              .filter((k) => k.kind !== "start" || !hasStart)
              .map((k) => {
                const Icon = kindIcon[k.kind] ?? ClipboardList;
                return (
                  <button
                    key={k.kind}
                    type="button"
                    draggable
                    onDragStart={(e) => {
                      e.dataTransfer.setData(DRAG_TYPE, k.kind);
                      e.dataTransfer.effectAllowed = "move";
                    }}
                    onClick={() => add(k.kind)}
                    title={t(k.description)}
                    className="mb-1 flex w-full cursor-grab items-center gap-2 rounded-lg px-2 py-1.5 text-left text-sm text-ink hover:bg-muted active:cursor-grabbing"
                  >
                    <Icon className="size-4 shrink-0 text-accent-strong" aria-hidden />
                    <span className="min-w-0 truncate">{t(kindTitleKey(k.kind, catalog.nodeKinds))}</span>
                  </button>
                );
              })}
            <p className="mt-3 px-1 text-[11px] leading-snug text-ink-3">
              {t("Нажмите или перетащите на схему. Соедините точку выхода внизу этапа с другим этапом. Delete — удалить выбранное.")}
            </p>
          </aside>
        )}
        <div
          ref={wrapper}
          className={`relative min-w-0 flex-1 ${placed === null ? "opacity-0" : ""}`}
          onDragOver={(e) => {
            if (readOnly) return;
            e.preventDefault();
            e.dataTransfer.dropEffect = "move";
          }}
          onDrop={(e) => {
            const kind = e.dataTransfer.getData(DRAG_TYPE);
            if (readOnly || !kind) return;
            e.preventDefault();
            add(kind, flow.screenToFlowPosition({ x: e.clientX, y: e.clientY }));
          }}
          style={
            {
              "--xy-background-color": "var(--color-page)",
              "--xy-background-pattern-dots-color": "var(--color-line-strong)",
              "--xy-controls-button-background-color": "var(--color-surface-solid)",
              "--xy-controls-button-background-color-hover": "var(--color-muted)",
              "--xy-controls-button-color": "var(--color-ink)",
              "--xy-controls-button-border-color": "var(--color-line)",
              "--xy-minimap-background-color": "var(--color-surface-solid)",
              "--xy-minimap-node-background-color": "var(--color-muted)",
              "--xy-edge-label-background-color": "var(--color-surface-solid)",
              "--xy-handle-background-color": "var(--color-accent)",
              "--xy-handle-border-color": "var(--color-surface-solid)",
              "--xy-connectionline-stroke": "var(--color-accent)",
            } as React.CSSProperties
          }
        >
          <ReactFlow<StepNode, Edge>
            nodes={nodes}
            edges={edges}
            nodeTypes={nodeTypes}
            onNodesChange={onNodesChange}
            onEdgesChange={onEdgesChange}
            onConnect={onConnect}
            onPaneClick={() => setSelected(null)}
            nodesDraggable={!readOnly}
            nodesConnectable={!readOnly}
            deleteKeyCode={readOnly ? null : ["Delete", "Backspace"]}
            minZoom={0.2}
            maxZoom={1.6}
            proOptions={{ hideAttribution: true }}
          >
            <Background gap={20} />
            <Controls showInteractive={false} fitViewOptions={{ padding: 0.2, maxZoom: 1 }} />
            <MiniMap pannable zoomable className="max-2xl:hidden" />
          </ReactFlow>
        </div>
        <aside className="w-[380px] shrink-0 overflow-y-auto border-l border-line p-4" aria-label={t("Настройки этапа")}>
          {selectedNode ? (
            <NodeSettings
              key={selectedNode.key}
              node={selectedNode}
              graph={shown}
              catalog={catalog}
              problems={index.nodes.get(selectedNode.key) ?? []}
              disabled={readOnly}
              onChange={(patch) => edit((g) => updateNode(g, selectedNode.key, patch))}
              onDelete={() => {
                edit((g) => removeNode(g, selectedNode.key));
                setSelected(null);
              }}
              names={names}
              onName={(id, name) => setNames((prev) => ({ ...prev, [id]: name }))}
            />
          ) : selectedEdge ? (
            <div className="space-y-3">
              <p className="text-xs font-semibold uppercase tracking-wide text-accent-strong">{t("Связь")}</p>
              <p className="text-sm text-ink">
                {nameOf(selectedEdge.from)} → {nameOf(selectedEdge.to)}
              </p>
              <p className={`text-sm font-medium ${toneText[edgeTone[selectedEdge.kind] ?? "muted"]}`}>{t(edgeTitle[selectedEdge.kind] ?? selectedEdge.kind)}</p>
              {(index.edges.get(selectedEdge.key) ?? []).map((m, i) => (
                <p key={i} className="text-xs text-bad">
                  {t(m)}
                </p>
              ))}
              {!readOnly && (
                <button
                  type="button"
                  className={dangerBtn}
                  onClick={() => {
                    edit((g) => removeEdge(g, selectedEdge.key));
                    setSelected(null);
                  }}
                >
                  <Trash2 className="size-4" />
                  {t("Удалить связь")}
                </button>
              )}
              <p className="text-xs text-ink-3">{t("Чтобы перевести выход на другой этап, протяните его заново — прежняя связь заменится.")}</p>
            </div>
          ) : (
            <Overview
              graph={shown}
              problems={problems}
              index={index}
              readOnly={readOnly}
              onPick={(key) => {
                setSelected({ node: key });
                const n = shown.nodes.find((x) => x.key === key);
                if (n) flow.setCenter(n.x + 110, n.y + 40, { zoom: 1, duration: 300 });
              }}
            />
          )}
        </aside>
      </div>
      {sheets}
    </div>
  );
}

function Overview({
  graph,
  problems,
  index,
  readOnly,
  onPick,
}: {
  graph: WfGraph;
  problems: WorkflowProblem[] | null;
  index: ReturnType<typeof indexProblems>;
  readOnly: boolean;
  onPick: (key: string) => void;
}) {
  const t = useT();
  const byNode = [...index.nodes.entries()];
  return (
    <div className="space-y-3 text-sm">
      <p className="text-xs font-semibold uppercase tracking-wide text-ink-3">{t("Схема")}</p>
      <p className="text-ink-2">{t("Этапов: {n}, связей: {e}.", { n: graph.nodes.length, e: graph.edges.length })}</p>
      {problems === null ? (
        <p className="text-ink-3">{readOnly ? t("Выберите этап, чтобы посмотреть его настройки.") : t("Выберите этап, чтобы настроить его. «Проверить» покажет ошибки схемы.")}</p>
      ) : problems.length === 0 ? (
        <p className="flex items-center gap-2 text-ok">
          <CheckCircle2 className="size-4" />
          {t("Ошибок нет")}
        </p>
      ) : (
        <div className="space-y-2">
          <p className="font-medium text-bad">{t("Ошибок: {n}", { n: problems.length })}</p>
          {byNode.map(([key, list]) => (
            <button key={key} type="button" onClick={() => onPick(key)} className="block w-full rounded-lg border border-bad/30 p-2 text-left hover:bg-bad-soft">
              <span className="block font-medium text-ink">{graph.nodes.find((n) => n.key === key)?.name?.trim() || key}</span>
              {list.map((m, i) => (
                <span key={i} className="block text-xs text-bad">
                  {t(m)}
                </span>
              ))}
            </button>
          ))}
        </div>
      )}
    </div>
  );
}

function StepCard({ data, selected }: NodeProps<StepNode>) {
  const t = useT();
  const Icon = kindIcon[data.node.kind] ?? ClipboardList;
  const bad = data.problems.length > 0;
  return (
    <div
      className={`w-[220px] rounded-xl border bg-surface-solid shadow-sm ${bad ? "border-bad" : "border-line"} ${selected ? "ring-2 ring-accent" : ""}`}
      title={bad ? data.problems.map((p) => t(p)).join("\n") : undefined}
    >
      {data.node.kind !== "start" && <Handle type="target" position={Position.Top} id="in" isConnectable={!data.readOnly} />}
      <div className="flex items-center gap-1.5 px-3 pt-2.5">
        <Icon className="size-3.5 shrink-0 text-accent-strong" aria-hidden />
        <span className="min-w-0 flex-1 truncate text-[10px] font-semibold uppercase tracking-wide text-accent-strong">{data.title}</span>
        {bad && <AlertTriangle className="size-3.5 shrink-0 text-bad" aria-label={t("Есть ошибки")} />}
      </div>
      <p className="truncate px-3 pt-0.5 text-sm font-semibold text-ink">{data.node.name?.trim() || data.node.key}</p>
      {data.summary && <p className="line-clamp-2 px-3 pt-0.5 text-[11px] leading-snug text-ink-3">{data.summary}</p>}
      {data.exits.length > 0 ? (
        <div className="relative mt-2 h-6 border-t border-line">
          {data.exits.map((e, i) => (
            <span
              key={e.kind}
              className={`absolute top-1 -translate-x-1/2 truncate px-0.5 text-center text-[10px] font-semibold ${e.open ? "text-bad" : toneText[e.tone]}`}
              style={{ left: exitSlot(i, data.exits.length), maxWidth: `${100 / data.exits.length}%` }}
              title={e.label}
            >
              {e.label}
            </span>
          ))}
        </div>
      ) : (
        <div className="pb-2.5" />
      )}
      {data.exits.map((e, i) => (
        <Handle
          key={e.kind}
          type="source"
          id={e.kind}
          position={Position.Bottom}
          isConnectable={!data.readOnly}
          style={{ left: exitSlot(i, data.exits.length), background: toneStroke[e.tone] }}
          title={e.label}
        />
      ))}
    </div>
  );
}

/** Выход посередине своей доли ширины карточки: у трёх выходов подписи не наезжают друг на друга. */
const exitSlot = (i: number, n: number) => `${((i + 0.5) / n) * 100}%`;

const nodeTypes = { step: StepCard };

const btn =
  "inline-flex h-9 items-center gap-2 rounded-lg border border-line bg-surface px-3 text-sm font-medium text-ink hover:bg-muted disabled:opacity-50";
const primaryBtn = "inline-flex h-9 items-center gap-2 rounded-lg bg-accent px-4 text-sm font-semibold text-white hover:bg-accent-strong disabled:opacity-50";
const dangerBtn = "inline-flex h-9 items-center gap-2 rounded-lg border border-bad/30 bg-surface px-3 text-sm font-medium text-bad hover:bg-bad-soft disabled:opacity-50";
