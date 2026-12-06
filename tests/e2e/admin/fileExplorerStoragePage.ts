import { expect, type Locator, type Page } from "@playwright/test";

/**
 * One external storage tab of File Explorer (Labs) (StorageAccountView, StorageTree, StorageDetailsPanel). Every locator is scoped to
 * the tab's root (`data-provider`), so the hidden Files tab never matches. Uses data-testid / data-* hooks only.
 */
export class FileExplorerStorageView {
  constructor(
    private readonly page: Page,
    readonly providerId: string,
  ) {}

  tab(): Locator {
    return this.page.getByTestId(
      `file-explorer-tab-storage-${this.providerId}`,
    );
  }

  /** Opens the tab and waits until the account (containers) is loaded. */
  async open(): Promise<void> {
    await this.tab().click();
    await expect(this.root()).toHaveAttribute("data-state", "configured");
    await expect(this.details()).toHaveAttribute("data-state", "loaded", {
      timeout: 30_000,
    });
  }

  root(): Locator {
    return this.page.locator(
      `[data-testid="file-explorer-storage"][data-provider="${this.providerId}"]`,
    );
  }

  details(): Locator {
    return this.root().getByTestId("file-explorer-storage-details");
  }

  /** Row of the account overview's container table; data-used: true when a registered path uses the container. */
  containerRow(container: string): Locator {
    return this.root().locator(
      `[data-testid="file-explorer-storage-container"][data-container="${container}"]`,
    );
  }

  mappingsTable(): Locator {
    return this.root().getByTestId("file-explorer-storage-mappings");
  }

  containerNode(container: string): Locator {
    return this.root().locator(
      `[data-testid="file-explorer-storage-node"][data-kind="container"][data-container="${container}"]`,
    );
  }

  folderNode(container: string, prefix: string): Locator {
    return this.root().locator(
      `[data-testid="file-explorer-storage-node"][data-kind="folder"][data-container="${container}"][data-prefix="${prefix}"]`,
    );
  }

  itemNode(container: string, name: string): Locator {
    return this.root().locator(
      `[data-testid="file-explorer-storage-node"][data-kind="item"][data-container="${container}"][data-name="${name}"]`,
    );
  }

  scope(): Locator {
    return this.root().getByTestId("file-explorer-storage-scope");
  }

  /** Scan totals of the selected folder: data-unmapped / data-mapped counts. */
  summary(): Locator {
    return this.root().getByTestId("file-explorer-storage-summary");
  }

  /** Unmapped items listed at the selected folder's level (data-reason). */
  scanItems(): Locator {
    return this.root().getByTestId("file-explorer-storage-item");
  }

  onlyUnmapped(): Locator {
    return this.root().getByTestId("file-explorer-storage-only-unmapped");
  }

  refreshButton(): Locator {
    return this.root().getByTestId("file-explorer-storage-refresh");
  }

  /** Selects a container or folder (tree clicks only, one level at a time) and waits for its scan. */
  async selectFolder(container: string, prefix: string): Promise<void> {
    await this.containerNode(container).click();
    await this.waitForScan(container, "");
    let current = "";
    for (const segment of prefix.split("/").filter((s) => s.length > 0)) {
      current = `${current}${segment}/`;
      const folder = this.folderNode(container, current);
      await expect(folder).toBeVisible({ timeout: 30_000 });
      await folder.click();
      await this.waitForScan(container, current);
    }
  }

  /** Selects an item in an (already selected or expanded) folder's tree level and waits for its details. */
  async selectItem(container: string, name: string): Promise<void> {
    const item = this.itemNode(container, name);
    await expect(item).toBeVisible({ timeout: 30_000 });
    await item.click();
    await expect(this.details()).toHaveAttribute("data-state", "loaded", {
      timeout: 30_000,
    });
    await expect(
      this.root().getByTestId("file-explorer-storage-details-name"),
    ).toHaveText(name.substring(name.lastIndexOf("/") + 1));
  }

  async waitForScan(container: string, prefix: string): Promise<void> {
    await expect(this.scope()).toHaveAttribute("data-container", container);
    await expect(this.scope()).toHaveAttribute("data-prefix", prefix);
    await expect(
      this.root().getByTestId("file-explorer-storage-scan-status"),
    ).toHaveAttribute("data-state", "done", { timeout: 30_000 });
  }

  /** Why the selected item is unmapped (data-reason on the value). */
  reason(): Locator {
    return this.root().locator(
      '[data-testid="file-explorer-storage-reason"] [data-reason]',
    );
  }

  /** Contents section of the selected item: data-kind, data-sensitive. */
  contentAccess(): Locator {
    return this.root().getByTestId("file-explorer-storage-content-access");
  }

  viewButton(): Locator {
    return this.root().getByTestId("file-explorer-storage-view");
  }

  /** Content viewer; data-state: loading | text | image | error. */
  viewer(): Locator {
    return this.root().getByTestId("file-explorer-viewer");
  }

  fileActions(): Locator {
    return this.root().getByTestId("file-explorer-file-actions");
  }

  downloadButton(): Locator {
    return this.root().getByTestId("file-explorer-download");
  }

  deleteButton(): Locator {
    return this.root().getByTestId("file-explorer-delete");
  }

  /** The admin Dialog does not render its actions' dataTestId, so the confirm button is found by role inside the dialog. */
  deleteConfirm(): Locator {
    return this.page
      .getByTestId("file-explorer-delete-dialog")
      .getByRole("button", { name: "Delete", exact: true });
  }
}
