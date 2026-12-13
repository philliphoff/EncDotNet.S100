# Annex C clause table

These scripts generate
`src/EncDotNet.S100.Datasets.S57/S101ToS57AnnexCClauses.cs`, the S-65 Annex C clause for each S-101 feature type, information type and
attribute, which `S101ToS57Translator` cites. Annex C is prose only, so the
table is built from its table of contents, matched by name against the bundled
S-101 Feature Catalogue. The scripts also list the attributes whose clause says,
without exception, that they "will not be converted", and, per feature and information type clause, the
attributes it says will not be converted on that class.

Regenerate the table when Annex C or the bundled Feature Catalogue changes:

```bash
curl -L -o annexc.pdf "https://iho.int/uploads/user/pubs/standards/s-65/S-65%20Annex%20C_Ed%201.0.0_FINAL.pdf"
pdftotext -layout annexc.pdf annexc.txt
python3 -I tools/annexc-clauses/extract_clauses.py annexc.txt src/EncDotNet.S100.Specifications/content/S101/2.0.0/fc/FeatureCatalogue.xml notconv.tsv > clauses.tsv
python3 -I tools/annexc-clauses/extract_class_drops.py annexc.txt src/EncDotNet.S100.Specifications/content/S101/2.0.0/fc/FeatureCatalogue.xml > classdrops.tsv
python3 -I tools/annexc-clauses/generate_cs.py clauses.tsv notconv.tsv src/EncDotNet.S100.Datasets.S57/S101ToS57AnnexCClauses.cs classdrops.tsv
```

`extract_check2000.py` writes
`src/EncDotNet.S100.Datasets.S57/S101ToS57AnnexCCheck2000.cs`: the clauses
that tell producers to ignore the S-58 check 2000 errors an S-101 attribute
causes on the converted cell, as (clause, S-57 attribute) pairs. It reads the
"The S-101 attribute(s) … include(s) allowable enumerate values that are not
allowable in S-57 … Check 2000 … should ignore" bullets and maps the S-101
attribute names to S-57 acronyms with a small table in the script; it reports
any name it doesn't know.

```bash
python3 -I tools/annexc-clauses/extract_check2000.py annexc.txt src/EncDotNet.S100.Datasets.S57/S101ToS57AnnexCCheck2000.cs
```

`pdftotext` is part of Poppler. Don't commit the PDF or the text: they are IHO
publications.
