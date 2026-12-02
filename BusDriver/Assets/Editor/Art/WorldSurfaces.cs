using System.Collections.Generic;
using BusDriver.Editor.Builders;
using UnityEditor;
using UnityEngine;

namespace BusDriver.Editor.Art {
    // The world's surface art: which generated material gets which tiling texture set, through the
    // "BusDriver/World Surface" shader (world-space triplanar, since the generated road, terrain
    // strips, trees and rocks have no tiling UVs). MaterialLibraryBuilder applies it after it has
    // written the flat palette, so Build All keeps it; Tools ▸ Bus Driver ▸ Art ▸ Apply World
    // Surfaces re-applies it to the existing materials alone, without touching scenes or prefabs.
    //
    // Textures: ambientCG (CC0), packed by tools/art/pack_world_surfaces.py into
    // Art/Environment/Surfaces/<Set>/T_<Set>_BaseColor.png (RGB albedo with AO baked in, A height)
    // and T_<Set>_Normal.png. Tints keep each surface's average close to the old flat colour, so the
    // night stays as dark as it was tuned; the texture adds the detail.
    public static class WorldSurfaces {
        public const string ShaderName = "BusDriver/World Surface";
        public const string Folder = "Assets/Art/Environment/Surfaces";
        public const string MacroPath = Folder + "/Macro/T_WorldMacro_Noise.png";

        sealed class Layer {
            public string Set;
            public Color Tint;
            public float TileSize;
            public float BumpScale = 1f;
            public float Smoothness = 0.1f;
        }

        sealed class Spec {
            public Layer Base;
            public Layer Layer2;
            public float Coverage = 0.3f;
            public float Softness = 0.25f;
            public float UpBias;
            public float Metallic;
            public float BlendSharpness = 6f;
            public float MacroSize = 40f;
            public float MacroStrength = 0.25f;
            public Color MacroTint = new Color(1f, 1f, 1f, 0f);
        }

        static Layer L(string set, float r, float g, float b, float tile, float bump = 1f, float smoothness = 0.1f) {
            return new Layer { Set = set, Tint = new Color(r, g, b, 1f), TileSize = tile, BumpScale = bump, Smoothness = smoothness };
        }

        // Keyed by MaterialLibraryBuilder material name
        static readonly Dictionary<string, Spec> Specs = new Dictionary<string, Spec> {
            // Grass with patches of bare, mossy dirt, more of it on slopes; drier tint in places
            ["Ground"] = new Spec {
                Base = L("Grass", 0.364f, 0.374f, 0.529f, 1.6f, 1.2f, 0.08f),
                Layer2 = L("GroundDirt", 0.302f, 0.298f, 0.349f, 3.5f, 1f, 0.1f),
                Coverage = 0.38f, Softness = 0.3f, UpBias = -1.2f,
                MacroSize = 35f, MacroStrength = 0.3f, MacroTint = new Color(1.15f, 1.05f, 0.75f, 0.4f),
            },
            ["Asphalt"] = new Spec {
                Base = L("Asphalt", 0.269f, 0.269f, 0.287f, 3.5f, 0.9f, 0.22f),
                MacroSize = 25f, MacroStrength = 0.28f,
            },
            // Road paint, worn: the asphalt's grain shows through it, in the self-lit part too
            ["LinePaint"] = new Spec {
                Base = L("Asphalt", 1.9f, 1.9f, 1.85f, 3.5f, 0.5f, 0.3f),
                MacroSize = 25f, MacroStrength = 0.15f,
            },
            ["Gravel"] = new Spec {
                Base = L("Gravel", 0.647f, 0.646f, 0.654f, 1.8f, 1f, 0.08f),
                MacroSize = 20f, MacroStrength = 0.2f,
            },
            // Cliffs and boulders, with dirt and moss caught on the ledges
            ["Rock"] = new Spec {
                Base = L("Rock", 0.772f, 0.766f, 0.763f, 5f, 1.2f, 0.15f),
                Layer2 = L("GroundDirt", 0.278f, 0.291f, 0.327f, 3f, 1f, 0.1f),
                Coverage = 0.12f, Softness = 0.3f, UpBias = 3f,
                MacroSize = 30f, MacroStrength = 0.25f,
            },
            ["Wall"] = new Spec {
                Base = L("ConcreteWall", 0.809f, 0.798f, 0.803f, 4f, 1f, 0.12f),
                MacroSize = 25f, MacroStrength = 0.2f,
            },
            ["Kerb"] = new Spec {
                Base = L("Concrete", 0.593f, 0.593f, 0.593f, 2f, 1f, 0.15f),
                MacroStrength = 0.15f,
            },
            ["Concrete"] = new Spec {
                Base = L("Concrete", 0.725f, 0.725f, 0.697f, 2f, 1f, 0.15f),
                MacroStrength = 0.15f,
            },
            // Conifer needles: small tiles so the cones read as dense needles, not as moss
            ["Foliage"] = new Spec {
                Base = L("Needles", 0.491f, 0.547f, 1.038f, 0.9f, 1.1f, 0.12f),
                BlendSharpness = 3f, MacroSize = 12f, MacroStrength = 0.3f, MacroTint = new Color(0.8f, 1.15f, 0.9f, 0.4f),
            },
            ["Bark"] = new Spec {
                Base = L("Bark", 0.364f, 0.347f, 0.348f, 1f, 1.3f, 0.08f),
                BlendSharpness = 3f, MacroSize = 8f, MacroStrength = 0.2f,
            },
            ["Wood"] = new Spec {
                Base = L("Planks", 1.016f, 0.979f, 0.927f, 2f, 1f, 0.12f),
                MacroSize = 10f, MacroStrength = 0.15f,
            },
            ["Metal"] = new Spec {
                Base = L("Metal", 0.818f, 0.795f, 0.79f, 1.5f, 0.6f, 0.4f),
                Metallic = 0.35f, MacroSize = 10f, MacroStrength = 0.15f,
            },
            ["GuardRail"] = new Spec {
                Base = L("Metal", 1.098f, 1.047f, 1.018f, 1.5f, 0.6f, 0.45f),
                Metallic = 0.4f, MacroSize = 10f, MacroStrength = 0.15f,
            },
            ["Post"] = new Spec {
                Base = L("Metal", 0.342f, 0.311f, 0.286f, 1f, 0.6f, 0.3f),
                Metallic = 0.3f, MacroSize = 10f, MacroStrength = 0.1f,
            },
            ["Building"] = new Spec {
                Base = L("Siding", 0.914f, 0.996f, 1.162f, 3f, 1f, 0.1f),
                MacroSize = 15f, MacroStrength = 0.15f,
            },
        };

        public static bool Has(string materialName) {
            return Specs.ContainsKey(materialName);
        }

        [MenuItem("Tools/Bus Driver/Art/Apply World Surfaces")]
        public static void ApplyAll() {
            foreach (string name in Specs.Keys) {
                Material mat = AssetDatabase.LoadAssetAtPath<Material>(MaterialLibraryBuilder.PathOf(name));
                if (mat != null) {
                    Apply(mat);
                }
            }
            AssetDatabase.SaveAssets();
        }

        // Switches one generated material to the world surface, if it has a spec. Returns false and
        // leaves it alone otherwise, or when the shader or a texture is missing.
        public static bool Apply(Material mat) {
            Spec spec;
            if (mat == null || !Specs.TryGetValue(mat.name, out spec)) {
                return false;
            }
            Shader shader = Shader.Find(ShaderName);
            if (shader == null) {
                Debug.LogWarning("[WorldSurfaces] no shader '" + ShaderName + "'; " + mat.name + " stays flat");
                return false;
            }
            Texture2D baseMap = Albedo(spec.Base.Set);
            Texture2D normal = Normal(spec.Base.Set);
            Texture2D macro = AssetDatabase.LoadAssetAtPath<Texture2D>(MacroPath);
            if (baseMap == null || normal == null || macro == null) {
                Debug.LogWarning("[WorldSurfaces] textures for " + spec.Base.Set + " missing; " + mat.name + " stays flat");
                return false;
            }
            bool emissive = mat.IsKeywordEnabled("_EMISSION");
            Color emission = mat.HasProperty("_EmissionColor") ? mat.GetColor("_EmissionColor") : Color.black;
            if (mat.shader != shader) {
                mat.shader = shader;
            }
            // The shader's own (opaque geometry) queue
            mat.renderQueue = -1;

            mat.SetTexture("_BaseMap", baseMap);
            mat.SetTexture("_BumpMap", normal);
            mat.SetColor("_BaseColor", spec.Base.Tint);
            mat.SetFloat("_TileSize", spec.Base.TileSize);
            mat.SetFloat("_BumpScale", spec.Base.BumpScale);
            mat.SetFloat("_Smoothness", spec.Base.Smoothness);
            mat.SetFloat("_Metallic", spec.Metallic);
            mat.SetFloat("_BlendSharpness", spec.BlendSharpness);

            mat.SetTexture("_MacroMap", macro);
            mat.SetFloat("_MacroSize", spec.MacroSize);
            mat.SetFloat("_MacroStrength", spec.MacroStrength);
            mat.SetColor("_MacroTint", spec.MacroTint);

            Texture2D layerMap = spec.Layer2 != null ? Albedo(spec.Layer2.Set) : null;
            Texture2D layerNormal = spec.Layer2 != null ? Normal(spec.Layer2.Set) : null;
            bool layer2 = layerMap != null && layerNormal != null;
            mat.SetFloat("_Layer2", layer2 ? 1f : 0f);
            if (layer2) {
                mat.EnableKeyword("_LAYER2");
                mat.SetTexture("_Layer2Map", layerMap);
                mat.SetTexture("_Layer2BumpMap", layerNormal);
                mat.SetColor("_Layer2Color", spec.Layer2.Tint);
                mat.SetFloat("_Layer2TileSize", spec.Layer2.TileSize);
                mat.SetFloat("_Layer2BumpScale", spec.Layer2.BumpScale);
                mat.SetFloat("_Layer2Smoothness", spec.Layer2.Smoothness);
                mat.SetFloat("_Layer2Coverage", spec.Coverage);
                mat.SetFloat("_Layer2Softness", spec.Softness);
                mat.SetFloat("_Layer2UpBias", spec.UpBias);
            }else {
                mat.DisableKeyword("_LAYER2");
                mat.SetTexture("_Layer2Map", null);
                mat.SetTexture("_Layer2BumpMap", null);
            }

            // Kept from the palette, so a self-lit surface stays self-lit
            mat.SetFloat("_Emission", emissive ? 1f : 0f);
            if (emissive) {
                mat.EnableKeyword("_EMISSION");
            }else {
                mat.DisableKeyword("_EMISSION");
            }
            mat.SetColor("_EmissionColor", emission);
            EditorUtility.SetDirty(mat);
            return true;
        }

        static Texture2D Albedo(string set) {
            return AssetDatabase.LoadAssetAtPath<Texture2D>($"{Folder}/{set}/T_{set}_BaseColor.png");
        }

        static Texture2D Normal(string set) {
            return AssetDatabase.LoadAssetAtPath<Texture2D>($"{Folder}/{set}/T_{set}_Normal.png");
        }
    }

    // Import settings for the surface sets, from the file name suffix: tiling, trilinear with high
    // anisotropy (the road and verge are seen at grazing angles from the driver's seat), and
    // normal maps marked as such.
    public sealed class WorldSurfaceImport : AssetPostprocessor {
        void OnPreprocessTexture() {
            if (!assetPath.StartsWith(WorldSurfaces.Folder + "/")) {
                return;
            }
            TextureImporter importer = (TextureImporter)assetImporter;
            bool normal = assetPath.EndsWith("_Normal.png");
            bool macro = assetPath.EndsWith("_Noise.png");
            importer.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            importer.sRGBTexture = !normal && !macro;
            importer.alphaSource = normal || macro ? TextureImporterAlphaSource.None : TextureImporterAlphaSource.FromInput;
            importer.alphaIsTransparency = false;
            importer.mipmapEnabled = true;
            importer.wrapMode = TextureWrapMode.Repeat;
            importer.filterMode = FilterMode.Trilinear;
            importer.anisoLevel = macro ? 1 : 8;
            importer.maxTextureSize = 1024;
            importer.textureCompression = TextureImporterCompression.CompressedHQ;
        }
    }
}
