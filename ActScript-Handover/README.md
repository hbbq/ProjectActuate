# ActScript Design & Specification Handover
Baseline: design-handover-0.1 · 2026-12-02 · ProjectActuate Phase 0.7.0 input

**Status: accepted design direction, not a normative language release.** This package is a review input, not authorization to implement the compiler.

Read `CODEX_PHASE_0.7.0.md` first for the task; `VISION.md` for invariants; `DESIGN_DECISIONS.md` for the individual decisions; `LANGUAGE_DESIGN.md`, `ARCHITECTURE.md`, `STANDARD_LIBRARY.md` and `TOOLING.md` for navigation; `OPEN_ISSUES.md` for blockers; `CONFORMANCE.md` and `reference-cases/` for proposed verification; `IMPLEMENTATION_ROADMAP.md` for gates. JSON under `contracts/` is a design inventory, not authoritative formal contracts yet. `source-baseline/` contains the supplied historical technical documents, unmodified. `MANIFEST.json` records hashes.

## Provenance and limitations
The register contains 117 consecutively numbered decisions across 16 sections. Steps 1–13 were reconstructed from detailed retained conversation summaries, not the complete original dialogue. Steps 14–16 use visible design exchanges. English titles and wording are normalized, not literal transcript quotes. No guarantee of lossless coverage can be made until the original conversation/export is compared. The supplied technical documents were copied, not checked against the live repository. In particular the supplied ISA document is headed 1.0 while ActASM targets 1.1; resolve precedence using current code and reports. All accepted choices are distinguished from suggested syntax and unresolved semantics. Do not treat illustrative code or numbers as tested. No source code was modified.

If the original transcript is unavailable, record that as a source-coverage blocker; request the export from the owner, rather than inventing missing decisions. Do not mark the baseline fully accepted until the owner has reviewed the gaps.
