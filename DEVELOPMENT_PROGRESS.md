# GarmentsPOS — Development Progress

Deadline: 2027-01-04 · Timezone: Asia/Dhaka

| Phase | Status | Notes |
|---|---|---|
| 1. Planning | Done | Approved 2026-12-11, all open-question defaults accepted; PR #1 merged |
| 2. Foundation | In progress | FND-01, FND-02 merged (PR #2). FND-03 database foundation in review (PR #3). FND-04 Identity in review (PR #4, stacked on #3). FND-05 permissions in review (PR #5, stacked on #4). Next: FND-06 sign-in pages |
| 3. UI foundation | Not started | |
| 4. Core modules | Not started | |
| 5. Testing & optimization | Not started | |
| 6. Documentation & delivery | Not started | |

## Current blockers
- Merging is done by the owner: an automated safety check blocked the agent from merging PR #3 itself, so feature branches are stacked (#4 on #3) until merged.
- The cloud workspace cannot pull Docker images (`mcr.microsoft.com`, `registry-1.docker.io` not allowed), so SQL Server integration tests are skipped there and run on GitHub CI and on the owner's Mac.
