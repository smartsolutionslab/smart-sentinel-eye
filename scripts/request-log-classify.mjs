// Decides, for one test, whether the requests it sent changed: identical, register, allowed or different.

import { Members, stringify } from './request-log-json.mjs';

const stripNumbers = (text) => text.replace(/#\d+>/g, '#>');
const stripHexNumbers = (text) => text.replace(/(<hex\d+)#\d+>/g, '$1#>');
const sameLists = (left, right) => left.length === right.length && left.every((item, index) => item === right[index]);

const collapseConsecutive = (texts) => texts.filter((text, index) => index === 0 || text !== texts[index - 1]);

// Each class rewrites one side's request texts so that what the class allows to vary no longer does.
// A register entry may list several; they are applied in this order, which is the order of the table.
const numberSuffixes = (texts) => {
  const numbers = new Map();
  const number = (suffix) => {
    const key = suffix.toLowerCase();
    if (!numbers.has(key)) numbers.set(key, numbers.size + 1);
    return numbers.get(key);
  };
  return texts.map((text) => text.replace(/-([0-9a-fA-F]{4,7})"(?!:)/g, (_, suffix) => `-<suffix#${number(suffix)}>"`));
};

const withoutIfMatchValues = (text) => text.replace(/"if-match":"(?:[^"\\]|\\.)*"/g, '"if-match":"<value>"');

const ROLE = /<([A-Za-z][A-Za-z0-9]*)#(\d+)>/g;

const firstOfEach = (texts) => {
  const seen = new Set();
  return texts.filter((text) => {
    const key = stripNumbers(text);
    if (seen.has(key)) return false;
    seen.add(key);
    return true;
  });
};

const renumberRoles = (texts) => {
  const numbers = new Map();
  return texts.map((text) =>
    text.replace(ROLE, (_, kind, number) => {
      const key = `${kind}#${number}`;
      if (!numbers.has(key)) numbers.set(key, [...numbers.keys()].filter((known) => known.startsWith(`${kind}#`)).length + 1);
      return `<${kind}#${numbers.get(key)}>`;
    }),
  );
};

const NOISE = {
  'name-suffix': numberSuffixes,
  'timestamp-name': (texts) => texts.map(stripHexNumbers),
  'if-match-value': (texts) => texts.map(withoutIfMatchValues),
  'poll-count': (texts) => renumberRoles(firstOfEach(texts)),
  order: (texts) => texts.map(stripNumbers).sort(),
};

const classesOf = (entry) => (entry === undefined ? [] : [entry].flat());

function noiseNormalised(classes, texts) {
  return Object.entries(NOISE).reduce((current, [name, rewrite]) => (classes.includes(name) ? rewrite(current) : current), texts);
}

export function lineDiff(base, slice) {
  const table = Array.from({ length: base.length + 1 }, () => new Array(slice.length + 1).fill(0));
  for (let i = base.length - 1; i >= 0; i -= 1) {
    for (let j = slice.length - 1; j >= 0; j -= 1) {
      table[i][j] = base[i] === slice[j] ? table[i + 1][j + 1] + 1 : Math.max(table[i + 1][j], table[i][j + 1]);
    }
  }

  const lines = [];
  let i = 0;
  let j = 0;
  while (i < base.length || j < slice.length) {
    if (i < base.length && j < slice.length && base[i] === slice[j]) {
      i += 1;
      j += 1;
    } else if (j >= slice.length || (i < base.length && table[i + 1][j] >= table[i][j + 1])) {
      lines.push(`- ${base[i]}`);
      i += 1;
    } else {
      lines.push(`+ ${slice[j]}`);
      j += 1;
    }
  }
  return lines;
}

function normalise(node, wire, memberPath) {
  if (wire.verbatim.has(memberPath)) return node;
  if (Array.isArray(node)) return node.map((item) => normalise(item, wire, `${memberPath}[]`));
  if (!(node instanceof Members)) return node;

  const kept = [];
  for (const [name, value] of node.pairs) {
    const here = memberPath === '' ? name : `${memberPath}.${name}`;
    if (wire.absentEqualsNull.has(here) && value === null) continue;
    kept.push([name, normalise(value, wire, here)]);
  }
  return new Members(kept.sort(([left], [right]) => (left < right ? -1 : left > right ? 1 : 0)));
}

function describeBody(base, slice, wire, memberPath, differences) {
  if (wire.verbatim.has(memberPath)) return;
  if (base instanceof Members && slice instanceof Members) {
    const names = [...new Set([...base.pairs, ...slice.pairs].map(([name]) => name))];
    const order = (members) => members.pairs.map(([name]) => name).filter((name) => base.has(name) && slice.has(name));
    if (!sameLists(order(base), order(slice))) differences.push(`member order differs at ${memberPath || 'body'}`);
    for (const name of names) {
      const here = memberPath === '' ? name : `${memberPath}.${name}`;
      if (base.has(name) !== slice.has(name)) differences.push(`${here}: absent against null`);
      else describeBody(base.get(name), slice.get(name), wire, here, differences);
    }
  } else if (Array.isArray(base) && Array.isArray(slice)) {
    base.forEach((item, index) => describeBody(item, slice[index], wire, `${memberPath}[]`, differences));
  }
}

// Test camera addresses draw their last octet at random, so two runs may number a repeated octet differently.
const withoutOctetNumbers = (text) => text.replace(/<octet#\d+>/g, '<octet#>');

function allowedPair(base, slice, wires) {
  const [baseText, sliceText] = [stringify(base), stringify(slice)];
  if (baseText !== sliceText && withoutOctetNumbers(baseText) === withoutOctetNumbers(sliceText)) {
    return [`${base.get('method')} ${base.get('path')}: octet role numbers differ`];
  }

  if (stringify(base.without('body')) !== stringify(slice.without('body'))) return null;
  const [baseBody, sliceBody] = [base.get('body'), slice.get('body')];
  if (stringify(baseBody) === stringify(sliceBody)) return [];

  const method = base.get('method');
  const requestPath = base.get('path');
  const wire = wires.find((candidate) => candidate.method === method && candidate.pattern.test(requestPath));
  if (wire === undefined) return null;
  if (stringify(normalise(baseBody, wire, '')) !== stringify(normalise(sliceBody, wire, ''))) return null;

  const differences = [];
  describeBody(baseBody, sliceBody, wire, '', differences);
  return differences.map((difference) => `${method} ${requestPath}: ${difference}`);
}

function allowedDifferences(base, slice, wires) {
  if (base.length !== slice.length) return null;
  const pairs = base.map((entry, index) => allowedPair(entry, slice[index], wires));
  return pairs.includes(null) ? null : pairs.flat();
}

const SAFE_METHODS = ['GET', 'HEAD'];

const collapseEntries = (entries) =>
  entries.filter(
    (entry, index) =>
      index === 0 || !SAFE_METHODS.includes(entry.get('method')) || stringify(entry) !== stringify(entries[index - 1]),
  );

function compareRequests(base, slice, { register, wires }, test) {
  const [baseEntries, sliceEntries] = [collapseEntries(base), collapseEntries(slice)];
  const [baseTexts, sliceTexts] = [baseEntries.map(stringify), sliceEntries.map(stringify)];
  const diff = lineDiff(baseTexts, sliceTexts);
  if (sameLists(baseTexts, sliceTexts)) return { outcome: 'identical', diff: [] };

  const classes = classesOf(register.get(test)).filter((name) => name in NOISE);
  const registered = (texts) => noiseNormalised(classes, texts).map(withoutOctetNumbers);
  if (classes.length > 0 && sameLists(registered(baseTexts), registered(sliceTexts))) {
    return { outcome: 'register', reason: `the noise register names this test as ${classes.join(' and ')}`, diff };
  }

  const differences = allowedDifferences(baseEntries, sliceEntries, wires);
  return differences === null ? { outcome: 'different', diff } : { outcome: 'allowed', differences, diff };
}

const passed = (run, test) => (run.outcomes.get(test) ?? []).length > 0 && run.outcomes.get(test).every((outcome) => outcome === 'Passed');

const unreadableTests = (base, slice) => {
  const broken = new Set([...base.broken, ...slice.broken]);
  return new Set([...base.shardOf, ...slice.shardOf].filter(([, shard]) => broken.has(shard)).map(([test]) => test));
};

const verdictOnly = (test, outcome, reason) => ({ test, outcome, reason, diff: [] });

function joinTrx(base, slice, unreadable, loggedTests) {
  const results = [];
  const tests = [...new Set([...base.outcomes.keys(), ...slice.outcomes.keys()])].filter((test) => !unreadable.has(test)).sort();
  for (const test of tests) {
    const [inBase, inSlice] = [base.outcomes.has(test), slice.outcomes.has(test)];
    if (!inSlice) results.push(verdictOnly(test, 'different', 'the test is in the base run only: removed or renamed in the slice'));
    else if (!inBase && passed(slice, test)) results.push(verdictOnly(test, 'new', 'the test is in the slice run only, and passed there'));
    else if (!inBase) results.push(verdictOnly(test, 'incomplete', 'the test is in the slice run only, and did not pass there'));
    else if (passed(base, test) && passed(slice, test) && !loggedTests.has(test)) {
      results.push(verdictOnly(test, 'unlogged', 'the test passed in both runs and wrote no request log lines in either'));
    }
  }
  return results;
}

export function compareAll(base, slice, inputs) {
  const unreadable = unreadableTests(base, slice);
  const keys = [...new Set([...base.logs.keys(), ...slice.logs.keys()])].sort();
  const loggedTests = new Set(keys.map((key) => (base.logs.get(key) ?? slice.logs.get(key)).test));
  const results = [...unreadable].map((test) => verdictOnly(test, 'incomplete', 'a shard of this test could not be read in one of the runs'));
  const joined = joinTrx(base, slice, unreadable, loggedTests);
  results.push(...joined);
  const decided = new Set(joined.filter((entry) => entry.outcome !== 'unlogged').map((entry) => entry.test));

  for (const key of keys) {
    const { test, invocation } = (base.logs.get(key) ?? slice.logs.get(key));
    if (unreadable.has(test) || decided.has(test)) continue;

    if (!passed(base, test) || !passed(slice, test)) {
      results.push({ test, invocation, outcome: 'incomplete', reason: 'the test did not pass in both runs, so it is re-run, not compared', diff: [] });
      continue;
    }

    const [baseEntry, sliceEntry] = [base.logs.get(key), slice.logs.get(key)];
    const verdict = compareRequests(baseEntry?.requests ?? [], sliceEntry?.requests ?? [], inputs, test);
    const absent = baseEntry === undefined ? 'base' : sliceEntry === undefined ? 'slice' : undefined;
    results.push({
      test,
      invocation,
      ...verdict,
      ...(absent === undefined ? {} : { outcome: 'different', reason: `the test has entries in the ${absent === 'base' ? 'slice' : 'base'} log only` }),
    });
  }
  return results;
}
