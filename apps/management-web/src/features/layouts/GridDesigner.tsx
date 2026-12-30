import type { CameraSummary } from '@smart-sentinel-eye/shared/api/cameras.api';
import type { PublishedOverlay } from '@smart-sentinel-eye/shared/api/overlays.api';
import { ambiguousNamesOf, fabLabel } from '@smart-sentinel-eye/shared/format/fabLabel';
import { Button } from '@smart-sentinel-eye/shared/ui/primitives/Button';
import { FormField } from '@smart-sentinel-eye/shared/ui/composites/FormField';
import { useId, useRef } from 'react';
import { useFieldArray, type UseFormReturn } from 'react-hook-form';
import {
  buildCells,
  coveredBy,
  GRID_PRESETS,
  resetCameraDependents,
  SELECT_CLASS,
  spanOptions,
  type DesignerCell,
  type GridDesignerValue,
} from './gridDesignerModel';
import { TileSpanFields } from './TileSpanFields';

export interface GridDesignerProps {
  form: UseFormReturn<GridDesignerValue>;
  cameras: ReadonlyArray<CameraSummary>;
  /**
   * Every camera seen since the dialog opened, by identifier (spec 055).
   *
   * A tile whose assigned camera the current filter excludes must still show
   * it: options come from the matches, so without this the select renders
   * blank while the form still holds the value. An operator reads that as lost
   * and reassigns it -- the filter silently editing the layout.
   */
  knownCameras?: ReadonlyMap<string, CameraSummary>;
  overlays: ReadonlyArray<PublishedOverlay>;
  camerasLoading: boolean;
  overlaysLoading: boolean;
  /**
   * The camera list could not be retrieved. Distinct from an empty fab, and the
   * distinction is the point: an operator who cannot tell "no cameras here"
   * from "the request failed" goes looking for the wrong problem (spec 048
   * FR-003).
   */
  camerasFailed?: boolean;
  /** Whether a name fragment is in force, so an empty list can be told from an empty fab. */
  cameraFilterActive?: boolean;
  /**
   * Id of the dialog's truncation notice, when there is one. Every camera
   * select points at it so the notice is *announced* on focus rather than
   * merely painted somewhere on the page — a notice a screen-reader user never
   * hears satisfies a screenshot and nothing else.
   */
  cameraNoticeId?: string;
  /** When given, each populated tile offers to open its tile view; the host shows it. */
  onOpenTileView?: (cellIndex: number) => void;
}

function emptyOverlayLabel(hasCamera: boolean, loading: boolean): string {
  if (!hasCamera) return 'Choose a camera first';
  return loading ? 'Loading overlays…' : '(none)';
}

/**
 * The wall designer (spec 010, FR-010): a grid-size preset picker plus a dense
 * cell grid. Each cell binds a required camera + optional overlay; an empty
 * cell is a sparse tile dropped before POST/PATCH. Validation runs against the
 * frozen multi-tile Zod schema via the form's resolver, surfacing inline
 * per-cell and grid-level errors (ADR-0079).
 */
/**
 * What the empty option says, which is three different things (spec 048
 * FR-003). Until now the last two were indistinguishable — both rendered as a
 * dropdown with nothing in it, so a failed request read as a fab with no
 * cameras.
 */
function emptyCameraLabel(loading: boolean, failed: boolean, isEmpty: boolean, filtering: boolean): string {
  if (loading) return 'Loading cameras…';
  // Both conditions, because a failed refetch does not discard the cameras
  // already held: the query keeps the last fulfilled data, so "unavailable"
  // would otherwise sit at the top of a full dropdown.
  if (failed && isEmpty) return 'Camera list unavailable';
  // **A search that matched nothing is not an empty fab**, and this is the one
  // place an operator is told which — the placeholder is what a screen reader
  // announces when the picker takes focus. Saying "No cameras in this fab"
  // under a filter sends them to register a camera that already exists, and
  // registering a duplicate name is refused, so they end up stuck.
  if (isEmpty && filtering) return 'No camera matches your search';
  if (isEmpty) return 'No cameras in this fab';
  return '(empty cell)';
}

export function GridDesigner({
  form,
  cameras,
  knownCameras,
  overlays,
  camerasLoading,
  overlaysLoading,
  camerasFailed = false,
  cameraFilterActive = false,
  cameraNoticeId,
  onOpenTileView,
}: GridDesignerProps) {
  const {
    register,
    setValue,
    getValues,
    trigger,
    watch,
    formState: { errors },
    control,
  } = form;

  // `useFieldArray` owns the dense cell list; `replace` is the only safe way to
  // resize it (a raw `setValue` would not re-sync the rendered field rows).
  const { fields, replace } = useFieldArray({ control, name: 'cells' });
  const grid = watch('grid');

  // The live cell values (camera, spans), unlike `fields` above which only
  // reflects structural changes (replace/append) and not per-field edits —
  // the same reason `selectedCameraOf` below reads through `watch` rather
  // than the field-array snapshot.
  const cellsValue: DesignerCell[] = watch('cells') ?? [];
  // A cell another populated cell's span covers is not rendered at all
  // (spec 262 US3): it disappears from the grid until the span shrinks.
  const covered = coveredBy(cellsValue);

  /**
   * What this tile currently holds. The DOM may not be able to show it yet —
   * the camera list arrives after mount on every real load.
   */
  const selectedCameraOf = (index: number): string => watch(`cells.${index}.cameraIdentifier`) ?? '';

  /**
   * The retained cameras this render will actually append (spec 055).
   *
   * <p>
   * Needed by name because <b>a retained option is qualified by the same rule as
   * any other</b>. Computing ambiguity over the matches alone missed them: an
   * operator holding two fabs, each with a <c>Line-1-Entrance</c>, with one on
   * each of two tiles, then typing a fragment matching neither, saw two
   * identical unqualified options — the exact confusion <c>fabLabel</c>
   * exists to remove, let back in through the retention path.
   * </p>
   *
   * <p>
   * Gathered from the cells rather than from the whole retained map so nothing
   * is qualified on account of a camera that is not on screen.
   * </p>
   */
  const retainedInUse: CameraSummary[] = [];
  for (const cell of cellsValue) {
    const held = cell?.cameraIdentifier ?? '';
    if (held === '' || cameras.some((camera) => camera.cameraIdentifier === held)) continue;
    const retained = knownCameras?.get(held);
    if (retained !== undefined && !retainedInUse.some((camera) => camera.cameraIdentifier === held)) {
      retainedInUse.push(retained);
    }
  }

  const ambiguousCameraNames = ambiguousNamesOf([...cameras, ...retainedInUse]);

  /**
   * The options for one tile: the current matches, plus the camera that tile
   * already holds if the filter excludes it (spec 055).
   *
   * <p>
   * Without the second part a filter blanks an assigned tile — the select's
   * value has no matching option, so it paints empty while the form still
   * carries the camera. The operator sees a tile they filled become empty and
   * fills it again, and the filter has quietly edited the layout.
   * </p>
   *
   * <p>
   * Appended rather than prepended so the matches stay in their sorted order
   * and the retained one is visibly the odd entry out.
   * </p>
   */
  const optionsFor = (selected: string): ReadonlyArray<CameraSummary> => {
    if (selected === '' || cameras.some((camera) => camera.cameraIdentifier === selected)) {
      return cameras;
    }

    const retained = knownCameras?.get(selected);

    return retained === undefined ? cameras : [...cameras, retained];
  };

  const cameraListed = (selected: string): boolean =>
    optionsFor(selected).some((option) => option.cameraIdentifier === selected);

  // Document-wide radio grouping, and this component can be mounted more than
  // once on a page (two dialogs, or a future side-by-side preview) — a
  // hardcoded `name` would cross-wire two instances' groups. Mirrors
  // `BackdropControls.tsx`'s own `useId()` group name (spec 147).
  const presetGroupName = useId();

  // Trying out a size must not cost tiles: the arrow keys pass through smaller grids on the way to a larger one. As long
  // as nothing else has changed the cells, each size is built from the ones before the first resize.
  const resized = useRef<{ from: DesignerCell[]; to: string } | null>(null);

  // The missing-tile error belongs to the grid, which a change to the tiles does not check again.
  const gridError = errors.grid?.message;
  const recheckGrid = () => {
    if (gridError !== undefined) void trigger('grid');
  };

  const selectPreset = (rows: number, cols: number) => {
    const current = getValues('cells');
    const from = resized.current?.to === JSON.stringify(current) ? resized.current.from : current;
    const next = buildCells(rows, cols, from);
    resized.current = { from, to: JSON.stringify(next) };
    setValue('grid', { rows, cols }, { shouldValidate: false });
    replace(next);
    recheckGrid();
  };

  return (
    <div className="flex flex-col gap-4">
      <fieldset className="flex flex-col gap-2">
        <legend className="text-sm font-medium text-fg-primary">Grid size</legend>
        {/* Native radios, not `button[role="radio"]` (spec 228 US1, FR-001):
            a native `<input type="radio">` group gives roving tab stop and
            arrow-key selection from the platform, for free, which the button
            markup never had. The `<fieldset>`/`<legend>` above already names
            the group, so nothing here repeats it with `role`/`aria-label`. */}
        <div className="flex flex-wrap gap-2">
          {GRID_PRESETS.map((preset) => {
            const active = grid.rows === preset.rows && grid.cols === preset.cols;
            return (
              <label
                key={preset.label}
                className={
                  (active
                    ? 'relative rounded-md border border-accent bg-accent-subtle px-3 py-1 text-sm text-accent'
                    : 'relative rounded-md border border-fg-muted/30 px-3 py-1 text-sm text-fg-muted') +
                  ' cursor-pointer has-[:focus-visible]:outline-2' +
                  ' has-[:focus-visible]:outline-offset-2 has-[:focus-visible]:outline-focus-ring'
                }
              >
                {/* Transparent, not `sr-only` — clipped to a 1px box, `sr-only`
                    is unclickable: Playwright's (and a real pointer's) hit-test
                    resolves to the ancestor label instead, which intercepts the
                    click rather than forwarding it. Stretched over the label
                    with `opacity-0` instead, so it is still functionally
                    invisible and still in the a11y tree and tab order, but is
                    itself the hit target. */}
                <input
                  type="radio"
                  className="absolute inset-0 m-0 h-full w-full cursor-pointer opacity-0"
                  name={presetGroupName}
                  value={preset.label}
                  checked={active}
                  onChange={() => selectPreset(preset.rows, preset.cols)}
                />
                {preset.label}
              </label>
            );
          })}
        </div>
        {gridError !== undefined && (
          <span role="alert" className="text-sm text-accent-fault">
            {gridError}
          </span>
        )}
      </fieldset>

      <div
        className="grid gap-3"
        style={{
          gridTemplateColumns: `repeat(${grid.cols}, minmax(0, 1fr))`,
          gridTemplateRows: `repeat(${grid.rows}, minmax(0, 1fr))`,
        }}
      >
        {fields.map((cell, index) => {
          // A cell another populated cell's span covers renders nothing at
          // all (spec 262 US3) — it stays in the dense `useFieldArray` below
          // so `tiles[i]` ↔ cell-index mapping stays stable, but disappears
          // from the grid until the covering span shrinks.
          if (covered.has(index)) return null;

          const cameraError = errors.cells?.[index]?.cameraIdentifier?.message;
          const overlayError = errors.cells?.[index]?.overlayIdentifier?.message;
          const position = `${cell.row + 1},${cell.col + 1}`;
          const camera = selectedCameraOf(index);
          const populated = camera !== '';
          const { rowSpan, colSpan } = cellsValue[index] ?? cell;
          const overlay = cellsValue[index]?.overlayIdentifier ?? '';
          const overlayListed = overlay === '' || overlays.some((option) => option.overlayIdentifier === overlay);
          const cameraField = register(`cells.${index}.cameraIdentifier`);

          return (
            <div
              key={cell.id}
              className="flex flex-col gap-2 rounded-md border border-fg-muted/30 bg-bg-base p-3"
              style={{
                gridRow: `${cell.row + 1} / span ${rowSpan}`,
                gridColumn: `${cell.col + 1} / span ${colSpan}`,
              }}
            >
              <span className="text-xs font-medium text-fg-muted">Tile {position}</span>
              {/* row/col are not editable inputs — `useFieldArray` carries them
                  in the cell object so they survive submit without a registered
                  field (a hidden number input would deserialize to NaN). */}
              <FormField label="Camera" htmlFor={`tile-${index}-camera`} error={cameraError}>
                {/*
                  Controlled, and it has to be. Left uncontrolled, React Hook
                  Form writes the value once at mount — when the camera list has
                  not arrived and the only option is the placeholder — and the
                  browser drops a value with no matching option. Nothing
                  re-applies it: the field is uncontrolled and RHF's ref callback
                  short-circuits on a ref it has already seen.

                  The edit dialog therefore showed every populated tile as
                  "(empty cell)" on every real load, because the list always
                  arrives after mount. An operator would read that as an
                  unassigned wall, while saving re-sent the cameras it had not
                  shown them — form state kept what the DOM had lost.

                  Holding the value in a temporary option was tried first and is
                  not enough: it survives the mount and is lost the instant the
                  real options replace it.
                */}
                <select
                  id={`tile-${index}-camera`}
                  className={SELECT_CLASS}
                  aria-describedby={cameraNoticeId}
                  {...cameraField}
                  value={camera}
                  onChange={(event) => {
                    cameraField.onChange(event);
                    if (event.target.value === '') resetCameraDependents(setValue, index);
                    recheckGrid();
                  }}
                >
                  <option value="">
                    {emptyCameraLabel(camerasLoading, camerasFailed, cameras.length === 0, cameraFilterActive)}
                  </option>
                  {populated && !camerasLoading && !cameraListed(camera) && (
                    <option value={camera}>Assigned camera (not in the camera list)</option>
                  )}
                  {optionsFor(camera).map((cameraOption) => (
                    <option key={cameraOption.cameraIdentifier} value={cameraOption.cameraIdentifier}>
                      {fabLabel(cameraOption, ambiguousCameraNames)}
                    </option>
                  ))}
                </select>
              </FormField>
              <FormField label="Overlay" htmlFor={`tile-${index}-overlay`} error={overlayError}>
                <select
                  id={`tile-${index}-overlay`}
                  className={SELECT_CLASS}
                  {...register(`cells.${index}.overlayIdentifier`)}
                  // Controlled for the camera select's reason: the options arrive after mount.
                  value={overlay}
                  disabled={!populated}
                >
                  <option value="">{emptyOverlayLabel(populated, overlaysLoading)}</option>
                  {!overlaysLoading && !overlayListed && (
                    <option value={overlay}>Assigned overlay (not in the published list)</option>
                  )}
                  {overlays.map((overlay) => (
                    <option key={overlay.overlayIdentifier} value={overlay.overlayIdentifier}>
                      {overlay.name}
                    </option>
                  ))}
                </select>
              </FormField>
              {populated && <TileSpanFields form={form} index={index} options={spanOptions(cellsValue, index, grid)} />}
              {populated && onOpenTileView !== undefined && (
                <Button type="button" variant="secondary" onClick={() => onOpenTileView(index)}>
                  Open tile view (tile {position})
                </Button>
              )}
            </div>
          );
        })}
      </div>
    </div>
  );
}
