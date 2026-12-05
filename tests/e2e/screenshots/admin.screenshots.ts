import { expect, test } from "@playwright/test";
import { FileExplorerPage } from "../admin/fileExplorerPage";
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
