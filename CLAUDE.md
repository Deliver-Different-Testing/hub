# CLAUDE.md

## DFRNT architecture guardrails: regressions need Steve's sign-off
Some legacy couplings have been deliberately retired. If a fix would bring one back,
STOP. Don't implement it. Tell the developer it is a regression, name the rule below,
and propose fixing the code that reads the legacy data instead.

Rules:
- Staff = tucClient.ClientTypeId 4 (Tenant) or 5 (DF Admin). DF Admin = 5 only.
  Never decide staff/admin from tucClientContact.StaffID, tucStaff, tblUser.UserGroupID,
  ucclInternal or ClientType 1.
- Permissions come from Access Control roles and role actions only.
- A staff person's tucStaff row is owned by Settings (IStaffRecordService) and linked to
  the contact by the M1 staff-contact link. Don't create, link or edit tucStaff rows
  anywhere else, and never create tblUser rows.
- tucClientContact.StaffID on a customer contact means account manager, not the caller.
- AdminManager / ClientManager are retiring. Settings is where things get set up.

Warning signs: "create a placeholder/shadow row so the FK passes", "default the legacy
column", "add the old record back so screen X works", "populate StaffID", "give them a
tblUser", "set Internal = 1", "treat UserGroupID 1 as admin".
If the quick fix touches legacy data to satisfy old code, it's the wrong layer.

Exception: a time-boxed data patch on one tenant, done by a developer with Steve's OK,
with a ticket for the real fix. Name the regression in the commit message and never
bundle it with unrelated work. (The 30 Nov 2026 M0a StaffID backfill on Cheetah/Crisis
was a sanctioned one-off under this exception.)

Source: staff identity spec (Steve, 30 Nov 2026), Appendix A / milestone M0c.

## Pre-push test gate

`.githooks/pre-push` runs every backend and frontend test suite and blocks the push on failure. Enable once per clone: `git config core.hooksPath .githooks` (bypass in an emergency: `git push --no-verify`).
