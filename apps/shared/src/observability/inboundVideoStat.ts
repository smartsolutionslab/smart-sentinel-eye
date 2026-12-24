/** The first inbound video stat of a report, or null when it carries none. */
export function inboundVideoStatIn(report: Map<string, unknown>): Record<string, unknown> | null {
  for (const value of report.values()) {
    const stat = value as Record<string, unknown>;
    if (stat['type'] === 'inbound-rtp' && stat['kind'] === 'video') return stat;
  }
  return null;
}
