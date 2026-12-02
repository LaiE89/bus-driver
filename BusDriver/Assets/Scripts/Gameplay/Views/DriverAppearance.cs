using BusDriver.Core.Data;
using BusDriver.Core.Rules;
using BusDriver.Gameplay.Player;
using UnityEngine;

namespace BusDriver.Gameplay.Views {
    // The player's body and the menu's waiting rider use the human art view. The driver wears a
    // blue shirt, blue pants and a blue cap. The greybox capsules stay in the prefab for the
    // builder tests and are hidden once this has dressed the figure.
    public static class DriverAppearance {
        // M_Skin_04: the straight mouth and level eyes. The other skins smile or frown.
        const int DeadpanSkin = 3;
        static readonly Color ShirtBlue = new Color(0.16f, 0.34f, 0.72f, 1f);
        static readonly Color PantsBlue = new Color(0.08f, 0.16f, 0.40f, 1f);
        static readonly Color CapBlue = new Color(0.12f, 0.28f, 0.62f, 1f);
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int ColorId = Shader.PropertyToID("_Color");

        public static void DressDriver(Transform avatarRoot, GameRootConfig config, PassengerPose pose) {
            GameObject prefab = HumanPrefab(config);
            if (avatarRoot == null || prefab == null || avatarRoot.GetComponentInChildren<AnimatedPassengerView>(true) != null) {
                return;
            }
            AnimatedPassengerView view = Object.Instantiate(prefab, avatarRoot).GetComponent<AnimatedPassengerView>();
            if (view == null) {
                return;
            }
            view.name = "Driver";
            view.transform.localPosition = Vector3.zero;
            view.transform.localRotation = Quaternion.identity;
            view.Configure(null, new Outfit(DeadpanSkin, 0, 0));
            PaintUniform(view);
            AddCap(view);
            if (pose == PassengerPose.Seated) {
                view.HoldWheel();
            }
            view.SetPose(pose);
            HideGreybox(avatarRoot, view.transform);
            PlayerAvatarVisuals.ApplyCullLayer(avatarRoot);
        }

        // The figure already standing at the menu stop. Keeps its name so the diorama test still finds it.
        public static void DressMenuFigure(GameObject figure, GameRootConfig config) {
            if (figure == null || figure.GetComponentInChildren<AnimatedPassengerView>(true) != null) {
                return;
            }
            GameObject prefab = HumanPrefab(config);
            if (prefab == null) {
                return;
            }
            PassengerLookDefinition look = config != null ? config.Look("look06") : null;
            AnimatedPassengerView view = Object.Instantiate(prefab, figure.transform.parent).GetComponent<AnimatedPassengerView>();
            if (view == null) {
                return;
            }
            view.name = figure.name;
            view.transform.localPosition = figure.transform.localPosition;
            view.transform.localRotation = figure.transform.localRotation;
            view.transform.localScale = figure.transform.localScale;
            view.Configure(look, new Outfit(0, 0, 0));
            view.SetPose(PassengerPose.Standing);
            Object.Destroy(figure);
        }

        public static GameObject HumanPrefab(GameRootConfig config) {
            if (config == null || config.looks == null) {
                return null;
            }
            for (int i = 0; i < config.looks.Length; i++) {
                if (config.looks[i] != null && config.looks[i].artView != null) {
                    return config.looks[i].artView;
                }
            }
            return null;
        }

        static void PaintUniform(AnimatedPassengerView view) {
            Material source = FirstMaterial(view);
            if (source == null) {
                return;
            }
            Material shirt = Clone(source, ShirtBlue);
            Material pants = Clone(source, PantsBlue);
            foreach (Renderer part in view.GetComponentsInChildren<Renderer>(true)) {
                string name = part.name.ToLowerInvariant();
                if (name.Contains("shirt")) {
                    Fill(part, shirt);
                }else if (name.Contains("pants")) {
                    Fill(part, pants);
                }
            }
        }

        static void AddCap(AnimatedPassengerView view) {
            if (view.Head == null) {
                return;
            }
            Material cloth = Solid(FirstMaterial(view), CapBlue);
            Color bandColor = CapBlue * 0.72f;
            bandColor.a = 1f;
            Material band = Solid(FirstMaterial(view), bandColor);
            // The face sits at about (0, 1.56, 0.14) in the standing view. Hang the cap there,
            // on the head bone, before the body drops into the seat so it stays on the skull.
            Transform cap = new GameObject("Cap").transform;
            cap.SetPositionAndRotation(view.transform.TransformPoint(new Vector3(0f, 1.7f, 0.05f)), view.transform.rotation);
            cap.SetParent(view.Head, true);
            Piece(cap, "Crown", PrimitiveType.Sphere, new Vector3(0f, -0.01f, 0f), Quaternion.identity, new Vector3(0.19f, 0.15f, 0.2f), cloth);
            Piece(cap, "Band", PrimitiveType.Sphere, new Vector3(0f, -0.055f, 0.005f), Quaternion.identity, new Vector3(0.2f, 0.035f, 0.205f), band);
            AddBill(cap, cloth);
        }

        // A visor, not a disc: it starts on the front of the band and sticks forward, shorter at
        // the corners, with the tip curled down.
        static void AddBill(Transform cap, Material cloth) {
            GameObject bill = new GameObject("Brim");
            bill.transform.SetParent(cap, false);
            bill.transform.localPosition = new Vector3(0f, -0.05f, 0f);
            bill.transform.localRotation = Quaternion.Euler(8f, 0f, 0f);
            MeshFilter filter = bill.AddComponent<MeshFilter>();
            filter.sharedMesh = BillMesh();
            MeshRenderer renderer = bill.AddComponent<MeshRenderer>();
            if (cloth != null) {
                Material mat = new Material(cloth);
                if (mat.HasProperty("_Cull")) {
                    mat.SetFloat("_Cull", 0f);
                }
                renderer.sharedMaterial = mat;
            }
        }

        static Mesh BillMesh() {
            const int Across = 12;
            const int Deep = 5;
            float half = 46f * Mathf.Deg2Rad;
            float band = 0.098f;
            float reach = 0.07f;
            var verts = new System.Collections.Generic.List<Vector3>();
            var uvs = new System.Collections.Generic.List<Vector2>();
            for (int j = 0; j <= Deep; j++) {
                float v = j / (float)Deep;
                for (int i = 0; i <= Across; i++) {
                    float t = i / (float)Across;
                    float ang = Mathf.Lerp(-half, half, t);
                    float side = Mathf.Abs(t * 2f - 1f);
                    float len = reach * Mathf.Lerp(1f, 0.28f, side * side);
                    float r = band + len * v;
                    verts.Add(new Vector3(Mathf.Sin(ang) * r, -0.02f * v * v, Mathf.Cos(ang) * r));
                    uvs.Add(new Vector2(t, v));
                }
            }
            var tris = new System.Collections.Generic.List<int>();
            int row = Across + 1;
            for (int j = 0; j < Deep; j++) {
                for (int i = 0; i < Across; i++) {
                    int a = j * row + i;
                    tris.Add(a);
                    tris.Add(a + 1);
                    tris.Add(a + row);
                    tris.Add(a + 1);
                    tris.Add(a + row + 1);
                    tris.Add(a + row);
                }
            }
            Mesh mesh = new Mesh();
            mesh.name = "CapBill";
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        static Material Solid(Material source, Color color) {
            if (source == null) {
                return null;
            }
            Material copy = Clone(source, color);
            if (copy.HasProperty("_BaseMap")) {
                copy.SetTexture("_BaseMap", null);
            }
            if (copy.HasProperty("_MainTex")) {
                copy.SetTexture("_MainTex", null);
            }
            return copy;
        }

        static Transform Piece(Transform parent, string name, PrimitiveType shape, Vector3 localPos, Quaternion localRot, Vector3 scale, Material material) {
            GameObject piece = GameObject.CreatePrimitive(shape);
            piece.name = name;
            Object.Destroy(piece.GetComponent<Collider>());
            piece.transform.SetParent(parent, false);
            piece.transform.localPosition = localPos;
            piece.transform.localRotation = localRot;
            piece.transform.localScale = scale;
            if (material != null) {
                piece.GetComponent<Renderer>().sharedMaterial = material;
            }
            return piece.transform;
        }

        static void HideGreybox(Transform avatarRoot, Transform art) {
            foreach (Renderer part in avatarRoot.GetComponentsInChildren<Renderer>(true)) {
                if (part.transform == art || part.transform.IsChildOf(art)) {
                    continue;
                }
                part.enabled = false;
            }
        }

        static Material FirstMaterial(AnimatedPassengerView view) {
            foreach (Renderer part in view.GetComponentsInChildren<Renderer>(true)) {
                if (part.sharedMaterial != null) {
                    return part.sharedMaterial;
                }
            }
            return null;
        }

        static Material Clone(Material source, Color color) {
            Material copy = new Material(source);
            if (copy.HasProperty(BaseColorId)) {
                copy.SetColor(BaseColorId, color);
            }
            if (copy.HasProperty(ColorId)) {
                copy.SetColor(ColorId, color);
            }
            return copy;
        }

        static void Fill(Renderer part, Material material) {
            Material[] slots = part.sharedMaterials;
            for (int i = 0; i < slots.Length; i++) {
                slots[i] = material;
            }
            part.sharedMaterials = slots;
        }
    }
}
