# Skins the delivered static meshes (SM_*.fbx) to the skeleton of HUMAN_ani_for_export.blend and
# bakes its actions to plain bone clips, for Assets/Art/Characters (CharacterArtBuilder imports them).
# The body parts are the rigged human's own vertices, so its weights carry over one to one; monster
# heads follow the head bone, blended into the neck. Script autoexec stays off.
#   uv venv --python 3.11 bpyenv && uv pip install --python bpyenv/bin/python 'bpy>=4.5,<4.6'
#   bpyenv/bin/python -I rig_characters.py <HUMAN_ani_for_export.blend> <folder of SM_*.fbx> <out folder>
import bpy, sys, os, re, math, mathutils
from mathutils import kdtree, Matrix, Vector
blend, fbxdir, out = sys.argv[-3:]
os.makedirs(out, exist_ok=True)
bpy.ops.wm.open_mainfile(filepath=blend, use_scripts=False, load_ui=False)
sc = bpy.context.scene
rig = bpy.data.objects['rig']
src = bpy.data.objects['Retopo_Human 2.001']
FACE = ('forehead','temple','brow','lid','tongue','chin','cheek','jaw','nose','lip','eye','teeth')
def is_face(n):
    return any(k in n for k in FACE) or re.match(r'DEF-ear\b', n) is not None or n.startswith('DEF-ear.')
deform = [b.name for b in rig.data.bones if b.use_deform]
keep = [n for n in deform if not is_face(n) and 'breast' not in n]
def nice(n): return n.replace('DEF-','').replace('.','_')
def parent_of(n):
    b = n[4:]
    m = re.match(r'spine\.(\d+)$', b)
    if b == 'spine': return None
    if m:
        i = int(m.group(1)); return 'DEF-spine' if i == 1 else 'DEF-spine.%03d' % (i-1)
    side = b.split('.')[-1] if b.split('.')[-1] in 'LR' else b.split('.')[-2]
    table = {'pelvis':'DEF-spine','thigh':'DEF-spine','shoulder':'DEF-spine.003'}
    if b.endswith('.001'): return 'DEF-'+b[:-4]
    s = b.split('.')[0]
    if s in table: return table[s]
    if s == 'shin': return f'DEF-thigh.{side}.001'
    if s == 'foot': return f'DEF-shin.{side}.001'
    if s == 'toe': return f'DEF-foot.{side}'
    if s == 'upper_arm': return f'DEF-shoulder.{side}'
    if s == 'forearm': return f'DEF-upper_arm.{side}.001'
    if s == 'hand': return f'DEF-forearm.{side}.001'
    if s == 'palm': return f'DEF-hand.{side}'
    m = re.match(r'(f_\w+|thumb)\.(\d+)\.', b)
    f, i = m.group(1), int(m.group(2))
    if i > 1: return f'DEF-{f}.{i-1:02d}.{side}'
    palm = {'thumb':'01','f_index':'01','f_middle':'02','f_ring':'03','f_pinky':'04'}[f]
    return f'DEF-palm.{palm}.{side}'
for n in keep:
    p = parent_of(n); assert p is None or p in keep, (n, p)
order = []
def visit(n):
    order.append(n)
    for c in keep:
        if parent_of(c) == n: visit(c)
visit('DEF-spine'); assert len(order) == len(keep), (len(order), len(keep))
print('bones', len(order))

# --- evaluate every action on the source rig first
def set_action(a):
    for t in rig.animation_data.nla_tracks: t.mute = True
    rig.animation_data.action = a
    if a.slots: rig.animation_data.action_slot = a.slots[0]
CLIPS = {'human_stand_idle':'A_Passenger_Idle_Stand','human_walk':'A_Passenger_Walk','human_sit_down':'A_Passenger_Sit_Down',
         'human_sit_idle_base':'A_Passenger_Idle_Seated','human_get_on_bus':'A_Passenger_Get_On','human_get_off_bus':'A_Passenger_Get_Off',
         'monster_sprint':'A_Monster_Sprint'}
baked = {}; truth = {}
for a in list(bpy.data.actions):
    base = a.name.split('(')[0]
    f0, f1 = map(int, re.search(r'\((\d+)-(\d+)\)', a.name).groups())
    set_action(a)
    frames = []
    for f in range(f0, f1+1):
        sc.frame_set(f)
        e = rig.evaluated_get(bpy.context.evaluated_depsgraph_get())
        pose = {}
        for n in order:
            m = e.pose.bones[n].matrix
            pose[n] = Matrix.LocRotScale(m.translation, m.to_quaternion(), None)
        frames.append(pose)
        if f in (f0, (f0+f1)//2):
            o = src.evaluated_get(bpy.context.evaluated_depsgraph_get()); me = o.to_mesh()
            truth[(CLIPS[base], f-f0)] = [v.co.copy() for v in me.vertices]
    baked[CLIPS[base]] = frames
    first, last = frames[0], frames[-1]
    gap = max((first[n].translation-last[n].translation).length for n in order)
    print(CLIPS[base], len(frames), 'frames; loop gap %.3f m' % gap)

# --- source weights, folded onto the kept bones
names = {g.index: g.name for g in src.vertex_groups}
def fold(n):
    if n in keep: return n
    if 'breast' in n: return 'DEF-spine.003'
    return 'DEF-spine.006'
weights = []
for v in src.data.vertices:
    w = {}
    for g in v.groups:
        n = names[g.group]
        if not n.startswith('DEF-') or g.weight <= 0: continue
        w[fold(n)] = w.get(fold(n), 0) + g.weight
    weights.append(w)
print('unweighted source verts', sum(1 for w in weights if not w))
kd = kdtree.KDTree(len(weights))
for i, v in enumerate(src.data.vertices): kd.insert(src.matrix_world @ v.co, i)
kd.balance()
src_rest = [v.co.copy() for v in src.data.vertices]
rest = {n: rig.data.bones[n].matrix_local.copy() for n in order}
geo = {n: (rig.data.bones[n].head_local.copy(), rig.data.bones[n].tail_local.copy()) for n in order}

def norm4(w):
    items = sorted(w.items(), key=lambda k: -k[1])[:4]; s = sum(x for _, x in items)
    return {k: x/s for k, x in items} if s > 0 else {'DEF-spine.006': 1.0}
# skinning check without b-bones or scale
for (clip, i), co in truth.items():
    pose = baked[clip][i]
    mats = {n: pose[n] @ rest[n].inverted() for n in order}
    err = []
    for vi, w in enumerate(weights):
        p = Vector((0,0,0))
        for n, x in norm4(w).items(): p += (mats[n] @ src_rest[vi]) * x
        err.append((p-co[vi]).length)
    print('check %s@%d mean %.4f max %.4f m' % (clip, i, sum(err)/len(err), max(err)))
# seat contact: lowest point of the pelvis/upper thigh in the seated idle
pose = baked['A_Passenger_Idle_Seated'][0]; mats = {n: pose[n] @ rest[n].inverted() for n in order}
pts = []
for vi, w in enumerate(weights):
    if sum(x for n, x in norm4(w).items() if n in ('DEF-spine','DEF-pelvis.L','DEF-pelvis.R')) < 0.6: continue
    p = Vector((0,0,0))
    for n, x in norm4(w).items(): p += (mats[n] @ src_rest[vi]) * x
    pts.append(p)
print('SEAT underside z %.3f, y range %.3f..%.3f, hips y %.3f' % (min(p.z for p in pts), min(p.y for p in pts), max(p.y for p in pts), pose['DEF-spine'].translation.y))
# stance-foot speed: the fastest backward travel of a planted toe
for clip in ('A_Passenger_Walk', 'A_Monster_Sprint'):
    fr = baked[clip]; sp = []
    for side in 'LR':
        n = f'DEF-foot.{side}'; zs = [p[n].translation.z for p in fr]; lo = min(zs)
        for i in range(len(fr)-1):
            if zs[i] < lo+0.02: sp.append((fr[i+1][n].translation.y-fr[i][n].translation.y)*60)
    print('SPEED', clip, 'stance mean %.2f m/s max %.2f' % (sum(sp)/len(sp), max(sp)))

# --- wipe the scene, keep only data computed above
bpy.ops.wm.read_factory_settings(use_empty=True)
sc = bpy.context.scene; sc.render.fps = 60; sc.render.fps_base = 1.0
def make_armature(name):
    arm = bpy.data.armatures.new(name); ob = bpy.data.objects.new(name, arm); sc.collection.objects.link(ob)
    bpy.context.view_layer.objects.active = ob
    bpy.ops.object.mode_set(mode='EDIT')
    for n in order:
        b = arm.edit_bones.new(nice(n)); b.head, b.tail = geo[n]; b.matrix = rest[n]; b.length = (geo[n][1]-geo[n][0]).length
        b.use_deform = True
        p = parent_of(n)
        if p: b.parent = arm.edit_bones[nice(p)]; b.use_connect = False
    bpy.ops.object.mode_set(mode='OBJECT')
    worst = max((arm.bones[nice(n)].matrix_local.translation - rest[n].translation).length for n in order)
    ang = max(arm.bones[nice(n)].matrix_local.to_quaternion().rotation_difference(rest[n].to_quaternion()).angle for n in order)
    assert worst < 1e-3 and (ang < 1e-2 or abs(ang-2*math.pi) < 1e-2), (worst, ang)
    return ob
def export(path, objs, anim):
    for o in sc.objects: o.select_set(o in objs)
    bpy.context.view_layer.objects.active = objs[0]
    bpy.ops.export_scene.fbx(filepath=path, use_selection=True, object_types={'ARMATURE','MESH','EMPTY'}, global_scale=1.0,
        apply_unit_scale=True, apply_scale_options='FBX_SCALE_UNITS', axis_forward='-Z', axis_up='Y', bake_space_transform=False,
        use_mesh_modifiers=False, mesh_smooth_type='FACE', add_leaf_bones=False, primary_bone_axis='Y', secondary_bone_axis='X',
        use_armature_deform_only=False, bake_anim=anim, bake_anim_use_all_bones=True, bake_anim_use_nla_strips=False,
        bake_anim_use_all_actions=False, bake_anim_force_startend_keying=True, bake_anim_step=1.0, bake_anim_simplify_factor=0.0,
        path_mode='STRIP', embed_textures=False, use_tspace=False)
# --- clips
for clip, frames in baked.items():
    ob = make_armature('Armature')
    ob.animation_data_create(); act = bpy.data.actions.new(clip); ob.animation_data.action = act
    sc.frame_start, sc.frame_end = 0, len(frames)-1
    local_rest = {}
    for n in order:
        p = parent_of(n); local_rest[n] = (rest[p].inverted() @ rest[n]) if p else rest[n]
        ob.pose.bones[nice(n)].rotation_mode = 'QUATERNION'
    prev = {}
    for i, pose in enumerate(frames):
        for n in order:
            p = parent_of(n); lp = (pose[p].inverted() @ pose[n]) if p else pose[n]
            basis = local_rest[n].inverted() @ lp
            pb = ob.pose.bones[nice(n)]; q = basis.to_quaternion()
            if n in prev and prev[n].dot(q) < 0: q.negate()
            prev[n] = q.copy(); pb.location = basis.translation; pb.rotation_quaternion = q
            pb.keyframe_insert('location', frame=i); pb.keyframe_insert('rotation_quaternion', frame=i)
    for fc in act.fcurves:
        for k in fc.keyframe_points: k.interpolation = 'LINEAR'
    # Unity folds a file's only root object away, which would drop 'Armature' from the clip's bone
    # paths; a second root keeps them the same as in the character files
    ref = bpy.data.objects.new('Reference', None); sc.collection.objects.link(ref)
    export(os.path.join(out, clip+'.fbx'), [ob, ref], True)
    bpy.data.objects.remove(ref); bpy.data.objects.remove(ob); bpy.data.actions.remove(act)
# --- characters
NECK0, NECK1 = 1.42, 1.50
for f in sorted(os.listdir(fbxdir)):
    if not f.startswith('SM_') or not f.endswith('.fbx'): continue
    before = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=os.path.join(fbxdir, f), use_anim=False)
    new = [o for o in bpy.data.objects if o not in before]
    meshes = [o for o in new if o.type == 'MESH']
    ob = make_armature('Armature')
    for o in meshes:
        mw = o.matrix_world.copy(); o.parent = None; o.matrix_world = mw
    bpy.context.view_layer.update()
    for o in meshes:
        for x in sc.objects: x.select_set(x == o)
        bpy.context.view_layer.objects.active = o
        if o.data.users > 1: o.data = o.data.copy()
        bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
        low = o.name.lower(); body = any(k in low for k in ('feet','hands','pants','shirt'))
        human = 'Human' in f
        rigid = any(k in low for k in ('eye','teeth','tongue'))
        o.vertex_groups.clear(); groups = {}
        worst = 0
        for v in o.data.vertices:
            co, idx, d = kd.find(v.co)
            if body or human:
                worst = max(worst, d); w = weights[idx]
            elif rigid:
                w = {'DEF-spine.006': 1.0}
            else:
                t = max(0.0, min(1.0, (v.co.z-NECK0)/(NECK1-NECK0))); t = t*t*(3-2*t)
                neck = {k: x for k, x in weights[idx].items() if k.startswith('DEF-spine') or 'shoulder' in k}
                w = {k: x*(1-t) for k, x in norm4(neck or {'DEF-spine.004': 1}).items()}
                w['DEF-spine.006'] = w.get('DEF-spine.006', 0) + t
            for n, x in norm4(w).items():
                g = groups.get(n) or o.vertex_groups.new(name=nice(n)); groups[n] = g
                g.add([v.index], x, 'REPLACE')
        m = o.modifiers.new('Armature', 'ARMATURE'); m.object = ob
        o.parent = ob
        print(f, o.name, 'verts', len(o.data.vertices), 'max match distance %.5f' % worst if (body or human) else 'head')
    export(os.path.join(out, f.replace('SM_', 'SK_')), [ob]+meshes, False)
    for o in list(sc.objects): bpy.data.objects.remove(o)
    for me in list(bpy.data.meshes): bpy.data.meshes.remove(me)
