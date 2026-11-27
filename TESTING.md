# UI Rethemed - Era Looks Testing

Updated through: 0.3.2 on 2026-11-18

## Agent read route

- Headings: `rg -n '^## ' TESTING.md`.
- What to run for a change: [Test tiers](#test-tiers), then the area table under it.
- What each case expects: [Behaviour checks](#behaviour-checks).
- Writing or triaging cases: the shared harness guide, `python tools/eralooks_test.py guide`.

## Test prerequisites

- The shared harness checked out beside this repository (`../RimWorldDevTests`), or `RIMWORLD_DEV_TESTS_ROOT` set to it.
- RimWorld 1.7 with Ideology and Biotech, and the LFS modules listed in `DevTests/devtests.json` installed from the Workshop.
- The installed mod must match the working tree, or the launcher refuses the run. Build, then deploy:

  ```bash
  dotnet build Source/EraLooks.csproj -c Release
  ```

  ```bash
  python -I tools/deploy.py
  ```

- Runs use their own save-data folder (`work/userdata/eralooks` in the harness), so the player's settings, mod list and saves are never touched.
- Any error that names `EraLooks` fails the run, even when every case passed (`FailOnModErrors`). An exception in the once-a-frame update is logged with that marker by `DevTests/TestState.cs` (`UpdateErrors`), because the engine reports it outside `Log.Error`.
- Close the runner session before rebuilding the DLL: `python tools/eralooks_test.py close-session`.

## Test tiers

| Tier | When | Runs |
| --- | --- | --- |
| Quick | Every code change | `python tools/eralooks_test.py run run-all`: `eralooks-checks` and `eralooks-switching`, no screenshots. 10 s in game after a 25 s launch (run `20261117-140733`). |
| Visual | A palette, pattern or texture change | `python tools/eralooks_test.py run eralooks-screens-<era>` for each era changed, which shoots that era beside the default look. 25 s and 34 shots for medieval (run `20261117-140836`). For a change to how letters, alerts, messages or game conditions look, also `eralooks-notifications-<era>`: 14 s and 10 shots for medieval (run `20261117-154053`). |
| Full | A release, or an update to LFS Core, an LFS module or RimWorld | `python tools/eralooks_test.py run run-all eralooks-screens eralooks-notifications --timeout 2400`, then the [performance test](#performance-test) under the `perf` mod set. |

The eras for `eralooks-screens-<era>` are `animal`, `neolithic`, `medieval`, `industrial`, `spacer`, `ultra` and `archotech`. `eralooks-screens` shoots every look plus this mod's settings page and the faction window and relations graph for one faction per era. It adds its own faction for each era first.

`eralooks-notifications` and `eralooks-notifications-<era>` set up what UI Rethemed - Notifications draws, then shoot it in each look:
- a letter of every standard letter def;
- real incidents (eclipse, solar flare, cold snap, toxic fallout, resource pod, ship chunk), for the game conditions and Calendar;
- a message of every message type;
- a downed colonist and a malnourished one, for alerts.

Each look gets five shots: the map with all of these; the hover cards for a big threat letter and for the rescue alert, which are Notifications' own view of a letter or alert; one test letter opened; and the Calendar. Clicking a card calls the game's `Letter.OpenLetter`, so the opened letter is the game's own window, not Notifications'. The runner can't move the real mouse, and setting `Event.current.mousePosition` didn't reach Notifications' checks. Instead, `HoverMouse` swaps the `Mouse.IsOver` calls in the methods that decide hovering for one that also answers yes over the target. Those are `LetterCards.CheckForMouseOverTextAt` and `AlertRows.DrawInfoPane` in Notifications, and the game's `AlertsReadout.AlertsReadoutOnGUI`. The game checks no alerts in a colony's first 600 ticks, so the batch moves the clock to tick 700 without simulating. Simulating would let the colonists rescue or feed each other first. The run's setup lines list the alerts that were active. Run `20261117-153125` had 6: Colonist needs rescue (critical), Need colonist beds, Starvation, Need doctor, animal starvation and pen needed. The runner's progress panel covers the bottom of the alert list in the map shot.

| Area (source folder or feature) | Covering batches |
| --- | --- |
| `CoreBridge.cs`, Follow the era, per-era choices, `EraLooksMod.cs` settings | `eralooks-switching`; `eralooks-checks` (`reload-keeps-look`, `patches-applied`) |
| `StatusColours.cs` | `eralooks-checks` (`status-green`, `patches-applied`) |
| `PlainAnimals.cs`, `Patches/Animals.xml`, `Patches/Wildlife.xml` | `eralooks-checks` (`patches-applied`); `eralooks-screens` for the drawn result (the Animals details header and icon boxes plain) |
| `FactionEras.cs`, `FactionResolver.cs` | `eralooks-checks` (`faction-pattern`, `patches-applied`); `eralooks-screens` for the faction shots |
| `ResearchEras.cs` | `eralooks-checks` (`research-pattern`, `patches-applied`); the squares themselves are judged by eye in the research window |
| `ResearchRings.cs` | `eralooks-checks` (`research-ring`, `patches-applied`); the ring texture and its muting are judged by eye in the `<era>-research.png` shot of `eralooks-screens-<era>` |
| `ResearchCards.cs` | `eralooks-checks` (`research-card-text`, `patches-applied`); `eralooks-screens-<era>` (`<era>-research.png`) for the card texture, fill, border and check, judged by eye |
| `ResearchGlow.cs` | `eralooks-checks` (`research-glow`, `patches-applied`); the glow's look and pulse are judged by eye in the `<era>-research.png` shot |
| `PatternScroll.cs` | `eralooks-checks` (`patches-applied`) only; the snapped scroll is judged by eye in game |
| `SettingsPage.cs` | `eralooks-screens` (settings page shot) only |
| `Defs/`, `Textures/` | `eralooks-checks` (`defs-load`); `eralooks-screens-<era>` |
| UI Rethemed - Notifications (drawn through Core, no Era Looks code) | `eralooks-notifications-<era>`; the Calendar tab also in `eralooks-screens` |
| Frame cost | `eralooks-perf`, in the Full tier |

## Behaviour checks

| Case | Batch | Expected |
| --- | --- | --- |
| `eralooks.defs-load` | checks | Every era palette and pattern loads, with its texture. |
| `eralooks.patches-applied` | checks | Every patch the loaded mods allow is in place (the frame update, pattern scroll, status colours, the six plain animal draws when Animals is loaded, Factions rows and pages, Research's project square draws, era card draw and ring hooks when Research is loaded). No `[EraLooks]` warning logged at startup. This is the case that catches an LFS update quietly turning a patch off. |
| `eralooks.status-green` | checks | Under an era palette with its own green, status reads show Core's standard green while the accent keeps the era's. Under the player's own pick they pass through. |
| `eralooks.faction-pattern` | checks | With Show each faction's era on, a faction gets its era's pattern; off, or with the own pick for that era, Factions decides. |
| `eralooks.research-pattern` | checks | With Research loaded and Era looks in the research tree on, each tech level's project squares get that level's pattern, or the player's pick for it; with the own pick for that level, or the setting off, Research decides. |
| `eralooks.research-card-text` | checks | With Research loaded, an era card's count reads "x / y researched" until every project is done, then "All N researched". |
| `eralooks.research-ring` | checks | With Research loaded and Era looks in the research tree on, each tech level's ring takes that level's palette green as its accent, or the player's picked palette's; with the own palette for that level, or the setting off, Research decides. |
| `eralooks.research-glow` | checks | With Research loaded and Era looks in the research tree on, only the colony's era counts as current, and it follows the colony into each era; with the setting off none does. The glow's strength changes over time with Core's animations on and stays still with them off. |
| `eralooks.reload-keeps-look` | checks | After a save and reload the colony's era look shows, and no Era Looks error was logged while loading. |
| `eralooks.follows-era` | switching | Each tech level shows its era pattern and green. |
| `eralooks.own-pick-kept` | switching | The player's saved Core pick is never written. |
| `eralooks.per-era-choice` | switching | A per-era palette or pattern replaces that half of the era look, and the own pick for either half shows the player's own. |
| `eralooks.follow-off` | switching | With Follow the era off, the own pick shows in every era. |
| `eralooks.era-hatch-lines` | switching | Every era pattern hatches with Core's fine lines. |

## Screenshot evidence

The screenshot batches check no behaviour. Their only cases, `eralooks.screenshots-saved` and `eralooks.notifications-shots-saved`, confirm the files were written, so count it as evidence, not as a pass. The developer judges what the shots show. They are saved in the run's evidence folder, which `python tools/eralooks_test.py latest` prints.

## Performance test

Release requires the harness's own `perf` batch, which measures ms per tick with Dubs Performance Analyzer, and the mod's frame-path cases.

```bash
python tools/eralooks_test.py run perf eralooks-perf --mods perf
```

| Case | Scale | Budget |
| --- | --- | --- |
| `perf.frame-update` | `CoreBridge.Update` at 60 frames (one second) | under 1 ms |

Release check: `python tools/eralooks_test.py release-check`.

## Sandbox

Not a check, so no tier runs it: a colony to look at by hand, with one faction per era and wild and tame animals.

```bash
python tools/eralooks_test.py run eralooks-sandbox --keep-open
```

## Result recording

The harness writes `summary.txt` and `report.json` per run. Read the latest with `python tools/eralooks_test.py latest`. Record a result here only for a release or a notable finding.

## 2026-11-23 - Full tier after the Factions, Ideology and Animals updates

- Version/environment: 0.3.5, then the plain-animals fix; UI Rethemed Core, Factions and Ideology updated on 2026-11-23 and Animals on 2026-11-22, which left Animals without `UIRethemed.Animals.Theme`; RimWorld 1.7.5014 with Ideology and Biotech; default mod set, then the `perf` mod set.
- Actions: on 0.3.5, `run run-all`, then `run eralooks-screens eralooks-notifications --timeout 2400`, then `run perf eralooks-perf --mods perf`. After the fix, `run run-all` and `run eralooks-screens-medieval`.
- Expected: Factions' patched methods (`FactionRail.Row`, `FactionCentre.Settlements` and `Overview`, `DetailsPanel.Leader`, `FactionsApi`) still found; every behaviour check passes with no Era Looks errors; the Animals details header and icon boxes stay plain.
- Observed: on 0.3.5, run-all `20261123-120820` passed 10 checks, with `theme-copies-sync` skipped as no module keeps a palette object, and the faction shots in `eralooks-screens` (`20261123-120922`) showed each faction's pattern. But `medieval-animals.png` showed the cut-stone pattern on the details header band and portrait, because the plain-animals patch hung off the missing Animals `Theme`; `patches-applied` passed because it built its expectation from the same type. `eralooks-notifications` (`20261123-121109`) and `perf` (`20261123-121204`) passed; `perf.pattern-draw` (`20261123-121219`) errored for the same missing type, and `perf.frame-update` passed. After the fix (`PlainAnimals` with Core's plain pattern scope on 6 Animals draws, `Patches/Animals.xml` for the header band; `ThemeCopies`, `theme-copies-sync` and `perf.pattern-draw` removed), run-all `20261123-122242` passed all 10 checks, and in `eralooks-screens-medieval` (`20261123-122316`) the header band and portrait are plain while the title bar keeps the cut stone.
- Status: Passed.
- Follow-up: the log warns that a `DetailsPanel` needs `StaticConstructorOnStartup` for its `WorthTex` field; most likely Animals', which has a Worth card, for the LFS author. Released as 0.3.6 with Show each faction's era on by default. On the release build, run-all `20261123-122648` passed all 10 checks with no Era Looks errors; `eralooks-screens` (`20261123-122713`), `eralooks-notifications` (`20261123-122900`), `perf` (`20261123-122931`) and `eralooks-perf` (`20261123-122946`) passed. `release-check` passed except the known `About/Preview.png` size flag (1,071,933 bytes); the preview isn't re-sent on updates.

## 2026-11-22 - Full tier after the UI Rethemed - Quests update

- Version/environment: 0.3.4 with Quests removed from `ThemeCopies` and `perf.pattern-draw` timing Animals' `Theme.Pattern`; UI Rethemed - Quests updated on 2026-11-22 and has no `UIRethemed.Quests.Theme`; UI Rethemed Core 1.17.0; RimWorld 1.7 with Ideology and Biotech; default mod set, then the `perf` mod set.
- Actions: `run perf eralooks-perf --mods perf`, then `run run-all`, then `run eralooks-screens eralooks-notifications --timeout 2400`. Combining `run-all` with other batches in one command is refused, so run it on its own.
- Expected: every behaviour check and perf case passes, with no Era Looks errors; Quests shows the era look through Core.
- Observed: `perf` (`20261122-132816`) and `eralooks-perf` (`20261122-132832`) passed; the run before it failed because the DevTests DLL hadn't been rebuilt. run-all `20261122-133036` passed all 11 behaviour checks, with no error naming Era Looks; Animals is the only theme copy loaded. In `eralooks-screens` (`20261122-133059`), `medieval-quests.png` shows the lapis and gold palette and the cut-stone title banner, against the slate and green honeycomb in `default-quests.png`. `eralooks-notifications` (`20261122-133246`) passed.
- Status: Passed.
- Follow-up: released as 0.3.5. The version bump rebuilt the DLL, so `perf` (`20261122-133453`) and `eralooks-perf` (`20261122-133509`) were rerun on the release build and passed. `release-check` passed except the known `About/Preview.png` size flag (1,071,933 bytes); the preview isn't re-sent on updates.

## 2026-11-20 - Full tier after UI Rethemed - Architect 1.13.0

- Version/environment: 0.3.3 with Architect removed from `ThemeCopies` and `perf.pattern-draw` timing Quests' `Theme.Pattern`; UI Rethemed - Architect 1.13.0 updated on 2026-11-20 and has no `UIRethemed.Architect.Theme`; RimWorld 1.7 with Ideology and Biotech; default mod set, then the `perf` mod set.
- Actions: `run run-all`, then `run eralooks-screens eralooks-notifications --timeout 2400`, then `run perf eralooks-perf --mods perf`.
- Expected: every behaviour check and perf case passes, with no Era Looks errors; Architect shows the era look through Core.
- Observed: run-all `20261120-210805` passed all 11 behaviour checks, with no error naming Era Looks; the theme-copy modules loaded are Animals and Quests. In `eralooks-screens` (`20261120-210834`), `medieval-architect.png` shows the lapis and gold palette and the cut-stone title banner, against the slate and honeycomb in `default-architect.png`. `eralooks-notifications` (`20261120-211016`), `perf` (`20261120-211050`) and `eralooks-perf` (`20261120-211105`) passed.
- Status: Passed.
- Follow-up: released as 0.3.4. `release-check` passed except the known `About/Preview.png` size flag (1,071,933 bytes); the preview isn't re-sent on updates.

## 2026-11-19 - Full tier after UI Rethemed - Inspector Tabs 2.0.0

- Version/environment: 0.3.2 unchanged; UI Rethemed Core and Inspector Tabs 2.0.0 updated on 2026-11-19, which moved Inspector Tabs' defs into `UIRethemed.Core`; RimWorld 1.7 with Ideology and Biotech; default mod set, then the `perf` mod set.
- Actions: `run run-all`, then `run eralooks-screens eralooks-notifications --timeout 2400`, then `run perf eralooks-perf --mods perf`.
- Expected: every behaviour check and perf case passes, with no Era Looks errors; Inspector Tabs still shows the era look.
- Observed: run-all `20261119-150419` passed all 11 behaviour checks, with no error naming Era Looks. Inspector Tabs no longer has a `UIRethemed.InspectorTabs.Theme`, so the theme-copy modules loaded are now Architect, Animals and Quests (3 theme-copy patterns, no Inspector Tabs reads). It draws through Core: in `eralooks-screens` (`20261119-150512`) the medieval needs, health and bio tabs show the medieval panel colour (44,51,80) against the default (47,51,55), as on 2026-11-18. `eralooks-notifications` (`20261119-150653`), `perf` (`20261119-150743`) and `eralooks-perf` (`20261119-150758`) passed.
- Status: Passed.
- Follow-up: Inspector Tabs was then removed from `ThemeCopies`, along with the static-field colour redirect (`ReadCore`) that only it used, and the README, Steam description and About text updated. On that build (released as 0.3.3), run-all `20261119-172033` passed all 11 behaviour checks with Architect, Animals and Quests as the theme copies, and `perf` (`20261119-172850`) and `eralooks-perf` (`20261119-172905`) passed. `release-check` flags `About/Preview.png` at 1,071,933 bytes, over Steam's 1 MB limit; the preview isn't re-sent on updates, so it only matters if the preview is replaced.

## 2026-11-18 - Full tier for 0.3.2

- Version/environment: 0.3.2, with Colonist Card and Wildlife drawing through Core (UI Rethemed - Wildlife 1.3.0); RimWorld 1.7 with Ideology and Biotech; default mod set, then the `perf` mod set.
- Actions: `run run-all`, then `run eralooks-screens eralooks-notifications --timeout 2400`, then `run perf eralooks-perf --mods perf`.
- Expected: every behaviour check and perf case passes, with no Era Looks errors; Wildlife's details header plain in every look.
- Observed: run-all `20261118-113608` passed all 11 behaviour checks, with no error naming Era Looks; the theme-copy modules loaded are Architect, Animals, Inspector Tabs and Quests. `eralooks-screens` (`20261118-113634`) wrote 145 shots; in `medieval-wildlife.png` the Wildlife window shows the medieval palette and title bar pattern, with a plain details header. `eralooks-notifications` (`20261118-113816`), `perf` (`20261118-113855`) and `eralooks-perf` (`20261118-113911`) passed.
- Status: Passed. The screenshots are evidence only.
- Follow-up: none.

## 2026-11-17 - Full tier for 0.3.1

- Version/environment: 0.3.1; RimWorld 1.7 with Ideology and Biotech; default mod set, then the `perf` mod set.
- Actions: `run run-all`, then `run eralooks-screens eralooks-notifications --timeout 2400` (the launcher won't take run-all with other batches in one command), then `run perf eralooks-perf --mods perf`.
- Expected: every behaviour check and perf case passes, with no Era Looks errors; screenshots written for every look.
- Observed: run-all `20261117-170716` passed all 11 behaviour checks, with no error naming Era Looks. `eralooks-screens` (`20261117-170746`) wrote 145 shots and `eralooks-notifications` (`20261117-170928`) wrote 40, five per look; spot-checked shots show the letters, events, alerts and hover cards. `perf` (`20261117-171014`) and `eralooks-perf` (`20261117-171030`) passed, with `perf.frame-update` and `perf.pattern-draw` inside their budgets.
- Status: Passed. The screenshots are evidence only.
- Follow-up: none.

## 2026-11-17 - Quick tier after the tiered split

- Version/environment: 0.3.0 plus the `CoreBridge` load fix (`71ffb6a`); RimWorld 1.7 with Ideology and Biotech; default mod set.
- Actions: `run run-all`.
- Expected: all quick-tier cases pass, with no Era Looks errors.
- Observed: run `20261117-140733-run-all-s1-7d371044`. All 11 behaviour checks passed, with 1 logged error (the harness's deliberate diagnostic) and none naming Era Looks. No "Update threw" in `Player.log`, so the `CoreBridge` load fix holds, and the gene-icon errors are gone now that Biotech is loaded. All patches were in place: 6 theme-copy patterns, 128 status-colour transpilers, 298 Inspector Tabs reads, 11 animal draws, and the Factions rows and pages. 118 copied colours matched Core.
- Status: Passed.
- Follow-up: `UpdateErrors` has not yet seen an exception, because the fix removed the only known one. Its first real catch will confirm it.
