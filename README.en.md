# 🏠 House Flipper 1 · Taiwan Traditional Chinese Mod

[📥 Download](https://github.com/SunnyLeu/HouseFlipper-TaiwanChinese/releases) · [🎮 Installation](#install) · [🌐 繁體中文](README.md)

This is a Traditional Chinese localization mod for the original House Flipper. It revises the game's existing Traditional Chinese translations to better reflect the vocabulary and reading habits of players in Taiwan.

The mod includes 15,659 revised translation entries covering content from the base game and its DLC, along with customizable in-game fonts. It is free to download and is intended for the Steam edition of the game.

## ✨ Features

- 🇹🇼 **Traditional Chinese localization for Taiwan**: Revised jobs, dialogue, furniture names, item descriptions and interface text, with attention to wording and consistency.
- 🎨 **Custom fonts**: Choose a compatible font already installed on your computer.
- 🎮 **Traditional Chinese Workshop**: Control translation and custom fonts independently from the in-game settings.
- 🌐 **Language switching**: Translation and custom fonts are suspended when switching to another language. Your saved choices return when you switch back to Traditional Chinese.
- 🧰 **Installation and maintenance tools**: Install, update, repair, uninstall or export diagnostics without manually replacing the original game assets.

## 📝 Translation comparison

A few examples of revised item names, character profiles, job emails and skill descriptions.

| Item | Original Traditional Chinese | Revised translation |
| --- | --- | --- |
| Job title | 放馬過來！ | 快馬加鞭！ |
| Character name | 索菲亞 | Sofiá |
| Decoration name | 靈□犬雕刻 | 靈緹犬雕塑 |
| Buyer names | 家庭 強森、張 崔、將 連 | 家庭 Jonson、Chang Choi、Dolan Trusk |
| Buyer profile | 將近35，已婚。家有三個小孩和祖母。 | 一對約 35 歲的夫妻，家有 3 個孩子和一位祖母。 |
| In-game address (excerpt) | 32050台澎縣龜山區 | 333 桃園市龜山區 |
| Job email subject | 請移除灌木叢 | 請清除枯掉的灌木 |
| Job email (excerpt) | 請把它們清除，然後用新鮮的綠草填滿。 | 請把枯掉的植物清走，原地鋪上新草皮。 |
| Skill unlock prompt | 新技能點數解鎖 | 解鎖下一項技能還需要 |
| Planting perk | 80%快速種植 | 種植速度提高 80% |
| Digging perk | 75%快速用鏟子挖掘 | 使用鏟子挖掘的速度提高 75% |
| Minimap perk | 在小地圖上可見的高草 | 小地圖會顯示高草 |

The square in the original greyhound item name represents a missing glyph as shown in the game, rather than a literal character in the source translation.

## 🖼️ In-game comparisons

### 🐎 Job title and description

Revised job title, character name and story description.

| Original game | With the mod |
| --- | --- |
| ![Original game - 🐎 Job title and description](docs/images/horse-job-before.png) | ![With the mod - 🐎 Job title and description](docs/images/horse-job-after.png) |

### 🐕 Item names and missing glyphs

The greyhound sculpture name is revised, and the custom font displays the previously missing character.

| Original game | With the mod |
| --- | --- |
| ![Original game - 🐕 Item names and missing glyphs](docs/images/greyhound-before.png) | ![With the mod - 🐕 Item names and missing glyphs](docs/images/greyhound-after.png) |

### ⌨️ Zhuyin input

The search field displays Zhuyin composition symbols instead of missing-glyph boxes.

| Original game | With the mod |
| --- | --- |
| ![Original game - ⌨️ Zhuyin input](docs/images/zhuyin-before.png) | ![With the mod - ⌨️ Zhuyin input](docs/images/zhuyin-after.png) |

### 👥 Buyer profiles

Original name spellings, clearer character descriptions and localized fictional addresses.

| Original game | With the mod |
| --- | --- |
| ![Original game - 👥 Buyer profiles](docs/images/buyers-before.png) | ![With the mod - 👥 Buyer profiles](docs/images/buyers-after.png) |

### ✉️ Job emails

More natural wording and clearer instructions for removing dead plants and laying new turf.

| Original game | With the mod |
| --- | --- |
| ![Original game - ✉️ Job emails](docs/images/garden-mail-before.png) | ![With the mod - ✉️ Job emails](docs/images/garden-mail-after.png) |

### 🌱 Gardener skills

Clearer descriptions of unlock requirements, speed bonuses and minimap indicators.

| Original game | With the mod |
| --- | --- |
| ![Original game - 🌱 Gardener skills](docs/images/gardener-before.png) | ![With the mod - 🌱 Gardener skills](docs/images/gardener-after.png) |

## 🔤 Supported fonts

| In-game option | Font family |
| --- | --- |
| 微軟正黑體 (default) | Microsoft JhengHei UI |
| 思源黑體 | Source Han Sans TC |
| Noto Sans CJK TC | Noto Sans CJK TC |
| 源樣黑體 TW | GenYoGothic2 TW |
| 源泉圓體 TW | GenSenRounded2 TW |
| jf open 粉圓 | jf-openhuninn-2.1 |
| 芫荽 | Iansui |

Available options depend on the compatible fonts installed on your computer. The mod does not bundle or install fonts. You can also keep the game's original fonts and use only the revised translations.

<a name="install"></a>

## 📥 Download and install

**Requirements:** 64-bit Windows 10 or 11 and the Steam edition of House Flipper.

1. Download the player ZIP (its filename starts with `HF1TW-Player-`) from [Releases](https://github.com/SunnyLeu/HouseFlipper-TaiwanChinese/releases).
2. Exit the game and let Steam finish any game updates.
3. Extract the entire ZIP, double-click `install.bat` and follow the installation prompts.
4. Launch the game from Steam and select Traditional Chinese as the game language.

The player ZIP includes the required BepInEx loader and maintenance tools. No separate development tools are needed.

## 🎮 Traditional Chinese Workshop

Open Settings → 繁中工坊 (Traditional Chinese Workshop) to choose your preferred features:

![Traditional Chinese Workshop in the game settings](docs/images/workshop.png)

- **啟用改善後的繁體中文翻譯** (Enable revised Traditional Chinese translations): Apply the translations included in the mod.
- **啟用自訂字型** (Enable custom fonts): Turn on custom fonts and choose an available family.

Both features are off by default. Microsoft JhengHei UI is initially selected for custom fonts. Your choices are saved and applied the next time you play.

## 🔄 Updates and removal

To update, reinstall or repair the mod, exit the game, extract the desired player ZIP and run its `install.bat`. Follow the confirmation prompts. To downgrade, use the player ZIP for the earlier version.

To temporarily return to the game's original translations or fonts, turn off the relevant switch in the workshop.

To uninstall, exit the game and run `uninstall.bat`. Removal also deletes the shared BepInEx, Doorstop and other loader files on the fixed removal list. If you use other mods that depend on these files, you may need to reinstall the loader afterwards. The other mods themselves and your saved preferences are retained.

If you have already deleted the download, the maintenance tools for your installation are still available under `%LOCALAPPDATA%\HF1TW\Player\instances`.

## ❓ Common questions

### Why does some text still use the game's original translation?

The mod replaces text when its original wording and context match. Text added or changed by a game update may retain the game's original translation.

### Why are some fonts unavailable, or why does some text look unchanged?

Check that the font is installed and use 「重新整理字型清單」 (Refresh font list) in the workshop. Some older text components may not recognize Iansui. When a glyph is missing or a compatibility issue occurs, the affected text may use a fallback or the original font. Translation remains independent.

### Where is the Traditional Chinese Workshop?

Check that the game language is Traditional Chinese and that the mod is installed in the game directory you are using. If the problem continues, exit the game and run `diagnostics.bat` to export diagnostic records.

## 🐛 Report a problem or suggest a translation

Suggestions and bug reports are welcome through [GitHub Issues](https://github.com/SunnyLeu/HouseFlipper-TaiwanChinese/issues). For awkward translations, inconsistent terminology or display issues, a screenshot and the name of the relevant job, item or screen are helpful.

For functional issues, include the mod version, selected language and font, and steps to reproduce the problem or the error message. If the game crashes, run `diagnostics.bat` before restarting it to preserve available records.

Diagnostic exports stay on your computer and may contain local paths, raw logs and crash dumps. Review relevant excerpts before sharing, and avoid attaching complete diagnostic ZIPs, crash dumps or saves to public issues.

## ❤️ About the project

Sunny Leu maintains this mod and provides it free for noncommercial use. Thanks to the House Flipper development team and the developers of BepInEx, HarmonyX, MonoMod, Mono.Cecil and Doorstop.

## 🛠️ Developer guide

The mod uses BepInEx 5 x64, its bundled HarmonyX and an external `zh-TW.json`. Use .NET SDK `11.0.100`, PowerShell `7.7.0` and PSScriptAnalyzer `1.25.0`. Supply the game and Unity assembly references from a licensed local Steam installation. Prepare the official BepInEx `5.4.23.6` x64 ZIP, the pinned offline NuGet packages, third-party notices and matching Doorstop source. [Dependency layout, upstream downloads and hashes](docs/third-party-sources.md)

In the engineering shell, set `$GameRoot` to the game installation, `$DependencyRoot` to the offline dependencies and `$ArtifactRoot` to a new external directory. Keep all three separate from one another and from the checkout. Run these commands from the source root.

```powershell
.\Build.ps1 -GameRoot $GameRoot -DependencyRoot $DependencyRoot -ArtifactRoot $ArtifactRoot
.\Test.ps1 -SkipBuild -GameRoot $GameRoot -DependencyRoot $DependencyRoot -ArtifactRoot $ArtifactRoot
.\Package.ps1 -ArtifactRoot $ArtifactRoot
```

The external workspace produces three DLLs with matching portable PDBs. Packaging consumes those tested files, reopens the player ZIP and runs the Windows player transactions and engineering-entry tests. The packaging output contains `verified.json`. [Player maintenance](docs/player-installation.md) · [Compatibility and restoration](docs/compatibility-safety.md) · [Translation contract](docs/translation-contract.md) · [Windows acceptance](docs/windows-acceptance.md)

For IDE setup, select a separate `$IdeRoot`. Host-independent CI checks use the pinned analyzer module manifest (`$AnalyzerManifest`) and a new external `$CiRoot`.

```powershell
.\scripts\Prepare-Ide.ps1 -GameRoot $GameRoot -DependencyRoot $DependencyRoot -IdeRoot $IdeRoot
.\scripts\Test-ContinuousIntegration.ps1 -AnalyzerManifest $AnalyzerManifest -ArtifactRoot $CiRoot
```

The weekly dependency check compares pinned versions with upstream releases. The maintainer reviews updates. [CI workflow](.github/workflows/check.yml) · [Dependency check](scripts/Check-Dependencies.ps1)

## 📜 License and rights

This project has permission to share the improved Traditional Chinese translation mod for House Flipper and its DLC on GitHub, free of charge and for noncommercial use. Players must own the game and the DLC they wish to use. This is an unofficial project. The game name, trademarks, source code, assets and fonts belong to their respective rights holders. Original game files and font files are excluded from the player ZIP.

Original project software is licensed under PolyForm Noncommercial 1.0.0. Derivative translations are shared under the permission described above. The included loader and third-party components retain their own licenses. [Software license](LICENSE) · [Third-party notices and corresponding source](docs/third-party-sources.md)
