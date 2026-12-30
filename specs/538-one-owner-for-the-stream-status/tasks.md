# 538 — Tasks

- [x] T001 Characterise every status transition in `useWhepSession.test.tsx`; observe it green
      against the unchanged hook.
- [x] T002 Give the status one owner and remove the suppression; T001 passes unmodified.
- [x] T003 Typecheck, lint, format and the unit suites of the apps.
- [x] T004 Read the click-to-first-frame lines from two CI runs of this branch and compare with the
      `develop` figures in `plan.md`.
      Two runs: p50 664 and 963 ms, p95 1081 and 1147 ms. Because of the 963, eight more runs were read:
      mean of all samples 738 ms against 713 ms before, within the spread between runs; minimum and maximum unmoved.
