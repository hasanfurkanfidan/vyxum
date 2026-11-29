import { useCallback, useEffect, useId, useRef, useState } from 'react';
import { fill } from '../devices/deviceText';
import { useCulture, useT } from '../../i18n/I18nProvider';
import { NetworkError, RuleError } from '../../lib/api';
import { formatSize } from '../../lib/backups';
import { formatDateTime } from '../../lib/format';
import { discardUpdate, getUpdateStatus, installUpdate, uploadUpdate, type UpdateStatus } from '../../lib/update';
import '../../styles/update.css';

/** Resource key to show for a failed update request. */
function failureKey(error: unknown, fallback: string): string {
  if (error instanceof RuleError && error.code.startsWith('update.')) return error.code;
  if (!(error instanceof NetworkError)) console.error('An update request failed.', error);
  return fallback;
}

/** Settings > About: pick a signed update file, see what it is, and install it after a confirmation. */
export function UpdateSection() {
  const t = useT();
  const culture = useCulture();
  const [status, setStatus] = useState<UpdateStatus | null>(null);
  const [busy, setBusy] = useState(false);
  const [confirming, setConfirming] = useState(false);
  const [started, setStarted] = useState(false);
  const [errorKey, setErrorKey] = useState<string | null>(null);
  const input = useRef<HTMLInputElement>(null);

  const load = useCallback((signal?: AbortSignal) => {
    getUpdateStatus({ signal })
      .then((next) => {
        if (!signal?.aborted) setStatus(next);
      })
      .catch((error: unknown) => {
        if (signal?.aborted) return;
        if (!(error instanceof NetworkError)) console.error('Loading the update status failed.', error);
      });
  }, []);

  useEffect(() => {
    const controller = new AbortController();
    load(controller.signal);
    return () => controller.abort();
  }, [load]);

  if (!status) {
    return (
      <section className="section update" aria-label={t('update.Title')}>
        <h2 className="devices__section-title">{t('update.Title')}</h2>
        <p className="about__note muted">{t('setup.UpdateNote')}</p>
      </section>
    );
  }

  const choose = async (file: File | undefined) => {
    if (!file) return;
    setBusy(true);
    setErrorKey(null);
    try {
      await uploadUpdate(file);
      load();
    } catch (error) {
      setErrorKey(failureKey(error, 'update.UploadFailed'));
      load();
    } finally {
      setBusy(false);
      if (input.current) input.current.value = '';
    }
  };

  const discard = async () => {
    setErrorKey(null);
    await discardUpdate();
    load();
  };

  const install = async () => {
    setBusy(true);
    setErrorKey(null);
    try {
      await installUpdate();
      setStarted(true);
      setConfirming(false);
    } catch (error) {
      setErrorKey(failureKey(error, 'update.LaunchFailed'));
      setConfirming(false);
    } finally {
      setBusy(false);
    }
  };

  const staged = status.staged;
  const last = status.last;
  return (
    <section className="section update" aria-label={t('update.Title')}>
      <h2 className="devices__section-title">{t('update.Title')}</h2>
      <p className="about__note">{t('update.Lead')}</p>
      <p className="about__note">{fill(t('update.Current'), status.currentVersion)}</p>
      {last?.status === 'completed' ? (
        <p className="update__done" role="status">
          {fill(t('update.Done'), last.fromVersion, last.toVersion, formatDateTime(last.completedUtc ?? last.startedUtc, culture))}
        </p>
      ) : null}
      {last?.status === 'notfinished' ? <p className="field__error">{fill(t('update.NotFinished'), last.toVersion)}</p> : null}
      {last?.status === 'started' ? <p className="about__note">{fill(t('update.Pending'), last.toVersion, formatDateTime(last.startedUtc, culture))}</p> : null}
      {started ? (
        <p className="update__done" role="status">
          {t('update.Installing')}
        </p>
      ) : null}

      {staged ? (
        <div className="update__package">
          <p className="update__verified" role="status">
            {t('update.Verified')}
          </p>
          <ul className="update__facts">
            <li>{fill(t('update.VerifiedVersion'), staged.version)}</li>
            <li>{fill(t('update.VerifiedDate'), formatDateTime(staged.createdUtc, culture))}</li>
            <li>{fill(t('update.VerifiedSize'), formatSize(staged.sizeBytes, culture))}</li>
            {staged.minimumVersion ? <li>{fill(t('update.VerifiedMinimum'), staged.minimumVersion)}</li> : null}
          </ul>
          {status.canInstall ? (
            <div className="update__actions">
              <button type="button" className="button" disabled={busy || started} onClick={() => setConfirming(true)}>
                {t('update.Install')}
              </button>
              <button type="button" className="button" disabled={busy || started} onClick={() => void discard()}>
                {t('update.Discard')}
              </button>
            </div>
          ) : (
            <p className="about__note muted">{t('update.Unsupported')}</p>
          )}
        </div>
      ) : (
        <div className="update__actions">
          <input
            ref={input}
            type="file"
            accept=".vxupdate"
            className="update__file"
            aria-label={t('update.Choose')}
            disabled={busy}
            onChange={(event) => void choose(event.target.files?.[0])}
          />
          {busy ? <span className="muted">{t('update.Uploading')}</span> : null}
        </div>
      )}
      {errorKey ? (
        <p className="field__error" role="alert">
          {t(errorKey)}
        </p>
      ) : null}
      <p className="about__note muted">{t('setup.UpdateNote')}</p>
      {confirming && staged ? <ConfirmDialog version={staged.version} busy={busy} onConfirm={() => void install()} onClose={() => setConfirming(false)} /> : null}
    </section>
  );
}

/** Says what the install does before it starts: the program closes, a backup comes first, everyone is disconnected. */
function ConfirmDialog({ version, busy, onConfirm, onClose }: { version: string; busy: boolean; onConfirm: () => void; onClose: () => void }) {
  const t = useT();
  const cancelRef = useRef<HTMLButtonElement>(null);
  const titleId = useId();
  useEffect(() => cancelRef.current?.focus(), []);
  return (
    <div className="backups-dialog__backdrop" onKeyDown={(event) => event.key === 'Escape' && !busy && onClose()}>
      <div className="backups-dialog" role="dialog" aria-modal="true" aria-labelledby={titleId}>
        <h2 id={titleId} className="backups-dialog__title">
          {t('update.ConfirmTitle')}
        </h2>
        <p className="backups-dialog__warning">{fill(t('update.ConfirmBody'), version)}</p>
        <div className="backups-dialog__actions">
          <button type="button" className="button button--warning" disabled={busy} onClick={onConfirm}>
            {t('update.ConfirmYes')}
          </button>
          <button type="button" ref={cancelRef} className="button" disabled={busy} onClick={onClose}>
            {t('update.Cancel')}
          </button>
        </div>
      </div>
    </div>
  );
}
