import { appBaseUrl } from "../shared/config";

/** Clients for the File Explorer endpoints in examples/DancingGoat/FileExplorerE2ETesting.cs (`/testing/e2e/file-explorer`). */
const baseUrl = `${appBaseUrl}/testing/e2e/file-explorer`;

export interface TempFile {
  rootId: string;
  path: string;
}

/** Writes `~/App_Data/CMSTemp/e2e-file-explorer/<name>` (name must start with `e2e-`). */
export async function createTempFile(name: string): Promise<TempFile> {
  const response = await fetch(`${baseUrl}/temp-file`, {
    method: "POST",
    headers: { "content-type": "application/json" },
    body: JSON.stringify({ name }),
  });
  if (!response.ok) {
    throw new Error(
      `Failed to create temp file '${name}'. ${response.status} ${await response.text()}`,
    );
  }
  return (await response.json()) as TempFile;
}

export async function tempFileExists(name: string): Promise<boolean> {
  const response = await fetch(
    `${baseUrl}/temp-file?name=${encodeURIComponent(name)}`,
  );
  if (!response.ok) {
    throw new Error(`Failed to check temp file '${name}'. ${response.status}`);
  }
  return (await response.json()) as boolean;
}

/** Removes the temp file if it is still there. */
export async function deleteTempFile(name: string): Promise<void> {
  await fetch(`${baseUrl}/temp-file?name=${encodeURIComponent(name)}`, {
    method: "DELETE",
  });
}

/** Creates (or resets) an admin user whose role has only the File Explorer View permission. */
export async function ensureViewerUser(): Promise<{
  userName: string;
  password: string;
}> {
  const response = await fetch(`${baseUrl}/viewer-user`, { method: "POST" });
  if (!response.ok) {
    throw new Error(
      `Failed to create the viewer user. ${response.status} ${await response.text()}`,
    );
  }
  return (await response.json()) as { userName: string; password: string };
}

/** Creates (or resets) an admin user whose role has only File Explorer View and Browse Azure storage. */
export async function ensureAzureViewerUser(): Promise<{
  userName: string;
  password: string;
}> {
  const response = await fetch(`${baseUrl}/azure-viewer-user`, {
    method: "POST",
  });
  if (!response.ok) {
    throw new Error(
      `Failed to create the Azure viewer user. ${response.status} ${await response.text()}`,
    );
  }
  return (await response.json()) as { userName: string; password: string };
}

/** Blob names of one run's Azure storage items (Azurite container, see FileExplorerE2EAzureStorage). */
export interface AzureItems {
  providerId: string;
  container: string;
  /** Blob prefix of the registered path mapped to the container (no trailing slash). */
  mappedPrefix: string;
  /** Unmapped folder of the run: `<run>/`. */
  folder: string;
  mapped: string;
  /** Files tab root and path of the mapped item. */
  mappedRootId: string;
  mappedRootPath: string;
  text: string;
  sensitive: string;
  deleteDisabled: string;
  deletable: string;
}

/** A run id for the Azure items: `e2e-<prefix>-<unique>` (lower case). */
export function uniqueRun(prefix: string): string {
  return `e2e-${prefix}-${Date.now()}-${Math.floor(Math.random() * 1e6)}`;
}

/** Writes one run's mapped and unmapped items to Azurite. */
export async function createAzureItems(run: string): Promise<AzureItems> {
  const response = await fetch(`${baseUrl}/azure-items`, {
    method: "POST",
    headers: { "content-type": "application/json" },
    body: JSON.stringify({ run }),
  });
  if (!response.ok) {
    throw new Error(
      `Failed to create Azure items '${run}'. ${response.status} ${await response.text()}`,
    );
  }
  return (await response.json()) as AzureItems;
}

export async function azureItemExists(name: string): Promise<boolean> {
  const response = await fetch(
    `${baseUrl}/azure-item?name=${encodeURIComponent(name)}`,
  );
  if (!response.ok) {
    throw new Error(`Failed to check Azure item '${name}'. ${response.status}`);
  }
  return (await response.json()) as boolean;
}

/** Removes every item of the run that is still there. */
export async function deleteAzureItems(run: string): Promise<void> {
  await fetch(`${baseUrl}/azure-items?run=${encodeURIComponent(run)}`, {
    method: "DELETE",
  });
}
