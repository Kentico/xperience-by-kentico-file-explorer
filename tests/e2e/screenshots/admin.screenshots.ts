import { expect, test } from "@playwright/test";
import {
  createAzureItems,
  deleteAzureItems,
} from "../admin/fileExplorerClient";
import { FileExplorerPage } from "../admin/fileExplorerPage";
import { FileExplorerStorageView } from "../admin/fileExplorerStoragePage";
import { capture } from "../shared/screenshot";

// README screenshots of the File Explorer administration UI, starting signed in.
test("file explorer", async ({ page }) => {
  const explorer = new FileExplorerPage(page);

  await explorer.open();
  await explorer.rootNode("content").click();
  await expect(explorer.childNodes("content", "folder").first()).toBeVisible({
    timeout: 15_000,
  });
  await expect(explorer.details()).toHaveAttribute("data-state", "loaded");

  await capture(page, "admin-file-explorer");
});

// Assemblies tab with its default filter (Kentico.*).
test("assemblies", async ({ page }) => {
  const explorer = new FileExplorerPage(page);
  await explorer.open();

  await page.getByTestId("file-explorer-tab-assemblies").click();
  await expect(
    page.getByTestId("file-explorer-assembly-row").first(),
  ).toBeVisible({ timeout: 15_000 });
  await expect(
    page.getByTestId("file-explorer-xperience-version"),
  ).toBeVisible();

  await capture(page, "admin-file-explorer-assemblies");
});

// Azure storage tab (add-on) against Azurite, with the E2E sample items under a fixed run folder.
test("azure storage", async ({ page }) => {
  const run = "e2e-sample";
  await deleteAzureItems(run);
  const items = await createAzureItems(run);
  try {
    const explorer = new FileExplorerPage(page);
    await explorer.open();
    const storage = new FileExplorerStorageView(page, items.providerId);
    await storage.open();

    await storage.selectFolder(items.container, `${items.folder}notes/`);
    await storage.selectItem(items.container, items.text);
    await expect(storage.viewer()).toHaveAttribute("data-state", "text", {
      timeout: 15_000,
    });

    await capture(page, "admin-file-explorer-azure-storage");
  } finally {
    await deleteAzureItems(run);
  }
});
