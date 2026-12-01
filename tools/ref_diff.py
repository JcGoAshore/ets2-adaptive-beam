"""Compare two referrer dumps (lights off / on) to find the beam run whose OWNER changes state."""
import sys, re
from collections import defaultdict


def parse(path):
    groups = {}
    refs = []          # (ptr_addr, base, bytes)
    for line in open(path, "r", errors="replace"):
        s = line.strip()
        if s.startswith("G 0x"):
            m = re.match(r"G 0x([0-9A-Fa-f]+) range=([-\d.]+) angle=([-\d.]+) aspect=([-\d.]+)", s)
            if m:
                groups[int(m.group(1), 16)] = (float(m.group(2)), float(m.group(3)), float(m.group(4)))
        elif s.startswith("R 0x"):
            m = re.match(r"R 0x([0-9A-Fa-f]+) -> 0x([0-9A-Fa-f]+):(.*)", s)
            if m:
                ptr = int(m.group(1), 16)
                base = int(m.group(2), 16)
                data = bytes(int(b, 16) for b in m.group(3).split())
                refs.append((ptr, base, data))
    return groups, refs


def main(a, b):
    ga, ra = parse(a)
    gb, rb = parse(b)
    print(f"A: {len(ga)} groups, {len(ra)} referrers")
    print(f"B: {len(gb)} groups, {len(rb)} referrers")

    # index referrers by the *pointer address* (where the pointer lives)
    by_ptr_a = {p: (base, data) for p, base, data in ra}
    by_ptr_b = {p: (base, data) for p, base, data in rb}

    common_ptr = set(by_ptr_a) & set(by_ptr_b)
    print(f"referrer slots present in both dumps: {len(common_ptr)}")

    rows = []
    for p in common_ptr:
        ba, da = by_ptr_a[p]
        bb, db = by_ptr_b[p]
        if ba != bb:
            continue                      # points at a different group now
        if len(da) != len(db):
            continue
        diff = sum(1 for x, y in zip(da, db) if x != y)
        if diff:
            rows.append((diff, p, ba))

    rows.sort(key=lambda r: -r[0])
    print(f"\nreferrer slots whose content changed with the light state: {len(rows)}\n")
    print(f"{'diff':>5} {'ptr slot':>14} {'-> group':>14}  ranges")
    for diff, p, base in rows[:20]:
        r = ga.get(base, (0, 0, 0))
        print(f"{diff:5d} 0x{p:012X} 0x{base:012X}  range={r[0]:.0f} angle={r[1]:.0f} aspect={r[2]:.2f}")

    # group-level view: which beam groups have any changed owner?
    per_group = defaultdict(int)
    for diff, p, base in rows:
        per_group[base] += diff
    print(f"\ngroups with changed owner structures: {len(per_group)}")
    for base, d in sorted(per_group.items(), key=lambda kv: -kv[1])[:15]:
        r = ga.get(base, (0, 0, 0))
        print(f"  group 0x{base:012X} changed={d} range={r[0]:.0f} angle={r[1]:.0f}")


if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2])