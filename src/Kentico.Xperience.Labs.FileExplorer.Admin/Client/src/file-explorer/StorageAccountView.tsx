import {
  Button,
  ButtonColor,
  ButtonSize,
  Checkbox,
  Spinner,
  type TestId,
} from "@kentico/xperience-admin-components";
import {
  useCallback,
  useEffect,
  useLayoutEffect,
  useRef,
  useState,
} from "react";
import { ContentViewer } from "./ContentViewer";
import {
  describeStop,
  formatBytes,
  formatCount,
  formatDate,
  formatMs,
} from "./format";
import { StorageDetailsPanel, reasonLabels } from "./StorageDetailsPanel";
import {
  type ScanState,
  type StorageSelection,
  StorageTree,
  accountNodeKey,
  itemFolder,
  itemKey,
  folderKey,
} from "./StorageTree";
import {
  type ContentLimits,
  type FilePermissions,
  type StorageAccountRequest,
  type StorageAccountResult,
  type StorageItemRef,
  type StoragePrefixGroup,
  type StorageScanRequest,
  type StorageScanResult,
  storageCommandNames,
} from "./types";
import { useExplorerCommand } from "./useExplorerCommand";

interface StorageAccountViewProps {
  /** Sent with every storage command. */
  providerId: string;
  displayName: string;
  configured: boolean;
  canViewSensitive: boolean;
  contentLimits: ContentLimits | null;
  permissions: FilePermissions;
}

/** Adds a continued scan page to the earlier result: totals summed, folder groups merged, items appended. */
function mergeScan(
  earlier: StorageScanResult,
  next: StorageScanResult,
): StorageScanResult {
  const groups = new Map<string, StoragePrefixGroup>();
  for (const g of [...earlier.groups, ...next.groups]) {
    const existing = groups.get(g.prefix);
    groups.set(
      g.prefix,
      existing
        ? {
            ...existing,
            unmappedCount: existing.unmappedCount + g.unmappedCount,
            unmappedBytes: existing.unmappedBytes + g.unmappedBytes,
            mappedCount: existing.mappedCount + g.mappedCount,
            mappedBytes: existing.mappedBytes + g.mappedBytes,
          }
        : g,
    );
  }
  return {
    ...next,
    itemsScanned: earlier.itemsScanned + next.itemsScanned,
    hiddenSkipped: earlier.hiddenSkipped + next.hiddenSkipped,
    mappedCount: earlier.mappedCount + next.mappedCount,
    mappedBytes: earlier.mappedBytes + next.mappedBytes,
    unmappedCount: earlier.unmappedCount + next.unmappedCount,
    unmappedBytes: earlier.unmappedBytes + next.unmappedBytes,
    groups: [...groups.values()].sort((a, b) =>
      a.name < b.name ? -1 : a.name > b.name ? 1 : 0,
    ),
    moreGroups: earlier.moreGroups + next.moreGroups,
    items: [...earlier.items, ...next.items],
    moreItems: earlier.moreItems + next.moreItems,
    elapsedMs: earlier.elapsedMs + next.elapsedMs,
  };
}

/** Container 'c', prefix 'a/b/' → 'c/a/b'. */
function folderLabel(container: string, prefix: string): string {
  return prefix ? `${container}/${prefix.replace(/\/$/, "")}` : container;
}

/**
 * One external storage (Azure Blob storage, S3, ...): every container, and the items no registered path maps (so the Files tab can't show them).
 * Every command carries the provider id.
 * Same layout as the Files tab: tree | scan results (or viewer) | attributes.
 * Mapped items are counted only. Unmapped items can be viewed, downloaded and deleted with the same rules as files.
 */
export const StorageAccountView = (props: StorageAccountViewProps) => {
  const run = useExplorerCommand();
  const providerId = props.providerId;
  const [account, setAccount] = useState<StorageAccountResult | null>(null);
  const [accountLoading, setAccountLoading] = useState(false);
  const [scans, setScans] = useState<Partial<Record<string, ScanState>>>({});
  const [expanded, setExpanded] = useState<Set<string>>(
    new Set([accountNodeKey]),
  );
  const [selected, setSelected] = useState<StorageSelection | null>({
    kind: "account",
  });
  const [viewing, setViewing] = useState<StorageItemRef | null>(null);
  const [pendingView, setPendingView] = useState(false);
  const [onlyUnmapped, setOnlyUnmapped] = useState(true);
  const [treeCollapsed, setTreeCollapsed] = useState(false);
  const scansRef = useRef(scans);
  useLayoutEffect(() => {
    scansRef.current = scans;
  });
  const controllers = useRef(new Map<string, AbortController>());

  const loadAccount = useCallback(() => {
    const controller = new AbortController();
    setAccountLoading(true);
    run<StorageAccountResult, StorageAccountRequest>(
      storageCommandNames.getAccount,
      { providerId },
      controller,
    )
      .then((response) => {
        if (!controller.signal.aborted) {
          setAccount(response ?? null);
          setAccountLoading(false);
        }
      })
      .catch(() => {
        if (!controller.signal.aborted) {
          setAccount(null);
          setAccountLoading(false);
        }
      });
    return controller;
  }, [run, providerId]);

  useEffect(() => {
    if (!props.configured) {
      return undefined;
    }
    // eslint-disable-next-line react-hooks/set-state-in-effect -- loading state resets when the request changes; the fetch is async and aborted on cleanup
    const controller = loadAccount();
    return () => {
      controller.abort();
    };
  }, [props.configured, loadAccount]);

  useEffect(() => {
    const running = controllers.current;
    return () => {
      running.forEach((c) => {
        c.abort();
      });
    };
  }, []);

  /** Scans one prefix. With continue, the next page is merged into the earlier result. */
  const scan = useCallback(
    (container: string, prefix: string, continueScan = false) => {
      const key = folderKey(container, prefix);
      const earlier = continueScan
        ? (scansRef.current[key]?.result ?? null)
        : null;
      controllers.current.get(key)?.abort();
      const controller = new AbortController();
      controllers.current.set(key, controller);
      setScans((prev) => ({
        ...prev,
        [key]: {
          result: earlier,
          loading: true,
          failed: false,
        },
      }));
      const request: StorageScanRequest = {
        providerId,
        container,
        prefix,
        token: earlier?.nextToken ?? null,
      };
      run<StorageScanResult, StorageScanRequest>(
        storageCommandNames.scan,
        request,
        controller,
      )
        .then((response) => {
          if (controller.signal.aborted) {
            return;
          }
          setScans((prev) => ({
            ...prev,
            [key]: {
              result:
                response && earlier && !response.error
                  ? mergeScan(earlier, response)
                  : (response ?? earlier),
              loading: false,
              failed: !response,
            },
          }));
        })
        .catch(() => {
          if (!controller.signal.aborted) {
            setScans((prev) => ({
              ...prev,
              [key]: { result: earlier, loading: false, failed: true },
            }));
          }
        });
    },
    [run, providerId],
  );

  const expand = useCallback(
    (container: string, prefix: string) => {
      const key = folderKey(container, prefix);
      setExpanded((prev) => new Set(prev).add(key));
      if (!scansRef.current[key]) {
        scan(container, prefix);
      }
    },
    [scan],
  );

  const toggle = (container: string, prefix: string, open: boolean) => {
    if (open) {
      expand(container, prefix);
    } else {
      setExpanded((prev) => {
        const next = new Set(prev);
        next.delete(folderKey(container, prefix));
        return next;
      });
    }
  };

  const select = (selection: StorageSelection) => {
    setSelected(selection);
    const sameItem =
      viewing !== null &&
      selection.kind === "item" &&
      itemKey(viewing) === itemKey(selection);
    // Viewer open and another item picked: hold the viewer column (placeholder) until its details say whether it opens,
    // so the folder list doesn't flash in between.
    setPendingView(viewing !== null && selection.kind === "item" && !sameItem);
    if (!sameItem) {
      setViewing(null);
    }
    if (selection.kind === "folder") {
      expand(selection.container, selection.prefix);
    } else if (selection.kind === "account") {
      setExpanded((prev) => new Set(prev).add(accountNodeKey));
    }
  };

  /** Drops cached scans below the folder (collapsing them) and rescans it. */
  const refreshFolder = (container: string, prefix: string) => {
    const key = folderKey(container, prefix);
    const isBelow = (k: string) => k.startsWith(key) && k !== key;
    setScans((prev) => {
      const next: Partial<Record<string, ScanState>> = {};
      for (const k of Object.keys(prev)) {
        if (!isBelow(k)) {
          next[k] = prev[k];
        }
      }
      return next;
    });
    setExpanded(
      (prev) => new Set([...prev].filter((k) => !isBelow(k)).concat(key)),
    );
    scan(container, prefix);
  };

  /** Refresh: the selected folder (or the selected item's folder); with the account selected, everything. */
  const refresh = () => {
    if (!selected || selected.kind === "account") {
      controllers.current.forEach((c) => {
        c.abort();
      });
      controllers.current.clear();
      setScans({});
      setExpanded(new Set([accountNodeKey]));
      setViewing(null);
      loadAccount();
      return;
    }
    if (selected.kind === "folder") {
      refreshFolder(selected.container, selected.prefix);
    } else {
      refreshFolder(selected.container, itemFolder(selected.name));
    }
  };

  const onDeleted = (ref: StorageItemRef) => {
    const prefix = itemFolder(ref.name);
    setViewing(null);
    setSelected({ kind: "folder", container: ref.container, prefix });
    refreshFolder(ref.container, prefix);
  };

  if (!props.configured) {
    return (
      <section
        className="file-explorer__panel"
        data-testid="file-explorer-storage"
        data-provider={providerId}
        data-state="not-configured"
      >
        <p className="file-explorer__muted">
          No account for {props.displayName} is configured in this environment,
          so there is nothing to browse here.
        </p>
      </section>
    );
  }

  const selectedFolder =
    selected?.kind === "folder"
      ? { container: selected.container, prefix: selected.prefix }
      : selected?.kind === "item"
        ? { container: selected.container, prefix: itemFolder(selected.name) }
        : null;

  return (
    <div
      className={
        treeCollapsed
          ? "file-explorer__files file-explorer__files--tree-collapsed"
          : "file-explorer__files"
      }
      data-testid="file-explorer-storage"
      data-provider={providerId}
      data-state="configured"
      data-tree={treeCollapsed ? "collapsed" : "expanded"}
    >
      <aside className="file-explorer__panel file-explorer__tree-panel">
        <header className="file-explorer__panel-header">
          <Button
            icon={treeCollapsed ? "xp-panel-left-open" : "xp-panel-left-close"}
            size={ButtonSize.XS}
            color={ButtonColor.Tertiary}
            borderless
            title={treeCollapsed ? "Expand tree" : "Collapse tree"}
            aria-label={treeCollapsed ? "Expand tree" : "Collapse tree"}
            onClick={() => {
              setTreeCollapsed((c) => !c);
            }}
            dataTestId={"file-explorer-storage-tree-toggle" as TestId}
          />
          <h3 className="file-explorer__title file-explorer__tree-only">
            Containers
          </h3>
          <span className="file-explorer__tree-only">
            <Button
              label="Refresh"
              icon="xp-rotate-right"
              size={ButtonSize.XS}
              color={ButtonColor.Tertiary}
              disabled={accountLoading}
              onClick={refresh}
              dataTestId={"file-explorer-storage-refresh" as TestId}
            />
          </span>
        </header>
        <StorageTree
          displayName={props.displayName}
          hidden={treeCollapsed}
          account={account}
          accountLoading={accountLoading}
          scans={scans}
          expanded={expanded}
          selected={selected}
          onlyUnmapped={onlyUnmapped}
          OnToggle={toggle}
          OnToggleAccount={(open) => {
            setExpanded((prev) => {
              const next = new Set(prev);
              if (open) {
                next.add(accountNodeKey);
              } else {
                next.delete(accountNodeKey);
              }
              return next;
            });
          }}
          OnSelect={select}
          OnContinue={(container, prefix) => {
            scan(container, prefix, true);
          }}
        />
      </aside>

      {/* Stays mounted under the viewer, like search in the Files tab. */}
      <section
        className="file-explorer__panel file-explorer__search"
        data-testid="file-explorer-storage-scan"
        hidden={viewing !== null || pendingView}
      >
        {selectedFolder ? (
          <ScanPanel
            container={selectedFolder.container}
            prefix={selectedFolder.prefix}
            state={
              scans[folderKey(selectedFolder.container, selectedFolder.prefix)]
            }
            onlyUnmapped={onlyUnmapped}
            OnOnlyUnmapped={setOnlyUnmapped}
            OnSelect={select}
            OnContinue={() => {
              scan(selectedFolder.container, selectedFolder.prefix, true);
            }}
          />
        ) : (
          <AccountOverview
            displayName={props.displayName}
            account={account}
            loading={accountLoading}
            OnSelect={select}
          />
        )}
      </section>

      {pendingView && !viewing && (
        <section
          className="file-explorer__panel file-explorer__viewer"
          data-testid="file-explorer-storage-viewer-pending"
        >
          <Spinner />
        </section>
      )}
      {viewing && (
        <ContentViewer
          key={itemKey(viewing)}
          target={{ rootId: viewing.container, path: viewing.name }}
          request={{
            command: storageCommandNames.readContent,
            data: { ...viewing, providerId },
          }}
          limits={props.contentLimits}
          OnClose={() => {
            setViewing(null);
          }}
        />
      )}

      <StorageDetailsPanel
        providerId={providerId}
        displayName={props.displayName}
        selected={selected}
        account={account}
        scans={scans}
        canViewSensitive={props.canViewSensitive}
        contentLimits={props.contentLimits}
        permissions={props.permissions}
        viewing={
          viewing !== null &&
          selected?.kind === "item" &&
          itemKey(viewing) === itemKey(selected)
        }
        OnView={setViewing}
        OnItemLoaded={(viewable) => {
          setPendingView(false);
          if (viewable) {
            setViewing(viewable);
          }
        }}
        OnDeleted={onDeleted}
      />
    </div>
  );
};

/** Account selected: containers and registered paths, full width. */
const AccountOverview = ({
  displayName,
  account,
  loading,
  OnSelect: onSelect,
}: {
  displayName: string;
  account: StorageAccountResult | null;
  loading: boolean;
  OnSelect: (selection: StorageSelection) => void;
}) => (
  <>
    <div className="file-explorer__scope">
      <span className="file-explorer__ellipsis">
        {displayName} account <strong>{account?.accountName ?? ""}</strong>
      </span>
    </div>
    {loading && (
      <span>
        <Spinner /> Loading…
      </span>
    )}
    {!loading && account?.error && (
      <p className="file-explorer__error">{account.error.message}</p>
    )}
    {!loading && account && !account.available && (
      <p className="file-explorer__muted">
        No account for {displayName} is configured in this environment.
      </p>
    )}
    {account?.available && !account.error && (
      <div className="file-explorer__results">
        <p className="file-explorer__meta">
          {formatCount(account.containers.length)} container(s),{" "}
          {formatCount(account.mappings.length)} registered path(s). Took{" "}
          {formatMs(account.elapsedMs)}.
          {account.containersTruncated ? " Container list cut off." : ""}
        </p>
        <p className="file-explorer__muted">
          Select a container or folder to scan it for items the Files tab
          can&apos;t show.
        </p>
        {account.unresolvedPaths.length > 0 && (
          <p
            className="file-explorer__warning"
            data-testid="file-explorer-storage-unresolved"
          >
            Item delete is off: these registered paths could not be resolved, so
            a item listed as unmapped may still be in use:{" "}
            <code>{account.unresolvedPaths.join(", ")}</code>
          </p>
        )}
        <table
          className="file-explorer__table"
          data-testid="file-explorer-storage-containers"
        >
          <thead>
            <tr>
              <th>Container</th>
              <th>Used by</th>
              <th>Modified</th>
            </tr>
          </thead>
          <tbody>
            {account.containers.map((c) => (
              <tr
                key={c.name}
                data-testid="file-explorer-storage-container"
                data-container={c.name}
                data-used={c.registeredPaths.length > 0 ? "true" : "false"}
              >
                <td className="file-explorer__name-cell">
                  {c.exists ? (
                    <button
                      type="button"
                      className="file-explorer__link-button"
                      onClick={() => {
                        onSelect({
                          kind: "folder",
                          container: c.name,
                          prefix: "",
                        });
                      }}
                    >
                      {c.name}
                    </button>
                  ) : (
                    <>
                      {c.name}{" "}
                      <span className="file-explorer__badge">Not created</span>
                    </>
                  )}
                </td>
                <td className="file-explorer__path-cell">
                  {c.registeredPaths.length > 0 ? (
                    c.registeredPaths.join(", ")
                  ) : (
                    <span className="file-explorer__badge">
                      Unused by mappings
                    </span>
                  )}
                </td>
                <td className="file-explorer__nowrap">
                  {formatDate(c.modifiedUtc)}
                </td>
              </tr>
            ))}
          </tbody>
        </table>

        <h4 className="file-explorer__subtitle file-explorer__section-title">
          Registered paths
        </h4>
        <table
          className="file-explorer__table"
          data-testid="file-explorer-storage-mappings"
        >
          <thead>
            <tr>
              <th>Path</th>
              <th>Type</th>
              <th>Container / prefix</th>
            </tr>
          </thead>
          <tbody>
            {account.mappings.map((m) => (
              <tr key={m.registeredPath}>
                <td className="file-explorer__name-cell">
                  <code>{m.registeredPath}</code>
                </td>
                <td className="file-explorer__nowrap">{m.pathType}</td>
                <td className="file-explorer__path-cell">
                  {m.container ? (
                    <code>
                      {m.container}/{m.prefix}
                    </code>
                  ) : (
                    "Not in this storage"
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    )}
  </>
);

/** Container or folder selected: totals, subfolders and the unmapped items at this level. */
const ScanPanel = ({
  container,
  prefix,
  state,
  onlyUnmapped,
  OnOnlyUnmapped: onOnlyUnmapped,
  OnSelect: onSelect,
  OnContinue: onContinue,
}: {
  container: string;
  prefix: string;
  state: ScanState | undefined;
  onlyUnmapped: boolean;
  OnOnlyUnmapped: (value: boolean) => void;
  OnSelect: (selection: StorageSelection) => void;
  OnContinue: () => void;
}) => {
  const scan = state?.result ?? null;
  const loading = !!state?.loading;
  const groups =
    scan?.groups.filter((g) => !onlyUnmapped || g.unmappedCount > 0) ?? [];
  const stop = scan ? describeStop(scan.stoppedBy) : null;

  return (
    <>
      <div
        className="file-explorer__scope"
        data-testid="file-explorer-storage-scope"
        data-container={container}
        data-prefix={prefix}
        title={folderLabel(container, prefix)}
      >
        <span className="file-explorer__ellipsis">
          Unmapped items in <strong>{folderLabel(container, prefix)}</strong>
        </span>
      </div>
      <div className="file-explorer__search-options">
        <Checkbox
          label="Only folders with unmapped items"
          checked={onlyUnmapped}
          onChange={(_, checked) => {
            onOnlyUnmapped(checked);
          }}
          dataTestId={"file-explorer-storage-only-unmapped" as TestId}
        />
      </div>
      <p className="file-explorer__meta">
        Mapped items are counted only: they are in the Files tab. Scans use the
        search limits.
      </p>

      <div
        className="file-explorer__search-status"
        data-testid="file-explorer-storage-scan-status"
        data-state={loading ? "running" : scan ? "done" : "idle"}
      >
        {loading && (
          <span>
            <Spinner /> Scanning…
          </span>
        )}
        {!loading && state?.failed && (
          <p className="file-explorer__error">Scan failed.</p>
        )}
        {!loading && scan?.error && (
          <p className="file-explorer__error">{scan.error.message}</p>
        )}
      </div>

      {scan && !scan.error && (
        <div
          className="file-explorer__results"
          data-testid="file-explorer-storage-summary"
          data-unmapped={scan.unmappedCount}
          data-mapped={scan.mappedCount}
        >
          <p className="file-explorer__meta">
            <strong>{formatCount(scan.unmappedCount)}</strong> unmapped (
            {formatBytes(scan.unmappedBytes)}), {formatCount(scan.mappedCount)}{" "}
            mapped ({formatBytes(scan.mappedBytes)}),{" "}
            {formatCount(scan.itemsScanned)} items scanned.
          </p>
          <div className="file-explorer__scan-notes">
            <span>Took {formatMs(scan.elapsedMs)}.</span>
            {scan.hiddenSkipped > 0 && (
              <span>
                {formatCount(scan.hiddenSkipped)} hidden item(s) skipped.
              </span>
            )}
            {stop && <span>{stop} Totals cover the items scanned so far.</span>}
          </div>
          {!scan.containerUsed && (
            <p className="file-explorer__warning">
              No registered path uses this container: every item in it is
              unmapped.
            </p>
          )}
          {scan.nextToken && (
            <div className="file-explorer__actions">
              <Button
                label="Continue scan"
                size={ButtonSize.S}
                color={ButtonColor.Secondary}
                disabled={loading}
                onClick={onContinue}
                dataTestId={"file-explorer-storage-continue" as TestId}
              />
            </div>
          )}

          {groups.length > 0 && (
            <>
              <h4 className="file-explorer__subtitle file-explorer__section-title">
                Folders
              </h4>
              <table
                className="file-explorer__table"
                data-testid="file-explorer-storage-groups"
              >
                <thead>
                  <tr>
                    <th>Name / path</th>
                    <th>Unmapped</th>
                    <th>Mapped</th>
                  </tr>
                </thead>
                <tbody>
                  {groups.map((g) => (
                    <tr
                      key={g.prefix}
                      data-testid="file-explorer-storage-group"
                    >
                      <td className="file-explorer__name-cell">
                        <button
                          type="button"
                          className="file-explorer__link-button"
                          onClick={() => {
                            onSelect({
                              kind: "folder",
                              container,
                              prefix: g.prefix,
                            });
                          }}
                        >
                          {g.name || "(empty)"}/
                        </button>
                        <div className="file-explorer__path-cell">
                          /{g.prefix}
                        </div>
                      </td>
                      <td className="file-explorer__nowrap">
                        {formatCount(g.unmappedCount)} ·{" "}
                        {formatBytes(g.unmappedBytes)}
                      </td>
                      <td className="file-explorer__nowrap file-explorer__muted">
                        {formatCount(g.mappedCount)} ·{" "}
                        {formatBytes(g.mappedBytes)}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </>
          )}
          {scan.moreGroups > 0 && (
            <p className="file-explorer__meta">
              {formatCount(scan.moreGroups)} items in further folders are not
              grouped (folder limit).
            </p>
          )}

          <h4 className="file-explorer__subtitle file-explorer__section-title">
            Unmapped items at this level
          </h4>
          {scan.items.length > 0 ? (
            <table
              className="file-explorer__table"
              data-testid="file-explorer-storage-items"
            >
              <thead>
                <tr>
                  <th>Name / path</th>
                  <th>Size</th>
                  <th>Modified</th>
                </tr>
              </thead>
              <tbody>
                {scan.items.map((b) => (
                  <tr
                    key={b.name}
                    data-testid="file-explorer-storage-item"
                    data-reason={b.reason}
                  >
                    <td className="file-explorer__name-cell">
                      <button
                        type="button"
                        className="file-explorer__link-button"
                        title={reasonLabels[b.reason]}
                        onClick={() => {
                          onSelect({ kind: "item", container, name: b.name });
                        }}
                      >
                        {b.name.substring(prefix.length)}
                      </button>
                      <div className="file-explorer__path-cell">/{b.name}</div>
                    </td>
                    <td className="file-explorer__nowrap">
                      {formatBytes(b.size)}
                    </td>
                    <td>{formatDate(b.modifiedUtc)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          ) : (
            <p className="file-explorer__muted">None.</p>
          )}
          {scan.moreItems > 0 && (
            <p className="file-explorer__meta">
              {formatCount(scan.moreItems)} more unmapped items at this level
              are not listed (page size limit).
            </p>
          )}
        </div>
      )}
    </>
  );
};
