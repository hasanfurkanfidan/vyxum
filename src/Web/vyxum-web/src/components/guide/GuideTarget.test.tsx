import { render, screen } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import { GuideTarget } from './GuideTarget';

const base = { step: 2, title: 'Put it', hint: 'Wait for green' };

describe('GuideTarget', () => {
  it('draws the ring, the numbered bubble and the arrow when full and current', () => {
    const { container } = render(
      <GuideTarget {...base} mode="full" current placement="bottom">
        <button type="button">child</button>
      </GuideTarget>,
    );
    const bubble = screen.getByTestId('guide-bubble');
    expect(bubble).toHaveTextContent('Put it');
    expect(bubble).toHaveTextContent('Wait for green');
    expect(bubble).toHaveTextContent('2');
    expect(container.querySelector('.guide-ring--full')).toContainElement(screen.getByRole('button', { name: 'child' }));
    expect(container.querySelector('.guide-arrow--up')).not.toBeNull();
  });

  it('draws a dashed ring with the step number and no bubble when light', () => {
    const { container } = render(
      <GuideTarget {...base} mode="light" current>
        <p>child</p>
      </GuideTarget>,
    );
    expect(container.querySelector('.guide-ring--light')).not.toBeNull();
    expect(screen.getByTestId('guide-badge')).toHaveTextContent('2');
    expect(screen.queryByTestId('guide-bubble')).not.toBeInTheDocument();
  });

  it.each([
    ['closed', null, true],
    ['not the current step', 'full' as const, false],
  ])('renders the children unchanged when %s', (_name, mode, current) => {
    const { container } = render(
      <GuideTarget {...base} mode={mode} current={current}>
        <p>child</p>
      </GuideTarget>,
    );
    expect(screen.getByText('child')).toBeInTheDocument();
    expect(container.querySelector('.guide-ring')).toBeNull();
    expect(screen.queryByTestId('guide-bubble')).not.toBeInTheDocument();
  });

  it('puts the bubble above the target and points the arrow down for the top placement', () => {
    const { container } = render(
      <GuideTarget {...base} mode="full" current placement="top">
        <p>child</p>
      </GuideTarget>,
    );
    const target = container.querySelector('.guide-target');
    expect(target?.firstElementChild).toBe(screen.getByTestId('guide-bubble'));
    expect(container.querySelector('.guide-arrow--down')).not.toBeNull();
  });
});
