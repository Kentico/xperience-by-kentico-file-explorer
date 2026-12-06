import { usePageCommandProvider } from "@kentico/xperience-admin-base";
import { useCallback } from "react";

/**
 * Runs a page command. With an AbortController the request is cancelled on abort:
 * the promise then resolves to undefined instead of rejecting.
 */
export function useExplorerCommand() {
  const { executeCommand } = usePageCommandProvider();

  return useCallback(
    // eslint-disable-next-line @typescript-eslint/no-unnecessary-type-parameters -- callers pass TData explicitly to type-check the command payload
    async <TResult, TData>(
      name: string,
      data: TData,
      controller?: AbortController,
    ): Promise<TResult | undefined> => {
      try {
        return await executeCommand<TResult, TData>(
          name,
          data,
          undefined,
          controller,
        );
      } catch (error) {
        if (controller?.signal.aborted) {
          return undefined;
        }
        throw error;
      }
    },
    [executeCommand],
  );
}
