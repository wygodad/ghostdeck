# Bundled component licenses

`GhostDeck.exe` is published as a **framework-dependent single file**. It requires the .NET 10
Desktop Runtime to be installed (versions 1.35.0 to 1.48.x: .NET 8), and it does not carry that
runtime inside itself. What the
executable does bundle is:

| Bundled | Owner | License |
|---|---|---|
| GhostDeck's own code | this project | see `LICENSE` at the repository root |
| `System.Management` | Microsoft (.NET) | MIT |
| the native application host (`apphost`) | Microsoft (.NET) | MIT |

No `coreclr.dll`, no .NET runtime and no Windows Forms libraries are included in the
executable; those are supplied by the runtime the user installs from Microsoft.

## Why the apphost is MIT

Microsoft lists the .NET binaries that fall under the .NET Library License rather than MIT:
`coreclr.dll` and .NET runtimes included in **single-file** binaries, `Microsoft.DiaSymReader.Native`,
and three WPF-specific libraries. The document then states that all other binaries and files are
MIT. The application host is not on that list, and GhostDeck is a Windows Forms application, so
none of the WPF entries apply either.

Microsoft's own breakdown is reproduced in `dotnet-license-information-windows.md`.

## Files here

| File | What it is |
|---|---|
| `dotnet-MIT-LICENSE.txt` | The .NET MIT license, covering `System.Management` and the apphost |
| `dotnet-ThirdPartyNotices.txt` | The upstream .NET third-party notice file, retained alongside the bundled apphost as a conservative compliance measure. It covers .NET as a whole and may list components that are not present in GhostDeck |
| `dotnet-license-information-windows.md` | Microsoft's breakdown of which .NET binaries fall under which license |

The two Microsoft files above were copied from a .NET 10 installation (SDK 10.0.405 / runtime
10.0.16; `ThirdPartyNotices.txt` from the installation's root) and from the `dotnet/core`
repository (`license-information-windows.md`, unchanged since the .NET 8 copy). The MIT text is the
standard .NET Foundation MIT license, the license `System.Management` 10.0.16 declares. Re-copy them
when the pinned SDK is raised.

`System.Management` 10.0.16 declares a dependency on `System.CodeDom` 10.0.16. The Windows Desktop
Runtime that GhostDeck runs on already contains `System.CodeDom.dll`, so the build ships no copy of
its own: `GhostDeck.deps.json` lists GhostDeck and `System.Management` and nothing else, and no
`System.CodeDom.dll` is deployed. (With `System.Management` 8.0.0, used up to 1.48.x, the same:
no `System.CodeDom.dll` was deployed.)

GhostDeck's own license is in `LICENSE` at the repository root; the provenance of its hardware
data is recorded in `THIRD-PARTY-NOTICES.md`.
