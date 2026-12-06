import {
  Icon,
  type IconName,
  type TestId,
  TreeNode,
  TreeNodeLeadingIcon,
  TreeNodeTitle,
  TreeView,
} from "@kentico/xperience-admin-components";
import type React from "react";
import { useEffect, useRef } from "react";
import { scrollIntoTree } from "./ExplorerTree";
import { formatCount } from "./format";
import type {
  StorageAccountResult,
  StorageItemRef,
  StorageScanResult,
} from "./types";

/** One scanned prefix (a container is the prefix ''). */
export interface ScanState {
  result: StorageScanResult | null;
  loading: boolean;
  failed: boolean;
}

export type StorageSelection =
  | { kind: "account" }
  | { kind: "folder"; container: string; prefix: string }
  | ({ kind: "item" } & StorageItemRef);

export const accountNodeKey = "storage-account";

export function folderKey(container: string, prefix: string): string {
  return `${container}|${prefix}`;
}

export function itemKey(ref: StorageItemRef): string {
  return `item:${ref.container}|${ref.name}`;
}

export function selectionKey(selection: StorageSelection | null) {
  if (!selection) {
    return undefined;
  }
  switch (selection.kind) {
    case "account":
      return accountNodeKey;
    case "folder":
      return folderKey(selection.container, selection.prefix);
    case "item":
    default:
      return itemKey(selection);
  }
}

/** Prefix of the folder that holds the item, e.g. 'a/b/c.png' → 'a/b/'. */
export function itemFolder(name: string): string {
  const slash = name.lastIndexOf("/");
  return slash < 0 ? "" : name.substring(0, slash + 1);
}

type NodeKind = "account" | "container" | "folder" | "item";

function iconOf(kind: NodeKind, isExpanded: boolean): IconName {
  switch (kind) {
    case "account":
      return "xp-cloud";
    case "container":
      return "xp-database";
    case "item":
      return "xp-file";
    case "folder":
    default:
      return isExpanded ? "xp-folder-opened" : "xp-folder";
  }
}

const NodeContent = ({
  nodeKey,
  kind,
  name,
  isSelected,
  isExpanded,
  badge,
  title,
  data,
}: {
  nodeKey: string;
  kind: NodeKind;
  name: string;
  isSelected: boolean;
  isExpanded: boolean;
  badge?: string;
  title?: string;
  data?: Record<string, string>;
}) => (
  <span
    className="file-explorer__node"
    data-testid="file-explorer-storage-node"
    data-kind={kind}
    data-node-key={nodeKey}
    data-selected={isSelected ? "true" : undefined}
    title={title ?? name}
    {...data}
  >
    <TreeNodeLeadingIcon isSelected={isSelected}>
      <Icon name={iconOf(kind, isExpanded)} />
    </TreeNodeLeadingIcon>
    <span className="file-explorer__label">
      <TreeNodeTitle isSelected={isSelected}>{name}</TreeNodeTitle>
    </span>
    {badge && <span className="file-explorer__badge">{badge}</span>}
  </span>
);

const MessageNode = ({
  id,
  level,
  text,
  testId,
  OnClick: onClick,
}: {
  id: string;
  level: number;
  text: string;
  testId: string;
  OnClick?: () => void;
}) => (
  <TreeNode
    isDraggable={false}
    level={level}
    nodeIdentifier={id}
    isToggleable={false}
    isSelectable={!!onClick}
    onNodeClick={
      onClick
        ? () => {
            onClick();
          }
        : undefined
    }
    renderNode={() => (
      <span
        className={
          onClick
            ? "file-explorer__node file-explorer__node--action"
            : "file-explorer__node file-explorer__node--message"
        }
        data-testid={testId}
      >
        {text}
      </span>
    )}
  />
);

interface StorageTreeProps {
  /** Provider label (account node badge). */
  displayName: string;
  account: StorageAccountResult | null;
  accountLoading: boolean;
  hidden?: boolean;
  scans: Partial<Record<string, ScanState>>;
  expanded: Set<string>;
  selected: StorageSelection | null;
  onlyUnmapped: boolean;
  OnToggle: (container: string, prefix: string, expand: boolean) => void;
  OnToggleAccount: (expand: boolean) => void;
  OnSelect: (selection: StorageSelection) => void;
  OnContinue: (container: string, prefix: string) => void;
}

/** Account → containers → folders (prefix groups) → unmapped items. Children come from the folder's scan. */
export const StorageTree = (props: StorageTreeProps) => {
  const account = props.account;
  const accountExpanded = props.expanded.has(accountNodeKey);
  const selectedKey = selectionKey(props.selected);
  const containerRef = useRef<HTMLDivElement>(null);

  // Keeps the selected node in view, also when it was picked in the scan panel (below the tree's scroll area).
  useEffect(() => {
    if (!selectedKey || props.hidden) {
      return undefined;
    }
    const frame = requestAnimationFrame(() => {
      const container = containerRef.current;
      // By key: the tree view marks the node selected one render later.
      const node = container?.querySelector<HTMLElement>(
        `[data-testid="file-explorer-storage-node"][data-node-key="${CSS.escape(selectedKey)}"]`,
      );
      if (container && node) {
        scrollIntoTree(container, node);
      }
    });
    return () => {
      cancelAnimationFrame(frame);
    };
  }, [selectedKey, props.hidden]);

  const renderScan = (
    container: string,
    prefix: string,
    level: number,
  ): React.ReactNode => {
    const key = folderKey(container, prefix);
    const state = props.scans[key];
    if (!state) {
      return null;
    }
    const scan = state.result;
    const nodes: React.ReactNode[] = [];

    if (scan && !scan.error) {
      for (const g of scan.groups) {
        if (props.onlyUnmapped && g.unmappedCount === 0) {
          continue;
        }
        const childKey = folderKey(container, g.prefix);
        const isExpanded = props.expanded.has(childKey);
        nodes.push(
          <TreeNode
            key={childKey}
            isDraggable={false}
            level={level}
            nodeIdentifier={childKey}
            isToggleable
            isExpanded={isExpanded}
            loading={isExpanded && !!props.scans[childKey]?.loading}
            onNodeToggle={(expand) => {
              props.OnToggle(container, g.prefix, expand);
            }}
            onNodeClick={() => {
              props.OnSelect({ kind: "folder", container, prefix: g.prefix });
            }}
            renderNode={(isSelected) => (
              <NodeContent
                nodeKey={childKey}
                kind="folder"
                name={g.name || "(empty)"}
                isSelected={isSelected}
                isExpanded={isExpanded}
                badge={
                  g.unmappedCount > 0
                    ? `${formatCount(g.unmappedCount)} unmapped`
                    : "Mapped"
                }
                data={{ "data-container": container, "data-prefix": g.prefix }}
              />
            )}
          >
            {isExpanded ? renderScan(container, g.prefix, level + 1) : null}
          </TreeNode>,
        );
      }
      for (const b of scan.items) {
        const ref = { container, name: b.name };
        const childKey = itemKey(ref);
        nodes.push(
          <TreeNode
            key={childKey}
            isDraggable={false}
            level={level}
            nodeIdentifier={childKey}
            isToggleable={false}
            onNodeClick={() => {
              props.OnSelect({ kind: "item", ...ref });
            }}
            renderNode={(isSelected) => (
              <NodeContent
                nodeKey={childKey}
                kind="item"
                name={b.name.substring(prefix.length)}
                isSelected={isSelected}
                isExpanded={false}
                title={b.name}
                data={{
                  "data-container": container,
                  "data-name": b.name,
                  "data-reason": b.reason,
                }}
              />
            )}
          />,
        );
      }
    }

    if (state.failed || scan?.error) {
      nodes.push(
        <MessageNode
          key={`${key}#error`}
          id={`${key}#error`}
          level={level}
          text={scan?.error?.message ?? "The scan failed."}
          testId="file-explorer-storage-level-error"
        />,
      );
    } else if (scan && !state.loading && nodes.length === 0) {
      nodes.push(
        <MessageNode
          key={`${key}#empty`}
          id={`${key}#empty`}
          level={level}
          text={
            scan.mappedCount > 0
              ? "No unmapped items (mapped only)"
              : "No items"
          }
          testId="file-explorer-storage-level-empty"
        />,
      );
    }

    if (scan && !scan.error && scan.moreItems + scan.moreGroups > 0) {
      nodes.push(
        <MessageNode
          key={`${key}#more`}
          id={`${key}#more`}
          level={level}
          text={`${formatCount(scan.moreItems + scan.moreGroups)} more not listed (limit)`}
          testId="file-explorer-storage-level-truncated"
        />,
      );
    }

    if (scan && !scan.error && scan.nextToken) {
      nodes.push(
        <MessageNode
          key={`${key}#continue`}
          id={`${key}#continue`}
          level={level}
          text={state.loading ? "Scanning…" : "Continue scan"}
          testId="file-explorer-storage-level-continue"
          OnClick={() => {
            props.OnContinue(container, prefix);
          }}
        />,
      );
    }

    return nodes;
  };

  const renderContainers = (): React.ReactNode => {
    if (!account) {
      return null;
    }
    const nodes: React.ReactNode[] = account.containers.map((c) => {
      const key = folderKey(c.name, "");
      const isExpanded = c.exists && props.expanded.has(key);
      const used = c.registeredPaths.length > 0;
      return (
        <TreeNode
          key={key}
          isDraggable={false}
          level={2}
          nodeIdentifier={key}
          isToggleable={c.exists}
          isExpanded={isExpanded}
          loading={isExpanded && !!props.scans[key]?.loading}
          onNodeToggle={(expand) => {
            props.OnToggle(c.name, "", expand);
          }}
          onNodeClick={() => {
            props.OnSelect({ kind: "folder", container: c.name, prefix: "" });
          }}
          renderNode={(isSelected) => (
            <NodeContent
              nodeKey={key}
              kind="container"
              name={c.name}
              isSelected={isSelected}
              isExpanded={isExpanded}
              badge={!c.exists ? "Not created" : used ? "Mapped" : "Unused"}
              title={
                used
                  ? `Used by ${c.registeredPaths.join(", ")}`
                  : "No registered path uses this container"
              }
              data={{
                "data-container": c.name,
                "data-used": used ? "true" : "false",
              }}
            />
          )}
        >
          {isExpanded ? renderScan(c.name, "", 3) : null}
        </TreeNode>
      );
    });
    if (account.error) {
      nodes.push(
        <MessageNode
          key="account#error"
          id="account#error"
          level={2}
          text={account.error.message}
          testId="file-explorer-storage-level-error"
        />,
      );
    } else if (account.containers.length === 0) {
      nodes.push(
        <MessageNode
          key="account#empty"
          id="account#empty"
          level={2}
          text="No containers"
          testId="file-explorer-storage-level-empty"
        />,
      );
    }
    if (account.containersTruncated) {
      nodes.push(
        <MessageNode
          key="account#truncated"
          id="account#truncated"
          level={2}
          text="Container list cut off (limit)"
          testId="file-explorer-storage-level-truncated"
        />,
      );
    }
    return nodes;
  };

  return (
    <div
      ref={containerRef}
      className="file-explorer__tree"
      data-testid="file-explorer-storage-tree"
      hidden={props.hidden}
    >
      <TreeView
        selectedIdentifier={selectedKey}
        aria-label={props.displayName}
        dataTestId={"file-explorer-storage-tree-view" as TestId}
      >
        <TreeNode
          isDraggable={false}
          level={0}
          nodeIdentifier={accountNodeKey}
          omitExpandButtonOnZeroLevel={false}
          omitPaddingOnZeroLevel={false}
          isExpanded={accountExpanded}
          loading={accountExpanded && props.accountLoading}
          onNodeToggle={props.OnToggleAccount}
          onNodeClick={() => {
            props.OnSelect({ kind: "account" });
          }}
          renderNode={(isSelected) => (
            <NodeContent
              nodeKey={accountNodeKey}
              kind="account"
              name={account?.accountName ?? props.displayName}
              isSelected={isSelected}
              isExpanded={accountExpanded}
              badge={props.displayName}
            />
          )}
        >
          {/* Padded level 0 renders at level-1 indent, so its children start at 2. */}
          {accountExpanded ? renderContainers() : null}
        </TreeNode>
      </TreeView>
    </div>
  );
};
