import { useCallback, useEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import type { WeighingPanelProps } from '../sdk/slots';
import { Link, useSearchParams } from 'react-router-dom';
import { GuideButton } from '../components/guide/GuideButton';
import { GuideTarget } from '../components/guide/GuideTarget';
import { PracticeBanner } from '../components/guide/PracticeBanner';
import { practiceEmpty, PracticeScale } from '../components/guide/PracticeScale';
import { useGuide } from '../components/guide/useGuide';
import { TargetGauge } from '../components/weighing/TargetGauge';
import { useCulture, useT } from '../i18n/I18nProvider';
import { ApiError, RuleError, ruleErrorKey, ValidationError } from '../lib/api';
import { formatDecimal, formatMoney, formatTime, formatWeight } from '../lib/format';
import { weighingFlow } from '../lib/guide';
import { playTone } from '../lib/sound';
import { useStationSound } from '../lib/useStationSound';
import { targetView } from '../lib/target';
import {
  createRecord,
  getDevices,
  getWeighingSettings,
  listRecentRecords,
  listWeighingProducts,
  liveDevicePath,
  newRequestId,
  normalizeDevice,
  parseLiveJson,
  zeroDevice,
  type CreateRecordInput,
  type DeviceConnectionState,
  type LiveDevice,
  type LiveWeight,
  type LiveWeightState,
  type WeighingProduct,
  type WeighingRecord,
  type WeighingSettings,
  type ZeroResult,
} from '../lib/weighing';
import {
  add,
  amountOf,
  decimalToString,
  isKnownUnit,
  isPositive,
  isZero,
  parseDecimal,
  subtract,
  tareFromKilograms,
  withScale,
  type Decimal,
} from '../lib/weights';
import { ModuleSlot } from '../shell/ModuleSlot';
import { routes } from '../shell/navigation';
import { PageHeader } from '../shell/PageHeader';
import '../styles/weighing.css';
import '../styles/guide.css';

const searchDelayMs = 250;
const recentTake = 5;
/** While no scale is known, the device list is asked again this often. */
const devicePollMs = 5000;
/** Wait before opening the live stream again after the server closed it. */
const streamRetryMs = 3000;
/** How long the "saved" message stays. */
const savedNoticeMs = 4000;
/**
 * Waits between save attempts after a network error or a server error. After the last one the save gives up: the
 * server rejects a save that arrives too long after the reading the operator saw, so retrying longer only delays that.
 */
export const saveRetryDelaysMs: readonly number[] = [500, 1000, 2000, 4000];

const deviceStorageKey = 'vyxum.weighing.device';
const lotStorageKey = 'vyxum.weighing.lot';

function readStored(key: string): string | null {
  try {
    return window.localStorage.getItem(key);
  } catch {
    return null;
  }
}

function writeStored(key: string, value: string | null): void {
  try {
    if (value === null || value === '') window.localStorage.removeItem(key);
    else window.localStorage.setItem(key, value);
  } catch {
    // Storage can be blocked; the screen works without it.
  }
}

function useDebounced<T>(value: T, delay: number): T {
  const [debounced, setDebounced] = useState(value);
  useEffect(() => {
    const timer = setTimeout(() => setDebounced(value), delay);
    return () => clearTimeout(timer);
  }, [value, delay]);
  return debounced;
}

function delay(ms: number): Promise<void> {
  return new Promise((resolve) => setTimeout(resolve, ms));
}

const connectionKeys: Record<DeviceConnectionState, string> = {
  Connected: 'weighing.DeviceConnected',
  Connecting: 'weighing.DeviceConnecting',
  Disconnected: 'weighing.DeviceDisconnected',
  Error: 'devices.ScaleError',
};

const weightStateKeys: Record<LiveWeightState, string> = {
  Stable: 'weighing.StateStable',
  Motion: 'weighing.StateMotion',
  Overload: 'weighing.StateOverload',
  Underload: 'weighing.StateUnderload',
};

const zeroKeys: Record<ZeroResult, string> = {
  Done: 'weighing.ZeroDone',
  NotSupported: 'weighing.ZeroNotSupported',
  Rejected: 'weighing.ZeroRejected',
  Unavailable: 'weighing.ZeroUnavailable',
};

type Tone = 'info' | 'positive' | 'warning';

/** A message under the buttons. The key is translated when rendered, so a language switch updates it. */
interface Notice {
  tone: Tone;
  key: string;
  /** Text in front of the translated key, for example the record number. */
  prefix?: string;
}

/** Tare taken with "Take tare": the gross at that moment, in the scale's unit. */
interface StationTare {
  value: string;
  unit: string | null;
}

/** What the screen shows for one reading. Every weight has the same number of decimals. */
interface Preview {
  gross?: Decimal;
  tare?: Decimal;
  net?: Decimal;
  /** True when the scale itself reports the tare or a net weight; the software tare is then not used. */
  deviceTare: boolean;
}

/**
 * Gross, tare and net for display only (decision V-29); the server computes them again on save.
 * A tare or net reported by the scale wins, then the station tare, then the product's package tare (kg).
 */
function preview(weight: LiveWeight | null, product: WeighingProduct | null, stationTare: StationTare | null): Preview {
  const reading = parseDecimal(weight?.value);
  if (!weight || !reading) return { deviceTare: false };

  const reportedTare = parseDecimal(weight.tare);
  let gross: Decimal;
  let tare: Decimal | undefined;
  let net: Decimal | undefined;
  let deviceTare = false;

  if (weight.isNet === true || (reportedTare !== undefined && !isZero(reportedTare))) {
    deviceTare = true;
    tare = reportedTare ?? { units: 0n, scale: reading.scale };
    if (weight.isNet === false) {
      gross = reading;
      net = subtract(gross, tare);
    } else {
      net = reading;
      gross = add(net, tare);
    }
  } else {
    gross = reading;
    const station = stationTare && stationTare.unit === weight.unit ? parseDecimal(stationTare.value) : undefined;
    const packageTare = parseDecimal(product?.packageTare);
    if (station) {
      tare = station;
    } else if (packageTare && !isZero(packageTare)) {
      tare = weight.unit ? tareFromKilograms(packageTare, weight.unit) : undefined;
    } else {
      tare = { units: 0n, scale: reading.scale };
    }
    net = tare ? subtract(gross, tare) : undefined;
  }

  const scale = Math.max(gross.scale, tare?.scale ?? 0);
  return {
    gross: withScale(gross, scale),
    tare: tare ? withScale(tare, scale) : undefined,
    net: net ? withScale(net, scale) : undefined,
    deviceTare,
  };
}

function isRetryable(error: unknown): boolean {
  return error instanceof ApiError && (error.status === 0 || error.status >= 500);
}

/** Resource key for a failed save that is not retried. */
function saveErrorKey(error: unknown): string {
  if (error instanceof RuleError) return ruleErrorKey(error);
  if (error instanceof ValidationError) {
    const first = Object.values(error.errors).flat()[0];
    if (first) return first;
  }
  return 'weighing.SaveFailed';
}

type LoadStatus = 'loading' | 'ready' | 'error';

/**
 * Operator screen (design source: BTartim): live weight, the product's target bar, tare, zero, save,
 * product choice and recent weighings.
 */
export function WeighingPage() {
  const t = useT();
  const culture = useCulture();
  const mounted = useRef(true);
  useEffect(() => {
    mounted.current = true;
    return () => {
      mounted.current = false;
    };
  }, []);

  // Settings
  const [settings, setSettings] = useState<WeighingSettings | null>(null);
  const [settingsStatus, setSettingsStatus] = useState<LoadStatus>('loading');
  const [settingsTick, setSettingsTick] = useState(0);
  useEffect(() => {
    const controller = new AbortController();
    setSettingsStatus('loading');
    getWeighingSettings({ signal: controller.signal })
      .then((result) => {
        if (controller.signal.aborted) return;
        setSettings(result);
        setSettingsStatus('ready');
      })
      .catch((error: unknown) => {
        if (controller.signal.aborted) return;
        console.error('Loading the weighing settings failed.', error);
        setSettingsStatus('error');
      });
    return () => controller.abort();
  }, [settingsTick]);

  // Devices
  const [devices, setDevices] = useState<LiveDevice[] | null>(null);
  const [devicesStatus, setDevicesStatus] = useState<LoadStatus>('loading');
  const [devicesTick, setDevicesTick] = useState(0);
  const [chosenDeviceId, setChosenDeviceId] = useState<string | null>(() => readStored(deviceStorageKey));
  useEffect(() => {
    const controller = new AbortController();
    getDevices({ signal: controller.signal })
      .then((list) => {
        if (controller.signal.aborted) return;
        setDevices(list);
        setDevicesStatus('ready');
      })
      .catch((error: unknown) => {
        if (controller.signal.aborted) return;
        console.error('Loading the devices failed.', error);
        setDevicesStatus('error');
      });
    return () => controller.abort();
  }, [devicesTick]);

  // Until a scale appears, ask again now and then (the agent may start after the screen).
  const noDevice = devicesStatus === 'ready' && devices !== null && devices.length === 0;
  // Late-bound so the save above can tell the guide without the hook having to come first.
  const guideCompletedRef = useRef<() => Promise<void>>(async () => undefined);
  const guideCompleted = () => guideCompletedRef.current();
  useEffect(() => {
    if (!noDevice) return;
    const timer = setInterval(() => setDevicesTick((tick) => tick + 1), devicePollMs);
    return () => clearInterval(timer);
  }, [noDevice]);

  const deviceId = useMemo(() => {
    if (!devices || devices.length === 0) return null;
    if (chosenDeviceId && devices.some((d) => d.deviceId === chosenDeviceId)) return chosenDeviceId;
    return devices[0]?.deviceId ?? null;
  }, [devices, chosenDeviceId]);

  const chooseDevice = (id: string) => {
    setChosenDeviceId(id);
    writeStored(deviceStorageKey, id);
  };

  // Live stream of the selected device
  const [live, setLive] = useState<LiveDevice | null>(null);
  const [streamLost, setStreamLost] = useState(false);
  const [streamTick, setStreamTick] = useState(0);

  useEffect(() => {
    if (!deviceId || typeof EventSource === 'undefined') return;
    const source = new EventSource(liveDevicePath(deviceId));
    let retry: ReturnType<typeof setTimeout> | undefined;
    source.onopen = () => setStreamLost(false);
    source.onmessage = (event: MessageEvent<string>) => {
      try {
        setLive(normalizeDevice(parseLiveJson<LiveDevice>(event.data)));
        setStreamLost(false);
      } catch (error) {
        console.error('A live device event could not be read.', error);
      }
    };
    source.onerror = () => {
      setStreamLost(true);
      // EventSource reconnects by itself, except after an HTTP error; then open a new one later.
      if (source.readyState === EventSource.CLOSED) {
        retry = setTimeout(() => setStreamTick((tick) => tick + 1), streamRetryMs);
      }
    };
    return () => {
      if (retry !== undefined) clearTimeout(retry);
      source.close();
      setStreamLost(false);
    };
  }, [deviceId, streamTick]);

  // Products
  const productsAvailable = settings?.productsAvailable === true;
  const [search, setSearch] = useState('');
  const query = useDebounced(search, searchDelayMs);
  const [products, setProducts] = useState<WeighingProduct[] | null>(null);
  const [productsStatus, setProductsStatus] = useState<LoadStatus>('loading');
  const [productsTick, setProductsTick] = useState(0);
  const [product, setProduct] = useState<WeighingProduct | null>(null);
  // The operator answered the product question, also with "no product"; the guide then moves on.
  const [productAnswered, setProductAnswered] = useState(false);
  const chooseProduct = (next: WeighingProduct | null) => {
    setProduct(next);
    setProductAnswered(true);
  };
  useEffect(() => {
    if (!productsAvailable) return;
    const controller = new AbortController();
    setProductsStatus('loading');
    listWeighingProducts(query, { signal: controller.signal })
      .then((list) => {
        if (controller.signal.aborted) return;
        setProducts(list);
        setProductsStatus('ready');
      })
      .catch((error: unknown) => {
        if (controller.signal.aborted) return;
        console.error('Loading the products failed.', error);
        setProductsStatus('error');
      });
    return () => controller.abort();
  }, [productsAvailable, query, productsTick]);

  // Lot
  const [lot, setLot] = useState(() => readStored(lotStorageKey) ?? '');
  // The server refused the save because a lot-tracked product has no lot: its message, shown by the field.
  const [lotError, setLotError] = useState<string | null>(null);
  const changeLot = (value: string) => {
    setLotError(null);
    setLot(value);
    writeStored(lotStorageKey, value);
  };

  // Recent weighings of the selected device
  const [recent, setRecent] = useState<WeighingRecord[] | null>(null);
  useEffect(() => {
    if (!deviceId) {
      setRecent(null);
      return;
    }
    const controller = new AbortController();
    listRecentRecords(deviceId, recentTake, { signal: controller.signal })
      .then((list) => {
        if (!controller.signal.aborted) setRecent(list);
      })
      .catch((error: unknown) => {
        if (controller.signal.aborted) return;
        console.error('Loading the recent weighings failed.', error);
        setRecent([]);
      });
    return () => controller.abort();
  }, [deviceId]);

  // Practice: everything happens in the browser. The simulated weight replaces the live one when the practice scale
  // is on, and nothing below calls a write API while it is on.
  const [practiceOn, setPracticeOn] = useState(false);
  const [practiceScaleOn, setPracticeScaleOn] = useState(false);
  const [practiceWeight, setPracticeWeight] = useState<Decimal | null>(null);

  // Tare, messages, save and zero
  const [stationTare, setStationTare] = useState<StationTare | null>(null);
  const [notice, setNotice] = useState<Notice | null>(null);
  const [saving, setSaving] = useState(false);
  const [zeroing, setZeroing] = useState(false);
  // The last record saved on this screen, for the modules' weighing panel.
  const [lastSaved, setLastSaved] = useState<WeighingPanelProps['lastRecord']>(null);
  // After a real save with a printed label: the product of that job, until the next weighing starts (guide step 4).
  const [stickFor, setStickFor] = useState<{ productId: string | null } | null>(null);
  const savingRef = useRef(false);
  const noticeTimer = useRef<ReturnType<typeof setTimeout> | undefined>(undefined);

  const showNotice = useCallback((next: Notice | null, clearAfterMs?: number) => {
    if (noticeTimer.current !== undefined) clearTimeout(noticeTimer.current);
    noticeTimer.current = undefined;
    setNotice(next);
    // The retry notice repeats on every attempt; only the final outcome has a tone.
    if (next?.key !== 'weighing.Retrying') {
      if (next?.tone === 'positive') playTone('ok');
      else if (next?.tone === 'warning') playTone('stop');
    }
    if (next && clearAfterMs !== undefined) {
      noticeTimer.current = setTimeout(() => {
        if (mounted.current) setNotice(null);
      }, clearAfterMs);
    }
  }, []);
  useEffect(() => () => clearTimeout(noticeTimer.current), []);

  useStationSound(deviceId);

  // A station tare belongs to one scale.
  useEffect(() => setStationTare(null), [deviceId]);

  // The stream's latest snapshot of the selected device, or the one from the device list until it arrives.
  const current = live && live.deviceId === deviceId ? live : (devices?.find((d) => d.deviceId === deviceId) ?? null);
  const practiceUnit = current?.lastWeight?.unit ?? current?.unit ?? 'g';
  const weight: LiveWeight | null =
    practiceOn && practiceScaleOn
      ? {
          deviceId: deviceId ?? '',
          value: decimalToString(practiceWeight ?? practiceEmpty(practiceUnit)),
          unit: practiceUnit,
          state: 'Stable',
          tare: null,
          isNet: null,
          timestamp: '',
          receivedAt: '',
        }
      : (current?.lastWeight ?? null);
  const lotNeeded = product?.lotTracking === true && lot.trim() === '';
  const shown = preview(weight, product, stationTare);
  const connected = (current?.state === 'Connected' && !streamLost) || (practiceOn && practiceScaleOn);
  const stable = weight?.state === 'Stable' && weight.value !== null;
  const zeroSupported = current?.supportedCommands === undefined || current.supportedCommands.includes('Zero');

  const endPractice = () => {
    setPracticeOn(false);
    setPracticeScaleOn(false);
    setPracticeWeight(null);
    setStationTare(null);
    showNotice(null);
  };

  const takeTare = () => {
    if (!weight || !stable || !shown.gross) return;
    setStationTare({ value: decimalToString(shown.gross), unit: weight.unit });
  };

  const save = async (printLabel = false) => {
    if (practiceOn) {
      // Practice: the normal "saved" feedback, but no request is sent, nothing is printed and nothing is counted.
      setStationTare(null);
      if (practiceScaleOn) setPracticeWeight(null);
      showNotice({ tone: 'positive', key: 'guide.PracticeSaved' }, savedNoticeMs);
      return;
    }
    if (savingRef.current || !deviceId) return;
    savingRef.current = true;
    setSaving(true);
    const input: CreateRecordInput = {
      requestId: newRequestId(),
      deviceId,
      productId: product?.id ?? null,
      lot: lot.trim() === '' ? null : lot.trim(),
      tare: stationTare && stationTare.unit === weight?.unit ? stationTare.value : null,
      reading: weight && weight.value !== null ? { value: weight.value, unit: weight.unit, receivedAt: weight.receivedAt } : null,
      ...(printLabel ? { printLabel: true } : {}),
    };
    setLotError(null);
    showNotice({ tone: 'info', key: 'weighing.Saving' });

    // Retried with the same request id, so a lost answer never saves twice.
    for (let attempt = 0; mounted.current; attempt++) {
      try {
        const record = await createRecord(input);
        if (!mounted.current) break;
        setRecent((list) => [record, ...(list ?? []).filter((r) => r.id !== record.id)].slice(0, recentTake));
        setStationTare(null);
        setLastSaved({ id: record.id, number: record.number, deviceId: record.deviceId, productId: record.productId, printLabel });
        showNotice({ tone: 'positive', key: 'weighing.Saved', prefix: record.number }, savedNoticeMs);
        void guideCompleted();
        if (printLabel) setStickFor({ productId: record.productId ?? null });
        break;
      } catch (error) {
        if (!mounted.current) break;
        if (isRetryable(error)) {
          const wait = saveRetryDelaysMs[attempt];
          if (wait === undefined) {
            console.error('Saving the weighing failed; giving up after retries.', error);
            showNotice({ tone: 'warning', key: 'weighing.SaveNotConfirmed' });
            break;
          }
          showNotice({ tone: 'warning', key: 'weighing.Retrying' });
          await delay(wait);
          continue;
        }
        console.error('Saving the weighing failed.', error);
        const lotRefusal = error instanceof ValidationError ? error.forField('lot')[0] : undefined;
        if (lotRefusal) {
          setLotError(lotRefusal);
          showNotice(null);
          break;
        }
        showNotice({ tone: 'warning', key: saveErrorKey(error) });
        break;
      }
    }

    savingRef.current = false;
    if (mounted.current) setSaving(false);
  };

  const zero = async () => {
    if (practiceOn) {
      // Never send a command to the real scale while practicing.
      setPracticeWeight(null);
      showNotice({ tone: 'positive', key: 'weighing.ZeroDone' }, savedNoticeMs);
      return;
    }
    if (!deviceId || zeroing) return;
    setZeroing(true);
    try {
      const response = await zeroDevice(deviceId);
      if (!mounted.current) return;
      const key = zeroKeys[response.result] ?? 'weighing.ZeroUnavailable';
      showNotice({ tone: response.result === 'Done' ? 'positive' : 'warning', key }, savedNoticeMs);
    } catch (error) {
      if (!mounted.current) return;
      console.error('Zeroing the scale failed.', error);
      showNotice({ tone: 'warning', key: 'weighing.ZeroUnavailable' });
    } finally {
      if (mounted.current) setZeroing(false);
    }
  };

  // Text helpers
  const unit = weight?.unit ?? null;
  const dash = '–';
  const withUnit = (value: Decimal | undefined): string =>
    value === undefined
      ? dash
      : unit
        ? `${formatWeight(decimalToString(value), culture)} ${unit}`
        : formatWeight(decimalToString(value), culture);

  // Package tare in kg, shown as it is when the scale's unit is unknown and it cannot be converted.
  const packageTareKg = product?.packageTare ? `${formatDecimal(product.packageTare, culture)} kg` : null;
  const price = parseDecimal(product?.unitPrice);
  const target = targetView(product, shown.net, unit);
  const amount =
    settings && price && shown.net && unit && isKnownUnit(unit) ? amountOf(shown.net, unit, price, settings.amountDecimals) : undefined;

  // Guide step: 1 choose the product, 2 put it on the scale (until it is stable, above zero and, with a target, green),
  // 3 save. Nothing to guide when there is no scale to read (and no practice scale).
  // The practice scale needs no product, so practice with it starts at the scale.
  const productChoiceOpen =
    productsAvailable && (products?.length ?? 0) > 0 && product === null && !productAnswered && !(practiceOn && practiceScaleOn);
  const readyToSave = stable && shown.net !== undefined && isPositive(shown.net) && (target === undefined || target.status === 'within');
  const printOn = settings?.canPrintLabel === true && !practiceOn;
  const weightOn = shown.net !== undefined && isPositive(shown.net);
  // Step 4 (labels on): stick the label, until the weight goes back to zero or the product changes.
  const stickActive = printOn && stickFor !== null && stickFor.productId === (product?.id ?? null) && weightOn;
  useEffect(() => {
    if (stickFor !== null && (practiceOn || !weightOn || stickFor.productId !== (product?.id ?? null))) setStickFor(null);
  }, [stickFor, practiceOn, weightOn, product?.id]);
  let guideStep: number | null = null;
  if (deviceId !== null) guideStep = stickActive ? 4 : productChoiceOpen ? 1 : readyToSave ? 3 : 2;
  const guideSteps = printOn ? 4 : 3;
  const guide = useGuide({ flow: weighingFlow, station: deviceId, step: guideStep, practice: practiceOn, waiting: stickActive });
  guideCompletedRef.current = guide.completed;
  const practiceAvailable = guide.progress?.practiceEnabled === true;
  const startPractice = () => {
    setPracticeScaleOn(guide.progress?.practiceScaleEnabled === true);
    setPracticeWeight(null);
    setPracticeOn(true);
  };
  // Deep link from the "How to use" page: `?guide=show` or `?guide=practice`, read once and then removed.
  const [searchParams, setSearchParams] = useSearchParams();
  const guideRequest = useRef(searchParams.get('guide'));
  useEffect(() => {
    const request = guideRequest.current;
    if (request === null || !guide.progress) return;
    if (request === 'show') {
      if (guideStep === null) return;
      guide.show();
    } else if (request === 'practice' && practiceAvailable) {
      startPractice();
    }
    guideRequest.current = null;
    setSearchParams(
      (current) => {
        const next = new URLSearchParams(current);
        next.delete('guide');
        return next;
      },
      { replace: true },
    );
    // startPractice only sets state; it is read when the request is handled.
  }, [guide.progress, guideStep, practiceAvailable]);
  const showPracticeScale = practiceOn && practiceScaleOn;
  const guideTexts: Record<number, { title: string; hint?: string }> = {
    1: { title: t('guide.StepProduct') },
    2: showPracticeScale
      ? { title: t('guide.StepPracticeScale'), hint: t('guide.StepPracticeScaleHint') }
      : { title: t('guide.StepPlace'), hint: t('guide.StepPlaceHint') },
    3: { title: printOn ? t('guide.StepSavePrint') : t('guide.StepSave') },
    4: { title: t('guide.StepStick'), hint: t('guide.StepStickHint') },
  };
  const target2OnScale = showPracticeScale && guideStep === 2 && !readyToSave;
  // Where each step points: step 2 at the live weight (or the practice scale), step 3 at the Save button (the print
  // button when labels are on), step 4 at the notice area.
  const targetPlace = (step: number): string =>
    step === 2 ? (target2OnScale ? 'scale' : 'main') : step === 3 ? (printOn ? 'print' : 'save') : 'main';
  const guideFor = (step: number, place = 'main') => ({
    mode: guide.mode,
    current: guideStep === step && targetPlace(step) === place,
    step,
    steps: guideSteps,
    title: guideTexts[step]?.title ?? '',
    ...(guideTexts[step]?.hint ? { hint: guideTexts[step]?.hint } : {}),
  });

  const eyebrowParts = [t('weighing.Title')];
  if (product) eyebrowParts.push(product.code);
  else if (productsAvailable) eyebrowParts.push(t('weighing.NoProduct'));
  if (lot.trim() !== '') eyebrowParts.push(lot.trim());

  if (settingsStatus !== 'ready' || !settings) {
    return (
      <div className="page weighing">
        <PageHeader title={t('weighing.Title')} />
        {settingsStatus === 'error' ? (
          <div className="status" role="alert">
            <p className="status__text">{t('shell.Error')}</p>
            <button type="button" className="button button--primary" onClick={() => setSettingsTick((tick) => tick + 1)}>
              {t('shell.Retry')}
            </button>
          </div>
        ) : (
          <p className="status__text" role="status">
            {t('shell.Loading')}
          </p>
        )}
      </div>
    );
  }

  let deviceLine: ReactNode = null;
  if (noDevice) {
    deviceLine = <span className="weighing__device state--warning">{t('shell.NoDevice')}</span>;
  } else if (current && deviceId) {
    const state: DeviceConnectionState = streamLost ? 'Disconnected' : current.state;
    deviceLine = (
      <span className={`weighing__device ${state === 'Connected' ? 'state--positive' : 'state--warning'}`} role="status">
        {`${t(connectionKeys[state])}, ${deviceId}`}
        {state === 'Error' && current.lastError ? ` (${current.lastError})` : null}
      </span>
    );
  }

  const guideButtons =
    guide.progress && !practiceOn ? (
      <GuideButton
        guide={guide}
        {...(practiceAvailable
          ? {
              onPractice: startPractice,
            }
          : {})}
      />
    ) : null;

  const actions = (
    <div className="weighing__header-side">
      {devices && devices.length > 1 ? (
        <label className="weighing__device-select">
          <span className="field__label">{t('weighing.SelectDevice')}</span>
          <select className="input input--mono" value={deviceId ?? ''} onChange={(event) => chooseDevice(event.target.value)}>
            {devices.map((d) => (
              <option key={d.deviceId} value={d.deviceId}>
                {d.agentName ? `${d.deviceId} / ${d.agentName}` : d.deviceId}
              </option>
            ))}
          </select>
        </label>
      ) : null}
      {deviceLine}
      {guideButtons}
    </div>
  );

  let liveBody: ReactNode;
  if (devicesStatus === 'error' && !devices) {
    liveBody = (
      <div className="status status--inline" role="alert">
        <p className="status__text">{t('shell.Error')}</p>
        <button type="button" className="button button--primary" onClick={() => setDevicesTick((tick) => tick + 1)}>
          {t('shell.Retry')}
        </button>
      </div>
    );
  } else if (devices === null) {
    liveBody = (
      <p className="status__text" role="status">
        {t('shell.Loading')}
      </p>
    );
  } else if (noDevice) {
    liveBody = (
      <p className="weighing__empty" role="status">
        {t('shell.NoDevice')}
      </p>
    );
  } else {
    const stateWord = weight ? (
      <span className={`weighing__state ${weight.state === 'Stable' ? 'state--positive' : 'state--warning'}`}>
        {t(weightStateKeys[weight.state])}
      </span>
    ) : (
      <span className="weighing__state state--warning">{t('weighing.NoReading')}</span>
    );
    liveBody = (
      <>
        <GuideTarget {...guideFor(2)} placement="bottom">
          <div className="weighing__net-head">
            <span className="weighing__net-label">{t('weighing.Net')}</span>
            {stateWord}
          </div>
          <div className={`weighing__weight${connected ? '' : ' is-stale'}`} aria-live="off">
            <output className="weighing__value" data-testid="live-net">
              {shown.net ? formatWeight(decimalToString(shown.net), culture) : dash}
            </output>
            {unit ? <span className="weighing__unit">{unit}</span> : null}
          </div>
        </GuideTarget>
        {target && unit ? <TargetGauge view={target} unit={unit} net={shown.net} stale={!connected} /> : null}
        <div className="weighing__figures">
          <div className="weighing__figure">
            <span>{t('weighing.Tare')}</span>
            <span className="weighing__figure-value" data-testid="tare">
              {shown.tare === undefined && packageTareKg ? packageTareKg : withUnit(shown.tare)}
            </span>
          </div>
          <div className="weighing__figure">
            <span>{t('weighing.Gross')}</span>
            <span className="weighing__figure-value" data-testid="gross">
              {withUnit(shown.gross)}
            </span>
          </div>
          {product?.unitPrice ? (
            <div className="weighing__figure">
              <span>{`${t('weighing.Amount')}, ${t('weighing.PricePerKg').replace(
                '{0}',
                formatMoney(product.unitPrice, settings.currency, culture),
              )}`}</span>
              <span className="weighing__figure-value" data-testid="amount">
                {amount ? formatMoney(decimalToString(amount), settings.currency, culture, settings.amountDecimals) : dash}
              </span>
            </div>
          ) : null}
        </div>
      </>
    );
  }

  const hasDevice = deviceId !== null || practiceOn;
  const panelProps: WeighingPanelProps = {
    deviceId,
    productId: product?.id ?? null,
    lot: lot.trim() === '' ? null : lot.trim(),
    weight: weight ? { value: weight.value, unit: weight.unit, state: weight.state } : null,
    saving,
    lastRecord: lastSaved && lastSaved.deviceId === deviceId ? lastSaved : null,
  };
  return (
    <div className={`page weighing${practiceOn ? ' is-practice' : ''}`}>
      <PageHeader title={product?.name ?? t('weighing.Title')} eyebrow={eyebrowParts.join(' / ')} actions={actions} />
      {practiceOn ? <PracticeBanner onEnd={endPractice} /> : null}

      <div className="weighing__body">
        <section className="section weighing__live" aria-label={t('weighing.LiveWeight')}>
          {practiceOn ? null : <ModuleSlot<WeighingPanelProps> name="weighing.panel" className="weighing__slot" props={panelProps} />}
          {liveBody}

          <div className="weighing__buttons">
            <GuideTarget {...guideFor(3, 'save')} placement="bottom" className="weighing__save-wrap">
              <button
                type="button"
                className="button button--primary button--operator weighing__save"
                disabled={!hasDevice || saving}
                onClick={() => {
                  if (guideStep !== null && guideStep < 3) guide.pressClosed();
                  void save();
                }}
              >
                {t('weighing.SaveRecord')}
              </button>
            </GuideTarget>
            {printOn ? (
              <GuideTarget {...guideFor(3, 'print')} placement="bottom">
                <button
                  type="button"
                  className="button button--operator"
                  disabled={!hasDevice || saving}
                  onClick={() => {
                    if (guideStep !== null && guideStep < 3) guide.pressClosed();
                    void save(true);
                  }}
                >
                  {t('weighing.SaveAndPrint')}
                </button>
              </GuideTarget>
            ) : null}
            {stationTare ? (
              <button type="button" className="button button--quiet button--operator" onClick={() => setStationTare(null)}>
                {t('weighing.ClearTare')}
              </button>
            ) : (
              <button
                type="button"
                className="button button--quiet button--operator"
                disabled={!hasDevice || !stable || shown.deviceTare}
                onClick={takeTare}
              >
                {t('weighing.TakeTare')}
              </button>
            )}
            <button
              type="button"
              className="button button--quiet button--operator"
              disabled={!hasDevice || zeroing || !zeroSupported}
              onClick={() => void zero()}
            >
              {t('weighing.Zero')}
            </button>
          </div>

          <GuideTarget {...guideFor(4)} placement="top">
            <p className={`weighing__notice${notice ? ` weighing__notice--${notice.tone}` : ''}`} role="status" aria-live="polite">
              {notice ? (notice.prefix ? `${notice.prefix} ${t(notice.key)}` : t(notice.key)) : null}
            </p>
          </GuideTarget>
        </section>

        <aside className="weighing__side">
          <section className="section weighing__lot">
            <label className="field">
              <span className="field__label">{t('weighing.Lot')}</span>
              <input
                className="input input--mono weighing__input"
                type="text"
                value={lot}
                maxLength={64}
                onChange={(event) => changeLot(event.target.value)}
                {...(lotNeeded ? { required: true, 'aria-invalid': lotError !== null, 'aria-describedby': 'weighing-lot-hint' } : {})}
              />
            </label>
            {lotError ? (
              <p className="field__hint" id="weighing-lot-hint" role="alert">{t(lotError)}</p>
            ) : lotNeeded ? (
              <p className="field__hint" id="weighing-lot-hint">{t('weighing.LotRequiredHint')}</p>
            ) : null}
          </section>

          {productsAvailable ? (
            <section className="section weighing__products" aria-label={t('weighing.ProductSelection')}>
              <label className="field">
                <span className="field__label">{t('weighing.ProductSearch')}</span>
                <input
                  className="input input--mono weighing__input"
                  type="search"
                  value={search}
                  onChange={(event) => setSearch(event.target.value)}
                />
              </label>
              {productsStatus === 'error' ? (
                <div className="status status--inline" role="alert">
                  <p className="status__text">{t('shell.Error')}</p>
                  <button type="button" className="button" onClick={() => setProductsTick((tick) => tick + 1)}>
                    {t('shell.Retry')}
                  </button>
                </div>
              ) : (
                <GuideTarget {...guideFor(1)} placement="top">
                  <div className="weighing__product-list" aria-busy={productsStatus === 'loading'}>
                    <button
                      type="button"
                      className={`weighing__product${product === null ? ' is-selected' : ''}`}
                      aria-pressed={product === null}
                      onClick={() => chooseProduct(null)}
                    >
                      <span className="weighing__product-code">{dash}</span>
                      <span>{t('weighing.NoProduct')}</span>
                      <span />
                    </button>
                    {(products ?? []).map((p) => {
                      const selected = product?.id === p.id;
                      return (
                        <button
                          key={p.id}
                          type="button"
                          className={`weighing__product${selected ? ' is-selected' : ''}`}
                          aria-pressed={selected}
                          onClick={() => chooseProduct(p)}
                        >
                          <span className="weighing__product-code">{p.code}</span>
                          <span className="weighing__product-name">{p.name}</span>
                          <span className="weighing__product-price">{p.unitPrice ? formatDecimal(p.unitPrice, culture) : ''}</span>
                        </button>
                      );
                    })}
                  </div>
                </GuideTarget>
              )}
            </section>
          ) : null}

          {showPracticeScale ? (
            <GuideTarget {...guideFor(2, 'scale')} placement="top">
              <PracticeScale value={practiceWeight ?? practiceEmpty(practiceUnit)} unit={practiceUnit} onChange={setPracticeWeight} />
            </GuideTarget>
          ) : null}

          <section className="section weighing__recent" aria-label={t('weighing.RecentRecords')}>
            <div className="weighing__recent-head">
              <span className="section__label">{t('weighing.RecentRecords')}</span>
              <Link to={routes.records} className="weighing__all">
                {t('weighing.AllRecords')}
              </Link>
            </div>
            {recent === null ? null : recent.length === 0 ? (
              <p className="status__text weighing__recent-empty">{t('weighing.NoRecent')}</p>
            ) : (
              <ul className="weighing__recent-list">
                {recent.map((r) => (
                  <li key={r.id} className={`weighing__recent-row${r.status === 'Cancelled' ? ' is-cancelled' : ''}`}>
                    <span className="weighing__recent-time">{formatTime(r.createdAt, culture)}</span>
                    <span className="weighing__recent-name">
                      {r.productName ?? t('weighing.NoProduct')}
                      {r.status === 'Cancelled' ? (
                        <span className="state--warning weighing__recent-flag">{t('weighing.Cancelled')}</span>
                      ) : null}
                    </span>
                    <span className="weighing__recent-net">
                      {r.unit ? `${formatWeight(r.net, culture)} ${r.unit}` : formatWeight(r.net, culture)}
                    </span>
                  </li>
                ))}
              </ul>
            )}
          </section>
        </aside>
      </div>
    </div>
  );
}
