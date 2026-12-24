/**
 * Completes a query double that only states `data`. RTK answers with both, and for an argument that
 * does not change they are the same.
 */
export function withCurrentData<T extends { data?: unknown }>(result: T): T & { currentData: unknown } {
  return { ...result, currentData: result.data };
}
