"use client";

import dynamic from "next/dynamic";
import { useT } from "@/i18n/client";
import type { ProcessEditorProps } from "./ProcessEditor";

function Loading() {
  const t = useT();
  return <p className="py-16 text-center text-sm text-ink-3">{t("Загружаем конструктор процесса…")}</p>;
}

/** Конструктор грузится только в браузере (холст схемы меряет экран) и отдельным куском — остальные страницы настроек его не тянут. */
const Editor = dynamic(() => import("./ProcessEditor"), { ssr: false, loading: () => <Loading /> });

export function ProcessEditorLoader(props: ProcessEditorProps) {
  return <Editor {...props} />;
}
