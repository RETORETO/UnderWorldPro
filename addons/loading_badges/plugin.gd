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
		_recycle_gl_ids(_web_path.get_basename() + ".js")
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

	# 4.7.2 Web 模板按全局递增编号填充所有句柄表，即使资源已销毁也保留空槽。
	# 只在原表复用已成功释放的名字。保留 WebGL 的 0 号解绑语义和原生销毁调用。
	# 着色器、程序及其 uniform 映射的生命周期不变。
	func _recycle_gl_ids(path: String) -> void:
		if not FileAccess.file_exists(path):
			return
		var js := FileAccess.get_file_as_string(path)
		var allocator := "getNewId:table=>{var ret=GL.counter++;for(var i=table.length;i<ret;i++){table[i]=null}return ret}"
		var deletions := {
			"buffers": "GLctx.deleteBuffer(buffer);buffer.name=0;",
			"textures": "GLctx.deleteTexture(texture);texture.name=0;",
			"syncs": "GLctx.deleteSync(sync);sync.name=0;",
			"vaos": "GLctx.deleteVertexArray(GL.vaos[id]);",
		}
		# 模板升级或压缩格式改变时整组回退，不能只替换申请或释放的一端。
		if js.contains("uwFreeIds"):
			return
		if js.count(allocator) != 1:
			push_warning("Web GL allocator differs from the tested template. Keeping the original loader.")
			return
		for kind in deletions:
			var table := "GL." + str(kind)
			var release: String = deletions[kind] + table + "[id]=null"
			if js.count(release) != 1:
				push_warning("Web GL release differs for " + str(kind) + ". Keeping the original loader.")
				return
			var recycle := "if(id>0&&" + table + "[id]){"+table+"[id]=null;("+table+".uwFreeIds??=[]).push(id)}"
			js = js.replace(release, deletions[kind] + recycle)
		js = js.replace(allocator, allocator.replace("var ret=", "if(table.uwFreeIds?.length)return table.uwFreeIds.pop();var ret="))
		var file := FileAccess.open(path, FileAccess.WRITE)
		if file == null or not file.store_string(js):
			push_error("Could not write Web GL loader " + path)
