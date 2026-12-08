import { render, screen } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import { MarkdownView } from './Markdown';

describe('a document of Compliance as a person reads it', () => {
  it('shows each clause with the number it has in the text', () => {
    render(
      <MarkdownView
        headingOffset={2}
        markdown={[
          '1. Objeto.',
          '',
          '2. Obligaciones.',
          '',
          'Conforme a la cláusula 2:',
          '',
          '5. Vigencia.',
        ].join('\n')}
      />,
    );

    const [first, second] = screen.getAllByRole('list');
    expect(first).toHaveAttribute('start', '1');
    expect(first?.querySelectorAll('li')).toHaveLength(2);
    expect(second).toHaveAttribute('start', '5');
    expect(second).toHaveTextContent('Vigencia.');
  });
});
