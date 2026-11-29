import { useCulture, useT } from '../../i18n/I18nProvider';
import { formatWeight } from '../../lib/format';
import { convert, decimalToString, add, compare, trimScale, withScale, type Decimal } from '../../lib/weights';

/** The practice scale's keys, in grams; shown and applied in the scale's unit. */
const keys = [
  { id: 'plus-100', grams: 100 },
  { id: 'plus-10', grams: 10 },
  { id: 'minus-10', grams: -10 },
] as const;

const zero: Decimal = { units: 0n, scale: 0 };

/** Decimals a practice weight shows, so it reads like the real scale: whole grams, three decimals for the rest. */
function minScale(unit: string): number {
  const u = unit.trim().toLowerCase();
  return u === 'g' || u === 'mg' ? 0 : 3;
}

/** The step in the scale's unit; a unit that cannot be converted uses the number as it is. */
export function practiceDelta(grams: number, unit: string): Decimal {
  const converted = convert({ units: BigInt(Math.abs(grams)), scale: 0 }, 'g', unit, 6);
  const magnitude = converted ? trimScale(converted) : { units: BigInt(Math.abs(grams)), scale: 0 };
  return grams < 0 ? { units: -magnitude.units, scale: magnitude.scale } : magnitude;
}

/** The weight after a key: never below zero, shown with the scale's usual decimals. */
export function practiceAdd(value: Decimal, grams: number, unit: string): Decimal {
  const sum = add(value, practiceDelta(grams, unit));
  const next = compare(sum, zero) < 0 ? zero : sum;
  return withScale(trimScale(next), Math.max(minScale(unit), trimScale(next).scale));
}

export function practiceEmpty(unit: string): Decimal {
  return withScale(zero, minScale(unit));
}

export interface PracticeScaleProps {
  value: Decimal;
  unit: string;
  onChange: (next: Decimal) => void;
}

/** The practice scale: no product and no scale needed, the keys change the simulated weight. Writes nothing anywhere. */
export function PracticeScale({ value, unit, onChange }: PracticeScaleProps) {
  const t = useT();
  const culture = useCulture();
  return (
    <section className="guide-scale" aria-label={t('guide.PracticeScale')} data-testid="practice-scale">
      <h2 className="guide-scale__title">{t('guide.PracticeScale')}</h2>
      <p className="guide-scale__note">{t('guide.PracticeScaleNote')}</p>
      <div className="guide-scale__keys">
        {keys.map((key) => {
          const delta = practiceDelta(key.grams, unit);
          const magnitude = formatWeight(
            decimalToString({ units: delta.units < 0n ? -delta.units : delta.units, scale: delta.scale }),
            culture,
          );
          return (
            <button
              key={key.id}
              type="button"
              className="button button--operator guide-scale__key"
              data-testid={`practice-${key.id}`}
              onClick={() => onChange(practiceAdd(value, key.grams, unit))}
            >
              {delta.units < 0n ? '−' : '+'}
              {magnitude}
            </button>
          );
        })}
        <button
          type="button"
          className="button button--operator guide-scale__key"
          data-testid="practice-empty"
          onClick={() => onChange(practiceEmpty(unit))}
        >
          {t('guide.Empty')}
        </button>
      </div>
    </section>
  );
}
