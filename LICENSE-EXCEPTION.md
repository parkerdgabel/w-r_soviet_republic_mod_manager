# Additional permission for the Windows App SDK

WRSR Mod Manager is free software under the GNU General Public License, version 3 or (at your
option) any later version. The licence text is in `LICENSE`.

The desktop app is built on Microsoft's Windows App SDK (WinUI 3), and the Windows downloads
include that runtime so the app works without a separate installation. Microsoft distributes those
libraries under its own licence terms, which are not compatible with the GPL. So that the app can
be built, shared and modified together with them, the copyright holders of WRSR Mod Manager add
the following permission to the licence, as section 7 of the GPL allows.

## Additional permission under GNU GPL version 3 section 7

If you modify this Program, or any covered work, by linking or combining it with the Microsoft
Windows App SDK, or with the libraries that are distributed with it or that it requires (including
the Microsoft WebView2 SDK and the Windows SDK projection assemblies for .NET), or with modified
versions of those libraries, containing parts covered by the Microsoft licence terms under which
those libraries are distributed, the licensors of this Program grant you additional permission to
convey the resulting work.

## What this does and does not change

- It applies only to combining the program with the Microsoft libraries named above. Everything
  else in the GPL applies unchanged, including to the manager's own source code.
- Those Microsoft libraries stay under Microsoft's terms; this permission does not relicense them.
  `THIRD-PARTY-NOTICES.md` lists every component in the downloads and its licence.
- As section 7 says, if you convey a modified version you may remove this permission from it.
- The command-line tool `wrmm` does not contain the Windows App SDK, so the permission is not
  needed for it.
