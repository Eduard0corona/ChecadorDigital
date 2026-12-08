import { cn } from '@jornada/ui-web';
import type { ReactNode } from 'react';
import { parseMarkdown, type Block, type Inline } from './markdown';

export interface MarkdownViewProps {
  markdown: string;
  /**
   * How many levels the headings of the document go down: the page has its `h1` and the section of the document its `h2`, so a document under an `h2`
   * starts at `h3` (09 §8: headings in order). Never below `h6`.
   */
  headingOffset: number;
  /** What a variable of the template shows (its value, or what it is); without it, the variable as it is written. */
  variable?: (name: string) => ReactNode;
  className?: string;
}

/**
 * A document as wide as a phone (UX-097: "vista previa en celular"): 360 px, the narrowest screen of 09 §1, with the frame of a device. It grows with
 * the document instead of scrolling inside, so nothing in it needs the keyboard to be reached.
 */
export function PhoneFrame({ label, children }: { label: string; children: ReactNode }) {
  return (
    <figure
      aria-label={label}
      className="mx-auto w-full max-w-[360px] rounded-[2rem] border-8 border-muted bg-background p-4 text-body shadow-sm"
    >
      {children}
    </figure>
  );
}

const HEADING_CLASSES: Record<number, string> = {
  1: 'text-title font-semibold',
  2: 'text-heading font-semibold',
};

/**
 * A document of Compliance as a person reads it (the previews of the agreement and of the privacy notice of UX-097, the data processing agreement): its
 * headings, paragraphs, lists and bold, from the Markdown with the parser of this folder, with no library and no HTML of the document (React escapes
 * every character).
 */
export function MarkdownView({ markdown, headingOffset, variable, className }: MarkdownViewProps) {
  const inline = (pieces: Inline[]): ReactNode[] =>
    pieces.map((piece, index) => {
      switch (piece.kind) {
        case 'text':
          return piece.text;
        case 'bold':
          return <strong key={index}>{inline(piece.children)}</strong>;
        case 'variable':
          return (
            <span className="contents" key={index}>
              {variable === undefined ? `{${piece.name}}` : variable(piece.name)}
            </span>
          );
      }
    });

  const block = (item: Block, index: number): ReactNode => {
    switch (item.kind) {
      case 'heading': {
        const level = Math.min(6, item.level + headingOffset);
        const Tag = `h${String(level)}` as 'h3';
        return (
          <Tag className={HEADING_CLASSES[item.level] ?? 'font-semibold'} key={index}>
            {inline(item.content)}
          </Tag>
        );
      }

      case 'paragraph':
        return <p key={index}>{inline(item.content)}</p>;
      case 'list': {
        const items = item.items.map((content, itemIndex) => (
          <li key={itemIndex}>{inline(content)}</li>
        ));
        return item.ordered ? (
          <ol className="flex list-decimal flex-col gap-1 pl-6" key={index} start={item.start}>
            {items}
          </ol>
        ) : (
          <ul className="flex list-disc flex-col gap-1 pl-6" key={index}>
            {items}
          </ul>
        );
      }

      case 'code':
        return (
          <pre className="overflow-x-auto rounded-field bg-muted p-3 text-note" key={index}>
            {item.text}
          </pre>
        );
    }
  };

  return (
    <div className={cn('flex flex-col gap-3 break-words', className)}>
      {parseMarkdown(markdown).map(block)}
    </div>
  );
}
