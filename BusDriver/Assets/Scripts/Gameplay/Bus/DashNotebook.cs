using System;
using BusDriver.Core.Data;
using BusDriver.Core.Util;
using BusDriver.Gameplay.Flow;
using BusDriver.Gameplay.Player;
using BusDriver.Gameplay.Shift;
using TMPro;
using UnityEngine;

namespace BusDriver.Gameplay.Bus {
    // A notebook on the driver's side window. Looking at it and pressing interact opens the pages.
    // The bus keeps driving; the same button closes the pages.
    public sealed class DashNotebook : MonoBehaviour {
        public bool IsOpen { get; private set; }
        public bool LookedAt { get; private set; }
        public event Action OnChanged;

        const float LookReach = 2.5f;

        ShiftServices shift;
        CCTVSystem cctv;
        BoxCollider trigger;
        Material coverMaterial;
        Material pageMaterial;
        // The window size the book was fitted to. A build's camera aspect is not the game view's
        // until the player window exists, so the first fit is redone once that size is real.
        int fittedWidth;
        int fittedHeight;

        public void Init(ShiftServices services) {
            shift = services;
            services.Notebook = this;
            cctv = services.Cctv;
            if (services.Mode != null) {
                services.Mode.OnModeChanged += HandleMode;
            }
            if (services.Director != null) {
                services.Director.OnStateChanged += HandleState;
            }
            Place();
            BuildMesh();
        }

        void OnDestroy() {
            if (shift != null && shift.Mode != null) {
                shift.Mode.OnModeChanged -= HandleMode;
            }
            if (shift != null && shift.Director != null) {
                shift.Director.OnStateChanged -= HandleState;
            }
            if (coverMaterial != null) {
                Destroy(coverMaterial);
            }
            if (pageMaterial != null) {
                Destroy(pageMaterial);
            }
        }

        void HandleMode(PlayerMode mode) {
            if (mode != PlayerMode.Driving) {
                Close();
            }
        }

        void HandleState(ShiftState state) {
            if (state != ShiftState.Driving) {
                Close();
            }
        }

        void LateUpdate() {
            Refit();
            LookedAt = !IsOpen && CanSee();
        }

        // FitOnPane reads the camera frustum. In the editor that is already the game view. In a
        // build the camera still has the default window until the real resolution is applied, and
        // a fit made then does not sit on the pane the way it does in the editor.
        void Refit() {
            Camera cam = shift != null ? shift.DriverCamera : null;
            if (cam == null || cam.pixelWidth <= 1 || cam.pixelHeight <= 1) {
                return;
            }
            if (cam.pixelWidth == fittedWidth && cam.pixelHeight == fittedHeight) {
                return;
            }
            Place();
            fittedWidth = cam.pixelWidth;
            fittedHeight = cam.pixelHeight;
        }

        // The seated interact button. True when this press opened the book, so the door does not
        // also take it.
        public bool TryOpen() {
            if (IsOpen || !LookedAt) {
                return false;
            }
            if (shift.Cabin != null && shift.Cabin.PassengerAtDoor != null) {
                return false;
            }
            Open();
            return true;
        }

        public void Open() {
            if (IsOpen || shift == null) {
                return;
            }
            IsOpen = true;
            LookedAt = false;
            if (shift.Game != null && shift.Game.Audio != null) {
                shift.Game.Audio.Play(SoundIds.UiClick);
            }
            if (OnChanged != null) {
                OnChanged();
            }
        }

        public void Close() {
            if (!IsOpen) {
                return;
            }
            IsOpen = false;
            if (shift != null && shift.Game != null && shift.Game.Audio != null) {
                shift.Game.Audio.Play(SoundIds.UiClick);
            }
            if (OnChanged != null) {
                OnChanged();
            }
        }

        bool CanSee() {
            if (shift == null || shift.Mode == null || shift.Mode.Mode != PlayerMode.Driving) {
                return false;
            }
            if (shift.Director != null && shift.Director.State != ShiftState.Driving) {
                return false;
            }
            if (shift.Game != null && shift.Game.Pause.IsPaused) {
                return false;
            }
            if (cctv != null && cctv.IsViewingCCTV) {
                return false;
            }
            Camera cam = shift.DriverCamera;
            if (cam == null || trigger == null) {
                return false;
            }
            // The pane and the pillar sit in front of a book stuck to the glass, so a scene ray
            // never reaches it. Test this trigger on its own.
            Ray ray = new Ray(cam.transform.position, cam.transform.forward);
            RaycastHit hit;
            return trigger.Raycast(ray, out hit, LookReach);
        }

        // Propped on the driver's side window, in the marked pane beside the pillar.
        // This object is never the bus itself. The cover faces the cabin.
        void Place() {
            Transform bus = shift.Bus.transform;
            if (transform == bus) {
                return;
            }
            Camera cam = shift.DriverCamera;
            Vector3 world = bus.TransformPoint(new Vector3(-1.2f, 1.7f, 4.6f));
            Quaternion rot = Quaternion.LookRotation(bus.right, bus.up);
            Vector3 scale = Vector3.one;
            if (cam != null) {
                cam.ResetAspect();
                FitOnPane(cam, bus, ref world, ref rot, ref scale);
            }
            transform.SetParent(bus, false);
            transform.SetPositionAndRotation(world, rot);
            transform.localScale = scale;
            gameObject.name = "DashNotebook";
        }

        // The marked quad, viewport coordinates with y measured from the bottom.
        void FitOnPane(Camera cam, Transform bus, ref Vector3 world, ref Quaternion rot, ref Vector3 scale) {
            Vector3 planePoint;
            Vector3 inward;
            if (!DriverPane(bus, cam, out planePoint, out inward)) {
                planePoint = cam.ViewportPointToRay(new Vector3(0.27f, 0.39f, 0f)).GetPoint(0.9f);
                inward = cam.transform.position - planePoint;
            }
            Vector3 topLeft;
            Vector3 topRight;
            Vector3 bottomLeft;
            Vector3 bottomRight;
            if (!OnPlane(cam, 0.221f, 0.468f, planePoint, inward, out topLeft)
                || !OnPlane(cam, 0.281f, 0.535f, planePoint, inward, out topRight)
                || !OnPlane(cam, 0.260f, 0.182f, planePoint, inward, out bottomLeft)
                || !OnPlane(cam, 0.320f, 0.182f, planePoint, inward, out bottomRight)) {
                return;
            }
            Vector3 right = (topRight + bottomRight) * 0.5f - (topLeft + bottomLeft) * 0.5f;
            Vector3 up = (topLeft + topRight) * 0.5f - (bottomLeft + bottomRight) * 0.5f;
            if (right.sqrMagnitude < 0.0004f || up.sqrMagnitude < 0.0004f) {
                return;
            }
            Vector3 cover = Vector3.Cross(right.normalized, up.normalized);
            if (Vector3.Dot(cover, inward) < 0f) {
                right = -right;
                cover = -cover;
            }
            // The cover mesh is 0.18 wide and 0.24 tall. Its back is the local origin.
            world = (topLeft + topRight + bottomLeft + bottomRight) * 0.25f + inward.normalized * 0.05f;
            rot = Quaternion.LookRotation(-up.normalized, cover.normalized);
            scale = new Vector3(
                Mathf.Clamp(right.magnitude / 0.18f, 0.45f, 2.5f),
                1f,
                Mathf.Clamp(up.magnitude / 0.24f, 0.45f, 2.5f));
        }

        // Inner face of the driver's side window. Inward points into the cabin.
        bool DriverPane(Transform bus, Camera cam, out Vector3 point, out Vector3 inward) {
            point = default;
            inward = bus.right;
            Transform frame = FindNamed(bus, "SM_WindowFrame_Driver_00");
            Renderer pane = frame != null ? frame.GetComponent<Renderer>() : null;
            if (pane == null) {
                pane = LeftPane(bus, cam);
            }
            if (pane == null) {
                return false;
            }
            Bounds box = pane.bounds;
            Vector3 toward = cam.transform.position - box.center;
            inward = bus.right;
            if (Vector3.Dot(toward, inward) < 0f) {
                inward = -inward;
            }
            float half = Mathf.Abs(box.extents.x * inward.x) + Mathf.Abs(box.extents.y * inward.y) + Mathf.Abs(box.extents.z * inward.z);
            point = box.center + inward * half;
            return true;
        }

        Renderer LeftPane(Transform bus, Camera cam) {
            Renderer[] renderers = bus.GetComponentsInChildren<Renderer>(true);
            Renderer best = null;
            float bestScore = float.MaxValue;
            Vector3 left = -cam.transform.right;
            for (int i = 0; i < renderers.Length; i++) {
                string name = renderers[i].name;
                if (name.IndexOf("Window_Side", StringComparison.Ordinal) < 0) {
                    continue;
                }
                Vector3 fromEye = renderers[i].bounds.center - cam.transform.position;
                if (Vector3.Dot(fromEye, left) < 0.02f) {
                    continue;
                }
                float score = fromEye.sqrMagnitude;
                if (score < bestScore) {
                    bestScore = score;
                    best = renderers[i];
                }
            }
            return best;
        }

        static bool OnPlane(Camera cam, float viewportX, float viewportY, Vector3 point, Vector3 normal, out Vector3 hit) {
            Ray ray = cam.ViewportPointToRay(new Vector3(viewportX, viewportY, 0f));
            hit = default;
            float denom = Vector3.Dot(ray.direction, normal);
            if (Mathf.Abs(denom) < 0.00001f) {
                return false;
            }
            float distance = Vector3.Dot(point - ray.origin, normal) / denom;
            if (distance < 0.15f || distance > 2.8f) {
                return false;
            }
            hit = ray.GetPoint(distance);
            return true;
        }

        static Transform FindNamed(Transform root, string name) {
            Transform[] all = root.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < all.Length; i++) {
                if (all[i].name == name) {
                    return all[i];
                }
            }
            return null;
        }

        void BuildMesh() {
            trigger = gameObject.AddComponent<BoxCollider>();
            trigger.isTrigger = true;
            trigger.size = new Vector3(0.22f, 0.28f, 0.28f);
            trigger.center = new Vector3(0f, 0.02f, 0f);
            gameObject.layer = Layers.BusInterior;

            // An opaque bus material. CabinShadow is a see-through unlit, and copying it left the book ghostly.
            Material source = LitSource();
            if (source == null) {
                source = Resources.Load<Material>("Materials/CabinShadow");
            }
            coverMaterial = source != null ? new Material(source) : null;
            pageMaterial = source != null ? new Material(source) : null;
            Paint(coverMaterial, new Color(0.28f, 0.16f, 0.09f, 1f));
            Paint(pageMaterial, new Color(0.9f, 0.86f, 0.74f, 1f));

            // The cover is the local Y slab. The title on it faces -Y, into the cabin.
            Slab("Pages", new Vector3(0.16f, 0.012f, 0.22f), new Vector3(0f, 0.006f, 0f), pageMaterial);
            Slab("Cover", new Vector3(0.18f, 0.008f, 0.24f), new Vector3(0f, 0.016f, 0f), coverMaterial);
            AddTitle();
        }

        void AddTitle() {
            GameObject title = new GameObject("Title");
            title.layer = Layers.BusInterior;
            title.transform.SetParent(transform, false);
            title.transform.localPosition = new Vector3(0f, 0.022f, 0f);
            // Local +Y points at the glass, so the glyphs face the other way, into the cabin.
            // Up the page is local -Z, which Place aligns with the top of the book.
            title.transform.localRotation = Quaternion.LookRotation(Vector3.down, Vector3.back);
            title.transform.localScale = Vector3.one * 0.05f;
            TextMeshPro label = title.AddComponent<TextMeshPro>();
            label.text = "Notes";
            label.fontSize = 8f;
            label.fontStyle = FontStyles.Bold;
            label.alignment = TextAlignmentOptions.Center;
            label.color = new Color(0.82f, 0.74f, 0.58f, 1f);
            label.rectTransform.sizeDelta = new Vector2(3.2f, 1.1f);
            if (TMP_Settings.defaultFontAsset != null) {
                label.font = TMP_Settings.defaultFontAsset;
            }
        }

        void Slab(string slabName, Vector3 scale, Vector3 localPos, Material material) {
            GameObject slab = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Collider primitive = slab.GetComponent<Collider>();
            if (primitive != null) {
                DestroyImmediate(primitive);
            }
            slab.name = slabName;
            slab.layer = Layers.BusInterior;
            slab.transform.SetParent(transform, false);
            slab.transform.localPosition = localPos;
            slab.transform.localRotation = Quaternion.identity;
            slab.transform.localScale = scale;
            Renderer renderer = slab.GetComponent<Renderer>();
            if (renderer == null) {
                return;
            }
            if (material != null) {
                renderer.sharedMaterial = material;
            }
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }

        Material LitSource() {
            if (shift.Bus == null) {
                return null;
            }
            Renderer[] renderers = shift.Bus.GetComponentsInChildren<Renderer>(true);
            Material fallback = null;
            for (int i = 0; i < renderers.Length; i++) {
                Material mat = renderers[i].sharedMaterial;
                if (mat == null || !mat.HasProperty("_BaseColor")) {
                    continue;
                }
                if (fallback == null) {
                    fallback = mat;
                }
                if (mat.renderQueue < 2500 && renderers[i].name.IndexOf("Glass", System.StringComparison.OrdinalIgnoreCase) < 0) {
                    return mat;
                }
            }
            return fallback;
        }

        static void Paint(Material mat, Color color) {
            if (mat == null) {
                return;
            }
            if (mat.HasProperty("_BaseMap")) {
                mat.SetTexture("_BaseMap", null);
            }
            if (mat.HasProperty("_MainTex")) {
                mat.SetTexture("_MainTex", null);
            }
            if (mat.HasProperty("_BaseColor")) {
                mat.SetColor("_BaseColor", color);
            }
            if (mat.HasProperty("_Color")) {
                mat.SetColor("_Color", color);
            }
            if (mat.HasProperty("_Smoothness")) {
                mat.SetFloat("_Smoothness", 0.18f);
            }
            if (mat.HasProperty("_Metallic")) {
                mat.SetFloat("_Metallic", 0f);
            }
            if (mat.HasProperty("_EmissionColor")) {
                mat.SetColor("_EmissionColor", Color.black);
            }
            mat.SetOverrideTag("RenderType", "Opaque");
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Geometry;
            if (mat.HasProperty("_Surface")) {
                mat.SetFloat("_Surface", 0f);
            }
            if (mat.HasProperty("_Blend")) {
                mat.SetFloat("_Blend", 0f);
            }
            if (mat.HasProperty("_SrcBlend")) {
                mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.One);
            }
            if (mat.HasProperty("_DstBlend")) {
                mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.Zero);
            }
            if (mat.HasProperty("_SrcBlendAlpha")) {
                mat.SetFloat("_SrcBlendAlpha", (float)UnityEngine.Rendering.BlendMode.One);
            }
            if (mat.HasProperty("_DstBlendAlpha")) {
                mat.SetFloat("_DstBlendAlpha", (float)UnityEngine.Rendering.BlendMode.Zero);
            }
            if (mat.HasProperty("_ZWrite")) {
                mat.SetFloat("_ZWrite", 1f);
            }
            if (mat.HasProperty("_AlphaClip")) {
                mat.SetFloat("_AlphaClip", 0f);
            }
            mat.SetShaderPassEnabled("DepthOnly", true);
            mat.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            mat.DisableKeyword("_ALPHAMODULATE_ON");
            mat.DisableKeyword("_ALPHATEST_ON");
        }
    }
}
