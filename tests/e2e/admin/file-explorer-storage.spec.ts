import { expect, test } from "@playwright/test";
import { signInToAdmin } from "./auth";
import {
  type AzureItems,
  azureItemExists,
  createAzureItems,
  deleteAzureItems,
  ensureAzureViewerUser,
  ensureViewerUser,
  uniqueRun,
} from "./fileExplorerClient";
import { FileExplorerPage } from "./fileExplorerPage";
import { FileExplorerStorageView } from "./fileExplorerStoragePage";

/*
 * Azure storage tab (Kentico.Xperience.Labs.FileExplorer.AzureStorage.Admin) against Azurite: Aspire starts it locally, a CI service
 * container in the e2e job. DancingGoat (Development, CI) points the CMSAzure* settings at it and maps the registered path
 * ~/App_Data/FileExplorerE2EAzure to the container e2e-file-explorer. Each test writes its own items under a unique run folder through
 * the E2E endpoints and removes them in finally blocks. Server refusals are proven by replaying a captured page command.
 */

type CommandResult = {
  result?: {
    deleted?: boolean;
    error?: { code?: string } | null;
    content?: unknown;
  };
} | null;

function resultOf(body: unknown) {
  return (body as CommandResult)?.result;
}

test.describe("file explorer (labs) azure storage", () => {
  let run: string;
  let items: AzureItems;

  test.beforeEach(async ({}, testInfo) => {
    run = uniqueRun(`w${testInfo.workerIndex}`);
    items = await createAzureItems(run);
  });

  test.afterEach(async () => {
    await deleteAzureItems(run);
  });

  test("browses containers and folders, mapped vs unmapped", async ({
    page,
  }) => {
    const explorer = new FileExplorerPage(page);
    await explorer.open();
    const storage = new FileExplorerStorageView(page, items.providerId);
    await storage.open();

    // Account overview: the mapped container is used by the registered path.
    await expect(storage.containerRow(items.container)).toHaveAttribute(
      "data-used",
      "true",
    );
    await expect(storage.mappingsTable()).toContainText(
      "~/App_Data/FileExplorerE2EAzure",
    );
    await expect(storage.mappingsTable()).toContainText(
      `${items.container}/${items.mappedPrefix}`,
    );

    // The run folder: one unmapped item at its level, subfolders for the rest.
    await storage.selectFolder(items.container, items.folder);
    await expect(storage.summary()).toHaveAttribute("data-unmapped", "4");
    await expect(storage.summary()).toHaveAttribute("data-mapped", "0");
    await expect(storage.scanItems()).toHaveCount(1);
    await expect(storage.scanItems().first()).toHaveAttribute(
      "data-reason",
      "noMapping",
    );
    await expect(
      storage.folderNode(items.container, `${items.folder}notes/`),
    ).toBeVisible();
    await expect(
      storage.folderNode(items.container, `${items.folder}bin/`),
    ).toBeVisible();
    await expect(
      storage.itemNode(items.container, items.deletable),
    ).toBeVisible();

    // The mapped item's folder holds mapped items only: hidden while "only unmapped" is on, counted, never listed.
    const mappedFolder = `${items.mappedPrefix}/${run}/`;
    await storage.selectFolder(items.container, "");
    await expect(
      storage.folderNode(
        items.container,
        `${items.mappedPrefix.split("/")[0]}/`,
      ),
    ).toBeHidden();
    await storage.onlyUnmapped().click();
    await storage.selectFolder(items.container, mappedFolder);
    await expect(storage.summary()).toHaveAttribute("data-unmapped", "0");
    await expect(storage.summary()).toHaveAttribute("data-mapped", "1");
    await expect(storage.scanItems()).toHaveCount(0);

    // The server refuses mapped items too (they belong to the Files tab).
    const response = await explorer.runCommandLike(
      () => storage.refreshButton().click(),
      "StorageScan",
      "StorageDeleteItem",
      {
        providerId: items.providerId,
        container: items.container,
        name: items.mapped,
      },
    );
    expect(resultOf(response.body)?.deleted).toBe(false);
    expect(resultOf(response.body)?.error?.code).toBe("mapped");
    expect(await azureItemExists(items.mapped)).toBe(true);
  });

  test("shows the mapped item in the Files tab through CMS.IO", async ({
    page,
  }) => {
    const explorer = new FileExplorerPage(page);
    await explorer.open();

    await explorer.selectFile(items.mappedRootId, items.mappedRootPath);
    await expect(explorer.details()).toHaveAttribute("data-kind", "file");
  });

  test("views a text item", async ({ page }) => {
    const explorer = new FileExplorerPage(page);
    await explorer.open();
    const storage = new FileExplorerStorageView(page, items.providerId);
    await storage.open();

    await storage.selectFolder(items.container, `${items.folder}notes/`);
    await storage.selectItem(items.container, items.text);
    await expect(storage.reason()).toHaveAttribute("data-reason", "noMapping");
    await expect(storage.contentAccess()).toHaveAttribute("data-kind", "text");
    await expect(storage.contentAccess()).toHaveAttribute(
      "data-sensitive",
      "false",
    );

    // Viewable items open on selection.
    await expect(storage.viewer()).toHaveAttribute("data-state", "text", {
      timeout: 15_000,
    });
    const text = storage.root().getByTestId("file-explorer-viewer-text");
    await expect(text).toHaveAttribute("data-lines", "3");
    await expect(text).toContainText("File Explorer E2E unmapped item");

    await storage.root().getByTestId("file-explorer-viewer-close").click();
    await expect(storage.viewer()).toHaveCount(0);
    await expect(storage.scope()).toBeVisible();
  });

  test("sensitive items open only from the button", async ({ page }) => {
    const explorer = new FileExplorerPage(page);
    await explorer.open();
    const storage = new FileExplorerStorageView(page, items.providerId);
    await storage.open();

    await storage.selectFolder(items.container, `${items.folder}notes/`);
    await storage.selectItem(items.container, items.sensitive);
    await expect(storage.contentAccess()).toHaveAttribute(
      "data-sensitive",
      "true",
    );
    // Selecting does not open (or audit) it.
    await expect(storage.viewer()).toHaveCount(0);
    await expect(storage.viewButton()).toBeEnabled();

    await storage.viewButton().click();
    await expect(storage.viewer()).toHaveAttribute("data-state", "text", {
      timeout: 15_000,
    });
    await expect(storage.viewButton()).toBeDisabled();
  });

  test("downloads an item", async ({ page }) => {
    const explorer = new FileExplorerPage(page);
    await explorer.open();
    const storage = new FileExplorerStorageView(page, items.providerId);
    await storage.open();

    await storage.selectFolder(items.container, `${items.folder}notes/`);
    await storage.selectItem(items.container, items.text);
    await expect(storage.fileActions()).toHaveAttribute(
      "data-download-state",
      "available",
    );

    const download = page.waitForEvent("download");
    await storage.downloadButton().click();
    const file = await download;
    expect(file.suggestedFilename()).toBe("readme.txt");
    expect(await file.failure()).toBeNull();
    await expect(
      storage.root().getByTestId("file-explorer-download-status"),
    ).toHaveAttribute("data-state", "started");
  });

  test("deletes an unmapped item and refreshes its folder", async ({
    page,
  }) => {
    const explorer = new FileExplorerPage(page);
    await explorer.open();
    const storage = new FileExplorerStorageView(page, items.providerId);
    await storage.open();

    await storage.selectFolder(items.container, items.folder);
    await storage.selectItem(items.container, items.deletable);
    await expect(storage.fileActions()).toHaveAttribute(
      "data-delete-state",
      "available",
    );

    await storage.deleteButton().click();
    await expect(page.getByTestId("file-explorer-delete-dialog")).toBeVisible();
    await storage.deleteConfirm().click();

    await expect(
      storage.itemNode(items.container, items.deletable),
    ).toHaveCount(0, { timeout: 15_000 });
    await expect(storage.scope()).toHaveAttribute("data-prefix", items.folder);
    expect(await azureItemExists(items.deletable)).toBe(false);
  });

  test("refuses to delete a delete-disabled item", async ({ page }) => {
    const explorer = new FileExplorerPage(page);
    await explorer.open();
    const storage = new FileExplorerStorageView(page, items.providerId);
    await storage.open();

    await storage.selectFolder(items.container, `${items.folder}bin/`);
    await storage.selectItem(items.container, items.deleteDisabled);
    await expect(storage.fileActions()).toHaveAttribute(
      "data-delete-state",
      "delete-disabled",
    );
    await expect(storage.deleteButton()).toBeDisabled();

    // The server refuses too: replay a scan request as StorageDeleteItem.
    const response = await explorer.runCommandLike(
      () => storage.refreshButton().click(),
      "StorageScan",
      "StorageDeleteItem",
      {
        providerId: items.providerId,
        container: items.container,
        name: items.deleteDisabled,
      },
    );
    expect(resultOf(response.body)?.deleted).toBe(false);
    expect(resultOf(response.body)?.error?.code).toBe("deleteDisabled");
    expect(await azureItemExists(items.deleteDisabled)).toBe(true);
  });

  test("refuses delete and sensitive contents for a role without those permissions", async ({
    browser,
  }) => {
    const viewer = await ensureAzureViewerUser();
    const context = await browser.newContext({
      storageState: { cookies: [], origins: [] },
    });
    try {
      const page = await context.newPage();
      await signInToAdmin(page, viewer);
      const explorer = new FileExplorerPage(page);
      await explorer.open();
      // Browse Azure storage without Delete files: the tab is there, delete is not.
      await expect(explorer.mode()).toHaveAttribute("data-mode", "read-only");
      const storage = new FileExplorerStorageView(page, items.providerId);
      await storage.open();

      await storage.selectFolder(items.container, items.folder);
      await storage.selectItem(items.container, items.deletable);
      await expect(storage.fileActions()).toHaveAttribute(
        "data-delete-state",
        "no-permission",
      );
      await expect(storage.deleteButton()).toBeDisabled();

      const deleteResponse = await explorer.runCommandLike(
        () => storage.refreshButton().click(),
        "StorageScan",
        "StorageDeleteItem",
        {
          providerId: items.providerId,
          container: items.container,
          name: items.deletable,
        },
      );
      expect(resultOf(deleteResponse.body)?.deleted).toBe(false);
      expect(resultOf(deleteResponse.body)?.error?.code).toBe(
        "deleteNotPermitted",
      );
      expect(await azureItemExists(items.deletable)).toBe(true);

      // No View sensitive contents: the button is off and the server refuses the read.
      await storage.selectFolder(items.container, `${items.folder}notes/`);
      await storage.selectItem(items.container, items.sensitive);
      await expect(storage.viewButton()).toBeDisabled();
      const readResponse = await explorer.runCommandLike(
        () => storage.refreshButton().click(),
        "StorageScan",
        "StorageReadContent",
        {
          providerId: items.providerId,
          container: items.container,
          name: items.sensitive,
        },
      );
      expect(resultOf(readResponse.body)?.error?.code).toBe("sensitive");
      expect(resultOf(readResponse.body)?.content ?? null).toBeNull();
    } finally {
      await context.close();
    }
  });

  test("hides the tab and refuses commands for a role without Browse Azure storage", async ({
    browser,
  }) => {
    const viewer = await ensureViewerUser();
    const context = await browser.newContext({
      storageState: { cookies: [], origins: [] },
    });
    try {
      const page = await context.newPage();
      await signInToAdmin(page, viewer);
      const explorer = new FileExplorerPage(page);
      await explorer.open();
      const storage = new FileExplorerStorageView(page, items.providerId);
      await expect(storage.tab()).toHaveCount(0);
      await expect(storage.root()).toHaveCount(0);

      // Storage commands check the provider's permission in code: 403 before the service runs.
      const accountResponse = await explorer.runCommandLike(
        () => explorer.rootNode("content").click(),
        "ListChildren",
        "StorageGetAccount",
        { providerId: items.providerId },
      );
      expect(accountResponse.status).toBe(403);

      const deleteResponse = await explorer.runCommandLike(
        () => page.getByTestId("file-explorer-refresh").click(),
        "ListChildren",
        "StorageDeleteItem",
        {
          providerId: items.providerId,
          container: items.container,
          name: items.deletable,
        },
      );
      expect(deleteResponse.status).toBe(403);
      expect(await azureItemExists(items.deletable)).toBe(true);
    } finally {
      await context.close();
    }
  });
});
