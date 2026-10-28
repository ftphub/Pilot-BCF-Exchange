# Pilot BCF Exchange 1.3.0

A Windows C#/WPF plugin for file-based BIM Collaboration Format issue exchange in Pilot-BIM. Author: **kartashov_ma**.

**Tested host:** Pilot-BIM 26.19.0.65157 (RC3 was tested by the user). The final 1.3.0 packaging retains the tested functional implementation, with release labels and docs updated.

- BCF XML **2.1**: the primary tested format (import/export, IFC mapping, duplicate prevention, comment synchronization, text conflict resolution).
- BCF XML **3.0**: **experimental** file import/export; its full cross-application round trip with matched model elements is not yet verified. No HTTP-based BCF API 3.0 support.
- Import of issues without a verified IFC model mapping is prevented to protect Pilot-BIM 26.19's model viewer.
- Light/dark themes, searchable issue tables, explicit delete/diagnose/cleanup actions.

Build with Visual Studio, .NET Framework 4.7.2, `Release | x64`, and installed Pilot-BIM 26.19 SDK DLLs (resolved automatically via the project file). Run `build-release.cmd` on Windows to create a binary distribution ZIP in `dist/`. No proprietary ASCON SDK binaries or prebuilt plugin DLL are included in this source archive.

See the [Russian user guide](docs/USER_GUIDE_RU.md), [installation](docs/INSTALL_RU.md), and [release qualification](docs/QA_RELEASE_RU.md). This is an independent project, not an official ASCON product. Refer to [LICENSE](LICENSE).
