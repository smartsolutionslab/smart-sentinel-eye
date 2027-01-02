import type { ComponentRef, ReactNode, Ref } from 'react';

interface ChainRowProps {
  identifier: string;
  name: string;
  nameRef: Ref<ComponentRef<'h2'>>;
  summary: string;
  /** The line describing the revision the row summarises, if any. */
  detail?: ReactNode;
  /** The actions, if the session has any here. */
  children?: ReactNode;
}

export function ChainRow({ identifier, name, nameRef, summary, detail, children }: ChainRowProps) {
  return (
    <li className="rounded-md border border-fg-muted/30 bg-bg-elevated px-4 py-3">
      <header className="flex items-center justify-between">
        <h2 ref={nameRef} tabIndex={-1} className="text-lg font-medium focus:outline-none">
          {name}
        </h2>
        <span className="text-xs text-fg-muted">{summary}</span>
      </header>
      <p className="mt-1 text-xs text-fg-muted font-mono">{identifier}</p>
      {detail}
      {Boolean(children) && <div className="mt-3 flex gap-2">{children}</div>}
    </li>
  );
}
