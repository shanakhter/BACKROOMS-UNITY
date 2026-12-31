import os
from PIL import Image

SRC_DIR = "SourceAssets/HazmatNBC/Textures"
OUT_DIR = "Assets/Resources/Models/Player/Textures"
os.makedirs(OUT_DIR, exist_ok=True)

def resize_save_rgb(src_path, dst_path, size, is_rgba=False):
    im = Image.open(src_path)
    im = im.convert("RGBA" if is_rgba else "RGB")
    if im.size != (size, size):
        im = im.resize((size, size), Image.Resampling.LANCZOS)
    im.save(dst_path, format="PNG", optimize=True)
    print(f"Saved {dst_path}: {im.size} ({os.path.getsize(dst_path)/1048576:.2f} MB)")

def pack_metallic_smooth(metal_path, rough_path, dst_path, size=1024):
    metal = Image.open(metal_path).convert("L").resize((size, size), Image.Resampling.LANCZOS)
    rough = Image.open(rough_path).convert("L").resize((size, size), Image.Resampling.LANCZOS)
    # URP Lit _MetallicGlossMap: R = Metallic, A = Smoothness (1 - Roughness)
    smooth = rough.point(lambda p: 255 - p)
    packed = Image.merge("RGBA", (metal, metal, metal, smooth))
    packed.save(dst_path, format="PNG", optimize=True)
    print(f"Packed {dst_path}: {packed.size} ({os.path.getsize(dst_path)/1048576:.2f} MB)")

# Gas Mask (crisp 2K color/normal + 1K PBR metallic/smoothness)
resize_save_rgb(
    os.path.join(SRC_DIR, "GasMask/Gas_mask_GAS_MASK_BaseColor.png"),
    os.path.join(OUT_DIR, "GasMask_BaseColor.png"),
    2048,
)
resize_save_rgb(
    os.path.join(SRC_DIR, "GasMask/Gas_mask_GAS_MASK_Normal.png"),
    os.path.join(OUT_DIR, "GasMask_Normal.png"),
    2048,
)
pack_metallic_smooth(
    os.path.join(SRC_DIR, "GasMask/Gas_mask_GAS_MASK_Metallic.png"),
    os.path.join(SRC_DIR, "GasMask/Gas_mask_GAS_MASK_Roughness.png"),
    os.path.join(OUT_DIR, "GasMask_MetallicSmooth.png"),
    1024,
)

# Hazmat Suit (crisp 2K color/normal + 1K PBR metallic/smoothness)
resize_save_rgb(
    os.path.join(SRC_DIR, "Hazmat_suit/Hazmat_suit_HAZMAT_SUIT_BaseColor.png"),
    os.path.join(OUT_DIR, "HazmatSuit_BaseColor.png"),
    2048,
)
resize_save_rgb(
    os.path.join(SRC_DIR, "Hazmat_suit/Hazmat_suit_HAZMAT_SUIT_Normal.png"),
    os.path.join(OUT_DIR, "HazmatSuit_Normal.png"),
    2048,
)
pack_metallic_smooth(
    os.path.join(SRC_DIR, "Hazmat_suit/Hazmat_suit_HAZMAT_SUIT_Metallic.png"),
    os.path.join(SRC_DIR, "Hazmat_suit/Hazmat_suit_HAZMAT_SUIT_Roughness.png"),
    os.path.join(OUT_DIR, "HazmatSuit_MetallicSmooth.png"),
    1024,
)
print("ALL HAZMAT PBR TEXTURES PACKED CLEANLY.")
