import {
  Button,
  ButtonColor,
  ButtonSize,
  Spinner,
  type TestId,
} from "@kentico/xperience-admin-components";
import React, { useEffect, useLayoutEffect, useRef, useState } from "react";
import {
  describeStop,
  formatBytes,
  formatCount,
  formatDate,
  formatMs,
  formatYesNo,
} from "./format";
import { FileActions } from "./FileActions";
import {
  type ContentLimits,
  type FileDetails,
  type FileDetailsResult,
  type FilePermissions,
  type FolderStatsResult,
  type NodeRef,
  commandNames,
} from "./types";
import { useExplorerCommand } from "./useExplorerCommand";

interface DetailsPanelProps {
  selected: NodeRef | null;
  /** Changes when the user clicks Refresh, to reload details. */
  refreshToken: number;
  OnOpenRoot: (rootId: string) => void;
  /** UI hint: the server checks the View sensitive contents permission on every sensitive read. */
  canViewSensitive: boolean;
  contentLimits: ContentLimits | null;
  /** True while the viewer shows the selected file. */
  viewing: boolean;
  /** Opens the viewer: on selection for regular files, from the button for sensitive ones. */
  OnViewContents: (ref: NodeRef) => void;
  /** The selected item's details loaded: the file to open in the viewer, or null when it doesn't open on selection. */
  OnLoaded: (viewable: NodeRef | null) => void;
  /** Download and delete hints (the server checks every action). */
  permissions: FilePermissions;
  /** Web farm server a delete runs on when the selected root is instance-only and several servers are active; null otherwise. */
  instanceOnlyServer: string | null;
  /** A file was deleted: select its folder and reload it. */
  OnDeleted: (ref: NodeRef) => void;
}

type ContentAccess = "available" | "unsupported" | "sensitive-no-permission";

function contentAccess(
  d: FileDetails,
  canViewSensitive: boolean,
): ContentAccess {
  if (d.contentKind === "none") {
    return "unsupported";
  }
  if (d.sensitiveBy && !canViewSensitive) {
    return "sensitive-no-permission";
  }
  return "available";
}

/** Regular files open in the viewer on selection (View is enough). Sensitive files open from the button. Files only. */
const ContentSection = ({
  details,
  canViewSensitive,
  limits,
  viewing,
  OnView: onView,
}: {
  details: FileDetails;
  canViewSensitive: boolean;
  limits: ContentLimits | null;
  viewing: boolean;
  OnView: () => void;
}) => {
  const access = contentAccess(details, canViewSensitive);
  const sensitive = details.sensitiveBy !== null;
  return (
    <section
      className="file-explorer__subsection"
      data-testid="file-explorer-content-access"
      data-state={access}
      data-kind={details.contentKind}
      data-sensitive={sensitive ? "true" : "false"}
    >
      <h4 className="file-explorer__subtitle">Contents</h4>
      {sensitive && (
        <p
          className="file-explorer__muted"
          data-testid="file-explorer-content-sensitive"
        >
          Sensitive file (matches <code>{details.sensitiveBy}</code>). Viewing
          its contents needs the <strong>View sensitive contents</strong>{" "}
          permission, and every view is audited.
        </p>
      )}
      {access === "unsupported" && (
        <p className="file-explorer__muted">
          No preview for this file type. Metadata only.
        </p>
      )}
      {sensitive && access !== "unsupported" && (
        <div className="file-explorer__actions">
          <Button
            label={viewing ? "Viewing" : "View sensitive contents"}
            icon="xp-eye"
            size={ButtonSize.S}
            color={ButtonColor.Secondary}
            disabled={viewing || access === "sensitive-no-permission"}
            title={
              access === "sensitive-no-permission"
                ? "Needs the View sensitive contents permission"
                : undefined
            }
            onClick={onView}
            dataTestId={"file-explorer-view-sensitive" as TestId}
          />
        </div>
      )}
      {access === "available" && limits && (
        <span className="file-explorer__meta">
          {details.contentKind === "image"
            ? `Images up to ${formatBytes(limits.maxImageBytes)}.`
            : `Text up to ${formatBytes(limits.maxTextBytes)} or ${formatCount(limits.maxTextLines)} lines.`}
        </span>
      )}
    </section>
  );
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

export const DetailsPanel = (props: DetailsPanelProps) => {
  const run = useExplorerCommand();
  const [result, setResult] = useState<FileDetailsResult | null>(null);
  const [loading, setLoading] = useState(false);
  const [stats, setStats] = useState<FolderStatsResult | null>(null);
  const [statsRunning, setStatsRunning] = useState(false);
  const statsController = useRef<AbortController | null>(null);

  const selectedRootId = props.selected?.rootId;
  const selectedPath = props.selected?.path;
  // Latest props without re-running the details load when they change.
  const onLoadedRef = useRef(props.OnLoaded);
  useLayoutEffect(() => {
    onLoadedRef.current = props.OnLoaded;
  });

  useEffect(() => {
    statsController.current?.abort();
    // eslint-disable-next-line react-hooks/set-state-in-effect -- loading state resets when the request changes; the fetch is async and aborted on cleanup
    setStats(null);
    setStatsRunning(false);
    if (selectedRootId === undefined || selectedPath === undefined) {
      setResult(null);
      return;
    }

    const controller = new AbortController();
    setLoading(true);
    void run<FileDetailsResult, NodeRef>(
      commandNames.getDetails,
      { rootId: selectedRootId, path: selectedPath },
      controller,
    ).then((response) => {
      if (!controller.signal.aborted) {
        setResult(response ?? null);
        setLoading(false);
        // Viewable files open in the viewer as soon as they are selected.
        // Sensitive files wait for the button: every view is audited, so a stray click shouldn't count as one.
        const details = response?.details;
        onLoadedRef.current(
          details &&
            !response.error &&
            !details.isDirectory &&
            !details.isLink &&
            !details.sensitiveBy &&
            details.contentKind !== "none"
            ? { rootId: details.rootId, path: details.path }
            : null,
        );
      }
    });

    return () => {
      controller.abort();
    };
  }, [run, selectedRootId, selectedPath, props.refreshToken]);

  useEffect(() => () => statsController.current?.abort(), []);

  const calculateSize = () => {
    if (!props.selected) {
      return;
    }
    statsController.current?.abort();
    const controller = new AbortController();
    statsController.current = controller;
    setStats(null);
    setStatsRunning(true);
    void run<FolderStatsResult, NodeRef>(
      commandNames.getFolderStats,
      props.selected,
      controller,
    ).then((response) => {
      if (!controller.signal.aborted) {
        setStats(response ?? null);
        setStatsRunning(false);
      }
    });
  };

  const cancelSize = () => {
    statsController.current?.abort();
    setStatsRunning(false);
  };

  if (!props.selected) {
    return (
      <section
        className="file-explorer__panel file-explorer__details"
        data-testid="file-explorer-details"
        data-state="empty"
      >
        <p className="file-explorer__muted">
          Select a file or folder to see its attributes.
        </p>
      </section>
    );
  }

  if (loading && !result) {
    return (
      <section
        className="file-explorer__panel file-explorer__details"
        data-testid="file-explorer-details"
        data-state="loading"
      >
        <Spinner />
      </section>
    );
  }

  if (!result || result.error || !result.details) {
    return (
      <section
        className="file-explorer__panel file-explorer__details"
        data-testid="file-explorer-details"
        data-state="error"
      >
        <p
          className="file-explorer__error"
          data-testid="file-explorer-details-error"
        >
          {result?.error?.message ?? "The item could not be loaded."}
        </p>
      </section>
    );
  }

  const d = result.details;
  const displayPath = d.path ? `/${d.path}` : "/";

  return (
    <section
      className="file-explorer__panel file-explorer__details"
      data-testid="file-explorer-details"
      data-state="loaded"
      data-kind={d.isDirectory ? "folder" : "file"}
    >
      <header className="file-explorer__panel-header">
        <h3
          className="file-explorer__title"
          data-testid="file-explorer-details-name"
        >
          {d.name}
        </h3>
        <span className="file-explorer__meta">
          Loaded in {formatMs(result.elapsedMs)}
        </span>
      </header>

      <dl className="file-explorer__attributes">
        <Row label="Root" value={d.rootLabel} />
        <Row
          label="Path"
          value={displayPath}
          testId="file-explorer-details-path"
        />
        <Row label="Full path" value={<code>{d.fullPath}</code>} />
        <Row
          label="Type"
          value={d.isVirtual ? `${d.type} (virtual)` : d.type}
        />
        {!d.isDirectory && <Row label="Extension" value={d.extension ?? "—"} />}
        {!d.isDirectory && <Row label="Size" value={formatBytes(d.size)} />}
        <Row label="Created" value={formatDate(d.createdUtc)} />
        <Row label="Modified" value={formatDate(d.modifiedUtc)} />
        {/* Blob storage has no file attributes: rows are left out instead of showing "Not available". */}
        {!d.storage && (
          <>
            <Row
              label="Read-only"
              value={formatYesNo(d.attributes?.readOnly)}
            />
            <Row label="Hidden" value={formatYesNo(d.attributes?.hidden)} />
            <Row label="System" value={formatYesNo(d.attributes?.system)} />
          </>
        )}
        <Row
          label="Storage provider"
          value={d.provider}
          testId="file-explorer-details-provider"
        />
        {d.registeredPath && (
          <Row label="Registered path" value={d.registeredPath} />
        )}
        {d.pathType && <Row label="Path type" value={d.pathType} />}
      </dl>

      {d.storage && (
        <section
          className="file-explorer__subsection"
          data-testid="file-explorer-details-storage"
        >
          <h4 className="file-explorer__subtitle">{d.provider} storage</h4>
          <dl className="file-explorer__attributes">
            <Row label="Provider name" value={d.storage.providerName} />
            <Row label="Container" value={d.storage.container ?? "Default"} />
            <Row
              label="Public access"
              value={
                d.storage.publicContainer === null
                  ? "Not set"
                  : formatYesNo(d.storage.publicContainer)
              }
            />
            <Row
              label="Shared storage"
              value={formatYesNo(d.storage.isSharedStorage)}
            />
          </dl>
        </section>
      )}

      {!d.isDirectory && !d.isLink && (
        <ContentSection
          details={d}
          canViewSensitive={props.canViewSensitive}
          limits={props.contentLimits}
          viewing={props.viewing}
          OnView={() => {
            props.OnViewContents({ rootId: d.rootId, path: d.path });
          }}
        />
      )}

      {!d.isDirectory && !d.isLink && (
        <FileActions
          key={`${d.rootId}|${d.path}`}
          target={{
            key: `${d.rootId}|${d.path}`,
            name: d.name,
            size: d.size,
            sensitiveBy: d.sensitiveBy,
            deleteDisabledBy: d.deleteDisabledBy,
            locationLabel: d.rootLabel,
            locationPath: `/${d.path}`,
            commandData: { rootId: d.rootId, path: d.path },
            commands: {
              prepareDownload: commandNames.prepareDownload,
              deleteFile: commandNames.deleteFile,
            },
            instanceOnlyServer: props.instanceOnlyServer,
          }}
          permissions={props.permissions}
          OnDeleted={() => {
            props.OnDeleted({ rootId: d.rootId, path: d.path });
          }}
        />
      )}

      {d.notes.length > 0 && (
        <ul className="file-explorer__notes">
          {d.notes.map((note) => (
            <li key={note}>{note}</li>
          ))}
        </ul>
      )}

      {d.isDirectory && !d.isLink && (
        <div className="file-explorer__actions">
          {statsRunning ? (
            <Button
              label="Cancel"
              icon="xp-times"
              size={ButtonSize.S}
              color={ButtonColor.Secondary}
              onClick={cancelSize}
              dataTestId={"file-explorer-size-cancel" as TestId}
            />
          ) : (
            <Button
              label="Calculate size"
              size={ButtonSize.S}
              color={ButtonColor.Secondary}
              onClick={calculateSize}
              dataTestId={"file-explorer-size-calculate" as TestId}
            />
          )}
        </div>
      )}

      {statsRunning && (
        <div
          className="file-explorer__meta"
          data-testid="file-explorer-size-running"
        >
          <Spinner /> Calculating…
        </div>
      )}

      {stats && (
        <div
          className="file-explorer__stats"
          data-testid="file-explorer-size-result"
        >
          {stats.error ? (
            <p className="file-explorer__error">{stats.error.message}</p>
          ) : (
            <>
              <dl className="file-explorer__attributes">
                <Row label="Files" value={formatCount(stats.fileCount)} />
                <Row label="Folders" value={formatCount(stats.folderCount)} />
                <Row label="Total size" value={formatBytes(stats.totalSize)} />
                <Row
                  label="Entries scanned"
                  value={formatCount(stats.entriesScanned)}
                />
              </dl>
              <ScanNotes
                stoppedBy={stats.stoppedBy}
                unreadable={stats.unreadableFolders}
                links={stats.skippedLinks}
                depthLimited={stats.maxDepthReachedFolders > 0}
                mounts={stats.skippedMounts}
                elapsedMs={stats.elapsedMs}
                OnOpenRoot={props.OnOpenRoot}
              />
            </>
          )}
        </div>
      )}
    </section>
  );
};

export const ScanNotes = ({
  stoppedBy,
  unreadable,
  links,
  depthLimited,
  mounts,
  elapsedMs,
  OnOpenRoot: onOpenRoot,
}: {
  stoppedBy: string | null;
  unreadable: number;
  links: number;
  depthLimited: boolean;
  mounts: { path: string; rootId: string; label: string; provider: string }[];
  elapsedMs: number;
  OnOpenRoot: (rootId: string) => void;
}) => {
  const stop = describeStop(stoppedBy);
  return (
    <div
      className="file-explorer__scan-notes"
      data-testid="file-explorer-scan-notes"
    >
      <span>Took {formatMs(elapsedMs)}.</span>
      {stop && <span data-testid="file-explorer-scan-stopped">{stop}</span>}
      {depthLimited && <span>Some folders are below the depth limit.</span>}
      {unreadable > 0 && (
        <span>{formatCount(unreadable)} unreadable folder(s) skipped.</span>
      )}
      {links > 0 && <span>{formatCount(links)} link(s) not followed.</span>}
      {mounts.length > 0 && (
        <span>
          Not included (separate roots):{" "}
          {mounts.map((m, i) => (
            <React.Fragment key={m.rootId + m.path}>
              {i > 0 && ", "}
              <button
                type="button"
                className="file-explorer__link-button"
                onClick={() => {
                  onOpenRoot(m.rootId);
                }}
                data-testid="file-explorer-skipped-mount"
              >
                /{m.path} ({m.provider})
              </button>
            </React.Fragment>
          ))}
        </span>
      )}
    </div>
  );
};
