# Packs the world surface texture sets used by BusDriver/World Surface (Editor/Art/WorldSurfaces.cs).
#
# Source: ambientCG (https://ambientcg.com), CC0 / public domain, 1K-JPG downloads:
#   Grass004 Ground037 Asphalt031 Gravel022 Rock050 Concrete031 Bark014 Moss002
#   Planks037A Concrete034 Metal032 WoodSiding008
# Unzip each <Id>_1K-JPG.zip into <src>/<Id>/, then:
#   python3 tools/art/pack_world_surfaces.py <src> BusDriver/Assets/Art/Environment/Surfaces
# (needs numpy and Pillow). Writes per set:
#   T_<Set>_BaseColor.png  RGB albedo with the AO partly baked in, A = height (for layer blending)
#   T_<Set>_Normal.png     OpenGL-convention normal map, as Unity expects
# and Macro/T_WorldMacro_Noise.png, a tileable low-frequency noise (R layer mask, G brightness,
# B tint) that breaks up tiling. Then run Tools > Bus Driver > Art > Apply World Surfaces.
import sys, os, glob
import numpy as np
from PIL import Image

src, out = sys.argv[1], sys.argv[2]
SETS = [  # name, ambientCG id, size, ao strength
    ("Grass", "Grass004", 1024, 0.5),
    ("GroundDirt", "Ground037", 1024, 0.5),
    ("Asphalt", "Asphalt031", 1024, 0.4),
    ("Gravel", "Gravel022", 1024, 0.5),
    ("Rock", "Rock050", 1024, 0.5),
    ("ConcreteWall", "Concrete031", 1024, 0.4),
    ("Bark", "Bark014", 512, 0.5),
    ("Needles", "Moss002", 512, 0.5),
    ("Planks", "Planks037A", 512, 0.5),
    ("Concrete", "Concrete034", 512, 0.4),
    ("Metal", "Metal032", 512, 0.3),
    ("Siding", "WoodSiding008", 512, 0.5),
]

def load(d, suffix, mode):
    f = glob.glob(os.path.join(d, f"*_{suffix}.jpg"))
    return Image.open(f[0]).convert(mode) if f else None

def stretch(a):
    lo, hi = np.percentile(a, 1), np.percentile(a, 99)
    return np.clip((a - lo) / max(hi - lo, 1e-3), 0, 1)

for name, aid, size, ao_k in SETS:
    d = os.path.join(src, aid)
    color = load(d, "Color", "RGB").resize((size, size), Image.LANCZOS)
    c = np.asarray(color).astype(np.float32) / 255.0
    ao = load(d, "AmbientOcclusion", "L")
    if ao is not None:
        a = np.asarray(ao.resize((size, size), Image.LANCZOS)).astype(np.float32) / 255.0
        # AO is linear; albedo is sRGB-encoded, close enough for a partial bake
        c = c * (1 - ao_k + ao_k * a)[..., None]
    disp = load(d, "Displacement", "L")
    h = stretch(np.asarray(disp.resize((size, size), Image.LANCZOS)).astype(np.float32) / 255.0) if disp else np.full((size, size), 0.5, np.float32)
    rgba = np.dstack([c, h])
    os.makedirs(os.path.join(out, name), exist_ok=True)
    Image.fromarray((np.clip(rgba, 0, 1) * 255 + 0.5).astype(np.uint8), "RGBA").save(
        os.path.join(out, name, f"T_{name}_BaseColor.png"), optimize=True)
    n = load(d, "NormalGL", "RGB").resize((size, size), Image.LANCZOS)
    v = np.asarray(n).astype(np.float32) / 255.0 * 2 - 1
    v /= np.linalg.norm(v, axis=2, keepdims=True) + 1e-6
    Image.fromarray(((v * 0.5 + 0.5) * 255 + 0.5).astype(np.uint8), "RGB").save(
        os.path.join(out, name, f"T_{name}_Normal.png"), optimize=True)
    print(name, "mean albedo", c.mean(axis=(0, 1)).round(3))

# Tileable fBm by band-limiting white noise in frequency space (periodic by construction)
def fbm(size, seed, lo, hi):
    rng = np.random.default_rng(seed)
    f = np.fft.fft2(rng.standard_normal((size, size)))
    fx = np.fft.fftfreq(size) * size
    r = np.sqrt(fx[None, :] ** 2 + fx[:, None] ** 2)
    amp = np.where((r >= lo) & (r <= hi), 1.0 / np.maximum(r, 1) ** 1.1, 0.0)
    n = np.real(np.fft.ifft2(f * amp))
    n = (n - n.mean()) / (n.std() + 1e-6)
    return np.clip(n * 0.18 + 0.5, 0, 1)

m = 512
macro = np.dstack([fbm(m, 1, 2, 40), fbm(m, 2, 1, 24), fbm(m, 3, 2, 30)])
os.makedirs(os.path.join(out, "Macro"), exist_ok=True)
Image.fromarray((macro * 255 + 0.5).astype(np.uint8), "RGB").save(os.path.join(out, "Macro", "T_WorldMacro_Noise.png"), optimize=True)
print("macro ok")
