import { useFabChoice, useOpening, useSubmitGuard } from '@smart-sentinel-eye/shared/hooks';
import { useCreateWallMutation, type CreateWallInput } from '@smart-sentinel-eye/shared/api/walls.api';
import { createWallSchema, MIN_SCENES } from '@smart-sentinel-eye/shared/api/walls.schema';
import { useListLayoutsQuery } from '@smart-sentinel-eye/shared/api/layouts.api';
import { problemCode, problemDetail } from '@smart-sentinel-eye/shared/api/problemDetail';
import { Button } from '@smart-sentinel-eye/shared/ui/primitives/Button';
import { Input } from '@smart-sentinel-eye/shared/ui/primitives/Input';
import { FabChoiceField } from '@smart-sentinel-eye/shared/ui/composites/FabChoiceField';
import { ambiguousNamesOf, fabLabel } from '@smart-sentinel-eye/shared/format/fabLabel';
import { FormField } from '@smart-sentinel-eye/shared/ui/composites/FormField';
import { zodResolver } from '@hookform/resolvers/zod';
import { useForm } from 'react-hook-form';
import { useLayoutName } from '../useLayoutName';

export interface WallFormProps {
  /** Called with the new wall's identifier once creation succeeds. */
  onSaved?: (wallIdentifier: string) => void;
  onCancel?: () => void;
}

const SCENE_LEFT = new Set(['WALL_SCENE_NOT_FOUND', 'WALL_SCENE_NOT_PUBLISHED']);

const EMPTY: CreateWallInput = { name: '', scenes: [] };

/**
 * Spec 258 US1: names a wall and picks its ordered scene set from the fab's
 * Published layouts (PD-5: 2..8, no duplicates — `createWallSchema` enforces
 * both). Create-only for v1's UI; PD-3 resolves each scene to its chain's
 * current Published revision at display time, so nothing here pins a
 * revision. Gated server-side by `sse.layouts.write` (PD-4) — this app's
 * write mutations are not additionally gated on the frontend, matching
 * `features/layouts`, since `sse.layouts.write` is a default client scope
 * every signed-in operator already holds (spec 200).
 */
export function WallForm({ onSaved, onCancel }: WallFormProps) {
  const [createWall, { isLoading, error }] = useCreateWallMutation();

  // Not a form field: the fab travels as a query parameter, and the schema mirrors the body.
  const fabChoice = useFabChoice(true, 'Choose which fab this wall belongs to.');
  // The walls page behind the dialog keeps this list cached, so each opening has to ask again.
  const {
    data,
    isLoading: layoutsLoading,
    isError: layoutsFailed,
    refetch: rereadLayouts,
  } = useListLayoutsQuery('Published', { refetchOnMountOrArgChange: true });
  const published = data?.published ?? [];
  const ambiguousNames = ambiguousNamesOf(published);
  const nameFor = useLayoutName();

  const {
    register,
    handleSubmit,
    formState: { errors },
    reset,
    setValue,
    watch,
  } = useForm<CreateWallInput>({
    resolver: zodResolver(createWallSchema),
    defaultValues: EMPTY,
  });

  // FR-002: the scene list is ordered, and that order is both the initial
  // `Showing` and where "Next" cycles from — so selection order (pick order),
  // not the checkbox list's own display order, is what gets submitted.
  // Toggling a box on appends its identifier to the end; toggling it off
  // removes it without disturbing the others' relative order.
  // react-hook-form's watch() is opaque to React Compiler (see RuleDialog.tsx).
  // eslint-disable-next-line react-hooks/incompatible-library -- see above
  const scenes = watch('scenes');

  // The server refuses a scene from another fab than the wall's.
  const offered = fabChoice.fabId === '' ? published : published.filter(({ fab }) => fab === fabChoice.fabId);

  // A scene unpublished after it was picked keeps its box: the server refuses the wall until it is taken back.
  const choices = [
    ...offered.map((layout) => ({
      layoutIdentifier: layout.layoutIdentifier,
      name: fabLabel(layout, ambiguousNames),
    })),
    ...scenes
      .filter((scene) => !published.some((layout) => layout.layoutIdentifier === scene))
      .map((scene) => ({ layoutIdentifier: scene, name: `${nameFor(scene)} (no longer published)` })),
  ];

  const toggleScene = (layoutIdentifier: string, checked: boolean): void => {
    const next = checked ? [...scenes, layoutIdentifier] : scenes.filter((selected) => selected !== layoutIdentifier);
    setValue('scenes', next, { shouldValidate: true });
  };

  const dropScenesOfOtherFabs = (fab: string): void => {
    if (fab === '') return;
    const next = scenes.filter(
      (scene) => !published.some((layout) => layout.layoutIdentifier === scene && layout.fab !== fab),
    );
    if (next.length !== scenes.length) setValue('scenes', next, { shouldValidate: true });
  };

  const moveScene = (index: number, direction: -1 | 1): void => {
    const target = index + direction;
    if (target < 0 || target >= scenes.length) {
      return;
    }
    const next = [...scenes];
    const moved = next.splice(index, 1)[0];
    if (moved === undefined) {
      return;
    }
    next.splice(target, 0, moved);
    setValue('scenes', next, { shouldValidate: true });
  };

  const opening = useOpening(true);
  const onSubmit = handleSubmit(async (value) => {
    if (!fabChoice.confirm()) return;

    const isCurrent = opening();
    const result = await createWall({ ...value, ...fabChoice.fabArgument() });
    if (!('error' in result) && isCurrent()) {
      reset(EMPTY);
      fabChoice.clear();
      onSaved?.(result.data);
    }
    if ('error' in result && SCENE_LEFT.has(problemCode(result.error) ?? '')) void rereadLayouts();
  });

  const backendError = problemDetail(error, 'Could not save the wall. Try again.');

  // ADR-0151, see useSubmitGuard.
  const handleFormSubmit = useSubmitGuard(isLoading, onSubmit);

  return (
    <form onSubmit={handleFormSubmit} className="flex flex-col gap-4">
      <FormField label="Name" htmlFor="wall-name" error={errors.name?.message}>
        <Input id="wall-name" autoFocus {...register('name')} />
      </FormField>

      <FabChoiceField id="wall-fab-id" choice={fabChoice} onChosen={dropScenesOfOtherFabs} />

      <fieldset className="flex flex-col gap-2">
        <legend className="text-sm font-medium text-fg-primary">Scenes</legend>
        {layoutsLoading && <p className="text-sm text-fg-muted">Loading layouts…</p>}
        {layoutsFailed && data === undefined && (
          <span role="alert" className="text-sm text-accent-fault">
            The layouts could not be loaded.
          </span>
        )}
        {data !== undefined && offered.length < MIN_SCENES && (
          <p className="text-sm text-fg-muted">Publish at least two layouts before creating a wall.</p>
        )}
        {choices.map(({ layoutIdentifier, name }) => (
          <label key={layoutIdentifier} className="flex items-center gap-2 text-sm text-fg-primary">
            <input
              type="checkbox"
              checked={scenes.includes(layoutIdentifier)}
              onChange={(event) => toggleScene(layoutIdentifier, event.target.checked)}
            />
            {name}
          </label>
        ))}
        {errors.scenes?.message !== undefined && (
          <span role="alert" className="text-sm text-accent-fault">
            {errors.scenes.message}
          </span>
        )}
      </fieldset>

      {scenes.length > 0 && (
        <fieldset className="flex flex-col gap-2">
          <legend className="text-sm font-medium text-fg-primary">
            Scene order (first shown, then &quot;Next&quot; cycles in this order)
          </legend>
          <ol className="flex flex-col gap-1">
            {scenes.map((scene, index) => (
              <li
                key={scene}
                className="flex items-center justify-between gap-2 rounded-md border border-fg-muted/30 bg-bg-elevated px-3 py-1.5 text-sm text-fg-primary"
              >
                <span>
                  {index + 1}. {nameFor(scene)}
                </span>
                <span className="flex gap-1">
                  <Button
                    variant="secondary"
                    aria-label={`Move ${nameFor(scene)} up`}
                    unavailable={index === 0}
                    onClick={() => moveScene(index, -1)}
                  >
                    Up
                  </Button>
                  <Button
                    variant="secondary"
                    aria-label={`Move ${nameFor(scene)} down`}
                    unavailable={index === scenes.length - 1}
                    onClick={() => moveScene(index, 1)}
                  >
                    Down
                  </Button>
                </span>
              </li>
            ))}
          </ol>
        </fieldset>
      )}

      {backendError !== null && (
        <p role="alert" className="text-sm text-accent-fault">
          {backendError}
        </p>
      )}

      <div className="flex justify-end gap-2">
        {onCancel !== undefined && (
          <Button type="button" variant="ghost" onClick={onCancel}>
            Cancel
          </Button>
        )}
        <Button type="submit" unavailable={isLoading} busy={isLoading}>
          {isLoading ? 'Saving…' : 'Save'}
        </Button>
      </div>
    </form>
  );
}
