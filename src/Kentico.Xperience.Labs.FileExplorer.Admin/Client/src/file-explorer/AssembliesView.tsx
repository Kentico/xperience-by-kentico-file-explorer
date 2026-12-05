import {
  Button,
  ButtonColor,
  ButtonType,
  Input,
  Spinner,
  type TestId,
} from "@kentico/xperience-admin-components";
import { useCallback, useEffect, useRef, useState } from "react";
import { formatCount } from "./format";
import { type AssemblyVersionsResult, commandNames } from "./types";
import { useExplorerCommand } from "./useExplorerCommand";

/** Assemblies loaded in the running app (not DLLs on disk). */
export const AssembliesView = () => {
  const run = useExplorerCommand();
  const [filter, setFilter] = useState("Kentico.*");
  const [result, setResult] = useState<AssemblyVersionsResult | null>(null);
  const [loading, setLoading] = useState(false);
  const controllerRef = useRef<AbortController | null>(null);

  const load = useCallback(
    (value: string) => {
      controllerRef.current?.abort();
      const controller = new AbortController();
      controllerRef.current = controller;
      setLoading(true);
      void run<AssemblyVersionsResult, { filter: string }>(
        commandNames.getAssemblies,
        { filter: value },
        controller,
      ).then((response) => {
        if (!controller.signal.aborted) {
          setResult(response ?? null);
          setLoading(false);
        }
      });
    },
    [run],
  );

  useEffect(() => {
    // eslint-disable-next-line react-hooks/set-state-in-effect -- loading state resets when the request changes; the fetch is async and aborted on cleanup
    load("Kentico.*");
    return () => controllerRef.current?.abort();
  }, [load]);

  return (
    <section
      className="file-explorer__panel file-explorer__assemblies"
      data-testid="file-explorer-assemblies"
    >
      {result && (
        <p
          className="file-explorer__version"
          data-testid="file-explorer-xperience-version"
        >
          Xperience by Kentico <strong>{result.xperienceVersion}</strong> ·{" "}
          {result.runtimeVersion} · {formatCount(result.totalLoaded)} assemblies
          loaded
        </p>
      )}
      <form
        className="file-explorer__search-row"
        onSubmit={(e) => {
          e.preventDefault();
          load(filter);
        }}
      >
        <div className="file-explorer__grow">
          <Input
            value={filter}
            placeholder="Name filter, e.g. Kentico.* or Microsoft.Extensions"
            onChange={(e) => {
              setFilter(e.target.value);
            }}
            label="Assembly name filter"
            dataTestId={"file-explorer-assemblies-filter" as TestId}
          />
        </div>
        <Button
          label="Filter"
          color={ButtonColor.Primary}
          type={ButtonType.Submit}
          dataTestId={"file-explorer-assemblies-submit" as TestId}
        />
      </form>
      {loading && <Spinner />}
      {result?.error && <p className="file-explorer__error">{result.error}</p>}
      {result && !result.error && (
        <div
          className="file-explorer__results"
          data-testid="file-explorer-assemblies-results"
        >
          <table
            className="file-explorer__table"
            data-testid="file-explorer-assemblies-table"
          >
            <thead>
              <tr>
                <th>Name</th>
                <th>Assembly version</th>
                <th>File version</th>
                <th>Product version</th>
                <th>Informational version</th>
              </tr>
            </thead>
            <tbody>
              {result.items.map((a) => (
                <tr
                  key={`${a.name}|${a.version}`}
                  data-testid="file-explorer-assembly-row"
                >
                  <td>{a.name}</td>
                  <td>{a.version ?? "—"}</td>
                  <td>{a.fileVersion ?? "—"}</td>
                  <td className="file-explorer__path-cell">
                    {a.productVersion ?? "—"}
                  </td>
                  <td className="file-explorer__path-cell">
                    {a.informationalVersion ?? "—"}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </section>
  );
};
