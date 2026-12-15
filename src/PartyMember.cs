using Godot;



/// <summary>

/// One party member: HP, auto-attack driven by signature-weapon parameters, and the

/// down/death-save/revive state fields (the state machine itself lives in Game).

/// Baldrun = wide ~150 deg arc cleave (FULL damage to every body in the fan - the

/// split was dropped user 2026-10-23, the maul was weaker than every other verb once

/// a few bodies crowded the group);

/// Mosiah = narrow fast rapier (PIERCE FROM BASELINE, user 2026-12-01: the thrust already rakes a second body);

/// Asper = longbow (party-side shot pool, multishot fan); Alvora = Spirit Guardians

/// (a ring that pulses around the caster: FULL damage to every body inside, not split).

/// </summary>

public partial class PartyMember : Godot.Node2D

{

	// [Export] IS REQUIRED, not cosmetic: the export packer only serializes [Export]-annotated

	// C# properties into the PCK, so a plain-public scene override (Main.tscn's Baldrun/Mosiah

	// blocks) silently vanishes in a standalone build (2026-10-21 demo bug: exported game ran

	// with displayName="Member", isLeader=false, art lookup miss, boss HP defaults).

	[Export] public string displayName = "Member";

	[Export] public string weaponName = "Maul";

	[Export] public int memberIndex = 0;

	[Export] public bool isLeader = false;



	[Export] public float maxHp = 60.0f;

	[Export] public float baseSpeed = 185.0f;



	[Export] public float weaponDamage = 10.0f;

	[Export] public float cooldown = 1.15f;

	[Export] public float range = 95.0f;

	[Export] public float arcHalf = 1.05f; // half-arc radians: wide = maul, narrow = rapier

	// ---------- kit verbs ----------

	// The kit is DATA on the member, not a new system: M1 shipped two melee verbs keyed on

	// the fan width (arcHalf > 0.5 rad = cleaver fan, and since the user 2026-10-23

	// rebalance its fan takes FULL damage per body, no split; narrower = rapier

	// lane with pierce). M2 adds a projectile verb (Asper's longbow): it fires the Game's

	// PARTY-SIDE shot pool (SpawnShot), aims at the CLOSEST enemy in sight, and multishot

	// fans extra bolts out of the same commit. The arc test alone cannot carry a third verb,

	// so the kit name is the switch and arcHalf stays purely a melee property. M2 adds a THIRD

	// verb for the cleric (Alvora's Spirit Guardians): a persistent ring of spirits around the

	// caster that pulses on the weapon cooldown. Radius rides the reach stat and the pulse rides

	// the cooldown, so both of its ranks reuse the AREA and ATTACK_SPEED tags like every other

	// reach and speed track; the damage is NOT split by count (user rule 2026-10-22) - every body

	// inside takes the full hit. The maul's fan dropped its split too (user 2026-10-23), so both

	// heavy AoE verbs now bite crowds at full strength. Warding light is GONE (user 2026-10-23

	// swapped it for offense): the cleric's fourth track is guiding light, a VULNERABILITY

	// mark - ring-caught bodies take +10%/rank damage from every source for a window.

	[Export] public string weaponKit = "melee"; // "melee" | "shot" | "aura" | "summon" | "shield" | "axe" | "dagger"
		// ROUND 50 ROLE TAG lane (user 2026-12-12: "maybe we should introduce a tag kind of system where
		// we can tag characters as melee or ranged for future changes?"): ONE tag per seat - melee/ranged
		// retunes read this INTENT, never ad-hoc name lists. Empty = self-fills from displayName at first
		// MeleeRole() call (MeleeRole below), so Main.tscn needs no per-seat lines today AND a PCK override
		// can still pin a seat's tag later.
		[Export] public string roleTag = "";

	[Export] public float projSpeed = 340.0f;  // px/s a bug projectile travels

	[Export] public float projLife = 2.2f;     // seconds a bolt may fly before it expires

	// firebolt kit knobs (Stack, user 2026-10-30): a hit sets a burn window on the body (dps x

	// seconds, Combatant.Burn); cinderRank = cinder bloom rank: bodies set on fire burst on death. The

	// DoT dps scales with the damage card at the call site (stat[ATTACK_DAMAGE] is the card

	// product; crits and ults stay per-swing like every other weapon)

	[Export] public double burnDps = 0.0;   // damage/sec stamped on bodies this member hits (0 = no burn)

	[Export] public double burnDur = 0.0;   // seconds that burn runs; linger flame cards raise it

	[Export] public int cinderRank = 0;      // cinder bloom rank: burning bodies burst on death

	// Wash's shield throw (user 2026-10-31): hits nearest prey in its SHORT reach, then bounces body

	// to body: base ONE bounce (hits 1, bounces to 1 more - user), extra rebounds card adds +1/rank.

	// Hop range GROWS with the rebound rank now (160 base + 96 px per extra rank, flight lane below):

	public int shieldBounce = 1;      // bounces after the first body (base + extra rebounds ranks)
	// user 2026-11-02 (Wash leader seat "Inspiring Leader"): ANY max-HP raise must also raise CURRENT
	// hp to match. The tracked ceiling below rides EffMaxHp() live, so the lane covers the seat
	// bonus (+15 for ALL allies while Wash leads) AND every grant this class can ever see.
	float _hpMaxSeen = -1.0f; // highest EffMaxHp seen since the last withdrawal; -1 = not yet seen

	static readonly double SHIELD_HOP = 160.0; // BASE px a bounce may hop. fx-feel9 (user: "it should just not even try to bounce if they are too far away"): the flight lane now NEVER widens this with rank - the rebound upgrade buys bounce COUNT only
	// Wash hurl speed (user 2026-11-02: "far too quickly so it looks terrible... smooth bounce between enemies"): px/s of VISIBLE travel; PURE MOTION, damage model untouched
	static readonly double SHIELD_HURL_SPEED = 340.0; // assistant pick: a 160 px hop ~0.47 s, a 60 px hop ~0.18 s - readable, never the old 0.09 s blur
	static readonly float SWEEP_ART_MUL = 1.3f;  // 2026-11-09 (user: the sweep is "way too big ... covers everything else on the screen"): the crescent box used to be 2.0 x EffRange, so its outer edge sat exactly ON his true reach - it was never offset, the art simply curls ~265 deg while the fan it bites is ~149. The box now spans 1.3 x reach: the swing reads INSIDE the area it actually hurts. Assistant pick - retunable
	static readonly float SWEEP_ART_ALPHA = 0.55f; // 2026-11-09 (user: "make it semi-transparent"): a hint of a swing instead of a wall of paint hiding the horde; assistant knob
	static readonly float SWEEP_ART_PUSH = 0.48f; // 2026-11-09 hand-play FOLLOW-UP (user: "the size is better, but it's a bit too close to his body ... if it's moved further out to match his hitbox I think we should be good"): the crescent is texture-CENTRED at the body, and measured sweep.png puts its belly at ~51-73 px off that pivot, so at SWEEP_ART_MUL 1.3 the band topped out ~96 px while the blades bite out to EffRange (Baldrun 130 px) - the effect read as wrapping HIS torso, not the prey. The pivot now rides 0.26 x reach OUT along facing, which lands the leading edge ON the hitbox ring. MEASURED follow-up 2026-11-09b (user: "still not quite there, enemies are just slightly outside the range still"): sweep.png puts its outer edge only ~50 px off the pivot ALONG facing (the ~73 px extremes are the band's TAILS, curled back past the ~149 deg fan it bites), so at 0.26 the drawn band topped ~100 px against his 130 px EffRange. PUSH now 0.48 x reach, which lands it at ~129 px = the ring. Art itself unchanged (its belly already faced the prey). Assistant knob - retunable
	static readonly double SHIELD_BOUNCE_SPIN = 0.07; // 2026-11-09 retune (user: "the first shield throw is perfect, slightly reduce the number of spins after bouncing so it's a little less crazy"): the drumroll term on BOUNCE legs drops 0.10 -> 0.07 rad/px, the base 0.045 drift keeps the first throw as approved; assistant knob // EXTRA rad/px a disc tumbles on BOUNCE legs (after its first bite): the base 0.045 drift keeps the first throw readable, every bounce DRUMROLLS (user 2026-11-08: "make the shield spin when it bounces off an enemy to another"); assistant knob

	// authored armour base (Wash 1 armour, user 2026-10-31): the ARMOUR tag seeds at BASE then adds

	// this per-PC number; the flat-subtract lane with never-below-1 floor lives in Game.TakeHit.

	[Export] public double baseArmour = 0.0;    // per-PC armour seeded into the ARMOUR tag

	// Bruno's throwing axes (user 2026-10-31): base ONE crescent per beat (a half-arc the axe

	// traces OUT and boomerangs back over, raking everything within the blade band once per

	// crescent: out leg + back leg share the path, so one pass of one blade); the extra-axes

	// card adds one more crescent per rank, arcs ALTERNATING top/bottom of the throw line.

	// Kit fields like pierce/guidingLight, NOT tag slots: crescents/area/bleed are BODY

	// lanes; bleed is its OWN status pair mirroring burn (the fire DoT lanes stay Stack-only).

	[Export] public int axeN = 0;        // extra crescents per volley (0 = base one axe)

	[Export] public int axeSize = 0;    // size ranks: blade disc + band read 1.0 + 0.30 * rank (2026-12-04 re-tune)

	[Export] public int bleedR = 0;     // bleed rank: hit bodies bleed like the fire DoT

	public double orbitT = 0.0;         // "Axes Away!" spin clock: seconds of orbit left (Game sets)

	double orbitAng = 0.0;              // spin angle: blades ride orbitAng + i * 2pi/blades

	// fx art (2026-11-01 art pass): per-PC effect sprites on the Main.tscn exports; "" = greybox

	// exactly as shipped. Data-driven like weaponKit: only the listed PCs build the armature.

	[Export] public string meleeFxArt = ""; // shared melee commit flash (Baldrun sweep arc / Mosiah rapier sliver)

	[Export] public string axeFxArt = "";   // Bruno: crescent volley flash + "Axes Away!" spin blades

	[Export] public string shieldFxArt = ""; // Wash: hurl disc caught mid-hurl on the commit

	[Export] public string vialFxArt = ""; // Stack (chef): hot-sauce vial poured at the throw commit — the firebolt leaves the vial's mouth, the bottle itself never flies

	// Alvora Spirit Guardians art (user 2026-11-02: "alvora_spirit - literally a sprite of Alvora...
	// tint it a spectral blue and shrink it down to about 1/3 of the size"): set on the ALVORA node in
	// Main.tscn; the six ring motes then ride that art instead of the twilight-violet ColorRect greybox
	// (tint + 1/3 scale live at the build below; damage, pulse and ring ranks untouched).
	[Export] public string spiritFxArt = ""; // Alvora: Spirit Guardians mote art (spectral-blue tinted)

	// Keeko "Nexus" (user 2026-11-14: "her BOOK, a wizard... 32-bit book floats above her head where attacks
	// originate, similar to what we did for Stack"): the arted tome rides a sine bob over the head and is the
	// DRAWN origin of every Nexus beam. Data-driven like every other fx export: only the Keeko node sets this.
	[Export] public string bookFxArt = ""; // Keeko (wizard): floating Nexus tome art (beam origin)


	// Keeko "Nexus" BEAM lance (2026-11-14 art rail, user pick "I actually really like 4 the most":
	// the star-less purple/white crackle lance, converter-cut to a 128x15 transparent PNG): the drawn
	// band stretches along the tome->prey lane, so the cut's flat left end sits at the book and its
	// taper reads out toward the wounded body. Only the Keeko node sets this; empty string = fallback band.
	[Export] public string beamFxArt = ""; // Keeko (wizard): Nexus beam lance art (drawn along each hitscan lane)
	Godot.Sprite2D _meleeFx = null;

	Godot.Sprite2D _vialFx = null; // Stack: one vial slot, posed at the shot commit (mirrors _meleeFx)

	// Keeko "Nexus" kit (2026-11-14): the floating book + up to FOUR instant beam slots (1 base + 3 Split
	// Beams ranks; PICK_RANK_CAP caps the card at rank 3 so a fifth slot can never be asked for). The beam
	// art rail CLOSED 2026-11-14 (user picked the star-less crackle lance, installed at res://art/fx/keeko_beam.png): the lanes are TextureRect slots stretched to the tome->prey span, with the old indigo-cyan ColorRect as the art-absent fallback (band width BEAM_BAND_PX is an assistant pick, retune by eye).

	Godot.Sprite2D _bookFx = null;

	Godot.Control[] _beamFx = null; // 4 slots: TextureRect on the art rail, ColorRect fallback when the art is absent (Control is the shared base so both ride the same draw lane)

	Godot.ColorRect _cannonFx = null; // Hew Thunder Cannon flash band: ONE slot, pure ColorRect (no art-rail lane shipped for the kit yet)

	// Keeko kit fields: ranks ride Game's OPT_BEAM/OPT_REACH rows (50-wide tables, rows 45-49) exactly
	// like the axe/shield lanes ride their own columns; px maths live at the commit site.

	public int beamTargets = 0; // Split Beams: one more enemy targeted per rank, each with its own hitscan line

	public double beamReach = 0.0; // Arcane Reach rank: +10% beam reach per rank riding EffRange (knockback retired at the 2026-11-14 hand-play pass - user "I actually don't like the knockback")
	// Hapi kit fields (2026-11-17): ranks ride Game's OPT_PILLAR/OPT_PLAGUE/OPT_PEST rows (52-54, the

	// 55-wide tables PD1 widened) exactly like the beam lane rides OPT_BEAM; convT is the ult clock.

	public int pillarTargets = 0; // Multi-Flame: one more enemy column per rank (lane cap 4 per volley)

	public double pillarR = 0.0; // Greater Pestilence rank: committed column radius PILLAR_R x (1 + 0.15 x rank)

	public double plagueR = 0.0; // Necrotic Plague rank: the FLAME coughs per second at PLAGUE_CHANCE x rank (Game lane, rebalanced 2026-11-18) + lengthens itself

	public double convT = 0.0; // Bring Out Yer Dead!: 10 s conversion window (decays beside ultT; Game reads it on kills)

	float _bookT = 0.0f; // book bob clock (decays with real delta in _Process)

	private readonly float BEAM_HALF_PX = 14.0f; // hitscan lane half-width (assistant pick, retune by eye)


	private readonly float BEAM_BAND_PX = 18.0f; // drawn lance band thickness (assistant pick on the 128x15 cut, retune by eye)
	// fx-feel10: the single disc sprite is gone - art lives in _shldArt, one per slot.

	Godot.Sprite2D[] _axeFx = null; // 5 SPIN blade slots (fx-feel8: the crescents got their OWN set so the default attack can run WHILE the ult spins - user: "allow him to continue his default attack while his ultimate is up")

	Godot.Sprite2D[] _cresFx = null; // 5 crescent blade slots: their own art set, so the spin and a volley never fight over one frame's placement

	// 8 claw strike slots: Athios's CLAW LINE rides its own set, so the stamps never fight _meleeFx or
	// the crescent set for a slot (fx-feel law, Bruno's _cresFx precedent: a variable-size march never
	// shares a slot for a frame's placement). 8 = headroom over the per-rank ceiling: clawStrikes 2 (authored
	// on the node) + 3 Primal Might ranks + 1 Beastial Rage = 6 max, so the clamp never comes close.
	static readonly int RAKE_SLOTS = 8;
	Godot.Sprite2D[] _rakeFx = null;
	Godot.Sprite2D _muzzleFx = null; // Thunder cannon muzzle stamp: cannonFxArt lane; null = ember ColorRect band is the whole shot (assistant pick, retune by eye)
	Godot.Sprite2D[] _splashFx = null; // Thunder EXPLOSION stamp at the prey (single slot now: the blob art scales to the blast ring - user 2026-11-23: "it shouldn't be a star... just scaling up the current FX"; claw-v5 member-anchored: the slot stays a body child, the hook stamps the world coord)
	Godot.Sprite2D _flashFx = null; // Muzzle BURST at the muzzle (SEPARATE art: the beam's Scale.x stretch would smear a welded flash); null = beam alone is the whole shot
	float _splashT = 0.0f; // splash stamp visibility timer: own clock, the cannon kit never arms _fxT
	Godot.Node2D[] _blastNodes = null; // pending-blast snapshot: the live bodies the splash ring may punch (user 2026-11-24)
	bool _blastPending = false;      // a blast is armed and waiting for its resolve beat in _Process
	double _blastT = 0.0;            // the pending blast countdown (seconds)
	double _blastHalf = 0.0;         // the ring damage at the beat: half the blast, captured at the shot
	double _blastR = 0.0;            // the upgrade-widened ring radius, captured at the shot
	Vector2 _blastPos = new Vector2(); // the MAIN prey world coord the ring is centered on (captured at the shot)

	float _fxT = 0.0f; // commit-fx visibility timer: decays with the world clock, hides sprites off-beat

	// user 2026-11-01 art/feel pass (user's bug batch): crescent blades are TRAVELLING hitboxes

	// - the flight state rides the member, the _Process block below advances it every frame, and

	// damage lands at the blade's own position: what is ON SCREEN is what damages.

	// (assistant pick: travel adds NO Rng draws; the volley still rolls once at commit, so the

	// Rng stream is untouched and the smoke stays comparable to the pre-fix runs)

	// (assistant pick: 0.85 s per volley since the loop path is twice the old half-arc - the

	// user asked for the WHOLE boomerang out and back on screen, not a longer beat; still pure motion, NO extra Rng draws)

	// NOTE: the tick section has no commit locals, so the flight re-reads GetEnemies() and its

	// own position itself; the spin clock owns the same _axeFx slots, so the flight freezes

	// while orbitT runs and resumes when that clock expires - neither lane steals frames

	// NOTE: one bite per body per crescent (memo bit 1<<c); bit 256 tallies uniques for the

	// print. crescents max at 5 slots so the bits never collide, and the memo is indexed by the

	// stable enemy-list index (dead bodies keep their slot and skip on the kind check)

	// NOTE: same as the rake lane, an empty clearing never stalls the beat: the blades still fly

	// (assistant pick: the catch bite at flight end re-samples GetEnemies() at the member's own

	// position - the old release sample, once per blade, so a body that only straddled the

	// release ring still gets exactly one honest bite)

	// Wash's shield HURLS visibly from himself, LIVE (user 2026-11-02 fx-feel6: the throw "goes
	// through enemies and seems to bounce at their set distance instead of hitting the enemy and
	// bouncing. It also applies the damage immediately instead of on hit (like it should do similar
	// to Bruno's)"): NO baked polyline, NO instant-at-commit damage. The commit only speaks for the
	// prey and looses the disc; the _Process chase homes on LIVE positions, bites ON ARRIVAL (Bruno-
	// style: the damage lands where the disc actually is) and picks the next hop at the hit itself.
	// 2026-11-02: hurl legs run at CONSTANT SHIELD_HURL_SPEED px/s (user smooth-bounce fix)

	// NOTE: the bounce ramp is FLAT 75% per hop (user: first body full, second and every body

	// after it 75%) - it does not compound to 0.75^n

	// Brook's dagger art spans the jab corridor on BOTH jabs; the second repeats the first line

	// ROUND 13 (user: "When Bruno's attack speed is too high ... his axes don't finish their arc and
	// return before the new ones start they just vanish and start again. This caused him to do no
	// damage at all at times. His attacks should always finish, even if it means there are axes
	// constantly flying everywhere"): the crescent volley is no longer ONE record that the next
	// beat overwrites (that CANCELLED whatever was mid-arc, so a beat that had already rolled its
	// damage bit for nothing). The volley state is a small RING: overlapping volleys fly and bite
	// side by side, each record with its own CRESCENT_ART art slots, so a blade is never reparented
	// to a new throw mid-arc.
	
	const int CRESCENT_VOLLEYS = 8; // ROUND 16: 5 -> 8 records. Deeper AS made the ring's FALLBACK path (the record closest to landing) the common case, so a beat traded places with an arc still mid-flight; a wider ring keeps overlaps honest.
	
	const int CRESCENT_ART = 5; // blade slots per record (base one axe + the extra-axes ranks)
	
	float[] _cresDur = new float[CRESCENT_VOLLEYS]; // active-volley flag PER RECORD: total flight seconds (0 = record empty)
	
	float[] _cresT = new float[CRESCENT_VOLLEYS]; // flight seconds left on the current volley
	
	double[] _cresA0 = new double[CRESCENT_VOLLEYS]; // prey-line angle: the loop's WIDEST point rides this at mid-flight
	
	float[] _cresR = new float[CRESCENT_VOLLEYS]; // loop's max radius (mid-flight bulge): rides the prey line, clamped like the rake
	
	float[] _cresBand = new float[CRESCENT_VOLLEYS]; // blade disc + band depth: grown by the size card
	
	float[] _cresLo = new float[CRESCENT_VOLLEYS]; // user 2026-11-06: the loop's FLOOR radius (launch + catch frames) - the art never sits at his feet, and the hitbox is a disc
	
	double[] _cresDmg = new double[CRESCENT_VOLLEYS]; // the volley-wide roll the flying blades bite with
	
	int[] _cresNC = new int[CRESCENT_VOLLEYS]; // crescents flying this volley (base one + extra-axes ranks)
	
	bool[] _cresBled = new bool[CRESCENT_VOLLEYS]; // bleed stamp carries onto the flight bites
	
	int[] _cresBit = new int[CRESCENT_VOLLEYS]; // unique-body tally: printed the moment the flight lands
	
	// ROUND 16 (user hand-play 2026-11-27: "nothing was killing anything at all" deep in the run): the
	// crescent and spin bite memos used to be BITMAPS INDEXED BY LIST SLOT. Game's kill scans
	// RemoveAt-compact _enemies in the SAME frame the sweep runs in, so the moment a body dies
	// every later index names a DIFFERENT body and a remembered bit silently skips a live one.
	// Worse, both maps were fixed at 64 entries, so past body 64 nothing was remembered AND never
	// bitten at horde density - the lane stopped eating anything at all as the stage thickened.
	// Bite memory now rides the BODY (see Combatant.cs biteGen/biteMask/spinGen/spinMask):
	// compaction cannot alias it and horde density cannot cap it. One honest bite per crescent
		// per volley is kept exactly as before, just remembered where it cannot be misread.
	int[] _cresTag = new int[CRESCENT_VOLLEYS]; // ROUND 16: the volley tag this record was armed with (0 = never armed)
	
	private static int _cresGenNext = 0; // ROUND 16: running crescent tag, SHARED across members so two throwers never hand a body the same tag
	
	// ROUND 13: the crescent art is hidden off-beat only when the WHOLE ring is empty - a flight-clock
	// guard on ONE record used to clip a second volley that was still mid-spindle.
	private bool CrescentIdle()
	{
		for (int vi = 0; vi < CRESCENT_VOLLEYS; vi++)
			if (_cresDur[vi] > 0.0f)
				return false; // a record is still flying: keep its blades on the page
		return true;
	}

	// ult fix (user 2026-11-01 follow-up): the spin blades were PERMANENTLY visible

	// (the art block in _Process was MISSING BRACES - the clock check guarded only the

	// angle line, so the blades sat on the 70 px ring EVERY frame of the run, which is

	// what the user saw as axes parked on either side of Bruno) and raked NOTHING (the

	// beat commit sampled bodies at the commit instant only, inside a ring the hugging

	// horde stands INSIDE of: the gate smokes printed zero (spin) rakes across two casts).

	// The fix arms a TRAVELLING hitbox sweep in the tick below: the blades bite at their

	// OWN positions every frame while the clock runs, ONE shared roll per cast (the spin

	// is one action like every single-commit weapon), ONE honest bite per body per blade

	// per CIRCLE (the bite bits clear at every full turn), and the unique-body tally

	// prints the moment the clock expires. The DEFAULT ATTACK is OFF while the ult runs

	// (user): the cast voids an in-flight volley and the spin beat owns the commit, so

	// the crescents never fight the spin slots or the five blade sprites.

	bool _spinAct = false;      // sweep armed flag: cast arms the roll/memos, expiry prints + hides

	double _spinDmg = 0.0;      // the cast-wide roll the flying blades bite with

	bool _spinBled = false;     // bleed stamp carries onto the sweep bites

	double _spinA0 = 0.0;       // cast start angle: revolutions measured off this

	int _spinRev = 0;           // full circles the clock has already burned (bite bits clear each)

	int _spinBit = 0;           // unique-body tally: printed the moment the spin expires

	int _spinTag = 0;           // ROUND 16: identity tag of the CURRENT cast (0 = no cast); bodies remember the tag they paid

	private static int _spinGenNext = 0; // ROUND 16: running spin-cast tag, SHARED across members so two throwers never hand a body the same tag

	// user 2026-11-06: the cast's total window, so the spin can measure how far it has run
	// (the growing blade arm reads off this fraction - orbitT alone only counts down)
	double _spinDur = 0.0;        // seconds the CURRENT cast was armed for (0 = no cast)

	static readonly double CRESCENT_FLIGHT = 0.85; // seconds of blade travel per volley: OUT to reach and BOOMERANG back (assistant pick: the loop path is twice the old half-arc, so travel stays pure motion)

	static readonly float CRESCENT_FLOOR = 0.34f; // user 2026-11-07 SUPERSEDED: the loop floor is back at the hands (zero minimum range) - kept as history only; no code reads this now

	// 2026-11-02 fx-feel6 (user: the shields "go through enemies and seem to bounce at their set
	// distance instead of hitting the enemy and bouncing. It also applies the damage immediately
	// instead of on hit (like it should do similar to Bruno's)"): the BAKED-chain + instant-commit
	// hurl is GONE - the throw is now a LIVE homing state machine (see _Process): the disc chases
	// the current victim's LIVE position at SHIELD_HURL_SPEED px/s and bites ON ARRIVAL (Bruno-style
	// on-hit damage), then hops to the next fresh live body within SHIELD_HOP. Damage only ever lands
	// on BITTEN bodies - a disc flying past anything still bites nothing.
	// fx-feel10: ALL throw state is parallel per-slot arrays so one hurl can never overwrite
	// another - several discs may fly at once (user: the shield should be its own instance,
	// multiple ones bouncing around is fine). Growth is guarded +4 at a write site, like every
	// other memo in this file: no index is ever touched past the current length.
	Godot.Node2D[] _shldT = new Godot.Node2D[4]; // body each slot homes on (null = idle slot)
	Godot.Vector2[] _shldP = new Godot.Vector2[4]; // disc world position per slot: drives art AND chase
	Godot.Node2D[][] _shldHitM = new Godot.Node2D[4][]; // per-slot chain-lightning memo (per-throw sized)
	int[] _shldHitNA = new int[4]; // per-slot memo length
	int[] _shldLeftA = new int[4]; // per-slot bounce budget left after the current victim
	int[] _shldBitesA = new int[4]; // per-slot bodies actually bitten (audit print)
	double[] _shldRollA = new double[4]; // per-slot ONE crit/lifesteal roll shared by that whole throw
	float[] _shldFlownA = new float[4]; // per-slot px flown: tumbles that disc art by distance
	float[] _shldSpinA = new float[4]; // per-slot EXTRA twist rad accumulated on bounce legs: drumroll term (continuous, so retargets never POP the disc)
	Godot.Texture2D _shldTex = null; // the kit disc texture; art is pooled per slot on first use
	Godot.Sprite2D[] _shldArt = new Godot.Sprite2D[4]; // pooled disc sprite per slot (ShieldArt)
	int _shldStackPrinted = 0; // fx-feel10 audit ONLY: highest disc stack already printed
	int _shldThrows = 0; // fx-feel10 audit ONLY: committed throws this run

	float _twinLen = 0.0f; // first jab's stab length: the second dagger repeats it

	// Brook's twin daggers (user 2026-10-31; user 2026-11-02 DAMAGE BUMP 7 -> 12 EACH to compensate for no

	// piercing): TWO daggers, thrust at the nearest

	// prey ALONG ONE LINE one right after the other (user: "attacks twice in the same direction,

	// one after another with a very small delay"): the beat lands the FIRST jab and parks cdTimer

	// at TWIN_STAGGER, so the second lands ~0.15 s later down the stored aim - the stagger is the

	// assistant pick (user named only "a very small delay"). Each jab stabs every body inside a

	// narrow corridor to the prey point; hits stamp POISON, its OWN status pair mirroring burn/

	// bleed (fire DoT lanes stay Stack-only). Kit fields like pierce/axeN, NOT tag slots.

	[Export] public double poisonDps = 0.0;   // damage/sec stamped on stabbed bodies (0 = no venom)

	[Export] public double poisonDur = 0.0;   // seconds the poison runs; lingering venom raises it

	[Export] public double baseEvasion = 0.0; // per-PC authored evasion seeded into the EVASION tag (Brook 10%)
	[Export] public double baseCrit = 0.0;    // per-PC authored crit seeded into the CRIT_CHANCE tag (Athios claw kit: +5 on the BASE 5 seed = 10 total, user 2026-11-22 kit law)
	[Export] public double necroDps = 0.0;   // Hapi flame: damage/sec the column stamps (authored 1.0 on the node)

	[Export] public double necroDur = 0.0;   // Hapi flame: seconds the column runs (authored 5.0; Plague ranks lengthen it)

	[Export] public string pillarFxArt = ""; // Hapi column sprite: loaded ONCE into the shared Game.pillarFxTex
	[Export] public string cannonFxArt = "";  // Hew muzzle stamp sprite (cannon kit; "" art = ember ColorRect band only)
	[Export] public string splashFxArt = "";  // Hew thunder-puff splash stamp sprite ("" art = splash ring bites with no paint)
	[Export] public string flashFxArt = "";  // Hew muzzle burst sprite ("" art = the beam is the whole shot, no muzzle stamp)
	// LAP (user hand-play 2026-11-30): the cogFxArt export retired WITH the FX cog pool - the only
	// gear art on the field is the real pk=3 Pickup cog, which loads hew_gear.png itself.

	public double multiChance = 0.0;  // lucky strikes card: +0.05/rank chance a hit deals damage TWICE

	public bool twinArm = false;      // first dagger landed: the second repeats the SAME line

	public double twinDmg = 0.0;      // beat-wide crit/steal/multistrike roll the two daggers share

	public Vector2 twinAim = new Vector2(1.0f, 0.0f); // second dagger repeats the first's direction

	static readonly double TWIN_STAGGER = 0.4; // USER number (2026-11-02: "modify the delay to 0.4"; was 0.1): the counted gap between Brook's twin jabs

	// PREY-SPAN SWIPES law v3 (user 2026-11-21 hand-play ON v2: "first stamp far too close to Athios, the

	// stamps land really high off the target, spacing too wide - I want just a nice zig-zag STRAIGHT line"):

	// the march ANCHORS ON THE PREY SPAN stamped at the open. clawDist freezes the center-to-center range,

	// the HEAD stamp rides CLAW_HEAD steps PAST the prey centre so the last swipe reads through the body,

	// and the rest march back from there at tight CLAW_STEP steps, floored at CLAW_START so the first stamp

	// clears his body; extra strikes extend OUTWARD, never crowd. v1 re-anchored per beat (same-target bug);

	// v2 marched from ATHIOS on a fixed ladder (direction right, spacing too loose and too high).
	// v4 WORLD-FIX (user 2026-11-22: "the attacks are magnetised to Athios - if he moves they are still on him", "they should
	// kind of overlap, and be tighter together", per the UPDATED art): fired claws are their OWN entity. clawAnchor freezes
	// Athios's spot AT the open, and every stamp coordinate + bite window measures from THAT, never from live p; the member-mounted
	// _rakeFx slots are re-anchored to their frozen world coord EVERY frame, so parent drift cannot drag the march along. Knobs
	// tightened (step 0.42 -> 0.36) and the bite windows now OVERLAP (slice 0.62 of a step), matching the visible art.

	// CLAW v5 RE-RAKE law (user 2026-11-23, hand-play ON v4: "world-fixed feel bad - every other character has
	// their attacks stuck to them. Let's just go back to the earlier concept", then "similar to Brook's daggers. Two rapid
	// strikes initially, increasing to more with the skill rank and his ultimate, but with a short delay (I think Brook's is
	// 0.4, so Athios can be 0.2), and each claw can retarget to hit another enemy if there is one in range"): the volley is
	// the NODE-AUTHORED clawStrikes (2) rapid strikes + one per Primal Might RANK (0..3: the claw cards ride the
	// same x/3 track as every other character - user law 2026-11-23: "any characters we build follow the same
	// formula of 3 skill ranks for all upgrades") + 1 while Beastial Rage runs, the strikes ride the MEMBER
	// clawAnchor + per-frame re-anchor lane are DELETED, so the magnet closes BY CONSTRUCTION), every beat aims FRESH at
	// the nearest live body and RETARGETS away from the previous strike's victim when another body is in reach (clawLastId
	// ledger), and the art always rides FULL reach like the daggers' jabLen law. v3's and v4's march knobs are gone:

			static readonly double CLAW_STAGGER = 0.2;  // v5 gap between strikes (USER number: "Brook's is 0.4, so Athios can be 0.2")

			static readonly double CLAW_BAND = 0.17;    // v5 strike corridor half-width as a fraction of reach (reach 120 = ~20 px: v4's bite band kept, reach re-authored on the node 2026-11-22)

			static readonly double CLAW_RAKE = 0.62;    // v5 art pivot as a fraction of reach - the daggers' jabLen number: the rake always rides maximum distance

			//T// ROUND 24 (user rework list): the close-engage leash now GROWS +10 px per weapon
			//T// level, capped at the pinned 520 reach (weaponLevel counts the authored +0.5 damage
			//T// growth lanes at Game.cs level-ups; assistant mapping of the spec's "per level").
			//T// The old pinned HEW_FIRE_LEASH constant is replaced by HewFireLeash() below.
			//T// ROUND 24: the 0.1 s pending-blast constant is REMOVED with the pending ring - the
			//T// blast folds into Explosive Finale, so the delay beat no longer exists.
			static readonly double HEW_FIRE_LEASH_BASE = 260.0; // ROUND 24: leash at weapon level 1 = the round-22 260 px gate
			static readonly double HEW_FIRE_LEASH_STEP = 10.0;  // ROUND 24 (user): +10 px of fire leash per weapon level
			static readonly double HEW_FIRE_LEASH_MAX = 520.0;  // ROUND 24 cap: never past the PINNED 520 cannon reach

	// Yu's familiars (M2, user dictation 2026-10-22): the fuse is the summon's LIFETIME, and

	// the familiar detonates on contact with prey OR when that fuse burns out - the fuse is

	// what keeps a player from parking a pile of them under a boss and saving them for later.

	// There is no summon cap (user): they never live long enough to stack up.

	[Export] public float minionSpeed = 84.0f;  // px/s a familiar runs (a hair under a goblin's 90)

	[Export] public float minionRadius = 56.0f; // px blast radius when it detonates (starts small)

	[Export] public float minionFuse = 6.0f;    // seconds of fuse before it detonates by itself

	// multistrike now lives in the stat store (StatTags.MULTISTRIKE); Strikes() reads it



	// Temporary HP (user 2026-11-06, Field Medic over-heal): a buffer ABOVE the ceiling that
	// damage spends FIRST. Deliberately NOT in EffMaxHp - a raised ceiling is Wash's Inspiring
	// Leader seat, this one only ever holds what the medic pushed past the cap (Game.TEMP_HP_CAP),
	// and no other heal lane tops it (every other heal still clamps at EffMaxHp).
	public float tempHp = 0.0f;

	public float hp = 0.0f;

	public bool downed = false;

	public bool eliminated = false;

	float cdTimer = 0.0f;

	// ultimate (R, user 2026-10-25): ultT = seconds of Giant's Might left; ultCdT

	// = seconds until the ult is ready again (gate = ULT_CD_BASE / StatTags.ULT so

	// meta progression can shorten it). _grown guards the root scale restore so

	// expiry shrinks exactly once. The 10 s duration is the assistant pick (user

	// named no window) - documented on the trail.

	public double ultT = 0.0;

	public double ultCdT = 0.0;

	bool _grown = false;

	readonly double ULT_CD_BASE = 120.0; // user: 120 s gate, tag-driven

	readonly double ULT_LASTS = 10.0; // pick, documented on the trail

	readonly double ULT_DMG = 1.5; // +50% damage while grown (RollDamage choke)

	readonly double ULT_SIZE = 2.0; // root scale x2: art and tele/aura pivots inherit

	readonly double ULT_RANGE = 2.0; // reach / hit radius x2 (EffRange)

	readonly double ULT_SPD = 1.5; // user 2026-11-06: Giant's Might ALSO grants +50% attack speed (EffCooldown divisor, all kits)

	// user 2026-11-06 (ult felt pointless as the leader: the blades needed enemies hugging
	// Bruno): the spin blades START wide of the body and the arc WIDENS slowly across the
	// window. The rake disc rides the blade position (fx-feel9 law kept), so the drawn arc
	// is the hurt arc at every radius.
	readonly double SPIN_R0 = 150.0; // blade arm at cast: out past the bodyguard ring (RING_RADIUS 64 + 48 px leash)

	readonly double SPIN_R1 = 330.0; // blade arm as the window runs out: the arc grows instead of orbiting one ring

	// Mosiah "Bardic Inspiration" (user 2026-10-26): insT = bardic seconds left ON THIS

	// body - the ult is PARTY-WIDE so every ally carries its own clock. INS_SPD divides

	// EffCooldown, which IS the cadence for all four kits (the aura pulse rides the

	// weapon cooldown too), and INS_DMG rides the RollDamage choke - no new RNG rolls.

	public double insT = 0.0;

	readonly double INS_LASTS = 10.0; // assistant pick (user named no window), like ULT_LASTS

	readonly double INS_DMG = 1.25; // +25% damage while inspired (RollDamage choke)

	readonly double INS_SPD = 1.25; // +25% attack speed: EffCooldown divisor, all kits
	
	// Athios "Beastial Rage" (user 2026-11-19, seat 12): rageT = rage seconds ON THIS body, stamped
	// PARTY-WIDE by Game.RallyParty (Athios AND every ally). Readers: Game.TakeHit halves incoming
	// damage, EffCooldown pays RAGE_SPD (+50% attack speed), Strikes() adds +1 attack for kits that
	// consume multistrike (volleys/beam/cleave re-thrusts); the CLAW kit adds its own swing at its
	// commit. Key 12 NEVER sets ultT: the cadence must not double-multiply.
	public double rageT = 0.0;
	// RAGE-VIAL ANGER MARK (user 2026-12-03 FX ask): the vial marks LIVE ENEMIES on the Combatant
	// Vulnerable rail - the party only asks for a READ: an anime vein-pop parks top-left of each
	// standing model for the same window. VISUAL-ONLY clock, zero gameplay math rides this.
	public double angerT = 0.0;
	Godot.Node2D _angPop = null; // the vein-pop stamp: a body child, so the fold-follow rides free like the chip's
	Godot.Sprite2D _angMark = null; // art-rail vein stamp child of _angPop: null = the greybox strokes below
	
	readonly double RAGE_LASTS = 10.0; // user number: the rage window is 10 s
	readonly double RAGE_SPD = 1.5; // user number: attack 50% faster (EffCooldown divisor)
	const float RAGE_MARK_PX = 26.0f; // the anger rail reads this wide in stage px (the 26 px cut at 1:1, ROUND 29 approval)
	
	// CLAW kit state (Athios, 2026-11-19): the combo is a SWING COUNTER, not the dagger's twinArm
	// bool - the 2026-11-21 CLAW LINE law (user hand-play: overlapping strikes were the BUG, the march must
	// step steadily further out along ONE fixed direction, and a longer line kills more enemies): Primal Might
	// ranks and Beastial Rage LENGTHEN the march, they never widen a fan or turn it
	public int clawBeat = 0;       // swings landed in the current combo (0 = combo idle)
	public double clawRoll = 0.0;  // one crit/roll SHARED across the whole combo (like twinDmg)
	[Export] public int clawStrikes = 2; // combo strike count AUTHORED ON THE NODE (2026-11-22 placement law: kit numbers live on Main.tscn's Athios, not in code): the march reads this instead of a hardcoded 2
	public double hasPrimal = 0.0; // Primal Might RANK COUNT (user brief seq 129914: "+1 claw attack ... per level"; user law 2026-11-23: "3 skill ranks for all upgrades ... may be reworked down the line, but for now this is law"): 0..3, and the march adds (int)hasPrimal swings
	public double bleedSlow = 0.0; // Haemorrhaging Bleed: slow strength stamped with each bleed (OPT_BLEEDSLOW)
	public int clawSwings = 0;   // strikes THIS march runs (clawStrikes + Primal ranks + 1 while raged): stamped when it opens
	public Vector2 clawAim = new Vector2(1.0f, 0.0f); // the ONE throw line the whole march keeps, frozen at the open
		public long clawLastId = -1L; // v5 RETARGET ledger: the body the PREVIOUS strike raked (GetInstanceId is ulong, the ledger stays long like the bee ledger)

		// Hew "Thunder Cannon" kit fields (user 2026-11-22): the card ranks live here and read the
		// new OPT_BARREL/OPT_VAMP/OPT_EXPLO columns; px maths live at the commit site.
		//T// ROUND 24 (user rework list): the kit was dead in play, so the card maths move out to the
		//T// read sites - band +25% per rank (not +16%), Vampiric reads MARTHA'S OWN damage only, and
		//T// Explosive Finale is the 50/75/100% kill blast the pending ring folded into (30/40/50 px after the 2026-12-06 re-tune from 30/60/90).
		public int barrelRank = 0;  // Wider Barrel ranks: ROUND 24 the beam band widens +25% per rank (3 ranks = +75%)
		public double vampRank = 0.0; // Vampiric Core ranks: ROUND 24 heals Martha from HER OWN damage only, 2.5%/rank
		public int exploRank = 0;   // Explosive Finale ranks: kill blast 25/50/75% damage (2026-12-04 re-tune of the ROUND 24 50/75/100%) at a 30/40/50 px ring (re-tuned 2026-12-06 from 30/60/90)
		public int PaintBlastCount = 0; // TEMP-CALIB: paint audit cap counter (debug only). Removal: grep TEMP-CALIB
		static readonly double CANNON_BAND_PX = 28.0;  // half-width of the cannon beam lane (ROUND 24 FOLLOW-UP 2: user band base 14 -> 28 px half-width)
		static readonly double CANNON_BEAM_ART_PX = 73.0;  // rail law: art = 146x36 = transparent pad 73 + LANCE 73 = this span denominator
		static readonly double CANNON_SPLASH_PX = 40.0; // BASE splash radius: the damage ring + the painted blob widen with the area dials at the commit site (user 2026-11-23: "the explosion radius... gets increased with upgrades")
		//T// ROUND 24 FOLLOW-UP 2 (user 2026-12-01): Thundermark DoT - the lance stamps EVERY body it
		//T// sweeps with the usual 1 dmg/s for 5 s. PINNED at the applier (the user's literal numbers;
		//T// rides NO cards). Own Combatant pair so burn/bleed/venom/necrosis + cinder + Drink rails
		//T// never key on it; it counts in the UniqueDoTs crossfire rail (the user's "adds to the
		//T// vulnerability bonuses"). Also this round: base damage 20 -> 25 (Main.tscn), band 14 -> 28.
		static readonly double HEW_MARK_DPS = 1.0;  // Thundermark dmg/s (user 2026-12-01)
		static readonly double HEW_MARK_T = 5.0;    // Thundermark window seconds (user 2026-12-01)
		//T// ROUND 24 (user rework list): WEAPON LEVEL tally - the authored per-level growth lane
		//T// (Game.cs: every level-up adds +0.5 weapon damage to all members) bumps this next to it,
		//T// so "fire leash +10 px per level" reads a real, honest level count, not a damage guess.
		public int weaponLevel = 1; // bumped by the Game.cs level growth lane, one per level-up
		public double HewFireLeash()
		{
			//T// ROUND 24 (user): the cannon's fire leash grows +10 px per weapon level, capped at
			//T// the PINNED 520 reach - Hew starts firing at things sooner the higher he goes.
			return System.Math.Min(HEW_FIRE_LEASH_BASE + HEW_FIRE_LEASH_STEP * (double)(weaponLevel - 1), HEW_FIRE_LEASH_MAX);
		}
		//T// ROUND 24 FOLLOW-UP (user 2026-12-01): "the FX should be removed from [the cannon shot] and
		//T// used for exploding enemies instead" - the thunder EXPLOSION art paints ONLY where enemies
		//T// DETONATE. Game.cs ExplosiveFinale stamps this very blob slot at a kill blast; the cannon
		//T// shot itself never paints it any more (the shot-site block above is commented out). Body-anchored
		//T// child like the claw-v5 stamps: the hook poses the world coord (fold discipline), and the
		//T// shared _splashT beat in _Process hides it off ~0.18 s (world clock: soft-pause discipline).
		public void PaintKillBlast(Vector2 at, double ringPx)
		{
			if (_splashFx == null)
				return; // no blob slot ("" art): the detonation still damages, it just paints nothing
			_splashFx[0].GlobalPosition = at; // the detonation world coord (claw-v5 stamp discipline)
			float puff = (float)(2.0 * ringPx / 32.0); // blob art is 32 px across: span the damage ring
			_splashFx[0].Scale = new Vector2(puff, puff); // one scaled blob, not a star (user 2026-11-23)
			_splashFx[0].Visible = true;
			if (PaintBlastCount < 40) // TEMP-CALIB
			{ // TEMP-CALIB
				PaintBlastCount++; // TEMP-CALIB
				GD.Print("[10thAge] TEMP-CALIB paint #", PaintBlastCount, " slot=", _splashFx == null ? 0 : 1, " at ", (int)at.X, (int)at.Y, " ring ", (int)ringPx, " puff ", puff); // TEMP-CALIB
			} // TEMP-CALIB
			_splashT = 0.18f; // the thunder-puff decay below hides it off-beat
		}
		//T// ROUND 24 (user rework list): Wider Barrel widens ONLY the band (+25%/rank, see the
		//T// cannon block); Vampiric Core reads MARTHA'S OWN damage only (see Game.cs MarthaVampSip
		//T// callers - the Hew blast no longer feeds it); Explosive Finale is the pending ring folded
		//T// in at 50/75/100% kill damage, ring 30/60/90 px (see ExplosiveFinale in Game.cs).

	// Alvora "Guardian Awakening" (user 2026-10-26): ring reach x2 MULTIPLIED after the

	// AREA tag (ranks keep widening the awakened ring - user asked for exactly that),

	// guardian damage +25% at the RollDamage choke, and Game.OnEnemyKilled tallies awaKills:

	// every horde kill while awake heals the standing squad +1 hp each. _awaUp guards the

	// one-shot expiry print, same discipline as _grown.

	public double awaT = 0.0;

	public int awaKills = 0;

	bool _awaUp = false;

	readonly double AWA_LASTS = 10.0; // assistant pick (user named no window)

	readonly double AWA_RANGE = 2.0; // ring reach x2, after the AREA tag (EffRange)

	readonly double AWA_DMG = 1.25; // user 2026-11-06: +25% guardian damage while awake (was +50%) (RollDamage choke)

	// Experimental Elixir (user 2026-10-31, Stack's ult): SIX one-shot party buffs, each riding

	// its OWN 10 s clock on every member (bench too - harmless, same discipline as insT). The

	// draw lives on Game.ElixirParty (two DISTINCT of six, 10% ALL six). Readers:

	// elixHealT=regen block below, elixSwiftT=EffMove, elixHardT=Game.TakeHit,

	// elixBoldT=RollDamage, elixPrecT=crit roll, elixMagT=Game.UpdateGems bubble.

	public double elixHealT = 0.0;  // Healing: regen 1% max hp per second

	public double elixSwiftT = 0.0; // Swiftness: move 10% faster

	public double elixHardT = 0.0;  // Resilience: take 10% less damage

	public double elixBoldT = 0.0;  // Boldness: deal 10% more damage

	public double elixPrecT = 0.0;  // Precision: +10% critical chance

	public double elixMagT = 0.0;   // Magnetism: collection bubble +10%

	// Oakhollow Assemble! (user 2026-10-31, Wash's ult): ONE clock on EVERY member (bench too -

	// harmless, same discipline as insT/elixir clocks) carries +25% move (EffMove), +5 armour (TakeHit)

	// and regen 1% max hp/s (REGEN block). Set by Game.OakHollowParty; duration lives on the Game side.

	public double oakT = 0.0;   // seconds of Oakhollow Assemble! left on this body

	// Assassination window seconds left on this body (user 2026-10-31 Brook ult): while up,

	// RollDamage gives +15% crit CHANCE points, crit damage x1.25 and 25% multistrike CHANCE.

	// NO stat-store writes: the window is temporary, the 17-row audit stays a permanent-grant ledger.

	public double assT = 0.0;

	// telegraph spoke armature REMOVED 2026-11-08 (user request): the _telePivot /
	// _teleParts / _teleHold trio and every use-site (construction, idle gate, fade
	// decay, swing site) are gone; melee kits read their swing from fx art only.

	// Spirit Guardians armature: motes orbiting under ONE pivot, so a single Scale change carries

	// the "wider ring" rank (pure nodes again: the C# _draw hook is dead in 4.7)

	Godot.Node2D _auraPivot = null;

	Godot.ColorRect[] _auraParts;

	// Art motes when spiritFxArt is set (user 2026-11-02 alvora_spirit pass): same pivot, same ring
	// spots, so orbit + the "wider ring" rank ride the pivot as ever; faces stay upright via the
	// counter-rotation in the orbit block
	Godot.Sprite2D[] _auraSprites = null;

	float _auraPulse = 0.0f; // seconds of ring flare left from the last pulse
	Godot.Polygon2D _auraDisc = null; // area disc handle: counter-rotates every frame so the fill stays put (user: the spin made it dizzy)

	public float facing = 0.0f;

	// canonical stat store: one slot per StatTags tag, seeded from StatTags.BASE in _EnterTree

	/**

	 * Per-tag stat values (index = StatTags.* constants; see StatTags.cs). Upgrades write

	 * these slots; everything combat-side reads them via the Eff* helpers, Strikes() and

	 * RollDamage below. This is the single canonical home for every permanent stat.

	 */

	public double[] stat = new double[StatTags.N];



	// "wider arc" rank track REMOVED per human test: Baldrun's upgrade pool went to

	// reach / damage / cooldown instead, so the maul fan stays a fixed ~150 deg arc.

	public int pierce = 0; // "deeper thrust": the rapier lane can skewer extra bodies
	//T// ROUND 24 FOLLOW-UP 3 (user 2026-12-01): "Make Mosiah's attacks pierce as a baseline now.
	//T// All other characters can do it, so it makes sense." One extra body past the pick at
	//T// rank ZERO: the rapier never reads a single body again. Pinned at the kit, not a card
	//T// rank (his Deeper Thrusts card now carries RANGE ONLY), not a scene override.
	static readonly int RAPIER_BASE_PIERCE = 1; // baseline skewer rank: the rapier lane reads baseline + card + leader

	// guiding light ranks: VULNERABILITY per rank (+0.10/rank). Stored on the member, spent

	// by the aura commit via Combatant.Vulnerable - the ring is the only applier, every

	// damage source reads the mark. (The old flat-armour property is gone per user swap.)

	public double guidingLight = 0.0;

	// draging maul ranks (Baldrun 4th card, user 2026-10-24): +0.25/rank drag strength, cap

	// 0.75 by PICK_RANK_CAP (no clamp needed). The maul cleave spends it via Combatant.Slowed

	// - only applier, bosses immune at the hook. Kit field like pierce/guidingLight, not a

	// tag slot: the slow is a BODY status (slowMul/slowT on the body), not a party stat.

	// deadly aim needs no field: its card writes the CRIT_CHANCE slot of the stat store.

	public double maulSlow = 0.0; // drag strength per rank: rank 3 = a quarter speed, no clamp

	public double fireDps = 0.0;  // fire rune (Baldrun row 40): the maul sets caught bodies burning, rank = Burn dps

	public double ringSlow = 0.0; // weighty ring (Alvora row 43): the pulse drags what it caught, rank = slow strength

	public double luckR = 0.0;    // lucky explosions (Yu row 44): familiars may detonate with a second blast pass

	[Export] public string class_ = ""; // display class for the ui/ cards (empty = weapon fallback)

	public string pickHistory = ""; // tracks taken so far, rendered on the run-summary card



	// down/death-save state (driven by the Game root)

	public float dsTimer = 0.0f;

	public int dsFails = 0;

	public int dsSucceeds = 0; // rolls of 11-19; 3 of them = stable

	public bool stable = false; // 3 successes: rolls stop, hits now slay

	public float reviveProgress = 0.0f; // leader stand-still channel

	public bool reviveShield = false; // body is mid-rescue: damage is ignored

	public float invuln = 0.0f; // post-revive immunity timer (2 s)

	public float dsDamageBuffer = 0.0f; // 2 s gap between damage-caused death-save fails

	public float dsHold = 0.0f; // countdown for SetDsTemp texts; 0 = persistent

	public bool campReturned = false; // lifted by the camp beat (pass 5: the LONG rest now tops these to full)

	// field-recruit rule (user 2026-10-20): the Leader starts in the squad; every other

	// roster PC waits for its join beat. Unjoined = no follow, no attacks, un-hittable,

	// outside the HP pool and the cards - Game flips this when the escort cage clears.

	public bool joined = false;



	// on-body death-save readout (DESIGN:12 - the die lives ON the downed body, the

	// save is not log-only): Game writes dsColor/dsLastRoll, the body shows them

	public Color dsColor = new Color(1.0f, 1.0f, 1.0f); // chip mood: blood/amber/sage/grey

	public int dsLastRoll = 0;                         // the die face the chip shows

	public float reviveChannelTotal = 3.0f;            // mirrors Game.REVIVE_CHANNEL (bar width)

	Godot.ColorRect _chipRing = null;                  // state ring behind the die face

	Godot.ColorRect _chipFace = null;                  // grimoire-paper die face

	Godot.Label _chipNum = null;                       // the roll itself

	Godot.ColorRect _chanBg = null;                    // STAND STILL channel bar (player revive)

	Godot.ColorRect _chanFill = null;



	Godot.ColorRect _body;

	Godot.Label _ds;

	float _flash = 0.0f; // RED lane: set ONLY when damage actually lands (NoteHitFlash)

	float _atkFlash = 0.0f; // ghost-white swing pulse, kept off the harm lane

	// Game.TakeHit calls this the frame damage lands, so the mini reads its harm

	// flash from the one place that knows invuln/buffer rules already passed

	public void NoteHitFlash()

	{

		_flash = 0.12f;

	}

	// mini motion rig (user 2026-10-21): the body/art hangs on this pivot so the mini

	// can shuffle without touching the node's logical position, hitbox, chips, labels

	// or telegraph - and future art sprites reparent here unchanged

	Godot.Node2D _rig;

	float _rigT = 0.0f;

	float _toppleDir = 1.0f;

	// user 2026-10-21: a mini only shuffles while a finger is PUSHING it, so the rig

	// measures the node's actual travel per frame - stopped party settles its last

	// step instead of freezing mid-sway

	Vector2 _lastMovePos = new Vector2();

	float _moveSpeed = 0.0f;

	// PLAYER-FACING law (user 2026-11-22 hand-play: "players should flip based on the
	// movement of left/right"). The horde got the ALWAYS-FACE lane on 2026-11-12; the
	// party never did because the shipped cast is painted front-on (the rig comment
	// called that "flip-free"), so this is the party's own mirror: the mini flips on
	// the SIGN of its ACTUAL horizontal travel - same post-fold sample as the shuffle
	// clock, so the wrap seam can never whip the art around, and a dead zone keeps
	// nudge-jitter or a stopped mini from strobing. 1.0 = the untouched sheet

	float _face = 1.0f; // the mini's current facing sign

	// real painted mini (user 2026-10-21): hangs on the rig and replaces the placeholder

	// square for PCs that have art; null until its texture load succeeds

	Godot.Sprite2D _mini;

		// px from the rig origin UP to the art's top edge; the dash-cooldown rail in
		// Game.cs reads this to clear heads of any height (ROUND 40: the swapped art
		// buried the under-base anchor, so the rail now rides the art's own top)
		public float artTop = 0.0f;
		// ROUND 46 dash trail: Game.cs stamps a dashing body's OWN painted mini as afterimages,
		// and _mini is private to this class, so the sprite gets a read accessor. Null while the
		// body is still on its shell: StampDashTrail draws nothing, the lunge already happened.
		public Godot.Sprite2D GetMini() { return _mini; }



	public override void _EnterTree()

	{

		AddToGroup("party");

		ZIndex = 5; // members (and their _draw telegraphs) paint above enemy squares

		SeedStatStore(); hp = (float)EffMaxHp(); // HEALTH tag is additive points on the authored base

		_body = new ColorRect();

		_body.Size = new Vector2(30.0f, 30.0f);

		_body.Position = -_body.Size * 0.5f;

		_body.Color = memberIndex == 0 ? new Color(0.92f, 0.92f, 0.95f)

									   : new Color(0.78f, 0.63f, 0.44f);

		_toppleDir = memberIndex % 2 == 0 ? 1.0f : -1.0f; // toppled minis fall opposite ways

		_rig = new Godot.Node2D();

		_rig.Name = "Rig";

		AddChild(_rig);

		_rig.AddChild(_body); // under the rig, NOT the root: see motion block below

		// painted minis (user 2026-10-21): cleaned art passed the audit - Baldrun 98x118

		// (hard alpha, 50 opaque colours, dead-centred) and Mosiah 79x119 (0 soft-alpha px,

		// 58 colours, cx_delta 0) and Asper 80x119 (0 soft-alpha px, 61 colours, cx_delta -0.5,

		// 1px margins, rim read 7px like Mosiah) and Alvora 94x119 (0 soft-alpha px, 61 colours,

		// cx_delta -0.5, 1px margins, rim read 7px). Sprite lives on the RIG so the shuffle AND the topple

		// pivot at the base-rim centre, not the canvas centre - a knocked-over miniature

		// falls around its own base. Hitbox, chips, labels, telegraphs untouched.

		string miniPath = "";

		float miniScale = 0.75f; // all four canvases ~118-119 tall -> ~88 px stage, under the 96 px boss

		float miniRim = 7.0f;    // px from canvas bottom to the base-rim band's centre (audit read)

		float miniCx = 0.0f;   // ROUND 55: canvas-space horizontal centring px (Sprite2D offset; composes with the mirror)

		// draw-lane facing flip (ROUND 40 user hand-play 2026-12-07: Baldrun's and

		// Brook's swapped art read facing BACKWARDS while moving; flipped at the SPRITE so

		// the tracked PNGs and their .import sidecars stay byte-true - Godot texture

		// imports carry no flip parameter anyway)

		bool flipH = false;

		if (displayName == "Baldrun")

		{
			// 2026-12-07 refresh: user's ~2x-quality drop (214x232 canvas vs the class 98x118 -
			// same lane as Athios's 175x235). Probe: 22 soft-alpha fringe px, 41 opaque colours,
			// cx_delta 0, art bleeds to the canvas edge (no 1 px margins like the class). Base-
			// rim band is 45 px UP from the canvas bottom (widest rows 179..193) - the class
			// default rim 7.0 would pin the topple/dash-plate origin mid-air on this deeper
			// plate, so rim is MEASURED here, not carried. 232 px x 0.43 = ~100 px stage read,
			// matching the finished Athios (~99 px at 0.42); assistant pick, retune by eye at hand-play
			miniPath = "res://art/characters/baldrun.png";
			// ROUND 40 hand-play retune (user 2026-12-07: the 0.43 read "too small" on the
			// stage next to the ring): 232 px x 0.52 = ~121 px stage read, a head taller than
			// the ~99 px class ring; assistant pick, retune by eye at hand-play
			// ROUND 42 hand-play retune (user 2026-12-08: the 0.52 read "a bit too big", shrink
			// "just a little more"): 232 px x 0.48 = ~111 px stage read, back between the 0.43
			// that read too small and the 0.52 that read too tall. artTop is derived from this
			// scale, so the dash rail and the ult chip follow the shrink for free; assistant
			// pick, retune by eye at hand-play
			// class default 0.75 would paint ~174 px
			miniScale = 0.48f;

			// rim stays MEASURED at 45 px: the rim pin is canvas-space, scale-invariant

			// bear + hammer face the other way in the user's drop: sprite flip only

			// (the PNG and its .import sidecar stay byte-true)

			miniRim = 45.0f;

			// ROUND 54 facing (hand-play 2026-12-13: "his art is flipped incorrectly in game"): the sheet
			// IN THE REPO is the user's own hand-mirrored drop (ROUND 46 byte-verified it as the exact
			// horizontal mirror of the shipped sheet, and the shipped sheet needed the old flipH = true to
			// read RIGHT-facing). The mirrored sheet ALREADY faces right like every other seat, so the
			// sprite flip was a SECOND mirror - the draw lane walked him backwards. flipH drops; the PNG
			// and its .import sidecar stay byte-true. (The triple-pasted comment block above was deduped
			// on the same lap.)
			flipH = false;

		}

		else if (displayName == "Mosiah")
		{

			miniPath = "res://art/characters/mosiah.png";

			// 2026-12-10 MOSIAH ART LAP: the user's NEW drop overwrites the tracked sheet IN PLACE (same
			// lane as the Asper ROUND-45 route: miniPath and its tracked uid:// sidecar stay byte-identical).
			// New sheet 256x229 vs the old 79x119 that rode the class default 0.75/7.0 - that default would
			// paint the new sheet ~172 px, past every signed-off cast read.
			// PROBE CENSUS of the drop: 19,179 hard-alpha px, 4 soft-edge, 53 colours, opaque margins
			// t0 b0 l0 r63 (art bleeds to the canvas edge except a 63 px right gutter); widest base band
			// rows 183..212 (w=124, a ~30-row plinth slab) -> rim 30.5 px from canvas bottom to band
			// centre, MEASURED canvas-space like Baldrun's 45.
			// 0.38 -> ~87 px stage read: Mosiah sat on the class ~88 px mark on the old sheet, so the
			// stage read carries over; assistant pick, retune by eye at hand-play.
			miniScale = 0.38f;
			miniRim = 30.5f;

			// ROUND 55 CENTRING (hand-play 2026-12-13: "what can you do to centre Mosiah?"): probe says the sheet's
			// art bbox is x 0..192 of 256 - a 63 px RIGHT gutter, figure centre 31.5 px LEFT of canvas mid, so
			// flipping about the canvas centre jumped the figure ~24 px on stage (the "jarring flip" symptom).
			// The fix is a RIG offset, not new art: canvas-px offset scales with miniScale and flips WITH the
			// movement mirror, so the figure pivots centred under either facing
			// ROUND 60 RE-CENTRE (hand-play 2026-12-15: "Mosiah art flip still is not perfectly centred"): the 31.5 above
			// centred the CANVAS BBOX, but the bbox is dragged right by the out-thrust rapier (art spans x 0..192). The
			// axis that must NOT move across a flip is the figure's own base - the same plinth slab miniRim is pinned to.
			// Measured off the sheet this lap: the base band spans x 11..134, centre 72.5, so canvasMid - bandCentre =
			// 55.0 canvas px (23.5 px further toward the gutter than the bbox read = ~9 px on the 0.38 stage). Same rig
			// knob, no new art; the pivot choice is the assistant pick, retune by eye at hand-play.
			miniCx = 55.0f;   // MEASURED: (255 - (11 + 134)) / 2 px toward the gutter, off the BASE BAND centre
			// flipH stays false (class default): no sprite flip unless hand-play reads the new sheet
			// backwards; the facing heuristics are not trusted, the hand-play verdict governs.


		}
		else if (displayName == "Asper")

		{

			// 152-163 region: name -> art lookup (Asper art audit-passed; rim/scale used to carry over)

			miniPath = "res://art/characters/asper.png";

			// NEW SHEET (2026-12-09): user drop asper_new.png OVERWRITES the tracked art/characters/asper.png

			// IN PLACE -> miniPath and its tracked uid:// sidecar stay byte-identical (same route as the

			// ROUND-39 art lap). The new sheet is 155x252 vs the old 80x119, so the class default 0.75 /

			// 7.0 - pinned for ~118 px canvases - would paint it ~189 px, past every signed-off cast read.

			// PROBE READS (real census of the drop): 155x252, 0 soft-edge px, 21872 hard-alpha px, 54 opaque

			// colours, opaque margins t0 b0 l0 r0 (the art bleeds to the canvas edge), cx_delta +0.00,

			// widest base band rows 215..232 (w=129 at y=215) -> rim 27.5 = the grass plinth's own base.

			// 0.40 -> ~100.8 px stage read: the Wash/Athios ~99 px mark (Baldrun 0.48 / 111 px signed off).

			// CROWN READ: (252 - 27.5) * 0.40 = 89.8 px above the node (the old read ~83), so the 86 px

			// INSECT_HEAD_LIFT bee law in Game.cs still lands the ~15 px bees just above the crown.

			// NO FlipH: BOTH the old and the new sheet face RIGHT, like every other seat.

			miniScale = 0.40f; // assistant pick, retune by eye at hand-play

			miniRim = 27.5f;   // MEASURED canvas-space pin (the class default 7.0 would bury the plinth)

		}

		else if (displayName == "Alvora")

		{

			// ROUND 53 (user 2026-12-12 drop alvora_new.png): probe 256x256 canvas, hard alpha (0 soft px),
			// 47 opaque colours, art rows 13..250 (margins t13 b5 l40 r10), cx_delta +15: the FIGURE sits RIGHT
			// of the canvas mid (same off-centre class as the 2026-12-11 mosiah sheet - flip-about-canvas-mid
			// review stays deferred, owed hand-play with the ~6 px stage jump flagged). Robe hem reaches the
			// canvas bottom, NO drawn plinth band -> class default rim 7.0 carries. 256 px x 0.39 = ~100 px
			// stage read, matching the ~99 px class mark (Wash/Bruno/Brook law); assistant pick, retune by eye
			// at hand-play
			miniPath = "res://art/characters/alvora.png";

			miniScale = 0.39f;

			// ROUND 59 CENTRING (user 2026-12-14 hand-play: "Alvora reads off-centre on the field"): the sheet's
			// FIGURE sits right of the canvas mid, so the sprite's own transparent padding kept the rig origin
			// 15 canvas px away from the figure - the same off-centre class as the 2026-12-11 mosiah sheet. The
			// miniCx lane shipped in ROUND 55 (the _mini.Offset write) is the RIG fix, no new art: canvas px,
			// scaled by miniScale and FLIPPING with the mirror, so it composes exactly like Mosiah's 31.5.
			// MEASURED canvas-space centring: (255 - (40 + 245)) / 2 px toward the gutter
			miniCx = -15.0f;

		}

		else if (displayName == "Yu")

		{

			// 2026-10-26: Yu art audit-passed (85x114 canvas, hard alpha 0 soft px, 61 opaque

			// colours, 1 px margins, cx_delta -0.5). BUT the plinth is deeper than the four:

			// row profile shows the base bottom ellipse at its widest (centre) on row 96,

			// 17.5 px up from the canvas edge - so the rim pin is MEASURED, not carried over

			miniPath = "res://art/characters/yu.png";

			miniRim = 17.5f;   // rig origin pinned to the base ellipse centre (topple + dash plate)

		}

		else if (displayName == "Stack")

		{

			// ROUND 53 (user 2026-12-12 drop stack_new.png): probe 256x256 canvas, hard alpha (0 soft px),
			// 44 opaque colours, art rows 22..252 (margins t22 b3 l31 r41), cx_delta -5: centred enough. Robe
			// flares to the canvas bottom with NO drawn plinth -> class default rim 7.0 carries (like the old
			// sheet). 256 px x 0.39 = ~100 px stage read, matching the ~99 px class mark; assistant pick,
			// retune by eye at hand-play
			miniPath = "res://art/characters/stack.png";

			miniScale = 0.41f; // ROUND 55 hand-play retune (2026-12-13: "Stack needs making a tiny bit bigger"): 0.39 -> 0.41 = ~105 px stage read; assistant pick, retune by eye

		}

		else if (displayName == "Wash")

		{
			// 2026-12-07 refresh: user's ~2x-quality drop (148x235 canvas vs the class 80x121;
			// the 2026-10-31 audit above described the OLD sheet). Probe: 0 soft px, 55 opaque
			// colours, cx_delta 0, art bleeds to the canvas edge (no 1 px margin). Base-rim band
			// centre sits 32.5 px UP from the canvas bottom (widest rows 198..205) - the class
			// shallow-plate carry no longer holds, so rim is MEASURED here. 235 px x 0.42 =
			// ~99 px stage read, matching the finished Athios; assistant pick, retune by eye
			// at hand-play
			miniPath = "res://art/characters/wash.png";
			miniScale = 0.42f; // class default 0.75 on the 235 px sheet would paint ~176 px
			miniRim = 32.5f;
		}

		else if (displayName == "Bruno")

		{
			// 2026-10-31 audit above described the OLD sheet; 2026-12-07 refresh: user's ~2x-quality
			// drop (173x199 canvas). Probe: 0 soft px, 51 opaque colours, cx_delta 0, 1 px bottom
			// margin only. Base-rim band centre sits 25 px UP from the canvas bottom (widest
			// rows 166..180) - class shallow-plate carry no longer holds, rim MEASURED here.
			// 199 px x 0.50 = ~99 px stage read, matching the finished Athios; assistant pick,
			// retune by eye at hand-play
			miniPath = "res://art/characters/bruno.png";
			miniScale = 0.50f; // class default 0.75 would paint ~149 px
			miniRim = 25.0f;
		}

		else if (displayName == "Brook")

		{
			// 2026-10-31 audit above described the OLD sheet; 2026-12-07 refresh: user's ~2x-quality
			// drop (150x216 canvas). Probe: 0 soft px, 56 opaque colours, cx_delta 0, art bleeds
			// to the canvas edge (no 1 px margin). Base-rim band centre sits 29 px UP from the
			// canvas bottom (widest rows 182..190) - class shallow-plate carry no longer holds,
			// rim MEASURED here. 216 px x 0.46 = ~99 px stage read, matching the finished Athios;
			// assistant pick, retune by eye at hand-play
			miniPath = "res://art/characters/brook.png";
			miniScale = 0.46f; // class default 0.75 would paint ~162 px

			// rim stays MEASURED at 29 px: canvas-space pin, scale-invariant

			// brook art reads backwards on the move in the swap: sprite flip only

			// (PNG + .import sidecars stay byte-true; imports carry no flip parameter)

			// brook art reads backwards on the move in the swap: sprite flip only

			// (PNG + .import sidecars stay byte-true; imports carry no flip parameter)

			// brook art reads backwards on the move in the swap: sprite flip only

			// (PNG + .import sidecars stay byte-true; imports carry no flip parameter)

			miniRim = 29.0f;

			// ROUND 46 facing (user 2026-12-10 hand-play: "he runs backwards"): the repo sheet is now the
			// user's hand-mirrored drop too, but they play that mirrored sheet with the flip still on and
			// THAT is what reads backwards, so the flip has to go with the mirrored bytes: art x no-flip
			// lands the original look, which is the facing they asked for.
			flipH = false;

		}

		else if (displayName == "Keeko")

			// 2026-11-14: Keeko art probe (78x118 canvas, ~118 px profile like the class), so the

			// default miniScale carries; no rim override (base plate shallow like Bruno/Brook)

			miniPath = "res://art/characters/keeko.png";

			else if (displayName == "Hapi")
			{

				// 2026-11-17: Hapi art probe (the class body canvas rides the default miniScale like the rest)

				// ROUND 61 SHEET SWAP (user 2026-12-15: a new Hapi drop in the Downloads lane): the seat has NO tracked sheet.
				// The user tree carried an UNTRACKED 80x119 drop (sha1 b8f500631b70, landed 2026-11-17) and the new one (256x256,
				// sha1 a7ca9abfb69e) replaces it IN PLACE, so miniPath and every reference to it stay byte-identical.
				// PROBE CENSUS of the NEW drop this lap: 256x256 canvas, 15,295 hard-alpha px, ZERO soft-edge px, 58 colours,
				// opaque bbox x66..x213 y33..y247 -> the canvas carries TRANSPARENT GUTTERS (t33 b8 l66 r42), so the FIGURE is
				// 148x215, NOT the canvas. BASE DISC widest band rows 222..227 (w=124), centre row 224.5 = 30.5 px off the
				// canvas bottom -> miniRim 30.5 MEASURED canvas-space (the disc centre, the same reading Mosiah rides at 30.5).
				// Disc centre x spans 66..189 = 127.5 = the canvas mid, so miniCx stays 0: the base axis is already on the
				// pivot and a movement flip cannot jump the figure (the Mosiah rapier class of defect is absent here).
				// RIG KNOBS ARE NOW MANDATORY: the branch carried no miniScale, so the class default 0.75 would paint a 256 px
				// canvas ~192 px, past every signed-off cast read (the same trap the Mosiah lap called out). Scale rides the
				// FIGURE, not the canvas: the old drop read ~88 px (119 px x 0.75) and the class mark is ~88 px, so 0.42 keeps
				// the read (215 px -> ~90 px stage). The signed-off cast sits 87-111 px (Mosiah 87, Wash/Bruno/Brook ~99,
				// Asper ~101, Baldrun 111) -> USER CHOICE 2026-12-15: the LIFT to 0.46, so the 215-row figure paints ~99 px,
				// the mark the majority of the party already rides. The assistant pick (0.42, the held class read) was seat-
				// smoked at PD644 BEFORE the choice landed and was then replaced: 0.46 is the shipped knob, still a hand-play
				// read to retune by eye, since no tooling verifies size knobs on the field.
				// MEASURED RIDE FIX, no knob invention: the old drop's disc centre sits 21.5 px off the canvas bottom, yet the
				// branch never overrode the class-default rim 7.0 - so Hapi drew with his base band ~11 px ABOVE the contact
				// point the dash plate (y+12 in Game.cs) and the topple anchor off. Rim 30.5 measured this lap pins it on the
				// line. Symptom + geometry only: no measured playtest window is being quoted.
				// artTop parks the dash-cooldown rail at (canvasH - rim) and this sheet keeps a 33 px top gutter, so the rail
				// floats ~14 px above the cap - a rail-knob read owed to hand-play, not an art defect.
				// FACING: the figure is front-on with the leading shoulder to our left; flipH stays false and the hand-play
				// verdict governs, facing heuristics are not trusted.
				// ART-RAIL GATE (user 2026-12-15: APPROVED): art/characters/hapi.png plus its .png.import sidecar are COMMITTED
				// this lap - the first seat of the character lane to move through git (athios/hew/keeko/martha stay untracked and
				// the law never touches them). The pair lands byte-identical in the worktree, the user tree and all three seat
				// mirrors, and the import rail (rc 0, "reimport hapi.png") ran in all five seats before the commit.

				miniPath = "res://art/characters/hapi.png";

				// ROUND 61: class default 0.75 on a 256 px canvas = ~192 px stage, past every signed-off cast read

				miniScale = 0.46f;   // USER CHOICE 2026-12-15: the ~99 px cast mark, off the 215-row FIGURE (not the 256 px canvas)

				// ROUND 61: base-disc centre MEASURED 30.5 px off the canvas bottom (the class-default 7.0 floated the disc ~11 px
				// off the contact line)

				miniRim = 30.5f;

			}
			else if (displayName == "Athios")
			{
				// 2026-11-19 probe / 2026-11-23 size pass (user: raise the in-game read toward 0.5): Athios art probe
				// (175x235 canvas - the user's ~2x-quality drop, against the class's 78-98 W x 114-121 H). 235 px x 0.45 (ROUND 8, user: a little bigger than regular)
				// = ~106 px stage, a bit taller than the class read (~88 px at the default 0.75 on ~118 px sheets);
				// rim 31 is the base-band centre read from the canvas bottom (assistant pick, retune by eye at hand-play)
				miniPath = "res://art/characters/athios.png";
				miniScale = 0.42f; // ROUND 9 (user: "still a bit too big in-game, needs shrinking just a little more"): 0.45 -> 0.42, ~99 px vs the ~88 px class read
				miniRim = 31.0f;
			}
			// 2026-11-22: Hew art probe (256x256 canvas - the user's high-quality drop). 256 px x 0.30 =
			// ~77 px (Athios now reads ~106 px at 0.45); rim 34 is the base-plate
			// band centre read from the canvas bottom (assistant pick, retune by eye at hand-play; the SEL
			// lane has its OWN 0.46 knob)
			else if (displayName == "Hew")
			{
				// class's 78-98 W x 114-121 H). 256 px x 0.30 = ~77 px (ROUND 8, user: a little smaller than regular; assistant pick, retune by eye)
				miniPath = "res://art/characters/hew.png";
				miniScale = 0.30f; // ROUND 8 (user: a little smaller than regular): ~77 px vs the ~88 px class read
				miniRim = 34.0f;
			}

		if (miniPath != "")

		{

			Godot.Texture2D tex = GD.Load(miniPath) as Godot.Texture2D;

			if (tex != null)

			{

				_mini = new Godot.Sprite2D();

				_mini.Texture = tex;

				// 4.7 has no C# TextureFilterMode enum: 0 = TEXTURE_FILTER_NEAREST straight

				// into the native CanvasItem setter, so the painted edges stay hard

				_mini.Set("texture_filter", 0);

				_mini.Scale = new Vector2(miniScale, miniScale);
				_mini.FlipH = flipH; // draw-lane facing flip (Game.cs movement-mirror lane rides Scale.X, so FlipH composes with it and stays byte-true on the PNGs)

				// rim centre pinned to the rig origin: the topple AND the dash plate

				// (y+12 in Game.cs) anchor off this same contact point

				_mini.Position = new Vector2(0.0f, -(tex.GetHeight() * 0.5f - miniRim) * miniScale);
				_mini.Offset = new Vector2(miniCx, 0.0f); // ROUND 55 canvas-space horizontal centring (canvas px; the offset rides the node Scale so it MIRRORS with the movement-mirror and composes with FlipH - no-op at 0 for every other seat)

				// expose the art's top edge height (px above the rig origin) so Game.cs can park
				// the dash-cooldown rail above heads of any height (top canvas point sits (texH -
				// miniRim) px above the rim pin, scaled for the stage)
				artTop = ((float)tex.GetHeight() - miniRim) * miniScale;

				_rig.AddChild(_mini);

				_body.Size = new Vector2(0.0f, 0.0f); // art replaces the square outright

			}

		}

		// fx art armature (2026-11-01 art pass): sprites exist ONLY when the PC carries art on its

		// export; a missing load = null and the kit stays greybox exactly as shipped (the smoke

		// contract never depends on art). Children of the member node, parked invisible; the commit

		// hooks pose them with GlobalPosition and _fxT decay hides them off-beat.

		if (meleeFxArt != "")

		{

			Godot.Texture2D fxT = GD.Load(meleeFxArt) as Godot.Texture2D;

			if (fxT != null)

			{

				_meleeFx = new Godot.Sprite2D();

				_meleeFx.Texture = fxT;

				_meleeFx.Set("texture_filter", 0); // NEAREST like the painted minis: hard edges

				_meleeFx.Visible = false;

				AddChild(_meleeFx);

				// 2026-11-21 CLAW LINE law (user hand-play: overlapping strikes were the BUG - the march must step
				// steadily FURTHER OUT along ONE fixed direction, so every strike needs its OWN stamp): the volley
				// never widens a fan, swing j rides its OWN _rakeFx slot at its own depth along the frozen throw
				// line. The stamps ride their OWN set (RAKE_SLOTS = 8 = max strikes, Bruno's _cresFx precedent:
				// a variable-size march never fights a shared slot for a frame's placement): same art, same NEAREST
				// filter, parked invisible; the commit hook poses the swing's OWN slot and _fxT decay hides them off-beat.
				if (weaponKit == "claw")
				{
					_rakeFx = new Godot.Sprite2D[RAKE_SLOTS];

					for (int f2 = 0; f2 < RAKE_SLOTS; f2++)
					{
						_rakeFx[f2] = new Godot.Sprite2D();

						_rakeFx[f2].Texture = fxT;

						_rakeFx[f2].Set("texture_filter", 0); // NEAREST like the painted minis: hard edges

						_rakeFx[f2].Visible = false;

						AddChild(_rakeFx[f2]);
					}
				}
			}

		}

		if (shieldFxArt != "")

		{

			Godot.Texture2D fxT = GD.Load(shieldFxArt) as Godot.Texture2D;

			if (fxT != null)

			{

				_shldTex = fxT; // fx-feel10: keep only the texture; ShieldArt(slot) builds a disc per slot on use

			}

		}

		if (vialFxArt != "")

		{

			Godot.Texture2D fxT = GD.Load(vialFxArt) as Godot.Texture2D;

			if (fxT != null)

			{

				_vialFx = new Godot.Sprite2D();

				_vialFx.Texture = fxT;

				_vialFx.Set("texture_filter", 0); // NEAREST like the painted minis: hard edges

				_vialFx.Visible = false;

				AddChild(_vialFx);

			}

		}

		if (bookFxArt != "")

		{

			Godot.Texture2D fxT = GD.Load(bookFxArt) as Godot.Texture2D;

			if (fxT != null)

			{

				_bookFx = new Godot.Sprite2D();

				_bookFx.Texture = fxT;

				_bookFx.Set("texture_filter", 0); // NEAREST like the painted minis: hard edges

				_bookFx.Scale = new Vector2(0.5f, 0.5f); // 66x73 cut reads ~33 px on the 118 px profile (retune by eye)

				_bookFx.Position = new Vector2(0.0f, -104.0f); // floats above the head: beam art origin (retune by eye)

				_bookFx.Visible = false;

				AddChild(_bookFx);

			}

		}

		if (weaponKit == "beam")

		{

			_beamFx = new Godot.Control[4]; // 1 base + 3 Split Beams ranks max (slot cap)


			Godot.Texture2D bft = (beamFxArt != "") ? GD.Load(beamFxArt) as Godot.Texture2D : null; // the user-picked lance (art rail CLOSED 2026-11-14)
			for (int b2 = 0; b2 < 4; b2++)

			{

				 Godot.Control slot = null;

				 if (bft != null)
				 {

					 Godot.TextureRect br = new Godot.TextureRect();

					 br.Texture = bft;

					 br.Set("texture_filter", 0); // NEAREST like the painted minis: hard edges

					 br.Set("stretch_mode", 0); // STRETCH_SCALE: the lance stretches to the tome->prey span

					 slot = br;

				 }
				 else
				 {

					 Godot.ColorRect cr = new Godot.ColorRect();

					 cr.Color = new Color(0.45f, 0.65f, 1.0f, 0.95f); // indigo-cyan fallback band (assistant pick, art-absent lane)

					 slot = cr;

				 }

				 _beamFx[b2] = slot;

				_beamFx[b2].Position = new Vector2(0.0f, -107.0f); // band centred on the tome line (the draw lane rotates it tome->prey per volley)

				_beamFx[b2].Size = new Vector2(0.0f, BEAM_BAND_PX); // built at the band width (the draw lane restretches per volley)

				_beamFx[b2].ZIndex = 3; // above the horde bodies, below the chip UI

				_beamFx[b2].Visible = false;

				AddChild(_beamFx[b2]);

			}

		}

		// Hew Thunder Cannon flash band: ONE ColorRect slot (no art-rail lane shipped for the kit
		// yet - the ColorRect fallback idiom); the draw lane restretches it muzzle->prey per volley.
		if (weaponKit == "cannon")
		{
			_cannonFx = new Godot.ColorRect();
			_cannonFx.Color = new Color(1.0f, 0.55f, 0.2f, 0.9f); // ember-orange blast band (assistant pick, retune by eye)
			_cannonFx.Position = new Vector2(0.0f, -20.0f); // muzzle origin: just above the body line (retune by eye)
			_cannonFx.Size = new Vector2(0.0f, (float)(CANNON_BAND_PX * 2.0)); // built at the band width (the draw lane restretches per volley)
			_cannonFx.ZIndex = 3; // above the horde bodies, below the chip UI
			_cannonFx.Visible = false;
			AddChild(_cannonFx);
		}

		// Thunder-cannon BEAM art lane (lap-6 FX v3 - user backpedal: "the flash and the beam SHOULD be separate
		// because of scaling in-game"): this rail = the LANCE ALONE + a transparent LEFT pad as wide as the lance,
		// so the TEXTURE-CENTER pivot parks the flare's left edge AT the seat and the volley's Scale.x stretch
		// reaches gun->prey. Rail law: art = 146x36 = pad 73 + lance 73. "" art keeps the ember ColorRect band
		// the whole shot (the approved fallback contract).
		if (cannonFxArt != "")
		{
			Godot.Texture2D mfx = GD.Load(cannonFxArt) as Godot.Texture2D;
			if (mfx != null)
			{
				_muzzleFx = new Godot.Sprite2D();
				_muzzleFx.Texture = mfx;
				_muzzleFx.Set("texture_filter", 0); // NEAREST like the painted minis: hard edges
				_muzzleFx.Position = new Vector2(0.0f, -20.0f); // muzzle seat (the band's own line)
				_muzzleFx.ZIndex = 4; // above the band, below the chip UI
				_muzzleFx.Visible = false;
				AddChild(_muzzleFx);
			}
		}
		// Thunder EXPLOSION stamp (lap-6 FX v2 - user 2026-11-23: "it should be an explosion... just scaling up
		// the current FX to the size of the blast ring"): ONE blob child of the body; the commit hook scales it to the ring. "" art = the ring still bites, no paint.
		if (splashFxArt != "")
		{
			Godot.Texture2D sfx = GD.Load(splashFxArt) as Godot.Texture2D;
			if (sfx != null)
			{
				_splashFx = new Godot.Sprite2D[1]; // ONE blob: the hook scales it to the blast ring
				for (int f2 = 0; f2 < 1; f2++)
				{
					_splashFx[f2] = new Godot.Sprite2D();
					_splashFx[f2].Texture = sfx;
					_splashFx[f2].Set("texture_filter", 0); // NEAREST like the painted minis: hard edges
					_splashFx[f2].Visible = false;
					AddChild(_splashFx[f2]);
				}
			}
		}
		// Thunder muzzle BURST (lap-6 FX v3 - separate art again, per the user's scaling verdict): one Sprite2D stamped
		// NATIVE at the muzzle seat per volley; "" art = the stretched beam alone is the whole shot. Circle rides
		// NO rotation (symmetric). The burst art is the full beam generation's LEFT burst cropped out of it.
		if (flashFxArt != "")
		{
			Godot.Texture2D ffx = GD.Load(flashFxArt) as Godot.Texture2D;
			if (ffx != null)
			{
				_flashFx = new Godot.Sprite2D();
				_flashFx.Texture = ffx;
				_flashFx.Set("texture_filter", 0); // NEAREST like the painted minis: hard edges
				_flashFx.Position = new Vector2(0.0f, -20.0f); // muzzle seat (the beam flare's own point)
				_flashFx.ZIndex = 5; // above the beam flare so the burst reads as the shot's origin
				_flashFx.Visible = false;
				AddChild(_flashFx);
			}
		}
		// The Hew cog-art gate retired WITH the FX cog pool (user hand-play 2026-11-30: "there should
		// be only one [cog]"): the real pk=3 Pickup loads hew_gear.png for itself, so the shared
		// Game.cogFxTex wiring and the export that fed it went out together.


		// Hapi column art: ONE load at tree entry wires the SHARED Game.pillarFxTex the column pool paints

		// with (mirrors the axe/beam art gates); null art = SpawnPillarFx silently skips the paint.

		if (pillarFxArt != "")

		{

				Game hpg = GetParent() as Game;

				if (hpg != null)

					hpg.pillarFxTex = GD.Load(pillarFxArt) as Godot.Texture2D;

		}

		if (axeFxArt != "")

		{

			Godot.Texture2D fxT = GD.Load(axeFxArt) as Godot.Texture2D;

			if (fxT != null)

			{

				_axeFx = new Godot.Sprite2D[5];

				for (int f2 = 0; f2 < 5; f2++)

				{

					_axeFx[f2] = new Godot.Sprite2D();

					_axeFx[f2].Texture = fxT;

					_axeFx[f2].Set("texture_filter", 0);

					_axeFx[f2].Visible = false;

					AddChild(_axeFx[f2]);

				}

				_cresFx = new Godot.Sprite2D[CRESCENT_VOLLEYS * CRESCENT_ART]; // ROUND 13: CRESCENT_VOLLEYS sets of CRESCENT_ART slots, so overlapping volleys never fight for a slot

				for (int f2 = 0; f2 < CRESCENT_VOLLEYS * CRESCENT_ART; f2++)

				{

					_cresFx[f2] = new Godot.Sprite2D();

					_cresFx[f2].Texture = fxT;

					_cresFx[f2].Set("texture_filter", 0);

					_cresFx[f2].Visible = false;

					AddChild(_cresFx[f2]);

				}

			}

		}

		_ds = new Label();

		_ds.Position = new Vector2(-24.0f, -58.0f); // above-head label lane (the dash bar

													// moved under the mini 2026-10-21, so this

													// lane no longer fights it)

		AddChild(_ds);

		// d20 death-save chip (DESIGN:12): paper face + ink number + state ring, parked

		// to the body's right so it never fights the ds label (y-58), the dash bar

		// (y-42) or the channel bar (y-30). Pure ColorRects/Labels - the C# _draw hook

		// is dead in 4.7.

		_chipRing = new Godot.ColorRect();

		_chipRing.Size = new Vector2(40.0f, 40.0f);

		_chipRing.Position = new Vector2(12.0f, -20.0f);

		_chipRing.Color = new Color(0.70f, 0.70f, 0.70f, 1.0f);

		_chipRing.ZIndex = 6;

		AddChild(_chipRing);

		_chipFace = new Godot.ColorRect();

		_chipFace.Size = new Vector2(34.0f, 34.0f);

		_chipFace.Position = new Vector2(15.0f, -17.0f);

		_chipFace.Color = new Color(0.957f, 0.929f, 0.847f, 1.0f); // grimoire paper

		_chipFace.ZIndex = 7;

		AddChild(_chipFace);

		_chipNum = new Label();

		_chipNum.Position = new Vector2(23.0f, -14.0f); // ink sits INSIDE the face

		// the invisible-chip bug: a Label's default theme color is near-white on a

		// paper-white face - the roll never showed. Dark grimoire ink instead.

		_chipNum.Modulate = new Color(0.10f, 0.09f, 0.08f, 1.0f);

		_chipNum.ZIndex = 8;

		AddChild(_chipNum);
		// ANGER MARK build (user 2026-12-03): four short red strokes around a 2 px void read as the
		// anime vein-pop; pure ColorRect children of a body-child node (no PNG ever), hidden until the
		// FrenzyParty clock runs. Off the y-58 ds label lane and the x+12 chip lane: it parks TOP-LEFT.
		// ROUND 29 (user hand-play 2026-12-05: "the rage_veins_26 you managed to generate from it looks
		// good, so let's go with that. Make sure it's closer to the player character's heads."): the rail
		// is the user's OWN hand-drawn vein, cut straight from their pasted PNG through the 6-step
		// converter (art/fx/rage_anger_mark.png: 26 px canvas, ONE component, 0 chips, corner alphas 0,
		// 390 visible px, soft alpha 0.85 of visible) - RESIZED, never regenerated. It replaces the four
		// strokes when it loads; a null load keeps the greybox EXACTLY as shipped, so the smoke contract
		// never depends on art. The anchor moves IN and UP for the head band: the mini rig origin sits ~39
		// px above the node, the crown reads ~y -83 and the torso middle ~y -35, so the head band is y
		// -70..-45 and the old (-38,-50) floated 13 px OUTSIDE the head; -30 tucks the stamp's right edge
		// against it. x still stays left of the x -24 ds label lane and clear of the x+12 chip lane.
		_angPop = new Godot.Node2D();
		_angPop.Position = new Vector2(-30.0f, -60.0f); // head band, tucked left of the crown
		_angPop.Visible = false; // reads only while angerT > 0 (the per-frame block below flips it)
		AddChild(_angPop);
		// ONE centred stamp at the chip rung when the rail loads; the rail read stays RAGE_MARK_PX stage
		// px whatever the canvas height, NEAREST like the painted minis so the painted edges stay hard.
		// Children inherit _angPop.Visible, so the per-frame gate below stays untouched, and the art
		// branch and the greybox branch are mutually exclusive: the strokes never fight the stamp.
		Godot.Texture2D _angTex = GD.Load("res://art/fx/rage_anger_mark.png") as Godot.Texture2D;
		if (_angTex != null)
		{
			_angMark = new Godot.Sprite2D();
			_angMark.Texture = _angTex;
			_angMark.Set("texture_filter", 0); // NEAREST like the painted minis: hard edges
			_angMark.Scale = new Vector2(RAGE_MARK_PX / _angTex.GetHeight(), RAGE_MARK_PX / _angTex.GetHeight()); // rail read stays 26 stage px
			_angMark.ZIndex = 6; // the chip rung: above the body, under the die ink
			_angPop.AddChild(_angMark);
		}
		else
		{
			// greybox exactly as shipped: four strokes around a 2 px void.
			Godot.ColorRect _angU = new Godot.ColorRect();
			_angU.Size = new Vector2(3.0f, 5.0f);
			_angU.Position = new Vector2(-1.5f, -8.0f); // top stroke over the void
			_angU.Color = new Color(0.88f, 0.24f, 0.24f, 1.0f); // rage red
			_angU.ZIndex = 6; // the chip rung: above the body, under the die ink
			_angPop.AddChild(_angU);
			Godot.ColorRect _angD = new Godot.ColorRect();
			_angD.Size = new Vector2(3.0f, 5.0f);
			_angD.Position = new Vector2(-1.5f, 3.0f); // bottom stroke
			_angD.Color = new Color(0.88f, 0.24f, 0.24f, 1.0f);
			_angD.ZIndex = 6;
			_angPop.AddChild(_angD);
			Godot.ColorRect _angL = new Godot.ColorRect();
			_angL.Size = new Vector2(5.0f, 3.0f);
			_angL.Position = new Vector2(-8.0f, -1.5f); // left stroke
			_angL.Color = new Color(0.88f, 0.24f, 0.24f, 1.0f);
			_angL.ZIndex = 6;
			_angPop.AddChild(_angL);
			Godot.ColorRect _angR = new Godot.ColorRect();
			_angR.Size = new Vector2(5.0f, 3.0f);
			_angR.Position = new Vector2(3.0f, -1.5f); // right stroke
			_angR.Color = new Color(0.88f, 0.24f, 0.24f, 1.0f);
			_angR.ZIndex = 6;
			_angPop.AddChild(_angR);
		}

		_chanBg = new Godot.ColorRect();

		_chanBg.Size = new Vector2(48.0f, 6.0f);

		_chanBg.Position = new Vector2(-24.0f, -30.0f);

		_chanBg.Color = new Color(0.12f, 0.11f, 0.10f, 0.9f);

		_chanBg.ZIndex = 7;

		AddChild(_chanBg);

		_chanFill = new Godot.ColorRect();

		_chanFill.Size = new Vector2(0.0f, 6.0f);

		_chanFill.Position = new Vector2(-24.0f, -30.0f);

		_chanFill.Color = new Color(0.83f, 0.64f, 0.24f, 1.0f); // gold = rescue channel running

		_chanFill.ZIndex = 8;

		AddChild(_chanFill);

	// (telegraph spoke armature construction REMOVED 2026-11-08: temporary attack lines
	// cut from the two melee members on the user request; nothing builds the pivot now.)

		// Spirit Guardians ring (Alvora): six motes orbiting at the ring radius under one pivot.

		// Built for EVERY member and hidden by the visibility gate below unless this member IS

		// the aura kit, so the art pass never has to special-case which member owns which armature.

		// The pivot's live Scale carries the "wider ring" rank, so the motes are authored at the

		// base radius only.

		_auraPivot = new Godot.Node2D();

		_auraPivot.Name = "Guardians";

		AddChild(_auraPivot);

		_auraPivot.Visible = false;

		_auraParts = new Godot.ColorRect[6];

		for (int i = 0; i < 6; i++)

		{

			Godot.ColorRect s = new Godot.ColorRect();

			s.Size = new Vector2(9.0f, 9.0f);

			float a = (float)(System.Math.PI * 2.0 * i / 6.0);

			s.Position = new Vector2((float)System.Math.Cos(a) * range, (float)System.Math.Sin(a) * range);

			// twilight violet: the guardians read as spirits, not another weapon flash

			s.Color = new Color(0.72f, 0.55f, 0.95f, 0.5f);

			s.ZIndex = 4; // under the body (5) so a mote never hides the mini

			_auraPivot.AddChild(s);

			_auraParts[i] = s;

		}

		// user 2026-11-02 art pass: the six motes ride the Alvora sprite (art/fx/alvora_spirit.png,

		// 94x104) tinted spectral blue at ~1/3 native size (the user's "shrink it down to about 1/3"),

		// parked on the SAME ring spots as the greybox and parented to the same pivot. PURE ART:

		// hit test, pulse flare timing and ring ranks untouched.

		if (spiritFxArt != "")

		{

			Godot.Texture2D fxT = GD.Load(spiritFxArt) as Godot.Texture2D;

			if (fxT != null)

			{

				_auraSprites = new Godot.Sprite2D[6];

				for (int i2 = 0; i2 < 6; i2++)

				{

					_auraParts[i2].Visible = false; // art owns this mote slot

					_auraSprites[i2] = new Godot.Sprite2D();

					_auraSprites[i2].Texture = fxT;

					_auraSprites[i2].Set("texture_filter", 0);

					_auraSprites[i2].Position = _auraParts[i2].Position; // same authored ring spot as the greybox

					_auraSprites[i2].Scale = new Vector2(0.25f, 0.25f); // user 2026-11-02: 1/4 of the 94x104 art (-> ~24x26 on screen)

						_auraSprites[i2].Modulate = new Color(0.62f, 0.88f, 0.85f, 0.6f); // fx-feel9 (user 2026-11-02: "update Alvora's spirit transparency to 40%"): alpha 0.6 = 40% transparent (was 0.2); the flare + settle loops rewrite this Modulate every frame, so their alpha matches (all three 0.6)

					_auraSprites[i2].ZIndex = 4; // same layer the greybox motes hold, under the body (5)

					_auraPivot.AddChild(_auraSprites[i2]);

				}

				// user 2026-11-02: a translucent teal disc out to the spirit ring so the aura READS as an area,

				// not six lone dots - it rides the SAME pivot, so wide-ring/AREA scaling stretches it exactly

				// like the hit test does (hit test, ring ranks and pulse timing untouched: PURE ART)

				Godot.Polygon2D auraDisc = new Godot.Polygon2D();

				auraDisc.Name = "AuraArea";

				auraDisc.ZIndex = 3; // under the motes (4) and the body (5)

				auraDisc.Set("modulate", new Color(0.35f, 0.75f, 0.72f, 0.18f)); // light teal fill, ~18% alpha (assistant pick of the user's "semi-transparent teal")

				Vector2[] disc = new Vector2[24]; // 24-gon: smooth enough at ring scale, zero Rng

				for (int i3 = 0; i3 < 24; i3++)

					disc[i3] = new Vector2((float)(System.Math.Cos(System.Math.PI * 2.0 * i3 / 24.0) * range), (float)(System.Math.Sin(System.Math.PI * 2.0 * i3 / 24.0) * range)); // reaches the spirit ring spots (same authored radius)

				auraDisc.Polygon = disc;

				_auraPivot.AddChild(auraDisc);
				_auraDisc = auraDisc; // keep a handle so the disc can hold still while the ring orbits

			}

		}

	}



	public void SetDsText(string s)

	{

		if (_ds != null)

			_ds.Text = s;

	}



	public void SetDsTemp(string s, double hold)

	{

		SetDsText(s);

		dsHold = (float)hold;

	}



	// ---------- canonical stat accessors (StatTags registry) ----------

	// the cooldown length the ult gauge fills against: the spiral chip in Game.cs reads
	// this so meta that shortens the ult also speeds the spiral. It lives here, next to
	// the one constant it divides, rather than as a second copy of the 120 s gate
	public double ultGate()
	{
		return ULT_CD_BASE / stat[StatTags.ULT];
	}
	// ---------- ultimate button (R, user 2026-10-25) ----------

	public int ultKey()

	{

		if (displayName == "Baldrun")

			return 1; // Giant's Might

		if (displayName == "Mosiah")

			return 2; // Bardic Inspiration

		if (displayName == "Alvora")

			return 3; // Guardian Awakening

		if (displayName == "Asper")

			return 4; // Swarm of Bees

		if (displayName == "Yu")

			return 5; // The Kaka

		if (displayName == "Stack")

			return 6; // Experimental Elixir (the draw lives on Game.ElixirParty)

		if (displayName == "Wash")

			return 7; // Oakhollow Assemble! (the walk lives on Game.OakHollowParty)

		// Bruno "Axes Away!" (user 2026-10-31): his OWN orbit, no roster walk - the blades

		// are PartyMember lanes, Game only sets the spin clock

		if (displayName == "Bruno")

			return 8; // Axes Away! (the spin clock lives on Game.BrunoAxesAway)

		// Brook "Assassination" (user 2026-10-31): party-wide window, the walk lives on Game

		// like bardic/oak/elixir (every ally carries its OWN assT clock set by the walk)

		if (displayName == "Brook")

			return 9; // Assassination (the window lives on Game.AssassinationParty)

		// Keeko "Rewrite Reality" (user 2026-11-14): the freeze clock + the final-boss fallback live

		// on Game.RewriteReality (spawns born frozen; vs FINAL bosses it is +25% damage instead)

		if (displayName == "Keeko")

				return 10; // Rewrite Reality (the walk lives on Game.RewriteReality)

		// Hapi "Bring Out Yer Dead!" (user 2026-11-17): seat 11. The ult opens a 10 s conversion window

		// (convT, decaying beside ultT); the kill lane itself lives on Game.OnEnemyKilled.

		// Athios "Beastial Rage" (user 2026-11-19): seat 12, party-wide rageT window via Game.RallyParty
		if (displayName == "Athios")
			return 12; // Beastial Rage: half damage + 50% attack speed + 1 attack for 10 s
		if (displayName == "Hapi")

				return 11; // Bring Out Yer Dead! (window on convT; rises + leader halves live on Game)
		// Hew "Maximum Firepower!" (user 2026-11-22): seat 13. The clock lives HERE (ultT); Martha's
		// half of the ult (invulnerable +25% dmg +25% attack speed) lives on Game reading Hew's ultT.
		if (displayName == "Hew")
			return 13; // Maximum Firepower! (10 s window on ultT; Martha's half lives on Game)
		return 0; // other PCs: no ultimate authored yet (future lanes land here)

	}

	public bool TryUltimate()

	{

		if (ultCdT > 0.0)

		{

			GD.Print("[10thAge] (ult) " + displayName + " still cooling: " +

				(int)System.Math.Ceiling(ultCdT) + " s");

			return false; // press on cooldown is a no-op, gate not wasted

		}

		if (ultKey() == 1)

		{

			ultCdT = ULT_CD_BASE / stat[StatTags.ULT];

			ultT = ULT_LASTS;

			_grown = true;

			Scale = new Vector2((float)ULT_SIZE, (float)ULT_SIZE);

			GD.Print("[10thAge] (ult) Giant's Might: " + displayName +

				" doubles size and reach (damage x1.5, attack speed x1.5) for " + (int)ULT_LASTS +

				" s, gate " + (int)(ULT_CD_BASE / stat[StatTags.ULT]) + " s");

			return true;

		}

		else if (ultKey() == 2)

		{

			ultCdT = ULT_CD_BASE / stat[StatTags.ULT];

			// roster walk lives on Game (private _party; the group API would wrestle

			// Godot.Array bindings); it sets insT on EVERY ally incl. the caster

			Game g2 = GetParent() as Game;

			if (g2 != null)

				g2.InspireParty(INS_LASTS);

			GD.Print("[10thAge] (ult) Bardic Inspiration: " + displayName +

				" rallies ALL allies (+25% damage, +25% attack speed) for " + (int)INS_LASTS +

				" s, gate " + (int)(ULT_CD_BASE / stat[StatTags.ULT]) + " s");

			return true;

		}

		else if (ultKey() == 3)

		{

			ultCdT = ULT_CD_BASE / stat[StatTags.ULT];

			awaT = AWA_LASTS;

			awaKills = 0;

			_awaUp = true;

			GD.Print("[10thAge] (ult) Guardian Awakening: " + displayName +

				" doubles ring reach (after ranks) and burns it +25% for " + (int)AWA_LASTS +

				" s; every horde kill while awake heals ALL allies 1 hp, gate " +

				(int)(ULT_CD_BASE / stat[StatTags.ULT]) + " s");

			return true;

		}

		else if (ultKey() == 4)

		{

			ultCdT = ULT_CD_BASE / stat[StatTags.ULT];

			// the swarm lives on Game: it owns the enemy registry and the bee pool;

				// the member just stamps the fan center (user: circle around Asper)

				// ROUND 52 (user 2026-12-12): "all bees (this includes his ultimate) 50% of Asper's stats as
				// their scaling" - hunter dmg/s is HALF his stat-scaled damage rate (EffDamage / EffCooldown),
				// floored at the kit's 5 dmg/s baseline (his baseline rate is ~10/s, so Lv-fresh bees stay honest).
				double hunterDps = System.Math.Max(5.0, 0.5 * EffDamage() / (double)System.Math.Max(0.25, (double)EffCooldown()));
			Game g3 = GetParent() as Game;

			if (g3 != null)

				g3.SpawnBees(GlobalPosition, hunterDps);

			GD.Print("[10thAge] (ult) Swarm of Bees: " + displayName +

				" looses 6 hunters in a circle (" + hunterDps + " dmg/s each, 10 s) spread out to hunt, gate " +

				(int)(ULT_CD_BASE / stat[StatTags.ULT]) + " s");

			return true;

		}

		else if (ultKey() == 5)

		{

			ultCdT = ULT_CD_BASE / stat[StatTags.ULT];

			// the empowered familiar lives on the Game-side summon pool: it already steers, fuses and

			// blasts no-split, so the member just stamps the ring center and the ALREADY-SCALED

			// kit numbers - the x2 damage and x2 blast multiply on top of that scaling inside

			// SpawnKakas (same discipline as AWA_RANGE after the AREA tag).

			Game g4 = GetParent() as Game;

			if (g4 != null)

			{

				float blast = (float)(minionRadius * stat[StatTags.AREA] * LeaderAreaMul()); // wider burst rank: same as the ritual | Bruno lead +15%

				g4.SpawnKakas(GlobalPosition, RollDamage(g4, weaponDamage), minionFuse, blast, minionSpeed, luckR);

			}

			GD.Print("[10thAge] (ult) The Kaka: " + displayName +

				" looses 6 empowered familiars in a circle (blast x2, damage x2 after ranks, same fuse) that spread out, gate " +

				(int)(ULT_CD_BASE / stat[StatTags.ULT]) + " s");

			return true;

		}

		else if (ultKey() == 6)

		{

			ultCdT = ULT_CD_BASE / stat[StatTags.ULT];

			// the draw + the six clocks live on the Game side: it owns the roster walk and the RNG

			Game g5 = GetParent() as Game;

			if (g5 != null)

				g5.ElixirParty();

			GD.Print("[10thAge] (ult) Experimental Elixir: " + displayName +

				" brews TWO random elixirs of six (10% all six) for ALL allies 10 s, gate " +

				(int)(ULT_CD_BASE / stat[StatTags.ULT]) + " s");

			return true;

		}

		else if (ultKey() == 7)

		{

			ultCdT = ULT_CD_BASE / stat[StatTags.ULT];

			// the party-wide clock lives on the Game side: it owns the roster walk (same discipline as

			// bardic/bees/kaka/elixir)

			Game g6 = GetParent() as Game;

			if (g6 != null)

				g6.OakhollowParty();

			GD.Print("[10thAge] (ult) Oakhollow Assemble!: " + displayName +

				" rallies ALL allies (+25% move, +5 armour, regen 1% max hp/s) for 10 s, gate " +

				(int)(ULT_CD_BASE / stat[StatTags.ULT]) + " s");

			return true;

		}

		// Bruno "Axes Away!" (user 2026-10-31): the spin clock lives on the Game side like

		// the oak walk (Game sets m.orbitT + prints the cast line); the blades + pulses are

		// PartyMember lanes (his own orbit, no roster walk needed). Blades + disc + bleed are

		// read LIVE by the spin lane, so the spin "gains the effects of all upgrades".

		else if (ultKey() == 8)

		{

			ultCdT = ULT_CD_BASE / stat[StatTags.ULT];

			Game g7 = GetParent() as Game;

			if (g7 != null)

				g7.BrunoAxesAway(this);

			GD.Print("[10thAge] (ult) Axes Away!: " + displayName +

				" hurls " + (2 + axeN) + " massive axes that spin around him for 10 s (size + spin speed + bleed ride his ranks), gate " +

				(int)(ULT_CD_BASE / stat[StatTags.ULT]) + " s");

			return true;

		}

		// Brook "Assassination" (user 2026-10-31): the identification IS the window - the

		// party reads weak points through its own crit/multistrike readers (RollDamage asks

		// assT live), so Game only walks the roster to set each ally's own assT clock.

		else if (ultKey() == 9)

		{

			ultCdT = ULT_CD_BASE / stat[StatTags.ULT];

			Game g8 = GetParent() as Game;

			if (g8 != null)

				g8.AssassinationParty();

			GD.Print("[10thAge] (ult) Assassination: " + displayName +

				" reads the prey's weak points - ALL allies gain +25% multistrike, +15% crit chance and +25% crit damage for 10 s, gate " +

				(int)(ULT_CD_BASE / stat[StatTags.ULT]) + " s");

			return true;

		}

		// Keeko "Rewrite Reality" (user 2026-11-14; FULL freeze + boss law 2026-12-06 hand-play): every horde

		// enemy is pinned (no chase, shots, slams or contact damage) for 10 s on the Game clock, spawns included;
		// boss-type bodies are never frozen and instead take +25% damage for 10 s

		else if (ultKey() == 10)

		{

			ultCdT = ULT_CD_BASE / stat[StatTags.ULT];

				Game g9 = GetParent() as Game;

				if (g9 != null)

						g9.RewriteReality();

				GD.Print("[10thAge] (ult) Rewrite Reality: " + displayName +

						" freezes every horde enemy (incl. any that spawn) in place for 10 s - no chase, shots, slams or contact damage - boss-type bodies instead take 25% increased damage for 10s, gate " +

						(int)(ULT_CD_BASE / stat[StatTags.ULT]) + " s");

				return true;

		}

		// Hapi "Bring Out Yer Dead!" (user 2026-11-17): opens the 10 s CONVERSION WINDOW on convT. Game.OnEnemyKilled

		// rises every NON-BOSS kill while ANY joined member's window is up (corpses rise with their own stats

		// and die 10 s after THEIR OWN rise); while Hapi leads, 5% of slain enemies rise as halves that taunt.

		else if (ultKey() == 11)

		{

				convT = 10.0; // the window clock: decays beside ultT in _Process, read by Game on every kill

				ultCdT = ULT_CD_BASE / stat[StatTags.ULT];

				GD.Print("[10thAge] (ult) Bring Out Yer Dead!: kills for 10 s rise as risen allies (while Hapi leads, 5% of slain rise as halves that taunt), gate " + (int)(ULT_CD_BASE / stat[StatTags.ULT]) + " s");

				return true;

		}
		// Athios "Beastial Rage" (user 2026-11-19): 10 s PARTY-WIDE window on each member's own rageT -
		// half damage taken (Game.TakeHit), +50% attack speed (EffCooldown RAGE_SPD), +1 attack (Strikes()
		// for volley kits; the claw combo adds a swing at its own commit). ultT stays UNSET here on purpose:
		// paying ULT_SPD on top of RAGE_SPD would square the caster's cadence.
		else if (ultKey() == 12)
		{
			ultCdT = ULT_CD_BASE / stat[StatTags.ULT];
			Game g12 = GetParent() as Game;
			if (g12 != null)
				g12.RallyParty(RAGE_LASTS);
			GD.Print("[10thAge] (ult) Beastial Rage: the squad takes half damage and attacks 50% faster with +1 attack for 10 s, gate " + (int)(ULT_CD_BASE / stat[StatTags.ULT]) + " s");
			return true;
		}
		// Hew "Maximum Firepower!" (user 2026-11-22): 10 s on OWN clocks - Hew takes +25% damage
		// (RollDamage's 1.25 cannon term) and +50% beam radius (cannon lane's x1.5); the reach stays
		// pinned (EffRange). Martha's half (invulnerable +25% dmg +25% attack speed) is GAME-side,
		// reading this ultT through GetMemberByIndex(12); ULT_SPD is deliberately NOT paid here:
		// Hew's own ult grants no speed, only Martha's half does.
		else if (ultKey() == 13)
		{
			ultCdT = ULT_CD_BASE / stat[StatTags.ULT];
			ultT = ULT_LASTS;
			GD.Print("[10thAge] (ult) Maximum Firepower!: Hew +25% damage and +50% beam area, Martha invulnerable +25% damage +25% attack speed for 10 s, gate " + (int)(ULT_CD_BASE / stat[StatTags.ULT]) + " s");
			return true;
		}
		// GD.Print("[10thAge] (ult) " + displayName + " has no ultimate yet");

		return false;

	}



	/** Seed the stat store from the registry BASE (once, in _EnterTree). */

	public void SeedStatStore()

	{

		for (int i = 0; i < StatTags.N; i += 1)

			stat[i] = StatTags.BASE[i];

		stat[StatTags.ARMOUR] += baseArmour; // per-PC authored armour lands on the store

		// Brook authored evasion (user 2026-10-31: 10% dodge): like armour, the EVASION tag

		// seeds at BASE then adds this per-PC number (reader lives on Game.TakeHit)

	 stat[StatTags.EVASION] += baseEvasion;    // authored dodge lands on the store

	 stat[StatTags.CRIT_CHANCE] += baseCrit;   // authored crit lands on the store (BASE seeds every PC 0.05; Athios rides +0.05 on the node = 0.10 total)

	}

	/** Authored weaponDamage scaled by the ATTACK_DAMAGE tag. */

	public double EffDamage() { return weaponDamage * stat[StatTags.ATTACK_DAMAGE]; }

	/** THE attack-speed read: ATTACK_SPEED tag x kit/ult/rage multipliers x leader bonus (clamped). */

	public double AtkSpdMul()

	{

		double spd = stat[StatTags.ATTACK_SPEED] * (insT > 0.0 ? INS_SPD : 1.0) * (ultT > 0.0 ? ULT_SPD : 1.0) * (rageT > 0.0 ? RAGE_SPD : 1.0) * LeaderAtkSpdMul(); // bardic +25% | Giant's Might +50% attack speed (user 2026-11-06) | Keeko lead +10% (Gekkota Training)

		if (spd < 0.05)

			spd = 0.05; // clamp: stacked speed cards can't drive the timer to zero

		return spd;

	}

	/** Authored cooldown divided by AtkSpdMul (higher = faster attacks). */

	public double EffCooldown()

	{

		// Hew "Thunder Cannon" (user 2026-11-22): the attack can NEVER be faster than its base
		// 2.0 - speed bonuses instead buy damage in RollDamage at FULL rate (ROUND 24: was HALF rate).
		if (weaponKit == "cannon")
			return cooldown;
		return cooldown / AtkSpdMul(); // now reads the SHARED multiplier (the claw stagger divides by it too)

	}

	/** Bruno seat 7 perk readers (user 2026-10-31: "All allies gain 15% increased attack size

	(area) and 10% increased movement speed" while Bruno leads): the Game handle multiplies at the

	READER sites like Mosiah's pierce - NO stat-store writes, so the 17-row audit stays a

	permanent-grant ledger and a seat swap retargets by itself. */

	private double LeaderAreaMul() { Game g = GetParent() as Game; return g == null ? 1.0 : g.LeaderAreaMul(); }

	private double LeaderInspireHp() { Game g = GetParent() as Game; return g == null ? 0.0 : g.LeaderInspireHp(); } // Inspiring Leader seat rides live (same GetParent discipline as the Bruno pair)

	private double LeaderMoveMul() { Game g = GetParent() as Game; return g == null ? 1.0 : g.LeaderMoveMul(); }

	private double LeaderAtkSpdMul() { Game g = GetParent() as Game; return g == null ? 1.0 : g.LeaderAtkSpdMul(); } // Keeko lead (Gekkota Training): +10% attack speed for ALL allies while she leads

	/** Authored reach scaled by the AREA tag (Bruno lead: +15%). */

	public double EffRange() { return weaponKit == "cannon" ? range : range * stat[StatTags.AREA] * (ultT > 0.0 ? ULT_RANGE : 1.0) * (awaT > 0.0 ? AWA_RANGE : 1.0) * LeaderAreaMul() * (1.0 + beamReach); } // awakening widens too | Bruno lead widens too | Keeko Arcane Reach +10%/rank (factor 1 for every other kit) | Hew (user 2026-11-22): reach is PINNED like Asper's base - radius upgrades widen the BAND at the commit site, never the shot

	/** Authored maxHp plus the additive HEALTH tag (points). */

	public double EffMaxHp() { return maxHp + stat[StatTags.HEALTH] + LeaderInspireHp() + TEST_HP; } // Inspiring Leader seat: +15 hp ceiling for ALL allies while Wash leads | TEMP-TRACK: M1_TEST_HP bump, 0 when unset. Removal: grep TEMP-TRACK
	// TEMP-TRACK: TEST_HP mirror of the M1_TEST_HP env valve. Removal: grep TEMP-TRACK
	public static double TEST_HP = 0.0;
	// TEMP-TRACK: TEST_ARM mirror of the M1_TEST_ARM env valve (bench armour for the automated
	// seats; consumed by Game.cs TakeHit + card rows). Removal: grep TEMP-TRACK
	public static double TEST_ARM = 0.0;

	/** Authored baseSpeed scaled by the MOVEMENT_SPEED tag. */

	public double EffMove() { return baseSpeed * stat[StatTags.MOVEMENT_SPEED] * (elixSwiftT > 0.0 ? 1.10 : 1.0) * (oakT > 0.0 ? 1.25 : 1.0) * LeaderMoveMul(); } // Swiftness elixir +10% | Oakhollow +25% | Bruno lead +10%: move while up

	/** Whole repeats of the current attack (MULTISTRIKE tag, kind COUNT). */

	public int Strikes()

	{

		int n = (int)stat[StatTags.MULTISTRIKE];
		if (rageT > 0.0)
			n += 1; // Beastial Rage: +1 attack for every kit consuming multistrike (the CLAW kit adds its swing at its own commit)

		if (n < 1)

			n = 1;

		if (n > 5)

			n = 5; // same 1..5 ceiling the shot fan always used

		return n;

	}

	/**

	 * Party-side damage surface: rolls CRIT_CHANCE on the run RNG (all allies crit,

	 * enemies never do), pays CRIT_DAMAGE on a hit, drips LIFESTEAL back into the

	 * body, and returns the number to hand TakeDamage. This deliberately lives on

	 * the party side, NOT inside Combatant.TakeDamage which the horde shares.

	 */

	public double RollDamage(Godot.Node2D host, double amount)

	{

		// Giant's Might: +50% on every party hit while the buff is up (single choke

		// point: all kits, the shot pool and insect seats route through here)

		if (ultT > 0.0)

			amount *= (weaponKit == "cannon" ? 1.25 : ULT_DMG); // Hew (user 2026-11-22): Maximum Firepower! is +25% damage, not the shared +50%

		if (insT > 0.0)

			amount *= INS_DMG; // bardic: +25% on every ally hit while inspired

		if (awaT > 0.0)

			amount *= AWA_DMG; // awakening: +25% on Alvora hits while awake (user 2026-11-06: was +50%)

		if (elixBoldT > 0.0)

			amount *= 1.10; // Boldness elixir: +10% on every hit while brewed

		// Hew "Thunder Cannon" (user 2026-11-22): attack-speed bonuses convert to DAMAGE instead of
		// speeding the blast (EffCooldown pins the 2.0 cadence). ROUND 24 (user): the conversion is FULL
		// rate now (was half). The ult's +25% speed is AUTHORED in the 1.25 above and never re-counted here.
		if (weaponKit == "cannon")
		{
			double asSpd = stat[StatTags.ATTACK_SPEED] * (insT > 0.0 ? INS_SPD : 1.0) * (rageT > 0.0 ? RAGE_SPD : 1.0) * LeaderAtkSpdMul();
			if (asSpd > 1.0)
				amount *= asSpd; // ROUND 24: speed cards convert at 1.0x damage per 1.0x speed
		}

		// multistrike CHANCE (Brook's lucky-strikes card + Assassination window): on a proc THIS

		// hit deals damage TWICE (user 2026-10-31: 5%/rank on attacks, the ult gives ALL allies

		// 25%). One extra run-stream draw only while a chance is live (zero cost otherwise);

		// lifesteal below rides the doubled hit, so a proc steals proportionally.

	 double msChance = multiChance + (assT > 0.0 ? 0.25 : 0.0);

		if (msChance > 0.0 && host is Game gms && gms.Rng != null && gms.Rng.Randf() < msChance)

			amount *= 2.0; // damage twice: the commit repeats its bite on the same strike

		if (host is Game g && g.Rng != null && g.Rng.Randf() < stat[StatTags.CRIT_CHANCE] + (elixPrecT > 0.0 ? 0.10 : 0.0) + (g.WashUp() ? 0.05 : 0.0) + (assT > 0.0 ? 0.15 : 0.0)) // Precision +10% while brewed | Smite +5% while Wash stands | Assassination +15% while the window is up

			amount *= stat[StatTags.CRIT_DAMAGE] * (host is Game gsw && gsw.WashUp() ? 1.25 : 1.0) * (assT > 0.0 ? 1.25 : 1.0); // Smite +25% crit bite | Assassination weak points bite +25%

		double steal = amount * stat[StatTags.LIFESTEAL];

		if (steal > 0.0)

		{

			hp += (float)steal;

			double cap = EffMaxHp();

			if (hp > cap)

				hp = (float)cap;

		}

		return amount > 0.5 ? amount : 0.5; // same 0.5 floor the old commits kept

	}

	public override void _Process(double d)

	{

		Game pg0 = GetParent() as Game;

		if (pg0 != null && pg0.GetWorldPause())

			return; // picker / join-banner soft pause: nobody swings while a card is up

		float delta = (float)d;
		// user 2026-11-02: max-HP growth lifts CURRENT hp 1:1 (Wash's Inspiring Leader seat is the
		// grant today: +15 ceiling for ALL allies while he leads, and everyone sat stuck at the
		// old cap under it). Track the ceiling: growth pushes hp up by the EXACT amount it grew;
		// a withdrawn bonus (seat swap away) clamps hp into the new cap. Downed/eliminated pools
		// never get a free revive. First sight HEALS a whole body up to the RAISED cap: party init and
		// stranded-recruit spawn pay the BASE maxHp, so under Wash's +15 seat every ally sat at 70/85
		// from frame one (user 2026-11-02: "They should be full HP").
		{
			// scoped: this frame's effective ceiling vs the tracked one
			float mxEff = (float)EffMaxHp();
			if (_hpMaxSeen < 0.0f)
			{
				_hpMaxSeen = mxEff; // first sight of the ceiling: seed the tracker...
				if (hp > 0.0f && !downed && !eliminated && hp < mxEff)
					hp = mxEff; // ...and a body that spawned WHOLE rides AT the raised cap: run start and joins paid the BASE maxHp, not EffMaxHp, so Wash's Inspiring Leader seat left every ally one tier under glass from the first frame (user: "They should be full HP")
			}
			else if (mxEff > _hpMaxSeen)
			{
				if (hp > 0.0f && !downed && !eliminated)
					hp += mxEff - _hpMaxSeen; // the raise lifts current hp by the SAME amount (user)
				_hpMaxSeen = mxEff;
			}
			else if (mxEff < _hpMaxSeen)
			{
				_hpMaxSeen = mxEff; // bonus withdrawn: track the lower ceiling...
				if (hp > mxEff)
					hp = mxEff; // ...and clamp hp down to the new cap
			}
		}

		// looping world: fold every body but the Leader into the wrap box around the

		// camera (the Leader IS the anchor; folding it would pop the camera across a

		// seam). This is what keeps downed/eliminated bodies and the stranded recruit

		// reachable forever - walk any direction and the world loops back to them.

		// Live ring members are welded near the Leader, so the fold is a no-op for them.

		if (pg0 != null && !isLeader)

			GlobalPosition = pg0.WrapNearCamera(GlobalPosition);

		if (dsDamageBuffer > 0.0f)

			dsDamageBuffer -= delta; // ticks even while downed: the 2 s fail-buffer

		if (invuln > 0.0f)

			invuln -= delta; // post-revive immunity window, ticks always

		// hp regen (REGEN tag): points per second, never while downed or unjoined

		if (!downed && joined && (stat[StatTags.REGEN] > 0.0 || elixHealT > 0.0 || oakT > 0.0)) // Healing elixir + Oakhollow ride the same lane

		{

			double regenCap = EffMaxHp();

			if (hp < regenCap)

			{

				hp += (float)((stat[StatTags.REGEN] + (elixHealT > 0.0 ? EffMaxHp() * 0.01 : 0.0) + (oakT > 0.0 ? EffMaxHp() * 0.01 : 0.0)) * delta); // Healing elixir + Oakhollow: 1% max hp/s each

				if (hp > regenCap)

					hp = (float)regenCap;

			}

		}

		// eliminated = out until the next campfire: the body, telegraph and ds label

		// go hidden; writing visibility every frame is what un-hides a member when

		// the campfire lifts them back up

		bool hidden = eliminated;

		// user bug 2026-10-20: Mosiah popped into the world long before his beat. A

		// not-yet-joined PC stays hidden until the recruit event makes it the pending

		// one (the HELP! arrow target); camp/escort joins lift the gate because joined

		// becomes true

		PartyMember pend = pg0 != null ? pg0.GetRecruitPending() : null;

		if (!joined && !isLeader && (pend == null || pend.GetInstanceId() != GetInstanceId()))

			hidden = true;

		if (_body != null)

			_body.Visible = !hidden;

		if (_mini != null)

			_mini.Visible = !hidden; // same gate: campfire un-hides art and square alike

		if (_ds != null)

			_ds.Visible = !hidden;

		// the guardians ring belongs to a LIVE, joined cleric only: a stranded recruit stands

		// waiting without an aura, and a downed body has no spirits

		if (_auraPivot != null)

			_auraPivot.Visible = !hidden && joined && !downed && weaponKit == "aura";

		// Keeko's floating tome rides the same joined/live visibility law as the aura ring

		if (_bookFx != null)

			_bookFx.Visible = !hidden && joined && !downed && weaponKit == "beam";

		if (_bookFx != null)

		{

				_bookT += delta;

				if (_bookT > 100.0f)

					_bookT = 0.0f; // keep the bob clock bounded

				_bookFx.Position = new Vector2(0.0f, -104.0f + 5.0f * (float)System.Math.Sin((double)_bookT * 3.14159265)); // sine bob, ~2 s period, ~5 px

		}


		// ---- downed-body readout: the d20 chip + the STAND STILL channel bar ----

		bool downChip = downed && !eliminated;

		float chanTotal = reviveChannelTotal > 0.0f ? reviveChannelTotal : 3.0f;

		bool channeling = downChip && reviveProgress > 0.0f;

		if (_chipRing != null)

		{

			_chipRing.Visible = downChip;

			if (downChip)

				_chipRing.Color = stable ? new Color(0.95f, 0.75f, 0.35f, 1.0f)

										 : (dsFails > 0 ? new Color(0.88f, 0.42f, 0.42f, 1.0f)

														: new Color(0.70f, 0.70f, 0.70f, 1.0f));

		}

		if (_chipFace != null)

			_chipFace.Visible = downChip;

		if (_angPop != null)
			_angPop.Visible = angerT > 0.0 && !hidden && joined && !downed && !eliminated; // the mark reads on a standing body only

		if (_chipNum != null)

		{

			_chipNum.Visible = downChip;

			_chipNum.Text = dsLastRoll > 0 ? "" + dsLastRoll : "d20";

		}

		if (_chanBg != null)

			_chanBg.Visible = channeling;

		if (_chanFill != null)

		{

			_chanFill.Visible = channeling;

			float frac = channeling ? reviveProgress / chanTotal : 0.0f;

			if (frac > 1.0f)

				frac = 1.0f;

			_chanFill.Size = new Vector2(48.0f * frac, 6.0f);

		}

		if (channeling && _ds != null)

		{

			// what the player is DOING owns the chip, so the countdown beats a stale

			// death-save line (the ring + gold bar show the same channel visually)

			float rem = chanTotal - reviveProgress;

			int left = (int)rem; // ceil without Math.ceil (4.7 Math lacks it)

			if ((float)left < rem)

				left++;

			_ds.Text = "STAND STILL " + left + "s";

			_ds.Modulate = new Color(0.95f, 0.75f, 0.35f, 1.0f);

		}

		else if (_ds != null)

			_ds.Modulate = dsColor;

		// ---- tabletop mini motion (user 2026-10-21 "the party ARE minis"): a live,

		// joined mini shuffles side-to-side with a lean and a set-down tap, exactly

		// like fingers nudging a miniature; members run on OFFSET phases so the squad

		// reads as individually nudged, not a marching band. DOWNED or eliminated =

		// toppled mini (rim down, still). Not-yet-joined = stands upright waiting to

		// be picked up. Front-facing art makes this whole language flip-free.

		if (_rig != null)

		{

			bool liveMini = joined && !downed && !eliminated;

			if (liveMini)

			{

				// how far did this mini actually travel this frame? (post-fold coords,

				// so wrap seams read as 0 not a teleport)

				Vector2 gp = GlobalPosition;

				float moved = gp.DistanceTo(_lastMovePos);

				// PLAYER-FACING law (user 2026-11-22 hand-play: "players should flip based on
				// the movement of left/right"): mirror the mini on the SIGN of its own
				// horizontal travel off this SAME post-fold sample - a wrap seam shows up
				// as a >400 px jump so it can never whip the art around, and the ~10 px/s
				// dead zone keeps a stopped mini or a nudge-jitter from strobing the sheet
			 float dx = gp.X - _lastMovePos.X;

			 if ((float)System.Math.Abs(dx) > 10.0f * delta && (float)System.Math.Abs(dx) < 400.0f)

						_face = dx < 0.0f ? -1.0f : 1.0f; // a real step this frame: face the way we went

			 if (_mini != null)

						_mini.Scale = new Vector2(_mini.Scale.Y * _face, _mini.Scale.Y); // the mirror rides X; Y keeps the setup scale, so the flip recomputes every frame and can never stack

				_lastMovePos = gp;

				if (moved > 400.0f)

					moved = 0.0f; // wrap-fold frame, not motion

				float inst = delta > 0.001f ? moved / delta : _moveSpeed;

				_moveSpeed += (inst - _moveSpeed) * (1.0f - (float)System.Math.Exp(-8.0 * delta));

				if (_moveSpeed > 30.0f) // being pushed across the table

				{

					float ratio = _moveSpeed / 130.0f; // ~full party push speed

					ratio = ratio < 0.35f ? 0.35f : (ratio > 1.4f ? 1.4f : ratio);

					_rigT += delta * 7.2f * ratio; // user 2026-10-21: a touch faster than pass-14, scaled by push

					float ph = _rigT + memberIndex * 0.9f;

					float sway = (float)System.Math.Sin(ph) * 3.0f;

					_rig.Position = new Vector2(sway, -(float)System.Math.Abs((float)System.Math.Sin(ph * 0.5)) * 1.2f);

					_rig.Rotation = sway * 0.017f; // the lean trails the push

				}

				else

				{

					// player stopped: glide the last sway back level - a set-down, not a jolt

					_rig.Position += -_rig.Position * (1.0f - (float)System.Math.Exp(-9.0 * delta));

					_rig.Rotation += -_rig.Rotation * (1.0f - (float)System.Math.Exp(-9.0 * delta));

				}

			}

			else

			{

				float top = downed || eliminated ? _toppleDir * (float)(System.Math.PI * 0.5) : 0.0f;

				_rig.Position += -_rig.Position * (1.0f - (float)System.Math.Exp(-9.0 * delta));

				_rig.Rotation += (top - _rig.Rotation) * (1.0f - (float)System.Math.Exp(-10.0 * delta));

			}

		}

		if (!joined || downed || eliminated)

			{
			_fxT = 0.0f; // DEATH-LANE FX CLEANUP (user 2026-11-04: Brook's stab sliver stayed on the
			// canvas when he died mid double-jab): this early return skipped the _fxT decay AND the
			// cdTimer tick, so attack art left visible at the moment of death lingered FOREVER -
			// generic for every kit: stab sliver / crescent / axe slots / shield discs (live flight
			// art drops too; the bullet itself keeps flying on its own node). twinArm=false forfeits
			// a stale second dagger so a body revived at camp starts a fresh beat instead.
			for (int vi = 0; vi < CRESCENT_VOLLEYS; vi++) // ROUND 13: a body that died mid-arc retires the
					_cresDur[vi] = 0.0f; // WHOLE ring: its art is hidden by the sweep below and its bites are
													// forfeit, exactly like the retired spin and the single-record rail before
			orbitT = 0.0;
			twinArm = false;
			if (_meleeFx != null)
				_meleeFx.Visible = false;
			if (_vialFx != null)
				_vialFx.Visible = false; // generic death drop: a vial caught mid-pour never lingers
			if (_bookFx != null)
				_bookFx.Visible = false; // death-lane drop: the tome never lingers on a downed body
			if (_beamFx != null)
				foreach (Godot.Control bx in _beamFx)
					bx.Visible = false; // beams die with the body too
			if (_cannonFx != null)
				_cannonFx.Visible = false; // cannon flash dies with the body too
			if (_muzzleFx != null)
				_muzzleFx.Visible = false; // muzzle stamp dies with the body too
			if (_flashFx != null)
				_flashFx.Visible = false; // muzzle burst dies with the body too
			if (_splashFx != null)
				 foreach (Godot.Sprite2D sx in _splashFx)
					 sx.Visible = false; // thunder-puff never lingers on a downed body
			_splashT = 0.0f;
			if (_cresFx != null)
				 foreach (Godot.Sprite2D sx in _cresFx)
					 sx.Visible = false;
			if (_axeFx != null)
				 foreach (Godot.Sprite2D sx in _axeFx)
					 sx.Visible = false;
			if (_rakeFx != null)
				 foreach (Godot.Sprite2D sx in _rakeFx)
					 sx.Visible = false; // the claw stamp never lingers on a downed body
			for (int sk = 0; sk < _shldT.Length; sk++)
			{
				 Godot.Sprite2D da = ShieldArt(sk);
				 if (da != null)
					 da.Visible = false;
			}
			return; // a stranded recruit cannot swing: its weapon unlocks ON the join
		}

		// ---- Spirit Guardians ring: orbit + pulse flare ----

		// A slow constant orbit so the ring reads as HIS aura at a glance; the flare is what makes

		// a PULSE readable without a HUD. One pivot, so one Scale carries the "wider ring" rank.

		if (weaponKit == "aura" && _auraPivot != null)

		{

			_auraPivot.Scale = new Vector2((float)(stat[StatTags.AREA] * LeaderAreaMul() * (awaT > 0.0 ? AWA_RANGE : 1.0)), (float)(stat[StatTags.AREA] * LeaderAreaMul() * (awaT > 0.0 ? AWA_RANGE : 1.0))); // awakened ring: visible pivot matches the doubled hit test (hit test rides EffRange, same multiplier)

			_auraPivot.Rotation += (float)(1.1 * delta);

			if (_auraSprites != null)

			 foreach (Godot.Sprite2D s in _auraSprites)

				 s.Rotation = -_auraPivot.Rotation; // spirit faces stay upright while the ring orbits
			if (_auraDisc != null)
				_auraDisc.Rotation = -_auraPivot.Rotation; // the disc holds still: only the motes orbit (user 2026-11-02: the spinning fill read dizzy)

			if (_auraPulse > 0.0f)

			{

				_auraPulse -= delta;

				// flare decays over the pulse window, so the ring brightens then settles

				_auraPulse = _auraPulse < 0.0f ? 0.0f : _auraPulse;

				float f = _auraPulse / 0.22f;


				// art motes flare on top of the spectral base so the tick still reads

				if (_auraSprites != null)

					foreach (Godot.Sprite2D s in _auraSprites)

						s.Modulate = new Color(0.55f * (1.0f + f * 0.7f), 0.78f, 1.0f * (1.0f + f * 0.4f), 0.6f); // fx-feel9: flare rides the SAME 40% transparency (0.6), reads via brightness only
				foreach (Godot.ColorRect s in _auraParts)

					s.Modulate = new Color(1.0f + f * 0.7f, 1.0f, 1.0f + f * 0.4f);

			}

			else

			{

				foreach (Godot.ColorRect s in _auraParts)

					s.Modulate = new Color(1.0f, 1.0f, 1.0f);

				// art motes settle back to the spectral base (build tint would otherwise be
				// overwritten by the white loop above)

				if (_auraSprites != null)

					foreach (Godot.Sprite2D s in _auraSprites)

						s.Modulate = new Color(0.55f, 0.78f, 1.0f, 0.6f); // fx-feel9: settled motes ride the same 40% transparency (0.6)

			}

		}

		if (_flash > 0.0f)

		{

			_flash -= delta;

			// RED = the body actually took damage (user 2026-10-21: harm owns the red

			// lane; swings used to borrow it). Tint, not a white multiply: painted

			// minis barely budge under >1 modulate

			_body.Modulate = new Color(1.0f, 0.35f, 0.35f);

			if (_mini != null)

				_mini.Modulate = new Color(1.0f, 0.35f, 0.35f);

		}

		else if (_atkFlash > 0.0f) // ROUND 10 (user 2026-11-25: "Remove the flash from players when they attack...Athios is flashing like crazy"): branch KEPT but NEUTERED - it only ticks the clock down now, it writes NO Modulate anywhere. Setters untouched (several sit in the CLOSED claw-kit rails)

		{

			_atkFlash -= delta; // ROUND 10 (user 2026-11-25): clock ONLY ticks down now - the pulse is OFF

			// ROUND 10: the commit-flash WRITE is gone for every character (Athios's fast swings were
			// flashing like crazy). Setters stay untouched (several sit in the CLOSED claw-kit rails);
			// the clock just parks dead. Red harm flash above and the plain-white lane below ride as before.

		}

		else

		{

			_body.Modulate = new Color(1.0f, 1.0f, 1.0f);

			if (_mini != null)

				_mini.Modulate = new Color(1.0f, 1.0f, 1.0f);

		}

		//T// ROUND 24 (user rework list): the ENTIRE pending-blast resolve is COMMENTED OUT below -
		//T// the 0.1 s ring is REMOVED and folded into Explosive Finale (Game.cs: 50/75/100% kill
		//T// damage at a 30/60/90 px ring). The pending fields stay declared but nothing reads them.
		//if (_blastPending)
		//{
		//	_blastT -= delta;
//			if (_blastT <= 0.0)
//			{
//				_blastPending = false;
//				Game pgb = GetParent() as Game;
//				if (pgb != null && _blastNodes != null)
//				{
//					for (int bi = 0; bi < _blastNodes.Length; bi++)
//					{
//						Godot.Node2D c = _blastNodes[bi];
//						if (c == null)
//							continue; // trailing snapshot slots past the count
//						Combatant nc = (Combatant)c;
//						if (nc == null || nc.kind == "dead" || nc.hp <= 0.0f)
//							continue; // bodies spent before the blast landed take nothing
//						Vector2 r2 = pgb.WrapDelta(_blastPos, c.GlobalPosition);
//						if (r2.Length() - nc.hitR > (float)_blastR)
//							continue; // outside the (upgrade-widened) splash ring at the beat
//						nc.TakeDamage(_blastHalf); // the spec small splash, one beat late (user 2026-11-24)
//						pgb.MarthaVampSip(_blastHalf); // ditto on the splash ring: the half-blast is her drink too
//						if (nc.hp <= 0.0f)
//							pgb.ExplosiveFinale(c.GlobalPosition, _blastHalf);
//					}
//					_blastNodes = null; // one blast per snapshot
//					if (_splashFx != null)
//					{
//						_splashFx[0].GlobalPosition = _blastPos; // thunder-blast rides the WRAPPED world coord of the MAIN prey (claw-v5 anchor discipline)
//						float puff = (float)(2.0 * _blastR / 32.0); // the blob art is 32 px across: draw it spanning the damage ring, art and ring stay honest
//						_splashFx[0].Scale = new Vector2(puff, puff); // one scaled blob, not a star (user 2026-11-23)
//						_splashFx[0].Visible = true; // the blob now paints on THIS beat, after the beam hit (user 2026-11-24)
//						_splashT = 0.18f; // the blob's own beat: decay below hides muzzle/flash/blob off it
//					}
//				}
//			}
//		}
		// Thunder-puff decay (lap-6 FX): the splash star and muzzle stamp live ~0.18 s then drop; own clock
		// because the cannon kit never arms _fxT (world clock: soft-pause discipline, no real-time leak)
		if (_splashT > 0.0f)
		{
			_splashT -= delta;
			if (_splashT <= 0.0f)
			{
				if (_splashFx != null)
					foreach (Godot.Sprite2D sx in _splashFx)
						sx.Visible = false;
				if (_muzzleFx != null)
					_muzzleFx.Visible = false; // muzzle flash decays on the same beat
				if (_flashFx != null)
					_flashFx.Visible = false; // muzzle burst decays on the same beat too
			}
		}
		// fx art decay: commit flashes live ~0.15 s then drop; while the spin clock runs, the

		// spin block re-places the blade slots every frame, so this decay only hunts crescent,

		// shield and melee flashes off-beat (world clock: soft-pause discipline, no real-time leak)

		if (_fxT > 0.0f)

		{

			_fxT -= delta;

			if (_fxT <= 0.0f)

			{

				if (_meleeFx != null)

					_meleeFx.Visible = false;

				if (_vialFx != null)

					_vialFx.Visible = false; // commit-flash decay: the vial drops on the same beat as the melee slivers

				if (_beamFx != null)

					foreach (Godot.Control bx in _beamFx)

						bx.Visible = false; // instant beams ride the same commit-flash beat

				if (_cannonFx != null)
					_cannonFx.Visible = false; // cannon flash rides the same commit-flash beat

				for (int sk = 0; sk < _shldT.Length; sk++)
				{
					// fx-feel10: only IDLE slots drop their disc art - a live flight keeps its own
					if (_shldT[sk] == null && ShieldArt(sk) != null)
						ShieldArt(sk).Visible = false;
				}

				if (_axeFx != null && orbitT <= 0.0)

					foreach (Godot.Sprite2D sx in _axeFx)

						sx.Visible = false; // spin slots keep drawing while the spin clock runs (the spin re-arms _fxT every frame)

						if (_cresFx != null && CrescentIdle()) // ROUND 13: hide the crescent art only once the WHOLE ring is empty

							foreach (Godot.Sprite2D sx in _cresFx)

								sx.Visible = false; // fx-feel8: crescent flash done on its OWN slots; the flight-clock guard keeps a volley mid-spin from being clipped

				if (_rakeFx != null)

					 foreach (Godot.Sprite2D sx in _rakeFx)

						sx.Visible = false; // claw march hides off-beat: v5: the strikes ride the member, so the mount line below re-places them every beat

			}

		}

				
		cdTimer -= delta;

		ultCdT -= delta; // recharges on its own clock: bench ults stay ready when the seat flips

		if (ultCdT < 0.0)

			ultCdT = 0.0;

		insT -= delta; // bardic clock pauses with the world's soft pause too

		if (insT < 0.0)

			insT = 0.0;

		awaT -= delta; // awakening window ticks with the same soft-pause discipline

		if (_awaUp && awaT <= 0.0)

		{

			_awaUp = false;

			awaT = 0.0;

			GD.Print("[10thAge] (ult) Guardian Awakening settles: " + awaKills +

				" horde slain while awake - each kill healed one random ally +1 hp" +

				" (tally via Game.OnEnemyKilled)");

		}

		if (awaT < 0.0)

			awaT = 0.0;

		// Experimental Elixir clocks tick with the same soft-pause discipline as bardic/awakening

		elixHealT = System.Math.Max(0.0, elixHealT - delta);

		elixSwiftT = System.Math.Max(0.0, elixSwiftT - delta);

		elixHardT = System.Math.Max(0.0, elixHardT - delta);

		elixBoldT = System.Math.Max(0.0, elixBoldT - delta);

		elixPrecT = System.Math.Max(0.0, elixPrecT - delta);

		elixMagT = System.Math.Max(0.0, elixMagT - delta);

		oakT = System.Math.Max(0.0, oakT - delta); // Oakhollow clock ticks with the same soft-pause discipline

		// Assassination window ticks on the same soft-pause discipline (party-wide: every ally

		// carries its OWN assT, like the oak/bardic/elixir clocks)

		assT = System.Math.Max(0.0, assT - delta);

		// Bruno's "Axes Away!" spin: the clock decays with the same soft-pause discipline, and

		// the ANGLE advances every frame one FULL circle per cooldown window, so the quick-throw

		// card spins the orbit faster (attack speed is an "effect of the upgrades" the spin gains)

		orbitT = System.Math.Max(0.0, orbitT - delta);

		if (orbitT > 0.0)

		{

			if (!_spinAct)

			{

				// cast just armed: ONE shared roll for the WHOLE cast (the spin is one action

				// like every single-commit weapon), bite memos clear per circle, print memos clear

				// per cast. fx-feel8 (user 2026-11-02): the DEFAULT ATTACK STAYS ON while the ult runs - no
				// early return in the attack decision any more, and a volley already in flight is NOT voided at
				// cast: the crescents ride their OWN _cresFx slots so both arts stay on screen together

				_spinAct = true;

				Game spg = GetParent() as Game;

				_spinDmg = spg != null ? RollDamage(spg, weaponDamage) : weaponDamage;

				_spinBled = bleedR > 0;

				_spinTag = ++_spinGenNext; // ROUND 16: identity tag for this cast (bite memory is body-keyed, nothing to allocate)

				// ROUND 16: no per-cast print array - the unique-body tally reads the body's own spinGen tag

				_spinBit = 0;

				_spinRev = 0;

				_spinA0 = orbitAng;

				_spinDur = orbitT; // user 2026-11-06: the seconds this cast was armed for (the growing blade arm reads its fraction off this; orbitT alone only counts down)

				// fx-feel8 (user 2026-11-02: "allow him to continue his default attack while his ultimate
				// is up, it feels like a bad limitation"): a volley already in flight is NO LONGER voided at
				// cast - it keeps flying and biting under the spin, on its own _cresFx slots

			}

			while (orbitAng - _spinA0 >= (double)(_spinRev + 1) * System.Math.PI * 2.0)

			{

				_spinRev++;

				// ROUND 16: the per-circle bite window is no longer CLEARED into anything - bodies remember
				// the cast tag on their OWN fields (Combatant spinGen/spinMask), so a fresh circle needs no
				// clearing pass, and no clearing could ever unmask a body that had shifted list slots anyway.

			}

			orbitAng += (double)delta * System.Math.PI * 2.0 / (float)EffCooldown(); // spin cadence: one circle per EffCooldown

			// user 2026-11-01 (ult bugged: blades visible + biting nothing): THE SWEEP IS THE

			// HITBOX - the blades bite at their OWN positions every frame while the clock runs,

			// one honest bite per body per blade per CIRCLE. What is ON SCREEN is what hurts,

			// like the boomerang fix the user approved (the old commit-only sample raked nothing,

			// and the missing braces left the pair parked on the ring all run).

			// fx art: spin blades are real sprites riding the same orbit clock and radius the

			// rakes read (arm grows SPIN_R0 -> SPIN_R1 across the window, tangent rotation)

			if (_axeFx != null)

			{

				_fxT = 0.3f; // keeps the crescent-hide decay honest while the clock runs

				int bl = 2 + axeN; // rake cadence mirror: base pair + extra-axes ranks

				float spDisc = (float)(40.0 * (1.0 + 0.30 * (double)axeSize) * LeaderAreaMul()); // MASSIVE disc, size rank grows it | Bruno lead +15%

				// user 2026-11-06 (the ult felt pointless as the leader): the blade arm is no longer a
				// fixed ring hugging Bruno. It STARTS at SPIN_R0, out past the bodyguard ring (64 px +
				// the 48 px leash), and WIDENS to SPIN_R1 as the window runs out, so the spin walks
				// outward slowly. The rake disc below rides the _axeFx positions, so the hurt arc IS
				// the drawn arc at every radius (fx-feel9 law kept).
				double spinF = _spinDur > 0.0 ? 1.0 - orbitT / _spinDur : 0.0; // 0..1 across the cast

				if (spinF < 0.0) spinF = 0.0; if (spinF > 1.0) spinF = 1.0; // a stale _spinDur never inverts the arm

				float spinArm = (float)(SPIN_R0 + (SPIN_R1 - SPIN_R0) * spinF); // the arm THIS frame: art and rake disc both ride it

				Game spg2 = GetParent() as Game;

				Godot.Collections.Array<Godot.Node2D> live = spg2 != null ? spg2.GetEnemies() : null;

				for (int b2 = 0; b2 < 5; b2++)

				{

					if (b2 < bl)

					{

						// 2026-11-09 (user: "change Bruno's ultimate to spin counter-clockwise so the bladed
						// part of the axe hits enemies. This is just a visual thing"): the orbit rides the NEGATED
						// angle. Godot turns +angle clockwise on screen, and axe.png (head up, cutting edge on its
						// own -X) at Rotation = ba2 + pi/2 drags with the edge TRAILING. Negating the drawn angle
						// makes the orbit counter-clockwise AND puts the edge LEADING the direction of travel, so
						// the head is what meets the horde. orbitAng itself still counts up, so the per-circle
						// bite memos and the growing arm read the same clock; the rake disc below rides THESE
						// positions, so the hurt arc is the drawn arc, unchanged in shape or size.
						float ba2 = (float)(-(orbitAng + (double)b2 * System.Math.PI * 2.0 / (double)bl));

						_axeFx[b2].GlobalPosition = GlobalPosition + new Vector2((float)System.Math.Cos(ba2), (float)System.Math.Sin(ba2)) * spinArm; // user 2026-11-06: art rides the GROWING arm, so what is drawn is what hurts

						_axeFx[b2].Rotation = ba2 + (float)System.Math.PI * 0.5f; _axeFx[b2].Scale = new Vector2(spDisc / 40.0f, spDisc / 40.0f); // user 2026-11-02 (a): spin blade ART rides the SAME size factor the rake disc uses (spDisc / 40 px base)

						_axeFx[b2].Visible = true;

						if (live != null)

						{

							for (int ii = 0; ii < live.Count; ii++) // ROUND 16: no memo-length cap - every live body on a thick field is eligible

							{

								Godot.Node2D en = live[ii];

								Combatant ec = (Combatant)en;

								if (ec == null || ec.kind == "dead" || ec.hp <= 0.0f)

									continue; // killed-but-unswept bodies are not valid bites (chain discipline)

								// ROUND 16: bite memory keyed to the BODY (spinGen = cast tag, spinMask = per-blade bits). The
								// old slot-index bitmap aliased the moment Game's kill scans RemoveAt-compact _enemies in the
								// SAME frame a sweep runs, and its fixed 64 entries skipped every body past 64 at horde
								// density - the user's "wasn't killing anything at all" wall from ~850 s on, party-wide.
								if (ec.spinGen == _spinTag && (ec.spinMask & (1 << b2)) != 0)

									continue; // this blade already bit this body this circle: one honest bite

								if ((en.GlobalPosition - _axeFx[b2].GlobalPosition).Length() > spDisc + ec.hitR)

									continue; // disc at the BLADE position: the hitbox the user asked for

								ec.TakeDamage(_spinDmg);

								if (_spinBled)

									ec.Bleed(1.0 * stat[StatTags.ATTACK_DAMAGE], 4.0); // same card-scaled stamp as the rake

								if (ec.spinGen != _spinTag) // ROUND 16: body-keyed: first blade of THIS cast to bite wins the print tally

								{

									ec.spinGen = _spinTag; ec.spinMask = (1 << b2); _spinBit++; // fresh cast: mask starts at this blade

								}

								else ec.spinMask |= (1 << b2); // same cast, a later circle or blade: the gate above already blocked a double bite

							}

						}

					}

					else

						_axeFx[b2].Visible = false;

				}

			}

		}

		else if (_spinAct)

		{

			// the spin just expired: the tally lands here (one print per cast, house style like a

			// flight landing) and the blades hide CLEANLY - the permanent pair the user saw is gone

			_spinAct = false;

			if (_spinBit > 0)

				GD.Print("[10thAge] (spin) Axes Away!: " + displayName + " massive blades rake " + _spinBit + " bodies");

			if (_axeFx != null)

				for (int b2 = 0; b2 < 5; b2++)

					_axeFx[b2].Visible = false;

		}

		// user 2026-11-01 + follow-up: BOOMERANG crescent hitboxes - the blade leaves from his OWN

		// hands, swings widest on the prey line at mid-flight, and RETURNS like a boomerang, so
		// hands, swings widest on the prey line at mid-flight, and RETURNS like a boomerang (art).
		// HIT MODEL (2026-11-02 follow-up, full-disc): the swept arm bites EVERYTHING inside reach,
		// one honest bite per blade via the memo below. Same shared roll; print lands when it returns.
		// hurts. Same shared roll/band disc; the print lands when the blade returns to the throw.

	// ROUND 13 (user: "His attacks should always finish, even if it means there are axes constantly
	// flying everywhere"): the flight block ticks EVERY record of the ring, so overlapping volleys
	// are on the page and hurting at once and a blade never changes hands mid-arc.
	
	for (int vi = 0; vi < CRESCENT_VOLLEYS; vi++) // ROUND 13: one pass per record
	
	{

		if (_cresDur[vi] > 0.0f) // fx-feel8 (user): the volley TICKS while the spin runs - the default attack keeps biting under the ult

		{

			_cresT[vi] -= delta;

			double progF = 1.0 - (double)_cresT[vi] / CRESCENT_FLIGHT; // 0..1 along the OUT-and-BACK loop

			if (progF > 1.0)

				progF = 1.0;

			Game wpg = GetParent() as Game;

			Godot.Collections.Array<Godot.Node2D> live = wpg != null ? wpg.GetEnemies() : null;

			for (int cc = 0; cc < _cresNC[vi]; cc++)

			{

				double sgn = (cc % 2) == 0 ? 1.0 : -1.0; // arcs alternate top/bottom like the volley

				double pf = progF - cc * 0.1 / CRESCENT_FLIGHT; if (pf < 0.0) pf = 0.0; if (pf > 1.0) pf = 1.0; double angB = _cresA0[vi] + sgn * System.Math.PI * (2.0 * pf - 1.0); // user 2026-11-02 (b): blade cc runs the SAME full loop ~0.1 s later (launch offset INTO progF, NOT per-blade clocks: one shared volley roll + memo invariant kept); unlaunched blades clamp to 0 = ride at the hands

				// user 2026-11-07 (converge-on-prey law): the blade SPINS OUT OF HIS HANDS (floor at zero -

				// no minimum-range deadzone), swings to MEET AT THE TARGETED PREY'S SPOT at mid-flight

				// (_cresR rode the prey's actual distance at the commit) and boomerangs home. The bite

				// below is the disc AT this frame's art point, so what is drawn is exactly what hurts.

				float rMul = (float)(_cresLo[vi] + (_cresR[vi] - _cresLo[vi]) * System.Math.Sin(System.Math.PI * pf));

				Godot.Vector2 biteP = GlobalPosition + new Godot.Vector2((float)System.Math.Cos(angB), (float)System.Math.Sin(angB)) * rMul; // the ART position: what is on screen is what hurts

				if (_cresFx != null && cc < 5)

				{

					_cresFx[vi * CRESCENT_ART + cc].GlobalPosition = biteP;

					_cresFx[vi * CRESCENT_ART + cc].Rotation = (float)angB + (float)(sgn * 1.5708) + (float)pf * 18.84f; _cresFx[vi * CRESCENT_ART + cc].Scale = new Vector2((float)(1.0 + 0.30 * (double)axeSize) * (float)LeaderAreaMul(), (float)(1.0 + 0.30 * (double)axeSize) * (float)LeaderAreaMul()); // user 2026-11-02 (a): blade ART rides the SAME size factor the disc + band use ((1+0.25xsize)xareaMul) | (b): tumble per staggered clock

					_cresFx[vi * CRESCENT_ART + cc].Visible = true; // fx-feel8: volley blades light on their OWN _cresFx slots (art)

				}

				if (live == null)

					continue; // no world handle: visual-only frame, the volley still completes

				for (int ii = 0; ii < live.Count; ii++) // ROUND 16: no memo-length cap - every live body on a thick field is eligible

				{

					Godot.Node2D en = live[ii];

					Combatant ec = (Combatant)en;

					if (ec == null || ec.kind == "dead" || ec.hp <= 0.0f)

						continue;

					if (ec.biteGen == _cresTag[vi] && (ec.biteMask & (1 << cc)) != 0)

						continue; // this blade already bit this body: one honest bite per crescent

					// user 2026-11-07 (converge + ART HONESTY): the ARM LANE IS GONE - the user wants the hitbox
					// exactly the crescent AS DRAWN ("it should be the axes he actually throws"), no raking of
					// prey no blade touched. Only the blade disc at this frame's art point bites (+14 px body
					// allowance); convergence lives in _cresR (the prey's real distance) + _cresLo = 0 above.
					Godot.Vector2 bv = wpg.WrapDelta(biteP, en.GlobalPosition); // blade -> body, wrap-short
					if (bv.Length() > _cresBand[vi] + ec.hitR)
						continue; // outside the drawn blade disc this frame (what is painted is what hurts)

					ec.TakeDamage(_cresDmg[vi]);

					if (_cresBled[vi])

						ec.Bleed(1.0 * stat[StatTags.ATTACK_DAMAGE], 4.0); // same card-scaled stamp as the rake

					if (ec.biteGen != _cresTag[vi]) { ec.biteGen = _cresTag[vi]; ec.biteMask = (1 << cc); } else ec.biteMask |= (1 << cc); // ROUND 16: body-keyed bite memory

					_cresBit[vi]++;

				}

			}

			if (_cresT[vi] <= 0.0f)

			{

				// the catch bite past the thrower's own hands: the old release sample, once per blade

				if (live != null)

				{

					for (int cc = 0; cc < _cresNC[vi]; cc++)

						for (int ii = 0; ii < live.Count; ii++) // ROUND 16: no memo-length cap - every live body on a thick field is eligible

						{

							Godot.Node2D en = live[ii];

							Combatant ec = (Combatant)en;

							if (ec == null || ec.kind == "dead" || ec.hp <= 0.0f)

								continue;

							if (ec.biteGen == _cresTag[vi] && (ec.biteMask & (1 << cc)) != 0)

								continue;

							// user 2026-11-07: floor is BACK AT THE HANDS (_cresLo = 0) - the CATCH lands on the
							// thrower's own spot again (the boomerang comes HOME) and bites prey that walked
							// up to melee. Same disc law as the flight test above: the drawn blade is what hurts.
							double catchAng = _cresA0[vi] + ((cc % 2) == 0 ? 1.0 : -1.0) * System.Math.PI;
							Godot.Vector2 catchP = GlobalPosition + new Godot.Vector2((float)System.Math.Cos(catchAng), (float)System.Math.Sin(catchAng)) * _cresLo[vi];

							if (wpg.WrapDelta(catchP, en.GlobalPosition).Length() > _cresBand[vi] + ec.hitR)

								continue;

							ec.TakeDamage(_cresDmg[vi]);

							if (_cresBled[vi])

								ec.Bleed(1.0 * stat[StatTags.ATTACK_DAMAGE], 4.0);

							if (ec.biteGen != _cresTag[vi]) { ec.biteGen = _cresTag[vi]; ec.biteMask = (1 << cc); } else ec.biteMask |= (1 << cc); // ROUND 16: body-keyed bite memory

							_cresBit[vi]++;

						}

				}

				if (_cresBit[vi] > 0)

					GD.Print("[10thAge] (axe) " + displayName + " crescents rake " + _cresBit[vi] + " bodies");

				_cresDur[vi] = 0.0f; // volley done
				// ROUND 17 (user hand-play: Bruno's crescent axes stayed stuck on screen after the
				// volley, frozen mid-air): the hide sweep at the commit-flash decay above sits INSIDE
				// the _fxT decay block, so once that clock has already run out a finishing record never
				// gets hidden again and its slots stayed painted at the last art point. The volley
				// completed here (boomerang home + catch bite already paid), so hiding THIS record's
				// slots is visually honest - every other live record keeps its own slots.
				if (_cresFx != null)
					for (int hc = 0; hc < CRESCENT_ART; hc++)
						_cresFx[vi * CRESCENT_ART + hc].Visible = false; // ROUND 17: per-record hide: the ring stays honest

			}

		}
	}

		// 2026-11-02 fx-feel6 (user: "the shields go through enemies and seem to bounce at their set
		// distance instead of hitting the enemy and bouncing. It also applies the damage immediately
		// instead of on hit (like it should do similar to Bruno's)"): the BAKED-chain + instant-commit
		// hurl is GONE. LIVE homing with ON-ARRIVAL damage: the disc chases the CURRENT victim's LIVE
		// position at SHIELD_HURL_SPEED px/s and bites the moment it REACHES it (Bruno-style: the
		// damage lands where the disc actually is), then picks the nearest FRESH live body within
		// SHIELD_HOP of that hit and chases IT; no next body (or spent budget / dead victim) = the
		// shield disappears exactly where it landed. Chain-lightning memo kept: no body is ever struck
		// twice in one throw, and a disc flying PAST anything still bites nothing - only bitten bodies
		// take damage.
		// fx-feel10: the flight walk runs OVER EVERY live slot, so several discs chase in the same
		// frame and a fast beat can never truncate one. Each slot keeps its own memo, budget, roll
		// and disc art; the behaviour below is unchanged, per slot.
		for (int sk = 0; sk < _shldT.Length; sk++)
		{
			if (_shldT[sk] == null)
				continue; // idle slot: nothing in the air to walk

			Combatant tc = (Combatant)_shldT[sk];
			if (tc == null || tc.kind == "dead" || tc.hp <= 0.0f)
			{
				// fx-feel8 (user 2026-11-02: "the shield vanishes early... the actual object never
				// reaches anything. I'm suspecting it's just a timeout"): no timeout exists in the
				// live-homing lane - the DROPOUT was mid-chase victim death ending the throw in
				// mid-air, and the pre-fix probe proved it: one Wash-led run logged far more
				// "(shield-diag) lost prey en route" losses than completed tallies. Now the disc
				// CHASES THE NEAREST FRESH body from its CURRENT spot (wrap-short, inside the same
				// flat BASE hop window the bounce picker uses (measured from the DISC), memo discipline kept) WITHOUT
				// spending a bounce - nothing was bitten, so nothing is spent. Only when no fresh
				// body answers does the chain end where the disc stands (user's own rule).
				Game pgt = GetParent() as Game;
				Godot.Node2D nxT = null;
				if (pgt != null)
				{
					Godot.Collections.Array<Godot.Node2D> foesT = pgt.GetEnemies();
						float hopRT = (float)SHIELD_HOP; // fx-feel9 (user: "not even try to bounce if they are too far away"): flat BASE hop, rank never stretches a leg (the long leg was what vanished mid-air); the retarget measures from the DISC (_shldP[sk]), NEVER Wash
					float nxTb = 1e9f;
					for (int i = 0; i < foesT.Count; i++)
					{
						Godot.Node2D en = foesT[i];
						Combatant ec = (Combatant)en;
						if (ec == null || ec.kind == "dead" || ec.hp <= 0.0f)
							continue; // killed-but-unswept bodies are not chases
						bool done = false;
						for (int h = 0; h < _shldHitNA[sk]; h++)
						{
							if (_shldHitM[sk][h] == en)
								done = true;
						}
						if (done)
							continue; // one honest bite per body per throw
						float dd = pgt.WrapDelta(_shldP[sk], en.GlobalPosition).Length();
						if (dd >= nxTb || dd > hopRT)
							continue; // a mid-air retarget measures from the DISC itself (dd anchors on _shldP[sk], never Wash)
						nxTb = dd;
						nxT = en;
					}
				}
				if (nxT != null)
				{
					if (_shldHitNA[sk] >= _shldHitM[sk].Length) // memo grows on demand: retargets never spend the bounce budget
					{
						Godot.Node2D[] bigger = new Godot.Node2D[_shldHitM[sk].Length + 4];
						for (int h = 0; h < _shldHitM[sk].Length; h++)
							bigger[h] = _shldHitM[sk][h];
						_shldHitM[sk] = bigger;
					}
					_shldHitM[sk][_shldHitNA[sk]++] = nxT;
					_shldT[sk] = nxT; // the disc keeps flying: the nearest fresh body takes the leg
				}
				else
				{
					if (_shldBitesA[sk] == 0)
						GD.Print("[10thAge] (shield) " + displayName + " lost prey mid-flight, nothing fresh in reach");
					_shldT[sk] = null; // nothing fresh to chase: the disc drops where it stands
				}
			}
			else
			{
				Game pgs = GetParent() as Game; // toroidal-safe wrap lanes, same as every aim lane
				if (pgs == null)
					_shldT[sk] = null; // no world handle: end the throw instead of hanging it
				else
				{
					_shldFlownA[sk] += (float)SHIELD_HURL_SPEED * delta; // px the disc may fly this frame
					Vector2 tgt = _shldT[sk].GlobalPosition; // LIVE position: the prey moves, the disc chases
					Vector2 dv = pgs.WrapDelta(_shldP[sk], tgt); // disc -> victim, wrap-short way
					float step = (float)SHIELD_HURL_SPEED * delta; // constant hurl speed (px/s)
					if (dv.Length() <= step)
					{
						_shldP[sk] = tgt; // land ON the body: the disc strikes it, never flies past it
						_shldBitesA[sk]++;
						((Combatant)_shldT[sk]).TakeDamage(_shldBitesA[sk] == 1 ? _shldRollA[sk] : _shldRollA[sk] * 0.75); // ONE roll for the whole throw: first bite full, every bounce a flat 75% (user 2026-11-01)
						// pick the next hop AT THIS INSTANT from live positions: nearest fresh body within SHIELD_HOP
						// of the hit that this throw has not spoken for yet (chain-lightning memo discipline)
						Godot.Node2D nxN = null;
						if (_shldLeftA[sk] > 0)
						{
							Godot.Collections.Array<Godot.Node2D> foes = pgs.GetEnemies();
							// user 2026-11-02 fx-feel9 follow-up: the chain is VICTIM-ANCHORED ALWAYS - every hop searches
							// within the FLAT BASE SHIELD_HOP of the body this throw has JUST BIT (dd2 below anchors on tgt,
							// the LIVE victim - never Wash). The old +96 px/rank reach growth is REMOVED: its long legs were
							// exactly the vanished-mid-air symptom (a leg onto prey that died en route); the rebound upgrade now
							// buys bounce COUNT only (assistant pick: base stays 160 px).
									float hopR = (float)SHIELD_HOP; // fx-feel9 (user): too-far prey is NEVER picked - flat BASE 160 px hop; the rebound upgrade buys COUNT only (assistant pick: base stays 160 px); hops measure from the just-bitten victim (dd2/tgt), NEVER Wash
							float nxDb = 1e9f;
							for (int i = 0; i < foes.Count; i++)
							{
								Godot.Node2D en = foes[i];
								Combatant ec = (Combatant)en;
								if (ec == null || ec.kind == "dead" || ec.hp <= 0.0f)
									continue; // killed-but-unswept bodies are never hops
								bool done = false;
								for (int h = 0; h < _shldHitNA[sk]; h++)
									if (_shldHitM[sk][h] == en)
									{ done = true; break; }
								if (done)
									continue; // one honest bite per body per throw
								float dd2 = pgs.WrapDelta(tgt, en.GlobalPosition).Length();
								if (dd2 >= nxDb || dd2 > hopR)
									continue; // a bounce hops ONLY within the flat BASE window of the body IT just bit (dd2 anchors on the LIVE victim, never Wash: too-far prey is NEVER tried)
								nxDb = dd2;
								nxN = en;
							}
						}
						if (nxN != null)
						{
								if (_shldHitNA[sk] >= _shldHitM[sk].Length) // fx-feel8: retargets push the memo PAST the per-throw
								{					// capacity (they never spend the bounce budget), so EVERY write now grows it
									Godot.Node2D[] bigger2 = new Godot.Node2D[_shldHitM[sk].Length + 4];
									for (int h = 0; h < _shldHitM[sk].Length; h++)
										bigger2[h] = _shldHitM[sk][h];
									_shldHitM[sk] = bigger2;
								}
							_shldHitM[sk][_shldHitNA[sk]++] = nxN; // the hop is spoken for the moment it is picked
							_shldT[sk] = nxN; // the disc takes the next leg off the body IT just bit (user: hit, then bounce to the next)
							_shldLeftA[sk]--;
						}
						else
						{
							// no fresh body to bounce to: the shield disappears where it landed (user)
							_shldT[sk] = null;
						}
					}
					else
						_shldP[sk] = pgs.WrapNearCamera(_shldP[sk] + dv.Normalized() * step); // home on the LIVE body between frames
					if (_shldBitesA[sk] > 0)
						_shldSpinA[sk] += (dv.Length() < step ? dv.Length() : step) * (float)SHIELD_BOUNCE_SPIN; // drumroll ONLY on bounce legs: px ACTUALLY moved this frame (the arrival frame is partial), assistant knob 0.10 rad/px on top of the 0.045 drift
					if (ShieldArt(sk) != null)
					{
						ShieldArt(sk).GlobalPosition = _shldP[sk];
						ShieldArt(sk).Rotation = (float)System.Math.Atan2((double)dv.Y, (double)dv.X) + _shldFlownA[sk] * 0.045f + _shldSpinA[sk]; // tumbles by distance flown, not by time: base drift PER px plus the bounce-leg drumroll term, accumulated so direction changes never snap the disc
						ShieldArt(sk).Visible = true;
					}
				}
			}
			if (_shldT[sk] == null)
			{
				// the chain ended THIS frame (no next body / dead victim / no world): the disc drops at its
				// landing spot (user: "if there isn't a next enemy to bounce to, it disappears")
				if (ShieldArt(sk) != null)
					ShieldArt(sk).Visible = false;
				if (_shldBitesA[sk] > 1)
					GD.Print("[10thAge] (shield) " + displayName + " shield bounds " + (_shldBitesA[sk] - 1) + " more bodies");
			}

		}
		ultT -= delta;
		rageT -= delta; // Beastial Rage window (party-wide clock, mirrors insT discipline)
		angerT -= delta; // rage-vial anger clock decays beside the Beastial Rage window (visual-only)
		if (convT > 0.0)

				convT -= delta; // Bring Out Yer Dead! window: sits beside the ultT decay (mirrors the Bruno/Alvora clocks)

		if (_grown && ultT <= 0.0)

		{

			ultT = 0.0;

			_grown = false;

			Scale = new Vector2(1.0f, 1.0f); // grown visual shrinks back when the buff expires

		}

		if (dsHold > 0.0f)

		{

			dsHold -= delta;

			if (dsHold <= 0.0f && !downed && !eliminated)

				_ds.Text = "";

		}

		if (invuln > 0.0f)

		{

			_body.Modulate = new Color(0.8f, 1.0f, 0.85f); // pale green = post-revive shield

			if (_mini != null)

				_mini.Modulate = new Color(0.8f, 1.0f, 0.85f);

			if (_ds != null)

			{

				// locked rule made visible: the player can see WHY a hit just bounced

				// ROUND 49 (user 2026-12-12): the "immune Xs" countdown label stayed stuck on bodies once the dash spent - the user asked for the TEXT GONE; the pale-green tint above stays the only immunity read
				_ds.Text = ""; // ROUND 49 (user 2026-12-12): immune countdown text removed entirely

				_ds.Modulate = new Color(0.60f, 0.84f, 0.60f, 1.0f); // sage = immunity

			}

		}

		if (cdTimer > 0.0f)

			return;

		Vector2 p = GlobalPosition;

		Game pg = GetParent() as Game;

		if (pg == null)

			return;

		Godot.Collections.Array<Godot.Node2D> enemies = pg.GetEnemies();

		// the live arc: ranks open the maul FAN, the rapier keeps its narrow lane

		float arcEff = (float)System.Math.Min((double)arcHalf, System.Math.PI);

		// longbow kit: fires the Game's PARTY-SIDE shot pool (boss bullets live in the other

		// pool, which only ever bites the party). Kit dispatch keys on weaponKit, NOT on

		// arcHalf - arcHalf stays purely a melee property.

		bool shotKit = weaponKit == "shot"; // longbow kit: fires the Game's party-side shot pool

		// Keeko "Nexus" kit (2026-11-14, FIRST beam character): an instant hitscan line at the pick,
		// punching through everything between the book and the prey. Kit keys on weaponKit like every
		// other lane - arcHalf stays purely melee, so the beam keeps the class-default arc for now.
		bool beamKit = weaponKit == "beam";
		// Hapi kit key: the pillar column lane; PickPrey stays lane-only for it (columns never inherit

		// the leader 360-degree pick), and it gates the cleaver fall-through like every other kit.

		bool pillarKit = weaponKit == "pillar";
		// Athios claw kit: the 360-degree swipe ring. Keys on weaponKit like every other lane; it must
		// gate the cleaver fall-through too, or the class-default arcHalf would drive the maul instead.
		bool clawKit = weaponKit == "claw";

		bool cleaver = !shotKit && !beamKit && !pillarKit && !clawKit && arcHalf > 0.5f; // maul kit: arc cleave, full damage per body (user 2026-10-23)

		// Spirit Guardians kit: a ring that pulses around the caster. Damage is NOT split by

		// count (user rule 2026-10-22) - every body inside takes the FULL hit, the exact

		// opposite of the maul's cleave split, and what makes the cleric an anti-swarm verb.

		// Bosses live in the SAME array (RegisterEnemy takes them; they only skip the horde cap),

		// so the ring can trade with a live boss, which is what lets the beat loop advance past

		// one. An empty ring burns nothing: the cooldown stays open, so a cleric standing over

		// empty clearing never stalls its own beat. The radius rides reach and the pulse rides

		// the weapon cooldown, so "wider ring" / "quicker pulse" reuse the AREA and ATTACK_SPEED tags.

		// M2's FOURTH verb is Yu's occult ritual: neither a bolt nor a ring but a small creature

		// that runs at the closest prey and detonates for a blast NO body shares (user rule 2026-10-22:

		// "the damage isn't reduced by number of enemies in the radius"). It lives in the Game's

		// party-side summon pool and its fuse is its whole lifetime, so the ranks reuse the same

		// plumbing every other member uses - cooldown = summon rate, damage = blast damage,

		// reach = the ritual (it widens the sight AND the blast), the MULTISTRIKE tag = multiattack rank.

		bool auraKit = weaponKit == "aura"; // Spirit Guardians kit: ring pulsing around the caster

		float reach = (float)EffRange();

		// the fourth verb is keyed on the kit name like every other weapon

		bool sumKit = weaponKit == "summon"; // Occultist ritual: fuse-driven familiars run at prey

		bool shieldKit = weaponKit == "shield"; // Wash's shield: short throw, then body-to-body bounces

		// Bruno's throwing axes (user 2026-10-31): the FIFTH verb, a boomerang crescent

		// (half-arc out + back over the same path, rakes everything in the blade band)

		// plus a spin lane ("Axes Away!") that orbits massive blades while the clock runs

		bool axeKit = weaponKit == "axe";

		// Brook's twin daggers (user 2026-10-31): the SIXTH verb, a same-line double jab

		bool daggerKit = weaponKit == "dagger";

		// Hew "Thunder Cannon" kit key (user 2026-11-22): a hitscan blast lane, pierces the rank
		bool cannonKit = weaponKit == "cannon";

		if (auraKit)

		{

			// the ring is a full-body sweep, so the lane/fan target search below is skipped

			int struck = 0;

			for (int i = 0; i < enemies.Count; i++)

			{

				Godot.Node2D n = enemies[i];

				Combatant nc = (Combatant)n;

				if (nc == null || nc.kind == "dead")

					continue;

				if ((n.GlobalPosition - p).Length() - nc.hitR > reach)

					continue;

				nc.TakeDamage(RollDamage(pg, weaponDamage) * Strikes()); // FULL hit, not dmg / struck

				pg.TryChainLightning(n); // Baldrun seat: each caught body may loose a chain

				// guiding light: the pulse also MARKS what it caught (rank 0 = no mark),

				// so the whole party bites marked bodies harder until the window decays

				if (guidingLight > 0.0)

					nc.Vulnerable(guidingLight, 4.0);

				if (ringSlow > 0.0 && !(nc is Boss))

					nc.Slowed(ringSlow, 2.5); // weighty ring: same drag lane as draging maul (10/20/30%, 2.5 s, bosses immune)

				struck++;

			}

			if (struck <= 0)

				return; // nothing in the ring: the next pulse stays ready

			cdTimer = (float)EffCooldown();

			_atkFlash = 0.08f; // same commit pulse the longbow uses, never the red harm lane

			_auraPulse = 0.22f; // the ring flares so the tick reads without a HUD

			return;

		}

		// ---------- Yu's occult ritual: run the familiar pool, never a node per familiar ----------

		// The ritual is neither a bolt nor a ring, so it does its OWN prey scan: it sends a

		// creature after something well outside arm's reach, which the shared lane/fan search

		// below (gated by reach) is not for. Prey is the NEAREST living body, whatever way Yu

		// faces - like the bow and the maul, only a lane weapon respects walk facing.

		if (sumKit)

		{

			// the pause card's mode toggle rides the shared picker, same reach gate as before

			Godot.Node2D prey = PickPrey(pg, enemies, p, reach, true, false, false, 0.0f, 0.0f);

			// preyD answers the chosen body's distance; the empty-clearing guard below stands

			float preyD = PickPreyD;

			if (prey == null || preyD > reach)

				return; // nothing in sight: the ritual stays ready, an empty clearing never stalls a beat

			cdTimer = (float)EffCooldown();

			_atkFlash = 0.08f; // same commit pulse the longbow uses, never the red harm lane

			// multiattack rank: one more familiar per rank, spread in a shallow fan so a

			// triple summon never spawns three bodies in one spot. They are spawned NEAR Yu

			// (user dictation 2026-10-22), not on the prey it chased.

			int familiars = Strikes(); // MULTISTRIKE tag repeats the whole summon volley

			// ONE reach rank widens BOTH the ritual's sight AND its blast, so "wider burst"

			// rides the AREA tag like every other reach track. Blast damage is NOT split by whatever

			// stands in it (user rule 2026-10-22) - that no-split lives in the pool, see DetonateSummon.

			float blast = (float)(minionRadius * stat[StatTags.AREA]);

			// chase on the SHORT torus path: an absolute delta would take the 2400 px way round a seam

			Vector2 aim = pg.WrapDelta(p, prey.GlobalPosition);

			aim = aim.Length() > 0.01f ? aim.Normalized() : new Vector2(1.0f, 0.0f);

			for (int s = 0; s < familiars; s++)

			{

				float off = (s - (familiars - 1) * 0.5f) * 0.42f; // rad of spread per extra familiar

				float ca = (float)System.Math.Cos(off); // rotate the aim: Godot C# Vector2 has no .rotated()

				float sa = (float)System.Math.Sin(off);

				Vector2 dir = new Vector2(aim.X * ca - aim.Y * sa, aim.X * sa + aim.Y * ca);

				pg.SpawnSummon(p + dir * 26.0f, (float)RollDamage(pg, weaponDamage), minionFuse, blast, minionSpeed, luckR);

			}

			// the ritual IS the familiar: once the volley is loosed the beat must NOT

			// fall through into the shared lane/fan search below (user bugfix 2026-10-28:

			// the fall-through handed Yu a free rapier thrust at anything inside reach every

			// beat, reading as a damage aura around him; his minions ARE his damage)

			return;

		}

		// ---------- Wash's shield throw (user 2026-10-31): a SHORT hurl that bounces ----------

		// the shield hits the nearest prey inside its short reach, then bounces to ONE MORE fresh

		// body per bounce (base 1 + extra rebounds ranks): nearest living body NOT yet struck this

		// throw within SHIELD_HOP of the last hit, structural like the Baldrun chain hop but ungated

		// (it IS the weapon). ONE roll shared across every body - the shield is one object, one bite.

		// fx-feel10 (user 2026-11-03: "the shield despawns and he attacks again before it can
		// hit an enemy... The shield should be its own instance, doesn't matter if multiple
		// ones are bouncing around"): each hurl looses its OWN disc. The old lane kept ONE flight
		// and the next commit OVERWROTE it - and the user's attack-speed instinct was right: the
		// speed cards push cooldown BELOW the flight time, so the very next hurl despawned a
		// live disc in mid-air before it could land a bite. Every commit claims a FREE slot
		// (its own flight state + its own pooled disc sprite): several discs may share the air,
		// and no fast beat can truncate a live throw. Slot arrays grow +4 at a guard, the same
		// memo-growth discipline that settled the bounce-rank crash.
		if (shieldKit)
		{
			// the pause card's mode toggle rides the shared picker, same reach gate as before
			Godot.Node2D prey = PickPrey(pg, enemies, p, reach, false, false, false, 0.0f, 0.0f);
			float preyD = PickPreyD;
			if (prey == null || preyD > reach)
				return; // nothing in the throw: the beat stays ready, an empty clearing never stalls it
			int slot = -1;
			for (int q = 0; q < _shldT.Length; q++)
			{
				if (_shldT[q] == null)
				{
					slot = q;
					break;
				}
			}
			if (slot < 0)
			{
				GrowShieldSlots(); // every slot busy: grow all arrays +4, then claim a fresh one
				slot = _shldT.Length - 4;
			}
			int live = 0;
			for (int q = 0; q < _shldT.Length; q++)
			{
				if (_shldT[q] != null)
					live++;
			}
			if (live > _shldStackPrinted && live >= 1)
			{
				_shldStackPrinted = live; // fx-feel10 audit: a NEW stack height prints ONCE
				GD.Print("[10thAge] (shield) " + displayName + " now flies " + (live + 1) + " discs at once");
			}
			_shldThrows++; // fx-feel10 audit: committed throws this run (bites vs completions)
			// 2026-11-02 fx-feel6 (user: the throw "goes through enemies... bounces at their set distance...
			// applies the damage immediately instead of on hit (like it should do similar to Bruno's)"):
			// the commit now ONLY speaks for the prey and looses the disc - the _Process chase lands
			// every bite ON ARRIVAL and picks each hop at the hit itself. No baked polyline, no instant
			// damage at commit.
			_shldP[slot] = p; // flight state lives even without art: a greybox Wash still bites on arrival
			_shldT[slot] = prey; // the disc HOMES on live positions: no bake, no instant commit
			_shldRollA[slot] = RollDamage(pg, weaponDamage); // ONE crit/lifesteal roll for the whole throw (one object, one bite)
			_shldLeftA[slot] = shieldBounce; // bounce budget: extra bites after the first body (ranks grow it)
			_shldBitesA[slot] = 0; // nothing bitten yet: the FIRST bite lands when the disc arrives
			_shldFlownA[slot] = 0.0f; // distance clock for that disc's tumble
			_shldSpinA[slot] = 0.0f; // fresh disc: drumroll starts clean
			// memo must fit THIS throw's budget: the old lazy allocation froze capacity at the FIRST
			// throw's rank, so every later "more rebounds" rank bought wrote past the end (the bench
			// caught the IndexOutOfRange swarm in the Wash-led smoke, and it is why upgraded shields
			// die mid-bounce in real play - user 2026-11-02: "doesn't bounce more even with upgrades")
			_shldHitM[slot] = new Godot.Node2D[1 + shieldBounce]; // reallocated every throw: ranks bought mid-run resize it live
			_shldHitNA[slot] = 1;
			_shldHitM[slot][0] = prey; // the prey is spoken for: it can never be a later hop this throw
			if (ShieldArt(slot) != null)
			{
				ShieldArt(slot).GlobalPosition = p; // starts in his hand: the throw visibly LEAVES the model
				ShieldArt(slot).Rotation = (float)System.Math.Atan2((double)(prey.GlobalPosition - p).Y, (double)(prey.GlobalPosition - p).X); // faces the prey on release: the drumroll starts from the heading, never last throw's stale angle
				ShieldArt(slot).Visible = true;
			}
			cdTimer = (float)EffCooldown();
			_atkFlash = 0.08f; // same commit pulse every kit uses, never the red harm lane
			return; // the throw owns its whole beat: damage lands when the disc lands on a body
		}

		// ---------- Bruno's "Axes Away!" spin (user 2026-10-31): orbiting massive blades ----------

		// (ult fix user 2026-11-01: the instant rake is GONE - the old sample only bit bodies

		// at the commit instant inside the arm's-length ring, and the hugging horde stands INSIDE

		// that ring, so the whirl raked practically nothing (zero (spin) prints across two casts

		// in the gate smokes). Damage now lives in the _Process tick above: the blades bite at

		// their OWN positions every frame while the clock runs (one shared roll per cast, one

		// honest bite per body per blade per circle, unique-body tally printed when the clock

		// expires). fx-feel8 (user 2026-11-02: "allow him to continue his default attack while his
		// ultimate is up, it feels like a bad limitation"): the spin NO LONGER owns the beat - the old
		// early return here froze the default attack for the whole cast and the cast voided any volley
		// in flight, which made the ult read as a dead stop; now the crescent commit cycles AND bites
		// on its own cd while the spin ticks, each lane on its own art slots (spin _axeFx, volley _cresFx).

		// ---------- Brook's twin daggers (user 2026-10-31): same-line double jab ----------

		// TWO daggers, 12 damage EACH (user 2026-11-02 bump from 7 to compensate for no piercing), thrust at the nearest prey ALONG ONE LINE one right after

		// the other (user: "attacks twice in the same direction, one after another with a very

		// small delay between them"): the beat lands the FIRST jab and parks cdTimer at TWIN_STAGGER

		// (0.1 s, user 2026-11-02 number) so the SECOND jab

		// lands on the next arrival down the stored aim - the stagger is what reads them as two

		// distinct jabs, and the cadence rides the attack-speed card exactly like every other

		// cooldown. Each jab stabs EVERY body inside a narrow corridor to the prey point (band

		// half-width is an assistant pick, it rides the AREA tag like other attack sizes); hits

		// stamp POISON, its OWN status pair mirroring burn/bleed (user kit: 1 dmg/s for 5 s,

		// dps scales with the damage card at the call site like the burn/bleed stamps; the fire

		// DoT lanes stay Stack-only). ONE crit/steal/multistrike roll SHARED by BOTH daggers

		// like the axe volley shares one roll across its crescents. Instant like the other melee

		// verbs: the thrust corridor is deterministic geometry, no shot-pool column to mirror.

		if (daggerKit)

		{

			// second dagger: DYNAMIC re-aim (it re-picks the nearest live prey at its own instant,
			// see the block below), then the beat is DONE (real cooldown)

			if (twinArm)

			{

				twinArm = false;

				_atkFlash = 0.08f; // the second jab flashes short like a draw, never the harm lane
				// user 2026-11-02 follow-up: the SECOND stab is DYNAMIC - it re-picks the nearest prey
				// AT THIS INSTANT and aims fresh at IT (the stored line almost always missed: bodies
				// move during the stagger). Only the ROLL stays shared across both daggers; with no
				// live prey left it falls back to the stored line so the beat still lands.
				Vector2 aim2 = twinAim; // stored line as the fallback
				// the second stab re-picks with the SAME mode so both daggers agree
				Godot.Node2D prey2 = PickPrey(pg, enemies, p, reach, true, true, false, 0.0f, 0.0f);
				double preyD2 = PickPreyD;
				if (prey2 != null)
				{
					Vector2 v2 = pg.WrapDelta(p, prey2.GlobalPosition);
					if (v2.Length() >= 0.01f)
						aim2 = v2 / v2.Length(); // aim where the prey IS now
				}

				float band2 = (float)(14.0 * stat[StatTags.AREA] * LeaderAreaMul()); // corridor half-width, rides attack size

				// MELEE MISSILE SMASH: the second dagger shatters what its FRESH line sweeps.
				int smashN2 = pg.SmashBulletsCorridor(p, aim2, reach, band2);

				if (smashN2 > 0)

					GD.Print("[10thAge] (smash) " + displayName + " second dagger shatters " + smashN2 + " missiles"); // bench audit

				int hitN2 = 0;

				for (int i = 0; i < enemies.Count; i++)

				{

					Godot.Node2D n = enemies[i];

					Combatant nc = (Combatant)n;

					if (nc == null || nc.kind == "dead" || nc.hp <= 0.0f)

						continue;

					Vector2 v = pg.WrapDelta(p, n.GlobalPosition);

					double along = v.Dot(aim2);

					if (along < -(double)nc.hitR || along > (double)reach + nc.hitR)

						continue; // outside the thrust corridor (segment p -> p + aim * reach)

					if ((v - aim2 * (float)along).Length() > band2 + nc.hitR)

						continue; // clear of the blade lane

					nc.TakeDamage(twinDmg);

					nc.Poison(poisonDps * stat[StatTags.ATTACK_DAMAGE], poisonDur); // venom stamp: dps rides the damage card

					hitN2++;

				}

				if (_twinLen > 0.0f)

				PoseStabFx(p, aim2, _twinLen); // the second dagger rides the FRESH aim (user 2026-11-02: dynamic)

				GD.Print("[10thAge] (dagger) " + displayName + " second dagger stabs " + hitN2 + " bodies");

				cdTimer = (float)EffCooldown(); // the beat completes: full cooldown from here

				return;

			}

			// first dagger: pick the prey, share ONE roll across both jabs

			// the pause card's mode toggle rides the shared picker; hpGate keeps the

			// "dying body" rejection this kit already had

			Godot.Node2D prey = PickPrey(pg, enemies, p, reach, true, true, false, 0.0f, 0.0f);

			// preyD answers the chosen body's distance (double: the guard below casts reach)

			double preyD = PickPreyD;

			// ROUND 52 (user 2026-12-12): daggers get the melee missile SWAT too - an empty beat no
			// longer just drops the seat: with NO prey at all the jab turns toward the nearest shatterable
			// missile and the corridor SMASH (same corridor law as the body bite) shatters it. Enemies
			// still always win: this only runs when the pick found nobody.
			if (prey == null && MeleeRole())
			{
				Godot.Node2D dm = pg.NearestSmashBullet(p, reach);
				if (dm != null)
				{
					Vector2 mv = pg.WrapDelta(p, dm.GlobalPosition);
					twinAim = (mv.Length() < 0.01f) ? new Vector2(1.0f, 0.0f) : mv / mv.Length();
					twinDmg = RollDamage(pg, weaponDamage); // ONE honest roll for the swat jab
					twinArm = true; // the stagger twin still arms: it answers whatever comes next beat
					cdTimer = (float)TWIN_STAGGER;
					float bandS = (float)(14.0 * stat[StatTags.AREA] * LeaderAreaMul());
					int smashS = pg.SmashBulletsCorridor(p, twinAim, reach, bandS);
					if (smashS > 0)
						GD.Print("[10thAge] (smash) " + displayName + " first dagger swat shatters " + smashS + " missiles"); // bench audit
					if (_twinLen > 0.0f)
						PoseStabFx(p, twinAim, _twinLen); // the stab art plays for the swat too
					return; // the beat is spent on the swat: burn it honestly, like a real first jab
				}
			}
			if (prey == null || preyD > (double)reach)

				return; // an empty clearing never burns the beat

			Vector2 aimv = pg.WrapDelta(p, prey.GlobalPosition);

			if (aimv.Length() < 0.01f)

				twinAim = new Vector2(1.0f, 0.0f); // prey standing on the blade: stab the facing line

			else

				twinAim = aimv / aimv.Length();

			twinDmg = RollDamage(pg, weaponDamage); // ONE crit/steal/multistrike roll shared by BOTH daggers

			twinArm = true;

			cdTimer = (float)TWIN_STAGGER; // the very small delay between the jabs

			float band = (float)(14.0 * stat[StatTags.AREA] * LeaderAreaMul()); // corridor half-width, rides attack size

			// MELEE MISSILE SMASH (melee trio QoL, user 2026-11-09): the jab corridor shatters
			// enemy missiles on the blade lane, same corridor test as the body bite.
			int smashN = pg.SmashBulletsCorridor(p, twinAim, reach, band);

			if (smashN > 0)

				GD.Print("[10thAge] (smash) " + displayName + " first dagger shatters " + smashN + " missiles"); // bench audit

			int hitN = 0;

			for (int i = 0; i < enemies.Count; i++)

			{

				Godot.Node2D n = enemies[i];

				Combatant nc = (Combatant)n;

				if (nc == null || nc.kind == "dead" || nc.hp <= 0.0f)

					continue;

				Vector2 v = pg.WrapDelta(p, n.GlobalPosition);

				double along = v.Dot(twinAim);

				if (along < -(double)nc.hitR || along > (double)reach + nc.hitR)

					continue;

				if ((v - twinAim * (float)along).Length() > band + nc.hitR)

					continue;

				nc.TakeDamage(twinDmg);

				nc.Poison(poisonDps * stat[StatTags.ATTACK_DAMAGE], poisonDur); // venom stamp: dps rides the damage card

				hitN++;

			}

			float jabLen = reach; // user 2026-11-02: jabs ALWAYS render at FULL reach ("attacks seem to shrink based on how close an enemy is... they should always be attacking at maximum distance")

			_twinLen = jabLen; // the second dagger repeats the SAME line length

			PoseStabFx(p, twinAim, jabLen); // user 2026-11-01: the stab art rides the jab lane like the rest

			GD.Print("[10thAge] (dagger) " + displayName + " first dagger stabs " + hitN + " bodies");

			return; // the beat is mid-swing: the second dagger lands when cdTimer expires

		}



		// ---------- Bruno's throwing axes (user 2026-10-31): boomerang crescents ----------

		// ONE axe traces a crescent moon: it flies out along a half-arc centred on the thrower

		// and boomerangs BACK OVER THE SAME PATH, so every body within the blade band is raked

		// once per crescent (out leg + back leg = one pass of one blade). Base ONE crescent per

		// beat; the extra-axes card adds one more per rank, arcs ALTERNATING top/bottom of the

		// throw line (user: "one coming from the top, then bottom, then top..."). ONE roll

		// shared across the volley like every single-commit weapon. Bleed rank stamps its OWN

		// status pair (NOT the fire DoT: cinder bloom and the Drink burning-body bonus stay

		// Stack-only). Instant like the shield verb: the swept path is deterministic geometry,

		// so there is no shot-pool column to mirror. Print tallies unique bodies raked.

		if (axeKit)

		{

			// prey pick mirrors the ritual: nearest living body whatever way he faces (torus

			// delta: the crescent radius rides reach, an absolute delta would pop the loop

			// over a seam); an empty clearing never stalls the beat, like every kit

			// the pause card's mode toggle rides the shared picker, same reach gate as before

			Godot.Node2D prey = PickPrey(pg, enemies, p, reach, true, false, false, 0.0f, 0.0f);

			// preyD answers the chosen body's distance; the empty-clearing guard below stands

			float preyD = PickPreyD;

			if (prey == null || preyD > reach)

				return; // nothing in sight: the beat stays ready, an empty clearing never stalls it

			cdTimer = (float)EffCooldown();

			_atkFlash = 0.08f; // same commit pulse every kit uses, never the red harm lane

			double axDmg = RollDamage(pg, weaponDamage); // ONE crit/steal roll for the whole volley

			// crescent geometry: radius = preyD outright (user 2026-11-07 CONVERGE law: the loop MEETS AT THE

			// TARGETED PREY'S SPOT - the shared picker (PickPrey/PickPreyD) picked the body, reach only

			// gates the commit; floor is at the hands, zero minimum range). Band = blade disc:

			// 26 px base grown +25%/rank by the size card, raked on BOTH sides of the swept arc.

			// 33 samples per crescent: 32 along the half-arc (~13 px apart at the 130 px halved reach,

			// never wider than the grown disc) plus the RELEASE/CATCH point itself at the thrower, so

			// the return bite exists. Per-crescent memo = one strike per crescent; a body under

			// TWO crescents takes two honest bites (different blades), the print tallies uniques.

			// bleed: own pair mirroring burn, dps scaled by the damage card at the call site

			// like the burn stamp (dur 4.0 s assistant pick, 1.0 dps baseline like the fire DoT)

			// user 2026-11-07 SUPERSEDED: that fixed-loop law is what made Bruno far-range-only. His RAISED

			// range (Main.tscn 240 px + growth) now ONLY gates the commit; the loop converges on the

			// prey's real distance (arcR = preyD) and the floor is back at the hands (_cresLo = 0).

			int crescents = 1 + axeN; // base ONE axe; extra-axes card adds crescents alternating arcs

			float arcR = preyD + ((Combatant)prey).hitR; // PickPreyD answers EDGE distance now, so the CENTRE is back where the converge-on-prey law says the axes meet // user 2026-11-07 (converge-on-prey law): the loop MEETS AT THE TARGETED PREY'S SPOT - meet radius rides the prey's ACTUAL distance (the targeting logic already picked the body; reach only GATES the commit) so axes aimed at a body 30 px away meet 30 px out and boomerang home. Supersedes 2026-11-02 (c)'s FIXED-constant pick: "his axes should be able to meet at any range or else he can't actually hit anything next to him". His RAISED range (240 px + growth, Main.tscn) stays the attack gate.

			float band = (float)(26.0 * (1.0 + 0.30 * (double)axeSize) * LeaderAreaMul()); // blade disc + band depth: Bruno lead widens the crescent band too

			Vector2 aimv = pg.WrapDelta(p, prey.GlobalPosition); // the SHORT way: the arc rides reach

			float a0 = (float)System.Math.Atan2(aimv.Y, aimv.X); // throw line angle

			bool bled = bleedR > 0;

			// fx + hitbox (user 2026-11-01 + follow-up): the crescent is an OUT-and-BACK boomerang -

			// the blade leaves from his OWN hands (first frame AT the hands, NOT the crowd), swings

			// out to the prey line at mid-flight, and boomerangs back: the sin-bulged loop is the ART;
			// the HIT model (user 2026-11-07): EXACTLY the drawn blade disc - no arm widening.
			// Same ONE shared roll, band depth per radius, prints on landing. The
			// hitbox the user asked for. Same ONE shared roll, same band disc, prints on landing. The

			// clock owns these slots, so the flight freezes while spinning and resumes when

			// that clock expires. Same grown band disc; one bite per body per crescent.

			// ROUND 13 (user: "When Bruno's attack speed is too high, if he attacks, his axes don't finish their
			// arc and return before the new ones start they just vanish and start again. This caused him to do
			// no damage at all at times. His attacks should always finish, even if it means there are axes
			// constantly flying everywhere"): the beat arms a RECORD of the crescent ring. An empty record is
			// used straight away, so overlapping volleys fly and bite side by side and nothing mid-arc is ever
			// overwritten; only a FULL pipeline takes the record CLOSEST to landing, whose arc is nearly done,
			// so the swap reads as a catch instead of the mid-arc vanishing the user called.

			int vi = 0; // the record this beat arms
			float least = 1000000000.0f; // flight left on the fullest record seen

			for (int vi2 = 0; vi2 < CRESCENT_VOLLEYS; vi2++)

			{

				if (_cresDur[vi2] <= 0.0f)
					{
						vi = vi2;
						break; // a free record: this beat flies alongside everything already out there
					}

				if (_cresT[vi2] < least)
					{
						least = _cresT[vi2];
						vi = vi2; // the record closest to landing: the fallback slot when the ring is full
					}

			}
			_cresNC[vi] = crescents;

			_cresR[vi] = arcR;

			_cresLo[vi] = 0.0f; // user 2026-11-07: floor BACK AT THE HANDS - the step-out WAS the minimum-range deadzone the user called "a minimum range to screw him over"; the intended look is axes spinning OUT of his hands. The catch bite lands on his own spot again.

			_cresBand[vi] = band;

			_cresA0[vi] = (double)a0;

			_cresDmg[vi] = axDmg;

			_cresBled[vi] = bled;

			_cresBit[vi] = 0;

			_cresDur[vi] = (float)CRESCENT_FLIGHT + (crescents - 1) * 0.1f; // user 2026-11-02 (b): total flight adds ~0.1 s launch stagger per blade so ALL axes are SEEN (ONE shared volley roll + memo bit 1<<cc invariant kept)

			_cresT[vi] = _cresDur[vi]; // staggered clock: counts down the WHOLE staggered volley (last blade lands when it hits 0)

			_cresTag[vi] = ++_cresGenNext; // ROUND 16: fresh identity tag for this volley - bite memory rides the BODY, not the list slot

			_fxT = _cresDur[vi] + 0.06f; // decay hides the blades the moment the LAST staggered blade lands

			if (_cresFx != null) // fx-feel8: throw frames ride through while the spin runs (each lane owns its slots now)

			{

				for (int c2 = 0; c2 < 5; c2++)

				{

					_cresFx[vi * CRESCENT_ART + c2].Visible = c2 < crescents; // blades light up at the throw start

					if (c2 < crescents)

					{

						float sa2 = (c2 % 2) == 0 ? 1.0f : -1.0f;

						float ca2 = a0 - sa2 * 3.1416f + sa2 * 0.3f; // first sliver at the DEPARTURE side of the loop

						_cresFx[vi * CRESCENT_ART + c2].GlobalPosition = p + new Vector2((float)System.Math.Cos(ca2), (float)System.Math.Sin(ca2)) * (arcR * 0.12f); // first frame AT the hands (sin bulge starts at 0); the tick block takes over

						_cresFx[vi * CRESCENT_ART + c2].Rotation = ca2 + sa2 * 1.5708f; _cresFx[vi * CRESCENT_ART + c2].Scale = new Vector2((float)(1.0 + 0.30 * (double)axeSize) * (float)LeaderAreaMul(), (float)(1.0 + 0.30 * (double)axeSize) * (float)LeaderAreaMul()); // user 2026-11-02 (a): throw start frames ride the size factor too

					}

				}

			}

			return; // the volley owns its whole beat: the flight block prints when it lands

		}

			// Athios CLAW kit (user 2026-11-19; CLAW v5 RE-RAKE law 2026-11-23): close-range rake that rides
			// the MEMBER like every other melee verb. v4's WORLD-FIX (frozen anchor + per-frame re-anchor lane, c28d3fb)
			// was hand-play REJECTED: "world-fixed feel bad - every other character has their attacks stuck to them.
			// Let's just go back to the earlier concept". The earlier concept is the DAGGER cadence, and the user pinned it:
			// "similar to Brook's daggers. Two rapid strikes initially, increasing to more with the skill rank and his
			// ultimate, but with a short delay (I think Brook's is 0.4, so Athios can be 0.2), and each claw can retarget
			// to hit another enemy if there is one in range". So: strikes = clawStrikes (node) + (int)hasPrimal ranks (2026-11-23 restore: the claw cards ride the same x/3 track as every other character) + 1 while Beastial Rage runs, clamped to RAKE_SLOTS;
			// mid-march cdTimer = CLAW_STAGGER, the USER's 0.2 s gap. Every beat aims FRESH at the nearest
			// live body, and when that nearest body is the PREVIOUS strike's victim AND another body is in reach the beat
			// RETARGETS to the nearest body that is NOT (clawLastId ledger: GetInstanceId is ulong, the ledger stays long
			// like the bee ledger in Enemy.cs). The scan is hand-rolled rather than PickPrey because the beat needs TWO
			// answers (nearest AND nearest-not-last); dd follows the shared picker's EDGE convention (PickPreyD answers
			// that body's edge distance) so reach reads the same "art within reach" way all the way round. Each strike
			// bites the DAGGER corridor shape (segment p -> p + aim * reach, half-width CLAW_BAND * reach, hitR padding
			// like every body test) and always RENDERS at full reach: the art box centres at CLAW_RAKE * reach along the
			// fresh aim - the dagger jabLen "attacks at maximum distance" discipline. An empty beat still SWIPES: mid-march
			// falls back to the last aim (the march never aborts); an OPEN beat with nobody in reach never opens at all.
			// ONE crit/steal roll SHARED across the combo (clawRoll, like twinDmg). Every caught body is BLED 1 dmg/s for
			// 5 s (dps rides the damage card at the call site like the other DoT stamps) and Haemorrhaging Bleed drags it
			// (same Slowed lane as draging maul/ring, bosses immune). The art rides its OWN _rakeFx set and MIRRORS (Scale.x
			// negated) on strikes aimed LEFT of the page, like Baldrun's crescent. Instant like every other melee verb:
			// no shot-pool column to mirror. v1's same-target bug, v2's ATHIOS ladder, v3's PREY-SPAN march (the magnet
			// complaint) and v4's frozen stamps (the detached feel) each shipped and each hand-play rejected; the strike
			// COUNT grows but never a wider fan, and one shared roll keeps the volley honest.

				if (clawKit)
				{

				int strikes = clawStrikes; // combo strikes AUTHORED ON THE NODE (user kit law: "2 attacks in the combo (same as Baldrun)")

				strikes += (int)hasPrimal; // Primal Might PER RANK (user brief seq 129914: "Primal Might - +1 claw attack ... per level, as they have always been for all characters"; user law 2026-11-23: "any characters we build follow the same formula of 3 skill ranks for all upgrades - this may be reworked down the line, but for now this is law"): hasPrimal is a 0..3 rank count, so a maxed card pays +3 swings

				if (rageT > 0.0)

				strikes += 1; // Beastial Rage (user 2026-11-19 kit brief: "attack 50% faster and have +1 attack for 10s") adds its OWN swing, gated on the rage window ALONE - an older "+2 while Primal is ON and the ultimate is up" clause was assistant-authored, never user (zero user-role hits for it in the session store)

				if (strikes > RAKE_SLOTS)

				strikes = RAKE_SLOTS; // clamp: per-rank ceiling is clawStrikes 2 (authored on the node) + 3 Primal Might ranks + 1 Beastial Rage = 6, so the 8-slot stamp set can never come close to overflowing

				if (clawBeat >= clawSwings)

				clawBeat = 0; // stale tail: a combo that ended short restarts clean

				if (clawBeat == 0)

				clawLastId = -1L; // fresh combo: nothing has been raked yet, so the first strike may ride the nearest body

				// FRESH prey scan (v5 RE-RAKE): every beat RE-POINTS at the nearest live body; when that nearest body is the
				// PREVIOUS strike's victim and ANOTHER body is in reach, the beat RETARGETS to the nearest body that is NOT
				// ("each claw can retarget to hit another enemy if there is one in range", user 2026-11-23). Hand-rolled rather
				// than PickPrey because the beat needs TWO answers (nearest AND nearest-not-last); dd follows the shared picker's
				// EDGE convention (PickPreyD answers the chosen body's edge distance), so reach reads "art within reach" all
				// the way round.

				Godot.Node2D prey = null;    // nearest live body in reach

				Godot.Node2D altPrey = null; // nearest live body that is NOT the previous strike's victim

				double clawBestD = 1e9;

				double clawAltD = 1e9;

				for (int i = 0; i < enemies.Count; i++)

				{

				Godot.Node2D n = enemies[i];

				Combatant nc = (Combatant)n;

				if (nc == null || nc.kind == "dead")

				continue; // live bodies only: the march never bites a corpse

				Vector2 v = pg.WrapDelta(p, n.GlobalPosition); // wrap-short like every other aim lane: the corridor never seam-pops

				double dd = (double)v.Length() - (double)nc.hitR; // EDGE distance, the picker's convention

				if (dd > (double)reach)

				continue; // outside claw reach

				if (prey == null || dd < clawBestD)

				{

				prey = n;

				clawBestD = dd; // nearest live body in reach

				}

				if ((long)n.GetInstanceId() != clawLastId && dd < clawAltD)

				{

				altPrey = n;

				clawAltD = dd; // nearest live body that was NOT the previous strike's victim

				}

				}

				// user RETARGET: the nearest body was the previous strike's victim; when ANOTHER body is in reach the strike
				// rides THAT one instead, so the volley reads as raking different bodies (when the victim is the ONLY body in
				// reach, re-raking it is the honest answer - the march never aborts to be polite)

				if (prey != null && (long)prey.GetInstanceId() == clawLastId && altPrey != null)

				prey = altPrey; // re-aim the beat at the NEXT nearest body in reach

				// ROUND 51 (user 2026-12-12): the CLAW rail gets the melee missile SWAT too - the shared
				// re-pick below can NEVER reach this kit (the rail returns on its own prey gate first,
				// which is why "Athios' attack doesn't destroy projectiles" while maul/ring seats did).
				// Enemies still ALWAYS win: this pick only runs when no body answered the reach gate;
				// with a shatterable missile in reach the combo OPENS and rakes the lane at it, and the
				// corridor SMASH already in this rail shatters it.
				Godot.Node2D clawMissile = null;
				if (prey == null && MeleeRole())
					clawMissile = pg.NearestSmashBullet(p, reach);

				if (prey == null && clawMissile == null && clawBeat == 0)

				{

				clawSwings = 0; // an OPEN beat with nobody in reach never opens the combo (cooldown stays open)

				return;

				}

				if (prey != null)

				{

				Vector2 aimv = pg.WrapDelta(p, prey.GlobalPosition); // fresh aim at where the body IS now (mid-march re-pick, daggers' law)

				if (aimv.Length() < 0.01f)

				clawAim = new Vector2(1.0f, 0.0f); // body standing on the blade: rake the facing line (the daggers' fallback)

				else

				clawAim = aimv / aimv.Length(); // unit by division: no normalize drift

				clawLastId = (long)prey.GetInstanceId(); // ledger: GetInstanceId is ulong, this stays long (bee-ledger discipline)

				}

				else if (clawMissile != null)

				{

				// rake AT the missile like a body (unit-division aim, same discipline as the body lane); the
				// raked-body LEDGER stays UNTOUCHED - a shattered missile is never the "previous victim"

				Vector2 mv = pg.WrapDelta(p, clawMissile.GlobalPosition);

				if (mv.Length() < 0.01f)

				clawAim = new Vector2(1.0f, 0.0f); // missile riding the body: rake the facing line

				else

				clawAim = mv / mv.Length();

				}

				else

				{

				// mid-march beat with no live prey left: the combo SWIPES on the last aim anyway (the march never aborts);
				// clawAim already IS the last aim, and the ledger keeps the last raked body so the volley's honesty stays intact

				}

				if (clawBeat == 0)

				{

				clawRoll = RollDamage(pg, weaponDamage); // ONE crit/steal roll SHARED across the combo (like twinDmg)

				clawSwings = strikes; // the combo knows its own length from the open: later grows mid-combo never stretch it

				}

				float a0 = (float)System.Math.Atan2(clawAim.Y, clawAim.X); // this strike's aim angle (FRESH per beat, never a frozen line)

				float band = (float)(CLAW_BAND * (double)reach); // corridor half-width (assistant knob, retunable: v4's bite band kept its number)

				int hitN = 0; // bodies THIS strike caught (the print tallies these)

				for (int i = 0; i < enemies.Count; i++)

				{

				Godot.Node2D n = enemies[i];

				Combatant nc = (Combatant)n;

				if (nc == null || nc.kind == "dead")

				continue;

				Vector2 r = pg.WrapDelta(p, n.GlobalPosition); // corridor measured from LIVE Athios (v5: strikes ride the member)

				float along = r.X * clawAim.X + r.Y * clawAim.Y; // depth along this strike's fresh aim

				if (along < -nc.hitR || along > reach + nc.hitR)

				continue; // outside the thrust corridor (segment p -> p + aim * reach, the dagger corridor shape)

				if ((r - clawAim * along).Length() > band + nc.hitR)

				continue; // clear of the blade lane

				nc.TakeDamage(clawRoll); // the combo's shared roll: ONE honest bite per body per strike, a volley never double-eats

				nc.Bleed(1.0 * stat[StatTags.ATTACK_DAMAGE], 5.0); // user kit: Bleed 1 dmg/s for 5 s (dps rides the damage card)

				if (bleedSlow > 0.0 && !(nc is Boss))

				nc.Slowed(bleedSlow, 2.5); // Haemorrhaging Bleed: same drag lane as draging maul/ring, bosses immune

				hitN++;

				}
				// MELEE MISSILE SMASH (dagger law): the claw strike shatters what its FRESH line sweeps

				int clawSmashN = pg.SmashBulletsCorridor(p, clawAim, reach, band);

				if (clawSmashN > 0)

					GD.Print("[10thAge] (smash) " + displayName + " claws shatter " + clawSmashN + " missiles"); // bench audit


				_atkFlash = 0.08f; // same commit-frame flash discipline as every other verb

				facing = a0; // the body reads toward the strike it actually committed on

				if (_rakeFx != null)

				{

				// the claw art's own box, normalized like Baldrun's crescent

				float texW = 128.0f, texH = 128.0f;

				if (_rakeFx[0].Texture != null)

				{

				texW = (float)_rakeFx[0].Texture.GetWidth();

				texH = (float)_rakeFx[0].Texture.GetHeight();

				}

				float sm = (float)(SWEEP_ART_MUL * (double)reach / System.Math.Max((double)texW, (double)texH)); // same normalization as the crescent

				for (int k = 0; k < _rakeFx.Length; k++)

				_rakeFx[k].Visible = k == clawBeat; // this strike shows its OWN slot: the volley never stacks a slot

				// the art ALWAYS rides full reach (v5 jabLen law, inherited from the daggers' "attacks should always be
				// attacking at maximum distance": a close body must not shrink the visible rake). CLAW_RAKE * reach centres the
				// box on the blade lane between Athios and the hitbox ring - and the strike rides the MEMBER, so the magnet the
				// user complained about closes BY CONSTRUCTION (v4's frozen coords + re-anchor lane are gone)

				_rakeFx[clawBeat].GlobalPosition = p + clawAim * (float)(CLAW_RAKE * (double)reach); // mount the slot at the rake pivot (member-relative via the node tree)

				_rakeFx[clawBeat].Rotation = a0; // the art's belly faces down this strike's fresh line (art authored top-to-bottom, pose kept as shipped)

				// ALTERNATING vertical flip (user 2026-11-23: "use that for attack 1, then flip it vertically for attack 2,
				// then back to normal for 3, etc."): strike 0 rides the art AS-IS, ODD strikes show its mirrored twin
							// (clawBeat is 0-based, so every OTHER rake reads belly-up - a two-handed alternating claw)
							// v6 DIRECTION FIX (user 2026-11-22 hand-play: "the claw FX is facing the wrong direction...
							// when an enemy is behind him"): v5's X mirror DOUBLE-FLIPS here - unlike the crescent/cleaver
							// lanes that pin Rotation to a fixed pose, this rake rides Rotation = a0, so a LEFT aim already
							// rotates the art 180 deg and an extra X mirror turns the nose BACK AWAY from the prey (net
							// Scale(sm,-sm) = upright art aimed left reads nose-right). The mirror that keeps the nose on
							// the aim line is the PERPENDICULAR axis: X stays positive every beat, and the LEFT-aim
							// handedness flip rides Y, composed with the per-strike alternation below
							float aimMirror = (clawAim.X < 0.0f) ? -sm : sm; // LEFT-aim mirror now on Y (the old X idiom is void under Rotation=a0)
							float clawFlipY = (clawBeat % 2 == 1) ? -aimMirror : aimMirror; // strike 0 rides the art AS-IS, ODD strikes show its mirrored twin
							_rakeFx[clawBeat].Scale = new Vector2(sm, clawFlipY);

				_rakeFx[clawBeat].Modulate = new Color(1.0f, 1.0f, 1.0f, SWEEP_ART_ALPHA);

				}

				_fxT = 0.16f; // same commit-flash beat the shot/vial kits use

				clawBeat += 1;

				if (clawBeat < clawSwings)

				{

				cdTimer = (float)(CLAW_STAGGER / AtkSpdMul()); // the USER's 0.2 s gap DIVIDED by attack speed - the raw constant is why Savage Attacks read dead (hand-play 2026-11-23)

				GD.Print("[10thAge] (claw) " + displayName + " strike " + clawBeat + "/" + clawSwings + " (" + hitN + " bodies raked, fresh aim)");

				// mid-combo: the next strike lands when the stagger expires; an empty strike still swiped

				return;

				}

				int marchN = clawSwings; // captured before zeroing: the done-print names the volley length

				clawBeat = 0;

				clawSwings = 0;

				clawLastId = -1L; // volley done: the ledger resets with the combo

				cdTimer = (float)EffCooldown(); // volley done: the REAL cooldown gates the next beat

				GD.Print("[10thAge] (claw) " + displayName + " volley done (" + marchN + " strikes, " + hitN + " bodies raked on the last)");

				return;

				}

		// ONE shared picker for every kit (see PickPrey at the foot of the file): the

		// rapier LANES-only gate rides laneOnly + facing + arcEff, so a targeting mode the

		// arc cannot see still falls back to the closest body the lane actually covers.

		// Targeting gate is LANES-only (rapier): a lane weapon may only attack what its

		// facing arc covers (touching enemies always count). The maul Mosiah-aims: it

		// attacks the ABSOLUTE nearest body whatever way the body faces, and the ~150 deg

		// arc rides the swing (below), not the walk direction - so a Baldrun walking away

		// from the horde still turns its cleave to the nearest threat instead of whiffing

		// air. a shooter Mosiah-aims too: the bow picks the nearest body in sight

		// whatever way it faces, so the lane gate stays lane-only.

		Godot.Node2D best = PickPrey(pg, enemies, p, reach, false, false, isLeader && !cleaver && !shotKit && !beamKit && !pillarKit && !cannonKit, facing, arcEff);

		// bestD answers the chosen body's distance; the empty-clearing guard below stands

		float bestD = PickPreyD;
		// FIRE-LEASH RE-PICK (user 2026-11-24 round 7 BUG: "furthest enemy targeting - Hew attacks nothing at all"):
		// the furthest-mode pick can land a body PAST the 260 px fire leash, and the close-engage gate below
		// then aborts the whole shot every frame, so a distant furthest prey LOCKS the cannon for the run. When
		// the chosen prey is past the leash, retarget the CLOSEST body inside it: the cannon still fires, the
		// furthest law just degrades to on-leash prey while a body is close.
		if (cannonKit && bestD > HewFireLeash())
		{
			// ROUND 24: leash = 260 + 10/level, capped at the pinned 520 (HewFireLeash())
			best = PickPrey(pg, enemies, p, (float)HewFireLeash(), false, false, false, facing, arcEff);
			bestD = PickPreyD; // closest-inside-leash (or empty = 1e9, which the guard below walks on)
		}

			// ROUND 50 melee missile SWAT (user 2026-12-12): melee seats ALWAYS prioritise enemies - this
			// re-pick only ever runs when no enemy answered the reach gate. With nobody to hit they turn
			// toward the nearest shatterable missile and pay the SAME commit the kit already owns, so the
			// ("Currently if their attacks overlap they destroy them, which is great ... if there are no
			// enemies, then they can attack a projectile to destroy it" - user words),
			// The missile node rides the commit ONLY for aim + reach: damage scans still walk _enemies,
			// so the pseudo-prey can never be bitten as a body. Ranged seats skip the whole lane.
			if ((best == null || bestD > reach) && MeleeRole())
			{
				Godot.Node2D missile = pg.NearestSmashBullet(p, reach);
				if (missile != null)
				{
					best = missile;
					bestD = pg.WrapDelta(p, missile.GlobalPosition).Length(); // edge convention like PickPreyD
					facing = (float)System.Math.Atan2(missile.GlobalPosition.Y - p.Y, missile.GlobalPosition.X - p.X);
					// lane-gated weapons read the fresh facing too: the swing aims AT the missile on frame
				}
			}
		if (best == null || bestD > reach)

			return;

		cdTimer = (float)EffCooldown();
		// HEW CLOSE-ENGAGE GATE (user 2026-11-23 hand-play: "Hew and Martha are both attacking from

		// way too far away still... advance and attack when a monster is close enough to hit"). The

		// cannon SEES at the PINNED 520 but only fires inside HewFireLeash() (ROUND 24: 260 + 10/level, cap 520), so the march walks up

		// instead of sniping; cdTimer never burns, so an out-of-leash frame is a pure walk frame.


		if (cannonKit && bestD > HewFireLeash())

			return; // too far to hit: close in on the next frame


		Vector2 to = best.GlobalPosition - p;

		float ang = (float)System.Math.Atan2(to.Y, to.X);

		if (!isLeader || cleaver || beamKit)

			facing = ang; // auto-aim: the cleave swings at its prey (Mosiah-style),

						  // so the ~150 deg fan is centered on the swing toward the

						  // closest body; only lane weapons respect walk facing

		float dmg = (float)RollDamage(pg, weaponDamage);

		if (shotKit)

		{

			// Longbow: the commit fires the Game's PARTY-SIDE shot pool at the closest body in

			// sight. Damage is not split - every bolt that connects takes the full hit, and a

			// miss simply expires; the "piercing shot" card (user 2026-10-30: replaced the old

			// "farther shot" reach rank) stamps a per-bolt pierce budget so raked bolts keep flying

			// Bolts still fan tight: rank 1..3 reads as a wedge of chitin, not a stack.

			int bolts = Strikes(); // MULTISTRIKE tag fans one more bolt per rank

			for (int s = 0; s < bolts; s++)

			{

				float off = (s - (bolts - 1) * 0.5f) * 0.16f; // rad of fan per extra bolt

				float a2 = ang + off;

				Vector2 dir = new Vector2((float)System.Math.Cos(a2), (float)System.Math.Sin(a2));

				pg.SpawnShot(p + dir * 18.0f, dir * projSpeed, dmg, projLife, pierce, burnDur, burnDps * (float)stat[StatTags.ATTACK_DAMAGE], cinderRank > 0 ? dmg * 0.25 * (double)(cinderRank > 3 ? 3 : cinderRank) : 0.0); // firebolt: DoT + cinder-burst dmg ride the damage roll (dmg), not crits

			}

			// vial commit flash (2026-11-08 chef split art): the bottle POSES at the throw -

			// neck tipped toward the prey so the firebolt reads as poured off the mouth; the

			// bottle itself never flies (only the flame comet rides the shot pool)

			if (_vialFx != null)

			{

				float vpx = (float)System.Math.Cos(ang), vpy = (float)System.Math.Sin(ang);

				_vialFx.GlobalPosition = p + new Vector2(vpx, vpy) * 10.0f; // in the outstretched hand, just ahead of the body

				_vialFx.Rotation = ang + (float)System.Math.PI * 0.5f; // upright art: neck tips toward the prey

				_vialFx.Visible = true;

				_fxT = 0.16f; // same commit-flash beat the melee slivers use

			}

		}

		// Keeko "Nexus" kit (2026-11-14, FIRST beam character): instant hitscan from the floating
		// tome at the pick. Damage is measured from the BODY (p) along a thin lane (BEAM_HALF_PX)
		// that punches through and wounds EVERYTHING between Keeko and the prey, so the pick itself
		// can never whiff. Split Beams adds its OWN nearest extra pick per rank, each with its own
		// lane + slot. Assistant picks (retune by eye): lane half-width, slot cap 4, book art origin.
		else if (beamKit)

		{

			int picks = 1 + beamTargets;

			if (picks > 4)

				picks = 4; // slot cap: base + 3 Split Beams ranks (OPT row caps rank at 3)

			Godot.Node2D[] bk = new Godot.Node2D[picks];

			bk[0] = best;

			for (int s = 1; s < picks; s++)

			{

				// SPLIT BEAMS follow the pause-screen targeting logic (user 2026-11-18 hand-play): the

				// old loop hard-wired NEAREST for every extra lane, so Keeko's second/third/fourth

				// beam punched a different body than the player asked for while the base lane obeyed

				// the mode. Each extra rank now asks the SAME mode-aware picker, with the bodies

				// another beam already punched held out (bk, s) so no two lanes punch the same body;

				// when the mode finds nothing left in reach, closest answers - PickPrey's fallback.

				bk[s] = PickBeamPrey(pg, enemies, p, reach, bk, s);

			}

			int beams = 0;

			for (int s = 0; s < picks; s++)

			{

				Godot.Node2D t = bk[s];

				if (t == null)

					continue;

				Vector2 e = pg.WrapDelta(p, t.GlobalPosition);

				float segLen = e.Length();

				if (segLen < 0.001f)

					continue;

				Vector2 dir = e.Normalized();

				for (int i2 = 0; i2 < enemies.Count; i2++)

				{

					Godot.Node2D c = enemies[i2];

					Combatant nc = (Combatant)c;

					if (nc == null || nc.kind == "dead")

						continue;

					Vector2 r = pg.WrapDelta(p, c.GlobalPosition);

					float along = r.X * dir.X + r.Y * dir.Y;

					if (along < 0.0f - nc.hitR || along > segLen + nc.hitR)

						continue; // only bodies between the book and the prey get punched

					float perp = (float)System.Math.Abs(r.X * dir.Y - r.Y * dir.X);

					if (perp > BEAM_HALF_PX + nc.hitR)

						continue; // the thin lane: what the beam actually sweeps

					nc.TakeDamage(dmg * Strikes()); // MULTISTRIKE repeats the whole beam, like every verb

					pg.TryChainLightning(c); // Baldrun seat: the hit may loose a chain

					if (fireDps > 0.0)

						nc.Burn(fireDps, 5.0); // fire rune rides any kit, same 5 s window as the fan

					// Arcane Impact KNOCKBACK retired 2026-11-14 (user hand-play verdict: "I actually don't like the knockback. Let's replace it with a simple +10% range increase") - the card now buys +10% BEAM REACH per rank:
					// OPT_REACH -> m.beamReach -> EffRange; no shove maths ride the beam lane any more.

				}

				if (_beamFx != null && beams < _beamFx.Length)

				{

					Godot.Control bx = _beamFx[beams];

					Vector2 bv = e - new Vector2(0.0f, -107.0f); // 2026-11-14 hand-play fix (user: the beam never crosses the body it wounds, always reads above it): the DRAWN lane must run TOME -> prey, not the body-correct line lifted onto the tome

					bx.Position = new Vector2(0.0f, -107.0f); // drawn off the floating tome lane origin

					bx.Size = new Vector2(bv.Length(), BEAM_BAND_PX); // tome->prey span x the art-rail band (the 6 px plain band widened so the lance silhouette + crackle fringe read) (was the body->prey segLen)

					bx.Set("rotation", (float)System.Math.Atan2(bv.Y, bv.X)); // tome->prey angle (ang2 was the body->prey angle: the pivot sat at the tome, so the whole band swung clear above the hurt bodies - that was the whole bug)

					bx.Visible = true;

					beams++;

					_fxT = 0.16f; // same commit-flash beat the shot/vial kits use

				}

			}

			if (_beamFx != null)

				for (int s2 = beams; s2 < _beamFx.Length; s2++)

						_beamFx[s2].Visible = false; // a lighter volley clears its spare slots

		}

		// Hapi "Necrotic Flame" kit: a column on the pick; Multi-Flame adds its OWN nearest extra pick per

		// rank (the Split Beams idiom, cap 4). Every column bites EVERY body inside its committed radius

		// (PILLAR_R x Greater Pestilence - the rank widens a REAL hit), and stamps the corpse's OWN DoT

		// pair - separate from burn/bleed so the Drink rails never key on it - with dps riding the damage

		// card like the dagger's venom stamps, +2 s per Plague rank on the flame it started.

		else if (pillarKit)

		{

				int picks = 1 + pillarTargets;

				if (picks > 4)

					picks = 4; // lane cap 4 columns per volley (same idiom as the beam's slot cap)

				Godot.Node2D[] pk = new Godot.Node2D[picks];

				pk[0] = best;

				for (int s = 1; s < picks; s++)

				{

					Godot.Node2D n = null;

					float nd = 1e9f;

					for (int i2 = 0; i2 < enemies.Count; i2++)

					{

						Godot.Node2D c = enemies[i2];

						Combatant nc = (Combatant)c;

						if (nc == null || nc.kind == "dead")

							continue;

						bool already = false;

						for (int q = 0; q < s; q++)

						if (pk[q] == c)

							already = true;

						if (already)

							continue;

						float dd = pg.WrapDelta(p, c.GlobalPosition).Length() - nc.hitR;

						if (dd <= reach && dd < nd)

						{

							nd = dd;

							n = c;

						}

					pk[s] = n; // may be null: fewer live bodies than ranks

				}

				}

				double rcol = Game.PILLAR_R * (1.0 + 0.15 * pillarR); // committed column radius: Pest widens the real bite

				double fdps = necroDps * stat[StatTags.ATTACK_DAMAGE]; // flame DoT rides the damage card (venom-stamp idiom)

				double fdur = necroDur + 2.0 * plagueR; // Plague ranks lengthen the flame they started

				for (int s = 0; s < picks; s++)

				{

					Godot.Node2D t = pk[s];

					if (t == null)

						continue;

					pg.SpawnPillarFx(t.GlobalPosition, rcol); // paint first: the column reads even while the volley clears

					for (int i2 = 0; i2 < enemies.Count; i2++)

					{

						Godot.Node2D c2 = enemies[i2];

						Combatant nc2 = (Combatant)c2;

						if (nc2 == null || nc2.kind == "dead")

							continue;

						float dd2 = pg.WrapDelta(t.GlobalPosition, c2.GlobalPosition).Length() - nc2.hitR;

						if (dd2 > rcol)

							continue; // outside the column: the flame never reaches it

						nc2.TakeDamage(dmg * Strikes());

						nc2.Necrotic(fdps, fdur); // separate DoT pair: burn/bleed rails can never key on necrosis

					}

				}

		}

		// Hew "Thunder Cannon" (user 2026-11-22): the blast is ONE hitscan lane at the prey - it
		// pierces and wounds EVERY body it passes, plus a blast ring around the MAIN target that widens with the
		// SAME radius upgrades the band rides (user 2026-11-23; ROUND 24: Wider Barrel now rides the BAND only)
		// The band widens with radius upgrades (AREA stat, Wider Barrel ranks, lead bonus, ult);
		// reach never lengthens (EffRange pins the cannon). Assistant picks (retune by eye):
		// band half-width rides barrel/AREA/lead/ult; ROUND 24: the splash ring keeps AREA/lead/ult only,
		// muzzle origin (0,-20).
		else if (cannonKit)
		{
			// band half-width: base x Wider Barrel ranks x the shared radius dials (x1.5 while ult runs)
			// ROUND 24 (user): Wider Barrel is +25/50/75% on the BAND only (no splash widening)
			double band = CANNON_BAND_PX * (1.0 + 0.25 * (double)barrelRank) * stat[StatTags.AREA] * LeaderAreaMul();
			if (ultT > 0.0)
				band *= 1.5; // Maximum Firepower!: +50% beam radius/area (the ult's AUTHORED number)
			// splash ring: the 40 px base rides AREA / lead / ult only. ROUND 24 (user): Wider Barrel is
			// the BAND only now - the barrel dial is dropped from the ring (it was flat 40 px before the
			// upgrade rounds; it still scales with the shared radius dials, just never with barrelRank).
			double splashR = CANNON_SPLASH_PX * stat[StatTags.AREA] * LeaderAreaMul();
			if (ultT > 0.0)
				splashR *= 1.5; // Maximum Firepower!: the blast ring widens under the ult too
			Vector2 e = pg.WrapDelta(p, best.GlobalPosition);
			// ROUND 24 FOLLOW-UP 2 (user 2026-12-01): the lance ALWAYS punches the FULL reach, never
			// muzzle->prey: a prey 10 px away still eats the hit AND the beam keeps flying the whole fire
			// leash (up to the pinned 520 px), raking every body in the corridor out to the cap. dir still
			// rides the prey line; the guard below stays on the AIM vector so a same-spot prey cannot
			// normalize a zero.
			float aimLen = e.Length();
			float segLen = (float)HewFireLeash(); // the beam span: FULL reach at EVERY range (user law)
			if (aimLen >= 0.001f)
			{
				Vector2 dir = e.Normalized();
				for (int i2 = 0; i2 < enemies.Count; i2++)
				{
					Godot.Node2D c = enemies[i2];
					Combatant nc = (Combatant)c;
					if (nc == null || nc.kind == "dead")
						continue;
					Vector2 r = pg.WrapDelta(p, c.GlobalPosition);
					float along = r.X * dir.X + r.Y * dir.Y;
					if (along < 0.0f - nc.hitR || along > segLen + nc.hitR)
						continue; // outside the FULL-reach lance span now: bodies past the cap stay untouched
					float perp = (float)System.Math.Abs(r.X * dir.Y - r.Y * dir.X);
					if (perp > (float)band + nc.hitR)
						continue; // the cannon band: what the blast actually sweeps
					nc.TakeDamage(dmg * Strikes()); // MULTISTRIKE repeats the whole blast, like every verb

					// ROUND 24 (user): Vampiric Core is MARTHA'S OWN damage only (self lifesteal) - Hew's
					// pierced bodies no longer feed her sip. Explosive Finale still detonates on its kills.
					//pg.MarthaVampSip(dmg * Strikes()); // retired ROUND 24: Hew blast is not Martha damage
					if (nc.hp <= 0.0f)
					pg.ExplosiveFinale(c.GlobalPosition, dmg * Strikes());
					pg.TryChainLightning(c); // Baldrun seat: the hit may loose a chain
					if (fireDps > 0.0)
						nc.Burn(fireDps, 5.0); // fire rune rides any kit, same 5 s window as the fan
					//T// Thundermark (user 2026-12-01): the stamp rides the LANCE sweep itself, UNCONDITIONAL -
					//T// no rune gate like the fire bonus; the stronger-mark refresh idiom never stacks it.
					nc.Thundermark(HEW_MARK_DPS, HEW_MARK_T); // the usual 1 dmg/s for 5 s on EVERY swept body (pinned pair below)
				}
//					// BLAST PENDING (user 2026-11-24 round 7): the ring damage + the blob paint ~0.2 s AFTER the beam fires,
//					// so the shot reads hit > explosion. We snapshot the live bodies and the ring dials at the shot;
//					// the resolve beat above the thunder-puff decay in _Process pays the damage and paints the blob.
//					_blastNodes = new Godot.Node2D[enemies.Count];
//					int bn = 0;
//					for (int i2 = 0; i2 < enemies.Count; i2++)
//					{
//						Godot.Node2D cn = enemies[i2];
//						Combatant nc2 = (Combatant)cn;
//						if (nc2 != null && nc2.kind != "dead")
//							_blastNodes[bn++] = cn; // live snapshot: the resolve re-tests life on its own beat
//					}
//					_blastPending = true;
//					_blastT = HEW_BLAST_DELAY;      // ROUND 8: the tightened 0.1 s beat (user "0.1 s"), damage lands just after the beam fires
//					_blastHalf = dmg * 0.5;         // the spec small splash: half the blast, paid at the beat (GAMEPLAY: same numbers, one beat late)
//					_blastR = splashR;              // the upgrade-widened ring, captured at the shot
//					_blastPos = best.GlobalPosition; // the MAIN prey world coord: the ring rides the fold
			}
			// ROUND 24: the pending 0.1 s blast ring is REMOVED and folded into Explosive Finale (Game.cs),
			// so the thunder blob paints on THIS beat, spanning the (AREA/lead-only) splash ring.
			// ROUND 24 FOLLOW-UP (user 2026-12-01): the thunder blob NO LONGER paints at the SHOT - the user's
			// "FX should be removed from that and used for exploding enemies instead". Explosive Finale (Game.cs)
			// now stamps this SAME blob at every kill DETONATION through PaintKillBlast below. The beam +
			// muzzle + burst alone read the shot; the muzzle block below still arms the _splashT decay beat,
			// so the shot FX keep clearing off their ~0.18 s clock.
//			if (_splashFx != null)
//			{
//				_splashFx[0].GlobalPosition = best.GlobalPosition; // the blob rides the prey world coord (fold discipline)
//				float puff = (float)(2.0 * splashR / 32.0); // blob art is 32 px across: draw it spanning the damage ring
//				_splashFx[0].Scale = new Vector2(puff, puff); // one scaled blob, not a star
//				_splashFx[0].Visible = true; // the blob now paints on the shot beat; the pending resolve never runs
//				_splashT = 0.18f; // its own beat: the thunder-puff decay below hides muzzle/flash/blob off it
//			}
			// flash band RETIRED per user request 2026-11-23: the beam-art lane carries the whole shot now
			if (_cannonFx != null)
				_cannonFx.Visible = false; // never draws again (the node stays built so every hide lane keeps compiling)
			if (_muzzleFx != null)
			{
				Vector2 mv = e - new Vector2(0.0f, -20.0f); // muzzle->prey line: the beam runs gun->prey, the Keeko tome->prey span idiom
				_muzzleFx.Position = new Vector2(0.0f, -20.0f); // muzzle seat (the padded art pivots at the flare)
				_muzzleFx.Set("rotation", (float)System.Math.Atan2(mv.Y, mv.X)); // nose rides the shot line
				_muzzleFx.Scale = new Vector2((float)System.Math.Max(8.0f, segLen) / (float)CANNON_BEAM_ART_PX, (float)(band / CANNON_BAND_PX)); // span rides the FULL lance reach, THICKNESS rides the band: Wider Barrel ranks now visibly widen the drawn beam (ROUND 26 bug hunt); flare stays pinned at the seat
				_muzzleFx.Visible = true;
				_splashT = 0.18f; // decays muzzle + splash on one beat (assistant pick, retune by eye)
			}
			if (_flashFx != null)
			{
				_flashFx.Position = new Vector2(0.0f, -20.0f); // seat the burst ON the muzzle: the shot starts with a bang (user ask)
				_flashFx.Scale = new Vector2(0.5f * (float)(band / CANNON_BAND_PX), 0.5f * (float)(band / CANNON_BAND_PX)); // ~14 px disc at base band, grows WITH the band: the burst matches the beam thickness (ROUND 26 bug hunt)
				_flashFx.Visible = true; // decays with the shared _splashT beat below
			}
			// Blob MOVED to the pending-blast resolve (user 2026-11-24 round 7): the thunder puff paints ~0.2 s
			// ROUND 24 FOLLOW-UP (user 2026-12-01): the blob retired from the SHOT for good - ONLY detonations paint it now (PaintKillBlast).
			// after the beam fires so the shot reads hit > explosion; the muzzle + flash above stay instant.
		}

		else if (cleaver)

		{

			// MELEE MISSILE SMASH (user 2026-11-09 QoL, melee trio): the cleave fan shatters
			// every ENEMY missile it sweeps, same arc test as the body bite (radius reach, half-arc
			// arcEff). Friendly bolts live in the other pool, so this can never eat one.
			int smashed = pg.SmashBulletsArc(p, facing, arcEff, reach);

			if (smashed > 0)

				GD.Print("[10thAge] (smash) " + displayName + " cleaver fan shatters " + smashed + " missiles"); // bench audit

			// Maul: ARC CLEAVE, FULL damage to every body in the fan (user 2026-10-23:

			// the split made the maul weaker than every other verb once a few bodies

			// crowded the group - the fan now reads as a reaper, and the damage stat

			// dropped 30 -> 20 to buy the honesty back). The fan is still centered on

			// the swing toward the closest body (auto-aim above).

			for (int i = 0; i < enemies.Count; i++)

			{

				Godot.Node2D n = enemies[i];

				Combatant nc = (Combatant)n;

				if (nc == null || nc.kind == "dead")

					continue;

				Vector2 e = n.GlobalPosition - p;

				if (e.Length() - nc.hitR <= reach &&

					System.Math.Abs(angleDiff((float)System.Math.Atan2(e.Y, e.X), facing)) <= arcEff)

					{

						nc.TakeDamage(dmg * Strikes()); // MULTISTRIKE: the whole swing repeats

						pg.TryChainLightning(n); // Baldrun seat: the hit may loose a chain

						// draging maul: rank-gated drag on caught bodies (2.5 s window, refresh-not-stack);

						// bosses immune at the applier, so only the horde gets the tax. See Combatant.Slowed.

						if (maulSlow > 0.0 && !(nc is Boss))

							nc.Slowed(maulSlow, 2.5);

						if (fireDps > 0.0)

							nc.Burn(fireDps, 5.0); // fire rune: 1/2/3 dps over 5 s; cinder stamp stays 0 so the burst keeps riding the firebolt ONLY

					}

			}

		}

		else

		{

			// Rapier: thrust + pierce. The point lands on the pick; ranks let up to

			// 1+baseline+pierce bodies share the lane and get skewered by the same lunge (baseline pinned at the kit).

			// Mosiah seat (user 2026-10-25): while he owns the leader seat the lane skewers

			// one extra body (rank cap 4 total; base cap stays 3). pg handle = GetParent()

			//T// ROUND 24 FOLLOW-UP 3 (user 2026-12-01): Mosiah pierces from BASELINE now - the lane
			//T// is Mosiah-only (Baldrun falls to the cleaver fan, Brook to the dagger kit, every
			//T// ranged verb has its own kit branch), so the rank is pinned HERE at the kit, never
			//T// on the stat store and never as a Main.tscn override (only [Export] props survive the
			//T// PCK). His Deeper Thrusts card is RANGE-ONLY now: Game.cs OPT_PIERCE row 4 zeroed and
			//T// the label renamed, so nothing double-pierces. The leader seat and the cap still ride
			//T// the same sum below.
			int laneRank = RAPIER_BASE_PIERCE + pierce + pg.LeaderPierceBonus(); // the skewer starts at the BASELINE (user 2026-12-01)

			if (laneRank > 4)

				laneRank = 4;

			Godot.Node2D[] lane = new Godot.Node2D[1 + laneRank];

			lane[0] = best;

			float laneHalf = (float)System.Math.Max((double)arcEff, 0.16);

			// MELEE MISSILE SMASH (melee trio QoL, user 2026-11-09): the lunge shatters enemy
			// bolts down the SAME lane the skewer bites (laneHalf wide, reach long).
			int smashed = pg.SmashBulletsArc(p, facing, laneHalf, reach);

			if (smashed > 0)

				GD.Print("[10thAge] (smash) " + displayName + " rapier lane shatters " + smashed + " missiles"); // bench audit

			for (int s = 1; s < lane.Length; s++)

			{

				Godot.Node2D n = null;

				float nd = 1e9f;

				for (int i = 0; i < enemies.Count; i++)

				{

					Godot.Node2D c = enemies[i];

					Combatant nc = (Combatant)c;

					if (nc == null || nc.kind == "dead")

						continue;

					bool already = false;

					for (int q = 0; q < lane.Length; q++)

					{

						if (lane[q] != null && lane[q].GetInstanceId() == c.GetInstanceId())

						{

							already = true;

							break;

						}

					}

					if (already)

						continue;

					Vector2 e = c.GlobalPosition - p;

					float dd = e.Length();

					if (dd <= (float)EffRange() && dd < nd &&

						System.Math.Abs(angleDiff((float)System.Math.Atan2(e.Y, e.X), facing)) <= laneHalf)

					{

						nd = dd;

						n = c;

					}

				}

				if (n == null)

					break;

				lane[s] = n;

			}

			foreach (Godot.Node2D hit in lane)

			{

				// pierce widens the lane but the rays past the last body stay empty

				if (hit != null)

				{

					Combatant hc = (Combatant)hit; // ROUND 52 (user 2026-12-12): the melee SWAT rides the missile through lane[0] for AIM only - the cast answers null
					if (hc == null)
						continue; // never bite a bullet: this null TakeDamage was ABORTING the swat commit mid-lane, which is why the lunge played no FX (the smashes had already fired)
					hc.TakeDamage(dmg * Strikes()); // MULTISTRIKE: the rapier re-thrusts

					pg.TryChainLightning(hit); // Baldrun seat: each skewered body may loose a chain

				}

			}

		}

		_atkFlash = shotKit ? 0.08f : 0.12f; // a shooter flashes a shorter draw, never red

	// telegraph SPOKE armature removed 2026-11-08 (user: "remove the temporary attack lines
	// for Baldrun and Mosiah") - the only members that still drew them (weaponKit melee);
	// melee commits now read from their fx ART alone (sweep arc / lunge sliver).

	if (!shotKit)

	{

			// fx art (user 2026-11-01 fix): the art FILLS the swing - the maul arc is authored

			// centred on the thrower so it radiates from the model at the swing's true radius,

			// and the rapier sliver spans the full stab line anchored at the model. Scale is

			// recomputed each beat: reach cards and the size ranks stretch the art too

			if (_meleeFx != null)

			{

				float texW = 128.0f, texH = 128.0f;

				if (_meleeFx.Texture != null)

				{

					texW = (float)_meleeFx.Texture.GetWidth();

					texH = (float)_meleeFx.Texture.GetHeight();

				}

				if (cleaver)

				{

					Vector2 swd = new Vector2((float)System.Math.Cos(facing), (float)System.Math.Sin(facing));
					_meleeFx.GlobalPosition = p + swd * (SWEEP_ART_PUSH * reach); // the crescent rides OUT on the swing: its leading edge sits on the hitbox ring (user 2026-11-09 hand-play), not on his body

					// 2026-11-09 sweep retune (user: "way too big ... does this exactly reflect his attack range
					// or is it offset because of the art"): NOT offset - the box was 2 x reach, so the crescent
					// outer edge already sat on his EffRange (Baldrun 130 px). What made it read as the whole
					// clearing: X and Y divided by DIFFERENT texel counts (102x128 art stretched ~25 pct sideways)
					// and the band curls ~265 deg while the fan it actually bites is only ~149. ONE uniform scale
					// off the taller axis keeps the crescent shape, SWEEP_ART_MUL puts it inside the fan it hurts,
					// and the alpha lets the horde read through it.
					float sm = (float)(SWEEP_ART_MUL * (double)reach / System.Math.Max((double)texW, (double)texH));
					_meleeFx.Scale = new Vector2(sm, sm); // uniform: the art keeps its own proportions
					_meleeFx.Modulate = new Color(1.0f, 1.0f, 1.0f, SWEEP_ART_ALPHA);

				}

				else

				{

					_meleeFx.Modulate = new Color(1.0f, 1.0f, 1.0f, 1.0f); // only the sweep fades: the rapier sliver stays opaque

					_meleeFx.GlobalPosition = p + new Vector2((float)System.Math.Cos(facing), (float)System.Math.Sin(facing)) * (reach * 0.5f); // centred on the stab corridor

					_meleeFx.Scale = new Vector2(reach / texW, (float)stat[StatTags.AREA]); // X spans the thrust, Y rides attack size

				}

				_meleeFx.Rotation = facing;

				_meleeFx.Visible = true;

				_fxT = 0.16f;

			}

		}

	}



	// user 2026-11-01: Brook's dagger ART - a stab sliver from the model down the jab corridor,

	// the same corridor the jab math bites (both jabs fire it; "" art keeps the greybox)

	private void PoseStabFx(Vector2 from, Vector2 aim, float len)

	{

		if (_meleeFx == null || len <= 0.0f)

			return; // greybox stays greybox: nothing painted, nothing decayed

		float texW = 112.0f;

		if (_meleeFx.Texture != null)

			texW = (float)_meleeFx.Texture.GetWidth();

		_meleeFx.GlobalPosition = from + aim * (len * 0.5f); // centred on the stab corridor

		_meleeFx.Rotation = (float)System.Math.Atan2((double)aim.Y, (double)aim.X);

		_meleeFx.Scale = new Vector2(len / texW, 1.0f); // X spans the jab, Y keeps the authored height

		_meleeFx.Visible = true;

		_fxT = 0.16f; // same commit-flash decay clock every kit uses

	}

	private static double angleDiff(double a, double b)

	{

		double t = a - b;

		while (t > System.Math.PI)

			t -= System.Math.PI * 2.0;

		while (t < -System.Math.PI)

			t += System.Math.PI * 2.0;

		return t;

	}



	// fx-feel10: pooled disc art - one Sprite2D per throw slot, built on first use so a greybox
	// Wash (no kit art) simply gets null and the flight still lands its bites.
	private Godot.Sprite2D ShieldArt(int slot)
	{
		if (_shldArt == null || slot < 0 || slot >= _shldArt.Length)
			return null;
		if (_shldArt[slot] == null)
		{
			if (_shldTex == null)
				return null; // no kit texture: flight state only, nothing to draw
			Godot.Sprite2D sx = new Godot.Sprite2D();
			sx.Texture = _shldTex;
			sx.Set("texture_filter", 0);
			sx.Visible = false;
			AddChild(sx); // same parenting as the old single disc: global placement tracks the party
			_shldArt[slot] = sx;
		}
		return _shldArt[slot];
	}

	// fx-feel10: every slot busy (rare: cooldown far below flight time): grow all parallel arrays
	// +4 AT THIS GUARD, copying live state across, so no in-flight disc is ever dropped by growth.
	private void GrowShieldSlots()
	{
		int n = _shldT.Length + 4;
		Godot.Node2D[] t = new Godot.Node2D[n];
		Godot.Vector2[] pv = new Godot.Vector2[n];
		Godot.Node2D[][] hm = new Godot.Node2D[n][];
		int[] hn = new int[n];
		int[] la = new int[n];
		int[] bi = new int[n];
		double[] rl = new double[n];
		float[] fl = new float[n];
		float[] sn = new float[n];
		Godot.Sprite2D[] ar = new Godot.Sprite2D[n];
		for (int q = 0; q < _shldT.Length; q++)
		{
			t[q] = _shldT[q];
			pv[q] = _shldP[q];
			hm[q] = _shldHitM[q];
			hn[q] = _shldHitNA[q];
			la[q] = _shldLeftA[q];
			bi[q] = _shldBitesA[q];
			rl[q] = _shldRollA[q];
			fl[q] = _shldFlownA[q];
			sn[q] = _shldSpinA[q];
			ar[q] = _shldArt[q];
		}
		_shldT = t;
		_shldP = pv;
		_shldHitM = hm;
		_shldHitNA = hn;
		_shldLeftA = la;
		_shldBitesA = bi;
		_shldRollA = rl;
		_shldFlownA = fl;
		_shldSpinA = sn;
		_shldArt = ar;
	}

	// fx-feel10: the campfire beat sweeps in-flight bullets; shield discs are per-member STATE, so
	// the camp ends every live throw here too - nothing keeps flying over the rest beat.
	public void EndAllThrows()
	{
		for (int sk = 0; sk < _shldT.Length; sk++)
		{
			if (_shldT[sk] == null)
				continue;
			_shldT[sk] = null;
			_shldBitesA[sk] = 0; // a swept throw never reports bounds: it never finished
			if (ShieldArt(sk) != null)
				ShieldArt(sk).Visible = false;
		}
	}
	// pause-card targeting: every kit asks ONE picker instead of its own nearest loop.
	// Modes: 0 closest (the default), 1 furthest, 2 highest HP, 3 lowest HP, 4 boss.
	// A mode with no prey in reach falls back to the closest body in reach - the user's
	// 'boss selected but out of range' case; ties prefer the nearer body.
	public int targetMode = 0;
	public float PickPreyD = 1e9f;

	// The pause card pushes the same mode any number of times: only a CHANGE prints.
	public void SetTargetMode(int m)
	{
		if (m == targetMode)
			return;
		targetMode = m;
		GD.Print("[10thAge] " + displayName + " target logic: " + m);
	}

	// The shared prey pick. Candidates are reach-gated INSIDE so 'no prey in this mode'
	// can fall back; PickPreyD answers the chosen body's EDGE distance (1e9f when nothing was
	// found). Flags keep each kit's old rules: wrap = torus delta (the seam-safe pair the
	// melee kits rode), hpGate = also reject dying bodies, laneOnly = the facing-arc gate
	// for lane weapons (bodies under 40 always count, exactly as the loop had it).
		// ROUND 50: the tag accessor behind the ROLE TAG field above. Melee corps per the user (2026-12-12:
		// "currently this would improve Baldrun, Mosiah, Athios, Brook and Wash (as he's basically melee)").
		// Self-fills the @export slot once so the tag stays INVISIBLE truth to tscn overrides: an explicit
		// roleTag line in a scene still wins.
		public bool MeleeRole()
		{
			if (roleTag == "")
				roleTag = (displayName == "Baldrun" || displayName == "Mosiah" || displayName == "Athios" || displayName == "Brook" || displayName == "Wash") ? "melee" : "ranged";
			return roleTag == "melee";
		}

	public Godot.Node2D PickPrey(Game pg, Godot.Collections.Array<Godot.Node2D> enemies,
		Vector2 p, float reach, bool wrap, bool hpGate, bool laneOnly, float facing, float arcEff)
	{
		Godot.Node2D got = _PickFor(targetMode, pg, enemies, p, reach, wrap, hpGate, laneOnly, facing, arcEff, null, 0);
		if (got == null && targetMode != 0)
			got = _PickFor(0, pg, enemies, p, reach, wrap, hpGate, laneOnly, facing, arcEff, null, 0);
		return got;
	}

	// SPLIT BEAMS extra picks: same pause-screen mode as the base lane, minus the bodies another
	// beam already punched (bk[0..s)). The fallback law is the same one PickPrey uses: when the
	// mode has nothing left in reach, closest answers, so the extra lane never idles.
	private Godot.Node2D PickBeamPrey(Game pg, Godot.Collections.Array<Godot.Node2D> enemies,
		Vector2 p, float reach, Godot.Node2D[] bk, int s)
	{
		// laneOnly is false here, so the arc arguments never gate - zeros keep that explicit.
		Godot.Node2D got = _PickFor(targetMode, pg, enemies, p, reach, true, false, false, 0.0f, 0.0f, bk, s);
		if (got == null && targetMode != 0)
			got = _PickFor(0, pg, enemies, p, reach, true, false, false, 0.0f, 0.0f, bk, s);
		return got;
	}

	// One mode's pick; mode 4 only scores bosses, so a horde with no live boss in reach
	// leaves got null and PickPrey falls back to the closest.
	// excl/exclN is the already-punched list Split Beams passes (null, 0 for every other kit):
	// a body another beam already punched can never be punched again, so the extras stay distinct.
	private Godot.Node2D _PickFor(int mode, Game pg, Godot.Collections.Array<Godot.Node2D> enemies,
		Vector2 p, float reach, bool wrap, bool hpGate, bool laneOnly, float facing, float arcEff,
		Godot.Node2D[] excl, int exclN)
	{
		Godot.Node2D got = null;
		float gotD = 1e9f;
		float gotHP = 0.0f;
		for (int i = 0; i < enemies.Count; i++)
		{
			Godot.Node2D n = enemies[i];
			Combatant nc = (Combatant)n;
			if (nc == null || nc.kind == "dead")
				continue;
			if (excl != null)
			{
				bool punched = false;
				for (int q = 0; q < exclN; q++)
					if (excl[q] == n)
						punched = true;
				if (punched)
					continue; // another lane already owns this body
			}
			if (hpGate && nc.hp <= 0.0f)
				continue;
			if (mode == 4 && !(nc is Boss))
				continue;
			Vector2 v = wrap ? pg.WrapDelta(p, n.GlobalPosition) : n.GlobalPosition - p;
			float dd = v.Length() - nc.hitR; // EDGE distance (HITBOX = ART, user 2026-11-12): reach gates the drawn silhouette, so a swing that visually overlaps an ogre targets it instead of aiming at the old core
			if (dd > reach)
				continue;
			if (laneOnly && dd >= 40.0f && System.Math.Abs(angleDiff((float)System.Math.Atan2(v.Y, v.X), facing)) > arcEff)
				continue;
			if (mode == 2)
			{
				if (got == null || nc.hp > gotHP || (nc.hp == gotHP && dd < gotD))
				{
					gotHP = nc.hp;
					gotD = dd;
					got = n;
				}
				continue;
			}
			if (mode == 3)
			{
				if (got == null || nc.hp < gotHP || (nc.hp == gotHP && dd < gotD))
				{
					gotHP = nc.hp;
					gotD = dd;
					got = n;
				}
				continue;
			}
			if (mode == 1)
			{
				if (got == null || dd > gotD)
				{
					gotD = dd;
					got = n;
				}
				continue;
			}
			if (got == null || dd < gotD)
			{
				gotD = dd;
				got = n;
			}
		}
		PickPreyD = (got == null) ? 1e9f : gotD; // answers that body's EDGE distance: every caller gates preyD > reach, so reach means "art within reach" all the way round
		return got;
	}

	// RE-ANCHOR hook: Game.ShiftSubtree moved this body by the wrap step, so the
	// absolute world coords held across frames ride along — a captured prey coord or
	// odometer checkpoint left behind sits one whole period off after the shift.
	public void ShiftWorld(Vector2 d)
	{
		_blastPos += d;
		_lastMovePos += d;
	}
}
