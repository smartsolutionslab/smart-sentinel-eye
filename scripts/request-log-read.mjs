// Reads one CI run's downloaded artifacts: per shard a trx (which tests passed) and a request log.

import { existsSync, readdirSync, readFileSync } from 'node:fs';
import path from 'node:path';

import { Members, parseJson } from './request-log-json.mjs';

const SHARDS = [1, 2, 3, 4];

const unescapeXml = (text) =>
  text.replace(/&quot;/g, '"').replace(/&apos;/g, "'").replace(/&lt;/g, '<').replace(/&gt;/g, '>').replace(/&amp;/g, '&');

function attributes(text) {
  return Object.fromEntries([...text.matchAll(/([\w:]+)="([^"]*)"/g)].map(([, name, value]) => [name, unescapeXml(value)]));
}

export function parseTrx(xml) {
  const methodOf = new Map();
  for (const [, tag, body] of xml.matchAll(/<UnitTest\b([^>]*)>([\s\S]*?)<\/UnitTest>/g)) {
    const method = /<TestMethod\b([^>]*)>/.exec(body);
    if (method === null) continue;
    const { className, name } = attributes(method[1]);
    methodOf.set(attributes(tag).id, `${className}.${name}`);
  }

  const outcomes = new Map();
  for (const [, tag] of xml.matchAll(/<UnitTestResult\b([^>]*)>/g)) {
    const { testId, outcome } = attributes(tag);
    const method = methodOf.get(testId);
    if (method !== undefined) outcomes.set(method, [...(outcomes.get(method) ?? []), outcome]);
  }
  return outcomes;
}

export function parseLog(text) {
  const entries = new Map();
  text.split('\n').forEach((line, index) => {
    if (line.trim() === '') return;
    let parsed;
    try {
      parsed = parseJson(line);
    } catch (error) {
      throw new SyntaxError(`line ${index + 1}: ${error.message}`);
    }
    const test = parsed instanceof Members ? parsed.get('test') : undefined;
    const invocation = parsed instanceof Members ? parsed.get('invocation')?.text : undefined;
    if (typeof test !== 'string' || invocation === undefined) throw new SyntaxError(`line ${index + 1}: no test or invocation`);

    const key = `${test}\u0000${invocation}`;
    const entry = entries.get(key) ?? { test, invocation, requests: [] };
    entries.set(key, entry);
    if (parsed.get('end') !== true) entry.requests.push(parsed.without('seq', 'test', 'invocation'));
  });
  return entries;
}

function filesUnder(directory, accept) {
  return readdirSync(directory, { recursive: true }).filter(accept).map((file) => path.join(directory, file));
}

/** A run: its logs by test and invocation, its trx outcomes by method, and the shards that could not be read. */
export function readRun(directory) {
  const run = { logs: new Map(), outcomes: new Map(), shardOf: new Map(), broken: new Set(), problems: [] };

  for (const shard of SHARDS) {
    const shardDirectory = path.join(directory, `integration-test-results-${shard}-of-4`);
    const fail = (reason) => {
      run.broken.add(shard);
      run.problems.push(`shard ${shard}: ${reason}`);
    };
    if (!existsSync(shardDirectory)) {
      fail('the artifact is missing');
      continue;
    }

    const trxFiles = filesUnder(shardDirectory, (file) => file.endsWith('.trx'));
    const logFiles = filesUnder(shardDirectory, (file) => /(^|\/)request-log\/shard-\d+\.jsonl$/.test(file));
    if (trxFiles.length !== 1) fail(`expected one trx, found ${trxFiles.length}`);
    if (logFiles.length !== 1) fail(`expected one request log, found ${logFiles.length}`);

    if (trxFiles.length === 1) {
      for (const [method, outcomes] of parseTrx(readFileSync(trxFiles[0], 'utf8'))) {
        run.outcomes.set(method, [...(run.outcomes.get(method) ?? []), ...outcomes]);
        run.shardOf.set(method, shard);
      }
    }
    if (logFiles.length !== 1) continue;

    try {
      for (const [key, entry] of parseLog(readFileSync(logFiles[0], 'utf8'))) run.logs.set(key, { ...entry, shard });
    } catch (error) {
      fail(`the request log is malformed, ${error.message}`);
    }
  }

  for (const [key, entry] of run.logs) if (run.broken.has(entry.shard)) run.logs.delete(key);
  return run;
}
