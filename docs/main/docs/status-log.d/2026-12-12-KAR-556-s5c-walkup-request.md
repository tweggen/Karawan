### KAR-556 — TALE S5-c: an NPC who knows the player walks up with its request (2026-12-12)

Work package S5-c of `docs/tale/plans/proposed/TALE-S5-SURFACING.md` (§3.3, §3.5b, §3.6), with
owner decision D3 (rate).

**What was built.**
- **One driver, one more reason.** The approach driver (`TaleModule._lookForGrudges`) gives an NPC
  with no other reason the code `ApproachCode.Ask` when `TaleManager.MayAsk` holds;
  `ApproachChooser` ranks it last (after grudge, racket fight, racket offer), the nearest within
  25 m, with no fighter preference.
- **`AskRules.MayAsk`** (pure, `WalkUpAsk.cs`): the NPC's request is surfaced; the level is
  Recognised or higher; the NPC knows the player (`Trust[-1]` ≥ 0.30) or the request is trust-gated
  and the level Connected; no request quest; the rate book allows it.
- **`WalkUpRateBook`** (`TaleManager.WalkUps`, in memory, cleared on load), owner D3: one
  unsolicited walk-up per 2 game hours, the same NPC once a game day. The racket's offer is stamped
  too, so it counts for the 2 hours.
- **`RequestOfferPurpose`**: no script of its own, so the walk-up opens the NPC's own script with
  its offer props, as "E to talk" does. It stamps the book when the walk-up starts. Declining is
  declining the request (the existing cooldown, `favour_refused` for a trust-gated one).
- **The surfaced set is chosen again when the standing level changes**: the mix is the level's.
  Without it an NPC the player came to know stayed latent behind three strangers surfaced earlier.
- **Test verbs:** `test.tale.know <selector> <trust>` (through `ApplyPlayerTrust`, the delta from
  the current value; a stranger counts from 0.15) and `test.player.walkNear <selector> <metres>`
  (walks in, KAR-538, without talking). Both take the selector `need`: the NPC `test.tale.need`
  picked last.
- **Game script `tale-ask.json`** (CI lane B): need, know at 0.4, the player walks in to 10 m,
  `test.player.standing recognised`; the NPC walks up, its offer line opens, the player accepts and
  the request quest starts.
- **xUnit:** `WalkUpAskTests` (the rule, the rate book, the chooser, the level change re-choosing,
  `MayAsk` without a surfaced request) and the verbs' parsing.

**Measured:** locally the walk-up started 1 s after the level change in each of 5 runs of
`tale-ask`.

**Not done here:** hooks, names and rumours (S5-d, KAR-557).
