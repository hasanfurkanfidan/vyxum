import { useEffect, useId, useState } from 'react';
import { useT } from '../i18n/I18nProvider';
import { RuleError, ruleErrorKey } from '../lib/api';
import {
  downloadImportTemplate,
  importColumnKey,
  importProducts,
  importTemplateFallbackName,
  previewImport,
  type ImportPreview,
  type ImportResult,
  type ImportRow,
} from '../lib/products';

export interface ProductImportProps {
  /** Called after an import saved products, so the list can refresh. */
  onImported: () => void;
  /** Called when the person closes the panel. */
  onClose: () => void;
}

type Phase = 'idle' | 'reading' | 'ready' | 'importing' | 'done';

function saveBlob(blob: Blob, fileName: string) {
  const url = URL.createObjectURL(blob);
  const link = document.createElement('a');
  link.href = url;
  link.download = fileName;
  document.body.appendChild(link);
  link.click();
  link.remove();
  URL.revokeObjectURL(url);
}

/** Replaces {0}, {1}, ... in a translated text. */
function fill(text: string, ...values: number[]): string {
  return values.reduce<string>((result, value, index) => result.replace(`{${index}}`, String(value)), text);
}

/** Import panel: choose an Excel file, see what would happen row by row, then import. Shown where the product card is. */
export function ProductImport({ onImported, onClose }: ProductImportProps) {
  const t = useT();
  const idPrefix = useId();
  const [file, setFile] = useState<File | null>(null);
  const [fileKey, setFileKey] = useState(0);
  const [updateExisting, setUpdateExisting] = useState(false);
  const [phase, setPhase] = useState<Phase>('idle');
  const [preview, setPreview] = useState<ImportPreview | null>(null);
  const [result, setResult] = useState<ImportResult | null>(null);
  const [errorKey, setErrorKey] = useState<string | null>(null);

  const fail = (error: unknown) => {
    if (error instanceof RuleError) {
      setErrorKey(ruleErrorKey(error));
    } else {
      console.error('Importing products failed.', error);
      setErrorKey('shell.Error');
    }
  };

  // Every change of the file or of the checkbox reads the file again.
  useEffect(() => {
    if (file === null) return;
    const controller = new AbortController();
    setPhase('reading');
    setErrorKey(null);
    previewImport(file, updateExisting, { signal: controller.signal })
      .then((next) => {
        if (controller.signal.aborted) return;
        setPreview(next);
        setPhase('ready');
      })
      .catch((error: unknown) => {
        if (controller.signal.aborted) return;
        setPreview(null);
        setPhase('idle');
        fail(error);
      });
    return () => controller.abort();
  }, [file, updateExisting]);

  const chooseFile = (chosen: File | null) => {
    setFile(chosen);
    if (chosen === null) {
      setPreview(null);
      setPhase('idle');
      setErrorKey(null);
    }
  };

  const downloadTemplate = async () => {
    setErrorKey(null);
    try {
      const downloaded = await downloadImportTemplate();
      saveBlob(downloaded.blob, downloaded.fileName ?? importTemplateFallbackName);
    } catch (error) {
      fail(error);
    }
  };

  const runImport = async () => {
    if (file === null || phase !== 'ready') return;
    setPhase('importing');
    setErrorKey(null);
    try {
      const done = await importProducts(file, updateExisting);
      setResult(done);
      setPhase('done');
      onImported();
    } catch (error) {
      setPhase('ready');
      fail(error);
    }
  };

  const importAnother = () => {
    setFile(null);
    setFileKey((key) => key + 1);
    setPreview(null);
    setResult(null);
    setErrorKey(null);
    setPhase('idle');
  };

  const headingId = `${idPrefix}-heading`;
  const fileId = `${idPrefix}-file`;
  const updateId = `${idPrefix}-update`;
  const hintId = `${idPrefix}-hint`;
  const nothingId = `${idPrefix}-nothing`;
  const importable = preview === null ? 0 : preview.new + preview.update;
  const busy = phase === 'reading' || phase === 'importing';

  return (
    <section className="section product-import" aria-labelledby={headingId}>
      <div className="product-import__head">
        <h2 className="product-import__title" id={headingId}>
          {t('products.ImportTitle')}
        </h2>
        <button type="button" className="button button--quiet" onClick={onClose}>
          {t('products.ImportClose')}
        </button>
      </div>

      {phase === 'done' && result ? (
        <div className="product-import__done">
          <p className="state--positive" role="status">
            <strong>{t('products.ImportDone')}</strong>
            {' '}
            {fill(t('products.ImportResult'), result.created, result.updated, result.unchanged, result.skipped, result.errors)}
          </p>
          {result.errorRows.length > 0 ? <RowsTable rows={result.errorRows} /> : null}
          <div className="product-import__actions">
            <button type="button" className="button button--primary" onClick={importAnother}>
              {t('products.ImportAnother')}
            </button>
          </div>
        </div>
      ) : (
        <>
          <p className="product-import__intro">{t('products.ImportIntro')}</p>
          <div>
            <button type="button" className="button button--quiet" onClick={() => void downloadTemplate()}>
              {t('products.ImportDownloadTemplate')}
            </button>
          </div>

          <div className="field">
            <span className="field__label">{t('products.ImportFile')}</span>
            <div className="product-import__picker">
              <label className="button product-import__choose" htmlFor={fileId}>
                {t('products.ImportChooseFile')}
              </label>
              <input
                key={fileKey}
                id={fileId}
                className="product-import__input"
                type="file"
                aria-label={t('products.ImportFile')}
                accept=".xlsx,application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"
                disabled={phase === 'importing'}
                onChange={(event) => chooseFile(event.target.files?.[0] ?? null)}
              />
              <span className="product-import__file-name" aria-live="polite">
                {file ? file.name : t('products.ImportNoFileChosen')}
              </span>
            </div>
          </div>

          <div className="product-import__update">
            <label className="products__toggle" htmlFor={updateId}>
              <input
                id={updateId}
                type="checkbox"
                checked={updateExisting}
                aria-describedby={hintId}
                disabled={phase === 'importing'}
                onChange={(event) => setUpdateExisting(event.target.checked)}
              />
              <span>{t('products.ImportUpdateExisting')}</span>
            </label>
            <p className="field__hint" id={hintId}>
              {t('products.ImportUpdateHint')}
            </p>
          </div>

          {errorKey ? (
            <p className="field__error" role="alert">
              {t(errorKey)}
            </p>
          ) : null}

          {phase === 'reading' || phase === 'importing' ? (
            <p className="status__text" role="status">
              {phase === 'reading' ? t('products.ImportReading') : t('products.ImportImporting')}
            </p>
          ) : null}

          {preview && (phase === 'ready' || phase === 'importing') ? (
            <>
              <dl className="product-import__counts" aria-busy={busy}>
                <Count label={t('products.ImportCountNew')} value={preview.new} />
                <Count label={t('products.ImportCountUpdate')} value={preview.update} />
                <Count label={t('products.ImportCountUnchanged')} value={preview.unchanged} />
                <Count label={t('products.ImportCountSkipped')} value={preview.skipped} />
                <Count label={t('products.ImportCountErrors')} value={preview.errors} warning={preview.errors > 0} />
              </dl>
              {preview.unknownColumns.length > 0 ? (
                <p className="field__hint">{t('products.ImportUnknownColumns').replace('{0}', preview.unknownColumns.join(', '))}</p>
              ) : null}
              {preview.errors > 0 ? <p className="field__hint">{t('products.ImportErrorsNote')}</p> : null}
              {preview.rows.length > 0 ? <RowsTable rows={preview.rows} /> : null}
              <div className="product-import__actions">
                <button
                  type="button"
                  className="button button--primary"
                  disabled={importable === 0 || busy}
                  aria-describedby={importable === 0 ? nothingId : undefined}
                  onClick={() => void runImport()}
                >
                  {fill(t('products.ImportAction'), importable)}
                </button>
                {importable === 0 ? (
                  <p className="field__hint" id={nothingId}>
                    {t('products.ImportNothing')}
                  </p>
                ) : null}
              </div>
            </>
          ) : null}
        </>
      )}
    </section>
  );
}

function Count({ label, value, warning = false }: { label: string; value: number; warning?: boolean }) {
  return (
    <div className="product-import__count">
      <dt>{label}</dt>
      <dd className={warning ? 'state--warning' : undefined}>{value}</dd>
    </div>
  );
}

const statusClass: Record<ImportRow['status'], string> = {
  New: 'state--positive',
  Update: 'state--positive',
  Unchanged: 'muted',
  Skip: 'muted',
  Error: 'state--warning',
};

/** One line per row: the row number, PLU, name, what happens, and for a row with errors, why. */
function RowsTable({ rows }: { rows: ImportRow[] }) {
  const t = useT();
  const tableLabel = t('products.ImportTitle');
  return (
    <div className="products__scroll product-import__rows">
      <table className="table" aria-label={tableLabel}>
        <thead>
          <tr>
            <th scope="col" className="numeric">
              {t('products.ImportColRow')}
            </th>
            <th scope="col">{t('products.Code')}</th>
            <th scope="col">{t('products.Product')}</th>
            <th scope="col">{t('products.ImportColStatus')}</th>
          </tr>
        </thead>
        <tbody>
          {rows.map((row) => (
            <tr key={row.row}>
              <td className="numeric">{row.row}</td>
              <td className="mono muted">{row.code ?? ''}</td>
              <td>{row.name ?? ''}</td>
              <td>
                <span className={statusClass[row.status]}>{t(`products.ImportStatus${row.status}`)}</span>
                {row.errors ? (
                  <ul className="product-import__errors">
                    {Object.entries(row.errors).flatMap(([field, keys]) =>
                      keys.map((key) => {
                        const column = importColumnKey(field);
                        return (
                          <li key={`${field}-${key}`}>
                            {column ? `${t(column)}: ` : ''}
                            {t(key)}
                          </li>
                        );
                      }),
                    )}
                  </ul>
                ) : null}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}
