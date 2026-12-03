# Dependencies and distribution materials

The player bundle includes the Windows x64 loader from the official BepInEx release. The build and packaging scripts verify its original ZIP and the exact files copied from it. The mod assemblies use the host's Unity, I2, TextMeshPro and Newtonsoft.Json assemblies. Supply those references from a licensed local game installation. The player bundle contains no game assemblies or Windows fonts.

## Offline build inputs

Prepare a read-only dependency directory with this layout. The SDK and engineering shell are tools on the build machine. Installation on a player's machine uses Windows PowerShell 5.1.

```text
BepInEx_win_x64_5.4.23.6.zip
NuGetCache/netstandard.library/2.0.3/netstandard.library.2.0.3.nupkg
NuGetCache/microsoft.netcore.platforms/1.1.0/microsoft.netcore.platforms.1.1.0.nupkg
third-party/
```

Use .NET SDK 11.0.100, PowerShell 7.7.0 and PSScriptAnalyzer 1.25.0 for engineering validation. The local NuGet feed only contains the pinned reference packages. The immutable loader archive SHA-256 is `6c57a714a892efb4e9e1fef63d608a3391f30ec984031c465404e4ee381a0755`. This pin identifies the distributed dependency. Installed loaders have a separate capability and ownership check. [Official BepInEx release](https://github.com/BepInEx/BepInEx/releases/tag/v5.4.23.6)

Download the two original NuGet packages from their version pages, preserving the directory names above. Their expected digests are recorded in `scripts/Common.ps1`. Obtain the compiler from the official .NET SDK archive. [NETStandard.Library 2.0.3](https://www.nuget.org/packages/NETStandard.Library/2.0.3), [Microsoft.NETCore.Platforms 1.1.0](https://www.nuget.org/packages/Microsoft.NETCore.Platforms/1.1.0), [.NET downloads](https://dotnet.microsoft.com/download/dotnet), [PowerShell releases](https://github.com/PowerShell/PowerShell/releases), [PSScriptAnalyzer releases](https://github.com/PowerShell/PSScriptAnalyzer/releases).

## Notices and corresponding source

The following table identifies the inputs for the `third-party` directory. The distribution includes each complete notice. The repository records the expected UTF-8/LF notice hashes, source URLs and corresponding source archive digest in the repository file `data/player/third-party.json`.

| Distributed component | Files to supply | Upstream license |
| --- | --- | --- |
| BepInEx and Preloader 5.4.23.6 | `BepInEx.LICENSE.txt` | [MIT, Bepis](https://github.com/BepInEx/BepInEx/blob/v5.4.23.6/LICENSE) |
| BepInEx.Harmony, HarmonyXInterop, 0Harmony20 | `BepInEx.Harmony.LICENSE.txt` | [MIT, corresponding submodule](https://github.com/BepInEx/BepInEx.Harmony/blob/d4cdcb4cdeac14a0b77012165f5f5a9f5032a9fa/LICENSE) |
| HarmonyX 2.9.0 and Harmony notices | `HarmonyX.LICENSE.txt`, `Harmony.LICENSE.txt` | [HarmonyX MIT](https://github.com/BepInEx/HarmonyX/blob/v2.9.0/LICENSE), [Harmony MIT](https://github.com/BepInEx/HarmonyX/blob/v2.9.0/LICENSE.Harmony) |
| MonoMod.RuntimeDetour and MonoMod.Utils 22.1.29.1 | `MonoMod.LICENSE.txt` | [MIT](https://github.com/MonoMod/MonoMod/blob/v22.01.29.01/LICENSE) |
| Mono.Cecil, Mdb, Pdb and Rocks 0.10.4 | `Mono.Cecil.LICENSE.txt` | [MIT](https://github.com/jbevain/cecil/blob/0.10.4/LICENSE.txt) |
| Doorstop 4.6.0 | `UnityDoorstop.LICENSE.txt`, `UnityDoorstop-4.6.0-source.zip` | [LGPL 2.1](https://github.com/NeighTools/UnityDoorstop/blob/v4.6.0/LICENSE), [corresponding source](https://github.com/NeighTools/UnityDoorstop/tree/1c3ece1f1e6c20f4aa74d5402baabf8a0098d282) |

Use the raw license text at the listed revisions, normalize line endings to LF, retain one final newline and encode as UTF-8 without a BOM. Download Doorstop's ZIP for the listed commit and save it under the name in the table. [Doorstop source ZIP](https://github.com/NeighTools/UnityDoorstop/archive/1c3ece1f1e6c20f4aa74d5402baabf8a0098d282.zip)

The complete machine-readable source archive has SHA-256 `50ba7c659284f3aea765ac98b6283c6cd8b242a1886ba53f84a109fe108aa052`. Distribute it alongside the library and preserve its build files and notices. In the player ZIP the original notices and source archive are alongside this document. The installer performs no license or source downloads.

## Symbols

The three managed module assemblies are built with matching portable PDBs. Source document names beginning with `/_/HF1TW/` are relative to the matching source checkout. The build inventory identifies each DLL and PDB. Exception messages, paths supplied by the running system and raw native output remain available in local diagnostics. Stack and line resolution inside the Unity player depends on the host and requires in-game observation.

## Rights and release

The project's original software is licensed under the [PolyForm Noncommercial License 1.0.0](https://polyformproject.org/licenses/noncommercial/1.0.0). Permission covers this project's free, noncommercial sharing on GitHub of the improved Traditional Chinese translation mod for House Flipper and its DLC. Players must obtain the game and applicable DLC separately. The permission does not extend to commercial distribution, game source code, original game assets, game assemblies, fonts or screenshots. The game and its trademarks remain the property of their respective holders. Each bundled third-party component retains its own license and accompanying notices. This is an unofficial project.
