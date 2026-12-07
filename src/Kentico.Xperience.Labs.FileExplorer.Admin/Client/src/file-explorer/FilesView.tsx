import {
  Button,
  ButtonColor,
  ButtonSize,
  Spinner,
  type TestId,
} from "@kentico/xperience-admin-components";
import { useCallback, useLayoutEffect, useMemo, useRef, useState } from "react";
import { ContentViewer } from "./ContentViewer";
import { DetailsPanel } from "./DetailsPanel";
import { ExplorerTree, type TreeLevel } from "./ExplorerTree";
import {
  InstanceBanner,
  InstanceLocalHiddenNotice,
  InstanceSwitchedNotice,
} from "./InstanceNotices";
import { SearchPanel, type SearchScope } from "./SearchPanel";
import {
  type ContentLimits,
  type FilePermissions,
  type ListChildrenResult,
  type NodeRef,
  type RootInfo,
  type SearchLimits,
  commandNames,
  nodeKey,
  parentPath,
} from "./types";
import { useExplorerCommand } from "./useExplorerCommand";
import { useWebFarmInstances } from "./useWebFarmInstances";

interface FilesViewProps {
  roots: RootInfo[];
  /** Instance-only roots are left out by configuration (InstanceLocalFiles). */
  instanceLocalFilesHidden: boolean;
  limits: SearchLimits | null;
  contentLimits: ContentLimits | null;
  canViewSensitive: boolean;
  permissions: FilePermissions;
}

interface ListParams {
  rootId: string;
  path: string;
  cursor: string | null;
}

export const FilesView = (props: FilesViewProps) => {
  const run = useExplorerCommand();
  const [levels, setLevels] = useState<Partial<Record<string, TreeLevel>>>({});
  const [expanded, setExpanded] = useState<Set<string>>(new Set());
  const [selected, setSelected] = useState<{
    ref: NodeRef;
    isDirectory: boolean;
  } | null>(null);
  const [refreshToken, setRefreshToken] = useState(0);
  const levelsRef = useRef(levels);
  const expandedRef = useRef(expanded);
  useLayoutEffect(() => {
    levelsRef.current = levels;
    expandedRef.current = expanded;
  });

  /** Roots whose files exist only on the instance serving the request. */
  const localRootIds = useMemo(
    () => new Set(props.roots.filter((r) => r.instanceLocal).map((r) => r.id)),
    [props.roots],
  );
  /** Last web farm server seen (instances poll or a ListChildren response). */
  const lastServerRef = useRef<string | null>(null);
  const [server, setServer] = useState<string | null>(null);
  /** Server the page switched to (dismissible notice); null = no notice. */
  const [switchedTo, setSwitchedTo] = useState<string | null>(null);
  /** Set below once loadLevel and the view state exist; loadLevel reports each response's server through it. */
  const noteServerRef = useRef<
    (name: string | null | undefined, keepKey: string | null) => void
  >(() => undefined);

  const rootLabel = useCallback(
    (rootId: string) =>
      props.roots.find((r) => r.id === rootId)?.label ?? rootId,
    [props.roots],
  );

  const [treeCollapsed, setTreeCollapsed] = useState(false);
  const [revealToken, setRevealToken] = useState(0);

  // Search runs in the selected folder, or in the selected file's parent folder (the root for top-level files).
  const scope: SearchScope | null = useMemo(() => {
    if (!selected) {
      return null;
    }
    const path = selected.isDirectory
      ? selected.ref.path
      : parentPath(selected.ref.path);
    const rootId = selected.ref.rootId;
    return {
      rootId,
      path,
      label: path ? `${rootLabel(rootId)}/${path}` : rootLabel(rootId),
      fromFile: !selected.isDirectory,
    };
  }, [selected, rootLabel]);

  /** Loads one page of a folder. Without a cursor the level is replaced (first load / refresh). Returns the page (undefined on failure). */
  const loadLevel = useCallback(
    async (
      ref: NodeRef,
      cursor: string | null = null,
    ): Promise<ListChildrenResult | undefined> => {
      const key = nodeKey(ref);
      setLevels((prev) => ({
        ...prev,
        [key]: {
          items: prev[key]?.items ?? [],
          nextCursor: prev[key]?.nextCursor ?? null,
          loading: true,
          error: null,
          elapsedMs: prev[key]?.elapsedMs ?? null,
          truncated: prev[key]?.truncated ?? false,
        },
      }));

      let response: ListChildrenResult | undefined;
      try {
        response = await run<ListChildrenResult, ListParams>(
          commandNames.listChildren,
          {
            rootId: ref.rootId,
            path: ref.path,
            cursor,
          },
        );
      } catch {
        response = undefined;
      }
      // A command and the poll can hit different instances: this response's server counts too.
      noteServerRef.current(response?.serverName, key);

      setLevels((prev) => {
        const previousItems = cursor ? (prev[key]?.items ?? []) : [];
        return {
          ...prev,
          [key]: response
            ? {
                items: [...previousItems, ...response.items],
                nextCursor: response.nextCursor,
                loading: false,
                error: response.error,
                elapsedMs: response.elapsedMs,
                truncated: response.truncated,
              }
            : {
                items: previousItems,
                nextCursor: null,
                loading: false,
                error: {
                  code: "failed",
                  message: "The folder could not be loaded.",
                },
                elapsedMs: null,
                truncated: false,
              },
        };
      });
      return response;
    },
    [run],
  );

  /** Expands a folder, loading its first page if not cached. Returns the loaded items and cursor (cached or new). */
  const expand = useCallback(
    async (
      ref: NodeRef,
    ): Promise<
      Pick<ListChildrenResult, "items" | "nextCursor"> | undefined
    > => {
      const key = nodeKey(ref);
      setExpanded((prev) => new Set(prev).add(key));
      const cached = levelsRef.current[key];
      if (cached) {
        return cached;
      }
      return loadLevel(ref);
    },
    [loadLevel],
  );

  const toggle = useCallback(
    (ref: NodeRef, isExpanded: boolean) => {
      if (isExpanded) {
        void expand(ref);
      } else {
        setExpanded((prev) => {
          const next = new Set(prev);
          next.delete(nodeKey(ref));
          return next;
        });
      }
    },
    [expand],
  );

  /** File shown in the viewer (in place of search). Closed on selection change; opened when the new file's details show it is viewable (sensitive files: from the button). */
  const [viewing, setViewing] = useState<NodeRef | null>(null);
  /** Viewer open and another file picked: the viewer column holds a placeholder until its details say whether it opens (no search flash). */
  const [pendingView, setPendingView] = useState(false);
  const viewingRef = useRef(viewing);
  useLayoutEffect(() => {
    viewingRef.current = viewing;
  });

  const select = useCallback(
    (ref: NodeRef, isDirectory: boolean) => {
      setSelected({ ref, isDirectory });
      const current = viewingRef.current;
      const same = current !== null && nodeKey(current) === nodeKey(ref);
      setPendingView(current !== null && !isDirectory && !same);
      if (!same) {
        setViewing(null);
      }
      if (isDirectory) {
        void expand(ref);
      }
    },
    [expand],
  );

  /** Expands a folder and loads more pages until childPath is listed (or the folder ends). */
  const expandTo = useCallback(
    async (folder: NodeRef, childPath: string) => {
      let page = await expand(folder);
      let listed = page?.items.some((i) => i.path === childPath) ?? false;
      while (page?.nextCursor && !listed) {
        page = await loadLevel(folder, page.nextCursor);
        listed = page?.items.some((i) => i.path === childPath) ?? false;
      }
    },
    [expand, loadLevel],
  );

  /** Expands every ancestor (loading levels and pages as needed) and selects the node. */
  const reveal = useCallback(
    async (ref: NodeRef, isDirectory: boolean) => {
      if (ref.path === "") {
        await expand(ref);
      } else {
        const segments = ref.path.split("/").filter((s) => s);
        let current = "";
        for (const segment of segments) {
          const child = current ? `${current}/${segment}` : segment;
          await expandTo({ rootId: ref.rootId, path: current }, child);
          current = child;
        }
      }
      select(ref, isDirectory);
      setRevealToken((t) => t + 1);
    },
    [expand, expandTo, select],
  );

  /** Opens a root (mount links, skipped-mount links) and scrolls it into view. */
  const openRoot = useCallback(
    (rootId: string) => void reveal({ rootId, path: "" }, true),
    [reveal],
  );

  /**
   * Reloads the selected folder (or the selected file's folder) and drops every cached level below it,
   * collapsing its subfolders, so no deeper level shows stale data. Subfolders reload when expanded again.
   */
  const refresh = () => {
    if (!selected) {
      return;
    }
    refreshFolder(
      selected.isDirectory
        ? selected.ref
        : { rootId: selected.ref.rootId, path: parentPath(selected.ref.path) },
    );
  };

  /** After a delete: close the viewer if it showed the file, select the file's folder and reload that level. */
  const onDeleted = (ref: NodeRef) => {
    const folder = { rootId: ref.rootId, path: parentPath(ref.path) };
    setViewing((current) =>
      current && nodeKey(current) === nodeKey(ref) ? null : current,
    );
    setSelected({ ref: folder, isDirectory: true });
    setExpanded((prev) => new Set(prev).add(nodeKey(folder)));
    refreshFolder(folder);
  };

  const isLocalKey = (key: string) =>
    localRootIds.has(key.substring(0, key.indexOf("|")));

  /**
   * Another web farm server answered: drop cached levels of instance-only roots (other roots keep theirs).
   * keepKey: level just listed by the new server (kept). reload: reload the expanded instance-only roots (poll only,
   * so responses from yet another server cannot start a reload loop).
   */
  const resetLocalLevels = (keepKey: string | null, reload: boolean) => {
    const reloadRoots = reload
      ? props.roots.filter(
          (r) =>
            r.instanceLocal &&
            expandedRef.current.has(nodeKey({ rootId: r.id, path: "" })),
        )
      : [];
    const reloadKeys = new Set(
      reloadRoots.map((r) => nodeKey({ rootId: r.id, path: "" })),
    );
    setLevels((prev) => {
      const next: Partial<Record<string, TreeLevel>> = {};
      for (const key of Object.keys(prev)) {
        if (!isLocalKey(key) || key === keepKey) {
          next[key] = prev[key];
        }
      }
      return next;
    });
    setExpanded(
      (prev) =>
        new Set(
          [...prev].filter(
            (key) => !isLocalKey(key) || key === keepKey || reloadKeys.has(key),
          ),
        ),
    );
    setViewing((current) =>
      current && localRootIds.has(current.rootId) ? null : current,
    );
    if (selected && localRootIds.has(selected.ref.rootId)) {
      setRefreshToken((t) => t + 1);
    }
    for (const root of reloadRoots) {
      void loadLevel({ rootId: root.id, path: "" });
    }
  };

  const noteServer = (
    name: string | null | undefined,
    keepKey: string | null,
  ) => {
    if (!name) {
      return;
    }
    const previous = lastServerRef.current;
    lastServerRef.current = name;
    setServer(name);
    if (
      previous === null ||
      previous.toLowerCase() === name.toLowerCase() ||
      localRootIds.size === 0
    ) {
      return;
    }
    resetLocalLevels(keepKey, keepKey === null);
    setSwitchedTo(name);
  };
  useLayoutEffect(() => {
    noteServerRef.current = noteServer;
  });

  const instances = useWebFarmInstances((result) => {
    noteServerRef.current(result.currentServer, null);
  });
  const multiInstance = (instances?.servers.length ?? 0) > 1;
  const shownServer = server ?? instances?.currentServer ?? null;
  const instanceOnlyServer =
    multiInstance && selected && localRootIds.has(selected.ref.rootId)
      ? shownServer
      : null;

  const refreshFolder = (folder: NodeRef) => {
    const isDescendant = (key: string) =>
      folder.path === ""
        ? key.startsWith(`${folder.rootId}|`) && key !== nodeKey(folder)
        : key.startsWith(`${nodeKey(folder)}/`);
    setLevels((prev) => {
      const next: Partial<Record<string, TreeLevel>> = {};
      for (const key of Object.keys(prev)) {
        if (!isDescendant(key)) {
          next[key] = prev[key];
        }
      }
      return next;
    });
    setExpanded(
      (prev) => new Set([...prev].filter((key) => !isDescendant(key))),
    );
    void loadLevel(folder);
    setRefreshToken((t) => t + 1);
  };

  const showBanner =
    multiInstance && localRootIds.size > 0 && shownServer !== null;
  const notices = (props.instanceLocalFilesHidden ||
    showBanner ||
    switchedTo !== null) && (
    <div className="file-explorer__notices">
      {props.instanceLocalFilesHidden && <InstanceLocalHiddenNotice />}
      {showBanner && instances && (
        <InstanceBanner server={shownServer} servers={instances.servers} />
      )}
      {switchedTo !== null && (
        <InstanceSwitchedNotice
          server={switchedTo}
          OnDismiss={() => {
            setSwitchedTo(null);
          }}
        />
      )}
    </div>
  );

  return (
    <div className="file-explorer__files-view">
      {notices}
      <div
        className={
          treeCollapsed
            ? "file-explorer__files file-explorer__files--tree-collapsed"
            : "file-explorer__files"
        }
        data-testid="file-explorer-files"
        data-tree={treeCollapsed ? "collapsed" : "expanded"}
      >
        <aside className="file-explorer__panel file-explorer__tree-panel">
          <header className="file-explorer__panel-header">
            <Button
              icon={
                treeCollapsed ? "xp-panel-left-open" : "xp-panel-left-close"
              }
              size={ButtonSize.XS}
              color={ButtonColor.Tertiary}
              borderless
              title={treeCollapsed ? "Expand tree" : "Collapse tree"}
              aria-label={treeCollapsed ? "Expand tree" : "Collapse tree"}
              onClick={() => {
                setTreeCollapsed((c) => !c);
              }}
              dataTestId={"file-explorer-tree-toggle" as TestId}
            />
            <h3 className="file-explorer__title file-explorer__tree-only">
              Roots
            </h3>
            <span className="file-explorer__tree-only">
              <Button
                label="Refresh"
                icon="xp-rotate-right"
                size={ButtonSize.XS}
                color={ButtonColor.Tertiary}
                disabled={!selected}
                onClick={refresh}
                dataTestId={"file-explorer-refresh" as TestId}
              />
            </span>
          </header>
          {props.roots.length === 0 && (
            <p
              className="file-explorer__muted file-explorer__tree-only"
              data-testid="file-explorer-no-roots"
            >
              No roots to show.
            </p>
          )}
          <ExplorerTree
            hidden={treeCollapsed}
            revealToken={revealToken}
            roots={props.roots}
            levels={levels}
            expanded={expanded}
            selected={selected?.ref ?? null}
            OnToggle={toggle}
            OnSelect={select}
            OnOpenMount={openRoot}
            OnLoadMore={(ref) =>
              void loadLevel(ref, levels[nodeKey(ref)]?.nextCursor ?? null)
            }
          />
        </aside>

        {/* Search stays mounted under the viewer so its inputs and results survive. */}
        <SearchPanel
          hidden={viewing !== null || pendingView}
          scope={scope}
          limits={props.limits}
          OnOpenResult={(ref, isDirectory) => void reveal(ref, isDirectory)}
          OnOpenRoot={openRoot}
        />
        {pendingView && !viewing && (
          <section
            className="file-explorer__panel file-explorer__viewer"
            data-testid="file-explorer-viewer-pending"
          >
            <Spinner />
          </section>
        )}
        {viewing && (
          <ContentViewer
            key={nodeKey(viewing)}
            target={viewing}
            limits={props.contentLimits}
            OnClose={() => {
              setViewing(null);
            }}
          />
        )}
        <DetailsPanel
          selected={selected?.ref ?? null}
          refreshToken={refreshToken}
          OnOpenRoot={openRoot}
          canViewSensitive={props.canViewSensitive}
          contentLimits={props.contentLimits}
          viewing={
            viewing !== null &&
            selected !== null &&
            nodeKey(viewing) === nodeKey(selected.ref)
          }
          OnViewContents={setViewing}
          OnLoaded={(viewable) => {
            setPendingView(false);
            if (viewable) {
              setViewing(viewable);
            }
          }}
          permissions={props.permissions}
          instanceOnlyServer={instanceOnlyServer}
          OnDeleted={onDeleted}
        />
      </div>
    </div>
  );
};
