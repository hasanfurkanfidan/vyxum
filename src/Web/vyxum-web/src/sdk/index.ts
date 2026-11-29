// @vyxum/sdk: the stable surface the web application offers to separately built module screens.
// Modules import it as a bare specifier; the import map points it at a shim that re-exports this object.
// Only add to it (and raise SDK_VERSION); never remove or change what is here.
import { GuideButton } from '../components/guide/GuideButton';
import { GuideTarget } from '../components/guide/GuideTarget';
import { PracticeBanner } from '../components/guide/PracticeBanner';
import { useGuide } from '../components/guide/useGuide';
import { useT, useCulture } from '../i18n/I18nProvider';
import {
  ApiError,
  NetworkError,
  RuleError,
  ValidationError,
  apiBlob,
  apiDelete,
  apiFile,
  apiGet,
  apiPost,
  apiPut,
  apiText,
  request,
  withQuery,
} from '../lib/api';
import { playTone } from '../lib/sound';
import { formatDate, formatDateTime, formatDecimal, formatMoney, formatTime, formatWeight } from '../lib/format';
import { useModules } from '../shell/ModulesProvider';
import { PageHeader } from '../shell/PageHeader';
import { routes } from '../shell/navigation';
import { SDK_VERSION } from './contract';
import { useModuleLicense } from './license';

export { useModuleLicense, type ModuleLicenseInfo, type ModuleLicenseState } from './license';

/** The SDK object, exposed to modules as `@vyxum/sdk`. */
export const sdk = {
  sdkVersion: SDK_VERSION,
  useT,
  useCulture,
  request,
  apiGet,
  apiPost,
  apiPut,
  apiDelete,
  apiText,
  apiBlob,
  apiFile,
  withQuery,
  ApiError,
  NetworkError,
  ValidationError,
  RuleError,
  formatDecimal,
  formatWeight,
  formatMoney,
  formatDate,
  formatTime,
  formatDateTime,
  PageHeader,
  useModules,
  useModuleLicense,
  /** Guide parts of the application's screens (version 4); the guide styles load with them. */
  GuideTarget,
  GuideButton,
  PracticeBanner,
  useGuide,
  /** Operator tones 'ok', 'stop' and 'done' with the station's sound setting (version 6). */
  playTone,
  /** Address of the settings page where the user loads a license file. */
  licenseSettingsPath: routes.settingsLicense,
} as const;

