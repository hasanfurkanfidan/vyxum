import { useT } from '../../i18n/I18nProvider';
import '../../styles/guide.css';
import type { GuideState } from './useGuide';

export interface GuideButtonProps {
  guide: GuideState;
  /** Practice is offered (server setting on). */
  onPractice?: () => void;
}

function HandIcon() {
  return (
    <svg className="guide-button__icon" viewBox="0 0 20 20" width="18" height="18" aria-hidden="true" focusable="false">
      <path
        d="M8 3.5a1.3 1.3 0 0 1 2.6 0V9h.4V7.6a1.2 1.2 0 0 1 2.4 0V9h.3V8.4a1.2 1.2 0 0 1 2.4 0V12c0 3-2 5-5 5h-.6c-1.6 0-2.7-.7-3.6-1.9L4.3 12a1.2 1.2 0 0 1 1.9-1.4L8 12.5z"
        fill="none"
        stroke="currentColor"
        strokeWidth="1.4"
        strokeLinejoin="round"
      />
    </svg>
  );
}

/**
 * "Show me" / "Hide" and "Practice" for the page header. Show is always open to everybody. It pulses with a
 * "Stuck?" bubble when the operator seems stuck, and carries the "You are ready" bubble once after the guide turned off.
 */
export function GuideButton({ guide, onPractice }: GuideButtonProps) {
  const t = useT();
  const open = guide.mode !== null;
  const bubble = guide.ready
    ? { title: t('guide.Ready'), hint: t('guide.ReadyHint'), kind: 'ready' }
    : guide.stuck && !open
      ? { title: t('guide.Stuck'), hint: t('guide.StuckHint'), kind: 'stuck' }
      : null;

  return (
    <div className="guide-buttons">
      <div className="guide-buttons__show">
        <button
          type="button"
          className={`button button--operator guide-button${open ? ' is-open' : ''}${guide.stuck && !open ? ' is-stuck' : ''}`}
          aria-pressed={open}
          onClick={open ? guide.hide : guide.show}
        >
          <HandIcon />
          {open ? t('guide.Hide') : t('guide.ShowMe')}
        </button>
        {bubble ? (
          <div className={`guide-callout guide-callout--${bubble.kind}`} role="status" data-testid={`guide-${bubble.kind}`}>
            <span className="guide-callout__title">{bubble.title}</span>
            <span className="guide-callout__hint">{bubble.hint}</span>
          </div>
        ) : null}
      </div>
      {onPractice ? (
        <button type="button" className="button button--operator guide-practice-button" onClick={onPractice}>
          {t('guide.Practice')}
        </button>
      ) : null}
    </div>
  );
}
