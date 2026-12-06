import { css, customElement, html, nothing, repeat, state } from "@umbraco-cms/backoffice/external/lit";
import { UmbLitElement } from "@umbraco-cms/backoffice/lit-element";
import { UmbTextStyles } from "@umbraco-cms/backoffice/style";
import { tryExecute } from "@umbraco-cms/backoffice/resources";
import { umbConfirmModal } from "@umbraco-cms/backoffice/modal";
import type { UUIFileDropzoneElement, UUIFileDropzoneEvent } from "@umbraco-cms/backoffice/external/uui";
import { getExport, getLanguages, postAnalyse, postApply } from "../api/index.js";
import type {
  AnalyseErrorResponseModel,
  AnalyseResponseModel,
  DictionaryCsvError,
  DictionaryImportAction,
  DictionaryImportPlanItem,
  LanguageResponseModel,
} from "../api/index.js";
import {
  APPLY_BATCH_SIZE,
  chunk,
  countOutcomes,
  isActionable,
  plannedOutcome,
  resultsToCsv,
  saveBlob,
  toApplyItem,
  toOutcome,
  type ImportOutcome,
  type ImportRow,
} from "./import-rows.js";

const MAX_FILE_MB = 10;
const MAX_ROWS = 20000;
const PAGE_SIZE = 100;

type Phase = "idle" | "analysing" | "analysed" | "applying" | "applied";
type Filter = "all" | DictionaryImportAction | "Failed";

const FILTERS: ReadonlyArray<Filter> = ["all", "Add", "Update", "Move", "Unchanged", "Delete", "Skipped", "Error", "Failed"];

@customElement("dictionary-import-export-dashboard")
export class DictionaryImportExportDashboardElement extends UmbLitElement {
  @state() private _languages: LanguageResponseModel[] = [];
  @state() private _downloading = false;
  @state() private _file?: File;
  @state() private _dryRun = true;
  @state() private _deleteMissing = false;
  @state() private _blankClears = false;
  @state() private _phase: Phase = "idle";
  @state() private _fileErrors: DictionaryCsvError[] = [];
  @state() private _plan?: AnalyseResponseModel;
  @state() private _planWasDryRun = true;
  @state() private _rows: ImportRow[] = [];
  @state() private _done = 0;
  @state() private _total = 0;
  @state() private _filter: Filter = "all";
  @state() private _page = 1;
  @state() private _showInstructions = false;

  override connectedCallback() {
    super.connectedCallback();
    this.#loadLanguages();
  }

  async #loadLanguages() {
    const { data } = await tryExecute(this, getLanguages());
    this._languages = data ?? [];
  }

  get #busy() {
    return this._phase === "analysing" || this._phase === "applying";
  }

  // ---- Download ----

  async #download() {
    this._downloading = true;
    try {
      const { data, response, error } = await tryExecute(this, getExport({ parseAs: "blob" }));
      if (error || !data) {
        return;
      }

      const disposition = response?.headers.get("content-disposition") ?? "";
      const fileName = /filename="?([^";]+)"?/i.exec(disposition)?.[1] ?? "dictionary.csv";
      saveBlob(data instanceof Blob ? data : new Blob([data as BlobPart], { type: "text/csv" }), fileName);
    } finally {
      this._downloading = false;
    }
  }

  // ---- Upload and analyse ----

  #onFileChange(e: UUIFileDropzoneEvent) {
    const file = e.detail.files[0];
    if (file) {
      this.#setFile(file);
    }
  }

  #setFile(file?: File) {
    this._file = file;
    this.#resetResults();
  }

  #resetResults() {
    this._phase = "idle";
    this._fileErrors = [];
    this._plan = undefined;
    this._rows = [];
    this._done = 0;
    this._total = 0;
    this._filter = "all";
    this._page = 1;
  }

  #browse() {
    this.shadowRoot?.querySelector<UUIFileDropzoneElement>("#dropzone")?.browse();
  }

  async #analyse() {
    if (!this._file) {
      return;
    }

    this.#resetResults();
    this._phase = "analysing";

    try {
      // Not through tryExecute: a 400 carries the file's validation errors, shown inline rather than as a notification.
      const { data, error } = await postAnalyse({
        body: { File: this._file, DeleteMissing: this._deleteMissing, BlankClears: this._blankClears },
        throwOnError: false,
      });

      if (data) {
        this._plan = data;
        this._planWasDryRun = this._dryRun;
        this._rows = data.items.map((item) => ({ item, outcome: plannedOutcome(item) }));
        this._phase = "analysed";
        this.#revealResult("#summary", "#apply");
        return;
      }

      const errors = (error as AnalyseErrorResponseModel | undefined)?.csvErrors;
      this._fileErrors = errors?.length
        ? errors
        : [{ code: "MalformedCsv", message: this.localize.term("dictionaryImportExport_analyseFailed") }];
    } catch {
      this._fileErrors = [{ code: "MalformedCsv", message: this.localize.term("dictionaryImportExport_analyseFailed") }];
    }

    this._phase = "idle";
    this.#revealResult("#file-errors");
  }

  /**
   * Scrolls the analysis result into view (it's below the upload form, often off screen) and
   * focuses its primary action, if any.
   */
  async #revealResult(selector: string, focusSelector?: string) {
    await this.updateComplete;
    const target = this.shadowRoot?.querySelector<HTMLElement>(selector);
    if (!target) {
      return;
    }

    const reduceMotion = window.matchMedia("(prefers-reduced-motion: reduce)").matches;
    target.scrollIntoView({ behavior: reduceMotion ? "auto" : "smooth", block: "start" });
    if (focusSelector) {
      this.shadowRoot?.querySelector<HTMLElement>(focusSelector)?.focus({ preventScroll: true });
    }
  }

  // ---- Apply ----

  async #apply() {
    if (!this._plan) {
      return;
    }

    const deletes = this._plan.summary.delete;
    if (deletes > 0) {
      try {
        await umbConfirmModal(this, {
          headline: this.localize.term("dictionaryImportExport_confirmDeleteHeadline"),
          content: this.localize.term("dictionaryImportExport_confirmDeleteContent", deletes),
          color: "danger",
          confirmLabel: this.localize.term("dictionaryImportExport_confirmDeleteButton"),
        });
      } catch {
        return; // Cancelled.
      }
    }

    const actionable = this._rows.filter((r) => isActionable(r.item.action));
    this._rows = this._rows.map((r) => (isActionable(r.item.action) ? { ...r, outcome: "pending" } : r));
    this._done = 0;
    this._total = actionable.length;
    this._phase = "applying";

    // Rows are updated by index into a copy, so each batch re-renders once.
    const indexByItem = new Map(this._rows.map((r, i) => [r.item, i]));

    for (const batch of chunk(actionable, APPLY_BATCH_SIZE)) {
      const rows = [...this._rows];
      const { data, error } = await tryExecute(this, postApply({ body: { items: batch.map((r) => toApplyItem(r.item)) } }), {
        disableNotifications: true,
      });

      batch.forEach((row, i) => {
        const result = data?.results[i];
        const index = indexByItem.get(row.item)!;
        rows[index] = result
          ? { ...rows[index], outcome: toOutcome(result), message: result.message }
          : {
              ...rows[index],
              outcome: "failed",
              message: `${this.localize.term("dictionaryImportExport_requestFailed")}: ${error?.message ?? ""}`.trim(),
            };
      });

      this._rows = rows;
      this._done += batch.length;
    }

    this._phase = "applied";
  }

  // ---- Results ----

  #filteredRows() {
    switch (this._filter) {
      case "all":
        return this._rows;
      case "Failed":
        return this._rows.filter((r) => r.outcome === "failed" || r.outcome === "error");
      default:
        return this._rows.filter((r) => r.item.action === this._filter);
    }
  }

  #downloadResults() {
    saveBlob(resultsToCsv(this.#filteredRows()), "dictionary-import-results.csv");
  }

  // ---- Rendering ----

  override render() {
    return html`
      ${this.#renderInstructions()}
      <div class="columns">${this.#renderDownload()} ${this.#renderUpload()}</div>
      ${this.#renderFileErrors()} ${this.#renderSummary()} ${this.#renderResults()}
    `;
  }

  #renderInstructions() {
    const t = (key: string, ...args: unknown[]) => this.localize.term(`dictionaryImportExport_${key}`, ...args);
    return html`
      <uui-box id="instructions" headline=${t("instructionsHeadline")}>
        <uui-button
          id="toggle-instructions"
          slot="header-actions"
          look="secondary"
          compact
          aria-expanded=${this._showInstructions ? "true" : "false"}
          aria-controls="instructions-details"
          label=${this._showInstructions ? t("hideInstructions") : t("showInstructions")}
          @click=${() => (this._showInstructions = !this._showInstructions)}></uui-button>
        <p>${t("instructionsIntro")}</p>
        <div id="instructions-details" ?hidden=${!this._showInstructions}>
          <h4>${t("columnsHeadline")}</h4>
          <table class="columns-table">
            <thead>
              <tr>
                <th>${t("columnHeader")}</th>
                <th>${t("columnContent")}</th>
              </tr>
            </thead>
            <tbody>
              <tr>
                <td><code>Key</code></td>
                <td>${t("columnKey")}</td>
              </tr>
              <tr>
                <td><code>Parent</code></td>
                <td>${t("columnParent")}</td>
              </tr>
              <tr>
                <td>${this._languages.map((l, i) => html`${i > 0 ? ", " : nothing}<code>${l.isoCode}</code>`)}</td>
                <td>
                  ${t("columnLanguage")}
                  ${this._languages.length
                    ? html`<ul class="languages">
                        ${this._languages.map(
                          (l) => html`<li>
                            <code>${l.isoCode}</code> ${l.name}${l.isDefault ? html` <em>(${t("defaultLanguage")})</em>` : nothing}
                          </li>`,
                        )}
                      </ul>`
                    : html`<em>${t("noLanguages")}</em>`}
                </td>
              </tr>
            </tbody>
          </table>
          <h4>${t("rulesHeadline")}</h4>
          <ul>
            <li>${t("ruleHeaders")}</li>
            <li>${t("ruleBlank")}</li>
            <li>${t("ruleHierarchy")}</li>
            <li>${t("ruleKeys")}</li>
            <li>${t("ruleLimits", MAX_FILE_MB, MAX_ROWS.toLocaleString())}</li>
          </ul>
          <h4>${t("excelHeadline")}</h4>
          <ul>
            <li>${t("excelSave")}</li>
            <li>${t("excelLineBreaks")}</li>
          </ul>
        </div>
      </uui-box>
    `;
  }

  #renderDownload() {
    return html`
      <uui-box headline=${this.localize.term("dictionaryImportExport_downloadHeadline")}>
        <p>${this.localize.term("dictionaryImportExport_downloadDescription")}</p>
        <uui-button
          id="download"
          look="primary"
          label=${this.localize.term("dictionaryImportExport_downloadButton")}
          .state=${this._downloading ? "waiting" : undefined}
          ?disabled=${this._downloading}
          @click=${this.#download}></uui-button>
      </uui-box>
    `;
  }

  #renderUpload() {
    const t = (key: string) => this.localize.term(`dictionaryImportExport_${key}`);
    return html`
      <uui-box headline=${t("uploadHeadline")}>
        <uui-file-dropzone
          id="dropzone"
          accept=".csv"
          label=${t("chooseFile")}
          @change=${this.#onFileChange}>
          ${this._file
            ? html`<div class="selected-file">
                <uui-icon name="icon-document"></uui-icon>
                <span id="file-name">${this._file.name}</span>
                <uui-button
                  compact
                  label=${t("removeFile")}
                  ?disabled=${this.#busy}
                  @click=${() => this.#setFile(undefined)}>
                  <uui-icon name="icon-delete"></uui-icon>
                </uui-button>
              </div>`
            : html`<span>${t("dropFile")}</span>
                <uui-button compact look="placeholder" label=${t("browse")} @click=${this.#browse}></uui-button>`}
        </uui-file-dropzone>

        <div class="options">
          <uui-toggle
            id="dry-run"
            label=${t("dryRun")}
            ?checked=${this._dryRun}
            ?disabled=${this.#busy}
            @change=${(e: Event) => (this._dryRun = (e.target as HTMLInputElement).checked)}></uui-toggle>
          <small>${t("dryRunDescription")}</small>

          <uui-toggle
            id="delete-missing"
            label=${t("deleteMissing")}
            ?checked=${this._deleteMissing}
            ?disabled=${this.#busy}
            @change=${(e: Event) => (this._deleteMissing = (e.target as HTMLInputElement).checked)}></uui-toggle>
          ${this._deleteMissing ? html`<div class="warning" id="delete-warning">${t("deleteMissingWarning")}</div>` : nothing}

          <uui-toggle
            id="blank-clears"
            label=${t("blankClears")}
            ?checked=${this._blankClears}
            ?disabled=${this.#busy}
            @change=${(e: Event) => (this._blankClears = (e.target as HTMLInputElement).checked)}></uui-toggle>
          ${this._blankClears ? html`<div class="warning" id="blank-warning">${t("blankClearsWarning")}</div>` : nothing}
        </div>

        <uui-button
          id="analyse"
          look="primary"
          label=${this._phase === "analysing" ? t("analysing") : t("analyseButton")}
          .state=${this._phase === "analysing" ? "waiting" : undefined}
          ?disabled=${!this._file || this.#busy}
          @click=${this.#analyse}></uui-button>
      </uui-box>
    `;
  }

  #renderFileErrors() {
    if (!this._fileErrors.length) {
      return nothing;
    }

    return html`
      <uui-box id="file-errors" class="errors" headline=${this.localize.term("dictionaryImportExport_fileRejected")}>
        <ul>
          ${this._fileErrors.map(
            (e) => html`<li data-code=${e.code}>
              ${e.row ? html`<strong>${this.localize.term("dictionaryImportExport_rowPrefix", e.row)}</strong> ` : nothing}${e.message}
            </li>`,
          )}
        </ul>
      </uui-box>
    `;
  }

  #renderSummary() {
    if (!this._plan) {
      return nothing;
    }

    const t = (key: string, ...args: unknown[]) => this.localize.term(`dictionaryImportExport_${key}`, ...args);
    const s = this._plan.summary;
    const actionable = s.add + s.update + s.move + s.delete;
    const applied = this._phase === "applying" || this._phase === "applied";
    const counts = applied
      ? (() => {
          const c = countOutcomes(this._rows);
          return [
            ["add", t("countAdd"), c.add],
            ["update", t("countUpdate"), c.update],
            ["move", t("countMove"), c.move],
            ["delete", t("countDelete"), c.delete],
            ["unchanged", t("countUnchanged"), c.unchanged],
            ["skipped", t("countSkipped"), c.skipped],
            ["failed", t("countFailed"), c.failed],
          ] as const;
        })()
      : ([
          ["add", t("planAdd"), s.add],
          ["update", t("planUpdate"), s.update],
          ["move", t("planMove"), s.move],
          ["delete", t("planDelete"), s.delete],
          ["unchanged", t("countUnchanged"), s.unchanged],
          ["skipped", t("countSkipped"), s.skipped],
          ["error", t("countError"), s.error],
        ] as const);

    return html`
      <uui-box id="summary" headline=${this._phase === "applied" ? t("applyComplete") : t("summaryHeadline")}>
        <div class="counts">
          ${counts.map(
            ([id, label, count]) => html`<div class="count" data-count=${id}>
              <span class="count-value">${count}</span><span class="count-label">${label}</span>
            </div>`,
          )}
        </div>

        ${this._phase === "applying" || this._phase === "applied"
          ? html`<div class="progress">
              <uui-progress-bar
                id="progress"
                .progress=${this._total ? (this._done / this._total) * 100 : 100}
                label=${t("applying")}></uui-progress-bar>
              <span id="progress-text">${t("progress", this._done, this._total)}</span>
            </div>`
          : nothing}
        ${this._phase === "analysed"
          ? this._planWasDryRun
            ? html`<p id="dry-run-notice" class="notice">${t("dryRunNotice")}</p>`
            : actionable === 0
              ? html`<p class="notice">${t("nothingToApply")}</p>`
              : html`<uui-button id="apply" look="primary" color=${s.delete > 0 ? "danger" : "positive"} label=${t("applyButton")} @click=${this.#apply}></uui-button>`
          : nothing}
      </uui-box>
    `;
  }

  #renderResults() {
    if (!this._plan) {
      return nothing;
    }

    const t = (key: string, ...args: unknown[]) => this.localize.term(`dictionaryImportExport_${key}`, ...args);
    const rows = this.#filteredRows();
    const pages = Math.max(1, Math.ceil(rows.length / PAGE_SIZE));
    const page = Math.min(this._page, pages);
    const visible = rows.slice((page - 1) * PAGE_SIZE, page * PAGE_SIZE);

    return html`
      <uui-box id="results" headline=${t("resultsHeadline")}>
        <div class="results-toolbar" slot="header-actions">
          <uui-select
            id="filter"
            label=${t("filter")}
            .options=${FILTERS.map((f) => ({
              name: f === "all" ? t("filterAll") : f === "Failed" ? t("countFailed") : t(`action${f}`),
              value: f,
              selected: f === this._filter,
            }))}
            @change=${(e: Event) => {
              this._filter = (e.target as HTMLSelectElement).value as Filter;
              this._page = 1;
            }}></uui-select>
          <uui-button
            id="download-results"
            look="secondary"
            compact
            label=${t("downloadResults")}
            ?disabled=${this._phase === "applying"}
            @click=${this.#downloadResults}></uui-button>
        </div>

        ${visible.length
          ? html`<uui-table>
              <uui-table-head>
                <uui-table-head-cell class="row-cell">${t("columnRow")}</uui-table-head-cell>
                <uui-table-head-cell>Key</uui-table-head-cell>
                <uui-table-head-cell>${t("columnAction")}</uui-table-head-cell>
                <uui-table-head-cell>${t("columnOutcome")}</uui-table-head-cell>
                <uui-table-head-cell>${t("columnDetails")}</uui-table-head-cell>
              </uui-table-head>
              ${repeat(
                visible,
                (r) => r.item,
                (r) => this.#renderRow(r),
              )}
            </uui-table>`
          : html`<p>${t("noRows")}</p>`}
        ${pages > 1
          ? html`<uui-pagination
              .total=${pages}
              .current=${page}
              @change=${(e: Event) => (this._page = (e.target as unknown as { current: number }).current)}></uui-pagination>`
          : nothing}
      </uui-box>
    `;
  }

  #renderRow({ item, outcome, message }: ImportRow) {
    const t = (key: string, ...args: unknown[]) => this.localize.term(`dictionaryImportExport_${key}`, ...args);
    const root = t("root");
    const details = message ?? item.message;

    return html`
      <uui-table-row data-key=${item.key} data-action=${item.action} data-outcome=${outcome}>
        <uui-table-cell class="row-cell">${item.row ?? ""}</uui-table-cell>
        <uui-table-cell><code>${item.key}</code></uui-table-cell>
        <uui-table-cell><uui-tag look="secondary" color=${this.#actionColour(item.action)}>${t(`action${item.action}`)}</uui-tag></uui-table-cell>
        <uui-table-cell><uui-tag look="primary" color=${this.#outcomeColour(outcome)}>${t(`outcome${outcome[0].toUpperCase()}${outcome.slice(1)}`)}</uui-tag></uui-table-cell>
        <uui-table-cell class="details">
          ${item.action === "Move" ? html`<div>${t("parentChange", item.previousParentKey ?? root, item.parentKey ?? root)}</div>` : nothing}
          ${item.action === "Add" && item.parentKey ? html`<div>${t("parentNew", item.parentKey)}</div>` : nothing}
          ${item.changes.map((c) => this.#renderChange(item, c))}
          ${details ? html`<div class="message">${details}</div>` : nothing}
        </uui-table-cell>
      </uui-table-row>
    `;
  }

  #renderChange(item: DictionaryImportPlanItem, change: DictionaryImportPlanItem["changes"][number]) {
    const blank = this.localize.term("dictionaryImportExport_blank");
    return html`<div class="change">
      <code>${change.isoCode}</code>
      ${item.action === "Add"
        ? html`<span class="new">${change.newValue}</span>`
        : html`<span class="old">${change.oldValue || blank}</span> → <span class="new">${change.newValue || blank}</span>`}
    </div>`;
  }

  #actionColour(action: DictionaryImportAction) {
    switch (action) {
      case "Add":
        return "positive";
      case "Delete":
      case "Error":
        return "danger";
      case "Move":
      case "Skipped":
        return "warning";
      default:
        return "default";
    }
  }

  #outcomeColour(outcome: ImportOutcome) {
    switch (outcome) {
      case "succeeded":
        return "positive";
      case "failed":
      case "error":
        return "danger";
      case "skipped":
        return "warning";
      default:
        return "default";
    }
  }

  static override styles = [
    UmbTextStyles,
    css`
      :host {
        display: flex;
        flex-direction: column;
        gap: var(--uui-size-layout-1);
        padding: var(--uui-size-layout-1);
      }

      .columns {
        display: grid;
        grid-template-columns: minmax(0, 1fr) minmax(0, 2fr);
        gap: var(--uui-size-layout-1);
        align-items: start;
      }

      @media (max-width: 1000px) {
        .columns {
          grid-template-columns: minmax(0, 1fr);
        }
      }

      .columns-table {
        border-collapse: collapse;
        width: 100%;
      }

      .columns-table th,
      .columns-table td {
        text-align: left;
        vertical-align: top;
        padding: var(--uui-size-space-2) var(--uui-size-space-3);
        border-bottom: 1px solid var(--uui-color-border);
      }

      .languages {
        margin: var(--uui-size-space-2) 0 0;
      }

      uui-file-dropzone {
        display: flex;
        align-items: center;
        justify-content: center;
        gap: var(--uui-size-space-3);
        min-height: 80px;
        padding: var(--uui-size-space-4);
        border: 1px dashed var(--uui-color-border-emphasis);
        border-radius: var(--uui-border-radius);
      }

      .selected-file {
        display: flex;
        align-items: center;
        gap: var(--uui-size-space-3);
      }

      .options {
        display: flex;
        flex-direction: column;
        gap: var(--uui-size-space-2);
        margin: var(--uui-size-space-5) 0;
      }

      .options small {
        color: var(--uui-color-text-alt);
        margin: 0 0 var(--uui-size-space-3);
      }

      .warning {
        padding: var(--uui-size-space-3) var(--uui-size-space-4);
        border-left: 4px solid var(--uui-color-warning-standalone);
        background: var(--uui-color-warning);
        color: var(--uui-color-warning-contrast);
        margin-bottom: var(--uui-size-space-3);
      }

      .errors {
        --uui-box-header-color: var(--uui-color-danger);
      }

      .errors li {
        margin-bottom: var(--uui-size-space-2);
      }

      .counts {
        display: flex;
        flex-wrap: wrap;
        gap: var(--uui-size-space-5);
        margin-bottom: var(--uui-size-space-4);
      }

      .count {
        display: flex;
        flex-direction: column;
        min-width: 80px;
      }

      .count-value {
        font-size: var(--uui-type-h3-size);
        font-weight: 700;
      }

      .count-label {
        color: var(--uui-color-text-alt);
      }

      .progress {
        display: flex;
        align-items: center;
        gap: var(--uui-size-space-4);
        margin-bottom: var(--uui-size-space-4);
      }

      .progress uui-progress-bar {
        flex: 1;
      }

      .notice {
        color: var(--uui-color-text-alt);
      }

      .results-toolbar {
        display: flex;
        align-items: center;
        gap: var(--uui-size-space-3);
      }

      .row-cell {
        width: 60px;
      }

      .details {
        word-break: break-word;
      }

      .change {
        display: flex;
        gap: var(--uui-size-space-2);
        align-items: baseline;
      }

      /* Values keep their line breaks and spaces. */
      .change .old,
      .change .new {
        white-space: pre-wrap;
      }

      .change .old {
        text-decoration: line-through;
        color: var(--uui-color-text-alt);
      }

      .message {
        color: var(--uui-color-text-alt);
      }

      uui-pagination {
        margin-top: var(--uui-size-space-4);
      }
    `,
  ];
}

export default DictionaryImportExportDashboardElement;

declare global {
  interface HTMLElementTagNameMap {
    "dictionary-import-export-dashboard": DictionaryImportExportDashboardElement;
  }
}
