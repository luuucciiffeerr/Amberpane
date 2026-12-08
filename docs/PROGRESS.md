# Progress log

Newest first. One entry per phase/commit of substance: what was done, what was verified,
what is next.

## 2026-12-08 - M0: repository created

- Backup of the private tree: `backups/NectarWidget-src-2026-12-08_1425.zip` (70.4 MB,
  33 entries, includes the working `dist\NectarWidget.exe`) and
  `backups/NectarWidget-userdata-2026-12-08_1425.zip` (prefs + logs).
- Public tree created at `C:\github\Amberpane` from the private source, with
  `NectarWidget` -> `Amberpane` renamed (23 files); `dotnet build -c Release` succeeds,
  1 pre-existing analyzer warning (WFAC010, high-DPI in app.manifest).
- Private reference material (PROJECT.md, AGENTS.md, PUBLISH_MASTER.md, goal/) copied to
  the gitignored `private/` folder; VPN-era files (lan-route.ps1, VPN-EXCEPTIONS.md, old
  README) were not copied.
- Repo hygiene: .gitignore, .gitattributes, .editorconfig, LICENSE (MIT), this log,
  docs/DECISIONS.md.
- Next: Phase 1 scrub - move Location/tgju/Jalali/Claude personal values into settings with
  generic defaults; legacy data-folder migration; scrub-check script.
