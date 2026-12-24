import { Button } from '@smart-sentinel-eye/shared/ui/primitives/Button';

/** For a surface whose remote did not answer: whether the account may see it is unknown. */
export function RemoteUnavailable() {
  return (
    <section
      role="alert"
      className="mx-auto mt-16 flex max-w-lg flex-col items-center gap-4 rounded-lg border border-fg-muted/30 p-8 text-center"
    >
      <h1 className="text-2xl font-semibold">This surface could not be loaded</h1>
      <p className="text-fg-muted">Reload to try again, or use another surface from the navigation above.</p>
      <Button onClick={() => window.location.reload()}>Reload</Button>
    </section>
  );
}
