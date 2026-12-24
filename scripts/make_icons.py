"""Draws the mod's own icons (no game assets), 64x64 RGBA: mod/Sprites/BetterToolbar/Edit.png (a pencil)
and Grip.png (a 2x3 dot grip, the handle of the quick bar)."""
import sys
from PIL import Image, ImageDraw

S = 4  # supersample, then shrink for smooth edges
img = Image.new("RGBA", (64 * S, 64 * S), (0, 0, 0, 0))
d = ImageDraw.Draw(img)

def p(*pts):
    return [(x * S, y * S) for x, y in pts]

outline = (40, 28, 18, 255)
# Pencil along the diagonal from top-right (eraser) to bottom-left (tip).
d.polygon(p((44, 6), (58, 20), (26, 52), (12, 38)), fill=(232, 186, 74, 255), outline=outline, width=3 * S)   # body
d.polygon(p((44, 6), (58, 20), (52, 26), (38, 12)), fill=(214, 120, 120, 255), outline=outline, width=3 * S)  # eraser
d.polygon(p((38, 12), (52, 26), (48, 30), (34, 16)), fill=(170, 170, 160, 255), outline=outline, width=2 * S) # ferrule
d.polygon(p((12, 38), (26, 52), (6, 58)), fill=(240, 220, 180, 255), outline=outline, width=3 * S)            # wood tip
d.polygon(p((9, 49), (15, 55), (6, 58)), fill=outline)                                                        # lead
d.line(p((19, 45), (51, 13)), fill=(196, 146, 52, 255), width=2 * S)                                         # facet

img = img.resize((64, 64), Image.LANCZOS)
folder = sys.argv[1] if len(sys.argv) > 1 else "mod/Sprites/BetterToolbar"
img.save(folder + "/Edit.png")

grip = Image.new("RGBA", (64 * S, 64 * S), (0, 0, 0, 0))
g = ImageDraw.Draw(grip)
for cx in (24, 40):
    for cy in (16, 32, 48):
        g.ellipse(p((cx - 6, cy - 6), (cx + 6, cy + 6)), fill=(232, 186, 74, 255), outline=outline, width=2 * S)
grip.resize((64, 64), Image.LANCZOS).save(folder + "/Grip.png")
