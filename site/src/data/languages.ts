// The languages SoundCharts' own text is in, read from its Strings.<tag>.resx files
// at build time: a language appears on the page when its file lands on main, so
// there is no list to keep here.
import { readdirSync } from 'node:fs';
import { join } from 'node:path';

// Astro runs in site/. Listing the folder, rather than import.meta.glob, keeps the
// files themselves out of the build.
const files = readdirSync(join(process.cwd(), '..', 'src', 'EncDotNet.S100.Viewer', 'Resources'));

export interface Language {
  /** The language tag, such as `pt-BR`. */
  tag: string;
  /** The language's name in that language, such as "Français". */
  name: string;
}

const toLanguage = (tag: string): Language => {
  const name = new Intl.DisplayNames([tag], { type: 'language', languageDisplay: 'standard' }).of(tag) ?? tag;
  return { tag, name: name.charAt(0).toLocaleUpperCase(tag) + name.slice(1) };
};

/** English, then the translations by their own names, as in the app's Settings. */
export const languages: Language[] = [
  toLanguage('en'),
  ...files
    .flatMap((file) => file.match(/^Strings\.([A-Za-z-]+)\.resx$/)?.[1] ?? [])
    .map(toLanguage)
    .sort((a, b) => a.name.localeCompare(b.name, 'en')),
];

/** The languages with an `L1-<tag>` capture, in the order of the row's tabs. */
export const languageShots = ['nb', 'fr', 'ja'].map(toLanguage);
