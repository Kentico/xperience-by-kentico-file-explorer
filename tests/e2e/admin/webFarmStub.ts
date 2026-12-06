import type { Page, Route } from "@playwright/test";

/*
 * Xperience multi-instance cannot run locally, so the File Explorer's web farm view is driven by stubbing page commands:
 * GetInstances returns the servers below, and ListChildren responses report `current` as their server name.
 * Page commands POST multipart fields (path, command, data) to the admin `api/cmd` endpoint and answer
 * `{ commandName, messages, result }`.
 */

export interface StubServer {
  name: string;
  displayName: string;
  status: string;
}

function commandOf(route: Route): string | undefined {
  return /name="command"\r?\n\r?\n([^\r\n]*)/.exec(
    route.request().postData() ?? "",
  )?.[1];
}

export class WebFarmStub {
  /** Server that answers every stubbed command. */
  current: string;
  /** Active servers GetInstances returns. */
  servers: StubServer[];

  constructor(current: string, servers: string[]) {
    this.current = current;
    this.servers = servers.map((name) => ({
      name,
      displayName: name,
      status: "Healthy",
    }));
  }

  /** Installs the route; call before opening the page. */
  async install(page: Page): Promise<void> {
    await page.route("**/admin/api/cmd", async (route) => {
      const command = commandOf(route);
      if (command === "GetInstances") {
        await route.fulfill({
          json: {
            commandName: null,
            messages: [],
            result: { currentServer: this.current, servers: this.servers },
          },
        });
        return;
      }
      if (command === "ListChildren") {
        const response = await route.fetch();
        const body = (await response.json()) as {
          result: { serverName: string | null } | null;
        };
        if (body.result) {
          body.result.serverName = this.current;
        }
        await route.fulfill({ response, json: body });
        return;
      }
      await route.fallback();
    });
  }

  /** Polls now instead of waiting for the 10 s interval (the client polls again whenever the tab reports it is visible). */
  static async pollNow(page: Page): Promise<void> {
    await page.evaluate(() => {
      document.dispatchEvent(new Event("visibilitychange"));
    });
  }
}
