extends CanvasLayer

class_name RunSummaryScreen

signal dismissed

# ---------- grimoire palette ----------
var GOLD = Color(0.83, 0.64, 0.24, 1)
var BLOOD = Color(0.70, 0.26, 0.26, 1)

# ---------- data bound by Game.cs at integration time (see ui/INTEGRATION.md) ----------
@export var result: String = "victory"      # "victory" | "tpk"

@onready var title: Label = $Frame/Contents/Title
@onready var btn_home: Button = $Frame/Contents/GoHomeButton

# user card law 2026-12-05: win = a centred box saying "Victory!" with ONE button,
# "Return to Main Menu" (lands on character select); loss = "Defeat" with the same
# button; the game pauses in the background while this is up; "doesn't need to be
# anything fancy" - the old stats row, roster rows, journal/menu buttons, and the
# ESC rail are all gone. House idiom from ui/PauseMenu.gd: PROCESS_MODE_ALWAYS so
# the button stays live under the tree pause, and the card only EMITS dismissed -
# Game.cs' _OnSummaryDismissed owns Hide + unpause + the one Main.tscn reload.

func _ready() -> void:
	set_process_input(true)
	set_process_mode(Node.PROCESS_MODE_ALWAYS)
	_apply()
	btn_home.pressed.connect(_go_home)
	# the background freeze (the user's "pause the game when this pops up" ask):
	# Game.cs never un-pauses while the card is up.
	get_tree().paused = true

func _apply() -> void:
	# result is the ONLY prop Game.cs binds now; re-derived every open so a
	# victory/defeat re-show always repaints text + color together.
	var victory: bool = result == "victory"
	# .tscn seeds the gold "Victory!" copy; the override is idempotent per key.
	title.text = "Victory!" if victory else "Defeat"
	title.add_theme_color_override("font_color", GOLD if victory else BLOOD)

func _go_home() -> void:
	# dismissed.emit() runs the Game.cs handler SYNCHRONOUSLY (the PauseMenu.gd
	# handoff): Hide + unpause + the Main.tscn reload land before this returns,
	# so the button never touches the tree itself.
	print("[10thAge] run summary: Return to Main Menu pressed - Game.cs hides + resumes + reloads")
	# no card-side unpause here: the C# side owns the freeze thaw (house rule).
	dismissed.emit()

