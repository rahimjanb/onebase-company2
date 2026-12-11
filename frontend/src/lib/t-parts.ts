import type { T } from "@/i18n/core";

/** Текст сервера из нескольких частей через разделитель («A; B») — каждая часть переводится по словарю отдельно. */
export const tParts = (t: T, text: string, separator: string) => text.split(separator).map((part) => t(part)).join(separator);
