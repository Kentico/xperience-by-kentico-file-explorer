/** Shapes returned by the File Explorer page commands (camelCase JSON of the C# records). */

export interface RootInfo {
  id: string;
  label: string;
  kind: "ContentRoot" | "WebRoot" | "MappedPath";
  provider: string;
  registeredPath: string | null;
  pathType: string | null;
}

export interface ExplorerError {
  code: string;
  message: string;
}

export interface MountInfo {
  rootId: string;
  label: string;
  provider: string;
}

export interface TreeNodeInfo {
  name: string;
  path: string;
  isDirectory: boolean;
  size: number | null;
  modifiedUtc: string | null;
  isLink: boolean;
  mount: MountInfo | null;
  isVirtual: boolean;
}

export interface ListChildrenResult {
  rootId: string;
  path: string;
  items: TreeNodeInfo[];
  nextCursor: string | null;
  truncated: boolean;
  elapsedMs: number;
  error: ExplorerError | null;
}

export interface AttributeFlags {
  readOnly: boolean;
  hidden: boolean;
  system: boolean;
}

export interface FileDetails {
  rootId: string;
  rootLabel: string;
  name: string;
  path: string;
  fullPath: string;
  isDirectory: boolean;
  type: string;
  extension: string | null;
  size: number | null;
  createdUtc: string | null;
  modifiedUtc: string | null;
  attributes: AttributeFlags | null;
  provider: string;
  isLink: boolean;
  isVirtual: boolean;
  registeredPath: string | null;
  pathType: string | null;
  /** External (blob) storage settings; null for local storage. */
  storage: StorageDetails | null;
  notes: string[];
  /** Viewer for the file: text, image or none (metadata only). Always none for folders and links. */
  contentKind: ContentKind;
  /** Sensitive-list pattern the file matches (view needs the sensitive permission and is audited); null when not sensitive. */
  sensitiveBy: string | null;
  /** Delete-disabled-list entry the file matches (never deleted, by anyone); null when deletable. */
  deleteDisabledBy: string | null;
}

export interface PrepareDownloadResult {
  /** One-time URL (this user, 60 s) that streams the file. */
  url: string | null;
  name: string | null;
  size: number | null;
  error: ExplorerError | null;
}

export interface FileDeleteResult {
  rootId: string;
  path: string;
  deleted: boolean;
  elapsedMs: number;
  error: ExplorerError | null;
}

export type ContentKind = "text" | "image" | "none";

export interface FileContent {
  rootId: string;
  path: string;
  name: string;
  kind: ContentKind;
  fileSize: number | null;
  bytesReturned: number;
  truncated: boolean;
  /** 'size' or 'lines' when truncated. */
  truncatedBy: string | null;
  text: string | null;
  lineCount: number | null;
  encoding: string | null;
  mediaType: string | null;
  base64: string | null;
}

export interface FileContentResult {
  content: FileContent | null;
  elapsedMs: number;
  error: ExplorerError | null;
}

export interface ContentLimits {
  maxTextBytes: number;
  maxTextLines: number;
  maxImageBytes: number;
}

export interface StorageDetails {
  providerName: string;
  container: string | null;
  publicContainer: boolean | null;
  isSharedStorage: boolean;
}

export interface FileDetailsResult {
  details: FileDetails | null;
  elapsedMs: number;
  error: ExplorerError | null;
}

export interface SkippedMount {
  path: string;
  rootId: string;
  label: string;
  provider: string;
}

export interface FolderStatsResult {
  fileCount: number;
  folderCount: number;
  totalSize: number;
  entriesScanned: number;
  unreadableFolders: number;
  skippedLinks: number;
  maxDepthReachedFolders: number;
  skippedMounts: SkippedMount[];
  stoppedBy: string | null;
  elapsedMs: number;
  error: ExplorerError | null;
}

export interface SearchRequest {
  rootId: string;
  path: string;
  query: string;
  includeSubfolders: boolean;
  extensions: string[];
  minSize: number | null;
  maxSize: number | null;
  modifiedFrom: string | null;
  modifiedTo: string | null;
  maxResults: number | null;
}

export interface SearchResultItem {
  rootId: string;
  path: string;
  name: string;
  isDirectory: boolean;
  size: number | null;
  modifiedUtc: string | null;
}

export interface FieldError {
  field: string;
  message: string;
}

export interface SearchResult {
  items: SearchResultItem[];
  entriesScanned: number;
  unreadableFolders: number;
  skippedLinks: number;
  skippedMounts: SkippedMount[];
  stoppedBy: string | null;
  depthLimited: boolean;
  elapsedMs: number;
  validationErrors: FieldError[];
  error: ExplorerError | null;
}

export interface AssemblyVersion {
  name: string;
  version: string | null;
  fileVersion: string | null;
  productVersion: string | null;
  informationalVersion: string | null;
  isDynamic: boolean;
}

export interface AssemblyVersionsResult {
  xperienceVersion: string;
  runtimeVersion: string;
  totalLoaded: number;
  items: AssemblyVersion[];
  error: string | null;
}

export interface SearchLimits {
  maxResults: number;
  maxDepth: number;
  maxEntriesScanned: number;
  timeoutSeconds: number;
  maxPatternLength: number;
  pageSize: number;
}

export interface FileExplorerClientProperties {
  enabled: boolean;
  isSaaS: boolean;
  roots: RootInfo[];
  searchLimits: SearchLimits | null;
  contentLimits: ContentLimits | null;
  /** UI hint: the server checks the View sensitive contents permission on every sensitive read. */
  canViewSensitiveContents: boolean;
  /** UI hint: the server checks the Delete files permission on every delete. */
  canDeleteFiles: boolean;
  /** UI hint: FileExplorer:Delete:Enabled, checked by the server on every delete. */
  deleteEnabled: boolean;
  maxDownloadBytes: number;
  /** UI hint: Browse storage account (shows the Storage account tab); the server checks it on every storage command. */
  canBrowseStorageAccount: boolean;
  /** An Azure storage account is configured (only filled with Browse storage account). */
  storageAccountConfigured: boolean;
}

/** What the attributes panel allows for the selected file (UI hints; the server decides). */
export interface FilePermissions {
  canViewSensitive: boolean;
  canDelete: boolean;
  deleteEnabled: boolean;
  maxDownloadBytes: number;
}

/** A node address: root id + root-relative path ('' = root). */
export interface NodeRef {
  rootId: string;
  path: string;
}

export const commandNames = {
  listChildren: "ListChildren",
  getDetails: "GetDetails",
  getFolderStats: "GetFolderStats",
  search: "Search",
  getAssemblies: "GetAssemblies",
  readContent: "ReadContent",
  prepareDownload: "PrepareDownload",
  deleteFile: "DeleteFile",
} as const;

export function nodeKey(ref: NodeRef): string {
  return `${ref.rootId}|${ref.path}`;
}

export function parentPath(path: string): string {
  const index = path.lastIndexOf("/");
  return index < 0 ? "" : path.substring(0, index);
}

/** A file or blob the Download / Delete actions run on. The server checks everything again. */
export interface ActionTarget {
  /** Stable identity (resets the actions' state when the target changes). */
  key: string;
  name: string;
  size: number | null;
  sensitiveBy: string | null;
  deleteDisabledBy: string | null;
  /** Where it lives, for the confirm dialog, e.g. "Content root" or "container default". */
  locationLabel: string;
  /** Path shown in the confirm dialog. */
  locationPath: string;
  /** Page command data (NodeRef for files, StorageBlobRef for blobs). */
  commandData: object;
  commands: { prepareDownload: string; deleteFile: string };
}

/** Command + data the content viewer loads (defaults to ReadContent with the NodeRef). */
export interface ContentRequest {
  command: string;
  data: object;
}

/* Storage account view (Azure Blob). */

export interface StorageContainerInfo {
  name: string;
  /** False for a container a registered path uses that is not in the account yet. */
  exists: boolean;
  modifiedUtc: string | null;
  /** Registered paths served from this container; empty = unused by mappings. */
  registeredPaths: string[];
}

export interface StorageMappingInfo {
  registeredPath: string;
  pathType: string;
  /** Null when the path is not served from Azure Blob. */
  container: string | null;
  prefix: string;
}

export interface StorageAccountResult {
  available: boolean;
  accountName: string | null;
  containers: StorageContainerInfo[];
  containersTruncated: boolean;
  mappings: StorageMappingInfo[];
  /** Registered paths CMS.IO's mapping could not be resolved for: blob deletes are refused while any exist. */
  unresolvedPaths: string[];
  elapsedMs: number;
  error: ExplorerError | null;
}

export interface StoragePrefixGroup {
  name: string;
  prefix: string;
  unmappedCount: number;
  unmappedBytes: number;
  mappedCount: number;
  mappedBytes: number;
}

export type BlobReason =
  "mapped" | "unusedContainer" | "noMapping" | "shadowed" | "notAddressable";

export interface StorageBlobInfo {
  name: string;
  size: number | null;
  modifiedUtc: string | null;
  reason: BlobReason;
  registeredPath: string | null;
}

export interface StorageScanResult {
  container: string;
  prefix: string;
  containerUsed: boolean;
  blobsScanned: number;
  hiddenSkipped: number;
  mappedCount: number;
  mappedBytes: number;
  unmappedCount: number;
  unmappedBytes: number;
  groups: StoragePrefixGroup[];
  moreGroups: number;
  blobs: StorageBlobInfo[];
  moreBlobs: number;
  stoppedBy: string | null;
  /** SDK continuation token: continues a scan that stopped at a limit. */
  nextToken: string | null;
  elapsedMs: number;
  error: ExplorerError | null;
}

export interface StorageBlobDetails {
  container: string;
  name: string;
  fileName: string;
  size: number | null;
  contentType: string | null;
  createdUtc: string | null;
  modifiedUtc: string | null;
  accessTier: string | null;
  blobType: string | null;
  reason: BlobReason;
  registeredPath: string | null;
  contentKind: ContentKind;
  sensitiveBy: string | null;
  deleteDisabledBy: string | null;
}

export interface StorageBlobDetailsResult {
  details: StorageBlobDetails | null;
  elapsedMs: number;
  error: ExplorerError | null;
}

export interface StorageBlobRef {
  container: string;
  name: string;
}

export interface StorageScanRequest {
  container: string;
  prefix: string;
  token: string | null;
}

export const storageCommandNames = {
  getAccount: "StorageGetAccount",
  scan: "StorageScan",
  getDetails: "StorageGetDetails",
  readContent: "StorageReadContent",
  prepareDownload: "StoragePrepareDownload",
  deleteBlob: "StorageDeleteBlob",
} as const;
