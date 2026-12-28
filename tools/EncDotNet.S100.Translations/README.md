# EncDotNet.S100.Translations

Translations checks the translated `.resx` files of SoundCharts and the
libraries, lists the strings that need translating, and records which
translations a person has approved. It doesn't translate anything itself.

| Command | What it does |
|---|---|
| [`check`](#check) | Fail on translations that would show wrong text, and report how much is translated. |
| [`list`](#list) | List a language's strings that need translating or reviewing. |
| [`mark`](#mark) | Record that translations match today's English, and whether a person approved them. |
| [`prune`](#prune) | Remove translations that a change to the English broke, so English is shown instead. |

Run it from the repository root:

```bash
dotnet run --project tools/EncDotNet.S100.Translations -- check
```

From another folder, pass `--root path/to/repository`.

## Translated files

A `.resx` file under `src/` holds the English text. Its translations are beside
it, named by language: `Strings.fr.resx` translates `Strings.resx`. The language
tag has to be written as .NET writes it, such as `pt-BR`.

The comment of a translated entry is its state: `machine` or `reviewed`, then
the start of a hash of the English text it was made from.

```xml
<data name="Button_Close" xml:space="preserve">
  <value>Fermer</value>
  <comment>reviewed 7d9eb7ac</comment>
</data>
```

| State | Meaning |
|---|---|
| Missing | There's no translation. SoundCharts shows the English text. |
| Outdated | The English text changed since it was translated. SoundCharts shows the old translation. |
| Machine | Up to date, but no person has checked it. |
| Reviewed | Up to date, and a person wrote or approved it. |

A text about a number of things has an entry for each plural form of its
language, not of English. Polish has `Ships_one`, `Ships_few` and `Ships_many`
for the English `Ships_one` and `Ships_other`. `Ships_other` is optional there:
it's the fallback when another form is missing.

### Safety-relevant text

Start the comment of an English entry with `Safety:` when a wrong translation
could endanger a vessel: it could make the water, traffic or data seem safer,
newer or more complete than it is, or change the meaning of an alert, a
direction, a datum or a safety setting.

```xml
<data name="Verdict_Danger" xml:space="preserve">
  <value>Danger on the route</value>
  <comment>Safety: the verdict of a route check.</comment>
</data>
```

The mark says that a person *should* approve the translation. It doesn't hold
the translation back: SoundCharts shows a machine translation until someone
does. `check` counts the ones nobody has approved for the current English text.
To hand them to a reviewer:

```bash
dotnet run --project tools/EncDotNet.S100.Translations -- list --language fr --state machine --state outdated --safety --json
```

Record their approval with [`mark --reviewed`](#mark).

## Glossary

[`glossary.json`](https://github.com/philliphoff/EncDotNet.S100/blob/main/tools/EncDotNet.S100.Translations/glossary.json)
keeps translations consistent. `list --json` gives a translator the parts of it
that each string needs.

| Part | What's in it |
|---|---|
| `terms` | Nautical and product terms, with what each means in SoundCharts. `forms` has other spellings and short forms. `translations` has the chosen translation for each language, such as `"fr": "tirant d'eau"`. |
| `keep` | Text that's the same in every language: product names, S-100 numbers, units and abbreviations. Each group lists `words`, or has a regular expression in `pattern`. |

Add a term when its everyday meaning would mislead a translator, such as
"draft" or "leg", or when it has to be translated the same way everywhere. Give
the meaning in SoundCharts in your own words. Terms are found by word, so if
SoundCharts also uses the word in another sense, say so in the meaning.

Don't copy definitions or translations from the
[IHO Hydrographic Dictionary (S-32)](https://portal.iho.int/iho-ohi/S32/): the
IHO allows that only with written permission. Use it to check your own.

## `check`

```bash
dotnet run --project tools/EncDotNet.S100.Translations -- check
```

These are problems, and fail the check:

- An entry with no English string, or for a plural form the language doesn't
  have.
- An entry that's empty or in the file more than once.
- Placeholders that differ from the English ones. They can be in another order,
  but `{0:0.0}` has to stay `{0:0.0}`. In a plural form, the number can be left
  out only if the form stands for a single number: French uses its singular for
  0 and 1, so it has to say which.
- Braces that aren't a valid .NET composite format.
- A comment that isn't a state.
- A file for a language tag that .NET doesn't know.

Missing, outdated and unreviewed translations are only counted:

```text
| Language | Strings | Translated | Reviewed | Machine | Outdated | Missing | Safety to approve | Problems |
|---|--:|--:|--:|--:|--:|--:|--:|--:|
| fr | 5570 | 99% | 0 | 5567 | 2 | 1 | 743 | 0 |
```

| Option | Effect |
|---|---|
| `--summary <PATH>` | Also append the report to a Markdown file. |
| `--github` | Write problems as GitHub Actions annotations. |

| Exit code | Meaning |
|---|---|
| `0` | No problems. |
| `2` | At least one problem. |

CI runs `check` on every pull request. If it fails because you renamed, removed
or changed an English string, run [`prune`](#prune).

## `list`

```bash
dotnet run --project tools/EncDotNet.S100.Translations -- list --language fr
dotnet run --project tools/EncDotNet.S100.Translations -- list --language fr --state machine --json
```

`list` gives the missing and outdated strings. `--state` chooses others:
`missing`, `outdated`, `machine` or `reviewed`; repeat it for more than one.
`--safety` gives only [safety-relevant text](#safety-relevant-text).
`--json` adds the note to translators, the translation there is, and what the
string uses from the [glossary](#glossary). The language
doesn't need a file yet.

## `mark`

```bash
dotnet run --project tools/EncDotNet.S100.Translations -- mark --language fr --reviewed Button_Close "Verdict_*"
```

`mark` writes the state of the entries you name, with the hash of today's
English text. `*` stands for any characters. Pass `--reviewed` for translations
a person wrote or approved, and `--machine` for others.

Use it after you add or correct a translation by hand, or when a change to the
English text doesn't change what the translation should say.

## `prune`

```bash
dotnet run --project tools/EncDotNet.S100.Translations -- prune --language fr
```

`prune` removes:

- entries with no English string, or for a plural form the language doesn't have
- outdated entries whose placeholders no longer match

SoundCharts shows the English text until they're translated again. Outdated
entries that still work stay, and so do mistakes in up-to-date translations:
correct those in the file.
