# Home Shelves

A console-style Home page for [Playnite](https://playnite.link) desktop mode. It adds a **Home** entry to the sidebar that shows the library as shelves of covers, with a large banner for the selected game, tabs for top-level tags, and a quick search window that opens when you type in the Windows Start menu.

Requires Playnite 10 on Windows 10 or 11.

## Layout

- **Tabs** along the top: **All**, then one tab per tag. Switch with Ctrl+Tab / Ctrl+Shift+Tab, Ctrl+1 to Ctrl+9, or the mouse's back and forward buttons.
- **All** shows Recently played, a section per tag, Untagged, Rarely used and Hidden. A tag's tab shows a section per category within that tag.
- **Rows or Grid**, switched with the icons next to the search box. Rows scroll sideways; Grid shows every item.
- **Sorting** per section: click the sort label next to a section's title (name, recently played, playtime, recently added or install size). Favorites always come first.
- **Rarely used** collects items not played for a set number of days, so installed-but-unused things don't crowd the shelves.
- **Hide from Home** (right-click a cover) moves an item to the Hidden section without hiding it in Playnite.

## The banner

Selecting a game shows a banner with its art, a Play button, a favorite star, and its details: last played, playtime, install size, genres, developer, release date, library, completion status, scores, features, description and links. Steam games also get an **Open in Steam** button, which opens the game's page in the Steam library. Steam and Epic store links open in the Steam and Epic apps when those are installed. Playnite's own details view for a game is in the tile's right-click menu.

For Steam games the banner uses the hero image and logo from the Steam client's local library cache, so the art matches Steam's own library. Other games use Playnite's background image, or a blurred cover. Once the banner scrolls out of view, a compact bar with the Play button stays at the top.

The Play button shows **Launching…** and **Running** while a game starts and runs; pressing it while the game runs switches to the game's window, restoring it if it's minimized. If it has no window open, like Steam in the tray, it's launched again, which makes most such programs show their window. Games and apps that were already running when Playnite started, or were started outside Playnite, show as running too: an entry counts as running when its program file is running, or, for games imported by a library, any program from the game's install folder.

## Controls

| Action | Input |
|---|---|
| Select | Click, or the arrow keys |
| Play | Double-click, Enter, or the Play button |
| Search | Start typing anywhere on Home |
| Close the search | Esc |
| Menu for an item | Right-click |

## Searching on Home

Home's search box is the same box as the Start menu search (below): typing expands it into the results, with games, Windows apps and the Windows search row, and the same keys. Ctrl+Enter on a game closes the list and selects the game on the page. **Typing on Home shows** can switch this to filtering the shelves themselves, or to both at once.

## Start menu typing

With **Typing in the Start menu searches Playnite** turned on, pressing Win and typing a letter or number closes the Start menu and opens a Playnite search window instead, on the monitor where the Start menu opened.

Besides the Playnite library, the search finds the apps in Windows' own app list (the Start menu's "All apps": File Explorer, browsers, Store apps and so on), with their own icons. Apps are matched by name and by program file name, so "cmd" finds Command Prompt. An app that's also in Playnite appears once, as the Playnite entry; on equally good matches Playnite entries come first, and apps opened often rise. **Include Windows apps in the search** turns this off.

The last row hands the typed text to Windows search, for files, settings and web results. Typing then stays in Windows search until the Start menu closes or you press the Windows key again, which brings back Playnite's search.

| Action | Input |
|---|---|
| Move through results | Up / Down |
| Play or open | Enter or double-click |
| Show a game in Home | Ctrl+Enter |
| Open an app's file location | Ctrl+Enter |
| Run an app as administrator | Ctrl+Shift+Enter |
| Search Windows instead | Shift+Enter, or the last row |
| Delete the last word | Ctrl+Backspace |
| Close | Esc, Win, Alt+Tab, or click outside the window |

Windows doesn't always let an app take keyboard focus from the app in front (a fullscreen game, for example). When that happens, the search window still receives what you type, and the keys don't reach the app behind it.

The **Start menu typing opens** setting can send typing to Home's search instead of the search window. The search window opens in the upper middle of the screen by default. Its height is picked on a small picture of the screen: at the top, upper middle, middle, lower middle, or at the bottom just above the taskbar. It lines up with the Start menu, so a left-aligned taskbar puts it on the left.

## Playnite on the desktop

Three options make Playnite behave like a home screen on the Windows desktop. All are off until turned on in the settings card.

- **Win+D shows Playnite**: the first press minimizes the other windows and brings Playnite forward; the second press brings them back, as Windows' own Win+D does. **Only on Playnite's screen** limits it to the windows on Playnite's monitor. Without Playnite running, Win+D works as normal.
- **Clicking Playnite keeps it behind other windows**: clicking into Playnite gives it focus without covering the windows in front of it, and closing the Start menu doesn't raise it either. Win+D, Alt+Tab, the taskbar and the tray icon still bring it to the front.
- **Hide Playnite's taskbar button**: Playnite stays reachable through Alt+Tab, Win+D and the tray icon.

Windows running as administrator can't be minimized or restored by Win+D unless Playnite also runs as administrator.

## Launch check

Entries added by hand (not imported by a library plugin) are checked at startup: a missing program file, missing folder or uninstalled Microsoft Store app is reported in a notification, and the item gets a red **!** on its cover and a "Won't launch" note in the banner.

## Updates

When Playnite starts, Home Shelves checks this repository's releases. If there's a newer one than the installed version, a notification offers it, and Home shows a green download icon next to the gear (Playnite's notifications aren't visible on Home). Either one opens what's changed in every release since the installed version, with the option to install; installing downloads the new version and opens Playnite's install prompt. The check can be turned off in the settings card.

## Settings

The gear at the top right opens:

- Tile size
- What Recently played shows: everything, or only the first tag
- After how many days unused items move to Rarely used (or never)
- Where Start menu typing goes: the search window or Home
- Where the search window opens, picked on a picture of the screen
- What typing on Home shows: a results list, filtered shelves, or both
- Open Playnite on Home at startup
- Start menu typing on or off, and whether it includes Windows apps
- The three desktop options above
- Check for updates when Playnite starts

## Building and installing

Building needs the .NET 8 SDK on any OS; the project targets .NET Framework 4.6.2 through reference assemblies.

```
dotnet build src -c Release
```

The DLL is written next to `extension.yaml`. Copy the folder (with `extension.yaml` and `HomeShelves.dll`) to `%APPDATA%\Playnite\Extensions\HomeShelves` while Playnite is closed, then start Playnite. Playnite locks the DLL while running, so close it before replacing the file.

The version is set in `extension.yaml` only; the build reads it from there. Pushing a new version to `main` publishes a release with the packaged `.pext` automatically.
