// A stand-in for `git` for the --pr mode. FAKE_SCENARIO carries { git: { tip, staleTip, head, parent, mergeBase } }.
// The local `origin/develop` is `staleTip` until a fetch names develop, and the PR head is unknown to merge-base
// until a fetch names it; `ls-tree` and `show` answer git.files, the committed files of the head by path; `diff --name-only` answers git.changed (by sha or as pull/<n>/head), so the order of the calls is observable.

import { appendFileSync, existsSync, readFileSync, writeFileSync } from 'node:fs';

const args = process.argv.slice(2);
const { git } = JSON.parse(readFileSync(process.env.FAKE_SCENARIO, 'utf8'));
const state = existsSync(process.env.FAKE_STATE) ? JSON.parse(readFileSync(process.env.FAKE_STATE, 'utf8')) : {};
const save = () => writeFileSync(process.env.FAKE_STATE, JSON.stringify(state));
appendFileSync(process.env.FAKE_LOG, `${JSON.stringify({ tool: 'git', args })}\n`);

const fail = (message, code = 128) => {
  process.stderr.write(`fatal: ${message}\n`);
  process.exit(code);
};
const developNames = ['origin/develop', 'refs/remotes/origin/develop', 'origin/develop^{commit}'];
const [command, ...rest] = args;
const files = git.files ?? { 'tests/Integration.Tests/Fixtures/RequestLog/noise-register.json': '{"entries":[]}' };
const requireHead = (name) => {
  if (name !== git.head || !state.headFetched) fail(`bad revision '${name}'`);
};

if (command === 'fetch') {
  if (rest.some((argument) => /(^|[+/:])develop($|:)/.test(argument))) state.developFetched = true;
  if (rest.some((argument) => argument.includes(git.head) || /(^|\/)pull\/\d+\/head/.test(argument))) state.headFetched = true;
  save();
} else if (command === 'rev-parse') {
  const name = rest.at(-1);
  if (developNames.includes(name)) console.log(state.developFetched ? git.tip : git.staleTip);
  else if (name === `${git.head}^`) console.log(git.parent);
  else if (name === git.head) state.headFetched ? console.log(git.head) : fail(`bad revision '${name}'`);
  else if (name === git.tip) console.log(git.tip);
  else fail(`bad revision '${name}'`);
} else if (command === 'merge-base') {
  const names = rest.filter((argument) => !argument.startsWith('-'));
  if (!names.includes(git.head) || !state.headFetched) fail('Not a valid commit name');
  console.log(git.mergeBase);
} else if (command === 'diff') {
  if (!rest.includes('--name-only')) fail('fake git: only diff --name-only is supported', 1);
  if (!state.headFetched) fail('bad revision');
  console.log((git.changed ?? []).join('\n'));
} else if (command === 'ls-tree') {
  const separator = rest.indexOf('--');
  requireHead(rest[separator - 1]);
  const listed = Object.keys(files).filter((file) => rest.slice(separator + 1).some((directory) => file.startsWith(`${directory}/`)));
  process.stdout.write(listed.map((file) => `${file}\0`).join(''));
} else if (command === 'show') {
  const [, revision, file] = /^([^:]+):(.+)$/.exec(rest[0]);
  requireHead(revision);
  if (files[file] === undefined) fail(`path '${file}' does not exist in '${revision}'`);
  process.stdout.write(files[file]);
} else if (command === 'ls-remote') {
  console.log(`${git.tip}\trefs/heads/develop`);
} else if (command === 'push') {
  // recorded in the log, always succeeds
} else {
  fail(`fake git: unsupported command ${args.join(' ')}`, 1);
}
