# Syncro ERP — notes for Claude

## Keep the assistant's knowledge up to date (standing rule)
Whenever you add or change a feature in the web app or the mobile app (a page, button, field, rule, permission, status,
report or workflow), update the in-app assistant's guide in the same change:
- `src/RealState.Web/Assistant/Knowledge/*.md` — one file per module, one `##` topic per question, written in Arabic with
  the exact on-screen names. See `Knowledge/README.md` for the format.
- `14-pages-index.md` lists every page of `Navigation/NavigationCatalog.cs` with its permission: add / rename pages there.
- Mobile-app features go in `10-mobile.md`; permissions in `11-permissions.md`; journal entries in `Assistant/LedgerGuide.cs`.
- `Knowledge/Accounting/` is the accounting textbook reference (not app features): don't edit it for app changes.
The assistant answers only from these files (web search is off), so a feature missing here is a feature it can't explain.
