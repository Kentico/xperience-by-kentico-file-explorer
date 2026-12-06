import {
  Button,
  ButtonColor,
  ButtonSize,
  Spinner,
  type TestId,
} from "@kentico/xperience-admin-components";
import type React from "react";
import { useEffect, useLayoutEffect, useRef, useState } from "react";
import { FileActions } from "./FileActions";
import { formatBytes, formatCount, formatDate, formatMs } from "./format";
import type { ScanState, StorageSelection } from "./StorageTree";
import {
  type ItemReason,
  type ContentLimits,
  type FilePermissions,
  type StorageAccountResult,
  type StorageItemDetails,
  type StorageItemDetailsResult,
  type StorageItemRef,
  type StorageItemRequest,
  storageCommandNames,
} from "./types";
import { useExplorerCommand } from "./useExplorerCommand";

export const reasonLabels: Record<ItemReason, string> = {
  mapped: "Mapped (in the Files tab)",
  unusedContainer: "Container not used by any mapping",
  noMapping: "No mapping covers this prefix",
  shadowed: "Under a mapping, but a more specific mapping is served elsewhere",
  notAddressable:
    "Under a mapping, but CMS.IO can't address the name (upper case or separators)",
};

const Row = ({
  label,
  value,
  testId,
}: {
  label: string;
  value: React.ReactNode;
  testId?: string;
}) => (
  <>
    <dt>{label}</dt>
    <dd data-testid={testId}>{value}</dd>
  </>
);

interface StorageDetailsPanelProps {
  /** Sent with every item command. */
  providerId: string;
  displayName: string;
  selected: StorageSelection | null;
  account: StorageAccountResult | null;
  scans: Partial<Record<string, ScanState>>;
  canViewSensitive: boolean;
  contentLimits: ContentLimits | null;
  permissions: FilePermissions;
  /** True while the viewer shows the selected item. */
  viewing: boolean;
  OnView: (ref: StorageItemRef) => void;
  /** The selected item's details loaded: the item to open in the viewer, or null when it doesn't open on selection. */
  OnItemLoaded: (viewable: StorageItemRef | null) => void;
  OnDeleted: (ref: StorageItemRef) => void;
}

const Panel = ({
  state,
  children,
}: {
  state: string;
  children: React.ReactNode;
}) => (
  <section
    className="file-explorer__panel file-explorer__details"
    data-testid="file-explorer-storage-details"
    data-state={state}
  >
    {children}
  </section>
);

/** Attributes of the selected account, container, folder or item, like the Files tab's details panel. */
export const StorageDetailsPanel = (props: StorageDetailsPanelProps) => {
  const selected = props.selected;
  if (!selected) {
    return (
      <Panel state="empty">
        <p className="file-explorer__muted">
          Select a container, folder or item to see its attributes.
        </p>
      </Panel>
    );
  }
  if (selected.kind === "account") {
    return (
      <AccountDetails displayName={props.displayName} account={props.account} />
    );
  }
  if (selected.kind === "folder") {
    return (
      <FolderDetails
        container={selected.container}
        prefix={selected.prefix}
        account={props.account}
        scan={props.scans[`${selected.container}|${selected.prefix}`]}
      />
    );
  }
  return (
    <ItemDetails
      providerId={props.providerId}
      displayName={props.displayName}
      item={{ container: selected.container, name: selected.name }}
      canViewSensitive={props.canViewSensitive}
      contentLimits={props.contentLimits}
      permissions={props.permissions}
      viewing={props.viewing}
      OnView={props.OnView}
      OnLoaded={props.OnItemLoaded}
      OnDeleted={props.OnDeleted}
    />
  );
};

const AccountDetails = ({
  displayName,
  account,
}: {
  displayName: string;
  account: StorageAccountResult | null;
}) => {
  if (!account) {
    return (
      <Panel state="loading">
        <Spinner />
      </Panel>
    );
  }
  const unused = account.containers.filter(
    (c) => c.exists && c.registeredPaths.length === 0,
  ).length;
  const missing = account.containers.filter((c) => !c.exists).length;
  return (
    <Panel state="loaded">
      <header className="file-explorer__panel-header">
        <h3 className="file-explorer__title">
          {account.accountName ?? displayName}
        </h3>
        <span className="file-explorer__meta">
          Loaded in {formatMs(account.elapsedMs)}
        </span>
      </header>
      <dl className="file-explorer__attributes">
        <Row label="Type" value={`${displayName} account`} />
        <Row
          label="Containers"
          value={`${formatCount(account.containers.length)}${account.containersTruncated ? " (list cut off)" : ""}`}
        />
        <Row label="Unused by mappings" value={formatCount(unused)} />
        {account.unresolvedPaths.length > 0 && (
          <Row
            label="Unresolved paths"
            value={`${formatCount(account.unresolvedPaths.length)} (item delete off)`}
          />
        )}
        {missing > 0 && (
          <Row label="Not created" value={formatCount(missing)} />
        )}
        <Row
          label="Registered paths"
          value={formatCount(account.mappings.length)}
        />
      </dl>
      <ul className="file-explorer__notes">
        <li>
          Mapped items are only counted here: browse them in the Files tab.
        </li>
        <li>Results are live: nothing is cached on the server.</li>
      </ul>
      <section
        className="file-explorer__subsection"
        data-testid="file-explorer-storage-legend"
      >
        <h4 className="file-explorer__subtitle">Path types</h4>
        <dl className="file-explorer__attributes">
          <Row
            label="SharedPersistent"
            value="Shared by all instances and kept across deploys (assets, media, indexes). On SaaS: Azure Blob."
          />
          <Row
            label="SharedTemp"
            value="Temporary working files (upload staging). On SaaS: each instance's local disk."
          />
          <Row
            label="LocalOnly"
            value="Per-instance files, never shared (temp, logs, caches). Local disk."
          />
          <Row
            label="Container / prefix"
            value="Where CMS.IO stores the path's files. Items there are mapped (Files tab)."
          />
          <Row
            label="Not in this storage"
            value="The path is on local disk (or another storage) here, not in this account."
          />
        </dl>
      </section>
    </Panel>
  );
};

const FolderDetails = ({
  container,
  prefix,
  account,
  scan: state,
}: {
  container: string;
  prefix: string;
  account: StorageAccountResult | null;
  scan: ScanState | undefined;
}) => {
  const info = account?.containers.find((c) => c.name === container);
  const scan = state?.result && !state.result.error ? state.result : null;
  const name = prefix
    ? (prefix
        .substring(0, prefix.length - 1)
        .split("/")
        .pop() ??
        "") ||
      "(empty)"
    : container;
  return (
    <Panel state={state?.loading ? "loading" : "loaded"}>
      <header className="file-explorer__panel-header">
        <h3 className="file-explorer__title">{name}</h3>
        {scan && (
          <span className="file-explorer__meta">
            Scanned in {formatMs(scan.elapsedMs)}
          </span>
        )}
      </header>
      <dl className="file-explorer__attributes">
        <Row label="Container" value={container} />
        <Row label="Prefix" value={prefix ? <code>{prefix}</code> : "—"} />
        <Row label="Type" value={prefix ? "Folder (prefix)" : "Container"} />
        {!prefix && info && (
          <>
            <Row label="Modified" value={formatDate(info.modifiedUtc)} />
            <Row
              label="Used by"
              value={
                info.registeredPaths.length > 0
                  ? info.registeredPaths.join(", ")
                  : "No registered path"
              }
            />
          </>
        )}
      </dl>
      {state?.loading && !scan && <Spinner />}
      {scan && (
        <section
          className="file-explorer__subsection"
          data-testid="file-explorer-storage-totals"
        >
          <h4 className="file-explorer__subtitle">Totals</h4>
          <dl className="file-explorer__attributes">
            <Row
              label="Unmapped"
              value={`${formatCount(scan.unmappedCount)} · ${formatBytes(scan.unmappedBytes)}`}
            />
            <Row
              label="Mapped"
              value={`${formatCount(scan.mappedCount)} · ${formatBytes(scan.mappedBytes)}`}
            />
            <Row label="Items scanned" value={formatCount(scan.itemsScanned)} />
            {scan.hiddenSkipped > 0 && (
              <Row label="Hidden" value={formatCount(scan.hiddenSkipped)} />
            )}
          </dl>
          {scan.stoppedBy && (
            <span className="file-explorer__meta">
              Partial: the scan stopped at a limit.
            </span>
          )}
        </section>
      )}
    </Panel>
  );
};

const ItemDetails = ({
  providerId,
  displayName,
  item,
  canViewSensitive,
  contentLimits,
  permissions,
  viewing,
  OnView: onView,
  OnLoaded: onLoaded,
  OnDeleted: onDeleted,
}: {
  providerId: string;
  displayName: string;
  item: StorageItemRef;
  canViewSensitive: boolean;
  contentLimits: ContentLimits | null;
  permissions: FilePermissions;
  viewing: boolean;
  OnView: (ref: StorageItemRef) => void;
  OnLoaded: (viewable: StorageItemRef | null) => void;
  OnDeleted: (ref: StorageItemRef) => void;
}) => {
  const run = useExplorerCommand();
  const [result, setResult] = useState<StorageItemDetailsResult | null>(null);
  const [loading, setLoading] = useState(false);
  const { container, name } = item;
  // Latest callback without re-running the details load when it changes.
  const onLoadedRef = useRef(onLoaded);
  useLayoutEffect(() => {
    onLoadedRef.current = onLoaded;
  });

  useEffect(() => {
    const controller = new AbortController();
    // eslint-disable-next-line react-hooks/set-state-in-effect -- loading state resets when the request changes; the fetch is async and aborted on cleanup
    setLoading(true);
    setResult(null);
    run<StorageItemDetailsResult, StorageItemRequest>(
      storageCommandNames.getDetails,
      { providerId, container, name },
      controller,
    )
      .then((response) => {
        if (controller.signal.aborted) {
          return;
        }
        setResult(response ?? null);
        setLoading(false);
        // Like the Files tab: viewable items open on selection; sensitive ones wait for the button (every view is audited).
        const d = response?.details;
        onLoadedRef.current(
          d && !response.error && !d.sensitiveBy && d.contentKind !== "none"
            ? { container: d.container, name: d.name }
            : null,
        );
      })
      .catch(() => {
        if (!controller.signal.aborted) {
          setLoading(false);
          onLoadedRef.current(null);
        }
      });
    return () => {
      controller.abort();
    };
  }, [run, providerId, container, name]);

  if (loading && !result) {
    return (
      <Panel state="loading">
        <Spinner />
      </Panel>
    );
  }

  const d: StorageItemDetails | null = result?.details ?? null;
  if (!result || result.error || !d) {
    return (
      <Panel state="error">
        <p className="file-explorer__error">
          {result?.error?.message ?? "The item could not be loaded."}
        </p>
      </Panel>
    );
  }

  const sensitive = d.sensitiveBy !== null;
  const ref = { container: d.container, name: d.name };

  return (
    <Panel state="loaded">
      <header className="file-explorer__panel-header">
        <h3
          className="file-explorer__title"
          data-testid="file-explorer-storage-details-name"
        >
          {d.fileName}
        </h3>
        <span className="file-explorer__meta">
          Loaded in {formatMs(result.elapsedMs)}
        </span>
      </header>
      <dl className="file-explorer__attributes">
        <Row label="Container" value={d.container} />
        <Row label="Item name" value={<code>{d.name}</code>} />
        <Row
          label="Why unmapped"
          value={
            <span data-reason={d.reason}>
              {reasonLabels[d.reason]}
              {d.registeredPath ? ` (${d.registeredPath})` : ""}
            </span>
          }
          testId="file-explorer-storage-reason"
        />
        <Row label="Size" value={formatBytes(d.size)} />
        <Row label="Content type" value={d.contentType ?? "—"} />
        <Row label="Created" value={formatDate(d.createdUtc)} />
        <Row label="Modified" value={formatDate(d.modifiedUtc)} />
        {d.attributes.map((a) => (
          <Row key={a.label} label={a.label} value={a.value} />
        ))}
        <Row label="Storage provider" value={displayName} />
      </dl>

      <section
        className="file-explorer__subsection"
        data-testid="file-explorer-storage-content-access"
        data-kind={d.contentKind}
        data-sensitive={sensitive ? "true" : "false"}
      >
        <h4 className="file-explorer__subtitle">Contents</h4>
        {sensitive && (
          <p className="file-explorer__muted">
            Sensitive item (matches <code>{d.sensitiveBy}</code>). Viewing its
            contents needs the <strong>View sensitive contents</strong>{" "}
            permission, and every view is audited.
          </p>
        )}
        {d.contentKind === "none" && (
          <p className="file-explorer__muted">
            No preview for this file type. Metadata only.
          </p>
        )}
        {d.contentKind !== "none" && (
          <div className="file-explorer__actions">
            <Button
              label={
                viewing
                  ? "Viewing"
                  : sensitive
                    ? "View sensitive contents"
                    : "View contents"
              }
              icon="xp-eye"
              size={ButtonSize.S}
              color={ButtonColor.Secondary}
              disabled={viewing || (sensitive && !canViewSensitive)}
              title={
                sensitive && !canViewSensitive
                  ? "Needs the View sensitive contents permission"
                  : undefined
              }
              onClick={() => {
                onView(ref);
              }}
              dataTestId={"file-explorer-storage-view" as TestId}
            />
          </div>
        )}
        {d.contentKind !== "none" && contentLimits && (
          <span className="file-explorer__meta">
            {d.contentKind === "image"
              ? `Images up to ${formatBytes(contentLimits.maxImageBytes)}.`
              : `Text up to ${formatBytes(contentLimits.maxTextBytes)} or ${formatCount(contentLimits.maxTextLines)} lines.`}
          </span>
        )}
      </section>

      <FileActions
        key={`${providerId}|${d.container}|${d.name}`}
        target={{
          key: `${providerId}|${d.container}|${d.name}`,
          name: d.fileName,
          size: d.size,
          sensitiveBy: d.sensitiveBy,
          deleteDisabledBy: d.deleteDisabledBy,
          locationLabel: `container ${d.container}`,
          locationPath: d.name,
          commandData: { ...ref, providerId },
          commands: {
            prepareDownload: storageCommandNames.prepareDownload,
            deleteFile: storageCommandNames.deleteItem,
          },
        }}
        permissions={permissions}
        OnDeleted={() => {
          onDeleted(ref);
        }}
      />
    </Panel>
  );
};
