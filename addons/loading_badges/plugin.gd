@tool
extends EditorPlugin

const StartupLoading = preload("res://Script/UI/startup_loading.gd")

var _exporter := BadgeExport.new()


func _enter_tree() -> void:
	add_export_plugin(_exporter)


func _exit_tree() -> void:
	remove_export_plugin(_exporter)


class BadgeExport extends EditorExportPlugin:
	var _web_path := ""

	func _get_name() -> String:
		return "LoadingBadges"

	func _export_begin(features: PackedStringArray, _is_debug: bool, path: String, _flags: int) -> void:
		_web_path = path if features.has("web") else ""

	func _export_end() -> void:
		if _web_path.is_empty():
			return
		var destination := _web_path.get_base_dir()
		# 必须先于引擎启动。独立查看页不加载 WASM，即使游戏启动即崩也能取证。
		for file in ["web-diagnostics.js", "arena-opening.js", "diagnostics.html"]:
			var source := FileAccess.get_file_as_string("res://addons/loading_badges/" + file)
			var output := FileAccess.open(destination.path_join(file), FileAccess.WRITE)
			if output == null or source.is_empty():
				push_error("Web diagnostics: could not export " + file)
				continue
			output.store_string(source.replace("__UW_BUILD_UTC__", Time.get_datetime_string_from_system(true) + "Z"))
			output.close()
		var icon_dir := destination.path_join("loading-badges")
		if DirAccess.make_dir_recursive_absolute(icon_dir) != OK:
			push_error("Loading badges: could not create " + icon_dir)
			return

		var files: Array[String] = []
		for source in StartupLoading.badge_paths():
			var file := source.get_file()
			var error := DirAccess.copy_absolute(source, icon_dir.path_join(file))
			if error == OK:
				files.append(file)
			else:
				push_warning("Loading badges: could not copy " + source)

		var script := FileAccess.open(destination.path_join("loading-badges.js"), FileAccess.WRITE)
		if script == null:
			push_error("Loading badges: could not write loading-badges.js")
			return
		var template := FileAccess.get_file_as_string("res://addons/loading_badges/loading-badges.js")
		script.store_string(template.replace("/* EXPORTED_BADGES */ []", JSON.stringify(files)))
