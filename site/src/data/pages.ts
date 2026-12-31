// The site's detail pages and the section ids on each one. Ids are published
// permalinks: when a section moves to another page, move its id here too, so links
// to where it used to be keep working (see README.md, "Section links").

export interface Section {
  id: string;
  /** Shown in the page's own contents list. Sections without one are only link targets. */
  label?: string;
}

export interface Page {
  path: string;
  name: string;
  /** One line about the page, for the links between pages. */
  blurb: string;
  sections: Section[];
}

export const pages: Page[] = [
  {
    path: 'viewer/',
    name: 'Viewer',
    blurb: 'Layers, time, a live legend and answers to "what is that?"',
    sections: [
      { id: 'viewer' },
      { id: 'viewer-layers', label: 'Layers' },
      { id: 'viewer-timeline', label: 'Timeline' },
      { id: 'viewer-inspect', label: 'Inspect' },
      { id: 'viewer-split', label: 'Split map' },
      { id: 'viewer-languages', label: 'Languages' },
      { id: 'reference', label: 'Legend and reference' },
      { id: 'reference-legend' },
      { id: 'reference-why' },
      { id: 'reference-chart' },
      { id: 'reference-settings' },
      { id: 'reference-export' },
      { id: 'palettes', label: 'Palettes' },
    ],
  },
  {
    path: 'passage/',
    name: 'Passage planning',
    blurb: 'Sketch a route, check it at your ETA and stay warned.',
    sections: [
      { id: 'passage' },
      { id: 'passage-plan', label: 'Plan' },
      { id: 'passage-check', label: 'Check route' },
      { id: 'passage-section', label: 'Cross section' },
      { id: 'passage-sonar', label: 'Sonar (preview)' },
      { id: 'passage-warnings', label: 'Warnings' },
      { id: 'passage-warning-findings' },
      { id: 'passage-ci', label: 'Checks in CI' },
    ],
  },
  {
    path: 'traffic/',
    name: 'Traffic',
    blurb: 'Live AIS, close approaches, fleets and watch areas.',
    sections: [
      { id: 'traffic' },
      { id: 'traffic-ais', label: 'AIS' },
      { id: 'traffic-encounters', label: 'Close approaches' },
      { id: 'traffic-fleet', label: 'Fleets' },
      { id: 'traffic-watch', label: 'Shore watch' },
      { id: 'traffic-own-ship', label: 'Own ship' },
      { id: 'traffic-developers', label: 'In your code' },
    ],
  },
  {
    path: 'weather/',
    name: 'Weather',
    blurb: 'Wind, waves, ice, storms and fronts over the chart.',
    sections: [
      { id: 'weather' },
      { id: 'weather-wind-waves', label: 'Wind and waves' },
      { id: 'weather-ocean', label: 'Ocean' },
      { id: 'weather-hazards', label: 'Hazards' },
      { id: 'weather-cyclones', label: 'Tropical cyclones' },
      { id: 'weather-surface-analysis', label: 'Surface analysis' },
      { id: 'weather-route', label: 'On a route' },
      { id: 'weather-fog' },
      { id: 'weather-rain' },
      { id: 'weather-sources', label: 'Sources' },
    ],
  },
  {
    path: 'data/',
    name: 'Data',
    blurb: 'The S-100 products it reads, and where to get them.',
    sections: [
      { id: 'data' },
      ...['s-101', 's-57', 's-102', 's-104', 's-111', 's-124', 's-125', 's-411', 's-421', 's-129', 's-401', 's-131'].map(
        (id) => ({ id }),
      ),
      { id: 'standards', label: 'Supported standards' },
      { id: 'library', label: 'Library' },
      { id: 'library-browse' },
      { id: 'library-catalogues', label: 'Online catalogues' },
      { id: 'library-validation', label: 'Validation' },
      { id: 'library-protected', label: 'Protected charts' },
      { id: 'library-ecdis', label: 'Display controls' },
    ],
  },
  {
    path: 'developers/',
    name: 'Developers',
    blurb: 'The .NET library, command line, MCP server and add-ins.',
    sections: [
      { id: 'developers' },
      { id: 'developers-sdk', label: '.NET library' },
      { id: 'developers-cli', label: 'Command line' },
      { id: 'developers-mcp', label: 'MCP server' },
      { id: 'developers-addins', label: 'Add-ins' },
    ],
  },
];

/** Looks up a page by its path, e.g. `weather/`. */
export function getPage(path: string): Page {
  const page = pages.find((p) => p.path === path);
  if (!page) throw new Error(`No page '${path}' in src/data/pages.ts.`);
  return page;
}

/** Section id → page path, for links made when every section was on the home page. */
export const sectionPages: Record<string, string> = Object.fromEntries(
  pages.flatMap(({ path, sections }) => sections.map(({ id }) => [id, path])),
);
