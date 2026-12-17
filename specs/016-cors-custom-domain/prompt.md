# 016 CORS for the Custom Domain: Prompt

Run in Claude CLI from `C:\projects\dev\movie-tracker-api`, after the `015-readme-showcase` run has finished (its PR is open). Step 0 creates the branch `016-cors-custom-domain` from `main`.
Goal: the frontend now also runs at `https://movies.anoush.net`. The Container App ingress CORS (cross-origin resource sharing) policy only allows the Static Web Apps default host, so every API call from the custom domain is blocked by the browser. Add the new origin in Bicep and ship it through the normal pipeline.
This is a one-line infrastructure change, not a feature, so there is no Spec Kit run.

---

## Rules

- Follow `.specify/memory/constitution.md` and `CLAUDE.md` exactly. Git and `gh` run from Windows only.
- Commit messages and PR text: no Claude attribution (no `Co-Authored-By`, no `Claude-Session`, no "Generated with Claude Code", no mention of Claude).
- Do not touch `.gitignore`. Do not commit `movie-tracker notes.txt`.
- Edit only `infrastructure/container-app.bicep`. Commit this prompt file with it.
- No portal edits and no imperative `az` changes. The change reaches Azure only through `infra-deploy.yml`.
- Temp files only in `C:\projects\temp`. Delete them when done.
- Do not delete branches, workflow runs or anything else. Do not merge the PR.
- Keep the file's existing line endings.

## Scope

- In `infrastructure/container-app.bicep`, `corsPolicy.allowedOrigins`: add `'https://movies.anoush.net'`.
- Keep the existing origins (`https://green-mud-037bbdc1e.5.azurestaticapps.net`, `http://localhost:4200`) and every other CORS setting as they are.

## Out of scope

- Any other Bicep, code, workflow or docs change.
- Parameterizing the origins list, adding `www` or other hosts.

---

## Steps

0. **Branch**: `git fetch`, switch to `main`, pull. Confirm there are no tracked changes (the untracked `specs/016-cors-custom-domain/` folder is expected and comes along). Create and switch to `016-cors-custom-domain`. If any check fails, stop and report.
1. **Change**: add the origin.
2. **Validate locally**: `az bicep build --file infrastructure/main.bicep --outfile C:\projects\temp\main-016.json`. It must build with no new warnings. Delete the output file afterwards.
3. **Codex review (local)**: run `codex exec`. Write the review prompt to a file in `C:\projects\temp` and pass it from that file with stdin closed (never inline, backticks break bash).
   Guardrails: stay focused on the CORS origin, cut inflated or overkill work, keep it simple.
   Fix the findings and review again, up to 6 rounds, stopping early on approval. If Codex and you disagree on something you cannot resolve, stop and ask the owner instead of forcing approval.
4. **Commit and push**: stage only `infrastructure/container-app.bicep` and `specs/016-cors-custom-domain/prompt.md`. Commit message:
   `016: allow https://movies.anoush.net in Container App CORS`
   Push `016-cors-custom-domain` to `origin`.
5. **PR**: open a PR from `016-cors-custom-domain` to `main`. Body: why (custom domain `movies.anoush.net` on the Static Web App, browser CORS error on `/api/chat/start`), the one-line change, and that it deploys through `infra-deploy.yml` on merge.
6. **What-if**: wait for the `Validate Bicep` and `What-If` jobs on the PR. The what-if must show only the Container App CORS change. Any unexpected delete or replace is a hard stop.
7. **GitHub Codex review**: comment `@codex review` and wait. For every comment, fix it or reply with a short reason. Commit and push fixes, then request the review again. Repeat until Codex approves with no open comments, up to 6 rounds.
8. **Report** to the owner: PR link, Codex rounds (local and GitHub) with each finding and its fix or reply, the what-if summary, and the PR check status. Remind the owner that merging triggers the deploy, then to retest chat on `https://movies.anoush.net`.

## Hard stops (report to the owner, then stop)

- Step 0 fails.
- The what-if shows anything other than the CORS change.
- Codex has not approved after 6 rounds, locally or on GitHub.
- You disagree with a Codex comment and one more round does not settle it.
- A Codex comment asks for a change outside this scope.

## Done when

- `allowedOrigins` includes `https://movies.anoush.net`, with the existing origins unchanged.
- The PR is open, Codex-approved, what-if clean, checks passing, and not merged.
