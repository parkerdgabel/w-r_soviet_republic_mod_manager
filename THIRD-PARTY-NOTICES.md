# Third-party notices

WRSR Mod Manager is licensed under the GNU General Public License, version 3 or later (see
`LICENSE`), with an additional permission that allows combining it with the Windows App SDK (see
`LICENSE-EXCEPTION.md`).

The release builds are self-contained: they include the components below, each under its own
licence. The full licence texts are in the linked repositories and inside each NuGet package.

| Component | Used by | Licence | Source |
|---|---|---|---|
| .NET runtime and libraries | desktop app, `wrmm` | MIT | <https://github.com/dotnet/runtime> |
| FSharp.Core | desktop app, `wrmm` | MIT | <https://github.com/dotnet/fsharp> |
| System.Security.Cryptography.ProtectedData | desktop app, `wrmm` | MIT | <https://github.com/dotnet/runtime> |
| System.CommandLine | `wrmm` | MIT | <https://github.com/dotnet/command-line-api> |
| Spectre.Console | `wrmm` | MIT | <https://github.com/spectreconsole/spectre.console> |
| CommunityToolkit.Mvvm | desktop app | MIT | <https://github.com/CommunityToolkit/dotnet> |
| Windows App SDK (WinUI 3) and the packages it brings in | desktop app | Microsoft Software License Terms for the Windows App SDK; its dependencies under the terms in their packages | <https://github.com/microsoft/WindowsAppSDK> |

Exact versions are pinned in `Directory.Packages.props`.

Not included in any download:

- **SteamCMD** is Valve's software. The manager downloads it from Valve's servers on your
  computer when you first install a Workshop mod; your use of it is subject to the Steam
  Subscriber Agreement.
- **Workers & Resources: Soviet Republic** and the mods on the Steam Workshop belong to their
  respective owners.
