using System.Collections.Generic;
using BusDriver.Editor.Art;
using UnityEditor;
using UnityEngine;

namespace BusDriver.Editor.Builders {
    // BuildAll step 2 (§4.15): the flat-colour greybox materials (URP Lit, emissive variants) in
    // Generated/Materials, plus the bus hull's physics material. Later builders fetch them by name.
    public static class MaterialLibraryBuilder {
        public const string Folder = BuilderUtil.GeneratedRoot + "/Materials";
        public const string HullPhysicsPath = Folder + "/BusHull.asset";

        struct Spec {
            public string Name;
            public Color BaseColor;
            public Color? Emission;
            // GPU instancing, for the many identical trees (§4.17)
            public bool Instanced;
            public bool Transparent;
            public float Smoothness;
        }

        // The MVP palette, unchanged (the art swap replaces views, not these)
        static readonly Spec[] Specs = {
            New("Ground", new Color(0.07f, 0.09f, 0.07f)),
            New("Asphalt", new Color(0.13f, 0.13f, 0.14f)),
            New("Kerb", new Color(0.5f, 0.5f, 0.5f)),
            New("LinePaint", new Color(0.9f, 0.9f, 0.85f), new Color(0.9f, 0.9f, 0.8f) * 0.6f),
            New("Post", new Color(0.15f, 0.15f, 0.15f)),
            New("Reflector", new Color(1f, 0.6f, 0.1f), new Color(1f, 0.55f, 0.1f) * 1.5f),
            New("StopPad", new Color(0.8f, 0.7f, 0.1f), new Color(0.8f, 0.7f, 0.1f) * 0.5f),
            New("Wall", new Color(0.3f, 0.28f, 0.27f)),
            New("Building", new Color(0.18f, 0.18f, 0.2f)),
            New("Obstacle", new Color(0.45f, 0.3f, 0.2f)),
            New("BusBody", new Color(0.6f, 0.58f, 0.5f)),
            New("BusInterior", new Color(0.35f, 0.36f, 0.38f)),
            New("Seat", new Color(0.15f, 0.2f, 0.4f)),
            New("Dash", new Color(0.08f, 0.08f, 0.09f)),
            New("Tyre", new Color(0.04f, 0.04f, 0.04f)),
            New("LampWhite", Color.white, new Color(1f, 0.95f, 0.8f) * 3f),
            New("LampRed", new Color(0.8f, 0.05f, 0.05f), new Color(1f, 0.05f, 0.05f) * 2f),
            Glass("Door", new Color(0.62f, 0.78f, 0.86f, 0.32f)),
            New("Passenger", new Color(0.65f, 0.55f, 0.5f)),
            New("PassengerOdd", new Color(0.25f, 0.2f, 0.22f)),
            New("Player", new Color(0.35f, 0.55f, 0.85f)),
            New("Face", new Color(0.04f, 0.04f, 0.04f)),
            // Greybox weep-pose face material (§4.14)
            New("Face2", new Color(0.934f, 0f, 0f)),
            // Route 1 profiles (§3.4, T-M2-03)
            New("Gravel", new Color(0.3f, 0.29f, 0.27f)),
            New("Rock", new Color(0.24f, 0.23f, 0.22f)),
            New("Water", new Color(0.03f, 0.05f, 0.08f)),
            New("GuardRail", new Color(0.55f, 0.56f, 0.58f)),
            // Environment views (T-M2-06)
            Instanced(New("Foliage", new Color(0.05f, 0.1f, 0.06f))),
            Instanced(New("Bark", new Color(0.17f, 0.12f, 0.09f))),
            New("Wood", new Color(0.33f, 0.23f, 0.14f)),
            New("Concrete", new Color(0.52f, 0.52f, 0.5f)),
            New("Metal", new Color(0.4f, 0.42f, 0.45f)),
            // Road signs: a little self-lit, standing in for retroreflective sheeting
            New("SignYellow", new Color(0.85f, 0.68f, 0.08f), new Color(0.85f, 0.68f, 0.08f) * 0.25f),
            New("SignWhite", new Color(0.82f, 0.82f, 0.8f), new Color(0.82f, 0.82f, 0.8f) * 0.2f),
            New("BarrierRed", new Color(0.65f, 0.08f, 0.06f), new Color(0.65f, 0.08f, 0.06f) * 0.2f),
            New("Window", new Color(0.9f, 0.75f, 0.45f), new Color(1f, 0.78f, 0.45f) * 1.2f),
            // The greybox passenger's tells and accessories (T-M3-01); body and head are tinted per look
            New("Eye", new Color(0.95f, 0.95f, 0.92f)),
            New("Hood", new Color(0.04f, 0.04f, 0.05f)),
            New("PhoneGlow", new Color(0.6f, 0.8f, 1f), new Color(0.55f, 0.75f, 1f) * 1.5f),
            New("Accessory", new Color(0.22f, 0.24f, 0.3f)),
            // The greybox scare head (T-M4-05): pale and faintly self-lit, so it reads in the dark
            New("ScareSkin", new Color(0.78f, 0.8f, 0.74f), new Color(0.6f, 0.64f, 0.58f) * 0.35f),
        };

        static Spec Instanced(Spec spec) {
            spec.Instanced = true;
            return spec;
        }

        static Spec New(string name, Color baseColor, Color? emission = null) {
            return new Spec { Name = name, BaseColor = baseColor, Emission = emission, Smoothness = 0.15f };
        }

        static Spec Glass(string name, Color baseColor) {
            Spec spec = New(name, baseColor);
            spec.Transparent = true;
            spec.Smoothness = 0.9f;
            return spec;
        }

        [MenuItem("Tools/Bus Driver/Builders/Material Library")]
        public static void Build() {
            BuilderUtil.EnsureFolder(Folder);
            foreach (Spec spec in Specs) {
                Material mat = BuilderUtil.GetOrCreateMaterial(PathOf(spec.Name), spec.BaseColor, spec.Emission, spec.Smoothness);
                mat.enableInstancing = spec.Instanced;
                if (spec.Transparent) {
                    ApplyGlass(mat);
                }
                // The textured world surfaces (grass, asphalt, rock, bark...) over the flat palette
                WorldSurfaces.Apply(mat);
            }
            HullPhysics();
            AssetDatabase.SaveAssets();
        }

        // URP Lit alpha blend, both sides, so a thin door panel reads as glass
        static void ApplyGlass(Material mat) {
            mat.SetFloat("_Surface", 1f);
            mat.SetFloat("_Blend", 0f);
            mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            mat.SetFloat("_ZWrite", 0f);
            mat.SetFloat("_Cull", 0f);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            mat.SetShaderPassEnabled("ShadowCaster", false);
        }

        public static string PathOf(string name) {
            return Folder + "/" + name + ".mat";
        }

        public static IEnumerable<string> Names {
            get {
                foreach (Spec spec in Specs) {
                    yield return spec.Name;
                }
            }
        }

        // Builders run this step first, so a missing material is a builder bug worth failing on
        public static Material Get(string name) {
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(PathOf(name));
            if (mat == null) {
                throw new System.InvalidOperationException($"no generated material '{name}'; run MaterialLibraryBuilder first");
            }
            return mat;
        }

        // Slippery, so the bus scrapes along walls instead of sticking to them
        public static PhysicsMaterial HullPhysics() {
            PhysicsMaterial material = AssetDatabase.LoadAssetAtPath<PhysicsMaterial>(HullPhysicsPath);
            if (material == null) {
                BuilderUtil.EnsureFolder(Folder);
                material = new PhysicsMaterial("BusHull");
                AssetDatabase.CreateAsset(material, HullPhysicsPath);
            }
            material.dynamicFriction = 0.25f;
            material.staticFriction = 0.25f;
            material.bounciness = 0f;
            material.frictionCombine = PhysicsMaterialCombine.Minimum;
            EditorUtility.SetDirty(material);
            return material;
        }
    }
}
