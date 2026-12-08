## Summary

<!-- Describe what this change does and why. -->

## Scope & Open-Source Hygiene Checklist

- [ ] Keeps `eta-bar` strictly scoped to progress bars, coarse ETAs, short stage summaries, subagent hierarchies, and attention alerts (no quota/billing/context/chat additions)
- [ ] Preserves `schemaVersion: 1` compatibility across `core/`, `macos/`, and `windows/`
- [ ] Contains zero personal home paths, private hostnames/IPs, tokens, or internal tooling references (`core/test/snapshot.test.mjs` passes)
- [ ] Tested changes across affected targets:
  - [ ] `cd core && npm test`
  - [ ] `cd macos && swift test` (if macOS touched)
  - [ ] `dotnet test windows/EtaBar.sln -c Release` (if Windows touched)
- [ ] Attached/verified QA rendered previews for any UI/layout changes
