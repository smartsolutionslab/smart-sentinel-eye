import type { ReactNode } from 'react';

export function FullScreen({
  message,
  action,
  header,
}: {
  message: string;
  action?: ReactNode;
  /** A `WallHeader` to keep visible through this placeholder (see `wallHeader` in `LayoutGrid`). */
  header?: ReactNode;
}) {
  return (
    <main className="relative flex min-h-screen flex-col items-center justify-center gap-4 bg-bg-base p-8 text-center">
      {header !== undefined && <div className="absolute inset-x-0 top-0">{header}</div>}
      <p className="text-lg">{message}</p>
      {action}
    </main>
  );
}
