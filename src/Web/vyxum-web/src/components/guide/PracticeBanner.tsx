import { useT } from '../../i18n/I18nProvider';
import '../../styles/guide.css';

/** Violet banner and striped frame while practicing: nothing is recorded, no label is printed. */
export function PracticeBanner({ onEnd }: { onEnd: () => void }) {
  const t = useT();
  return (
    <>
      <div className="guide-frame" aria-hidden="true" data-testid="practice-frame" />
      <div className="guide-banner" role="status" data-testid="practice-banner">
        <span className="guide-banner__tag">{t('guide.PracticeTitle')}</span>
        <span className="guide-banner__note">{t('guide.PracticeNote')}</span>
        <button type="button" className="button button--operator guide-banner__end" onClick={onEnd}>
          {t('guide.EndPractice')}
        </button>
      </div>
    </>
  );
}
