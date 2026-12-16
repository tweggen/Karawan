### KAR-583: police uniforms are worn by police officers only (2026-12-16)

**Why:** in play, an NPC in a police uniform hit back twice and then ran. It was a hustler or a
drifter: the roles that fight back name no models, so they drew from
`NpcLooks.DefaultModels`, which held `man_police_Rig.fbx` and `woman_police_Rig.fbx`. The real
Police Officer role (`authority`) never fights back. Owner: police rigs on officers only, kept
simple. This is W0 of the combat plan, `docs/tale/plans/proposed/TALE-FIGHT-STRATEGIES.md`.

**Change** (`JoyceCode/engine/tale/NpcNames.cs`):
- `DefaultModels` no longer holds the police rigs. `PoliceModels` and `IsPoliceUniform` name them.
- The default draw is still made over the old twelve-model pool.
- A draw that lands on a uniform is given a model of the same sex from `DefaultModels`, chosen by
  the rest of that same draw.

**Why that way, not just a smaller pool:** shrinking the pool would have given a different
model to almost every NPC that uses it. A first name follows the model's sex (`NpcNames.Of`), so
some NPCs would also have been renamed. Now only the NPCs that drew a uniform change model, and
every NPC keeps its name.

**Tests:** `NpcUniformTests`:
- the default pool has no uniform;
- over 20,000 NPC keys, no default draw is a uniform;
- an NPC that did not draw a uniform keeps its model, and one that did keeps its sex and its name;
- over `nogame.roles.json`, only `authority` names a uniform, and no role without models draws
  one.
