extends CanvasLayer
class_name CampfireScreen
# Signals wired into Game.cs by the developer (see ui/INTEGRATION.md).
# rest_chosen carries "short" or "long".
signal rest_chosen(rest_type: String)
signal cancelled
# ROUND 21 (user hand-play 2026-11-29: "the camp screen doesn't need the targeting logic so
# we can remove that to save space"): the plate carries no target chips, no LEADER tag and
# no class-weapon line, so Campfire.gd declares NO target_changed at all. Target logic keeps
# its single home, the pause card, whose chips feed Game.cs' _OnPauseTarget route.
# ROUND 22 (user hand-play 2026-11-29, second sitting: "Literally everything in the pause
# menu is perfect. I just wanted it copying, the target logic removing, and have the two
# rest buttons at the bottom for the camp menu"): the old camp plate was a RE-IMPLEMENTATION
# that drifted - its own hp track, hp text, condition and picks rails squatted at the bottom
# of every plate (the user: "the bar + 80/80 hp + READY + no picks yet shouldn't be there"),
# and the round-21 space join of the stats block is the "text appears to be all on one line"
# complaint. The plate is now PauseMenu.gd's _paint_one PORTED VERBATIM minus the target
# logic, geometry included: the pause's big rule is rows == 1 and the camp never lays more
# than 5 slots, so the camp plate is ALWAYS the pause's big row - art 150, plate height 620,
# stats band 46, gap 16 (the tscn's 18 rides a GD theme override, scene untouched), clamp
# [170,300]. Upgrades ride the HOVER POP-UP the pause's _hover_update paints. The ask now
# carries a CONFIRM button - "Add 'Confirm' below it and use that as the confirmation for
# which rest to take instead of clicking the desired rest twice".
# ---------- grimoire palette (parchment / ink / gold / blood / sage) ----------
var PAPER = Color(0.957, 0.929, 0.847, 1)
var INK = Color(0.21, 0.17, 0.12, 1)
var MUTED = Color(0.52, 0.44, 0.33, 1)
var GOLD = Color(0.83, 0.64, 0.24, 1)
var SAGE = Color(0.44, 0.58, 0.40, 1)
var BLOOD = Color(0.70, 0.26, 0.26, 1)
var AMBER = Color(0.82, 0.58, 0.20, 1)
var GREY = Color(0.62, 0.62, 0.62, 1)
var BAR_BG = Color(0.78, 0.70, 0.58, 1)
# ---------- data bound by Game.cs at integration time ----------
# 2026-10-20 oracle: Array[Dictionary] made Game.cs' Set("party_data", ...) SILENTLY
# no-op (Godot.Collections.Array is an untyped variant; typed setter rejects it, no
# error line), so every run's campfire painted the _seed_demo() placeholders instead
# - the "Mosiah always DOWN / 0-120 hp" bug was the demo data. Untyped lands.
@export var party_data: Array = []
@export var stage_name: String = "Tanurial Forest"
# ROUND 19 (user hand-play: "it doesn't pause anymore"): Game.cs' ShowCampfire now
# arms GetTree().Paused for the whole camp beat, so Game._process freezes and its
# timeout branch can never tick while the camp is up. The pilot valve therefore
# rides the CARD, which keeps processing through the pause (PROCESS_MODE_ALWAYS).
@export var pilot_timeout: float = 0.0
@onready var grid: GridContainer = $Frame/Contents/RosterRow/PartyGrid
@onready var btn_short: Button = $Frame/Contents/RestRow/ShortCard/ShortRest
@onready var btn_long: Button = $Frame/Contents/RestRow/LongCard/LongRest
# ROUND 19 (user hand-play, seven complaints at once): the header block, the
# "choose your rest" label, the two rule chips, the hint line and the COMMIT TO
# THE EMBERS button are all GONE - a click on a rest card is the choice, and the
# popup just above the two cards is the gate. Only the popup refs stay.
@onready var popup: PanelContainer = $Frame/Contents/AskRow/Popup
@onready var popup_body: Label = $Frame/Contents/AskRow/Popup/PopupBody
var _selection: int = 0
# ROUND 21 (user hand-play 2026-11-29: "the camp screen doesn't need the targeting logic so
# we can remove that to save space"): the plate carries no target chips, so the chip
# registries (MODE_LABEL, col_mode, mode_buttons) and the pause-card rows that fed them are
# gone. The ONE registry that stays is the plate's claim on its body's ROSTER idx - Game.cs'
# key, never the column slot (the user's round-13 law: a plate must speak its OWN body,
# because column slots shift when a body joins or leaves mid-run). The seat valve reads
# col_idx to prove that binding even with no chips on the plate.
var col_idx: Array = []
var _cards: Array[Panel] = []
var _sb_normal: StyleBoxFlat
var _sb_selected: StyleBoxFlat
# ROUND 22 members: the pause hover pop-up's rail (upgrade texts per plate slot, read
# by _hover_update exactly as PauseMenu.gd's does) and the ask's Confirm button.
var upgrade_texts: Array = []
var tooltip: PanelContainer = null
var tooltip_lbl: Label = null
var confirm_btn: Button = null
# plate height: the pause's big-row 620, clamped to the measured band on paint
var _plate_h: float = 426.0
# the pilot clock: seconds the card has been up, counted even while the tree is
# paused, because this node is PROCESS_MODE_ALWAYS
var _open_t: float = -1.0
# ENTER echo guard: a held key fires repeated pressed events mid-hold, and a second
# answer would commit twice
var _enter_down: bool = false
# the roster column width, sized from the viewport on every paint pass
var _cell_w: float = 0.0
# The ask's own up/down state. A Panel in a flow row cannot hide() without lifting
# the rest cards, so the ask is gated by modulate.a instead - and alpha 0 does NOT
# stop a Control from taking clicks, so the ask is pinned non-pickable for good (see
# _popup_fade). This flag is what the click router asks, so keep it exactly in step
# with _popup_fade.
var _popup_on: bool = false
# the grid width the last paint measured, so a re-fit runs only when layout really
# moved (rebuilding five plates every frame is heavy)
var _grid_w: float = -1.0

func _ready() -> void:
	set_process_input(true)
	# ROUND 19: the CAMP itself pauses the tree now (Game.cs ShowCampfire arms
	# GetTree().Paused for the whole beat), so the card must stay live through it:
	# ALWAYS keeps this node (and the whole UI subtree below it, children inherit)
	# processing + taking mouse clicks during pause, and keeps this node's _input
	# firing (human-test bug: SPACE/click died the moment the rest paused the tree).
	# NOTE: 4.7 has NO Control.pause_picking property - assigning it throws and
	# aborts _ready, which half-builds the whole card. process_mode is the knob.
	set_process_mode(Node.PROCESS_MODE_ALWAYS)
	if party_data.size() == 0:
		_seed_demo()
	_sb_normal = _stylebox_button(Color(0.20, 0.18, 0.15, 0.94), Color(0.42, 0.34, 0.22, 1))
	_sb_selected = _stylebox_button(Color(0.28, 0.24, 0.19, 0.96), Color(0.83, 0.64, 0.24, 1))
	# ROUND 19 (user hand-play: the header block, the rule chips, the hint line and
	# the COMMIT TO THE EMBERS button are gone): nothing else repaints the ask, so it
	# owns its plate and body here. The ask is a flow slot just above the two rest
	# cards, never a modal, so its alpha is the whole gate: hide() would lift the rest
	# cards up 118 px the moment the question appeared, so the slot stays reserved and
	# only modulate.a changes (the ask is pinned non-pickable in _popup_fade, so an
	# invisible ask can never swallow or answer a click).
	popup.add_theme_stylebox_override("panel", _sb_popup())
	popup_body.autowrap_mode = 2 # enum slot: AUTOWRAP_WORD_SMART (4.7 rejects the bare name)
	popup_body.text = ""
	# ROUND 22 confirm gate: "Add 'Confirm' below it and use that as the confirmation for
	# which rest to take instead of clicking the desired rest twice". The button lives on
	# the POPUP panel, so it rides the ask's own fade: while the ask is showing it is pickable
	# and its click commits; while the ask is away it is pinned non-pickable in _popup_fade
	# (the round-19 law: an invisible panel must never swallow or answer a click). The
	# ENTER-on-the-ask answer stays as the keyboard path.
	confirm_btn = Button.new()
	confirm_btn.name = "Confirm"
	confirm_btn.mouse_filter = 1 # MOUSE_FILTER_PASS
	confirm_btn.add_theme_stylebox_override("normal", _sb_normal)
	confirm_btn.add_theme_stylebox_override("hover", _sb_selected)
	confirm_btn.add_theme_stylebox_override("pressed", _sb_selected)
	confirm_btn.focus_mode = 0 # never steals the keyboard focus
	# ROUND 22 FOLLOW-UP (hand-play: the plate STILL covered the ask line; the seat's TEMP
	# geo print proved the why - popup=(880,110) yet btn_size=(876,106) at popup+2): PanelContainer
	# is a CONTAINER in 4.7, so it reclaims every child to its own content rect and anchors/offsets
	# on a popup child never survive, whatever they say. The plate now rides the ROOT canvaslayer
	# exactly like the hover tooltip below (root-child law: added after the Frame, no nested
	# layer buries it), fitted to the popup's GLOBAL rect by _place_confirm every frame.
	confirm_btn.text = "Confirm"
	# 4.7 has no h_align (or any text-alignment) property on Button: centring comes from
	# the placement helper, never from a Button property.
	# ROUND 22 hover pop-up: the pause's _hover_update paints the upgrades ABOVE the
	# hovered plate - pause law, the pop-up is a child of the ROOT canvaslayer added AFTER
	# the Frame so it paints over the plates and no nested layer can bury it.
	tooltip = PanelContainer.new()
	tooltip.name = "UpgradeTip"
	tooltip.visible = false
	tooltip.mouse_filter = 1 # MOUSE_FILTER_PASS: registers the hit, clicks fall through
	tooltip.add_theme_stylebox_override("panel", _stylebox_card())
	add_child(tooltip)
	tooltip_lbl = Label.new()
	tooltip_lbl.name = "TipText"
	tooltip_lbl.autowrap_mode = 2 # enum slot: AUTOWRAP_WORD_SMART
	tooltip_lbl.add_theme_color_override("font_color", PAPER)
	tooltip_lbl.mouse_filter = 1 # the child Label must not swallow hits either
	tooltip_lbl.scale = Vector2(0.8, 0.8)
	tooltip_lbl.position = Vector2(10.0, 8.0)
	tooltip.add_child(tooltip_lbl)
	# the Confirm plate joins the root AFTER the Frame (and after the tooltip, so a hover
	# pop-up never buries the gate): popup children get reclaimed by the PanelContainer's
	# container layout, the root canvaslayer does not.
	add_child(confirm_btn)
	_popup_reset()
	_build()
	_select(0)
# ROUND 19: the ask is NOT free-standing. Clicking a rest card is the choice and the
# card just above the two rest cards asks; a SECOND click on that SAME card (or
# ENTER) commits, ESC steps back. The decision happens on mouse-DOWN (_pick_rest in
# _input), never on the Button's pressed event: deciding on release lets one click
# arm the ask and instantly read as the click that confirms it, so the question would
# appear and answer in the same motion. The Button signal stays only to restate the
# selection, and _ready's _select(0) above must not raise the ask - only _popup_ask
# ever does.
	btn_short.pressed.connect(_on_rest_pressed)
	btn_long.pressed.connect(_on_rest_pressed)
	_open_t = Time.get_unix_time_from_system() # the pilot clock counts THIS node through the tree pause
	# Bar widths depend on settled layout; refresh once the tree has laid out.
	call_deferred("_refresh_bars")
func _refresh_bars() -> void:
	# ROUND 19 (user hand-play: "it doesn't show the party members like it does on
	# the pause screen. It's still the old layout"): the roster used to be ONE 880 px
	# strip per member and the GridContainer still had columns = 1 with every strip
	# stretched vertically, so the party stacked as whole-frame bars instead of the
	# pause card's grid of plates. The plate width now rides the VIEWPORT exactly as
	# PauseMenu.gd measures its columns (clamped, so a 1280 window never loses the
	# click targets and a huge window never gets bloated plates) - the camp's own
	# frame is what bounds it, since the pause card's 1160 px shell does not exist
	# here. 5 plates, the tscn's 18 px h_separation, one grid row.
	# 2026-10-20 guard kept: before layout the measured width reads 0, and a 0 min
	# width collapsed the GridContainer columns to a sliver so every label painted
	# over the next card; the tscn's own 880 px band is the fallback.
	# ROUND 22: the sizing formula is PauseMenu.gd's _paint_columns VERBATIM - the user
	# asked "get the dimensions of the frame from the pause screen and apply them to the
	# character cards", so avail = viewport minus the pause's 96 px side gutters, cell =
	# (avail - (wide-1) * gap) / wide clamped [170,300]. The camp grid rides the pause's
	# 16 px gap, not the tscn's 18: the scene file stays untouched and the theme override
	# carries it, so both menus read the same plate width in the same window.
		var gw: float = grid.size.x
		if gw <= 0.0:
			gw = 880.0
		if abs(gw - _grid_w) > 0.5:
			_grid_w = gw
			grid.add_theme_constant_override("h_separation", 16) # pause gap; overrides the tscn's 18
			# the roster grid is a Control, so read the window THROUGH it: the same call
			# the pause uses for its column maths, so both menus agree in one window
			# (the script root is a CanvasLayer, which has no viewport of its own)
			var vp: Vector2 = grid.get_viewport_rect().size
			var avail: float = vp.x - 96.0 - float(5 - 1) * 16.0
			var want: float = avail / 5.0
			if want > 300.0:
				want = 300.0 # pause's own clamp: a huge window never gets bloated plates
			if want < 170.0:
				want = 170.0 # pause's floor: the plates stay usable in a small window
			_cell_w = want
			# ROUND 22 plate height: the pause's big row pins 620 px (its rows == 1 pass), and
			# the camp never lays out more than 5 slots, so this is always the big row. In
			# a shorter window the already-laid-out band (grid.size.y, measured after the
			# deferred layout) clamps it, so a plate can never climb over the ask + rest rows
			# (the never-climb law, round 20). The content floor of 262 px (art 150 + name
			# 26 + stats 46 + two 8 px separations + margins) keeps an empty slot from
			# collapsing the row.
			_plate_h = 620.0
			var gh_band: float = grid.size.y
			if gh_band > 1.0 and gh_band < 620.0:
				_plate_h = gh_band
			if _plate_h < 262.0:
				_plate_h = 262.0
			# one rebuild per real layout change: rebuilding five plates every frame is heavy
			_build()
		for i in range(_cards.size()):
			# user 2026-10-20: empty slots must not paint at all; visibility is re-derived
			# from party_data on every refresh, so a member arriving later shows up (the
			# card stays in the tree so grid positions never shift)
			# user 2026-11-02 (user): hide "away" (never recruited) cards TOO - Game.cs sends
			# the FULL roster with state "away" for unrecruited PCs, and even the dim "not
			# recruited yet" strips spoiled which characters existed to find mid-run. HIDE
			# (never remove) keeps grid slots fixed; re-deriving per refresh means a member
			# who joins at THIS camp shows up on the next paint.
			var shown: bool = i < party_data.size()
			if not shown:
				_cards[i].visible = false
				continue
			# 2026-10-20: full re-render per refresh, not just the bar: after a cancel Game.cs
			# re-Sets party_data on the SAME node (no _ready re-run), so stale labels would
			# linger if the party changed during the camp beat.
			_populate_card(_cards[i], party_data[i])
			_cards[i].visible = str(party_data[i].get("state", "")) != "away"
func _seed_demo() -> void:
	party_data = [
		{"name": "Baldrun", "klass": "Rune Knight", "weapon": "Maul", "hp": 58, "max_hp": 150, "state": "up", "leader": true},
		{"name": "Mosiah", "klass": "Bard", "weapon": "Rapier", "hp": 0, "max_hp": 120, "state": "down", "leader": false},
	]
func _build() -> void:
	for c in _cards:
		c.queue_free()
	_cards.clear()
	# the plate->roster claim rides _cards order, so a rebuild forgets the old plates together
	# or col_idx drifts onto the new buttons: _refresh_bars re-runs _build whenever the real
	# grid width differs from the tscn seed (the round-19 rebuild trap). ROUND 21: the chip
	# registries (col_mode, mode_buttons) went with the chips, so only the claim clears.
	# ROUND 22: the hover rail rides the same claim, so its text list clears with it.
	col_idx.clear()
	upgrade_texts.clear()
	var slots: int = 5 # 2026-11-02: a run is only ever 1 leader + 4 party = 5 bodies, so the card keeps 5 slots — the FULL 9-entry roster still arrives from Game.cs, and unrecruited members ("away") are HIDDEN, not given slots
	for i in range(slots):
		var card: Panel = _make_card()
		grid.add_child(card)
		_cards.append(card)
		if i < party_data.size():
			_populate_card(card, party_data[i])
		else:
			_populate_empty(card)
func _make_card() -> Panel:
	# ROUND 19 (user hand-play: "it doesn't show the party members like it does on
	# the pause screen. It's still the old layout"): the old strip laid 8 nodes across
	# ONE HBox inside an 880 px panel - a name, a bar, a class line - which read as a
	# spreadsheet row, nothing like the pause card. Clone the pause card's anatomy
	# (PauseMenu.gd _paint_one): a PLATE per member with ONE VBox "Body" that STACKS
	# the rows (a PanelContainer lays its direct children in a ROW, which is why the
	# stack needs a body). The rows carry size_flags_horizontal = 3 and a HEIGHT-only
	# min size, so the only width in play is _cell_w on the plate and a hidden row
	# cannot collapse the column. The camp's own frame decides that width.
	# ROUND 20 (user mockup: "copy the majority of it from the pause menu code, and keep
	# the code for the rest buttons"): Game.cs' CampCard() sends the pause card's rails,
	# so the plate carries the painted mini and the live IN-RUN STATS block, and keeps its
	# OWN hp bar, hp text, condition, picks and rest rails. ROUND 21 then took the chips,
	# the LEADER tag and the class-weapon line off the plate (see the note below).
		var card: Panel = Panel.new()
		card.name = "MemberCard"
		# ROUND 22 (user: "Can you get the dimensions of the frame from the pause screen
		# and apply them to the character cards for the camp?"): the plate IS the pause
		# card's rows - PauseMenu.gd's _paint_one big-row geometry verbatim with the target
		# logic removed. One row of members is always true here (the grid carries five slots
		# and the pause's own big = rows == 1 pass is the camp's pass ALWAYS), so: art 150,
		# stats band 46 at 0.8 scale, and _refresh_bars pins the plate at the pause's 620
		# clamped to the measured band (262 px content floor: art 150 + name 26 + stats 46
		# + two 8 px separations + margins), so the row height never feeds back through the
		# labels and the plate can never climb over the ask + rest rows.
		# ROUND 22 rail cut (user: the bar + hp text + READY + "no picks yet" rails at the
		# plate bottoms "shouldn't be there"): the plate carries NO hp track, hp text,
		# condition or picks row - the pause shows upgrades on the HOVER pop-up instead, and
		# the picks ink never lives on the plate again, so round 21's line cap and space-joined
		# stats paragraph are gone: the stats block keeps the pause's line-per-row shape,
		# which is what "the text appears to be all on one line" was - the join, not the wrap.
		# The pause's own stats block is what its 620 px plate holds, so no ink can run past
		# a plate the pause itself would hold.
		card.custom_minimum_size = Vector2(_cell_w, _plate_h)
		card.add_theme_stylebox_override("panel", _stylebox_card())
		var body: VBoxContainer = VBoxContainer.new()
		body.name = "Body"
		body.add_theme_constant_override("separation", 8)
		card.add_child(body)
		var pad: float = _cell_w - 28.0
		# ---------- painted mini (the pause card's art row) ----------
		# copied from PauseMenu.gd _paint_one. The TextureRect ALWAYS exists (unlike the pause
		# card, which builds one only when the art loads) because Game.cs re-Sends party_data
		# every frame the camp is up: _populate_card re-points the same node, and a mini whose
		# png is missing stays hidden instead of collapsing the column - the pause card's law:
		# a kit without art still shows its column.
		# EXPAND_IGNORE_SIZE + STRETCH_KEEP_ASPECT_CENTERED: the mini draws INSIDE its slot, so
		# a tall sprite cannot push the rows below it out of the plate (the never-climb law).
		var art_tr: TextureRect = TextureRect.new()
		art_tr.name = "Art"
		art_tr.custom_minimum_size = Vector2(150.0, 150.0)
		# ROUND 22: the pause sizes art by its big pass (rows == 1, 150 px) vs a compact
		# pass (96 px) for multi-row strips; the camp grid is always ONE row, so the pause's
		# big pass is ALWAYS the camp's pass and the mini box is the pause's 150 px.
		art_tr.size_flags_horizontal = 4 # CENTER_CONTAINER: the mini sits centred in the column
		art_tr.expand_mode = TextureRect.EXPAND_IGNORE_SIZE
		art_tr.stretch_mode = TextureRect.STRETCH_KEEP_ASPECT_CENTERED
		art_tr.visible = false # populate re-shows it only for a body whose art actually loaded
		body.add_child(art_tr)
		# ---------- name ----------
		var name_l: Label = Label.new()
		name_l.name = "Name"
		name_l.custom_minimum_size = Vector2(pad, 26.0)
		name_l.size_flags_horizontal = 3
		name_l.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
		name_l.autowrap_mode = 2 # enum slot: AUTOWRAP_WORD_SMART (4.7 rejects the bare name)
		name_l.add_theme_color_override("font_color", PAPER)
		body.add_child(name_l)
		# ROUND 21 (user hand-play 2026-11-29: "the camp screen doesn't need the targeting
		# logic so we can remove that to save space"): the LEADER tag, the class-weapon line
		# and the pause card's five target chips are GONE from the camp plate. The chips were
		# also the mouse-over the user saw painting in the empty bottom band: with no chips
		# on the plate there is nothing left to repaint there, and target logic keeps its
		# single home, the pause card (PauseMenu.gd -> Game.cs' _OnPauseTarget).
		# a slot only learns its roster idx at populate time, so it holds -1 (answers nobody)
		# until Game.cs says who lives here
		# upgrade_texts parallels _cards/col_idx: the hover rail reads it by SLOT,
		# and populate feeds it from the pause's upgrade_block (Round 22 law: the camp
		# follows the pause's upgrades, shown on hover, never painted on the plate).
		col_idx.append(-1)
		upgrade_texts.append("")
		# ---------- in-run STATS: the pause card's live block ----------
		# one Label holding newline-joined rows in the pause card's exact _stat_line format, because
		# the user wants the campfire to read the same numbers the pause shows. 4.7 autowrap
		# alone does not constrain a Label (round 19), and the numeric 2 is the only accepted
		# spelling of AUTOWRAP_WORD_SMART here.
		# hidden until populate says the numbers are live: an all-default block would lie about
		# a body nobody recruited (round 19 law: never print stats the card cannot vouch for).
		var stats_l: Label = Label.new()
		stats_l.name = "InRunStats"
		stats_l.custom_minimum_size = Vector2(pad, 46.0)
		stats_l.size_flags_horizontal = 3
		stats_l.autowrap_mode = 2 # enum slot: AUTOWRAP_WORD_SMART
		stats_l.add_theme_color_override("font_color", MUTED)
		# pause's own read: MUTED ink + 0.8 scale, so the camp's numbers sit in the same ink
		# weight as the pause columns and never compete with the name line
		stats_l.scale = Vector2(0.8, 0.8)
		stats_l.visible = false
		body.add_child(stats_l)
		# ---------- ROUND 22 rail cut: the plate is the pause plate, VERBATIM ----------
		# (user: "get the dimensions of the frame from the pause screen and apply them to
		# the character cards"; the bar + "80/80 hp" + READY + picks rails at the plate
		# bottoms "shouldn't be there"). The pause's column carries ONLY name, art, stats
		# - the hp track, hp text, condition and picks rows are gone, and upgrades ride
		# the hover pop-up the pause paints instead.
		return card
func _stylebox_card() -> StyleBoxFlat:
	# ROUND 19: the pause card's column plate (PauseMenu.gd _sb_column) is what the
	# player means by "like it does on the pause screen". The old camp plate had 10 px
	# radii and a 4 px shadow, which made every strip read as its own floating card;
	# these are the same 2 px rim and 8 px radius the pause columns actually wear, and
	# the 14/12 px content margins that give the rows their air.
		var sb: StyleBoxFlat = StyleBoxFlat.new()
		sb.bg_color = Color(0.13, 0.12, 0.11, 0.94)
		sb.border_width_left = 2
		sb.border_width_top = 2
		sb.border_width_right = 2
		sb.border_width_bottom = 2
		sb.border_color = Color(0.42, 0.34, 0.22, 1)
		sb.corner_radius_top_left = 8
		sb.corner_radius_top_right = 8
		sb.corner_radius_bottom_right = 8
		sb.corner_radius_bottom_left = 8
		sb.content_margin_left = 14.0
		sb.content_margin_top = 12.0
		sb.content_margin_right = 14.0
		sb.content_margin_bottom = 12.0
		return sb

func _stylebox_button(bg: Color, border: Color) -> StyleBoxFlat:
	var sb: StyleBoxFlat = StyleBoxFlat.new()
	sb.bg_color = bg
	sb.border_width_left = 2
	sb.border_width_top = 2
	sb.border_width_right = 2
	sb.border_width_bottom = 2
	sb.border_color = border
	sb.corner_radius_top_left = 10
	sb.corner_radius_top_right = 10
	sb.corner_radius_bottom_right = 10
	sb.corner_radius_bottom_left = 10
	return sb
func _sb_popup() -> StyleBoxFlat:
	var sb: StyleBoxFlat = StyleBoxFlat.new()
	sb.bg_color = Color(0.16, 0.14, 0.12, 0.97)
	sb.border_width_left = 2
	sb.border_width_top = 2
	sb.border_width_right = 2
	sb.border_width_bottom = 2
	sb.border_color = Color(0.83, 0.64, 0.24, 1)
	sb.corner_radius_top_left = 6
	sb.corner_radius_top_right = 6
	sb.corner_radius_bottom_right = 6
	sb.corner_radius_bottom_left = 6
	sb.shadow_size = 8.0
	sb.shadow_color = Color(0, 0, 0, 0.4)
	return sb
func _populate_card(card: Panel, data: Dictionary) -> void:
	# ROUND 19: the rows live in the plate's VBox Body, so every lookup path follows
	# the new anatomy (the old Row/HBox one is gone).
		var body: VBoxContainer = card.get_node("Body") as VBoxContainer
		var name_l: Label = body.get_node("Name") as Label
		var state: String = str(data.get("state", "up"))
		name_l.text = str(data.get("name", "Member"))
		# ---------- round 20: the pause card's plate rows, re-applied on EVERY refresh ----------
		# (the round-19 law: Game.cs re-Sends party_data every frame the camp is up, so every
		# visual override must be re-applied per refresh, not only on a state change)
		var ci: int = _cards.find(card)
		if ci >= 0 and ci < col_idx.size():
			# the plate still claims its body's ROSTER idx - Game.cs' key, never the column
			# slot (the user's round-13 law: slots shift when a body joins or leaves mid-run,
			# so a claim must speak its OWN body). ROUND 21 took the chips away, so no camp
			# press can speak that claim any more, but the seat valve still reads col_idx to
			# prove the plate slot -> roster binding Game.cs sent, so the rail stays honest.
			col_idx[ci] = int(data.get("idx", -1))
			# ROUND 22 (user: "Camp should follow the same logic for upgrades as the pause
			# menu and show them on hover"): the pause reads Game.cs' upgrade_block key for
			# its tooltip; the camp reads the SAME key into its own upgrade_texts rail. The
			# (ROUND 24 supersede: the fallback BELOW this rail is gone - CampCard now sends the
			# pause's OWN upgrade_block key, so the camp reads the pause's block and nothing else.)
			upgrade_texts[ci] = str(data.get("upgrade_block", "no picks yet")) # honest default, never a rebuild
			# ROUND 24 (user hand-play 2026-11-30 camp lap: "the hover-over-upgrades tooltip still
			# paints the old upgrade style, copy the pause menu's new style"). The fallback ABOVE
			# is gone: CampCard() now sends the pause's OWN upgrade_block key (Game.cs: the same
			# UpgradeBlock(m) PauseCard feeds), so the camp reads exactly the condensed block the
			# pause prints - byte-identical ink, never a re-derived chain. UpgradeBlock answers
			# "no picks yet" for a PC with nothing taken; the read's OWN default (line below
			# the read) answers the same words if a row ever ships without the key - never a rebuild
			# and the deprecated _upgrade_block(picks) one-line-per-pick chain the user screenshotted
			# (Camp Old Style.png) is off the tooltip path for good.
		var art_tr: TextureRect = body.get_node("Art") as TextureRect
		# NO png = skip (the pause card's art rail): a kit without a mini still shows its column.
		# load() on a res:// path is cached, so re-pointing the node each frame is free - that is
		# what keeps the per-frame Set() of party_data from stalling (the round-3 trap)
		var art: String = str(data.get("art", ""))
		var tex = null
		if art != "":
			tex = load(art)
		if tex != null:
			art_tr.texture = tex
			art_tr.visible = true
		else:
			# a refresh that finds no art must forget the previous body's mini, or an unrecruited
			# slot inherits someone else's face
			art_tr.texture = null
			art_tr.visible = false
		var stats_l: Label = body.get_node("InRunStats") as Label
		# stats visible rides the data: a row that carries no stat keys has nothing to
		# vouch for, so the block stays hidden instead of printing defaults (round 19 law)
		# ROUND 22 (user: "the text appears to be all on one line"): that complaint WAS
		# the round-21 space join. The plate is now the pause's own, so the block keeps the
		# pause's line-per-row shape VERBATIM - _stat_line's newlines stand, exactly as the
		# pause's stats row draws them. The upgrades (the old second source of ink) live on
		# the hover pop-up, so the plate carries ONLY this block and nothing else.
		if data.has("dmg") or data.has("spd") or data.has("xp"):
			stats_l.text = _stat_line(data) # ROUND 22: NO join - the pause keeps \n rows
			stats_l.visible = true
		else:
			# newline-first law (the pause card's round-19 stat fix): a hidden row carries
			# ONE newline, never the empty string, so an empty Label cannot collapse the
			# plate's height budget by accident
			# the same law's other half, round 19: a hidden Label still DRAWS its min size,
			# and the camp's plate rows ride the FLOOR, so the block keeps its full 46 px
			# min here and stays hidden - no ghost row ever prints
			stats_l.text = "\n"
			stats_l.visible = false
		# 2026-10-24: away (never recruited) reads dimmer than an out-at-camp body
		if state == "out":
			card.modulate = Color(1, 1, 1, 0.55)
		elif state == "away":
			card.modulate = Color(1, 1, 1, 0.45)
		else:
			card.modulate = Color(1, 1, 1, 1)
func _populate_empty(card: Panel) -> void:
	var body: VBoxContainer = card.get_node("Body") as VBoxContainer
	(body.get_node("Name") as Label).text = "-"
	# ROUND 21: the plate carries no LEADER tag and no class-weapon row any more, so the
	# honest-paint rail here only has to forget the mini and the stats block below.
	# the slot is hidden anyway (visibility is re-derived from party_data), but keep
	# the paint honest so a slot that becomes real later never inherits a stale row:
	# round 20 kept, the new rails go blank too, or a slot that becomes real later inherits
	# an old body's mini and numbers (the same keep-the-paint-honest law the round-19
	# card already carries for class, picks and hp)
	(body.get_node("Art") as TextureRect).texture = null
	(body.get_node("Art") as TextureRect).visible = false
	(body.get_node("InRunStats") as Label).text = "\n"
	(body.get_node("InRunStats") as Label).visible = false
	card.modulate = Color(1, 1, 1, 0.45)
func _select(idx: int) -> void:
	_selection = idx
	btn_short.add_theme_stylebox_override("normal", _sb_selected if _selection == 0 else _sb_normal)
	btn_short.add_theme_stylebox_override("hover", _sb_selected if _selection == 0 else _sb_normal)
	btn_long.add_theme_stylebox_override("normal", _sb_selected if _selection == 1 else _sb_normal)
	btn_long.add_theme_stylebox_override("hover", _sb_selected if _selection == 1 else _sb_normal)
	# the ask sits in its own flow row directly above the two rest cards, so it
	# restates the standing choice; only _popup_ask ever makes it visible.
	if popup_body:
		popup_body.text = _ask_text()
# ROUND 18 copy law (verbatim): the popup reads "Are you sure you want to X?"
# and nothing else - the rule chips and the hint line the player never asked for
# were deleted from the card, so this single line is the whole ask.
func _ask_text() -> String:
	if _selection == 0:
		return "Are you sure you want to short rest?"
	return "Are you sure you want to long rest?"
# ROUND 19 popup law: the ask is a flow slot, NOT a modal. Containers skip hidden
# children, so hide()-ing the ask lifted the rest cards up 118 px the moment the
# question appeared (human-test: the cards jumped on every confirm). The slot stays
# reserved and only alpha moves; alpha 0 alone does not stop a Control taking clicks,
# so the ask is pinned non-pickable on every fade step. NOTE the two dialects: the
# scene writes mouse_passable = false (the .tscn spelling 4.7 accepts), while the GD
# property is mouse_filter, whose values are Stop, Pass (Propagate Up), Ignore - 2 is
# Ignore, so an invisible ask can never swallow or answer a click. _popup_on keeps the
# router's view exactly in step with the fade.
func _popup_fade(a: float) -> void:
	popup.modulate = Color(1, 1, 1, a)
	popup.mouse_filter = 2 # enum slot: MOUSE_FILTER_IGNORE (4.7 rejects the bare name)
	# ROUND 22: the Confirm button rides the ask's fade. Alpha 0 does NOT stop a Control
	# from taking clicks (round-19 law), so the fade pins the button too: IGNORE while
	# the ask is away; PASS while it is up, so the click router reads the hit but the
	# button never swallows a click aimed at the rest cards under the ask.
	confirm_btn.mouse_filter = 2 if a <= 0.0 else 1 # enum slots: MOUSE_FILTER_IGNORE / MOUSE_FILTER_PASS
	# ROUND 22 FOLLOW-UP: the plate is a ROOT child now (a popup child gets container-reclaimed
	# to the content rect - see the build block), so it misses the popup's inherited modulate:
	# the fade sets its own alpha, same gate as the mouse_filter law.
	confirm_btn.modulate = Color(1, 1, 1, a)
	_place_confirm()
	_popup_on = a > 0.0
func _place_confirm() -> void:
	# ROUND 22 FOLLOW-UP: small plate UNDER the ask line. The popup is 880x110 (probe print) with
	# the one ask line centred in it (popup_body 876x23 at its middle), so a 190x26 plate pinned
	# to the popup's bottom band sits clear below the text and inside the panel. Fitted by
	# GLOBALS because the plate is a root child (the popup's own rect is settled by the HBox,
	# so re-reading it every call stays honest if the layout ever shifts).
	confirm_btn.size = Vector2(190.0, 26.0)
	confirm_btn.position = popup.global_position + Vector2(popup.size.x * 0.5 - 95.0, popup.size.y - 32.0)
func _popup_reset() -> void:
	_popup_fade(0.0)
func _popup_hide() -> void:
	_popup_fade(0.0)
func _popup_ask() -> void:
	_popup_fade(1.0)
func _commit() -> void:
	# the ask is the last gate: answering it IS the decision. Nothing here touches
	# the tree pause - Game.cs clears GetTree().Paused in both handlers, so the camp
	# cannot leave the world frozen if the answer lands twice or arrives mid-hold.
	_popup_hide()
	rest_chosen.emit("short" if _selection == 0 else "long")
	hide()
func _pick_rest(idx: int) -> void:
	# ROUND 22 (user: add 'Confirm' below the question and "use that as the confirmation
	# for which rest to take instead of clicking the desired rest twice"): clicking a
	# rest card RESTATES the standing choice and re-arms the ask; the ANSWER is the
	# Confirm button on the ask (or ENTER on the keyboard). The round-5 law is kept
	# whole: the choice happens on mouse-DOWN, never on Button.pressed (release),
	# because deciding on release let one click arm the ask and read as its own
	# answer (human-test round 5, "the rest cards felt dead").
	_select(idx)
	_popup_ask()
func _on_rest_pressed() -> void:
	# btn_short/btn_long.pressed only restates the standing choice: it must NEVER
	# arm the ask, or the release half of one click would answer the ask the press
	# half just opened. A hidden card still emits pressed signals (hide() does not
	# silence its Buttons), so restyling invisible nodes is all this can do.
	_select(_selection)
# ROUND 19 pilot valve lives ON THE CARD: Game.cs arms GetTree().Paused for the
# whole camp beat, which freezes Game._process, so C#'s timeout branch can never
# tick while the camp is up. This node is PROCESS_MODE_ALWAYS (set in _ready), so
# its own clock is the only one that can resolve a camp nobody answers - and C#
# only arms pilot_timeout for the pilot run, so a hand-played camp never times out.
func _process(_delta: float) -> void:
	if not visible:
		# a closed camp owns no clock; re-arming on the next Show() keeps the pilot
		# timeout honest for a camp opened a second time after a cancel
		_open_t = -1.0
		return
	# ROUND 22 (user: "Camp should follow the same logic for upgrades as the pause menu
	# and show them on hover"): the pause re-scans the hover every _process frame with
	# the raw mouse point (no event needed); this card is PROCESS_MODE_ALWAYS so the
	# rail keeps ticking even under the camp's tree pause - same call-site shape as
	# PauseMenu.gd's _process.
	# ROUND 24 (user hand-play 2026-11-30 camp lap: "i added more people and still only 2
	# of them paint on the campfire roster"). The camp node is instantiated ONCE for the whole
	# run, so the roster rails only painted from the FIRST camp's snapshot: later recruits
	# (Hew, Yu, Brook) never got a plate and the plates the first camp did offer kept stale
	# rails (the camp read Yu at 67/83 while the live HUD strip read 73/93). Game.cs now
	# re-offers party_data on EVERY ShowCampfire; this card re-derives the bars EVERY frame
	# the camp is visible, so a body that joined since the node was built shows up and no
	# rail can lag the sim. _refresh_bars only rebuilds when the measured grid width CHANGES
	# (its 0.5 px guard), so a per-frame call only re-runs _populate_card over the five
	# plates - the art load() is cached, which is the same no-stall law that let the pause
	# repaint per frame (this node is PROCESS_MODE_ALWAYS, so it ticks under the camp's tree
	# pause too).
	_refresh_bars()
	_hover_update()
	# the plate re-fits the popup's settled GLOBAL rect every frame (root child; cheap
	# two-line math), so deferred layout passes after _ready can never stale it.
	_place_confirm()
	if pilot_timeout <= 0.0:
		return
	if _open_t < 0.0:
		_open_t = Time.get_unix_time_from_system()
		return
	if Time.get_unix_time_from_system() - _open_t < pilot_timeout:
		return
	_commit()
func _was_click_on(b: Button, ev: InputEvent) -> bool:
	# 4.7 keeps dropping legacy hit-test helpers (rect_has_point and the event
	# button_name both gone) and round 4's global-rect test still left the rest
	# cards inert, so accept a click if ANY space agrees the cursor is over the
	# button: Control-space mouse vs global rect, raw event position vs global
	# rect (window == base viewport on the default 1280x720 run), or the button's
	# own local rect vs its local mouse.
	var gr: Rect2 = b.get_global_rect()
	if gr.has_point(b.get_global_mouse_position()):
		return true
	if gr.has_point(ev.position):
		return true
	if b.size.x > 1.0 and b.size.y > 1.0:
		var lr: Rect2 = Rect2(Vector2(0.0, 0.0), b.size)
		if lr.has_point(b.get_local_mouse_position()):
			return true
	return false
func _input(event: InputEvent) -> void:
	# ROUND 19: the card has no header, no rule chips, no hint line and no COMMIT
	# button left, so the router has exactly two jobs - a left click on a rest card
	# IS the choice, and the ask above the cards gates the commit. Kept from the
	# earlier passes: 4.7 lost button_name and rect_has_point, the card root routes
	# raw mouse events because whole-card Buttons stayed inert when clicked, and a
	# hidden Control still receives _input with a rect that still answers (human-test
	# pass-9: a stray click after the rest re-ran EndCampfire behind the camp and
	# left the tree paused with nothing on screen), so the visible guard is the last
	# line of defence.
	if not visible:
		return
	# the ENTER echo guard first: a held key repeats pressed events mid-hold, and the
	# pressed() filter below drops the release, so one press must answer at most once
	if event is InputEventKey and event.keycode == KEY_ENTER and not event.pressed:
		_enter_down = false
		return
	if event is InputEventMouseButton:
		if event.pressed and event.button_index == 1:  # MOUSE_BUTTON_LEFT (4.7 has no button_name)
			if _was_click_on(btn_short, event):
				_pick_rest(0)
			elif _was_click_on(btn_long, event):
				_pick_rest(1)
			# the ROUND 22 Confirm gate (user: "use that as the confirmation for which
			# rest to take instead of clicking the desired rest twice"): a click on the
			# ask's own Confirm button commits the standing choice; the ask being up is
			# the gate, and _popup_fade pins the button non-pickable while the ask is
			# away, so this click can never land on an invisible button.
			elif _was_click_on(confirm_btn, event):
				# the ask being up is the gate (_popup_on keeps step with _popup_fade)
				if _popup_on:
					_commit()
		# releases need no routing: rest cards decide on mouse-DOWN and the Confirm
		# button was matched above on the same press
		return
	if not event.is_pressed():
		return
	if event is InputEventKey:
		if _popup_on:
			# the ask is up: ESC only steps back (the question closes, the standing
			# choice stays), ENTER answers it. SPACE is the leader's dash mid-world and
			# must never answer here.
			if event.keycode == KEY_ESCAPE:
				_popup_hide()
			elif event.keycode == KEY_ENTER:
				if not _enter_down:
					_enter_down = true
					_commit()
			return
	match event.keycode:
		KEY_LEFT, KEY_A:
			_select(0)
		KEY_RIGHT, KEY_D:
			_select(1)
		KEY_ENTER:
			# no ask yet: ENTER opens the question for the standing choice - it must
			# not answer its own question, the popup is the gate the player sees
			if not _enter_down:
				_enter_down = true
				_popup_ask()
		KEY_ESCAPE:
			cancelled.emit()
			hide()


# --- round 20 helpers (append-only tail): the pause card's rails, copied verbatim so the
# campfire reads the same numbers and the same chips the pause screen shows ---
func _stat_line(row: Dictionary) -> String:
	# COPIED from PauseMenu.gd _stat_line: the user's mockup says the campfire plate IS the
	# pause render, so the number format comes from the SAME rules the pause prints - HP /
	# Attack Damage / Attack Speed / Range / Area / Crit Chance / Crit Damage / Multistrike /
	# Armour / Evasion / Movement Speed / XP / Collection Range, in the user's order, with
	# the pause card's laws: multiplier rows read as PERCENT INCREASES (+63%, not x1.63),
	# crit chance / evasion / multistrike are ABSOLUTE probabilities printed plain N%, armour
	# prints ONLY when non-zero (a zero line is noise on four of five cards), range 0 means
	# melee and is still shown so a melee row never looks blank, and the rows join with
	# newlines BEFORE autowrap (4.7 autowrap alone did not constrain).
	var lines: Array = []
	lines.append("HP: " + str(int(float(row.get("hp", 0)))) + "/" + str(int(float(row.get("max_hp", 0)))))
	lines.append("Attack Damage: " + str(int(float(row.get("dmg", 0)))))
	lines.append("Attack Speed: " + _pct(float(row.get("spd", 1.0))))
	lines.append("Range: " + _fmt_num(float(row.get("rng", 0.0)), 1))
	lines.append("Area: " + _pct(float(row.get("area", 1.0))))
	lines.append("Crit Chance: " + _pct_plain(float(row.get("crit", 0.0))))
	lines.append("Crit Damage: " + _pct(float(row.get("critd", 1.0))))
	lines.append("Multistrike: " + _pct_plain(float(row.get("multi", 0.0))))
	var arm: int = int(float(row.get("arm", 0)))
	if arm != 0:
		lines.append("Armour: " + str(arm))
	lines.append("Evasion: " + _pct_plain(float(row.get("eva", 0.0))))
	lines.append("Movement Speed: " + _fmt_num(float(row.get("move", 0.0)), 1))
	lines.append("XP: " + _pct(float(row.get("xp", 1.0))))
	lines.append("Collection Range: " + _pct(float(row.get("collect", 1.0))))
	return "\n".join(lines)

func _fmt_num(v: float, dp: int) -> String:
	# copied from PauseMenu.gd: str() has no format control; % is modulo only, so fixed
	# decimals are done by hand here (no format idiom exists anywhere in the .gd codebase)
	var neg := v < 0.0
	var t := v if dp == 0 else (v * 10.0 if dp == 1 else v * 100.0)
	var n := absi(int(round(t)))
	# divisor mirrors dp: 0 ones, 1 tenths, 2 hundredths
	var d := 10 if dp == 1 else (100 if dp == 2 else 1)
	# leading-zero pad keeps 2.50 reading as 2.50
	var fs := ""
	if dp > 0:
		var ds := str(n % d)
		while ds.length() < dp:
			ds = "0" + ds
		fs = ds
	var out := str(int(n / d))
	out += ("." + fs) if dp > 0 else ""
	# no sign for a rounded -0 (n is zero then already)
	if neg and n != 0:
		out = "-" + out
	return out

func _pct(f: float) -> String:
	# copied from PauseMenu.gd: multiplier factor -> percent INCREASE (spd factor 1.63 must
	# print +63%, the user found x1.63 unclear); the sign is always printed so a neutral row
	# is visibly neutral and a debuff would read -x%
	var p: int = int(round((f - 1.0) * 100.0))
	if p < 0:
		return "-" + _fmt_num(float(-p), 0) + "%"
	return "+" + _fmt_num(float(p), 0) + "%"

func _pct_plain(p: float) -> String:
	# copied from PauseMenu.gd: ABSOLUTE probabilities (crit chance, evasion, multistrike)
	# print plain N% - a +N% would read as an increase nobody took. 0.05 -> 5%
	return _fmt_num(round(p * 100.0), 0) + "%"


# --- round 22 helpers (append-only tail): the pause's upgrade block + hover pop-up,
# ported so the camp shows upgrades EXACTLY the way the pause menu does (user:
# "Camp should follow the same logic for upgrades as the pause menu and show them
# on hover") ---
# ROUND 24 (user hand-play 2026-11-30 camp lap): the camp's copy of PauseMenu.gd's _upgrade_block
# is DELETED. CampCard() now ships the pause's OWN upgrade_block key (UpgradeBlock(m)), so the
# one-line-per-pick chain the user screenshotted (Camp Old Style.png) has no code path left -
# the tooltip can only paint the condensed block the pause prints.

func _wrap_words(txt: String, per_line: int) -> String:
	# copied verbatim from PauseMenu.gd: pre-wrap at word boundaries so the tooltip
	# height is countable - 4.x autowrap alone does not constrain height (Campfire
	# modal law); per_line is conservative, a real wrapped line never exceeds it;
	# long words stay whole and autowrap is the belt for those
	if per_line < 6:
		return txt
	var out := ""
	var cur := ""
	for para: String in txt.split("\n"):
		# flush the previous paragraph's last line
		if cur != "":
			out += cur + "\n"
			cur = ""
		for wd: String in para.split(" "):
			if wd == "":
				# collapse doubled spaces
				continue
			# word budget: cur plus space plus word must fit the line; a long word on
			# an empty line stays whole, otherwise flush and start fresh
			if cur == "" or cur.length() + 1 + wd.length() <= per_line:
				cur = wd if cur == "" else cur + " " + wd
			else:
				out += cur + "\n"
				cur = wd
	if cur != "":
		out += cur
	return out

func _est_chars(w: float) -> int:
	# copied verbatim from PauseMenu.gd: conservative chars per line - assume wide
	# glyphs so lines wrap earlier than they really do; the Label renders at 0.8 scale
	# and 8.0 px per char at native size stays under real capacity
	return max(8, int(w * 0.8 / 8.0))

func _was_hover_on(c: Control, ev: Vector2) -> bool:
	# copied from PauseMenu.gd: the hover twin of _was_click_on - 4.7 keeps dropping
	# hit-test helpers, so THREE spaces must agree before a cursor counts on a node:
	# the global rect vs the global mouse, the global rect vs the raw point, then the
	# node's own local rect vs its local mouse. Same geometry, no InputEvent; the
	# local check is what follows the GridContainer's own transform, so the centred
	# camp grid still names the right plate at any window width.
	var gr: Rect2 = c.get_global_rect()
	if gr.has_point(c.get_global_mouse_position()):
		return true
	if gr.has_point(ev):
		return true
	if c.size.x > 1.0 and c.size.y > 1.0:
		# the plate is inside the GridContainer's transform, so its LOCAL mouse is
		# the only reading that follows the container's own position
		var lr: Rect2 = Rect2(Vector2(0.0, 0.0), c.size)
		if lr.has_point(c.get_local_mouse_position()):
			return true
	return false

func _hover_update() -> void:
	# ported from PauseMenu.gd _hover_update: raw mouse point, no event; plates may
	# have moved, rescan every frame. The camp's columns are its five plates, and a
	# HIDDEN plate (an away slot) never answers a hover - no pop-up over nothing.
	tooltip.visible = false
	var idx: int = -1
	for i: int in range(_cards.size()):
		if _cards[i] == null or not _cards[i].visible:
			# the pause's null guard (the rails fill only once _build has run); the
			# camp adds the hidden-plate skip on top
			continue
		if _was_hover_on(_cards[i], grid.get_global_mouse_position()):
			# first hit wins, same scan order as the pause
			idx = i
			break
	# the pause's out-of-range guard plus the camp's honest-pop-up guard: an empty
	# upgrade rail has nothing to show, so no blank pop-up ever paints (it is
	# already hidden above; returning keeps it that way)
	if idx == -1 or idx >= upgrade_texts.size() or upgrade_texts[idx] == "":
		return
	tooltip_lbl.text = _wrap_words(upgrade_texts[idx], _est_chars(_cell_w))
	tooltip.visible = true
	# explicit sizing: PanelContainer min-size caching is unreliable in 4.7 (pause law)
	var lines: int = tooltip_lbl.text.count("\n") + 1
	tooltip.size = Vector2(_cell_w, lines * 16.0 + 40.0)
	var cpos: Vector2 = _cards[idx].get_global_position() + _cards[idx].size * 0.5
	# the pause pins its strip at its own _grid_top; the camp grid flows inside the
	# VBox chain, so its laid-out global position IS the top the pop-up sits above
	var gtop: float = grid.get_global_position().y
	tooltip.position = Vector2(cpos.x - tooltip.size.x * 0.5, max(0.0, gtop - tooltip.size.y))
	tooltip.position.x = clampf(tooltip.position.x, 8.0, grid.get_viewport_rect().size.x - tooltip.size.x - 8.0)