import {
  Button,
  ButtonColor,
  ButtonSize,
  type TestId,
} from "@kentico/xperience-admin-components";
import type React from "react";
import { useState } from "react";
import { AssembliesView } from "./AssembliesView";
import { FilesView } from "./FilesView";
import { StorageAccountView } from "./StorageAccountView";
import type { FileExplorerClientProperties } from "./types";
import "./file-explorer.css";

/** "files", "assemblies", or "storage-{provider id}". */
type Tab = string;

function storageTab(providerId: string): Tab {
  return `storage-${providerId}`;
}

/** File Explorer (Labs): files tree, search, viewer, download, single-file delete, external storage (one tab per provider), and assembly versions. */
export const FileExplorerTemplate = (props: FileExplorerClientProperties) => {
  const [tab, setTab] = useState<Tab>("files");
  // Delete is the only write: shown as on only when it is turned on and this user may delete.
  const writable = props.deleteEnabled && props.canDeleteFiles;
  const permissions = {
    canViewSensitive: props.canViewSensitiveContents,
    canDelete: props.canDeleteFiles,
    deleteEnabled: props.deleteEnabled,
    maxDownloadBytes: props.maxDownloadBytes,
  };
  // One tab per storage the user may browse (UI hint; every storage command checks the provider's permission).
  const storageProviders = props.storageProviders;
  const tabs: { id: Tab; label: string }[] = [
    { id: "files", label: "Files" },
    ...storageProviders.map((p) => ({
      id: storageTab(p.id),
      label: p.displayName,
    })),
    { id: "assemblies", label: "Assemblies" },
  ];

  if (!props.enabled) {
    return (
      <div
        className="file-explorer"
        data-testid="file-explorer"
        data-state="disabled"
      >
        <p className="file-explorer__muted">
          File Explorer is turned off in this environment.
        </p>
      </div>
    );
  }

  return (
    <div
      className="file-explorer"
      data-testid="file-explorer"
      data-state="enabled"
    >
      <header className="file-explorer__header">
        <div className="file-explorer__tabs" role="tablist">
          {tabs.map((t) => (
            <Button
              key={t.id}
              label={t.label}
              size={ButtonSize.S}
              color={t.id === tab ? ButtonColor.Primary : ButtonColor.Secondary}
              onClick={() => {
                setTab(t.id);
              }}
              dataTestId={`file-explorer-tab-${t.id}` as TestId}
            />
          ))}
        </div>
        <span
          className="file-explorer__meta"
          data-testid="file-explorer-mode"
          data-mode={writable ? "delete" : "read-only"}
        >
          {writable ? "Single-file delete on (audited)" : "Read-only"}
          {props.isSaaS ? " · SaaS" : ""} · results are live, not cached
        </span>
      </header>

      {/* Files stays mounted so tree state survives tab switches. */}
      <div hidden={tab !== "files"}>
        <FilesView
          roots={props.roots}
          instanceLocalFilesHidden={props.instanceLocalFilesHidden}
          limits={props.searchLimits}
          contentLimits={props.contentLimits}
          canViewSensitive={props.canViewSensitiveContents}
          permissions={permissions}
        />
      </div>
      {storageProviders.map((p) => (
        // Mounted on first open, then kept so a scan survives tab switches.
        <StorageTab key={p.id} active={tab === storageTab(p.id)}>
          <StorageAccountView
            providerId={p.id}
            displayName={p.displayName}
            configured={p.configured}
            canViewSensitive={props.canViewSensitiveContents}
            contentLimits={props.contentLimits}
            permissions={permissions}
          />
        </StorageTab>
      ))}
      {tab === "assemblies" && <AssembliesView />}
    </div>
  );
};

const StorageTab = ({
  active,
  children,
}: {
  active: boolean;
  children: React.ReactNode;
}) => {
  const [opened, setOpened] = useState(false);
  if (active && !opened) {
    setOpened(true);
  }
  return opened ? <div hidden={!active}>{children}</div> : null;
};
