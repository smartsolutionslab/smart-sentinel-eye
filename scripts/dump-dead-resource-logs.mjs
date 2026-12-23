#!/usr/bin/env node
// Prints the last console lines of every composed resource that did not start, read from the files
// DCP keeps per resource, through the same credential patterns the Playwright artifacts get. The job
// log of a public repository is public, so nothing is printed unscrubbed. Never fails the step.
//
//   node scripts/dump-dead-resource-logs.mjs [--status <file>] [--dcp-root <dir>] [--apphost-log <file>] [--lines <n>]

import { readFileSync, readdirSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { applyPatternBackstop } from './scrub-playwright-artifacts.mjs';

function option(name, fallback) {
  const index = process.argv.indexOf(`--${name}`);
  return index === -1 ? fallback : process.argv[index + 1];
}

const statusFile = option('status', path.join(process.env.GITHUB_WORKSPACE ?? process.cwd(), 'stack-status.tsv'));
const dcpRoot = option('dcp-root', process.env.TMPDIR ?? tmpdir());
const apphostLog = option('apphost-log', undefined);
const lineCount = Number(option('lines', '60'));

// Server output also carries connection strings and URLs, which browser artifacts do not.
function scrub(text) {
  return applyPatternBackstop(text)
    .replace(/(\w*(?:password|pwd|secret|accountkey|apikey)\w*\s*[=:]\s*)[^;&\s"',]+/gi, '$1[REDACTED]')
    .replace(/(\w+:\/\/[^:/\s@]*:)[^@\s/]+@/g, '$1[REDACTED]@');
}

function deadResources() {
  let text;
  try {
    text = readFileSync(statusFile, 'utf8');
  } catch {
    return [];
  }
  return text
    .split('\n')
    .filter((line) => line && !line.startsWith('#'))
    .map((line) => line.split('\t'))
    .filter(([, state, exitCode]) => state !== 'Running' && !(state === 'Finished' && (exitCode ?? '') === '0'))
    .map(([name]) => name);
}

function outputFilesOf(name) {
  try {
    return readdirSync(dcpRoot, { withFileTypes: true })
      .filter((entry) => entry.isDirectory() && entry.name.startsWith('aspire-dcp'))
      .flatMap((directory) =>
        readdirSync(path.join(dcpRoot, directory.name))
          .filter((file) => file.startsWith(name))
          .map((file) => path.join(dcpRoot, directory.name, file)),
      );
  } catch {
    return [];
  }
}

for (const name of deadResources()) {
  const files = outputFilesOf(name);
  if (files.length === 0) console.log(`--- ${name}: no console output file found ---`);
  for (const file of files) {
    const tail = readFileSync(file, 'utf8').trimEnd().split('\n').slice(-lineCount).join('\n');
    console.log(`--- ${name}: last ${lineCount} lines of ${path.basename(file)} ---`);
    console.log(scrub(tail));
  }
}

if (apphostLog !== undefined) {
  try {
    const tail = readFileSync(apphostLog, 'utf8').trimEnd().split('\n').slice(-lineCount).join('\n');
    console.log(`--- last ${lineCount} lines of ${path.basename(apphostLog)} ---`);
    console.log(scrub(tail));
  } catch {
    console.log(`--- ${path.basename(apphostLog)}: not readable ---`);
  }
}
