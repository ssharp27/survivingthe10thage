using Godot;

/// <summary>
/// FIELD PICKUPS (user 2026-11-08 idea: "small random pickups, such as a healing orb,
/// an XP magnet, or short damage buffs to help runs"). Rare kill drops - the roll and
/// the drop rail live in Game.cs (PICKUP_CH), the numbers are assistant-picked knobs
/// below (the user dictated the CONCEPT, not the numbers, and picked "pull dropped
/// gems" for the magnet). Three flavours: HEAL ORB (flat fixed heal on the LOWEST-HP
/// standing member WHATEVER who walks over it - user 2026-11-09 retarget; fixed not max-HP-fraction
/// so early runs cannot chain a bar),
/// XP MAGNET (the UpdateGems collection bubble becomes WHOLE-FIELD for MAGNET_T
/// seconds: dropped gems ride the proven 380 px/s vacuum and pay their own XP_PCT
/// math at pickup - the magnet is Stack's puller lane made temporary), RAGE VIAL
/// (battle frenzy riding the Guiding-Light VULNERABLE-mark rail: live enemies take
/// +RAGE_MUL incoming for RAGE_T seconds, max-mark refresh-never-stack, counted at
/// the hit like the crossfire law - no new damage math anywhere).
/// IN-RUN only: the compendium meta law (docs/compendium-seed.md) keeps pickups out
/// of the additive meta pool. Nodes are children of Game and run their own _Process,
/// same discipline as Enemy.cs.
/// </summary>
public partial class Pickup : Godot.Node2D
{
    public int pk = 0; // 0 heal | 1 magnet | 2 rage | 3 gear part (ROUND 8: Hew's Upgrades! weld rides the field)
    private double _life = 0.0;
    public int gearKind = 0; // ROUND 8: pk 3 part kind the Game.CollectGearPart weld applies (ROUND 13 table: 0 hp | 1 attack damage | 2 attack speed | 3 move speed | 4 area | 5 collection range | 6 xp; ROUND 12's 0 dmg | 1 spd | 2 rad | 3 arm | 4 hp | 5 crit | 6 eva | 7 move is superseded)
    private float _bobT = 0.0f;
    Godot.Sprite2D _artNode = null; // ROUND 9: the flavour art node kept live so the pk 3 cog can SPIN
    Godot.ColorRect _orb;
    // 2026-11-08 art pass (user-approved sprites): healing potion / arcane orb / rage flame per flavour;
    // the ColorRect shell stays as the null-safe fallback, same discipline as Enemy.cs
    static Godot.Texture2D _artHeal = null;
    static Godot.Texture2D _artOrb = null;
    static Godot.Texture2D _artRage = null;
    static Godot.Texture2D _artGear = null; // ROUND 8: pk 3 cog (hew_gear.png, the approved weld art)
    static bool _artTried = false;
    static readonly float PICKUP_ART_S = 0.42f; // 40 px art -> ~16 px: a touch over the 12 px shell (assistant pick)
    // assistant-picked knobs (hand-test retunes)
    static readonly float HEAL_AMT = 15.0f; // flat hp on the LOWEST-HP standing member (user 2026-11-09 retarget; amount an assistant pick)
    static readonly float MAGNET_T = 6.0f; // whole-field gem vacuum window (assistant pick)
    static readonly double RAGE_MUL = 0.2; // +20% incoming on LIVE enemies (assistant pick)
    static readonly double RAGE_T = 8.0; // frenzy window (assistant pick)
    static readonly double LIFE_D = 18.0; // field lifetime: grabbing it is a choice, not free (assistant pick)
    static readonly float PICK_R = 18.0f; // walk-over collection radius (assistant pick)

    public void InitVisuals()
    {
        _orb = new Godot.ColorRect();
        _orb.Size = new Vector2(12.0f, 12.0f);
        _orb.Position = -_orb.Size * 0.5f;
        _orb.Color = pk == 0 ? new Color(0.25f, 0.85f, 0.35f) // heal orb green
                       : pk == 1 ? new Color(0.95f, 0.75f, 0.25f) // magnet gold
                       : pk == 3 ? new Color(0.55f, 0.55f, 0.58f) // gear cog iron grey (ROUND 8)
                       : new Color(0.90f, 0.20f, 0.20f); // rage vial red
        if (!_artTried)
        {
            _artTried = true;
            _artHeal = GD.Load("res://art/pickups/potion.png") as Godot.Texture2D; // red flask (user swapped the heart concept)
            _artOrb = GD.Load("res://art/pickups/orb.png") as Godot.Texture2D;
            _artRage = GD.Load("res://art/pickups/rage_flame.png") as Godot.Texture2D;
            _artGear = GD.Load("res://art/fx/hew_gear.png") as Godot.Texture2D; // ROUND 8: field cogs wear the weld's own cog art
        }
        Godot.Texture2D atx = pk == 0 ? _artHeal : pk == 1 ? _artOrb : pk == 3 ? _artGear : _artRage;
        if (atx != null)
        {
            Godot.Sprite2D asp = new Godot.Sprite2D();
            asp.Set("texture_filter", 0); // NEAREST like the other art lanes
            asp.Texture = atx;
            asp.Scale = new Vector2(PICKUP_ART_S, PICKUP_ART_S);
            asp.Position = new Vector2(6.0f - (float)atx.GetWidth() * PICKUP_ART_S * 0.5f, 6.0f - (float)atx.GetHeight() * PICKUP_ART_S * 0.5f);
            _orb.AddChild(asp);
            _artNode = asp; // ROUND 9: keep the live art node - the gear cog spins on it
            _orb.Color = new Color(0.0f, 0.0f, 0.0f, 0.0f); // art rides: the flavour shell stops drawing
        }
        AddChild(_orb);
        _life = LIFE_D;
    }

    Godot.Vector2 _dbgLawWas = new Godot.Vector2(); // TEMP-FOLD: this drop's coord before the fold
    int _dbgStill = 0; // TEMP-FOLD: frames this drop sat still while on frame
    int _dbgOff = 0;   // TEMP-FOLD: frames this drop sat off frame
    int _dbgSnapN = 0; // TEMP-FOLD: fold-snap prints already spent on this drop
    float _dbgPX = 0.0f; // TEMP-FOLD: last frame X
    float _dbgPY = 0.0f; // TEMP-FOLD: last frame Y
    public override void _Process(double d)
    {
        float delta = (float)d;
        Game g = GetParent() as Game;
        if (g == null)
            return;
        if (_orb == null)
            InitVisuals(); // lazy like Enemy.cs: the node self-inits on its first frame
        _dbgLawWas = GlobalPosition; // TEMP-FOLD: the fold's before coord
        GlobalPosition = g.WrapNearCamera(GlobalPosition); // fold like the gems do
        if (g.GetWorldPause())
            return; // picker / join-banner pause: the field clock holds still, same as the horde
        if (g.DbgXpOn()) // TEMP-FOLD
        { // TEMP-FOLD
        	Godot.Vector2 q = GlobalPosition; // TEMP-FOLD
        	Godot.Vector2 snap = q - _dbgLawWas; // TEMP-FOLD: what the wrap law did to it THIS frame
        	if (snap.X != 0.0f || snap.Y != 0.0f) // TEMP-FOLD
        	{ // TEMP-FOLD
        		_dbgSnapN++; // TEMP-FOLD
        		if (_dbgSnapN <= 2 && g.DbgPrintOk()) // TEMP-FOLD
        			GD.Print("[10thAge] TEMP-FOLD drop pk", pk, "fold snap", snap.X, snap.Y, "-> landed", (int)q.X, (int)q.Y); // TEMP-FOLD
        	} // TEMP-FOLD
        	Godot.Vector2 cam = g.DbgCam(); // TEMP-FOLD
        	Godot.Vector2 half = g.DbgVisHalf(); // TEMP-FOLD
        	bool onFrame = System.Math.Abs(q.X - cam.X) <= half.X + 32.0 && System.Math.Abs(q.Y - cam.Y) <= half.Y + 32.0; // TEMP-FOLD
        	if (onFrame && System.Math.Abs(q.X - _dbgPX) + System.Math.Abs(q.Y - _dbgPY) < 0.12) // TEMP-FOLD
        		_dbgStill++; // TEMP-FOLD
        	else // TEMP-FOLD
        		_dbgStill = 0; // TEMP-FOLD
        	if (!onFrame) // TEMP-FOLD
        		_dbgOff++; // TEMP-FOLD
        	else // TEMP-FOLD
        		_dbgOff = 0; // TEMP-FOLD
        	if ((_dbgStill == 120 || _dbgStill == 420) && g.DbgPrintOk()) // TEMP-FOLD
        		GD.Print("[10thAge] TEMP-FOLD drop pk", pk, "sat still on frame", _dbgStill, "frames at", (int)q.X, (int)q.Y, "cam", (int)cam.X, (int)cam.Y); // TEMP-FOLD
        	if (_dbgOff == 300 && g.DbgPrintOk()) // TEMP-FOLD
        		GD.Print("[10thAge] TEMP-FOLD drop pk", pk, "parked off frame", _dbgOff, "frames at", (int)q.X, (int)q.Y, "cam", (int)cam.X, (int)cam.Y); // TEMP-FOLD
        	_dbgPX = q.X; // TEMP-FOLD
        	_dbgPY = q.Y; // TEMP-FOLD
        } // TEMP-FOLD
        _bobT += delta;
        if (_orb != null)
            _orb.Position = new Vector2(-6.0f, -6.0f - 4.0f * (float)System.Math.Sin((double)_bobT * 5.0f)); // 4 px hover (assistant pick)
        if (pk == 3 && _artNode != null)
            _artNode.Rotation = (float)_bobT * 1.9f; // ROUND 9 (user: "just spin around would be a good effect"): the field cog turns ~0.3 rev/s on the same hover clock that drives the bob, so it reads ALIVE - full colour, no fade, and it never expires
        if (pk != 3)
            _life -= delta; // ROUND 8: cogs do NOT expire - a part waits until someone claims it
        if (pk != 3 && _life <= 0.0)
        {
            QueueFree(); // nobody grabbed it in time: it dims out
            return;
        }
        PartyMember m = g.NearestMember(GlobalPosition);
        // ROUND 13 SINGLE-OWNER LAW (user hand-play 2026-11-25: "When Martha absorbs pickups of any type,
        // if the player is between Martha and the pickups, they will kind of hover/magnetise between both
        // and not be collected"): she is no member, so the round-8 census could never reach her, and her
        // own contact weld in UpdateMartha was a SECOND route the member stream kept yanking the body
        // against - the stall the user saw. She now rides THIS census through two Game.cs accessors, and
        // the CLOSER claimant owns BOTH the stream and the 18 px walk-over gate: one body, one stream,
        // exactly the law UpdateGems runs the gem rail with (the gems stopped hovering the same way).
        Godot.Node2D mh = g.MarthaForRide(); // her standing seat: null off-field / downed / mid-knock
        if (m != null && (!m.joined || m.downed || m.eliminated))
            m = null; // belt-and-braces like the round-8 gate: NearestMember already filters these
        if (m == null && mh == null)
            return; // no bubble from fallen / stranded bodies, same census as the gem rail
        // PICKUP RIDE LAW (user 2026-11-12 hand-play: "The health, damage and magnet pickups should be drawn
        // to the player/party members just like XP is"): all four flavours mirror the gem magnet law EXACTLY
        // (same 110 x COLLECTION_RANGE x elixir x LeaderCollectMul bubble) and ride the SAME 380 px/s gem-stream
        // speed. The PICK_R walk-over gate on the owner still owns the collect - the ride only ferries the
        // body, nothing new decides who grabs it. ROUND 13: the owner is the closer of the two claimants.
        float md = 1e30f;
        if (m != null)
            md = g.WrapDelta(GlobalPosition, m.GlobalPosition).Length();
        float hd = 1e30f;
        if (mh != null)
            hd = g.WrapDelta(GlobalPosition, mh.GlobalPosition).Length();
        if (hd < md)
        {
            // she claims (strictly closer): her bubble is the SAME accessor UpdateGems asks for the gem lane
            float mb = g.MarthaCollectBubble();
            if (hd < mb)
            {
                Vector2 pull = g.WrapDelta(GlobalPosition, mh.GlobalPosition);
                float step = 380.0f * delta; // the gem-stream speed
                if (hd < step)
                    GlobalPosition = mh.GlobalPosition; // snap on final approach: no jitter orbit at her feet
                else
                    GlobalPosition = g.WrapNearCamera(GlobalPosition + pull.Normalized() * step); // fold like the gems do
            }
            if (g.WrapDelta(GlobalPosition, mh.GlobalPosition).Length() > PICK_R)
                return; // her walk-over gate: the same 18 px band her weld bite rides
        }
        else
        {
            // the member owns (m is non-null here: both-empty returned above, she claimed otherwise)
            Vector2 pull = g.WrapDelta(GlobalPosition, m.GlobalPosition); // wrapped: toward the nearest standing member, like the distance gate below
            float pd = pull.Length();
            float bubble = 110.0f * (float)m.stat[StatTags.COLLECTION_RANGE] * (m.elixMagT > 0.0 ? 1.10f : 1.0f) * (float)g.LeaderCollectMul(); // gem rail math, copied not rederived
            if (pd < bubble)
            {
                float step = 380.0f * delta; // the gem-stream speed
                if (pd < step)
                    GlobalPosition = m.GlobalPosition; // snap on final approach: no jitter orbit at the feet
                else
                    GlobalPosition = g.WrapNearCamera(GlobalPosition + pull.Normalized() * step); // fold like the gems do
            }
            if (g.WrapDelta(GlobalPosition, m.GlobalPosition).Length() > PICK_R)
                return;
        }
        // walk-over collect: the closest standing member grabs it
        if (pk == 0)
        {
            // HEAL RETARGET (user 2026-11-09): "fix health pickups to heal the lowest HP
            // party member regardless of who picks it up". The WALK-OVER grab stays nearest
            // (that is what collecting IS), but the heal lands on the most-wounded standing
            // body - the picker no longer owns the potion.
            PartyMember w = g.LowestHpMember();
            if (w == null)
                w = m; // safety net: the picker itself is standing, so the census never comes up empty
            if (w != null)
            {
                w.hp += HEAL_AMT;
                if (w.hp > w.EffMaxHp())
                    w.hp = (float)w.EffMaxHp(); // clamp at own cap like every other heal lane
                GD.Print("[10thAge] (pickup) heal orb: +15 hp on " + w.displayName + " (lowest hp)");
                g.SpawnHealFx(w.GlobalPosition); // FX: a brief bunch of green crosses floats up over the healed body (user 2026-12-03)
            }
            // ROUND 13: the net can now come up EMPTY - Martha may own the walk-over and she is
            // no member, so with no standing member on the field the orb is still grabbed, there
            // is just nothing in the census to drink it.
        }
        else if (pk == 1)
        {
            g._magnetT = MAGNET_T; // UpdateGems reads this clock: bubble becomes whole-field
            GD.Print("[10thAge] (pickup) xp magnet: whole-field gem vacuum for 6 s");
        }
        else if (pk == 3)
        {
            g.CollectGearPart(gearKind, GlobalPosition); // ROUND 8: the ground half of Hew's Upgrades! weld - the shared math prints the part read
        }
        else
        {
            int marked = 0;
            foreach (Godot.Node2D n in g.GetEnemies())
            {
                Combatant nc = (Combatant)n;
                if (nc == null || nc.kind == "dead" || nc.hp <= 0.0)
                    continue; // the SAME live census CinderBurst uses: dead registry entries stay inert
                nc.Vulnerable(RAGE_MUL, RAGE_T); // the guiding-light mark rail: max-mark, refresh-never-stack
                marked++;
            }
            g.FrenzyParty(RAGE_T); // FX: each standing body parks its anger mark top-left for the SAME window (visual-only)
            GD.Print("[10thAge] (pickup) rage vial: " + marked + " live enemies +20% incoming for 8 s");
        }
        QueueFree();
    }
}
