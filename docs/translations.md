# Translations

SoundCharts' own text is translated from English by machine, with Claude. No
person has reviewed the translations, so corrections are welcome. The languages
are listed in [UI language](../src/EncDotNet.S100.Viewer/README.md#ui-language).

This page covers the text of the app. The language of names on the chart is a
separate setting, **Preferred Languages**, and those names come from the chart
data.

## Report a wrong translation

You don't need to know the code to report one.

1. In SoundCharts, choose **Help** > **Report Feedback…**, or
   [open an issue](https://github.com/philliphoff/EncDotNet.S100/issues/new/choose)
   on GitHub.
2. Say which language it is, where the text is, what it says, and what it should
   say. A screenshot helps.

Report a warning, a direction, a unit or a safety setting that reads wrongly
even if you don't know the right words for it.

Some text is in English in every language: the technical reason after an error,
rule and error codes, units, and names from the official catalogues. A few
messages from the libraries are too. That isn't a wrong translation; what's left
is tracked in [issue 2253](https://github.com/philliphoff/EncDotNet.S100/issues/2253).

## How text is translated

- Developers write the English text in `Strings.resx`, or in a `.resx` file of
  the library that words it, with notes that tell a translator what it means and
  where it's shown.
- A workflow translates new and changed text every week, and opens a pull
  request. A [glossary](https://github.com/philliphoff/EncDotNet.S100/blob/main/tools/EncDotNet.S100.Translations/glossary.json)
  keeps nautical terms the same everywhere.
- Continuous integration checks that translations have the right placeholders
  and plural forms. It can't check what they mean.
- Text where a mistake could endanger a vessel is marked `Safety:`, about 2,000
  entries in each language. The mark says a person should approve the
  translation. It doesn't hold the translation back: SoundCharts shows the
  machine translation until someone does.

Each translation records whether a person has approved it.

## Correct a translation

1. Find the text in the language's file, such as
   [`Strings.fr.resx`](https://github.com/philliphoff/EncDotNet.S100/blob/main/src/EncDotNet.S100.Viewer/Resources/Strings.fr.resx)
   for French, and change its `<value>`. Keep placeholders such as `{0}`.
2. If you read the language well, record that you approve it, with the entry's
   name:

   ```bash
   dotnet run --project tools/EncDotNet.S100.Translations -- mark --language fr --reviewed Button_Close
   ```

   The workflow doesn't translate it again unless its English text changes.
3. Check the files:

   ```bash
   dotnet run --project tools/EncDotNet.S100.Translations -- check
   ```

4. Open a pull request.

If the same term is wrong in many places, correct it in the language's glossary
file too, such as `glossary.fr.json`. To review the safety-relevant text of a
language, see
[Safety-relevant text](../tools/EncDotNet.S100.Translations/README.md#safety-relevant-text).

## Add a language

To ask for a language,
[open an issue](https://github.com/philliphoff/EncDotNet.S100/issues/new/choose).
It helps to say how programs in that language usually address the user, and
whether you could check a sample.

A maintainer then adds the language's style to the glossary and starts the
workflow. The steps are in
[Translations workflow](../tools/EncDotNet.S100.Translations/README.md#translations-workflow).
SoundCharts and its website list a language when its files are on `main`.
