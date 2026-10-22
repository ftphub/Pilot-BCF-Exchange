# Pilot BCF Exchange

A **Pilot-BIM Desktop extension** for importing, exporting, and comparing BIM issues in **BCF XML 2.1** files. Created by `kartashov_ma` using C#, WPF, .NET Framework 4.7.2, and the Pilot SDK.

**Current source snapshot:** `1.2.9.6-FIX3-UI` (**TEST**).

Key features: BCF 2.1 export/import, IFC GUID matching, duplicate Topic GUID detection, adding new comments without duplicates when metadata history is reliable, safe title/description updates, interactive three-way text-conflict resolution, and a light/dark UI theme.

**Known gaps:** automatic status/assignee synchronization, full multiple-viewpoint and visibility synchronization, and BCF 3.0 support. Pilot-BIM **26.11** was user-tested; **26.19 has not yet been verified**.

**Source only.** SDK vendor DLLs are not redistributed. Place `Ascon.Pilot.SDK.dll` and `Ascon.Pilot.Bim.SDK.dll` from the official SDK in `References/`, then build on Windows with `Release | x64` and .NET Framework 4.7.2. See [installation](docs/INSTALL_RU.md), [user guide (Russian)](docs/USER_GUIDE_RU.md) and [compatibility](docs/COMPATIBILITY_RU.md).

Before database changes, create backups and use a test environment. No open-source license has been selected; see [LICENSE](LICENSE).
