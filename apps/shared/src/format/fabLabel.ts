interface Named {
  name: string;
  fab: string;
}

/**
 * How a camera, layout or wall is labelled where a list spans every fab the operator holds: names are unique
 * only within a fab. The fab is added only to a name that needs it, because most operators hold one.
 */
export function fabLabel({ name, fab }: Named, ambiguousNames: ReadonlySet<string>): string {
  return ambiguousNames.has(name) ? `${name} (${fab})` : name;
}

/** The names that occur in more than one fab. */
export function ambiguousNamesOf(items: ReadonlyArray<Named>): ReadonlySet<string> {
  const fabOf = new Map<string, string>();
  const ambiguous = new Set<string>();
  for (const { name, fab } of items) {
    if ((fabOf.get(name) ?? fab) !== fab) ambiguous.add(name);
    fabOf.set(name, fab);
  }
  return ambiguous;
}
