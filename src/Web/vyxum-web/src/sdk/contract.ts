// The contract between the web application and the screens of separately built modules.
// Plain data without imports: the Vite config reads it too (shim files and the import map).

/**
 * Version of the module SDK (`@vyxum/sdk` and the `register(host)` contract). Raise it when the SDK gains something;
 * never remove or change what an earlier version offered, so modules built for an older version keep working.
 * Version 2: `register` may return `pages` (screens on the whole window) and `sidebar` (a component in the menu),
 * and a 401 answer with `signInPath` sends the user to that screen.
 * Version 3: `register` may return `slots`: components the application places in named places of its own screens
 * (see MODULE_SLOTS). The application knows the places, never the modules that fill them.
 * Version 4: the guide parts of the application's own screens: `GuideTarget`, `GuideButton`, `PracticeBanner` and
 * `useGuide` (the guide API at /api/guide is plain `apiGet` and `apiPost` for a module that needs more).
 * Version 5: `register` may return `help`: guides for the "How to use" page (see HELP_PICTURES for the built-in pictures).
 * Version 6: `playTone(tone)` plays the operator tones 'ok', 'stop' and 'done' with the station's sound setting.
 */
export const SDK_VERSION = 6;

/**
 * Names of the built-in pictures a module's help guide or step may use (SDK 5). Any other value is read as the URL of
 * an image, for example `host.assetUrl('step1.svg')`.
 */
export const HELP_PICTURES = [
  'scale',
  'box',
  'save',
  'list',
  'calendar',
  'excel',
  'cancel',
  'plus',
  'keyboard',
  'settings',
  'cable',
  'warning',
  'file',
  'check',
  'touch',
  'search',
  'wait',
] as const;

/** A name from HELP_PICTURES. */
export type HelpPicture = (typeof HELP_PICTURES)[number];

/**
 * The named places of the application's screens that modules may fill (SDK 3). Each slot documents the props its
 * components get; a module's component must render nothing when it has nothing to say.
 *
 * - `weighing.panel`: on the weighing screen, above the live weight, column wide. Props: `WeighingPanelProps`.
 */
export const MODULE_SLOTS = ['weighing.panel'] as const;

/** Oldest SDK version this application still serves. */
export const MIN_SDK_VERSION = 1;

/** Global the application fills before any module is imported; the shim files read it. */
export const SHARED_GLOBAL = '__vyxumShared';

/** URL folder of the shim files (emitted by the build, served by the dev server). */
export const SHARED_PATH = '/vyxum-shared/';

export interface SharedModule {
  /** Key in the shared global. */
  key: string;
  /** File name of the shim under SHARED_PATH. */
  file: string;
  /** Bare specifiers that modules import and the import map points at the shim. */
  specifiers: readonly string[];
  /** npm package to read the export names from at build time; the SDK lists its own names instead. */
  packageName?: string;
  /** Export names to write into the shim when there is no package to read them from. */
  names?: readonly string[];
}

/** What a module may import as a bare specifier. Everything else must be bundled into the module. */
export const SHARED_MODULES: readonly SharedModule[] = [
  { key: 'react', file: 'react.js', specifiers: ['react'], packageName: 'react' },
  { key: 'react/jsx-runtime', file: 'react-jsx-runtime.js', specifiers: ['react/jsx-runtime'], packageName: 'react/jsx-runtime' },
  // Modules built in development mode import `jsxDEV`; the application's production runtime has none, so the
  // host exposes the production functions under the development names.
  {
    key: 'react/jsx-dev-runtime',
    file: 'react-jsx-dev-runtime.js',
    specifiers: ['react/jsx-dev-runtime'],
    names: ['Fragment', 'jsx', 'jsxs', 'jsxDEV'],
  },
  { key: 'react-dom', file: 'react-dom.js', specifiers: ['react-dom'], packageName: 'react-dom' },
  { key: 'react-dom/client', file: 'react-dom-client.js', specifiers: ['react-dom/client'], packageName: 'react-dom/client' },
  {
    key: 'react-router-dom',
    file: 'react-router-dom.js',
    specifiers: ['react-router-dom', 'react-router'],
    packageName: 'react-router-dom',
  },
  { key: 'sdk', file: 'sdk.js', specifiers: ['@vyxum/sdk'] },
];

/** Names `@vyxum/sdk` exports. A test checks that the SDK object has exactly these. */
export const SDK_EXPORTS: readonly string[] = [
  'sdkVersion',
  // Strings and culture
  'useT',
  'useCulture',
  // HTTP API
  'request',
  'apiGet',
  'apiPost',
  'apiPut',
  'apiDelete',
  'apiText',
  'apiBlob',
  'apiFile',
  'withQuery',
  'ApiError',
  'NetworkError',
  'ValidationError',
  'RuleError',
  // Formatting (decimal comma, thousands dot in Turkish)
  'formatDecimal',
  'formatWeight',
  'formatMoney',
  'formatDate',
  'formatTime',
  'formatDateTime',
  // Shell
  'PageHeader',
  'useModules',
  'useModuleLicense',
  'licenseSettingsPath',
  // Guide parts (version 4)
  'GuideTarget',
  'GuideButton',
  'PracticeBanner',
  'useGuide',
  // Operator sounds (version 6)
  'playTone',
];

/** The import map: bare specifier → shim URL. */
export function importMap(): { imports: Record<string, string> } {
  const imports: Record<string, string> = {};
  for (const shared of SHARED_MODULES) {
    for (const specifier of shared.specifiers) imports[specifier] = SHARED_PATH + shared.file;
  }
  return { imports };
}

const identifier = /^[A-Za-z_$][\w$]*$/;
const reserved = new Set(['default', 'module', 'exports', '__esModule']);

/** Source of a shim ES module that re-exports `names` of the shared module `key` from the shared global. */
export function shimSource(key: string, names: readonly string[]): string {
  const exported = [...new Set(names)].filter((n) => identifier.test(n) && !reserved.has(n)).sort();
  const lines = [
    '// Generated by the Vyxum web build: re-exports a module of the web application to separately built modules.',
    `const shared = globalThis[${JSON.stringify(SHARED_GLOBAL)}];`,
    `const m = shared && shared[${JSON.stringify(key)}];`,
    `if (!m) throw new Error(${JSON.stringify(`Vyxum shared module '${key}' is not available; the web application must load first.`)});`,
    'export default m.default ?? m;',
  ];
  if (exported.length > 0) {
    lines.push(`export const ${exported.map((n) => `${n} = m.${n}`).join(',\n  ')};`);
  }
  return lines.join('\n') + '\n';
}
