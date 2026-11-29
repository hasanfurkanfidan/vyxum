import { useEffect, useMemo, useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { HowToPicture } from '../components/howto/HowToPicture';
import { useT } from '../i18n/I18nProvider';
import { getGuideSettings } from '../lib/guide';
import { selectGuide, visibleCoreGuides, type HowToGuide } from '../lib/howto';
import { useModules } from '../shell/ModulesProvider';
import { useModuleUi } from '../shell/ModuleUiProvider';
import { PageHeader } from '../shell/PageHeader';
import { routes } from '../shell/navigation';
import '../styles/howto.css';

/** Practice is offered only when the guide settings turn it on; any failure hides the button. */
function usePracticeAvailable(wanted: boolean): boolean {
  const [available, setAvailable] = useState(false);
  useEffect(() => {
    if (!wanted) return;
    const controller = new AbortController();
    getGuideSettings({ signal: controller.signal })
      .then((settings) => {
        if (!controller.signal.aborted) setAvailable(settings.practiceEnabled === true);
      })
      .catch(() => {
        if (!controller.signal.aborted) setAvailable(false);
      });
    return () => controller.abort();
  }, [wanted]);
  return available;
}

/** Help > How to use: a few big pictures per task, one short sentence per step. */
export function HowToPage() {
  const t = useT();
  const { hasModule, hasCapability } = useModules();
  const { helpItems } = useModuleUi();
  const [params, setParams] = useSearchParams();

  const guides = useMemo<HowToGuide[]>(() => {
    const own = helpItems
      .filter((item) => item.capability === undefined || hasCapability(item.capability))
      .map(
        (item): HowToGuide => ({
          id: item.id,
          titleKey: item.titleKey,
          picture: item.picture ?? item.steps[0]?.picture ?? 'touch',
          steps: item.steps.map((s) => ({ textKey: s.textKey, picture: s.picture ?? 'touch' })),
          ...(item.path === undefined ? {} : { path: item.path }),
        }),
      );
    return [...visibleCoreGuides(hasModule), ...own];
  }, [helpItems, hasModule, hasCapability]);

  const selected = selectGuide(guides, params.get('g'));
  const wantsPractice = selected?.actions?.includes('practice') === true;
  const practiceAvailable = usePracticeAvailable(wantsPractice);

  const choose = (id: string) => {
    const next = new URLSearchParams(params);
    next.set('g', id);
    setParams(next, { replace: true });
  };

  return (
    <div className="page howto">
      <PageHeader eyebrow={t('shell.Help')} title={t('shell.HowTo')} />
      <p className="howto__intro">{t('shell.HowToIntro')}</p>

      <nav className="howto__tiles" aria-label={t('shell.HowTo')}>
        {guides.map((guide) => (
          <button
            key={guide.id}
            type="button"
            className={guide.id === selected?.id ? 'howto__tile howto__tile--active' : 'howto__tile'}
            aria-pressed={guide.id === selected?.id}
            onClick={() => choose(guide.id)}
          >
            <HowToPicture name={guide.picture} size={40} />
            <span className="howto__tile-title">{t(guide.titleKey)}</span>
          </button>
        ))}
      </nav>

      {selected ? (
        <section className="howto__guide" aria-labelledby="howto-title">
          <h2 id="howto-title" className="howto__guide-title">
            {t(selected.titleKey)}
          </h2>
          <ol className="howto__steps" aria-labelledby="howto-title">
            {selected.steps.map((item, index) => (
              <li key={item.textKey} className={item.fixKey ? 'howto__step howto__step--problem' : 'howto__step'}>
                <span className="howto__number" aria-hidden="true">
                  {index + 1}
                </span>
                <HowToPicture name={item.picture} />
                <div className="howto__words">
                  <p className="howto__text">{t(item.textKey)}</p>
                  {item.fixKey ? <p className="howto__fix">{t(item.fixKey)}</p> : null}
                </div>
              </li>
            ))}
          </ol>
          <div className="howto__actions">
            {selected.path ? (
              <Link className="button button--primary button--operator" to={selected.path}>
                {t('shell.HowToOpen')}
              </Link>
            ) : null}
            {selected.actions?.includes('show') ? (
              <Link className="button button--operator" to={`${routes.weighing}?guide=show`}>
                {t('shell.HowToShow')}
              </Link>
            ) : null}
            {wantsPractice && practiceAvailable ? (
              <Link className="button button--operator" to={`${routes.weighing}?guide=practice`}>
                {t('shell.HowToPractice')}
              </Link>
            ) : null}
          </div>
        </section>
      ) : null}
    </div>
  );
}
