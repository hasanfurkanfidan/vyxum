// Loads the screens of separately built modules (decision "Ücretli modül ekranları", phase F4).
// A module with screens embeds a compiled ES module in its assembly; the host serves it at /modules/{id}/...
// only when the module may load it and lists the entry in /api/ui/modules. The entry exports
// `register(host)`, which returns the module's routes (under /m/{id}/) and menu entries.
import type { ComponentType, ReactNode } from 'react';
import type { UiModule } from '../lib/api';
import { MIN_SDK_VERSION, MODULE_SLOTS, SDK_VERSION } from '../sdk/contract';
import { licenseInfo, type ModuleLicenseInfo } from '../sdk/license';
import { modulePath, type ModuleNavItem, type NavGroupId } from './navigation';

/** What the application hands to a module's `register`. */
export interface ModuleHost {
  /** SDK version of the application. */
  sdkVersion: number;
  moduleId: string;
  /** Address the module's routes live under: `/m/{moduleId}`. */
  basePath: string;
  /** License state when the module was loaded; use `useModuleLicense` from `@vyxum/sdk` for the current one. */
  license: ModuleLicenseInfo;
  /** URL of another file of the module's embedded front end, e.g. `assetUrl('logo.svg')`. */
  assetUrl: (path: string) => string;
}

export interface ModuleRouteDefinition {
  /** Path relative to `/m/{moduleId}/`; empty for the module's start screen. May contain route parameters. */
  path: string;
  /** The screen: a component (rendered without props) or an element. */
  component?: ComponentType;
  element?: ReactNode;
  /** Capability that must be available for the route to exist. */
  capability?: string;
}

export interface ModuleNavDefinition {
  /** Resource key of the label; the module ships its strings in its own resource files. */
  labelKey: string;
  /** Path relative to `/m/{moduleId}/`, as in the routes. */
  path: string;
  /** Menu group; `modules` by default. */
  group?: Extract<NavGroupId, 'modules' | 'system' | 'settings'>;
}

/** A named place of the application's screens (SDK 3). */
export type ModuleSlotName = (typeof MODULE_SLOTS)[number];

/** SDK 3: a component the application shows in one of its slots. */
export interface ModuleSlotDefinition {
  /** The place, one of `MODULE_SLOTS`. */
  slot: string;
  /** The component; it gets the slot's props. */
  component: ComponentType<any>;
  /** Capability that must be available for the component to be shown. */
  capability?: string;
}

/** SDK 5: one step of a help guide. */
export interface ModuleHelpStep {
  /** Resource key of the one short sentence. */
  textKey: string;
  /** A built-in picture (`HELP_PICTURES`) or the URL of an image (for example `host.assetUrl('a.svg')`). */
  picture?: string;
}

/** SDK 5: a guide for the "How to use" page. */
export interface ModuleHelpDefinition {
  /** Unique within the module; the guide's address id is `{moduleId}.{id}`. */
  id: string;
  /** Resource key of the guide's title. */
  titleKey: string;
  picture?: string;
  steps: ModuleHelpStep[];
  /** Path relative to `/m/{moduleId}/` of the screen the "Open this screen" button goes to. */
  path?: string;
  /** Capability that must be available for the guide to be shown. */
  capability?: string;
}

/** What `register(host)` returns. */
export interface ModuleRegistration {
  routes?: ModuleRouteDefinition[];
  nav?: ModuleNavDefinition[];
  /**
   * SDK 2: screens shown on the whole window, without the menu (for example a sign-in screen), at the same
   * `/m/{moduleId}/{path}` addresses as `routes`. A page wins over a route with the same path.
   */
  pages?: ModuleRouteDefinition[];
  /** SDK 2: a small component the menu shows under its entries (for example who is signed in). */
  sidebar?: ComponentType;
  /** SDK 3: components for named places of the application's screens. */
  slots?: ModuleSlotDefinition[];
  /** SDK 5: guides for the "How to use" page. */
  help?: ModuleHelpDefinition[];
}

export interface ModuleEntry {
  register: (host: ModuleHost) => ModuleRegistration;
}

/** A module's help guide after validation. */
export interface ModuleHelpGuide {
  /** `{moduleId}.{id}` */
  id: string;
  moduleId: string;
  titleKey: string;
  picture?: string;
  steps: ModuleHelpStep[];
  /** Full address (`/m/{moduleId}/...`) of the screen to open. */
  path?: string;
  capability?: string;
}

export type LoadedModuleUi =
  | {
      id: string;
      status: 'loaded';
      routes: ModuleRouteDefinition[];
      nav: ModuleNavItem[];
      pages: ModuleRouteDefinition[];
      sidebar?: ComponentType;
      slots: ModuleSlotDefinition[];
      /** SDK 5: guides with their final id (`{moduleId}.{id}`) and the path as a full address. */
      help: ModuleHelpGuide[];
    }
  | { id: string; status: 'failed' | 'incompatible'; error: string };

/** Imports a module entry by URL. Tests replace it. */
export type ModuleImporter = (url: string) => Promise<unknown>;

export const browserImporter: ModuleImporter = (url) => import(/* @vite-ignore */ url);

/** True when the module has screens the application may load: listed with an entry and not locked. */
export function isLoadable(module: UiModule): boolean {
  return module.ui != null && module.license !== 'locked';
}

/** True when this application can serve a module built against `sdkVersion`. */
export function isSdkCompatible(sdkVersion: number): boolean {
  return Number.isInteger(sdkVersion) && sdkVersion >= MIN_SDK_VERSION && sdkVersion <= SDK_VERSION;
}

function isEntry(value: unknown): value is ModuleEntry {
  return typeof value === 'object' && value !== null && typeof (value as { register?: unknown }).register === 'function';
}

function normalizePath(path: unknown): string {
  if (typeof path !== 'string') throw new Error('A route or menu path must be a string.');
  const relative = path.replace(/^\/+/, '').replace(/\/+$/, '');
  if (relative.split('/').some((segment) => segment === '..' || segment === '.')) {
    throw new Error(`Invalid module path '${path}'.`);
  }
  return relative;
}

function checkRoutes(routes: ModuleRouteDefinition[]): ModuleRouteDefinition[] {
  return routes.map((route) => {
    if (route.component === undefined && route.element === undefined) throw new Error('A route needs a component or an element.');
    return { ...route, path: normalizePath(route.path) };
  });
}

const knownSlots: ReadonlySet<string> = new Set(MODULE_SLOTS);

function checkSlots(id: string, slots: ModuleSlotDefinition[]): ModuleSlotDefinition[] {
  return slots.flatMap((item) => {
    if (typeof item !== 'object' || item === null || typeof item.slot !== 'string') throw new Error('A slot entry needs a slot name.');
    if (typeof item.component !== 'function' && typeof item.component !== 'object') throw new Error('A slot entry needs a component.');
    // A slot this application does not have is left out, so the rest of the module still works.
    if (!knownSlots.has(item.slot)) {
      console.warn(`Module '${id}' fills the unknown slot '${item.slot}'; it is not shown.`);
      return [];
    }
    return [item.capability === undefined ? { slot: item.slot, component: item.component } : { slot: item.slot, component: item.component, capability: item.capability }];
  });
}

function checkHelp(id: string, help: ModuleHelpDefinition[]): ModuleHelpGuide[] {
  const seen = new Set<string>();
  return help.map((item) => {
    if (typeof item !== 'object' || item === null) throw new Error('A help entry must be an object.');
    if (typeof item.id !== 'string' || item.id.length === 0) throw new Error('A help entry needs an id.');
    if (seen.has(item.id)) throw new Error(`Help entry id '${item.id}' is used twice.`);
    seen.add(item.id);
    if (typeof item.titleKey !== 'string' || item.titleKey.length === 0) throw new Error('A help entry needs a titleKey.');
    if (!Array.isArray(item.steps) || item.steps.length === 0) throw new Error('A help entry needs at least one step.');
    if (item.picture !== undefined && typeof item.picture !== 'string') throw new Error('A help picture must be a string.');
    const steps = item.steps.map((step): ModuleHelpStep => {
      if (typeof step !== 'object' || step === null || typeof step.textKey !== 'string' || step.textKey.length === 0) {
        throw new Error('A help step needs a textKey.');
      }
      if (step.picture !== undefined && typeof step.picture !== 'string') throw new Error('A help picture must be a string.');
      return step.picture === undefined ? { textKey: step.textKey } : { textKey: step.textKey, picture: step.picture };
    });
    const guide: ModuleHelpGuide = { id: `${id}.${item.id}`, moduleId: id, titleKey: item.titleKey, steps };
    if (item.picture !== undefined) guide.picture = item.picture;
    if (item.path !== undefined) guide.path = modulePath(id, normalizePath(item.path));
    if (item.capability !== undefined) guide.capability = item.capability;
    return guide;
  });
}

function validate(
  id: string,
  registration: unknown,
): {
  routes: ModuleRouteDefinition[];
  nav: ModuleNavItem[];
  pages: ModuleRouteDefinition[];
  sidebar?: ComponentType;
  slots: ModuleSlotDefinition[];
  help: ModuleHelpGuide[];
} {
  if (typeof registration !== 'object' || registration === null) throw new Error('register(host) must return an object.');
  const { routes = [], nav = [], pages = [], sidebar, slots = [], help = [] } = registration as ModuleRegistration;
  if (!Array.isArray(routes) || !Array.isArray(nav) || !Array.isArray(pages) || !Array.isArray(slots) || !Array.isArray(help)) {
    throw new Error('routes, nav, pages, slots and help must be arrays.');
  }
  if (sidebar !== undefined && typeof sidebar !== 'function' && typeof sidebar !== 'object') throw new Error('sidebar must be a component.');

  const checkedRoutes = checkRoutes(routes);
  const checkedNav = nav.map((item): ModuleNavItem => {
    if (typeof item.labelKey !== 'string' || item.labelKey.length === 0) throw new Error('A menu entry needs a labelKey.');
    const group = item.group ?? 'modules';
    if (group !== 'modules' && group !== 'system' && group !== 'settings') throw new Error(`Unknown menu group '${String(group)}'.`);
    return { labelKey: item.labelKey, path: modulePath(id, normalizePath(item.path)), module: id, group };
  });
  const checked = { routes: checkedRoutes, nav: checkedNav, pages: checkRoutes(pages), slots: checkSlots(id, slots), help: checkHelp(id, help) };
  return sidebar === undefined ? checked : { ...checked, sidebar };
}

/** Imports one module's entry and registers it. Never throws: a failure comes back as a `failed` result. */
export async function loadModuleUi(module: UiModule, importer: ModuleImporter = browserImporter): Promise<LoadedModuleUi> {
  const ui = module.ui;
  if (!ui) return { id: module.id, status: 'failed', error: 'The module has no screens to load.' };
  if (!isSdkCompatible(ui.sdkVersion)) {
    const error = `Module '${module.id}' needs SDK version ${ui.sdkVersion}; this application offers ${MIN_SDK_VERSION} to ${SDK_VERSION}.`;
    console.error(error);
    return { id: module.id, status: 'incompatible', error };
  }

  try {
    const entry = await importer(ui.entry);
    if (!isEntry(entry)) throw new Error('The entry does not export a register(host) function.');
    // The entry may state the SDK version it was really built against; it must agree with what the manifest said.
    const exported = (entry as { sdkVersion?: unknown }).sdkVersion;
    if (exported !== undefined && !isSdkCompatible(exported as number)) {
      const error = `Module '${module.id}' was built for SDK version ${String(exported)}; this application offers ${MIN_SDK_VERSION} to ${SDK_VERSION}.`;
      console.error(error);
      return { id: module.id, status: 'incompatible', error };
    }
    const basePath = modulePath(module.id);
    const host: ModuleHost = {
      sdkVersion: SDK_VERSION,
      moduleId: module.id,
      basePath,
      license: licenseInfo(module.license),
      assetUrl: (path) => new URL(normalizePath(path), new URL(ui.entry, window.location.href)).pathname,
    };
    return { id: module.id, status: 'loaded', ...validate(module.id, entry.register(host)) };
  } catch (error) {
    console.error(`Loading the screens of module '${module.id}' failed.`, error);
    return { id: module.id, status: 'failed', error: error instanceof Error ? error.message : String(error) };
  }
}

/** Loads the screens of every loadable module, side by side; one failing module does not stop the others. */
export function loadModuleUis(modules: readonly UiModule[], importer: ModuleImporter = browserImporter): Promise<LoadedModuleUi[]> {
  return Promise.all(modules.filter(isLoadable).map((module) => loadModuleUi(module, importer)));
}
