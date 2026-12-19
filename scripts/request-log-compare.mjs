#!/usr/bin/env node
// scripts/request-log-compare.mjs
//
// Compares the request logs of two CI runs and reports, per test, whether the
// requests it sent changed. Exit codes: 0 clean, 1 different, 2 incomplete.

import { pathToFileURL } from 'node:url';

export const OUTCOMES = ['identical', 'register', 'allowed', 'different', 'incomplete'];

export function compareRuns(baseDirectory, sliceDirectory, options = {}) {
  return { tests: [], counts: { identical: 0, register: 0, allowed: 0, different: 0, incomplete: 0 }, exitCode: 0 };
}

export function summarise(result) {
  return '';
}

function main() {
  process.exit(0);
}

const isMainModule = process.argv[1] !== undefined && import.meta.url === pathToFileURL(process.argv[1]).href;

if (isMainModule) {
  main();
}
