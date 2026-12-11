# WORKFLOW — how work gets done on OpenStreamMS

> Applies to humans and agents alike. Safety rules live in [`AGENTS.md`](../../AGENTS.md) §2/§11; gates in
> [`QUALITY_GATES.md`](QUALITY_GATES.md). This file describes the *process* between "an issue exists" and
> "it is merged".

---

## 1. The unit of work

**One issue → one branch → one PR → one logical change.** A PR that fixes a bug *and* reformats a file is
rejected by review, not because reformatting is wrong, but because it makes the regression surface
unknowable on a product that rewrites `RDP-Tcp` and installs drivers.

An issue is ready to start only when it has:

- [ ] a **verifiable** acceptance criterion (something a reviewer can run or read, not "works better");
- [ ] a **scope boundary** (files/areas it must not touch);
- [ ] an **evidence** line (the `path:line` or reproduction that proves the problem exists);
- [ ] a **verification plan** (which gate proves it, and whether a VM is required).

`docs/agent/ROADMAP.md` §3 shows the format for the issues proposed in Phase 0.

---

## 2. Branch, commit and PR conventions

```
<type>/<short-slug>          feat/seat-lifecycle-gate
                             fix/sunshine-identity
                             docs/agent-development-foundation
                             chore/ci-test-gate
                             i18n/locale-pt-br
```

- Branch **from `origin/master`** (`git fetch --all --prune` first). Never from a stale local `master`.
- Commit subject: `<type>(<scope>): <what changed and why>`, imperative, ≤ 72 chars.
- Commit body: what was **run**, what was **not** verified, and the evidence/issue it closes.
- **Do not** amend or force-push a branch that has been reviewed; add a follow-up commit instead.
- PR body template:

```markdown
## What
## Why (issue / evidence)
## Verification
- [x] dotnet build -c Release            → 0 errors, N warnings
- [x] dotnet test …                      → N/N passed
- [x] node --test tests/i18n.test.cjs     → 18/18
- [ ] VM verification (NOT RUN — reason)
## Risk / rollback
## Invariants touched (AGENTS.md §5)
```

- **Humans merge.** An agent may open a PR, request review, push follow-ups — never merge to `master`.

---

## 3. Task lifecycle (agent-facing)

```
1. PICK        choose one issue from ROADMAP.md (never two at once)
2. READ        AGENTS.md §5/§6, PROJECT_STATE.md sections the change touches, DECISIONS.md entries
               that constrain it, and the code + callers of every file you will edit
3. RECONFIRM   re-verify the evidence line still holds at the current HEAD; if the repo contradicts
               PROJECT_STATE.md, STOP and report (AGENTS.md §12)
4. PLAN        write the plan in the PR draft: files, invariants at risk, verification plan
5. IMPLEMENT   smallest change that satisfies the acceptance criteria
6. TEST        new/updated tests in the same commit as the change
7. GATE        run every applicable gate from QUALITY_GATES.md and paste real output
8. SELF-REVIEW read your own full diff (`git diff origin/master...HEAD`) before asking anyone else
9. REVIEW      independent reviewer (see §5)
10. HANDOFF    update WORKLOG.md; update HANDOFF.md if you stop mid-task
```

Steps 2, 3 and 8 are the ones agents skip. Do not skip them.

---

## 4. Multi-agent coordination rules

The Phase 0 team: **Coordinator (root)** → *OpenStreamMS Analyst*, *MultiSeat Analyst*,
*Comparative Architect*, *Independent Reviewer*.

| Rule | Why |
|---|---|
| **The coordinator owns the roadmap and the final documents.** Analysts produce findings; they do not edit the shared docs. | Prevents divergent edits to the same file. |
| **One writer per file.** If two agents need to change the same file, the coordinator sequences them. | No conflict resolution at merge time. |
| **Findings must carry evidence.** A subagent's claim without `path:line` is treated as a hypothesis. | The Phase 0 audit found three analyst claims that did not survive re-checking (see `DECISIONS.md` appendix). |
| **The coordinator spot-verifies every claim that drives a decision**, and records corrections. | Analysts read too fast; the coordinator has the final say only *with* evidence. |
| **The reviewer must not be the implementer** and must not rewrite the work it reviews. | Independence is the whole value of review. |
| **Disagreements are resolved by repository evidence, not seniority.** | Recorded as an `R-n` resolution in `DECISIONS.md`. |
| **No agent approves its own change**, and no agent merges. | `AGENTS.md` §13. |
| **Parallel work must be file-disjoint.** If two tasks touch the same area, serialise them. | Shared-file edits from parallel agents are unreviewable. |

### Escalation path

`Implementer` → `Coordinator` → **human maintainer**. Escalate immediately for anything in `AGENTS.md` §12
(drivers, installer behaviour, auth, machine policy, SYSTEM execution, secret format, licensing).

---

## 5. Review protocol (independent reviewer)

The reviewer's job is to **try to break the change**, not to agree with it. Minimum review checklist:

1. **Scope:** does the diff contain only what the issue asked for? Any unrelated reformat, any deleted file?
2. **Invariants:** does it touch any row of `AGENTS.md` §5? Is the invariant still demonstrably true?
3. **Machine mutations:** does it add/alter anything in `PROJECT_STATE.md` §5 without a journal and revert?
4. **Security:** new trust-boundary input validated? new SYSTEM path? new secret on a command line or in a
   log? ACL/pipe/firewall widened?
5. **Licensing:** any code that came from MultiSeat/GPL sources, and is it attributed per `AGENTS.md` §8?
6. **Localisation:** new user-visible string in all 22 locales? (gate `node --test tests/i18n.test.cjs`)
7. **Persistence:** does persisted JSON still load old files?
8. **Evidence honesty:** does the PR distinguish what was *run* from what was *read*? Any claim of a test
   pass without output?
9. **Tests:** do they fail if the fix is reverted? (Ask for the reverted-run result when in doubt.)

Review outcome: **APPROVE** / **APPROVE WITH NITS** / **REQUEST CHANGES** / **BLOCK** (safety or invariant
violation — needs human). The reviewer records the outcome in the PR and, for anything that changes a
decision, in `DECISIONS.md`.

---

## 6. Windows/VM-dependent work

Anything in this list **cannot** be verified by a static read or by CI, and needs the disposable VM
(`DECISIONS.md` D-12):

- driver install/uninstall (RemoteIdd, OsmsPad), certificate import;
- `RDP-Tcp` provider swap and TermService restart;
- session creation via loopback RDP, seat start/present/capture;
- HidHide/ViGEm behaviour, audio routing, WinUSB input;
- installer upgrade/uninstall, `--purge-data`;
- anything that reads effective ACLs, firewall state or the Event Log.

For these, the PR must contain a **VM evidence block**: OS build, product build, exact steps, observed
output, and what was *not* exercised. Without it the change stays `UNRESOLVED` and cannot claim success.

---

## 7. Handling documentation drift

The repo has 14 known doc/code conflicts (`PROJECT_STATE.md` §9). Rules:

- **Code wins.** Never "fix" code to match a stale doc without an ADR.
- When your change touches a stale doc, correct that doc in the same PR (and note it).
- Never add a status claim ("done", "verified", "passing") to a doc unless it carries a date and a commit.
- `docs/agent/*` is the agent source of truth; `ROADMAP.md` (root) remains the *product* roadmap.

---

## 8. Definition of done (per change)

- [ ] Acceptance criteria met and demonstrable.
- [ ] Gates from `QUALITY_GATES.md` run, with real output pasted.
- [ ] Tests added/updated and shown to fail without the fix (when feasible).
- [ ] No invariant in `AGENTS.md` §5 weakened.
- [ ] Localisation complete (if user-visible text).
- [ ] Backward-compatible persistence.
- [ ] Independent review passed; no self-approval.
- [ ] `WORKLOG.md` updated.
- [ ] PR opened against `master`; **not merged by an agent**.
