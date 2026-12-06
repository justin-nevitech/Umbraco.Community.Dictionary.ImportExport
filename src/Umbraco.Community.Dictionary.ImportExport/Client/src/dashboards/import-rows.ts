import type {
  DictionaryImportAction,
  DictionaryImportApplyItem,
  DictionaryImportApplyResult,
  DictionaryImportPlanItem,
} from "../api/index.js";

/** Items sent to the server per apply request (an HTTP grouping only: each item is still saved on its own). */
export const APPLY_BATCH_SIZE = 25;

export type ImportOutcome = "planned" | "pending" | "succeeded" | "failed" | "skipped" | "unchanged" | "error";

/** One row of the results table: a planned item and, once applied, what happened to it. */
export interface ImportRow {
  item: DictionaryImportPlanItem;
  outcome: ImportOutcome;
  message?: string | null;
}

const ACTIONABLE: ReadonlyArray<DictionaryImportAction> = ["Add", "Update", "Move", "Delete"];

export const isActionable = (action: DictionaryImportAction) => ACTIONABLE.includes(action);

/** The starting outcome of a planned item, before anything is applied. */
export function plannedOutcome(item: DictionaryImportPlanItem): ImportOutcome {
  switch (item.action) {
    case "Unchanged":
      return "unchanged";
    case "Skipped":
      return "skipped";
    case "Error":
      return "error";
    default:
      return "planned";
  }
}

export function toApplyItem(item: DictionaryImportPlanItem): DictionaryImportApplyItem {
  return {
    key: item.key,
    action: item.action,
    parentKey: item.parentKey ?? null,
    values: Object.fromEntries(item.changes.map((c) => [c.isoCode, c.newValue])),
  };
}

export function toOutcome(result: DictionaryImportApplyResult): ImportOutcome {
  switch (result.status) {
    case "Succeeded":
      return "succeeded";
    case "Skipped":
      return "skipped";
    default:
      return "failed";
  }
}

export function chunk<T>(items: ReadonlyArray<T>, size: number): T[][] {
  const chunks: T[][] = [];
  for (let i = 0; i < items.length; i += size) {
    chunks.push(items.slice(i, i + size));
  }
  return chunks;
}

/** Counts of the final outcomes, for the summary after applying. */
export function countOutcomes(rows: ReadonlyArray<ImportRow>) {
  const succeeded = (action: DictionaryImportAction) =>
    rows.filter((r) => r.outcome === "succeeded" && r.item.action === action).length;

  return {
    add: succeeded("Add"),
    update: succeeded("Update"),
    move: succeeded("Move"),
    delete: succeeded("Delete"),
    unchanged: rows.filter((r) => r.outcome === "unchanged").length,
    skipped: rows.filter((r) => r.outcome === "skipped").length,
    failed: rows.filter((r) => r.outcome === "failed" || r.outcome === "error").length,
  };
}

function csvField(value: string | number | null | undefined): string {
  const text = value === null || value === undefined ? "" : String(value);
  return /[",\r\n]/.test(text) || /^\s|\s$/.test(text) ? `"${text.replace(/"/g, '""')}"` : text;
}

/** The results table as CSV (UTF-8 with BOM, so spreadsheets read accents correctly). */
export function resultsToCsv(rows: ReadonlyArray<ImportRow>): Blob {
  const lines = [["Row", "Key", "Action", "Outcome", "Parent", "Previous parent", "Changes", "Message"].join(",")];
  for (const { item, outcome, message } of rows) {
    const changes = item.changes.map((c) => `${c.isoCode}: ${c.oldValue} → ${c.newValue}`).join("\n");
    lines.push(
      [item.row, item.key, item.action, outcome, item.parentKey, item.previousParentKey, changes, message ?? item.message]
        .map(csvField)
        .join(","),
    );
  }

  return new Blob(["﻿" + lines.join("\r\n") + "\r\n"], { type: "text/csv;charset=utf-8" });
}

export function saveBlob(blob: Blob, fileName: string) {
  const url = URL.createObjectURL(blob);
  const link = document.createElement("a");
  link.href = url;
  link.download = fileName;
  // Otherwise the back office's router treats the click as navigation (a blob URL has the page's origin).
  link.dataset.routerSlot = "disabled";
  document.body.appendChild(link);
  link.click();
  link.remove();
  setTimeout(() => URL.revokeObjectURL(url), 0);
}
