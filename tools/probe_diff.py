"""Diff two probe dumps: find beam groups whose referenced structures change with the light state."""
import sys, re
from collections import defaultdict


def parse(path):
    groups = []          # dicts: base, range, angle, aspect, ptrs[]
    ptr_dump = {}        # addr -> bytes
    cur = None
    for line in open(path, "r", errors="replace"):
        if line.startswith("RUN "):
            cur = {"base": int(line.split("base=0x")[1], 16), "ptrs": [], "range": None,
                   "angle": None, "aspect": None}
            groups.append(cur)
        elif line.startswith(" G") and cur is not None:
            m = re.search(r"range=([-\d.]+) angle=([-\d.]+) aspect=([-\d.]+)", line)
            if m and cur["range"] is None:
                cur["range"], cur["angle"], cur["aspect"] = map(float, m.groups())
        elif line.startswith(" Q") and cur is not None:
            parts = line.split()[1:]
            cur["ptrs"] = [int(p, 16) for p in parts]
        elif line.startswith(" P"):
            m = re.match(r"P\d+ 0x([0-9A-Fa-f]+):(.*)", line.strip())
            if m:
                addr = int(m.group(1), 16)
                data = bytes(int(b, 16) for b in m.group(2).split())
                ptr_dump[addr] = data
    return groups, ptr_dump


def main(a_path, b_path):
    ga, da = parse(a_path)
    gb, db = parse(b_path)
    print(f"dump A: {len(ga)} groups, {len(da)} pointer blobs")
    print(f"dump B: {len(gb)} groups, {len(db)} pointer blobs")

    # group by base address for alignment
    mb = {g["base"]: g for g in gb}
    rows = []
    for g in ga:
        other = mb.get(g["base"])
        if not other:
            continue
        diff = 0
        diff_ptrs = []
        for p in g["ptrs"]:
            if p in da and p in db:
                d = sum(1 for x, y in zip(da[p], db[p]) if x != y)
                if d:
                    diff += d
                    diff_ptrs.append((p, d))
        if diff:
            rows.append((diff, g, diff_ptrs))

    rows.sort(key=lambda r: -r[0])
    print(f"\ngroups whose referenced memory changed: {len(rows)}")
    for diff, g, dp in rows[:25]:
        print(f"base=0x{g['base']:012X} range={g['range']} angle={g['angle']} aspect={g['aspect']} "
              f"changed_bytes={diff} ptrs={[(hex(p), d) for p, d in dp][:3]}")

    # same, but only groups that look like real head-light groups
    print("\n--- only head-light-like groups (angle~65, aspect~2) ---")
    for diff, g, dp in rows:
        if abs((g["angle"] or 0) - 65) < 0.01 and abs(abs(g["aspect"] or 0) - 2) < 0.01:
            print(f"base=0x{g['base']:012X} range={g['range']} changed={diff} "
                  f"ptrs={[(hex(p), d) for p, d in dp]}")


if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2])