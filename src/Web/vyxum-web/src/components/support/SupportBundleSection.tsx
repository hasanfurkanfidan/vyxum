import { useEffect, useState } from 'react';
import { useT } from '../../i18n/I18nProvider';
import { NetworkError, RuleError } from '../../lib/api';
import { downloadSupportBundle, getSupportStatus } from '../../lib/support';
import { fill } from '../devices/deviceText';
import '../../styles/support.css';

/** Settings > About: one button that downloads a zip with version, settings (secrets removed), status and recent warnings. */
export function SupportBundleSection() {
  const t = useT();
  const [canCreate, setCanCreate] = useState<boolean | null>(null);
  const [busy, setBusy] = useState(false);
  const [saved, setSaved] = useState<string | null>(null);
  const [errorKey, setErrorKey] = useState<string | null>(null);

  useEffect(() => {
    const controller = new AbortController();
    getSupportStatus({ signal: controller.signal })
      .then((status) => {
        if (!controller.signal.aborted) setCanCreate(status.canCreate);
      })
      .catch((error: unknown) => {
        if (controller.signal.aborted) return;
        if (!(error instanceof NetworkError)) console.error('Loading the support status failed.', error);
        setCanCreate(false);
      });
    return () => controller.abort();
  }, []);

  if (canCreate === null) return null;

  const create = async () => {
    setBusy(true);
    setSaved(null);
    setErrorKey(null);
    try {
      setSaved(await downloadSupportBundle());
    } catch (error) {
      if (error instanceof RuleError && error.code.startsWith('support.')) setErrorKey(error.code);
      else {
        if (!(error instanceof NetworkError)) console.error('Creating the support bundle failed.', error);
        setErrorKey('support.Failed');
      }
    } finally {
      setBusy(false);
    }
  };

  return (
    <section className="section support" aria-label={t('support.Title')}>
      <h2 className="devices__section-title">{t('support.Title')}</h2>
      <p className="about__note">{t('support.Lead')}</p>
      <p className="about__note muted">{t('support.Contents')}</p>
      {canCreate ? (
        <div className="support__actions">
          <button type="button" className="button" onClick={() => void create()} disabled={busy}>
            {busy ? t('support.Creating') : t('support.Create')}
          </button>
          {saved ? (
            <span className="support__done" role="status">
              {fill(t('support.Created'), saved)}
            </span>
          ) : null}
        </div>
      ) : (
        <p className="about__note muted">{t('support.RemoteNote')}</p>
      )}
      {errorKey ? (
        <p className="field__error" role="alert">
          {t(errorKey)}
        </p>
      ) : null}
    </section>
  );
}
