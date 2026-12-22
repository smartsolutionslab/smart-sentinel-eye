// The two committed inputs the comparison reads: the noise register and the wire files.

import { existsSync, readdirSync, readFileSync } from 'node:fs';
import path from 'node:path';

export const NOISE_REGISTER = 'tests/Integration.Tests/Fixtures/RequestLog/noise-register.json';
export const WIRE_DIRECTORY = 'tests/Integration.Tests/Builders';

export function loadNoiseRegister(file) {
  const document = JSON.parse(readFileSync(file, 'utf8'));
  return new Map((document.entries ?? []).map((entry) => [entry.test, entry.class]));
}

function templateToPattern(template) {
  const escaped = template
    .split(/\{[^}]*\}/)
    .map((part) => part.replace(/[.*+?^${}()|[\]\\]/g, '\\$&'))
    .join('[^/]+');
  return new RegExp(`^${escaped}$`);
}

export function loadWires(directory) {
  if (!existsSync(directory)) return [];

  return readdirSync(directory, { recursive: true })
    .filter((file) => file.endsWith('.wire.json'))
    .map((file) => {
      const wire = JSON.parse(readFileSync(path.join(directory, file), 'utf8'));
      return {
        method: wire.method,
        pattern: templateToPattern(wire.path),
        absentEqualsNull: new Set(wire.absentEqualsNull ?? []),
        verbatim: new Set(wire.verbatim ?? []),
      };
    });
}
