### KAR-557 — TALE S5-d: NPC names, hooks over people the player knows, and rumour lines (2026-12-12)

Work package S5-d of `docs/tale/plans/proposed/TALE-S5-SURFACING.md` (§3.4, §3.5c, §3.5d, §3.6),
with owner decision D4 (generated names).

**What was built.**
- **Names** (D4). `NpcNames.Of(seedKey, modelFile)`: derived from the NPC's seed key with its own
  `-name` stream, never saved. Women's and men's first names follow the model's `man_`/`woman_`
  prefix, and there is a surname list, all in code as for group names. The model pick moved to
  `NpcLooks.ModelFile`, the same draw as before (a test pins it), which the citizen factory and the
  name share. `TaleSpawnOperator.NameOf` is handed to `TaleManager.NameProvider`.
- **Where a name shows:** `npc.name` / `npc.first_name`. On first contact an NPC says its name ("I'm
  Mara.") in a conditional step before its `entry` chain, so offers and hearsay keep their place.
  It also shows in the dev overlay and the TALE pane's NPC detail. There is no name tag in play.
- **Hooks** (`HookDetector`, pure): H1 an unclaimed pool request at half its lifetime (S3's own
  types excluded), H2 a `PressureBook` record against a known NPC or a group with standing, H3 a
  group with standing at war (rival above `RivalTension`). "Known" is `TaleManager.KnowsForHook`:
  trust ≥ 0.30, a favour either way, or the group at the connected standing. The scan now carries the
  `hook` kind: on its subject when the subject is near, a group's hook on its nearest member.
- **`PlacePhrase`:** what the place is, the compass direction (+Z north, as the intercity stations
  have it) and a distance band.
- **Rumour lines:** `TaleManager.RumourFor` and `RumourChoice`, from Recognised on. A speaker tells a
  hook whose subject is in its group or whom it trusts ≥ 0.5; pressure comes first, and never its own
  trouble. Props `npc.rumour.*`, and nodes `rumour_pressure`/`_unclaimed`/`_war` in `tale.generic`,
  every role script and `tale.tag.routine`. They come right after the speaker's own offer.
- **Verb `test.tale.pressure <subject> [by <aggressor>] [tell <speaker>]`.** The speaker is an NPC
  ready to talk, with no offer, whose script tells rumours, and it is told by trust 0.5 in the
  subject. There are new selectors `known`, `told` (also for `test.tale.talkTo`) and `any:`.
- **Game script `tale-rumour.json`** (CI lane A): know the nearest NPC at 0.4, press it and tell
  the next one, standing Recognised, talk to the speaker; it says its name, then the rumour. The four
  scripts that talk to a first-contact NPC (food delivery, lift passenger, lift save, verbs smoke)
  now pass the introduction with one key press.
- **xUnit:** `HooksAndRumoursTests` (names per seed and model, the unchanged model draw,
  `PlacePhrase`, H1-H3 with declared groups, the hook in the scan, who knows of a hook, the
  rumour's order, `RumourFor` from Recognised) and the verb's parsing.

**Measured:** `tale-rumour` locally: "Word is some people are putting the squeeze on Pavel Quinn,
at the bar across town, north-east."

**Known and not fixed:** the place of an NPC's trouble is where its schedule puts it
(`CurrentLocationId`), which for a walking NPC can be far from where it stands now. A
`PressureRecord` does not keep where the pressure happened.
