# S-158 workbook reader

`s158_xlsx.py` reads an IHO S-158 check-list workbook (`.xlsx`) into plain
facts for the S-158 part generators:

- [`tools/s158-98-checks`](../s158-98-checks/README.md): S-158:98, the
  interoperability checks.
- [`tools/s158-100-checks`](../s158-100-checks/README.md): S-158:100, the
  generic S-100 checks.
- [`tools/s158-101-checks`](../s158-101-checks/README.md): S-158:101, the
  S-101 ENC checks.

`read_checks` returns a check sheet's data columns, found by header text:
ids, classification, standards and clause references, data quality measure,
editions, parent checks, the linked-table flag, and S-158:98's products and
inputs. It never returns the check
message, description or solution, which are IHO text. A generator can pass a
regular expression to test that text, and gets back only whether it
matched. The module also has sheet and edition helpers and C# literal
helpers.

A generator in a sibling folder imports it with:

```python
sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 's158-xlsx'))
import s158_xlsx
```

It needs [openpyxl](https://pypi.org/project/openpyxl/).
