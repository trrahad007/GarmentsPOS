# GarmentsPOS — Development Progress

Deadline: 2027-01-04 · Timezone: Asia/Dhaka

| Phase | Status | Notes |
|---|---|---|
| 1. Planning | Done | Approved 2026-12-11, all open-question defaults accepted; PR #1 merged |
| 2. Foundation | Done | FND-01 … FND-08 merged into `develop` (PRs #2–#8), plus developer-experience fixes (PR #10) |
| 3. UI foundation | Mostly done | Tokens, Inter, sign-in layout, application shell, toasts, role dashboards (PRs #6, #9); list components, forms and confirm dialog (PR #11). Remaining: POS layout (with POS-03) |
| 4. Core modules | In progress | CAT-01 catalog setup merged (PR #11). CAT-02/03 products and variants merged (PR #12). INV-01 stock ledger merged (PR #13). INV-02 opening stock and CAT-05 demo catalog merged (PR #14). INV-03 stock views merged (PR #15). PPL-01 supplier management merged (PR #16). PUR-01 purchase orders merged (PR #17). PUR-02 approval/rejection/cancel/short-close merged (PR #18). SYS-02 notifications merged (PR #19). SUP-01 supplier portal (dashboard, own orders) merged (PR #20). SUP-02 supplier confirm/decline merged (PR #21). PUR-04 goods receiving (inspection, stock in, rejections, average cost) merged (PR #22). POS-02 pricing calculator merged (PR #23). POS-01 payment methods, cash registers and register sessions merged (PR #24). PPL-02 customers merged (PR #25). FIN-01 payments merged (PR #26). POS-04 checkout and POS-03 POS screen merged (PR #27). POS-05 invoice history and printable invoices merged (PR #28). POS-06 sale cancellation merged (PR #29). FIN-02 customer dues merged (PR #30). RET-01 sales returns merged (PR #31). FIN-03 supplier payables merged (PR #32). INV-04 rejections register merged (PR #33). RET-02 purchase returns merged (PR #34). FIN-04 expenses merged (PR #35). POS-07 concurrent checkout tests merged (PR #36). INV-05 stock adjustments merged (PR #37). INV-06 stock transfers merged (PR #38). RPT-02 profit and loss merged (PR #39). DSH-01/02 manager dashboard merged (PR #40). RPT-01 sales report merged (PR #41). DSH-04/05 dashboards merged (PR #42). POS-08 held sales merged (PR #43). RET-03 exchanges merged (PR #44). SUP-03 supplier account merged (PR #45). PUR-05 date filters and A4 print merged (PR #46). SUP-04 supplier portal date filter and A4 prints merged (PR #47). SYS-01 audit log viewer merged (PR #48). PPL-03 employee records merged (PR #49); former staff can no longer sign in. PPL-04 user management merged (PR #50). SYS-03 settings page and ledger health check merged (PR #51). SYS-03b payment methods and registers merged (PR #52). DSH-03 admin dashboard merged (PR #53). RPT-03 purchasing report in review (PR #54). Next: RPT-04 inventory reports |
| 5. Testing & optimization | Not started | |
| 6. Documentation & delivery | Not started | |

## Current blockers
- Merging is done by the owner: an automated safety check blocked the agent from merging PR #3 itself, so feature branches are stacked (#4 on #3) until merged.
- The cloud workspace cannot pull Docker images (`mcr.microsoft.com`, `registry-1.docker.io` not allowed), so SQL Server integration tests are skipped there and run on GitHub CI and on the owner's Mac.
