/**
 * The Markdown of the documents of Compliance (the agreement, the privacy notice, the data processing agreement), read for a preview: headings,
 * paragraphs, lists, bold and the variables of the templates (UX-097: "formato limitado (títulos, listas, negritas) y variables insertables"). The web
 * has no Markdown library and none is added for this: anything else (links, images, HTML, tables) is shown as the text it is, so nothing in a document
 * can run or load anything, and React escapes every character. The text with its hash, which is the evidence, is the Markdown itself; this is only how
 * it looks.
 */

/** A piece of a line. */
export type Inline =
  | { kind: 'text'; text: string }
  | { kind: 'bold'; children: Inline[] }
  | { kind: 'variable'; name: string };

/** A block of a document. */
export type Block =
  | { kind: 'heading'; level: number; content: Inline[] }
  | { kind: 'paragraph'; content: Inline[] }
  | { kind: 'list'; ordered: false; items: Inline[][] }
  /** A numbered list keeps the number of its first item: clauses are cited by their number, so "5." after a paragraph still reads 5. */
  | { kind: 'list'; ordered: true; start: number; items: Inline[][] }
  | { kind: 'code'; text: string };

/** The fence of a block of code (`DocumentSections.Fence`), inside which nothing is formatted. */
const FENCE = /^ {0,3}(?:`{3,}|~{3,})/;

/** An ATX heading: one to six `#`, then its text (a heading may be empty) without the closing `#`. */
const HEADING = /^ {0,3}(#{1,6})(?:[ \t]+(.*?))?(?:[ \t]+#+)?[ \t]*$/;

/** The anchor of a mandatory section at the end of its heading (`{#medio-electronico}`): the API reads it; the reader does not see it. */
const ANCHOR = /[ \t]*\{#[a-z0-9]+(?:-[a-z0-9]+)*\}[ \t]*$/;

const BULLET = /^ {0,3}[-*+][ \t]+(.*)$/;
const NUMBERED = /^ {0,3}(\d{1,9})[.)][ \t]+(.*)$/;

/** Bold (`**text**`) or a variable (`{razon_social}`, `DocumentTemplate.Variable`). */
const INLINE = /\*\*(?=\S)([\s\S]*?\S)\*\*|\{([a-z][a-z0-9]*(?:_[a-z0-9]+)*)\}/g;

/** The pieces of a line: its text, its bold parts and its variables. */
export function parseInline(text: string): Inline[] {
  const pieces: Inline[] = [];
  let last = 0;
  for (const match of text.matchAll(INLINE)) {
    const start = match.index;
    if (start > last) {
      pieces.push({ kind: 'text', text: text.slice(last, start) });
    }

    const [whole, bold, variable] = match;
    pieces.push(
      bold !== undefined
        ? { kind: 'bold', children: parseInline(bold) }
        : { kind: 'variable', name: variable ?? '' },
    );
    last = start + whole.length;
  }

  if (last < text.length) {
    pieces.push({ kind: 'text', text: text.slice(last) });
  }

  return pieces;
}

/** The blocks of a document, in order. */
export function parseMarkdown(markdown: string): Block[] {
  const blocks: Block[] = [];
  let paragraph: string[] = [];
  // Typed through `as`: the closures below reassign it, which control flow analysis does not follow.
  let list = null as { ordered: boolean; start: number; items: string[] } | null;
  let code: string[] | null = null;

  const closeParagraph = () => {
    if (paragraph.length > 0) {
      blocks.push({ kind: 'paragraph', content: parseInline(paragraph.join(' ')) });
      paragraph = [];
    }
  };
  const closeList = () => {
    if (list !== null) {
      const items = list.items.map(parseInline);
      blocks.push(
        list.ordered
          ? { kind: 'list', ordered: true, start: list.start, items }
          : { kind: 'list', ordered: false, items },
      );
      list = null;
    }
  };

  for (const line of markdown.replace(/\r\n?/g, '\n').split('\n')) {
    if (code !== null) {
      if (FENCE.test(line)) {
        blocks.push({ kind: 'code', text: code.join('\n') });
        code = null;
      } else {
        code.push(line);
      }

      continue;
    }

    if (FENCE.test(line)) {
      closeParagraph();
      closeList();
      code = [];
      continue;
    }

    if (line.trim().length === 0) {
      // A blank line ends a paragraph, not a list: items apart from each other (a loose list, as in CommonMark) are still one list, which a line
      // that is neither an item nor indented under one ends.
      closeParagraph();
      continue;
    }

    const heading = HEADING.exec(line);
    if (heading !== null) {
      closeParagraph();
      closeList();
      blocks.push({
        kind: 'heading',
        level: heading[1]?.length ?? 1,
        content: parseInline((heading[2] ?? '').replace(ANCHOR, '')),
      });
      continue;
    }

    const bullet = BULLET.exec(line);
    const numbered = bullet === null ? NUMBERED.exec(line) : null;
    if (bullet !== null || numbered !== null) {
      closeParagraph();
      const ordered = numbered !== null;
      if (list?.ordered !== ordered) {
        closeList();
        list = { ordered, start: Number.parseInt(numbered?.[1] ?? '1', 10), items: [] };
      }

      list.items.push(bullet?.[1] ?? numbered?.[2] ?? '');
      continue;
    }

    if (list !== null && /^[ \t]+\S/.test(line)) {
      // A line indented under an item continues it.
      list.items[list.items.length - 1] = `${list.items.at(-1) ?? ''} ${line.trim()}`;
      continue;
    }

    closeList();
    paragraph.push(line.trim());
  }

  if (code !== null) {
    // A fence never closed runs to the end, as in CommonMark.
    blocks.push({ kind: 'code', text: code.join('\n') });
  }

  closeParagraph();
  closeList();
  return blocks;
}
