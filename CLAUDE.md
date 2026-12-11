# CLAUDE.md

**This file is a compatibility entry point. It intentionally contains no rules of its own.**

Claude Code (and every other coding agent) must read **[`AGENTS.md`](./AGENTS.md)** in the repository
root. That file is the single source of truth for:

- what OpenStreamMS is and where code belongs,
- non-negotiable safety rules (this product runs as **LocalSystem**, installs drivers and rewrites `RDP-Tcp`),
- exact build/test commands and known environment traps,
- hard invariants and known open defects that must not be regressed,
- licensing rules for code derived from the reference repository (MultiSeat),
- Git workflow and branch/PR safety,
- when to stop and ask a human,
- multi-agent roles (Coordinator / Implementer / Reference analyst / Reviewer / Release owner).

## Additional context for Claude Code

| If you need… | Read |
|---|---|
| Verified architecture, components, machine mutations, security boundaries, test coverage, doc drift | [`docs/agent/PROJECT_STATE.md`](./docs/agent/PROJECT_STATE.md) |
| What MultiSeat does, and which of its ideas to adopt/adapt/reject/investigate | [`docs/agent/REFERENCE_AUDIT.md`](./docs/agent/REFERENCE_AUDIT.md) |
| Why an architectural decision was made | [`docs/agent/DECISIONS.md`](./docs/agent/DECISIONS.md) |
| What to work on next, and the acceptance criteria of open work | [`docs/agent/ROADMAP.md`](./docs/agent/ROADMAP.md) |
| How tasks, branches and multi-agent reviews are run | [`docs/agent/WORKFLOW.md`](./docs/agent/WORKFLOW.md) |
| What must pass before a change is accepted | [`docs/agent/QUALITY_GATES.md`](./docs/agent/QUALITY_GATES.md) |
| Where the previous agent stopped | [`docs/agent/HANDOFF.md`](./docs/agent/HANDOFF.md) |
| What previous agents did and learned | [`docs/agent/WORKLOG.md`](./docs/agent/WORKLOG.md) |

> **Note on the pre-existing `SKILLS.md`:** OpenStreamMS also carries an existing `SKILLS.md` (in Spanish) describing
> the *human skills* needed to work on the product. It is not an agent instruction file and is not
> superseded by this one. Do not delete it.
