import { expect, type Locator, type Page } from "@playwright/test";
import { adminBaseUrl } from "../shared/config";

/** The File Explorer (Labs) admin application (FileExplorerPage + FileExplorerTemplate). Uses data-testid hooks only. */
export class FileExplorerPage {
  constructor(private readonly page: Page) {}

  /** Opens the application root, which redirects to its Files child page. */
  async open(): Promise<void> {
    await this.page.goto(`${adminBaseUrl}/file-explorer-labs`);
    await expect(this.page).toHaveURL(/\/file-explorer-labs\/files/i, {
      timeout: 15_000,
    });
    await expect(this.root()).toHaveAttribute("data-state", "enabled", {
      timeout: 15_000,
    });
  }

  root(): Locator {
    return this.page.getByTestId("file-explorer");
  }

  rootNode(rootId: string): Locator {
    return this.page.locator(
      `[data-testid="file-explorer-node"][data-kind="root"][data-root="${rootId}"]`,
    );
  }

  /** Child nodes (any depth) of a root, optionally of one kind. */
  childNodes(rootId: string, kind?: string): Locator {
    const kindFilter = kind
      ? `[data-kind="${kind}"]`
      : ':not([data-kind="root"])';
    return this.page.locator(
      `[data-testid="file-explorer-node"][data-root="${rootId}"]${kindFilter}`,
    );
  }

  tree(): Locator {
    return this.page.getByTestId("file-explorer-tree");
  }

  selectedNode(): Locator {
    return this.page.locator(
      '[data-testid="file-explorer-node"][data-selected="true"]',
    );
  }

  /** True when the selected node's box lies inside the tree's visible scroll box. */
  async selectedNodeIsInTreeViewport(): Promise<boolean> {
    const tree = await this.tree().boundingBox();
    const node = await this.selectedNode().boundingBox();
    if (!tree || !node) {
      return false;
    }
    return (
      node.y >= tree.y &&
      node.y + node.height <= tree.y + tree.height &&
      node.x >= tree.x &&
      node.x < tree.x + tree.width
    );
  }

  details(): Locator {
    return this.page.getByTestId("file-explorer-details");
  }

  files(): Locator {
    return this.page.getByTestId("file-explorer-files");
  }

  treeToggle(): Locator {
    return this.page.getByTestId("file-explorer-tree-toggle");
  }

  searchScope(): Locator {
    return this.page.getByTestId("file-explorer-search-scope");
  }

  searchSubmit(): Locator {
    return this.page.getByTestId("file-explorer-search-submit");
  }

  /** The admin Input may put the test id on the input or on its wrapper. */
  searchInput(): Locator {
    return this.page.locator(
      'input[data-testid="file-explorer-search-input"], [data-testid="file-explorer-search-input"] input',
    );
  }

  /**
   * Contents section of the attributes panel (files only).
   * data-state: available | unsupported | sensitive-no-permission; data-sensitive: true | false.
   */
  contentAccess(): Locator {
    return this.page.getByTestId("file-explorer-content-access");
  }

  /** Opens a sensitive file in the viewer (sensitive files don't open on selection). */
  viewSensitiveButton(): Locator {
    return this.page.getByTestId("file-explorer-view-sensitive");
  }

  /** Content viewer; data-state: loading | text | image | error. */
  viewer(): Locator {
    return this.page.getByTestId("file-explorer-viewer");
  }

  searchPanel(): Locator {
    return this.page.getByTestId("file-explorer-search");
  }

  /** Searches the selected folder and opens the first result in the tree and attributes panel. */
  async openFirstSearchResult(query: string): Promise<void> {
    const results = await this.search(query);
    const first = results.getByTestId("file-explorer-search-result").first();
    await expect(first).toBeVisible();
    await first.getByTestId("file-explorer-search-result-open").click();
    await expect(this.details()).toHaveAttribute("data-kind", "file", {
      timeout: 15_000,
    });
  }

  /** Download and Delete for the selected file. data-download-state / data-delete-state: why each is (not) available. */
  fileActions(): Locator {
    return this.page.getByTestId("file-explorer-file-actions");
  }

  downloadButton(): Locator {
    return this.page.getByTestId("file-explorer-download");
  }

  deleteButton(): Locator {
    return this.page.getByTestId("file-explorer-delete");
  }

  /** The admin Dialog does not render its actions' dataTestId, so the confirm button is found by role inside the dialog. */
  deleteConfirm(): Locator {
    return this.page
      .getByTestId("file-explorer-delete-dialog")
      .getByRole("button", { name: "Delete", exact: true });
  }

  /** Web farm banner (more than one active server): data-server, data-count. */
  instanceBanner(): Locator {
    return this.page.getByTestId("file-explorer-instance-banner");
  }

  /** Notice after the page started talking to another web farm server: data-server. */
  instanceSwitched(): Locator {
    return this.page.getByTestId("file-explorer-instance-switched");
  }

  /** Delete dialog line for a file that exists only on this instance (more than one active server). */
  deleteInstanceOnly(): Locator {
    return this.page.getByTestId("file-explorer-delete-instance-only");
  }

  /** Header mode: data-mode = delete | read-only. */
  mode(): Locator {
    return this.page.getByTestId("file-explorer-mode");
  }

  /** Expands a root, then each folder on the way, and selects the file (tree clicks only). */
  async selectFile(rootId: string, path: string): Promise<void> {
    await this.rootNode(rootId).click();
    const segments = path.split("/");
    let current = "";
    for (const segment of segments.slice(0, -1)) {
      current = current ? `${current}/${segment}` : segment;
      const folder = this.node(rootId, current);
      await expect(folder).toBeVisible({ timeout: 15_000 });
      await folder.click();
    }
    const file = this.node(rootId, path);
    await expect(file).toBeVisible({ timeout: 15_000 });
    await file.click();
    await expect(this.details()).toHaveAttribute("data-kind", "file", {
      timeout: 15_000,
    });
  }

  node(rootId: string, path: string): Locator {
    return this.page.locator(
      `[data-testid="file-explorer-node"][data-root="${rootId}"][data-path="${path}"]`,
    );
  }

  /**
   * Runs a page command of the File Explorer page directly, the way the admin client does: captures the request the client
   * sends for `trigger` (any File Explorer command) and replays it with another command name and data. Proves the server
   * refuses what the UI hides. Returns the HTTP status and the parsed JSON body (null when not JSON).
   */
  async runCommandLike(
    trigger: () => Promise<void>,
    triggerCommand: string,
    command: string,
    data: unknown,
  ): Promise<{ status: number; body: unknown }> {
    const captured = this.page.waitForRequest(
      (r) =>
        r.method() === "POST" && (r.postData() ?? "").includes(triggerCommand),
    );
    await trigger();
    const request = await captured;
    // Page commands post multipart fields: path (page path), command, data (JSON).
    const pagePath = /name="path"\r?\n\r?\n([^\r\n]*)/.exec(
      request.postData() ?? "",
    )?.[1];
    // HTTP/2 pseudo-headers (:authority etc.) and body headers are not sent again; cookies come from the context.
    const headers = Object.fromEntries(
      Object.entries(await request.allHeaders()).filter(
        ([name]) => !name.startsWith(":") && name !== "cookie",
      ),
    );
    delete headers["content-length"];
    delete headers["content-type"];
    const response = await this.page.request.post(request.url(), {
      headers,
      multipart: {
        path: pagePath ?? "",
        command,
        data: JSON.stringify(data),
      },
    });
    let body: unknown;
    try {
      body = await response.json();
    } catch {
      body = null;
    }
    return { status: response.status(), body };
  }

  async search(query: string): Promise<Locator> {
    await this.searchInput().fill(query);
    await this.searchSubmit().click();
    const status = this.page.getByTestId("file-explorer-search-status");
    await expect(status).toHaveAttribute("data-state", "done", {
      timeout: 30_000,
    });
    return this.page.getByTestId("file-explorer-search-results");
  }
}
