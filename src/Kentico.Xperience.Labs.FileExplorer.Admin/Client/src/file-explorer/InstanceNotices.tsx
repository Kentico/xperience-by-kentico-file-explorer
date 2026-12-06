import {
  Button,
  ButtonColor,
  ButtonSize,
  type TestId,
} from "@kentico/xperience-admin-components";
import { useState } from "react";
import type { WebFarmServer } from "./types";

/** 1-based position of the server in the list (case-insensitive name match); null when it is not listed. */
export function serverPosition(
  servers: WebFarmServer[],
  name: string,
): number | null {
  const index = servers.findIndex(
    (s) => s.name.toLowerCase() === name.toLowerCase(),
  );
  return index < 0 ? null : index + 1;
}

/** Instance-only roots are left out by KenticoLabsFileExplorer:InstanceLocalFiles. */
export const InstanceLocalHiddenNotice = () => (
  <p
    className="file-explorer__notice"
    data-testid="file-explorer-instance-local-hidden"
  >
    Files local to each instance are hidden by configuration (
    <code>InstanceLocalFiles</code>).
  </p>
);

/** Shown while more than one web farm server is active and a root holds instance-only files. Labels only. */
export const InstanceBanner = ({
  server,
  servers,
}: {
  server: string;
  servers: WebFarmServer[];
}) => {
  const [open, setOpen] = useState(false);
  const position = serverPosition(servers, server);
  return (
    <div
      className="file-explorer__notice"
      data-testid="file-explorer-instance-banner"
      data-server={server}
      data-count={servers.length}
    >
      <div className="file-explorer__notice-row">
        <span>
          You are viewing local files on web farm server{" "}
          <strong>{server}</strong>
          {position !== null ? ` (${position} of ${servers.length})` : ""}.
          Other instances can have different local files.
        </span>
        <Button
          label={open ? "Hide servers" : "Show servers"}
          icon={open ? "xp-chevron-up" : "xp-chevron-down"}
          size={ButtonSize.XS}
          color={ButtonColor.Tertiary}
          onClick={() => {
            setOpen((o) => !o);
          }}
          dataTestId={"file-explorer-instance-servers-toggle" as TestId}
        />
      </div>
      {open && (
        <ul
          className="file-explorer__notice-list"
          data-testid="file-explorer-instance-servers"
        >
          {servers.map((s) => {
            const current = s.name.toLowerCase() === server.toLowerCase();
            return (
              <li
                key={s.name}
                data-testid="file-explorer-instance-server"
                data-current={current ? "true" : undefined}
              >
                <strong>{s.name}</strong>
                {s.displayName && s.displayName !== s.name
                  ? ` (${s.displayName})`
                  : ""}{" "}
                · {s.status}
                {current ? " · this page" : ""}
              </li>
            );
          })}
        </ul>
      )}
    </div>
  );
};

/** The page started talking to another web farm server: instance-only levels were dropped. */
export const InstanceSwitchedNotice = ({
  server,
  OnDismiss: onDismiss,
}: {
  server: string;
  OnDismiss: () => void;
}) => (
  <div
    className="file-explorer__notice file-explorer__notice-row"
    data-testid="file-explorer-instance-switched"
    data-server={server}
  >
    <span>
      Switched to web farm server <strong>{server}</strong>; local files were
      reloaded.
    </span>
    <Button
      icon="xp-modal-close"
      size={ButtonSize.XS}
      color={ButtonColor.Tertiary}
      borderless
      title="Dismiss"
      aria-label="Dismiss"
      onClick={onDismiss}
      dataTestId={"file-explorer-instance-switched-dismiss" as TestId}
    />
  </div>
);
