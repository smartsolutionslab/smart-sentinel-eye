// @vitest-environment jsdom
import { cleanup, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it } from 'vitest';
import { Input } from '../primitives/Input';
import { FormField } from './FormField';

afterEach(cleanup);

describe('FormField', () => {
  it('Describes the control by its error and marks it invalid', () => {
    render(
      <FormField label="Name" htmlFor="name" error="Name is required.">
        <Input id="name" />
      </FormField>,
    );

    const control = screen.getByLabelText('Name');
    expect(control).toHaveAttribute('aria-invalid', 'true');
    expect(control).toHaveAccessibleDescription('Name is required.');
  });

  it('Keeps a description the control already had alongside the error', () => {
    render(
      <>
        <p id="hint">Use letters only.</p>
        <FormField label="Name" htmlFor="name" error="Name is required.">
          <Input id="name" aria-describedby="hint" />
        </FormField>
      </>,
    );

    expect(screen.getByLabelText('Name')).toHaveAccessibleDescription('Use letters only. Name is required.');
  });

  it('Leaves the control unmarked when there is no error', () => {
    render(
      <FormField label="Name" htmlFor="name">
        <Input id="name" />
      </FormField>,
    );

    const control = screen.getByLabelText('Name');
    expect(control).not.toHaveAttribute('aria-invalid');
    expect(control).not.toHaveAttribute('aria-describedby');
  });
});
