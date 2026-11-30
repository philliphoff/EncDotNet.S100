"""Extract the S-58 check 2000 table (S-58 §3.5) from `pdftotext -layout` text.

Usage: python3 -I extract_check2000.py s58.txt > check2000.tsv

The table starts at the "Attribute  Code  Allowable attribute values" heading.
An attribute row has an acronym and a code and no values; each object class
row under it has an acronym, a code and the allowed values, which can wrap
onto the next line (or the next page).

Writes one tab-separated row per (attribute, object class): attribute,
attribute code, object class, object class code, all values allowed (1/0),
mandatory marker (none, '#' or '(#)'), allowed values (comma-separated),
"see check" references and "replaces check" references (comma-separated).
Problems go to stderr.
"""
import re
import sys

TABLE_START = re.compile(r'^\s*Attribute\s+Code\s+Allowable attribute values')
FOOTER = re.compile(r'^\s*S-58\s+October 2024\s+Version 8\.0\.0\s*$')
HEADER = re.compile(r'^\s*ENC Validation Checks\s+\d+\s*$')
ACRONYM = r'[A-Z][A-Za-z_]{5}'
ATTRIBUTE = re.compile(rf'^\s*({ACRONYM})\s+(\d+)\s*$')
OBJECT = re.compile(rf'^\s*({ACRONYM})\s+(\d+)\s+(\S.*?)\s*$')
CONTINUATION = re.compile(r'^\s+([0-9][0-9-]*(?:\s.*)?)\s*$')
REFERENCE = re.compile(r'\((see|replaces) check ([0-9]+[a-z]?)\)')
VALUES = re.compile(r'^(\*)?\s*([0-9]+(?:-[0-9]+)*)?\s*(\(#\)|#)?$')


def parse_values(text, where, problems):
    """Split a values cell into (all, mandatory, values, see, replaces)."""
    see, replaces = [], []
    for kind, ref in REFERENCE.findall(text):
        (see if kind == 'see' else replaces).append(ref)
    rest = REFERENCE.sub('', text).strip()
    m = VALUES.match(rest)
    if not m or not (m.group(1) or m.group(2)):
        problems.append(f'{where}: cannot parse values {text!r}')
        return None
    values = m.group(2).split('-') if m.group(2) else []
    return m.group(1) is not None, m.group(3) or '', values, see, replaces


def main(path):
    lines = open(path, encoding='utf-8').read().split('\n')
    start = next(i for i, line in enumerate(lines) if TABLE_START.match(line))
    problems = []
    rows = []                  # [attribute, attribute code, object, object code, values text]
    attribute = None
    empty_attributes = []
    attribute_rows = 0
    for line in lines[start + 1:]:
        if not line.strip() or FOOTER.match(line) or HEADER.match(line):
            continue
        m = ATTRIBUTE.match(line)
        if m:
            if attribute is not None and attribute_rows == 0:
                empty_attributes.append(attribute[0])
            attribute = (m.group(1), m.group(2))
            attribute_rows = 0
            continue
        m = OBJECT.match(line)
        if m and attribute is not None:
            rows.append([attribute[0], attribute[1], m.group(1), m.group(2), m.group(3)])
            attribute_rows += 1
            continue
        m = CONTINUATION.match(line)
        if m and rows:
            prev = rows[-1][4]
            rows[-1][4] = prev + m.group(1).strip() if prev.endswith('-') else prev + ' ' + m.group(1).strip()
            continue
        problems.append(f'unrecognised line: {line.strip()}')
    if attribute is not None and attribute_rows == 0:
        empty_attributes.append(attribute[0])
    seen = set()
    count = 0
    for attr, attr_code, obj, obj_code, text in rows:
        key = (attr, obj)
        if key in seen:
            problems.append(f'{attr}/{obj}: duplicate row')
            continue
        seen.add(key)
        parsed = parse_values(text, f'{attr}/{obj}', problems)
        if parsed is None:
            continue
        all_values, mandatory, values, see, replaces = parsed
        print('\t'.join([attr, attr_code, obj, obj_code, '1' if all_values else '0', mandatory,
                         ','.join(values), ','.join(see), ','.join(replaces)]))
        count += 1
    for a in empty_attributes:
        problems.append(f'{a}: attribute with no object class rows')
    for p in problems:
        print(p, file=sys.stderr)
    attributes = len({r[0] for r in rows})
    print(f'{count} rows over {attributes} attributes', file=sys.stderr)


if __name__ == '__main__':
    main(sys.argv[1])
