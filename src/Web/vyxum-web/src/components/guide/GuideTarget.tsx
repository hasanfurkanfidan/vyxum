import type { ReactNode } from 'react';
import '../../styles/guide.css';
import type { GuideMode } from './useGuide';

export type GuidePlacement = 'top' | 'bottom' | 'left' | 'right';

/** Steps of a guide without labels; a screen with more steps passes `steps`. */
export const guideStepCount = 3;

export interface GuideTargetProps {
  /** How the guide draws now; null draws nothing and renders the children as they are. */
  mode: GuideMode | null;
  /** True when this target is the current step. */
  current: boolean;
  step: number;
  /** How many dots the bubble shows (default 3). */
  steps?: number;
  /** Translated, at most 4 words. */
  title: string;
  /** Translated small second line. */
  hint?: string;
  /** Side of the target the bubble and arrow sit on. Top and bottom push the content apart, so nothing is covered. */
  placement?: GuidePlacement;
  className?: string;
  children: ReactNode;
}

/** The arrow points at the target, so it points away from the side the bubble is on. */
const arrowDirection: Record<GuidePlacement, 'down' | 'up' | 'right' | 'left'> = {
  top: 'down',
  bottom: 'up',
  left: 'right',
  right: 'left',
};

/**
 * Wraps one place of a screen that a guide step points at. Full: a solid ring, a bubble with the step and a thick
 * arrow. Light: a dashed ring with the step number only. Anything else renders the children unchanged.
 */
export function GuideTarget({ mode, current, step, steps = guideStepCount, title, hint, placement = 'bottom', className, children }: GuideTargetProps) {
  if (mode === null || !current) return <div className={className}>{children}</div>;

  const light = mode === 'light';
  const bubble = light ? null : (
    <div className="guide-bubble" role="note" data-testid="guide-bubble">
      <div className="guide-bubble__dots" aria-hidden="true">
        {Array.from({ length: steps }, (_, index) => (
          <span key={index} className={`guide-bubble__dot${index < step ? ' is-done' : ''}`} />
        ))}
      </div>
      <div className="guide-bubble__row">
        <span className="guide-bubble__number" aria-hidden="true">
          {step}
        </span>
        <div className="guide-bubble__text">
          <span className="guide-bubble__title">{title}</span>
          {hint ? <span className="guide-bubble__hint">{hint}</span> : null}
        </div>
      </div>
    </div>
  );
  const arrow = light ? null : <span className={`guide-arrow guide-arrow--${arrowDirection[placement]}`} aria-hidden="true" />;
  const before = placement === 'top' || placement === 'left';

  return (
    <div
      className={`guide-target guide-target--${placement}${className ? ` ${className}` : ''}`}
      data-guide-step={step}
      data-guide-mode={mode}
    >
      {before ? bubble : null}
      {before ? arrow : null}
      <div className={`guide-ring guide-ring--${mode}`}>
        {children}
        {light ? (
          <span className="guide-ring__badge" aria-label={title} data-testid="guide-badge">
            {step}
          </span>
        ) : null}
      </div>
      {before ? null : arrow}
      {before ? null : bubble}
    </div>
  );
}
