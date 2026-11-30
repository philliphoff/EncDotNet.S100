"""Read an IHO S-158 check-list workbook (.xlsx) into plain facts.

Shared by the S-158 part generators. It reads only data columns (ids,
classes, references, editions, parent checks and linked-table flags) and
never the check message, description or solution text, which is IHO prose.

Use it from a script in the same folder run with ``python3 -I``:

    sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
    import s158_xlsx
"""

import re
import sys

import openpyxl

# Fact columns of a check sheet, by header text, mapped to the keys
# read_checks returns. A column a part's sheet doesn't have reads as None.
CHECK_COLUMNS = {
    'Dev ID': 'dev',
    'Check ID': 'id',
    'Classification': 'cls',
    'Standards document reference': 'std',
    'Clause reference': 'clause',
    'Data Quality Measure': 'dqm',
    'Introduced': 'introduced',
    'Modified': 'modified',
    'Deleted': 'deleted',
    'Linked Table': 'linked',
}

# S-158 check classes mapped to S158CheckClassification members.
CLASSIFICATIONS = {
    'Critical Error': 'CriticalError',
    'Error': 'Error',
    'Warning': 'Warning',
}


def warn(message):
    print(f'warning: {message}', file=sys.stderr)


def load(path):
    return openpyxl.load_workbook(path, data_only=True)


def text(value):
    """A cell as stripped text with whitespace collapsed, or None when empty."""
    if value is None:
        return None
    if isinstance(value, float) and value.is_integer():
        value = int(value)
    s = str(value).replace('\xa0', ' ').strip()
    s = re.sub(r'\s+', ' ', s)
    return s or None


def sheet_rows(wb, name):
    """A sheet's non-empty rows, each cell as text()."""
    if name not in wb.sheetnames:
        sys.exit(f'missing sheet {name}')
    rows = [[text(c) for c in row] for row in wb[name].iter_rows(values_only=True)]
    return [r for r in rows if any(c is not None for c in r)]


def edition(wb, sheet):
    """The edition a metadata sheet gives in its 'Edition' row."""
    for row in sheet_rows(wb, sheet):
        for i, cell in enumerate(row[:-1]):
            if cell is not None and cell.startswith('Edition'):
                return row[i + 1]
    return None


def read_checks(wb, sheet, parent_column=None):
    """The live checks of a check sheet as dicts of facts, in check-id order.

    Keys: id, dev, cls (an S158CheckClassification member), std (list of
    documents), clause, dqm, introduced, modified, parents (list of parent
    check ids from parent_column, for example 'S-58 Check(s)'), linked
    (bool). Deleted checks are counted and left out. Returns
    (checks, deleted count).
    """
    rows = sheet_rows(wb, sheet)
    header = rows[0]
    index = {}
    for name in list(CHECK_COLUMNS) + ([parent_column] if parent_column else []):
        if name in header:
            index[name] = header.index(name)
    for required in ('Check ID', 'Classification', 'Deleted'):
        if required not in index:
            sys.exit(f'{sheet}: no "{required}" column in {header}')
    if parent_column and parent_column not in index:
        sys.exit(f'{sheet}: no "{parent_column}" column in {header}')

    def cell(row, name):
        i = index.get(name)
        return row[i] if i is not None and i < len(row) else None

    live, deleted = [], 0
    for r in rows[1:]:
        check_id = cell(r, 'Check ID')
        if check_id is None:
            continue
        if cell(r, 'Deleted') is not None:
            deleted += 1
            continue
        c = {key: cell(r, name) for name, key in CHECK_COLUMNS.items()}
        if c['cls'] not in CLASSIFICATIONS:
            sys.exit(f'{check_id}: unknown classification "{c["cls"]}"')
        c['cls'] = CLASSIFICATIONS[c['cls']]
        c['std'] = [s.strip() for s in (c['std'] or '').split(';') if s.strip()]
        c['linked'] = c['linked'] is not None
        parents = cell(r, parent_column) if parent_column else None
        c['parents'] = [] if parents in (None, 'N/A') else [p for p in re.split(r'[,;/\s]+', parents) if p]
        del c['deleted']
        live.append(c)
    live.sort(key=lambda c: c['id'])
    if len({c['id'] for c in live}) != len(live):
        sys.exit(f'{sheet}: a check id is listed twice')
    return live, deleted


def cs_string(value):
    """A C# string literal, with non-ASCII characters escaped."""
    if value is None:
        return 'null'
    out = []
    for ch in value:
        if ch == '\\':
            out.append('\\\\')
        elif ch == '"':
            out.append('\\"')
        elif ord(ch) < 0x20 or ord(ch) > 0x7e:
            out.append(f'\\u{ord(ch):04X}')
        else:
            out.append(ch)
    return '"' + ''.join(out) + '"'


def cs_strings(values):
    """A C# collection expression of string literals."""
    return '[' + ', '.join(cs_string(v) for v in values) + ']'
