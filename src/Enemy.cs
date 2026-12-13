using Godot;

/// <summary>
/// M1 greybox baseline enemies. Three archetypes: goblin (slow swarm clump), hobgoblin
/// (tough dark-green bruiser, one per ten goblins), and wolf (fast straight chaser).
/// No physics bodies: pooled Node2Ds with circle overlap math; separation is a cheap
/// n-bounded push.
/// </summary>
public partial class Enemy : Combatant
{
    public float speed = 75.0f;
    public float xpValue = 1.0f;
    float _contactCd = 0.0f;
    // ownership flag for Game's live-enemy counter: exactly one ReleaseLiveCount per
    // registration (weapon kill, reaper self-despawn, ClearEnemies, kill-scan cleanup),
    // so the horde cap can never leak upward and stop binding
    public bool counted = false;
    // CHARGING HORDE (user 2026-12-06): the bonus charging packs plow straight across the
    // frame - "they don't try to attack the player, but collision damage still hurts the
    // player" (USER law) - and despawn at the screen edge. The Director sets all three per
    // body; the _Process charge lane below owns the movement + body-check, nothing else reads these.
    public bool chargeRun = false; // the body owns a straight charge lane: never chases, never winds an attack
    public Vector2 chargeDir = new Vector2(1.0f, 0.0f); // normalized lane direction (screen axes)
    public double chargeLife = 90.0; // lane backstop in seconds (fast-goblin rain = the user's 20 s); Director re-seats per variant
    // field-recruit escort (user design 2026-10-20): the goblins that cage a stranded
    // PC creep toward escortHold and stop - they pressure the scene instead of dogging
    // the Leader like the rest of the horde. Killing them all is what recruits the PC.
    public bool escort = false;
    public Vector2 escortHold = new Vector2();
    // TIER-3 CREATURES (user 2026-11-03: wolf riders + goblin mage). HP/speed/contact/XP
    // ride the Director like every other body; these AI knobs are assistant picks unless
    // marked USER. rider = sword rider (chases, contact 4); riderbow = bow rider (holds a
    // close band, circles the squad like the mini dance, aimed arrow every 3 s = USER);
    // mage = goblin mage (retreats, lobs slow fireballs; cadence assistant pick).
    public float rangedDamage = 0.0f; // bow 3 / mage 6 = USER numbers (set by Director)
    private float _shotCd = 0.0f;

    // ---------- ROUND 14: TIME-KEYED SCALING (user 2026-11-25: "we won't mess with enemy speed
    // as I think that's in a good place"; "Tier 1 enemies can stay as fodder"; "anything tier 2
    // and above can scale HP and damage over time, based on when they are introduced"). ONE stat
    // law, in _spawnStamp below, read by EVERY spawn lane right after its stat card lands (the
    // Director's ordinary / rider / mage / wolf-pack / ogre / bonus-swarm / test lanes + the Game
    // escort lane): HP and damage charge with the RUN CLOCK from the moment their TIER joined the
    // stage, so a wolf that enters at 800 s is fatter than the same wolf at 430 s. The read is
    // taken AT SPAWN and never re-read, so the x1.20-per-rest camp inflation the caller already
    // baked into the card keeps stacking ON TOP and is never double-counted here. SPEED IS
    // UNTOUCHED (user lock) and tier-1 stays flat fodder. ----------
    public int tier = 1;         // bestiary band this kind belongs to (set by _spawnStamp)
    public double anchorT = 0.0; // seconds into the run at which that tier JOINS the stage
    public int armour = 0;       // flat incoming soak, paid in the TakeDamage override below
    public bool elite = false;   // ROUND 14 ELITE lane (user: 2.5% of spawned bodies)
    private int _paintSeen = 2; // ROUND 56: last paint state (0 flash | 1 frost | 2 white); fresh bodies start at the white the engine already carries
    // Tier gates mirror the beat table (Game.BEAT_T / BEAT_TIER): the tier-3 gate moved 540 ->
    // 420 s, so tier 2 and tier 3 share the 420 s anchor; the ogres (tier 4) anchor 840 s.
    private static double T23_ANCHOR = 420.0; // tier-2/3 entry mark (USER gate move)
    private static double T4_ANCHOR = 840.0;  // the ogre beat (mini2 leg)
    private const double HP_SLOPE = 0.25;     // +25% HP per MINUTE past the anchor
    private const double HP_CAP_T2 = 2.5;     // tier 2 tops out at +150% (the 1260 s finale step)
    private const double HP_CAP_T34 = 3.0;    // tier 3/4 top out at the user's +200% (900 s mark)
    private const double DMG_STEP_T2 = 0.25;  // tier 2 rides HALF the damage step
    private const double DMG_STEP_T34 = 0.5;  // +0.5 contact damage per minute past the anchor
    private const double DMG_CAP_T2 = 2.0;    // +2 flat at the 1260 s finale
    private const double DMG_CAP_T34 = 4.0;   // the user's +4 flat at the 900 s mark
    private const int ARMOUR_T4 = 2;          // ogre plate (user: "a bit too easy to deal with")
    private const double SOAK_MIN_HIT = 1.0;  // the plate soaks weapon bites, never a per-frame DoT tick
    public const float ELITE_CH = 0.025f;     // USER number: 2.5% of spawned bodies enter elite
    private const double ELITE_HP_MUL = 2.0;  // USER numbers: elite HP / contact damage
    private const double ELITE_DMG_MUL = 2.0;
    // The ELITE XP x2 is NOT a constant here: the gem is doubled at the KILL site in Game.cs
    // (the only read of xpValue in the project), so a stamped body can never pay x4.
    // ELITE MARK: the blue glowing outline is a copy of the body's OWN canvas, ~18% bigger and
    // drawn BEHIND it (ZIndex -1), so only the blue rim peeks out = a silhouette halo with zero
    // new art. Greybox branch keeps a blue rim rect instead. Assistant pick - retune by eye.
    Godot.Sprite2D _halo;
    Godot.ColorRect _haloRect;
    float _haloT = 0.0f;
    // ROUND 16 ELITE MARK VISIBILITY (user hand-play, 2026-11-27: two full runs at 2.5% elite odds
    // and the user saw NO elite at all, no blue aura): the ~7% sliver of the round-14 mark sat under
    // a moving body at 0.8 art scale and simply did not read. The pad goes to a ~18% one and the
    // pulse below keeps a HIGH alpha floor, so the rim still breathes but never dips toward clear.
    // ZIndex stays -1: the rim must never cover the creature. VISUAL ONLY - no stat, no new art.
    private const float ELITE_HALO_PAD = 1.18f;

    // fx-feel10 audit: did this body ever loose a shot? first loose prints once,
    // so the bench counts loosed lanes instead of spamming the horde.
    bool _firedShot = false;
    // user 2026-11-06 playtest ("only ONE mage attack in an entire run"): firsts PROVED
    // fire (308 mage first-looses across 459 corpus spawns), so the open question is the
    // REPEAT cadence. Per-body volley counter + a throttled print every 3rd mage shot
    // counts shots-per-body on the bench without spamming the horde.
    int _shotsLoosed = 0;
    // 2026-11-03 user: bow riders must zig-zag IN and OUT instead of holding a perfect
    // band, so short-range weapons can reach them. The zig bounds are assistant picks.
    bool _riderIn = true;
    float _riderSide = 1.0f;
    private readonly float RIDER_ZIG_MIN = 95.0f;   // closest the bow rider comes (assistant pick, inside Baldrun's 130 px swing)
    private readonly float RIDER_ZIG_MAX = 300.0f;  // farthest it backs off (assistant pick)
    private readonly float RIDER_ZIG_SIDE = 0.45f;  // tangential lean per zig: reads as a zig-zag, not a straight shuttle (assistant pick)
    private readonly float RIDER_ARROW_SPEED = 190.0f; // px/s (assistant pick)
    private readonly float RIDER_SHOT_EVERY = 4.0f; // USER number: 3 s + 1 s = 4 s per arrow
    private readonly float RIDER_SHOT_RANGE = 420.0f; // looses only with reach on a squad body (assistant pick)
    private readonly float MAGE_CAST = 300.0f;    // CLOSE to this before loosing (user 2026-11-04: "move close enough to cast"; pick)
    private readonly float MAGE_LOITER = 0.5f;    // the run-away leg rides this fraction of speed (assistant pick)
    private readonly float MAGE_FIRE_SPEED = 130.0f; // "slow moving fireball" - px/s is assistant pick
    private readonly float MAGE_SHOT_RANGE = 520.0f; // user 2026-11-06 playtest: ONLY one mage shot in a whole run. The lane holds the STAND band, but a mage walks 70 px/s and a kiting party walks 128 px/s, so the ring slips out from under it and the old 420 px gate went cold - 520 px keeps the band honest to the fireball it still throws
    private readonly float MAGE_SHOT_EVERY = 4.0f; // user 2026-11-06 playtest: 6 s read as "one mage shot a run"; 4 s is the cadence the user asked for, and the retune note above still applies (watch the Bruno seat)
    private readonly int MAGE2_SPIKES = 3; // mage2 volley count (USER number 2026-11-13: three ice spikes)
    private readonly float MAGE2_SPREAD_DEG = 14.0f; // degrees between neighbouring spikes (assistant pick - retunable)
    private readonly float MAGE2_DMG_MUL = 0.5f; // per-spike damage vs the 6 px ranged card: three SMALLER spikes ~the fireball's pressure (assistant pick)
    private readonly float MAGE2_FIRE_MS = 0.31f; // user 2026-11-18 hand-play: HALVE the ice-spike projectile size - half of the 0.62 the same-day rail flew (~27 px volley body)
    private readonly float MAGE2_ICE_SPEED = 190.0f; // user 2026-11-18 hand-play: the halved spikes ride a bit FASTER to compensate - 190 px/s vs the 130 px/s fireball
    // TIER-4 OGRE (user 2026-11-05: this map's only tier-4 creature): big, slow, fat HP
    // (those ride the Director). The SLAM is the user lane: inside the cast ring it MARKS
    // a big circle, waits 1 s (USER number), then hits that area for 25 (USER number).
    // Cast ring / blast radius / cadence are assistant picks. The circle LOCKS where it
    // marks (assistant read: the beat is a dodge window, not a homing blast).
    private readonly float OGRE_CAST = 150.0f;   // user 2026-11-06 playtest: 240 was too far - ogres stacked and chained slams bled the party dead fast
    private readonly float OGRE_SLAM_R = 130.0f; // blast radius (assistant pick: the user's "big circle")
    private readonly float OGRE_SLAM_TELE = 1.0f; // windup seconds (USER number)
    private readonly float OGRE_SLAM_DMG = 25.0f; // blast damage (USER number)
    private readonly float OGRE_SLAM_CD = 6.0f;  // slam cadence (assistant pick: one volley per heal cycle)
    // OGRE2 (user 2026-11-11: "he will still have the same slam as ogre1, but also when ogre2
    // gets close to an enemy from tier 1, he will pick them up and throw them at the player"):
    // same slam + stat card, escorts the tier-4 ogre (the Director pairs the entry). Reach /
    // lift beat / hurl speed / impact / cadence are assistant picks - retunable by hand-play.
    private readonly float OGRE2_GRAB_R = 110.0f;  // assistant pick: pickup reach, inside its slam ring
    private readonly float OGRE2_GRAB_TELE = 0.5f; // assistant pick: lift beat before the hurl
    private readonly float OGRE2_THROW_SPD = 240.0f; // assistant pick: hurled goblin flight speed
    private readonly float OGRE2_THROW_DMG = 6.0f; // assistant pick: impact damage on the party
    private readonly float OGRE2_THROW_CD = 4.0f;  // assistant pick: one hurl per slam cycle
    private readonly float OGRE2_THROW_SPIN = 12.0f; // assistant pick: thrown-goblin tumble rad/s (~2 turns/s): user 2026-11-12 hand-play "make the goblin spin so it's more obvious it's a projectile" - retunable
    // GRAB-YANK (user 2026-11-12 hand-play: ogre2 "just needs a quick animation where the goblin
    // he grabs is moved towards ogre2's hand, then is thrown at the player"): the LIFTED body
    // walks its ART child to the hand point across the beat, and the hurl LEAVES THE HAND
    // instead of the victim's feet. Hand radius / lift are assistant picks - retunable with
    // the rest of the hurl knobs. The quarry is remembered by INSTANCE ID, never as a node:
    // the kill scan QueueFrees a body that dies mid-beat (the bee-prey precedent in Game.cs),
    // so a held node reference would dangle. The art child's POSITION is free territory - the
    // sway rig owns _rig and always-face owns _spr.Scale - so nothing else writes it.
    private readonly float OGRE2_HAND_R = 40.0f; // assistant pick: px the lifted goblin is held off the ogre's own centre
    private readonly float OGRE2_HAND_LIFT = 30.0f; // assistant pick: px ABOVE that ring the lift winds up to
    private long _grabId = -1L; // the body this lift beat owns (-1 = nothing lifted)
    private Vector2 _grabHand = new Vector2(); // where the hand is THIS frame (world coords)
    // hurl state: lift-beat countdown + cadence clock
    float _grabT = 0.0f;
    float _throwCd = 0.0f;
    // slam state: windup countdown, cadence clock, LOCKED slam point, telegraph disc
    float _slamT = 0.0f;
    float _slamCd = 0.0f;
    Vector2 _slamPos = new Vector2();
    Godot.Polygon2D _slamDisc = null;
    // TIER VARIETY CREATURES (user 2026-11-07): GOBLIN 2 is a pure clump flavour (its stats
    // ride the Director; it walks the goblin lane, no new AI). FAST GOBLIN owns a rush/pause/
    // LUNGE lane: "rapidly approach the player, pause, then lunge in a straight line over a
    // set distance" (USER behaviour) with a JUMP animation on the visual rig (the user's
    // "maybe you can work out a jump animation for these?"). HP/speed/contact/XP are USER
    // numbers on the Director; trigger ring / pause length / lunge reach+speed / breath and
    // the hop geometry are assistant picks, retunable with the rest of the creature knobs.
    private int _fgState = 0;     // 0 rush | 1 pause (coil) | 2 lunge (spring)
    private float _fgT = 0.0f;    // pause countdown / lunge timer
    private float _fgCd = 0.0f;   // breath between lunges
    private float _fgDone = 0.0f; // px travelled along the locked line this spring
    private Vector2 _fgDir = new Vector2(); // the LOCKED straight-line bearing (USER)
    private bool _fgLeaped = false; // one print per body: first spring (bench audit)
    private readonly float FG_TRIGGER = 260.0f; // the pause/coil begins inside this ring (assistant pick)
    private readonly float FG_PAUSE = 0.6f;     // the pause beat (assistant length)
    private readonly float FG_LUNGE_DIST = 220.0f; // the set straight-line distance (assistant pick)
    private readonly float FG_LUNGE_SPD = 330.0f;  // spring px/s over the line (assistant pick)
    private readonly float FG_LUNGE_CD = 1.2f;     // breath after landing before the next rush (assistant pick)
    private readonly float FG_HOP = 16.0f;         // hop arc height px (visual rig only, never the hitbox)
    // WOLF-2 LONG-SIGHT CHARGE (user 2026-11-09): "similar to that goblin jumper ... but it
    // will charge from a long distance ... they will see players from a fairly long distance
    // away, pause, then dash in a straight line exactly at where the player is when they dash
    // ... they can go a fair distance passed the player too, like a long lunge" (USER). Same
    // coil-and-spring machine as the fastgoblin (shares the _fg* state), but a much wider
    // trigger ring, a longer coil, a much longer OVERSHOOTING spring, and NO hop - the mount
    // stays on the floor. Ring / beat / distance / speed / breath are assistant picks.
    private readonly float W2_TRIGGER = 520.0f;   // long-sight ring (assistant pick)
    private readonly float W2_PAUSE = 0.8f;       // the coil beat (assistant pick)
    private readonly float W2_DASH_DIST = 430.0f; // long lunge: full overshoot past the party (assistant pick)
    private readonly float W2_DASH_SPD = 360.0f;  // dash px/s (assistant pick)
    private readonly float W2_DASH_CD = 1.5f;     // breath between dashes (assistant pick)
    // MONSTER SWAY (user 2026-11-08 hand-play: the two-beat gait pass below made the head
    // vibrate and was SCRAPPED the same day - see the superseded note in RESUME_NOTES). Monsters
    // now ride the PARTY slide language (src/PartyMember.cs 1910-1936): bounce SIDE TO SIDE,
    // just FASTER because they are creatures, and the same set-down when they stop. AMP is the
    // lateral px per beat (the party sways 3.0), RATE the cadence in rad/s at full stride (the
    // party is 7.2), REF the px/s that reads as a full stride (the party 130), MIN the px/s below
    // which a body is standing. Assistant picks, retunable by feel - the USER owns the feel.
    private readonly float SWAY_AMP = 3.4f;
    private readonly float SWAY_RATE = 12.0f;
    private readonly float SWAY_REF = 130.0f;
    private readonly float SWAY_MIN = 30.0f;

    Godot.ColorRect _body;
    // painted creature art (user 2026-11-07 stage-1 enemy assignments): when the GD.Load
    // lands, the Sprite2D rides the bob rig and the greybox ColorRect hides (a MISSING
    // load keeps the placeholder - the art/enemies/ tree is the user's WIP, untracked)
    Godot.Sprite2D _spr = null;
    // ALWAYS-FACE law (user 2026-11-12 hand-play: "all enemies' art should flip/rotate to face
    // the character at all times"): the art chain sets _artSc ONCE when the canvas loads and
    // _Process re-applies it as base x mirror every frame, so the sway rig keeps owning
    // position + lean and only the SPRITE turns. The mirror re-applies scale rather than
    // flipping the node so the gait language below can never be overwritten by it.
    float _artSc = 1.0f;
    float _face = 1.0f;
    // mini-style motion rig (user 2026-10-21): enemies do NOT get the party's table
    // slide (they are creatures, not minis) - they get a walk bob on this pivot so
    // the theme contrasts; art/placeholder swap reparents here
    Godot.Node2D _rig;
    float _bobT = 0.0f;
    float _bobPhase = 0.0f;
    int _dustPlant = 0;               // which half-swing last planted grit (the gait clock counts up)
    bool _dustPrimed = false;         // first striding frame seeds the counter: never puffs the past
    Vector2 _lastMovePos = new Vector2(); // odometer: where the body stood last frame
    bool _movePrimed = false;             // the first frame has no previous checkpoint
    float _moveSpd = 0.0f;                // eased px/s: drives cadence + amplitude

    // ONE stat law for the whole bestiary (see the ROUND 14 header above). Call it from a spawn
    // lane AFTER the lane has written its stat card: it multiplies what the card left behind, so
    // every kind keeps its authored base and only the clock charge moves.
    public void _spawnStamp(Game g, bool allowElite)
    {
        tier = TierOf(kind);
        if (tier <= 1)
        {
            anchorT = 0.0;
            return; // fodder stays fodder (user rule): tier-1 pays no clock, rolls no elite
        }
        anchorT = tier >= 4 ? T4_ANCHOR : T23_ANCHOR;
        double mins = System.Math.Max(0.0, (double)g.GetRunTime() - anchorT) / 60.0;
        double hpMul = 1.0 + HP_SLOPE * mins;
        double hpCap = tier == 2 ? HP_CAP_T2 : HP_CAP_T34;
        if (hpMul > hpCap)
            hpMul = hpCap;
        double dmgAdd = (tier == 2 ? DMG_STEP_T2 : DMG_STEP_T34) * mins;
        double dmgCap = tier == 2 ? DMG_CAP_T2 : DMG_CAP_T34;
        if (dmgAdd > dmgCap)
            dmgAdd = dmgCap;
        maxHp = (float)((double)maxHp * hpMul);
        hp = maxHp;
        contactDamage += (float)dmgAdd;
        if (rangedDamage > 0.0f)
            rangedDamage += (float)dmgAdd * 0.5f; // ROUND 52 (user 2026-12-12): enemy MISSILE scaling HALVED - "enemy projectiles are scaling to do too much damage"; the clock still fattens bodies and contact keeps its FULL step, only the ranged leg runs at half the step
        if (tier >= 4)
            armour = ARMOUR_T4;
        // the elite lane: 2.5% per SPAWNED BODY, one Rng draw per body like every other proc.
        // HP + contact multiply AFTER the clock charge (an elite late in the run is a real
        // threat, not a fresh fodder body with double HP). XP x2 is read at the KILL site, never
        // here, so a stamped body can never pay x4. Escort goblins never roll elite (the caller
        // passes allowElite = false: the rescue cage must stay readable at every beat).
        if (allowElite && (float)GD.Randf() < ELITE_CH)
        {
            elite = true;
            maxHp = (float)((double)maxHp * ELITE_HP_MUL);
            hp = maxHp;
            contactDamage = (float)((double)contactDamage * ELITE_DMG_MUL);
        }
    }
    // BESTIARY BANDS. Unknown kinds fall back to tier 1: nothing that was never stamped can
    // silently fatten itself, so a creature added later enters flat until it is banded here.
    private static int TierOf(string k)
    {
        if (k == "wolf" || k == "wolf2" || k == "wolf3")
            return 2;
        if (k == "rider" || k == "riderbow" || k == "mage" || k == "mage2")
            return 3;
        if (k == "ogre" || k == "ogre2")
            return 4;
        return 1; // goblin / goblin2 / fastgoblin / hobgoblin = the fodder band (USER: stays flat)
    }
    // ROUND 14 armour rail: flat incoming soak on ENEMY bodies only (the ogres carry 2). Bosses
    // and the party ride the untouched Combatant rail, so the plate is a creature-surface law.
    // Soak pays BEFORE the shared rail, so a guiding-light mark and the DoT crossfire scale what
    // is LEFT through the plate; the floor keeps armour from ever making a body attack-proof.
    public override void TakeDamage(double amount)
    {
        // SOAK MINIMUM: the plate is ARMOUR, it soaks WEAPON BITES. DoT ticks ride this same rail
        // at tiny per-frame amounts (dps x delta << 1), and a floor on those would turn a 3 dps
        // burn into ~60 damage a second, so sub-hit amounts pass through the plate untouched. One
        // threshold, so a weak weapon hit already under the plate is left alone too.
        if (armour > 0 && amount >= SOAK_MIN_HIT)
        {
            amount -= (double)armour;
            if (amount < 1.0)
                amount = 1.0; // floor: plate soaks, it never closes the fight out
        }
        TakeDamageRail(amount); // the untouched Combatant rail under the plate: vuln / crossfire / hurt flash still ride. No super. here: this compiler front-end rejects base-call keywords (CS0103 even in a clean SDK scratch), and calling TakeDamage again would recurse through the dispatch, so the rail lives in Combatant's protected non-virtual helper
    }

    // Visuals are built after spawn parameters land (Director sets kind/hp/speed post-new()),
    // so this runs on demand rather than in _EnterTree.
    public void InitVisuals()
    {
        if (_rig == null)
        {
            _rig = new Godot.Node2D();
            _rig.Name = "Rig";
            AddChild(_rig);
            _bobPhase = (GetInstanceId() % 64) * 0.37f; // the horde never bobs in lockstep
            _lastMovePos = GlobalPosition; // the odometer starts at the spawn, not at the origin
            _movePrimed = true;
        }
        _shotCd = kind == "riderbow" ? RIDER_SHOT_EVERY : (kind == "mage" || kind == "mage2" ? 2.0f : 0.0f); // user 2026-11-06: fresh mage looses its first ball after 2 s, not a full 4 s cycle - the volley lands while the party is still untangling the new pack
        _firedShot = false; // fx-feel10: audit flag lands when the shot clock does
        _shotsLoosed = 0; // 2026-11-06: volley counter lands with the clock
        if (kind == "ogre" || kind == "ogre2")
        {
            // telegraph disc built ONCE per body (the Alvora aura-disc precedent): a 24-gon
            // at blast radius, hidden until a mark, then repositioned per windup. Child of the
            // ENEMY, not the bobbing rig: the slam area must not walk.
            _slamDisc = new Godot.Polygon2D();
            _slamDisc.Name = "SlamDisc";
            _slamDisc.ZIndex = -1; // under the horde bodies: the fill marks the floor
            _slamDisc.Set("modulate", new Color(0.85f, 0.15f, 0.12f, 0.12f)); // blood-red telegraph fill
            Vector2[] disc = new Vector2[24]; // 24-gon: smooth enough at blast scale, zero Rng
            for (int i5 = 0; i5 < 24; i5++)
                disc[i5] = new Vector2((float)(System.Math.Cos(System.Math.PI * 2.0 * i5 / 24.0) * OGRE_SLAM_R), (float)(System.Math.Sin(System.Math.PI * 2.0 * i5 / 24.0) * OGRE_SLAM_R));
            _slamDisc.Polygon = disc;
            _slamDisc.Visible = false;
            AddChild(_slamDisc);
        }
        if (kind == "riderbow")
        {
            _riderIn = (GetInstanceId() % 2 == 0);
            _riderSide = (GetInstanceId() % 3 == 0) ? 1.0f : -1.0f;
        }
        if (kind == "reaper")
        {
            // TEST death-state reaper: big red diamond; touching it DOWNs a member
            // (death saves start), attack-proof
            _body = new ColorRect();
            _body.Size = new Vector2(72.0f, 72.0f);
            _body.Position = -_body.Size * 0.5f;
            _body.Rotation = 0.785f;
        hitR = 36.0f; // HITBOX = ART: the 72 px diamond already read as a 36 px core, so this is the same law written once
            _body.Color = new Color(0.85f, 0.12f, 0.12f);
            _rig.AddChild(_body);
            return;
        }
        float w = (kind == "ogre" || kind == "ogre2") ? 64.0f : (kind == "wolf3" ? 40.0f : (kind == "wolf" || kind == "wolf2" ? 34.0f : (kind == "hobgoblin" ? 32.0f : (kind == "rider" || kind == "riderbow" ? 40.0f : (kind == "fastgoblin" ? 28.0f : 26.0f))))); // wolf3: the tankier wolf (assistant pick); ogre: the map's biggest body (assistant pick)
        _body = new ColorRect();
        _body.Size = new Vector2(w, w * 0.8f);
        _body.Position = -_body.Size * 0.5f;
        // hobgoblin: a darker, meaner green than the goblin clump (user art note)
        _body.Color = (kind == "wolf" || kind == "wolf2" || kind == "wolf3") ? new Color(0.55f, 0.58f, 0.62f)
                              : kind == "hobgoblin" ? new Color(0.13f, 0.26f, 0.12f)
                                                    : kind == "rider" ? new Color(0.45f, 0.34f, 0.28f) // dusty mount (assistant pick)
                                                    : kind == "riderbow" ? new Color(0.38f, 0.36f, 0.47f) // steel-tinted saddle (assistant pick)
                                                    : (kind == "mage" || kind == "mage2") ? new Color(0.42f, 0.22f, 0.55f) // robe violet, both mages (assistant pick)
                                                    : (kind == "ogre" || kind == "ogre2") ? new Color(0.35f, 0.34f, 0.30f) // bog-brown brute (assistant pick)
                                                    : kind == "goblin2" ? new Color(0.18f, 0.44f, 0.40f) // teal dune clump variant (assistant pick)
                                                    : kind == "fastgoblin" ? new Color(0.62f, 0.72f, 0.20f) // acid-green sprinter (assistant pick)
                                                    : new Color(0.30f, 0.48f, 0.23f);
        _rig.AddChild(_body);
    hitR = w * 0.5f; // HITBOX = ART law, greybox branch: half the placeholder while the canvas is missing
        // PAINTED CREATURE ART (user 2026-11-07 stage-1 assignments): goblin1 -> the clump
        // goblin, goblin2 -> Goblin 2, goblin3 -> Fast Goblin, hobgoblin -> Hobgoblin, all in
        // res://art/enemies/stage1/. GD.Load by path string only (same rail as the portraits);
        // a MISSING load keeps the greybox - the art/enemies/ tree is the user's WIP, untracked.
        // 2026-11-13 RIG: mage -> goblinmage.png (the user's goblin-mage base art, 96x107 canvas: humanoid band so it KEEPS the 46 px default th, no new branch; the HITBOX = ART law sizes its radius off the drawn sprite automatically). goblinmage2.png rides the NEW mage2 kind (same-day follow-up: the mage's TWIN, SAME body/cadence, but it looses THREE ICE SPIKES instead of the fireball; ice FX shipped the SAME day: the volley rides art/fx/ice_spike.png).
        string artPath = kind == "goblin" ? "res://art/enemies/stage1/goblin1.png"
                       : kind == "goblin2" ? "res://art/enemies/stage1/goblin2.png"
                         : kind == "fastgoblin" ? "res://art/enemies/stage1/goblin3.png"
                           : kind == "hobgoblin" ? "res://art/enemies/stage1/hobgoblin.png"
                              : kind == "wolf" ? "res://art/enemies/stage1/wolf1.png"
                                : kind == "wolf2" ? "res://art/enemies/stage1/wolf2.png"
                                  : kind == "wolf3" ? "res://art/enemies/stage1/wolf3.png"
                                    : kind == "rider" ? "res://art/enemies/stage1/goblinrider.png"
                                      : kind == "riderbow" ? "res://art/enemies/stage1/goblinriderarcher.png"
                                        : kind == "ogre" ? "res://art/enemies/stage1/ogre1.png" : kind == "ogre2" ? "res://art/enemies/stage1/ogre2.png"
                                          : kind == "mage" ? "res://art/enemies/stage1/goblinmage.png"
                                            : kind == "mage2" ? "res://art/enemies/stage1/goblinmage2.png" : "";
        if (artPath != "" && _spr == null)
        {
            Godot.Texture2D tex = GD.Load(artPath) as Godot.Texture2D;
            if (tex != null)
            {
                _spr = new Godot.Sprite2D();
                _spr.Texture = tex;
                _spr.Name = "Art";
                float th = (kind == "ogre" || kind == "ogre2") ? 133.0f : kind == "hobgoblin" ? 52.0f : kind == "rider" ? 88.0f : kind == "riderbow" ? 72.0f : ((kind == "wolf" || kind == "wolf2" || kind == "wolf3") ? 38.0f : 46.0f); // wolves ride their OWN height: the ~120x80 landscape canvases would draw ~69 px wide at the 46 px humanoid target against the 34 px body (assistant pick - retunable); riders KEEP 46: their ~120x96 mount canvases draw ~57 px wide = the same mount span the wolf art gets at 38, and the goblin shares the canvas height (pick); ogre rides BIGGER still: 72 px target on its ~94x108 canvas draws ~63 px wide = its 64 px body, the tallest creatures on the map; ogre2 rides the SAME 72 on its wider 112x108 canvas (~75 px wide, a touch over its 64 px body so the thrower reads WIDE). 2026-11-12 HAND-PLAY LAW: the ogres read SMALLER than everything, even the PCs - they must be 1.5x the player size MINIMUM, and PC art lands ~88 px on stage (canvas ~118 x miniScale 0.75), so the ogres ride 133 (ogre1 ~116 px wide on its 94x108 canvas, ogre2 ~137 px on 112x108): the biggest things on the map, hitboxes UNTOUCHED (still the 64 px body). Riders came up the user's 40% too (46 -> 64): the humanoid target lost ALL the mount detail, 64 draws the ~120x96 canvas ~80 px wide. RIDERBOW CAME UP ON ITS OWN BRANCH the same ratio the riders got (64 -> 88): the user read the archer as still small beside the mounted warrior, and its 121x98 canvas keeps more padding around the bow, so the shared humanoid target under-sold it. Every height here is ONE branch number on this line - retunable; 2026-11-12 HAND-PLAY: the riderbow read BIGGER than the regular rider, so the regular rider rides 72 (64 -> 72, assistant pick - retunable by eye). 2026-11-12 ROUND 2 HAND-PLAY: the swap was still wrong - user: "Regular rider needs bumping to 88, set the archer to 72 instead", so the REGULAR rider rides 88 (72 -> 88, one notch under the 92 px PC band so a squad reads as a rank), riderbow 88 -> 72 (the archer draws a hair SMALLER than the lancer); the hitbox = sprite law follows the th automatically
                float texH = (float)tex.GetHeight();
                if (texH > 0.0f)
                {
                    float sc = th / texH;
                    _spr.Scale = new Vector2(sc, sc);
                    _artSc = sc; // the always-face block re-applies this base with the mirror
                    float drawnW = (float)tex.GetWidth() * sc;
                    hitR = (drawnW > th ? drawnW : th) * 0.5f; // HITBOX = THE PAINTED CANVAS (user 2026-11-12): the radius the ART actually covers, so bolts / melee / contact all read the ogre the user sees instead of the old 20 px core. Retuning th retunes the hitbox with it - one lever, never two numbers to keep in step
                }
                _rig.AddChild(_spr);
                _body.Visible = false; // greybox stands only while the art is missing
            }
        }
        // ROUND 14 ELITE MARK (user 2026-11-25: elites get a blue glowing outline). Built AFTER
        // the art / greybox branch so it copies whatever body this kind actually drew, and BEHIND
        // it (ZIndex -1): a ~18% bigger blue copy of the body's own canvas leaves only a glowing
        // rim around the silhouette, so the mark costs zero new art and never hides the creature.
        // The halo flag was stamped at spawn before this first ran, and the mirror + pulse live
        // in _Process below.
        if (elite && _halo == null)
        {
            if (_spr != null && _spr.Texture != null)
            {
                Godot.Sprite2D h = new Godot.Sprite2D();
                h.Texture = _spr.Texture;
                h.Name = "EliteHalo";
                h.ZIndex = -1; // under the body: the rim peeks, the creature stays readable
                h.Scale = new Vector2(_artSc * ELITE_HALO_PAD, _artSc * ELITE_HALO_PAD);
                _rig.AddChild(h);
                _halo = h;
            }
            else
            {
                Godot.ColorRect rim = new Godot.ColorRect(); // greybox fallback: a blue frame
                rim.Name = "EliteHalo";
                rim.Size = _body.Size * 1.18f;
                rim.Position = -rim.Size * 0.5f;
                rim.ZIndex = -1;
                _rig.AddChild(rim);
                _haloRect = rim; // the pulse lane below only touches Modulate, shared by both node kinds
            }
        }
    }
    // THE LIFTED QUARRY, re-resolved every frame from the registry by INSTANCE ID: the kill
    // scan QueueFrees a body that dies mid-beat, so holding its node across frames would
    // dangle (the bee-prey precedent in Game.cs). A quarry that died simply stops resolving.
    private Enemy _GrabbedVictim(Game g)
    {
        if (_grabId < 0L)
        return null;
        Godot.Collections.Array<Godot.Node2D> reg = g.GetEnemies();
        for (int q = 0; q < reg.Count; q++)
        {
            Godot.Node2D n = reg[q];
            if ((long)n.GetInstanceId() != _grabId || !(n is Enemy))
            continue;
            Enemy q2 = (Enemy)n;
            if (q2.kind == "dead" || q2.hp <= 0.0f)
            return null; // already dying: the yank has nothing left to hold
            return q2;
        }
        return null;
    }

    public override void _Process(double d)
    {
        float delta = (float)d;
        TickVuln((double)delta); // guiding-light window decays on every body, even off-screen
        TickSlow((double)delta); // draging-maul window decays on every body, like guiding light
        TickBurn((double)delta); // firebolt burn ticks like the vuln/slow windows do
        TickBleed((double)delta); // Bruno's bleed ticks on the same discipline (own pair)
        TickPoison((double)delta); // Brook's venom ticks on the same own-pair discipline
        TickNecrotic((double)delta); // Hapi's necrotic flame ticks on the same own-pair discipline
        TickThundermark((double)delta); // Hew's Thundermark ticks on the same own-pair discipline
        Game g = GetParent() as Game; // hoisted: the drink seat gates the spd calc below
        if (g == null)
            return;
        float spd = speed * (slowT > 0.0 ? 1.0f - (float)slowMul : 1.0f) * (burnT > 0.0 && g.LeaderDrink() ? 0.90f : 1.0f); // Have a Drink!: burning bodies shamble
        bool froz = g.EnemiesFrozen(); // Rewrite Reality (Keeko ult, user 2026-11-14; FULL-freeze law 2026-12-06 hand-play): every horde commit below parks - movement, chase, ogre slam windups AND contact/body-check damage. A pinned body still gets HIT and flashes (it is not invulnerable), it just never lands a hit of its own; the shot lanes hold on the same read via g.FreezeHold(), so walking into a pinned body can never cost hp (the springer _fgDone clock drains while pinned: the BODY never advances, so a frozen spring simply finishes its spring at the pin mark)
        if (_body == null)
            InitVisuals();
        if (kind == "dead")
            return; // despawned: parked offscreen and inert; the node is NOT freed, so
                    // without this guard a dead reaper would walk back into the arena
        if (g.GetWorldPause())
            return; // picker / join-banner soft pause: the horde holds still while the card is read
        // ROUND 54 HOIST (hand-play 2026-12-13: "enemies that spawn in the waves don't flash when hit like
        // normal enemies do"): the chain sat at the TAIL of _Process, BELOW the chargeRun/reaper/escort
        // returns, so a charging-pack body (and any lane that owns an early return) NEVER painted a hit
        // - or the frost tint. The chain now runs right after the pause guards, above every lane fork;
        // the elite pulse below still owns the last word on its rim (order vs the chain unchanged).
        // ROUND 56 PERF GATE (scoped review pass 2026-12-13): the three-way paint chain wrote a FRESH
        // Color into the same modulate every frame for EVERY live body - at the ~250-body ceiling that is
        // ~250 wrapper allocations + setter calls per frame while the paint never changes. The STATE is
        // computed every frame (decrement stays unconditional); the assignment only runs when the state
        // CHANGES. Visual output identical, no paint law touched, elite pulse below still owns its rim.
        int _wantPaint = hurtFlash > 0.0f ? 0 : (froz ? 1 : 2); // 0 flash | 1 frost | 2 white
        if (hurtFlash > 0.0f)
            hurtFlash -= delta;
        if (_wantPaint != _paintSeen)
        {
            _paintSeen = _wantPaint;
            if (_wantPaint == 0)
            {
                if (_spr != null)
                    _spr.Modulate = new Color(2.2f, 1.4f, 1.4f); // painted art flashes too
                else
                    _body.Modulate = new Color(2.2f, 1.4f, 1.4f);
            }
            else if (_wantPaint == 1)
            {
            // Rewrite Reality frost (user 2026-11-14: "give all enemies a dark blue tint when frozen in time"):
            // pinned bodies wear a dark-blue paint (assistant tint pick, retune by eye); the hurt-flash
            // branch above still wins while a hit is blowing, and the white reset below restores as the
            // freeze clock drains. Paint only - the FULL-freeze gate law (movement + attacks, 2026-12-06) is untouched.
                if (_spr != null)
                    _spr.Modulate = new Color(0.45f, 0.55f, 1.3f, 1.0f);
                else
                    _body.Modulate = new Color(0.45f, 0.55f, 1.3f, 1.0f);
            }
            else
            {
                if (_spr != null)
                    _spr.Modulate = new Color(1.0f, 1.0f, 1.0f);
                else
                    _body.Modulate = new Color(1.0f, 1.0f, 1.0f);
            }
        }
            // ALWAYS-FACE law (user 2026-11-12 hand-play: "all enemies' art should flip/rotate to
            // face the character at all times. I've noticed the newer wolves, riders and ogres all
            // face one static direction"): EVERY stage-1 canvas is authored facing LEFT (checked by
            // eye across the user's WIP set; ogre2 is a front stance so the mirror is harmless there),
            // so the art child mirrors once a joined ally sits on the other side. The ±4 px deadzone
            // under the body stops the mirror flickering when a body stands directly above the party.
            // Visual only: the hitbox is the ENEMY node, and the mirror rides the SPRITE, not the
            // sway rig (the rig owns position + lean, and sets nothing on the sprite itself).
            if (_spr != null)
            {
                Vector2 faceFrom = GlobalPosition; // ROUND 57 PERF: the facing lane runs for every painted body every frame; the interop read of GlobalPosition was taken twice and nothing writes the position between them, so one cached read is identical
                PartyMember face = g.NearestMember(faceFrom); // ROUND 58 REPAIR: the cache is now the ONLY interop read of GlobalPosition in this lane (it was still being re-read here, which made the ROUND-57 note a no-op)
                if (face != null)
                {
                    float fdx = g.WrapDelta(faceFrom, face.GlobalPosition).X;
                    if (fdx > 4.0f || fdx < -4.0f)
                    	_face = fdx > 0.0f ? -1.0f : 1.0f; // ally RIGHT of the body: mirror the left-authored canvas
                }
                _spr.Scale = new Vector2(_artSc * _face, _artSc); // re-apply the base scale the art chain set at init
                // ROUND 14 ELITE MARK: the halo is a copy of the SAME canvas, so it mirrors and
                // scales with the body every frame - one face law, never two numbers to keep in step.
                if (_halo != null)
                    _halo.Scale = new Vector2(_artSc * _face * ELITE_HALO_PAD, _artSc * ELITE_HALO_PAD);
            }
        // monster sway (user 2026-11-08 hand-play: the gait pass that made heads vibrate was
        // SCRAPPED the same day; the user asked for the PLAYER-character language instead).
        // This is the party rig law copied across from src/PartyMember.cs 1910-1936 - an
        // odometer of what the body ACTUALLY moved, an eased px/s, cadence scaled by that speed,
        // lateral sway + a half-rate dip + lean that trails the sway - with a FASTER cadence,
        // because creatures are not minis being pushed across a table. A body that stops swings
        // its last sway back LEVEL (a set-down, never a jolt). Visuals only: the hitbox is the
        // ENEMY node and the ogre telegraph disc is its child, so the sway cannot nudge anything.
        Vector2 gp = GlobalPosition;
        float moved = _movePrimed ? g.WrapDelta(_lastMovePos, gp).Length() : 0.0f;
        _lastMovePos = gp;
        _movePrimed = true;
        if (moved > 400.0f)
            moved = 0.0f; // wrap-fold frame, not motion (the party guard)
        float inst = delta > 0.001f ? moved / delta : _moveSpd;
        _moveSpd += (inst - _moveSpd) * (1.0f - (float)System.Math.Exp(-8.0 * delta));
        if (_rig != null)
        {
            if (_moveSpd > SWAY_MIN) // striding
            {
                float ratio = _moveSpd / SWAY_REF;
                ratio = ratio < 0.35f ? 0.35f : (ratio > 1.4f ? 1.4f : ratio);
                _bobT += delta * SWAY_RATE * ratio; // faster than the party 7.2 (assistant pick)
                float ph = _bobT + _bobPhase;       // the horde never sways in lockstep
                float sw = (float)System.Math.Sin(ph) * SWAY_AMP * (kind == "hobgoblin" ? 1.25f : kind == "wolf" || kind == "wolf2" ? 0.9f : kind == "wolf3" ? 0.75f : 1.0f);
                _rig.Position = new Vector2(sw, -(float)System.Math.Abs((float)System.Math.Sin(ph * 0.5)) * 1.2f); // side to side + half-rate dip
                _rig.Rotation = sw * 0.017f;        // the lean trails the sway (party constant)
                // grit on the plant (user 2026-11-09 hand-play: "give monsters a very small dirt-cloud
                // puff on their steps, so it reads better on the map as moving"): the foot that STOPS
                // the side-to-side swing plants on the ground, exactly where sin(ph) reaches an
                // extreme - every half-period of the gait clock. sw already IS that extreme, so the
                // puff lands on the planting side and a walk alternates left/right like the gait.
                // The pool jitters position + tilt so a clump never prints a row. PURE VFX: nothing
                // here touches motion, hitboxes or damage, and the set-down lane below never emits,
                // so a body that stops kicks nothing up.
                int plants = (int)System.Math.Floor((ph + 1.5707963267948966) / 3.141592653589793);
                if (!_dustPrimed)
                {
                    _dustPrimed = true;
                    _dustPlant = plants; // first striding frame: anchor, do not puff the past
                }
                else if (plants > _dustPlant)
                {
                    int steps = plants - _dustPlant;
                    if (steps > 2)
                        steps = 2; // a hitch frame must not spam the pool
                    _dustPlant = plants;
                    //T// (user line 538) rider mounts: the hooves sit where the art bottom is, half a TH taller than the foot units - the shared 17/20 px pick left the puff mid-MOUNT, one px per art height over the ground line, exactly the sunk-cloud symptom. 38/31 = the rider 88 / riderbow 72 px art half-heights minus the same 6 px contact inset the foot units ride.
                    float feet = kind == "rider" ? 38.0f : kind == "riderbow" ? 31.0f : kind == "hobgoblin" ? 20.0f : 17.0f; // 2026-11-09 hand-play (user: "shift them a little higher/closer to the enemies' feet"): the art CENTRES on the node so half a sprite below IS the ground line - at 26/23 px the cloud sat with its middle ON the ground and read as sunk; riding a few px above that line reads as contact (pick - retunable)
                    for (int q = 0; q < steps; q++)
                        g.SpawnDustPuff(gp + new Vector2(sw, feet));
                }
            }
            else
            {
                float ease = 1.0f - (float)System.Math.Exp(-9.0 * delta);
                _rig.Position += -_rig.Position * ease;   // set-down, not a jolt (party law)
                _rig.Rotation += -_rig.Rotation * ease;
            }
        }
        Vector2 p = GlobalPosition;
        if (chargeRun)
        {
            // CHARGING PACK lane (round 32, user 2026-12-06: packs that charge across the whole
            // screen, never attack, keep body-check contact damage and leave at the far edge):
            // runs straight along chargeDir. Owning this slot ABOVE escort/ranged/chase makes
            // "never attacks" true BY CONSTRUCTION - a charging body never reaches the spring,
            // slam, grab or shot lanes, so the body-check replicated here is its only bite.
            // Full-freeze law: a frozen charger slides to a halt AND stops biting. The edge exit
            // reads signed progress along chargeDir against the camera's own half-extents (a
            // wrapping world has no "offscreen", so the frame is the exit law); past the far
            // edge the body despawns via the reaper self-despawn precedent below.
            chargeLife -= delta; // lane backstop ONLY: the edge exit is the law, this catches stray bodies
            if (!froz)
                GlobalPosition = g.WrapNearCamera(GlobalPosition + chargeDir * spd * delta); // lane legs ride the same spd chip as every other body: mounts cross fast, goblins quick
            PartyMember touch = g.NearestMemberAny(GlobalPosition);
            if (touch != null && g.WrapDelta(GlobalPosition, touch.GlobalPosition).LengthSquared() < (hitR + g.MEMBER_RADIUS) * (hitR + g.MEMBER_RADIUS) // ROUND 57 PERF (deep-dive pass 2026-12-13): squaring BOTH sides of a non-negative distance compare cannot change which body answers or the tie order (first-encountered minimum still wins), it only drops the sqrt.
                && _contactCd <= 0.0f && !froz) // contact damage is the ENEMY side everywhere: replicate the chase lane's guard, or the charge would read as a free pass-through
            {
                _contactCd = 1.0f;
                g.TakeHit(touch, contactDamage * g.DrinkMul(this)); // Have a Drink!: a burning charger still body-checks softer
            }
            Vector2 f = g.WrapDelta(g.GetCameraCenter(), GlobalPosition); // folded offset from the camera: progress along the lane, seam-safe
            double prog = f.X * chargeDir.X + f.Y * chargeDir.Y;
            double lim = g.GetVisibleHalfExtents().X * System.Math.Abs(chargeDir.X) + g.GetVisibleHalfExtents().Y * System.Math.Abs(chargeDir.Y); // lane reach along a screen axis
            if (prog > lim + 160.0 || chargeLife <= 0.0)
            {
                kind = "dead";
                GlobalPosition = new Vector2(0.0f, -10000.0f);
                Visible = false; // absolute parking is the real despawn: wrap loops would drag it back into frame
                g.ReleaseLiveCount(this); // counted-guarded: a no-op on budget-free horde bodies, a real slot release elsewhere
            }
            return;
        }
        if (kind == "reaper")
        {
            // TEST reaper: chase the nearest ally, DOWN the first body it touches
            // (starts the death-save cycle), then despawn. Attack-proof via its huge hp;
            // damage logic needed. kind "dead" + offscreen = clean despawn without
            // freeing (kill scan drops the registry entry, no XP).
            PartyMember prey = g.NearestMember(p);
            if (prey != null && !froz) // Rewrite Reality: a frozen reaper stalks to a halt
                GlobalPosition = g.WrapNearCamera(GlobalPosition +
                                             g.WrapDelta(GlobalPosition, prey.GlobalPosition).Normalized() * spd * delta);
            PartyMember touch = g.NearestMemberAny(GlobalPosition);
            if (touch != null && g.WrapDelta(GlobalPosition, touch.GlobalPosition).LengthSquared() < (hitR + g.MEMBER_RADIUS) * (hitR + g.MEMBER_RADIUS) // ROUND 57 PERF (deep-dive pass 2026-12-13): squaring BOTH sides of a non-negative distance compare cannot change which body answers or the tie order (first-encountered minimum still wins), it only drops the sqrt.
                && g.OnReaperDown(touch))
            {
                // despawn only when a down actually landed: immune bodies let it lurk
                kind = "dead";
                GlobalPosition = new Vector2(0.0f, -10000.0f);
                Visible = false; // a wrapping world has no offscreen: absolute parking
                                 // loops back into frame, so hidden is the real despawn
                // the counter is owned by the enemy: self-despawn must release its slot
                // too, or every leak would make the live-cap readout drift upward
                g.ReleaseLiveCount(this);
            }
            return;
        }
        if (escort)
        {
            // escort cage (pass 11): hold still until the party can SEE the rescue,
            // then close ON the stranded PC himself. contact chips his HP - whatever
            // survives is what joins - so dawdling on the rescue costs a maimed
            // recruit. they still never swing at the living squad
            if (g.RecruitInView())
            {
                // track the RECRUIT'S LIVE (folded) position, not the spawn-time hold:
                // the PC wraps like every other entity, so a stale absolute point would
                // send the cage shuffling off-world once the beat folds across a seam
                PartyMember pc = g.GetRecruitPending();
                Vector2 goal = pc != null ? pc.GlobalPosition : escortHold;
                Vector2 hold = g.WrapDelta(p, goal);
                float hl = hold.Length();
                if (hl > 18.0f && !froz) // Rewrite Reality: the escort cage holds still (the recruit chip below stays live)
                    GlobalPosition = g.WrapNearCamera(GlobalPosition +
                                   hold.Normalized() * spd * g.GetEscortCrawl() * delta);
                _contactCd -= delta;
                if (hl < 30.0f && _contactCd <= 0.0f && !froz) // Rewrite Reality (2026-12-06 law): a pinned escort never chips the recruit
                {
                    _contactCd = 1.0f;
                    g.EscortHitRecruit(g.GetRecruitPending(), contactDamage * g.DrinkMul(this)); // Have a Drink!: burning escorts chip softer too
                }
            }
        }
        else
        {
            PartyMember m = g.NearestMember(GlobalPosition);
            Godot.Node2D taunt = g.GetTauntBody(GlobalPosition); // Call of the Grave: nearest risen body pulling this body (null = none)
            _contactCd -= delta;
            if (m != null || taunt != null)
            {
                // chase measures the WRAP-short way: an ally just across a seam is
                // 100 px away, not the 2300 px the raw coords would read
                // Call of the Grave taunt lane (user 2026-11-17, widened 2026-11-18): EVERY risen body
                // within TAUNT_PULL yanks the nearby horde, conversions included. The quarry is the NEAREST of squad and taunter (wrap-short, squared
                // compare) so the body still closes on the squad when the grave-call is farther out.
                Godot.Node2D quarry = null; // risen taunt body this frame: null = plain squad chase
                bool chaseUndead = false; // contact lane: the horde chews the risen with REAL hp
                if (taunt != null)
                {
                    if (m == null)
                    quarry = taunt; // no squad in sight: the taunter still owns the chase
                    else
                    {
                    double td = g.WrapDelta(p, taunt.GlobalPosition).LengthSquared();
                    double md = g.WrapDelta(p, m.GlobalPosition).LengthSquared();
                    if (td < md)
                    quarry = taunt; // the grave-call is the closer quarry
                    }
                }
                chaseUndead = quarry != null;
                Vector2 to = g.WrapDelta(p, quarry != null ? quarry.GlobalPosition : m.GlobalPosition);
                float dist = to.Length();
                Vector2 dir;
                float moveSpd = spd; // FAST GOBLIN rewrites this on its spring leg; everyone else runs at spd
                if (kind == "riderbow")
                {
                    // BOW RIDER (user 2026-11-03 follow-up): no more perfect band. It
                    // zig-zags IN toward the squad, then OUT away from it, so short-range
                    // weapons can actually reach it. A small tangential lean keeps the
                    // path zig-zagging rather than shuttling along the same line.
                    // _riderIn is instance-stable: reaches the far bound -> commits in;
                    // reaches the near bound -> commits out; never jitter-reverses.
                    if (dist > RIDER_ZIG_MAX) _riderIn = true;
                    else if (dist < RIDER_ZIG_MIN) _riderIn = false;
                    Vector2 radial = _riderIn ? to.Normalized() : -to.Normalized();
                    Vector2 side = new Vector2(-to.Y, to.X).Normalized() * _riderSide * RIDER_ZIG_SIDE;
                    dir = (radial + side).Normalized();
                }
                else if (kind == "ogre" || kind == "ogre2")
                {
                    // OGRE walks on like the rest until the slam lane commits it: mid
                    // windup it STANDS STILL so the marked circle reads as a readable
                    // telegraph the player can step out of (assistant read of the user's 1 s beat)
                    if (_slamT > 0.0f || _grabT > 0.0f)
                        dir = new Vector2();
                    else
                        dir = to.Normalized();
                }
                else if (kind == "mage" || kind == "mage2") // mage2 SHARES the stand-band lane (user 2026-11-13: "pretty much the same as the first goblin mage")
                {
                    // GOBLIN MAGE (user 2026-11-04: "move close enough to cast their attack, then
                    // try to slowly run away"; user 2026-11-06 playtest: "they move close, stand
                    // there and move away" - the old boundary flip shuttled at the ring: full-speed
                    // CLOSE outside it, half-speed RETREAT inside, and the separation nudge kept
                    // re-crossing it, so the body jittered and never settled on a throw stance).
                    // New lane holds a STAND band at the cast ring: close until inside MAGE_CAST,
                    // slow back-off only when crowded well inside it, otherwise plant and hurl.
                    if (dist > MAGE_CAST)
                        dir = to.Normalized();  // close first
                    else if (dist < MAGE_CAST - 70.0f)
                    {
                        dir = -to.Normalized(); // back off ONLY when well inside the ring
                        dir *= MAGE_LOITER;     // the retreat leg stays a slow shamble
                    }
                    else
                    {
                        // user 2026-11-06 playtest (mage pattern STILL wrong): the frozen
                        // stance read as a still target loosing one lucky ball - the mage
                        // now CIRCLES at the cast ring at a shamble (mini-dance discipline,
                        // MAGE_LOITER fraction), hurling on cadence while it walks, so the
                        // pattern keeps constant pressure instead of one stand-still volley.
                        dir = new Vector2(-to.Y, to.X).Normalized() * MAGE_LOITER;
                    }
                }
                else if (kind == "fastgoblin" || kind == "wolf2")
                {
                    // SHARED COIL-AND-SPRING lane (user 2026-11-09: wolf2 is "similar to that
                    // goblin jumper ... but it will charge from a long distance"): same machine,
                    // per-kind knobs below, and NO hop for the mount.
                    bool springer = kind == "fastgoblin"; // only the goblin springs with a visible hop
                    float coilRing = springer ? FG_TRIGGER : W2_TRIGGER;
                    float coilBeat = springer ? FG_PAUSE : W2_PAUSE;
                    float springDist = springer ? FG_LUNGE_DIST : W2_DASH_DIST;
                    float springSpd = springer ? FG_LUNGE_SPD : W2_DASH_SPD;
                    float springCd = springer ? FG_LUNGE_CD : W2_DASH_CD;
                    // FAST GOBLIN lane (USER behaviour: "rapidly approach the player, pause,
                    // then lunge in a straight line over a set distance"): rush with a sin
                    // prowl wobble inside FG_TRIGGER it COILS (the pause beat, assistant 0.6 s),
                    // locking the straight-line bearing at that moment (USER "straight line");
                    // then it SPRINGS FG_LUNGE_DIST px along the locked line at FG_LUNGE_SPD
                    // (assistant picks), with a JUMP arc on the visual rig only ("maybe you can
                    // work out a jump animation"), hitbox stays on the floor. Landing re-arms
                    // the rush with a FG_LUNGE_CD breath before the next coil.
                    // ROUND 52 (user 2026-12-12): the SPRING MACHINE is frozen too - "enemies that jump still
                    // try to jump, so that needs to be frozen too". A pinned jumper holds its coil: no clock
                    // drain, no state change, no hop arc on the rig - the whole beat replays once the freeze
                    // spends. (The body never advanced mid-lunge already; the ANIMATION was the gap.)
                    if (froz)
                    {
                    	dir = new Vector2(); // feet planted for the whole frozen beat
                    }
                    else if (_fgState == 0)
                    {
                        float fwob = (float)System.Math.Sin(p.X * 0.04 + p.Y * 0.06) * 18.0f; // prowl wobble (assistant pick)
                        dir = (to + new Vector2(fwob * 0.5f, fwob)).Normalized();
                        _fgCd -= delta; // the breath clock only drains while running
                        if (dist <= coilRing && _fgCd <= 0.0f)
                        {
                            _fgState = 1;
                            _fgT = coilBeat;
                            _fgDir = to.Normalized(); // LOCKED at the coil: the lunge never re-aims
                        }
                    }
                    else if (_fgState == 1)
                    {
                        dir = new Vector2(); // the pause beat: feet planted, spring loading
                        _fgT -= delta;
                        if (_fgT <= 0.0f)
                        {
                            _fgState = 2;
                            _fgDone = 0.0f;
                            if (!_fgLeaped)
                            {
                                _fgLeaped = true;
                                GD.Print("[10thAge] (" + kind + ") springs its first straight-line lunge"); // bench audit
                            }
                        }
                    }
                    else
                    {
                        dir = _fgDir; // the locked bearing, straight over the set distance
                        moveSpd = springSpd;
                        _fgDone += springSpd * delta;
                        if (_rig != null && springer) // JUMP animation: the goblin HOPS; the wolf2 mount stays on the floor
                            _rig.Position = new Vector2(0.0f, -(float)System.Math.Sin(System.Math.PI * (_fgDone / springDist)) * FG_HOP);
                        if (_fgDone >= springDist)
                        {
                            _fgState = 0;
                            _fgCd = springCd; // breath between springs
                        }
                    }
                }
                else
                {
                    float wobble = (kind == "goblin" || kind == "goblin2") ? (float)System.Math.Sin(p.X * 0.05 + p.Y * 0.03) * 26.0f : 0.0f; // Goblin 2 prowls the clump too
                    dir = (to + new Vector2(wobble * 0.4f, wobble)).Normalized();
                }
                if (dir.LengthSquared() > 0.0001f && !froz) // Rewrite Reality: pinned bodies (incl. springers mid lunge: BODY never advances) hold the chase
                    GlobalPosition += dir * moveSpd * delta; // draging maul: a dragged body shambles
                GlobalPosition = g.WrapNearCamera(GlobalPosition); // fold instead of walls
                if (dist < hitR + (chaseUndead ? Game.UNDEAD_RADIUS : g.MEMBER_RADIUS) && _contactCd <= 0.0f && !froz) // Rewrite Reality (2026-12-06 law, user: melee/contact must not apply while frozen): a pinned body never body-checks a member or chews a risen
                {
                    _contactCd = 1.0f;
                    if (chaseUndead)
                    g.UndeadHitBy(quarry, contactDamage * g.DrinkMul(this)); // the horde chews the risen with REAL hp: they can be felled
                    else
                    g.TakeHit(m, contactDamage * g.DrinkMul(this)); // Have a Drink!: burning bodies hit 10% softer
                }
                // TIER-3 ranged lanes fire on their own cadence (rider: USER 3 s; mage: assistant
                // pick). Aiming rides the LIVE squad position, same discipline as the mini fans.
                if ((kind == "riderbow" || kind == "mage" || kind == "mage2") && m != null)
                {
                    _shotCd -= delta; // user 2026-11-18: the cadence clock keeps draining while frozen (see the hold below), so a thaw does NOT gift a free volley
                    bool inReach = kind == "riderbow" ? dist <= RIDER_SHOT_RANGE : dist <= MAGE_SHOT_RANGE;
                    if (_shotCd <= 0.0f && inReach && !g.FreezeHold()) // user 2026-11-18 hand-play: "Keeko's ultimate time freeze doesn't stop enemies attacking, if you get close they will still shoot projectiles. This needs to be disabled during the time freeze" - riderbow/mage/mage2 hold their aim while Rewrite Reality runs; the contact + slam lanes hold on the same read now (2026-12-06 law), and the cadence above keeps draining so a thaw gifts at most ONE volley
                    {
                        _shotCd = kind == "riderbow" ? RIDER_SHOT_EVERY : MAGE_SHOT_EVERY;
                        _shotsLoosed++; // 2026-11-06 repeat-fire audit: count this body's volleys
                        if (_shotsLoosed % 3 == 1 && (kind == "mage" || kind == "mage2" || kind == "riderbow"))
                            // prints volley 1/4/7/... per body: a body that only ever fires once
                            // prints ONCE; a body running its cadence prints every 3rd ball
                            GD.Print("[10thAge] (shot+) " + kind + " loosed volley " + _shotsLoosed);
                        Vector2 aim = g.WrapDelta(GlobalPosition, m.GlobalPosition).Normalized();
                        if (kind == "riderbow")
                            g.SpawnBulletArrow(GlobalPosition, aim * RIDER_ARROW_SPEED, rangedDamage, true); // user 2026-11-06: rider arrows ride the RED-OUTLINE variant so the volley reads as an enemy projectile at a glance
                        else if (kind == "mage2")
                        {
                            // ICE-SPIKE VOLLEY (user 2026-11-13: mage2 is the mage's twin but "fire out
                            // three ice spikes instead of a fireball"): THREE smaller spikes fanned +/- MAGE2_SPREAD_DEG
                            // around the LIVE aim - same cadence / STAND band / stat card as the mage; per-spike
                            // MAGE2_DMG_MUL keeps the volley at the fireball's pressure; the spikes ride the fireball
                            // lane at their OWN ice_spike.png art at MAGE2_FIRE_MS scale - ordinary missiles, so the
                            // melee trio can still shatter them
                            for (int sp = -(MAGE2_SPIKES / 2); sp <= MAGE2_SPIKES / 2; sp++)
                            {
                                float sa = (float)sp * MAGE2_SPREAD_DEG * 0.0174532925199485f; // deg -> rad
                                Vector2 sav = new Vector2(aim.X * (float)System.Math.Cos((double)sa) - aim.Y * (float)System.Math.Sin((double)sa),
                                                          aim.X * (float)System.Math.Sin((double)sa) + aim.Y * (float)System.Math.Cos((double)sa));
                                g.SpawnBulletFire(GlobalPosition, sav * MAGE2_ICE_SPEED, rangedDamage * MAGE2_DMG_MUL, MAGE2_FIRE_MS, true); // user 2026-11-18 hand-play: HALVED size + a bit faster (190 px/s); iceArt stays TRUE - the "fireball" sighting was a null-tex fallback, the same-day rail is provably wired
                            }
                        }
                        else
                            g.SpawnBulletFire(GlobalPosition, aim * MAGE_FIRE_SPEED, rangedDamage);

                        if (!_firedShot)
                        {
                            // fx-feel10 bench evidence: first loose prints once per ranged body
                            _firedShot = true;
                            GD.Print("[10thAge] (shot) " + kind + " loosed its first " + (kind == "mage" ? "fireball" : kind == "mage2" ? "ice spikes" : "arrow"));
                        }
                    }
                }
            }
            // TIER-4 OGRE slam lane (user 2026-11-05): inside the cast ring it MARKS the
            // area on itself - the circle LOCKS where it marks (assistant read: the beat
            // is a dodge window), stands through the 1 s windup (USER), then lands the
            // 25 damage (USER) through Game.SlamArea, which rides the TakeHit defence lane.
            if (kind == "ogre" || kind == "ogre2")
            {
                _slamCd -= delta;
                if (_slamT > 0.0f && !froz) // Rewrite Reality (2026-12-06 law, user: ogre attacks freeze too): a pinned ogre holds its windup - the telegraph stays painted at its LOCKED point and the blast waits for the thaw
                {
                    _slamT -= delta;
                    if (_slamDisc != null)
                    {
                        // the disc tracks the LOCKED point fold-relative to THIS body, so
                        // even a separation nudge across a seam keeps the telegraph in frame
                        _slamDisc.Position = g.WrapDelta(p, _slamPos);
                        float frac = 1.0f - _slamT / OGRE_SLAM_TELE; // fill deepens across the windup
                        _slamDisc.Set("modulate", new Color(0.85f, 0.15f, 0.12f, 0.12f + 0.30f * frac));
                    }
                    if (_slamT <= 0.0f)
                    {
                        int blasted = g.SlamArea(_slamPos, OGRE_SLAM_R, OGRE_SLAM_DMG);
                        g.SpawnOgreSlamFx(_slamPos, OGRE_SLAM_R); // the cracked-earth beat paints at the LOCKED slam point (pure VFX: TakeHit already committed)
                        GD.Print("[10thAge] (slam) ogre slam lands: " + blasted + " bodies in the blast");
                        _slamCd = OGRE_SLAM_CD;
                        if (_slamDisc != null)
                            _slamDisc.Visible = false;
                    }
                }
                else if (!froz && _slamCd <= 0.0f && m != null && g.WrapDelta(p, m.GlobalPosition).LengthSquared() <= OGRE_CAST * OGRE_CAST) // Rewrite Reality (2026-12-06 law): a pinned ogre never locks a new slam; _slamCd keeps draining so the thaw opens the beat // ROUND 57 PERF (deep-dive pass 2026-12-13): squaring BOTH sides of a non-negative distance compare cannot change which body answers or the tie order (first-encountered minimum still wins), it only drops the sqrt.
                {
                    // lock on THIS body's wrap fold: the slam point rides the same fold as
                    // the ogre, so a seam can never park the telegraph off-frame
                    _slamT = OGRE_SLAM_TELE;
                    _slamPos = p + g.WrapDelta(p, m.GlobalPosition);
                    if (_slamDisc != null)
                    {
                        _slamDisc.Visible = true;
                        _slamDisc.Position = g.WrapDelta(p, _slamPos);
                    }
                    GD.Print("[10thAge] (slam) ogre winds up: circle marks the slam area");
                }
            }
            // OGRE2 hurl lane (user 2026-11-11: "when ogre2 gets close to an enemy from tier 1,
            // he will pick them up and throw them at the player"): the lift beat stands it still
            // (the walk branch reads _grabT), then CONSUMES the tier-1 victim the reaper way
            // (kind "dead" + hidden + parked: the kill scan drops the registry slot, NO XP, NO
            // gem, live count released once via the ownership flag) and HURLS it at the nearest
            // ally through Game.SpawnBulletThrown - the flying goblin rides the ENEMY missile
            // pool, so the melee trio can SMASH it for free (same rail as every volley).
            if (kind == "ogre2")
            {
                _throwCd -= delta;
                if (_grabT > 0.0f && !froz) // Rewrite Reality (2026-12-06 law): a pinned ogre2 holds the lift AND the hurl - the quarry stays in hand until the thaw
                {
                    _grabT -= delta;
                    // GRAB-YANK beat (user 2026-11-12 hand-play: "a quick animation where the goblin he grabs
                    // is moved towards ogre2's hand, then is thrown at the player"): the lifted body's ART
                    // child walks to the hand as the beat counts down. The NODE keeps its own lane - the
                    // hitbox and the kill scan stay put - so this is visual only, and frac 1 lands the art
                    // exactly ON the hand the hurl below leaves from.
                    Enemy lift = _GrabbedVictim(g);
                    if (lift == null)
                    _grabId = -1L; // the quarry died mid-lift: nothing left to hold
                    else
                    {
                        PartyMember prey = g.NearestMember(p);
                        Vector2 aim = new Vector2(1.0f, 0.0f);
                        if (prey != null)
                        aim = g.WrapDelta(p, prey.GlobalPosition).Normalized();
                        _grabHand = p + aim * OGRE2_HAND_R + new Vector2(0.0f, -OGRE2_HAND_LIFT); // the hand rides the aim line so the throw reads as ONE motion
                        if (lift._spr != null)
                        {
                            float frac = 1.0f - _grabT / OGRE2_GRAB_TELE; // the yank tightens across the beat
                            lift._spr.Position = g.WrapDelta(lift.GlobalPosition, _grabHand) * frac; // wrap-safe: the art walks the SHORT way to the hand
                        }
                    }
                    if (_grabT <= 0.0f)
                    {
                        Enemy hurl = _GrabbedVictim(g); // the body the yank already owns
                        if (hurl == null)
                        hurl = g.NearestTier1Victim(p, OGRE2_GRAB_R); // the lift lost its quarry: fall back to whatever is still in reach (the old law)
                        if (hurl != null)
                        {
                            Vector2 vp = _grabHand; // the hurl LEAVES THE HAND: the yank parked the art there, so the projectile and the art agree
                            PartyMember prey = g.NearestMember(p);
                            Vector2 aim = new Vector2(1.0f, 0.0f);
                            if (prey != null)
                            aim = g.WrapDelta(p, prey.GlobalPosition).Normalized();
                            // consume the victim (the TEST reaper precedent above): no death cycle, no XP,
                            // no gem - the goblin leaves the field IN the ogre's hand instead
                            hurl.kind = "dead";
                            if (hurl._spr != null)
                            hurl._spr.Position = new Vector2(); // the yank leaves no leftover on the body the field took
                            hurl.Visible = false;
                            hurl.GlobalPosition = new Vector2(0.0f, -10000.0f);
                            g.ReleaseLiveCount(hurl); // ownership flag: the kill scan re-release is safe
                            _grabId = -1L; // the lift is spent: nothing is held past the hurl
                            g.SpawnBulletThrown(vp, aim * OGRE2_THROW_SPD, OGRE2_THROW_DMG, OGRE2_THROW_SPIN);
                            _throwCd = OGRE2_THROW_CD;
                            GD.Print("[10thAge] (throw) ogre2 hurls a goblin at the party");
                        }
                        else
                        _throwCd = OGRE2_THROW_CD; // beat spent: the lifted body walked out of reach
                    }
                    }
                else if (!froz && _throwCd <= 0.0f && g.NearestTier1Victim(p, OGRE2_GRAB_R) != null) // Rewrite Reality (2026-12-06 law): a pinned ogre2 never starts a lift
                {
                    _grabT = OGRE2_GRAB_TELE; // commit the lift; the next beat resolves the hurl
                    Enemy lift = g.NearestTier1Victim(p, OGRE2_GRAB_R); // the body the yank owns across the beat
                    _grabId = lift != null ? (long)lift.GetInstanceId() : -1L; // GetInstanceId is ulong: the ledger stays long, like the bee ledger
                    _grabHand = new Vector2(); // stale hand until the first yank frame repoints it
                    GD.Print("[10thAge] (grab) ogre2 lifts a goblin: hurl winding up");
                }
            }
            // downed bodies are still run into even though nobody chases them
            PartyMember hitAny = g.NearestMemberAny(p);
            if (hitAny != null && hitAny.downed &&
                g.WrapDelta(p, hitAny.GlobalPosition).LengthSquared() < (hitR + g.MEMBER_RADIUS) * (hitR + g.MEMBER_RADIUS) && _contactCd <= 0.0f && !froz) // Rewrite Reality (2026-12-06 law): a pinned body never runs into a downed one // ROUND 57 PERF (deep-dive pass 2026-12-13): squaring BOTH sides of a non-negative distance compare cannot change which body answers or the tie order (first-encountered minimum still wins), it only drops the sqrt. - this body-check test runs for every horde body every frame
            {
                _contactCd = 1.0f;
                g.TakeHit(hitAny, contactDamage * g.DrinkMul(this)); // Have a Drink!: burning bodies hit 10% softer
            }
        }
        // separation: spatial-hash ring (perf fix 2026-11-16). The rail above used to walk
        // the WHOLE registry per enemy - O(n^2), what made 100+ body waves crawl. Game
        // rebuilt 40 px cells at the top of its _Process, so this reads only the 3x3 ring
        // around the body: with 40 px cells, a neighbour inside the 20 px shove radius can
        // never sit outside the ring, so the push is the same one the old loop made.
        if (!froz) // Rewrite Reality: no separation shove from a pinned body either
        {
            int cxr = (int)System.Math.Floor(p.X / 40.0f);
            int cyr = (int)System.Math.Floor(p.Y / 40.0f);
            for (int oy = -1; oy <= 1; oy++)
            {
                for (int ox = -1; ox <= 1; ox++)
                {
                    int k = g.SepCellHead(cxr + ox, cyr + oy);
                    while (k >= 0)
                    {
                        Godot.Node2D n = g.SepBody(k);
                        int nk = g.SepNext(k);
                        if (n != this)
                        {
                            Vector2 e = n.GlobalPosition;
                            float d2 = (e - p).LengthSquared();
                            if (d2 < 400.0f && d2 > 0.0001f)
                                GlobalPosition += (p - e).Normalized() * 14.0f * delta;
                        }
                        k = nk;
                    }
                }
            }
        }
        // (the hurt-flash / frost / white chain now runs UPNEAR the top of _Process - see the ROUND 54 hoist note there)
        // ROUND 14 ELITE MARK pulse: the blue rim breathes so the mark reads as GLOW, not paint.
        // Runs AFTER the hurt-flash / frost / white-reset branch, so a body that is frozen or being
        // hit still shows its elite rim - the user must always be able to see what is elite. The
        // rim stays blue while everything else tints. Modulate only, never a stat.
        if (elite)
        {
            _haloT += (float)d;
            float a = 0.78f + 0.2f * Mathf.Sin(_haloT * 3.2f); // ROUND 16: alpha floor 0.58 (was 0.25) - the rim never dips toward clear (retune by eye)
            if (_halo != null)
                _halo.Modulate = new Color(0.35f, 0.55f, 1.6f, a);
            if (_haloRect != null)
                _haloRect.Modulate = new Color(0.35f, 0.55f, 1.6f, a);
        }
    }

    // RE-ANCHOR hook: Game.ShiftSubtree moved this body by the wrap step, so the
    // absolute world coords held across frames ride along — a locked slam point or
    // odometer checkpoint left behind sits one whole period off after the shift.
    public void ShiftWorld(Vector2 d)
    {
        _slamPos += d;
        _lastMovePos += d;
    }
}


