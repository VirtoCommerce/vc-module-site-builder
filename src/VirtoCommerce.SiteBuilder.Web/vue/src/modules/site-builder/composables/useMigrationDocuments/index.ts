import { computed, onScopeDispose, ref, toValue, watch, type MaybeRefOrGetter } from "vue";
import { useDataTablePagination } from "@vc-shell/framework";
import { createLatestRequestTracker } from "../../../../utilities/latestRequest";
import type { MigrationDocument, MigrationOutcome } from "../../migration";
import { readMigrationDocuments } from "../useMigration/api";

const PAGE_SIZE = 20;

export function useMigrationDocuments(storeId: MaybeRefOrGetter<string>, runId: MaybeRefOrGetter<string>) {
  const documents = ref<MigrationDocument[]>([]);
  const totalCount = ref(0);
  const outcome = ref<MigrationOutcome>();
  const loading = ref(false);
  const failed = ref(false);
  const requests = createLatestRequestTracker((pending) => (loading.value = pending));

  const pagination = useDataTablePagination({ pageSize: PAGE_SIZE, totalCount, onPageChange: () => void load() });

  async function load() {
    const request = requests.begin();
    failed.value = false;
    try {
      const page = await readMigrationDocuments(toValue(storeId), toValue(runId), outcome.value, pagination.skip, PAGE_SIZE);
      if (!request.isCurrent()) return;
      documents.value = page.results;
      totalCount.value = page.totalCount;
    } catch {
      if (request.isCurrent()) failed.value = true;
    } finally {
      request.complete();
    }
  }

  function filter(next?: MigrationOutcome) {
    outcome.value = next;
    pagination.reset();
    return load();
  }

  watch(
    [() => toValue(storeId), () => toValue(runId)],
    () => {
      documents.value = [];
      totalCount.value = 0;
      void filter();
    },
    { immediate: true },
  );
  onScopeDispose(requests.dispose);

  // A page has a row for its draft and one for its published version, so its id does not tell the rows apart.
  const rows = computed(() => documents.value.map((document, index) => ({ ...document, key: `${pagination.skip + index}` })));

  return { rows, totalCount, outcome, loading, failed, pagination, load, filter };
}
