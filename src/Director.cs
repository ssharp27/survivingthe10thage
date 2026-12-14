using Godot;

/// <summary>
/// Horde director: budget-curve spawning of the horde around the camera, ramping inside the
/// CURRENT beat leg and gated by the horde tier the beat table set. One PLAY state covers
/// horde AND boss marches now, so the march only holds during camp / death / victory.
/// </summary>
public partial class Director : Godot.Node2D
{
    // ---------- horde director: budget-curve spawning around the camera ----------
    float _spawnTimer = 4.0f;
    // VS-authentic on-screen cap: horde scale (long rest) multiplies this too, so a
    // long rest spawns MORE live bodies, not just faster ones (user rule)
    const int MAX_LIVE = 40;

    // ROUND-44 HANDPLAY (2026-12-09 user: "have the game cap at a certain number of live
    // enemies (roughly 250 for now, and I plan to do a performance pass later)"): MAX_LIVE
    // gates ONLY the budgeted lane - RegisterHordeBody bodies (bonus swarm, ring bands,
    // charging packs) never enter GetLiveEnemies, so a Lv115 event stacked ~60 bodies on
    // top of the ~200 budgeted cap (seat: ~283 live). LIVE_BODY_CAP is the ceiling over
    // EVERY lane, counting real scene bodies; the ROUND-38 parked sentinels (X < -8000)
    // stand off-screen and do not count.
    const int LIVE_BODY_CAP = 250; // user number (2026-12-09)

    // ROUND 59: how much of the ceiling the ORDINARY cadence keeps free for the bonus lanes (ring waves,
    // charging packs, bonus swarms). Without this the budgeted term outgrew 250 deep in a run, HordeRoom
    // returned 0 and every bonus style clamped to nothing - the field pinned and the events read as free
    // pressure that never arrived. The ceiling above is still never exceeded. Assistant pick - retunable.
    const int BONUS_HEADROOM = 40;

    // ROUND 59 ring wave: named so the volley math and the open band can never drift apart (the old code
    // read a POST-decremented counter, which inverted the bands)
    const int RING_VOLLEY_BANDS = 2;
    const double RING_BAND_STEP = 90.0; // px each closing band steps in from the frame edge (assistant pick)

    // ROUND 59 OGRE WEIGHT: odds that a bonus-lane brute pick (a pool slot in a swarm body, or a whole
    // ring band family) answers a tier-3 body instead. The pool gives ogre + ogre2 two slots of pn, so a
    // tier-4 swarm/volley read ~17% brutes at 660/440 HP against the ordinary lane's 5% per roll (OGRE_CH);
    // 0.70 lands brute entry near that ordinary cadence. Assistant odds - retunable.
    const float BONUS_OGRE_DEMOTE_CH = 0.70f;
    // one hobgoblin per ten goblins spawned (user rule); counts real spawns only,
    // rolls rejected by the near-party guard burn the timer but not this counter
    int _goblinsSinceHob = 0;
    // ROUND-32 bonus-horde styles (user 2026-12-06 asked for both new styles): bonus events
    // cycle swarm -> ring wave -> charging pack, and the ring wave's +10 s tiered volleys
    // (USER cadence) live on the Director so one bonus event stays one wave.
    int _hordeStyle = 0; // bonus-event style cursor
    int _chargeVariant = 0; // charging-pack cursor: wolf run | fast-goblin rain | wolf-rider wedge
    int _ringVolleys = 0; // ring wave: volleys still to fire (0 = no wave open)
    double _ringDue = 0.0; // run-clock deadline of the next ring volley
    Vector2 _ringCen = new Vector2(0.0f, 0.0f); // ring anchor: camera centre frozen when the wave opens
    const float RING_VOLLEY_GAP = 10.0f; // volley-to-volley gap (USER cadence)
    const double RING_EDGE_MARGIN = 90.0; // ring sits this far outside the frame (assistant pick)
        // TIER-3 spawn cadence (user 2026-11-03 creatures): assistant-picked knobs, tune after playtest.
        const float RIDER_PACK_CH = 0.05f; // per-spawn-roll chance a sword/bow pack enters on a tier-3+ leg (assistant pick: 0.16 TPKed Bruno, 0.08 still bled; retunable post-playtest)
        int _hobsSinceMage = 0; // USER RULE: one mage per two hobgoblin spawns
        const float MAGE2_CH = 0.5f; // 2026-11-13: chance each mage entry becomes the mage2 ICE-SPIKE twin (the user asked to DUPLICATE the mage - 50/50 is the assistant pick, retunable)
        const float RANGED_FOLD_CH = 0.25f; // ROUND 52 (user 2026-12-12): "reduce the amount of ranged enemies by 25% but fold that into spawning melee enemies instead" - a RANGED pick answers its MELEE TWIN this often: same spawn count, fewer missiles
        const float RING_WALK_MUL = 0.6f; // ROUND 54 knob, retuned 0.4 -> 0.6 the SAME hand-play that asked for a crawl (2026-12-13: "actually move it to a 0.6 crawl speed"); fraction of card speed, assistant pick
        // TIER-4 OGRE (user 2026-11-05: this map's only tier-4 creature): per-spawn-roll
        // chance an ogre lumbers in on a tier-4+ leg. Budgeted ORDINARY spawn like the
        // rider rolls, so the cap binds it. Assistant-picked cadence knob.
        const float OGRE_CH = 0.05f; // user 2026-11-06 playtest: ~1 ogre per 15-20 s of spawn rolls (they stack and the slam chains killed fast)
        // TIER VARIETY (user 2026-11-07 creatures): tier-1 GOBLIN 2 clump flavour + tier-2
        // FAST GOBLIN with the rush/pause/lunge lane. Entry odds are assistant-picked knobs.
        const float G2_CH = 0.5f;  // per plain-goblin slot: chance the body enters as Goblin 2
        const float FAST_CH = 0.2f; // per-spawn roll on a tier-2+ leg: a fast goblin enters
        // WOLF FAMILY (user 2026-11-09): the 30% wolf roll now splits three ways - a wolf2
        // PACK of 3 (long-sight charge), a lone tanky wolf3, or the standard wolf. The family
        // lane stays 0.30 so pacing is unchanged; the split inside it is an assistant-picked
        // cadence knob, retunable by eye.
        const float WOLF_PACK_CH = 0.35f; // of the wolf lane: the roll enters as a wolf2 pack of 3 (USER pack size)
        const float WOLF3_CH = 0.30f;     // of what remains: a lone tanky wolf3
    // EARLY OGRE LOOK (user 2026-11-06: "spawn an ogre in at the start of the run so I
    // can test how it works much earlier"): the FIRST ordinary spawn of a run is forced
    // to be the ogre, so the telegraph + SLAM are on screen inside the first minute
    // instead of waiting for a tier-4 leg AND an OGRE_CH hit. TEST KNOB, not balance:
    // set false and the tier-4 OGRE_CH roll below owns ogre entry again (the shipped
    // rule). Retunable with the rest of the tier cadence.
    const bool OGRE_AT_RUN_START = false; // user 2026-11-06 playtest: "remove the one at boot" - the forced opener is gone, the tier-4 roll owns ogre entry again
    bool _ogreAtStart = OGRE_AT_RUN_START; // consumed by the first ordinary spawn
    // SPAWN RAMP (user 2026-11-12: "increase the enemy spawn numbers, including the maximum
    // allowed, by 5% every minute the run is ongoing."): stepped per COMPLETED minute (1.05
    // at min 1, 1.30 at min 6). The multiplier drives the live cap, the cadence divisor, the
    // horde-event swarm size, and the pack units (the 2+2 rider and 3-wolf2 USER packs grow
    // with it). Assistant-picked mapping of "numbers", retunable after hand-play.
    // RETUNE (user 2026-11-12 HAND-PLAY, same day as that ask): "that ramp might be a
    // bit too much... I am experiencing some performance issues. Make a note regarding
    // performance for us to review again later. For the time being let's lower it to
    // 2.5%/min." -> the per-minute step was 0.025. USER 2026-11-18 hand-play: "the horde
    // scaling seems slow... clearing enemies as they spawned... increase it to 5% per
    // minute again" -> the step is BACK to 0.05 (1.05 at min 1, 1.30 at min 6, 1.50 at
    // min 10); the camp/recruitment leg (partyScale) and the ramp both verified live.
    // PERFORMANCE REVIEW STILL OWED (the user's note): the +5%/min cut
    // produced frame-rate trouble on hand-play; the headless bench never reproduced it.
    // Before raising the step again, review the live cap, the bullet / entity pools and
    // the art draw cost alongside the planned boss rework passes.
    private static double SpawnRamp(Game g)
    {
        return 1.0 + 0.05 * System.Math.Floor(System.Math.Max(0.0, g.GetRunTime()) / 60.0); // user 2026-11-18 hand-play: back to +5%/min after the slow-horde sighting
    }
    int _hordeEventsSeen = 0; // HORDE MIX LAW cursor: the FIRST bonus swarm stays pure tier-1 goblins (the opening rule), later swarms mix tier-1/2 kinds

    // ---------- ENEMY TEST ROOM (user 2026-11-07: "let's build the enemy test room.
    // Functionally ... spawn an enemy every 15-20 seconds ... rotate through every enemy
    // for stage 1 at the moment for testing") ----------
    // The room is NOW hand-picked from an ordinary launch: the stage select card seats it
    // (CloseStage flips _testRoom off the registry), so a human never has to prefix an env
    // valve. M1_TEST_ROOM=1 stays as the bench/dev door so headless gates skip the card.
    // In the room the budget
    // curve / tier gates / escort hordes / horde EVENTS all stay OUT: one body every
    // 15-20 s cycles the FULL stage-1 roster (TEST_KINDS) at base stats, so every AI
    // lane gets a turn on the shortest honest clock. Budgeted ordinary spawns (one
    // body vs cap 40: the cap never binds here).
    float _testTimer = 2.0f; // first body lands ~2 s in so the room reads alive immediately
    int _testIdx = 0;        // rotation cursor: one cycle = the whole stage-1 ladder
    static readonly string[] TEST_KINDS = { "goblin", "goblin2", "wolf", "fastgoblin", "hobgoblin", "rider", "riderbow", "mage", "mage2", "ogre", "ogre2" }; // every stage-1 body: the two rider kinds and the mage ride as LONE test bodies (no packs) so each AI lane gets a clean turn
    const float TEST_EVERY_LO = 15.0f; // USER cadence: "every 15-20 seconds"
    const float TEST_EVERY_HI = 20.0f;

    public override void _Process(double d)
    {
        Game g = GetParent() as Game;
        if (g == null)
            return;
        if (g.GetWorldPause())
            return; // picker / join-banner soft pause: the horde holds its march while a card is up
        // ENEMY TEST ROOM: the rotation lane owns the whole march - the budget curve, tier gates,
        // escort hordes, packs and horde events never run, so each stage-1 kind gets one clean
        // turn on the shortest honest clock.
        if (g.GetTestRoom())
        {
            TestRotation(g, (float)d);
            return;
        }
        // M1 read the stage as raw ints and hand-picked which states spawned; the beat
        // table means there is one marching state, so ask the stage whether it marches.
        if (!g.GetHordeActive())
            return; // CAMPFIRE / DEAD / VICTORY hold the march back
        // HORDE EVENT (user 2026-11-02): the budget-free bonus swarm. Game arms the schedule at
        // the FIRST mini-boss kill; it fires ONLY while the horde actually marches (camp + picker
        // pauses hold it back), and placement lives HERE on the same edge-ray lane as ordinary
        // spawns - that is the infrastructure the user asked for to reuse hordes on other maps.
        // RING WAVE mid-event volleys: an open wave fires its +10 s tiered volleys on the
        // run clock, under the SAME march gate every bonus event obeys above (camp + picker
        // pauses hold the whole bonus lane back). No deadline: the wave owns _ringDue.
        if (_ringVolleys > 0 && g.GetRunTime() >= _ringDue)
            SpawnRingWave(g, (float)g.GetHordeScale());
        if (g.GetHordeEventDue() > 0.0 && g.GetRunTime() >= g.GetHordeEventDue())
        {
            // ROUND-32 style cycle (user 2026-12-06 asked for both new styles): bonus
            // events cycle swarm -> ring wave -> charging pack, one style per event.
            // HORDE_EVENT_EVERY (60 s) outruns the ring wave's 20 s span, so a wave is
            // always closed when the next event opens.
            if (_hordeStyle == 0)
                SpawnHordeEvent(g, (float)g.GetHordeScale(), (int)g.GetHordeTier());
            else if (_hordeStyle == 1)
                SpawnRingWave(g, (float)g.GetHordeScale());
            else
                SpawnChargingPack(g, (float)g.GetHordeScale());
            _hordeStyle = (_hordeStyle + 1) % 3;
        }
        _spawnTimer -= (float)d * (float)g.GetTimeWarp(); // TEST M1_TIMEWARP: cadence charges on the RUN clock so legs keep their NORMAL spawn budgets at warp speed
        if (_spawnTimer > 0.0f)
            return;
        // user rule (human playtest 2026-10-22): the horde SCALES TO THE PARTY. A solo
        // Baldrun opening runs a thin swarm and every ally who joins thickens it (VS-style:
        // the survivors fund the horde). Normalized so M1's two-PC pacing is the 1.0 mark -
        // solo runs half-density, a full 5-PC squad runs 2.5x. This scales SPAWN VOLUME
        // (live cap AND cadence); body HP keeps its rest-only x1.20 price, so a small
        // squad faces fewer bodies, not fatter ones.
        // ROUND 59 HORDE FUNDS (user 2026-12-14 law): "the horde scaling is based on the number of currently
        // ALIVE party members, instead of the current RECRUITED party members... The horde should always
        // scale based on recruited, and if a player is overwhelmed then that's fine - the design of this
        // game is for steady progression." So the census below counts seats that have JOINED, dead or downed
        // alike: wiping members must never quietly thin the run, being overwhelmed is the price, not a reprieve.
        float partyScale = (float)g.GetPartyRecruited() / 2.0f; // ROUND 59: the RECRUITED census, not the alive one
        // horde scale multiplies the cap too: a long-rest horde runs bigger AND denser
        float scale = (float)g.GetHordeScale();
        float ramp = (float)SpawnRamp(g); // 2026-11-12 (user): COUNTS + the max allowed grow +5% per run minute
        if (LiveBodies(g) >= LIVE_BODY_CAP)
            return; // ROUND-44 ceiling first: bonus bodies are invisible to GetLiveEnemies, so this counts the scene
        // ROUND 59 BONUS LANE (user 2026-12-14: "fix the late game bonus lane, they should still feel
        // like a threat"): the budgeted term MAX_LIVE x scale x partyScale x ramp outgrew the 250-body
        // ceiling at ~11 min for a squad, so HordeRoom went 0 and EVERY ring wave / charging pack / bonus
        // swarm clamped to nothing for the back third of a run - the field pinned, the bonus styles went
        // invisible and the only pressure left was the walker wall. The 250 law still holds; instead the
        // ordinary cadence now keeps BONUS_HEADROOM slots FREE, so a saturated field still commits a full
        // band of bonus pressure. Assistant pick - retunable.
        int budget = (int)(MAX_LIVE * scale * partyScale * ramp);
        if (budget > LIVE_BODY_CAP - BONUS_HEADROOM)
            budget = LIVE_BODY_CAP - BONUS_HEADROOM;
        if (g.GetLiveEnemies() >= budget)
            return; // at cap: stop spawning, don't reset the timer either
        // the density curve ramps inside the CURRENT beat leg (len = next beat - this one),
        // so the schedule's pacing is data: move a beat's time and the ramp follows
        double t = g.GetStageT();
        double half = g.GetStageLen();
        // ROUND 16 CADENCE (user hand-play, 2026-11-27: the horde DIPPED around 500 s and only
        // RAMPED again around 800 s): the density curve and the leg-start ease used to span the
        // WHOLE beat leg, so any leg the table makes longer than a minute drags the horde thin for
        // minutes and then charges it - the sawtooth WAS the leg length, not the difficulty curve.
        // Both lanes now span at most RAMP_SPAN s of the leg. A SHORT leg keeps the round-13 law
        // EXACTLY (span == leg, every 20-40 s beat in the current table is short), a LONG leg
        // reaches full density 90 s in and HOLDS it instead of thinning toward the next beat.
        double rampSpan = 90.0; // assistant pick - retune by eye
        double span = half > 0.0 ? (half < rampSpan ? half : rampSpan) : 0.0;
        _spawnTimer = (float)System.Math.Max(0.35, 1.1 - 0.6 * System.Math.Min(1.0, span > 0.0 ? t / span : 1.0));
        float legFrac = (float)(span > 0.0 ? t / span : 0.0);
        // leg-start easing: a fresh beat leg opens thin and thickens toward the NEXT beat.
        // This is what M1's flat "half rate through the long pre-mini-boss window" did per
        // half; the beat table makes legs 20-40 s, so the easing rides the leg instead of a
        // hardcoded 90 s of stage.
        _spawnTimer *= legFrac < 0.4f ? 2.0f - (legFrac / 0.4f) : 1.0f;
        if (g.GetBossLive())
            _spawnTimer *= 2.0f; // boss phases (any of the four): horde at 50 % rate, pressure
                                  // without overwhelming (user pacing rule 2026-10-20)
        // the long rest's price lands here: horde scale densifies pacing AND beefs up
        // whatever the next leg spawns (Game._hordeScale -> GetHordeScale); the party
        // factor densifies pacing alongside it (solo = timer x2, 5 PCs = x0.4)
        _spawnTimer /= (scale * partyScale * ramp); // 2026-11-12 ramp: spawn NUMBERS charge +5%/min as well as the cap
        Vector2 near = g.GetLeader() != null ? g.GetLeader().GlobalPosition : new Vector2(0, 0);
        Spawn(g, near, scale);
    }

    private void Spawn(Game g, Vector2 near, float hordeScale)
    {
        // spawn just outside the CAMERA view (half-width 640), not 640 px from the
        // leader: the old ring landed inside the visible frame so bodies materialized
        // on top of the squad
        Vector2 cen = g.GetCameraCenter();
        float a = (float)GD.Randf() * (float)(System.Math.PI * 2.0);
        // spawn just OUTSIDE the MEASURED frame: 800 px assumed a 960 half-width, and
        // on DPI-scaled windows that landed goblins right inside frame = pop-in
        Vector2 half = g.GetVisibleHalfExtents();
        Vector2 unit = new Vector2((float)System.Math.Cos(a), (float)System.Math.Sin(a));
        double tx = System.Math.Abs(unit.X) > 0.001 ? half.X / System.Math.Abs(unit.X) : 1e30;
        double ty = System.Math.Abs(unit.Y) > 0.001 ? half.Y / System.Math.Abs(unit.Y) : 1e30;
        double reach = System.Math.Min(tx, ty) + 60.0;
        Vector2 pos = cen + unit * (float)reach;
        if (g.GetLeader() != null && pos.DistanceTo(g.GetLeader().GlobalPosition) < 260.0f)
            return; // an arena clamp may have dragged the spawn into the party: skip, the
                    // timer already burned this roll
        if (_ogreAtStart)
        {
            // EARLY OGRE LOOK (see the OGRE_AT_RUN_START knob): the forced first body of
            // the run. Ordinary budgeted spawn on the SAME off-camera edge ray as every
            // other body, so the ogre simply lumbers in from the frame border.
            _ogreAtStart = false;
            SpawnOgre(g, pos, hordeScale);
            return;
        }
        // user tier gate: the horde runs whatever tier the beat table last advanced. Tier 1
        // goblins | tier 2 wolves + hobgoblins | TIER 3 NOW DESIGNED (user 2026-11-03: sword +
        // bow wolf riders and the goblin mage, entering as packs and hob counts). Tier 4 is
        // TIER 4 NOW DESIGNED (user 2026-11-05: the ogre is this map's only tier-4 creature,
        // entering on OGRE_CH rolls below; the pool bump is retired, see tierBump).
        int tier = (int)g.GetHordeTier();
        bool tier3 = tier >= 3;
        if (tier3 && (float)GD.Randf() < RIDER_PACK_CH)
        {
            // TIER-3 RIDES (user 2026-11-03): "have them spawn in a small pack with bow
            // wolf riders" - one roll enters TWO sword + TWO bow mounts fanned around the
            // roll point, never lone riders. The 0.16 CH is the assistant-picked cadence knob.
            SpawnRiderPack(g, pos, hordeScale, tier);
            return;
        }
        if (tier >= 4 && (float)GD.Randf() < OGRE_CH)
        {
            // TIER-4 OGRE roll: ordinary budgeted spawn, so the near-party guard already
            // burned pos upstream
            SpawnOgre(g, pos, hordeScale);
            return;
        }
        bool wolf = tier >= 2 && (float)GD.Randf() < 0.30f;
        // WOLF FAMILY (user 2026-11-09): the wolf roll splits - wolf2 pack / wolf3 / standard
        // wolf. wolf3 keeps the wolf flag set so the goblin-vs-hob counter still reads it as
        // not-a-goblin, and the pack owns this budgeted roll outright.
        bool wolf3 = false;
        if (wolf)
        {
            float wf = (float)GD.Randf();
            if (wf < WOLF_PACK_CH)
            {
                SpawnWolfPack(g, pos, hordeScale);
                return; // the pack owns this budgeted roll
            }
            wolf3 = wf < WOLF_PACK_CH + WOLF3_CH;
        }
        // TIER-2 FAST GOBLIN (user 2026-11-07): own roll between the wolf and goblin lanes;
        // ordinary budgeted spawn like the rider rolls (the near-party guard already burned
        // pos upstream). NOT counted by the hob counter: "one hob per ten goblins" counts the
        // goblin family (goblin/goblin2), not the fast variant.
        if (!wolf && tier >= 2 && (float)GD.Randf() < FAST_CH)
        {
            Enemy fe = new Enemy();
            fe.kind = "fastgoblin";
            fe.maxHp = 40.0f * hordeScale; // USER number
            fe.hp = fe.maxHp;
            fe.speed = 110.0f;       // USER number
            fe.contactDamage = 3.0f; // USER number
            fe.xpValue = 2.0f;       // USER number
            fe.GlobalPosition = pos;
            fe._spawnStamp(g, true); // ROUND 14: no-op for tier-1 fodder, one law for every lane
            g.RegisterEnemy(fe);
            g.AddChild(fe);
            return;
        }
        bool hob = false;
        if (!wolf)
        {
            _goblinsSinceHob++;
            if (tier >= 2 && _goblinsSinceHob >= 10)
            {
                hob = true;
                _goblinsSinceHob = 0;
            }
        }
        Enemy e = new Enemy();
        // TIER-1 VARIETY (user 2026-11-07): half the plain-goblin slots enter as Goblin 2
        // (25 hp / 100 speed / contact 2 / 1 xp = USER numbers) - pure clump flavour.
        bool g2 = !wolf && !hob && (float)GD.Randf() < G2_CH;
        e.kind = wolf ? (wolf3 ? "wolf3" : "wolf") : (hob ? "hobgoblin" : (g2 ? "goblin2" : "goblin"));
        // real tier-3 bodies landed, so the tier-2 pool holds its base HP on tier-3 legs;
        // tier 4 keeps the flagged placeholder bump on the pool (assistant pick - retunable).
        float tierBump = 1.0f; // tier-4 placeholder bump retired: real tier-4 bodies entered (the ogre), so pool bodies keep base HP
        e.maxHp = (wolf3 ? 100.0f : (wolf ? 70.0f : (hob ? 60.0f : (g2 ? 25.0f : 30.0f)))) * hordeScale * tierBump; // USER numbers
        e.hp = e.maxHp;
        e.speed = wolf3 ? 100.0f : (wolf ? 120.0f : (hob ? 100.0f : (g2 ? 100.0f : 90.0f)));
        e.contactDamage = wolf3 ? 4.0f : (wolf ? 3.0f : (hob ? 3.0f : 2.0f)); // wolf3 bites harder (USER); Goblin 2 chips 2 like the clump (USER)
        e.xpValue = wolf3 ? 3.0f : (wolf ? 2.0f : (hob ? 3.0f : 1.0f)); // wolf3 carries the heavier 3 xp gem (USER); Goblin 2 carries the same 1 xp gem (USER)
        e.GlobalPosition = pos;
        e._spawnStamp(g, true); // ROUND 14: tier-2 wolf3 / wolves charge with the clock from the 420 s tier-2 mark; tier-1 goblins stay flat (the stamp reads its own tier)
        g.RegisterEnemy(e);
        g.AddChild(e);
        // fx-feel10 (user 2026-11-03: mages spawn early and never attack): hobs run from tier 2,
        // but the goblin mage is a TIER-3 creature - the user's creature pass locks it to the tier-3
        // legs (210 s + tier 4), so the mage counter only counts hobs while tier3 is true.
        if (hob && tier3)
        {
            // USER RULE: one goblin mage per TWO hobgoblin spawns (fx-feel10 user 2026-11-03 override:
            // mages are tier 3, so the counter+spawn now run ONLY on tier-3+ legs - never early).
            _hobsSinceMage++;
            if (_hobsSinceMage >= 2)
            {
                _hobsSinceMage = 0;
                SpawnMage(g, pos, hordeScale, tier);
            }
        }
    }

    // TIER-3 LANES (user 2026-11-03): the USER numbers are HP/speed/contact/XP per the
    // dictation above; offsets inside the pack and the "90 px south" mage nudges are
    // assistant picks. Bodies ride the budget (riders/mages are ordinary spawns, not
    // bonus-swarm bodies), so the horde cap still binds them.
    private void SpawnRiderPack(Game g, Vector2 at, float hordeScale, int tier)
    {
        float bump = 1.0f; // tier-4 placeholder bump retired (real tier-4 bodies entered)
        // 2026-11-12 SPAWN RAMP: the USER 2+2 pack unit thickens +5% per run minute;
        // the sword/bow split stays even (assistant pick).
        int pk = (int)(4.0 * SpawnRamp(g));
        if (pk % 2 == 1)
            pk += 1; // keep the sword/bow split even
        for (int i2 = 0; i2 < pk; i2++)
        {
            bool sword = i2 < pk - pk / 4; // ROUND 52 RANGED FOLD: only a QUARTER of the pack nocks (was half) - same pack count, fewer bow riders
            Vector2 p2 = at + new Vector2((i2 % 2) * 56.0f - 28.0f, (i2 / 2) * 56.0f - 28.0f);
            if (g.GetLeader() != null && p2.DistanceTo(g.GetLeader().GlobalPosition) < 260.0f)
                continue; // near-party guard per body, same discipline as Spawn()
            Enemy e2 = new Enemy();
            e2.kind = sword ? "rider" : "riderbow";
            e2.maxHp = (sword ? 140.0f : 80.0f) * hordeScale * bump; // USER numbers (2026-11-09 retune: sword mount 100 -> 140, bow rider 60 -> 80)
            e2.hp = e2.maxHp;
            e2.speed = 110.0f;   // USER number
            e2.contactDamage = 4.0f; // USER number
            e2.rangedDamage = sword ? 0.0f : 3.0f; // USER number (bow rider)
            e2.xpValue = 5.0f;   // USER number
            e2.GlobalPosition = p2;
            e2._spawnStamp(g, true); // ROUND 14: tier-3 riders charge from the 420 s tier-3 mark (the bow's 3 xp damage rides the same step)
            g.RegisterEnemy(e2);
            g.AddChild(e2);
        }
        GD.Print("[10thAge] (rider) tier-3 pack enters: " + (pk - pk / 4) + " sword + " + (pk / 4) + " bow wolf riders on one bearing");
    }

    private void SpawnMage(Game g, Vector2 at, float hordeScale, int tier)
    {
        Vector2 p2 = at + new Vector2(0.0f, 90.0f); // ride just south of the hob that funded it (assistant pick)
        if (g.GetLeader() != null && p2.DistanceTo(g.GetLeader().GlobalPosition) < 260.0f)
            return; // near-party guard
            // ROUND 52 RANGED FOLD LAW: a quarter of the mage cadence entries answer the MELEE TWIN
            // (hobgoblin) instead - the "one mage per two hobs" cadence stays, but the screen keeps
            // its spawn count with fewer missiles. One Rng draw per entry, like every other proc.
            if (GD.Randf() < RANGED_FOLD_CH)
            {
            	Enemy fb = new Enemy();
            	fb.kind = "hobgoblin";
            	fb.maxHp = 60.0f * hordeScale;
            	fb.hp = fb.maxHp;
            	fb.speed = 100.0f;
            	fb.contactDamage = 3.0f;
            	fb.xpValue = 3.0f;
            	fb.GlobalPosition = p2;
            	fb._spawnStamp(g, true);
            	g.RegisterEnemy(fb);
            	g.AddChild(fb);
            	GD.Print("[10thAge] (mage) RANGED FOLD: a hobgoblin takes the mage's slot");
            	return;
            }
        Enemy e2 = new Enemy();
        e2.kind = (float)GD.Randf() < MAGE2_CH ? "mage2" : "mage"; // 2026-11-13: each mage entry FLIPS the twin; one Rng draw per ENTRY shifts the run stream downstream, like every other proc
        float bump = 1.0f; // tier-4 placeholder bump retired (real tier-4 bodies entered)
        e2.maxHp = 40.0f * hordeScale * bump; // USER number
        e2.hp = e2.maxHp;
        e2.speed = 70.0f;      // USER number
        e2.contactDamage = 4.0f; // USER number (if walked into)
        e2.rangedDamage = 6.0f;  // USER number
        e2.xpValue = 6.0f;     // USER number
        e2.GlobalPosition = p2;
        e2._spawnStamp(g, true); // ROUND 14: tier-3 mage/mage2 charge from the 420 s tier-3 mark (the 6 xp spike rides the same step)
        g.RegisterEnemy(e2);
        g.AddChild(e2);
        GD.Print("[10thAge] (mage) " + e2.kind + " slips in after the second hobgoblin (mage2 looses three ice spikes)");
    }

    // WOLF-2 PACK (user 2026-11-09): "have these spawn in packs of 3 when they do spawn"
    // (USER cadence unit). USER numbers: 70 hp / 120 speed / contact 4 / 2 xp. Fan offsets and
    // the per-body near-party guard ride the same discipline as SpawnRiderPack.
    private void SpawnWolfPack(Game g, Vector2 at, float hordeScale)
    {
        // 2026-11-12 SPAWN RAMP: the USER pack-of-3 unit thickens +5% per run minute (assistant mapping)
        int pk = (int)(3.0 * SpawnRamp(g));
        for (int i2 = 0; i2 < pk; i2++)
        {
            Vector2 p2 = at + new Vector2((i2 - (pk - 1) * 0.5f) * 56.0f, (i2 % 2) * 44.0f - 22.0f); // small fan (assistant pick)
            if (g.GetLeader() != null && p2.DistanceTo(g.GetLeader().GlobalPosition) < 260.0f)
                continue; // near-party guard per body, same discipline as Spawn()
            Enemy e2 = new Enemy();
            e2.kind = "wolf2";
            e2.maxHp = 70.0f * hordeScale; // USER number
            e2.hp = e2.maxHp;
            e2.speed = 120.0f;       // USER number
            e2.contactDamage = 4.0f; // USER number
            e2.xpValue = 2.0f;       // USER number
            e2.GlobalPosition = p2;
            e2._spawnStamp(g, true); // ROUND 14: tier-2 wolf2 charges from the 420 s tier-2 mark
            g.RegisterEnemy(e2);
            g.AddChild(e2);
        }
        GD.Print("[10thAge] (wolf2) long-sight charge pack enters: " + pk + " wolf2s on one bearing");
    }

    // TIER-4 OGRE (user 2026-11-05): "big, slow, and a lot of HP". HP/speed/contact/XP are
    // assistant picks (the user dictated the SLAM numbers, not the body): HP 220 (x horde
    // scale like every other body), speed 55 lumber, contact 4 if walked into, XP 10 bounty.
    // ROUND 14 REBALANCE (user 2026-11-25: "the ogres are a bit too easy to deal with"): ogre 220 ->
    // 660 HP / contact 4 -> 8, ogre2 220 -> 440 HP (the escort keeps the same contact and plate, the
    // user split the HP across the pair), XP 10 unchanged, and 2 armour plate on BOTH tiers-4 bodies
    // - the plate is the tier-4 law inside _spawnStamp, so the number lives in ONE place (Enemy.cs).
    // SPEED IS UNTOUCHED (user lock: "we won't mess with enemy speed as I think that's in a good
    // place"), and the plate pays in Enemy.cs' TakeDamage override, so nothing else has to know it.
    private void SpawnOgre(Game g, Vector2 at, float hordeScale)
    {
        Enemy e = new Enemy();
        e.kind = "ogre";
        e.maxHp = 660.0f * hordeScale; // ROUND 14: 220 -> 660 (user rebalance)
        e.hp = e.maxHp;
        e.speed = 55.0f;     // assistant pick: slowest body on the map
        e.contactDamage = 8.0f; // ROUND 14: 4 -> 8 (user rebalance)
        e.xpValue = 10.0f;   // assistant pick: tier-4 bounty
        e.GlobalPosition = at;
        e._spawnStamp(g, true); // ROUND 14: tier-4 clock charge from the 840 s ogre anchor (and the 2 plate the user asked for, which the stamp owns as the tier-4 law)
        g.RegisterEnemy(e);
        g.AddChild(e);
        GD.Print("[10thAge] (ogre) tier-4 ogre lumbers in");
        // OGRE2 ESCORT (user 2026-11-11: the second ogre "escorts the tier-4 ogre"): the pair
        // enters on the SAME beat, a short stride apart on the SAME fold (the near-party guard
        // already burned pos upstream, so a tight offset stays honest). SAME stat card as the
        // ogre (USER: same stats); the escort owns the goblin-hurl lane in Enemy.cs.
        Enemy o2 = new Enemy();
        o2.kind = "ogre2";
        o2.maxHp = 440.0f * hordeScale; // ROUND 14: 220 -> 440 (user rebalance: HP split across the pair)
        o2.hp = o2.maxHp;
        o2.speed = 55.0f;
        o2.contactDamage = 8.0f; // ROUND 14: 4 -> 8 (user rebalance)
        o2.xpValue = 10.0f;
        o2.GlobalPosition = at + new Vector2(80.0f, 60.0f); // assistant pick: stride apart, same fold
        o2._spawnStamp(g, true); // ROUND 14: the escort rides the same tier-4 clock + plate law
        g.RegisterEnemy(o2);
        g.AddChild(o2);
        GD.Print("[10thAge] (ogre) the ogre escort lumbers in beside it");
    }

// HORDE EVENT: one bonus swarm, budget-free (user: "these won't count against the maximum
// number of enemies that can spawn"). Bodies enter as TIER 1 goblins now - the user's opening
// rule - and mixing tier-2/3 at later run points is ONE read of g.GetHordeTier() here, so the
// infrastructure is already in place. The count rides the horde-scale chip ("20 enemies (these
// scale with the horde scale increases)"). All bodies enter as ONE group on ONE random bearing,
// fanned ~70 degrees with a staggered front row so the wave reads as a wave, not 20 bodies at
// one pixel; they home to the squad for free (the Enemy class chases the nearest ally itself).
// One Rng draw per event shifts the run stream downstream, like every other proc.
// HORDE MIX LAW (user 2026-11-12: "every horde spawn after the initial one can include any monsters
// from any current active tiers"): the FIRST bonus swarm stays "just the very first goblin" (the
// opening rule); every later swarm rolls ONE kind PER BODY across tiers 1..GetHordeTier(), pool
// mirroring the cadence gates, each body on its ordinary stat card. Escort semantics (rider packs,
// ogre2 escorts) do NOT chain inside a bonus wave - the swarm enters as one fanned group and
// chained escorts would break the fan (assistant call, retunable). One Rng draw PER BODY on
// mixed swarms shifts the run stream downstream, like every other proc.
    private void SpawnHordeEvent(Game g, float hordeScale, int hordeTier)
    {
        // user 2026-11-06 playtest: the swarm size rides the SAME party factor the ordinary
        // cadence uses (GetPartyRecruited()/2), so a solo opener gets ~10 bodies and a 5-PC squad
        // the full 20+ - the event thickens with the party like every other spawn does.
        float partyScale = (float)g.GetPartyRecruited() / 2.0f; // ROUND 59 HORDE FUNDS (see the census law at the ordinary cadence): seats that go OUT or sit DOWNED still fund the event
        int n = (int)(20.0f * hordeScale * partyScale * SpawnRamp(g)); // 2026-11-12 ramp: the bonus swarm thickens +2.5%/min (post-retune step)

        int room = HordeRoom(g); // ROUND-44 HANDPLAY: the swarm only fills up to the live-body ceiling
        if (n > room)
            n = room;
        Vector2 cen = g.GetCameraCenter();
        Vector2 half = g.GetVisibleHalfExtents();
        float a0 = (float)GD.Randf() * (float)(System.Math.PI * 2.0); // random side of the frame
        for (int i = 0; i < n; i++)
        {
            // one group, one fan. ROUND-40 hand-play retune (user 2026-12-07 Lv30: the
            // swarm chased as one tight blob - packs must fill the whole screen): fan
            // widened ~70 deg -> ~137 deg, row stagger 40 px -> 120 px (assistant pick,
            // retune by eye at hand-play)
            // was: ~70 degrees spread, front row staggered so the swarm is organic rather
            // than 20 bodies at one pixel
            float frac = n > 1 ? (float)i / (float)(n - 1) : 0.5f;
            float a = a0 + (frac - 0.5f) * 2.4f;
            Vector2 unit = new Vector2((float)System.Math.Cos(a), (float)System.Math.Sin(a));
            double tx = System.Math.Abs(unit.X) > 0.001 ? half.X / System.Math.Abs(unit.X) : 1e30;
            double ty = System.Math.Abs(unit.Y) > 0.001 ? half.Y / System.Math.Abs(unit.Y) : 1e30;
            // ROUND-40 row stagger 40 -> 120 px (user 2026-12-07: pack must fill the screen;
            // assistant pick, retune by eye)
            double reach = System.Math.Min(tx, ty) + 60.0 + 120.0 * (i % 3);
            Vector2 pos = cen + unit * (float)reach;
            if (g.GetLeader() != null && pos.DistanceTo(g.GetLeader().GlobalPosition) < 260.0f)
                continue; // near-party guard, same discipline as Spawn()
            Enemy e = new Enemy();
            // HORDE MIX LAW revisit (user 2026-12-06: the tier complaint read as "a tier-1 goblin
            // has no business being in a horde that has wolves/hobs in it" - and the answer was
            // UNLOCKS, not replacements: goblins keep showing up once higher tiers do). The
            // FIRST swarm stays pure tier-1 goblins (opening rule); every LATER swarm re-rolls
            // ONE kind per body over the tier-1/2 floor ALWAYS live, plus the retired tier-3/4
            // branches revived CUMULATIVELY behind hordeTier - at tier 4 a swarm can mix goblins,
            // wolves, hobgoblins, riders, mages AND ogres. Escort semantics (rider packs, ogre2
            // escorts) still do NOT chain inside a bonus wave: the swarm enters as one fanned
            // group and chained escorts would break the fan (assistant call, retunable).
            string k = "goblin";
            if (_hordeEventsSeen > 0) // tier gate dropped: the POOL is tier-unlocked (mix law above)
            {
                string[] pool = new string[] { "goblin", "goblin2", "fastgoblin", "hobgoblin",
                "wolf", "wolf2", "wolf3", "rider", "riderbow", "mage", "ogre", "ogre2" }; // tier-1/2 floor first, tier-3 unlocks, tier-4 unlocks stacked behind - C# arrays are fixed-size, so the GATE is the count below, not an Add
                int pn = 7; // the floor stays live at EVERY tier (the UNLOCKS answer)
                if (hordeTier >= 3)
                    pn += 3; // tier-3 unlocks ADD to the floor, never replace it
                if (hordeTier >= 4)
                    pn += 2; // tier-4 unlocks stack on top
                k = pool[(int)GD.RandRange(pn - 1, 0)];
			// ROUND 52 RANGED FOLD LAW (user 2026-12-12): 25% of ranged pool picks answer their MELEE
			// TWIN instead (riderbow -> the same mount without the bow; mage/mage2 -> hobgoblin). Same
			// count, same budget, one extra Rng draw per fold (documented run-stream shift).
			if ((k == "riderbow" || k == "mage" || k == "mage2") && GD.Randf() < RANGED_FOLD_CH)
				k = (k == "riderbow") ? "rider" : "hobgoblin";
			// ROUND 59 OGRE WEIGHT (user 2026-12-14: ogres were "often enough to be a threat, but not so often
			// that the screen is flooded with them"): the pool gives ogre + ogre2 TWO slots of pn, so a tier-4
			// swarm rolled ~17% brutes PER BODY - one 60 s event could dump ~25 of them at 660/440 HP on the
			// budget-free rail, against the ordinary lane's 5% per roll (OGRE_CH). Most brute picks now answer
			// a tier-3 body, so brutes enter near the ordinary lanes odds (assistant odds - retunable).
			if ((k == "ogre" || k == "ogre2") && GD.Randf() < BONUS_OGRE_DEMOTE_CH)
				k = (k == "ogre") ? "rider" : "wolf3";
            }
            float hp = 30.0f, spd = 90.0f, contact = 2.0f, ranged = 0.0f, xp = 1.0f; // tier-1 goblin card (USER numbers)
            if (k == "goblin2") { hp = 25.0f; spd = 100.0f; contact = 2.0f; }
            else if (k == "fastgoblin") { hp = 40.0f; spd = 110.0f; contact = 3.0f; xp = 2.0f; }
            else if (k == "hobgoblin") { hp = 60.0f; spd = 100.0f; contact = 3.0f; xp = 3.0f; }
            else if (k == "wolf") { hp = 70.0f; spd = 120.0f; contact = 3.0f; xp = 2.0f; }
            else if (k == "wolf2") { hp = 70.0f; spd = 120.0f; contact = 4.0f; xp = 2.0f; }
            else if (k == "wolf3") { hp = 100.0f; spd = 100.0f; contact = 4.0f; xp = 3.0f; }
            else if (k == "rider") { hp = 140.0f; spd = 110.0f; contact = 4.0f; xp = 5.0f; } // 2026-11-09 retuned mount card (USER)
            else if (k == "riderbow") { hp = 80.0f; spd = 110.0f; contact = 4.0f; ranged = 3.0f; xp = 5.0f; }
            else if (k == "mage" || k == "mage2") { hp = 40.0f; spd = 70.0f; contact = 4.0f; ranged = 6.0f; xp = 6.0f; }
            else if (k == "ogre") { hp = 660.0f; spd = 55.0f; contact = 8.0f; xp = 10.0f; }        // ROUND 14 rebalance: matches SpawnOgre's ogre card
            else if (k == "ogre2") { hp = 440.0f; spd = 55.0f; contact = 8.0f; xp = 10.0f; }       // ROUND 14 rebalance: matches SpawnOgre's ogre2 card (the plate is the stamp's law, not this card's)
            e.kind = k; // HORDE MIX LAW body: pool-picked kind on its own card (first swarm stays pure tier-1)
            e.maxHp = hp * hordeScale; // each body on its ordinary stat card, rest chips fatten it like ordinary spawns
            e.hp = e.maxHp;
            e.speed = spd;
            e.contactDamage = contact;
            e.xpValue = xp; // the user's "chance to gain a lot more XP": clean bodies = a fat purse
            e.rangedDamage = ranged; // bow riders + mages keep their ranged card inside the swarm
            e.GlobalPosition = pos;
            e._spawnStamp(g, true); // ROUND 14: swarm bodies ride the SAME clock law as ordinary spawns (so a bonus swarm late in the run is a real threat)
            g.RegisterHordeBody(e); // budget-free lane: never counted, exactly like the boss nodes
            g.AddChild(e);
        }
        _hordeEventsSeen++; // the swarm that just fired was the pure one if it was the first (mix law)
        g.AdvanceHordeSchedule();
        if (n > 0)
            GD.Print("[10thAge] (horde) bonus swarm: " + n + " bodies fan in on one bearing (first swarm pure goblins, later swarms mix every unlocked tier - the tier-1 floor stays live), budget-free (xp per body)");
        else
            GD.Print("[10thAge] (horde) bonus swarm VACUUMED: the field is at the ceiling, no room to fan in (the schedule still advances)"); // ROUND 59
    }

    // HORDE BODY CARDS: the two new bonus styles route every body through the SAME numbers
    // SpawnTestBody above keeps (USER card table), but register through the budget-free
    // RegisterHordeBody lane like swarm bodies - never counted, exactly like the boss nodes.
    private Enemy SpawnHordeCardBody(Game g, string kind, float hordeScale, Vector2 at)
    {
        return SpawnHordeCardBody(g, kind, hordeScale, at, 1.0f); // card speed: charging pack + swarm lanes
    }

    private Enemy SpawnHordeCardBody(Game g, string kind, float hordeScale, Vector2 at, float speedMul)
    {
        Enemy e = new Enemy();
        e.kind = kind;
        float hp = 30.0f, spd = 90.0f, contact = 2.0f, ranged = 0.0f, xp = 1.0f;
        if (kind == "goblin2") { hp = 25.0f; spd = 100.0f; contact = 2.0f; xp = 1.0f; }
        else if (kind == "fastgoblin") { hp = 40.0f; spd = 110.0f; contact = 3.0f; xp = 2.0f; }
        else if (kind == "hobgoblin") { hp = 60.0f; spd = 100.0f; contact = 3.0f; xp = 3.0f; }
        else if (kind == "wolf") { hp = 70.0f; spd = 120.0f; contact = 3.0f; xp = 2.0f; }
        else if (kind == "wolf2") { hp = 70.0f; spd = 120.0f; contact = 4.0f; xp = 2.0f; }
        else if (kind == "wolf3") { hp = 100.0f; spd = 100.0f; contact = 4.0f; xp = 3.0f; }
        else if (kind == "rider") { hp = 140.0f; spd = 110.0f; contact = 4.0f; xp = 5.0f; }
        else if (kind == "riderbow") { hp = 80.0f; spd = 110.0f; contact = 4.0f; ranged = 3.0f; xp = 5.0f; }
        else if (kind == "mage" || kind == "mage2") { hp = 40.0f; spd = 70.0f; contact = 4.0f; ranged = 6.0f; xp = 6.0f; }
        else if (kind == "ogre") { hp = 660.0f; spd = 55.0f; contact = 8.0f; xp = 10.0f; }
        else if (kind == "ogre2") { hp = 440.0f; spd = 55.0f; contact = 8.0f; xp = 10.0f; }
        e.maxHp = hp * hordeScale;
        e.hp = e.maxHp;
        e.speed = spd * speedMul; // ROUND 54: ring wave bands crawl (hand-play: "they need to move much slower"); default 1.0 keeps every other lane at card speed
        e.contactDamage = contact;
        e.rangedDamage = ranged;
        e.xpValue = xp;
        e.GlobalPosition = at;
        e._spawnStamp(g, true); // same clock charge + elite roll law ordinary spawns ride (SpawnTestBody idiom)
        g.RegisterHordeBody(e); // budget-free lane: never counted, exactly like the boss nodes
        g.AddChild(e);
        return e;
    }

    // RING WAVE style (user 2026-12-06 asked for a horde that rings in and closes on the player):
    // bodies stand evenly around the frame edge, then HOME TO THE SQUAD through the ordinary chase
    // lane - this style is PLACEMENT ONLY, no chase fork, so every body attacks like an ordinary
    // one. The front door below serves two roles: with no wave open it OPENS one (band at the
    // edge) and arms _ringVolleys; mid-wave the Director hook calls it at each _ringDue, firing
    // one fresh tiered band walking inward (user 2026-12-06: volleys at 0/+10/+20 s). The volley
    // pool clamps to LIVE g.GetHordeTier() at volley time - if the stage just unlocked tier 3,
    // the closing bands can carry riders/mages. Bands RE-SNAP _ringCen to the live camera centre at
    // EVERY volley (ROUND 54 hand-play fix: the frozen snapshot left later bands ringing a dead anchor
    // off-screen once the squad moved on - "spawning where the first one spawns, not following the player").
    // The read is closing on the player literally now. No deadline:
    // the wave owns _ringDue and closes when _ringVolleys hits 0; HORDE_EVENT_EVERY (60 s)
    // outruns the wave's 20 s span, so the schedule never opens a second style mid-wave.
    // Bodies stay budget-free (RegisterHordeBody law). Ring GEOMETRY is even-spaced and Rng-free
    // so the formation stays readable; kind rolls draw Rng like every other proc.
    // every live body on the field, budgeted or bonus: what the ceiling counts. Parked
    // sentinels (X < -8000, ROUND-38 law) stand off-screen and are skipped.
    private int LiveBodies(Game g)
    {
        int c = 0;
        foreach (Godot.Node2D n in g.GetEnemies())
        {
            if (n.GlobalPosition.X > -8000.0)
                c++;
        }
        return c;
    }

    // how many bonus (budget-free) bodies still fit under the ceiling - every bonus lane
    // clamps its loop count through this, so no event can stack past LIVE_BODY_CAP.
    private int HordeRoom(Game g)
    {
        int room = LIVE_BODY_CAP - LiveBodies(g);
        return room > 0 ? room : 0;
    }

    private void SpawnRingWave(Game g, float hordeScale)
    {
        Vector2 cen = g.GetCameraCenter();
        Vector2 half = g.GetVisibleHalfExtents();
        // ROUND 55: the pool + tier gate HOISTED above the fork so the OPEN band rolls a family too;
        // volleys keep rolling ONE kind PER BAND below exactly as before.
        int tier = (int)g.GetHordeTier();
            string[] pool = new string[] { "goblin", "goblin2", "fastgoblin", "hobgoblin",
            "wolf", "wolf2", "wolf3", "rider", "riderbow", "mage", "ogre", "ogre2" }; // floor first, tier-3/4 unlocks stacked behind - C# arrays are fixed-size, so the GATE is the count below
            int pn = 7; // tier-1/2 floor: live at EVERY tier (the UNLOCKS answer)
            if (tier >= 3)
                pn += 3; // tier-3 unlocks ADD to the floor, never replace it
            if (tier >= 4)
                pn += 2; // tier-4 unlocks stack on top
        if (_ringVolleys > 0)
        {
            // ROUND 54 (hand-play 2026-12-13): "the second wave might be spawning on where the first one
            // spawns instead of following the player" - a frozen open-time snapshot left the later bands
            // ringing a dead anchor OFF-SCREEN once the squad walked away. Each volley RE-SNAPS the anchor
            // to the live camera centre: the wave follows the player.
            _ringCen = cen;
            // volley mode: one tiered band walking inward, pool clamped to the LIVE tier at volley time
            _ringVolleys--;
            // ROUND 59 RING DIRECTION (user 2026-12-14: "fix ring volleys however best you think"): the reads
            // below used the POST-decrement counter, so the SECOND band sat 55 px FARTHER out AND thinner
            // (vn 10 -> 8) - the wave stepped AWAY from the squad against its own comment. A band INDEX now
            // drives both knobs the way the comments always promised: bands thicken as they close and each
            // one stands closer than the last.
            int band = RING_VOLLEY_BANDS - _ringVolleys; // 1 = the first volley home, 2 = the closer one
            int vn = 8 + band * 2; // each volley thickens as the wave closes (assistant pick)
            // ROUND 59: the volley now rides the SAME per-spoke frame ray as the open band. The old reach
            // was a circle from the MEAN half-extents, so on a wide window the closing bands landed 180-235
            // px inside the frame on the horizontal spokes and read as a ring through the middle of the
            // arena. Bands step in from the frame edge by RING_BAND_STEP each (assistant pick).
            double vstep = 60.0 - (band - 1) * RING_BAND_STEP; // px past the frame edge this band stands at

            int vroom = HordeRoom(g); // ROUND-44: the band only fills up to the ceiling
            if (vn > vroom)
                vn = vroom;
            string vk = pool[(int)GD.RandRange(pn - 1, 0)]; // ROUND-44 HANDPLAY (2026-12-09 user: "make sure they're the same kind of enemy"): rolled ONCE per volley, so a band reads as one family
            // ROUND 52 RANGED FOLD LAW: the volley family folds to its melee twin a quarter of the time
            if ((vk == "riderbow" || vk == "mage" || vk == "mage2") && GD.Randf() < RANGED_FOLD_CH)
            	vk = (vk == "riderbow") ? "rider" : "hobgoblin";
            	// ROUND 59 OGRE WEIGHT (see the swarm note below): the pool hands brutes 2 slots in pn, so a tier-4
            	// volley family rolled ~17% ogres - and here the roll is ONCE PER BAND, so an entire closing band
            	// could be 660/440 HP bodies on the budget-free rail. Most brute bands answer a tier-3 family
            	// instead, so brutes enter as punctuation (assistant odds - retunable).
            	if ((vk == "ogre" || vk == "ogre2") && GD.Randf() < BONUS_OGRE_DEMOTE_CH)
                vk = (vk == "ogre") ? "rider" : "wolf3";
            for (int i = 0; i < vn; i++)
            {
                float a = (float)i / vn * (float)(System.Math.PI * 2.0) + band * 0.26f; // even spokes, offset so the bands interleave
                Vector2 unit = new Vector2((float)System.Math.Cos(a), (float)System.Math.Sin(a));
                double vtx = System.Math.Abs(unit.X) > 0.001 ? half.X / System.Math.Abs(unit.X) : 1e30;
                double vty = System.Math.Abs(unit.Y) > 0.001 ? half.Y / System.Math.Abs(unit.Y) : 1e30;
                double vrad = System.Math.Min(vtx, vty) + vstep; // the same frame ray the open band rides
                // ROUND 54 law, now PER SPOKE: every band stays OUTSIDE the 260 px near-party guard, or the
                // whole volley skipped on small windows and read as "the second wave never spawns".
                if (vrad < 300.0)
                    vrad = 300.0;
                Vector2 pos = _ringCen + unit * (float)vrad;
                if (g.GetLeader() != null && pos.DistanceTo(g.GetLeader().GlobalPosition) < 260.0f)
                    continue; // near-party guard, same discipline as Spawn()
                SpawnHordeCardBody(g, vk, hordeScale, pos, RING_WALK_MUL);
            }
            if (_ringVolleys == 0)
            {
                _ringDue = 0.0;
                GD.Print("[10thAge] (horde) ring wave closes: the last band dissolved into the squad line");
            }
            else
                _ringDue = g.GetRunTime() + RING_VOLLEY_GAP; // ROUND-44 HANDPLAY bug (2026-12-09: "I saw the first wave, I never notice the second or third"): the deadline armed ONLY at wave open, so once volley 1 fired the gate stayed true every frame and volleys 2 + 3 landed on the SAME frames as volley 1. Each volley now arms its own +10 s deadline.
            return;
        }
        // wave open: the closing ring stands evenly around the frame edge
        float partyScale = (float)g.GetPartyRecruited() / 2.0f; // ROUND 59 HORDE FUNDS (see the census law at the ordinary cadence): seats that go OUT or sit DOWNED still fund the event
        int n = (int)(12.0f * hordeScale * partyScale * SpawnRamp(g)); // the ring thickens with the same chips the swarm rides (assistant pick)
        if (n < 6)
            n = 6; // even a solo opener reads as a ring, not two shadows

        int waveRoom = HordeRoom(g); // ROUND-44: the open band only fills up to the ceiling
        if (n > waveRoom)
            n = waveRoom;
        // ROUND 55 (hand-play 2026-12-13: "a disproportionate amount of wolf enemies... basic tier-1
        // goblins hardly seeding or spawning"): the OPEN band was hardcoded wolves - every ring wave
        // dumped a full ring of them. It now rolls ONE family from the same tier floor pool the volleys
        // use (the ROUND-44 one-kind-per-band law rides) and the ROUND-52 fold law applies to it too.
        string wk = pool[(int)GD.RandRange(pn - 1, 0)];
        if ((wk == "riderbow" || wk == "mage" || wk == "mage2") && GD.Randf() < RANGED_FOLD_CH)
            wk = (wk == "riderbow") ? "rider" : "hobgoblin";
            // ROUND 59 OGRE WEIGHT (see the swarm note below): a tier-4 band rolled ~17% ogres, and here the
            // roll is ONCE PER BAND, so a whole ring of 660/440 HP brutes could stand on the budget-free rail.
            if ((wk == "ogre" || wk == "ogre2") && GD.Randf() < BONUS_OGRE_DEMOTE_CH)
                wk = (wk == "ogre") ? "rider" : "wolf3"; // most brute bands answer a tier-3 family instead
        for (int i = 0; i < n; i++)
        {
            float a = (float)i / n * (float)(System.Math.PI * 2.0) + 0.13f; // even spokes: the formation is the read, no Rng geometry
            Vector2 unit = new Vector2((float)System.Math.Cos(a), (float)System.Math.Sin(a));
            double tx = System.Math.Abs(unit.X) > 0.001 ? half.X / System.Math.Abs(unit.X) : 1e30;
            double ty = System.Math.Abs(unit.Y) > 0.001 ? half.Y / System.Math.Abs(unit.Y) : 1e30;
            double reach = System.Math.Min(tx, ty) + 60.0; // one band: every body stands just past the same frame edge
            Vector2 pos = cen + unit * (float)reach;
            if (g.GetLeader() != null && pos.DistanceTo(g.GetLeader().GlobalPosition) < 260.0f)
                continue; // near-party guard, same discipline as Spawn()
            SpawnHordeCardBody(g, wk, hordeScale, pos, RING_WALK_MUL); // ROUND 55: the band rides its rolled family (was hardcoded wolves - that was the wolf flood)
        }
        _ringVolleys = RING_VOLLEY_BANDS; // the +10 s and +20 s tiered volleys close the wave (user 2026-12-06: 0/+10/+20)
        _ringDue = g.GetRunTime() + RING_VOLLEY_GAP;
        _ringCen = cen; // the wave owns its centre snapshot; ROUND 54: each volley RE-SNAPS it to the live camera centre
        g.AdvanceHordeSchedule(); // the wave IS the bonus event: the schedule walks on like every style does
        if (n > 0)
            GD.Print("[10thAge] (horde) ring wave opens: bodies stand a full ring past the frame edge, then close in on the squad (volleys at +10/+20 s, budget-free)");
        else
            GD.Print("[10thAge] (horde) ring wave VACUUMED: the field is at the ceiling, no room to stand the ring (the schedule still advances)"); // ROUND 59
    }

    // CHARGING PACK style (user 2026-12-06 asked for packs that charge across the screen, never
    // attack, keep body-check contact damage and leave at the opposite edge): the Director picks
    // kind, lane and formation; Enemy.cs runs the movement and the edge exit (chargeRun/chargeDir/
    // chargeLife fields; the reaper self-despawn precedent does the exit). The charge lane owns
    // its slot in the chase if-chain, so NO body here can fire a ranged or melee attack - contact
    // damage is the only way these bodies hurt, replicated on the enemy side like every other
    // body does (Rewrite Reality law). Bodies stay budget-free (RegisterHordeBody law). The style
    // cursor walks three named variants per event (user 2026-12-06 named all three): wolves L→R,
    // fastgoblins top→bottom, wolf riders an arrowhead R→L (ROUND-44 hand-play reshaped it).
    private void SpawnChargingPack(Game g, float hordeScale)
    {
        Vector2 cen = g.GetCameraCenter();
        Vector2 half = g.GetVisibleHalfExtents();
        float partyScale = (float)g.GetPartyRecruited() / 2.0f; // ROUND 59 HORDE FUNDS (see the census law at the ordinary cadence): seats that go OUT or sit DOWNED still fund the event
        int variant = _chargeVariant;
        Vector2 dir = new Vector2(1.0f, 0.0f);
        string kind = "wolf";
        int n = (int)(6.0f * hordeScale * partyScale * SpawnRamp(g));
        if (variant == 1)
        {
            kind = "fastgoblin"; // fastgoblins T→B: quick small bodies raking the frame (user named this variant)
            dir = new Vector2(0.0f, 1.0f);
            n = (int)(8.0f * hordeScale * partyScale * SpawnRamp(g));
        }
        else if (variant == 2)
        {
            kind = "rider"; // wolf riders '<' wedge R→L: the mount card carries the charge (user named this variant)
            dir = new Vector2(-1.0f, 0.0f);
            n = (int)(5.0f * hordeScale * partyScale * SpawnRamp(g));
        }
        if (n < 3)
            n = 3; // even a solo run sends a pack, not one lonesome charger

        int room = HordeRoom(g); // ROUND-44: the pack only fills up to the ceiling
        if (n > room)
            n = room;
        for (int i = 0; i < n; i++)
        {
            float frac = n > 1 ? (float)i / (float)(n - 1) : 0.5f;
            Vector2 pos;
            if (variant == 0) // wolves: parallel lanes L→R, staggered so the pack is not one column
                pos = new Vector2(cen.X - half.X - 140.0f - 45.0f * (i % 3), cen.Y + (frac - 0.5f) * half.Y * 1.2f);
            else if (variant == 1) // fastgoblins: lanes top→bottom across the frame width
                pos = new Vector2(cen.X + (frac - 0.5f) * half.X * 1.3f, cen.Y - half.Y - 110.0f - 35.0f * (i % 3));
            else
                // riders: ARROWHEAD entering from the right (ROUND-44 HANDPLAY user 2026-12-09:
                // "the wedge shape is not really a wedge ... make it an arrowhead"): the old
                // spread was half.Y*1.15 (~414 px) tall but only 170 px deep - a flat '<'. A
                // real V now: 320 px of flank depth against a half-frame-height rank spread.
                // Timing (signed off last hand-play) untouched - geometry only.
                pos = new Vector2(cen.X + half.X + 120.0f + System.Math.Abs(frac - 0.5f) * 320.0f, cen.Y + (frac - 0.5f) * half.Y * 0.70f); // ROUND 55 hand-play retune (2026-12-13: "it looks good but let's spread it out a little bit more"): rank spread 0.55 -> 0.70 of half-height; flank depth stays 320 px
            Enemy e = SpawnHordeCardBody(g, kind, hordeScale, pos);
            e.chargeRun = true;
            e.chargeDir = dir;
            e.chargeLife = 14.0f; // hard safety fallback: the edge exit is the law, this only catches stray bodies
        }
        _chargeVariant = (_chargeVariant + 1) % 3;
        g.AdvanceHordeSchedule(); // the pack IS the bonus event: the schedule walks on like every style does
        if (n > 0)
            GD.Print("[10thAge] (horde) charging pack enters: variant " + variant + " bodies cross the whole screen, never attack, keep contact damage and leave at the far edge (budget-free)");
        else
            GD.Print("[10thAge] (horde) charging pack VACUUMED: the field is at the ceiling, no room under it (the schedule still advances)"); // ROUND 59: the cursor had already stepped past the variant this pack played, so the old log named the NEXT one; it now names the one on screen, and a clamped-to-zero pack says so instead of reading like it ran
    }

    // ENEMY TEST ROOM rotation (user 2026-11-07): one body every 15-20 s (USER cadence), cycling
    // TEST_KINDS so EVERY stage-1 creature gets a turn. Placement rides the same off-camera edge
    // ray as ordinary spawns. A near-party guard RE-ROLLS on the same kind (_testTimer = 1 s)
    // without eating the cursor, so the ladder still walks the whole roster.
    private void TestRotation(Game g, float d)
    {
        _testTimer -= d * (float)g.GetTimeWarp(); // warp speed charges the cadence like every other leg
        if (_testTimer > 0.0f)
            return;
        Vector2 cen = g.GetCameraCenter();
        Vector2 half = g.GetVisibleHalfExtents();
        float a = (float)GD.Randf() * (float)(System.Math.PI * 2.0);
        Vector2 unit = new Vector2((float)System.Math.Cos(a), (float)System.Math.Sin(a));
        double tx = System.Math.Abs(unit.X) > 0.001 ? half.X / System.Math.Abs(unit.X) : 1e30;
        double ty = System.Math.Abs(unit.Y) > 0.001 ? half.Y / System.Math.Abs(unit.Y) : 1e30;
        double reach = System.Math.Min(tx, ty) + 60.0;
        Vector2 pos = cen + unit * (float)reach;
        if (g.GetLeader() != null && pos.DistanceTo(g.GetLeader().GlobalPosition) < 260.0f)
        {
            _testTimer = 1.0f; // retry NEXT clock on the same kind: the rotation never skips a body
            return;
        }
        string kind = TEST_KINDS[_testIdx % TEST_KINDS.Length];
        _testIdx++;
        SpawnTestBody(g, pos, kind, (float)g.GetHordeScale());
        _testTimer = TEST_EVERY_LO + (float)GD.Randf() * (TEST_EVERY_HI - TEST_EVERY_LO);
        GD.Print("[10thAge] (test) rotation " + _testIdx + ": " + kind + " enters (15-20 s cadence, full stage-1 roster)");
    }

    // Test bodies ride the SAME numbers as the ordinary tier lane (USER HP/speed/contact/ranged/XP
    // per kind), so what the user watches in the room is what the stage does. hordeScale is 1.0 in
    // the room (no rest scaling) but the read keeps the math identical to Spawn()/SpawnOgre().
    private void SpawnTestBody(Game g, Vector2 at, string kind, float hordeScale)
    {
        Enemy e = new Enemy();
        e.kind = kind;
        float hp = 30.0f, spd = 90.0f, contact = 2.0f, ranged = 0.0f, xp = 1.0f;
        if (kind == "wolf") { hp = 70.0f; spd = 120.0f; contact = 3.0f; xp = 2.0f; }
        else if (kind == "goblin2") { hp = 25.0f; spd = 100.0f; contact = 2.0f; xp = 1.0f; }
        else if (kind == "fastgoblin") { hp = 40.0f; spd = 110.0f; contact = 3.0f; xp = 2.0f; }
        else if (kind == "hobgoblin") { hp = 60.0f; spd = 100.0f; contact = 3.0f; xp = 3.0f; }
        else if (kind == "rider") { hp = 140.0f; spd = 110.0f; contact = 4.0f; xp = 5.0f; }      // ROUND 14: the OLD 100 here was already out of step with SpawnRiderPack's retuned mount card
        else if (kind == "riderbow") { hp = 80.0f; spd = 110.0f; contact = 4.0f; ranged = 3.0f; xp = 5.0f; } // ROUND 14: the OLD 60 here was already out of step with SpawnRiderPack
        else if (kind == "mage" || kind == "mage2") { hp = 40.0f; spd = 70.0f; contact = 4.0f; ranged = 6.0f; xp = 6.0f; }
        else if (kind == "ogre") { hp = 660.0f; spd = 55.0f; contact = 8.0f; xp = 10.0f; }        // ROUND 14 rebalance
        else if (kind == "ogre2") { hp = 440.0f; spd = 55.0f; contact = 8.0f; xp = 10.0f; }      // ROUND 14 rebalance (the HP split the user set across the pair)
        e.maxHp = hp * hordeScale;
        e.hp = e.maxHp;
        e.speed = spd;
        e.contactDamage = contact;
        e.rangedDamage = ranged;
        e.xpValue = xp;
        e.GlobalPosition = at;
        e._spawnStamp(g, true); // ROUND 14: the room shows the SAME clock charge + elite roll the stage rolls, so what the user watches is what ships
        g.RegisterEnemy(e);
        g.AddChild(e);
    }

    // RE-ANCHOR hook: Game.ShiftSubtree stepped the whole world back to the free-slot
    // sentinel while a ring wave was open, so its frozen absolute anchor rides along —
    // the later volleys must ring around the shifted point, not the stale one.
    public void ShiftWorld(Vector2 d)
    {
        _ringCen += d;
    }
}
