import { appBaseUrl } from "../shared/config";

/** Clients for the File Explorer endpoints in E2ETestingEndpoints.cs (`/testing/e2e/file-explorer`). */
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
