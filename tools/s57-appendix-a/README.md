# S-57 Appendix A tables

These scripts generate
`src/EncDotNet.S100.Datasets.S57/Validation/S57AppendixA.cs` from IHO S-57
Ed 3.1 Appendix A (the IHO Object Catalogue), as S-57 Supplement No. 3 (June
2014) amends it. The table has:

- the attributes each object class allows: the union of its `Attribute_A`,
  `Attribute_B` and `Attribute_C` sets in Chapter 1. Supplement No. 3
  restates the whole set of each class it changes, and those sets replace
  Chapter 1's.
- each attribute's type letter and the minimum and maximum values Chapter 2
  gives it.

S-58 checks 547 (attributes the class doesn't allow) and 26b (attribute
values in range) use it. The table holds facts only (acronyms, sets, types
and limits). The scripts don't copy definitions, references or remarks, which
are IHO text.

`EncDotNet.S57`'s `S57ObjectCatalogue` has codes, types and enumerated
values, but no per-class attribute sets or value limits. If those move
upstream, this table can go.

## Regenerate

The PDFs are on the IHO site:

- <https://iho.int/uploads/user/pubs/standards/s-57/31ApAch1.pdf> (Chapter 1, object classes)
- <https://iho.int/uploads/user/pubs/standards/s-57/31ApAch2.pdf> (Chapter 2, attributes)
- <https://iho.int/uploads/user/pubs/standards/s-57/S-57_e3.1_Supp3_Jun14_EN.pdf> (Supplement No. 3)

Download them outside the repository, convert them with `pdftotext -layout`,
and run:

```bash
python3 tools/s57-appendix-a/extract.py 31ApAch1.txt 31ApAch2.txt S-57_e3.1_Supp3_Jun14_EN.txt > appendix-a.json
python3 tools/s57-appendix-a/generate_cs.py appendix-a.json > src/EncDotNet.S100.Datasets.S57/Validation/S57AppendixA.cs
```

Don't commit the PDFs or their text: they are IHO material.
