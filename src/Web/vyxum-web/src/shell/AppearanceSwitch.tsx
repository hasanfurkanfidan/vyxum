import { useState } from 'react';
import { useT } from '../i18n/I18nProvider';
import { appearances, currentAppearance, setAppearance, type Appearance } from '../lib/appearance';

const labelKeys: Record<Appearance, string> = {
  light: 'shell.Light',
  dark: 'shell.Dark',
  large: 'shell.LargeTouch',
};

export function AppearanceSwitch() {
  const t = useT();
  const [current, setCurrent] = useState<Appearance>(() => currentAppearance());

  return (
    <div className="language appearance" role="group" aria-labelledby="appearance-heading">
      <span id="appearance-heading" className="sidebar__heading">
        {t('shell.Appearance')}
      </span>
      <div className="language__options language__options--stacked">
        {appearances.map((option) => {
          const active = option === current;
          return (
            <button
              key={option}
              type="button"
              className={active ? 'language__option language__option--active' : 'language__option'}
              aria-pressed={active}
              onClick={() => {
                setAppearance(option);
                setCurrent(option);
              }}
            >
              {t(labelKeys[option])}
            </button>
          );
        })}
      </div>
    </div>
  );
}
