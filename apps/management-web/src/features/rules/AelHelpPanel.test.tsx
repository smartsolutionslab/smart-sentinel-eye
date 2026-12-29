import { cleanup, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it } from 'vitest';
import { AelHelpPanel } from './AelHelpPanel';

afterEach(cleanup);

describe('AelHelpPanel — only what the parser accepts', () => {
  it('names the boolean operators as they are written', () => {
    render(<AelHelpPanel />);

    expect(screen.getByText('&& || !')).toBeInTheDocument();
  });

  it('gives no term that spells a boolean operator as a word, which the server refuses', () => {
    render(<AelHelpPanel />);

    const terms = screen.getAllByRole('term', { hidden: true }).map((term) => term.textContent);
    expect(terms.filter((term) => /\b(and|or|not)\b/.test(term ?? ''))).toEqual([]);
  });
});
