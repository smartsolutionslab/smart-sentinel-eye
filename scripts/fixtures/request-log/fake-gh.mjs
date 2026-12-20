// A stand-in for the `gh` CLI that the --pr mode drives. FAKE_SCENARIO names the canned answers, FAKE_STATE the
// per-invocation state (is the base run dispatched yet, how many branch polls), FAKE_LOG the argv of every call.
//
// Supported: `pr view`, `run list`, `run download`, `run watch`, `workflow run`, and `api` for the artifact list of a
// run and the zip of one artifact. Anything else, and `--jq`, fails loudly.

import { appendFileSync, cpSync, existsSync, readFileSync, readdirSync, writeFileSync } from 'node:fs';
import { execFileSync } from 'node:child_process';
import path from 'node:path';

const args = process.argv.slice(2);
const scenario = JSON.parse(readFileSync(process.env.FAKE_SCENARIO, 'utf8'));
const state = existsSync(process.env.FAKE_STATE) ? JSON.parse(readFileSync(process.env.FAKE_STATE, 'utf8')) : { dispatched: false, branchPolls: 0 };
state.branchPolls ??= 0;
const save = () => writeFileSync(process.env.FAKE_STATE, JSON.stringify(state));
appendFileSync(process.env.FAKE_LOG, `${JSON.stringify({ tool: 'gh', args })}\n`);

const flag = (name) => (args.includes(name) ? args[args.indexOf(name) + 1] : undefined);
const fail = (message, code = 1) => {
  process.stderr.write(`fake gh: ${message}\n`);
  process.exit(code);
};
const emit = (value) => process.stdout.write(`${JSON.stringify(value)}\n`);
const artifactsOf = (runId) => scenario.artifacts?.[String(runId)] ?? [];

if (args.includes('--jq') || args.includes('-q') || args.includes('--template')) fail('--jq and --template are not supported, parse the JSON in node');

const [area, verb] = args;
if (area === 'pr' && verb === 'view') {
  emit({ number: Number(args[2]), headRefOid: scenario.head, headRefName: 'feature', baseRefName: 'develop' });
} else if (area === 'run' && verb === 'list') {
  const source = !args.includes('--branch')
    ? scenario.runs
    : !state.dispatched
      ? (scenario.branchBefore ?? [])
      : scenario.branchAfter[Math.min(state.branchPolls++, scenario.branchAfter.length - 1)];
  save();
  const dispatchedAt = new Date((state.dispatchedAt ?? Date.now()) + 2000).toISOString();
  const runs = JSON.parse(JSON.stringify(source).replaceAll('@dispatch', dispatchedAt).replaceAll('@before', '2020-01-01T00:00:00Z'));
  const wanted = (run) =>
    (flag('--commit') === undefined || run.headSha === flag('--commit'))
    && (flag('--branch') === undefined || run.headBranch === flag('--branch'))
    && (flag('--event') === undefined || run.event === flag('--event'))
    && (flag('--status') === undefined || run.conclusion === flag('--status'));
  emit(runs.filter(wanted).slice(0, Number(flag('--limit') ?? 20)));
} else if (area === 'run' && verb === 'download') {
  const runId = args[2];
  const directory = flag('--dir') ?? '.';
  const pattern = new RegExp(`^${(flag('--pattern') ?? flag('--name') ?? '*').replace(/[.+?^${}()|[\]\\]/g, '\\$&').replaceAll('*', '.*')}$`);
  const matching = artifactsOf(runId).filter((artifact) => pattern.test(artifact.name));
  if (matching.length === 0) fail(`no artifact of run ${runId} matches`);
  if (new Set(matching.map((artifact) => artifact.name)).size !== matching.length) fail('duplicate artifact names, download by id');
  for (const artifact of matching) {
    const target = path.join(directory, artifact.name);
    if (existsSync(target) && readdirSync(target).length > 0) fail(`${target} exists and is not empty`);
    cpSync(artifact.dir, target, { recursive: true });
  }
} else if (area === 'run' && verb === 'watch') {
  process.exit(scenario.watchExit ?? 0);
} else if (area === 'workflow' && verb === 'run') {
  state.dispatched = true;
  state.dispatchedAt = Date.now();
  save();
} else if (area === 'api') {
  const endpoint = args[1];
  const listing = /actions\/runs\/(\d+)\/artifacts/.exec(endpoint);
  const zip = /actions\/artifacts\/(\d+)\/zip/.exec(endpoint);
  if (listing !== null) {
    const artifacts = artifactsOf(listing[1]).map(({ id, name, created_at: createdAt, expired }) => ({ id, name, created_at: createdAt, expired: expired === true, size_in_bytes: 1 }));
    emit({ total_count: artifacts.length, artifacts });
  } else if (zip !== null) {
    const artifact = Object.values(scenario.artifacts).flat().find((candidate) => candidate.id === Number(zip[1]));
    if (artifact === undefined) fail(`no artifact ${zip[1]}`);
    process.stdout.write(execFileSync('zip', ['-qr', '-', '.'], { cwd: artifact.dir, maxBuffer: 1 << 28 }));
  } else {
    fail(`unsupported endpoint ${endpoint}`);
  }
} else {
  fail(`unsupported command ${args.join(' ')}`);
}
