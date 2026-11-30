using System.Collections.Generic;
using System.IO;
using BusDriver.Core.Data;
using BusDriver.Core.Util;
using BusDriver.Editor.Builders;
using BusDriver.Gameplay.Views;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using static BusDriver.Editor.Builders.BuilderUtil;

namespace BusDriver.Editor.Art {
    // Turns the delivered characters (Assets/BusDriverAssets) into game views:
    //   1. The delivered materials are Built-in Standard, which URP draws magenta; they become URP Lit
    //      in place, so every reference to them survives.
    //   2. Art/Characters/Meshes/SK_* are the delivered SM_* meshes skinned to the skeleton of
    //      HUMAN_ani_for_export.blend, and Art/Characters/Animations/A_* are its clips
    //      (tools/art/rig_characters.py makes both). The delivered meshes themselves stay untouched.
    //   3. One View_* prefab per character (AnimatedPassengerView), dressed in the materials of its
    //      delivered prefab, a scare head per monster, and the human wardrobe.
    //   4. Every look gets the human view, and each monster its true form and scare head.
    // Safe to run again at any time; not part of Build All, because nothing it writes is in Generated.
    public static class CharacterArtBuilder {
        public const string Delivered = "Assets/BusDriverAssets";
        public const string Root = "Assets/Art/Characters";
        public const string MeshFolder = Root + "/Meshes";
        public const string ClipFolder = Root + "/Animations";
        public const string PrefabFolder = Root + "/Prefabs";
        public const string ControllerPath = ClipFolder + "/AC_Passenger.controller";
        public const string OutfitsPath = "Assets/Data/Outfits/HumanOutfits.asset";
        public const string HumanViewPath = PrefabFolder + "/View_Human.prefab";

        // Measured on the seated idle: the pelvis underside is 0.539 m up and centred 0.22 m back. The
        // seat anchors sit toward the front of the cushion, so 0.14 m of that stays, to reach the backrest.
        static readonly Vector3 SeatedOffset = new Vector3(0f, -0.539f, 0.08f);
        // Stride length over cycle time of the walk clip
        const float WalkClipSpeed = 0.9f;
        // The scare anchors are 0.35–0.43 m from the viewer: the face is this wide, and this far in
        // front of the anchor
        const float ScareHeadWidth = 0.46f;
        const float ScareFaceForward = 0.1f;

        // Which delivered character each monster turns into. The Guest passes for human to the end.
        public static readonly KeyValuePair<string, string>[] MonsterArt = {
            new KeyValuePair<string, string>(MonsterIds.Gazer, "Glitcher"),
            new KeyValuePair<string, string>(MonsterIds.Starer, "Weeping"),
            new KeyValuePair<string, string>(MonsterIds.Mimic, "Mimic"),
            new KeyValuePair<string, string>(MonsterIds.Whisperer, "Whisperer"),
        };

        struct Clip {
            public string File;
            public string State;
            public bool Loop;
        }

        static readonly Clip[] Clips = {
            new Clip { File = "A_Passenger_Idle_Stand", State = AnimatedPassengerView.StandState, Loop = true },
            new Clip { File = "A_Passenger_Walk", State = AnimatedPassengerView.WalkState, Loop = true },
            new Clip { File = "A_Passenger_Sit_Down", State = AnimatedPassengerView.SitDownState },
            new Clip { File = "A_Passenger_Idle_Seated", State = AnimatedPassengerView.SeatedState, Loop = true },
            new Clip { File = "A_Monster_Sprint", State = AnimatedPassengerView.SprintState, Loop = true },
            // Delivered, imported, and not used yet: the boarding walk has no step-up moment
            new Clip { File = "A_Passenger_Get_On" },
            new Clip { File = "A_Passenger_Get_Off" },
        };

        [MenuItem("Tools/Bus Driver/Art/Build Character Art")]
        public static void Build() {
            EnsureFolder(PrefabFolder);
            ConvertMaterials();
            ImportModels();
            AnimatorController controller = BuildController();
            HumanOutfits outfits = BuildOutfits();
            GameObject human = BuildView("Human", controller, outfits);
            GameRootConfig config = AssetDatabase.LoadAssetAtPath<GameRootConfig>(GameRootConfig.AssetPath);
            foreach (PassengerLookDefinition look in config.looks) {
                if (look != null) {
                    look.artView = human;
                    EditorUtility.SetDirty(look);
                }
            }
            foreach (KeyValuePair<string, string> pair in MonsterArt) {
                MonsterDefinition monster = config.Monster(pair.Key);
                if (monster == null) {
                    Debug.LogError("CharacterArtBuilder: GameRootConfig has no monster " + pair.Key);
                    continue;
                }
                monster.artView = BuildView(pair.Value, controller, null);
                monster.scareHead = BuildScareHead(pair.Value);
                EditorUtility.SetDirty(monster);
            }
            AssetDatabase.SaveAssets();
            Debug.Log("[CHARACTER-ART] done");
        }

        // -------------------------------------------------------------- materials

        static void ConvertMaterials() {
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            foreach (string guid in AssetDatabase.FindAssets("t:Material", new[] { Delivered })) {
                Material material = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(guid));
                if (material == null || material.shader == lit) {
                    continue;
                }
                Texture map = material.GetTexture("_MainTex");
                Color color = material.GetColor("_Color");
                material.shader = lit;
                material.shaderKeywords = new string[0];
                material.SetTexture("_BaseMap", map);
                material.SetColor("_BaseColor", color);
                // As authored: the smoothness came from a map that wasn't delivered, scaled by 0
                material.SetTexture("_MetallicGlossMap", null);
                material.SetFloat("_Metallic", 0f);
                material.SetFloat("_Smoothness", 0f);
                EditorUtility.SetDirty(material);
            }
            AssetDatabase.SaveAssets();
        }

        // ----------------------------------------------------------------- import

        static void ImportModels() {
            foreach (string path in Directory.GetFiles(MeshFolder, "SK_*.fbx")) {
                Import(path.Replace('\\', '/'), null);
            }
            foreach (Clip clip in Clips) {
                Import(ClipFolder + "/" + clip.File + ".fbx", clip);
            }
        }

        static void Import(string path, Clip? clip) {
            ModelImporter importer = (ModelImporter)AssetImporter.GetAtPath(path);
            importer.globalScale = 1f;
            importer.useFileScale = true;
            // The root keeps Blender's −90° X turn, in the models and the clips alike, so they agree
            importer.bakeAxisConversion = false;
            importer.importCameras = false;
            importer.importLights = false;
            importer.importBlendShapes = false;
            importer.materialImportMode = ModelImporterMaterialImportMode.None;
            importer.optimizeGameObjects = false;
            importer.animationType = ModelImporterAnimationType.Generic;
            // Every character has the same bones, so the clips bind by path and need no avatar
            importer.avatarSetup = ModelImporterAvatarSetup.NoAvatar;
            importer.importAnimation = clip.HasValue;
            if (clip.HasValue) {
                importer.resampleCurves = true;
                importer.animationCompression = ModelImporterAnimationCompression.Optimal;
                importer.animationRotationError = 0.2f;
                importer.animationPositionError = 0.2f;
                ModelImporterClipAnimation[] takes = importer.defaultClipAnimations;
                if (takes.Length > 0) {
                    ModelImporterClipAnimation take = takes[0];
                    take.name = clip.Value.File;
                    take.loopTime = clip.Value.Loop;
                    take.lockRootRotation = true;
                    take.lockRootHeightY = true;
                    take.lockRootPositionXZ = true;
                    take.keepOriginalOrientation = true;
                    take.keepOriginalPositionY = true;
                    take.keepOriginalPositionXZ = true;
                    importer.clipAnimations = new[] { take };
                }else {
                    Debug.LogError("CharacterArtBuilder: no animation in " + path);
                }
            }
            importer.SaveAndReimport();
        }

        static AnimationClip LoadClip(string file) {
            foreach (Object asset in AssetDatabase.LoadAllAssetsAtPath(ClipFolder + "/" + file + ".fbx")) {
                AnimationClip clip = asset as AnimationClip;
                if (clip != null && clip.name == file) {
                    return clip;
                }
            }
            throw new FileNotFoundException("no clip " + file);
        }

        // Just the states: AnimatedPassengerView cross-fades between them itself
        static AnimatorController BuildController() {
            AnimatorController controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            if (controller == null) {
                controller = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
                controller.AddParameter(AnimatedPassengerView.WalkRate, AnimatorControllerParameterType.Float);
            }
            AnimatorStateMachine machine = controller.layers[0].stateMachine;
            foreach (Clip clip in Clips) {
                if (clip.State == null) {
                    continue;
                }
                AnimatorState state = null;
                foreach (ChildAnimatorState child in machine.states) {
                    if (child.state.name == clip.State) {
                        state = child.state;
                    }
                }
                if (state == null) {
                    state = machine.AddState(clip.State);
                }
                state.motion = LoadClip(clip.File);
                state.writeDefaultValues = true;
                if (clip.State == AnimatedPassengerView.WalkState) {
                    state.speedParameter = AnimatedPassengerView.WalkRate;
                    state.speedParameterActive = true;
                }
                if (clip.State == AnimatedPassengerView.SitDownState) {
                    // 0.82 s of clip in the 0.4 s a rider takes to sit
                    state.speed = 2f;
                }
                if (clip.State == AnimatedPassengerView.StandState) {
                    machine.defaultState = state;
                }
            }
            EditorUtility.SetDirty(controller);
            return controller;
        }

        // ---------------------------------------------------------------- wardrobe

        static HumanOutfits BuildOutfits() {
            EnsureFolder(Path.GetDirectoryName(OutfitsPath).Replace('\\', '/'));
            HumanOutfits outfits = GetOrCreateAsset<HumanOutfits>(OutfitsPath);
            outfits.skins = Wardrobe("M_Skin_");
            outfits.shirts = Wardrobe("M_shirt_");
            outfits.pants = Wardrobe("M_pants_");
            EditorUtility.SetDirty(outfits);
            return outfits;
        }

        // Every material of the kind in Materials/Humans, in name order: adding one there and running
        // this again is all it takes to add it to the wardrobe
        static Material[] Wardrobe(string prefix) {
            List<Material> found = new List<Material>();
            string folder = Delivered + "/Materials/Humans";
            foreach (string guid in AssetDatabase.FindAssets("t:Material", new[] { folder })) {
                Material material = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(guid));
                if (material != null && material.name.StartsWith(prefix, System.StringComparison.OrdinalIgnoreCase)) {
                    found.Add(material);
                }
            }
            found.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
            return found.ToArray();
        }

        // ------------------------------------------------------------------- views

        public static string ViewPath(string character) {
            return PrefabFolder + "/View_" + character + ".prefab";
        }

        public static string ScareHeadPath(string character) {
            return PrefabFolder + "/ScareHead_" + character + ".prefab";
        }

        static GameObject BuildView(string character, AnimatorController controller, HumanOutfits outfits) {
            GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(MeshFolder + "/SK_" + character + "_01.fbx");
            GameObject root = new GameObject("View_" + character);
            AnimatedPassengerView view = root.AddComponent<AnimatedPassengerView>();
            Transform rig = Group("Rig", root.transform).transform;
            Transform body = Group("Body", rig).transform;
            GameObject figure = (GameObject)PrefabUtility.InstantiatePrefab(model, body);
            figure.name = "Model";

            Animator animator = figure.GetComponent<Animator>();
            if (animator == null) {
                animator = figure.AddComponent<Animator>();
            }
            animator.runtimeAnimatorController = controller;
            animator.applyRootMotion = false;
            // LateUpdate turns bones on top of the pose, so the pose must be rewritten every frame
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

            Dictionary<string, Material> materials = DeliveredMaterials(character);
            List<Object> all = new List<Object>();
            List<Object> skin = new List<Object>();
            List<Object> shirt = new List<Object>();
            List<Object> pants = new List<Object>();
            foreach (SkinnedMeshRenderer part in figure.GetComponentsInChildren<SkinnedMeshRenderer>()) {
                string name = part.name.ToLowerInvariant();
                Material material = null;
                if (outfits == null) {
                    if (!materials.TryGetValue(name, out material)) {
                        Debug.LogError($"CharacterArtBuilder: the delivered {character} prefab has no part '{part.name}'");
                    }
                }else if (name.Contains("shirt")) {
                    shirt.Add(part);
                    material = outfits.shirts[0];
                }else if (name.Contains("pants")) {
                    pants.Add(part);
                    material = outfits.pants[0];
                }else {
                    skin.Add(part);
                    material = outfits.skins[0];
                }
                Material[] slots = new Material[part.sharedMesh.subMeshCount];
                for (int i = 0; i < slots.Length; i++) {
                    slots[i] = material;
                }
                part.sharedMaterials = slots;
                // Room for every pose, so a sprinting or seated figure is never culled by its rest bounds
                part.localBounds = new Bounds(Vector3.zero, Vector3.one * 3f);
                all.Add(part);
            }

            Transform head = Bone(figure, "spine_006");
            Transform face = Prop(new GameObject("Anchor_Face"), head, new Vector3(0f, 1.55f, 0.25f));
            GameObject eyes = new GameObject("Eyes");
            Prop(eyes, head, new Vector3(0.005f, 1.565f, 0.135f));
            foreach (float x in new[] { -0.032f, 0.032f }) {
                Prim(PrimitiveType.Sphere, x < 0f ? "EyeL" : "EyeR", eyes.transform, new Vector3(x, 0f, 0f), Vector3.one * 0.034f, MaterialLibraryBuilder.Get("Eye"));
            }
            GameObject hood = new GameObject("Hood");
            hood.AddComponent<MeshFilter>().sharedMesh = MeshBuilder.Get(MeshBuilder.HoodMeshName);
            hood.AddComponent<MeshRenderer>().sharedMaterial = MaterialLibraryBuilder.Get("Hood");
            hood.transform.localScale = Vector3.one * 0.85f;
            Prop(hood, head, new Vector3(0.005f, 1.5f, 0.045f));
            GameObject phone = Prim(PrimitiveType.Quad, "Phone", root.transform, Vector3.zero, new Vector3(0.07f, 0.13f, 1f), MaterialLibraryBuilder.Get("PhoneGlow"));
            phone.transform.localRotation = Quaternion.Euler(-30f, 180f, 0f);
            Prop(phone, head, new Vector3(0.02f, 1.4f, 0.3f));
            foreach (GameObject prop in new[] { eyes, hood, phone }) {
                prop.SetActive(false);
            }

            SetRef(view, "animator", animator);
            SetRef(view, "rig", rig);
            SetRef(view, "body", body);
            SetRef(view, "spine", Bone(figure, "spine_001"));
            SetRef(view, "neck", Bone(figure, "spine_004"));
            SetRef(view, "head", head);
            SetRef(view, "armLeft", Bone(figure, "upper_arm_L"));
            SetRef(view, "armRight", Bone(figure, "upper_arm_R"));
            SetRef(view, "face", face);
            SetRef(view, "eyes", eyes);
            SetRef(view, "hood", hood);
            SetRef(view, "phone", phone.GetComponent<Renderer>());
            SetVector(view, "seatedOffset", SeatedOffset);
            SetFloat(view, "walkClipSpeed", WalkClipSpeed);
            SetRef(view, "outfits", outfits);
            SetRefArray(view, "skinRenderers", skin.ToArray());
            SetRefArray(view, "shirtRenderers", shirt.ToArray());
            SetRefArray(view, "pantsRenderers", pants.ToArray());
            SetRefArray(view, "characterRenderers", all.ToArray());
            GameObject prefab = SaveOrOverwritePrefab(root, ViewPath(character));
            Object.DestroyImmediate(root);
            return prefab;
        }

        static Transform Bone(GameObject figure, string name) {
            foreach (Transform node in figure.GetComponentsInChildren<Transform>()) {
                if (node.name == name) {
                    return node;
                }
            }
            throw new System.InvalidOperationException(figure.name + " has no bone " + name);
        }

        // Places a prop by its position in the view at the bind pose, then hangs it on the bone
        static Transform Prop(GameObject prop, Transform bone, Vector3 inView) {
            prop.transform.position = inView;
            prop.transform.SetParent(bone, true);
            return prop.transform;
        }

        // Part name → the material the artist put on it in the delivered prefab
        static Dictionary<string, Material> DeliveredMaterials(string character) {
            Dictionary<string, Material> found = new Dictionary<string, Material>();
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Delivered + "/SM_" + character + "_01.prefab");
            if (prefab == null) {
                return found;
            }
            foreach (Renderer part in prefab.GetComponentsInChildren<Renderer>(true)) {
                found[part.name.ToLowerInvariant()] = part.sharedMaterial;
            }
            return found;
        }

        // The delivered head (with its eyes, teeth…) alone, centred, at scare size, +Z out of the face
        static GameObject BuildScareHead(string character) {
            GameObject source = (GameObject)PrefabUtility.InstantiatePrefab(
                AssetDatabase.LoadAssetAtPath<GameObject>(Delivered + "/SM_" + character + "_01.prefab"));
            GameObject root = new GameObject("ScareHead_" + character);
            Transform pivot = Group("Head", root.transform).transform;
            Bounds bounds = new Bounds();
            Bounds eyes = new Bounds();
            bool first = true;
            bool firstEye = true;
            foreach (MeshRenderer part in source.GetComponentsInChildren<MeshRenderer>()) {
                string name = part.name.ToLowerInvariant();
                if (name.Contains("feet") || name.Contains("hands") || name.Contains("pants") || name.Contains("shirt")) {
                    continue;
                }
                GameObject copy = new GameObject(part.name);
                copy.transform.SetParent(pivot, false);
                copy.transform.SetPositionAndRotation(part.transform.position, part.transform.rotation);
                copy.transform.localScale = part.transform.lossyScale;
                copy.AddComponent<MeshFilter>().sharedMesh = part.GetComponent<MeshFilter>().sharedMesh;
                MeshRenderer renderer = copy.AddComponent<MeshRenderer>();
                renderer.sharedMaterials = part.sharedMaterials;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                if (first) {
                    bounds = part.bounds;
                    first = false;
                }else {
                    bounds.Encapsulate(part.bounds);
                }
                if (name.StartsWith("sm_eye_")) {
                    if (firstEye) {
                        eyes = part.bounds;
                        firstEye = false;
                    }else {
                        eyes.Encapsulate(part.bounds);
                    }
                }
            }
            // Some heads sit on a long or crooked neck, so the frame is the eyes, not the bounds
            float scale = ScareHeadWidth / Mathf.Max(0.01f, bounds.size.x);
            Vector3 center = new Vector3(eyes.center.x, eyes.center.y - bounds.size.x * 0.1f, bounds.max.z);
            pivot.localScale = Vector3.one * scale;
            pivot.localPosition = -center * scale + new Vector3(0f, 0f, ScareFaceForward);
            // The cabin is dark and the scares flicker its lights, so the face brings its own
            Light light = Group("Face Light", root.transform).AddComponent<Light>();
            light.transform.localPosition = new Vector3(0.12f, -0.18f, 0.55f);
            light.type = LightType.Point;
            light.range = 1.1f;
            light.intensity = 0.5f;
            light.color = new Color(0.85f, 0.9f, 1f);
            light.shadows = LightShadows.None;
            SetLayerRecursively(root, Layers.ScareFx);
            GameObject prefab = SaveOrOverwritePrefab(root, ScareHeadPath(character));
            Object.DestroyImmediate(source);
            Object.DestroyImmediate(root);
            return prefab;
        }
    }
}
