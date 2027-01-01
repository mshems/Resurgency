# Reads animation clips out of .fbx files for tools/make_moves.py, which wants to know where every bone is thirty times a second.
# In an empty Godot project: godot --headless --path EMPTY -s read_fbx.gd -- FOLDER_OF_FBX FOLDER_FOR_JSON
extends SceneTree
func find(n, cls):
    if n.is_class(cls): return n
    for c in n.get_children():
        var r = find(c, cls)
        if r: return r
    return null
func _init():
    var src = OS.get_cmdline_user_args()[0]
    var into = OS.get_cmdline_user_args()[1]
    var done = 0
    for f in DirAccess.get_files_at(src):
        if not f.ends_with(".fbx"): continue
        var doc = FBXDocument.new()
        var st = FBXState.new()
        if doc.append_from_file(src + "/" + f, st) != OK:
            print("fail ", f); continue
        var scene = doc.generate_scene(st, 30)
        get_root().add_child(scene)
        var sk: Skeleton3D = find(scene, "Skeleton3D")
        var ap: AnimationPlayer = find(scene, "AnimationPlayer")
        if sk == null:
            print("no skeleton ", f); scene.free(); continue
        var out = {"bones": [], "parents": [], "rest": [], "frames": [], "length": 0.0, "scale": [sk.global_transform.basis.get_scale().x]}
        for i in sk.get_bone_count():
            out.bones.append(sk.get_bone_name(i)); out.parents.append(sk.get_bone_parent(i))
            var r = sk.get_bone_global_rest(i)
            out.rest.append([r.origin.x, r.origin.y, r.origin.z, r.basis.get_rotation_quaternion().x, r.basis.get_rotation_quaternion().y, r.basis.get_rotation_quaternion().z, r.basis.get_rotation_quaternion().w])
        if ap != null and ap.get_animation_list().size() > 0:
            var name = ap.get_animation_list()[0]
            for a in ap.get_animation_list():
                if ap.get_animation(a).length > ap.get_animation(name).length: name = a
            var anim = ap.get_animation(name)
            out.length = anim.length
            var count = int(round(anim.length * 30)) + 1
            for k in count:
                var t = min(k / 30.0, anim.length)
                for tr in anim.get_track_count():
                    var path = anim.track_get_path(tr)
                    var bone = sk.find_bone(path.get_concatenated_subnames())
                    if bone < 0: continue
                    match anim.track_get_type(tr):
                        Animation.TYPE_POSITION_3D: sk.set_bone_pose_position(bone, anim.position_track_interpolate(tr, t))
                        Animation.TYPE_ROTATION_3D: sk.set_bone_pose_rotation(bone, anim.rotation_track_interpolate(tr, t))
                        Animation.TYPE_SCALE_3D: sk.set_bone_pose_scale(bone, anim.scale_track_interpolate(tr, t))
                var row = []
                var world = []
                for i in sk.get_bone_count():
                    var par = sk.get_bone_parent(i)
                    var p: Transform3D = sk.get_bone_pose(i) if par < 0 else world[par] * sk.get_bone_pose(i)
                    world.append(p)
                    var q = p.basis.orthonormalized().get_rotation_quaternion()
                    row.append_array([p.origin.x, p.origin.y, p.origin.z, q.x, q.y, q.z, q.w])
                out.frames.append(row)
        var file = FileAccess.open(into + "/" + f.get_basename() + ".json", FileAccess.WRITE)
        file.store_string(JSON.stringify(out)); file.close()
        print(f, " bones ", sk.get_bone_count(), " frames ", out.frames.size(), " length ", out.length)
        done += 1
        get_root().remove_child(scene); scene.free()
    print("converted ", done)
    quit()
