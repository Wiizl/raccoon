# Raccoon Raid — Game Design Doc

Exported Nov 30, 2026. Live version: https://claude.ai/artifact/5TNtaty8hq6LjDQHPDCCJR

## Overview

Raccoon Raid is a top-down stealth extraction roguelite for Android: each night you raid a procedurally generated neighborhood for trash treasures and must get back to your den before sunrise, or lose your haul. Progress runs along a chapter map of numbered missions, and free Endless nights keep the open push-your-luck raid. "Raccoon Raid" is a working title.

**Pitch:** "One more house…" — a push-your-luck loop where greed is always tempting and every failure is the player's own choice.

**Pillars**

- **Greed vs. safety.** You only keep what you carry home. Every decision is risk against reward.
- **Sneaky and cozy.** Night mood, warm porch lights, funny animals and neighbors. Tense, never grim.
- **Endless through systems, not hand-made levels.** Seeded, chunk-based neighborhoods grouped into chapters, plus collections, produce the variety.
- **Ads as gifts.** Rewarded ads appear only at emotional peaks and are always opt-in.

| Attribute | Target |
| --- | --- |
| Platform | Android first (phones, landscape) |
| Session length | 3–5 min per night, 10–20 min per sitting |
| Audience | Casual to mid-core, 13+ |
| Business model | Free to play, rewarded ads + small IAP |
| View | Third-person 3D camera behind the raccoon; smooth low-poly, toon-shaded world and characters; gameplay logic on a 2D grid |

## Core loop

A night is a 3–5 minute raid that ends at the den; the only real decision, repeated all night, is whether to risk one more house.

**Two modes, one den.** Both use the same generator, rules and den. See `docs/LEVEL_GENERATION.md` for seeds, chapters and unlocks.

- **Missions (main progression).** A Candy Crush style chapter map of numbered levels: Suburbs 1–20, Campsite 21–40, and so on. Each mission is a fixed-seed map (the same for every player) with one goal, such as "haul 300 Scraps" or "find the golden fork", and earns 1–3 stars. Clearing a mission opens the next. New chapters, raccoons, perks and threats unlock by level number.
- **Endless nights (free raids).** A random seed in any chapter already reached, with no goal except greed: the open push-your-luck loop below. This is where players grind Scraps and Album items, so a player stuck on a hard mission can raid, upgrade and come back stronger.

```
Pick a neighborhood -> Sneak and search -> Head home?
   ^                        ^                 | no: one more house -> back to Sneak and search
   |                                          | yes
   |                                          v
   |                                  Home before sunrise?
   |                          yes /                     \ no
   |                    Haul kept                  Caught or sunrise
   |                        |      ^                     | rescue offer (if stake is big enough)
   |                        |      +--- ad watched --- Watch ad: keep haul
   |                        v                            | skipped: back to den, haul lost
   +-------------- Den (sell, upgrade, collect) <--------+
```

The den feeds the next night, so even a failed raid moves the player forward a little (XP toward den level, bounty progress).

**One night, step by step**

1. **Pick a night:** the next mission on the chapter map, or an Endless night in a reached chapter. Endless nights can carry a bounty ("find a golden fork").
2. **Enter** from the den entrance (storm drain) at the map edge. The sunrise timer starts: 3 min in early chapters, rising to 5 min.
3. **Raid:** sneak through yards, search containers, fill the backpack. Better loot sits in riskier spots.
4. **Decide:** head home now, or push on. The sky brightens visibly in the last 60 s; the HUD shows distance back to the den.
5. **Extract** by reaching the den or any extraction point before sunrise.
6. **Den:** sell junk for Scraps, add new items to the Trash Album, buy upgrades, then start the next night.

**Push-your-luck rules**

- Only items carried home count. Nothing is banked mid-run.
- Loot value rises the deeper you go from the den (distance multiplier).
- Threat density also rises with depth and with time: later in the night means more patrols.
- Failing loses the haul, never upgrades or Album entries. Losses sting but never set long-term progress back.

## Controls and raccoon mechanics

Landscape, two thumbs: the left thumb moves with an always-visible movement pad, the right thumb presses on-screen buttons (Sneak and Sprint now; a context button for search, hide and climb comes with those mechanics).

| Mechanic | How it works | Notes |
| --- | --- | --- |
| Move | Movement pad; any push moves at full speed | Running is loud (a noise pulse of radius 3 tiles once a second) |
| Sneak | Sneak button toggles slow, nearly silent movement | Default stealth tool (noise radius 0.9 tiles); also harder to spot |
| Sprint | Hold the Sprint button for a burst of speed (3.8 vs 2.5 tiles/s) | Very loud (noise radius 4.5 tiles) and easier to spot; overrides sneak while held |
| Search | Hold context button near a container for 0.5–2 s | Bins, bags, dumpsters, coolers, BBQs; shows a progress ring |
| Grab | Item lands in backpack if a slot is free | Full backpack: swap or drop prompt |
| Hide | Stand in a bush, under a car or inside a bin | Breaks line of sight; dogs can still smell you up close |
| Climb | Tap context button at fences, gutters, trees | Shortcuts and rooftop routes; climbing is noisy |
| Throw | Throw a junk item to make noise elsewhere | Distracts guards; costs a backpack item |

**Backpack.** Starts with 6 slots. Items have size 1–3 (a bottle cap is 1, a half pizza is 3). Weight slows movement slightly when the bag is over 75% full.

**Noise.** Every action emits a noise circle. Guards inside the circle become suspicious, then alert. Noise is the main stealth variable alongside light.

## Threats and stealth

Threats share one alert model so each new enemy is mostly data: **Unaware → Suspicious ("?") → Alert ("!") → Chase**, decaying back to Unaware after a few seconds without contact.

| Threat | District | Senses | On alert |
| --- | --- | --- | --- |
| Porch light | All | Motion sensor cone | Lights up the yard; nearby guards turn Suspicious |
| Yard dog | Suburbs | Vision cone + smell radius, chained or free | Barks (huge noise), chases if unchained |
| Sleepy neighbor | Suburbs | Wakes on noise near the house | Opens door, shines flashlight cone |
| Sprinklers | Suburbs | Timed, no senses | Soaks you: slow for 5 s |
| Cat | Downtown | Wide vision, fast | Doesn't attack; yowls and wakes dogs |
| Security camera | Downtown, mall | Sweeping cone | Calls a guard to the spot |
| Garbage truck | All (late night) | Timed route | Empties bins it passes: loot gone |
| Animal control | All, late night | Patrols streets | Catch = lose the run's haul (see Core loop) |

**Chase sequence.** When a free dog or animal control reaches Chase, the camera pulls back and the run briefly becomes a side-on escape: dash, jump fences, duck under cars for 8–15 s. Reaching a hiding spot or breaking line of sight ends the chase. This is where the runner idea lives.

**Getting caught.** The penalty scales with what is at stake, so the rescue ad is most tempting exactly when the player has the most to lose.

- **Dog bite or neighbor:** drop 1–2 random items and get pushed back; the run continues.
- **Animal control:** the night ends and part of the haul is lost. Draft rule: share lost = 25% + 50% × bag fullness + 25% × night progress, capped at 100%.

| Situation | Bag fullness | Night progress | Haul lost |
| --- | --- | --- | --- |
| Early slip-up | 25% | 20% | about 43% |
| Mid-night | 60% | 50% | about 68% |
| Greedy at dawn | 100% | 90% | about 98% |

- **Rescue ad prompt names the exact stake** ("Lose 9 items worth 640 Scraps?"), so the value of watching is concrete.
- **No prompt for small losses** (under about 3 items or 100 Scraps). The loss simply applies, which saves the daily ad cap for high-stakes moments.

**Config.** All penalty numbers live in `Data/balance/caught_penalty.json`, loaded at startup, so they can be tuned without recompiling. Values below are the draft defaults; districts may override them.

```json
{
  "animalControl": {
    "baseLossShare": 0.25,
    "bagFullnessWeight": 0.50,
    "nightProgressWeight": 0.25,
    "maxLossShare": 1.0,
    "minLossShare": 0.0
  },
  "minorCatch": {
    "itemsDroppedMin": 1,
    "itemsDroppedMax": 2
  },
  "rescueAd": {
    "enabled": true,
    "minItemsAtStake": 3,
    "minScrapsAtStake": 100
  },
  "districtOverrides": {}
}
```

## Level generation

Neighborhoods are generated from a seed on a street grid: a main street crossed by one north-south street (two on long streets) with crosswalks at the intersections, lots along the streets in blocks between the crossings, a generated house on each lot, then yards decorated by seeded randomness. Houses are planned room by room (see **Houses** below), so variety comes from rules rather than hand-made pieces. Hand-designed chunks remain an option for special lots (a corner shop, a park). Details, determinism rules and config: `docs/LEVEL_GENERATION.md`.

**Houses.** Single floor for gameplay (one 2D grid for pathfinding and detection). About a third of houses get a cosmetic second storey on the main wing (walls, windows and a raised roof; no stairs, nothing up there) so the street's rooflines vary; it fades with the roof. Every house has a living room, kitchen, bathroom and at least one bedroom; some add a garage with a driveway, a storage room or extra bedrooms as wings, which gives L, T and U shaped footprints. Walls stand on tile edges; rooms connect through doorways. Each house has a front and a back door, and one of them may be locked (more often later in a chapter). Doors are real panels: an unlocked door swings open when the raccoon walks into it and shuts again behind it; pushing against a locked door (or a garage door) rattles it and shows a padlock. Some houses later in a chapter are *locked up* (every outer door locked, at most a quarter of a street): they hold better loot and need lockpicks, bought or found. Outer walls come in different materials: wooden planks, brick, concrete and stucco. Each lot also rolls its fence: wooden boards (the most common), black metal bars, a low brick wall or chain-link. All four block walking the same way; metal bars and chain-link are see-through, the brick wall is not (for guard and dog sight lines once those exist). Interiors are part of the same world, not separate scenes: the raccoon walks in through an unlocked door and the roof fades, so a chase can carry on through the door. Walls never fade: a house is explored room by room. Indoors the camera stays inside the raccoon's room and looks down from just above the wall tops; every other room is covered by a dark lid until the raccoon walks in (a glimpse through a doorway is all you get).

**Fuse boxes.** About 40% of houses have a fuse box low on the outside of the back wall, away from the doors and below the windows (placed from the level seed on its own fork, so the rest of the map doesn't change). Next to one, the context button shows a lightning bolt; holding it for 1.6 s cuts the wires (a progress ring fills; the raccoon holds still). The box's door hangs open, the snapped cables spark, the snap makes a noise (2.2 tiles) and the house has no power for the rest of the night. Later: cutting needs wire cutters (a tool bought or found), and a house without power can't switch on its lights, so the owner stays in the dark.

**Streaming.** Only the scenery near the raccoon is built and drawn: the level is split into 16×16-tile sectors that load within about 34 tiles and unload beyond 46. NPCs far from the raccoon will sleep the same way.

**Sky.** Each level has a moon with a soft glow, low over one end of the street (low enough to sit fully in view). Its phase (crescent, quarter, gibbous or full) and place come from the level seed.

**Beyond the map.** The level never ends in empty space: past each end the street carries on to striped "road closed" barriers, and more houses, fences and trees stand all around and sink into the night fog. This backdrop is looks only (no rooms, no collision; the map edge is solid) and costs about 10k triangles.

**Generation steps (seeded, deterministic):**

1. **Street grid.** Pick a layout template for the district (e.g. 3×3 blocks, a cul-de-sac, a main street with alleys). Streets and sidewalks are fixed tiles.
2. **Lots.** Each block is split into lots of standard sizes (1×1, 2×1, 2×2 lot units).
3. **Chunk placement.** Fill each lot with a chunk of matching size and tags, weighted by district and difficulty. No identical chunk twice in a row.
4. **Den and exits.** Place the den entrance (storm drain) at a map edge. Optionally add a second extraction point (sewer grate) deeper in the map.
5. **Spawn sockets.** Each chunk defines sockets: container slots, guard slots, light slots, prop slots. Roll which sockets are active based on difficulty.
6. **Loot roll.** Fill active containers from the district's loot table. Place the bounty item (if any) in a high-risk socket.
7. **Validation.** Flood-fill to confirm the den reaches every container and the bounty. Reroll the chunk if not.

**Chunk format.** A tilemap (Tiled .tmx or a simple JSON grid) with layers: ground, walls/collision, decoration, plus object layers for sockets and patrol paths. Each chunk carries tags: size, district, difficulty 1–5, entrances (N/E/S/W).

**Starter chunk catalog (suburbs, ~15 for MVP):**

| Chunk | Size | Highlights |
| --- | --- | --- |
| Small house, front yard | 1×1 | 1–2 bins, porch light |
| House with fenced backyard | 1×2 | Dog slot, BBQ, climbable fence |
| House with pool | 2×2 | Sprinklers, cooler, open sightlines |
| Corner shop + back alley | 2×1 | Dumpster jackpot, camera slot |
| Garage driveway | 1×1 | Car to hide under, recycling bins |
| Small park | 2×2 | Bushes, picnic bins, low risk |
| Overgrown empty lot | 1×1 | Many hiding spots, little loot |
| Duplex | 2×1 | Two neighbors, two porch lights |
| Construction site | 2×2 | Climbing routes, rare tools |
| Rooftop-access house | 1×1 | Gutter climb to a rooftop stash |

Each chunk should get 2–3 visual variants (paint, fence type, props) so it reads as new even when the layout repeats.

**Seeds.** Every map is generated from a seed, so one seed always gives the same map. Mission seeds are derived from the chapter and mission number (level 37 is the same everywhere); Endless nights use a random seed. Determinism rules and the config format are in `docs/LEVEL_GENERATION.md`.

## Progression and endless content

Long-term play comes from five layered systems; any one of them can be extended with data, not new code.

**Currencies**

- **Scraps** (soft): from selling junk at the den. Spent on upgrades.
- **Shinies** (hard): rare finds, daily rewards, IAP. Spent on cosmetics, gang recruits, convenience.
- **Items** themselves: kept for collections, crafting or bounties.

**1. Den upgrades.** The den is a visible, growing home base (a storm drain that becomes a cozy hideout).

| Upgrade | Effect | Levels |
| --- | --- | --- |
| Bigger backpack | +1 slot per level | 6 → 12 |
| Soft paws | Smaller noise radius | 5 |
| Night owl | +10 s before sunrise per level | 5 |
| Sharp nose | Shows nearby container rarity | 3 |
| Junk workshop | Unlocks crafting gadgets (smoke bomb, dog treat, flashlight jammer) | 4 |

**2. Raccoon gang.** Recruit raccoons with one perk each and pick one per night. Later: bring a partner who follows you and carries extra loot.

- Bandit (base): balanced.
- Chonk: +3 slots, louder.
- Whisper: quieter, smaller bag.
- Zoom: faster, shorter searching patience.
- Grandpa: sees the sunrise timer in advance, slow.

**3. Chapters (districts).** Each chapter is a district with 15–25 missions. Finishing a chapter's missions unlocks the next one, which adds new chunks, threats and loot tables. After the last chapter, chapters return as harder remixes, so the mission map never ends:

1. Suburbs (dogs, porch lights, sprinklers)
2. Downtown restaurant row (cats, cameras, dumpster jackpots)
3. Campsite (rangers, bears as "boss" threat, coolers)
4. University campus (security patrols, vending machines)
5. Mall loading docks (cameras, guards, rare electronics)
6. Harbor (fish crates, forklifts, seagulls that steal)

**4. Trash Album.** Collect 300+ items in themed sets of 6–10 (Junk Food, Lost Toys, Shiny Things, Holiday Leftovers). Completing a set gives a permanent perk or cosmetic. Rarity tiers: common, uncommon, rare, legendary.

**5. Live content.**

- **Bounties:** 3 rotating requests from neighborhood animals ("the crows want 5 shiny things").
- **Weekend events:** Halloween candy night, Christmas wrapping-paper night, BBQ-season weekend.
- **Seasons (later):** 6-week pass with cosmetics and a themed district remix.

## Monetization

Revenue comes mainly from opt-in rewarded ads placed at emotional peaks, with small IAP on top. No forced interstitials during play.

**Rewarded ad placements**

| Placement | Trigger moment | Reward | Cap |
| --- | --- | --- | --- |
| Extend the night | Sunrise timer hits 10 s | +60 s of darkness | 1 per night |
| Escape animal control | Caught, haul about to be lost | Keep the haul, return to den | 1 per night |
| Double haul | Results screen at the den | ×2 Scraps from tonight | 1 per night |
| Head start | Before a night | +2 backpack slots or "dog asleep" perk | 3 per day |
| Free shiny | Den mailbox | Small Shinies amount | 3 per day |
| Retry bounty | Bounty failed | Same bounty, new seed | 2 per day |

Total daily cap: about 12 rewarded ads per player. The button always shows the reward before the ad ("▶ +60 s") and greys out when no ad is loaded.

**IAP catalog (EUR, starting points)**

| Item | Price | Type |
| --- | --- | --- |
| Starter pack (Chonk + 200 Shinies) | 1.99 | One-time, shown after night 3 |
| Remove forced ads + 1 bonus slot | 3.99 | Non-consumable (rewarded ads stay) |
| Shinies packs | 0.99–9.99 | Consumable |
| Cosmetic hats and masks | 0.99–2.99 | Non-consumable |
| Season pass | 4.99 | Per season (later) |

**Rules**

- Every reward must be worth roughly 5–10 minutes of play, or players stop watching.
- Nothing in IAP is required to see all content.
- GDPR consent (UMP) shown before any ad request; non-personalized ads if declined.

## Tech and art direction

Recommended stack: **MonoGame (C#, .NET for Android) in Visual Studio**, a smooth low-poly, toon-shaded 3D world rendered over 2D grid-based gameplay. Decided: MonoGame.

**3D approach: 3D look, 2D logic.** Everything is rendered in real 3D (smooth low-poly houses, props and raccoon with toon shading and dark outlines, and a third-person camera behind the raccoon that swings round as it runs and can be turned by dragging). All gameplay runs on the flat ground plane: tile grid, collision, vision cones, noise circles and pathfinding are 2D math on X/Z. This keeps the code as simple as a 2D game while the screen looks 3D.

- **Models.** Simple ones are generated in code from primitives (walls, fences, bins are boxes; bushes and tree crowns are rounded blobs). Hand-made ones come from Blender or AI 3D generators, exported as .obj or glTF, kept low-poly.
- **Raccoon animation without rigging.** Split the model into parts (body, head, arms, legs, tail segments, scarf) and animate them in code: leg swing, tail wag with a sine wave, body bob. The look follows the reference sprite sheet: chibi proportions, black mask, red scarf, boots and gloves.
- **Chunks stay the same.** A chunk's Tiled layout maps each tile to a low-poly block or prop model, so generation from the Level generation section is unchanged.
- **Performance.** Bake each chunk's static props into one mesh with toon shading in its vertex colors at load time. A whole neighborhood is then a few dozen draw calls, fine for mid-range Android phones.

**Stack**

| Need | Choice |
| --- | --- |
| Engine/framework | MonoGame 3.8+ (DesktopGL for fast iteration on PC, Android target for device builds) |
| Tilemaps | Tiled editor (.tmx) for chunk layouts; each tile maps to a low-poly block or prop model |
| Collision | Grid-based tile collision + AABB; no physics engine needed |
| Pathfinding | A* on the tile grid for guards; patrol paths from chunk object layers |
| Lighting | Custom HLSL effect: dark blue ambient, a handful of point lights (porch lights, street lamps), spot cones for flashlights, toon ramp with outlines |
| Ads | Google Mobile Ads SDK via .NET for Android bindings + UMP consent |
| IAP | Google Play Billing via Plugin.InAppBilling or the billing bindings |
| Save | Local JSON in app storage; cloud save later |

**Code architecture (suggested modules)**

- `Core/` — game loop, scene manager, input (virtual joystick + context button), camera.
- `World/` — chunk loader, neighborhood generator (seeded), tilemap renderer, lighting.
- `Actors/` — raccoon controller, guard base class with the shared alert state machine, concrete threats as data-driven configs.
- `Gameplay/` — backpack, containers and loot tables, sunrise timer, noise system, chase mode.
- `Meta/` — den, upgrades, gang, Trash Album, currencies, bounties, chapter progression and unlocks.
- `Services/` — ads, billing, analytics, save. Each behind an interface with a fake implementation for PC builds.
- `Data/` — JSON for items, loot tables, upgrades, threats, chapters, unlocks. Designers tweak numbers without recompiling.

**Art direction**

- Smooth low-poly 3D with toon shading and dark outlines, seen from a third-person camera behind the raccoon. Roofs and tree crowns that come between the camera and the raccoon fade out so it is never hidden.
- Night palette: deep blues and purples, warm yellow light pools, a slowly rising pink-orange tint as sunrise approaches.
- Placeholder art: shapes generated in code, or Kenney low-poly city-kit 3D packs (CC0). Final art: self-made (Blender) and AI-generated low-poly models, no commissions, kept consistent with one shared palette and the same toon shading.
- Juice: soft drop shadows, squash-and-stretch on the raccoon, item pop-ups with rarity colors, screen-edge glow when a guard is alert.

## MVP scope and milestones

The MVP proves one thing: is a single suburbs night fun with placeholder art? Target about 3 weeks for the playable loop, then about 3 more to a soft-launch build.

**In MVP:** one district (suburbs), ~15 chunks, raccoon movement + search + hide, backpack, two threats (dog, porch light), sunrise timer, den with 3 upgrades, Trash Album with 2 sets, the "Extend the night" and "Double haul" rewarded ads.

**Out of MVP:** gang, other districts, chase mode, crafting, events, season pass, cloud save.

**Milestones (sequential)**

1. **Week 1 — Movement prototype.** MonoGame project for PC + Android, virtual joystick, raccoon on one hand-made test chunk, camera, tile collision.
2. **Week 2 — Raid loop.** Containers, loot tables, backpack, sunrise timer, den extraction, results screen.
3. **Week 3 — Stealth + generation.** Noise and light, dog + porch light on the alert state machine, chunk loader and seeded neighborhood generator with 5 chunks. **Fun check: play 20 nights. Continue only if "one more night" happens naturally.**
4. **Weeks 4–5 — Content and meta.** 15 chunks, 3 den upgrades, Trash Album, save system, darkness/lighting pass.
5. **Week 6 — Monetization and release prep.** AdMob rewarded ads + UMP consent, Play Billing for the starter pack, analytics events, internal testing track on Google Play.

**Decisions (formerly open questions)**

- [x] Portrait or landscape? Decided: landscape. Two-thumb controls feel more natural, and the wider view shows more of the neighborhood.
- [x] MonoGame or Godot? Decided: MonoGame.
- [x] How harsh is the animal control penalty? A scaling rule is drafted in Threats and stealth; tune its weights during the week-3 fun check.
- [x] Final art source? Decided: AI-generated and self-made low-poly models, no commissions.
- [x] Hand-made levels, numbered levels or free raids? Decided: numbered missions on a chapter map as the main progression, plus free Endless nights. A shared-seed Daily Raid is dropped for now to keep scope down.
