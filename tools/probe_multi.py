"""Compare several probe dumps (different light states) and rank beam runs by how much
their referenced memory changes. The player's own beam run(s) are the ones that flip
with the light switches."""
import sys, re


def parse(path):
    runs = []            # list of dicts
    blobs = {}           # addr -> bytes
    cur = None
    for line in open(path, "r", errors="replace"):
        s = line.rstrip("\n")
        if s.startswith("RUN "):
            m = re.match(r"RUN (\d+) n=(\d+) base=0x([0-9A-Fa-f]+)", s)
            cur = {"idx": int(m.group(1)), "n": int(m.group(2)),
                   "base": int(m.group(3), 16), "ranges": [], "ptrs": []}
            runs.append(cur)
        elif s.startswith(" G") and cur is not None:
            m = re.search(r"range=([-\d.]+)", s)
            if m:
                cur["ranges"].append(float(m.group(1)))
        elif s.startswith(" Q") and cur is not None:
            cur["ptrs"] = [int(p, 16) for p in s.split()[1:]]
        elif s.startswith(" P"):
            m = re.match(r"P\d+ 0x([0-9A-Fa-f]+):(.*)", s.strip())
            if m:
                blobs[int(m.group(1), 16)] = bytes(int(b, 16) for b in m.group(2).split())
    return runs, blobs


def main(paths):
    dumps = []
    for p in paths:
        runs, blobs = parse(p)
        dumps.append((runs, blobs))
        print(f"{p.split(chr(92))[-1]}: {len(runs)} runs, {len(blobs)} blobs")

    # index by base
    base_maps = [{r["base"]: r for r in runs} for runs, _ in dumps]
    common = set(base_maps[0])
    for m in base_maps[1:]:
        common &= set(m)
    print(f"\nruns present in all dumps: {len(common)}")

    rows = []
    for base in common:
        total = 0
        per = []
        for i in range(len(dumps) - 1):
            a_runs, a_blobs = dumps[i]
            b_runs, b_blobs = dumps[i + 1]
            ra = base_maps[i][base]
            rb = base_maps[i + 1][base]
            d = 0
            for pa, pb in zip(ra["ptrs"], rb["ptrs"]):
                if pa in a_blobs and pb in b_blobs:
                    d += sum(1 for x, y in zip(a_blobs[pa], b_blobs[pb]) if x != y)
            per.append(d)
            total += d
        if total:
            rows.append((total, base, per, base_maps[0][base]["ranges"]))

    rows.sort(key=lambda r: -r[0])
    print(f"runs whose referenced memory changed: {len(rows)}\n")
    print(f"{'base':>14} {'total':>6} {'1->2':>5} {'2->3':>5} {'3->4':>5}  ranges")
    for total, base, per, ranges in rows[:20]:
        rs = "/".join(f"{r:.0f}" for r in ranges[:6])
        print(f"0x{base:012X} {total:6d} {per[0]:5d} {per[1]:5d} {per[2]:5d}  {rs}")

    # specifically: runs that look like the main head-light unit
    print("\n--- head-light-like runs (ranges 80-90 / 180-260 series) ---")
    for total, base, per, ranges in rows:
        if not ranges:
            continue
        first = ranges[0]
        if 78 <= first <= 95 and len(ranges) >= 3:
            rs = "/".join(f"{r:.0f}" for r in ranges[:6])
            print(f"0x{base:012X} total={total} per={per} ranges={rs}")


if __name__ == "__main__":
    main(sys.argv[1:])