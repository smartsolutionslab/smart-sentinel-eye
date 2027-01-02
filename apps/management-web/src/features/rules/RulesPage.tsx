import { useState } from 'react';
import {
  useArchiveRuleMutation,
  useListRulesQuery,
  usePublishRuleMutation,
  RULE_ACTION_SET_VARIABLE_VALUE,
  RULE_ACTION_HIGHLIGHT_OVERLAY,
  RULE_ACTION_SWITCH_WALL_SCENE,
  type Rule,
  type RuleState,
} from '@smart-sentinel-eye/shared/api/rules.api';
import { useListWallsQuery } from '@smart-sentinel-eye/shared/api/walls.api';
import { Button } from '@smart-sentinel-eye/shared/ui/primitives/Button';
import { useGrantedScope } from '@smart-sentinel-eye/shared/hooks';
import { Badge, type BadgeTone } from '@smart-sentinel-eye/shared/ui/composites/Badge';
import { DataTable, type DataTableColumn } from '@smart-sentinel-eye/shared/ui/composites/DataTable';
import { RetryBanner } from '@smart-sentinel-eye/shared/ui/composites/RetryBanner';
import { RuleDialog } from './RuleDialog';
import { awaitsReread } from '../awaitsReread';
import { latestRefusal } from '../latestRefusal';
import { RefusalNotice } from '../RefusalNotice';
import { RevisionActionConfirmation } from '../RevisionActionConfirmation';
import { PageHeading } from '../PageHeading';
import { StateFilter } from '../StateFilter';
import { useConfirmTarget } from '../useConfirmTarget';
import { useFocusAfterStateAction } from '../useFocusAfterAction';
import { useHeadingFocus } from '../useHeadingFocus';
import { DryRunPanel } from './DryRunPanel';
import { useLayoutName } from '../useLayoutName';

const STATE_FILTERS: ReadonlyArray<{ label: string; value: RuleState | undefined }> = [
  { label: 'All', value: undefined },
  { label: 'Draft', value: 'Draft' },
  { label: 'Active', value: 'Active' },
  { label: 'Archived', value: 'Archived' },
];

export function RulesPage() {
  const { headingRef, focusHeading } = useHeadingFocus();
  const canChange = useGrantedScope('sse.rules.write');
  const [stateFilter, setStateFilter] = useState<RuleState | undefined>(undefined);
  const [dialogOpen, setDialogOpen] = useState(false);
  const [dryRunFor, setDryRunFor] = useState<Rule | null>(null);
  // Spec 036. Nullable subject rather than a boolean, matching dryRunFor above:
  // this page already holds two other open-states, and a subject carries the
  // name and version the confirmation and the request both need.
  const archiveFor = useConfirmTarget<{
    ruleIdentifier: string;
    name: string;
    version: number;
    fab: string;
    state: RuleState;
  }>();

  const {
    data: rules,
    currentData: rulesOfThisFilter,
    isFetching,
    error,
    refetch,
  } = useListRulesQuery(stateFilter === undefined ? undefined : { state: stateFilter });
  const [publishRule, publishState] = usePublishRuleMutation();
  const [archiveRule, archiveState] = useArchiveRuleMutation();

  const { isLoading: archiving } = archiveState;
  const { track, rowNameRef } = useFocusAfterStateAction(
    (rules ?? []).map((rule) => ({ key: rule.ruleIdentifier, state: rule.state })),
    focusHeading,
    isFetching,
  );
  const stale = awaitsReread(
    isFetching,
    [publishState, archiveState],
    (write: { name: string; version: number; fabId?: string }) =>
      rules?.some((rule) => rule.name === write.name && rule.fab === write.fabId && rule.version === write.version) ??
      false,
  );
  const changing = publishState.isLoading || archiving || stale;

  // SwitchWallScene's wording ("Switch Line 3 rotation to Line 3 fault
  // view") names a wall and a layout the DTO carries only as identifiers —
  // resolved here, the same two lookups RuleDialog and WallsPage already
  // use, and falling back to the raw identifier for a stale rule whose wall
  // or layout no longer resolves (R3) rather than hiding the action.
  const { data: wallsData } = useListWallsQuery();
  const wallName = (wallIdentifier: string): string =>
    wallsData?.find((wall) => wall.wallIdentifier === wallIdentifier)?.name ?? wallIdentifier;

  const layoutName = useLayoutName();

  // Both of these used to discard their failure. With optimistic concurrency
  // live (ADR-0113) a refusal is routine, and a discarded one is worse than
  // silence on publish: the list still refetches, the row flips to Published —
  // by the *other* operator — and the refusal reads as success.
  const mutationError = latestRefusal(publishState, archiveState);

  // By identifier: a name is unique per fab, not across the fabs this list spans.
  const isDryRunning = (rule: Rule) => dryRunFor?.ruleIdentifier === rule.ruleIdentifier;

  const canDryRun = rules?.some((rule) => isDryRunning(rule) && rule.state !== 'Archived') ?? false;

  const columns: DataTableColumn<Rule>[] = [
    {
      id: 'name',
      header: 'Name',
      cell: (rule) => (
        <span ref={rowNameRef(rule.ruleIdentifier)} tabIndex={-1} className="font-medium focus:outline-none">
          {rule.name}
        </span>
      ),
    },
    {
      // Always rendered, not only for a multi-fab operator: a name is unique
      // per fab rather than globally, so without it two rows can read
      // identically and there is no way to tell which is which.
      id: 'fab',
      header: 'Fab',
      cell: (rule) => (
        <span data-testid="rule-fab" className="text-xs">
          {rule.fab}
        </span>
      ),
    },
    {
      id: 'trigger',
      header: 'Trigger',
      cell: (rule) => (
        <span className="font-mono text-xs">
          {rule.triggerSource}/{rule.triggerKind}
        </span>
      ),
    },
    {
      id: 'predicate',
      header: 'Predicate',
      cell: (rule) => <span className="font-mono text-xs">{rule.predicate}</span>,
    },
    {
      id: 'action',
      header: 'Action',
      cell: (rule) => <span className="text-xs">{describeAction(rule, wallName, layoutName)}</span>,
    },
    { id: 'state', header: 'State', cell: (rule) => <StateBadge state={rule.state} /> },
    {
      id: 'actions',
      header: 'Actions',
      className: 'whitespace-nowrap',
      cell: (rule) => (
        <div className="flex gap-1">
          {/*
            Each mutation carries the row's own fab. The rule is already in
            front of us, so there is nothing to choose and nothing to infer —
            and a multi-fab operator would otherwise be refused outright.
          */}
          {canChange && rule.state === 'Draft' && (
            <Button
              type="button"
              variant="secondary"
              unavailable={changing}
              onClick={() => {
                if (changing) return;
                track(
                  rule.ruleIdentifier,
                  rule.state,
                  publishRule({ name: rule.name, version: rule.version, fabId: rule.fab }),
                );
              }}
            >
              Publish
            </Button>
          )}
          {canChange && rule.state !== 'Archived' && (
            <Button
              type="button"
              variant="ghost"
              unavailable={changing}
              onClick={() => {
                if (changing) return;
                archiveFor.ask({
                  ruleIdentifier: rule.ruleIdentifier,
                  name: rule.name,
                  version: rule.version,
                  fab: rule.fab,
                  state: rule.state,
                });
              }}
            >
              Archive
            </Button>
          )}
          {/* The server finds the rule by name and skips archived ones, so it would answer for another rule or none. */}
          {rule.state !== 'Archived' && (
            <Button type="button" variant="ghost" onClick={() => setDryRunFor(isDryRunning(rule) ? null : rule)}>
              {isDryRunning(rule) ? 'Hide dry run' : 'Dry run'}
            </Button>
          )}
        </div>
      ),
    },
  ];

  return (
    <section className="space-y-4 p-6">
      <header className="flex items-center justify-between">
        <PageHeading ref={headingRef}>Rules</PageHeading>
        {canChange && (
          <Button type="button" onClick={() => setDialogOpen(true)}>
            New rule
          </Button>
        )}
      </header>

      <StateFilter options={STATE_FILTERS} value={stateFilter} onChange={setStateFilter} />

      <RefusalNotice error={mutationError} onReload={refetch} focusHeading={focusHeading} />

      <RetryBanner
        failed={error !== undefined}
        retrying={isFetching}
        onRecovered={focusHeading}
        message="Could not load rules."
        onRetry={() => refetch()}
      />
      {(error === undefined || rulesOfThisFilter !== undefined) && (
        <DataTable
          columns={columns}
          rows={rules ?? []}
          getRowKey={(rule) => rule.ruleIdentifier}
          isLoading={isFetching && rulesOfThisFilter === undefined}
          caption="Automation rules"
          emptyMessage={
            stateFilter === undefined
              ? `No rules yet.${canChange ? ' Create one to start reacting to fab events.' : ''}`
              : `No ${stateFilter.toLowerCase()} rules.`
          }
        />
      )}

      {dryRunFor !== null && canDryRun && (
        <DryRunPanel
          key={dryRunFor.ruleIdentifier}
          ruleName={dryRunFor.name}
          fabId={dryRunFor.fab}
          triggerSource={dryRunFor.triggerSource}
          triggerKind={dryRunFor.triggerKind}
        />
      )}

      {/* Spec 036 FR-005. Says what an operator loses, not merely that it is
          permanent: an archived rule cannot be published again, and the only
          way to a replacement is cloning — which produces a new rule with its
          own history, not this one restored. Taken from Rule's own
          documentation. Deliberately silent on whether evaluation stops: that
          was not checked, so it is not claimed. */}
      <RevisionActionConfirmation
        subject={archiveFor.target === null ? null : `rule ${archiveFor.target.name}`}
        onCancel={archiveFor.cancel}
        pending={archiving}
        focusFallback={focusHeading}
        onConfirm={archiveFor.confirm((target) => {
          track(
            target.ruleIdentifier,
            target.state,
            archiveRule({ name: target.name, version: target.version, fabId: target.fab }),
          );
        })}
      >
        <p>This cannot be undone.</p>
        <p>
          The rule cannot be published again. Authoring a replacement means cloning it, which creates a new rule with
          its own history.
        </p>
      </RevisionActionConfirmation>

      <RuleDialog open={dialogOpen} onOpenChange={setDialogOpen} focusFallback={focusHeading} />
    </section>
  );
}

function describeAction(
  rule: Rule,
  wallName: (wallIdentifier: string) => string,
  layoutName: (layoutIdentifier: string) => string,
): string {
  const { action } = rule;
  switch (action.kind) {
    case RULE_ACTION_SET_VARIABLE_VALUE:
      return `Set ${action.variableName} = ${action.valueExpression}`;
    case RULE_ACTION_HIGHLIGHT_OVERLAY:
      return `Highlight overlay for ${action.durationMs} ms`;
    case RULE_ACTION_SWITCH_WALL_SCENE: {
      const wall = wallName(action.wall);
      return action.sceneTarget === 'Next'
        ? `Switch ${wall} to its next scene`
        : `Switch ${wall} to ${layoutName(action.targetLayout)}`;
    }
    default: {
      const exhaustive: never = action;
      return (exhaustive as { kind: string }).kind;
    }
  }
}

const RULE_STATE_TONE: Record<RuleState, BadgeTone> = {
  Active: 'active',
  Draft: 'warning',
  Archived: 'neutral',
};

function StateBadge({ state }: { state: RuleState }) {
  return <Badge tone={RULE_STATE_TONE[state]}>{state}</Badge>;
}
