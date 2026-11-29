import { useEffect, useState } from 'react';
import { useT } from '../../i18n/I18nProvider';
import { listDeviceConfigs, type DeviceConfig } from '../../lib/devices';
import {
  fadeAfterChoices,
  getGuideSettings,
  resetGuide,
  saveGuideSettings,
  stuckSecondsChoices,
  type GuideSettings,
} from '../../lib/guide';
import { PageHeader } from '../../shell/PageHeader';
import '../../styles/devices.css';
import '../../styles/guide.css';

type Status = 'loading' | 'ready' | 'error';

/** Settings > Guide and practice: the guide's fading and reminders, practice, and "turn the guide back on" per station. */
export function GuidePage() {
  const t = useT();
  const [settings, setSettings] = useState<GuideSettings | null>(null);
  const [status, setStatus] = useState<Status>('loading');
  const [tick, setTick] = useState(0);
  const [devices, setDevices] = useState<DeviceConfig[]>([]);
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<{ key: string; error: boolean } | null>(null);
  const [resetStation, setResetStation] = useState<string | null>(null);

  useEffect(() => {
    const controller = new AbortController();
    setStatus('loading');
    getGuideSettings({ signal: controller.signal })
      .then((result) => {
        if (controller.signal.aborted) return;
        setSettings(result);
        setStatus('ready');
      })
      .catch((error: unknown) => {
        if (controller.signal.aborted) return;
        console.error('Loading the guide settings failed.', error);
        setStatus('error');
      });
    listDeviceConfigs({ signal: controller.signal })
      .then((list) => {
        if (!controller.signal.aborted) setDevices(list);
      })
      .catch((error: unknown) => {
        if (!controller.signal.aborted) console.error('Loading the devices failed.', error);
      });
    return () => controller.abort();
  }, [tick]);

  const header = <PageHeader eyebrow={t('setup.Settings')} title={t('guide.SettingsTitle')} />;

  if (status !== 'ready' || !settings) {
    return (
      <div className="page guide-settings">
        {header}
        {status === 'error' ? (
          <div className="status" role="alert">
            <p className="status__text">{t('shell.Error')}</p>
            <button type="button" className="button" onClick={() => setTick((value) => value + 1)}>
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

  const change = (patch: Partial<GuideSettings>) => {
    setMessage(null);
    setSettings({ ...settings, ...patch });
  };

  const save = async () => {
    setBusy(true);
    setMessage(null);
    try {
      setSettings(await saveGuideSettings(settings));
      setMessage({ key: 'guide.Saved', error: false });
    } catch (error) {
      console.error('Saving the guide settings failed.', error);
      setMessage({ key: 'shell.Error', error: true });
    } finally {
      setBusy(false);
    }
  };

  const reset = async (station: string) => {
    setResetStation(station);
    setMessage(null);
    try {
      await resetGuide(station);
      setMessage({ key: 'guide.ResetDone', error: false });
    } catch (error) {
      console.error('Turning the guide back on failed.', error);
      setMessage({ key: 'shell.Error', error: true });
    } finally {
      setResetStation(null);
    }
  };

  const toggle = (id: string, label: string, hint: string, value: boolean, key: 'enabled' | 'practiceEnabled' | 'practiceScaleEnabled') => (
    <div className="guide-settings__row">
      <label className="guide-settings__text" htmlFor={id}>
        <span>{label}</span>
        <span className="guide-settings__hint">{hint}</span>
      </label>
      <input id={id} type="checkbox" role="switch" checked={value} onChange={(event) => change({ [key]: event.target.checked })} />
    </div>
  );

  return (
    <div className="page guide-settings">
      {header}
      <p className="guide-settings__lead">{t('guide.SettingsLead')}</p>

      <section className="section" aria-label={t('guide.SectionGuide')}>
        <span className="section__label">{t('guide.SectionGuide')}</span>
        {toggle('guide-enabled', t('guide.Enabled'), t('guide.EnabledHint'), settings.enabled, 'enabled')}
        <div className="guide-settings__row">
          <label className="guide-settings__text" htmlFor="guide-fade">
            <span>{t('guide.FadeAfter')}</span>
            <span className="guide-settings__hint">{t('guide.FadeAfterHint')}</span>
          </label>
          <select
            id="guide-fade"
            className="input"
            value={settings.fadeAfter}
            onChange={(event) => change({ fadeAfter: Number(event.target.value) })}
          >
            {fadeAfterChoices.map((n) => (
              <option key={n} value={n}>
                {t('guide.FadeAfterValue').replace('{0}', String(n))}
              </option>
            ))}
          </select>
        </div>
        <div className="guide-settings__row">
          <label className="guide-settings__text" htmlFor="guide-stuck">
            <span>{t('guide.StuckSeconds')}</span>
            <span className="guide-settings__hint">{t('guide.StuckSecondsHint')}</span>
          </label>
          <select
            id="guide-stuck"
            className="input"
            value={settings.stuckSeconds}
            onChange={(event) => change({ stuckSeconds: Number(event.target.value) })}
          >
            {stuckSecondsChoices.map((n) => (
              <option key={n} value={n}>
                {n === 0 ? t('guide.StuckSecondsOff') : t('guide.StuckSecondsValue').replace('{0}', String(n))}
              </option>
            ))}
          </select>
        </div>
      </section>

      <section className="section" aria-label={t('guide.SectionPractice')}>
        <span className="section__label">{t('guide.SectionPractice')}</span>
        {toggle('guide-practice', t('guide.PracticeEnabled'), t('guide.PracticeEnabledHint'), settings.practiceEnabled, 'practiceEnabled')}
        {toggle(
          'guide-practice-scale',
          t('guide.PracticeScaleEnabled'),
          t('guide.PracticeScaleEnabledHint'),
          settings.practiceScaleEnabled,
          'practiceScaleEnabled',
        )}
      </section>

      <div className="guide-settings__actions">
        <button type="button" className="button button--primary button--operator" disabled={busy} onClick={() => void save()}>
          {t('guide.Save')}
        </button>
        {message ? (
          <span role={message.error ? 'alert' : 'status'} className={message.error ? 'state--warning' : 'state--positive'}>
            {t(message.key)}
          </span>
        ) : null}
      </div>

      <section className="section" aria-label={t('guide.Stations')}>
        <span className="section__label">{t('guide.Stations')}</span>
        {devices.map((device) => (
          <div key={device.id} className="guide-settings__row">
            <span className="guide-settings__text">
              <span>{device.name || device.id}</span>
              <span className="guide-settings__hint">{device.id}</span>
            </span>
            <button
              type="button"
              className="button"
              aria-label={`${t('guide.ResetStation')}, ${device.name || device.id}`}
              disabled={resetStation === device.id}
              onClick={() => void reset(device.id)}
            >
              {t('guide.ResetStation')}
            </button>
          </div>
        ))}
      </section>
    </div>
  );
}
