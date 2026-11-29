import type { ReactNode } from 'react';
import { HELP_PICTURES, type HelpPicture } from '../../sdk/contract';

/** Line pictograms on a 64 x 64 grid; they carry no words and take the text color. */
const drawings: Record<HelpPicture, ReactNode> = {
  // A platform scale with a display.
  scale: (
    <>
      <rect x="8" y="10" width="48" height="14" rx="3" />
      <path d="M16 17h14" />
      <path d="M12 34h40l5 18H7z" />
      <path d="M22 34v-6M42 34v-6" />
    </>
  ),
  // A product box.
  box: (
    <>
      <path d="M32 8 8 20v24l24 12 24-12V20z" />
      <path d="M8 20l24 12 24-12M32 32v24" />
    </>
  ),
  // A tray with a down arrow: store.
  save: (
    <>
      <path d="M32 8v28M20 26l12 12 12-12" />
      <path d="M10 40v12h44V40" />
    </>
  ),
  list: (
    <>
      <rect x="10" y="8" width="44" height="48" rx="3" />
      <path d="M18 20h4M28 20h18M18 32h4M28 32h18M18 44h4M28 44h18" />
    </>
  ),
  calendar: (
    <>
      <rect x="8" y="14" width="48" height="42" rx="3" />
      <path d="M8 26h48M20 8v10M44 8v10" />
      <path d="M18 36h4M30 36h4M42 36h4M18 46h4M30 46h4" />
    </>
  ),
  // A sheet with a cross, as in a spreadsheet.
  excel: (
    <>
      <rect x="8" y="8" width="48" height="48" rx="3" />
      <path d="M8 24h48M8 40h48M28 8v48" />
      <path d="M33 29l8 6M41 29l-8 6" />
    </>
  ),
  cancel: (
    <>
      <circle cx="32" cy="32" r="22" />
      <path d="M22 22l20 20M42 22 22 42" />
    </>
  ),
  plus: (
    <>
      <circle cx="32" cy="32" r="22" />
      <path d="M32 20v24M20 32h24" />
    </>
  ),
  keyboard: (
    <>
      <rect x="4" y="16" width="56" height="32" rx="3" />
      <path d="M12 26h4M22 26h4M32 26h4M42 26h4M52 26h0M12 34h4M22 34h4M32 34h4M42 34h4M52 34h0M20 42h24" />
    </>
  ),
  settings: (
    <>
      <path d="M10 18h44M10 32h44M10 46h44" />
      <circle cx="22" cy="18" r="5" />
      <circle cx="42" cy="32" r="5" />
      <circle cx="26" cy="46" r="5" />
    </>
  ),
  // A plug and a cable.
  cable: (
    <>
      <path d="M22 8v12M42 8v12" />
      <path d="M14 20h36v10a18 18 0 0 1-36 0z" />
      <path d="M32 48v10" />
    </>
  ),
  warning: (
    <>
      <path d="M32 8 58 54H6z" />
      <path d="M32 24v14" />
      <path d="M32 45v1" />
    </>
  ),
  file: (
    <>
      <path d="M14 6h25l11 11v41H14z" />
      <path d="M39 6v11h11" />
      <path d="M32 30v16M24 38l8-8 8 8" />
    </>
  ),
  check: (
    <>
      <circle cx="32" cy="32" r="22" />
      <path d="M21 33l8 8 15-17" />
    </>
  ),
  // A hand touching.
  touch: (
    <>
      <path d="M26 30V14a4 4 0 0 1 8 0v16" />
      <path d="M34 28v-3a4 4 0 0 1 8 0v8a4 4 0 0 1 8 0v8c0 10-6 16-16 16h-4c-6 0-9-3-12-8L12 38a4 4 0 0 1 7-4l7 8" />
    </>
  ),
  search: (
    <>
      <circle cx="28" cy="28" r="16" />
      <path d="M40 40l16 16" />
    </>
  ),
  // An hourglass.
  wait: (
    <>
      <path d="M16 8h32M16 56h32" />
      <path d="M18 8c0 14 14 14 14 24S18 42 18 56M46 8c0 14-14 14-14 24s14 10 14 24" />
    </>
  ),
};

const builtIn: ReadonlySet<string> = new Set(HELP_PICTURES);

export function isBuiltInPicture(name: string): name is HelpPicture {
  return builtIn.has(name);
}

/**
 * A picture of a guide or a step: a built-in pictogram by name, or (a module's own) an image by URL. The picture only
 * decorates; the sentence next to it says everything.
 */
export function HowToPicture({ name, size = 96 }: { name: string; size?: number }) {
  if (!isBuiltInPicture(name)) {
    return <img className="howto-picture howto-picture--image" src={name} alt="" width={size} height={size} />;
  }
  return (
    <svg
      className="howto-picture"
      viewBox="0 0 64 64"
      width={size}
      height={size}
      fill="none"
      stroke="currentColor"
      strokeWidth="3"
      strokeLinecap="round"
      strokeLinejoin="round"
      aria-hidden="true"
      focusable="false"
      data-picture={name}
    >
      {drawings[name]}
    </svg>
  );
}
