extends ColorRect

const MAIN_MENU = "res://Scenes/MainMenu.tscn"
const FACTION_ICONS = "res://Assets/Icons/Faction/"
const HOLD_SECONDS = 5.0
const GAP_SECONDS = 1.0
const FADE_SECONDS = 0.35

var _badges: Array[String] = []
var _remaining: Array[String] = []
var _last_badge := ""

@onready var _badge: TextureRect = $Badge


static func badge_paths() -> Array[String]:
	var by_name := {}
	# Prefer the badge artwork. Some factions only have an inline symbol.
	for folder in ["Inline/", "Badge/"]:
		var directory: String = FACTION_ICONS + folder
		for file in ResourceLoader.list_directory(directory):
			if file.ends_with(".webp"):
				by_name[file] = directory + file
	var paths: Array[String] = []
	paths.assign(by_name.values())
	paths.sort()
	return paths


func _ready() -> void:
	var error := ResourceLoader.load_threaded_request(MAIN_MENU, "PackedScene")
	if error != OK:
		set_process(false)
		get_tree().call_deferred("change_scene_to_file", MAIN_MENU)
		return

	if OS.has_feature("web") or DisplayServer.get_name() == "headless":
		return
	_badges = badge_paths()
	if _badges.is_empty():
		return

	_badge.show()
	_badge.modulate.a = 0.0
	var rotation := create_tween().set_loops()
	rotation.tween_callback(_pick_badge)
	rotation.tween_property(_badge, "modulate:a", 1.0, FADE_SECONDS)
	rotation.tween_interval(HOLD_SECONDS)
	rotation.tween_property(_badge, "modulate:a", 0.0, FADE_SECONDS)
	rotation.tween_interval(GAP_SECONDS)


func _pick_badge() -> void:
	if _remaining.is_empty():
		_remaining.assign(_badges)
		_remaining.shuffle()
		if _remaining.size() > 1 and _remaining.back() == _last_badge:
			_remaining.push_front(_remaining.pop_back())
	_last_badge = _remaining.pop_back()
	_badge.texture = load(_last_badge)


func _process(_delta: float) -> void:
	match ResourceLoader.load_threaded_get_status(MAIN_MENU):
		ResourceLoader.THREAD_LOAD_LOADED:
			set_process(false)
			var menu := ResourceLoader.load_threaded_get(MAIN_MENU) as PackedScene
			get_tree().change_scene_to_packed(menu)
		ResourceLoader.THREAD_LOAD_FAILED, ResourceLoader.THREAD_LOAD_INVALID_RESOURCE:
			set_process(false)
			var error := get_tree().change_scene_to_file(MAIN_MENU)
			if error != OK:
				push_error("无法打开首页（%s）" % error_string(error))
