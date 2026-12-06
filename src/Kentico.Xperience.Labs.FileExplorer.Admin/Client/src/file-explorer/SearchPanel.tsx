import {
  Button,
  ButtonColor,
  ButtonSize,
  ButtonType,
  Checkbox,
  DateTimeInput,
  Input,
  Spinner,
  type TestId,
} from "@kentico/xperience-admin-components";
import { useEffect, useRef, useState } from "react";
import { ScanNotes } from "./DetailsPanel";
import { formatBytes, formatCount, formatDate } from "./format";
import {
  type NodeRef,
  type SearchLimits,
  type SearchRequest,
  type SearchResult,
  commandNames,
} from "./types";
import { useExplorerCommand } from "./useExplorerCommand";

export interface SearchScope extends NodeRef {
  /** Display label, e.g. "Content root/Views/Shared". */
  label: string;
  /** True when the scope is the parent folder of a selected file. */
  fromFile: boolean;
}

interface SearchPanelProps {
  /** Hidden (still mounted) while the content viewer is open. */
  hidden?: boolean;
  /** Selected folder, or the selected file's parent folder; null (nothing selected) disables search. */
  scope: SearchScope | null;
  limits: SearchLimits | null;
  OnOpenResult: (ref: NodeRef, isDirectory: boolean) => void;
  OnOpenRoot: (rootId: string) => void;
}

function parseKb(value: string): number | null {
  const trimmed = value.trim();
  if (trimmed === "") {
    return null;
  }
  const parsed = Number(trimmed);
  return Number.isFinite(parsed) ? Math.round(parsed * 1024) : -1;
}

/** Local calendar day boundary of the picked date, sent as a UTC instant. */
function dayBoundary(value: Date | null, endOfDay: boolean): string | null {
  if (!value || Number.isNaN(value.getTime())) {
    return null;
  }
  const y = value.getFullYear();
  const m = value.getMonth();
  const d = value.getDate();
  const date = endOfDay
    ? new Date(y, m, d, 23, 59, 59, 999)
    : new Date(y, m, d, 0, 0, 0, 0);
  return date.toISOString();
}

export const SearchPanel = (props: SearchPanelProps) => {
  const run = useExplorerCommand();
  const [query, setQuery] = useState("");
  const [includeSubfolders, setIncludeSubfolders] = useState(true);
  const [extensions, setExtensions] = useState("");
  const [minKb, setMinKb] = useState("");
  const [maxKb, setMaxKb] = useState("");
  const [modifiedFrom, setModifiedFrom] = useState<Date | null>(null);
  const [modifiedTo, setModifiedTo] = useState<Date | null>(null);
  const [running, setRunning] = useState(false);
  const [result, setResult] = useState<SearchResult | null>(null);
  const [failed, setFailed] = useState(false);
  const controllerRef = useRef<AbortController | null>(null);

  // Abort in-flight search on unmount. No server state: the server sees the request cancelled.
  useEffect(() => () => controllerRef.current?.abort(), []);

  const [showFilters, setShowFilters] = useState(false);
  const activeFilters = [
    extensions.trim(),
    minKb.trim(),
    maxKb.trim(),
    modifiedFrom,
    modifiedTo,
  ].filter(Boolean).length;

  const scope = props.scope;
  const disabled = scope === null;
  const maxPatternLength = props.limits?.maxPatternLength ?? 128;

  const search = () => {
    if (!scope) {
      return;
    }
    controllerRef.current?.abort();
    const controller = new AbortController();
    controllerRef.current = controller;

    const request: SearchRequest = {
      rootId: scope.rootId,
      path: scope.path,
      query,
      includeSubfolders,
      extensions: extensions
        .split(/[\s,;]+/)
        .map((e) => e.trim())
        .filter((e) => e.length > 0),
      minSize: parseKb(minKb),
      maxSize: parseKb(maxKb),
      modifiedFrom: dayBoundary(modifiedFrom, false),
      modifiedTo: dayBoundary(modifiedTo, true),
      maxResults: null,
    };

    setRunning(true);
    setFailed(false);
    run<SearchResult, SearchRequest>(commandNames.search, request, controller)
      .then((response) => {
        if (controller.signal.aborted) {
          return;
        }
        setResult(response ?? null);
        setRunning(false);
      })
      .catch(() => {
        if (!controller.signal.aborted) {
          setFailed(true);
          setRunning(false);
        }
      });
  };

  const cancel = () => {
    controllerRef.current?.abort();
    controllerRef.current = null;
    setRunning(false);
  };

  return (
    <section
      className="file-explorer__panel file-explorer__search"
      data-testid="file-explorer-search"
      hidden={props.hidden}
    >
      <form
        className="file-explorer__search-form"
        onSubmit={(e) => {
          e.preventDefault();
          search();
        }}
      >
        <div
          className="file-explorer__scope"
          data-testid="file-explorer-search-scope"
          data-state={scope ? (scope.fromFile ? "parent" : "folder") : "none"}
          data-root={scope?.rootId}
          data-path={scope?.path}
          title={scope?.label}
        >
          {scope ? (
            <span className="file-explorer__ellipsis">
              Search in <strong>{scope.label}</strong>
            </span>
          ) : (
            <span
              className="file-explorer__muted"
              data-testid="file-explorer-search-hint"
            >
              Select a folder to search
            </span>
          )}
        </div>

        <div className="file-explorer__search-row">
          <div className="file-explorer__grow">
            <Input
              placeholder="Name or pattern, e.g. *.cshtml"
              value={query}
              disabled={disabled}
              onChange={(e) => {
                setQuery(e.target.value.slice(0, maxPatternLength));
              }}
              label="Name or pattern"
              dataTestId={"file-explorer-search-input" as TestId}
            />
          </div>
          {running ? (
            <Button
              label="Cancel"
              icon="xp-times"
              color={ButtonColor.Secondary}
              onClick={cancel}
              dataTestId={"file-explorer-search-cancel" as TestId}
            />
          ) : (
            <Button
              label="Search"
              icon="xp-magnifier"
              color={ButtonColor.Primary}
              type={ButtonType.Submit}
              disabled={disabled}
              dataTestId={"file-explorer-search-submit" as TestId}
            />
          )}
        </div>

        <div className="file-explorer__search-options">
          <Checkbox
            label="Include subfolders"
            checked={includeSubfolders}
            disabled={disabled}
            onChange={(_, checked) => {
              setIncludeSubfolders(checked);
            }}
            dataTestId={"file-explorer-search-subfolders" as TestId}
          />
          <Button
            label={activeFilters > 0 ? `Filters (${activeFilters})` : "Filters"}
            icon={showFilters ? "xp-chevron-up" : "xp-chevron-down"}
            size={ButtonSize.XS}
            color={ButtonColor.Tertiary}
            onClick={() => {
              setShowFilters((s) => !s);
            }}
            dataTestId={"file-explorer-search-filters-toggle" as TestId}
          />
        </div>

        <div
          className="file-explorer__search-filters"
          data-testid="file-explorer-search-filters"
          hidden={!showFilters}
        >
          <div className="file-explorer__filter">
            <Input
              label="Extensions"
              placeholder=".cshtml, .json"
              value={extensions}
              disabled={disabled}
              onChange={(e) => {
                setExtensions(e.target.value);
              }}
              dataTestId={"file-explorer-search-extensions" as TestId}
            />
          </div>
          <div className="file-explorer__filter file-explorer__filter--narrow">
            <Input
              label="Min KB"
              type="number"
              min={0}
              value={minKb}
              disabled={disabled}
              onChange={(e) => {
                setMinKb(e.target.value);
              }}
              dataTestId={"file-explorer-search-min-kb" as TestId}
            />
          </div>
          <div className="file-explorer__filter file-explorer__filter--narrow">
            <Input
              label="Max KB"
              type="number"
              min={0}
              value={maxKb}
              disabled={disabled}
              onChange={(e) => {
                setMaxKb(e.target.value);
              }}
              dataTestId={"file-explorer-search-max-kb" as TestId}
            />
          </div>
          <div className="file-explorer__filter file-explorer__filter--date">
            <DateTimeInput
              label="Modified from"
              value={modifiedFrom}
              disabled={disabled}
              allowClear
              onChange={setModifiedFrom}
              dataTestId={"file-explorer-search-modified-from" as TestId}
            />
          </div>
          <div className="file-explorer__filter file-explorer__filter--date">
            <DateTimeInput
              label="Modified to"
              value={modifiedTo}
              disabled={disabled}
              allowClear
              onChange={setModifiedTo}
              dataTestId={"file-explorer-search-modified-to" as TestId}
            />
          </div>
        </div>
        {props.limits && (
          <p className="file-explorer__meta">
            Limits: {formatCount(props.limits.maxResults)} results, depth{" "}
            {props.limits.maxDepth},{" "}
            {formatCount(props.limits.maxEntriesScanned)} entries scanned,{" "}
            {props.limits.timeoutSeconds} s. Names only.
          </p>
        )}
      </form>

      <div
        className="file-explorer__search-status"
        data-testid="file-explorer-search-status"
        data-state={running ? "running" : result ? "done" : "idle"}
      >
        {running && (
          <span>
            <Spinner /> Searching…
          </span>
        )}
        {failed && <p className="file-explorer__error">Search failed.</p>}
        {!running && result?.error && (
          <p className="file-explorer__error">{result.error.message}</p>
        )}
        {!running && result && result.validationErrors.length > 0 && (
          <ul
            className="file-explorer__error"
            data-testid="file-explorer-search-validation"
          >
            {result.validationErrors.map((e) => (
              <li key={e.field + e.message}>{e.message}</li>
            ))}
          </ul>
        )}
      </div>

      {!running &&
        result &&
        !result.error &&
        result.validationErrors.length === 0 && (
          <div
            className="file-explorer__results"
            data-testid="file-explorer-search-results"
            data-count={result.items.length}
          >
            <p className="file-explorer__meta">
              {formatCount(result.items.length)} result(s),{" "}
              {formatCount(result.entriesScanned)} entries scanned.
            </p>
            <ScanNotes
              stoppedBy={result.stoppedBy}
              unreadable={result.unreadableFolders}
              links={result.skippedLinks}
              depthLimited={result.depthLimited}
              mounts={result.skippedMounts}
              elapsedMs={result.elapsedMs}
              OnOpenRoot={props.OnOpenRoot}
            />
            {result.items.length > 0 && (
              <table className="file-explorer__table">
                <thead>
                  <tr>
                    <th>Name / path</th>
                    <th>Size</th>
                    <th>Modified</th>
                  </tr>
                </thead>
                <tbody>
                  {result.items.map((item) => (
                    <tr
                      key={item.rootId + item.path}
                      data-testid="file-explorer-search-result"
                    >
                      <td className="file-explorer__name-cell">
                        <button
                          type="button"
                          className="file-explorer__link-button"
                          onClick={() => {
                            props.OnOpenResult(
                              { rootId: item.rootId, path: item.path },
                              item.isDirectory,
                            );
                          }}
                          data-testid="file-explorer-search-result-open"
                        >
                          {item.isDirectory ? `${item.name}/` : item.name}
                        </button>
                        <div className="file-explorer__path-cell">
                          /{item.path}
                        </div>
                      </td>
                      <td className="file-explorer__nowrap">
                        {item.isDirectory ? "—" : formatBytes(item.size)}
                      </td>
                      <td>{formatDate(item.modifiedUtc)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            )}
          </div>
        )}
    </section>
  );
};
