# Visland changelog

This changelog tracks changes in [the davidruhmann fork](https://github.com/davidruhmann/ffxiv_visland) since [awgil's original version at 49b1b3e](https://github.com/awgil/ffxiv_visland/commit/49b1b3e1c07ba250fd9678a7c20e9732496b6bc1).

## Unreleased

### 1.4.0.0 — Initial fork integration (2026-12-28)

#### Added

- Preview next week's Felicitous Favours using an imported schedule or the workshop archive. The planner requires four unlocked workshops and shows projected totals and shortfalls before you apply a plan.
- Check next week's agenda before submitting crafts. Matching entries stay in place. Conflicting entries or rest days stop the operation before it writes changes.
- Import compact workshop schedules such as `D2: Potion, Pie`. The parser recognizes item aliases and matches English names regardless of capitalization.
- View rare animal spawn forecasts and automate navigation and capture.
- Choose English or Simplified Chinese for the interface, or follow the system language.

#### Changed

- Improved gathering route creation and grouping, ground and underwater navigation, and movement selection based on navmesh path length.
- Integrated clib for movement, mounted travel and dismounting.
- Workshop schedules now use recipes unlocked at the current island rank.
- Both Dalamud's main and configuration buttons open the gathering window.

#### Fixed

- Corrected route wait handling and rare animal capture setup.
- Corrected the default cycle for clipboard imports when the current week ends.

#### Maintenance

- Moved local, CI, and release builds to the .NET 11 SDK. Updated `croizat.clib` to 1.0.126 and `DotNet.ReproducibleBuilds` to 2.0.5. (`99782d1`)

- Removed the ECommons submodule and runtime dependency. Workshop actions now wait for favour data in the workshop update loop, with a 20-second timeout and cancellation when the agenda closes.
- Updated plugin tags, repository metadata and download links for this fork. Local log files are ignored.
- Added Release builds and package verification for Dalamud API 15. Tag creation runs manually from `master`. Pushing a version tag also triggers the release workflow.

#### Integration history

| Source | Changes included |
| --- | --- |
| [Local changes](https://github.com/davidruhmann/ffxiv_visland/commit/68d48ded50ac074e0de89bbbb6a50d3875e0ba1c) | UI handlers, tags and log exclusions |
| [lizvik 1.3.4.0](https://github.com/lizvik/ffxiv_visland/commit/930c7135a7da7acb16de545b46b8487e12679e5f) | All 18 commits merged in [ef289b2](https://github.com/davidruhmann/ffxiv_visland/commit/ef289b2fd3c498b5653da82d474ad7569a3051fa) |
| [endfish](https://github.com/endfish/ffxiv_visland_cn/commit/0360c5851c8ac7eedc5e4d4ebfa67182c29df14e) | [Favour planner and agenda checks](https://github.com/davidruhmann/ffxiv_visland/commit/836b8c793319554b34bc76981fd6bcb820662e6d) and [clipboard import changes](https://github.com/davidruhmann/ffxiv_visland/commit/cfa5983731d3418a87999fdea220cf0295f03ea5) adapted for the international client |
| [Fork release tooling](https://github.com/davidruhmann/ffxiv_visland/commit/acdf571906cd55c9e5fbc4705e533d7e2a9913b1) | Manual tagging safeguards and Windows PowerShell package checks |
