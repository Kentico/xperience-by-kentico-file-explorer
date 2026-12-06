import {
  Button,
  ButtonColor,
  ButtonSize,
  Spinner,
  type TestId,
} from "@kentico/xperience-admin-components";
import { highlightAll } from "microlighter";
import { useEffect, useMemo, useRef, useState } from "react";
import { formatBytes, formatCount, formatMs } from "./format";
import {
  type ContentLimits,
  type ContentRequest,
  type FileContent,
  type FileContentResult,
  type NodeRef,
  commandNames,
} from "./types";
import { useExplorerCommand } from "./useExplorerCommand";

interface ContentViewerProps {
  /** Shown as the title and data attributes; also the default request (ReadContent). */
  target: NodeRef;
  /** Loads the contents with another command (e.g. an external storage item). */
  request?: ContentRequest;
  limits: ContentLimits | null;
  OnClose: () => void;
}

/** File extension (no dot) → microlighter grammar. No grammar = plain text. Razor and XML use the HTML grammar. */
const grammars: Record<string, string> = {
  json: "json",
  cs: "csharp",
  cshtml: "html",
  razor: "html",
  html: "html",
  xml: "html",
  config: "html",
  js: "javascript",
  ts: "typescript",
  css: "css",
  md: "markdown",
  yml: "yaml",
  yaml: "yaml",
};

/** Larger text is shown without highlighting so the browser stays responsive. */
const maxHighlightChars = 300_000;

function grammarFor(name: string): string | null {
  const dot = name.lastIndexOf(".");
  return dot < 0
    ? null
    : (grammars[name.substring(dot + 1).toLowerCase()] ?? null);
}

/** The CSS Custom Highlight API (microlighter's output) is missing in older browsers: text stays plain. */
function canHighlight(): boolean {
  return typeof CSS !== "undefined" && "highlights" in CSS;
}

/**
 * Text with line numbers. The file text is rendered by React as one text node (always escaped, never HTML);
 * microlighter only adds CSS highlight ranges over it.
 */
const TextView = ({ content }: { content: FileContent }) => {
  const codeContainer = useRef<HTMLPreElement | null>(null);
  const text = content.text ?? "";
  const grammar = grammarFor(content.name);
  const highlighted =
    grammar !== null && text.length <= maxHighlightChars && canHighlight();

  const lineNumbers = useMemo(() => {
    const count = Math.max(content.lineCount ?? 0, 1);
    const numbers: string[] = [];
    for (let i = 1; i <= count; i++) {
      numbers.push(i.toString());
    }
    return numbers.join("\n");
  }, [content.lineCount]);

  useEffect(() => {
    if (!highlighted || !codeContainer.current) {
      return;
    }
    // Highlighting is cosmetic: on failure the text stays plain.
    highlightAll({
      root: codeContainer.current,
      selector: "code",
    }).catch(() => undefined);
  }, [highlighted, text]);

  return (
    <div
      className="file-explorer__code"
      data-testid="file-explorer-viewer-text"
      data-highlighted={highlighted ? "true" : "false"}
      data-lines={content.lineCount ?? 0}
    >
      <pre className="file-explorer__code-gutter" aria-hidden="true">
        {lineNumbers}
      </pre>
      <pre className="file-explorer__code-body" ref={codeContainer}>
        <code className={highlighted ? `language-${grammar}` : undefined}>
          {text}
        </code>
      </pre>
    </div>
  );
};

/** Images (SVG included) are shown only through <img> with a data URL: never inserted into the DOM as markup. */
const ImageView = ({ content }: { content: FileContent }) => (
  <div
    className="file-explorer__image"
    data-testid="file-explorer-viewer-image"
  >
    <img
      src={`data:${content.mediaType ?? "application/octet-stream"};base64,${content.base64 ?? ""}`}
      alt={content.name}
    />
  </div>
);

function describeTruncation(
  content: FileContent,
  limits: ContentLimits | null,
): string | null {
  if (!content.truncated) {
    return null;
  }
  if (content.truncatedBy === "lines") {
    return `Truncated: showing the first ${formatCount(content.lineCount ?? 0)} lines${
      limits ? ` (limit ${formatCount(limits.maxTextLines)})` : ""
    }.`;
  }
  return `Truncated: showing the first ${formatBytes(content.bytesReturned)} of ${formatBytes(content.fileSize)}.`;
}

/** Read-only viewer for one file. Shown in place of the search panel, so the attributes panel keeps its width. */
export const ContentViewer = (props: ContentViewerProps) => {
  const run = useExplorerCommand();
  const [result, setResult] = useState<FileContentResult | null>(null);
  const [loading, setLoading] = useState(true);

  const { rootId, path } = props.target;
  const command = props.request?.command ?? commandNames.readContent;
  // Serialized so a new (equal) request object does not reload the contents.
  const dataKey = JSON.stringify(props.request?.data ?? { rootId, path });

  useEffect(() => {
    const controller = new AbortController();
    // eslint-disable-next-line react-hooks/set-state-in-effect -- loading state resets when the request changes; the fetch is async and aborted on cleanup
    setLoading(true);
    setResult(null);
    run<FileContentResult, object>(
      command,
      JSON.parse(dataKey) as object,
      controller,
    )
      .then((response) => {
        if (!controller.signal.aborted) {
          setResult(response ?? null);
          setLoading(false);
        }
      })
      .catch(() => {
        if (!controller.signal.aborted) {
          setResult(null);
          setLoading(false);
        }
      });

    return () => {
      controller.abort();
    };
  }, [run, command, dataKey]);

  const content = result?.content ?? null;
  const name = path.substring(path.lastIndexOf("/") + 1);
  const state = loading ? "loading" : content ? content.kind : "error";
  const truncation = content ? describeTruncation(content, props.limits) : null;

  return (
    <section
      className="file-explorer__panel file-explorer__viewer"
      data-testid="file-explorer-viewer"
      data-state={state}
      data-error={result?.error?.code}
      data-root={rootId}
      data-path={path}
    >
      <header className="file-explorer__panel-header">
        <h3
          className="file-explorer__title file-explorer__ellipsis"
          title={path}
        >
          {name}
        </h3>
        <Button
          label="Close"
          icon="xp-times"
          size={ButtonSize.S}
          color={ButtonColor.Secondary}
          onClick={props.OnClose}
          dataTestId={"file-explorer-viewer-close" as TestId}
        />
      </header>

      {loading && <Spinner />}

      {!loading && !content && (
        <p
          className="file-explorer__error"
          data-testid="file-explorer-viewer-error"
        >
          {result?.error?.message ?? "The contents could not be loaded."}
        </p>
      )}

      {content && (
        <>
          <span className="file-explorer__meta">
            {content.kind === "text"
              ? `${formatCount(content.lineCount ?? 0)} lines · ${content.encoding ?? ""} · `
              : `${content.mediaType ?? ""} · `}
            {formatBytes(content.fileSize)} · loaded in{" "}
            {formatMs(result?.elapsedMs ?? 0)}
          </span>
          {truncation && (
            <p
              className="file-explorer__warning"
              data-testid="file-explorer-viewer-truncated"
              data-reason={content.truncatedBy ?? undefined}
            >
              {truncation}
            </p>
          )}
          {content.kind === "text" && <TextView content={content} />}
          {content.kind === "image" && <ImageView content={content} />}
        </>
      )}
    </section>
  );
};
