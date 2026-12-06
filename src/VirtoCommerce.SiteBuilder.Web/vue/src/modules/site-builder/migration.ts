export type MigrationAction = "Check" | "Move" | "Rollback";
export type MigrationOutcome = "Changed" | "Unchanged" | "Skipped" | "Failed";

export interface MigrationTotals {
  changed: number;
  changedPublished: number;
  unchanged: number;
  skipped: number;
  deferred: number;
  failed: number;
}

export interface MigrationRun {
  id: string;
  action: MigrationAction;
  state: "Queued" | "Running" | "Completed" | "Failed" | "Interrupted";
  createdBy?: string | null;
  createdDate?: string | null;
  finishedDate?: string | null;
  processedCount: number;
  totalCount: number;
  error?: string | null;
  hasProductTemplate?: boolean;
  totals: MigrationTotals;
}

export interface MigrationStatus {
  canRun: boolean;
  missingPermissions: string[];
  storefrontReady: boolean;
  missingSections: string[];
  canRollback: boolean;
  run?: MigrationRun | null;
}

export interface MigrationDocument {
  kind: "DatabasePage" | "FilePage";
  id?: string | null;
  name?: string | null;
  path?: string | null;
  language?: string | null;
  version: "Draft" | "Published";
  outcome: MigrationOutcome;
  reason?: string | null;
  addedBreadcrumbs?: boolean;
  addedHeading?: boolean;
}

export type MigrationResult =
  | "nothing"
  | "checked"
  | "checked_partly"
  | "moved"
  | "moved_partly"
  | "rolled_back"
  | "rolled_back_partly"
  | "failed"
  | "interrupted";

/** Mirrors PageSettingsMigrationReasons on the server. */
export const MIGRATION_REASONS = [
  "empty",
  "invalid-json",
  "unknown-format",
  "header-is-not-text",
  "changed-meanwhile",
  "edited-since",
  "document-gone",
  "customer-repository",
  "unpublished-draft",
  "live-behind",
  "git-unavailable",
  "write-failed",
];

const messageKey = (code: string) => code.toUpperCase().replace(/-/g, "_");

export const reasonKey = (code: string) => (MIGRATION_REASONS.includes(code) ? messageKey(code) : "UNKNOWN");

/** A changed document is named by what the run did with it: a check changes nothing yet. */
export const outcomeKey = (outcome: MigrationOutcome, action: MigrationAction) => messageKey(outcome === "Changed" ? `${outcome}-${action}` : outcome);

export const isActive = (run?: MigrationRun | null): boolean => run?.state === "Queued" || run?.state === "Running";

export function migrationResult(run: MigrationRun): MigrationResult | undefined {
  if (isActive(run)) return undefined;
  if (run.state === "Failed") return "failed";
  if (run.state === "Interrupted") return "interrupted";
  if (run.action === "Check") {
    if (run.totals.changed) return "checked";
    return run.totals.failed || run.totals.deferred || run.error ? "checked_partly" : "nothing";
  }
  const partly = run.totals.skipped + run.totals.failed > 0;
  if (run.action === "Move") return partly ? "moved_partly" : "moved";
  return partly ? "rolled_back_partly" : "rolled_back";
}

export function allowedActions(status?: MigrationStatus): Record<MigrationAction, boolean> {
  const free = !!status?.canRun && !isActive(status.run);
  const ready = free && status.storefrontReady;
  return {
    Check: ready,
    Move: ready && !!status.run && migrationResult(status.run) === "checked",
    Rollback: free && status.canRollback,
  };
}

export function hasPagesToMove({ canRun, storefrontReady, run }: MigrationStatus): boolean {
  if (!canRun || !storefrontReady) return false;
  if (!run) return true;
  const result = migrationResult(run);
  // A rollback that broke off was still a choice not to move the pages.
  return (
    result === "checked" ||
    result === "checked_partly" ||
    result === "moved_partly" ||
    (run.action !== "Rollback" && (result === "failed" || result === "interrupted"))
  );
}

export const progressPercent = ({ processedCount, totalCount }: MigrationRun) =>
  totalCount > 0 ? Math.min(100, Math.floor((processedCount / totalCount) * 100)) : 0;

export function addedSectionsKey({ addedBreadcrumbs, addedHeading }: MigrationDocument) {
  if (addedBreadcrumbs && addedHeading) return "ADDED_BOTH";
  if (addedBreadcrumbs) return "ADDED_BREADCRUMBS";
  return addedHeading ? "ADDED_HEADING" : "ADDED_NONE";
}
