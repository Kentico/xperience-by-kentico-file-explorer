import { expect, test } from "@playwright/test";
import { FileExplorerPage } from "./fileExplorerPage";
import { createTempFile, deleteTempFile } from "./fileExplorerClient";
import { WebFarmStub } from "./webFarmStub";

/*
 * File Explorer (Labs) web farm awareness: banner, server switch notice, instance-only delete wording.
 * GetInstances (and ListChildren's server name) are stubbed: see webFarmStub.ts. The content root is instance-only.
 */

test.describe("file explorer (labs) web farm", () => {
  test("shows no banner on a single server", async ({ page }) => {
    const stub = new WebFarmStub("WEB-A", ["WEB-A"]);
    await stub.install(page);
    const explorer = new FileExplorerPage(page);
    const polled = page.waitForRequest((r) =>
      (r.postData() ?? "").includes("GetInstances"),
    );
    await explorer.open();
    await polled;

    await explorer.rootNode("content").click();
    await expect(explorer.childNodes("content", "folder").first()).toBeVisible({
      timeout: 15_000,
    });
    await expect(explorer.instanceBanner()).toHaveCount(0);
    await expect(explorer.instanceSwitched()).toHaveCount(0);
  });

  test("shows the server banner with two servers", async ({ page }) => {
    const stub = new WebFarmStub("WEB-A", ["web-a", "WEB-B"]);
    await stub.install(page);
    const explorer = new FileExplorerPage(page);
    await explorer.open();

    // Case-insensitive match: WEB-A is the first of two.
    await expect(explorer.instanceBanner()).toBeVisible({ timeout: 15_000 });
    await expect(explorer.instanceBanner()).toContainText(
      "web farm server WEB-A (1 of 2)",
    );
    await expect(explorer.instanceBanner()).toHaveAttribute("data-count", "2");

    await page.getByTestId("file-explorer-instance-servers-toggle").click();
    await expect(page.getByTestId("file-explorer-instance-server")).toHaveCount(
      2,
    );
  });

  test("reloads local files when the server changes", async ({ page }) => {
    const stub = new WebFarmStub("WEB-A", ["WEB-A", "WEB-B"]);
    await stub.install(page);
    const explorer = new FileExplorerPage(page);
    await explorer.open();
    await expect(explorer.instanceBanner()).toBeVisible({ timeout: 15_000 });

    await explorer.rootNode("content").click();
    await expect(explorer.childNodes("content", "folder").first()).toBeVisible({
      timeout: 15_000,
    });
    await expect(explorer.instanceSwitched()).toHaveCount(0);

    // The next poll is answered by WEB-B: the content root (instance-only) is listed again.
    stub.current = "WEB-B";
    const reloaded = page.waitForRequest((r) =>
      /name="command"\r?\n\r?\nListChildren/.test(r.postData() ?? ""),
    );
    await WebFarmStub.pollNow(page);
    await expect(explorer.instanceSwitched()).toBeVisible();
    await expect(explorer.instanceSwitched()).toHaveAttribute(
      "data-server",
      "WEB-B",
    );
    await expect(explorer.instanceSwitched()).toContainText(
      "Switched to web farm server WEB-B",
    );
    await reloaded;
    await expect(explorer.childNodes("content", "folder").first()).toBeVisible({
      timeout: 15_000,
    });
    await expect(explorer.instanceBanner()).toContainText(
      "web farm server WEB-B (2 of 2)",
    );

    await page.getByTestId("file-explorer-instance-switched-dismiss").click();
    await expect(explorer.instanceSwitched()).toHaveCount(0);
  });

  test("delete dialog says the delete is instance-only", async ({ page }) => {
    const name = `e2e-web-farm-${Date.now()}.txt`;
    const temp = await createTempFile(name);
    try {
      const stub = new WebFarmStub("WEB-A", ["WEB-A", "WEB-B"]);
      await stub.install(page);
      const explorer = new FileExplorerPage(page);
      await explorer.open();
      await expect(explorer.instanceBanner()).toBeVisible({ timeout: 15_000 });

      await explorer.selectFile(temp.rootId, temp.path);
      await expect(explorer.fileActions()).toHaveAttribute(
        "data-delete-state",
        "available",
      );
      await explorer.deleteButton().click();
      const dialog = page.getByTestId("file-explorer-delete-dialog");
      await expect(dialog).toBeVisible();
      await expect(explorer.deleteInstanceOnly()).toContainText(
        "This deletes the file on web farm server WEB-A only.",
      );
      await dialog.getByRole("button", { name: "Cancel", exact: true }).click();
      await expect(dialog).toBeHidden();
    } finally {
      await deleteTempFile(name);
    }
  });
});
