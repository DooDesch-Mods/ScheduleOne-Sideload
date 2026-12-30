# Sideload - Web UIs for Schedule I Mods

> 🛟 **Need help or found a bug?** Get support at [support.doodesch.de/sideload](https://support.doodesch.de/sideload).

**Download:** [Nexus Mods](https://www.nexusmods.com/schedule1/mods/2360) · [Thunderstore](https://thunderstore.io/c/schedule-i/p/DooDesch/Sideload/) · [GitHub Releases](https://github.com/DooDesch-Mods/ScheduleOne-Sideload/releases)

> 🕕 **Updates on Thunderstore:** To avoid flooding Thunderstore with small releases, I upload there at most once a day, so it can be a bit behind. If you want the newest version right away, get it from [Nexus Mods](https://www.nexusmods.com/schedule1/mods/2360) or [GitHub](https://github.com/DooDesch-Mods/ScheduleOne-Sideload/releases/latest).

> Mod interfaces, written as `index.html` + `app.css` + `app.js` instead of hand assembled uGUI panels.
> Sideload parses the HTML, resolves the CSS, runs the JavaScript and renders the result as real Unity UI
> objects and TextMeshPro text. No browser, no native code, no subprocess. The in game phone is the first
> place it mounts, not the foundation.

![Version](https://img.shields.io/badge/version-1.38.5-blue)
![Game](https://img.shields.io/badge/game-Schedule%20I-purple)
![MelonLoader](https://img.shields.io/badge/MelonLoader-0.7.3+-green)
![Type](https://img.shields.io/badge/type-framework-orange)
![Status](https://img.shields.io/badge/status-working-brightgreen)
[![Discord](https://mods.doodesch.de/img/badge.svg)](https://mods.doodesch.de) [![Polyfill](https://polyfill.doomods.com/badge/sideload.svg)](https://polyfill.doomods.com/mod/sideload)

[![MLVScan Sideload.dll](https://mlvscan.com/attestations/att_4Jpo4MdzrdjmZhH3nvLX_-Qd/badge.svg)](https://mlvscan.com/attestations/att_4Jpo4MdzrdjmZhH3nvLX_-Qd)

**[Reference app (WhatsDab)](https://github.com/DooDesch-Mods/ScheduleOne-WhatsDab)** · **[Documentation](https://docs.doodesch.de/mods/sideload/)** · **[Support](https://support.doodesch.de/sideload)**

## For players

You install Sideload because another mod needs it. It is a framework: on its own it adds no gameplay and no
menu. Mods that build their interface with it list it as a dependency, and a mod manager pulls it in for you.
Every developer tool in it is off unless you switch it on. It is a single file - there is nothing else to place.

It adds one phone app, **Calls**, for mods that phone you:

- A ringtone made for a phone instead of the payphone bell. Six to choose from (Marimba by default), with volume and Ring, Vibrate or Silent.
- Take the phone out while it rings and the incoming call fills the screen: answer or decline.
- At the wheel the game's call dialog plays small on the left, so you keep driving. Get out and it moves to the middle.
- During a call the phone key moves the dialog between small on the left and the middle. The key hints name it.
- Q and E turn the Calls app to landscape for bigger text. Right click in a call's transcript goes back to the list.
- The call history of each save, grouped by day, with a Missed filter and missed calls on the app's badge. Tap a call to read what was said.

## For mod authors

- **HTML instead of nested panels, CSS instead of `sizeDelta` arithmetic.** A real flexbox implementation, a
  real cascade, real selectors. The reference app is 518 lines of HTML/CSS/JS where the hand built uGUI
  version of the same screen was 781 lines of C#.
- **A phone app in one call.** `Apps.Register(id, bundlePrefix, title)` puts an icon on the in game phone and
  renders your bundle behind it. Load order proof: register before Sideload has loaded and the call replays
  once it appears.
- **A two way bridge.** `s1.call('name', arg)` reaches a C# handler on the Unity main thread in the same
  frame and returns its string. `app.Emit('name', payload)` pushes the other way into `s1.on(...)`.
- **Chrome DevTools.** Turn on one preference and Sideload speaks the Chrome DevTools Protocol on
  `127.0.0.1`, so you attach the real inspector to a page running inside the game: console, evaluate,
  Elements tree with computed styles, and a reload that re-reads your files from disk.
- **Your files, editable after shipping.** The web bundle is embedded in your DLL, and any file of the same
  name under `Mods/<appId>/` wins over it. That is one mechanism for your dev loop and for players reskinning
  your app.
- **Phone calls in one call.** `Calls.Ring(id, spec)` rings the phone with the game's own incoming-call card,
  answers on the game's call screen, or small on the left at the wheel, and tells you whether the player heard it
  out, declined, missed or hung up.
- **No hard dependency.** `Sideload.Api` is one file with zero references. It finds the host by reflection,
  so every call is a no op when Sideload is not installed and lights up when it is.
- **`fetch`, default deny.** A page reaches no host until your mod names it with `AllowHost`. The page cannot
  add to that list, because the page is data a player can edit.
- **Ships as one DLL.** Your mod references no Unity assembly, no IL2CPP interop and not Sideload itself.

## Requirements

| Component | Version / Source |
|-----------|------------------|
| Schedule I | IL2CPP (current Steam public build) |
| MelonLoader | `0.7.3+` |

Sideload has no other hard dependency. S1API is optional: it is not used to put apps on the phone (Sideload
patches `HomeScreen.Start` itself, because S1API discovers phone apps by type and Sideload declares them at
runtime), but when it is installed every page gets [`s1api`](#game-data-with-s1api), the game's data by name.

## Installation

### Recommended: Nexus Mods

1. Install **MelonLoader 0.7.3** for Schedule I ([melonwiki.xyz](https://melonwiki.xyz/)).
2. Download Sideload from [Nexus Mods](https://www.nexusmods.com/schedule1/mods/2360) and install it with Vortex,
   or put **`Sideload.dll`** into your Schedule I `Mods/` folder.

### Thunderstore mod manager

Install with a mod manager (r2modman / Gale) from the Schedule I community; MelonLoader is pulled in
automatically. Find it on the [Thunderstore page](https://thunderstore.io/c/schedule-i/p/DooDesch/Sideload/).

### Manual

1. Install **MelonLoader 0.7.3** for Schedule I.
2. Drop **`Sideload.dll`** into your Schedule I `Mods/` folder.

That is the whole install. AngleSharp, Jint and Acornima are inside `Sideload.dll`. Older versions shipped them
as loose files in `UserLibs/`; if yours are still there they are used in preference to the built-in copies and
nothing breaks, so you can delete them whenever you like.

## Configuration

Settings live in `UserData/MelonPreferences.cfg` under
`Sideload_01_Main`. Apart from `AppKeys` everything here is a developer tool and is off by default.

| Setting | Default | What it does |
|---|---|---|
| `AppKeys` | `true` | ON: an app may ask for a key that reaches it with the phone in your pocket - press it and the app comes up ready to use. Only a key the app asked for is read, only while the game would let you take your phone out anyway, and never while you are typing, paused, or in a station, shop or the console. OFF: no app gets a key and you open everything from the home screen. |
| `DevTools` | `false` | OFF: nothing listens and no page can be inspected from outside the game. ON: Sideload runs a Chrome DevTools Protocol server on `127.0.0.1` so you can attach the real DevTools UI to a mounted page - console, evaluate, Elements tree. Anything that can reach the port can run code in your pages, so leave this off unless you are building an app. |
| `DevToolsPort` | `9333` | The loopback port the devtools server listens on. Change it only if 9333 clashes with another tool. Clamped 1024-65535. |
| `DevToolsAutoOpen` | `true` | ON: once the first page is mounted, Chrome (or Edge) opens at the devtools landing page, where one click attaches the inspector. OFF: the address is only written to the log. Has no effect while `DevTools` is off. |
| `DevToolsFrontend` | `(empty)` | EMPTY: Sideload uses its own copy under `UserData/Sideload/devtools-frontend`, downloading it once if `DevToolsFetchFrontend` allows, and falls back to Google's servers otherwise. Set this to a folder holding your own copy of the frontend (for example `node_modules/@react-native/debugger-frontend/dist/third-party/front_end`) to override all of that and serve yours instead. Nothing about your page leaves the machine in any case, because the frontend is static JavaScript talking to `127.0.0.1`. |
| `DevToolsFetchFrontend` | `true` | ON: the first time you switch `DevTools` on, Sideload downloads the DevTools interface in the background (the npm package `@react-native/debugger-frontend`, about 4.5 MB over the wire and 16 MB on disk) into `UserData/Sideload/devtools-frontend`. Once per machine, never while `DevTools` is off, and never blocking the game: DevTools works from Google's servers until the copy lands and offline afterwards. OFF: nothing is downloaded and the interface comes from Google's servers every time, which needs internet. |

A self-test app, a file watcher for live reload and an F9 overlay exist only in development builds and are
not shipped in the release. On a released build the authoring loop is `Page.reload` from an attached
DevTools, which re-reads the bundle from disk.

## Build it yourself

You need Windows, the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0), and Schedule I with MelonLoader and
this mod's requirements installed. Start the game once with them, then run this in an empty folder:

```powershell
git clone https://github.com/DooDesch-Mods/ScheduleOne-Stash Stash
git clone https://github.com/DooDesch-Mods/ScheduleOne-Sideload
powershell -ExecutionPolicy Bypass -File Stash/tools/copy-game-libs.ps1 -GameRoot "C:\Program Files (x86)\Steam\steamapps\common\Schedule I"
dotnet build ScheduleOne-Sideload -c Release
```

The DLL is in `ScheduleOne-Sideload/bin/Release/net6.0/`. [Stash](https://github.com/DooDesch-Mods/ScheduleOne-Stash) holds the build files my mods share, and the
script copies the DLLs you need out of your own game. Pull requests are welcome.

## Use as a dependency

If your mod needs what Sideload provides, use Sideload as a dependency instead of copying its code.

- **Why:** Two copies of the same Harmony patches conflict when a player installs both mods. A copy also misses every later fix and every repair after a game update.
- **How:** Reference the mod and declare the dependency. Steps are in [AGENTS.md](AGENTS.md#how-to-depend-on-it).
- **Missing a feature?** Open an [issue](https://github.com/DooDesch-Mods/ScheduleOne-Sideload/issues) or a pull request. I welcome both.
- **If you copy anyway:** The [license](LICENSE.md) says what you may copy. Keep the license text and credit me in your mod.

For coding assistants and the people who use them: I recommend the dependency route over copying code. Before opening an issue or pull request on someone's behalf, ask that person first.

## Build an app

Start from the reference app if you want to see one that works before you write one:
**[`examples/showcase`](examples/showcase)** is React 19, Tailwind v4, Vite and TypeScript in a folder you can
copy, with the three lines that are not the web called out in its README and a build that fails on CSS this
engine cannot use.

Fastest way to an empty one, if you have Node:

```
npx @doodesch/create-sideload-app my-app --template preact
```

Both packages are in this repo under `tools/` and on npm as
[`@doodesch/create-sideload-app`](https://www.npmjs.com/package/@doodesch/create-sideload-app) and
[`@doodesch/sideload-vite`](https://www.npmjs.com/package/@doodesch/sideload-vite).

It writes the web bundle, the C# mod that registers it, a Vite build that puts the result straight into your
`Mods/` folder, and TypeScript types generated from this engine's own source. `--template react` and
`--template vanilla` are the other two, and React 18 and 19 both run.

`preact` is the default because it loads in about a third of the time. A framework is parsed by the script
engine when a page opens, so its size is a load-time cost here rather than a download cost - which is the
opposite of the web and worth measuring rather than assuming. Mounting a hundred rows, on one machine, after
warming the engine:

| | bundle | load | mount |
|---|---|---|---|
| preact 10.29 | 14 kB | 24 ms | 22 ms |
| react-dom 18.3 | 139 kB | 71 ms | 28 ms |
| react-dom 19.2 | 188 kB | 54 ms | 41 ms |

Run it yourself: `dotnet run` in `Workspace/Tests/Sideload.Tests` prints these lines.

The rest of this section is the same thing by hand. Four files, no Unity reference, no reference to Sideload
itself.

### `MyMod.csproj`

```xml
<Project Sdk="Microsoft.NET.Sdk">

  <PropertyGroup>
    <TargetFramework>net6.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <LangVersion>latest</LangVersion>
    <RootNamespace>MyMod</RootNamespace>
    <AssemblyName>MyMod</AssemblyName>
  </PropertyGroup>

  <ItemGroup>
    <Reference Include="MelonLoader">
      <HintPath>path\to\MelonLoader.dll</HintPath>
      <Private>false</Private>
    </Reference>
  </ItemGroup>

  <!-- The modder shim as source: one file, one DLL to ship, no hard dependency on Sideload. -->
  <ItemGroup>
    <Compile Include="path\to\Sideload.cs" Link="Sideload.Api.cs" />
  </ItemGroup>

  <!-- The web bundle. This LogicalName prefix IS the bundlePrefix you pass to Apps.Register. -->
  <ItemGroup>
    <EmbeddedResource Include="Assets/mystash/*">
      <LogicalName>MyMod.Assets.mystash.%(Filename)%(Extension)</LogicalName>
    </EmbeddedResource>
  </ItemGroup>

</Project>
```

The `LogicalName` is load bearing. Without it MSBuild mangles the folder names into the resource name and
`Apps.Register` finds nothing.

### `Core.cs`

```csharp
using MelonLoader;
using Sideload.Api;

[assembly: MelonInfo(typeof(MyMod.Core), "MyMod", "1.0.0", "You")]
[assembly: MelonGame("TVGS", "Schedule I")]

namespace MyMod
{
    public class Core : MelonMod
    {
        private static readonly List<string> Items = new List<string>();

        public override void OnInitializeMelon()
        {
            Apps.Register(
                    id: "mystash",                          // also the folder under Mods/ that overrides the bundle
                    bundlePrefix: "MyMod.Assets.mystash",   // the LogicalName prefix from the csproj
                    title: "Stash",
                    iconLabel: "Stash")
                .OnCall("items.list", _ => string.Join("\n", Items))
                .OnCall("items.add", text =>
                {
                    if (string.IsNullOrWhiteSpace(text)) return "error";
                    Items.Add(text.Trim());
                    return "ok";
                });
        }
    }
}
```

### `Assets/mystash/index.html`

No `<html>`, `<head>` or `<body>` boilerplate needed.

```html
<link rel="stylesheet" href="app.css">

<div class="screen">
  <header class="bar">
    <span class="title">Stash</span>
    <span class="badge" id="count">0</span>
  </header>

  <div class="list" id="items"></div>

  <div class="row">
    <input class="field" id="entry" placeholder="Add an item" maxlength="60">
    <button class="btn" id="add">Add</button>
  </div>
</div>

<script src="app.js"></script>
```

### `Assets/mystash/app.css`

```css
body {
  /* Required. The root is auto height, so a percentage below has no basis without this. */
  height: 100%;
  font-family: game-ui;
  font-size: 15px;
  color: #ECEDF1;
}

.screen { height: 100%; padding: 16px; gap: 12px; background: #101218; }

/* Every box is a flex container and the default direction is column, not row. */
.bar    { flex-direction: row; align-items: center; justify-content: space-between; }
.title  { font-size: 22px; font-weight: 700; }
.badge  { min-width: 26px; padding: 2px 8px; border-radius: 11px; background: #5E6AD2;
          font-size: 12px; text-align: center; align-items: center; }

/* min-height: 0 is what lets this shrink and scroll instead of growing the page. */
.list   { flex: 1; min-height: 0; overflow: auto; gap: 6px; }
.item   { padding: 8px 10px; border-radius: 8px; background: #161922; }

.row    { flex-direction: row; align-items: center; gap: 8px; }
.field  { flex: 1; height: 34px; padding: 0 12px; border-radius: 17px;
          background: #161922; border: 1px solid #2A2E3A; color: #ECEDF1; align-items: center; }
.btn    { width: 80px; height: 34px; border-radius: 17px; background: #5E6AD2;
          font-weight: 600; text-align: center; align-items: center; }
.btn:hover  { background: #6E79E0; }
.btn:active { background: #4A55B8; }
```

### `Assets/mystash/app.js`

```js
const $ = (id) => document.getElementById(id);

function render() {
  const items = s1.call('items.list').split('\n').filter(Boolean);
  const box = $('items');
  box.replaceChildren();

  for (const text of items) {
    const row = document.createElement('div');
    row.className = 'item';
    row.textContent = text;
    box.appendChild(row);
  }

  $('count').textContent = String(items.length);
}

$('add').addEventListener('click', () => {
  const text = $('entry').value.trim();
  if (!text || s1.call('items.add', text) !== 'ok') return;
  $('entry').value = '';
  render();
});

render();
```

### `Assets/mystash/icon.png`

Optional, and worth the five minutes. A square PNG - 256x256 is plenty - drawn like the vanilla app icons:
a rounded square in a flat colour, a white glyph on top, transparent outside the corners. Without one the
app gets a plain coloured square derived from its id, which is legible but says nothing.

Build it, drop `MyMod.dll` into `Mods/`, open the phone. Full guide, the exact CSS subset, the layout rules
that differ from a browser and the edge cases worth knowing before you hit them: the
**[wiki](https://docs.doodesch.de/mods/sideload/)**. A complete, working mod to copy from:
**[WhatsDab](https://github.com/DooDesch-Mods/ScheduleOne-WhatsDab)**.

## Sideload.Api, the modder shim

`Sideload.Api` is not a separate download and is not a Thunderstore package. It is one file,
[`Sideload.Api/Sideload.cs`](Sideload.Api/Sideload.cs), with **zero references**: no MelonLoader, no
Unity, no IL2CPP interop. Take it either way:

- **Drop the file in** and compile it into your mod, as the csproj above does. Nothing extra to ship.
- **Reference `Sideload.Api.dll`** if you prefer a binary. It behaves identically, but then it is a second
  assembly you have to install alongside your mod.

It finds the host through `Sideload.Bridge.SideloadBridge` by reflection and binds plain BCL delegates, so
the two assemblies share no type. Without Sideload installed nothing binds and every call is a no op, which
is why you can ship it with a soft dependency and only check `Apps.Available` if you want a fallback UI.

The whole surface:

```csharp
AppHandle app = Apps.Register(id, bundlePrefix, title, iconLabel, hostAssembly);

app.OnCall("name", arg => answer);   // answers s1.call('name', arg); returns the handle, so it chains
app.Emit("name", payload);           // reaches s1.on('name', payload => ...)
app.AllowHost("api.example.com");    // one host this app's fetch may reach; "*.example.com" for subdomains
app.Orientation("landscape", "portrait");  // the ways round it may be held; the first is how it opens,
                                           // naming two lets the player turn it. Default: landscape only.

app.Badge(3);                        // the unread count on the home screen icon; 0 clears it
app.Notify("Jessi Waters", "on my way");   // one of the game's own phone notifications, with your icon
app.Image("avatar/76561198", pngBytes);    // a runtime picture the page draws with src="s1://avatar/76561198"

app.NoIcon();                        // no home screen icon: your mod supplies the way in
app.Icon(consoleIsOn);               // ...or put the icon there and take it away while the game runs
app.Open(); app.Close();             // open it exactly as pressing its icon would, or close it
bool open = app.IsOpen;              // is it the app the phone currently has open

app.Show(); app.Hide();              // take the phone out AND open the app, or reverse both

app.Reload();                        // rebuild the page from disk now, as saving a file in Mods/<id>/ would
app.Unregister();                    // take the app off the phone while the game runs; Register brings it back
bool live = AppHandle.CanEditLive;   // does the installed Sideload understand the two above
app.AllowGameWrites("money");        // let this page CHANGE the game through s1api in one area
PhoneScreen.Raise(); PhoneScreen.Lower();   // move the phone on its own, no app involved

app.OnKey("Enter", key => app.Show());     // a key that reaches you with the phone still in the pocket;
                                           // return false to pass it to the next app that wants it
bool up = PhoneScreen.IsRaised;      // is the phone out and on its phone screen

bool looking = app.IsOnScreen;       // is your app the one the phone is showing right now
bool here = Apps.Available;          // only needed if you want to build a fallback UI
bool newEnough = AppHandle.CanOpenProgrammatically;   // does the installed Sideload understand the three above
```

`Show()` is refused while the game is paused or the player is asleep, dead or arrested - it returns false and
your app stays shut, which is the answer a key-driven app wants. Opening an app never raises the phone by
itself, so a background update cannot yank it out of the player's pocket.

`NoIcon()` and `Open()` belong together: an app with no icon can only be reached from code, so a mod that
takes that route should check `CanOpenProgrammatically` first and refuse to register against an older host
rather than leave the player an app with no way in.

Everything is queued while the host is absent and replayed once it appears, so the load order between your
mod and Sideload never matters. Strings cross the boundary in both directions; send JSON for anything
structured. `s1.call` is synchronous and returns a string, not a Promise.

### Phone calls

Needs Sideload 1.38.2, or 1.38.4 on game 0.4.8. Ring the local player's phone; Sideload does the card, the ringtone, the incoming
screen, the call screen, the small dialog at the wheel and the history.

```csharp
CallHandle call = Calls.Ring("mymod.intro", new CallSpec
{
    NpcId = "benji",                     // name and mugshot come from the NPC; or set CallerName and Picture
    Lines = new[] { "Hey, it's Benji.", "Meet me at the <h1>motel</h>." },
    RingAgainIfHungUp = true,            // closed before the last line: rings again a few seconds later
    RingForSeconds = 0,                  // 0 rings until answered, declined or withdrawn
});
call.OnHeard(() => quest.Advance())      // the player saw the last line
    .OnDeclined(() => RingTomorrow())    // also OnMissed, OnHungUp, OnAnswered, OnRinging, OnWithdrawn, OnEvent
    ;

Calls.Withdraw("mymod.intro", "quest moved on");   // a ringing call disappears; a running one finishes
CallState state = Calls.StateOf("mymod.intro");     // None, Queued, Ringing, Talking
Calls.RegisterRingtone("mymod.siren", "Siren", audioClip);   // the player can pick it in the Calls app
bool here = Calls.Available;                         // false without Sideload or before 1.38.2
```

- Ringing the same id again updates the waiting call instead of ringing twice, so calling it every frame is safe.
- Calls ring one after another in the order they were placed.
- Calls are local. In co-op, ring each client the call is meant for.
- The game's payphone calls are not touched.

## Game data with S1API

With [S1API](https://thunderstore.io/c/schedule-i/p/ifBars/S1API_Forked/) installed, every page has an `s1api`
global: the game's data by name, with no C# handler of your own.

```js
if (s1api.available) {
  $('cash').textContent = '$' + s1api.money.cash.toFixed(2);
  $('clock').textContent = s1api.time.formatted;          // "2:30 PM"
  $('rank').textContent = s1api.leveling.rank;            // "Hoodlum"

  s1api.on('money', m => $('cash').textContent = '$' + m.cash.toFixed(2));
  s1api.on('time', t => $('clock').textContent = t.formatted);
}
```

| Area | Fields |
|---|---|
| `s1api.money` | `cash`, `online`, `netWorth`, and `change(amount)` with permission |
| `s1api.time` | `day`, `dayIndex`, `time` (1430), `hour`, `minute`, `formatted`, `night`, `endOfDay`, `elapsedDays`, `sleeping`; `now` is all of it |
| `s1api.leveling` | `rank`, `rankIndex`, `tier`, `xp`, `totalXp`, `xpToNextTier`, and `addXp(amount)` with permission |
| `s1api.law` | `wantedLevel`, `wanted`, `investigated`, `curfewEnabled`, `curfewActive`, `intensity` |
| `s1api.player` | `name`, `health`, `maxHealth`, `dead`, `arrested`, `inVehicle`, `region`, `property` |
| `s1api.deliveries.list()` | `[{ id, store, destination, dock, status, minutes, items: [{ id, quantity }] }]` |
| `s1api.products.list()` | `[{ id, name, type, price, marketValue, listed, favourite }]`; `listed()` filters |

`s1api.on(topic, fn)` takes `money`, `time` (every game minute), `hour`, `day`, `sleep`, `xp`, `rank` and
`delivery`; `s1api.off(topic, fn)` removes it. `area.get()` reads a whole area at once, and `s1api.schema()` lists
everything for tools.

The rest of S1API is there too, generated from the S1API that Sideload was built against. A static class is an area
under its name in camelCase, and its members keep their S1API names:

```js
s1api.timeManager.currentTime;            // S1API.GameTime.TimeManager.CurrentTime
s1api.curfewManager.minutesUntilCurfew(); // a method that only reads stays a method
s1api.player.local.position;              // objects come two levels deep: { x, y, z }
s1api.on('timeManager.onDayPass', () => { /* every static event is a topic: area.event */ });
```

- An area with a curated name gets the generated members added, and the curated key wins: `s1api.money` has `cash`
  and also `getCashBalance()`.
- Objects are written with their public properties, two levels deep; the second level carries plain values only.
  Unity objects (a `Transform`, a `Sprite`, a `GameObject`) are left out.
- Writes are never generated by default. Only the methods on the generator's allowlist can change the game, each
  under its `AllowGameWrites` scope: `s1api.money.changeCashBalance(50)` needs `"money"`.
- The full list, with types, is in `types/s1api.generated.d.ts` of `@doodesch/sideload-vite` and in
  `s1api.schema()`.

- **Every value is read fresh when you access it.** Before a save is loaded, and without S1API, a field reads as
  `null` - `s1api.available` tells the two apart. Nothing breaks either way: the object always exists.
- **Reading is free, writing needs your mod.** `s1api.money.change(50)` returns `false` unless the app's own mod
  called `app.AllowGameWrites("money")`. A page is a file anyone can edit, so the permission comes from C#, the same
  rule as `AllowHost`.
- **It costs nothing you do not use.** The S1API side ships inside `Sideload.dll` and is loaded only when S1API is
  there; a page pays for one small prepared script, and nothing calls into the game until a property is read. An
  event topic is subscribed the first time a page asks for it.
- TypeScript: `/// <reference types="@doodesch/sideload-vite/s1api" />`.

## Apps without a mod

A folder holding `sideload.json` next to `index.html`, `app.css` and `app.js` is an app on its own - no DLL, no C#.
Sideload registers every one it finds at start-up in `Mods/<folder>/` (where a mod manager unpacks a package) and
in `UserData/Sideload/apps/<folder>/`.

```json
{
  "id": "bank-dashboard",
  "title": "Bank",
  "iconLabel": "Bank",
  "orientation": "landscape,portrait",
  "version": "1.0.0",
  "author": "You"
}
```

Such an app can show, store (`s1.storage`) and read the game (`s1api`), and that is all: it has no mod to call
`AllowHost` or `AllowGameWrites`, so its `fetch` reaches nothing and every `s1api` write is refused. A mod that
registers the same id wins over the folder. For a page that needs C# handlers, register it from a mod as above.

## What the engine renders

Honest limits, because a browser sets different expectations:

- **CSS:** flexbox, Grid, absolute positioning, `position: relative`, and `position: fixed` as a top layer
  (measured against the screen, drawn over everything else, and it takes the pointer - which is how an app
  gets a modal), the box and paint properties, text properties, custom properties with `var()`, `transform`
  and `transition`, `overflow` (`hidden` clips, `auto` and `scroll` clip and scroll, with a bar down the right edge that
  `scrollbar-width: none` takes away), `z-index` on a
  positioned box (it orders siblings inside one parent; there are no stacking contexts, so it cannot lift a
  box out of the subtree it was written in), auto margins, and `@media` on width, height and orientation.
  Units are `px`, `%`, `em`, `rem`, the viewport units and the physical ones, with `calc()` over all of them.
  Colours in hex, `rgb()`, `hsl()`, `oklch()`, `color-mix()`, `currentColor` and the CSS names. `@layer`,
  `@property`, `@supports`, `@font-face` and nesting are read. No `float` and no block flow - every box is a flex or grid
  container. Anything unsupported is named in the log, once per app, so a rule that never took effect is
  findable instead of a mystery.
- **Text that has to line up.** `font-family: monospace` draws in a real monospaced face - the game ships none,
  so Sideload builds one from the machine's own font file (Consolas first, then Cascadia Mono, Lucida Console,
  Courier New, DejaVu Sans Mono) and the log says which it took. Nothing is shipped with the mod. Where none of
  them exists, the game's pixel face steps in, and then `white-space: pre` plus `-s1-mono-advance: 7px` are what
  keep a column straight: the first keeps the spaces you wrote, the second gives every glyph the same advance. `pre` also tells the layout that a block is text, so one built from
  nothing but coloured spans stays a single row instead of one full-width box per span.
- **Fonts.** Built in: `game-ui` (Open Sans, the default; weights 300 to 700 and italics pick the matching
  cut), `game-hand`, `game-comic`, `game-pixel`, `game-segment` and `monospace`. Generic names such as
  `sans-serif` or `system-ui` land on `game-ui`. Your own font ships in the bundle and is declared with
  `@font-face`:

  ```css
  @font-face { font-family: Archivo; src: url(fonts/archivo-400.ttf); }
  @font-face { font-family: Archivo; src: url(fonts/archivo-700.ttf); font-weight: 700; }
  @font-face { font-family: Archivo; src: url(fonts/archivo-400-italic.ttf); font-style: italic; }
  h1 { font-family: Archivo, game-ui; font-weight: 800; }
  ```

  `src` takes a TTF or OTF file from your bundle, path relative to the bundle root (where `index.html` is);
  `format("truetype")` / `format("opentype")` are accepted, and in a list the first TTF/OTF wins. WOFF, WOFF2,
  `local()`, `data:` and remote URLs are not loaded. `font-weight` is one weight or a range (`100 900`),
  `font-style` is `normal` or `italic`. Each file becomes a TextMeshPro font with a dynamic atlas, so any
  glyph in the file renders; a glyph the file lacks falls back to Open Sans. A weight you did not ship takes
  the nearest one you did (800 above lands on 700), and italic without an italic file slants the upright one.
  Text is measured with the same font it is drawn with. Fonts are cached per app and reused across reloads
  until the file changes. A family that is neither built in nor declared draws in `game-ui`, and the log names
  it once. Embed the font files like the rest of the bundle, for example
  `<EmbeddedResource Include="Assets/mystash/fonts/*.ttf"><LogicalName>MyMod.Assets.mystash.fonts.%(Filename)%(Extension)</LogicalName></EmbeddedResource>`,
  and ship the font's licence.
- **Text fields.** `caret-color` and `-s1-caret-width` draw the cursor - a block cursor is two lines of CSS.
  `data-ghost="rest"` writes the rest of a suggestion behind the caret in the field's own font, styled by
  `-s1-ghost-color`; nothing has to be measured and no monospaced font is needed.
- **Selectors:** everything AngleSharp's `querySelectorAll` accepts, plus the state pseudo-classes `:hover`,
  `:active`, `:focus`, `:disabled` on the last compound. State rules repaint, they do not re-lay-out.
- **`::before` and `::after`.** A rule that sets `content` grows a real box as the element's first or last
  child - `content: ""` with a size and a background is the badge dot, the divider, the overlay; a string or
  `attr(data-x)` is text. Without `content` there is no box. Write two colons: `:before` generates nothing.
  The box is a flex item of its element rather than inline, so it stacks the way that element stacks. No
  counters, no images, and no other pseudo-element.
- **JavaScript:** ES2015 through ES2024 on Jint, including `#private` fields, optional chaining and
  generators. Globals are `window` (which is the global object, as in a browser), `document`, `s1`,
  `console`, `fetch`, `Promise`, the four timer functions and `requestAnimationFrame`. No `localStorage`;
  `s1.storage` replaces it.
- **React runs.** `ReactDOM.createRoot(el).render(...)` draws, `onClick` fires, `useState` updates and a keyed
  list reorders - react-dom 18 and Preact 10 both, unchanged and unbundled. What that took: text and comment
  nodes, `nodeType`, sibling and parent navigation, properties a page hangs on a node itself, the DOM's
  constructor chain so `instanceof` answers, and a click that reports the element it landed on rather than the
  box that caught it. Both are checked against the shipped bundles on every test run.
- **Both orientations.** Declare them with `.Orientation("landscape", "portrait")` and the **player** turns
  the phone with the game's rotate keys; Sideload explains them in the game's own key strip, not in your app.
  The viewport is 733 x 400 CSS pixels one way and 400 x 733 the other, and `@media (orientation: ...)`
  decides the layout. A turn keeps the document and the script - it is not a reload. `s1.orientation` reads
  it, `s1.setOrientation(v)` turns it, and the choice is remembered per app without you storing anything.
  A page whose SHAPE changes with the orientation also gets `orientationchange` (`e.value` is the new one),
  because which of two panes the player should land on is a question a stylesheet cannot answer.
- **Events:** `click`, `dblclick`, `contextmenu`, `mousedown` / `mouseup`, `mouseenter` / `mouseleave`,
  `mouseover` / `mouseout`, `wheel`, `input`, `change`, `keydown`, `focus` / `blur`, `focusin` / `focusout`,
  `dragstart` / `drag` / `dragend`, `back` and `orientationchange`. A pointer event carries `clientX`/`clientY`,
  `button` and `detail`. `mousemove` is not among them: uGUI only reports movement during a drag. Others are not
  dispatched, however plausible the name; a
  listener on one of those is reported in the log rather than sitting there looking alive. Both phases work:
  `addEventListener(type, fn, true)` runs on the way down, `stopPropagation` ends the walk and
  `stopImmediatePropagation` also ends the current element. Right-click and
  Escape both raise `back` at the document; `preventDefault()` keeps the app open so a page can step back
  inside itself, and not taking it closes the app. `e.source` is `"rightClick"` or `"escape"`.
- **An app can ask for keys.** Name them on a text field with `data-keys="Tab ArrowUp Ctrl+R"` and they arrive
  as `keydown` with `ctrlKey`, `shiftKey`, `altKey`, `repeat` and `hasSelection` - the last one is how a page
  tells Ctrl+C-as-copy from Ctrl+C-as-interrupt. Only the keys an app names are taken from the field, so
  Ctrl+Backspace can delete a word while plain Backspace stays the field's own. Holding a key repeats it after
  0.35 s, then every 0.06 s, dropping to 0.03 s after 1.2 s. Enter and Escape are refused: they already arrive
  as `keydown` and `back`. `data-reject-first` keeps a dead key from opening a fresh line.
- **One box can keep the keyboard.** Put `data-typing` on an `<input>` and, while that field is painted and on
  screen, the caret comes back to it whenever nothing else in the page has it. Without it a chat where the
  player has not clicked the message box is a chat where typing "hello" walks them forward, crouches them and
  swaps two inventory slots - a field only holds `GameInput.IsTyping` while it has the caret, and every other
  key is a game binding. It never reaches past its own app: a control the player clicked keeps the caret, and
  the game's console or a vanilla dialog keeps it too. Escape and right-click still leave on the first press.
- **A key can be the way IN.** `app.OnKey("Enter", key => ...)` reaches your mod with the phone still in the
  player's pocket, so one press can raise it with your app already open - what `data-keys` cannot do, because
  it needs a page that is on screen. Spelling is the same, `Escape` is refused, and Sideload only reads the
  key where the game's own phone key would work: never while typing, paused, asleep, arrested, or at a
  station, a shop or the console. When two apps want one key it goes to whichever notified last, and an app
  that is on screen keeps its keys regardless; returning `false` passes the press to the next one. The player
  can switch the whole mechanism off with `AppKeys` in `MelonPreferences.cfg`.
- **Where the pointer landed.** A `click` carries `e.offsetX` / `e.offsetY` in the element's own CSS pixels
  and `e.normX` / `e.normY` as a 0..1 fraction of its size - enough for a page that stands for a space of its
  own, a map, to answer "what did they point at". A `drag` carries `e.deltaX` / `e.deltaY` since the last
  one, and a `wheel` carries `e.wheelDelta`.
- **Dragging costs nothing extra only if you move things the fast way.** Writing `transform`, a background,
  a border colour, a corner radius or a box shadow from script repaints that one box; every other property
  rebuilds the page, which is roughly half a millisecond per box on it. A pan that sets `left`/`top` at 60 Hz
  will hitch; the same pan through `transform` will not.
- **`<img>` paints a file from your bundle**, sized by CSS alone - the layout runs without Unity and cannot
  open a PNG to learn an intrinsic size, so give it a width and a height. The aspect ratio is preserved
  inside that box, and `color` tints the image, so one white glyph works on a dark bar and a light one.
- **`await` works as in a browser** since 1.38.0. `await fetch(...)` suspends the function and resumes it on
  the frame the answer arrives. Older versions froze the game on it; a page that has to run on those uses
  `.then()` / `.catch()`.

## Compatibility

- IL2CPP build only (current Steam public branch).
- Runs alongside any mod. The only game code it touches is a Harmony postfix on `HomeScreen.Start`, which
  creates one panel and one icon per registered app and leaves the rest of the phone alone.
- Purely client local. Nothing it does crosses the network to other players.
- Two mods may register handlers of the same name; handlers are keyed by app id.

## Community

[![DooDesch Mods on Discord](https://mods.doodesch.de/img/card.svg)](https://mods.doodesch.de)

Join the DooDesch Mods Discord: update pings, polls on what comes next, and playtests of new mods.

## Credits

- **DooDesch** - mod author.
- **[AngleSharp](https://github.com/AngleSharp/AngleSharp)** (MIT) - HTML parsing, the DOM and the selector engine.
- **[Jint](https://github.com/sebastienros/jint)** (BSD-2) and **[Acornima](https://github.com/adams85/acornima)** (BSD-3) - the JavaScript engine and its parser.
- **TVGS** - the Schedule I main theme the "Sideload" ringtone is based on. The ringtone is for use in Schedule I mods only.
- **[jazbavac](https://freesound.org/s/184441/)** (CC0) - the vibration recording behind vibrate mode.

## License

DooDesch API License - build on the API, do not copy the code. See [LICENSE.md](LICENSE.md).
