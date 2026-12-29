# Sideload - Web UIs for Schedule I Mods

> 🛟 **Need help or found a bug?** Get support at [support.doodesch.de/sideload](https://support.doodesch.de/sideload).

> 🕕 **Updates on Thunderstore:** To avoid flooding Thunderstore with small releases, I upload there at most once a day, so it can be a bit behind. If you want the newest version right away, get it from [Nexus Mods](https://www.nexusmods.com/schedule1/mods/2360) or [GitHub](https://github.com/DooDesch-Mods/ScheduleOne-Sideload/releases/latest).

> **A framework, not a feature.** Sideload renders mod interfaces written as `index.html` + `app.css` +
> `app.js` into real Unity UI and TextMeshPro. No browser, no native code, no subprocess. Install it because
> a mod you want depends on it.

![Version](https://img.shields.io/badge/version-1.38.5-blue)
![Game](https://img.shields.io/badge/game-Schedule%20I-purple)
![MelonLoader](https://img.shields.io/badge/MelonLoader-0.7.3+-green)
![Type](https://img.shields.io/badge/type-framework-orange)
[![Discord](https://mods.doodesch.de/img/badge.svg)](https://mods.doodesch.de) [![Polyfill](https://polyfill.doomods.com/badge/sideload.svg)](https://polyfill.doomods.com/mod/sideload)

[![MLVScan Sideload.dll](https://mlvscan.com/attestations/att_4Jpo4MdzrdjmZhH3nvLX_-Qd/badge.svg)](https://mlvscan.com/attestations/att_4Jpo4MdzrdjmZhH3nvLX_-Qd)

**[Source + docs](https://github.com/DooDesch-Mods/ScheduleOne-Sideload)** · **[Reference app (WhatsDab)](https://github.com/DooDesch-Mods/ScheduleOne-WhatsDab)** · **[Support](https://support.doodesch.de/sideload)**

## Players

Sideload adds no gameplay and no menu. Mods that build their interface with it list it as a dependency and your
mod manager installs it for you. Every developer tool inside it is off until you switch it on.

It adds one phone app, **Calls**, for mods that phone you: a ringtone made for a phone, the incoming call on the
phone screen, the call dialog small on the left at the wheel so you keep driving, and the call history of each save
with what was said.

Installed by hand? `Sideload.dll` goes in `Mods/`. That is all of it - AngleSharp, Jint and Acornima are inside
that one file.

## Mod authors

- **HTML instead of nested panels, CSS instead of `sizeDelta` arithmetic.** Real flexbox, a real cascade,
  real selectors, TextMeshPro text.
- **One call for a phone app.** `Apps.Register(id, bundlePrefix, title)` and your bundle renders behind an
  icon on the in game phone. Registering before Sideload loads is fine; the call replays.
- **A two way bridge.** `s1.call('name', arg)` reaches a C# handler in the same frame and returns its string;
  `app.Emit('name', payload)` pushes back into `s1.on(...)`.
- **Chrome DevTools.** One preference and the real inspector attaches to a page running inside the game:
  console, evaluate, Elements tree, reload from disk.
- **No hard dependency.** The `Sideload.Api` shim is one file with zero references. It is a no op when
  Sideload is absent and lights up when it is there, so your mod ships one DLL either way.
- **`fetch` is default deny.** A page reaches no host until your mod names it with `AllowHost`.

Start here: **[WhatsDab](https://github.com/DooDesch-Mods/ScheduleOne-WhatsDab)** is a complete
chat app for the in game phone, written as three web files, that you can install, read and copy. The
step by step guide, the exact CSS subset and the layout rules that differ from a browser are in the
**[wiki](https://github.com/DooDesch-Mods/ScheduleOne-Sideload/wiki)**.

## Requirements

**Schedule I** (IL2CPP) with **MelonLoader 0.7.3+**. S1API is optional: with it installed, pages can read the game by name (`s1api`).

## Settings

Under `Sideload_01_Main` in `UserData/MelonPreferences.cfg`. All of it
is developer tooling and all of it is off by default.

`DevTools` (`false`) turns on the Chrome DevTools Protocol server on `127.0.0.1`; anything that can reach
that port can run code in your pages, so leave it off unless you are building an app. `DevToolsPort`
(`9333`) is the loopback port. `DevToolsAutoOpen` (`true`) opens the browser at the landing page once the
first page mounts. `DevToolsFetchFrontend` (`true`) lets Sideload download the DevTools interface once into
`UserData/`, so the inspector works offline afterwards. `DevToolsFrontend` (empty) overrides that with a
folder holding your own copy.

## Community

[![DooDesch Mods on Discord](https://mods.doodesch.de/img/card.svg)](https://mods.doodesch.de)

Join the DooDesch Mods Discord: update pings, polls on what comes next, and playtests of new mods.

## License

DooDesch API License - build on the API, do not copy the code. See [LICENSE.md](https://github.com/DooDesch-Mods/ScheduleOne-Sideload/blob/main/LICENSE.md). Bundles AngleSharp (MIT), Jint (BSD-2) and Acornima (BSD-3).
