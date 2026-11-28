"""Print brightness / lit-mass / centroid for a list of screenshots."""
import sys
import numpy as np
from PIL import Image


def stats(path):
    img = np.asarray(Image.open(path).convert("RGB"), dtype=np.float32).mean(axis=2)
    h, w = img.shape
    y0, y1 = int(h * 0.35), int(h * 0.85)
    x0, x1 = int(w * 0.10), int(w * 0.90)
    roi = img[y0:y1, x0:x1]
    bright = np.clip(roi - 25.0, 0, None)
    wsum = bright.sum()
    cx = (bright.sum(axis=0) * np.arange(bright.shape[1])).sum() / wsum if wsum > 0 else 0
    cy = (bright.sum(axis=1) * np.arange(bright.shape[0])).sum() / wsum if wsum > 0 else 0
    return roi.mean(), wsum / 1000.0, cx / bright.shape[1], cy / bright.shape[0]


if __name__ == "__main__":
    print(f"{'file':28s} {'bright':>8s} {'lit_k':>10s} {'cx':>8s} {'cy':>8s}")
    for p in sys.argv[1:]:
        b, m, cx, cy = stats(p)
        print(f"{p.split(chr(92))[-1]:28s} {b:8.2f} {m:10.1f} {cx:8.4f} {cy:8.4f}")