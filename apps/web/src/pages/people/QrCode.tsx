import qrcode from 'qrcode-generator';
import { useMemo } from 'react';

/** The modules of a quiet zone around the symbol (ISO/IEC 18004: four). */
const QUIET_ZONE = 4;

/**
 * The dark modules of the QR of a text as one SVG path, a square of 1 by 1 per module, inside a quiet zone of four: the symbol and its side in
 * modules. Error correction M (15 %): a sheet that is folded or a little dirty still reads.
 */
export function qrPath(value: string): { path: string; size: number } {
  const code = qrcode(0, 'M');
  code.addData(value, 'Byte');
  code.make();
  const count = code.getModuleCount();
  const parts: string[] = [];
  for (let row = 0; row < count; row++) {
    for (let column = 0; column < count; column++) {
      if (code.isDark(row, column)) {
        parts.push(`M${String(column + QUIET_ZONE)} ${String(row + QUIET_ZONE)}h1v1h-1z`);
      }
    }
  }

  return { path: parts.join(''), size: count + 2 * QUIET_ZONE };
}

export interface QrCodeProps {
  /** The text the QR carries. */
  value: string;
  /** What a screen reader says of the image. */
  label: string;
  className?: string;
}

/**
 * A QR drawn in the page as an SVG (BLK-F1-009 part 9c): black on white whatever the theme, with crisp edges at any size, and without a request,
 * an image or a file that would keep the text somewhere else. No inline style: the CSP of the host forbids it (SEC-044).
 */
export function QrCode({ value, label, className }: QrCodeProps) {
  const { path, size } = useMemo(() => qrPath(value), [value]);
  return (
    <svg
      aria-label={label}
      className={className}
      role="img"
      shapeRendering="crispEdges"
      viewBox={`0 0 ${String(size)} ${String(size)}`}
      xmlns="http://www.w3.org/2000/svg"
    >
      <rect className="fill-white" height={size} width={size} />
      <path className="fill-black" d={path} />
    </svg>
  );
}
