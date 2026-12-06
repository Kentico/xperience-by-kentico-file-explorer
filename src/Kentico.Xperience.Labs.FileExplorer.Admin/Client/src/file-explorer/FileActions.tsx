import {
  Button,
  ButtonColor,
  ButtonSize,
  Dialog,
  type TestId,
} from "@kentico/xperience-admin-components";
import { useState } from "react";
import { formatBytes } from "./format";
import type {
  ActionTarget,
  FileDeleteResult,
  FilePermissions,
  PrepareDownloadResult,
} from "./types";
import { useExplorerCommand } from "./useExplorerCommand";

type DownloadState = "available" | "too-large" | "sensitive-no-permission";

/** Why the Delete button is (not) usable. 'available' = enabled; the server still decides. */
type DeleteState =
  | "available"
  | "off"
  | "no-permission"
  | "delete-disabled"
  | "sensitive-no-permission";

function downloadState(d: ActionTarget, p: FilePermissions): DownloadState {
  if (d.sensitiveBy && !p.canViewSensitive) {
    return "sensitive-no-permission";
  }
  if (d.size !== null && d.size > p.maxDownloadBytes) {
    return "too-large";
  }
  return "available";
}

function deleteState(d: ActionTarget, p: FilePermissions): DeleteState {
  if (!p.deleteEnabled) {
    return "off";
  }
  if (!p.canDelete) {
    return "no-permission";
  }
  if (d.deleteDisabledBy) {
    return "delete-disabled";
  }
  if (d.sensitiveBy && !p.canViewSensitive) {
    return "sensitive-no-permission";
  }
  return "available";
}

function deleteHint(state: DeleteState): string | undefined {
  switch (state) {
    case "no-permission":
      return "Needs the Delete files permission";
    case "delete-disabled":
      return "Delete disabled by a rule";
    case "sensitive-no-permission":
      return "Sensitive file: needs the View sensitive contents permission too";
    case "available":
    case "off":
    default:
      return undefined;
  }
}

/** Starts a browser download from a same-origin short-lived URL (served as an attachment). */
function startDownload(url: string, name: string) {
  const link = document.createElement("a");
  link.href = url;
  link.download = name;
  link.rel = "noopener";
  document.body.appendChild(link);
  link.click();
  link.remove();
}

/**
 * Download and Delete for one file or external storage item (not folders, not links). Buttons reflect the permissions as UI hints;
 * the server checks everything again and returns a fixed error message when it refuses.
 */
export const FileActions = ({
  target: details,
  permissions,
  OnDeleted: onDeleted,
}: {
  target: ActionTarget;
  permissions: FilePermissions;
  OnDeleted: () => void;
}) => {
  const run = useExplorerCommand();
  const [downloadStatus, setDownloadStatus] = useState<
    "idle" | "preparing" | "started" | "error"
  >("idle");
  const [downloadError, setDownloadError] = useState<string | null>(null);
  const [confirming, setConfirming] = useState(false);
  const [deleting, setDeleting] = useState(false);
  const [deleteError, setDeleteError] = useState<string | null>(null);

  const download = downloadState(details, permissions);
  const del = deleteState(details, permissions);

  const onDownload = async () => {
    setDownloadStatus("preparing");
    setDownloadError(null);
    try {
      const response = await run<PrepareDownloadResult, object>(
        details.commands.prepareDownload,
        details.commandData,
      );
      if (response?.url) {
        startDownload(response.url, response.name ?? details.name);
        setDownloadStatus("started");
      } else {
        setDownloadError(
          response?.error?.message ?? "The download could not be started.",
        );
        setDownloadStatus("error");
      }
    } catch {
      setDownloadError("The download could not be started.");
      setDownloadStatus("error");
    }
  };

  const onConfirmDelete = async () => {
    setDeleting(true);
    setDeleteError(null);
    try {
      const response = await run<FileDeleteResult, object>(
        details.commands.deleteFile,
        details.commandData,
      );
      if (response?.deleted) {
        setConfirming(false);
        onDeleted();
      } else {
        setDeleteError(
          response?.error?.message ?? "The file could not be deleted.",
        );
      }
    } catch {
      setDeleteError("The file could not be deleted.");
    } finally {
      setDeleting(false);
    }
  };

  return (
    <section
      className="file-explorer__subsection"
      data-testid="file-explorer-file-actions"
      data-download-state={download}
      data-delete-state={del}
    >
      <h4 className="file-explorer__subtitle">Actions</h4>
      <div className="file-explorer__actions">
        <Button
          label={downloadStatus === "preparing" ? "Preparing…" : "Download"}
          icon="xp-arrow-down-line"
          size={ButtonSize.S}
          color={ButtonColor.Secondary}
          disabled={download !== "available" || downloadStatus === "preparing"}
          title={
            download === "too-large"
              ? `Larger than the download limit (${formatBytes(permissions.maxDownloadBytes)})`
              : download === "sensitive-no-permission"
                ? "Needs the View sensitive contents permission"
                : undefined
          }
          onClick={() => void onDownload()}
          dataTestId={"file-explorer-download" as TestId}
        />
        {del !== "off" && (
          <Button
            label="Delete"
            icon="xp-bin"
            size={ButtonSize.S}
            color={ButtonColor.Secondary}
            destructive
            disabled={del !== "available"}
            title={deleteHint(del)}
            onClick={() => {
              setDeleteError(null);
              setConfirming(true);
            }}
            dataTestId={"file-explorer-delete" as TestId}
          />
        )}
      </div>
      <span
        className="file-explorer__meta"
        data-testid="file-explorer-download-status"
        data-state={downloadStatus}
      >
        {downloadStatus === "started" && "Download started. It is audited."}
        {downloadStatus === "error" && (
          <span className="file-explorer__error">{downloadError}</span>
        )}
      </span>
      {del === "delete-disabled" && (
        <p
          className="file-explorer__muted"
          data-testid="file-explorer-delete-disabled"
        >
          Delete disabled (rule: <code>{details.deleteDisabledBy}</code>).
        </p>
      )}

      <Dialog
        isOpen={confirming}
        headline="Delete file"
        headerCloseButton={{ tooltipText: "Close" }}
        isDismissable={!deleting}
        onClose={() => {
          setConfirming(false);
        }}
        actionInProgress={deleting}
        confirmAction={{
          label: "Delete",
          destructive: true,
          inProgress: deleting,
          onClick: () => void onConfirmDelete(),
          dataTestId: "file-explorer-delete-confirm" as TestId,
        }}
        cancelAction={{
          label: "Cancel",
          disabled: deleting,
          onClick: () => {
            setConfirming(false);
          },
          dataTestId: "file-explorer-delete-cancel" as TestId,
        }}
        dataTestId={"file-explorer-delete-dialog" as TestId}
      >
        <div className="file-explorer__dialog-body">
          <p>
            Delete <strong>{details.name}</strong> from {details.locationLabel}{" "}
            (<code>{details.locationPath}</code>)? This can&apos;t be undone,
            and the delete is audited.
          </p>
          {details.instanceOnlyServer && (
            <p data-testid="file-explorer-delete-instance-only">
              This deletes the file on web farm server{" "}
              <strong>{details.instanceOnlyServer}</strong> only. Other
              instances keep their copy.
            </p>
          )}
          {details.sensitiveBy && (
            <p className="file-explorer__muted">
              This file is sensitive (<code>{details.sensitiveBy}</code>).
            </p>
          )}
          {deleteError && (
            <p
              className="file-explorer__error"
              data-testid="file-explorer-delete-error"
            >
              {deleteError}
            </p>
          )}
        </div>
      </Dialog>
    </section>
  );
};
