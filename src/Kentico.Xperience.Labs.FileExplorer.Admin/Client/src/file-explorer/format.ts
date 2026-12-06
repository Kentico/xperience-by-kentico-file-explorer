const units = ["B", "KB", "MB", "GB", "TB"];

export function formatBytes(bytes: number | null | undefined): string {
  if (bytes === null || bytes === undefined) {
    return "—";
  }
  let value = bytes;
  let unit = 0;
  while (value >= 1024 && unit < units.length - 1) {
    value /= 1024;
    unit++;
  }
  const rounded =
    unit === 0 ? value.toString() : value.toFixed(value < 10 ? 1 : 0);
  return `${rounded} ${units[unit]}`;
}

export function formatDate(utc: string | null | undefined): string {
  if (!utc) {
    return "—";
  }
  const date = new Date(utc);
  return Number.isNaN(date.getTime()) ? "—" : date.toLocaleString();
}

export function formatCount(value: number): string {
  return value.toLocaleString();
}

export function formatMs(ms: number): string {
  return ms < 1000 ? `${ms} ms` : `${(ms / 1000).toFixed(1)} s`;
}

export function formatYesNo(value: boolean | null | undefined): string {
  if (value === null || value === undefined) {
    return "Not available";
  }
  return value ? "Yes" : "No";
}

/** Human text for a server scan stop reason. */
export function describeStop(stoppedBy: string | null): string | null {
  switch (stoppedBy) {
    case "maxResults":
      return "Stopped at the result limit.";
    case "maxEntriesScanned":
      return "Stopped at the scanned-entries limit.";
    case "timeout":
      return "Stopped at the time limit.";
    case null:
    default:
      return null;
  }
}
