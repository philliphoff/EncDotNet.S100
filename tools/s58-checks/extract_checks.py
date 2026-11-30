"""Extract the S-58 check list (sections 3.1-3.5) from `pdftotext -layout` text.

Usage: python3 -I extract_checks.py s58.txt > checks.tsv

Writes one tab-separated row per live check: id, section, class, message,
clause. Removed and renumbered checks are left out. Problems (rows whose
class or message can't be found, ids out of order) go to stderr.
"""
import re
import sys

SECTION = re.compile(r'^\s*3\.([1-5])\s+(Checks Relating|Exchange Set Level Checks)')
START = re.compile(r'^(\s{0,8})(\d{1,4}) ?([a-z]?)\s{2,}(\S.*)$')
FOOTER = re.compile(r'^\s*S-58\s+October 2024\s+Version 8\.0\.0\s*$')
HEADER = re.compile(r'^\s*ENC Validation Checks\s+\d+\s*$')
COLUMN_HEADER = re.compile(r'^\s*No\s+Check description\b')
COLUMN_HEADER_TAIL = re.compile(r'^\s*(solution\s+)?to:\s*$')
TABLE_START = re.compile(r'^\s*Attribute\s+Code\s+Allowable attribute values')
CLASS = re.compile(r'^[CEW]$')
PAGE_BREAK = object()

# Rows whose message column runs into the next column with a single space in
# the PDF text, so slicing at the column edge splits a word or keeps a word
# from the wrong column. Their messages are transcribed here from the PDF.
# Keep this list to the rows the script reports as running across a column
# edge, and check it again on a new edition.
MESSAGE_OVERRIDES = {
    '1658': 'Prohibited attribute VERDAT, VERACC or VERLEN populated for a WRECKS object.',
    '1659a': 'VALSOU for WRECKS object with EXPSOU = 1 or not present is outside of the range of the underlying DEPARE object.',
    '1665a': 'VALSOU for OBSTRN object with EXPSOU = 1 or not present is outside of the range of the underlying DEPARE object.',
    '1721': 'RADRFL encoded on a navigational aid.',
}


def fragments(line):
    """Split a layout line into (start column, text) runs separated by 2+ spaces."""
    return [(m.start(), m.group(0)) for m in re.finditer(r'\S+(?: \S+)*', line)]


def join(parts):
    """Join wrapped column text; a trailing hyphen joins without a space."""
    out = ''
    for p in parts:
        p = p.strip()
        if not p:
            continue
        if not out:
            out = p
        elif out.endswith('-') and not out.endswith(' -'):
            out += p
        else:
            out += ' ' + p
    return re.sub(r'\s+', ' ', out).strip()


def cut(line, a):
    """Index at which to split a line at column anchor a, snapped to a word edge."""
    if a <= 0:
        return 0
    if a >= len(line):
        return len(line)
    if line[a] == ' ' or line[a - 1] == ' ':
        return a
    ws = line.rfind(' ', 0, a)
    if a - (ws + 1) <= 3:
        return ws + 1
    we = line.find(' ', a)
    return len(line) if we < 0 else we


def anchors_of(lines):
    """Column starts (id, description, message, solution, conformity) of a row.

    Taken from the first line when it has five runs; otherwise (two columns
    run together with one space) from the runs of the next few lines.
    """
    first = [f for f in fragments(lines[0]) if not CLASS.match(f[1])]
    if len(first) >= 5:
        return [x for x, _ in first[:5]]
    counts = {}
    for line in lines[:6]:
        if line is PAGE_BREAK:
            break
        for x, t in fragments(line):
            if CLASS.match(t):
                continue
            counts[x] = counts.get(x, 0) + 1
    xs = sorted(counts)
    picked = [first[0][0]]
    for x in xs:
        if x > picked[-1] + 3 and (counts[x] >= 2 or any(abs(x - f[0]) <= 1 for f in first)):
            picked.append(x)
    return picked[:5]


def parse_row(lines, problems):
    """Slice the row's lines into columns at anchors found from its first lines."""
    first = fragments(re.sub(r'^(\s*\d+) ([a-z])\b', r'\1\2 ', lines[0]))
    ident = first[0][1]
    text = ' '.join(t for _, t in first[1:])
    m = re.match(r'Check (removed|renumbered)', text, re.I)
    if m:
        return m.group(1).lower()
    anchors = anchors_of(lines)
    if len(anchors) < 5:
        problems.append(f'{ident}: found only {len(anchors)} columns')
        anchors += [10 ** 6] * (5 - len(anchors))
    cols = [[] for _ in anchors]
    cls = None
    shift = 0
    in_table = False
    crossed = set()
    for n, line in enumerate(lines):
        if line is PAGE_BREAK:
            shift = None
            continue
        frags = fragments(line)
        if shift is None:
            best = (-1, 0)
            for fx, _ in frags:
                for a in anchors:
                    d = fx - a
                    score = sum(1 for gx, _ in frags if any(abs(gx - d - b) <= 1 for b in anchors))
                    if score > best[0] or (score == best[0] and abs(d) < abs(best[1])):
                        best = (score, d)
            shift = best[1]
        body = []
        for x, t in frags:
            if CLASS.match(t) and x - shift > anchors[4] + 8:
                if cls is None:
                    cls = t
                continue
            body.append((x, t))
        if n > 0 and (in_table or any(not any(abs(x - shift - a) <= 1 for a in anchors[1:]) for x, _ in body)):
            # Text that isn't on a column is an embedded table. Only the
            # conformity column carries on beside it, while its text so far
            # is unfinished.
            in_table = True
            for x, t in body:
                tail = cols[4][-1] if cols[4] else ''
                if abs(x - shift - anchors[4]) <= 1 and re.search(r'(,| and| or|\(|-)$', tail):
                    cols[4].append(t)
            continue
        if shift > 0:
            line = line[shift:]
        elif shift < 0:
            line = ' ' * -shift + line
        for x, t in body:
            if any(x < a - 1 and x + len(t) > a + 1 for a in anchors[1:]):
                crossed.add(ident)
        bounds = [cut(line, a) for a in anchors[1:]] + [len(line)]
        for i in range(4):
            seg = line[bounds[i]:bounds[i + 1]]
            if seg.strip():
                cols[i + 1].append(seg.strip())
    if cls is not None:
        cols[4] = [c for c in cols[4] if not CLASS.match(c)]
        cols[4] = [re.sub(r'\s+[CEW]$', '', c) for c in cols[4]]
    message = join(cols[2])
    if crossed:
        if ident in MESSAGE_OVERRIDES:
            message = MESSAGE_OVERRIDES[ident]
            problems.append(f'{ident}: text runs across a column edge; message taken from MESSAGE_OVERRIDES')
        else:
            problems.append(f'{ident}: text runs across a column edge; check the message by hand')
    clause = join(cols[4])
    if cls is None:
        problems.append(f'{ident}: no class found')
    if not message or not clause:
        problems.append(f'{ident}: empty message or clause')
    return ident, cls or '', message, clause


def main(path):
    lines = open(path, encoding='utf-8').read().split('\n')
    section = None
    rows = []          # (section, [lines])
    last = None        # (number, suffix) of the previous row in the section
    problems = []
    for line in lines:
        m = SECTION.match(line)
        if m and not line.rstrip().endswith(tuple('0123456789')):
            section = '3.' + m.group(1)
            last = None
            continue
        if section is None:
            continue
        if TABLE_START.match(line):
            break
        if FOOTER.match(line):
            if rows:
                rows[-1][1].append(PAGE_BREAK)
            continue
        if HEADER.match(line) or COLUMN_HEADER.match(line) or COLUMN_HEADER_TAIL.match(line):
            continue
        if not line.strip():
            continue
        m = START.match(line)
        if m:
            key = (int(m.group(2)), m.group(3))
            if last is None or key > last:
                rows.append((section, [line]))
                last = key
                continue
            if re.search(r'\s[CEW]\s*$', line):
                problems.append(f'out-of-order id ignored in {section}: {line.strip()}')
        if rows:
            rows[-1][1].append(line)
    out = []
    seen = set()
    dropped = {}
    for section, body in rows:
        r = parse_row(body, problems)
        if isinstance(r, str):
            dropped[r] = dropped.get(r, 0) + 1
            continue
        ident, cls, message, clause = r
        if ident in seen:
            problems.append(f'{ident}: duplicate id')
            continue
        seen.add(ident)
        out.append((ident, section, cls, message, clause))
    for r in out:
        print('\t'.join(r))
    for p in problems:
        print(p, file=sys.stderr)
    print(f'{len(out)} live checks; ' + ', '.join(f'{v} {k}' for k, v in sorted(dropped.items())), file=sys.stderr)


if __name__ == '__main__':
    main(sys.argv[1])
