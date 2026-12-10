import { call } from "../../../designer/api";
import type { MigrationDocument, MigrationOutcome, MigrationRun, MigrationStatus, MigrationTotals } from "../../migration";

const REQUEST_TIMEOUT = 30_000;

async function request<T>(path: string, query: Record<string, string | undefined>, method = "GET"): Promise<T> {
  const given = Object.entries(query).filter((x): x is [string, string] => !!x[1]);
  // A read that hangs would stop the polling for good; an action is never cut short, as the server may still do it.
  const signal = method === "GET" ? AbortSignal.timeout(REQUEST_TIMEOUT) : undefined;
  const res = await call(`/api/site-builder/page-settings-migration${path}?${new URLSearchParams(given)}`, { method, signal });
  return (await res.json()) as T;
}

export const readMigration = (storeId: string) => request<MigrationStatus>("", { storeId });

export const readMigrationDocuments = (storeId: string, runId: string, outcome: MigrationOutcome | undefined, skip: number, take: number) =>
  request<{ totalCount: number; results: MigrationDocument[] }>("/documents", { storeId, runId, outcome, skip: String(skip), take: String(take) });

export const startMigration = (storeId: string, dryRun: boolean) => request<MigrationRun>("", { storeId, dryRun: String(dryRun) }, "POST");

export const startRollback = (storeId: string) => request<MigrationRun>("/rollback", { storeId, dryRun: "false" }, "POST");

export const checkRollback = (storeId: string) => request<{ totals: MigrationTotals }>("/rollback", { storeId, dryRun: "true" }, "POST");
