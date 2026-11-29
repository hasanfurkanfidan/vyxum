import { useEffect, useState } from 'react';
import { useT } from '../../i18n/I18nProvider';
import { NetworkError, ValidationError } from '../../lib/api';
import { listDeviceConfigs, type DeviceConfig } from '../../lib/devices';
import {
  defaultSoundSettings,
  getSoundSettings,
  previewTone,
  saveSoundSettings,
  soundLevels,
  type SoundLevel,
  type SoundSettings,
} from '../../lib/sound';
import '../../styles/sound.css';

const levelKey: Record<SoundLevel, string> = { low: 'sound.LevelLow', medium: 'sound.LevelMedium', high: 'sound.LevelHigh' };

function failureKey(error: unknown, fallback: string): string {
  if (error instanceof ValidationError) {
    const first = Object.values(error.errors).flat()[0];
    if (first) return first;
  }
  if (!(error instanceof NetworkError)) console.error('A sound setting request failed.', error);
  return fallback;
}

/** Settings > Devices: the operator sound of every device (a station): on or off, and the level. */
export function SoundSection() {
  const t = useT();
  const [devices, setDevices] = useState<DeviceConfig[] | null>(null);
  const [failed, setFailed] = useState(false);

  useEffect(() => {
    const controller = new AbortController();
    listDeviceConfigs({ signal: controller.signal })
      .then((list) => {
        if (!controller.signal.aborted) setDevices(list);
      })
      .catch((error: unknown) => {
        if (controller.signal.aborted) return;
        if (!(error instanceof NetworkError)) console.error('Loading the devices failed.', error);
        setFailed(true);
      });
    return () => controller.abort();
  }, []);

  return (
    <section className="section sound" aria-label={t('sound.Title')}>
      <h2 className="license-block__title">{t('sound.Title')}</h2>
      <p className="license-block__text">{t('sound.Lead')}</p>
      {failed ? (
        <p className="field__error" role="alert">
          {t('sound.LoadFailed')}
        </p>
      ) : devices === null ? null : devices.length === 0 ? (
        <p className="license-block__text">{t('sound.NoDevices')}</p>
      ) : (
        <ul className="stations__list">
          {devices.map((device) => (
            <li key={device.id} className="stations__item">
              <SoundRow device={device} />
            </li>
          ))}
        </ul>
      )}
    </section>
  );
}

function SoundRow({ device }: { device: DeviceConfig }) {
  const t = useT();
  const [value, setValue] = useState<SoundSettings>(defaultSoundSettings);
  const [busy, setBusy] = useState(false);
  const [errorKey, setErrorKey] = useState<string | null>(null);
  const [saved, setSaved] = useState(false);
  const levelId = `sound-level-${device.id}`;

  useEffect(() => {
    const controller = new AbortController();
    getSoundSettings(device.id, { signal: controller.signal })
      .then((loaded) => {
        if (!controller.signal.aborted) setValue({ enabled: loaded.enabled, level: loaded.level });
      })
      .catch((error: unknown) => {
        if (controller.signal.aborted) return;
        if (!(error instanceof NetworkError)) console.error('Loading the sound setting failed.', error);
        setErrorKey('sound.LoadFailed');
      });
    return () => controller.abort();
  }, [device.id]);

  const change = (next: Partial<SoundSettings>) => {
    setValue((current) => ({ ...current, ...next }));
    setSaved(false);
    setErrorKey(null);
  };

  const save = async () => {
    setBusy(true);
    setErrorKey(null);
    setSaved(false);
    try {
      await saveSoundSettings({ station: device.id, ...value });
      setSaved(true);
    } catch (error) {
      setErrorKey(failureKey(error, 'sound.SaveFailed'));
    }
    setBusy(false);
  };

  return (
    <div className="sound__row">
      <label className="stations__check">
        <input type="checkbox" checked={value.enabled} onChange={(event) => change({ enabled: event.target.checked })} />
        <span>
          {device.name} <span className="muted">{t('sound.Enabled')}</span>
        </span>
      </label>
      <label className="visually-hidden" htmlFor={levelId}>
        {t('sound.Level')}: {device.name}
      </label>
      <select
        id={levelId}
        className="input"
        value={value.level}
        disabled={!value.enabled}
        onChange={(event) => change({ level: event.target.value as SoundLevel })}
      >
        {soundLevels.map((level) => (
          <option key={level} value={level}>
            {t(levelKey[level])}
          </option>
        ))}
      </select>
      <button type="button" className="button button--quiet" onClick={() => previewTone('ok', value.level)}>
        {t('sound.Test')}
      </button>
      <button type="button" className="button button--primary" disabled={busy} onClick={() => void save()}>
        {t('sound.Save')}
      </button>
      {errorKey ? (
        <p className="field__error" role="alert">
          {t(errorKey)}
        </p>
      ) : null}
      {saved ? (
        <p className="license-block__ok" role="status">
          {t('sound.Saved')}
        </p>
      ) : null}
    </div>
  );
}
