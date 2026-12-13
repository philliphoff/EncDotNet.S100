#!/usr/bin/env python3
"""Extract facts from IHO S-57 Ed 3.1 Appendix A (pdftotext -layout output).

Usage: extract.py <31ApAch1.txt> <31ApAch2.txt> <Supp3.txt>

Prints JSON: {"classes": {acronym: {"code": n, "attributes": [...]}},
"attributes": {acronym: {"code": n, "type": "F", "min": x, "max": y}}}.
Only facts are kept (acronyms, codes, attribute sets, types, value limits);
no IHO definitions, remarks or other text.
"""
import json, re, sys

TOKEN = re.compile(r"\b([A-Z][A-Z0-9_]{5}|\$[A-Z]{5})\b")


def classes(text):
    """Object classes with a code and their Set Attribute_A/B/C lists."""
    out = {}
    blocks = re.split(r"\n[Aa]cronym:\s+", text)
    for block in blocks[1:]:
        m = re.match(r"(\S+)\s*(?:Code:\s*(\d+))?", block)
        if not m or not m.group(2):
            continue
        acronym, code = m.group(1), int(m.group(2))
        body = block.split("Definition:")[0]
        attrs = []
        for part in re.findall(r"Set Attribute_[ABC]:(.*?)(?=Set Attribute_[ABC]:|$)", body, re.S):
            attrs += [t for t in TOKEN.findall(part) if t != acronym]
        if "Set Attribute" not in body:
            continue
        out[acronym] = {"code": code, "attributes": sorted(set(attrs))}
    return out


def number(s):
    s = s.strip().replace(",", ".")
    try:
        return float(s) if "." in s else int(s)
    except ValueError:
        return None


def attributes(text):
    out = {}
    blocks = re.split(r"\n[Aa]cronym:\s+", text)
    for block in blocks[1:]:
        m = re.match(r"(\S+)\s*(?:Code:\s*(\d+))?", block)
        if not m or not m.group(2):
            continue
        acronym, code = m.group(1), int(m.group(2))
        t = re.search(r"(?:Attribute|Input) type:\s*([A-Z])", block)
        entry = {"code": code, "type": t.group(1) if t else None}
        lo = re.search(r"Minimum [Vv]alue:\s*(-?[\d.,]+)", block)
        hi = re.search(r"Maximum [Vv]alue:\s*(-?[\d.,]+)", block)
        if lo:
            entry["min"] = number(lo.group(1))
        if hi:
            entry["max"] = number(hi.group(1))
        out[acronym] = entry
    return out


def main():
    ch1, ch2, supp = (open(p, encoding="utf-8", errors="replace").read() for p in sys.argv[1:4])
    result = classes(ch1)
    result.update(classes(supp))  # Supplement No. 3 restates whole sets.
    print(json.dumps({"classes": result, "attributes": attributes(ch2)}, indent=1, sort_keys=True))


if __name__ == "__main__":
    main()
