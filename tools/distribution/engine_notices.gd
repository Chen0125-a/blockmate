extends SceneTree

# Read the notices from the matching engine build, including its compiled third-party components.
func _initialize() -> void:
	var destination := OS.get_cmdline_user_args()[0]
	var out := FileAccess.open(destination, FileAccess.WRITE)
	if out == null:
		quit(1)
		return
	out.store_line("Godot Engine " + str(Engine.get_version_info()["string"]))
	out.store_line("https://godotengine.org/license")
	out.store_line(Engine.get_license_text())
	for component in Engine.get_copyright_info():
		out.store_line("\n" + component["name"])
		for part in component["parts"]:
			for holder in part["copyright"]:
				out.store_line("  " + holder)
			out.store_line("  License: " + part["license"])
	var licenses := Engine.get_license_info()
	var names := licenses.keys()
	names.sort()
	for title in names:
		out.store_line("\n==== " + title + " ====\n" + licenses[title])
	out.close()
	quit()
