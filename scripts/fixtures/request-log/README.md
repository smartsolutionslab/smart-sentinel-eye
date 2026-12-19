# request-log fixtures

`integration.sample.trx` is `integration-test-results-1-of-4`'s `integration.trx` from run 50395673568, the green push run
of `ci.yml` on `develop` at `29b063d6d6718fe14680667cb05cd5fd1d05e76b`. It is trimmed to four passing results: two plain
tests and two rows of one `[Theory]`. Console output and run-level output are removed, and nothing else is edited.

`wire/` and `noise-register.json` are inputs the comparison reads, in the shape the tests in
`scripts/request-log-compare.test.mjs` fix.
