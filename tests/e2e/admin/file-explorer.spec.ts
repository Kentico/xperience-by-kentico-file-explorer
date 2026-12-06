import { expect, test } from "@playwright/test";
import { signInToAdmin } from "./auth";
import { FileExplorerPage } from "./fileExplorerPage";
import {
  createTempFile,
  deleteTempFile,
  ensureViewerUser,
  tempFileExists,
} from "./fileExplorerClient";

/*
 * File Explorer (Labs) smoke: open the app, select the content root, search it, collapse the tree, open a result.
 * Asserts on data-testid / data-* hooks, not on file names or captions.
 */

test.describe("file explorer (labs)", () => {
  test("searches the selected folder", async ({ page }) => {
    const explorer = new FileExplorerPage(page);
    await explorer.open();

    // Nothing selected: search is disabled.
    await expect(explorer.searchScope()).toHaveAttribute("data-state", "none");
    await expect(explorer.searchSubmit()).toBeDisabled();

    // Select the content root: it expands, lists folders and the web root mount, and becomes the search scope.
    await explorer.rootNode("content").click();
    await expect(explorer.childNodes("content", "folder").first()).toBeVisible({
      timeout: 15_000,
    });
    await expect(explorer.childNodes("content", "mount").first()).toBeVisible();
    await expect(explorer.details()).toHaveAttribute("data-state", "loaded");
    await expect(explorer.details()).toHaveAttribute("data-kind", "folder");
    await expect(explorer.searchScope()).toHaveAttribute(
      "data-state",
      "folder",
    );

    // Glob every ASP.NET Core content root matches (appsettings).
    const results = await explorer.search("*.json");
    await expect(results).toBeVisible();
    const items = page.getByTestId("file-explorer-search-result");
    await expect(items.first()).toBeVisible();

    // Collapsing the tree keeps the scope and the results.
    await explorer.treeToggle().click();
    await expect(explorer.files()).toHaveAttribute("data-tree", "collapsed");
    await expect(page.getByTestId("file-explorer-tree")).toBeHidden();
    await expect(explorer.searchScope()).toHaveAttribute(
      "data-state",
      "folder",
    );
    await expect(items.first()).toBeVisible();
    await explorer.treeToggle().click();
    await expect(explorer.files()).toHaveAttribute("data-tree", "expanded");

    // Opening a result (the last one: deepest in sort order) reveals it in the tree and scrolls it into view.
    // The scope becomes the file's parent folder; results and inputs are kept.
    const resultCount = await results.getAttribute("data-count");
    await items.last().getByTestId("file-explorer-search-result-open").click();
    await expect(explorer.details()).toHaveAttribute("data-kind", "file", {
      timeout: 15_000,
    });
    await expect(explorer.selectedNode()).toHaveAttribute("data-kind", "file");
    await expect.poll(() => explorer.selectedNodeIsInTreeViewport()).toBe(true);

    const filePath =
      (await explorer.selectedNode().getAttribute("data-path")) ?? "";
    // Parent folder ("" for a file at the root).
    const parent = filePath.slice(0, Math.max(0, filePath.lastIndexOf("/")));
    await expect(explorer.searchScope()).toHaveAttribute(
      "data-state",
      "parent",
    );
    await expect(explorer.searchScope()).toHaveAttribute(
      "data-root",
      "content",
    );
    await expect(explorer.searchScope()).toHaveAttribute("data-path", parent);
    await expect(explorer.searchSubmit()).toBeEnabled();
    await expect(explorer.searchInput()).toHaveValue("*.json");
    await expect(results).toHaveAttribute("data-count", resultCount ?? "");
  });

  test("views a text file's contents", async ({ page }) => {
    const explorer = new FileExplorerPage(page);
    await explorer.open();

    await explorer.rootNode("content").click();
    await expect(explorer.details()).toHaveAttribute("data-kind", "folder", {
      timeout: 15_000,
    });

    // runtimeconfig is text, not sensitive, and exists in both a project folder (bin/) and a publish output
    // (CI runs from publish output, where Razor views are compiled away).
    await explorer.openFirstSearchResult("*.runtimeconfig.json");
    await expect(explorer.contentAccess()).toHaveAttribute(
      "data-state",
      "available",
    );
    await expect(explorer.contentAccess()).toHaveAttribute("data-kind", "text");

    // Selecting a viewable file opens the viewer in the search column; the attributes panel stays.
    await expect(explorer.viewer()).toHaveAttribute("data-state", "text", {
      timeout: 15_000,
    });
    await expect(explorer.searchPanel()).toBeHidden();
    await expect(explorer.details()).toBeVisible();
    const text = page.getByTestId("file-explorer-viewer-text");
    await expect(text).toBeVisible();
    expect(Number(await text.getAttribute("data-lines"))).toBeGreaterThan(0);

    // Closing brings search back with its results.
    await page.getByTestId("file-explorer-viewer-close").click();
    await expect(explorer.viewer()).toHaveCount(0);
    await expect(explorer.searchPanel()).toBeVisible();
    await expect(
      page.getByTestId("file-explorer-search-result").first(),
    ).toBeVisible();
  });

  test("sensitive files open only from the button", async ({ page }) => {
    const explorer = new FileExplorerPage(page);
    await explorer.open();

    await explorer.rootNode("content").click();
    await expect(explorer.details()).toHaveAttribute("data-kind", "folder", {
      timeout: 15_000,
    });

    // appsettings files are sensitive by default; the admin has the sensitive permission.
    await explorer.openFirstSearchResult("appsettings*.json");
    await expect(explorer.contentAccess()).toHaveAttribute(
      "data-sensitive",
      "true",
    );
    await expect(explorer.contentAccess()).toHaveAttribute(
      "data-state",
      "available",
    );
    await expect(
      page.getByTestId("file-explorer-content-sensitive"),
    ).toBeVisible();
    // Selecting does not open (or audit) it.
    await expect(explorer.viewer()).toHaveCount(0);

    await explorer.viewSensitiveButton().click();
    await expect(explorer.viewer()).toHaveAttribute("data-state", "text", {
      timeout: 15_000,
    });
    await expect(explorer.viewSensitiveButton()).toBeDisabled();
  });

  test("refresh drops cached levels below the selected folder", async ({
    page,
  }) => {
    const explorer = new FileExplorerPage(page);
    await explorer.open();

    // Expand the content root and one of its folders (selecting a folder expands it).
    await explorer.rootNode("content").click();
    const folder = explorer.childNodes("content", "folder").first();
    await expect(folder).toBeVisible({ timeout: 15_000 });
    const folderPath = (await folder.getAttribute("data-path")) ?? "";
    await folder.click();
    const grandchildren = page.locator(
      `[data-testid="file-explorer-node"][data-root="content"][data-path^="${folderPath}/"]`,
    );
    await expect(grandchildren.first()).toBeVisible({ timeout: 15_000 });

    // Refreshing the root reloads its children and collapses the folder: its cached level is gone.
    await explorer.rootNode("content").click();
    await page.getByTestId("file-explorer-refresh").click();
    await expect(folder).toBeVisible({ timeout: 15_000 });
    await expect(grandchildren).toHaveCount(0);
  });
});

/*
 * Phase 3: download and single-file delete. Temp files are written through the E2E endpoints into the mapped
 * ~/App_Data/CMSTemp root and removed in finally blocks. Server refusals are proven by replaying a captured page
 * command with DeleteFile and checking the file still exists, not by trusting the hidden button.
 */
test.describe("file explorer (labs) file actions", () => {
  const uniqueName = (prefix: string, extension: string) =>
    `e2e-${prefix}-${Date.now()}-${Math.floor(Math.random() * 1e6)}.${extension}`;

  test("downloads a regular file", async ({ page }) => {
    const explorer = new FileExplorerPage(page);
    await explorer.open();
    await explorer.rootNode("content").click();
    await expect(explorer.details()).toHaveAttribute("data-kind", "folder", {
      timeout: 15_000,
    });

    await explorer.openFirstSearchResult("*.runtimeconfig.json");
    await expect(explorer.fileActions()).toHaveAttribute(
      "data-download-state",
      "available",
    );

    const download = page.waitForEvent("download");
    await explorer.downloadButton().click();
    const file = await download;
    expect(file.suggestedFilename()).toMatch(/\.runtimeconfig\.json$/i);
    expect(await file.failure()).toBeNull();
    await expect(
      page.getByTestId("file-explorer-download-status"),
    ).toHaveAttribute("data-state", "started");
  });

  test("deletes a temp file and refreshes its folder", async ({ page }) => {
    const name = uniqueName("delete", "txt");
    const temp = await createTempFile(name);
    try {
      const explorer = new FileExplorerPage(page);
      await explorer.open();
      await expect(explorer.mode()).toHaveAttribute("data-mode", "delete");

      await explorer.selectFile(temp.rootId, temp.path);
      await expect(explorer.fileActions()).toHaveAttribute(
        "data-delete-state",
        "available",
      );

      await explorer.deleteButton().click();
      await expect(
        page.getByTestId("file-explorer-delete-dialog"),
      ).toBeVisible();
      await explorer.deleteConfirm().click();

      await expect(explorer.node(temp.rootId, temp.path)).toHaveCount(0, {
        timeout: 15_000,
      });
      await expect(explorer.details()).toHaveAttribute("data-kind", "folder");
      expect(await tempFileExists(name)).toBe(false);
    } finally {
      await deleteTempFile(name);
    }
  });

  test("refuses to delete a delete-disabled file", async ({ page }) => {
    const name = uniqueName("disabled", "dll");
    const temp = await createTempFile(name);
    try {
      const explorer = new FileExplorerPage(page);
      await explorer.open();

      await explorer.selectFile(temp.rootId, temp.path);
      await expect(explorer.fileActions()).toHaveAttribute(
        "data-delete-state",
        "delete-disabled",
      );
      await expect(explorer.deleteButton()).toBeDisabled();

      // The server refuses too: replay a tree request as DeleteFile.
      const response = await explorer.runCommandLike(
        () => page.getByTestId("file-explorer-refresh").click(),
        "ListChildren",
        "DeleteFile",
        { rootId: temp.rootId, path: temp.path },
      );
      const result = (
        response.body as {
          result?: { deleted?: boolean; error?: { code?: string } };
        } | null
      )?.result;
      expect(result?.deleted).toBe(false);
      expect(result?.error?.code).toBe("deleteDisabled");
      expect(await tempFileExists(name)).toBe(true);
    } finally {
      await deleteTempFile(name);
    }
  });

  test("refuses delete for a role without Delete files", async ({
    browser,
  }) => {
    const name = uniqueName("viewer", "txt");
    const viewer = await ensureViewerUser();
    const temp = await createTempFile(name);
    const context = await browser.newContext({
      storageState: { cookies: [], origins: [] },
    });
    try {
      const page = await context.newPage();
      await signInToAdmin(page, viewer);
      const explorer = new FileExplorerPage(page);
      await explorer.open();

      await explorer.selectFile(temp.rootId, temp.path);
      await expect(explorer.fileActions()).toHaveAttribute(
        "data-delete-state",
        "no-permission",
      );
      await expect(explorer.deleteButton()).toBeDisabled();

      const response = await explorer.runCommandLike(
        () => page.getByTestId("file-explorer-refresh").click(),
        "ListChildren",
        "DeleteFile",
        { rootId: temp.rootId, path: temp.path },
      );
      // The page command needs Delete files: refused before the service runs.
      expect(response.status).toBe(403);
      expect(await tempFileExists(name)).toBe(true);
    } finally {
      await context.close();
      await deleteTempFile(name);
    }
  });
});
