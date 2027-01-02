# Astra for R.E.P.O.

A game integration for Astra on the [Astra Unity foundation](https://github.com/mihailinl/astra-bepinex): Astra comes along on the extraction.

## What she does

- She walks with **your** player through the level, sized to your player, drawn into the camera you
  look through. Only you see her: she is not a body in the game, monsters do not see her, and nothing
  touches her.
- Her animation set gets raw facts every frame (see below).
- With **Astra Link** (when Astra started the game with it, and only what you switched on for the
  game), her AI can:
  - ask her to wait, come or look at you, the nearest known valuable, the cart or the extraction point;
  - tell you how the level goes (`haul_status`: the extraction goal, what is in its zone and in carts,
    the loot still lying loose), what lies near you (`valuables_nearby`), what you hold or look at
    (`what_is_this`: its worth now and when found, its size and how fragile it is) and where the
    extraction point, the cart or the nearest valuable is (`where_is`);
  - hear when you are hurt, die or come back, and when an extraction point reaches its goal.
- **When you ask, in a game you play alone** (single player, or a lobby you host with nobody else in
  it), she also works in the game:
  - `cart`: she pushes the cart by its handle, behind you wherever you go, to you, or into the
    extraction zone, and lets go of it when you say so or take it yourself;
  - `collect`: she carries the loot near you (or near the cart) into the cart, one by one;
  - `carry`: she carries the valuable you hold or look at into the cart, the extraction zone or to you;
  - `help_lift`: she takes the other side of the heavy thing you hold (a valuable or not) with her
    beam, so it weighs half as much to each of you, and lets go when you do.

  She moves things with forces, at a player's pace, gently (slower with what breaks easily): nothing
  is teleported, nothing is made unbreakable, and she lifts only what your own grab could. With
  another player in the game these tools are refused (`not_alone`), and her work stops at once.
- She notices a monster within 10 m of her that nothing hides from her, says where it is in a few ready
  words over her head (no AI, no voice), and keeps by you until it is gone: what she carried she sets
  down, the cart she lets go of, and then she goes on with it. Once per monster, at most one warning in
  20 seconds. What is behind a wall, and the monster nobody can see, she does not know of. Her AI can
  tell what she sees (`monsters_nearby`).
- She knows only the valuables someone has found (what shows on your map) and the ones she has seen
  herself, near her, in her line of sight: never what nobody has seen.
- On her way she goes round a cart or another thing the physics moves (the level's own paths leave
  them out), by its shorter side; a thing lying right behind a cart she takes from beside it. She
  walks into the truck and out of it at its door.
- She stops as a person does, never dead in her tracks: walking up to you she slows into a stop a
  little way off, told to wait she halts in her stride, and when her own walk back hands her to the
  ordinary follow (or the other way round) she carries on in the step she is in.

The table that declares all of it is `[integration.link]` in `astra-gi.toml`, with its schemas and her
skill in `astra/`; `RepoLink.cs` answers it. The only change to the game's own code is one Harmony
prefix: while she pushes a cart, `PhysGrabCart.AutoTurnOff` does not switch it off (so it rolls as
in a player's hands); it lapses a quarter of a second after she lets go.

## Parameters it sends

| parameter | type | meaning |
|---|---|---|
| `speed`, `airborne` | float, bool | measured by the Astra foundation in every game |
| `crouching`, `crawling` | bool | you crouch, you crawl |
| `sliding`, `tumbling`, `sprinting` | bool | you slide, tumble, sprint |
| `pushing_cart` | bool | she pushes a cart by its handle |
| `carrying` | bool | she carries a valuable |

## Install with Astra

Paste this repository's address into Astra's **Games** tab:

```
https://github.com/mihailinl/astra-repo
```

Astra fetches the latest release's `astra-gi.zip`, installs it into a profile of its own and
launches R.E.P.O. with it when you press Play. Integrations are not reviewed by Astra and are
always shown as **Experimental**.

## Build

```bash
bash tools/fetch.sh           # once: the pinned Astra SDK into nuget-local/, the foundation into foundation/
dotnet build -c Release       # → bin/Release/netstandard2.1/AstraRepo.dll and astra-item.json
bash tools/make-astra-gi.sh   # → astra-gi.zip, what a release carries
```

With the build somewhere else (`dotnet build -c Release -p:BaseOutputPath=<dir>/bin/`), pass
`ASTRA_BUILD_DIR=<dir>/bin/Release/netstandard2.1` to `make-astra-gi.sh`.

No game folder and no publicizer needed: every game type (the player, the round, the loot, the
carts, including the internal fields R.E.P.O. keeps on them) is reached by NAME at run time through
the Astra SDK's `Astra.Sdk.GameType`, never compiled against: this builds from public packages alone
(the Astra SDK, `BepInEx.Core`, `UnityEngine.Modules`), in CI too. Commit `packages.lock.json`: CI
restores exactly those packages. R.E.P.O. runs on Unity 6 and this compiles against Unity 2021's
API: never name a member Unity 6 renamed (`Rigidbody.velocity` is `linearVelocity` there).

A tagged push (`v*`) builds `astra-gi.zip` into a DRAFT GitHub release through
`.github/workflows/release.yml`; publish it by hand once the catalogue has pinned its digest.

## Tests

What the plugin decides without the game (`TruckLaw.cs`: the truck at its door) is played without Unity:

```bash
dotnet test tests/AstraRepo.Tests
```

## Check the game's names

Every type and member this plugin reads from R.E.P.O. is listed in `members.tsv`. After every
R.E.P.O. update, check them against the installed game (metadata only, nothing is run):

```bash
dotnet run --project ../astra-bepinex/tools/check-game-members -- check "<R.E.P.O.>/REPO_Data/Managed" members.tsv
```

In the game, the plugin also logs once, at the first level, every name this build lacks.

## Check Astra Link

`tools/check-link.py <AstraPlugins>` checks the declaration (`[integration.link]` and `astra/`) against
the spec's own schemas, and that every name the plugin can hand the AI is in its enum.
`tools/MockLink` stands in for Astra's Link socket: it writes a link file into the game's profile,
grants everything and prints what the game sends, and you call the tools from its console
(`call cart action=follow`, `call carry to=cart`, `call stop_work`). A Play from Astra without a Link
removes any link file in the profile, so: press Play in Astra once (it writes the bridge's port and
token into the profile), close the game, start MockLink, then start the game from Steam with the
`[launch]` arguments of `astra-gi.toml`:

```bash
dotnet run --project tools/MockLink -- [--profile <the game's Astra profile>] [--grant all|none] [--force]
"<Steam>/steam.exe" -applaunch 3241660 --doorstop-enabled true \
  --doorstop-target-assembly "<the game's Astra profile>/BepInEx/core/BepInEx.Preloader.dll"
```

## Known issues

- After a level ends, in the truck, she sometimes falls and is put back beside you in her puff of
  smoke (seen twice). The cause is not known yet.
- With no way round a cart (in a narrow passage, against a wall) she goes through it. Following you,
  she can still walk into a cart she is already against.

## Rules of the road

- Send raw facts (`climbing = true`), never animation names for movement: her animation set decides
  what a fact looks like, and a pack author can change it without touching code.
- Never touch rendering, the socket or the frame ring. The foundation owns them; if you need
  something from them, open an issue on the foundation.
- Single-player and co-op games without anti-cheat only.

License: MIT.
