// Every console scope, so that no surface is gated away.
export const ALL_21_SCOPES = [
  'sse.variables.write',
  'sse.identity.kiosks.read',
  'sse.identity.devices.read',
  'sse.audit.read',
  'sse.cameras.read',
  'sse.overlays.read',
  'sse.identity.devices.write',
  'sse.rules.read',
  'sse.overlays.write',
  'sse.events.read',
  'sse.streams.write',
  'sse.layouts.write',
  'sse.variables.read',
  'sse.events.write',
  'sse.identity.kiosks.write',
  'sse.rules.write',
  'sse.webhooks.write',
  'sse.cameras.write',
  'sse.streams.read',
  'sse.events.types.write',
  'sse.layouts.read',
].join(' ');

/** A session that may do everything but this. */
export const allScopesExcept = (scope: string) =>
  ALL_21_SCOPES.split(' ')
    .filter((held) => held !== scope)
    .join(' ');
