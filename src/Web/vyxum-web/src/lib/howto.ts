// The guides of the "How to use" page. Plain data: texts are resource keys with the `shell.HowTo` prefix, pictures are
// names of the built-in pictograms (see HELP_PICTURES). Modules add their own guides through `help` (SDK 5).
import type { HelpPicture } from '../sdk/contract';
import { routes } from '../shell/navigation';

export interface HowToStep {
  /** Resource key of the one short sentence (for a problem card: the problem). */
  textKey: string;
  /** Resource key of the fix, for a problem card. */
  fixKey?: string;
  /** A built-in picture name, or the URL of an image from a module. */
  picture: string;
}

/** Extra buttons next to "Open this screen". */
export type HowToAction = 'show' | 'practice';

export interface HowToGuide {
  /** Id in the address (`?g=`); a module guide is `{moduleId}.{id}`. */
  id: string;
  titleKey: string;
  picture: string;
  steps: readonly HowToStep[];
  /** Screen the "Open this screen" button goes to. */
  path?: string;
  /** Module that must be loaded for the guide to show. */
  module?: string;
  /** Capability that must be available (module guides). */
  capability?: string;
  actions?: readonly HowToAction[];
}

const step = (textKey: string, picture: HelpPicture, fixKey?: string): HowToStep =>
  fixKey === undefined ? { textKey, picture } : { textKey, picture, fixKey };

export const coreGuides: readonly HowToGuide[] = [
  {
    id: 'weighing',
    titleKey: 'shell.HowToWeighingTitle',
    picture: 'scale',
    module: 'weighing',
    path: routes.weighing,
    actions: ['show', 'practice'],
    steps: [step('shell.HowToWeighingStep1', 'box'), step('shell.HowToWeighingStep2', 'scale'), step('shell.HowToWeighingStep3', 'save')],
  },
  {
    id: 'records',
    titleKey: 'shell.HowToRecordsTitle',
    picture: 'list',
    module: 'weighing',
    path: routes.records,
    steps: [
      step('shell.HowToRecordsStep1', 'list'),
      step('shell.HowToRecordsStep2', 'calendar'),
      step('shell.HowToRecordsStep3', 'excel'),
      step('shell.HowToRecordsStep4', 'cancel'),
    ],
  },
  {
    id: 'products',
    titleKey: 'shell.HowToProductsTitle',
    picture: 'box',
    module: 'products',
    path: routes.products,
    steps: [
      step('shell.HowToProductsStep1', 'box'),
      step('shell.HowToProductsStep2', 'plus'),
      step('shell.HowToProductsStep3', 'keyboard'),
      step('shell.HowToProductsStep4', 'save'),
    ],
  },
  {
    id: 'scale',
    titleKey: 'shell.HowToScaleTitle',
    picture: 'settings',
    path: routes.settingsDevices,
    steps: [
      step('shell.HowToScaleStep1', 'settings'),
      step('shell.HowToScaleStep2', 'search'),
      step('shell.HowToScaleStep3', 'scale'),
      step('shell.HowToScaleStep4', 'check'),
    ],
  },
  {
    id: 'license',
    titleKey: 'shell.HowToLicenseTitle',
    picture: 'file',
    path: routes.settingsLicense,
    steps: [step('shell.HowToLicenseStep1', 'settings'), step('shell.HowToLicenseStep2', 'file'), step('shell.HowToLicenseStep3', 'check')],
  },
  {
    id: 'problems',
    titleKey: 'shell.HowToProblemsTitle',
    picture: 'warning',
    steps: [
      step('shell.HowToProblemsStep1', 'warning', 'shell.HowToProblemsFix1'),
      step('shell.HowToProblemsStep2', 'warning', 'shell.HowToProblemsFix2'),
      step('shell.HowToProblemsStep3', 'warning', 'shell.HowToProblemsFix3'),
    ],
  },
];

/** Core guides whose module is loaded. */
export function visibleCoreGuides(hasModule: (id: string) => boolean): HowToGuide[] {
  return coreGuides.filter((guide) => guide.module === undefined || hasModule(guide.module));
}

/** The guide a `?g=` value names; the first one when it names none. */
export function selectGuide<T extends { id: string }>(guides: readonly T[], id: string | null): T | undefined {
  return guides.find((guide) => guide.id === id) ?? guides[0];
}
