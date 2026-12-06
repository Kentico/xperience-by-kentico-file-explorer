import { useEffect, useLayoutEffect, useRef, useState } from "react";
import { type WebFarmInstancesResult, commandNames } from "./types";
import { useExplorerCommand } from "./useExplorerCommand";

const POLL_INTERVAL_MS = 10_000;

/**
 * Polls the GetInstances command every 10 s while the browser tab is visible (paused while hidden, polled at once
 * when it shows again; stopped on unmount). Returns the last result (null until the first one); a failed poll keeps it.
 * onResult runs for every result, including repeats of the same server.
 */
export function useWebFarmInstances(
  onResult?: (result: WebFarmInstancesResult) => void,
): WebFarmInstancesResult | null {
  const run = useExplorerCommand();
  const [instances, setInstances] = useState<WebFarmInstancesResult | null>(
    null,
  );
  const onResultRef = useRef(onResult);
  useLayoutEffect(() => {
    onResultRef.current = onResult;
  });

  useEffect(() => {
    let stopped = false;
    let timer: number | undefined;
    let controller: AbortController | null = null;

    const stop = () => {
      window.clearTimeout(timer);
      timer = undefined;
      controller?.abort();
      controller = null;
    };

    const poll = async () => {
      stop();
      const current = new AbortController();
      controller = current;
      try {
        const result = await run<WebFarmInstancesResult, object>(
          commandNames.getInstances,
          {},
          current,
        );
        if (result && !current.signal.aborted && !stopped) {
          setInstances(result);
          onResultRef.current?.(result);
        }
      } catch {
        // Keep the last result; the next poll tries again.
      }
      if (
        !stopped &&
        controller === current &&
        document.visibilityState !== "hidden"
      ) {
        timer = window.setTimeout(() => void poll(), POLL_INTERVAL_MS);
      }
    };

    const onVisibilityChange = () => {
      if (document.visibilityState === "hidden") {
        stop();
      } else {
        void poll();
      }
    };

    document.addEventListener("visibilitychange", onVisibilityChange);
    if (document.visibilityState !== "hidden") {
      void poll();
    }
    return () => {
      stopped = true;
      stop();
      document.removeEventListener("visibilitychange", onVisibilityChange);
    };
  }, [run]);

  return instances;
}
