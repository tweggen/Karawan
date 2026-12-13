### KAR-570: the knockout screen is see-through and names what knocked the player out (2026-12-13)

**Why:** the owner was knocked out three times in a row on foot and could not tell by what. The
knockout overlay (`KnockoutModule`, S4b B-b) covered the whole screen at 0xee000000, almost black,
and said only "You were knocked out."

**What:**
- The overlay is a band across the screen (y 150-234, fill 0x99000000); the scene stays visible.
- Under the headline, the last hit: "Last hit: a punch from a drifter of Rusted Syndicate.", or the
  ship's last contact (a car, a pedestrian, a wall or the ground). Without a noted hit it says
  "Your health had already run out." - the case of a save whose health was already 0.
- Each damage site notes itself (`KnockoutModule.NoteHit`): `ConfrontBehavior._strike` with the
  NPC's id, role and group; `DriveCarCollisionsController._decreaseHealth` with the contact's kind.
  The text is pure (`engine.tale.KnockoutCause`, 6 xUnit cases); the knockout is traced (TaleEntity)
  with the NPC id.
- `player.knockedOut` keeps its code (`walk`/`ship`).

**Found, not changed:** on foot the only damage is an NPC punch (100 per strike, reach 1.6 m, 60°
either side); the parked ship's contacts do not count (`HoverModule` and its
`DriveCarCollisionsController` are deactivated while walking). In the ship every *new* contact
costs 14 (wall, ground), 17 (car) or 2 (pedestrian), so scraping along a building adds up fast
against the 300 health a knocked-out player gets up with - an owner decision, not tuned here.
