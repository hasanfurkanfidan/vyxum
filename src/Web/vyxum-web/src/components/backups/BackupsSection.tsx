import { useCallback, useEffect, useId, useRef, useState } from 'react';
import { fill } from '../devices/deviceText';
import { useCulture, useT } from '../../i18n/I18nProvider';
import { NetworkError, RuleError } from '../../lib/api';
import { createBackup, formatSize, getBackups, reasonKey, restoreBackup, type BackupItem, type BackupList } from '../../lib/backups';
import { formatDateTime } from '../../lib/format';
import '../../styles/backups.css';

/** How long the success message stays before the page reloads with the restored data. */
const reloadDelayMs = 1500;

/** Resource key to show for a failed backup or restore request. */
function failureKey(error: unknown, fallback: string): string {
  if (error instanceof RuleError && error.code.startsWith('backup.')) return error.code;
  if (!(error instanceof NetworkError)) console.error('A backup request failed.', error);
  return fallback;
}

/** Settings > About: the nightly backup, the list of backups, "Back up now" and "Restore" (with a confirmation). */
export function BackupsSection() {
  const t = useT();
  const culture = useCulture();
  const [data, setData] = useState<BackupList | null>(null);
  const [failed, setFailed] = useState(false);
  const [busy, setBusy] = useState(false);
  const [done, setDone] = useState(false);
  const [errorKey, setErrorKey] = useState<string | null>(null);
  const [restoring, setRestoring] = useState<BackupItem | null>(null);

  const load = useCallback((signal?: AbortSignal) => {
    getBackups(signal ? { signal } : undefined)
      .then((list) => {
        if (signal?.aborted) return;
        setData(list);
        setFailed(false);
      })
      .catch((error: unknown) => {
        if (signal?.aborted) return;
        if (!(error instanceof NetworkError)) console.error('Loading the backups failed.', error);
        setFailed(true);
      });
  }, []);

  useEffect(() => {
    const controller = new AbortController();
    load(controller.signal);
    return () => controller.abort();
  }, [load]);

  const backUpNow = async () => {
    setBusy(true);
    setDone(false);
    setErrorKey(null);
    try {
      await createBackup();
      setDone(true);
      load();
    } catch (error) {
      setErrorKey(failureKey(error, 'backup.Failed'));
    } finally {
      setBusy(false);
    }
  };

  if (failed && !data) {
    return (
      <section className="section backups" aria-label={t('backup.Title')}>
        <h2 className="devices__section-title">{t('backup.Title')}</h2>
        <p className="field__error" role="alert">
          {t('backup.LoadFailed')}
        </p>
      </section>
    );
  }

  if (!data) return null;

  const { nightly, lastNightly } = data;
  return (
    <section className="section backups" aria-label={t('backup.Title')}>
      <h2 className="devices__section-title">{t('backup.Title')}</h2>
      <p className="about__note">{t('backup.Lead')}</p>
      <p className="backups__line">{nightly.enabled ? fill(t('backup.NightlyOn'), nightly.time, nightly.keepCount) : t('backup.NightlyOff')}</p>
      {nightly.enabled ? (
        lastNightly ? (
          lastNightly.succeeded ? (
            <p className="backups__line">{fill(t('backup.LastNightlyOk'), formatDateTime(lastNightly.at, culture))}</p>
          ) : (
            <p className="backups__line backups__line--failed" role="alert">
              {fill(t('backup.LastNightlyFailed'), formatDateTime(lastNightly.at, culture), t(lastNightly.errorCode ?? 'backup.Failed'))}
            </p>
          )
        ) : (
          <p className="backups__line muted">{t('backup.NoNightlyYet')}</p>
        )
      ) : null}
      {data.directory ? <p className="backups__line mono about__path">{fill(t('backup.Folder'), data.directory)}</p> : null}
      {data.provider === 'SqlServer' && data.sqlServerDirectory ? (
        <p className="backups__line mono about__path">{fill(t('backup.SqlServerLocation'), data.sqlServerDirectory)}</p>
      ) : null}

      {data.canManage ? (
        <div className="backups__actions">
          <button type="button" className="button button--primary" onClick={() => void backUpNow()} disabled={busy}>
            {busy ? t('backup.BackingUp') : t('backup.BackUpNow')}
          </button>
          {done ? (
            <span className="backups__done" role="status">
              {t('backup.BackedUp')}
            </span>
          ) : null}
        </div>
      ) : (
        <p className="backups__line muted">{t('backup.RemoteNote')}</p>
      )}
      {errorKey ? (
        <p className="field__error" role="alert">
          {t(errorKey)}
        </p>
      ) : null}

      {data.backups.length === 0 ? (
        <p className="backups__line muted">{t('backup.NoBackups')}</p>
      ) : (
        <div className="backups__scroll">
          <table className="table backups__table">
            <thead>
              <tr>
                <th scope="col">{t('backup.ColumnTime')}</th>
                <th scope="col">{t('backup.ColumnReason')}</th>
                <th scope="col" className="numeric">
                  {t('backup.ColumnSize')}
                </th>
                {data.canManage ? (
                  <th scope="col">
                    <span className="visually-hidden">{t('backup.Restore')}</span>
                  </th>
                ) : null}
              </tr>
            </thead>
            <tbody>
              {data.backups.map((backup) => (
                <tr key={backup.id}>
                  <td className="mono">{formatDateTime(backup.createdAt, culture)}</td>
                  <td>{t(reasonKey(backup.reason))}</td>
                  <td className="numeric mono">{formatSize(backup.sizeBytes, culture)}</td>
                  {data.canManage ? (
                    <td className="backups__restore">
                      <button type="button" className="button button--warning backups__button" onClick={() => setRestoring(backup)}>
                        {t('backup.Restore')}
                      </button>
                    </td>
                  ) : null}
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      {restoring ? <RestoreDialog backup={restoring} onClose={() => setRestoring(null)} /> : null}
    </section>
  );
}

/** Confirmation before a restore: says what is lost, and that a backup of the current data comes first. */
function RestoreDialog({ backup, onClose }: { backup: BackupItem; onClose: () => void }) {
  const t = useT();
  const culture = useCulture();
  const [confirmed, setConfirmed] = useState(false);
  const [busy, setBusy] = useState(false);
  const [done, setDone] = useState(false);
  const [errorKey, setErrorKey] = useState<string | null>(null);
  const cancelRef = useRef<HTMLButtonElement>(null);
  const titleId = useId();
  const reloadTimer = useRef<ReturnType<typeof setTimeout> | undefined>(undefined);

  useEffect(() => {
    cancelRef.current?.focus();
    return () => clearTimeout(reloadTimer.current);
  }, []);

  const restore = async () => {
    setBusy(true);
    setErrorKey(null);
    try {
      await restoreBackup(backup.id);
      setDone(true);
      reloadTimer.current = setTimeout(() => window.location.reload(), reloadDelayMs);
    } catch (error) {
      setErrorKey(failureKey(error, 'backup.RestoreFailed'));
      setBusy(false);
    }
  };

  return (
    <div className="backups-dialog__backdrop" onKeyDown={(event) => event.key === 'Escape' && !busy && onClose()}>
      <div className="backups-dialog" role="dialog" aria-modal="true" aria-labelledby={titleId}>
        <h2 id={titleId} className="backups-dialog__title">
          {t('backup.RestoreTitle')}
        </h2>
        <p className="backups-dialog__backup mono">
          {formatDateTime(backup.createdAt, culture)} · {t(reasonKey(backup.reason))}
        </p>
        <p className="backups-dialog__warning">{fill(t('backup.RestoreWarning'), formatDateTime(backup.createdAt, culture))}</p>
        <p className="backups-dialog__text">{t('backup.RestoreSafety')}</p>
        <label className="stations__check">
          <input type="checkbox" checked={confirmed} disabled={busy || done} onChange={(event) => setConfirmed(event.target.checked)} />
          <span>{t('backup.RestoreConfirmLabel')}</span>
        </label>
        {errorKey ? (
          <p className="field__error" role="alert">
            {t(errorKey)}
          </p>
        ) : null}
        {done ? (
          <p className="backups__done" role="status">
            {t('backup.RestoreDone')}
          </p>
        ) : null}
        <div className="backups-dialog__actions">
          <button type="button" className="button button--warning" disabled={!confirmed || busy || done} onClick={() => void restore()}>
            {busy && !done ? t('backup.Restoring') : t('backup.RestoreAction')}
          </button>
          <button type="button" ref={cancelRef} className="button" disabled={busy && !errorKey} onClick={onClose}>
            {t('backup.Cancel')}
          </button>
        </div>
      </div>
    </div>
  );
}
