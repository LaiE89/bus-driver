using BusDriver.Core.Util;
using BusDriver.Gameplay.Flow;
using BusDriver.Gameplay.Player;
using UnityEngine;
using UnityEngine.Rendering;

namespace BusDriver.Gameplay.Sanity {
    // Dark red streaks around the bus while sanity is under 25. Unlit, so they tint the view
    // without lighting the landscape the way a bright fog colour does.
    public sealed class BloodRain : MonoBehaviour {
        const int Count = 90;
        const float FallMetresPerSecond = 18f;
        const float Height = 16f;
        const float HalfWidth = 7f;
        const float HalfLength = 18f;
        const float FadeSeconds = 3.5f;
        // Half the streak's height, so its bottom meets a roof instead of sinking in.
        const float StreakHalf = 0.425f;

        static readonly Color Blood = new Color(0.42f, 0.015f, 0.02f, 0.9f);
        static readonly int SurfaceMask = Layers.Mask(Layers.Bus) | Layers.Mask(Layers.World);

        ShiftServices shift;
        Transform[] streaks;
        float[] across;
        float[] along;
        float[] drop;
        Material material;
        Mesh quad;
        // 0 hidden … 1 a full downpour. Eases toward target when sanity crosses 25.
        float amount;
        float target;

        public void Init(ShiftServices services) {
            shift = services;
            if (streaks != null) {
                return;
            }
            material = BloodMaterial();
            quad = StreakMesh();
            streaks = new Transform[Count];
            across = new float[Count];
            along = new float[Count];
            drop = new float[Count];
            for (int i = 0; i < Count; i++) {
                float scatter = i * 0.6180339f;
                across[i] = (Frac(scatter) - 0.5f) * HalfWidth * 2f;
                along[i] = (Frac(scatter * 1.71f) - 0.5f) * HalfLength * 2f;
                drop[i] = Frac(scatter * 2.37f) * Height;
                streaks[i] = MakeStreak(i);
            }
            amount = 0f;
            target = 0f;
            ShowCount(0);
        }

        public void SetRaining(bool on) {
            target = on ? 1f : 0f;
        }

        void Update() {
            if (streaks == null) {
                return;
            }
            float speed = FadeSeconds > 0.01f ? 1f / FadeSeconds : 1f;
            amount = Mathf.MoveTowards(amount, target, speed * Time.deltaTime);
            int visible = Mathf.Clamp(Mathf.CeilToInt(Count * amount), 0, Count);
            ShowCount(visible);
            if (visible == 0 || shift == null || shift.Bus == null) {
                return;
            }
            Tint(amount);
            Transform bus = shift.Bus.transform;
            Vector3 right = bus.right;
            Vector3 forward = bus.forward;
            right.y = 0f;
            forward.y = 0f;
            if (right.sqrMagnitude < 0.0001f) {
                right = Vector3.right;
            }
            if (forward.sqrMagnitude < 0.0001f) {
                forward = Vector3.forward;
            }
            right.Normalize();
            forward.Normalize();
            Vector3 origin = bus.position;
            Quaternion face = Facing(forward);
            float step = FallMetresPerSecond * Time.deltaTime;
            for (int i = 0; i < visible; i++) {
                Vector3 column = origin + right * across[i] + forward * along[i];
                float proposed = drop[i] - step;
                // The first solid thing under this column: the roof, or the road beside the bus.
                if (proposed < SurfaceDrop(column)) {
                    proposed = Height;
                }
                drop[i] = proposed;
                Transform streak = streaks[i];
                if (streak == null) {
                    continue;
                }
                streak.position = column + Vector3.up * drop[i];
                streak.rotation = face;
            }
        }

        // How high the streak's pivot must stay so its bottom does not pass into a collider.
        float SurfaceDrop(Vector3 column) {
            Vector3 from = new Vector3(column.x, column.y + Height + 2f, column.z);
            if (!Physics.Raycast(from, Vector3.down, out RaycastHit hit, Height + 40f, SurfaceMask, QueryTriggerInteraction.Ignore)) {
                return 0f;
            }
            return hit.point.y - column.y + StreakHalf;
        }

        void ShowCount(int visible) {
            for (int i = 0; i < Count; i++) {
                if (streaks[i] == null) {
                    continue;
                }
                bool on = i < visible;
                if (streaks[i].gameObject.activeSelf != on) {
                    streaks[i].gameObject.SetActive(on);
                }
            }
        }

        void Tint(float strength) {
            if (material == null) {
                return;
            }
            Color ink = Blood;
            ink.a = Blood.a * Mathf.Clamp01(strength);
            if (material.HasProperty("_BaseColor")) {
                material.SetColor("_BaseColor", ink);
            }
            if (material.HasProperty("_Color")) {
                material.SetColor("_Color", ink);
            }
        }

        void OnDestroy() {
            if (material != null) {
                Destroy(material);
            }
            if (quad != null) {
                Destroy(quad);
            }
        }

        // The streak's face points back at the camera, so it stays a line from the driver's seat.
        Quaternion Facing(Vector3 fallbackForward) {
            Camera camera = ViewCamera();
            Vector3 forward = camera != null ? camera.transform.forward : fallbackForward;
            forward.y = 0f;
            if (forward.sqrMagnitude < 0.0001f) {
                forward = fallbackForward;
            }
            return Quaternion.LookRotation(-forward.normalized, Vector3.up);
        }

        Camera ViewCamera() {
            if (shift.Mode != null && shift.Mode.Mode == PlayerMode.OnFoot && shift.OnFootCamera != null) {
                return shift.OnFootCamera;
            }
            return shift.DriverCamera;
        }

        Transform MakeStreak(int index) {
            GameObject streak = new GameObject("BloodStreak");
            streak.transform.SetParent(transform, false);
            streak.transform.localScale = new Vector3(0.02f, 0.85f, 1f);
            MeshFilter filter = streak.AddComponent<MeshFilter>();
            filter.sharedMesh = quad;
            MeshRenderer renderer = streak.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            streak.name = "BloodStreak " + index;
            return streak.transform;
        }

        // The cabin shadow's unlit material, already in the build, tinted blood.
        static Material BloodMaterial() {
            Material kept = Resources.Load<Material>("Materials/CabinShadow");
            Material mat = kept != null ? new Material(kept) : new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            if (mat.HasProperty("_BaseColor")) {
                mat.SetColor("_BaseColor", Blood);
            }
            if (mat.HasProperty("_Color")) {
                mat.SetColor("_Color", Blood);
            }
            return mat;
        }

        static Mesh StreakMesh() {
            Mesh mesh = new Mesh();
            mesh.name = "BloodStreak";
            mesh.vertices = new[] {
                new Vector3(-0.5f, -0.5f, 0f),
                new Vector3(0.5f, -0.5f, 0f),
                new Vector3(0.5f, 0.5f, 0f),
                new Vector3(-0.5f, 0.5f, 0f),
            };
            mesh.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            mesh.RecalculateBounds();
            return mesh;
        }

        static float Frac(float value) {
            return value - Mathf.Floor(value);
        }
    }
}
