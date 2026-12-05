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
import { formatMs } from "./format";
import {
  type ExplorerError,
  type NodeRef,
  type RootInfo,
  type TreeNodeInfo,
  nodeKey,
} from "./types";

/** One loaded folder level (a page or more of children). */
export interface TreeLevel {
  items: TreeNodeInfo[];
  nextCursor: string | null;
  loading: boolean;
  error: ExplorerError | null;
  elapsedMs: number | null;
  truncated: boolean;
}

interface ExplorerTreeProps {
  roots: RootInfo[];
  /** Hidden while the tree panel is collapsed; state is kept. */
  hidden?: boolean;
  /** Changes when the selected node should be scrolled into view (search result, open root). */
  revealToken?: number;
  levels: Partial<Record<string, TreeLevel>>;
  expanded: Set<string>;
  selected: NodeRef | null;
  OnToggle: (ref: NodeRef, isExpanded: boolean) => void;
  OnSelect: (ref: NodeRef, isDirectory: boolean) => void;
  OnOpenMount: (rootId: string) => void;
  OnLoadMore: (ref: NodeRef) => void;
}

type NodeKind = "root" | "folder" | "file" | "mount" | "link" | "virtual";

function kindOf(item: TreeNodeInfo): NodeKind {
  if (item.mount) {
    return "mount";
  }
  if (item.isLink) {
    return "link";
  }
  if (item.isVirtual) {
    return "virtual";
  }
  return item.isDirectory ? "folder" : "file";
}

function iconOf(kind: NodeKind, isExpanded: boolean): IconName {
  switch (kind) {
    case "file":
      return "xp-file";
    case "link":
      return "xp-chain";
    case "mount":
      return "xp-cloud";
    case "root":
      return "xp-database";
    case "folder":
    case "virtual":
    default:
      return isExpanded ? "xp-folder-opened" : "xp-folder";
  }
}

const NodeContent = ({
  kind,
  name,
  rootId,
  path,
  isSelected,
  isExpanded,
  badge,
}: {
  kind: NodeKind;
  name: string;
  rootId: string;
  path: string;
  isSelected: boolean;
  isExpanded: boolean;
  badge?: string;
}) => (
  <span
    className="file-explorer__node"
    data-testid="file-explorer-node"
    data-kind={kind}
    data-root={rootId}
    data-path={path}
    title={name}
    data-selected={isSelected ? "true" : undefined}
  >
    <TreeNodeLeadingIcon isSelected={isSelected}>
      <Icon name={iconOf(kind, isExpanded)} />
    </TreeNodeLeadingIcon>
    <span className="file-explorer__label">
      <TreeNodeTitle isSelected={isSelected}>{name}</TreeNodeTitle>
    </span>
    {badge && (
      <span className="file-explorer__badge" data-testid="file-explorer-badge">
        {badge}
      </span>
    )}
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

/** Scrolls a node into view inside the tree's own scroll box (both axes), never the page. */
export function scrollIntoTree(container: HTMLElement, node: HTMLElement) {
  const box = container.getBoundingClientRect();
  const target = node.getBoundingClientRect();
  const margin = 8;
  if (target.top < box.top + margin) {
    container.scrollTop -= box.top + margin - target.top;
  } else if (target.bottom > box.bottom - margin) {
    container.scrollTop += target.bottom - box.bottom + margin;
  }
  if (target.left < box.left + margin) {
    container.scrollLeft -= box.left + margin - target.left;
  } else if (target.right > box.right - margin) {
    // Long labels: show the start of the label rather than its end, and keep ~2 parent levels in view.
    const parentContext = 56;
    container.scrollLeft += Math.min(
      target.right - box.right + margin,
      Math.max(0, target.left - box.left - margin - parentContext),
    );
  }
}

export const ExplorerTree = (props: ExplorerTreeProps) => {
  const selectedKey = props.selected ? nodeKey(props.selected) : undefined;
  const containerRef = useRef<HTMLDivElement>(null);
  const revealToken = props.revealToken ?? 0;

  // Scroll the revealed node into view inside the tree's own scroll box (both axes), never the page.
  useEffect(() => {
    if (revealToken === 0 || props.hidden) {
      return;
    }
    const frame = requestAnimationFrame(() => {
      const container = containerRef.current;
      const node = container?.querySelector<HTMLElement>(
        '[data-testid="file-explorer-node"][data-selected="true"]',
      );
      if (container && node) {
        scrollIntoTree(container, node);
      }
    });
    return () => {
      cancelAnimationFrame(frame);
    };
  }, [revealToken, selectedKey, props.hidden]);

  const mountBadge = (rootId: string): string => {
    const target = props.roots.find((r) => r.id === rootId);
    if (!target) {
      return "Mount";
    }
    return target.kind === "WebRoot"
      ? "Web root"
      : `Mapped · ${target.provider}`;
  };

  const renderLevel = (ref: NodeRef, level: number): React.ReactNode => {
    const key = nodeKey(ref);
    const state = props.levels[key];
    if (!state) {
      return null;
    }

    const nodes: React.ReactNode[] = state.items.map((item) => {
      const childRef = { rootId: ref.rootId, path: item.path };
      const childKey = nodeKey(childRef);
      const kind = kindOf(item);
      const canExpand = kind === "folder" || kind === "virtual";
      const isExpanded = canExpand && props.expanded.has(childKey);

      return (
        <TreeNode
          key={childKey}
          isDraggable={false}
          level={level}
          nodeIdentifier={childKey}
          isToggleable={canExpand}
          isExpanded={isExpanded}
          loading={isExpanded && !!props.levels[childKey]?.loading}
          onNodeToggle={(expand) => {
            props.OnToggle(childRef, expand);
          }}
          onNodeClick={() => {
            if (item.mount) {
              props.OnOpenMount(item.mount.rootId);
            } else {
              props.OnSelect(childRef, item.isDirectory);
            }
          }}
          renderNode={(isSelected) => (
            <NodeContent
              kind={kind}
              name={item.name}
              rootId={ref.rootId}
              path={item.path}
              isSelected={isSelected}
              isExpanded={isExpanded}
              badge={item.mount ? mountBadge(item.mount.rootId) : undefined}
            />
          )}
        >
          {isExpanded ? renderLevel(childRef, level + 1) : null}
        </TreeNode>
      );
    });

    if (state.error) {
      nodes.push(
        <MessageNode
          key={`${key}#error`}
          id={`${key}#error`}
          level={level}
          text={state.error.message}
          testId="file-explorer-level-error"
        />,
      );
    } else if (!state.loading && state.items.length === 0) {
      nodes.push(
        <MessageNode
          key={`${key}#empty`}
          id={`${key}#empty`}
          level={level}
          text="Empty folder"
          testId="file-explorer-level-empty"
        />,
      );
    }

    if (state.nextCursor) {
      nodes.push(
        <MessageNode
          key={`${key}#more`}
          id={`${key}#more`}
          level={level}
          text={state.loading ? "Loading…" : "Load more"}
          testId="file-explorer-load-more"
          OnClick={() => {
            props.OnLoadMore(ref);
          }}
        />,
      );
    }

    if (state.truncated) {
      nodes.push(
        <MessageNode
          key={`${key}#truncated`}
          id={`${key}#truncated`}
          level={level}
          text="Folder is too large to list completely. Use search."
          testId="file-explorer-level-truncated"
        />,
      );
    }

    return nodes;
  };

  return (
    <div
      ref={containerRef}
      className="file-explorer__tree"
      data-testid="file-explorer-tree"
      hidden={props.hidden}
    >
      <TreeView
        selectedIdentifier={selectedKey}
        aria-label="Files"
        dataTestId={"file-explorer-tree-view" as TestId}
      >
        {props.roots.map((root) => {
          const ref = { rootId: root.id, path: "" };
          const key = nodeKey(ref);
          const isExpanded = props.expanded.has(key);
          const state = props.levels[key];

          return (
            <TreeNode
              key={key}
              isDraggable={false}
              level={0}
              nodeIdentifier={key}
              omitExpandButtonOnZeroLevel={false}
              omitPaddingOnZeroLevel={false}
              isExpanded={isExpanded}
              loading={isExpanded && !!state?.loading}
              onNodeToggle={(expand) => {
                props.OnToggle(ref, expand);
              }}
              onNodeClick={() => {
                props.OnSelect(ref, true);
              }}
              renderNode={(isSelected) => (
                <span
                  className="file-explorer__root-row"
                  title={
                    state?.elapsedMs !== null && state?.elapsedMs !== undefined
                      ? `Listed in ${formatMs(state.elapsedMs)}`
                      : undefined
                  }
                >
                  <NodeContent
                    kind="root"
                    name={root.label}
                    rootId={root.id}
                    path=""
                    isSelected={isSelected}
                    isExpanded={isExpanded}
                    badge={root.provider}
                  />
                </span>
              )}
            >
              {/* Padded level 0 renders at level-1 indent, so root children start at 2. */}
              {isExpanded ? renderLevel(ref, 2) : null}
            </TreeNode>
          );
        })}
      </TreeView>
    </div>
  );
};
