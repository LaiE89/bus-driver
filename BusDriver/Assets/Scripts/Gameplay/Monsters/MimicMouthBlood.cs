using BusDriver.Gameplay.Passengers;
using BusDriver.Gameplay.Views;
using UnityEngine;
using UnityEngine.Rendering;

namespace BusDriver.Gameplay.Monsters {
    // Blood splats stuck to the mouth. Each kill adds another one, placed and turned
    // differently, and the set is rebuilt when the view is so a new face keeps them.
    public sealed class MimicMouthBlood : MonoBehaviour {
        const string TexturePath = "Textures/MimicMouthBlood";
        const int PatternSeed = 0x4D1C;
        // Used only when the mouth surface cannot be found. Below the face anchor and back
        // onto the lips; the anchor itself sits in front of the nose.
        static readonly Vector3 MouthFallback = new Vector3(0f, -0.045f, -0.125f);

        Material material;
        Mesh mesh;

        public static void Apply(Passenger passenger, int kills) {
            if (passenger == null || passenger.View == null || passenger.View.Face == null) {
                return;
            }
            Transform face = passenger.View.Face;
            Transform old = face.Find("MouthBlood");
            if (old != null) {
                Object.Destroy(old.gameObject);
            }
            if (kills <= 0) {
                return;
            }
            MouthPose(passenger.View, out Vector3 point, out Quaternion rotation);
            GameObject stain = new GameObject("MouthBlood");
            stain.transform.SetParent(face, false);
            stain.transform.SetPositionAndRotation(point, rotation);
            stain.layer = face.gameObject.layer;
            MimicMouthBlood blood = stain.AddComponent<MimicMouthBlood>();
            blood.Build(kills);
            RendererFlicker flicker = passenger.View.GetComponent<RendererFlicker>();
            if (flicker != null) {
                flicker.Refresh();
            }
        }

        void Build(int kills) {
            mesh = Quad();
            material = BloodMaterial(Mathf.Clamp01((kills - 1) / 4f));
            int count = Mathf.Min(2 + kills, 7);
            System.Random rng = new System.Random(PatternSeed);
            for (int i = 0; i < count; i++) {
                float angle = (float)rng.NextDouble() * Mathf.PI * 2f;
                float reach = Mathf.Lerp(0.004f, 0.028f, (float)rng.NextDouble());
                if (i == 0) {
                    reach *= 0.25f;
                }
                float size = Mathf.Lerp(0.026f, 0.055f, (float)rng.NextDouble());
                float roll = (float)rng.NextDouble() * 360f;
                GameObject patch = new GameObject("Splat");
                patch.transform.SetParent(transform, false);
                patch.transform.localPosition = new Vector3(Mathf.Cos(angle) * reach, Mathf.Sin(angle) * reach, i * 0.0004f);
                patch.transform.localRotation = Quaternion.Euler(0f, 0f, roll);
                patch.transform.localScale = new Vector3(size, size, 1f);
                patch.layer = gameObject.layer;
                MeshFilter filter = patch.AddComponent<MeshFilter>();
                filter.sharedMesh = mesh;
                MeshRenderer renderer = patch.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
            }
        }

        void OnDestroy() {
            if (material != null) {
                Destroy(material);
            }
            if (mesh != null) {
                Destroy(mesh);
            }
        }

        // The lips, just clear of the skin so the quad does not sink into it.
        static void MouthPose(PassengerViewBase view, out Vector3 point, out Quaternion rotation) {
            Transform face = view.Face;
            Vector3 origin = face.position - face.up * 0.042f + face.forward * 0.05f;
            Vector3 dir = -face.forward;
            if (ClosestSurface(view, origin, dir, 0.22f, out point, out Vector3 normal)
                && (point - face.position).sqrMagnitude < 0.09f) {
                if (Vector3.Dot(normal, face.forward) < 0f) {
                    normal = -normal;
                }
                point += normal * 0.0015f;
                rotation = Mathf.Abs(Vector3.Dot(normal, face.up)) > 0.95f
                    ? face.rotation
                    : Quaternion.LookRotation(normal, face.up);
                return;
            }
            point = face.TransformPoint(MouthFallback);
            rotation = face.rotation;
        }

        static bool ClosestSurface(PassengerViewBase view, Vector3 origin, Vector3 dir, float maxDistance, out Vector3 point, out Vector3 normal) {
            float best = maxDistance;
            point = origin;
            normal = -dir;
            bool hit = false;
            SkinnedMeshRenderer[] skinned = view.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            for (int i = 0; i < skinned.Length; i++) {
                if (!UseSurface(skinned[i].gameObject)) {
                    continue;
                }
                Mesh baked = new Mesh();
                skinned[i].BakeMesh(baked);
                hit |= ClosestOnMesh(baked, skinned[i].transform, origin, dir, ref best, ref point, ref normal);
                Object.Destroy(baked);
            }
            MeshFilter[] filters = view.GetComponentsInChildren<MeshFilter>(true);
            for (int i = 0; i < filters.Length; i++) {
                if (filters[i].sharedMesh == null || filters[i].GetComponent<SkinnedMeshRenderer>() != null) {
                    continue;
                }
                if (!UseSurface(filters[i].gameObject)) {
                    continue;
                }
                hit |= ClosestOnMesh(filters[i].sharedMesh, filters[i].transform, origin, dir, ref best, ref point, ref normal);
            }
            return hit;
        }

        static bool UseSurface(GameObject surface) {
            if (!surface.activeInHierarchy) {
                return false;
            }
            string name = surface.name.ToLowerInvariant();
            return name.IndexOf("eye") < 0 && name.IndexOf("hood") < 0 && name.IndexOf("phone") < 0;
        }

        static bool ClosestOnMesh(Mesh mesh, Transform space, Vector3 origin, Vector3 dir, ref float best, ref Vector3 point, ref Vector3 normal) {
            if (!mesh.isReadable) {
                return false;
            }
            Vector3[] vertices = mesh.vertices;
            int[] triangles = mesh.triangles;
            bool hit = false;
            for (int i = 0; i + 2 < triangles.Length; i += 3) {
                Vector3 a = space.TransformPoint(vertices[triangles[i]]);
                Vector3 b = space.TransformPoint(vertices[triangles[i + 1]]);
                Vector3 c = space.TransformPoint(vertices[triangles[i + 2]]);
                if (!RayTriangle(origin, dir, a, b, c, out float distance, out Vector3 faceNormal)) {
                    continue;
                }
                if (distance >= best) {
                    continue;
                }
                best = distance;
                point = origin + dir * distance;
                normal = faceNormal;
                hit = true;
            }
            return hit;
        }

        static bool RayTriangle(Vector3 origin, Vector3 dir, Vector3 a, Vector3 b, Vector3 c, out float distance, out Vector3 normal) {
            distance = 0f;
            normal = Vector3.Cross(b - a, c - a);
            float area = normal.magnitude;
            if (area < 1e-8f) {
                return false;
            }
            normal /= area;
            float denom = Vector3.Dot(normal, dir);
            if (Mathf.Abs(denom) < 1e-6f) {
                return false;
            }
            distance = Vector3.Dot(a - origin, normal) / denom;
            if (distance <= 0f) {
                return false;
            }
            Vector3 hit = origin + dir * distance;
            if (Vector3.Dot(Vector3.Cross(b - a, hit - a), normal) < 0f) {
                return false;
            }
            if (Vector3.Dot(Vector3.Cross(c - b, hit - b), normal) < 0f) {
                return false;
            }
            if (Vector3.Dot(Vector3.Cross(a - c, hit - c), normal) < 0f) {
                return false;
            }
            return true;
        }

        static Mesh Quad() {
            Mesh built = new Mesh();
            built.name = "MouthBlood";
            built.vertices = new[] {
                new Vector3(-0.5f, -0.5f, 0f),
                new Vector3(0.5f, -0.5f, 0f),
                new Vector3(0.5f, 0.5f, 0f),
                new Vector3(-0.5f, 0.5f, 0f),
            };
            built.uv = new[] {
                new Vector2(0f, 0f),
                new Vector2(1f, 0f),
                new Vector2(1f, 1f),
                new Vector2(0f, 1f),
            };
            built.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            built.RecalculateBounds();
            return built;
        }

        // The cabin shadow's unlit material is already in the build, so the decal keeps its blend.
        static Material BloodMaterial(float wet) {
            Color ink = new Color(1f, 1f, 1f, Mathf.Lerp(0.62f, 1f, wet));
            Material kept = Resources.Load<Material>("Materials/CabinShadow");
            Material mat = kept != null ? new Material(kept) : new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            Texture2D splat = Resources.Load<Texture2D>(TexturePath);
            if (splat != null) {
                if (mat.HasProperty("_BaseMap")) {
                    mat.SetTexture("_BaseMap", splat);
                }
                if (mat.HasProperty("_MainTex")) {
                    mat.SetTexture("_MainTex", splat);
                }
            }
            if (mat.HasProperty("_BaseColor")) {
                mat.SetColor("_BaseColor", ink);
            }
            if (mat.HasProperty("_Color")) {
                mat.SetColor("_Color", ink);
            }
            return mat;
        }
    }
}
