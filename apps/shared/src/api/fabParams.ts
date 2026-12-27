/** Spread into a request: no `params` key at all without a fab, because RTK Query appends a bare `?` for an empty one. */
export function fabParams(fabId: string | undefined): { params?: { fabId: string } } {
  return fabId === undefined || fabId === '' ? {} : { params: { fabId } };
}
