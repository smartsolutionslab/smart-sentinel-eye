#!/usr/bin/env node
// The coverage gate (ADR-0065) over a merged Cobertura report.
//
//   node scripts/coverage-gate.mjs --report <Cobertura.xml> --report-directory <dir>

import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';

export function readRates(cobertura) {
  return [...cobertura.matchAll(/<package\b[^>]*>/g)].map(([tag]) => ({
    assembly: /\bname="([^"]*)"/.exec(tag)?.[1],
    rate: Number(/\bline-rate="([^"]*)"/.exec(tag)?.[1]) * 100,
  }));
}

export function evaluate({ rates, thresholds }) {
  const reported = new Set(rates.map(({ assembly }) => assembly));
  // Without this check a missing assembly is skipped in silence and the gate still reads as passed.
  const absent = Object.keys(thresholds).filter((assembly) => !reported.has(assembly));
  if (absent.length > 0) {
    return {
      passed: false,
      lines: [],
      error:
        `These gated assemblies are absent from the coverage report: ${absent.join(', ')}. ` +
        'Their thresholds would be skipped silently rather than enforced, so the run is ' +
        'failing instead of reporting a pass it has not earned. Usually a lost or ' +
        'incomplete coverlet collection — rebuild the affected test projects. See #1142.',
    };
  }

  const gated = rates.filter(({ assembly }) => assembly in thresholds);
  const lines = gated.map(({ assembly, rate }) => {
    const gate = thresholds[assembly];
    return `${assembly.padEnd(50)} ${rate.toFixed(1).padStart(7)}%   (gate >= ${gate}%)  ${rate >= gate ? 'PASS' : 'FAIL'}`;
  });
  const failed = gated.filter(({ assembly, rate }) => !(rate >= thresholds[assembly]));

  // Its tests passed, so exactly 0.0% means lost data: usually a DLL/PDB pair left behind by an interrupted
  // coverlet run, and every later --no-build run repeats it.
  const lost = failed.filter(({ rate }) => rate === 0).map(({ assembly }) => assembly);
  const error =
    lost.length > 0
      ? `Coverage data was lost for: ${lost.join(', ')}. A gated assembly ` +
        'cannot genuinely be at 0.0% when its tests pass, so the gate result is ' +
        'meaningless rather than failing. This is usually a stale DLL/PDB pair from an ' +
        "interrupted coverlet run — delete the affected test project's bin/obj, rebuild, " +
        'and re-run. See #1142.'
      : undefined;
  return { passed: failed.length === 0, lines, error };
}

function main(args) {
  const option = (name) => args[args.indexOf(name) + 1];
  const thresholds = JSON.parse(readFileSync(new URL('coverage-thresholds.json', import.meta.url), 'utf8'));
  const { passed, lines, error } = evaluate({ rates: readRates(readFileSync(option('--report'), 'utf8')), thresholds });

  console.log('\n==> Coverage gate (ADR-0065):');
  for (const line of lines) console.log(line);
  const index = `${option('--report-directory')}/index.html`;
  if (passed) console.log(`\nAll gates pass. Report: ${index}`);
  else if (error) console.error(`\n${error}`);
  else console.log(`\nCoverage gate failed. See report: ${index}`);
  process.exitCode = passed ? 0 : 1;
}

if (process.argv[1] === fileURLToPath(import.meta.url)) main(process.argv.slice(2));
