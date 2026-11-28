"""Compare two screenshots: report how much of the road area changed and save a visual diff."""
import sys
from PIL import Image, ImageChops
import numpy as np


def load(path):
    return Image.open(path).convert("RGB")


def main(a_path, b_path, out_path=None):
    a = np.asarray(load(a_path), dtype=np.int16)
    b = np.asarray(load(b_path), dtype=np.int16)
    if a.shape != b.shape:
        print("size mismatch", a.shape, b.shape)
        return
    h, w, _ = a.shape
    # look at the lower-middle 70% width, 35..85% height: that's where the road / beam lands
    y0, y1 = int(h * 0.35), int(h * 0.85)
    x0, x1 = int(w * 0.15), int(w * 0.85)
    da = a[y0:y1, x0:x1]
    db = b[y0:y1, x0:x1]
    diff = np.abs(da - db).sum(axis=2)
    changed = (diff > 24).sum()
    total = diff.size
    print(f"road-area changed pixels: {changed}/{total} = {changed*100.0/total:.3f}%")
    print(f"mean abs diff: {diff.mean():.3f}   max: {diff.max()}")

    def stats(img):
        grey = img.mean(axis=2)
        bright = np.clip(grey - 25.0, 0, None)          # ignore dark background
        wsum = bright.sum()
        cx = (bright.sum(axis=0) * np.arange(bright.shape[1])).sum() / wsum if wsum > 0 else 0
        cy = (bright.sum(axis=1) * np.arange(bright.shape[0])).sum() / wsum if wsum > 0 else 0
        return grey.mean(), wsum, cx / bright.shape[1], cy / bright.shape[0], (grey > 60).sum()

    ga, wa, cxa, cya, ba = stats(da)
    gb, wb, cxb, cyb, bb = stats(db)
    print(f"brightness: A={ga:.2f} B={gb:.2f} ({gb-ga:+.2f})")
    print(f"lit-mass:   A={wa/1000:.1f}k B={wb/1000:.1f}k ({(wb-wa)/max(wa,1)*100:+.1f}%)")
    print(f"lit-centroid x: A={cxa:.4f} B={cxb:.4f} ({cxb-cxa:+.4f})   y: {cya:.4f} -> {cyb:.4f} ({cyb-cya:+.4f})")
    print(f"bright px:  A={ba} B={bb}")
    if out_path:
        d = (np.clip(diff, 0, 255)).astype(np.uint8)
        Image.fromarray(d).save(out_path)
        print("diff image ->", out_path)


if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2], sys.argv[3] if len(sys.argv) > 3 else None)